# Waystone

[![Release](https://img.shields.io/github/v/release/kettarry/waystone?label=release)](https://github.com/kettarry/waystone/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-lightgrey)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)

Waystone is a Windows overlay for the Path of Exile 2 campaign. It reads zone changes from the game log and shows the next stops on your route. You check off rewards yourself. A missed reward means you visited the area but haven’t marked the reward as claimed.

Switch between English and Russian in the header. This guide covers [0.4.0](docs/releases/v0.4.0.md). For older builds, see the [notes for your version](docs/releases).

<img src="docs/screenshot-en.png" width="360" alt="Waystone showing the campaign route">

<sub>English UI. The route, tips and checklist are local data, not scraped from guide sites. <a href="docs/screenshot.png">Russian UI screenshot</a>.</sub>

## Install on Windows

Use Windows 10 or 11 (x64) with the [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). The ZIP includes .NET 10, not WebView2. Play in windowed or borderless mode. Exclusive fullscreen can hide the panel.

1. Get `Waystone-win-x64.zip` and `Waystone-win-x64.zip.sha256` from the same [GitHub release](https://github.com/kettarry/waystone/releases/latest).
2. In PowerShell, run `Get-FileHash .\Waystone-win-x64.zip -Algorithm SHA256` in the download folder. Compare the hash with the first field in the `.sha256` file. Stop if they differ. This checks for corruption, not publisher identity. The executable is unsigned and SmartScreen may warn you.
3. Create a writable folder for Waystone and extract **everything** into it. There’s no enclosing folder in the ZIP. Run `Waystone.exe` there. To update manually, quit from the tray first, then extract the verified ZIP over the old files.

## Find your way around

- **Route / Маршрут** shows zone notes, your checklist and missed rewards. Open **Profile / Профиль** in the header to choose Minion Army Infernalist, import a build or play with **No build / Без билда**. Switching profiles keeps shared campaign rewards separate from build steps.
- **Trade / Трейд** has three screens: **Whispers / Висперы**, **Price / Цена** and **Watchlist / Избранное**.
- **More / Ещё** opens **Info / Инфо** for window controls, **Updates / Обновления** for the update section in Info, and **Loot filters / Фильтры добычи**.

### Import a build and track passives

Choose **Profile → Import from PoB**, paste a Path of Building export code (not a link) and click **Import**. Waystone decodes it locally and selects the profile. You get tree targets and gems, not the author’s leveling guide. The bundled build has its own **Take now / Взять сейчас** tips.

The importer accepts `1_0` and `0_5` tree versions. Limits: 1 MiB of export code, 8 MiB of uncompressed XML, 8,192 nodes in the selected tree and 1,000 gems. Passive tracking is stricter:

1. Use a fresh `PathOfBuilding2` import with an active `1_0` tree. Reimport older profiles once. Importing the same code updates the profile but starts a new set of passive marks.
2. Confirm a local character slot (1–16). Keep a different number for each character. The last choice is a suggestion, not automatic detection. No game log is needed.
3. If prompted, download the pinned [GGG tree](https://github.com/grindinggear/poe2-skilltree-export/tree/1.0.0) (5.33 MB). Waystone checks its size and SHA-256 and can reuse the verified copy offline.
4. Choose among ordinary nodes reachable for one point from your start or marked nodes. Up to five alternatives appear per page. This is not a map, a ranking or the author’s order. Ascendancy nodes are excluded. Pick attributes yourself. Allocate the point in game, then mark the node in Waystone. To undo a mark, remove dependent marks first.

Unknown nodes, conflicting class data, unsupported mechanics or disconnected paths can prevent suggestions even when the profile imports. Waystone neither reads nor changes your in-game tree.

### Trade

**Whispers** keeps up to 50 incoming and outgoing messages matching `@From` or `@To` log lines. These can include private messages unrelated to trade. The format is not confirmed against live PoE 2 whispers. If the client omits or formats them differently, the inbox may stay empty. Reply and invite buttons only copy text. Paste and send it yourself. **Clear** clears the inbox, not the game log. This version does not dump unrecognized lines to `whisper-debug.log`. Don’t share old dumps or personal logs.

**Watchlist** is manual. Click **+ Add**, paste an official PoE 2 trade results link, check the item, league and currency, then save. Keep up to 20 searches. **Open** loads the results in your browser. Replace expired links. Waystone doesn’t poll the site or read the results.

Click **Enter prices** and save one lowest asking price per seller in the same currency, separated by spaces. Three to five prices give a median. One or two prices or **No listings** record a check without adding a price. A new median within a minute replaces the last point. **History & target** shows up to 96 points. Target badges depend on your entries, not background checks or desktop notifications.

**Price** is a separate network request. Copy English item text in game with `Ctrl+C`, then click **Check price**. Waystone reads the clipboard once and requests leagues, a search by item type (plus name for uniques) and listing details from `www.pathofexile.com/api/trade2/`. It uses the first matching softcore league, which may not be yours. Expect at most five online asking prices, not a valuation of your modifiers. Results do not populate Watchlist.

**API limitation:** these website endpoints aren’t in [GGG’s public API reference](https://www.pathofexile.com/developer/docs/reference). The client doesn’t use OAuth. GGG [limits support to documented resources](https://www.pathofexile.com/developer/docs). Do not assume approval or continued access. Requests can fail or be rate-limited.

### Loot filters

In **More → Loot filters**, choose NeverSink’s Regular or Semi-Strict filter:

- **Follow** opens the official filter page in your browser. Sign in if needed and follow it there.
- **Download** gets the pinned [1.0.0a release](https://github.com/NeverSinkDev/NeverSink-Filter-for-PoE2/releases/tag/1.0.0a) files from GitHub, not necessarily the latest version. Waystone verifies the filter and license and saves them with `SHA256SUMS`. Click **Open folder**. Open the filter directory from the game settings, copy the `.filter` there yourself, keep `LICENSE` and select the filter in game. Waystone doesn’t install filters or overwrite an existing bundle.

### Updates

**More → Updates** jumps to the update controls. “Not checked” doesn’t mean you’re up to date. When available, **Check for updates** bypasses the local cache. Startup checks are on by default and reuse a success for up to six hours or an error for five minutes. Turn them off here to skip automatic GitHub checks. Only **Update** downloads the release, verifies SHA-256 before extraction, installs it and restarts Waystone.

## Hotkeys

| Shortcut | Action |
| --- | --- |
| Ctrl+Alt+O | Show or hide Waystone |
| Ctrl+Alt+P | Toggle always on top |
| Ctrl+Alt+D | Check the price of an item you copied with Ctrl+C |
| Ctrl+Alt+T | Pass clicks through to the game or make the panel interactive again |

If Windows can’t register a shortcut, Waystone lists it in a tray warning. Right-click the tray icon to show or pin the panel, turn off **Пропускать клики** (click-through) or quit. Use **Trade → Price** if the price shortcut is unavailable.

## Game log and local files

Waystone checks `POE2_LOG` first, then `config.json` next to `Waystone.exe`, then common Steam and standalone paths. Use the full path to the file, not just its folder. Restart after changing it.

```json
{"logPath":"D:\\Games\\Path of Exile 2\\logs\\Client.txt"}
```

Waystone reads `logs\Client.txt` without changing it. Zone coverage depends on the bundled route. Character level and death counts depend on log entries. Waystone doesn’t read game memory, inject code or simulate input. The log, whispers, build codes and progress aren’t uploaded. Clipboard reads are user-triggered (paste a build or check a price). Browser links, update checks, price requests and tree or filter downloads need a connection. The campaign route works offline.

| Location | Contents |
| --- | --- |
| `%APPDATA%\Waystone` | `state.json` (progress, character stats and whispers), `watchlist.json`, `state.json.bak` (without whisper history), `watchlist.json.bak`, `window.json` (position), `settings.json` (scale, opacity and click-through), `updates.json` (preferences and check cache), `profiles.log` for profile errors |
| `%APPDATA%\Waystone\builds` | Imported profiles (`pob-*.json`) |
| `%APPDATA%\Waystone\passives` | Verified tree (`.graph`), slot preferences (`.slot`) and marks (`.json`) |
| `%LOCALAPPDATA%\Waystone` | `WebView2` browser data including language preference, `update` staging folder and `update.log` for errors |
| `%LOCALAPPDATA%\Waystone\Exports\<id>\478915313` | Filter bundle for `ns2-regular` or `ns2-semi` |

For a preview, set `POE2_SIDEKICK_DEMO=1` before launching. The **DEMO** instance cycles through simulated zones and uses `%APPDATA%\Waystone-Demo` and `%LOCALAPPDATA%\Waystone-Demo`. It doesn’t access your normal progress or game log, register global shortcuts, check prices or updates, open saved searches or launch filter actions. Demo changes stay separate. Unset the variable to launch normally.

## Development

Use the .NET 10 SDK on Windows. Run `dotnet build -c Release Sidekick.sln` and `dotnet test -c Release` from the repository root. The [release workflow](.github/workflows/release.yml) requires `docs/releases/vX.Y.Z.md` for each `vX.Y.Z` tag.

## Legal

Waystone is an independent fan project, not affiliated with or endorsed by Grinding Gear Games. Path of Exile and related marks belong to their respective owners. Review the [current terms](https://www.pathofexile.com/legal/terms-of-use-and-privacy-policy) before use.

## License

[MIT](LICENSE) © 2026 kettarry.
