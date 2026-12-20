<p align="right">
  <strong>English</strong> | <a href="README.ru.md">Русский</a>
</p>

# AutoGameFinder for Playnite

**AutoGameFinder** is a Generic Plugin for [Playnite](https://playnite.link/) (Desktop 10.67+) that automatically scans your local game folders, filters out technical executables, highlights newly added games first, and lets you add them to your library in one click with default categories, icons, and automatic metadata.

![AutoGameFinder Preview](Resources/Repository/PreviewEN.png)

## Features

- **Fast Discovery & Newest-First Sorting:** Scans one or more root folders (including nested genre/group folders like `D:\Games\RPG\GameName`) and sorts newly unpacked/installed games to the top.
- **Smart Executable Scoring Engine:**
  - Automatically filters out installers, redistributables, crash handlers, and technical subfolders (`_CommonRedist`, `DirectX`, `EasyAntiCheat`, `UnityCrashHandler*`, `unins*`, `vcredist*`, etc.).
  - Inspects PE metadata (`FileVersionInfo`), recognizes engine patterns (Unreal `*-Win64-Shipping.exe`, Unity `*_Data`, Godot `.pck`, RPG Maker / Ren'Py), matches folder names & acronyms (e.g., `CP2077.exe` in `Cyberpunk 2077`), prefers 64-bit executables, and supports custom blacklist/whitelist wildcard rules.
- **One-Click Import with Default Categories:**
  - Configure default categories (e.g., *Currently Playing*) that are pre-selected only for games added through AutoGameFinder without touching games imported by other library plugins.
  - Edit the cleaned game title, switch the `.exe`, or tweak categories directly on each tile before clicking **Add**.
- **Automatic Icons & Metadata:** Extracts the `.exe` icon and optionally downloads cover art and metadata in the background via your installed Playnite metadata plugins.
- **Library Deduplication & Ignore List:** Already-added games are automatically hidden, and unwanted folders can be hidden in one click (and restored anytime in Settings).
- **Localization:** Full UI localization in 14 languages: English (`en_US`), Russian (`ru_RU`), Simplified & Traditional Chinese (`zh_CN`, `zh_TW`), Spanish (`es_ES`), Portuguese (`pt_BR`), German (`de_DE`), French (`fr_FR`), Japanese (`ja_JP`), Korean (`ko_KR`), Polish (`pl_PL`), Italian (`it_IT`), Turkish (`tr_TR`), and Ukrainian (`uk_UA`).

![AutoGameFinder Settings](Resources/Repository/SettingsEN.png)

## Installation

### Option 1: Manual installation (`.pext`)
1. Download the latest `AutoGameFinder_*.pext` file from [Releases](https://github.com/SlavaVas/AutoGameFinder/releases).
2. Drag and drop the `.pext` file into the Playnite window (or double-click it) and confirm installation.
3. Restart Playnite.

### Option 2: Playnite Add-ons Browser
Once published in the Playnite Add-on Database, open **Playnite → Add-ons → Browse → Generic** and search for **AutoGameFinder**.

## Quick Start

1. Open **Playnite → Add-ons → Extension settings → Generic → AutoGameFinder**.
2. Add one or more root folders where your games are stored.
3. *(Optional)* Select your default categories (e.g., *Currently Playing*) in the **Import & Categories** tab.
4. Click the **Quick Add** icon on Playnite's sidebar (or **Main Menu → Extensions → Quick Add**) to view newly discovered games and add them in one click.

## Building from Source

Requires [.NET SDK](https://dotnet.microsoft.com/) on Windows:

```powershell
.\build-pext.ps1
```

The packaged `.pext` file will be created in `dist/`.

## License

MIT License — see [LICENSE](LICENSE).
