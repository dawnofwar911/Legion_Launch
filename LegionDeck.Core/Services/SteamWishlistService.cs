using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using System.Text.Json;
using LegionDeck.Core.Models;
using System.Net;
using System;
using System.Linq; 
using System.IO;

namespace LegionDeck.Core.Services;

public class SteamWishlistService
{

    private readonly ConfigService? App_Config;

    public SteamWishlistService(ConfigService? config = null)
    {
        App_Config = config;
    }


    private void Log(string message)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [SteamWishlistService] {message}\n");
        }
        catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
    }

    public async Task<List<SteamWishlistItem>> GetWishlistAsync(string? specificSteamIdOrName = null)
    {
        var wishlist = new List<SteamWishlistItem>();
        string requestUrl = string.Empty;
        var authTokensPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "AuthTokens");
        var steamCookieFilePath = Path.Combine(authTokensPath, "steam_cookies.json");
        
        // Steam's public wishlist API first: it needs only the SteamID, not a store session, so it
        // stays current when the store cookies lapse (device 30 Nov: the wishlist was stale and
        // still had games bought since). Falls back to the signed-in dynamicstore below.
        var steamId = SteamIdResolver.Resolve(App_Config ?? new ConfigService(), steamCookieFilePath);
        if (steamId > 0)
        {
            try
            {
                var api = $"https://api.steampowered.com/IWishlistService/GetWishlist/v1/?steamid={steamId}";
                using var resp = await AppHttp.Client.GetAsync(api);
                if (resp.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                    if (doc.RootElement.TryGetProperty("response", out var r) && r.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var it in arr.EnumerateArray())
                        {
                            if (!it.TryGetProperty("appid", out var a) || !a.TryGetInt32(out var appId)) continue;
                            wishlist.Add(new SteamWishlistItem
                            {
                                AppId = appId,
                                Name = $"AppID {appId}",
                                Priority = it.TryGetProperty("priority", out var pr) && pr.TryGetInt32(out var pv) ? pv : 0,
                                Added = it.TryGetProperty("date_added", out var da) && da.TryGetInt32(out var dv) ? dv : 0,
                            });
                        }
                    }
                    Log($"Public wishlist API returned {wishlist.Count} items.");
                    if (wishlist.Count > 0) return wishlist;
                    Log("Public wishlist API returned nothing (wishlist private or empty); trying the store session.");
                }
                else Log($"Public wishlist API failed: HTTP {(int)resp.StatusCode}");
            }
            catch (Exception ex) { Log($"Public wishlist API failed: {ex.Message}"); }
        }

        var userDataUrl = "https://store.steampowered.com/dynamicstore/userdata/";
        Log($"Attempting to fetch wishlist IDs from: {userDataUrl}");
        
        var (userDataContent, userDataFinalUrl) = await SteamAuthService.FetchProtectedPageAsync(userDataUrl, steamCookieFilePath); 
        string processedResponse = userDataContent;

        // --- Try fetching from Dynamic Store UserData first (Reliable for AppIDs, no Profile ID needed) ---
        try 
        {
            if (userDataContent.Contains("login_btn_signin") || userDataContent.Contains("global_login_btn"))
            {
                Log("Dynamic Store returned login page HTML.");
                throw new UnauthorizedAccessException("Steam session expired or invalid.");
            }
            else if (processedResponse.Contains("<pre"))
            {
                var preStart = processedResponse.IndexOf(">") + 1;
                var preEnd = processedResponse.LastIndexOf("<");
                if (preStart > 0 && preEnd > preStart)
                {
                    processedResponse = processedResponse.Substring(preStart, preEnd - preStart);
                }
            } 
            else if (!processedResponse.Trim().StartsWith("{") && !processedResponse.Trim().StartsWith("["))
            {
                Log($"Dynamic Store returned unexpected non-JSON/non-HTML content. Start: {processedResponse.Substring(0, Math.Min(processedResponse.Length, 100))}");
            }
            else // It looks like JSON, try to parse
            {
                using var doc = JsonDocument.Parse(processedResponse);
                if (doc.RootElement.TryGetProperty("rgWishlist", out var rgWishlist))
                {
                    Log("Successfully retrieved wishlist IDs from Dynamic Store.");
                    // Steam can leave owned games on the wishlist (device 30 Nov: Kingdom Come:
                    // Deliverance, owned on Steam). Drop anything in rgOwnedApps.
                    var ownedIds = new HashSet<int>();
                    if (doc.RootElement.TryGetProperty("rgOwnedApps", out var ownedEl) && ownedEl.ValueKind == JsonValueKind.Array)
                        foreach (var o in ownedEl.EnumerateArray()) if (o.TryGetInt32(out var oid)) ownedIds.Add(oid);
                    var skipped = new List<int>();
                    foreach (var id in rgWishlist.EnumerateArray())
                    {
                        var appId = id.GetInt32();
                        if (ownedIds.Contains(appId)) { skipped.Add(appId); continue; }
                        wishlist.Add(new SteamWishlistItem 
                        { 
                            AppId = appId, 
                            Name = $"AppID {appId}" 
                        });
                    }

                    if (skipped.Count > 0) AppLog.Write("wishlist", $"Skipped {skipped.Count} owned app(s) still on the Steam wishlist: {string.Join(", ", skipped)}");

                    if (wishlist.Count == 0 && skipped.Count == 0)
                    {
                        // Check if it looks like a guest session (empty owned apps usually means guest)
                        if (doc.RootElement.TryGetProperty("rgOwnedApps", out var rgOwnedApps) && 
                            rgOwnedApps.GetArrayLength() == 0)
                        {
                            Log("rgWishlist AND rgOwnedApps are empty. Assuming guest session (expired).");
                            throw new UnauthorizedAccessException("Steam session appears to be Guest/Expired.");
                        }

                        Log("rgWishlist array was empty.");
                        Log($"Full processed response snippet: {processedResponse.Substring(0, Math.Min(processedResponse.Length, 500))}");
                    }
                }
                else
                {
                     Log("JSON parsed but 'rgWishlist' property missing.");
                     Log($"Full processed response snippet: {processedResponse.Substring(0, Math.Min(processedResponse.Length, 500))}");
                }
            }

            if (wishlist.Count > 0)
            {
                Log($"Found {wishlist.Count} items via Dynamic Store API.");
                return wishlist; 
            }
        }
        catch (UnauthorizedAccessException) { throw; }
        catch (Exception ex)
        {
            Log($"Dynamic Store fetch failed: {ex.Message}");
            Log($"Response content snippet: {userDataContent.Substring(0, Math.Min(userDataContent.Length, 500))}");
        }
        
        return wishlist;
    }

    public record AppInfo(string? Name, bool ComingSoon, string ReleaseDate, string? SteamPrice);

    public async Task<string?> GetAppDetailsAsync(int appId) => (await GetAppInfoAsync(appId))?.Name;

    /// <summary>Name, release status and UK Steam price from the public store API.</summary>
    public async Task<AppInfo?> GetAppInfoAsync(int appId)
    {
        using var httpClient = new HttpClient();
        var url = $"https://store.steampowered.com/api/appdetails/?appids={appId}&cc=gb&l=en";
        try
        {
            using var doc = JsonDocument.Parse(await httpClient.GetStringAsync(url));
            if (doc.RootElement.TryGetProperty(appId.ToString(), out var app) &&
                app.TryGetProperty("success", out var ok) && ok.GetBoolean() &&
                app.TryGetProperty("data", out var data))
            {
                var name = data.TryGetProperty("name", out var n) ? n.GetString() : null;
                bool soon = false; string date = "";
                if (data.TryGetProperty("release_date", out var rd))
                {
                    soon = rd.TryGetProperty("coming_soon", out var cs) && cs.ValueKind == JsonValueKind.True;
                    date = rd.TryGetProperty("date", out var d) ? d.GetString() ?? "" : "";
                }
                string? price = null;
                if (data.TryGetProperty("price_overview", out var po) && po.TryGetProperty("final_formatted", out var ff))
                    price = ff.GetString();
                else if (data.TryGetProperty("is_free", out var free) && free.ValueKind == JsonValueKind.True)
                    price = "Free";
                return new AppInfo(name, soon, date, price);
            }
        }
        catch (Exception ex)
        {
            AppLog.Write("wishlist", $"Steam appdetails failed for {appId}: {ex.Message}");
        }
        return null;
    }

    private class SimpleWishlistItem 
    {
        public int appid { get; set; }
        public int priority { get; set; }
        public int added { get; set; }
    }
}
