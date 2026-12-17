# Tantrum's Battlegrounds Toolkit

**English** | [Українська](README.ua.md)

A free overlay for Hearthstone Battlegrounds on Windows: opponents' MMR, tavern tiers and minion types by every
portrait, their last boards, your session's rating, Dark Gifts and an `F3` card search. It runs on its own, with no
Hearthstone Deck Tracker or other tracker needed, and also beside HDT or Firestone.

**Features, pictures and the download: [hsbg.cards/plugin](https://hsbg.cards/plugin)**

![The toolkit over a Battlegrounds match](assets/toolkit.png)

## Install

Windows only. Run Hearthstone in **Borderless** or **Windowed** mode.

1. Download `TantrumsBattlegroundsToolkit-Setup-X.Y.Z.exe` from
   [Releases](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/releases/latest) or from
   [hsbg.cards/plugin](https://hsbg.cards/plugin).
2. Run it. If Windows SmartScreen warns about an unknown publisher, click *More info → Run anyway*.
3. Start Hearthstone. The toolkit lives in the Windows tray: click its icon for the settings, press `F3` in the game
   for the card search.

Coming from the HDT plugin? Run the same Setup: it switches the old plugin off, so nothing shows twice.

Updates: an auto-updater(on by default) updates when you're out of match 24 hours after an update is live on github and shows a popup opening in-app updates descriptions. If auto-updates are turned off, the bell next to the in-game search button says when a new version is out ; updating manually is the same as Setup. [Release notes](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/releases)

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
