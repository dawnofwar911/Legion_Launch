using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LegionDeck.Core.Services;

/// <summary>
/// "Sign out" for each store: deletes LegionDeck's saved tokens/cookies for it and clears the
/// store's cookies and site storage (localStorage, IndexedDB…) from the WebView2 profile it
/// signs in with, leaving other stores in a shared profile alone.
/// </summary>
public static class StoreSignOut
{
    private record StoreInfo(string ProfileFolder, string[] Files, string[] Origins, string[] CookieDomains);

    private static readonly Dictionary<string, StoreInfo> Stores = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Steam"] = new("WebView2", new[] { "steam_cookies.json" },
            new[] { "https://store.steampowered.com", "https://steamcommunity.com", "https://login.steampowered.com", "https://help.steampowered.com", "https://checkout.steampowered.com" },
            new[] { "steampowered.com", "steamcommunity.com" }),
        ["EA"] = new("WebView2", new[] { "ea_token.txt", "ea_cookies.json" },
            new[] { "https://www.ea.com", "https://ea.com", "https://accounts.ea.com", "https://signin.ea.com", "https://service-aggregation-layer.juno.ea.com" },
            new[] { "ea.com" }),
        ["Ubisoft"] = new("WebView2", new[] { "ubisoft_cookies.json", "ubisoft_status.txt" },
            new[] { "https://www.ubisoft.com", "https://ubisoft.com", "https://store.ubisoft.com", "https://connect.ubisoft.com", "https://account.ubisoft.com",
                    "https://public-ubiservices.ubi.com", "https://ubiservices.ubi.com", "https://uss.ecom.ubi.com" },
            new[] { "ubisoft.com", "ubi.com" }),
        ["Epic"] = new("WebView2_Epic", new[] { "epic_tokens.json" },
            new[] { "https://www.epicgames.com", "https://epicgames.com", "https://store.epicgames.com", "https://launcher.store.epicgames.com" },
            new[] { "epicgames.com" }),
        ["Battle.net"] = new("WebView2_BNet", new[] { "battlenet_cookies.json" },
            new[] { "https://account.battle.net", "https://eu.account.battle.net", "https://us.account.battle.net", "https://oauth.battle.net", "https://eu.battle.net", "https://battle.net" },
            new[] { "battle.net", "blizzard.com" }),
        ["Xbox"] = new("WebView2_Xbox", new[] { "xbox_live_tokens.json", "xbox_cookies.json" },
            new[] { "https://login.live.com", "https://login.microsoftonline.com", "https://account.microsoft.com", "https://www.xbox.com", "https://account.xbox.com" },
            new[] { "live.com", "microsoftonline.com", "microsoft.com", "xbox.com" }),
    };

    public static IEnumerable<string> Names => Stores.Keys;

    public static Task SignOutAsync(string store)
    {
        if (!Stores.TryGetValue(store, out var info)) return Task.CompletedTask;
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck");

        foreach (var f in info.Files)
        {
            try { var p = Path.Combine(root, "AuthTokens", f); if (File.Exists(p)) File.Delete(p); } catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
        }

        var tcs = new TaskCompletionSource<bool>();
        var thread = new Thread(() =>
        {
            try
            {
                var form = new Form { ShowInTaskbar = false, Opacity = 0, Width = 1, Height = 1, FormBorderStyle = FormBorderStyle.None };
                var web = new WebView2();
                form.Controls.Add(web);
                form.Load += async (_, _) =>
                {
                    try
                    {
                        var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(root, info.ProfileFolder));
                        await web.EnsureCoreWebView2Async(env);
                        foreach (var origin in info.Origins)
                        {
                            try
                            {
                                await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin",
                                    JsonSerializer.Serialize(new { origin, storageTypes = "all" }));
                            }
                            catch (Exception ex) { Log($"{store}: clearing {origin} failed: {ex.Message}"); }
                        }
                        var cm = web.CoreWebView2.CookieManager;
                        int deleted = 0;
                        foreach (var c in await cm.GetCookiesAsync(null))
                        {
                            if (info.CookieDomains.Any(d => c.Domain.TrimStart('.').EndsWith(d, StringComparison.OrdinalIgnoreCase)))
                            { cm.DeleteCookie(c); deleted++; }
                        }
                        Log($"Signed out of {store}: cleared {info.Origins.Length} sites and {deleted} cookie(s), removed saved sign-in files.");
                    }
                    catch (Exception ex) { Log($"{store}: sign-out failed: {ex.Message}"); }
                    finally { tcs.TrySetResult(true); form.Close(); }
                };
                Application.Run(form);
            }
            catch (Exception ex) { Log($"{store}: sign-out thread failed: {ex.Message}"); tcs.TrySetResult(false); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private static void Log(string message)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [SignOut] {message}\n");
        }
        catch (System.Exception __ex2) { LegionDeck.Core.Services.AppLog.Swallowed(__ex2); }
    }
}
