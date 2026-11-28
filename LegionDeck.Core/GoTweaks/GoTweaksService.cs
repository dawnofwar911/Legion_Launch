using System;
using System.Threading;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace LegionDeck.Core.GoTweaks;

public sealed record GoTweaksStatus(
    int? PerformanceMode,
    int? TdpSlowWatts,
    int? TdpFastWatts,
    int? TdpPeakWatts,
    double? CurrentTdpWatts,
    int? CpuTempC,
    int? FanRpm,
    bool? AutoTdpEnabled,
    string? DeviceName);

/// <summary>
/// App-level facade over <see cref="GoTweaksClient"/>. When GoTweaks is installed it owns
/// all hardware control (TDP, fans, RGB, controller, in-game overlay via Game Bar);
/// LegionDeck only reads status and tells the helper which executables are games.
/// </summary>
public sealed class GoTweaksService : IDisposable
{
    public static GoTweaksService Instance { get; } = new();

    private readonly GoTweaksClient _client = new();
    // Serialises read-modify-write of the game list (several exes can register at once).
    private readonly SemaphoreSlim _pathLock = new(1, 1);

    public bool IsAvailable => _client.IsConnected;
    public GoTweaksClient Client => _client;

    private GoTweaksService() { }

    /// <summary>Try to reach the helper. Cheap to call repeatedly.</summary>
    public Task<bool> EnsureConnectedAsync() => _client.ConnectAsync();

    public async Task<GoTweaksStatus?> GetStatusAsync()
    {
        if (!await EnsureConnectedAsync()) return null;
        var v = await _client.BatchGetAsync(new[]
        {
            GoTweaksFunction.LegionPerformanceMode,
            GoTweaksFunction.LegionCustomTDPSlow,
            GoTweaksFunction.LegionCustomTDPFast,
            GoTweaksFunction.LegionCustomTDPPeak,
            GoTweaksFunction.CurrentTDP,
            GoTweaksFunction.LegionCPUCurrentTemp,
            GoTweaksFunction.LegionCPUFanRPM,
            GoTweaksFunction.AutoTDPEnabled,
            GoTweaksFunction.DeviceDisplayName,
        });
        if (v.Count == 0) return null;

        return new GoTweaksStatus(
            Int(v, GoTweaksFunction.LegionPerformanceMode),
            Int(v, GoTweaksFunction.LegionCustomTDPSlow),
            Int(v, GoTweaksFunction.LegionCustomTDPFast),
            Int(v, GoTweaksFunction.LegionCustomTDPPeak),
            // CurrentTDP is a display string ("15 W", "-- W" until the first read).
            LeadingNumber(Str(v, GoTweaksFunction.CurrentTDP)),
            // GoTweaks only refreshes this while its fan-curve page is open; 0 means "not read".
            Int(v, GoTweaksFunction.LegionCPUCurrentTemp) is int t && t > 0 ? t : null,
            Int(v, GoTweaksFunction.LegionCPUFanRPM),
            Bool(v, GoTweaksFunction.AutoTDPEnabled),
            Str(v, GoTweaksFunction.DeviceDisplayName));
    }

    public async Task<bool> SetPerformanceModeAsync(int mode)
        => await EnsureConnectedAsync() && await _client.SetAsync(GoTweaksFunction.LegionPerformanceMode, mode);

    /// <summary>
    /// Adds a game's exe to GoTweaks' "always treat as a game" list, so its per-game profile
    /// (TDP, controller, Lossless Scaling...) applies even when GoTweaks' own detection
    /// wouldn't spot it (EA, Ubisoft, Battle.net, Xbox titles). Idempotent.
    /// </summary>
    public async Task<bool> RegisterGameExecutableAsync(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !await EnsureConnectedAsync()) return false;

        await _pathLock.WaitAsync();
        try
        {
            var paths = (await ReadGameListAsync())?.ToList();
            if (paths == null) return false; // couldn't read: don't overwrite the list blind
            if (paths.Any(p => p.Equals(exePath, StringComparison.OrdinalIgnoreCase))) return true;
            paths.Add(exePath);
            return await _client.SetAsync(GoTweaksFunction.ProfileCustomGamePath, string.Join('|', paths));
        }
        finally { _pathLock.Release(); }
    }

    private async Task<IReadOnlyList<string>?> ReadGameListAsync()
    {
        var current = await _client.BatchGetAsync(new[] { GoTweaksFunction.ProfileCustomGamePath });
        if (!current.TryGetValue(GoTweaksFunction.ProfileCustomGamePath, out _)) return null;
        var existing = Str(current, GoTweaksFunction.ProfileCustomGamePath) ?? "";
        return existing.Split('|', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Exes currently on GoTweaks' "always treat as a game" list.</summary>
    public async Task<IReadOnlyList<string>?> GetRegisteredGameExecutablesAsync()
    {
        if (!await EnsureConnectedAsync()) return null;
        return await ReadGameListAsync();
    }

    /// <summary>Removes an exe from GoTweaks' game list. True if it was removed or wasn't there.</summary>
    public async Task<bool> UnregisterGameExecutableAsync(string exePath)
    {
        if (!await EnsureConnectedAsync()) return false;
        await _pathLock.WaitAsync();
        try
        {
            var paths = (await ReadGameListAsync())?.ToList();
            if (paths == null) return false;
            var kept = paths.Where(p => !p.Equals(exePath, StringComparison.OrdinalIgnoreCase)).ToList();
            if (kept.Count == paths.Count) return true;
            return await _client.SetAsync(GoTweaksFunction.ProfileCustomGamePath, string.Join('|', kept));
        }
        finally { _pathLock.Release(); }
    }

    private static double? LeadingNumber(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(s, @"-?\d+(\.\d+)?");
        return m.Success && double.TryParse(m.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    private static int? Int(Dictionary<GoTweaksFunction, JsonElement> v, GoTweaksFunction f)
    {
        if (!v.TryGetValue(f, out var e)) return null;
        if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var i)) return i;
        if (e.ValueKind == JsonValueKind.Number) return (int)Math.Round(e.GetDouble());
        if (e.ValueKind == JsonValueKind.String && int.TryParse(e.GetString(), out var s)) return s;
        return null;
    }

    private static double? Dbl(Dictionary<GoTweaksFunction, JsonElement> v, GoTweaksFunction f)
    {
        if (!v.TryGetValue(f, out var e)) return null;
        if (e.ValueKind == JsonValueKind.Number) return e.GetDouble();
        if (e.ValueKind == JsonValueKind.String && double.TryParse(e.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) return d;
        return null;
    }

    private static bool? Bool(Dictionary<GoTweaksFunction, JsonElement> v, GoTweaksFunction f)
    {
        if (!v.TryGetValue(f, out var e)) return null;
        return e.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(e.GetString(), out var b) => b,
            _ => null,
        };
    }

    private static string? Str(Dictionary<GoTweaksFunction, JsonElement> v, GoTweaksFunction f)
        => v.TryGetValue(f, out var e) ? (e.ValueKind == JsonValueKind.String ? e.GetString() : e.ToString()) : null;

    public void Dispose() => _client.Dispose();
}
