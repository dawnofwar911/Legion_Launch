using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LegionDeck.Core.Services;

/// <summary>
/// Makes the store sign-in windows usable on the handheld: maximised, on top, with a large
/// "Keyboard" button that toggles the Windows touch keyboard (the web pages can't be driven
/// by the controller, so typing has to go through the touch keyboard).
/// </summary>
public static class LoginWindowHelper
{
    public static void Apply(Form form)
    {
        form.Load += (_, _) =>
        {
            // Hidden/silent refresh windows stay as they are.
            if (form.Opacity < 1 || !form.ShowInTaskbar || form.WindowState == FormWindowState.Minimized) return;

            form.WindowState = FormWindowState.Maximized;
            form.TopMost = true;

            var bar = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = System.Drawing.Color.FromArgb(32, 32, 32) };
            var keyboard = new Button
            {
                Text = "⌨  Keyboard",
                Dock = DockStyle.Right,
                Width = 200,
                FlatStyle = FlatStyle.Flat,
                ForeColor = System.Drawing.Color.White,
                Font = new System.Drawing.Font("Segoe UI", 14f),
            };
            keyboard.Click += (_, _) => TouchKeyboard.Toggle();
            var close = new Button
            {
                Text = "✕  Close",
                Dock = DockStyle.Left,
                Width = 160,
                FlatStyle = FlatStyle.Flat,
                ForeColor = System.Drawing.Color.White,
                Font = new System.Drawing.Font("Segoe UI", 14f),
            };
            close.Click += (_, _) => form.Close();
            bar.Controls.Add(keyboard);
            bar.Controls.Add(close);
            form.Controls.Add(bar);
            bar.BringToFront();
            foreach (Control c in form.Controls)
                if (c != bar && c.Dock == DockStyle.Fill) c.BringToFront();

            // Bring the keyboard up once so the first field can be typed straight away.
            TouchKeyboard.Toggle();
        };
    }
}

/// <summary>Toggles the Windows touch keyboard (TabTip) via its COM interface.</summary>
public static class TouchKeyboard
{
    [ComImport, Guid("4ce576fa-83dc-4F88-951c-9d0782b4e376")]
    private class UIHostNoLaunch { }

    [ComImport, Guid("37c994e7-432b-4834-a2f7-dce1f13b834b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITipInvocation { void Toggle(IntPtr hwnd); }

    [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();

    public static void Toggle()
    {
        try
        {
            var tip = (ITipInvocation)new UIHostNoLaunch();
            tip.Toggle(GetDesktopWindow());
            Marshal.ReleaseComObject(tip);
        }
        catch
        {
            // TabTip not running yet: start it, which shows the keyboard.
            try
            {
                var path = Environment.ExpandEnvironmentVariables(@"%CommonProgramFiles%\microsoft shared\ink\TabTip.exe");
                if (System.IO.File.Exists(path)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
        }
    }
}
