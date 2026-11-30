using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using LegionDeck.Core.Services;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace LegionDeck.GUI.Views;

public sealed partial class SettingsPage : Page
{
    // Share the app-wide config so saving keys here never overwrites other settings (and vice versa).
    private readonly ConfigService _configService = App.Config;
    private readonly SteamAuthService _steamAuth = new();
    private readonly XboxAuthService _xboxAuth = new();
    private readonly UbisoftAuthService _ubisoftAuth = new();

    public SettingsPage()
    {
        this.InitializeComponent();
        _ubisoftAuth = new UbisoftAuthService(_configService);
        LoadSettings();
    }

    private void SettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        // Start on the first control a controller user is likely to want.
        FullscreenToggle.Focus(FocusState.Programmatic);
    }

    private void Grid_GettingFocus(UIElement sender, Microsoft.UI.Xaml.Input.GettingFocusEventArgs args)
    {
        // Redirect focus from the root grid to the first input
        if (args.NewFocusedElement == sender)
        {
            args.TrySetNewFocusedElement(FullscreenToggle);
            args.Handled = true;
        }
    }

    private void Settings_PreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        // Handle B (Escape) to go back
        if (e.Key == Windows.System.VirtualKey.GamepadB || e.Key == Windows.System.VirtualKey.Escape)
        {
            if (Frame.CanGoBack)
            {
                Frame.GoBack();
                e.Handled = true;
            }
        }
        // Explicitly let Menu bubble up or handle it if needed
        // Since MainPage handles it, we don't need to do anything here unless we want to block it.
    }

    private bool _loadingToggles;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private void LoadToggles()
    {
        _loadingToggles = true;
        FullscreenToggle.IsOn = App.Config.StartFullscreen;
        ReturnAfterGameToggle.IsOn = App.Config.ReturnAfterGame;
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
            AutostartToggle.IsOn = key?.GetValue("LegionDeck") != null;
        LoadSubscriptionCombos();
        _loadingToggles = false;
    }

    private void LoadSubscriptionCombos()
    {
        foreach (var combo in new[] { XboxSubCombo, EaSubCombo, UbiSubCombo })
        {
            var value = App.Config.GetSubscriptionOverride((string)combo.Tag) ?? "Auto";
            combo.SelectedItem = combo.Items.OfType<string>().FirstOrDefault(i => i == value) ?? "Auto";
        }
    }

    private void SubCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingToggles) return;
        if (sender is ComboBox combo && combo.SelectedItem is string value)
            App.Config.SetSubscriptionOverride((string)combo.Tag, value);
    }

    private void ReturnAfterGameToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loadingToggles) return;
        App.Config.ReturnAfterGame = ReturnAfterGameToggle.IsOn;
    }

    private void FullscreenToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loadingToggles) return;
        App.Config.StartFullscreen = FullscreenToggle.IsOn;
        App.SetFullscreen(FullscreenToggle.IsOn);
    }

    // Per-user Run entry; works now that LegionDeck no longer needs admin (no UAC at sign-in).
    private void AutostartToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loadingToggles) return;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
            if (AutostartToggle.IsOn)
                key.SetValue("LegionDeck", $"\"{Environment.ProcessPath}\"");
            else
                key.DeleteValue("LegionDeck", throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            FeedbackInfoBar.Title = "Couldn't change start-up";
            FeedbackInfoBar.Message = ex.Message;
            FeedbackInfoBar.Severity = InfoBarSeverity.Error;
            FeedbackInfoBar.IsOpen = true;
        }
    }

    /// <summary>Shows each store's sign-in state and last sync next to its buttons.</summary>
    private void RefreshAccountStatus()
    {
        var labels = new System.Collections.Generic.Dictionary<string, TextBlock>
        {
            ["Steam"] = StatusSteam, ["Xbox"] = StatusXbox, ["Ubisoft"] = StatusUbisoft,
            ["EA"] = StatusEA, ["Epic"] = StatusEpic, ["Battle.net"] = StatusBattlenet,
        };
        foreach (var st in AccountStatusService.GetAll(App.Config))
        {
            if (!labels.TryGetValue(st.Store, out var tb)) continue;
            var icon = st.State switch { "Signed in" => "✅", "Needs sign-in" => "⚠️", _ => "○" };
            tb.Text = string.IsNullOrEmpty(st.Detail) ? $"{icon} {st.State}" : $"{icon} {st.State} · {st.Detail}";
        }
    }

    private UpdateService.Release? _pendingUpdate;

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckForUpdateAsync();

    private async Task CheckForUpdateAsync()
    {
        var current = UpdateService.CurrentVersion.ToString(3);
        try
        {
            UpdateStatusText.Text = $"LegionDeck {current} · checking for updates…";
            var svc = new UpdateService();
            _pendingUpdate = await svc.CheckAsync();
            var at = DateTime.Now.ToString("HH:mm");
            if (_pendingUpdate != null)
                UpdateStatusText.Text = UpdateService.IsUnversionedBuild
                    ? $"Latest release is {_pendingUpdate.Version}. This copy wasn't built with a version number, so install it to be sure you're current."
                    : $"⬆ Update available: {_pendingUpdate.Version} (you have {current}).";
            else if (svc.LastCheckSucceeded)
                UpdateStatusText.Text = $"✅ You're on the latest version ({current}). Checked at {at}.";
            else
                UpdateStatusText.Text = $"LegionDeck {current} · couldn't reach GitHub to check for updates ({at}).";
            InstallUpdateButton.Visibility = _pendingUpdate == null ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception ex) { UpdateStatusText.Text = $"LegionDeck {current} · update check failed: {ex.Message}"; }
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate == null) return;
        try
        {
            InstallUpdateButton.IsEnabled = false;
            var progress = new Progress<double>(p => UpdateStatusText.Text = $"Downloading {_pendingUpdate.Version}… {p:P0}");
            if (await new UpdateService().InstallAsync(_pendingUpdate, progress))
            {
                UpdateStatusText.Text = "Installing: LegionDeck will restart.";
                Application.Current.Exit();
            }
            else
            {
                UpdateStatusText.Text = "Update failed; see startup.log.";
                InstallUpdateButton.IsEnabled = true;
            }
        }
        catch (Exception ex) { UpdateStatusText.Text = $"Update failed: {ex.Message}"; InstallUpdateButton.IsEnabled = true; }
    }

    private void LoadSettings()
    {
        _ = CheckForUpdateAsync();
        LoadToggles();
        RefreshAccountStatus();
        ItadKeyBox.Password = _configService.GetApiKey("ITAD") ?? string.Empty;
        SgdbKeyBox.Password = _configService.GetApiKey("SGDB") ?? string.Empty;
        SteamApiKeyBox.Password = _configService.GetApiKey("STEAM") ?? string.Empty;
        IgdbClientIdBox.Text = _configService.GetApiKey("IGDB_CLIENT_ID") ?? string.Empty;
        IgdbClientSecretBox.Password = _configService.GetApiKey("IGDB_CLIENT_SECRET") ?? string.Empty;
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        var itadKey = ItadKeyBox.Password.Trim();
        var sgdbKey = SgdbKeyBox.Password.Trim();
        var steamKey = SteamApiKeyBox.Password.Trim();
        var igdbClientId = IgdbClientIdBox.Text.Trim();
        var igdbClientSecret = IgdbClientSecretBox.Password.Trim();

        _configService.SetApiKey("ITAD", itadKey);
        _configService.SetApiKey("SGDB", sgdbKey);
        _configService.SetApiKey("STEAM", steamKey);
        _configService.SetApiKey("IGDB_CLIENT_ID", igdbClientId);
        _configService.SetApiKey("IGDB_CLIENT_SECRET", igdbClientSecret);
        
        ShowInfoBar("Success", "API Keys saved. Restart app for changes to take effect fully.", InfoBarSeverity.Success);
    }

    private async void SteamLogin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = await _steamAuth.LoginAsync();
            if (result == "SteamLoggedIn")
            {
                ShowInfoBar("Steam", "Successfully authenticated with Steam.", InfoBarSeverity.Success);
            }
        }
        catch (Exception ex)
        {
            ShowInfoBar("Error", $"Steam Login failed: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private async void XboxLogin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = await _xboxAuth.LoginAsync();
            if (result == "XboxLoggedIn")
            {
                ShowInfoBar("Xbox", "Successfully authenticated with Xbox.", InfoBarSeverity.Success);
            }
        }
        catch (Exception ex)
        {
            ShowInfoBar("Error", $"Xbox Login failed: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    // One "Sign out" per store: clears LegionDeck's saved sign-in and the store's web session,
    // so the next Login shows a fresh sign-in page (Alex, 29 Nov: "need a forget for all the sites").
    private async void StoreSignOut_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string store })
        {
            await StoreSignOut.SignOutAsync(store);
            ShowInfoBar(store, $"Signed out of {store}. Use Login to sign in again.", InfoBarSeverity.Informational);
        }
    }

    private async void UbisoftLogin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = await _ubisoftAuth.LoginAsync();
            if (result == "UbisoftLoggedIn")
                ShowInfoBar("Ubisoft", "Signed in to Ubisoft.", InfoBarSeverity.Success);
            else
                ShowInfoBar("Ubisoft", "Sign-in wasn't completed. Try again, or check startup.log for [UbisoftLogin] lines.", InfoBarSeverity.Warning);
        }
        catch (Exception ex)
        {
            ShowInfoBar("Error", $"Ubisoft Login failed: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private async void EALogin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var eaAuth = new EaAuthService();
            var result = await eaAuth.LoginAsync();
            if (result == "EALoggedIn")
            {
                // Reset flag to force fresh authenticated data on next scan
                LibraryUpdateService.ResetUpdateFlag();
                ShowInfoBar("EA", "Successfully authenticated with EA. You can now refresh your library.", InfoBarSeverity.Success);
            }
        }
        catch (Exception ex)
        {
            ShowInfoBar("Error", $"EA Login failed: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private async void EpicLogin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var epicAuth = new EpicAuthService();
            var result = await epicAuth.LoginAsync();
            if (!string.IsNullOrEmpty(result) && result.StartsWith("EpicCode:"))
            {
                LibraryUpdateService.ResetUpdateFlag();
                ShowInfoBar("Epic", "Successfully authenticated with Epic Games. You can now refresh your library.", InfoBarSeverity.Success);
            }
        }
        catch (Exception ex)
        {
            ShowInfoBar("Error", $"Epic Login failed: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private async void BattleNetLogin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var bnetAuth = new BattleNetAuthService();
            var result = await bnetAuth.LoginAsync();
            if (result == "BattleNetLoggedIn")
            {
                LibraryUpdateService.ResetUpdateFlag();
                LibraryUpdateService.ForceBattleNet = true;
                ShowInfoBar("Battle.net", "Successfully authenticated with Battle.net. You can now refresh your library.", InfoBarSeverity.Success);
            }
        }
        catch (Exception ex)
        {
            ShowInfoBar("Error", $"Battle.net Login failed: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private void ShowInfoBar(string title, string message, InfoBarSeverity severity)
    {
        FeedbackInfoBar.Title = title;
        FeedbackInfoBar.Message = message;
        FeedbackInfoBar.Severity = severity;
        FeedbackInfoBar.IsOpen = true;
        RefreshAccountStatus(); // every sign-in / sign-out ends here
    }
}