# Waystone guide

**English** · [Русский](guide.ru.md) | [Install](../README.md#install-on-windows) · [0.5.0 notes](releases/v0.5.0.md) · [Hotkeys](#hotkeys)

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

**Watchlist** is manual. Click **+ Add** and paste an official PoE 2 trade results link. Check the league from the link. Enter the item name and currency, then save. Keep up to 20 searches. **Open** loads the results in your browser. Replace expired links. Waystone doesn’t poll the site or read the results.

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

## Demo

Open PowerShell in the folder that contains `Waystone.exe`. Run these lines in the same window:

```powershell
$env:POE2_SIDEKICK_DEMO = '1'
Start-Process .\Waystone.exe
Remove-Item Env:POE2_SIDEKICK_DEMO
```

The last line clears the variable for future launches. To return to normal mode, close the demo and open `Waystone.exe` again.

The **DEMO** instance cycles through simulated zones and uses `%APPDATA%\Waystone-Demo` and `%LOCALAPPDATA%\Waystone-Demo`. It doesn’t access your normal progress or game log, register global shortcuts, check for updates or open trade links or saved searches. The demo cannot download the GGG tree. Demo changes stay separate.

## Development

Use the .NET 10 SDK on Windows. Run `dotnet build -c Release Sidekick.sln` and `dotnet test -c Release` from the repository root. The [release workflow](../.github/workflows/release.yml) requires `docs/releases/vX.Y.Z.md` for each `vX.Y.Z` tag.

## Legal

Path of Exile and related marks belong to their respective owners.

## License

[MIT](../LICENSE) © 2026 kettarry.
