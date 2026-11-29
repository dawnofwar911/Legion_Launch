using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace LegionDeck.Core.Services;

public class GameProfile
{
    public int PowerMode { get; set; } = 2; // 1=Quiet, 2=Balanced, 3=Performance
    public string? Resolution { get; set; } // e.g. "1280,800"
    public int? RefreshRate { get; set; } // e.g. 60
}

public class AppConfig
{
    public Dictionary<string, string> ApiKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, GameProfile> GameProfiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int DefaultPowerMode { get; set; } = 2;
    public bool StartFullscreen { get; set; } = true;
    // Manual subscription answers (service -> status); missing or "Auto" = auto-detect.
    public Dictionary<string, string> SubscriptionOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class ConfigService
{
    private readonly string _configFilePath;
    // One config object per process. Each page used to load its own copy and save the whole
    // file, so one page's save silently undid another's (e.g. settings vs. SteamID).
    private static AppConfig? _shared;
    private static readonly object _sync = new();
    private AppConfig _config => _shared!;

    public ConfigService()
    {
        var configFolderPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "Config");
        Directory.CreateDirectory(configFolderPath);
        _configFilePath = Path.Combine(configFolderPath, "app_config.json");
        LoadConfig();
    }

    private void LoadConfig()
    {
        lock (_sync)
        {
            if (_shared != null) return;
            AppConfig? loaded = null;
            if (File.Exists(_configFilePath))
            {
                try { loaded = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(_configFilePath)); }
                catch (Exception ex) { Console.WriteLine($"[Warning] Failed to load config: {ex.Message}"); }
            }
            _shared = loaded ?? new AppConfig();
            _shared.ApiKeys ??= new(StringComparer.OrdinalIgnoreCase);
            _shared.GameProfiles ??= new(StringComparer.OrdinalIgnoreCase);
            _shared.SubscriptionOverrides ??= new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SaveConfig()
    {
        try
        {
            lock (_sync)
            {
                var json = JsonSerializer.Serialize(_config, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_configFilePath, json);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Error] Failed to save config: {ex.Message}");
        }
    }

    // API keys are stored DPAPI-encrypted like sign-in tokens. Plaintext keys from older
    // builds are still read, and re-saved encrypted the first time they're read.
    public void SetApiKey(string service, string key)
    {
        _config.ApiKeys[service] = string.IsNullOrEmpty(key) ? key : SecureTokenStore.Protect(key);
        SaveConfig();
    }

    public string? GetApiKey(string service)
    {
        if (!_config.ApiKeys.TryGetValue(service, out var stored) || string.IsNullOrEmpty(stored)) return stored;
        try
        {
            var (plain, legacy) = SecureTokenStore.Unprotect(stored);
            if (legacy) SetApiKey(service, plain);
            return plain;
        }
        catch { return null; }
    }

    public bool StartFullscreen
    {
        get => _config.StartFullscreen;
        set { _config.StartFullscreen = value; SaveConfig(); }
    }

    public string? GetSubscriptionOverride(string service)
        => _config.SubscriptionOverrides.TryGetValue(service, out var v) && v != "Auto" ? v : null;

    public void SetSubscriptionOverride(string service, string value)
    {
        _config.SubscriptionOverrides[service] = value;
        SaveConfig();
    }

    /// <summary>The user's manual answer if they gave one, else what was detected.</summary>
    public (string Status, bool Manual) ResolveSubscription(string service, string detected)
        => GetSubscriptionOverride(service) is string manual ? (manual, true) : (detected, false);

    public GameProfile GetProfile(string gameId)
    {
        if (_config.GameProfiles.TryGetValue(gameId, out var profile))
            return profile;
        return new GameProfile();
    }

    public void SetProfile(string gameId, GameProfile profile)
    {
        _config.GameProfiles[gameId] = profile;
        SaveConfig();
    }

    public int DefaultPowerMode 
    { 
        get => _config.DefaultPowerMode;
        set { _config.DefaultPowerMode = value; SaveConfig(); }
    }
}
