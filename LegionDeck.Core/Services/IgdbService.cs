using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;

namespace LegionDeck.Core.Services;

public class IgdbService
{
    private readonly ConfigService _configService;
    private readonly HttpClient _httpClient;
    private string? _accessToken;
    private DateTime _tokenExpiry;

    public IgdbService(ConfigService configService)
    {
        _configService = configService;
        _httpClient = new HttpClient();
    }

    private class IgdbAuthResponse
    {
        [JsonPropertyName("access_token")]
        public string AccessToken { get; set; } = string.Empty;
        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; set; }
    }

    private class IgdbGame
    {
        [JsonPropertyName("id")]
        public int Id { get; set; }
        [JsonPropertyName("summary")]
        public string? Summary { get; set; }
        [JsonPropertyName("name")]
        public string? Name { get; set; }
    }

    private async Task EnsureTokenAsync()
    {
        if (!string.IsNullOrEmpty(_accessToken) && DateTime.UtcNow < _tokenExpiry) return;

        var clientId = _configService.GetApiKey("IGDB_CLIENT_ID");
        var clientSecret = _configService.GetApiKey("IGDB_CLIENT_SECRET");

        if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(clientSecret))
        {
            return;
        }

        var url = $"https://id.twitch.tv/oauth2/token?client_id={clientId}&client_secret={clientSecret}&grant_type=client_credentials";
        try
        {
            var response = await _httpClient.PostAsync(url, null);
            if (response.IsSuccessStatusCode)
            {
                var auth = await response.Content.ReadFromJsonAsync<IgdbAuthResponse>();
                if (auth != null)
                {
                    _accessToken = auth.AccessToken;
                    _tokenExpiry = DateTime.UtcNow.AddSeconds(auth.ExpiresIn - 60);
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"IGDB Auth Error: {ex.Message}");
        }
    }

    public record GameDetails(string? Summary, string? Developer, string? Publisher, int? Year,
        System.Collections.Generic.List<string> Genres, int? Rating, System.Collections.Generic.List<string> Screenshots);

    /// <summary>
    /// Summary, developer/publisher, year, genres, rating and screenshot URLs for a game from
    /// IGDB (own credentials or the LegionDeck proxy). Prefers an exact name match.
    /// </summary>
    public async Task<GameDetails?> GetGameDetailsAsync(string gameName)
    {
        await EnsureTokenAsync();
        var clientId = _configService.GetApiKey("IGDB_CLIENT_ID");
        HttpRequestMessage request;
        if (!string.IsNullOrEmpty(_accessToken) && !string.IsNullOrEmpty(clientId))
        {
            request = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/games");
            request.Headers.Add("Client-ID", clientId);
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _accessToken);
        }
        else request = new HttpRequestMessage(HttpMethod.Post, LegionDeckProxy.Igdb + "games");

        var sanitized = gameName.Replace("\"", "").Replace("'", "");
        request.Content = new StringContent($"fields name,summary,first_release_date,genres.name,involved_companies.company.name,involved_companies.developer,involved_companies.publisher,total_rating,screenshots.image_id; search \"{sanitized}\"; limit 5;");
        try
        {
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0) return null;

            string Norm(string? n) => new string((n ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
            var games = doc.RootElement.EnumerateArray().ToList();
            var g = games.FirstOrDefault(x => x.TryGetProperty("name", out var n) && Norm(n.GetString()) == Norm(gameName));
            if (g.ValueKind == System.Text.Json.JsonValueKind.Undefined) g = games[0];

            string? dev = null, pub = null;
            if (g.TryGetProperty("involved_companies", out var ics))
                foreach (var ic in ics.EnumerateArray())
                {
                    var name = ic.TryGetProperty("company", out var c) && c.TryGetProperty("name", out var cn) ? cn.GetString() : null;
                    if (dev == null && ic.TryGetProperty("developer", out var d) && d.GetBoolean()) dev = name;
                    if (pub == null && ic.TryGetProperty("publisher", out var p) && p.GetBoolean()) pub = name;
                }
            var genres = g.TryGetProperty("genres", out var gs) ? gs.EnumerateArray().Select(x => x.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "").Where(x => x != "").ToList() : new System.Collections.Generic.List<string>();
            var shots = g.TryGetProperty("screenshots", out var ss) ? ss.EnumerateArray().Select(x => x.TryGetProperty("image_id", out var id) ? $"https://images.igdb.com/igdb/image/upload/t_screenshot_big/{id.GetString()}.jpg" : "").Where(x => x != "").Take(8).ToList() : new System.Collections.Generic.List<string>();
            int? year = g.TryGetProperty("first_release_date", out var rd) ? DateTimeOffset.FromUnixTimeSeconds(rd.GetInt64()).Year : null;
            int? rating = g.TryGetProperty("total_rating", out var tr) ? (int)Math.Round(tr.GetDouble()) : null;
            var summary = g.TryGetProperty("summary", out var sm) ? sm.GetString() : null;
            return new GameDetails(summary, dev, pub, year, genres, rating, shots);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"IGDB Details Error: {ex.Message}");
            return null;
        }
    }

    public async Task<string?> GetGameDescriptionAsync(string gameName)
    {
        await EnsureTokenAsync();
        var clientId = _configService.GetApiKey("IGDB_CLIENT_ID");

        // Your own Twitch/IGDB credentials (Settings) go straight to IGDB; otherwise use
        // LegionDeck's proxy, which holds the credentials and does the token exchange.
        HttpRequestMessage request;
        if (!string.IsNullOrEmpty(_accessToken) && !string.IsNullOrEmpty(clientId))
        {
            request = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/games");
            request.Headers.Add("Client-ID", clientId);
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _accessToken);
        }
        else
        {
            request = new HttpRequestMessage(HttpMethod.Post, LegionDeckProxy.Igdb + "games");
        }

        // Search for the game and get the summary
        var sanitizedName = gameName.Replace("\"", "").Replace("'", ""); 
        var query = $"fields name, summary; search \"{sanitizedName}\"; limit 1;";
        request.Content = new StringContent(query);

        try
        {
            var response = await _httpClient.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                var games = await response.Content.ReadFromJsonAsync<List<IgdbGame>>();
                if (games != null && games.Any())
                {
                    return games.First().Summary;
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"IGDB Fetch Error: {ex.Message}");
        }

        return null;
    }
}
