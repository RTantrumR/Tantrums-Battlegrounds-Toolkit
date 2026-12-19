# Tantrum's Battlegrounds Toolkit

**English** | [Українська](README.ua.md)

A free overlay for Hearthstone Battlegrounds on Windows: opponents' MMR, tavern tiers and minion types by every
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

The toolkit runs under Wine or Proton, in the same Wine prefix as Battle.net and Hearthstone. It was tested with
Proton Experimental through Lutris on a Wayland desktop. Wine Mono, which comes with Wine and Proton, runs it: you do
not need to install .NET.

### Install

1. Install Battle.net and Hearthstone in a Wine prefix, for example with the Battle.net installer of Lutris.
2. Run `TantrumsBattlegroundsToolkit-Setup-X.Y.Z.exe` in the same prefix (Lutris: *Run EXE inside Wine prefix*).
3. Add the toolkit as a game with the same prefix and runner. Its program is
   `drive_c/users/<user>/AppData/Local/Programs/TantrumsBattlegroundsToolkit/TantrumsToolkitStandalone.exe`. Under
   Proton the user is `steamuser`.

### Start in this order

1. Start Battle.net.
2. Start the toolkit.
3. Start Hearthstone from that Battle.net window. To restart the game later, use the same Battle.net window.

Lutris and Proton start every launch in its own sandbox. The toolkit reads the game through the Wine server, and the
Wine server runs in the sandbox of the first program started in the prefix. When Hearthstone runs in another sandbox,
the toolkit cannot read it: the overlay stays empty and `userdata\standalone.log` next to the toolkit says
`mono runtime module not loaded`. Close everything and start again in this order.

### Close

Exit the toolkit from its tray menu. The *Stop* button of Lutris stops every program in the prefix, Hearthstone too.

### The overlay on tiling and Wayland desktops

The overlay is a transparent window over the game, titled `Tantrum's BG Toolkit - Overlay`. Wine usually shows it as
an unmanaged window that stays on top. If your window manager manages it (it moves to another workspace, gets a gap at
the top or takes the focus), add a window rule for that title: floating, pinned above other windows, not focused when
it opens, at position 0,0.

Under Wine the overlay fades when Hearthstone is not the active window. Wine cannot tell whether the game is on your
current workspace.

### Tray icon

Wine shows tray icons in its own small window, which a full-screen game can hide. To open the settings, press `F3` in
the game and click the gear button of the card search.

### Mods (BepInEx)

BepInEx mods load through the `winhttp.dll` next to `Hearthstone.exe`. Wine uses its own built-in `winhttp.dll`
unless you tell it otherwise, so set an override for Hearthstone only:

```sh
WINEPREFIX=/path/to/prefix wine reg add 'HKCU\Software\Wine\AppDefaults\Hearthstone.exe\DllOverrides' /v winhttp /d native,builtin /f
```

With Proton, use the `wine` of your Proton version (`files/bin/wine`). In `winecfg` the same setting is
*Applications → Add application → Hearthstone.exe*, then *Libraries → winhttp → Native then Builtin*. Restart
Hearthstone. `BepInEx\LogOutput.log` in the Hearthstone folder lists the mods that loaded.

### Known limits

- Settings pages open more slowly than on Windows, in about 0.1 to 0.3 seconds.
- Windows' icon font is missing, so the settings draw their icons as shapes.

## Privacy

The toolkit downloads card data, card art, the mods list and notices from hsbg.cards and checks GitHub for a new
release. If you leave **Match data** on (the Setup asks; **Settings → Match data** has the same switch), each Solos
match sends a short report to hsbg.cards for community statistics: the lobby's heroes, minion types and places, your
rating and your final board, with no names, neither yours nor your opponents'. Full text: hsbg.cards'
[privacy policy](https://hsbg.cards/privacy#match-stats).

## Uninstall

Remove "Tantrum's Battlegrounds Toolkit" under Windows **Settings → Apps**. Settings and the card-art cache live in
`%APPDATA%\TantrumsBattlegroundsToolkit\`; delete that folder too to remove everything.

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
