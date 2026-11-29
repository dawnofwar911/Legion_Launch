using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LegionDeck.Core.GoTweaks;

/// <summary>
/// Talks to the elevated GoTweaks helper over its named pipe (\\.\pipe\GoTweaksHelper).
/// Protocol (mirrors GoTweaks' widget NamedPipeClient):
///  - UTF-8, one JSON object per line.
///  - {"RequestId":n,"Command":c,"Function":f,"Content":...,extra...}
///  - Requests with RequestId &gt; 0 get a reply with the same RequestId; everything else
///    from the helper is a property push, raised as <see cref="PropertyPushed"/>.
/// The helper only admits trusted clients: LegionDeck must be installed in
/// %ProgramFiles%\LegionDeck, or its exe path listed in
/// HKLM\SOFTWARE\GoTweaks\TrustedClientPaths (see GoTweaks PipeClientVerifier).
/// </summary>
public sealed class GoTweaksClient : IDisposable
{
    public const string PipeName = "GoTweaksHelper";

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    // Seeded per process like the widget does, so our ids never collide with the widget's.
    private int _nextRequestId = Random.Shared.Next(1, 1 << 14) << 16;

    private NamedPipeClientStream? _pipe;
    private StreamWriter? _writer;
    private CancellationTokenSource? _readerCts;

    /// <summary>(function id, Content as JSON) for every unsolicited helper push.</summary>
    public event Action<int, JsonElement?>? PropertyPushed;
    public event Action? Disconnected;

    public bool IsConnected => _pipe?.IsConnected == true;

    public async Task<bool> ConnectAsync(int timeoutMs = 2000, CancellationToken ct = default)
    {
        if (IsConnected) return true;
        await _connectLock.WaitAsync(ct);
        try
        {
            if (IsConnected) return true;
            CleanUp();
            var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(timeoutMs, ct);
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
            {
                pipe.Dispose();
                Log($"Helper not reachable: {ex.GetType().Name}: {ex.Message}");
                return false;
            }

            _pipe = pipe;
            _writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = false, NewLine = "\n" };
            _readerCts = new CancellationTokenSource();
            var reader = new StreamReader(pipe, new UTF8Encoding(false));
            _ = Task.Run(() => ReadLoopAsync(reader, _readerCts.Token));
            Log("Connected to GoTweaks helper.");
            return true;
        }
        finally
        {
            _connectLock.Release();
        }
    }

    /// <summary>Reads several properties in one round trip. Missing ids are simply absent.</summary>
    public async Task<Dictionary<GoTweaksFunction, JsonElement>> BatchGetAsync(IEnumerable<GoTweaksFunction> functions, int timeoutMs = 5000)
    {
        var ids = functions.Select(f => (int)f).ToArray();
        var reply = await RequestAsync(new Dictionary<string, object?>
        {
            ["Command"] = (int)GoTweaksCommand.BatchGet,
            ["Function"] = (int)GoTweaksFunction.None,
            ["Functions"] = JsonSerializer.Serialize(ids),
        }, timeoutMs);

        var result = new Dictionary<GoTweaksFunction, JsonElement>();
        if (reply is not JsonElement r) return result;

        if (r.TryGetProperty("NotReady", out var nr) && nr.ValueKind == JsonValueKind.True)
        {
            Log("Helper still initialising (NotReady).");
            return result;
        }
        if (!r.TryGetProperty("BatchData", out var batchData) || batchData.ValueKind != JsonValueKind.String) return result;

        using var doc = JsonDocument.Parse(batchData.GetString()!);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (int.TryParse(prop.Name, out var id) && prop.Value.TryGetProperty("Content", out var content))
                result[(GoTweaksFunction)id] = content.Clone();
        }
        return result;
    }

    /// <summary>Sets a helper property. Returns true when the helper acknowledged it.</summary>
    public async Task<bool> SetAsync(GoTweaksFunction function, object value, int timeoutMs = 5000)
    {
        var reply = await RequestAsync(new Dictionary<string, object?>
        {
            ["Command"] = (int)GoTweaksCommand.Set,
            ["Function"] = (int)function,
            ["Content"] = value,
        }, timeoutMs);
        if (reply is not JsonElement r) return false;
        if (r.TryGetProperty("Error", out var err))
        {
            Log($"Set {function} rejected: {err}");
            return false;
        }
        return true;
    }

    private async Task<JsonElement?> RequestAsync(Dictionary<string, object?> fields, int timeoutMs)
    {
        // One retry: the helper can drop a fresh connection (e.g. while it reclaims pipe
        // instances), and the caller shouldn't see that as a crash.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var (reply, disconnected) = await RequestOnceAsync(fields, timeoutMs);
            if (!disconnected) return reply;
            Log($"Connection dropped during request (attempt {attempt + 1}); reconnecting.");
            await Task.Delay(250);
        }
        return null;
    }

    private async Task<(JsonElement? reply, bool disconnected)> RequestOnceAsync(Dictionary<string, object?> fields, int timeoutMs)
    {
        if (!IsConnected && !await ConnectAsync()) return (null, false);

        int id = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        try
        {
            if (!await WriteLineAsync(BuildJson(id, fields))) return (null, true);
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
            if (done != tcs.Task)
            {
                Log($"Request {id} timed out after {timeoutMs} ms.");
                return (null, false);
            }
            if (tcs.Task.IsCanceled || tcs.Task.IsFaulted) return (null, true); // helper closed the pipe
            return (await tcs.Task, false);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    private static string BuildJson(int requestId, Dictionary<string, object?> fields)
    {
        // Same shape and number formatting as GoTweaks' own client (invariant culture).
        var sb = new StringBuilder();
        sb.Append("{\"RequestId\":").Append(requestId.ToString(CultureInfo.InvariantCulture));
        foreach (var kv in fields)
        {
            sb.Append(',').Append(JsonSerializer.Serialize(kv.Key)).Append(':');
            sb.Append(kv.Value switch
            {
                null => "null",
                bool b => b ? "true" : "false",
                string s => JsonSerializer.Serialize(s),
                IFormattable f when kv.Value is int or long or short or byte => f.ToString(null, CultureInfo.InvariantCulture),
                double d => double.IsFinite(d) ? d.ToString("R", CultureInfo.InvariantCulture) : "null",
                float fl => float.IsFinite(fl) ? fl.ToString("R", CultureInfo.InvariantCulture) : "null",
                _ => JsonSerializer.Serialize(kv.Value.ToString()),
            });
        }
        return sb.Append('}').ToString();
    }

    private async Task<bool> WriteLineAsync(string line)
    {
        await _writeLock.WaitAsync();
        try
        {
            if (_writer == null || !IsConnected) return false;
            await _writer.WriteLineAsync(line);
            await _writer.FlushAsync();
            return true;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            Log($"Write failed: {ex.GetType().Name}: {ex.Message}");
            HandleDisconnect();
            return false;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync(StreamReader reader, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line == null) break; // helper closed the pipe
                if (string.IsNullOrWhiteSpace(line)) continue;

                JsonElement msg;
                try { using var doc = JsonDocument.Parse(line); msg = doc.RootElement.Clone(); }
                catch (JsonException) { Log("Ignored malformed line from helper."); continue; }

                int requestId = msg.TryGetProperty("RequestId", out var rid) && rid.TryGetInt32(out var r) ? r : 0;
                if (requestId > 0 && _pending.TryRemove(requestId, out var tcs))
                {
                    tcs.TrySetResult(msg);
                    continue;
                }

                if (msg.TryGetProperty("Function", out var fn) && fn.TryGetInt32(out var functionId))
                {
                    JsonElement? content = msg.TryGetProperty("Content", out var c) ? c : null;
                    try { PropertyPushed?.Invoke(functionId, content); }
                    catch (Exception ex) { Log($"PropertyPushed handler threw: {ex.Message}"); }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { Log($"Read failed: {ex.Message}"); }
        finally
        {
            if (!ct.IsCancellationRequested) HandleDisconnect();
        }
    }

    private void HandleDisconnect()
    {
        bool wasConnected = _pipe != null;
        CleanUp();
        foreach (var kv in _pending) kv.Value.TrySetCanceled();
        _pending.Clear();
        if (wasConnected)
        {
            Log("Disconnected from GoTweaks helper.");
            Disconnected?.Invoke();
        }
    }

    private void CleanUp()
    {
        try { _readerCts?.Cancel(); } catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
        try { _writer?.Dispose(); } catch (System.Exception __ex2) { LegionDeck.Core.Services.AppLog.Swallowed(__ex2); }
        try { _pipe?.Dispose(); } catch (System.Exception __ex3) { LegionDeck.Core.Services.AppLog.Swallowed(__ex3); }
        _readerCts = null;
        _writer = null;
        _pipe = null;
    }

    public void Dispose() => HandleDisconnect();

    private static void Log(string message)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [GoTweaks] {message}\n");
        }
        catch { /* logging must never throw */ }
    }
}
