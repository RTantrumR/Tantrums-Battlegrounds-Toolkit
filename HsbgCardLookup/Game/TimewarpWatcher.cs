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
    /// The box shows, closed, while a Timewarp is still ahead in a lobby that has them; it opens by
    /// itself on the turn before one (setting <c>TimewarpAutoOpen</c>) and the player opens and closes
    /// it by its head at any time. It stays through a fight, unchanged, and is away only while the
    /// Timewarped Tavern itself is open.
    ///
    /// Read from the game (all verified on recordings, docs/research/timewarp-offers.md):
    ///   - the game entity's tag 4529 counts down to the lobby's next Timewarp, two per turn (2 on the
    ///     turn before); a lobby without Timewarps has no such tag;
    ///   - tag 4514 counts the lobby's Timewarps so far: none = the Minor is next, 1 = the Major, 2 = no more;
    ///   - tag 4526 is 1 while the Timewarped Tavern is open;
    ///   - a hero power that visits one by itself says so in its text ("On Turn 8, visit the Major
    ///     Timewarp"): that visit is extra, the lobby's own still come.
    /// About every 100 ms on the UI thread; the game is read twice a second.
    /// </summary>
    public sealed class TimewarpWatcher
    {
        private const int TagCountdown = 4529, TagVisits = 4514, TagOpen = 4526;
        private const int CardTypeGame = 1, CardTypeHeroPower = 10;
        private const int ReadMs = 500;

        private readonly CardStore _store;
        private readonly PluginConfig _config;
        private readonly Dispatcher _ui;
        private readonly Action<string> _log;
        private readonly TimewarpPanel _panel;

        private DateTime _lastRead = DateTime.MinValue;
        private int _gameEntity = -1;
        private bool _open;                 // the box is open: by the player, or by itself
        private string _autoOpened;         // the Timewarp the box last opened itself for ("major@9")
        private string _logged;

        // What the last read found.
        private bool _ahead, _major, _away;
        private int _turnsLeft;
        private string _sig;
        private TimewarpPool _pool;

        /// <summary>The card language's word for a type ("Beast" → "Wildtier"); null = the English value.</summary>
        public static Func<string, string> TribeLabel;

        public TimewarpWatcher(CardStore store, PluginConfig config, Dispatcher ui, Action<string> log)
        {
            _store = store; _config = config; _ui = ui; _log = log;
            _panel = new TimewarpPanel(config, ui);
            _panel.Toggled += open => { _open = open; _lastRead = DateTime.MinValue; };
            var game = HostServices.Game;
            if (game != null) game.GameStarted += () => { _gameEntity = -1; _open = false; _autoOpened = null; _pool = null; _sig = null; _ahead = false; };
        }

        public void OnSettingsChanged() { _lastRead = DateTime.MinValue; }
        public void OnLanguageChanged() { _sig = null; _lastRead = DateTime.MinValue; }
        public void ReloadPlacement() { _panel.ReloadPlacement(); }
        public void CloseAll() { _panel.CloseAll(); }

        public void Poll()
        {
            try
            {
                _panel.Tick();
                if (!_config.ShowTimewarpPanel) { _panel.Hide(); return; }
                var g = HostServices.Game;
                bool match = false;
                try { match = g != null && g.IsBattlegroundsMatch; } catch { }
                if (!match)
                {
                    // Out of a match the box is drawn only as context for an arrange: a sample, faded.
                    if (ArrangeSession.Context && PanelDock.CanvasReady) ShowSample(); else _panel.Hide();
                    return;
                }
                var now = DateTime.UtcNow;
                if ((now - _lastRead).TotalMilliseconds >= ReadMs) { _lastRead = now; Read(g); }
                if (!_ahead || _away || _pool == null) { _panel.Hide(); return; }
                _panel.Show(_pool, _turnsLeft, _open, _sig, Label);
                _panel.Fade();
            }
            catch { }
        }

        private static string Label(string type)
        {
            try { return TribeLabel?.Invoke(type) ?? type; } catch { return type; }
        }

        private void Read(IGameState g)
        {
            _ahead = false;
            IGameEntity game = null;
            try { if (_gameEntity > 0) game = g.Entity(_gameEntity); } catch { }
            if (game == null || game.GetTag(Tags.CARDTYPE) != CardTypeGame)
            {
                game = null;
                foreach (var e in g.Entities()) if (e != null && e.GetTag(Tags.CARDTYPE) == CardTypeGame) { game = e; break; }
                _gameEntity = game?.Id ?? -1;
            }
            if (game == null) return;
            int turn = g.TurnNumber, pid = g.PlayerId;
            if (turn < 1) return;

            // The Timewarp nearest ahead: the lobby's own, or one a hero power of ours brings.
            int left = 0; bool major = false; int atTurn = 0;
            if (game.HasTag(TagCountdown))
            {
                int rounds = game.GetTag(TagCountdown) / 2, visits = game.GetTag(TagVisits);
                if (rounds >= 1 && visits < 2) { left = rounds; major = visits == 1; atTurn = turn + rounds; }
            }
            var ownPowers = new List<int>();
            foreach (var e in g.Entities())
            {
                if (e == null || e.GetTag(Tags.CARDTYPE) != CardTypeHeroPower || e.GetTag(Tags.CONTROLLER) != pid || !e.IsInPlay) continue;
                var c = _store.Lookup(e.CardId);
                if (c == null) continue;
                ownPowers.Add(c.Id);
                bool m;
                int at = TimewarpOffers.VisitTurn(c.Text, out m);
                if (at > turn && (left == 0 || at - turn < left)) { left = at - turn; major = m; atTurn = at; }
            }
            if (left == 0) { Say("none ahead"); return; }

            _ahead = true; _major = major; _turnsLeft = left;
            bool combat = false;
            try { combat = g.IsBattlegroundsCombatPhase; } catch { }
            _away = game.GetTag(TagOpen) == 1;

            // Opens by itself once per Timewarp, on the turn before it; closing it by hand then stays.
            string key = (major ? "major@" : "minor@") + atTurn;
            if (left == 1 && !_away && _config.TimewarpAutoOpen && _autoOpened != key) { _autoOpened = key; _open = true; }

            // The game's card tags: read from its files once, in the background.
            if (!GameCardTags.Ready)
            {
                GameCardTags.Start(HostServices.Shell?.HearthstoneDataDirectory(), TimewarpOffers.Markers, _log);
                _pool = null;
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
                _sig = sig;
            }
            Say((major ? "Major" : "Minor") + " in " + left + " (turn " + atTurn + "), lobby " + string.Join("/", lobby) + ", own type "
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
        private TimewarpPool _sample;
        private void ShowSample()
        {
            if (_sample == null)
            {
                Func<int, Dictionary<int, int>> tags = GameCardTags.Ready ? (Func<int, Dictionary<int, int>>)GameCardTags.Of : id => TimewarpOffers.SiteTags(_store.ById.TryGetValue(id, out var c) ? c : null);
                _sample = TimewarpOffers.Build(_store, tags, false, new[] { "Aberration", "Beast", "Dragon", "Pirate", "Undead" },
                    new Dictionary<string, int> { { "Beast", 3 } }, 5, false, new int[0]);
            }
            _panel.Show(_sample, 1, true, "sample", Label);
            _panel.Fade();
        }
    }
}
