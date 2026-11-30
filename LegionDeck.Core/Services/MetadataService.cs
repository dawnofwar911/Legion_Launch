using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace LegionDeck.Core.Services;

public class MetadataService
{
    private readonly string _coverCachePath;
    private readonly string _heroCachePath;
    private readonly string _descriptionCachePath;
    private readonly string _nameCachePath;
    private readonly string _typeCachePath;
    private readonly string _hiddenCachePath;
    private Dictionary<string, string> _coverCache = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _heroCache = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _descriptionCache = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _nameCache = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _typeCache = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, bool> _hiddenCache = new(StringComparer.OrdinalIgnoreCase);

    public MetadataService()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "Metadata");
        Directory.CreateDirectory(folder);
        _coverCachePath = Path.Combine(folder, "cover_cache.json");
        _heroCachePath = Path.Combine(folder, "hero_cache.json");
        _descriptionCachePath = Path.Combine(folder, "description_cache.json");
        _nameCachePath = Path.Combine(folder, "name_cache.json");
        _typeCachePath = Path.Combine(folder, "type_cache.json");
        _hiddenCachePath = Path.Combine(folder, "hidden_cache.json");
        LoadCaches();
        ClearGuessedCoversOnce(folder);
    }

    // Covers for non-Steam games came from SteamGridDB's first autocomplete hit, which could be
    // a different game. Drop those once so they're looked up again with exact matching
    // (Steam ids are numeric and use Steam's own art, so they're kept).
    private void ClearGuessedCoversOnce(string folder)
    {
        var marker = Path.Combine(folder, "covers_v5.marker");
        if (File.Exists(marker)) return;
        try
        {
            lock (_lock)
            {
                // v5 (30 Nov, evening): enrichment stripped "Assassin's Creed" from names, so Odyssey got Odyssey Reborn art.
                // v4 (30 Nov): covers now prefer Steam's official capsule and SteamGridDB's
                // official-style grids, so fan art (AC Odyssey, Lossless Scaling) is replaced.
                // v3: clear everything. v2 kept numeric ids assuming they were Steam, but Ubisoft
                // ids are numeric too, so Assassin's Creed Odyssey kept its wrong cover (29 Nov).
                _coverCache.Clear();
                _heroCache.Clear();
                File.WriteAllText(_coverCachePath, JsonSerializer.Serialize(_coverCache));
                File.WriteAllText(_heroCachePath, JsonSerializer.Serialize(_heroCache));
            }
            File.WriteAllText(marker, DateTime.UtcNow.ToString("o"));
        }
        catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
    }

    private void LoadCaches()
    {
        if (File.Exists(_coverCachePath))
        {
            try { var json = File.ReadAllText(_coverCachePath); var data = JsonSerializer.Deserialize<Dictionary<string, string>>(json); if (data != null) _coverCache = data; } catch (System.Exception __ex2) { LegionDeck.Core.Services.AppLog.Swallowed(__ex2); }
        }
        if (File.Exists(_heroCachePath))
        {
            try { var json = File.ReadAllText(_heroCachePath); var data = JsonSerializer.Deserialize<Dictionary<string, string>>(json); if (data != null) _heroCache = data; } catch (System.Exception __ex3) { LegionDeck.Core.Services.AppLog.Swallowed(__ex3); }
        }
        if (File.Exists(_descriptionCachePath))
        {
            try { var json = File.ReadAllText(_descriptionCachePath); var data = JsonSerializer.Deserialize<Dictionary<string, string>>(json); if (data != null) _descriptionCache = data; } catch (System.Exception __ex4) { LegionDeck.Core.Services.AppLog.Swallowed(__ex4); }
        }
        if (File.Exists(_nameCachePath))
        {
            try { var json = File.ReadAllText(_nameCachePath); var data = JsonSerializer.Deserialize<Dictionary<string, string>>(json); if (data != null) _nameCache = data; } catch (System.Exception __ex5) { LegionDeck.Core.Services.AppLog.Swallowed(__ex5); }
        }
        if (File.Exists(_typeCachePath))
        {
            try { var json = File.ReadAllText(_typeCachePath); var data = JsonSerializer.Deserialize<Dictionary<string, string>>(json); if (data != null) _typeCache = data; } catch (System.Exception __ex6) { LegionDeck.Core.Services.AppLog.Swallowed(__ex6); }
        }
        if (File.Exists(_hiddenCachePath))
        {
            try { var json = File.ReadAllText(_hiddenCachePath); var data = JsonSerializer.Deserialize<Dictionary<string, bool>>(json); if (data != null) _hiddenCache = data; } catch (System.Exception __ex7) { LegionDeck.Core.Services.AppLog.Swallowed(__ex7); }
        }
    }

    public void SaveCoverCache()
    {
        try { var json = JsonSerializer.Serialize(_coverCache, new JsonSerializerOptions { WriteIndented = true }); File.WriteAllText(_coverCachePath, json); } catch (System.Exception __ex8) { LegionDeck.Core.Services.AppLog.Swallowed(__ex8); }
    }
    public void SaveHeroCache()
    {
        try { var json = JsonSerializer.Serialize(_heroCache, new JsonSerializerOptions { WriteIndented = true }); File.WriteAllText(_heroCachePath, json); } catch (System.Exception __ex9) { LegionDeck.Core.Services.AppLog.Swallowed(__ex9); }
    }
    public void SaveDescriptionCache()
    {
        try { var json = JsonSerializer.Serialize(_descriptionCache, new JsonSerializerOptions { WriteIndented = true }); File.WriteAllText(_descriptionCachePath, json); } catch (System.Exception __ex10) { LegionDeck.Core.Services.AppLog.Swallowed(__ex10); }
    }
    public void SaveNameCache()
    {
        try { var json = JsonSerializer.Serialize(_nameCache, new JsonSerializerOptions { WriteIndented = true }); File.WriteAllText(_nameCachePath, json); } catch (System.Exception __ex11) { LegionDeck.Core.Services.AppLog.Swallowed(__ex11); }
    }
    public void SaveTypeCache()
    {
        try { var json = JsonSerializer.Serialize(_typeCache, new JsonSerializerOptions { WriteIndented = true }); File.WriteAllText(_typeCachePath, json); } catch (System.Exception __ex12) { LegionDeck.Core.Services.AppLog.Swallowed(__ex12); }
    }
    public void SaveHiddenCache()
    {
        try { var json = JsonSerializer.Serialize(_hiddenCache, new JsonSerializerOptions { WriteIndented = true }); File.WriteAllText(_hiddenCachePath, json); } catch (System.Exception __ex13) { LegionDeck.Core.Services.AppLog.Swallowed(__ex13); }
    }

    private readonly object _lock = new object();

    public string? GetCover(string gameId) { lock(_lock) { _coverCache.TryGetValue(gameId, out var url); return url; } }
    public void SetCover(string gameId, string url, bool save = true) { lock(_lock) { _coverCache[gameId] = url; if (save) SaveCoverCache(); } }
    public bool HasCover(string gameId) { lock(_lock) { return _coverCache.ContainsKey(gameId); } }

    public string? GetHero(string gameId) { lock(_lock) { _heroCache.TryGetValue(gameId, out var url); return url; } }
    public void SetHero(string gameId, string url, bool save = true) { lock(_lock) { _heroCache[gameId] = url; if (save) SaveHeroCache(); } }
    public bool HasHero(string gameId) { lock(_lock) { return _heroCache.ContainsKey(gameId); } }

    public string? GetDescription(string gameId) { lock(_lock) { _descriptionCache.TryGetValue(gameId, out var desc); return desc; } }
    public void SetDescription(string gameId, string desc, bool save = true) { lock(_lock) { _descriptionCache[gameId] = desc; if (save) SaveDescriptionCache(); } }
    public bool HasDescription(string gameId) { lock(_lock) { return _descriptionCache.ContainsKey(gameId); } }

    public string? GetName(string gameId) { lock(_lock) { _nameCache.TryGetValue(gameId, out var name); return name; } }
    public void SetName(string gameId, string name, bool save = true) { lock(_lock) { _nameCache[gameId] = name; if (save) SaveNameCache(); } }
    public bool HasName(string gameId) { lock(_lock) { return _nameCache.ContainsKey(gameId); } }

    public string? GetType(string gameId) { lock(_lock) { _typeCache.TryGetValue(gameId, out var type); return type; } }
    public void SetType(string gameId, string type, bool save = true) { lock(_lock) { _typeCache[gameId] = type; if (save) SaveTypeCache(); } }
    public bool HasType(string gameId) { lock(_lock) { return _typeCache.ContainsKey(gameId); } }

    public void SetHidden(string gameId, bool isHidden) { lock(_lock) { _hiddenCache[gameId] = isHidden; SaveHiddenCache(); } }
    public bool IsHidden(string gameId) { lock(_lock) { _hiddenCache.TryGetValue(gameId, out var isHidden); return isHidden; } }
}