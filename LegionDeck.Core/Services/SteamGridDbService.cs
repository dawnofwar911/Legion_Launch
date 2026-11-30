using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;
using System.Text.Json.Serialization;
using System.Linq;

namespace LegionDeck.Core.Services;

public class SteamGridDbService
{
    private readonly HttpClient _httpClient;
    private readonly ConfigService _configService;
    private string? _apiKey;
    private const string DirectUrl = "https://www.steamgriddb.com/api/v2/";
    // Your own key (Settings) goes straight to SteamGridDB; otherwise use LegionDeck's proxy.
    private string BaseUrl { get { EnsureApiKey(); return string.IsNullOrEmpty(_apiKey) ? LegionDeckProxy.Sgdb : DirectUrl; } }

    public SteamGridDbService(ConfigService configService)
    {
        _configService = configService;
        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.Add("User-Agent", "LegionDeck/1.0");
    }

    private void EnsureApiKey()
    {
        _apiKey ??= _configService.GetApiKey("SGDB");
    }

    public class SgdbResponse<T>
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }
        [JsonPropertyName("data")]
        public T? Data { get; set; }
    }

    public class SgdbImage
    {
        [JsonPropertyName("url")]
        public string? Url { get; set; }
        [JsonPropertyName("thumb")]
        public string? Thumb { get; set; }
        [JsonPropertyName("score")]
        public int Score { get; set; }
    }

    public class SgdbGame
    {
        [JsonPropertyName("id")]
        public int Id { get; set; }
        [JsonPropertyName("name")]
        public string? Name { get; set; }
    }

    private void Log(string message)
    {
        try
        {
            var path = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
            System.IO.File.AppendAllText(path, $"{System.DateTime.Now:yyyy-MM-dd HH:mm:ss} - [SGDB] {message}\n");
        }
        catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
    }

    public async Task<int?> SearchGameIdAsync(string gameName)
    {
        EnsureApiKey();

        var url = $"{BaseUrl}search/autocomplete/{Uri.EscapeDataString(gameName)}";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrEmpty(_apiKey)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode) 
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                Log($"Search failed for '{{gameName}}'. Status: {response.StatusCode}. Content: {errorContent}");
                return null;
            }

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<SgdbResponse<List<SgdbGame>>>(json);

            if (result?.Success == true && result.Data != null && result.Data.Any())
            {
                // Autocomplete's first hit isn't always the game (device 29 Nov: "Assassin's
                // Creed Odyssey" got the cover of "Odyssey Reborn"). Prefer an exact name match
                // (ignoring case, ™/®, punctuation), then one that starts with the full name;
                // otherwise don't guess.
                var wanted = LocalLibraryService.NormalizeName(gameName);
                var best = result.Data.FirstOrDefault(g => LocalLibraryService.NormalizeName(g.Name) == wanted)
                        ?? result.Data.FirstOrDefault(g => LocalLibraryService.NormalizeName(g.Name).StartsWith(wanted) && wanted.Length >= 4);
                if (best == null)
                {
                    Log($"No confident SteamGridDB match for '{gameName}' (top hit: '{result.Data.First().Name}'); skipping.");
                    return null;
                }
                var id = best.Id;
                Log($"Found ID {id} for game '{gameName}'");
                return id;
            }
            else
            {
                Log($"No results found for '{{gameName}}'");
            }
        }
        catch (Exception ex)
        {
            Log($"Search Error for '{{gameName}}': {ex.Message}");
        }
        return null;
    }

    // Highest-scored grid, but official-looking art first: SteamGridDB's "alternate" style is box art,
    // while the default list can rank fan art top (device 30 Nov: a pixel-art map for AC Odyssey,
    // a pattern for Lossless Scaling). Animated, humour and NSFW grids are never used.
    private const string GridFilter = "&types=static&nsfw=false&humor=false";

    public async Task<string?> GetVerticalCoverByGameIdAsync(int gameId)
    {
        EnsureApiKey();
        var path = $"grids/game/{gameId}?dimensions=600x900,342x482,660x930";
        return await GetBestGridAsync(path + "&styles=alternate" + GridFilter, $"ID {gameId}")
            ?? await GetBestGridAsync(path + GridFilter, $"ID {gameId}");
    }

    public async Task<string?> GetVerticalCoverAsync(int steamAppId)
    {
        EnsureApiKey();
        // Steam's own library capsule is the game's real cover; use it when the game has one.
        var official = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{steamAppId}/library_600x900_2x.jpg";
        try
        {
            using var head = new HttpRequestMessage(HttpMethod.Head, official);
            using var resp = await _httpClient.SendAsync(head);
            if (resp.IsSuccessStatusCode) { Log($"Using Steam capsule for SteamAppId {steamAppId}"); return official; }
        }
        catch (Exception ex) { Log($"Steam capsule check failed for {steamAppId}: {ex.Message}"); }

        var path = $"grids/steam/{steamAppId}?dimensions=600x900,342x482,660x930";
        return await GetBestGridAsync(path + "&styles=alternate" + GridFilter, $"SteamAppId {steamAppId}")
            ?? await GetBestGridAsync(path + GridFilter, $"SteamAppId {steamAppId}");
    }

    private async Task<string?> GetBestGridAsync(string pathAndQuery, string what)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}{pathAndQuery}");
            if (!string.IsNullOrEmpty(_apiKey)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                Log($"GetGrid failed for {what}. Status: {response.StatusCode}. Content: {await response.Content.ReadAsStringAsync()}");
                return null;
            }
            var result = JsonSerializer.Deserialize<SgdbResponse<List<SgdbImage>>>(await response.Content.ReadAsStringAsync());
            var url = result?.Success == true ? result.Data?.OrderByDescending(x => x.Score).FirstOrDefault()?.Url : null;
            Log(url != null ? $"Found cover for {what}: {url}" : $"No cover found for {what} ({pathAndQuery})");
            return url;
        }
        catch (Exception ex) { Log($"GetGrid Error for {what}: {ex.Message}"); return null; }
    }

    public async Task<string?> GetHeroImageByGameIdAsync(int gameId)
    {
        EnsureApiKey();

        var url = $"{BaseUrl}heroes/game/{gameId}";
        
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrEmpty(_apiKey)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode) 
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                Log($"GetHero failed for ID {gameId}. Status: {response.StatusCode}. Content: {errorContent}");
                return null;
            }

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<SgdbResponse<List<SgdbImage>>>(json);

            if (result?.Success == true && result.Data != null && result.Data.Any())
            {
                var urlResult = result.Data.OrderByDescending(x => x.Score).FirstOrDefault()?.Url;
                Log($"Found hero for ID {gameId}: {urlResult}");
                return urlResult;
            }
            else
            {
                Log($"No hero found for ID {gameId}");
            }
        }
        catch (Exception ex)
        {
            Log($"GetHero Error for ID {gameId}: {ex.Message}");
        }

        return null;
    }

    public async Task<string?> GetHeroImageAsync(int steamAppId)
    {
        EnsureApiKey();

        var url = $"{BaseUrl}heroes/steam/{steamAppId}";
        
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrEmpty(_apiKey)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode) 
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                Log($"GetHero failed for SteamAppId {steamAppId}. Status: {response.StatusCode}. Content: {errorContent}");
                return null;
            }

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<SgdbResponse<List<SgdbImage>>>(json);

            if (result?.Success == true && result.Data != null && result.Data.Any())
            {
                var urlResult = result.Data.OrderByDescending(x => x.Score).FirstOrDefault()?.Url;
                Log($"Found hero for SteamAppId {steamAppId}: {urlResult}");
                return urlResult;
            }
            else
            {
                Log($"No hero found for SteamAppId {steamAppId}");
            }
        }
        catch (Exception ex)
        {
            Log($"GetHero Error for SteamAppId {steamAppId}: {ex.Message}");
        }

        return null;
    }
}