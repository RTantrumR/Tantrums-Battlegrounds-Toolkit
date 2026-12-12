**TL;DR:** this is mostly a bug-fix and quality-of-life update. The fight odds engine got a round of fixes and there are some quality-of-life additions, but no essential new functions.

The full notes, with a "Show me" button that takes you to each setting, are in the app: Settings → App & updates.

### Streaming on Windows 10
- On Windows 10, OBS can't show the overlay through a Window Capture: Windows 10 does not let capture programs take that window. It was seen on two PCs with Windows 10 22H2, and we are still looking into it.
- For now, adding the overlay to your stream with a Display Capture source, which takes the whole screen, instead of a Window Capture of the overlay seems to be the only workaround.
- On Windows 11 a Window Capture of the overlay works as before.
- If you find another way that works on Windows 10, please [tell us](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/issues).

### Fight odds
- When the opponent has Lock and Load or a hidden Secret, the odds wait a moment for the game to show it, so they appear once instead of changing mid-fight like other trackers might do.
- Updated the engine to accommodate for the changes in 37.2.2
- The odds now also show while you spectate a game or watch a replay.

### Counters
- New counter, Beasts' bonus: the +N/+N your Beasts have this game from Goldrinn, Goldrinn's Blessing and Elder Moonbeast. It shows in lobbies with Beasts.
- The Demon Fodder counter now shows how many Fodders your next Refresh will hold. It used to count how many of the next three Refreshes hold one.

### Timewarp
- The marker's countdown to the next Timewarp can be switched off: Settings → In-match panels → Timewarp → Turns to the next Timewarp. Off, the marker shows only its emblem; rest the mouse on it to see when.
- On a Timewarp visit in turn 1 (Eternus) in a lobby with Aberrations, the toolkit shows the lobby's Deity on your portrait, since the game doesn't. Rest the mouse on it to see the card.

### Assembled panels
- Panels assembled together no longer jump around while you resize one: the panel you pull keeps its place, and the size stops where the whole group still fits.
- While you resize or drag a panel, the outlines of its group's panels that have nothing to show yet are drawn, so you can see where they will go.

### Settings and the bell
- Every tab in the settings has an icon now. Two tabs have new names: Overlay HUDs is now Mechanics HUDs, and BepInEx mods is now just Mods. You can probably see them already.
- A Settings gear now sits beside the bell on the overlay and opens the settings in a match. It moves and resizes with the bell. Switch it off with In-game Settings button in Settings → App & updates.
- The bell can be switched off: Settings → App & updates → Notifications bell. Under it you choose which news lights a badge: Updates, Patch notes or Announcements. A kind you switch off stays listed when you open the bell. Switching off Updates does not stop auto-updates from installing.
- The settings panel can now be dragged onto another monitor.

### Fixes
- The overlay disappeared whenever another window was in front, for example while you used a second monitor. It now stays on Hearthstone, and any window you put over the game still covers it.
- A click in another program no longer pins an opponent's board or a card's Timewarp list, and hovering your own portrait no longer opens an empty board.
- The labels and icons on the leaderboard portraits were too small and off their portraits on 16:10 windows such as 2560×1600. They line up now.
- The Blood Gem counter followed Beasts by mistake. It now shows in lobbies with Quilboar.
- A player rated below 8000 saw "8000↓" in their own row. The row now shows your own rating.
- A game you spectated could write its rating change into your last own match in the Session panel. Spectated games and replays are now left out.
- The settings page no longer blinks when a status message appears while you're scrolled down.
