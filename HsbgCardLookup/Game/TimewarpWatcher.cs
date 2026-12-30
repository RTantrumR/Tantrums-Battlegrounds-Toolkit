using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using HsbgCardLookup.Assets;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Host;
using HsbgCardLookup.Search;
using HsbgCardLookup.Ui;

namespace HsbgCardLookup.Game
{
    /// <summary>
    /// Decides when the Timewarp box (<see cref="TimewarpPanel"/>) is on screen and what it lists.
    ///
    /// The box shows, closed, from the hero pick of a lobby with Timewarps (no countdown there: the Minor's
    /// list first, for picking a hero against the pools) and for the whole match (after the Major too: cards hand out Timewarped cards
    /// for the rest of the game; with no sign of Timewarps it just has no countdown). It opens by itself on the turn before a Timewarp (setting
    /// <c>TimewarpAutoOpen</c>) and the player opens and closes it by its head at any time; what it
    /// opened itself it closes itself on the turn after. Both Timewarps' lists are built: the box shows
    /// the next one, the other at the player's pick, and while the game's mouse rests on a card that
    /// hands out Timewarped cards ("Discover a 2-Cost minion from the Minor Timewarp") it opens on that
    /// Timewarp with those cards lit.
    ///
    /// Read from the game (all verified on recordings, docs/research/timewarp-offers.md):
    ///   - the game entity's tag 4519 (BACON_ALT_TAVERN_SYSTEM_ACTIVE) is 1 from the match's first packet in a
    ///     lobby with Timewarps (8 of 8 recordings with them, 0 of 21 without);
    ///   - the game entity's tag 4529 counts down to the lobby's next Timewarp, two per turn (2 on the
    ///     turn before); a lobby without Timewarps has no such tag;
    ///   - tag 4514 counts the lobby's Timewarps so far: none = the Minor is next, 1 = the Major, 2 = no more;
    ///   - tag 4526 is 1 while the Timewarped Tavern is open;
    ///   - a hero power that visits one by itself says so in its text ("On Turn 8, visit the Major
    ///     Timewarp"): that visit is extra, the lobby's own still come.
    /// About every 100 ms on the UI thread; the game is read twice a second.
    /// </summary>
    internal sealed class TimewarpView
    {
        public TimewarpPool Minor, Major;
        public bool NextMajor;
        public int MinorLeft, MajorLeft;
        public string Sig;
        public int Left => NextMajor ? MajorLeft : MinorLeft;
    }

    public sealed class TimewarpWatcher
    {
        private static TimewarpRules Rules => TimewarpRules.Current;
        private const int CardTypeGame = 1, CardTypeHeroPower = 10;
        private const int ReadMs = 500;
        private const int TagCardRace = 200;                              // CARDRACE: a minion's type, as the game's TAG_RACE
        private int _minorLeft = -1, _majorLeft = -1;                     // turns to each kind's nearest Timewarp; below 0 = none ahead

        private readonly CardStore _store;
        private readonly PluginConfig _config;
        private readonly Dispatcher _ui;
        private readonly Action<string> _log;
        private readonly TimewarpPanel _panel;

        private DateTime _lastRead = DateTime.MinValue;
        private int _gameEntity = -1;
        private bool _open;                 // the box is open: by the player, or by itself
        private string _autoOpened;         // the Timewarp the box last opened itself for ("major@9")
        private string _shownKey;           // the Timewarp the box is about
        private bool _openedItself;         // open because it opened itself, not by the player's click
        private int _lastTurn;              // the turn of the lobby's last Timewarp, once seen
        private string _logged;

        // What the last read found.
        private bool _ahead, _major;
        private int _turnsLeft;
        private string _sig;
        private TimewarpPool _pool, _other;      // the next Timewarp's list (the Major's once none is ahead) and the other one's

        /// <summary>The card language's word for a type ("Beast" → "Wildtier"); null = the English value.</summary>
        public static Func<string, string> TribeLabel;

        public TimewarpWatcher(CardStore store, PluginConfig config, Dispatcher ui, Action<string> log)
        {
            _store = store; _config = config; _ui = ui; _log = log;
            _panel = new TimewarpPanel(config, ui);
            _panel.Toggled += OnToggled;
            _panel.BackToAll += () => { _pinned = null; };
            var game = HostServices.Game;
            if (game != null) game.GameStarted += () => { _gameEntity = -1; _pinned = null; _open = false; _autoOpened = null; _shownKey = null; _openedItself = false; _lastTurn = 0; _pool = null; _sig = null; _ahead = false; };
        }

        public void OnSettingsChanged() { _lastRead = DateTime.MinValue; }
        public void OnLanguageChanged() { _panel.OnLanguageChanged(); _sig = null; _lastRead = DateTime.MinValue; }
        public void ReloadPlacement() { _panel.ReloadPlacement(); }
        public void CloseAll() { _panel.CloseAll(); }

        // The player opened or closed the list by its head.
        private void OnToggled(bool open)
        {
            _open = open; _openedItself = false; _lastRead = DateTime.MinValue; if (!open) _pinned = null;
            if (open) { try { OpenedByPlayer?.Invoke(); } catch { } }
        }

        /// <summary>Test aid: a click on the head that opens or closes the list.</summary>
        public void TestToggle(bool open) { OnToggled(open); }

        /// <summary>The viewers' layout shows it: both lists are read for it too, whatever the player's own box does.</summary>
        public Func<bool> StreamWants;
        private bool ForStream { get { try { return StreamWants?.Invoke() == true; } catch { return false; } } }
        /// <summary>The next Timewarps as last read, for that layout; null when there is nothing to show.</summary>
        internal TimewarpView Now => !_ahead || _pool == null ? null
            : new TimewarpView { Minor = _major ? _other : _pool, Major = _major ? _pool : _other, NextMajor = _major, MinorLeft = _minorLeft, MajorLeft = _majorLeft, Sig = _sig };

        /// <summary>The box, for the dock (is it in the quick card bar's group).</summary>
        public IDockPanel Box => _panel;
        /// <summary>Where the list drops down when not under the head: the place under the quick card bar.</summary>
        public Func<System.Windows.Rect?> Zone { set { _panel.Zone = value; } }
        /// <summary>The quick card bar's scale, which the list under it is built at.</summary>
        public Func<double> ZoneScale { set { _panel.ZoneScale = value; } }
        /// <summary>The quick card bar's place while the box is in its group: the marker stretches to its edge.</summary>
        public Func<System.Windows.Rect?> Bar { set { _panel.Bar = value; } }
        public Func<double?> RowHeight { set { _panel.RowHeight = value; } }
        /// <summary>The marker's right edge at its own width while it stands on the bar with its countdown, else null.</summary>
        public double? NaturalRight() => _panel.NaturalRight();
        /// <summary>What the turn counter beside the marker takes of the row on the bar, else null.</summary>
        public bool Above(System.Windows.Rect? bar) => _panel.Above(bar);
        public double? HalfRow() => _panel.HalfRow();
        /// <summary>The list is on screen in the place under the bar (opened, or a card's own list).</summary>
        public bool InZone => _panel.InZone;
        /// <summary>The player opened the list by its head.</summary>
        public event Action OpenedByPlayer;
        /// <summary>Asked before the list opens by itself: the quick card bar's list holds the place, so it does not.</summary>
        public Func<bool> PlaceTaken;

        /// <summary>The quick card bar's list opened in the same place: the list closes to its marker, and a card's
        /// kept list is let go. A card the game's mouse rests on still shows its own list for as long.</summary>
        public void Fold()
        {
            if (!_open && _pinned == null) return;
            _open = false; _openedItself = false; _pinned = null; _pinnedName = null; _lastRead = DateTime.MinValue;
        }

        public void Poll()
        {
            try
            {
                _panel.Tick();
                bool own = _config.ShowTimewarpPanel;
                if (!own) _panel.Hide();
                if (!own && !ForStream) return;
                ReadAhead();
                var g = HostServices.Game;
                bool match = false;
                // Once shown in this game it stays through a blank read of it (the transition into the match, ~1 s).
                try { match = g != null && (g.IsBattlegroundsMatch || HeroPick(g) || _ahead && g.IsBattlegroundsGame); } catch { }
                if (!match)
                {
                    // Out of a match the box is drawn only as context for an arrange: a sample, faded.
                    if (own && ArrangeSession.Context && PanelDock.CanvasReady) ShowSample(); else _panel.Hide();
                    return;
                }
                var now = DateTime.UtcNow;
                if ((now - _lastRead).TotalMilliseconds >= ReadMs) { _lastRead = now; Read(g); }
                if (!own) return;               // read for the stream alone
                if (!_ahead || _pool == null) { _panel.Hide(); return; }
                // One card's own list: the card under the game's mouse, else the one kept with a right click.
                BgCard giver = null;
                var gift = _config.TimewarpCardLists ? Hovered(g, out giver) : null;
                if (!_config.TimewarpCardLists) { _pinned = null; _pinnedName = null; }
                // The button is read on every tick, which also clears its "went down since" bit: a click made with
                // no card hovered, or in another program, is not counted later.
                bool right = RightDown();
                if (gift != null && right && HostServices.Overlay?.InFront != false) { _pinned = gift; _pinnedName = giver; }
                bool pinned = _pinned != null && (gift == null || gift.Key == _pinned.Key && giver == _pinnedName);
                if (gift == null) { gift = _pinned; giver = _pinnedName; }
                _panel.Show(_major ? _other : _pool, _major ? _pool : _other, _major, _minorLeft, _majorLeft, _open || gift != null, _sig, Label, gift, giver, pinned);
                _panel.Fade();
            }
            catch { }
        }

        // The portraits and the card table are read as soon as the game's folder is known (in the menu,
        // long before a Timewarp), so the list opens with every picture in place.
        private bool _readAhead;
        private DateTime _readAheadTried = DateTime.MinValue;
        private void ReadAhead()
        {
            if (_readAhead || (DateTime.UtcNow - _readAheadTried).TotalSeconds < 2) return;
            _readAheadTried = DateTime.UtcNow;
            string dir = HostServices.Shell?.HearthstoneDataDirectory();
            if (dir == null) return;
            OpponentBoardPanel.StartArt(_store, _ui, _log);
            if (!GameArt.Started) return;
            _readAhead = true;
            if (TimewarpRules.Current != null && TimewarpRules.Problem != null) _log?.Invoke("[timewarp] rules.json not read: " + TimewarpRules.Problem);
            GameCardTags.Start(dir, TimewarpOffers.Markers, _log);
            GameArt.PreloadSmall(_store.All.Where(c => !string.IsNullOrEmpty(c.ExternalId) && c.Categories != null && c.Categories.Contains("timewarped"))
                .Select(c => c.ExternalId).ToList(), "the Timewarp list");
        }

        // What the card under the game's mouse hands out of a Timewarp, once the mouse has rested on it.
        private static readonly TimeSpan HoverHold = TimeSpan.FromMilliseconds(600);
        private int _over;
        private DateTime _overSince;
        private readonly Dictionary<string, TimewarpGift> _gifts = new Dictionary<string, TimewarpGift>();
        private readonly Dictionary<string, BgCard> _giftCards = new Dictionary<string, BgCard>();
        private TimewarpGift _pinned;       // the list the player kept with a right click on its card
        private BgCard _pinnedName;
        private TimewarpGift Hovered(IGameState g, out BgCard name)
        {
            name = null;
            try
            {
                var mem = HostServices.Memory;
                if (mem == null) return null;
                int over = mem.HoveredCard();
                if (over != _over) { _over = over; _overSince = DateTime.UtcNow; }
                if (over <= 0 || DateTime.UtcNow - _overSince < HoverHold) return null;
                string id = g.Entity(over)?.CardId;
                if (string.IsNullOrEmpty(id)) return null;
                TimewarpGift gift;
                if (!_gifts.TryGetValue(id, out gift))
                {
                    var c = _store.Lookup(id) ?? (id.EndsWith("_G", StringComparison.Ordinal) ? _store.Lookup(id.Substring(0, id.Length - 2)) : null);
                    _gifts[id] = gift = Rules.Gift(c);
                    _giftCards[id] = c;
                }
                _giftCards.TryGetValue(id, out name);
                return gift;
            }
            catch { return null; }
        }

        // The right mouse button is down, or went down since the last ask.
        private static bool RightDown() { try { return (GetAsyncKeyState(0x02) & 0x8001) != 0; } catch { return false; } }
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

        private static string Label(string type)
        {
            try { return TribeLabel?.Invoke(type) ?? type; } catch { return type; }
        }

        private IGameEntity GameEntity(IGameState g)
        {
            IGameEntity game = null;
            try { if (_gameEntity > 0) game = g.Entity(_gameEntity); } catch { }
            if (game == null || game.GetTag(Tags.CARDTYPE) != CardTypeGame)
            {
                game = null;
                foreach (var e in g.Entities()) if (e != null && e.GetTag(Tags.CARDTYPE) == CardTypeGame) { game = e; break; }
                _gameEntity = game?.Id ?? -1;
            }
            return game;
        }

        // The hero pick of a lobby with Timewarps: the game's TURN is unset until a while after the pick, the
        // leaderboard not up yet, and the game entity carries the lobby's Timewarp tag from the match's first packet.
        private bool HeroPick(IGameState g) => g.TurnNumber < 1 && GameEntity(g)?.GetTag(Rules.GameTags.System) == 1;

        private void Read(IGameState g)
        {
            var game = GameEntity(g);
            if (game == null) return;           // a blank read: what is shown stays (a new game resets it)
            _ahead = false;
            int turn = g.TurnNumber, pid = g.PlayerId;
            if (turn < 1)
            {
                // The hero pick: no countdown yet and no hero power of ours; the Minor is the next Timewarp.
                if (game.GetTag(Rules.GameTags.System) != 1) return;
                _ahead = true; _major = false; _turnsLeft = _minorLeft = _majorLeft = -1;
                _shownKey = "pick";
                Pools(g, false, false, new List<int>(), "hero pick, Minor shown");
                return;
            }
            // A list the player opened at the hero pick closes as the match begins: it would cover the first shop.
            if (_shownKey == "pick") { _open = false; _openedItself = false; }

            // Every Timewarp ahead goes on one list, the lobby's own and the ones a hero power of ours brings;
            // each kind counts down to its nearest (minorAt / majorAt: the turn, 0 = none ahead), and the
            // nearer of the two is the one the box is about.
            int minorAt = 0, majorAt = 0;
            int TagCountdown = Rules.GameTags.Countdown, TagVisits = Rules.GameTags.Visits, TagOpen = Rules.GameTags.Open, TagSystem = Rules.GameTags.System;
            int FirstMinorTurn = Rules.LobbyTurns.Minor, MajorAfterMinor = Rules.LobbyTurns.MajorAfterMinor;
            bool lobbyHas = game.GetTag(TagSystem) == 1 || game.HasTag(TagCountdown);
            if (game.HasTag(TagCountdown))
            {
                int rounds = game.GetTag(TagCountdown) / 2, visits = game.GetTag(TagVisits);
                if (rounds >= 1 && visits < 2)
                {
                    if (visits == 0) { minorAt = turn + rounds; majorAt = minorAt + MajorAfterMinor; }
                    else majorAt = turn + rounds;
                }
                else if (rounds == 0)
                {
                    // The lobby's Timewarp is this turn: the box stays for it (the count goes up as the tavern
                    // opens, so 2 here is the Major). After the Major's turn there is nothing left to list.
                    bool last = visits >= 2;
                    // The turn the Major was on: this one when we watched it come or its tavern is open; a toolkit
                    // started after it cannot tell, and takes it as past.
                    if (last && _lastTurn == 0) _lastTurn = _shownKey != null || game.GetTag(TagOpen) == 1 ? turn : turn - 1;
                    if (!last || turn <= _lastTurn)
                    {
                        // The count is still 1 until the Major's tavern opens.
                        if (last || _shownKey == "major@" + turn) majorAt = turn;
                        else { minorAt = turn; majorAt = turn + MajorAfterMinor; }
                    }
                }
            }
            else if (lobbyHas && turn == 1)
            {
                // The game sets its countdown on turn 2; on turn 1 the lobby's own are on their usual turns
                // (the countdown's first value was 8 on turn 2 in every recording).
                minorAt = FirstMinorTurn; majorAt = FirstMinorTurn + MajorAfterMinor;
            }
            var ownPowers = new List<int>();
            foreach (var e in g.Entities())
            {
                if (e == null || e.GetTag(Tags.CARDTYPE) != CardTypeHeroPower || e.GetTag(Tags.CONTROLLER) != pid || !e.IsInPlay) continue;
                var c = _store.Lookup(e.CardId);
                if (c == null) continue;
                ownPowers.Add(c.Id);
                bool m;
                int at = Rules.VisitTurn(c, out m);
                // A visit of this turn counts while its tavern is open ("this turn"), not after.
                if (at < turn || at == turn && game.GetTag(TagOpen) != 1) continue;
                if (m) { if (majorAt == 0 || at < majorAt) majorAt = at; }
                else if (minorAt == 0 || at < minorAt) minorAt = at;
            }
            bool none = minorAt == 0 && majorAt == 0;
            // Nothing ahead, or nothing known (no sign of Timewarps in this match): the box stays, with the
            // Major's list and no countdown, and never opens by itself.
            bool major = none || minorAt == 0 || (majorAt != 0 && majorAt < minorAt);
            int atTurn = none ? 0 : major ? majorAt : minorAt, left = none ? 0 : atTurn - turn;

            _ahead = true; _major = major; _turnsLeft = none ? -1 : left;
            _minorLeft = minorAt == 0 ? -1 : minorAt - turn; _majorLeft = majorAt == 0 ? -1 : majorAt - turn;
            bool combat = false;
            try { combat = g.IsBattlegroundsCombatPhase; } catch { }

            // Opens by itself once per Timewarp, on the turn before it; closing it by hand then stays.
            string key = none ? "none" : (major ? "major@" : "minor@") + atTurn;
            // What it opened by itself it closes by itself, on the turn after that Timewarp.
            // Not while another is this turn or the next (a hero power's visit right before the lobby's own).
            if (_shownKey != null && _shownKey != key && _openedItself && (none || left > 1)) { _open = false; _openedItself = false; }
            _shownKey = key;
            bool taken = false;
            try { taken = PlaceTaken?.Invoke() == true; } catch { }
            // One the player opened stays the player's to close, and a card list the player opened in the bar's place is never closed for it.
            if (left == 1 && _config.TimewarpAutoOpen && _autoOpened != key) { _autoOpened = key; if (!_open && !taken) { _open = true; _openedItself = true; } }

            Pools(g, major, combat, ownPowers, (none ? "none ahead, Major shown" : (major ? "Major" : "Minor") + " in " + left + " (turn " + atTurn + ")"));
        }

        // Builds both Timewarps' lists for what the game holds now (the lobby's types, the board, our hero powers),
        // <paramref name="major"/> the one shown first; <paramref name="what"/> starts the log line.
        private void Pools(IGameState g, bool major, bool combat, List<int> ownPowers, string what)
        {
            // The game's card tags: read from its files once, in the background.
            if (!GameCardTags.Ready)
            {
                GameCardTags.Start(HostServices.Shell?.HearthstoneDataDirectory(), TimewarpOffers.Markers, _log);
                _pool = _other = null;
                return;
            }
            OpponentBoardPanel.StartArt(_store, _ui, _log);
            // A fight is when there is time to read the list: it stays, as it was when the fight began
            // (the board in a fight is copies that die, and the list must not follow them).
            if (combat && _pool != null && _pool.Major == major) return;

            var lobby = new List<string>();
            try
            {
                var races = HostServices.Memory?.LobbyTribes();
                if (races != null) foreach (int r in races) { string t = TribeTally.RaceName(r); if (t != null) lobby.Add(t); }
            }
            catch { }
            var minions = new List<BgCard>();
            int onBoard = 0;
            try
            {
                foreach (var e in g.PlayerMinions())
                {
                    onBoard++;
                    string id = e?.CardId;
                    if (string.IsNullOrEmpty(id)) continue;
                    var c = _store.Lookup(id.EndsWith("_G", StringComparison.Ordinal) ? id.Substring(0, id.Length - 2) : id);
                    if (c == null)
                    {
                        // A token our card data does not list (a Skeleton): its type is on the entity itself.
                        string type = TribeTally.RaceName(e.GetTag(TagCardRace));
                        if (type != null) c = new BgCard { MinionTypes = new List<string> { type } };
                    }
                    if (c != null) minions.Add(c);
                }
            }
            catch { }
            var board = TimewarpOffers.BoardTypes(minions);
            bool duos = false;
            try { duos = g.IsBattlegroundsDuosMatch; } catch { }

            string sig = (major ? "M" : "m") + "|" + string.Join(",", lobby.OrderBy(t => t, StringComparer.Ordinal)) + "|"
                + string.Join(",", board.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + kv.Value)) + "|" + onBoard + "|" + duos + "|" + string.Join(",", ownPowers);
            if (sig != _sig || _pool == null)
            {
                _pool = TimewarpOffers.Build(_store, GameCardTags.Of, major, lobby, board, onBoard, duos, ownPowers);
                _other = TimewarpOffers.Build(_store, GameCardTags.Of, !major, lobby, board, onBoard, duos, ownPowers);
                _sig = sig;
            }
            Say(what + ", lobby " + string.Join("/", lobby) + ", own type "
                + (_pool.Main.Count == 0 ? "none" : string.Join("/", _pool.Main.Select(x => x.Type))) + ", " + _pool.Count + " cards");
        }

        // One line per change, so a match's log tells what the box was showing.
        private void Say(string what)
        {
            if (what == _logged) return;
            _logged = what;
            _log?.Invoke("[timewarp] " + what);
        }

        // A sample for an arrange outside a match: the Minor Timewarp of a lobby, a Beast player. With the
        // game closed its card tags can't be read, so the sample falls back to what our card data says.
        private TimewarpPool _sample, _sampleMajor;

        /// <summary>Both Timewarps' lists of a sample lobby (a Beast player), for an arrange and the settings' pictures.</summary>
        public static void SamplePools(CardStore store, out TimewarpPool minor, out TimewarpPool major)
        {
            Func<int, Dictionary<int, int>> tags = GameCardTags.Ready ? (Func<int, Dictionary<int, int>>)GameCardTags.Of : id => TimewarpOffers.SiteTags(store.ById.TryGetValue(id, out var c) ? c : null);
            var lobby = new[] { "Aberration", "Beast", "Dragon", "Pirate", "Undead" };
            var board = new Dictionary<string, int> { { "Beast", 3 } };
            minor = TimewarpOffers.Build(store, tags, false, lobby, board, 5, false, new int[0]);
            major = TimewarpOffers.Build(store, tags, true, lobby, board, 5, false, new int[0]);
        }

        private void ShowSample()
        {
            if (_sample == null) SamplePools(_store, out _sample, out _sampleMajor);
            _panel.Show(_sample, _sampleMajor, false, 1, 4, true, "sample", Label);
            _panel.Fade();
        }
    }
}
