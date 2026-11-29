using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Linq;
using System.IO;

namespace LegionDeck.Core.Services;

public class EaDataService
{
    private const string GraphQlUrl = "https://service-aggregation-layer.juno.ea.com/graphql";
    private readonly HttpClient _httpClient;
    private readonly string _eaCookieFilePath;

    public EaDataService()
    {
        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        var authTokensPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "AuthTokens");
        _eaCookieFilePath = Path.Combine(authTokensPath, "ea_cookies.json");
    }

    public class EaOffer
    {
        public string OfferId { get; set; } = "";
        public string ContentId { get; set; } = "";
        public string DisplayName { get; set; } = "";
    }

    public async Task<List<EaOffer>> GetVaultOffersAsync()
    {
        var results = new List<EaOffer>();
        var token = await GetAuthTokenAsync();
        if (string.IsNullOrEmpty(token)) { Log("[Juno] No EA token saved. Sign in via Settings > Login to EA."); return results; }

        string? nextCursor = "0"; 
        int limit = 40; 
        int safetyCounter = 0;
        bool refreshedOnce = false;

        Log("[Juno] Starting Exhaustive Paginated Scan...");

        while (!string.IsNullOrEmpty(nextCursor) && safetyCounter < 25)
        {
            safetyCounter++;
            // Full query text: EA retired the persisted-query hash we used
            // (HTTP 400 PersistedQueryNotFound, 28 Nov 2026).
            var query = "query { me { ownedGameProducts(storefronts: [EA, STEAM, EPIC], locale: \"DEFAULT\", " +
                        $"paging: {{limit: {limit}, next: \"{nextCursor}\"}}, productFound: true, downloadableOnly: false, " +
                        "entitlementEnabled: true, platforms: [PC]) { next items { originOfferId product { name baseItem { gameType } } } } } }";
            var uri = $"{GraphQlUrl}?query={Uri.EscapeDataString(query)}";

            try {
                var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                var response = await _httpClient.SendAsync(request);
                var json = await response.Content.ReadAsStringAsync();

                // An expired token can come back as HTTP 401/403 with an empty or non-JSON body,
                // which used to hit the JSON parse, get swallowed, and report "0 games" silently.
                bool authFailed = response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden
                                  || json.Contains("UNAUTHENTICATED") || json.Contains("UNAUTHORIZED");
                if (authFailed) {
                    if (refreshedOnce) { Log("[Juno] Still unauthorised after refresh. EA needs signing in again (Settings > Login to EA)."); break; }
                    Log($"[Juno] Token rejected (HTTP {(int)response.StatusCode}). Refreshing...");
                    refreshedOnce = true;
                    var authService = new EaAuthService();
                    if (await authService.RefreshTokenAsync()) { token = await GetAuthTokenAsync(); safetyCounter--; continue; }
                    Log("[Juno] Token refresh failed. EA needs signing in again (Settings > Login to EA).");
                    break;
                }
                if (!response.IsSuccessStatusCode || !json.TrimStart().StartsWith("{")) {
                    Log($"[Juno] Unexpected response (HTTP {(int)response.StatusCode}): {Truncate(json, 300)}");
                    break;
                }

                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("data", out var data) && 
                    data.TryGetProperty("me", out var me) && 
                    me.TryGetProperty("ownedGameProducts", out var owned))
                {
                    var items = owned.GetProperty("items");
                    int count = 0;
                    foreach (var item in items.EnumerateArray()) {
                        if (item.ValueKind == JsonValueKind.Null) continue;
                        string offerId = item.GetProperty("originOfferId").GetString() ?? "";
                        string displayName = item.TryGetProperty("product", out var p) && p.ValueKind != JsonValueKind.Null ? (p.GetProperty("name").GetString() ?? "") : "";
                        if (!string.IsNullOrEmpty(offerId) && !results.Any(r => r.OfferId == offerId)) {
                            results.Add(new EaOffer { OfferId = offerId, DisplayName = displayName });
                            count++;
                        }
                    }
                    
                    var receivedNext = owned.TryGetProperty("next", out var nxt) ? nxt.GetString() : null;
                    Log($"[Juno] Page {safetyCounter}: Found {count} items. Next Cursor: {receivedNext ?? "NULL"}. Total unique: {results.Count}");
                    
                    if (string.IsNullOrEmpty(receivedNext) || receivedNext == "0" || receivedNext == nextCursor)
                        nextCursor = null;
                    else 
                        nextCursor = receivedNext;
                }
                else
                {
                    // e.g. GraphQL "PersistedQueryNotFound" when EA changes the query hash.
                    Log($"[Juno] No ownedGameProducts in response: {Truncate(json, 300)}");
                    nextCursor = null;
                }
            } catch (Exception ex) { Log($"[Juno] Request failed: {ex.Message}"); nextCursor = null; }
        }

        Log($"[Juno] Exhaustive Scan Complete. Final count: {results.Count}");
        return results;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s.Substring(0, max) + "...";

    public async Task<EaOffer?> ResolveOfferAsync(string slug)
    {
        var result = await ResolveOfferInternalAsync(slug);
        if (result != null) return result;

        var simpleSlug = new string(slug.Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray()).Replace("--", "-");
        if (simpleSlug != slug)
        {
            result = await ResolveOfferInternalAsync(simpleSlug);
            if (result != null) return result;
        }
        return null;
    }

    private async Task<EaOffer?> ResolveOfferInternalAsync(string slug)
    {
        var token = await GetAuthTokenAsync();
        if (string.IsNullOrEmpty(token)) return null;

        var variables = new { locale = "en", subscriptionLevel = "PREMIUM", gameId = slug, overrideCountryCode = "GB" };
        var extensions = new { persistedQuery = new { version = 1, sha256Hash = "1b08dff7328b969bfefc4ee05b3eeeb6980552ede8b857b0c46c471edd12d14b" } };
        var uri = $"{GraphQlUrl}?operationName=GameOffers&variables={Uri.EscapeDataString(JsonSerializer.Serialize(variables))}&extensions={Uri.EscapeDataString(JsonSerializer.Serialize(extensions))}";

        try {
            var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await _httpClient.SendAsync(request);
            var json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("data", out var data) && data.TryGetProperty("game", out var game) && game.ValueKind != JsonValueKind.Null) {
                // First try to get the most specific ID (the one Juno itself returns for the game)
                string fallbackId = game.TryGetProperty("id", out var gid) ? (gid.GetString() ?? "") : "";

                if (game.TryGetProperty("eaPlayProOffer", out var pro) && pro.ValueKind != JsonValueKind.Null) return ParseOffer(pro);
                if (game.TryGetProperty("eaPlayOffer", out var std) && std.ValueKind != JsonValueKind.Null) return ParseOffer(std);
                if (game.TryGetProperty("offers", out var offers) && offers.ValueKind == JsonValueKind.Array && offers.GetArrayLength() > 0) return ParseOffer(offers[0]);
                
                // Final Fallback: Return the base game ID if no specific subscription offer was found
                if (!string.IsNullOrEmpty(fallbackId)) {
                    return new EaOffer { OfferId = fallbackId, DisplayName = slug };
                }
            }
        } catch { } 
        return null;
    }

    private EaOffer? ParseOffer(JsonElement offer) {
        var res = new EaOffer { OfferId = offer.TryGetProperty("id", out var oid) ? (oid.GetString() ?? "") : "", DisplayName = offer.TryGetProperty("name", out var dn) ? (dn.GetString() ?? "") : "" };
        if (offer.TryGetProperty("legacyOffer", out var legacy)) res.ContentId = legacy.TryGetProperty("contentId", out var cid) ? (cid.GetString() ?? "") : "";
        return string.IsNullOrEmpty(res.OfferId) ? null : res;
    }

    public async Task<List<EaOffer>> ResolveBatchOffersAsync(IEnumerable<string> offerIds)
    {
        var results = new List<EaOffer>();
        foreach (var id in offerIds.Distinct()) {
            var res = await ResolveCatalogOfferOnlyAsync(id);
            if (res != null) results.Add(res);
        }
        return results;
    }

    private async Task<EaOffer?> ResolveCatalogOfferOnlyAsync(string offerId)
    {
        var token = await GetAuthTokenAsync();
        var requestBody = new { query = "query getLegacyCatalogDefs($offerIds: [String!]!, $locale: Locale) { legacyOffers(offerIds: $offerIds, locale: $locale) { offerId: id contentId displayName } }", operationName = "getLegacyCatalogDefs", variables = new { locale = "DEFAULT", offerIds = new[] { offerId } } };
        try {
            var request = new HttpRequestMessage(HttpMethod.Post, GraphQlUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var content = new ByteArrayContent(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(requestBody)));
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            request.Content = content;
            var response = await _httpClient.SendAsync(request);
            var json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var legacyOffers = doc.RootElement.GetProperty("data").GetProperty("legacyOffers");
            if (legacyOffers.GetArrayLength() > 0) {
                var o = legacyOffers[0];
                return new EaOffer { OfferId = o.GetProperty("offerId").GetString() ?? "", ContentId = o.GetProperty("contentId").GetString() ?? "", DisplayName = o.GetProperty("displayName").GetString() ?? "" };
            }
        } catch { } 
        return null;
    }

    /// <summary>
    /// Reads the account's EA Play subscription from Juno. This was hard-coded to "EA Play Pro",
    /// so the Subscriptions page always claimed Pro (device report, 28 Nov 2026).
    /// </summary>
    public async Task<string> GetEaPlaySubscriptionDetailsAsync()
    {
        var token = await GetAuthTokenAsync();
        if (string.IsNullOrEmpty(token)) return "Not signed in";

        const string query = "query{me{subscriptions{level status end type platform}}}";
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var request = new HttpRequestMessage(HttpMethod.Get, $"{GraphQlUrl}?query={Uri.EscapeDataString(query)}");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                var response = await _httpClient.SendAsync(request);
                var json = await response.Content.ReadAsStringAsync();

                if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden || json.Contains("UNAUTHENTICATED"))
                {
                    if (attempt == 0 && await new EaAuthService().RefreshTokenAsync()) { token = await GetAuthTokenAsync(); continue; }
                    return "Not signed in";
                }

                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
                    !data.TryGetProperty("me", out var me) || !me.TryGetProperty("subscriptions", out var subs) || subs.ValueKind != JsonValueKind.Array)
                {
                    Log($"[Subscriptions] Unexpected response: {Truncate(json, 300)}");
                    return "Unknown";
                }

                string? best = null;
                foreach (var sub in subs.EnumerateArray())
                {
                    string P(string name) => sub.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                    var status = P("status"); var level = P("level").ToLowerInvariant(); var end = P("end");
                    Log($"[Subscriptions] EA subscription: level={level} status={status} end={end} type={P("type")} platform={P("platform")}");

                    // Device 29 Nov: "ACTIVE" alone wasn't enough (reported EA Play when Alex had none),
                    // so also require an end date that hasn't passed, and ignore anything not exactly active.
                    if (!status.Equals("ACTIVE", StringComparison.OrdinalIgnoreCase)) continue;
                    // Device 29 Nov: the only ACTIVE entry had end=1970-01-01 (no real term, type
                    // UNKNOWN) and was counted as EA Play. Require a real end date still to come.
                    var m = System.Text.RegularExpressions.Regex.Match(end, @"(\d{4})-(\d{2})-(\d{2})");
                    if (!m.Success) continue;
                    var endDate = new DateTime(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
                    if (endDate.Year < 2000 || endDate.Date < DateTime.UtcNow.Date) continue;
                    if (level == "premium") return "EA Play Pro";
                    best = "EA Play";
                }
                return best ?? "None";
            }
            catch (Exception ex)
            {
                Log($"[Subscriptions] EA check failed: {ex.Message}");
                return "Unknown";
            }
        }
        return "Unknown";
    }

    public async Task<string?> GetAuthTokenAsync()
    {
        var tokenPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "AuthTokens", "ea_token.txt");
        if (File.Exists(tokenPath)) return await SecureTokenStore.ReadAllTextAsync(tokenPath);
        return null;
    }

    private void Log(string message) {
        try {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [EaDataService] {message}\n");
        } catch {{ }} 
    }
}