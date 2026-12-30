# Waystone

![Waystone](docs/media/banner.svg)

[![Latest release](https://img.shields.io/github/v/release/kettarry/waystone?display_name=tag&sort=date&style=flat)](https://github.com/kettarry/waystone/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/kettarry/waystone/ci.yml?branch=main&label=CI&style=flat)](https://github.com/kettarry/waystone/actions/workflows/ci.yml?query=branch%3Amain)
[![License](https://img.shields.io/github/license/kettarry/waystone?style=flat)](LICENSE)

**English** · [Русский](README.ru.md) | **[Download and checksum](https://github.com/kettarry/waystone/releases/latest)** · [Quick start](#install-on-windows) · [Guide](docs/guide.md) · [Issues](https://github.com/kettarry/waystone/issues)

Follow the Path of Exile 2 campaign in a Windows overlay. Waystone reads zone changes from the game log and shows the next stops. You mark rewards yourself. A missed reward means you visited the area but did not check it off.

> [!NOTE]
> Waystone is an independent companion for Path of Exile 2. The only game file it reads is the `Client.txt` log. It never modifies game files, reads the game’s process memory, injects code or simulates input.
>
> Waystone is not affiliated with or endorsed by Grinding Gear Games (GGG). See [GGG’s Terms of Use](https://www.pathofexile.com/legal/terms-of-use-and-privacy-policy).

**Windows 10 or 11 x64 · WebView2 · English and Russian**

<a href="docs/screenshot-en.png"><img src="docs/screenshot-en.png" width="360" alt="Waystone campaign route in English"></a>

Switch languages in the header. [View the Russian panel](docs/screenshot.png) or [try a separate demo](docs/guide.md#demo). The route, tips and checklist use local data, not content scraped from guide sites.

## Install on Windows

Use Windows 10 or 11 (x64) with the [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). The ZIP includes .NET 10, not WebView2. Play in windowed or borderless mode. Exclusive fullscreen can hide the panel.

1. Get `Waystone-win-x64.zip` and `Waystone-win-x64.zip.sha256` from the same [GitHub release](https://github.com/kettarry/waystone/releases/latest).
2. In PowerShell, run `Get-FileHash .\Waystone-win-x64.zip -Algorithm SHA256` in the download folder. Compare the hash with the first field in the `.sha256` file. Stop if they differ. This checks for corruption, not publisher identity. The executable is unsigned and SmartScreen may warn you.
3. Create a writable folder for Waystone and extract **everything** into it. There’s no enclosing folder in the ZIP. Run `Waystone.exe` there. To update manually, quit from the tray first, then extract the verified ZIP over the old files.

Open **Route** to see your next stop. Press `Ctrl+Alt+O` to hide or show the panel.

[Build profiles](docs/guide.md#import-a-build-and-track-passives) · [Trade](docs/guide.md#trade) · [Updates](docs/guide.md#updates) · [Hotkeys](docs/guide.md#hotkeys) · [Game log and privacy](docs/guide.md#game-log-and-local-files)

[Release notes](docs/releases) · [Development](docs/guide.md#development) · [MIT license](LICENSE)

Path of Exile and related marks belong to their respective owners.