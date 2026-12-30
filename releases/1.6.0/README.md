The full notes, with pictures and a "Show me" button that takes you to each setting, are in the app: Settings → App & updates.

### Streaming

Your stream can show different panels than your own screen.

![Two screens of the same turn: the player's own with the sidebar and the turn counter, and the viewers' with the lobby types, Session Recap, APM, quick search and counters too](https://raw.githubusercontent.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/master/assets/release-1.6/streaming.png)

- Turn it on in Settings → Streaming. For each panel you then choose who sees it: only you, only your viewers, or both.
- In OBS the panels come in through a Browser source. The Streaming page has the address to paste and the four steps to set it up.
- Viewers see hero names, not battletags, unless you change that. Hide my rating keeps your rating off the stream, and Blur others' ratings shows the other players' ratings a few percent off, so nobody can be found on the leaderboard.

### Fight odds

![The fight odds with the report button beside them, its list open: My chance to win is too high, My chance to win is too low, The damage is off, Something else is wrong](https://raw.githubusercontent.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/master/assets/release-1.6/odds-report.png)

- A small button beside the odds reports them when they look wrong. A report holds the fight, the odds and how the fight went, with no names. Nothing is sent unless you click it, and you can take the report back until the fight is over. Settings → In-match panels → Fight odds → Report button switches it off.
- While a fight is worked out the box shows a spinner, no longer the last fight's odds.
- The odds now count the minion Timewarped Graverobber keeps, the minion Lock and Load fires, and the doubled stats of a golden Persistent Poet or Tarecgosa. C'Thun, Avenge and minions that die together follow the game's order more closely.

### Sidebar

![The sidebar in Solos and in Duos: a gold edge on your row, a red one on the next opponent's](https://raw.githubusercontent.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/master/assets/release-1.6/sidebar.png)

- A gold edge marks you and a red one your next opponent. In Duos both rows of the team have it.
- Ratings below the end of the leaderboard now read <8k.

### Session Recap

![The Session Recap with a minion type on each hero's portrait and the rating's line behind 6521 → 6612](https://raw.githubusercontent.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/master/assets/release-1.6/session-recap.png)

- Each match shows the minion type you played, on the hero's portrait.
- From three rated matches on, a line behind the rating shows how it moved over the session. Settings → Session panel → Rating graph switches it off.
- New session after a break of, in Settings → Session panel, sets how long a break starts a new session: 2 to 12 hours, or never. It was always 4 hours before.

### Settings

- Features that share a page are now blocks, each with its own switch and picture. Click one to open its settings; the picture stays in view while you change them.
- Settings → In-match panels → Turn counter → Say "Combat" during fights: the box reads Combat 7 instead of Turn 7 while you fight.
- Settings → In-match panels → Timewarp → What a card can give: switch off the list that narrows to the card you rest the mouse on.

### Fixes

- Two opponents could wear each other's MMR, tavern tier and minion type, often for a whole round. They now stay with the right portrait.
- The panels no longer cover the game's chat window, its Battlegrounds book, or an Old God's card when you hover its coin.
- Exit in the tray menu closed the toolkit, but it came back with the next Hearthstone. It now stays closed until you sign in to Windows again or start it yourself.
- A shared config was refused when its counters had never been moved. It can be imported now.
