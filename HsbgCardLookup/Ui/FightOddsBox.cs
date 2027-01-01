using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using HsbgCardLookup.Config;
using HsbgCardLookup.Host;
using HsbgCardLookup.Localization;
using HsbgCardLookup.Sim;

namespace HsbgCardLookup.Ui
{
    /// <summary>The fight's odds in a rectangle attached to the top centre of the game, where the opponent's last board
    /// shows (which covers it): win / tie / loss tiles, one line split in their shares, then the average damage and the
    /// chance of a kill on each side. A spinner from the fight's start until the engine has them.</summary>
    public sealed class FightOddsBox
    {
        private static readonly Color Good = Color.FromRgb(0x86, 0xC9, 0x8C), Bad = Color.FromRgb(0xD9, 0x85, 0x85), Even = Color.FromRgb(0x7E, 0x8A, 0xA0);
        private static readonly Brush GoodBrush = Frozen(Good), BadBrush = Frozen(Bad), EvenBrush = Frozen(Even),
            TileBrush = Frozen(Color.FromArgb(0x57, 0x39, 0x47, 0x5E)),
            NoteBrush = Frozen(Color.FromRgb(0x8E, 0x9A, 0xAD));
        private static readonly Geometry Sword = Geometry.Parse("F1 M14.5,1.5 L11.6,2.1 L4.9,8.8 L7.2,11.1 L13.9,4.4 Z M3.2,7.3 L8.7,12.8 L7.6,13.9 L2.1,8.4 Z M4.3,10.7 L5.3,11.7 L3.3,13.7 L2.3,12.7 Z M2.3,12.6 A1.1,1.1 0 1 1 2.3,14.8 A1.1,1.1 0 1 1 2.3,12.6 Z");
        private static readonly Geometry Skull = Geometry.Parse("F0 M8,1.5 C4.7,1.5 2.2,3.8 2.2,6.9 C2.2,8.8 3.2,10.3 4.5,11.2 L4.5,12.8 C4.5,13.5 5,14 5.7,14 L10.3,14 C11,14 11.5,13.5 11.5,12.8 L11.5,11.2 C12.8,10.3 13.8,8.8 13.8,6.9 C13.8,3.8 11.3,1.5 8,1.5 Z M5.6,9.3 A1.5,1.5 0 1 1 5.6,6.3 A1.5,1.5 0 0 1 5.6,9.3 Z M10.4,9.3 A1.5,1.5 0 1 1 10.4,6.3 A1.5,1.5 0 0 1 10.4,9.3 Z");

        private readonly PluginConfig _config;
        private readonly PillArrange _arrange;      // moving / sizing it from Settings
        /// <summary>The box's background at a transparency in percent (0 = opaque).</summary>
        private static Brush Shell(int transparency) =>
            Frozen(Color.FromArgb((byte)Math.Round(255 * (100 - Math.Max(0, Math.Min(100, transparency))) / 100.0), 0x0A, 0x0D, 0x14));

        private Border _host, _full, _tab;          // the box's place; the whole box; its small entry in the shop
        private readonly ScaleTransform _grow = new ScaleTransform(1, 1);
        private Game.FightOdds.Result _last;        // the latest fight's odds, kept through the shop after it
        private int _round; private bool _waiting;  // the latest fight, and whether its odds are still being worked out
        private RotateTransform _spin;              // the spinner's, while it turns
        private bool _polledFight, _over;           // in a fight at the last poll; _last is of a fight that has ended
        /// <summary>Takes the reports of odds that look wrong; null = there is no button for it.</summary>
        public Game.OddsReporter Reports;
        private Border _flag;                       // the button for that, beside the whole box
        private Path _flagMark;
        private string _flagLook;
        private const double FlagSize = 24;
        private bool _attached, _fight, _open, _expanded = true;
        private string _lastSig;

        public FightOddsBox(PluginConfig config)
        {
            _config = config;
            _arrange = new PillArrange(config, () => _config.FightOddsHud ?? (_config.FightOddsHud = new HudPlacement()), Layout);
        }

        /// <summary>A fight's odds arrived (UI thread).</summary>
        public void Show(Game.FightOdds.Result r)
        {
            var g = HostServices.Game;
            if (g == null || !g.IsBattlegroundsMatch || !g.IsBattlegroundsCombatPhase || r.Round != _round) return;
            _last = r; _waiting = _over = false; _lastSig = null;
            Poll();
        }

        /// <summary>A fight begins: the last one's odds go, and the box waits for the new ones (UI thread).</summary>
        public void Wait(int round) { _round = round; _last = null; _waiting = true; _lastSig = null; Poll(); }

        /// <summary>A fight that gets no odds: nothing to wait for (UI thread).</summary>
        public void NoOdds(int round) { if (round == _round) { _waiting = false; Poll(); } }

        /// <summary>Whole through a fight; in the shop after it a small entry that opens it again; gone with the
        /// match. A sample while it is arranged.</summary>
        public void Poll()
        {
            if (_flag != null && _flag.CheckAccess() && _host.Visibility == Visibility.Visible) PaintFlag();       // a report goes from waiting to sent by itself
            bool arranging = ArrangeSession.Active == ArrangeTarget.Odds;
            bool match = false, fight = false;
            try { var g = HostServices.Game; match = g != null && g.IsBattlegroundsMatch; fight = match && g.IsBattlegroundsCombatPhase; } catch { }
            if (!match) _last = null;
            if (!match || (!fight && _polledFight)) _waiting = false;      // over without odds
            if (!fight && _polledFight) _over = true;
            if (fight && _over) { _last = null; _over = false; }           // the next fight is on: its own odds or none
            _polledFight = fight;
            bool show = arranging || ((_last != null || _waiting) && _config.ShowFightOdds && !ArrangeSession.IsActive);
            string sig = (show ? "1" : "0") + (arranging ? "a" : "") + (fight ? "f" : "") + (_waiting ? "w" : "") + (_last == null ? "" : _last.Round.ToString(CultureInfo.InvariantCulture));
            if (sig == _lastSig) return;
            _lastSig = sig;
            var d = HostServices.Overlay?.Canvas?.Dispatcher;
            if (d == null) return;
            if (d.CheckAccess()) Apply(show, arranging, fight); else d.BeginInvoke(new Action(() => Apply(show, arranging, fight)));
        }

        public void OnSettingsChanged()
        {
            _lastSig = null;
            var d = HostServices.Overlay?.Canvas?.Dispatcher;
            if (d != null && d.CheckAccess()) Layout();
        }

        public void CloseAll()
        {
            try
            {
                HostServices.Overlay?.Canvas?.Dispatcher?.Invoke(new Action(() =>
                {
                    var canvas = HostServices.Overlay?.Canvas;
                    StopSpin();
                    if (canvas == null || !_attached) return;
                    canvas.SizeChanged -= OnCanvasSizeChanged;
                    _arrange.Detach(canvas);
                    canvas.Children.Remove(_host);
                    _attached = false;
                }));
            }
            catch { /* the host may be tearing down */ }
        }

        private void Apply(bool show, bool arranging, bool fight)
        {
            if (!show)
            {
                StopSpin();
                _arrange.Hide(); _arrange.SetArranging(false);
                if (_host != null) _host.Visibility = Visibility.Collapsed;
                _open = false;
                return;
            }
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) return;
            if (!_attached)
            {
                // Only the box and its entry take clicks, never the place around them.
                _full = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, RenderTransform = _grow, RenderTransformOrigin = new Point(0.5, 0) };
                _tab = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand, Opacity = 0, IsHitTestVisible = false };
                _tab.MouseLeftButtonUp += (s, e) => { e.Handled = true; if (_arrange.Arranging) return; _open = true; Expand(true, true); };
                _full.MouseLeftButtonUp += (s, e) => { if (_arrange.Arranging || !_open) return; e.Handled = true; _open = false; Expand(false, true); };
                var layers = new Grid();
                _flag = MakeFlag();
                layers.Children.Add(_full); layers.Children.Add(_tab); layers.Children.Add(_flag);
                _host = new Border { Child = layers, Visibility = Visibility.Collapsed };
                Panel.SetZIndex(_host, -1);     // under every other box: the opponent's last board covers it
                canvas.Children.Add(OnOverlay.Of("odds", _host));
                try { HostServices.Overlay?.SetHitTestVisible(_full); HostServices.Overlay?.SetHitTestVisible(_tab); HostServices.Overlay?.SetHitTestVisible(_flag); } catch { }
                _arrange.Attach(canvas, _host);
                canvas.SizeChanged += OnCanvasSizeChanged;
                _attached = true;
            }
            bool appearing = _host.Visibility != Visibility.Visible;
            _host.Visibility = Visibility.Visible;
            _arrange.SetArranging(arranging);
            if (fight != _fight) _open = false;         // each shop starts with the small entry
            _fight = fight;
            Layout();
            Expand(arranging || (fight && _config.FightOddsAutoOpen) || _open, !appearing);
        }

        private void OnCanvasSizeChanged(object s, SizeChangedEventArgs e) => Layout();

        private void Layout()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || _host == null || _host.Visibility != Visibility.Visible) return;
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw < 200 || ch < 200) return;
            var hud = _config.FightOddsHud;
            double s = ch / 1080 * PillArrange.UserScale(hud);
            var result = _arrange.Arranging ? Sample() : _last;
            int back = _config.FightOddsBackTransparency;
            StopSpin();
            var box = result == null ? BuildWaiting(s, back, out _spin) : Build(result, s, back);
            _spin?.BeginAnimation(RotateTransform.AngleProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
            _full.Child = box;
            _tab.Child = BuildTab(s, back, _fight && !_arrange.Arranging);
            _host.Opacity = (100 - Math.Max(0, Math.Min(80, _config.FightOddsTransparency))) / 100.0;
            box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _tab.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = box.Width, h = box.DesiredSize.Height;
            _host.Width = w; _host.Height = h;
            // Never arranged: attached to the top, in the middle.
            var r = PillArrange.Placed(hud) ? PillArrange.RectAt(hud, cw, ch, w, h) : new Rect(Math.Round((cw - w) / 2), 0, w, h);
            Canvas.SetLeft(_host, r.Left);
            Canvas.SetTop(_host, r.Top);
            _arrange.PlaceHandle(r.Left, r.Top, w);
            // Beside the box, outside it: clicks on the box itself keep what they do. On its right, or its left at the screen's edge.
            double f = FlagSize * s, gap = 4 * s;
            bool left = r.Right + gap + f > cw;
            _flag.Width = _flag.Height = f; _flag.CornerRadius = new CornerRadius(5 * s); _flag.Padding = new Thickness(5 * s);
            _flag.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            _flag.Margin = left ? new Thickness(-f - gap, 3 * s, 0, 0) : new Thickness(0, 3 * s, -f - gap, 0);
            _flag.Background = Shell(back);
            PaintFlag();
            if (!_expanded) Expand(false, false);     // the entry's size may have changed under the folded box
        }

        /// <summary>The whole box, or its small entry: one grows out of / folds into the other.</summary>
        private void Expand(bool on, bool animate)
        {
            if (_full == null) return;
            bool arranging = _arrange.Arranging;
            // Opened by itself in a fight, clicks go through it to the game; opened by a click, a click folds it.
            _full.IsHitTestVisible = arranging || (on && (!_fight || _open));
            _full.Cursor = on && _open && !arranging ? Cursors.Hand : null;
            _tab.IsHitTestVisible = !on;
            double w = _host.Width, h = _host.Height, tw = _tab.DesiredSize.Width, th = _tab.DesiredSize.Height;
            double sx = on || w <= 0 ? 1 : tw / w, sy = on || h <= 0 ? 1 : th / h;
            animate = animate && on != _expanded;
            _expanded = on;
            PaintFlag();
            Move(_grow, ScaleTransform.ScaleXProperty, sx, animate);
            Move(_grow, ScaleTransform.ScaleYProperty, sy, animate);
            Move(_full, UIElement.OpacityProperty, on ? 1 : 0, animate);
            Move(_tab, UIElement.OpacityProperty, on ? 0 : 1, animate);
        }

        // ── The report button ───────────────────────────────────────────────────────────────────

        private static readonly Geometry Warning = Geometry.Parse("F0 M8,1.2 C8.5,1.2 8.9,1.5 9.2,1.9 L15,12.4 C15.5,13.4 14.9,14.6 13.8,14.6 L2.2,14.6 C1.1,14.6 0.5,13.4 1,12.4 L6.8,1.9 C7.1,1.5 7.5,1.2 8,1.2 Z M7.2,5.4 L7.5,10 L8.5,10 L8.8,5.4 Z M8,11 A0.95,0.95 0 1 0 8,12.9 A0.95,0.95 0 1 0 8,11 Z"),
            Check = Geometry.Parse("F1 M6.2,13.2 L1.4,8.4 L3.1,6.7 L6.2,9.8 L12.9,3.1 L14.6,4.8 Z");

        private Border MakeFlag()
        {
            _flagMark = new Path { Stretch = Stretch.Uniform };
            var flag = new Border { Child = _flagMark, VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand, BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed };
            flag.MouseEnter += (s, e) => { _flagLook = null; PaintFlag(); };
            flag.MouseLeave += (s, e) => { _flagLook = null; PaintFlag(); };
            flag.MouseLeftButtonUp += (s, e) => { e.Handled = true; FlagMenu(); };
            return flag;
        }

        private void PaintFlag()
        {
            if (_flag == null) return;
            bool show = _expanded && !_arrange.Arranging && Reports != null && Reports.Offers(_last);
            var state = show ? Reports.Of(_last) : Game.OddsReporter.State.None;
            bool over = _flag.IsMouseOver;
            string look = show + "|" + state + "|" + over + "|" + Strings.Web;
            if (look == _flagLook) return;
            _flagLook = look;
            _flag.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            // Grey until it is wanted; gold once pressed; a green tick when the report has gone.
            _flagMark.Data = state == Game.OddsReporter.State.Sent ? Check : Warning;
            _flagMark.Fill = state == Game.OddsReporter.State.Sent ? GoodBrush : state == Game.OddsReporter.State.Waiting || over ? UiKit.AccentBrush : NoteBrush;
            Tip.Set(_flag, Strings.T(state == Game.OddsReporter.State.Sent ? "odds.report.sent" : state == Game.OddsReporter.State.Waiting ? "odds.report.waiting" : "odds.report.tip"));
        }

        // What looks wrong, as a menu: nothing is sent by the first click alone, and nothing has to be typed over a game.
        private void FlagMenu()
        {
            var of = _last;
            if (Reports == null || !Reports.Offers(of)) return;
            var items = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, Action>>();
            if (Reports.Of(of) == Game.OddsReporter.State.None)
                foreach (string kind in Game.OddsReport.Kinds)
                {
                    string k = kind;
                    items.Add(new System.Collections.Generic.KeyValuePair<string, Action>(Strings.T("odds.report." + (k == "other" ? "else" : k)), () =>
                    {
                        bool ok = Reports.Report(of, k);
                        PaintFlag();
                        Notice.Show(Strings.T(ok ? "odds.report.thanks" : "odds.report.failed"), ok && Reports.CanTakeBack(of) ? Strings.T("odds.report.thanksHint") : null, TimeSpan.FromSeconds(5), null);
                    }));
                }
            else if (Reports.CanTakeBack(of))
                items.Add(new System.Collections.Generic.KeyValuePair<string, Action>(Strings.T("odds.report.takeBack"), () => { Reports.TakeBack(of); PaintFlag(); }));
            if (items.Count > 0) HudContextMenu.ShowMenu(items);
        }

        private static void Move(System.Windows.Media.Animation.IAnimatable target, DependencyProperty property, double to, bool animate)
        {
            if (!animate)
            {
                target.BeginAnimation(property, null);
                ((DependencyObject)target).SetValue(property, to);
                return;
            }
            target.BeginAnimation(property, new System.Windows.Media.Animation.DoubleAnimation(to, TimeSpan.FromMilliseconds(170))
            {
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
            });
        }

        /// <summary>The small entry the box folds into: "View last battle" in the shop, "View this battle" in a
        /// fight the box does not open in by itself, and an arrow.</summary>
        public static FrameworkElement BuildTab(double s, int backTransparency = 5, bool now = false)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new TextBlock { Text = Strings.T(now ? "odds.entryNow" : "odds.entry"), Foreground = UiKit.TextSecondary, FontSize = 11 * s, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8 * s, 0) });
            row.Children.Add(new Path
            {
                Data = Geometry.Parse("M1,1 L5,5 L9,1"), Stroke = UiKit.TextSecondary, StrokeThickness = 1.5 * s, Width = 9 * s, Height = 5 * s,
                Stretch = Stretch.Fill, VerticalAlignment = VerticalAlignment.Center, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            });
            var tab = new Border
            {
                Padding = new Thickness(10 * s, 2 * s, 10 * s, 3 * s), Child = row, Background = Shell(backTransparency), SnapsToDevicePixels = true,
                BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1, 0, 1, 1), CornerRadius = new CornerRadius(0, 0, 6 * s, 6 * s),
            };
            return tab;
        }

        /// <summary>dev (--odds-demo): the Settings picture and a way to hold its loop at a moment.</summary>
        public static FrameworkElement SettingsPicture(out Action<double> seek, string name = "odds", Data.CardStore store = null)
        {
            FrameworkElement view;
            if (name == "timewarp") view = SettingsDemos.TimewarpBox(new PluginConfig(), store);
            else if (name == "timewarpGift") view = SettingsDemos.TimewarpGift(new PluginConfig(), store);
            else { name = "odds"; view = SettingsDemos.FightOdds(null); }
            seek = SettingsDemos.Frames[name].Seek;
            return view;
        }

        // A running animation keeps the overlay redrawing even once its element is gone.
        private void StopSpin() { _spin?.BeginAnimation(RotateTransform.AngleProperty, null); _spin = null; }

        /// <summary>The box while a fight's odds are worked out: its usual size, a spinner in the middle.</summary>
        public static FrameworkElement BuildWaiting(double s, int backTransparency, out RotateTransform spin)
        {
            var box = (Border)Build(Sample(), s, backTransparency);
            var rows = box.Child; box.Child = null; rows.Visibility = Visibility.Hidden;       // keeps the size
            spin = new RotateTransform();
            double d = 26 * s, w = 3 * s;
            var ring = new Grid { Width = d, Height = d, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            ring.Children.Add(new Ellipse { Stroke = TileBrush, StrokeThickness = w });
            double r = (d - w) / 2, c = d / 2;
            var arc = new PathFigure { StartPoint = new Point(c, c - r), IsFilled = false };
            arc.Segments.Add(new ArcSegment(new Point(c + r, c), new Size(r, r), 0, false, SweepDirection.Clockwise, true));
            ring.Children.Add(new Path
            {
                Data = new PathGeometry(new[] { arc }), Stroke = UiKit.TextSecondary, StrokeThickness = w, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                RenderTransform = spin, Width = d, Height = d, RenderTransformOrigin = new Point(0.5, 0.5),
            });
            var both = new Grid();
            both.Children.Add(rows); both.Children.Add(ring);
            box.Child = both;
            return box;
        }

        /// <summary>What the box shows while it is arranged: a fight with every tile filled.</summary>
        internal static Game.FightOdds.Result Sample() => new Game.FightOdds.Result
        {
            Round = 0, Unmodelled = new System.Collections.Generic.List<string>(),
            R = new SimResult { Runs = 10000, Wins = 6250, Ties = 1620, Losses = 2130, DamageDealt = 76250, DamageTaken = 21513, LethalDealt = 800, LethalTaken = 1230 },
        };

        /// <summary>The box for one fight's odds; <paramref name="s"/> = the game's height over 1080.</summary>
        public static FrameworkElement Build(Game.FightOdds.Result r, double s, int backTransparency = 5)
        {
            SimResult o = r.R;
            double kill = o.Runs == 0 ? 0 : (double)o.LethalDealt / o.Runs, die = o.Runs == 0 ? 0 : (double)o.LethalTaken / o.Runs;
            double gap = 3 * s;
            var rows = new StackPanel();

            var top = new Grid();
            for (int i = 0; i < 3; i++) top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Place(top, Big(Strings.T("odds.win"), GoodBrush, Pct(o.Win), s), 0, new Thickness(0, 0, gap / 2, 0));
            Place(top, Big(Strings.T("odds.tie"), UiKit.TextSecondary, Pct(o.Tie), s), 1, new Thickness(gap / 2, 0, gap / 2, 0));
            Place(top, Big(Strings.T("odds.loss"), BadBrush, Pct(o.Loss), s), 2, new Thickness(gap / 2, 0, 0, 0));
            rows.Children.Add(top);

            var shares = new Grid { Height = 3 * s, Margin = new Thickness(0, gap, 0, gap) };
            Share(shares, o.Wins, GoodBrush, s); Share(shares, o.Ties, EvenBrush, s); Share(shares, o.Losses, BadBrush, s);
            rows.Children.Add(shares);

            var bottom = new Grid();
            foreach (double w in new[] { 86.0, 3, 86, -1, 86, 3, 86 })
                bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w * s) });
            Place(bottom, Small(Sword, GoodBrush, Shown(o.Win) ? Num(o.AvgDealt) : null, s), 0, new Thickness());
            Place(bottom, Small(Skull, GoodBrush, Shown(kill) ? Pct(kill) : null, s), 2, new Thickness());
            Place(bottom, Small(Skull, BadBrush, Shown(die) ? Pct(die) : null, s), 4, new Thickness());
            Place(bottom, Small(Sword, BadBrush, Shown(o.Loss) ? Num(o.AvgTaken) : null, s), 6, new Thickness());
            rows.Children.Add(bottom);

            if (r.Approximate && r.Unmodelled != null && r.Unmodelled.Count > 0)
                rows.Children.Add(new TextBlock
                {
                    Text = Strings.F("odds.without", string.Join(", ", r.Unmodelled)), Foreground = NoteBrush, FontSize = 11 * s,
                    TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8 * s, gap + s, 8 * s, 2 * s),
                });

            return new Border
            {
                Width = 366 * s, Padding = new Thickness(3 * s), Child = rows, Background = Shell(backTransparency), SnapsToDevicePixels = true,
                BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1, 0, 1, 1), CornerRadius = new CornerRadius(0, 0, 7 * s, 7 * s),
            };
        }

        /// <summary>A chance that would print as more than nothing.</summary>
        private static bool Shown(double p) => p >= 0.0005;

        private static void Place(Grid g, FrameworkElement el, int column, Thickness margin)
        {
            Grid.SetColumn(el, column);
            el.Margin = margin;
            g.Children.Add(el);
        }

        private static void Share(Grid g, int runs, Brush brush, double s)
        {
            if (runs <= 0) return;
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(runs, GridUnitType.Star), MinWidth = 4 * s });
            var seg = new Border { Background = brush, CornerRadius = new CornerRadius(1.5 * s), Margin = new Thickness(s, 0, s, 0), Opacity = 0.9 };
            Grid.SetColumn(seg, g.ColumnDefinitions.Count - 1);
            g.Children.Add(seg);
        }

        private static Border Big(string label, Brush labelBrush, string value, double s)
        {
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Text = label.ToUpper(CultureInfo.CurrentCulture), Foreground = labelBrush, FontSize = 10 * s, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            stack.Children.Add(new TextBlock
            {
                Text = value, Foreground = UiKit.TextPrimary, FontSize = 19 * s, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -s, 0, 0),
            });
            return new Border { Height = 44 * s, Background = TileBrush, CornerRadius = new CornerRadius(4 * s), Child = stack };
        }

        /// <summary>A symbol and its number; with no number the tile keeps its place, faded.</summary>
        private static Border Small(Geometry icon, Brush brush, string value, double s)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new Path { Data = icon, Fill = brush, Width = 13 * s, Height = 13 * s, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock
            {
                Text = value ?? "–", Foreground = UiKit.TextPrimary, FontSize = 13 * s, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(6 * s, 0, 0, s), VerticalAlignment = VerticalAlignment.Center,
            });
            return new Border { Height = 22 * s, Background = TileBrush, CornerRadius = new CornerRadius(4 * s), Child = row, Opacity = value == null ? 0.4 : 1 };
        }

        private static string Pct(double p)
        {
            p *= 100;
            return ((p > 0 && p < 1) || (p > 99 && p < 100) ? p.ToString("0.0", CultureInfo.InvariantCulture) : Math.Round(p).ToString(CultureInfo.InvariantCulture)) + "%";
        }

        private static string Num(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    }
}
