using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Linq;
using LegionDeck.GUI.Services;
using System.IO;

namespace LegionDeck.GUI.Views;

public sealed partial class MainPage : Page
{
    public MainPage()
    {
        this.InitializeComponent();
        // Unpackaged app: load the logo from the install folder.
        try { LogoImage.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "LegionDeckLogo.png"))); } catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
        Log("--- GUI BUILD VERSION 999.2 STARTED ---");
        this.Loaded += NavView_Loaded;
        if (Services.GamepadService.Instance != null)
        {
            Services.GamepadService.Instance.ButtonDown += OnGamepadButtonDown;
        }
    }

    private static readonly object _logLock = new object();
    private void Log(string message)
    {
        lock (_logLock)
        {
            try
            {
                var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck");
                Directory.CreateDirectory(logDir);
                var path = Path.Combine(logDir, "startup.log");
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [MainPage] {message}\n");
            }
            catch (System.Exception __ex2) { LegionDeck.Core.Services.AppLog.Swallowed(__ex2); }
        }
    }


    private void OnGamepadButtonDown(object? sender, Services.GamepadService.GamepadButton button)
    {
        this.DispatcherQueue.TryEnqueue(() =>
        {
            try 
            {
                Log($"Gamepad Action: {button}");
                switch (button)
                {
                    case Services.GamepadService.GamepadButton.Menu:
                        // Start/Menu: console-style system menu (resume, desktop, full screen, quit).
                        // It used to open the nav pane, which with top tabs is an empty frosted sidebar.
                        if (!HasOpenPopup()) _ = ShowSystemMenuAsync();
                        break;
                    case Services.GamepadService.GamepadButton.Up:
                    case Services.GamepadService.GamepadButton.Down:
                    case Services.GamepadService.GamepadButton.Left:
                    case Services.GamepadService.GamepadButton.Right:
                        // A dialog/flyout is open but focus is still on the page behind it:
                        // the first press lands inside the popup instead of doing nothing.
                        if (EnsureFocusInPopup()) break;

                        // Focus lost, or sitting on the page/frame/scroller itself (wishlist game page,
                        // device 30 Nov: "selected the whole page"): the first press lands on the
                        // page's first control instead of doing nothing.
                        if (RecoverPageFocus()) break;
                        
                        var dir = button switch 
                        {
                            Services.GamepadService.GamepadButton.Up => Microsoft.UI.Xaml.Input.FocusNavigationDirection.Up,
                            Services.GamepadService.GamepadButton.Down => Microsoft.UI.Xaml.Input.FocusNavigationDirection.Down,
                            Services.GamepadService.GamepadButton.Left => Microsoft.UI.Xaml.Input.FocusNavigationDirection.Left,
                            _ => Microsoft.UI.Xaml.Input.FocusNavigationDirection.Right
                        };
                        
                        // Inside a dialog, flyout or dropdown, move focus within it, not the page behind.
                        bool moved = Microsoft.UI.Xaml.Input.FocusManager.TryMoveFocus(dir, new Microsoft.UI.Xaml.Input.FindNextElementOptions { SearchRoot = GetFocusSearchRoot() });
                        // Nothing focusable that way (screenshots and text under the game page's
                        // buttons): scroll the page instead, the way Big Picture does.
                        if (!moved && !HasOpenPopup() && dir is Microsoft.UI.Xaml.Input.FocusNavigationDirection.Up or Microsoft.UI.Xaml.Input.FocusNavigationDirection.Down)
                            ScrollFocusedPage(dir == Microsoft.UI.Xaml.Input.FocusNavigationDirection.Down ? 1 : -1);
                        break;
                    case Services.GamepadService.GamepadButton.A:
                        if (EnsureFocusInPopup()) break;
                        var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(this.XamlRoot);

                        // Drop-downs have no Invoke/Toggle pattern, so A did nothing on them
                        // (Settings > My subscriptions, device 29 Nov). Open on A; pick on A.
                        if (focused is ComboBox combo)
                        {
                            combo.IsDropDownOpen = !combo.IsDropDownOpen;
                            break;
                        }
                        if (focused is ComboBoxItem comboItem &&
                            ItemsControl.ItemsControlFromItemContainer(comboItem) is ComboBox owner)
                        {
                            owner.SelectedItem = owner.ItemFromContainer(comboItem);
                            owner.IsDropDownOpen = false;
                            owner.Focus(FocusState.Keyboard);
                            break;
                        }

                        if (focused is UIElement ui)
                        {
                            var peer = Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(ui);
                            if (peer != null)
                            {
                                var invoke = peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke) as Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider;
                                if (invoke != null) 
                                {
                                    invoke.Invoke();
                                    return;
                                }

                                var toggle = peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Toggle) as Microsoft.UI.Xaml.Automation.Provider.IToggleProvider;
                                if (toggle != null)
                                {
                                    toggle.Toggle();
                                    return;
                                }
                                
                                var select = peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.SelectionItem) as Microsoft.UI.Xaml.Automation.Provider.ISelectionItemProvider;
                                if (select != null)
                                {
                                    select.Select();
                                    return;
                                }

                                var expand = peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.ExpandCollapse) as Microsoft.UI.Xaml.Automation.Provider.IExpandCollapseProvider;
                                if (expand != null)
                                {
                                    if (expand.ExpandCollapseState == Microsoft.UI.Xaml.Automation.ExpandCollapseState.Collapsed) expand.Expand();
                                    else expand.Collapse();
                                    return;
                                }
                            }
                        }
                        break;
                    case Services.GamepadService.GamepadButton.Y:
                        if (!HasOpenPopup() && ContentFrame.Content is LibraryPage searchPage)
                            _ = searchPage.OpenSearchKeyboardAsync();
                        break;
                    case Services.GamepadService.GamepadButton.LeftShoulder:
                        if (HasOpenPopup()) break;
                        SwitchTab(-1);
                        break;
                    case Services.GamepadService.GamepadButton.RightShoulder:
                        if (HasOpenPopup()) break;
                        SwitchTab(+1);
                        break;
                    case Services.GamepadService.GamepadButton.LeftTrigger:
                        PageScroll(-1);
                        break;
                    case Services.GamepadService.GamepadButton.RightTrigger:
                        PageScroll(+1);
                        break;
                    case Services.GamepadService.GamepadButton.B:
                        if (CloseTopPopup()) break;
                        if (ContentFrame.CanGoBack) ContentFrame.GoBack();
                        else FocusTabs();
                        break;
                }
            }
            catch (Exception ex) { Log($"Gamepad Handler Error: {ex.Message}"); }
        });
    }

    private void ContentFrame_Navigated(object sender, NavigationEventArgs e)
    {
        var pageType = e.SourcePageType;
        string? tag = null;
        if (pageType == typeof(HomePage)) tag = "Home";
        else if (pageType == typeof(LibraryPage)) tag = "Library";
        else if (pageType == typeof(WishlistPage)) tag = "Wishlist";
        else if (pageType == typeof(SubscriptionsPage)) tag = "Subscriptions";
        else if (pageType == typeof(SettingsPage)) tag = "Settings";

        if (tag != null)
        {
            var item = NavView.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => i.Tag?.ToString() == tag) 
                    ?? NavView.FooterMenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => i.Tag?.ToString() == tag);
            
            if (item != null && NavView.SelectedItem != item)
            {
                NavView.SelectedItem = item;
            }
        }
    }

    private void NavView_Loaded(object sender, RoutedEventArgs e)
    {
        foreach (var item in NavView.MenuItems.OfType<NavigationViewItem>())
        {
            // Open on Home (Continue playing), like a console dashboard.
            if (item.Tag?.ToString() == "Home")
            {
                NavView.SelectedItem = item;
                ContentFrame.Navigate(typeof(HomePage));
                
                // Try to focus content first
                if (ContentFrame.Content is LibraryPage libPage)
                {
                    libPage.FocusGameGrid();
                }
                else
                {
                    ContentFrame.Focus(FocusState.Programmatic);
                }
                break;
            }
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected) ContentFrame.Navigate(typeof(SettingsPage));
        else if (args.SelectedItemContainer != null)
        {
            var tag = args.SelectedItemContainer.Tag.ToString();
            switch (tag)
            {
                case "Home": ContentFrame.Navigate(typeof(HomePage)); break;
                case "Library": ContentFrame.Navigate(typeof(LibraryPage)); break;
                case "Wishlist": ContentFrame.Navigate(typeof(WishlistPage)); break;
                case "Subscriptions": ContentFrame.Navigate(typeof(SubscriptionsPage)); break;
                case "Settings": ContentFrame.Navigate(typeof(SettingsPage)); break;
            }
        }
    }

    private void FocusTabs()
    {
        if (NavView.SelectedItem != null && NavView.ContainerFromMenuItem(NavView.SelectedItem) is Control tab)
            tab.Focus(FocusState.Keyboard);
        else
            NavView.Focus(FocusState.Keyboard);
    }

    private bool _systemMenuOpen;

    private async System.Threading.Tasks.Task ShowSystemMenuAsync()
    {
        if (_systemMenuOpen) return;
        _systemMenuOpen = true;
        try
        {
            var panel = new StackPanel { Spacing = 8, MinWidth = 320 };
            var dialog = new ContentDialog { XamlRoot = this.XamlRoot, Title = "LegionDeck", CloseButtonText = "Resume" };

            Button Item(string text, Action act)
            {
                var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, Height = 52, FontSize = 18, UseSystemFocusVisuals = true };
                b.Click += (_, _) => { dialog.Hide(); act(); };
                panel.Children.Add(b);
                return b;
            }

            var first = Item("Show desktop (minimise)", () =>
            {
                if (App.MainWindow?.AppWindow?.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op) op.Minimize();
                else { App.SetFullscreen(false); (App.MainWindow?.AppWindow?.Presenter as Microsoft.UI.Windowing.OverlappedPresenter)?.Minimize(); }
            });
            Item(App.IsFullscreen ? "Exit full screen" : "Full screen", () => App.SetFullscreen(!App.IsFullscreen));
            Item("Settings", () => SelectTab("Settings"));
            Item("Quit LegionDeck", () => Application.Current.Exit());

            dialog.Content = panel;
            dialog.Opened += (_, _) => FocusSoon(first);
            await dialog.ShowAsync();
        }
        finally { _systemMenuOpen = false; }
    }

    private void SelectTab(string tag)
    {
        var item = NavView.MenuItems.OfType<NavigationViewItem>()
            .Concat(NavView.FooterMenuItems.OfType<NavigationViewItem>())
            .FirstOrDefault(i => (i.Tag as string) == tag);
        if (item != null) NavView.SelectedItem = item;
    }

    // Focus after the dialog has finished laying out; focusing inside Opened directly
    // was ignored on device (Start menu needed a B press before it responded, 28 Nov).
    internal static void FocusSoon(Control target)
    {
        target.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!target.Focus(FocusState.Keyboard)) target.Focus(FocusState.Programmatic);
        });
    }

    /// <summary>If a popup is open and focus is outside it, move focus to its first control.</summary>
    private bool EnsureFocusInPopup()
    {
        if (GetActivePopupRoot() is not DependencyObject root) return false;

        var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(this.XamlRoot) as DependencyObject;
        for (var p = focused; p != null; p = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(p))
            if (p == root) return false; // already inside

        if (Microsoft.UI.Xaml.Input.FocusManager.FindFirstFocusableElement(root) is Control first)
        {
            first.Focus(FocusState.Keyboard);
            return true;
        }
        return false;
    }

    private bool HasOpenPopup() =>
        Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(this.XamlRoot).Count > 0;

    // A ContentDialog opens more than one popup (its dimmed "smoke" layer plus the dialog), and
    // the last one isn't always the dialog. Using popups[^1] picked the empty smoke layer, so
    // the D-pad found nothing until B closed that layer (device 29 Nov). Pick the top-most
    // popup that actually has something focusable.
    private UIElement? GetActivePopupRoot()
    {
        var popups = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(this.XamlRoot);
        for (int i = popups.Count - 1; i >= 0; i--)
        {
            if (popups[i].Child is UIElement child && Microsoft.UI.Xaml.Input.FocusManager.FindFirstFocusableElement(child) != null)
                return child;
        }
        return null;
    }

    private UIElement GetFocusSearchRoot() => GetActivePopupRoot() ?? this.XamlRoot.Content;

    // B closes the top dialog, flyout or dropdown before it navigates back.
    private bool CloseTopPopup()
    {
        if (Controls.ControllerKeyboard.Current is ContentDialog kb) { kb.Hide(); return true; }

        // B in an open drop-down: close it and put focus back on the box (closing the popup
        // directly left focus nowhere, device 29 Nov).
        var focusedNow = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(this.XamlRoot);
        if (focusedNow is ComboBoxItem cbi && ItemsControl.ItemsControlFromItemContainer(cbi) is ComboBox openCombo)
        {
            openCombo.IsDropDownOpen = false;
            openCombo.Focus(FocusState.Keyboard);
            return true;
        }
        if (focusedNow is ComboBox focusedCombo && focusedCombo.IsDropDownOpen)
        {
            focusedCombo.IsDropDownOpen = false;
            focusedCombo.Focus(FocusState.Keyboard);
            return true;
        }
        var popups = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(this.XamlRoot);
        if (popups.Count == 0) return false;
        // Prefer hiding a dialog properly (closing just one of its popups breaks it).
        foreach (var popup in popups)
        {
            var dialog = popup.Child as ContentDialog ?? FindDescendant<ContentDialog>(popup.Child);
            if (dialog != null) { dialog.Hide(); return true; }
        }
        for (int i = popups.Count - 1; i >= 0; i--)
        {
            if (popups[i].Child is UIElement child && Microsoft.UI.Xaml.Input.FocusManager.FindFirstFocusableElement(child) != null)
            { popups[i].IsOpen = false; return true; }
        }
        popups[^1].IsOpen = false;
        return true;
    }

    // LB/RB: move between the top tabs (Library, Wishlist, Subscriptions, Settings), wrapping round.
    private void SwitchTab(int delta)
    {
        var items = NavView.MenuItems.OfType<NavigationViewItem>()
            .Concat(NavView.FooterMenuItems.OfType<NavigationViewItem>()).ToList();
        if (items.Count == 0) return;
        int current = items.IndexOf(NavView.SelectedItem as NavigationViewItem);
        int next = ((current < 0 ? 0 : current + delta) % items.Count + items.Count) % items.Count;
        NavView.SelectedItem = items[next];
    }

    /// <summary>
    /// When nothing useful has focus (null, or the Frame/Page/ScrollViewer itself), focus the
    /// current page's first focusable control. Returns true if it moved focus.
    /// </summary>
    private bool RecoverPageFocus()
    {
        if (HasOpenPopup()) return false;
        var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(this.XamlRoot);
        // Fully qualified: inside a Page, "Frame" binds to the Page.Frame property, not the type.
        if (focused != null && focused is not (Microsoft.UI.Xaml.Controls.Frame or Microsoft.UI.Xaml.Controls.Page or Microsoft.UI.Xaml.Controls.ScrollViewer)) return false;
        if (ContentFrame.Content is not DependencyObject root) return false;
        if (Microsoft.UI.Xaml.Input.FocusManager.FindFirstFocusableElement(root) is Control first && first is not ScrollViewer)
            return first.Focus(FocusState.Keyboard);
        ContentFrame.Focus(FocusState.Programmatic);
        return false;
    }

    /// <summary>D-pad with nowhere to move: scroll the scroller around the focus (or the page) by ~40% of a screen.</summary>
    private void ScrollFocusedPage(int direction)
    {
        ScrollViewer? sv = null;
        var el = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(this.XamlRoot) as DependencyObject;
        while (el != null && sv == null)
        {
            el = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(el);
            if (el is ScrollViewer candidate && candidate.ScrollableHeight > 0) sv = candidate;
        }
        sv ??= FindDescendant<ScrollViewer>(ContentFrame.Content as DependencyObject);
        if (sv == null || sv.ScrollableHeight <= 0) return;
        sv.ChangeView(null, Math.Clamp(sv.VerticalOffset + direction * sv.ViewportHeight * 0.4, 0, sv.ScrollableHeight), null);
    }

    // LT/RT: scroll the current page by roughly one screen.
    private void PageScroll(int direction)
    {
        var sv = FindDescendant<ScrollViewer>(ContentFrame.Content as DependencyObject);
        if (sv == null) return;
        sv.ChangeView(null, Math.Max(0, sv.VerticalOffset + direction * sv.ViewportHeight * 0.9), null);
    }

    private static T? FindDescendant<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root == null) return null;
        int count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            var deeper = FindDescendant<T>(child);
            if (deeper != null) return deeper;
        }
        return null;
    }

    private void Grid_PreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.F11)
        {
            App.SetFullscreen(!App.IsFullscreen);
            e.Handled = true;
            return;
        }
        if (e.Key == Windows.System.VirtualKey.GamepadB || e.Key == Windows.System.VirtualKey.Escape)
        {
            if (ContentFrame.CanGoBack) { ContentFrame.GoBack(); e.Handled = true; } 
            else { FocusTabs(); e.Handled = true; }
        }
        else if (e.Key == Windows.System.VirtualKey.GamepadMenu || e.Key == Windows.System.VirtualKey.M)
        {
            if (!HasOpenPopup()) _ = ShowSystemMenuAsync();
            e.Handled = true;
        }
    }
}