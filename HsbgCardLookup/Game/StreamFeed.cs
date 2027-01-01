using System;
using System.IO;
using System.Windows.Threading;
using HsbgCardLookup.Assets;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Host;
using HsbgCardLookup.Ui;

namespace HsbgCardLookup.Game
{
    /// <summary>dev: a recorded match (--feed-states) through the viewers' layout, every panel on.</summary>
    public sealed class StreamFeed
    {
        private readonly PluginConfig _config = PluginConfig.FreshDefaults();
        private readonly CardStore _store;
        private readonly IGameState _game;
        private readonly Action<string> _log;
        private readonly string _folder;
        private readonly System.Collections.Generic.HashSet<int> _turns = new System.Collections.Generic.HashSet<int>();
        private readonly System.Collections.Generic.HashSet<string> _drawn = new System.Collections.Generic.HashSet<string>();
        private readonly StreamView _view;
        private readonly TimewarpWatcher _timewarp;
        private readonly OpponentBoards _boards;
        private readonly BgHud _hud;
        private string _said;

        public StreamFeed(string to, CardStore store, IGameState game, IClientMemory memory, Action<string> log)
        {
            var p = to.Split('|');
            _folder = p[0]; Directory.CreateDirectory(_folder);
            foreach (string t in (p.Length > 1 ? p[1] : "").Split(',')) { int n; if (int.TryParse(t, out n)) _turns.Add(n); }
            _store = store; _game = game; _log = log;
            Localization.Strings.SetLocale(null);
            HostServices.Use(game, memory, null, null);
            string hs = Environment.GetEnvironmentVariable("TOOLKIT_FEED_HS");
            if (!string.IsNullOrEmpty(hs))
            {
                GameCardTags.Start(hs, TimewarpOffers.Markers, log);
                for (int i = 0; i < 100 && !GameCardTags.Ready; i++) System.Threading.Thread.Sleep(100);
            }
            _config.StreamPanels = string.Join(",", PanelScreens.Ids);
            _config.ShowTimewarpPanel = _config.ShowDarkGifts = _config.DeityPin = _config.ShowEffectsPanel = false;     // the player's own off: the viewers' must not need them
            var ui = Dispatcher.CurrentDispatcher;
            StreamView.SamplePicture(_config, store, ui, "-", "-", null, log);
            _timewarp = new TimewarpWatcher(store, _config, ui, log) { StreamWants = () => true };
            _boards = new OpponentBoards(store, log);
            _hud = new BgHud(store, _config, ui);
            _view = new StreamView(_config, store, ui, null, _hud, null, log) { Effects = new EffectsPanel(_config, store), Timewarp = _timewarp, Boards = _boards, BoardNames = new OpponentBoardPanel(_config, store, _boards, null, true) };
        }

        public void Tick(DateTime clock)
        {
            System.Threading.Thread.Sleep(3);           // some of the watchers go by the real clock
            _timewarp.OnSettingsChanged();              // read on every look
            _hud.OnSettingsChanged(); _hud.Poll();
            _boards.Poll(); _timewarp.Poll();
            var s = _view.Probe(clock);
            string said = "turn " + s.Turn + (_game.IsBattlegroundsCombatPhase ? " fight" : " shop") + " | types " + string.Join("/", s.Tribes) + " | trinkets " + s.Trinkets.Count + " | anomaly " + s.Anomaly?.Name
                + " | counters " + string.Join(" ", s.Counters.ConvertAll(c => c.Key + ":" + c.Value.Id + "=" + c.Value.Text)) + " | timewarp " + (s.Timewarp == null ? "-" : (s.Timewarp.NextMajor ? "major " : "minor ") + s.Timewarp.Left)
                + " | deity " + (s.Deity?.Name ?? "-") + "#" + s.DeityPlace + " | board " + (s.Board == null ? "-" : s.BoardHero + " t" + s.Board.Turn + " x" + s.Board.Minions.Count) + " | gifts " + (s.Gifts ?? "-");
            if (said != _said) { _said = said; _log("[stream] " + said); }
            string at = s.Turn + (_game.IsBattlegroundsCombatPhase ? "f" : "s");
            if (!s.InMatch || !_turns.Contains(s.Turn) || s.Counters.Count == 0 || at.EndsWith("s") && s.Board == null || !_drawn.Add(at)) return;
            var ui = Dispatcher.CurrentDispatcher;
            var board = new StreamBoard(_config, _store, ui);
            board.Show(s);
            var until = DateTime.UtcNow.AddSeconds(1.5);
            while (DateTime.UtcNow < until) { ui.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle); System.Threading.Thread.Sleep(30); }
            string trouble = StreamView.Save(board, "-", Path.Combine(_folder, "turn" + at + ".png"), x => { });
            if (trouble != null) _log("[stream] " + trouble);
        }
    }
}
