using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Host;
using HsbgCardLookup.Net;
using HsbgCardLookup.Ui;

namespace HsbgCardLookup.Game
{
    /// <summary>
    /// The viewers' panels (Settings → Streaming): the toolkit's panels drawn a second time, off screen, where the player has
    /// them, and handed to OBS as pictures by <see cref="StreamServer"/>. The player's overlay is not involved: a
    /// panel can be on for the viewers and off for the player, and the other way round.
    ///
    /// Nothing is drawn or read for it unless a page is open on it (<see cref="Watched"/>), and then only a panel that
    /// changed is drawn again. A changed panel is drawn a few more times over the next seconds: its frame, and card art
    /// still loading, come in after it; a picture that came out the same is not sent again. UI thread.
    /// </summary>
    public sealed class StreamView
    {
        private const int ReadMs = 250;
        private static readonly int[] DrawAfterMs = { 60, 500, 2000, 6000 };

        /// <summary>The one running, for its settings page.</summary>
        public static StreamView Current { get; private set; }

        private readonly PluginConfig _config;
        private readonly CardStore _store;
        private readonly Dispatcher _ui;
        private readonly BgMmr _standings;
        private readonly BgHud _hud;
        private readonly SessionPanel _session;
        private readonly Action<string> _log;

        private StreamServer _server;
        private int _port;
        private StreamBoard _board;
        private FightOdds.Result _odds;
        private List<string> _tribes = new List<string>();
        private DateTime _nextRead, _nextTribes;
        private double _scale = 1;
        private sealed class Picture { public byte[] Png; public StreamPanel Panel; }
        private readonly Dictionary<string, Picture> _pictures = new Dictionary<string, Picture>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<DateTime>> _due = new Dictionary<string, List<DateTime>>(StringComparer.Ordinal);
        private int _version;

        // What the later panels read; null in the dev shot.
        internal ApmWatcher Apm; internal EffectsPanel Effects; internal TimewarpWatcher Timewarp; internal OpponentBoards Boards; internal OpponentBoardPanel BoardNames;
        private readonly DarkGiftWatcher _gifts;
        private readonly HashSet<string> _held = new HashSet<string>();
        private List<KeyValuePair<int, MatchEffect>> _counters = new List<KeyValuePair<int, MatchEffect>>();
        private double[] _apm;
        private DateTime _nextSlow;
        private volatile bool _newMatch;

        public StreamView(PluginConfig config, CardStore store, Dispatcher ui, BgMmr standings, BgHud hud, SessionPanel session, Action<string> log)
        {
            _gifts = new DarkGiftWatcher(store, config, ui, null, preview: true);
            var game = HostServices.Game;
            if (game != null) game.GameStarted += () => _newMatch = true;        // a fast requeue goes from match to match
            _config = config; _store = store; _ui = ui; _standings = standings; _hud = hud; _session = session; _log = log;
            Current = this;
            OnSettingsChanged();
        }

        /// <summary>A page is open on it (OBS has the source on screen, or a browser does).</summary>
        public bool Watched => _server != null && _server.Watched;
        /// <summary>A page is open and that panel is on for the viewers.</summary>
        public bool Wants(string id) => (Watched || _probing) && PanelScreens.OnStream(_config, id);

        // On for both, a panel reaches the viewers as pictures of what it has on the player's overlay (OnOverlay), whatever that is just now. For the
        // viewers alone it is drawn by the board, as are always the panels that hold names and ratings.
        private static readonly string[] Drawn = { "portraits", "sidebar", "tribes", "session" };
        private readonly Dictionary<FrameworkElement, Taken> _taken = new Dictionary<FrameworkElement, Taken>();
        private sealed class Taken { public string Key; public DateTime At, Next; public byte[] Pixels; public StreamPanel Panel; public int Z; }
        private int _elements;
        private bool Mirrored(string id) => TestScene == null && !_probing && Array.IndexOf(Drawn, id) < 0 && PanelScreens.Mine(_config, id) && PanelScreens.OnStream(_config, id);
        private bool ForViewers(string panel) => panel == OnOverlay.Previews || PanelScreens.OnStream(_config, panel == OnOverlay.SessionBoard ? "session" : panel);

        // dev (--feed-states with TOOLKIT_FEED_STREAM): what the viewers would get at a moment of a recorded match.
        private bool _probing;
        internal StreamScene Probe(DateTime now) { _probing = true; return Scene(now); }
        /// <summary>On, but another program holds the port.</summary>
        public bool PortTaken { get; private set; }
        public string Address => "http://localhost:" + _config.StreamPort + "/";

        /// <summary>A fight's odds arrived (UI thread).</summary>
        public void OnOdds(FightOdds.Result r) { _odds = r; }

        public void OnSettingsChanged()
        {
            if (!_config.ShowStreamView) { Close(); PortTaken = false; return; }
            PanelScreens.Begin(_config);
            if (_server != null && _port != _config.StreamPort) Close();
            if (_server == null)
            {
                _port = _config.StreamPort;
                try { _server = StreamServer.Start(_port, _log); PortTaken = false; }
                catch (Exception ex)
                {
                    if (!PortTaken) _log?.Invoke("[stream] port " + _port + ": " + ex.Message);
                    PortTaken = true;
                }
            }
            _nextRead = DateTime.MinValue;
        }

        public void Close()
        {
            _server?.Dispose();
            _server = null; _board = null;
            _pictures.Clear(); _due.Clear(); _taken.Clear();
        }

        /// <summary>About every 100 ms.</summary>
        public void Poll()
        {
            try
            {
                if (_server == null) return;
                if (!_server.Watched)
                {
                    if (_board != null) { _board = null; _pictures.Clear(); _due.Clear(); _taken.Clear(); _server.Clear(); }     // built anew for the next page, which must not get an old match's panels
                    return;
                }
                var now = DateTime.UtcNow;
                if (now >= _nextRead) { _nextRead = now.AddMilliseconds(ReadMs); Read(now); }
                Draw(now);
                // While something is arranged the player's panels show examples: the viewers keep what they have.
                if (!ArrangeSession.IsActive && TestScene == null && Mirror()) Publish();
            }
            catch (Exception ex)
            {
                if (_failed) return;
                _failed = true;                     // once: this runs ten times a second
                _log?.Invoke("[stream] " + ex);
            }
        }
        private bool _failed;

        /// <summary>Test aid (--stream-shot): this scene instead of the game.</summary>
        public StreamScene TestScene;

        private void Read(DateTime now)
        {
            double w = 1920, h = 1080;
            try
            {
                // The game's shape: panels by the portraits have to stand where a window wider than 16:9 has them.
                var hs = HostServices.Overlay?.HearthstoneRect();
                if (hs.HasValue && hs.Value.Width >= 640 && hs.Value.Height >= 360) w = Math.Round(h * Math.Max(1.2, Math.Min(3.6, hs.Value.Width / hs.Value.Height)));
            }
            catch { }
            if (_board == null) _board = new StreamBoard(_config, _store, _ui, w, h) { Mirrored = Mirrored, MirroredAt = BoxAt };
            _board.Resize(w, h);
            // As sharp as the source is large, in steps.
            double scale = Math.Max(1, Math.Min(2, Math.Ceiling(_server.PageHeight / h * 4) / 4));
            bool redraw = Math.Abs(scale - _scale) > 0.01;
            _scale = scale;

            // One panel at a time: the player's overlay is drawn on this thread too, and all of them at once held it for a second.
            var changed = _board.Show(TestScene ?? Scene(now), 1);
            if (_board.Unfinished) _nextRead = DateTime.MinValue;
            foreach (string id in redraw ? (IEnumerable<string>)StreamBoard.Layers : changed)
                _due[id] = DrawAfterMs.Select(ms => now.AddMilliseconds(ms)).ToList();
        }

        private StreamScene Scene(DateTime now)
        {
            var scene = new StreamScene();
            var game = HostServices.Game; var memory = HostServices.Memory;
            bool fight = false;
            try
            {
                scene.InMatch = game != null && game.IsBattlegroundsGame;
                scene.Duos = scene.InMatch && game.IsBattlegroundsDuosMatch;
                scene.Turn = scene.InMatch ? Math.Max(1, game.TurnNumber) : 0;
                fight = scene.InMatch && game.IsBattlegroundsCombatPhase;
            }
            catch { }
            if (!fight) _odds = null;
            scene.Odds = _odds;

            if (!scene.InMatch || _newMatch) { _newMatch = false; _gifts.ResetLive(); _held.Clear(); _counters = new List<KeyValuePair<int, MatchEffect>>(); _nextSlow = DateTime.MinValue; _tribes = new List<string>(); _nextTribes = DateTime.MinValue; }
            if (scene.InMatch && _tribes.Count < 5 && now >= _nextTribes)
            {
                _nextTribes = now.AddSeconds(1);
                try
                {
                    var names = (memory?.LobbyTribes() ?? new int[0]).Select(TribeTally.RaceName).Where(n => n != null).ToList();
                    if (names.Count > 0) _tribes = names;
                }
                catch { }
            }
            scene.Tribes = _tribes;

            if (scene.InMatch)
            {
                scene.Rows = _standings?.Standings;
                scene.Trinkets = _hud?.Trinkets ?? scene.Trinkets;
                scene.Anomaly = _hud?.Anomaly;
                try { More(scene, game, fight, now); } catch (Exception ex) { if (!_moreFailed) { _moreFailed = true; _log?.Invoke("[stream] " + ex); } }
            }
            bool menu = false;
            try { menu = memory != null && memory.OnBattlegroundsMenu; } catch { }
            if (scene.InMatch || menu) try { scene.Session = _session?.Now(); } catch { }
            return scene;
        }

        private bool _moreFailed;

        // The panels that read for themselves: each only while it is on for the viewers.
        private void More(StreamScene scene, IGameState game, bool fight, DateTime now)
        {
            if (now >= _nextSlow)
            {
                _nextSlow = now.AddSeconds(1);      // numbers that move all the time: a picture a second is enough
                var m = Wants("apm") ? Apm?.Match : null;
                _apm = m == null ? null : new[] { Apm.ApmNow, m.ThisTurn, m.Total, m.Highest };
                if (Wants("counters") && Effects != null) _counters = Effects.Now(_held);
            }
            scene.Apm = _apm;
            scene.Counters = _counters;
            var timewarp = Wants("timewarp") ? Timewarp?.Now : null;
            scene.Timewarp = timewarp;
            if (Wants("deity"))
            {
                int number = DeityCoin.OnCoin(game, out scene.DeityPlace);
                if (number > 0) _store.ById.TryGetValue(number, out scene.Deity);
            }
            if (Wants("boards") && !fight && Boards != null)
            {
                int next = OpponentBoards.NextOpponent(game);
                scene.Board = next > 0 ? Boards.For(next) : null;
                if (scene.Board != null) { scene.BoardHistory = Boards.HistoryOf(next); scene.BoardHero = BoardNames?.HeroOf(game, next); }
            }
            if (Wants("gifts") && !fight) { scene.Gifts = _gifts.LiveKey(now); scene.GiftsInto = _gifts.RenderLive; }
        }

        private void Draw(DateTime now)
        {
            bool any = false;
            foreach (string id in _due.Keys.ToList())
            {
                var times = _due[id];
                if (times.Count == 0 || now < times[0]) continue;
                times.RemoveAll(t => t <= now);
                if (times.Count == 0) _due.Remove(id);
                any |= DrawPanel(id);
            }
            if (any) Publish();
        }

        // ── Pictures of the player's own panels ─────────────────────────────────────────────────

        // Takes what is on the overlay for the viewers too, the longest untaken first, for a few milliseconds a look: the overlay is drawn on this
        // thread as well. What left the screen leaves theirs at once. True when anything changed.
        private bool Mirror()
        {
            const double most = 8;
            var canvas = HostServices.Overlay?.Canvas;
            var here = new List<FrameworkElement>();
            bool any = false;
            if (canvas != null && canvas.ActualHeight >= 360)
                for (int i = 0; i < canvas.Children.Count; i++)
                {
                    var el = canvas.Children[i] as FrameworkElement;
                    string panel = el == null || el.Visibility != Visibility.Visible || el.Opacity <= 0 ? null : OnOverlay.PanelOf(el);
                    if (panel == null || !ForViewers(panel)) continue;
                    Taken t;
                    if (!_taken.TryGetValue(el, out t)) _taken[el] = t = new Taken { Key = "own" + ++_elements };
                    int z = System.Windows.Controls.Panel.GetZIndex(el) * 1000 + i;
                    if (t.Z != z) { t.Z = z; any |= t.Panel != null; }
                    here.Add(el);
                }
            foreach (var el in _taken.Keys.Where(k => !here.Contains(k)).ToList()) { any |= _taken[el].Panel != null; _taken.Remove(el); }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var now = DateTime.UtcNow;
            foreach (var el in here.Where(e => now >= _taken[e].Next).OrderBy(e => _taken[e].At))
            {
                var t = _taken[el];
                double from = clock.Elapsed.TotalMilliseconds;
                any |= Take(el, t, canvas);
                // A large one (a long list) is taken less often: each costs the thread a twentieth of its time at most.
                t.At = now; t.Next = now.AddMilliseconds((clock.Elapsed.TotalMilliseconds - from) * 20);
                if (clock.Elapsed.TotalMilliseconds >= most) break;
            }
            return any;
        }

        private bool Take(FrameworkElement el, Taken t, System.Windows.Controls.Canvas canvas)
        {
            // All it draws, its frame and shadow included.
            var own = VisualTreeHelper.GetDescendantBounds(el);
            if (!own.IsEmpty && el.Effect != null) own.Inflate(6, 6);
            var at = own;
            double f = _board.Height / canvas.ActualHeight;
            if (!own.IsEmpty) { at = el.TransformToAncestor(canvas).TransformBounds(own); at.Scale(f, f); }
            var area = Rect.Intersect(at, new Rect(0, 0, _board.Width, _board.Height));
            if (area.IsEmpty || area.Width < 1 || area.Height < 1) { bool had = t.Panel != null; t.Panel = null; t.Pixels = null; return had; }
            area = new Rect(new Point(Math.Floor(area.Left), Math.Floor(area.Top)), new Point(Math.Ceiling(area.Right), Math.Ceiling(area.Bottom)));
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                // A brush paints an element where it stands in its parent, not at the corner.
                var from = own; from.Offset(VisualTreeHelper.GetOffset(el));
                at.Offset(-area.X, -area.Y);
                dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = from }, null, at);
            }
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(area.Width * _scale), (int)Math.Ceiling(area.Height * _scale), 96 * _scale, 96 * _scale, PixelFormats.Pbgra32);
            bmp.Render(visual);
            var pixels = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
            bmp.CopyPixels(pixels, bmp.PixelWidth * 4, 0);
            var was = t.Panel;
            bool same = was != null && t.Pixels.SequenceEqual(pixels);
            if (same && was.X == area.X && was.Y == area.Y && was.W == area.Width && was.H == area.Height) return false;
            t.Pixels = pixels;
            t.Panel = new StreamPanel { Id = t.Key, Version = same ? was.Version : ++_version, X = area.X, Y = area.Y, W = area.Width, H = area.Height, Png = same ? was.Png : Encode(bmp) };
            return true;
        }

        // A box without its frame, as what is joined to it stands against it; empty when it is not on screen.
        private Rect BoxAt(string id)
        {
            var canvas = HostServices.Overlay?.Canvas;
            var el = PanelDock.BoxOf(id);
            if (canvas == null || canvas.ActualHeight < 360 || el == null || el.Visibility != Visibility.Visible || !el.IsDescendantOf(canvas)) return Rect.Empty;
            var r = el.TransformToAncestor(canvas).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            double f = _board.Height / canvas.ActualHeight;
            r.Scale(f, f);
            return r;
        }

        // True when the viewers' picture of the panel changed.
        private bool DrawPanel(string id)
        {
            var area = _board.Drawn(id);
            Picture had;
            _pictures.TryGetValue(id, out had);
            if (area.IsEmpty) return _pictures.Remove(id);
            byte[] png = Png(_board, id, area, _scale);
            var p = had?.Panel;
            if (p != null && p.X == area.X && p.Y == area.Y && p.W == area.Width && p.H == area.Height && had.Png.SequenceEqual(png)) return false;
            _pictures[id] = new Picture { Png = png, Panel = new StreamPanel { Id = id, Version = ++_version, X = area.X, Y = area.Y, W = area.Width, H = area.Height, Png = png } };
            return true;
        }

        internal static byte[] Png(StreamBoard board, string id, Rect area, double scale)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
                dc.DrawRectangle(new VisualBrush(board.CanvasOf(id)) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, new Rect(0, 0, area.Width, area.Height));
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(area.Width * scale), (int)Math.Ceiling(area.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bmp.Render(visual);
            return Encode(bmp);
        }

        private static byte[] Encode(BitmapSource bmp)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var ms = new MemoryStream()) { enc.Save(ms); return ms.ToArray(); }
        }

        /// <summary>dev (--stream-shot): the layout with sample data into a 1920x1080 picture, "-" for none, each panel through
        /// the very drawing the stream uses. Null, or what went wrong.</summary>
        public static string SamplePicture(PluginConfig config, CardStore store, Dispatcher ui, string backdrop, string output, Action pump, Action<string> log)
        {
            try
            {
                UiFont.Config = config;
                PanelDock.Log = log;
                TribeIcons.Apply(config); PanelFrame.Apply(config); PanelFill.Apply(config); PanelInk.Apply(config);
                LobbyTribesPanel.Pool = () => store.PoolTribes();
                if (output == "-") return null;
                var board = new StreamBoard(config, store, ui);
                board.Show(StreamScene.Sample(store, config));
                var until = DateTime.UtcNow.AddSeconds(2);          // frames and card art come in after the boxes
                while (DateTime.UtcNow < until) pump();
                return Save(board, backdrop, output, log);
            }
            catch (Exception ex) { return ex.ToString(); }
        }

        /// <summary>dev: the board's layers over a backdrop ("-" = none) into a picture file. Null, or what went wrong.</summary>
        internal static string Save(StreamBoard board, string backdrop, string output, Action<string> log)
        {
            try
            {
                var all = new DrawingVisual();
                using (var dc = all.RenderOpen())
                {
                    if (backdrop != "-") dc.DrawImage(new BitmapImage(new Uri(Path.GetFullPath(backdrop))), new Rect(0, 0, board.Width, board.Height));
                    foreach (string id in StreamBoard.Layers)
                    {
                        var area = board.Drawn(id);
                        log(id + ": " + (area.IsEmpty ? "nothing" : area.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                        if (!area.IsEmpty) dc.DrawImage(BitmapFrame.Create(new MemoryStream(Png(board, id, area, 1)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad), area);
                    }
                }
                var shot = new RenderTargetBitmap((int)board.Width, (int)board.Height, 96, 96, PixelFormats.Pbgra32);
                shot.Render(all);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(shot));
                using (var f = File.Create(output)) enc.Save(f);
                return null;
            }
            catch (Exception ex) { return ex.ToString(); }
        }

        private IEnumerable<StreamPanel> Own(Func<Taken, bool> which) => _taken.Values.Where(t => t.Panel != null && which(t)).OrderBy(t => t.Z).Select(t => t.Panel);

        private void Publish() => _server.Publish(new StreamFrame
        {
            Width = _board.Width, Height = _board.Height,
            // As on the overlay: what lies under its boxes, the board's drawings, then the rest in its order.
            Panels = Own(t => t.Z < 0).Concat(StreamBoard.Layers.Where(_pictures.ContainsKey).Select(id => _pictures[id].Panel)).Concat(Own(t => t.Z >= 0)).ToList()
        });
    }
}
