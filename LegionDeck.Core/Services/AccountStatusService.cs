using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace LegionDeck.Core.Services;

/// <summary>
/// One-line status per store for Settings > Accounts: signed in / needs sign-in / not set up,
/// plus how many games were last synced and when. Cheap: reads files only, no network.
/// </summary>
public static class AccountStatusService
{
    public record Status(string Store, string State, string Detail);

    private static readonly (string Store, string CacheName, string[] Files)[] Stores =
    {
        ("Steam", "Steam", new[] { "steam_cookies.json" }),
        ("Xbox", "Xbox", new[] { "xbox_live_tokens.json" }),
        ("Ubisoft", "Ubisoft", new[] { "ubisoft_cookies.json" }),
        ("EA", "EA", new[] { "ea_token.txt" }),
        ("Epic", "Epic", new[] { "epic_tokens.json" }),
        ("Battle.net", "Battle.net", new[] { "battlenet_cookies.json" }),
    };

    public static IReadOnlyList<Status> GetAll(ConfigService config)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck");
        var list = new List<Status>();
        foreach (var (store, cacheName, files) in Stores)
        {
            bool hasSession = Array.Exists(files, f => File.Exists(Path.Combine(root, "AuthTokens", f)));
            // Steam's library only needs the API key + SteamID, not a web sign-in.
            if (store == "Steam" && !hasSession && !string.IsNullOrEmpty(config.GetApiKey("STEAM")))
                hasSession = true;

            LibraryUpdateService.LastErrors.TryGetValue(store, out var error);
            string state = error != null ? "Needs sign-in" : hasSession ? "Signed in" : "Not set up";

            string detail = "";
            var cache = Path.Combine(root, "Cache", $"{cacheName.ToLower()}_library.json");
            if (File.Exists(cache))
            {
                int count = 0;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(cache));
                    if (doc.RootElement.ValueKind == JsonValueKind.Array) count = doc.RootElement.GetArrayLength();
                }
                catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
                detail = $"{count} games · synced {File.GetLastWriteTime(cache):d MMM HH:mm}";
            }
            list.Add(new Status(store, state, detail));
        }
        return list;
    }
}
