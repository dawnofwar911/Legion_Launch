using System;
using System.Runtime.InteropServices;

namespace LegionDeck.GUI.Services;

/// <summary>Foreground checks and a reliable bring-to-front for the main window.</summary>
public static class WindowHelper
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr lpdwProcessId);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    private const int SW_RESTORE = 9;

    public static IntPtr MainHwnd =>
        App.MainWindow == null ? IntPtr.Zero : WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);

    public static bool IsForeground
    {
        get
        {
            var h = MainHwnd;
            return h != IntPtr.Zero && GetForegroundWindow() == h;
        }
    }

    /// <summary>Restores and focuses LegionDeck, working around Windows' foreground lock.</summary>
    public static void BringToFront()
    {
        var hwnd = MainHwnd;
        if (hwnd == IntPtr.Zero) return;
        try
        {
            if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);

            var fg = GetForegroundWindow();
            uint fgThread = GetWindowThreadProcessId(fg, IntPtr.Zero);
            uint me = GetCurrentThreadId();
            if (fgThread != me) AttachThreadInput(me, fgThread, true);
            // A synthetic Alt press lets SetForegroundWindow succeed from the background.
            keybd_event(0x12, 0, 0, UIntPtr.Zero);
            keybd_event(0x12, 0, 2, UIntPtr.Zero);
            SetForegroundWindow(hwnd);
            if (fgThread != me) AttachThreadInput(me, fgThread, false);

            App.MainWindow?.Activate();
            if (App.Config.StartFullscreen) App.SetFullscreen(true);
        }
        catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
    }
}

/// <summary>XInput reads work while LegionDeck is in the background (Windows.Gaming.Input may not).</summary>
public static class XInput
{
    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_GAMEPAD { public ushort wButtons; public byte bLeftTrigger, bRightTrigger; public short sThumbLX, sThumbLY, sThumbRX, sThumbRY; }
    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_STATE { public uint dwPacketNumber; public XINPUT_GAMEPAD Gamepad; }
    [DllImport("xinput1_4.dll")] private static extern int XInputGetState(int dwUserIndex, out XINPUT_STATE pState);

    public const ushort START = 0x0010, BACK = 0x0020;

    /// <summary>Buttons held on any connected pad (OR of all four slots).</summary>
    public static ushort Buttons()
    {
        ushort all = 0;
        try
        {
            for (int i = 0; i < 4; i++)
                if (XInputGetState(i, out var s) == 0) all |= s.Gamepad.wButtons;
        }
        catch (System.Exception __ex2) { LegionDeck.Core.Services.AppLog.Swallowed(__ex2); }
        return all;
    }
}
