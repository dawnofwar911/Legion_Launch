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
                        var cm = web.CoreWebView2.CookieManager;
                        foreach (var host in new[] { "https://ubisoft.com", "https://store.ubisoft.com", "https://connect.ubisoft.com", "https://account.ubisoft.com", "https://ubi.com", "https://public-ubiservices.ubi.com" })
                            foreach (var c in await cm.GetCookiesAsync(host)) cm.DeleteCookie(c);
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
            string targetUrl = "https://store.ubisoft.com/uk/my-account#account-ubisoftplus";
            if (! _webView.Source.ToString().StartsWith(targetUrl, StringComparison.OrdinalIgnoreCase))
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
            var mainCookies = await cookieManager.GetCookiesAsync("https://ubisoft.com");
            var allCookies = cookies.Concat(mainCookies).GroupBy(c => c.Name + c.Domain).Select(g => g.First()).ToList();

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

            Log($"Ubisoft+ status from page: {status}");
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

            // Navigate to Ubisoft Store Account Page with Ubisoft+ tab pre-selected
            _webView.Source = new Uri("https://store.ubisoft.com/uk/my-account#account-ubisoftplus");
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

            // Inject JavaScript to check for login indicators
            string script = @"
                var isLoggedIn = false;
                // Check for elements that typically indicate a logged-in state on Ubisoft's account page
                var accountSection = document.querySelector('section.account-section');
                var welcomeMessage = document.querySelector('.my-account-page__welcome');
                var subscriptionSection = document.getElementById('account-ubisoftplus');

                if ((accountSection && accountSection.innerText.includes('Hello,')) || 
                    (welcomeMessage && welcomeMessage.innerText.includes('Welcome')) ||
                    (subscriptionSection && subscriptionSection.innerText.includes('Ubisoft+'))) {
                    isLoggedIn = true;
                }
                isLoggedIn;
            ";

            string result = await _webView.ExecuteScriptAsync(script);
            bool isLoggedIn = bool.TryParse(result, out var domSaysIn) && domSaysIn;

            // The DOM selectors above are from an older store layout and stopped matching, so the
            // window never noticed you'd signed in (device 29 Nov). Being back on the store's
            // my-account page (signed-out users are sent to connect.ubisoft.com) is enough.
            var url = _webView.Source;
            if (!isLoggedIn && url.Host.Equals("store.ubisoft.com", StringComparison.OrdinalIgnoreCase)
                && url.AbsolutePath.Contains("my-account", StringComparison.OrdinalIgnoreCase))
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
