using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LegionDeck.GUI.Controls;

/// <summary>
/// A console-style on-screen keyboard for text entry with the controller (D-pad + A, B to
/// cancel). Windows' touch keyboard doesn't respond to a gamepad, so search was unusable
/// without touching the screen.
/// </summary>
public static class ControllerKeyboard
{
    private static readonly string[] Rows =
    {
        "1234567890",
        "QWERTYUIOP",
        "ASDFGHJKL'",
        "ZXCVBNM-:.",
    };

    /// <summary>The keyboard dialog currently on screen, so B can close it.</summary>
    public static ContentDialog? Current { get; private set; }

    /// <summary>Shows the keyboard; returns the text, or null if cancelled.</summary>
    public static async Task<string?> ShowAsync(XamlRoot root, string title, string initial = "", Action<string>? onChanged = null)
    {
        var preview = new TextBox
        {
            Text = initial,
            IsReadOnly = true,
            IsTabStop = false,
            FontSize = 22,
            Margin = new Thickness(0, 0, 0, 12),
        };

        void Set(string text)
        {
            preview.Text = text;
            onChanged?.Invoke(text);
        }

        var keys = new StackPanel { Spacing = 6, XYFocusKeyboardNavigation = Microsoft.UI.Xaml.Input.XYFocusKeyboardNavigationMode.Enabled };
        Button? first = null;

        Button MakeKey(string label, Action onPress, double width = 56)
        {
            var b = new Button
            {
                Content = label,
                Width = width,
                Height = 52,
                FontSize = 20,
                UseSystemFocusVisuals = true,
            };
            b.Click += (_, _) => onPress();
            first ??= b;
            return b;
        }

        foreach (var row in Rows)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var ch in row)
            {
                var c = ch.ToString();
                line.Children.Add(MakeKey(c, () => Set(preview.Text + c.ToLowerInvariant())));
            }
            keys.Children.Add(line);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            PrimaryButtonText = "Done",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        actions.Children.Add(MakeKey("Space", () => Set(preview.Text + " "), 200));
        actions.Children.Add(MakeKey("⌫", () => { if (preview.Text.Length > 0) Set(preview.Text[..^1]); }, 90));
        actions.Children.Add(MakeKey("Clear", () => Set(""), 110));
        keys.Children.Add(actions);

        var body = new StackPanel();
        body.Children.Add(preview);
        body.Children.Add(keys);
        dialog.Content = body;
        dialog.Opened += (_, _) =>
        {
            if (first != null)
                first.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => first.Focus(FocusState.Keyboard));
        };

        Current = dialog;
        ContentDialogResult result;
        try { result = await dialog.ShowAsync(); }
        finally { Current = null; }
        if (result == ContentDialogResult.Primary) return preview.Text;
        onChanged?.Invoke(initial); // cancelled: put the old text back
        return null;
    }
}
