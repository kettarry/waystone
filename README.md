# Waystone

Waystone is a small Windows overlay for the Path of Exile 2 campaign. Follow the Minion Army Infernalist route, tick off objectives and look up an item without leaving the game. The interface and guide are in Russian.

![Waystone showing the campaign route in demo mode](docs/screenshot.png)

## Features

- Current area, area level, route notes and a persistent campaign checklist.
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

In **Инфо**, disable startup checks or check manually. Checks share a six-hour cache, including errors. Choose **Обновить** to download, verify and restart. The updater downloads only over HTTPS from github.com and its GitHub asset hosts and verifies SHA-256 before extraction. A checksum detects corruption, not a compromised publisher. See `%LOCALAPPDATA%\Waystone\update.log` for errors.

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

Window position, checklist and update preferences live in `%APPDATA%\Waystone`. For a preview without the game, set `POE2_SIDEKICK_DEMO=1` before launch.

## Limitations

Use windowed or borderless mode; exclusive fullscreen can hide the overlay. Zone coverage depends on the bundled route and log format. Price checks expect English item text and use the first matching softcore league. They do not value individual modifiers. Trade availability and rate limits apply.

## Development

Use the .NET 10 SDK on Windows. Run `dotnet build -c Release` and `dotnet test` from the repository root. Official releases are built only by the [release workflow](.github/workflows/release.yml) from `vX.Y.Z` tags.

## Legal

Waystone is an independent fan project, not affiliated with or endorsed by Grinding Gear Games. Path of Exile and related marks belong to their respective owners. Waystone is designed to follow the game's third-party tool rules. Review the [current terms](https://www.pathofexile.com/legal/terms-of-use-and-privacy-policy) before use.

## License

[MIT](LICENSE) © 2026 kettarry.
