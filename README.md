<p align="center"><img src="docs/logo.png" width="96" alt="LegionDeck logo"></p>

# LegionDeck

A unified, controller-first game launcher for the **Lenovo Legion Go 2** (Windows 11).

## What it does
- **One library** across Steam, Xbox / Game Pass, Epic, EA app (incl. EA Play), Ubisoft Connect (incl. Ubisoft+), Battle.net and locally installed games, with SteamGridDB artwork.
- **Wishlist intelligence**: your Steam wishlist cross-checked against Game Pass, EA Play and Ubisoft+ (via IsThereAnyDeal), so you know what you can already play.
- **Handheld-first UI**: WinUI 3, full gamepad navigation.
- **Hardware control via GoTweaks** (in progress): TDP, fans, RGB, controller settings and the in-game overlay come from the GoTweaks helper and Game Bar widget rather than being reimplemented here.

## Projects
| Project | Purpose |
|---|---|
| `LegionDeck.Core` | Store integrations, auth, library, metadata, launch strategies |
| `LegionDeck.GUI` | WinUI 3 front end |
| `LegionDeck.CLI` | Command-line tool for testing and debugging the Core |

## Build
Requires Windows 11, the .NET 8 SDK and the WebView2 runtime.

```powershell
dotnet build LegionDeck.sln -p:Platform=x64
```

## Install / update on the device
One command builds Release and installs to `C:\Program Files\LegionDeck`. It asks for admin once, closes any running copy, adds a Start menu shortcut and prints the installed version:

```powershell
.\scripts\deploy.ps1 -Pull -Run   # pull main, build, install, launch
.\scripts\deploy.ps1              # install what you have checked out
```

Installing under Program Files is also what lets the GoTweaks helper trust LegionDeck, with no registry entry needed. Every push to `main` and every PR is built on GitHub Actions (Windows), and the ready-to-copy build is attached to the run as `LegionDeck-win-x64`.

## Boot straight into LegionDeck
- **Settings > Start LegionDeck when I sign in** adds a per-user start-up entry. LegionDeck runs without admin rights, so there's no UAC prompt.
- It opens full screen by default (F11 or Settings toggles it). Controller: LB/RB switch tabs, LT/RT page, A select, B back, Y search, X quick play, Menu opens the system menu (desktop, full screen, quit). Power, TDP and display settings live in the GoTweaks Game Bar widget.
- **Xbox mode home app:** Windows only lists OEM-approved apps there. Until LegionDeck is packaged for it, use [OmniConsole](https://github.com/8bit2qubit/OmniConsole): add `C:\Program Files\LegionDeck\LegionDeck.GUI.exe` as a custom platform and pick it as the platform to launch.

## API keys
Only a **Steam Web API key** is worth adding (Settings), so LegionDeck can read your Steam library even if your game details are private. Artwork (SteamGridDB), prices/subscriptions (IsThereAnyDeal) and descriptions (IGDB) go through LegionDeck's proxy, a Supabase Edge Function in `proxy/supabase/functions/legiondeck-proxy`, which holds those keys server-side. You can still enter your own under Settings > Advanced.

## CLI
```powershell
& "C:\Program Files\LegionDeck\LegionDeck.CLI.exe" gotweaks-status       # live mode/TDP/fan from GoTweaks
& "C:\Program Files\LegionDeck\LegionDeck.CLI.exe" gotweaks-games        # GoTweaks' "always a game" list
& "C:\Program Files\LegionDeck\LegionDeck.CLI.exe" gotweaks-unregister <full exe path>
```

## Sign-in and stored data
Each store is signed into once through an embedded WebView2 window. Session tokens and cookies are kept in `%LOCALAPPDATA%\LegionDeck\AuthTokens`, **encrypted with Windows DPAPI** for the current Windows user. Files from older builds are encrypted automatically at start-up, so upgrading doesn't sign you out.

Logs: `%LOCALAPPDATA%\LegionDeck\startup.log` (rotated to `startup.log.1` past 2 MB). Set `LEGIONDECK_VERBOSE=1` to also log every process start/stop.

## Roadmap
See [GEMINI.md](GEMINI.md).
