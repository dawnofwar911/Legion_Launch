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
.\LegionDeck.GUI\bin\x64\Debug\net8.0-windows10.0.19041.0\LegionDeck.GUI.exe
```

Run from the Debug folder for day-to-day testing; Smart App Control often blocks unsigned `publish` builds.

## Sign-in and stored data
Each store is signed into once through an embedded WebView2 window. Session tokens and cookies are kept in `%LOCALAPPDATA%\LegionDeck\AuthTokens`, **encrypted with Windows DPAPI** for the current Windows user. Files from older builds are encrypted automatically the first time they are read, so you don't need to sign in again after upgrading.

Logs: `%LOCALAPPDATA%\LegionDeck\startup.log`.

## Roadmap
See [GEMINI.md](GEMINI.md).
