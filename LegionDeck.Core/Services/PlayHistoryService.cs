using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace LegionDeck.Core.Services;

/// <summary>
/// Remembers what you've played (launched from LegionDeck or detected running) and for how
/// long, for the Home page's "Continue playing" and "Recently played".
/// Stored in %LOCALAPPDATA%\LegionDeck\Cache\play_history.json.
/// </summary>
public sealed class PlayHistoryService
{
    public static PlayHistoryService Instance { get; } = new();

    public sealed class Entry
    {
        public LocalLibraryService.InstalledGame Game { get; set; } = new();
        public DateTime LastPlayedUtc { get; set; }
        public double TotalSeconds { get; set; }
        public int Launches { get; set; }
    }

    private readonly object _lock = new();
    private readonly string _path;
    private readonly Dictionary<string, Entry> _entries;
    private readonly Dictionary<string, DateTime> _running = new();

    public event Action? Changed;

    private PlayHistoryService()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "Cache");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "play_history.json");
        try
        {
            _entries = File.Exists(_path)
                ? JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(_path)) ?? new()
                : new();
        }
        catch { _entries = new(); }
    }

    private static string Key(LocalLibraryService.InstalledGame g) => $"{g.Source}|{g.Id}";

    /// <summary>Called when LegionDeck launches a game.</summary>
    public void RecordLaunch(LocalLibraryService.InstalledGame game)
    {
        lock (_lock)
        {
            var e = Get(game);
            e.LastPlayedUtc = DateTime.UtcNow;
            e.Launches++;
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Called when a game's process is detected starting (however it was launched).</summary>
    public void RecordStarted(LocalLibraryService.InstalledGame game)
    {
        lock (_lock)
        {
            var e = Get(game);
            e.LastPlayedUtc = DateTime.UtcNow;
            _running[Key(game)] = DateTime.UtcNow;
            Save();
        }
        Changed?.Invoke();
    }

    public void RecordStopped(LocalLibraryService.InstalledGame game)
    {
        lock (_lock)
        {
            var key = Key(game);
            if (_running.Remove(key, out var started))
            {
                var e = Get(game);
                e.TotalSeconds += Math.Max(0, (DateTime.UtcNow - started).TotalSeconds);
                e.LastPlayedUtc = DateTime.UtcNow;
                Save();
            }
        }
        Changed?.Invoke();
    }

    public bool IsRunning(LocalLibraryService.InstalledGame game)
    {
        lock (_lock) return _running.ContainsKey(Key(game));
    }

    /// <summary>Most recently played first.</summary>
    public List<Entry> GetRecent(int count)
    {
        lock (_lock)
            return _entries.Values.OrderByDescending(e => e.LastPlayedUtc).Take(count)
                .Select(e => new Entry { Game = e.Game.Clone(), LastPlayedUtc = e.LastPlayedUtc, TotalSeconds = e.TotalSeconds, Launches = e.Launches })
                .ToList();
    }

    private Entry Get(LocalLibraryService.InstalledGame game)
    {
        var key = Key(game);
        if (!_entries.TryGetValue(key, out var e))
            _entries[key] = e = new Entry();
        e.Game = game.Clone(); // keep the latest details (name, art, launch URI)
        return e;
    }

    private void Save()
    {
        try { File.WriteAllText(_path, JsonSerializer.Serialize(_entries, new JsonSerializerOptions { WriteIndented = true })); }
        catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
    }
}
