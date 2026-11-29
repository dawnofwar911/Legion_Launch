using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Net.Http;
using System.Text;

namespace LegionDeck.Core.Services;

public class XboxDataService
{
    public XboxDataService()
    {
    }

    private void Log(string message)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [XboxDataService] {message}\n");
        }
        catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
    }

    public async Task<string> GetGamePassSubscriptionDetailsAsync()
    {
        var authService = new XboxAuthService();
        var auth = await authService.GetXstsTokenAsync();

        if (string.IsNullOrEmpty(auth.AuthHeader))
        {
            return "Not signed in";
        }

        try
        {
            using var client = new HttpClient();
            client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
            client.DefaultRequestHeaders.Add("x-xbl-contract-version", "2");
            client.DefaultRequestHeaders.Add("Authorization", auth.AuthHeader);
            client.DefaultRequestHeaders.Add("Accept-Language", "en-GB");

            // 1. Try the core profile settings API
            // These specific settings are known to return subscription-related strings
            var profileUrl = $"https://profile.xboxlive.com/users/xuid({auth.Xuid})/profile/settings?settings=AccountTier,TenureLevel,GameDisplayName,AppDisplayName,AppDisplayPicRaw"; 
            var response = await client.GetAsync(profileUrl);
            var json = await response.Content.ReadAsStringAsync();

            Log($"Profile API Check. Length: {json.Length}");

            // Scrutinize the JSON for ANY subscription indicators
            if (json.Contains("Ultimate", StringComparison.OrdinalIgnoreCase)) return "Xbox Game Pass Ultimate";
            if (json.Contains("PC", StringComparison.OrdinalIgnoreCase) && json.Contains("GamePass", StringComparison.OrdinalIgnoreCase)) return "PC Game Pass";
            
            // The old fallback scraped xbox.com's Gold page, which is public marketing text full
            // of "Ultimate", so it reported Ultimate for anyone signed in. Without a real
            // subscription API, say we don't know rather than guess.
            // Microsoft only exposes real Game Pass status to authorised publishers. The best
            // consumer signal is privilege 214 (Game Pass premium content) in the XSTS token.
            var prv = (XboxAuthService.LastPrivileges ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Log($"Game Pass check: privileges = {string.Join(",", prv)}");
            if (prv.Contains("214")) return "Xbox Game Pass";
            return "None";
            Log("Subscription detection yielded 'None' after all checks.");
            return "None";
        }
        catch (Exception ex)
        {
            Log($"Subscription Check Exception: {ex.Message}");
            return "Error";
        }
    }
}
