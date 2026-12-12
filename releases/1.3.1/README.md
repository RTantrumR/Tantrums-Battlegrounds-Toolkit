**TL;DR:** the big new feature is panel frames: your in-match panels can wear Grove, a wooden frame overgrown with vines, with settings of its own. The rest is fixes to the fight odds engine and quality-of-life additions.

The full notes, with pictures and a "Show me" button that takes you to each setting, are in the app: Settings → App & updates.

### Panel frames
Your in-match panels can now wear a frame. The first one is Grove: wooden planks tied at the corners, overgrown with vines, leaves, moss and flowers, with fireflies around it.
- Pick it in Settings → Customization → Frames. The sidebar, lobby types, turn counter, session and Timewarp panels wear it.
- Assembled panels share one frame: it follows the outline of the whole group, whatever the panels' sizes and the sides they are joined on.
- Frame transparency fades the frame without fading the panel, and Frame size makes it thinner or thicker.
- Each part of Grove has its own switch: flowers and fireflies, vines, leaves, moss and the corner knots. Amount of growth sets how much of the wood the vines cover.
- Animate the frame makes the flowers glow and the fireflies blink. It is off until you switch it on.
- A frame takes no room: panels stand where they stood, and a frame may run past the game's edge.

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
- New counter, Growing Ooze: what your next Growing Ooze gives when you discard it. It shows in lobbies with Aberrations.
- New counter, Ancestral Automaton: the size your next Ancestral Automaton is summoned with. It shows while one, or a card that summons one, is on your board or in your hand.
- The Demon Fodder counter now shows how many Fodders your next Refresh will hold. It used to count how many of the next three Refreshes hold one.

### Timewarp
- The marker's countdown to the next Timewarp can be switched off: Settings → In-match panels → Timewarp → Turns to the next Timewarp. Off, the marker shows only its emblem; rest the mouse on it to see when.
- The list no longer opens by itself on the turn before a Timewarp: this update switches that off for everyone. To have it back, switch on Settings → In-match panels → Timewarp → Open on the turn before.
- In a Timewarp lobby the box now shows while you pick your hero, so you can open the list of what the Timewarped Taverns can offer before the match starts. An open list closes when the match begins.
- On a Timewarp visit in turn 1 (Eternus) in a lobby with Aberrations, the toolkit shows the lobby's Deity on your portrait, since the game doesn't. Rest the mouse on it to see the card.

### Assembled panels
- Panels assembled together no longer jump around while you resize one: the panel you pull keeps its place, and the size stops where the whole group still fits.
- Assembled panels of different sizes no longer leave narrow gaps between them: a panel stretches to the one it faces.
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
