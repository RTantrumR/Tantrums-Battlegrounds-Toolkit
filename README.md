# Tantrum's Battlegrounds Toolkit

**English** | [Українська](README.ua.md)

A free overlay for Hearthstone Battlegrounds on Windows, and on Linux through Wine or Proton: opponents' MMR, tavern tiers and minion types by every
portrait, their last boards, your session's rating, Dark Gifts and an `F3` card search. It runs on its own, with no
Hearthstone Deck Tracker or other tracker needed, and also beside HDT or Firestone.

**Features, pictures and the download: [hsbg.cards/plugin](https://hsbg.cards/plugin)**

![The toolkit over a Battlegrounds match](assets/toolkit.png)

## Install

Windows. On Linux, see [Linux (Wine / Proton)](#linux-wine--proton). Run Hearthstone in **Borderless** or
**Windowed** mode.

1. Download `TantrumsBattlegroundsToolkit-Setup-X.Y.Z.exe` from
   [Releases](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/releases/latest) or from
   [hsbg.cards/plugin](https://hsbg.cards/plugin).
2. Run it. If Windows SmartScreen warns about an unknown publisher, click *More info → Run anyway*.
3. Start Hearthstone. The toolkit lives in the Windows tray: click its icon for the settings, press `F3` in the game
   for the card search.

Coming from the HDT plugin? Run the same Setup: it switches the old plugin off, so nothing shows twice.

Updates: an auto-updater(on by default) updates when you're out of match 24 hours after an update is live on github and shows a popup opening in-app updates descriptions. If auto-updates are turned off, the bell next to the in-game search button says when a new version is out ; updating manually is the same as Setup. [Release notes](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/releases)

## Linux (Wine / Proton)

> **New, and still in testing.** There is now a ready-made download for Linux:
> [1.6.0 for Linux through Wine](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/releases/tag/v1.6.0-wine).

The toolkit is a Windows program. On Linux it runs through Wine or Proton, the same one that runs your Hearthstone
(Lutris, Steam, Heroic or Wine itself).

### Install

You need Battle.net and Hearthstone already working.

1. Download `tantrums-toolkit-1.6.0-linux-wine.tar.gz` from [that release](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/releases/tag/v1.6.0-wine) and unpack it.
2. Start Battle.net the way you always do, then run in the unpacked folder:

   ```sh
   ./install.sh
   ```

3. Go through the Setup window that opens.

From then on, start Battle.net and open **Tantrum's Battlegrounds Toolkit** from your applications menu. In the game,
press `F3` for the card search; its gear button opens the settings.

In the settings, under **App & updates**, switch off **Install updates automatically**. Otherwise the next Windows
release replaces this build, and that release may not have the Wine fixes yet.

**Remove:** `./install.sh --uninstall`, with Battle.net open.

### Or build it yourself

You also need `git` and the .NET SDK 8 or newer from your distribution.

1. Download the source and build it:

   ```sh
   git clone -b wine-proton https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit.git
   cd Tantrums-Battlegrounds-Toolkit
   dotnet build Standalone/Standalone.csproj -c Release
   ```

2. Start Battle.net the way you always do, then run:

   ```sh
   ./installer/linux/install.sh
   ```

**Update:** exit the toolkit, run `git pull`, then build and run `install.sh` again. **Remove:**
`./installer/linux/install.sh --uninstall`.

<details>
<summary>If something doesn't work</summary>

- **The toolkit doesn't start.** It needs Wine Mono. Proton has it; with your distribution's own Wine it can be a
  separate package, usually `wine-mono`.
- **The overlay stays empty.** Close the toolkit, Hearthstone and Battle.net. Start Battle.net, then the toolkit, then
  Hearthstone from that Battle.net window.
- **The overlay moves to another workspace, has a gap at the top or takes the focus.** Add a rule in your window
  manager for the title `Tantrum's BG Toolkit - Overlay`: floating, above other windows, not focused when it opens, at
  position 0,0.
- **The overlay fades.** Under Wine it does whenever Hearthstone is not the active window.
- **Battle.net runs in a Flatpak** (Bottles, Flatpak Lutris). `install.sh` can't join it yet.
- **BepInEx mods don't load.** In `winecfg` for the game's prefix: *Applications → Add application →
  Hearthstone.exe*, then *Libraries → winhttp → Native then Builtin*. Restart Hearthstone.

Something else? [Open an issue](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/issues) with your
distribution, desktop, and Wine or Proton version, and attach `~/.local/share/tantrums-bg-toolkit/run.log` and
`userdata/standalone.log` from the toolkit's folder in the game's prefix.

</details>

## Privacy

The toolkit downloads card data, card art, the mods list and notices from hsbg.cards and checks GitHub for a new
release. If you leave **Match data** on (the Setup asks; **Settings → Match data** has the same switch), each Solos
match sends a short report to hsbg.cards for community statistics: the lobby's heroes, minion types and places, your
rating and your final board, with no names, neither yours nor your opponents'. Full text: hsbg.cards'
[privacy policy](https://hsbg.cards/privacy#match-stats).

## Uninstall

Remove "Tantrum's Battlegrounds Toolkit" under Windows **Settings → Apps**. It asks whether to delete your
settings, match records and downloaded card art too; if you keep them, they stay in the `userdata` folder where the
toolkit was installed.

## Building from source

See [BUILDING.md](BUILDING.md). Corrections to the toolkit's own texts are welcome as edits to
`HsbgCardLookup/data/ui/<language>.json`.

## No Russian

The toolkit is not made in Russian and never will be. A build, fork, clone or any other work based on this code that
adds Russian is not supported in any way:

- Issues, pull requests and messages about such a build, or sent from one, are closed without an answer.
- Such a build is not Tantrum's Battlegrounds Toolkit and must not present itself as it. The author reserves the right
  to take any step the law and the hosting platforms' rules allow against it.

## Forks and your own builds

New languages and fixes are welcome as pull requests to this repository. If you release a version of your own, it is
yours, not this toolkit: it needs its own name, its own install id and, if signed, your own certificate, never
"Tantrum's Battlegrounds Toolkit", "TantrumUA", "RTantrumR" or "hsbg.cards". Its repository's name and description
must say it is not affiliated with or supported by the original author. The exact terms are in [NOTICE](NOTICE)
("Additional terms").

## License

[GNU General Public License v3.0](LICENSE). See [NOTICE](NOTICE) for what it covers and for third-party components.
Versions up to and including 1.1.0 were published under the Apache License 2.0.

MMR showcase is inspired by [HDT-BGMMRPlugin](https://github.com/Reign-in-blood/HDT-BGMMRPlugin) and was made in
cooperation with the author.

Hearthstone is a trademark of Blizzard Entertainment, Inc. This is an unofficial, fan-made tool, not affiliated with
or endorsed by Blizzard.
