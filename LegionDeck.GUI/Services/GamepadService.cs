using System;
using System.Linq;
using System.Threading;
using Windows.Gaming.Input;
using Microsoft.UI.Dispatching;
using System.Collections.Generic;

namespace LegionDeck.GUI.Services;

public class GamepadService
{
    public static GamepadService Instance { get; private set; }

    public enum GamepadButton { Up, Down, Left, Right, A, B, X, Y, Menu, View, LeftShoulder, RightShoulder, LeftTrigger, RightTrigger }
    public event EventHandler<GamepadButton>? ButtonDown;

    private DispatcherQueueTimer _timer;
    private Gamepad _activeGamepad;
    private Dictionary<GamepadButtons, bool> _previousState = new();
    private Dictionary<string, bool> _stickState = new();
    private readonly DispatcherQueue _dispatcherQueue;
    private const double STICK_DEADZONE = 0.5;

    public GamepadService()
    {
        Instance = this;
        Log("GamepadService initializing...");
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        
        Gamepad.GamepadAdded += (s, e) => {
            if (_dispatcherQueue != null) {
                _dispatcherQueue.TryEnqueue(() => {
                    if (_activeGamepad == null) {
                        Log("Gamepad added.");
                        _activeGamepad = e;
                        StartPolling();
                    }
                });
            }
        };

        Gamepad.GamepadRemoved += (s, e) => {
            if (_dispatcherQueue != null) {
                _dispatcherQueue.TryEnqueue(() => {
                    if (_activeGamepad == e) {
                        Log("Gamepad removed.");
                        _activeGamepad = Gamepad.Gamepads.FirstOrDefault();
                        if (_activeGamepad == null) StopPolling();
                    }
                });
            }
        };
        
        if (Gamepad.Gamepads.Count > 0)
        {
            _activeGamepad = Gamepad.Gamepads.First();
            Log($"Gamepad found on init.");
            StartPolling();
        }
    }

    private static readonly object _logLock = new object();
    private void Log(string message)
    {
        lock (_logLock)
        {
            try
            {
                var path = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
                var dir = System.IO.Path.GetDirectoryName(path);
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(path, $"{System.DateTime.Now:yyyy-MM-dd HH:mm:ss} - [GamepadService] {message}\n");
            }
            catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
        }
    }

    private void StartPolling()
    {
        if (_dispatcherQueue == null) return;
        _dispatcherQueue.TryEnqueue(() => {
            Log("Starting polling loop.");
            if (_timer == null)
            {
                _timer = _dispatcherQueue.CreateTimer();
                _timer.Interval = TimeSpan.FromMilliseconds(16);
                _timer.Tick += Timer_Tick;
            }
            _timer.Start();
        });
    }

    private void StopPolling()
    {
        _dispatcherQueue?.TryEnqueue(() => {
            Log("Stopping polling loop.");
            _timer?.Stop();
        });
    }

    private int _tickCount = 0;
    // While a game (or anything else) is in front, LegionDeck stops reacting to the pad and only
    // watches, 10 times a second, for View + Menu held for a second: that brings LegionDeck back.
    private static readonly TimeSpan SummonHold = TimeSpan.FromSeconds(1);
    private DateTime? _chordSince;
    private bool _background;

    private void Timer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_activeGamepad == null) return;

        if (!WindowHelper.IsForeground)
        {
            if (!_background) { _background = true; sender.Interval = TimeSpan.FromMilliseconds(100); _previousState.Clear(); }
            var held = XInput.Buttons();
            bool chord = (held & XInput.START) != 0 && (held & XInput.BACK) != 0;
            if (!chord) { _chordSince = null; return; }
            _chordSince ??= DateTime.UtcNow;
            if (DateTime.UtcNow - _chordSince.Value >= SummonHold)
            {
                _chordSince = null;
                Log("View + Menu held: bringing LegionDeck to the front.");
                WindowHelper.BringToFront();
            }
            return;
        }
        if (_background)
        {
            _background = false;
            sender.Interval = TimeSpan.FromMilliseconds(16);
            // Swallow whatever is still held from the summon chord / the game.
            try { var r = _activeGamepad.GetCurrentReading(); foreach (GamepadButtons b in Enum.GetValues(typeof(GamepadButtons))) _previousState[b] = (r.Buttons & b) == b; } catch (System.Exception __ex2) { LegionDeck.Core.Services.AppLog.Swallowed(__ex2); }
            return;
        }

        _tickCount++;
        if (_tickCount % 600 == 0) Log($"[Heartbeat] Polling active. Gamepad: {_activeGamepad.GetType().Name}");

        try 
        {
            var reading = _activeGamepad.GetCurrentReading();
            var buttons = reading.Buttons;

            CheckRepeating("DPadUp", (buttons & GamepadButtons.DPadUp) == GamepadButtons.DPadUp, GamepadButton.Up);
            CheckRepeating("DPadDown", (buttons & GamepadButtons.DPadDown) == GamepadButtons.DPadDown, GamepadButton.Down);
            CheckRepeating("DPadLeft", (buttons & GamepadButtons.DPadLeft) == GamepadButtons.DPadLeft, GamepadButton.Left);
            CheckRepeating("DPadRight", (buttons & GamepadButtons.DPadRight) == GamepadButtons.DPadRight, GamepadButton.Right);
            CheckStick(reading.LeftThumbstickX, reading.LeftThumbstickY);
            CheckButton(buttons, GamepadButtons.A, GamepadButton.A);
            CheckButton(buttons, GamepadButtons.B, GamepadButton.B);
            CheckButton(buttons, GamepadButtons.X, GamepadButton.X);
            CheckButton(buttons, GamepadButtons.Y, GamepadButton.Y);
            CheckButton(buttons, GamepadButtons.Menu, GamepadButton.Menu);
            CheckButton(buttons, GamepadButtons.View, GamepadButton.View);
            CheckButton(buttons, GamepadButtons.LeftShoulder, GamepadButton.LeftShoulder);
            CheckButton(buttons, GamepadButtons.RightShoulder, GamepadButton.RightShoulder);
            CheckTrigger("LT", reading.LeftTrigger, GamepadButton.LeftTrigger);
            CheckTrigger("RT", reading.RightTrigger, GamepadButton.RightTrigger);
        }
        catch (System.Exception __ex3) { LegionDeck.Core.Services.AppLog.Swallowed(__ex3); }
    }

    // Triggers are analogue: fire once when pressed past halfway.
    private void CheckTrigger(string key, double value, GamepadButton button)
    {
        bool pressed = value > 0.5;
        _stickState.TryGetValue(key, out var was);
        if (pressed && !was) ButtonDown?.Invoke(this, button);
        _stickState[key] = pressed;
    }

    private void CheckStick(double x, double y)
    {
        UpdateStickState("StickUp", y > STICK_DEADZONE, GamepadButton.Up);
        UpdateStickState("StickDown", y < -STICK_DEADZONE, GamepadButton.Down);
        UpdateStickState("StickLeft", x < -STICK_DEADZONE, GamepadButton.Left);
        UpdateStickState("StickRight", x > STICK_DEADZONE, GamepadButton.Right);
    }

    private void UpdateStickState(string key, bool isPressed, GamepadButton button)
        => CheckRepeating(key, isPressed, button);

    // Holding a direction repeats like a keyboard: first move at once, then after 400 ms
    // every 110 ms, speeding up to every 60 ms after 1.5 s (device 29 Nov: only single
    // presses moved, so scrolling a long list meant tapping).
    private readonly Dictionary<string, (DateTime Since, DateTime Next)> _held = new();
    private static readonly TimeSpan RepeatDelay = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan RepeatSlow = TimeSpan.FromMilliseconds(110);
    private static readonly TimeSpan RepeatFast = TimeSpan.FromMilliseconds(60);

    private void CheckRepeating(string key, bool isPressed, GamepadButton button)
    {
        var now = DateTime.UtcNow;
        if (!isPressed) { _held.Remove(key); return; }

        if (!_held.TryGetValue(key, out var h))
        {
            _held[key] = (now, now + RepeatDelay);
            try { ButtonDown?.Invoke(this, button); } catch (System.Exception __ex4) { LegionDeck.Core.Services.AppLog.Swallowed(__ex4); }
            return;
        }
        if (now >= h.Next)
        {
            var interval = now - h.Since > TimeSpan.FromSeconds(1.5) ? RepeatFast : RepeatSlow;
            _held[key] = (h.Since, now + interval);
            try { ButtonDown?.Invoke(this, button); } catch (System.Exception __ex5) { LegionDeck.Core.Services.AppLog.Swallowed(__ex5); }
        }
    }

    private void CheckButton(GamepadButtons currentButtons, GamepadButtons targetButton, GamepadButton mappedButton)
    {
        bool isPressed = (currentButtons & targetButton) == targetButton;
        bool wasPressed = _previousState.TryGetValue(targetButton, out var state) && state;
        if (isPressed && !wasPressed)
        {
            try { ButtonDown?.Invoke(this, mappedButton); } catch (System.Exception __ex6) { LegionDeck.Core.Services.AppLog.Swallowed(__ex6); }
        }
        _previousState[targetButton] = isPressed;
    }
}
