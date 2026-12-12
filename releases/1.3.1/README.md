### Streaming on Windows 10
On Windows 10, OBS can't capture the overlay window by itself: Windows 10 refuses to hand that window to capture programs. We are still looking into it. Until there is a fix, add the overlay to your stream with a **Display Capture** source (the whole screen) instead of a Window Capture of the overlay. On Windows 11 a Window Capture of the overlay works as before.

If you find another way that works, or something still doesn't show up for you, please [tell us](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/issues).

### Fight odds
- Boards with Ancestral Automatons get much closer odds: the opponent's count of Automatons summoned this game is now read and used.
- Reborn, Deathrattle and from-hand summons now come in where and when the game puts them, so far fewer fights show 100% one way and end the other.
- The opponent's Secrets are now counted, including ones the game keeps hidden until they go off. Redemption, Avenge and Reckoning are new.
- When the opponent has Lock and Load or a hidden Secret, the odds wait a moment for the game to reveal it, so they appear once instead of changing mid-fight.
- The damage shown for a loss now uses the opponent's current tavern tier.
- Sr. Tomb Diver is new: it makes your right-most minion golden as in the game.
- Jim Raynor's Battlecruiser upgrades (Yamato Cannon, Advanced Ballistics, Caduceus Reactor) and the ALL Will Burn! hero power are now counted.
- Cards changed in patch 37.2.2 now fight as they do in the game, such as Timewarped Cage Gnawer, Sin'dorei Straight Shot and Humming Bird.

### Settings and the bell
- Every tab in the settings has an icon now. Two tabs have new names: Overlay HUDs is now **Mechanics HUDs**, and BepInEx mods is now **Mods**.
- A Settings gear now sits beside the bell on the overlay. It can be switched off in Settings → App & updates.
- The bell can be switched off, and you can choose which news lights its badge: updates, patch notes, or announcements. A kind you switch off stays listed in the bell's menu without a badge. Switching off update badges does not stop updates from installing.
- On the Timewarp and Fight odds tabs the switches now sit above the picture, and descriptions across the settings share one size and colour.
- The page no longer blinks when a status message appears while you're scrolled down.

### Resizing panels
Panels that are assembled together no longer jump around while you resize one: the panel you pull keeps its place, and the size stops where the whole group still fits. While you resize or drag a panel, the outlines of its group's panels that have nothing to show yet are drawn, so you can see where they will go.

### Timewarp
- The Timewarp box's countdown to the next Timewarp can be switched off (Settings → In-match panels → Timewarp).
- On a turn-1 Timewarp visit (Eternus) in a lobby with Aberrations, the toolkit shows the lobby's Deity on your portrait, since the game doesn't. Hover it to see the card.

### Counters
- New counter: your Beasts' "+N/+N this game" bonus from Goldrinn, Goldrinn's Blessing and Elder Moonbeast.
- The Blood Gem counter now shows in lobbies with Quilboar. It used to follow Beasts by mistake.

### Second monitors
The overlay stays on Hearthstone while you use another monitor or another window is in front. A click in another program no longer pins an opponent's board, and clicking your own portrait no longer opens a board.

### 16:10 screens
- The labels on the leaderboard portraits now line up on 16:10 windows such as 2560×1600.
