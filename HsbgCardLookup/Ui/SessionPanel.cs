using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using HsbgCardLookup.Config;
using HsbgCardLookup.Game;
using HsbgCardLookup.Host;
using HsbgCardLookup.Localization;
using HsbgCardLookup.Data;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The session in a box: the rating it began at and the rating now, and its latest matches (hero,
    /// place, rating change), for the mode being played. On screen during a match and on the
    /// Battlegrounds menu. What a session is: <see cref="MatchSession"/>. Lives on the overlay canvas,
    /// moved and scaled like <see cref="TurnCounterPanel"/> (config <c>SessionHud</c>), top left by
    /// default. A right-click offers a new session (<see cref="IDockMenu"/>).
    /// </summary>
    public sealed class SessionPanel : IDockPanel, IDockMenu
    {
        public string DockId => "session";
        private static PanelLook Look => PanelInk.For("session");      // its fill, if it wears one, and the text tones on it
        // Above or below another box it shares that box's width; beside one it keeps its own height,
        // which goes with how many matches the session has.
        public bool DockStretches(bool stacked) => stacked;
        public double DockLength(bool stacked) => stacked ? _root.ActualWidth : _root.ActualHeight;
        public Border DockRoot => _root;
        // 30% of its standard size (two-line rows start larger), or the fixed floor if that is higher.
        public double DockScaleFloor => Math.Max(MinScale, PanelDock.StandardShare(0.988));
        public double DockScaleCeiling => MaxScale;
        public double DockScale
        {
            get { return _scale; }
            set { _scale = Clamp(value, MinScale, MaxScale); _shown = null; if (_root.Visibility == Visibility.Visible) { Rebuild(); Layout(); } Save(); }
        }
        public void DockMoveTo(double left, double top, bool save)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0) return;
            Canvas.SetLeft(_root, left); Canvas.SetTop(_root, top);
            _xf = left / canvas.ActualWidth; _yf = top / canvas.ActualHeight;
            if (save) Save();
        }

        public IEnumerable<KeyValuePair<string, Action>> DockMenu()
        {
            yield return new KeyValuePair<string, Action>(Strings.T("session.new"), NewSession);
        }

        private const double MinScale = 0.4, MaxScale = 4;
        private const double DefaultXF = 0.005, DefaultYF = 0.008;
        private const double BodyWidth = 222, SummaryWidth = 120;   // at scale 1, with the matches and without: the same whatever the numbers
        private const double NameWidth = 132, ChangeWidth = 36, NameSize = 15, CountSize = 13.5, TypeSize = 23, TypeOver = 8;     // the type icon as large as the sidebar's at its standard size
        private const double PlaceWidth = 18, ColumnGap = 5;          // a row's place, and the room between it and the lines on its sides
        private const double SummaryGap = 8;                         // the room on both sides of the summary line's divider
        public const int MinGames = 1, MaxGames = 10;

        private readonly PluginConfig _config;
        private readonly CardStore _store;
        private readonly MatchSession _session;
        private readonly Dispatcher _ui;
        private readonly Border _root;
        private readonly StackPanel _body;
        private readonly Border _handle;
        private readonly DispatcherTimer _handleHide;

        private bool _attached;
        private double _xf = DefaultXF, _yf = DefaultYF, _scale;   // _scale 0 = not settled yet
        private bool _dragging, _resizing, _moved;
        private Point _startCursor;
        private double _startLeft, _startTop, _startScale;
        private string _shown;                 // what the box was last built from
        private SessionView _view;
        private DateTime? _matchSince;         // when the match on screen was first seen
        private DateTime _lastReload;
        private Border _board;                 // a row's final board, shown while the mouse is on the row
        private SessionGame _boardFor;

        /// <summary>The matches the box shows (the Thief spread reads the last board from it too).</summary>
        public MatchSession Session => _session;

        private static readonly Brush PanelBg = Frozen(Color.FromArgb(0xDC, 0x0A, 0x0D, 0x14));
        private static readonly Color Good = Color.FromRgb(0x5B, 0xD6, 0x6E), Middle = Color.FromRgb(0xF0, 0xC8, 0x4A), Bad = Color.FromRgb(0xE8, 0x5D, 0x5D);
        private static readonly Brush Up = Frozen(Good), Down = Frozen(Bad);
        // The portrait inside our render of a hero card.
        private static readonly Rect HeroArt = new Rect(59 / 404.0, 38 / 419.0, 256 / 404.0, 256 / 419.0);

        public SessionPanel(PluginConfig config, CardStore store, MatchSession session, Dispatcher ui)
        {
            _config = config; _store = store; _session = session; _ui = ui;
            _body = new StackPanel();

            var arrow = new Path
            {
                Data = Geometry.Parse("M3 9 L9 3 M9 3 L9 6 M9 3 L6 3"),
                Stroke = Brushes.White, StrokeThickness = 1.6, Stretch = Stretch.Uniform, Margin = new Thickness(4)
            };
            _handle = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x00, 0x00, 0x00)),
                BorderBrush = UiKit.AccentBrush, BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed, Cursor = Cursors.SizeNESW, Child = arrow
            };
            var grid = new Grid();
            grid.Children.Add(_body);
            grid.Children.Add(_handle);
            _root = new Border
            {
                Background = Look.Background(PanelBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Visibility = Visibility.Collapsed,
                Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.75 },
                Child = grid
            };
            PanelFrame.Attach(_root);
            _root.SizeChanged += (s, e) => { if (!_dragging && !_resizing) ClampPosition(); };
            PanelDock.Register(this);

            _handleHide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _handleHide.Tick += (s, e) => { _handleHide.Stop(); if (!_resizing) _handle.Visibility = Visibility.Collapsed; };
            _handle.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginGesture(true, e); };
            _root.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginGesture(false, e); };
            _root.MouseMove += (s, e) =>
            {
                if (PanelDock.Grouped(this)) { _handle.Visibility = Visibility.Collapsed; return; }     // an assembled group has one arrow of its own
                _handle.Visibility = Visibility.Visible; _handleHide.Stop(); _handleHide.Start();
            };
            try { HostServices.Overlay?.SetHitTestVisible(_root); } catch { }

            LoadPlacement();
            _session.Reload();
        }

        private void LoadPlacement()
        {
            _xf = DefaultXF; _yf = DefaultYF; _scale = 0;
            var p = _config.SessionHud;
            if (p != null && p.WF > 0) { _xf = p.XF; _yf = p.YF; _scale = Clamp(p.WF, MinScale, MaxScale); }
        }

        /// <summary>The saved place and size were replaced wholesale (a config import, a preset).</summary>
        public void ReloadPlacement() { LoadPlacement(); _shown = null; if (_root.Visibility == Visibility.Visible) { Rebuild(); Layout(); } }

        public void OnSettingsChanged() { _shown = null; }
        public void OnLanguageChanged() { _shown = null; }
        public void CloseAll() { _ui.Invoke(new Action(() => { Hide(); RemoveHook(); })); }

        /// <summary>The recorder wrote a finished match (or the rating that came after it).</summary>
        public void MatchSaved() { _session.Reload(); }

        private void NewSession()
        {
            _config.SessionResetTicks = DateTime.UtcNow.Ticks;
            try { _config.Save(); } catch { }
            _shown = null;
        }

        /// <summary>About every 100 ms, on the UI thread.</summary>
        public void Poll()
        {
            try
            {
                var game = HostServices.Game; var memory = HostServices.Memory;
                bool sample = OpponentBoardPanel.TestBoard || TestSession;   // the sample board's test aid shows a sample session too
                bool inMatch = PanelDock.TestInMatch(game != null && game.IsBattlegroundsGame);
                bool onMenu = !inMatch && (PanelDock.TestScene == "menu" || memory != null && memory.OnBattlegroundsMenu);
                if (!inMatch) _matchSince = null; else if (_matchSince == null) _matchSince = DateTime.UtcNow;
                bool ctx = ArrangeSession.Context && PanelDock.CanvasReady;      // the counters are arranged: drawn for context
                if (!_config.ShowSessionPanel || (ArrangeSession.IsActive && !ctx) || !(inMatch || onMenu || sample || ctx)) { Hide(); return; }

                // Between matches the files are looked at again now and then: a match recorded by another
                // copy of the toolkit, or files put back by hand. A match of our own says so itself.
                var now = DateTime.UtcNow;
                if (onMenu && (now - _lastReload).TotalSeconds > 60) { _lastReload = now; _session.Reload(); }

                bool duos = inMatch && game != null ? game.IsBattlegroundsDuosMatch : _session.LastWasDuos;
                int? client = null;
                try { client = memory?.OwnRating(duos); } catch { }
                var view = sample ? Sample(_store) : _session.View(duos, _matchSince ?? now, new DateTime(Math.Max(0, _config.SessionResetTicks), DateTimeKind.Utc), _config.SessionGapHours, client);
                if (ctx && view.Current == null && view.Games.Count == 0) view = Sample(_store);     // nothing recorded yet: an example, for its size
                if (view.Current == null && view.Games.Count == 0) { Hide(); return; }
                Show(view, duos);
                ArrangeSession.Fade(_root);
            }
            catch (Exception ex)
            {
                if (_failed) return;
                _failed = true;             // once: this runs ten times a second
                try { PanelDock.Log?.Invoke("[session] " + ex); } catch { }
            }
        }
        private bool _failed;

        // ── Its picture in the settings: a session filling up, the newest match on top ──────────
        // Eight matches come in one by one, as many shown as "Matches shown" allows (older ones drop off
        // the bottom, as in a match); then it holds and starts over.
        private static readonly string[] DemoHeroes = { "BG23_HERO_306", "TB_BaconShop_HERO_34", "BG21_HERO_000", "TB_BaconShop_HERO_41", "TB_BaconShop_HERO_08", "BG20_HERO_202", "TB_BaconShop_HERO_56", "BG20_HERO_100" };
        private static readonly int[] DemoPlaces = { 1, 5, 8, 3, 6, 2, 4, 1 }, DemoChanges = { 95, -12, -81, 52, -38, 71, 24, 102 };   // oldest first
        private static readonly string[] DemoTypes = { "Beast", "Mech", "Undead", "Dragon", "Pirate", "Murloc", "Demon", "Elemental" };
        private const int DemoStart = 6480;

        /// <param name="still">The full session at once, nothing moving: for every page but the Session tab's own.</param>
        public static FrameworkElement Preview(PluginConfig config, CardStore store, Dispatcher ui, out Action refresh, bool still = false)
        {
            var body = new StackPanel();
            var box = new Border
            {
                Background = Look.Background(PanelBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 6, 9, 7), Child = body, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top
            };
            PanelFrame.Attach(box);
            int count = still ? DemoHeroes.Length : 0;
            var heroes = DemoCards.Heroes(store, DemoHeroes, DemoHeroes.Length);     // the ones still offered, else others
            Action paint = () =>
            {
                try
                {
                    var v = new SessionView { Start = DemoStart };
                    int rating = DemoStart;
                    for (int i = 0; i < count; i++) rating += DemoChanges[i];
                    v.Current = rating;
                    int r = rating;
                    for (int i = count - 1; i >= 0; i--)            // newest first
                    {
                        v.Games.Add(new SessionGame { Hero = i < heroes.Count ? heroes[i] : "", Place = DemoPlaces[i], Rating = r, Change = DemoChanges[i], Types = SampleTypes(DemoTypes[i]) });
                        r -= DemoChanges[i];
                    }
                    FrameworkElement newest;
                    Fill(body, v, config, store, ui, 1, Math.Max(MinGames, Math.Min(MaxGames, config.SessionGames)), out newest);
                    if (newest != null && !still)
                        newest.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(350)));
                    box.Opacity = config.ShowSessionPanel ? 1 : 0.4;
                }
                catch { }
            };
            // The room the full session takes, kept from the start, so the page under it doesn't jump as rows come in.
            var room = new Grid { VerticalAlignment = VerticalAlignment.Top };
            room.Children.Add(box);
            Action reserve = () =>
            {
                int was = count;
                count = DemoHeroes.Length; paint();
                box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                room.MinHeight = box.DesiredSize.Height;
                count = was; paint();
            };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            int hold = 0;
            timer.Tick += (s, e) =>
            {
                if (count < DemoHeroes.Length) { count++; paint(); return; }
                if (++hold < 4) return;                             // the full session stays a moment
                hold = 0; count = 0; paint();
            };
            if (!still) { box.Loaded += (s, e) => timer.Start(); box.Unloaded += (s, e) => timer.Stop(); }
            reserve();
            refresh = reserve;
            return room;
        }

        /// <summary>Test aid: the sample session on its own, without the sample board.</summary>
        public static bool TestSession;

        internal static SessionView Sample(CardStore store)
        {
            // The third match is a private lobby: no rating, a dash for its change.
            var v = new SessionView { Start = 6521, Current = 6612 };
            var heroes = DemoCards.Heroes(store, new[] { "TB_BaconShop_HERO_56", "BG20_HERO_202", "TB_BaconShop_HERO_08", "BG21_HERO_000", "TB_BaconShop_HERO_34" }, 5);
            int[] places = { 1, 5, 3, 8, 2 };
            int?[] changes = { 98, -24, null, -77, 94 };
            string[] types = { "Demon", "Murloc", "Pirate", "Undead", "Dragon" };
            int rating = 6612;
            for (int i = 0; i < heroes.Count; i++)
            {
                bool ranked = changes[i].HasValue;
                v.Games.Add(new SessionGame { Hero = heroes[i], Place = places[i], Rating = ranked ? rating : (int?)null, Change = changes[i], Types = SampleTypes(types[i]) });
                if (ranked) rating -= changes[i].Value;
            }
            return v;
        }

        private void Hide()
        {
            HideBoard();
            if (_root.Visibility != Visibility.Collapsed) _root.Visibility = Visibility.Collapsed;
        }

        // ── A match's final board, beside the box while the mouse is on its row ─────────────────

        private void HoverRow(FrameworkElement row, SessionGame g)
        {
            if (g.FinalBoard == null || g.FinalBoard.Count == 0) return;
            ((Panel)row).Background = Brushes.Transparent;     // the whole row answers the mouse, not only its words
            row.MouseEnter += (s, e) => ShowBoard(row, g);
            row.MouseLeave += (s, e) => { if (ReferenceEquals(_boardFor, g)) HideBoard(); };
        }

        private void ShowBoard(FrameworkElement row, SessionGame g)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || _dragging || _resizing || ArrangeSession.IsActive || !_config.SessionBoardHover) return;
            double s = Math.Max(0.35, canvas.ActualHeight / 1080.0 * 0.6);
            if (_board == null)
            {
                _board = new Border
                {
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                    IsHitTestVisible = false, Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.75 }
                };
                canvas.Children.Add(OnOverlay.Of(OnOverlay.SessionBoard, _board));
                Panel.SetZIndex(_board, 800);
            }
            _board.Background = Look.Background(PanelBg); _board.BorderBrush = Look.Line;       // as the box it hangs beside
            FillBoard(_board, LastBoard.FromRecord(g.FinalBoard, _store), s);
            _board.Visibility = Visibility.Visible;
            _boardFor = g;
            _board.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Size size = _board.DesiredSize;
            // Beside the box, on the side with room; level with the row, kept on screen.
            Point at = row.TranslatePoint(new Point(0, 0), canvas);
            double x = PanelFrame.Beside(_root, size.Width, 6 * s, canvas.ActualWidth, false);
            double y = at.Y + row.ActualHeight / 2 - size.Height / 2;
            Canvas.SetLeft(_board, x);
            Canvas.SetTop(_board, Math.Max(0, Math.Min(y, canvas.ActualHeight - size.Height)));
        }

        /// <summary>A final board's box, as it hangs beside the panel (the settings' picture draws one too).</summary>
        internal static Border BoardBox(System.Collections.Generic.IList<BoardMinion> minions, double s)
        {
            var box = new Border
            {
                Background = Look.Background(PanelBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                IsHitTestVisible = false, Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.75 }
            };
            FillBoard(box, minions, s);
            return box;
        }

        private static void FillBoard(Border box, System.Collections.Generic.IList<BoardMinion> minions, double s)
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("session.finalBoard").ToUpper(CultureInfo.CurrentCulture), Foreground = Look.Muted, FontSize = 10.5 * s / 0.6,
                FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 3 * s)
            });
            stack.Children.Add(LastBoard.Row(minions, s));
            box.Child = stack;
            box.Padding = new Thickness(8 * s, 5 * s, 8 * s, 4 * s);
        }

        /// <summary>The box with the sample session, still (the settings' final-board picture);
        /// <paramref name="topRow"/> is its newest match's row.</summary>
        internal static Border SampleBox(PluginConfig config, CardStore store, Dispatcher ui, double s, out FrameworkElement topRow, bool graph = false)
        {
            return Box(config, store, ui, Sample(store), s, out topRow, graph);
        }

        /// <summary>The box for a session at a scale, apart from the live one: the settings' picture and the stream layout.</summary>
        internal static Border Box(PluginConfig config, CardStore store, Dispatcher ui, SessionView view, double s, out FrameworkElement topRow, bool graph = false)
        {
            var body = new StackPanel();
            var box = new Border
            {
                Background = Look.Background(PanelBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9 * s, 6 * s, 9 * s, 7 * s), Child = body, IsHitTestVisible = false
            };
            Fill(body, view, config, store, ui, s, Math.Max(MinGames, Math.Min(MaxGames, config.SessionGames)), out topRow, graph: graph);
            return box;
        }

        /// <summary>The session as of now, for the stream layout (the player's own box may be off); null when there is nothing in it.</summary>
        public SessionView Now()
        {
            var game = HostServices.Game;
            bool duos = _matchSince != null && game != null ? game.IsBattlegroundsDuosMatch : _session.LastWasDuos;
            int? client = null;
            try { client = HostServices.Memory?.OwnRating(duos); } catch { }
            var view = _session.View(duos, _matchSince ?? DateTime.UtcNow, new DateTime(Math.Max(0, _config.SessionResetTicks), DateTimeKind.Utc), _config.SessionGapHours, client);
            return view.Current == null && view.Games.Count == 0 ? null : view;
        }

        private void HideBoard()
        {
            _boardFor = null;
            if (_board != null && _board.Visibility != Visibility.Collapsed) _board.Visibility = Visibility.Collapsed;
        }

        private void Show(SessionView view, bool duos)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) return;
            if (!_attached)
            {
                canvas.Children.Add(_root);
                canvas.SizeChanged += (s, e) => { if (_root.Visibility == Visibility.Visible) Layout(); };
                _attached = true;
            }
            if (_scale <= 0 && canvas.ActualHeight > 0)
            {
                // Two-line rows start a quarter larger: about the width of the strip left of the leaderboard.
                // One-line rows at the owner's size (2026-11-27).
                _scale = Clamp(0.988 * canvas.ActualHeight / 1080.0, MinScale, MaxScale);
                Save();
            }
            int rows = Math.Max(MinGames, Math.Min(MaxGames, _config.SessionGames));
            string sig = string.Join("|", new[] { duos ? "d" : "s", _config.SessionShowGames ? "g" : "", _config.SessionGraph ? "r" : "", view.Start?.ToString(), view.Current?.ToString(), view.Games.Count.ToString(CultureInfo.InvariantCulture), Strings.Web, TribeIcons.Look, _scale.ToString("0.###", CultureInfo.InvariantCulture) }
                .Concat(view.Games.Take(rows).Select(g => g.Hero + ":" + g.Place + ":" + g.Change + ":" + TypeOf(g))));
            _view = view;
            bool rebuilt = sig != _shown;
            if (rebuilt) { _shown = sig; Rebuild(); }
            if (_root.Visibility != Visibility.Visible) { _root.Visibility = Visibility.Visible; Layout(); }
            if (rebuilt) PanelDock.Invalidate();
        }

        // ── The box's content ───────────────────────────────────────────────────────────────────

        private void Rebuild()
        {
            var view = _view;
            if (view == null || _scale <= 0) return;
            double s = _scale;
            _root.BorderBrush = Look.Line;
            _root.Background = Look.Background(PanelBg); PanelFill.Align(_root);
            _root.Padding = new Thickness(9 * s, 6 * s, 9 * s, 7 * s);
            _handle.Margin = new Thickness(0, 2 - 6 * s, 2 - 9 * s, 0);     // in the box's own corner, whatever the padding
            FrameworkElement newest;
            HideBoard();                        // its row is about to be replaced
            Fill(_body, view, _config, _store, _ui, s, Math.Max(MinGames, Math.Min(MaxGames, _config.SessionGames)), out newest, HoverRow);
        }

        // The box's words and rows, for the box itself and for its picture in the settings. newest: the
        // top match's row (null without one).
        private static void Fill(StackPanel body, SessionView view, PluginConfig config, CardStore store, Dispatcher ui, double s, int rows, out FrameworkElement newest,
            Action<FrameworkElement, SessionGame> hover = null, bool graph = false)
        {
            newest = null;
            var _body = body; var _config = config; var _store = store;
            _body.MinWidth = (!_config.SessionShowGames ? SummaryWidth : BodyWidth) * s;
            _body.Children.Clear();

            int? net = view.Games.Count > 0 && view.Start.HasValue && view.Current.HasValue ? view.Current - view.Start : null;
            // The title gives way to the session's net change beside it: a long one (some languages) is cut.
            // A row of its own with a line under it, the first line of the box's grid (owner, 2026-12-21).
            var head = new Grid { MinHeight = 22 * s };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock
            {
                Text = Strings.T("session.title").ToUpper(CultureInfo.CurrentCulture), Foreground = Look.Muted, FontSize = 10.5 * s, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (net.HasValue)
            {
                var total = ChangeText(net.Value, 13 * s, HorizontalAlignment.Right);
                total.Margin = new Thickness(6 * s, 0, 0, 0);
                Grid.SetColumn(total, 1);
                head.Children.Add(total);
            }
            _body.Children.Add(head);
            _body.Children.Add(Line(0.9, new Thickness(0, 2 * s, 0, 4 * s)));

            // The count's column on the summary line stands over the places and changes of the table: as wide as
            // the widest usual count in this language, with the places' column widened to match, so the summary's
            // divider is the places' left line and the count never moves as matches come in.
            double countW = 0, placeW = PlaceWidth * s;
            if (view.Games.Count > 0)
            {
                var probe = UiFont.Body(new TextBlock { Text = Strings.P("session.games", 88), FontSize = CountSize * s, FontWeight = FontWeights.SemiBold });
                probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                countW = Math.Max((ChangeWidth + PlaceWidth + 2 * ColumnGap - SummaryGap) * s + 1, Math.Ceiling(probe.DesiredSize.Width));
                placeW = countW + (SummaryGap - ChangeWidth - 2 * ColumnGap) * s - 1;
            }

            if (view.Current.HasValue)
            {
                string from = view.Start.HasValue && view.Games.Count > 0 ? view.Start.Value.ToString(CultureInfo.InvariantCulture) + " → " : "";
                _body.Children.Add(SummaryLine(view.RatingHidden ? "—" : from + view.Current.Value.ToString(CultureInfo.InvariantCulture), view.Games.Count, s, countW, _config.SessionGraph || graph ? RatingPath(view) : null));
                // Wide enough for the widest the line usually gets, so the box keeps its size as matches come in.
                if (view.Games.Count > 0)
                {
                    var widest = SummaryLine("8888 → 8888", 88, s, countW);
                    foreach (var t in ((Grid)widest).Children.OfType<TextBlock>()) UiFont.Body(t);
                    widest.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    _body.MinWidth = Math.Max(_body.MinWidth, Math.Ceiling(widest.DesiredSize.Width));
                }
            }

            if (!_config.SessionShowGames || view.Games.Count == 0) return;
            // A table under the summary: a line above it and between its rows, and lines down it on both
            // sides of the places, so the places and the rating changes stand in columns of their own. The change column holds a sign and three digits whatever
            // the numbers are ("+300" is common as a season starts), so the rows line up.
            _body.Children.Add(Line(0.9, new Thickness(0, 6 * s, 0, 0)));
            bool first = true, types = view.Games.Take(rows).Any(g => TypeOf(g) != null);     // the icons' column, once a match has one
            foreach (var g in view.Games.Take(rows))
            {
                if (!first) _body.Children.Add(Line(0.4, new Thickness(0)));
                first = false;
                // A hero skin is its own card ("TB_BaconShop_HERO_90_SKIN_G"); we show the hero it dresses.
                // A hero our card data doesn't hold (gone from the game since) has no picture and no name.
                BgCard hero = null;
                try { hero = g.Hero == null ? null : _store?.Lookup(Regex.Replace(g.Hero, "_SKIN_[A-Za-z0-9]+$", "")) ?? _store?.Lookup(g.Hero); } catch { }
                var row = new Grid { Height = 33 * s };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ChangeWidth * s) });
                if (newest == null) newest = row;
                row.Children.Add(Portrait(hero, 29 * s, ui));
                if (types)
                {
                    // What the final board mostly was, as the portraits and the sidebar say it.
                    var type = new Ellipse
                    {
                        Width = TypeSize * s, Height = TypeSize * s, Fill = TribeIcons.BrushFor(TypeOf(g)), Stroke = TypeOf(g) == null ? null : TribeIcons.Ring, StrokeThickness = 1.2 * s,
                        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-TypeOver * s, 0, 0, 0)
                    };
                    Grid.SetColumn(type, 1);
                    Panel.SetZIndex(type, 1);           // over the portrait's edge, which leaves the name more room
                    row.Children.Add(type);
                }
                double typeW = types ? (TypeSize - TypeOver) * s : 0;
                var name = new TextBlock
                {
                    Text = hero?.DisplayName ?? "", Foreground = Look.Secondary, FontSize = NameSize * s, TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = NameWidth * s - (types ? typeW - 2 * s : 0), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness((types ? 4 : 6) * s + typeW, 0, 4 * s, 0), VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(name, 1);
                row.Children.Add(name);
                var before = new Rectangle { Width = 1, Fill = Look.Line, Opacity = 0.9, Margin = new Thickness(0, 0, ColumnGap * s, 0), SnapsToDevicePixels = true };
                Grid.SetColumn(before, 2);
                row.Children.Add(before);
                var place = new TextBlock
                {
                    Text = g.Place.ToString(CultureInfo.InvariantCulture), FontSize = 16 * s, FontWeight = FontWeights.Bold, Foreground = Frozen(PlaceColor(g)),
                    Width = placeW, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(place, 3);
                row.Children.Add(place);
                var divider = new Rectangle { Width = 1, Fill = Look.Line, Opacity = 0.9, Margin = new Thickness(ColumnGap * s, 0, 0, 0), SnapsToDevicePixels = true };
                Grid.SetColumn(divider, 4);
                row.Children.Add(divider);
                {
                    // A private lobby moves no rating: a dash, like the sidebar's empty rows.
                    var change = g.Change.HasValue ? ChangeText(g.Change.Value, 14 * s, HorizontalAlignment.Right) : NoChange(14 * s, HorizontalAlignment.Right);
                    Grid.SetColumn(change, 5);
                    row.Children.Add(change);
                }
                hover?.Invoke(row, g);
                _body.Children.Add(row);
            }
        }

        /// <summary>The match's most common minion type, by the game's own rule; null when its record has none.</summary>
        private static string TypeOf(SessionGame g)
        {
            int count;
            return g.Types == null || g.Types.Count == 0 ? null : TribeTally.Dominant(g.Types, out count);
        }

        private static Dictionary<int, int> SampleTypes(string type) => new Dictionary<int, int> { { TribeTally.RaceId(type), 5 } };

        private static Rectangle Line(double opacity, Thickness margin) => new Rectangle
        {
            Height = 1, Fill = Look.Line, Opacity = opacity, Margin = margin, SnapsToDevicePixels = true
        };

        private static TextBlock NoChange(double size, HorizontalAlignment align) => new TextBlock
        {
            Text = "—", Foreground = Look.Muted, FontSize = size, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center
        };

        /// <summary>The rating as the session began and after each rated match, oldest first; null with too few to draw, or
        /// when the rating is kept from the viewers.</summary>
        private static double[] RatingPath(SessionView view)
        {
            var rated = view.Games.Where(g => g.Rating.HasValue).Reverse().Select(g => (double)g.Rating.Value).ToList();
            return view.RatingHidden || !view.Start.HasValue || rated.Count < 3 ? null : new[] { (double)view.Start.Value }.Concat(rated).ToArray();
        }

        /// <summary>The session's rating as a faint line over a fading fill: green when it is up on its start, red when down.</summary>
        private sealed class RatingGraph : FrameworkElement
        {
            private readonly double[] _path;
            private readonly double _s;
            public RatingGraph(double[] path, double s) { _path = path; _s = s; IsHitTestVisible = false; }

            protected override void OnRender(DrawingContext dc)
            {
                double w = ActualWidth, h = ActualHeight, pad = 3 * _s, lo = _path.Min(), range = Math.Max(1, _path.Max() - lo);
                if (w <= 2 * pad || h <= 2 * pad) return;
                var at = _path.Select((v, i) => new Point(pad + (w - 2 * pad) * i / (_path.Length - 1), pad + (h - 2 * pad) * (1 - (v - lo) / range))).ToList();
                Color c = _path[_path.Length - 1] >= _path[0] ? Good : Bad;
                var line = new StreamGeometry();
                using (var g = line.Open()) { g.BeginFigure(at[0], false, false); g.PolyLineTo(at.Skip(1).ToList(), true, true); }
                var area = new StreamGeometry();
                using (var g = area.Open()) { g.BeginFigure(new Point(at[0].X, h), true, true); g.PolyLineTo(at.Concat(new[] { new Point(at[at.Count - 1].X, h) }).ToList(), false, false); }
                dc.DrawGeometry(new LinearGradientBrush(Color.FromArgb(0x48, c.R, c.G, c.B), Color.FromArgb(0x08, c.R, c.G, c.B), 90), null, area);
                var ink = Frozen(Color.FromArgb(0x80, c.R, c.G, c.B));
                dc.DrawGeometry(null, new Pen(ink, 1.4 * _s) { LineJoin = PenLineJoin.Round }, line);
                dc.DrawEllipse(Frozen(c), null, at[at.Count - 1], 2.2 * _s, 2.2 * _s);
            }
        }

        // "from → to | N games": the session's rating, and at the panel's right, past a divider like the table's,
        // how many matches the session has, in the rating's own colour.
        private static FrameworkElement SummaryLine(string rating, int games, double s, double countWidth, double[] path = null)
        {
            Func<string, HorizontalAlignment, TextBlock> text = (t, align) => new TextBlock
            {
                Text = t, Foreground = Look.Bright, FontSize = 17 * s, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center
            };
            var line = new Grid { Margin = new Thickness(0, 1 * s, 0, 0) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            // Behind the numbers, in the room the row already has: from the line above it to the one below.
            if (path != null) line.Children.Add(new RatingGraph(path, s) { Margin = new Thickness(0, -5 * s, -SummaryGap * s, -6 * s) });
            line.Children.Add(text(rating, HorizontalAlignment.Center));
            if (games > 0)
            {
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var divider = new Rectangle { Width = 1, Fill = Look.Line, Opacity = 0.9, Margin = new Thickness(SummaryGap * s, 2 * s, SummaryGap * s, 2 * s), SnapsToDevicePixels = true };
                Grid.SetColumn(divider, 1);
                line.Children.Add(divider);
                var count = text(Strings.P("session.games", games), HorizontalAlignment.Stretch);
                count.TextAlignment = TextAlignment.Center;
                count.FontSize = CountSize * s;       // smaller than the rating: at its size the places under it stood in twice the room they need
                count.Width = countWidth;
                Grid.SetColumn(count, 2);
                line.Children.Add(count);
            }
            return line;
        }

        private static TextBlock ChangeText(int change, double size, HorizontalAlignment align) => new TextBlock
        {
            Text = change > 0 ? "+" + change.ToString(CultureInfo.InvariantCulture) : change < 0 ? "−" + (-change).ToString(CultureInfo.InvariantCulture) : "0",
            Foreground = change > 0 ? Up : change < 0 ? Down : Look.Secondary, FontSize = size, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center
        };

        // A Duos place in Solos terms (owner, 2026-12-01): each is the pair of Solos places it stands for, 1st-2nd,
        // 3rd-4th, 5th-6th, 7th-8th.
        private static readonly double[] DuosAsSolos = { 1.5, 3.5, 5.5, 7.5 };

        /// <summary>Green for 1st through yellow for 4th to red for 8th; a Duos place is coloured as its Solos counterpart.</summary>
        public static Color PlaceColor(SessionGame g)
        {
            double place = g.Duos ? DuosAsSolos[Math.Max(1, Math.Min(4, g.Place)) - 1] : Math.Max(1, Math.Min(8, g.Place));
            return place <= 4 ? Mix(Good, Middle, (place - 1) / 3) : Mix(Middle, Bad, (place - 4) / 4);
        }

        private static Color Mix(Color a, Color b, double t) =>
            Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        private static Ellipse Portrait(BgCard card, double size, Dispatcher ui)
        {
            var e = new Ellipse
            {
                Width = size, Height = size, Fill = UiKit.Br(Color.FromRgb(0x23, 0x2B, 0x3B)), Stroke = Look.Line, StrokeThickness = 1,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (card == null) return e;
            Action<BitmapSource> set = bmp => e.Fill = new ImageBrush(bmp) { Viewbox = HeroArt, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.UniformToFill };
            try
            {
                var hit = CardArt.GetSync(card, false, 0);
                if (hit != null) set(hit);
                else CardArt.LoadAsync(card, false, 0).ContinueWith(t =>
                {
                    if (t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result != null)
                        ui.BeginInvoke(new Action(() => set(t.Result)));
                });
            }
            catch { }
            return e;
        }

        private void Layout()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || canvas.ActualHeight <= 0) return;
            ClampPosition();
        }

        private void ClampPosition()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) return;
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw <= 0 || ch <= 0 || PanelDock.Holds(this)) return;
            Canvas.SetLeft(_root, Clamp(_xf * cw, 0, Math.Max(0, cw - _root.ActualWidth)));
            Canvas.SetTop(_root, Clamp(_yf * ch, 0, Math.Max(0, ch - _root.ActualHeight)));
        }

        // ── Move / resize gestures (LL mouse hook, installed only for the gesture) ───────────────

        private void BeginGesture(bool resize, MouseButtonEventArgs e)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (!_attached || _dragging || _resizing || canvas == null) return;
            try { _startCursor = e.GetPosition(canvas); } catch { return; }
            _startLeft = Canvas.GetLeft(_root); _startTop = Canvas.GetTop(_root); _startScale = _scale;
            if (double.IsNaN(_startLeft) || double.IsNaN(_startTop)) return;
            _moved = false; _dragging = !resize; _resizing = resize;
            InstallHook();
        }

        private void OnGestureMove()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) { EndGesture(false); return; }
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw <= 0 || ch <= 0) return;
            Point cur;
            try { GetCursorPos(out POINT p); cur = canvas.PointFromScreen(new Point(p.X, p.Y)); }
            catch { return; }
            double dx = cur.X - _startCursor.X, dy = cur.Y - _startCursor.Y;
            if (Math.Abs(dx) + Math.Abs(dy) > 1) _moved = true;
            if (_dragging)
            {
                Canvas.SetLeft(_root, Clamp(_startLeft + dx, 0, Math.Max(0, cw - _root.ActualWidth)));
                Canvas.SetTop(_root, Clamp(_startTop + dy, 0, Math.Max(0, ch - _root.ActualHeight)));
                PanelDock.Dragging(this);
            }
            else if (_resizing)
            {
                // Drag up or right to scale up; the box keeps its top-left corner.
                double before = _scale;
                _scale = PanelDock.Resize(before, Clamp(_startScale * (1 + (dx - dy) / 160.0), MinScale, MaxScale), DockScaleFloor, PanelDock.BoxOf(this), this);
                _moved = true;
                Rebuild();
                Layout();
                PanelDock.Scaled(this, _scale / before);
            }
        }

        private void EndGesture(bool persist = true)
        {
            if (!_dragging && !_resizing) return;
            bool dragged = _dragging;
            _dragging = _resizing = false;
            RemoveHook();
            _shown = null;                       // built at the size it ended on
            var canvas = HostServices.Overlay?.Canvas;
            if (!persist || !_moved || canvas == null || canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0) return;
            if (dragged)
            {
                PanelDock.Dropped(this);
                _xf = Canvas.GetLeft(_root) / canvas.ActualWidth;
                _yf = Canvas.GetTop(_root) / canvas.ActualHeight;
            }
            Save();
        }

        private void Save()
        {
            try
            {
                var p = _config.SessionHud ?? (_config.SessionHud = new HudPlacement());
                p.Set = true; p.XF = _xf; p.YF = _yf; p.WF = _scale;
                _config.Save();
            }
            catch { }
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        // ── Gesture hook plumbing (canvas thread; never swallows) ────────────────────────────────

        private IntPtr _hook = IntPtr.Zero;
        private LowLevelMouseProc _proc;
        private readonly GestureMoves _moves = new GestureMoves();

        private void InstallHook()
        {
            if (_hook != IntPtr.Zero) return;
            try { _proc = HookProc; _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0); }
            catch { _hook = IntPtr.Zero; _proc = null; _dragging = _resizing = false; }
        }

        private void RemoveHook()
        {
            if (_hook == IntPtr.Zero) return;
            try { UnhookWindowsHookEx(_hook); } catch { }
            _hook = IntPtr.Zero; _proc = null;
        }

        private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                if (wParam == (IntPtr)WM_MOUSEMOVE) { try { _moves.Moved(OnGestureMove); } catch { } }
                else if (wParam == (IntPtr)WM_LBUTTONUP) { try { _moves.Flush(); EndGesture(); } catch { } }
            }
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
        private const int WH_MOUSE_LL = 14, WM_MOUSEMOVE = 0x0200, WM_LBUTTONUP = 0x0202;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT lpPoint);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetModuleHandle(string lpModuleName);
    }
}
