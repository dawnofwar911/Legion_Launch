using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Diagnostics;
using Microsoft.Win32;
using System.Threading.Tasks;

namespace LegionDeck.Core.Services;

[SupportedOSPlatform("windows")]
public class LocalLibraryService
{
    private readonly List<ILauncherStrategy> _strategies;

    public LocalLibraryService()
    {
        _strategies = new List<ILauncherStrategy>
        {
            new SteamLauncherStrategy(),
            new XboxLauncherStrategy(),
            new EaLauncherStrategy(),
            new UbisoftLauncherStrategy(),
            new EpicLauncherStrategy(),
            new BattleNetLauncherStrategy()
        };
    }

    public class InstalledGame
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string InstallPath { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty; // Steam, Xbox, Ubisoft
        public string? LaunchUri { get; set; }
        public string? BackgroundImage { get; set; }
        public bool IsInstalled { get; set; } = true;
        public string? MainExecutable { get; set; }
        // Store-reported playtime (Steam today); LegionDeck's own tracking is PlayHistoryService.
        public int PlaytimeMinutes { get; set; }
        public DateTime? LastPlayedUtc { get; set; }

        public InstalledGame Clone() => (InstalledGame)MemberwiseClone();
    }

    public async Task LaunchGameAsync(InstalledGame game)
    {
        Log("!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!");
        Log($"!!! UNIQUE LAUNCH START: {game.Name} !!!");
        Log("!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!");
        
        if (game.IsInstalled) PlayHistoryService.Instance.RecordLaunch(game);

        var strategy = _strategies.FirstOrDefault(s => s.CanHandle(game.Source));
        if (strategy != null)
        {
            try 
            {
                Log($"[Launch] Using strategy {strategy.GetType().Name} for {game.Name} ({game.Source})");
                await strategy.LaunchAsync(game);
            }
            catch (Exception ex)
            {
                Log($"CRITICAL ERROR starting process for {game.Name}: {ex.Message}\n{ex.StackTrace}");
            }
        }
        else
        {
            Log($"Failed to handle {game.Name} ({game.Source}): No strategy found.");
        }
        await Task.CompletedTask;
    }

    /// <summary>
    /// Name key for matching the same game across a store's catalogue and the local install
    /// (device 29 Nov: Xbox games listed twice, installed and in the cloud, because the names
    /// differed by ™/®, punctuation or an edition/platform suffix).
    /// </summary>
    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var n = name.ToLowerInvariant().Replace("™", "").Replace("®", "").Replace("©", "").Replace("&", "and");
        foreach (var suffix in new[] { "for windows 10", "for windows", "windows 10 edition", "windows edition", "(windows)", "(pc)",
                                       "pc edition", "standard edition", "game preview", "(game preview)" })
        {
            var i = n.IndexOf(suffix, StringComparison.Ordinal);
            if (i > 0) n = n.Remove(i, suffix.Length);
        }
        var sb = new System.Text.StringBuilder(n.Length);
        foreach (var c in n) if (char.IsLetterOrDigit(c)) sb.Append(c);
        var key = sb.ToString();
        return key.EndsWith("pc") && key.Length > 4 ? key[..^2] : key;
    }

    public void UpdateInstallationStatus(List<InstalledGame> cloudGames, List<InstalledGame> localGames)
    {
        foreach (var cloudGame in cloudGames)
        {
            // Match by ID if possible, otherwise by name
            var cloudKey = NormalizeName(cloudGame.Name);
            var localMatch = localGames.FirstOrDefault(l => 
                (l.Source == cloudGame.Source && l.Id == cloudGame.Id) || 
                (l.Source == cloudGame.Source && NormalizeName(l.Name) == cloudKey));

            if (localMatch != null)
            {
                cloudGame.IsInstalled = true;
                cloudGame.InstallPath = localMatch.InstallPath;
                cloudGame.LaunchUri = localMatch.LaunchUri;
            }
            else
            {
                cloudGame.IsInstalled = false;
            }
        }
    }

    // Start-up asks for the installed list three times at once (library page, background sync,
    // game detection). Share one scan for a short window instead of hitting disk/registry 3x.
    private static readonly object _scanLock = new();
    private static Task<List<InstalledGame>>? _sharedScan;
    private static DateTime _sharedScanStarted;

    public Task<List<InstalledGame>> GetInstalledGamesAsync()
    {
        lock (_scanLock)
        {
            if (_sharedScan == null || (DateTime.UtcNow - _sharedScanStarted) > TimeSpan.FromSeconds(15) || _sharedScan.IsFaulted)
            {
                _sharedScanStarted = DateTime.UtcNow;
                _sharedScan = ScanInstalledGamesAsync();
            }
            var scan = _sharedScan;
            // Callers mutate the returned list/items, so give each one its own list.
            return scan.ContinueWith(t => t.Result.Select(g => g.Clone()).ToList(), TaskContinuationOptions.ExecuteSynchronously);
        }
    }

    private async Task<List<InstalledGame>> ScanInstalledGamesAsync()
    {
        return await Task.Run(() => GetInstalledGames());
    }

    public List<InstalledGame> GetInstalledGames()
    {
        var allGames = new List<InstalledGame>();
        try
        {
            Log("Starting Steam game scan");
            allGames.AddRange(GetInstalledSteamGames());
            Log($"Steam scan finished. Total games: {allGames.Count}");
        }
        catch (Exception ex)
        {
            Log($"Error scanning Steam games: {ex.Message}");
        }

        try
        {
            Log("Starting Ubisoft game scan");
            allGames.AddRange(GetInstalledUbisoftGames());
            Log($"Ubisoft scan finished. Total games so far: {allGames.Count}");
        }
        catch (Exception ex)
        {
            Log($"Error scanning Ubisoft games: {ex.Message}");
        }

        try
        {
            Log("Starting Epic game scan");
            allGames.AddRange(GetInstalledEpicGames());
            Log($"Epic scan finished. Total games so far: {allGames.Count}");
        }
        catch (Exception ex)
        {
            Log($"Error scanning Epic games: {ex.Message}");
        }

        try
        {
            Log("Starting EA game scan");
            allGames.AddRange(GetInstalledEaGames());
            Log($"EA scan finished. Total games so far: {allGames.Count}");
        }
        catch (Exception ex)
        {
            Log($"Error scanning EA games: {ex.Message}");
        }

        try
        {
            Log("Starting Xbox game scan");
            allGames.AddRange(GetInstalledXboxGames());
            Log($"Xbox scan finished. Total games so far: {allGames.Count}");
        }
        catch (Exception ex)
        {
            Log($"Error scanning Xbox games: {ex.Message}");
        }

        try
        {
            Log("Starting Battle.net game scan");
            allGames.AddRange(GetInstalledBattleNetGames());
            Log($"Battle.net scan finished. Total games so far: {allGames.Count}");
        }
        catch (Exception ex)
        {
            Log($"Error scanning Battle.net games: {ex.Message}");
        }
        
        return allGames;
    }

    public List<InstalledGame> GetInstalledBattleNetGames()
    {
        // Use the dedicated service logic (inlined here or delegated)
        // For now, I'll use the Registry logic directly to avoid circular deps if BattleNetLibraryService uses LocalLibraryService types
        var games = new List<InstalledGame>();
        var uninstallKey = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
        
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(uninstallKey);
            if (key != null)
            {
                foreach (var subKeyName in key.GetSubKeyNames())
                {
                    try
                    {
                        using var subKey = key.OpenSubKey(subKeyName);
                        if (subKey == null) continue;

                        var displayName = subKey.GetValue("DisplayName") as string;
                        var publisher = subKey.GetValue("Publisher") as string;
                        var installLocation = subKey.GetValue("InstallLocation") as string;
                        var uninstallString = subKey.GetValue("UninstallString") as string;

                        if (!string.IsNullOrEmpty(displayName) && 
                            (publisher == "Blizzard Entertainment" || (uninstallString != null && uninstallString.Contains("Battle.net"))))
                        {
                            if (displayName == "Battle.net") continue; 

                            string? productId = null;
                            if (!string.IsNullOrEmpty(uninstallString) && uninstallString.Contains("os-product-uninstall="))
                            {
                                var parts = uninstallString.Split(new[] { "os-product-uninstall=" }, StringSplitOptions.None);
                                if (parts.Length > 1)
                                {
                                    productId = parts[1].Split(' ')[0].Trim('"');
                                }
                            }

                            if (productId != null)
                            {
                                games.Add(new InstalledGame
                                {
                                    Id = productId,
                                    Name = displayName,
                                    Source = "Battle.net",
                                    InstallPath = installLocation ?? string.Empty,
                                    LaunchUri = $"battlenet://{productId}"
                                });
                            }
                        }
                    }
                    catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
                }
            }
        }
        catch (System.Exception __ex2) { LegionDeck.Core.Services.AppLog.Swallowed(__ex2); }
        return games;
    }

    public List<InstalledGame> GetInstalledXboxGames()
    {
        var games = new List<InstalledGame>();
        try
        {
            // Xbox games are usually in C:\XboxGames or C:\Program Files\WindowsApps
            // Scanning C:\XboxGames is easier and less permission-intensive
            string xboxGamesPath = @"C:\XboxGames";
            if (Directory.Exists(xboxGamesPath))
            {
                foreach (var gameDir in Directory.GetDirectories(xboxGamesPath))
                {
                    try
                    {
                        string configPath = Path.Combine(gameDir, "Content", "MicrosoftGame.config");
                        if (!File.Exists(configPath)) configPath = Path.Combine(gameDir, "MicrosoftGame.config");

                        if (File.Exists(configPath))
                        {
                            var xml = File.ReadAllText(configPath);
                            var storeIdMatch = System.Text.RegularExpressions.Regex.Match(xml, "<StoreId>(.*?)</StoreId>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            var nameMatch = System.Text.RegularExpressions.Regex.Match(xml, "DefaultDisplayName=\"(.*?)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            
                            // Look for <Executable Name="..." Id="..." />
                            // <Executable Name="..." Id="..." /> usually spans several lines, so match
                            // across newlines but stay inside the one element.
                            var exeIdMatch = System.Text.RegularExpressions.Regex.Match(xml, "<Executable\\b[^>]*?\\bId=\"([^\"]+)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);

                            if (storeIdMatch.Success)
                            {
                                string storeId = storeIdMatch.Groups[1].Value.Trim();
                                string name = nameMatch.Success ? nameMatch.Groups[1].Value : Path.GetFileName(gameDir);
                                string? exeId = exeIdMatch.Success ? exeIdMatch.Groups[1].Value : null;

                                string launchUri = !string.IsNullOrEmpty(exeId) 
                                    ? $"msgamelaunch://shortcutLaunch/?ProductId={storeId}&Exe={exeId}"
                                    : null!; // XboxLauncherStrategy falls back to the exe, then the Xbox app

                                if (!IsGameValid(name)) continue;

                                games.Add(new InstalledGame
                                {
                                    Id = storeId,
                                    Name = name,
                                    Source = "Xbox",
                                    InstallPath = gameDir,
                                    LaunchUri = launchUri
                                });
                            }
                        }
                    }
                    catch (System.Exception __ex3) { LegionDeck.Core.Services.AppLog.Swallowed(__ex3); }
                }
            }
        }
        catch (System.Exception __ex4) { LegionDeck.Core.Services.AppLog.Swallowed(__ex4); }
        return games;
    }

    public List<InstalledGame> GetInstalledEaGames()
    {
        var games = new List<InstalledGame>();
        var searchRoots = new[] { Registry.LocalMachine, Registry.CurrentUser };
        var registryPaths = new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" };

        foreach (var root in searchRoots)
        {
            foreach (var regPath in registryPaths)
            {
                try
                {
                    using var key = root.OpenSubKey(regPath);
                    if (key == null) continue;

                    foreach (var subKeyName in key.GetSubKeyNames())
                    {
                        try
                        {
                            using var subKey = key.OpenSubKey(subKeyName);
                            if (subKey == null) continue;

                            string? publisher = subKey.GetValue("Publisher") as string;
                            if (publisher != null && (publisher.Contains("Electronic Arts") || publisher.Contains("EA")))
                            {
                                string? name = subKey.GetValue("DisplayName") as string;
                                string? installDir = subKey.GetValue("InstallLocation") as string;
                                if (name != null && !string.IsNullOrEmpty(installDir))
                                {
                                    // Try to find ContentID in __Installer/installerdata.xml
                                    string installerXml = Path.Combine(installDir, "__Installer", "installerdata.xml");
                                    string? contentId = null;
                                    if (File.Exists(installerXml))
                                    {
                                        var xml = File.ReadAllText(installerXml);
                                        var match = System.Text.RegularExpressions.Regex.Match(xml, "<contentID>(.*?)</contentID>");
                                        if (match.Success) contentId = match.Groups[1].Value;
                                    }

                                    if (contentId != null && !games.Any(g => g.Id == contentId))
                                    {
                                        if (!IsGameValid(name)) continue;

                                        games.Add(new InstalledGame
                                        {
                                            Id = contentId,
                                            Name = name,
                                            Source = "EA",
                                            InstallPath = installDir,
                                            LaunchUri = $"origin2://game/launch/?offerIds={contentId}&title={Uri.EscapeDataString(name)}"
                                        });
                                    }
                                }
                            }
                        }
                        catch (System.Exception __ex5) { LegionDeck.Core.Services.AppLog.Swallowed(__ex5); }
                    }
                }
                catch (System.Exception __ex6) { LegionDeck.Core.Services.AppLog.Swallowed(__ex6); }
            }
        }
        return games;
    }

    public List<InstalledGame> GetInstalledUbisoftGames()
    {
        var games = new List<InstalledGame>();
        var nameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // 1. Build a map of InstallDir -> Friendly Name from the main Ubisoft key
        var ubisoftPaths = new[] { @"SOFTWARE\WOW6432Node\Ubisoft", @"SOFTWARE\Ubisoft" };
        foreach (var uPath in ubisoftPaths)
        {
            try
            {
                using var uKey = Registry.LocalMachine.OpenSubKey(uPath);
                if (uKey == null) continue;
                foreach (var subKeyName in uKey.GetSubKeyNames())
                {
                    if (subKeyName == "Launcher" || subKeyName == "Microsoft") continue;
                    using var subKey = uKey.OpenSubKey(subKeyName);
                    if (subKey == null) continue;
                    string? installDir = subKey.GetValue("InstallDir") as string;
                    if (!string.IsNullOrEmpty(installDir))
                    {
                        nameMap[installDir.TrimEnd('\\', '/')] = subKeyName;
                    }
                }
            }
            catch (System.Exception __ex7) { LegionDeck.Core.Services.AppLog.Swallowed(__ex7); }
        }

        // 2. Scan Launcher\Installs for IDs and match with names using the map
        var installPaths = new[] { @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs", @"SOFTWARE\Ubisoft\Launcher\Installs" };
        foreach (var keyPath in installPaths)
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(keyPath))
                {
                    if (key == null) continue;

                    foreach (var subKeyName in key.GetSubKeyNames())
                    {
                        using (var subKey = key.OpenSubKey(subKeyName))
                        {
                            if (subKey != null)
                            {
                                string? installDir = subKey.GetValue("InstallDir") as string;
                                if (string.IsNullOrEmpty(installDir)) continue;

                                string cleanInstallDir = installDir.TrimEnd('\\', '/');
                                string? name = null;

                                // Try to get name from our previously built map
                                if (nameMap.TryGetValue(cleanInstallDir, out var mappedName))
                                {
                                    name = mappedName;
                                }

                                // Fallbacks from current subkey
                                name ??= subKey.GetValue("Name") as string 
                                      ?? subKey.GetValue("DisplayName") as string
                                      ?? subKey.GetValue("GameName") as string;

                                if (string.IsNullOrEmpty(name))
                                {
                                    name = Path.GetDirectoryName(cleanInstallDir); // Try parent folder if it's 'games'
                                    name = Path.GetFileName(cleanInstallDir);
                                }

                                if (string.IsNullOrEmpty(name)) name = "Ubisoft Game " + subKeyName;

                                if (!games.Any(g => g.Id == subKeyName))
                                {
                                    if (!IsGameValid(name)) continue;

                                    Log($"[Ubisoft Scan] Found installed game: {name} (ID: {subKeyName})");
                                    games.Add(new InstalledGame
                                    {
                                        Id = subKeyName,
                                        Name = name,
                                        Source = "Ubisoft",
                                        InstallPath = installDir,
                                        LaunchUri = "uplay://launch/" + subKeyName + "/0"
                                    });
                                }
                            }
                        }
                    }
                }
            }
            catch (System.Exception __ex8) { LegionDeck.Core.Services.AppLog.Swallowed(__ex8); }
        }
        return games;
    }

    public List<InstalledGame> GetInstalledSteamGames()
    {
        var games = new List<InstalledGame>();
        string? steamPath = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (string.IsNullOrEmpty(steamPath)) return games;

        steamPath = steamPath.Replace("/", "\\");
        var steamAppsPath = Path.Combine(steamPath, "steamapps");

        if (Directory.Exists(steamAppsPath))
        {
            games.AddRange(ScanSteamDir(steamAppsPath));
        }

        var libraryFoldersVdf = Path.Combine(steamAppsPath, "libraryfolders.vdf");
        if (File.Exists(libraryFoldersVdf))
        {
            try
            {
                var lines = File.ReadAllLines(libraryFoldersVdf);
                foreach (var line in lines)
                {
                    if (line.Contains("\"path\""))
                    {
                        var parts = line.Split('"');
                        if (parts.Length >= 4)
                        {
                            var extraPath = parts[3].Replace("\\\\", "\\");
                            var extraSteamApps = Path.Combine(extraPath, "steamapps");
                            if (Directory.Exists(extraSteamApps) && extraSteamApps.ToLower() != steamAppsPath.ToLower())
                            {
                                games.AddRange(ScanSteamDir(extraSteamApps));
                            }
                        }
                    }
                }
            }
            catch (System.Exception __ex9) { LegionDeck.Core.Services.AppLog.Swallowed(__ex9); }
        }

        return games;
    }

    private List<InstalledGame> ScanSteamDir(string path)
    {
        var games = new List<InstalledGame>();
        if (!Directory.Exists(path)) return games;

        var manifestFiles = Directory.GetFiles(path, "appmanifest_*.acf");

        foreach (var file in manifestFiles)
        {
            try
            {
                var content = File.ReadAllLines(file);
                string? name = null;
                string? appId = null;
                string? installDirName = null;

                foreach (var line in content)
                {
                    if (line.Contains("\"name\"")) name = line.Split('"')[3];
                    if (line.Contains("\"appid\"")) appId = line.Split('"')[3];
                    if (line.Contains("\"installdir\"")) installDirName = line.Split('"')[3];
                }

                if (name != null && appId != null && appId != "228980") 
                {
                    if (!IsGameValid(name)) continue;

                    string fullInstallPath = Path.Combine(path, "common", installDirName ?? name);
                    
                    games.Add(new InstalledGame
                    {
                        Id = appId,
                        Name = name,
                        Source = "Steam",
                        InstallPath = fullInstallPath,
                        LaunchUri = $"steam://run/{appId}",
                        MainExecutable = FindMainExecutable(fullInstallPath)
                    });
                }
            }
            catch (System.Exception __ex10) { LegionDeck.Core.Services.AppLog.Swallowed(__ex10); }
        }
        return games;
    }

    private string? FindMainExecutable(string path)
    {
        if (!Directory.Exists(path)) return null;
        try
        {
            // Heuristic: The largest EXE in the root or common subfolders is usually the game.
            var files = Directory.GetFiles(path, "*.exe", SearchOption.AllDirectories)
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.Length)
                .ToList();

            // Filter out common launcher/redist/crash reporter names
            var filtered = files.Where(f => 
                !f.Name.Contains("launcher", StringComparison.OrdinalIgnoreCase) && 
                !f.Name.Contains("crash", StringComparison.OrdinalIgnoreCase) &&
                !f.Name.Contains("unity", StringComparison.OrdinalIgnoreCase) &&
                !f.Name.Contains("unins", StringComparison.OrdinalIgnoreCase) &&
                !f.Name.Contains("setup", StringComparison.OrdinalIgnoreCase) &&
                !f.Name.Contains("redist", StringComparison.OrdinalIgnoreCase)).ToList();

            return filtered.FirstOrDefault()?.Name;
        }
        catch { return null; }
    }

    public List<InstalledGame> GetInstalledEpicGames()
    {
        var games = new List<InstalledGame>();
        try
        {
            string manifestPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (Directory.Exists(manifestPath))
            {
                foreach (var file in Directory.GetFiles(manifestPath, "*.item"))
                {
                    try
                    {
                        var content = File.ReadAllText(file);
                        using var doc = System.Text.Json.JsonDocument.Parse(content);
                        var root = doc.RootElement;
                        string? name = root.GetProperty("DisplayName").GetString();
                        string? appId = root.GetProperty("AppName").GetString();
                        if (name != null && appId != null)
                        {
                            if (!IsGameValid(name)) continue;

                            games.Add(new InstalledGame
                            {
                                Id = appId,
                                Name = name,
                                Source = "Epic",
                                LaunchUri = $"com.epicgames.launcher://apps/{appId}?action=launch&silent=true"
                            });
                        }
                    }
                    catch (System.Exception __ex11) { LegionDeck.Core.Services.AppLog.Swallowed(__ex11); }
                }
            }
        }
        catch (System.Exception __ex12) { LegionDeck.Core.Services.AppLog.Swallowed(__ex12); }
        return games;
    }

    private bool IsGameValid(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        var lower = name.ToLower();
        return !lower.Contains("soundtrack") && 
               !lower.Contains(" ost") && 
               !lower.Contains("skin") &&
               !lower.Contains("dlc") &&
               !lower.Contains("bonus content") &&
               !lower.Contains("server") &&
               !lower.Contains("tool");
    }

    public static void Log(string message)
    {
        try
        {
            var logMessage = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [Core.LibraryService] {message}";
            Console.WriteLine(logMessage);
            System.Diagnostics.Debug.WriteLine(logMessage);
            
            var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck");
            Directory.CreateDirectory(logDir);
            var path = Path.Combine(logDir, "startup.log");
            File.AppendAllText(path, logMessage + "\n");
        }
        catch (System.Exception __ex13) { LegionDeck.Core.Services.AppLog.Swallowed(__ex13); }
    }
}
