# Waystone

[![Release](https://img.shields.io/github/v/release/kettarry/waystone?label=release)](https://github.com/kettarry/waystone/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-lightgrey)]()
[![.NET](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)

Waystone is a small Windows overlay for the Path of Exile 2 campaign. It follows your chosen leveling build through the acts, ticks off objectives and looks up an item without leaving the game. The interface and the bundled guide notes ship in **English and Russian** — switch with `RU | EN` in the header.

The bundled leveling profile is **Minion Army Infernalist**. You can import another build from a Path of Building share code or use the campaign route without a build. An imported code supplies build targets, not a leveling guide.

<img src="docs/screenshot-en.png" width="360" alt="Waystone showing the campaign route">

<sub>English UI. The route, tips and checklist are local data, not scraped from guide sites. <a href="docs/screenshot.png">Russian UI screenshot</a>.</sub>

## Features

- Current area, area level, route notes and a persistent campaign checklist.
- Optional build profiles and a "Get now" list for the bundled build, including which skill takes each supported gem.
- Read-only whisper inbox with copy-only reply and invite shortcuts. Character level and death counts depend on what the client writes to the log.
- Resizable, pinnable window with a tray menu and global hotkeys.
- On-demand price lookup for a copied item, with up to five online listings.
- Optional startup checks for new releases. Installation and restart require a click.

## How it works

A .NET 10 WinForms host displays bundled HTML in WebView2. Waystone opens `logs/Client.txt` read-only and matches zone changes against local guide data. It does not inject code, read game memory, simulate input or automate gameplay. Price checks read the clipboard only on request and send a search based on the item type and, for uniques, its name to the official trade service. The game log is not uploaded.

## Requirements

- Windows 10 or 11, x64.
- [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). The self-contained .NET build **does not include WebView2**.
- Internet access for trade and updates only.

## Install & Run

1. Download `Waystone-win-x64.zip` and its `.sha256` file from [Releases](https://github.com/kettarry/waystone/releases/latest). Compare the checksum with `Get-FileHash .\Waystone-win-x64.zip -Algorithm SHA256` in PowerShell.
2. Extract the entire archive into a writable folder of its own. Keep the files together.
3. Run `Waystone.exe`. Use the tray menu to show the panel or quit.

The executable is **not code-signed**. Windows SmartScreen may warn on first launch. Only use releases from this repository.

In the Info panel you can see the installed version and run update checks manually. A manual check bypasses the local cache. Startup checks are enabled by default and reuse a successful result for up to six hours or an error for up to five minutes. The update button downloads, verifies and restarts. The updater downloads only over HTTPS from GitHub and its asset hosts and verifies SHA-256 before extraction. A checksum detects corruption, not a compromised publisher. See `%LOCALAPPDATA%\Waystone\update.log` for errors.

## Hotkeys

| Shortcut | Action |
| --- | --- |
| Ctrl+Alt+O | Show or hide Waystone |
| Ctrl+Alt+P | Toggle always on top |
| Ctrl+Alt+D | Check the price of an item you copied with Ctrl+C |

## Config

Waystone checks `POE2_LOG` first, then `config.json` next to `Waystone.exe`, then common Steam and standalone paths. Use the full path to the file, not just its folder. Restart after changing it.

```json
{"logPath":"D:\\Games\\Path of Exile 2\\logs\\Client.txt"}
```

Window position, checklist, UI language and update preferences live in `%APPDATA%\Waystone`. For a preview without the game, set `POE2_SIDEKICK_DEMO=1` before launch — the panel marks itself `DEMO`, so simulated zones are never mistaken for the game.

## Limitations

Use windowed or borderless mode; exclusive fullscreen can hide the overlay. Zone coverage depends on the bundled route and log format. Price checks expect English item text and use the first matching softcore league. They do not value individual modifiers. Trade availability and rate limits apply. Path of Building share codes can already be decoded in the code base, but the passive-tree walkthrough has no interface yet.

## Development

Use the .NET 10 SDK on Windows. Run `dotnet build -c Release` and `dotnet test` from the repository root. Official releases are built only by the [release workflow](.github/workflows/release.yml) from `vX.Y.Z` tags.

## Legal

Waystone is an independent fan project, not affiliated with or endorsed by Grinding Gear Games. Path of Exile and related marks belong to their respective owners. Waystone is designed to follow the game's third-party tool rules. Review the [current terms](https://www.pathofexile.com/legal/terms-of-use-and-privacy-policy) before use.

## License

[MIT](LICENSE) © 2026 kettarry.
