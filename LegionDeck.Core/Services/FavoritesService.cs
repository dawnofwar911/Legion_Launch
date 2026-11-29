using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace LegionDeck.Core.Services;

/// <summary>Favourite games ("Source:Id"), saved in Cache/favorites.json.</summary>
public class FavoritesService
{
    public static FavoritesService Instance { get; } = new();
    private readonly string _path;
    private readonly HashSet<string> _set;
    private readonly object _lock = new();

    private FavoritesService()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "Cache");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "favorites.json");
        try { _set = File.Exists(_path) ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(_path)) ?? new() : new(); }
        catch { _set = new(); }
    }

    private static string Key(string source, string id) => $"{source}:{id}";

    public bool IsFavorite(string source, string id) { lock (_lock) return _set.Contains(Key(source, id)); }

    public bool Toggle(string source, string id)
    {
        lock (_lock)
        {
            var k = Key(source, id);
            bool now = !_set.Remove(k);
            if (now) _set.Add(k);
            try { File.WriteAllText(_path, JsonSerializer.Serialize(_set)); } catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
            return now;
        }
    }
}
