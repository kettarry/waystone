# Waystone

[![Release](https://img.shields.io/github/v/release/kettarry/waystone?label=release)](https://github.com/kettarry/waystone/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-lightgrey)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)

Waystone is a Windows overlay for the Path of Exile 2 campaign. It reads zone changes from the game log and shows the next stops on your route. You check off rewards yourself. A missed reward means you visited the area but haven’t marked the reward as claimed.

> [!NOTE]
> Waystone is an independent companion for Path of Exile 2. The only game file it reads is the `Client.txt` log. It never modifies game files, reads the game’s process memory, injects code or simulates input.
>
> Waystone is not affiliated with or endorsed by Grinding Gear Games (GGG). See [GGG’s Terms of Use](https://www.pathofexile.com/legal/terms-of-use-and-privacy-policy).

Switch between English and Russian in the header. See the [0.5.0 notes](docs/releases/v0.5.0.md) or the [notes for your version](docs/releases).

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
- **More / Ещё** opens **Info / Инфо** for window controls or **Updates / Обновления** to jump to the update controls in Info.

The bundled Infernalist route now includes hints for Acts 2–6. It highlights one next step at a time. Before switching to Skeletal Arsonist, check that you can use the gem and have enough Spirit for the new lineup. Confirm that step yourself, or stay with Sniper.

Waystone no longer includes loot filter tools. It leaves any filters you already installed alone.

### Import a build and track passives

Choose **Profile → Import from PoB**, paste a Path of Building export code (not a link) and click **Import**. Waystone decodes it locally and selects the profile. You get tree targets and gems, not the author’s leveling guide or the bundled build’s route steps.

The importer accepts `1_0` and `0_5` tree versions. Limits: 1 MiB of export code, 8 MiB of uncompressed XML, 8,192 nodes in the selected tree and 1,000 gems. Passive tracking is stricter:

1. Use a fresh `PathOfBuilding2` import with an active `1_0` tree. Reimport older profiles once. Importing the same code updates the profile but starts a new set of passive marks.
2. Open **PoB passives · 1.0**, pick a local character slot (1–16) and choose **Confirm slot**. Keep a different number for each character. The last choice is a suggestion, not automatic detection. No game log is needed.
3. If prompted, download the pinned [GGG tree](https://github.com/grindinggear/poe2-skilltree-export/tree/1.0.0) (5.33 MB). Waystone checks its size and SHA-256 and can reuse the verified copy offline.
4. Choose among ordinary nodes reachable for one point from your start or marked nodes. Up to five alternatives appear per page. The list is not a ranking or the author’s leveling order. Ascendancy nodes are excluded. Pick attributes yourself. Allocate the point in game, then mark the node in Waystone. To undo a mark, remove dependent marks first.

When the verified tree has usable coordinates, you can expand a diagram inside a choice’s row. It shows just the starting or marked node and the target, not a leveling path. Opening it doesn’t mark the node. If the diagram is unavailable, you can still use the list.

Unknown nodes, conflicting class data, unsupported mechanics or disconnected paths can prevent suggestions even when the profile imports. Waystone neither reads nor changes your in-game tree.

### Trade

**Whispers** keeps up to 50 incoming and outgoing messages matching `@From` or `@To` log lines. These can include private messages unrelated to trade. The format is not confirmed against live PoE 2 whispers. If the client omits or formats them differently, the inbox may stay empty. Reply and invite buttons only copy text. Paste and send it yourself. **Clear** clears the inbox, not the game log. This version does not dump unrecognized lines to `whisper-debug.log`. Don’t share old dumps or personal logs.

**Watchlist** is manual. Click **+ Add**, paste an official PoE 2 trade results link, check the item, league and currency, then save. Keep up to 20 searches. **Open** loads the results in your browser. Replace expired links. Waystone doesn’t poll the site or read the results.

Click **Enter prices** and save one lowest asking price per seller in the same currency, separated by spaces. Three to five prices give a median. One or two prices or **No listings** record a check without adding a price. A new median within a minute replaces the last point. **History & target** shows up to 96 points. Target badges depend on your entries, not background checks or desktop notifications.

**Price** shows the item, not listings. Hover over an item in the English client, press `Ctrl+C`, then `Ctrl+Alt+D`. Waystone reads the clipboard once and shows the name, base and rarity locally. Copy the name or base with a separate click. **Open PoE 2 Trade** opens `https://www.pathofexile.com/trade2` in your browser without sending clipboard contents or a query. Paste the text, choose your league and compare listings there. Nothing is added to Watchlist automatically.

### Updates

Open **More → Updates**. If **Update** is already visible, you can skip the check. Otherwise, choose **Check for updates** to bypass the local cache. “Not checked” doesn’t mean you’re up to date. Only **Update** downloads the release, verifies SHA-256 before extraction, installs it and restarts Waystone.

**Check on startup** is on by default. Waystone reuses a successful check for up to six hours or an error for five minutes. Turn it off to skip automatic GitHub checks.

## Hotkeys

| Shortcut | Action |
| --- | --- |
| Ctrl+Alt+O | Show or hide Waystone |
| Ctrl+Alt+P | Toggle always on top |
| Ctrl+Alt+D | Parse a copied English item locally and show Trade → Price |
| Ctrl+Alt+T | Pass clicks through to the game or make the panel interactive again |

If Windows can’t register a shortcut, Waystone lists it in a tray warning. Right-click the tray icon to show or pin the panel, turn off **Пропускать клики** (click-through) or quit. Without the shortcut, use **Trade → Price → Open PoE 2 Trade** and enter the item manually in the browser.

## Game log and local files

Waystone checks `POE2_LOG` first, then `config.json` next to `Waystone.exe`, then common Steam and standalone paths. Use the full path to the file, not just its folder. Restart after changing it.

```json
{"logPath":"D:\\Games\\Path of Exile 2\\logs\\Client.txt"}
```

Zone coverage depends on the bundled route. Character level and death counts depend on log entries. Waystone doesn’t upload your log, whispers, build codes, copied items or progress. It reads the clipboard when you paste a build or press `Ctrl+Alt+D` for an item. Opening trade links, downloading the passive tree, checking for updates and downloading releases require an internet connection. The campaign route and item parsing work offline.

| Location | Contents |
| --- | --- |
| `%APPDATA%\Waystone` | `state.json` (progress, character stats and whispers), `watchlist.json`, `state.json.bak` (without whisper history), `watchlist.json.bak`, `window.json` (position), `settings.json` (scale, opacity and click-through), `updates.json` (preferences and check cache), `profiles.log` for profile errors |
| `%APPDATA%\Waystone\builds` | Imported profiles (`pob-*.json`) |
| `%APPDATA%\Waystone\passives` | Verified tree (`.graph`), slot preferences (`.slot`) and marks (`.json`) |
| `%LOCALAPPDATA%\Waystone` | `WebView2` browser data including language preference, `update` staging folder and `update.log` for errors |


For a preview, set `POE2_SIDEKICK_DEMO=1` before launching. The **DEMO** instance cycles through simulated zones and uses `%APPDATA%\Waystone-Demo` and `%LOCALAPPDATA%\Waystone-Demo`. It doesn’t access your normal progress or game log, register global shortcuts, check for updates or open trade links or saved searches. Demo changes stay separate. Unset the variable to launch normally.

## Development

Use the .NET 10 SDK on Windows. Run `dotnet build -c Release Sidekick.sln` and `dotnet test -c Release` from the repository root. The [release workflow](.github/workflows/release.yml) requires `docs/releases/vX.Y.Z.md` for each `vX.Y.Z` tag.

## Legal

Path of Exile and related marks belong to their respective owners.

## License

[MIT](LICENSE) © 2026 kettarry.
