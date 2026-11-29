using System;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;

namespace LegionDeck.Core.Services;

/// <summary>
/// One place to write startup.log, so failures that used to vanish in empty catch blocks
/// leave a trace. New code should use this rather than another private Log().
/// </summary>
public static class AppLog
{
    private static readonly object Lock = new();
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");

    public static void Write(string tag, string message)
    {
        lock (Lock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [{tag}] {message}\n");
            }
            catch { /* logging must never throw */ }
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> Counts = new();

    /// <summary>
    /// Records an exception that the caller deliberately ignores (was an empty catch). Some sit
    /// in polling loops (process scans, pad reads), so each call site logs its first 3 and then
    /// every 500th, to keep startup.log readable.
    /// </summary>
    public static void Swallowed(Exception ex, [CallerMemberName] string member = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var site = $"{Path.GetFileNameWithoutExtension(file)}.{member}:{line}";
        var n = Counts.AddOrUpdate(site, 1, (_, c) => c + 1);
        if (n <= 3 || n % 500 == 0)
            Write("ignored", $"{site} {ex.GetType().Name}: {ex.Message}" + (n > 3 ? $" (x{n})" : ""));
    }
}

/// <summary>One shared HttpClient for simple GETs (a new client per call exhausts sockets).</summary>
public static class AppHttp
{
    public static HttpClient Client { get; } = Create();

    private static HttpClient Create()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("LegionDeck/1.0");
        return c;
    }
}
