using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Text.Json;
using System.Collections.Generic;

namespace LegionDeck.Core.Services;

public class UbisoftAuthService : IAuthService
{
    private readonly ConfigService? _configService;

    public UbisoftAuthService(ConfigService? configService = null)
    {
        _configService = configService;
    }

    public void ClearCookies()
    {
        try
        {
            var authTokensPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "AuthTokens");
            var cookiePath = Path.Combine(authTokensPath, "ubisoft_cookies.json");
            if (File.Exists(cookiePath)) File.Delete(cookiePath);
        }
        catch { }
    }

    /// <summary>
    /// Signs out of Ubisoft inside LegionDeck: deletes the saved cookies/status and clears
    /// Ubisoft's cookies from the shared WebView2 profile, so the next Login shows the sign-in
    /// page instead of closing straight away (device 29 Nov: couldn't switch/re-enter).
    /// </summary>
    private static void LogStatic(string message)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [UbisoftAuth] {message}\n");
        }
        catch { }
    }

    public Task SignOutAsync()
    {
        var authTokensPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "AuthTokens");
        foreach (var f in new[] { "ubisoft_cookies.json", "ubisoft_status.txt" })
        {
            try { var p = Path.Combine(authTokensPath, f); if (File.Exists(p)) File.Delete(p); } catch { }
        }

        var tcs = new TaskCompletionSource<bool>();
        var thread = new Thread(() =>
        {
            try
            {
                var form = new Form { ShowInTaskbar = false, Opacity = 0, Width = 1, Height = 1 };
                var web = new WebView2();
                form.Controls.Add(web);
                form.Load += async (_, _) =>
                {
                    try
                    {
                        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "WebView2");
                        var env = await CoreWebView2Environment.CreateAsync(null, folder);
                        await web.EnsureCoreWebView2Async(env);
                        // Cookies alone weren't enough (device 29 Nov: still signed in after Sign out):
                        // Ubisoft Connect keeps its session in site storage too. Clear everything for
                        // Ubisoft's origins only, so EA/Steam sign-ins in the shared profile survive.
                        var origins = new[] { "https://www.ubisoft.com", "https://ubisoft.com", "https://store.ubisoft.com",
                            "https://connect.ubisoft.com", "https://account.ubisoft.com", "https://public-ubiservices.ubi.com",
                            "https://ubiservices.ubi.com", "https://uss.ecom.ubi.com" };
                        foreach (var origin in origins)
                        {
                            try
                            {
                                await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin",
                                    JsonSerializer.Serialize(new { origin, storageTypes = "all" }));
                            }
                            catch (Exception ex) { LogStatic($"Clear storage for {origin} failed: {ex.Message}"); }
                        }
                        var cm = web.CoreWebView2.CookieManager;
                        int deleted = 0;
                        foreach (var c in await cm.GetCookiesAsync(null))
                        {
                            if (c.Domain.Contains("ubisoft.com", StringComparison.OrdinalIgnoreCase) || c.Domain.Contains("ubi.com", StringComparison.OrdinalIgnoreCase))
                            { cm.DeleteCookie(c); deleted++; }
                        }
                        LogStatic($"Signed out of Ubisoft: cleared site data for {origins.Length} origins and {deleted} cookie(s).");
                    }
                    catch { }
                    finally { tcs.TrySetResult(true); form.Close(); }
                };
                Application.Run(form);
            }
            catch { tcs.TrySetResult(false); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    public Task<string?> LoginAsync()
    {
        var tcs = new TaskCompletionSource<string?>();

        var thread = new Thread(() =>
        {
            try
            {
                Application.SetHighDpiMode(HighDpiMode.SystemAware);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                var form = new UbisoftLoginForm(tcs);
                Application.Run(form);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        return tcs.Task;
    }
}

public class UbisoftLoginForm : Form
{
    private readonly TaskCompletionSource<string?> _tcs;
    private WebView2 _webView;
    private bool _hasScrapedSuccessfully = false;

    public UbisoftLoginForm(TaskCompletionSource<string?> tcs)
    {
        _tcs = tcs;
        this.Text = "Ubisoft Login - LegionDeck";
        this.Width = 1280;
        this.Height = 900;
        this.StartPosition = FormStartPosition.CenterScreen;

        _webView = new WebView2();
        _webView.Dock = DockStyle.Fill;
        this.Controls.Add(_webView);

        this.Load += UbisoftLoginForm_Load;
        this.FormClosing += UbisoftLoginForm_FormClosing;
    }





    // Ubisoft retired store.ubisoft.com/uk/my-account (HTTP 410/404 on 29 Nov 2026); account and
    // subscription management now lives on www.ubisoft.com. Signed-out users are redirected to
    // connect.ubisoft.com to log in.
    // (29 Nov follow-up: /account/subscriptions 404s too. /account itself loads; the page reads
    // subscriptions from uss.ecom.ubi.com, which we now call directly with the page's ticket.)
    internal const string SubscriptionsUrl = "https://www.ubisoft.com/en-gb/account";

    // Session the account page uses for Ubisoft's APIs, captured from its own requests.
    private string? _ubiTicket;
    private string? _ubiSessionId;
    private string? _ubiUserId;
    private const string AccountAppId = "74e71609-1ddf-47da-9073-71ac3aa8c90c";

    private void CaptureUbiSession(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            var h = e.Request.Headers;
            if (h.Contains("Authorization"))
            {
                var auth = h.GetHeader("Authorization");
                if (auth.StartsWith("Ubi_v1 t=", StringComparison.OrdinalIgnoreCase) && _ubiTicket == null)
                {
                    _ubiTicket = auth.Substring("Ubi_v1 t=".Length);
                    Log("Captured Ubisoft session ticket from the account page.");
                }
            }
            if (h.Contains("Ubi-SessionId") && _ubiSessionId == null) _ubiSessionId = h.GetHeader("Ubi-SessionId");
            // The account app calls e.g. /v3/users/<id> or /v1/profiles/<id>; the ticket itself
            // didn't decode to a user id on device (29 Nov), so take it from those URLs.
            if (_ubiUserId == null)
            {
                var m = System.Text.RegularExpressions.Regex.Match(e.Request.Uri,
                    @"(?:users|profiles|userId=|ubisoftAccountId(?:%20eq%20|=)%27?)/?([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})");
                if (m.Success) { _ubiUserId = m.Groups[1].Value; Log("Captured Ubisoft account id from the account page."); }
            }
        }
        catch { }
    }

    // Ubisoft tickets are dot-separated base64url segments; the payload JSON carries "uid".
    private static string? UserIdFromTicket(string ticket)
    {
        foreach (var part in ticket.Split('.'))
        {
            try
            {
                var b64 = part.Replace('-', '+').Replace('_', '/');
                b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
                var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("uid", out var uid)) return uid.GetString();
            }
            catch { }
        }
        return null;
    }

    /// <summary>Reads Ubisoft+ status from Ubisoft's subscription service (USS). Null if unavailable.</summary>
    private async Task<string?> GetStatusFromUssAsync()
    {
        if (_ubiTicket == null) { Log("No Ubisoft ticket captured; falling back to page text."); return null; }
        var userId = _ubiUserId ?? UserIdFromTicket(_ubiTicket);
        if (userId == null) { Log("Couldn't read the user id from the Ubisoft ticket."); return null; }
        try
        {
            using var http = new System.Net.Http.HttpClient();
            var url = $"https://uss.ecom.ubi.com/v2/subscriptions?filter={Uri.EscapeDataString($"ubisoftAccountId eq '{userId}'")}";
            var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Ubi-AppId", AccountAppId);
            if (_ubiSessionId != null) req.Headers.TryAddWithoutValidation("Ubi-SessionId", _ubiSessionId);
            req.Headers.TryAddWithoutValidation("Authorization", $"Ubi_v1 t={_ubiTicket}");
            var resp = await http.SendAsync(req);
            var body = await resp.Content.ReadAsStringAsync();
            Log($"USS subscriptions (HTTP {(int)resp.StatusCode}): {(body.Length > 1500 ? body.Substring(0, 1500) + "..." : body)}");
            if (!resp.IsSuccessStatusCode) return null;
            return StatusFromUssJson(body);
        }
        catch (Exception ex) { Log($"USS call failed: {ex.Message}"); return null; }
    }

    // The schema isn't documented: look for any object that names Ubisoft+ and is active.
    private static string StatusFromUssJson(string json)
    {
        string? found = null;
        void Walk(JsonElement el)
        {
            if (el.ValueKind == JsonValueKind.Array) { foreach (var x in el.EnumerateArray()) Walk(x); return; }
            if (el.ValueKind != JsonValueKind.Object) return;
            var text = el.GetRawText();
            bool namesUbiPlus = text.Contains("Ubisoft+", StringComparison.OrdinalIgnoreCase) || text.Contains("UBISOFT_PLUS", StringComparison.OrdinalIgnoreCase)
                                || text.Contains("ubisoftplus", StringComparison.OrdinalIgnoreCase) || text.Contains("Ubisoft Plus", StringComparison.OrdinalIgnoreCase);
            string? status = null;
            foreach (var prop in el.EnumerateObject())
                if ((prop.Name.Equals("status", StringComparison.OrdinalIgnoreCase) || prop.Name.Equals("state", StringComparison.OrdinalIgnoreCase)) && prop.Value.ValueKind == JsonValueKind.String)
                    status = prop.Value.GetString();
            if (namesUbiPlus && status != null && status.Contains("active", StringComparison.OrdinalIgnoreCase) && !status.Contains("inactive", StringComparison.OrdinalIgnoreCase))
            {
                found = text.Contains("Classics", StringComparison.OrdinalIgnoreCase) ? "Ubisoft+ Classics"
                      : text.Contains("Premium", StringComparison.OrdinalIgnoreCase) ? "Ubisoft+ Premium"
                      : "Ubisoft+ (Unknown Tier)";
                return;
            }
            foreach (var prop in el.EnumerateObject()) { Walk(prop.Value); if (found != null) return; }
        }
        try { using var doc = JsonDocument.Parse(json); Walk(doc.RootElement); } catch { }
        return found ?? "None";
    }

    // Either Ubisoft account page counts: www.ubisoft.com/<locale>/account or the store's
    // my-account (device 29 Nov: Alex reached store.ubisoft.com/uk/my-account signed in, but
    // only the www page was recognised, so nothing was captured).
    private static bool IsSubscriptionsPage(Uri url) =>
        !url.AbsolutePath.Contains("404", StringComparison.OrdinalIgnoreCase)
        && !url.AbsolutePath.Contains("error", StringComparison.OrdinalIgnoreCase)
        && ((url.Host.Equals("www.ubisoft.com", StringComparison.OrdinalIgnoreCase) && url.AbsolutePath.Contains("/account", StringComparison.OrdinalIgnoreCase))
            || (url.Host.Equals("store.ubisoft.com", StringComparison.OrdinalIgnoreCase) && url.AbsolutePath.Contains("my-account", StringComparison.OrdinalIgnoreCase)));

    private async Task PerformScrapingAndCloseForm()
    {
        // If scraping has already successfully occurred, just complete the task and close the form.
        if (_hasScrapedSuccessfully)
        {
            Log("[DEBUG] PerformScrapingAndCloseForm: Automated scraping previously triggered and completed. Closing form.");
            _tcs.TrySetResult("UbisoftLoggedIn");
            this.Close();
            return;
        }

        Log($"[DEBUG] PerformScrapingAndCloseForm: Started. Initiating new scrape.");
        Log($"[DEBUG] PerformScrapingAndCloseForm: Current URL when started: {_webView.Source.ToString()}");
        
        string? resultStatus = "UbisoftLoggedIn"; // Assume success initially

        try
        {
            // Ensure we are on the correct Ubisoft+ account page before scraping
            string targetUrl = SubscriptionsUrl;
            if (!IsSubscriptionsPage(_webView.Source))
            {
                Log($"[DEBUG] Navigating to target URL: {targetUrl}");
                _webView.Source = new Uri(targetUrl);
                // Wait for navigation to complete
                await Task.Delay(5000); // Give ample time for new page load and redirects
                Log($"[DEBUG] Navigated to: {_webView.Source.ToString()}");
            }

            // Wait for potential page refresh/dynamic content to load after user login
            await Task.Delay(2000); // Additional delay to ensure dynamic content is loaded

            // 1. Capture and Save Cookies
            var cookieManager = _webView.CoreWebView2.CookieManager;
            var cookies = await cookieManager.GetCookiesAsync("https://store.ubisoft.com");
            var mainCookies = await cookieManager.GetCookiesAsync("https://www.ubisoft.com");
            var connectCookies = await cookieManager.GetCookiesAsync("https://connect.ubisoft.com");
            var allCookies = cookies.Concat(mainCookies).Concat(connectCookies).GroupBy(c => c.Name + c.Domain).Select(g => g.First()).ToList();

            var cookieData = allCookies.Select(c => new 
            { 
                c.Name, c.Value, c.Domain, c.Path, c.Expires, c.IsSecure, c.IsHttpOnly 
            }).ToList();
            var json = JsonSerializer.Serialize(cookieData, new JsonSerializerOptions { WriteIndented = true });
            var authTokensPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "AuthTokens");
            Directory.CreateDirectory(authTokensPath);
            var ubisoftCookiesPath = Path.Combine(authTokensPath, "ubisoft_cookies.json");
            Log($"[DEBUG] Attempting to save Ubisoft cookies to: {ubisoftCookiesPath}");
            await SecureTokenStore.WriteAllTextAsync(ubisoftCookiesPath, json);
            Log($"[DEBUG] Ubisoft cookies saved successfully to {ubisoftCookiesPath}");
            
            // 2. Perform Scraping for Status. The Ubisoft+ tab loads after the page, so wait up to
            // ~10 s for it instead of reading a half-rendered page (device 29 Nov: no status found).
            string content = "";
            for (int i = 0; i < 10; i++)
            {
                content = System.Text.RegularExpressions.Regex.Unescape(await _webView.ExecuteScriptAsync("document.body.innerText"));
                if (content.Contains("Ubisoft+", StringComparison.OrdinalIgnoreCase) &&
                    (content.Contains("subscription", StringComparison.OrdinalIgnoreCase) || content.Contains("Subscribe", StringComparison.OrdinalIgnoreCase)))
                    break;
                await Task.Delay(1000);
            }
            var at = content.IndexOf("Ubisoft+", StringComparison.OrdinalIgnoreCase);
            var snippet = at < 0 ? "(no 'Ubisoft+' on page)" : content.Substring(Math.Max(0, at - 100), Math.Min(500, content.Length - Math.Max(0, at - 100)));
            Log($"Ubisoft+ section text: {snippet.Replace('\n', ' ')}");
            
            Log($"[Debug Scrape] Scrape Final URL: {_webView.Source.ToString()}");

            string status = "None";

            // Look for explicit markers
            if (content.Contains("Ubisoft+ Premium", StringComparison.OrdinalIgnoreCase) && 
                content.Contains("Active", StringComparison.OrdinalIgnoreCase))
            {
                status = "Ubisoft+ Premium";
            }
            else if (content.Contains("Ubisoft+ Classics", StringComparison.OrdinalIgnoreCase) && 
                     content.Contains("Active", StringComparison.OrdinalIgnoreCase))
            {
                status = "Ubisoft+ Classics";
            }
            else if (content.Contains("Ubisoft+ PC Access", StringComparison.OrdinalIgnoreCase) && 
                     content.Contains("Active", StringComparison.OrdinalIgnoreCase))
            {
                status = "Ubisoft+ PC Access";
            }
            else if (content.Contains("Ubisoft+ Premium", StringComparison.OrdinalIgnoreCase) && 
                     content.Contains("Manage subscription", StringComparison.OrdinalIgnoreCase))
            {
                 status = "Ubisoft+ Premium"; // Active implied if "Manage subscription" is present for Premium
            }
            else if (content.Contains("Active", StringComparison.OrdinalIgnoreCase) && 
                     (content.Contains("Ubisoft+", StringComparison.OrdinalIgnoreCase) || content.Contains("Ubisoft Plus", StringComparison.OrdinalIgnoreCase)))
            {
                status = "Ubisoft+ (Unknown Tier)";
            }
            else if (content.Contains("Subscribe now", StringComparison.OrdinalIgnoreCase) || 
                     content.Contains("Join Ubisoft+", StringComparison.OrdinalIgnoreCase) ||
                     content.Contains("Choose your plan", StringComparison.OrdinalIgnoreCase) ||
                     content.Contains("No active subscription", StringComparison.OrdinalIgnoreCase)) // Added explicit negative indicator
            {
                status = "None";
            }

            // The store's Ubisoft+ tab says "Your subscription will end on 18/02/2026". A future date
            // means it's still running (cancelled but active until then); a past one means none.
            var endMatch = System.Text.RegularExpressions.Regex.Match(content, @"subscription will end on (\d{1,2})/(\d{1,2})/(\d{4})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (endMatch.Success)
            {
                var endDate = new DateTime(int.Parse(endMatch.Groups[3].Value), int.Parse(endMatch.Groups[2].Value), int.Parse(endMatch.Groups[1].Value));
                status = endDate.Date >= DateTime.Today ? $"Ubisoft+ (ends {endDate:d MMM yyyy})" : "None";
                Log($"Ubisoft+ end date on page: {endDate:yyyy-MM-dd} -> {status}");
            }
            Log($"Ubisoft+ status from page text: {status}");
            var ussStatus = await GetStatusFromUssAsync();
            if (ussStatus != null) { status = ussStatus; Log($"Ubisoft+ status from Ubisoft's subscription service: {status}"); }
            var ubisoftStatusPath = Path.Combine(authTokensPath, "ubisoft_status.txt");
            Log($"[DEBUG] Attempting to save Ubisoft status to: {ubisoftStatusPath}");
            await SecureTokenStore.WriteAllTextAsync(ubisoftStatusPath, status);
            Log($"[DEBUG] Ubisoft status saved successfully to {ubisoftStatusPath}");
            _hasScrapedSuccessfully = true; // Set flag ONLY after successful file writes
        }
        catch (Exception ex)
        {
            Log($"[Error FinalizeAuth] Exception caught: {ex.Message}");
            resultStatus = null; // Indicate failure
            _tcs.TrySetException(ex); // Set exception to task completion source
        }
        finally
        {
            Log($"[DEBUG] PerformScrapingAndCloseForm: Completed.");
            _tcs.TrySetResult(resultStatus); // Set task result
            this.Close(); // Close the form
        }
    }



    private void UbisoftLoginForm_FormClosing(object? sender, FormClosingEventArgs e)
    {
        // Closed by the user before sign-in finished: report "not signed in" instead of
        // scraping a half-loaded page from inside the close (which re-entered Close()).
        if (!_tcs.Task.IsCompleted)
        {
            Log("Ubisoft login window closed before sign-in completed.");
            _tcs.TrySetResult(null);
        }
    }

    private static void Log(string message)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [UbisoftLogin] {message}\n");
        }
        catch { }
    }


    private async void UbisoftLoginForm_Load(object? sender, EventArgs e)
    {
        try
        {
            var userDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            
            await _webView.EnsureCoreWebView2Async(env);

            // Set a consistent User-Agent (Updated to mimic Edge)
            _webView.CoreWebView2.Settings.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36 Edg/122.0.0.0";

            // Handle new window requests
            _webView.CoreWebView2.NewWindowRequested += CoreWebView2_NewWindowRequested;
            _webView.NavigationCompleted += WebView_NavigationCompleted;
            _webView.CoreWebView2.AddWebResourceRequestedFilter("https://public-ubiservices.ubi.com/*", CoreWebView2WebResourceContext.All);
            _webView.CoreWebView2.AddWebResourceRequestedFilter("https://*.ubi.com/*", CoreWebView2WebResourceContext.All);
            _webView.CoreWebView2.WebResourceRequested += CaptureUbiSession;

            // Navigate to Ubisoft Store Account Page with Ubisoft+ tab pre-selected
            _webView.Source = new Uri(SubscriptionsUrl);
        }
        catch (Exception ex)
        {
            _tcs.TrySetException(ex);
            this.Close();
        }
    }

    private void CoreWebView2_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        _webView.Source = new Uri(e.Uri);
    }

    private async void WebView_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (e.IsSuccess && !_hasScrapedSuccessfully)
        {
            Log($"[DEBUG] WebView_NavigationCompleted: Navigated successfully to {_webView.Source.ToString()}");
            
            // Give the page a moment to render dynamic content after navigation
            await Task.Delay(2000); 

            // Signed in = we're on the real account page and it isn't asking us to log in. The old
            // DOM checks and the store my-account URL are gone (store page returns 410/404, and
            // its error page was mistaken for "signed in", so no status was ever found).
            bool isLoggedIn = false;
            var url = _webView.Source;
            if (IsSubscriptionsPage(url) && _ubiTicket != null && !url.AbsolutePath.EndsWith("/login", StringComparison.OrdinalIgnoreCase))
            {
                // The account app only gets a session ticket when you're signed in, so that's
                // proof enough (the "log in" text test said false on account-information).
                isLoggedIn = true;
            }
            else if (IsSubscriptionsPage(url) && !url.AbsolutePath.EndsWith("/login", StringComparison.OrdinalIgnoreCase))
            {
                var signInPrompt = await _webView.ExecuteScriptAsync(
                    "(document.body.innerText || '').toLowerCase().includes('log in') && !(document.body.innerText || '').toLowerCase().includes('log out')");
                isLoggedIn = !(bool.TryParse(signInPrompt, out var prompt) && prompt);
            }
            Log($"Navigation to {url}: signed in = {isLoggedIn}");

            if (isLoggedIn)
            {
                Log("[DEBUG] Logged-in state detected, preparing to trigger scraping via PerformScrapingAndCloseForm.");
                await PerformScrapingAndCloseForm();
            }
            else
            {
                Log("[DEBUG] Logged-in state not yet detected or page not ready for scraping.");
            }
        }
        else if (!e.IsSuccess)
        {
            Log($"[Debug] WebView2 Navigation Failed: URL={_webView.Source.ToString()}, Status={e.WebErrorStatus}");
        }
    }


}
