using System;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LegionDeck.Core.Services;

/// <summary>
/// Finds the user's SteamID64 without needing a live web sign-in, so the Steam library sync
/// (API key + SteamID) keeps working when steam_cookies.json is missing or expired.
/// Order: saved cookies, remembered value in config, the running/last Steam client user.
/// </summary>
public static class SteamIdResolver
{
    private const long SteamId64Base = 76561197960265728L;
    private const string ConfigKey = "STEAM_ID";

    public static long Resolve(ConfigService config, string? cookieFilePath)
    {
        long id = FromCookies(cookieFilePath);
        if (id == 0 && long.TryParse(config.GetApiKey(ConfigKey), out var saved)) id = saved;
        if (id == 0) id = FromSteamClient();

        if (id > SteamId64Base && config.GetApiKey(ConfigKey) != id.ToString())
            config.SetApiKey(ConfigKey, id.ToString());
        return id > SteamId64Base ? id : 0;
    }

    private static long FromCookies(string? path)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return 0;
            using var doc = JsonDocument.Parse(SecureTokenStore.ReadAllText(path));
            foreach (var cookie in doc.RootElement.EnumerateArray())
            {
                if (cookie.TryGetProperty("Name", out var n) && n.GetString() == "steamLoginSecure")
                {
                    var v = cookie.GetProperty("Value").GetString() ?? "";
                    var idPart = v.Split(new[] { "%7C", "|" }, StringSplitOptions.None)[0];
                    return long.TryParse(idPart, out var id) ? id : 0;
                }
            }
        }
        catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
        return 0;
    }

    private static long FromSteamClient()
    {
        if (!OperatingSystem.IsWindows()) return 0;
        try
        {
            // Signed-in user of the running client (32-bit account id).
            using (var ap = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess"))
            {
                if (ap?.GetValue("ActiveUser") is int accountId && accountId > 0)
                    return SteamId64Base + (uint)accountId;
            }

            // Otherwise the most recent account in loginusers.vdf.
            using var steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var steamPath = steam?.GetValue("SteamPath") as string;
            if (string.IsNullOrEmpty(steamPath)) return 0;
            var vdf = Path.Combine(steamPath.Replace('/', '\\'), "config", "loginusers.vdf");
            if (!File.Exists(vdf)) return 0;

            var text = File.ReadAllText(vdf);
            long first = 0;
            foreach (Match m in Regex.Matches(text, "\"(7656\\d{13})\"\\s*\\{(.*?)\\}", RegexOptions.Singleline))
            {
                var id = long.Parse(m.Groups[1].Value);
                if (first == 0) first = id;
                if (Regex.IsMatch(m.Groups[2].Value, "\"(MostRecent|mostrecent)\"\\s*\"1\"")) return id;
            }
            return first;
        }
        catch { return 0; }
    }
}
