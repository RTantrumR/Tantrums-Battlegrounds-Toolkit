using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Game;
using HsbgCardLookup.Host;
using HsbgCardLookup.Localization;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// What the next Timewarped Tavern can offer, in a box on the overlay canvas, right of the board by
    /// default. Closed it is a small marker (the Timewarp tier shield and the turns left); a click on
    /// its head opens the list and closes it again, and <see cref="Game.TimewarpWatcher"/> opens it by
    /// itself on the turn before a Timewarp.
    ///
    /// The list is in pages, picked by the tabs under the head. The first holds what is sure to be
    /// offered: the player's own type in a gold box (the game offers at least one of those) and the
    /// second hero powers (the Minor always offers one). Then a page for the lobby's other types, one
    /// for the minions of any lobby and one for the spells, every card a row (portrait, name, price),
    /// cheapest first. A page longer than the box scrolls. The mouse on a card shows its full card
    /// beside the box.
    ///
    /// Moved by dragging its head, scaled by the arrow in its top-left corner (config
    /// <c>TimewarpHud</c>: XF = its RIGHT edge, so it grows to the left and stays against the screen's
    /// edge). A dock box: it can be joined to the turn counter. Everything inside is laid out for a 1080-high game and scaled as one.
    /// </summary>
    public sealed class TimewarpPanel : IDockPanel
    {
        // A dock box (it can be joined to the turn counter and the others): it neither stretches nor is
        // fitted, since its size changes as it opens.
        public string DockId => "timewarp";
        public bool DockStretches(bool stacked) => false;
        public double DockLength(bool stacked) => stacked ? _root.ActualWidth : _root.ActualHeight;
        public Border DockRoot => _root;
        public double DockScaleFloor => Math.Max(MinScale, PanelDock.StandardShare(DefaultScale));
        public double DockScale
        {
            get { return _scale; }
            set { _scale = Clamp(value, MinScale, MaxScale); if (_root.Visibility == Visibility.Visible) Layout(); Save(); }
        }
        public void DockMoveTo(double left, double top, bool save)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0) return;
            Canvas.SetLeft(_root, left); Canvas.SetTop(_root, top);
            _xf = (left + _root.ActualWidth) / canvas.ActualWidth; _yf = top / canvas.ActualHeight;
            if (save) Save();
        }

        private const double Width = 246;
        private const double MinScale = 0.4, MaxScale = 3, DefaultScale = 1.0;
        private const double DefaultXF = 0.9958, DefaultYF = 0.052;      // the strip right of the board, under the turn counter
        private const int ScrollBarRoom = 5;        // what the list's scroll bar takes (it does not follow the box's size)
        private const double ListHeight = 720;      // the most of the list that shows at once, at scale 1; the rest scrolls
        private const double BigWidth = 220;       // the full card beside the box, at scale 1

        private readonly PluginConfig _config;
        private readonly Dispatcher _ui;
        private readonly Border _root;
        private readonly Grid _scaled;              // everything, under one scale
        private readonly Grid _head;
        private readonly TextBlock _title, _when;
        private readonly Image _shield, _medallion;
        private readonly ScrollViewer _body;
        private readonly StackPanel _list;
        private readonly System.Windows.Controls.Primitives.UniformGrid _tabs;
        private bool _pageMajor;
        private int _page;                          // the page shown; the first again each time the box opens
        private readonly Border _handle;
        private readonly DispatcherTimer _handleHide;
        private readonly Image _big;                // the full card of what the mouse is on

        private bool _attached, _open;
        private string _shownSig;
        private double _xf = DefaultXF, _yf = DefaultYF, _scale;   // _scale 0 = not settled yet
        private bool _dragging, _resizing, _moved;
        private Point _startCursor;
        private double _startLeft, _startTop, _startScale;

        private static readonly Brush PanelBg = Frozen(Color.FromArgb(0xF2, 0x10, 0x14, 0x1C));
        private static readonly Brush BoxBg = Frozen(Color.FromRgb(0x1A, 0x21, 0x30));
        private static readonly Brush GoldBg = Frozen(Color.FromArgb(0x2B, 0xE8, 0xB5, 0x4B));
        private static readonly Brush Blank = Frozen(Color.FromRgb(0x1A, 0x21, 0x30));

        /// <summary>The player opened or closed the box by its head.</summary>
        public event Action<bool> Toggled;

        public TimewarpPanel(PluginConfig config, Dispatcher ui)
        {
            _config = config; _ui = ui;

            var shield = _shield = Icon("tier", 26);
            shield.Margin = new Thickness(0, 0, 7, 0);
            _title = new TextBlock { Foreground = UiKit.TextPrimary, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var medallion = _medallion = Icon("medallion", 16);
            medallion.Margin = new Thickness(0, 0, 4, 0);
            _when = new TextBlock { Foreground = UiKit.AccentBrush, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            _head = new Grid { Height = 26, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            _head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(_title, 1); Grid.SetColumn(medallion, 2); Grid.SetColumn(_when, 3);
            _head.Children.Add(shield); _head.Children.Add(_title); _head.Children.Add(medallion); _head.Children.Add(_when);

            // The list keeps its width; a scroll bar, when one is needed, widens the box instead of squeezing the rows.
            _list = new StackPanel { Width = Width - 22, HorizontalAlignment = HorizontalAlignment.Left };
            _body = new ScrollViewer
            {
                Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed
            };

            var arrow = new Path { Data = Geometry.Parse("M9 9 L3 3 M3 3 L3 6 M3 3 L6 3"), Stroke = Brushes.White, StrokeThickness = 1.6, Stretch = Stretch.Uniform, Margin = new Thickness(4) };
            _handle = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x00, 0x00, 0x00)),
                BorderBrush = UiKit.AccentBrush, BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-13, -13, 0, 0), Visibility = Visibility.Collapsed,
                Cursor = Cursors.SizeNWSE, Child = arrow
            };

            _tabs = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Visibility = Visibility.Collapsed };
            var stack = new StackPanel();
            stack.Children.Add(_head);
            stack.Children.Add(_tabs);
            stack.Children.Add(_body);
            _scaled = new Grid();
            _scaled.Children.Add(stack);
            _scaled.Children.Add(_handle);
            _root = new Border
            {
                Background = PanelBg, BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Visibility = Visibility.Collapsed,
                UseLayoutRounding = true, SnapsToDevicePixels = true,      // and no shadow effect: an effect draws the box through a bitmap and its text goes soft
                Child = _scaled
            };
            TextOptions.SetTextFormattingMode(_root, TextFormattingMode.Display);      // glyphs on whole pixels: sharp at small sizes
            RenderOptions.SetBitmapScalingMode(_root, BitmapScalingMode.HighQuality);
            PanelDock.Register(this);
            try { _root.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = UiKit.ThinScrollBarStyle(ScrollBarRoom, true); } catch { }      // thin: it is there to show where the list is, the wheel scrolls it
            _root.SizeChanged += (s, e) => { if (!_dragging && !_resizing) Place(); };

            _big = new Image { Stretch = Stretch.Uniform, IsHitTestVisible = false, Visibility = Visibility.Collapsed, UseLayoutRounding = true, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(_big, BitmapScalingMode.HighQuality);      // the render is drawn at under half its size: the default resampling leaves its text soft

            _handleHide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _handleHide.Tick += (s, e) => { _handleHide.Stop(); if (!_resizing) _handle.Visibility = Visibility.Collapsed; };
            _handle.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginGesture(true, e); };
            _head.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginGesture(false, e); };
            _root.MouseMove += (s, e) =>
            {
                if (PanelDock.Grouped(this)) { _handle.Visibility = Visibility.Collapsed; return; }     // an assembled group has one arrow of its own
                _handle.Visibility = Visibility.Visible; _handleHide.Stop(); _handleHide.Start();
            };
            _root.MouseLeave += (s, e) => HideBig();
            try { HostServices.Overlay?.SetHitTestVisible(_root); } catch { }

            LoadPlacement();
        }

        private void LoadPlacement()
        {
            _xf = DefaultXF; _yf = DefaultYF; _scale = 0;
            var p = _config.TimewarpHud;
            if (p != null && p.WF > 0) { _xf = p.XF; _yf = p.YF; _scale = Clamp(p.WF, MinScale, MaxScale); }
        }

        /// <summary>The saved place and size were replaced wholesale (a config import, a preset).</summary>
        public void ReloadPlacement() { LoadPlacement(); if (_root.Visibility == Visibility.Visible) Layout(); }

        public bool IsOpen => _open;

        /// <summary>Turns to a page of the open list (0 = the first), as its tab does.</summary>
        public void ShowPage(int page) { if (page == _page) return; _page = page; _last?.Invoke(); }

        /// <summary>Removes the box (the toolkit is closing). Any thread.</summary>
        public void CloseAll() { _ui.Invoke(new Action(() => { Hide(); RemoveHook(); })); }      // Hide drops a drag in progress

        public void Hide()
        {
            CancelGesture();
            if (_root.Visibility != Visibility.Collapsed) _root.Visibility = Visibility.Collapsed;
            HideBig();
        }

        // The box goes away, or the toolkit closes, in the middle of a drag: the drag is dropped and the
        // box is back at the size and place it had, which are the saved ones. Nothing is written.
        private void CancelGesture()
        {
            if (!_dragging && !_resizing) return;
            _dragging = _resizing = false;
            RemoveHook();
            _scale = _startScale;
            LoadPlacement();
            if (_scale <= 0) _scale = _startScale;
        }

        /// <summary>Faded and click-through while something else is arranged.</summary>
        public void Fade() { ArrangeSession.Fade(_root); }

        /// <summary>
        /// Draws the box: its head always, the list when <paramref name="open"/>. <paramref name="sig"/>
        /// names everything the list depends on; the rows are rebuilt only when it changes. UI thread.
        /// </summary>
        public void Show(TimewarpPool pool, int turnsLeft, bool open, string sig, Func<string, string> typeLabel)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || pool == null) return;
            if (!_attached)
            {
                canvas.Children.Add(_root);
                canvas.Children.Add(_big);
                Panel.SetZIndex(_big, 50);
                canvas.SizeChanged += (s, e) => { if (_root.Visibility == Visibility.Visible) Layout(); };
                _attached = true;
            }
            if (_scale <= 0 && PanelDock.CanvasReady && canvas.ActualHeight > 0)         // settled before anything is built at it
            {
                _scale = Clamp(DefaultScale * canvas.ActualHeight / 1080.0, MinScale, MaxScale);
                Save();
            }
            _last = () => { _shownSig = null; Show(pool, turnsLeft, _open, sig, typeLabel); };
            if ((open && !_open) || pool.Major != _pageMajor) _page = 0;      // the first page each time it opens, and for another Timewarp
            _pageMajor = pool.Major;
            string full = sig + "|" + open + "|" + turnsLeft + "|" + Strings.Web + "|" + _scale.ToString("F4") + "|" + _page;
            bool changed = full != _shownSig;
            if (changed)
            {
                _shownSig = full;
                _open = open;
                _title.Text = Strings.T(pool.Major ? "timewarp.major" : "timewarp.minor");
                _title.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                SizeHead();
                _when.Text = turnsLeft <= 0 ? Strings.T("timewarp.thisTurn") : turnsLeft == 1 ? Strings.T("timewarp.nextTurn") : Strings.F("timewarp.inTurns", turnsLeft);
                Tip.Set(_head, open ? null : Strings.F("timewarp.tip", _title.Text, _when.Text));
                _body.Visibility = _tabs.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                _list.Children.Clear();
                _tabs.Children.Clear();
                HideBig();
                if (open) Fill(pool, typeLabel ?? (t => t));
            }
            bool shown = _root.Visibility == Visibility.Visible;
            if (!shown) _root.Visibility = Visibility.Visible;
            // Laid out when something changed, never on every poll: a poll in the middle of a drag would
            // put the box back where it was saved.
            if ((changed || !shown || _scale <= 0) && !_dragging && !_resizing) Layout();
        }

        private Action _last;       // draws what is on screen again (after a change of size)
        private double _builtScale;

        // The head's pieces at the box's size: the same open and closed, so the marker does not change
        // size as the list opens under it.
        private void SizeHead()
        {
            _builtScale = S;
            _head.Height = 30 * S;
            _shield.Width = _shield.Height = 30 * S;
            _shield.Margin = Th(0, 0, 6, 0);
            _medallion.Width = _medallion.Height = 19 * S;
            _medallion.Margin = Th(0, 0, 4, 0);
            _title.FontSize = 14.5 * S; _title.Margin = Th(0, 0, 6, 0);
            _when.FontSize = 14 * S;
            _when.FontWeight = FontWeights.SemiBold;
            _tabs.Margin = Th(0, 8, 0, 0);
            _body.Margin = Th(0, 8, 0, 0);
            _root.Padding = Th(10);
            _root.CornerRadius = new CornerRadius(8 * S);
        }

        // ── The list ────────────────────────────────────────────────────────────────────────────

        private void Fill(TimewarpPool pool, Func<string, string> typeLabel)
        {
            _list.Width = (Width - 22) * S;
            _body.MinWidth = _list.Width + ScrollBarRoom;      // room for the scroll bar on every page: the box keeps one width
            var pages = new List<KeyValuePair<string, Action>>();
            if (pool.Main.Count > 0 || pool.HeroPowers.Count > 0)
                pages.Add(new KeyValuePair<string, Action>("timewarp.tab.offered", () =>
                {
                    // Everything on this page is sure to be offered, the hero powers as much as the own type:
                    // the page is gold as a whole, nothing on it is outlined apart.
                    var all = new StackPanel();
                    foreach (var g in pool.Main) all.Children.Add(Section(typeLabel(g.Type), g.Type, Strings.T("timewarp.atLeastOne"), g.Cards, true));
                    if (pool.HeroPowers.Count > 0) all.Children.Add(HeroPowerBox(pool.HeroPowers));
                    if (all.Children.Count > 0) ((FrameworkElement)all.Children[all.Children.Count - 1]).Margin = Th(0);
                    _list.Children.Add(new Border { Background = GoldBg, CornerRadius = new CornerRadius(7 * S), Padding = Th(8, 8, 8, 8), Child = all });
                }));
            if (pool.Types.Count > 0 || pool.AnyLobby.Count > 0)
                pages.Add(new KeyValuePair<string, Action>("timewarp.tab.minions", () =>
                {
                    foreach (var g in pool.Types) _list.Children.Add(Section(typeLabel(g.Type), g.Type, g.Cards.Count.ToString(), g.Cards, false));
                    if (pool.AnyLobby.Count > 0) _list.Children.Add(Section(Strings.T("timewarp.anyLobby"), null, pool.AnyLobby.Count.ToString(), pool.AnyLobby, false));
                }));
            if (pool.Spells.Count > 0)
                pages.Add(new KeyValuePair<string, Action>("timewarp.tab.spells", () =>
                    _list.Children.Add(Section(Strings.T("timewarp.spells"), null, pool.Spells.Count.ToString(), pool.Spells, false))));
            if (pages.Count == 0) return;
            if (_page >= pages.Count) _page = pages.Count - 1;
            if (_page < 0) _page = 0;
            for (int i = 0; i < pages.Count; i++) _tabs.Children.Add(Tab(Strings.T(pages[i].Key), i));
            _tabs.Visibility = pages.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            pages[_page].Value();
            if (_list.Children.Count > 0) ((FrameworkElement)_list.Children[_list.Children.Count - 1]).Margin = Th(0);
            _body.ScrollToTop();
        }

        // A page's tab: its name, gold with a gold line under it while its page shows.
        private FrameworkElement Tab(string label, int page)
        {
            bool on = page == _page;
            var text = Caps(label, 11.5, on ? UiKit.AccentBrush : UiKit.TextSecondary);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            var tab = new Border
            {
                Height = 24 * S, Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = text,
                BorderBrush = on ? UiKit.AccentBrush : UiKit.StrokeBrush, BorderThickness = new Thickness(0, 0, 0, Math.Max(1, Math.Round((on ? 2 : 1) * S)))
            };
            tab.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                if (_page == page) return;
                _page = page;
                _last?.Invoke();
            };
            return tab;
        }

        // A group of cards under a header (the type's picture and name, a note on the right), a row per
        // card: portrait, name, price. Gold = the player's own type.
        private FrameworkElement Section(string label, string type, string note, List<TimewarpCard> cards, bool gold)
        {
            Brush ink = gold ? UiKit.AccentBrush : UiKit.TextSecondary;
            var rows = new StackPanel();
            var head = new DockPanel { Height = 18 * S, Margin = Th(0, 0, 0, 5) };
            var count = Text(note, 12.5, gold ? UiKit.AccentBrush : UiKit.TextMuted);
            DockPanel.SetDock(count, Dock.Right);
            head.Children.Add(count);
            if (type != null) { var icon = TypeIcon(type, 18 * S); icon.Margin = Th(0, 0, 6, 0); head.Children.Add(icon); }
            head.Children.Add(Caps(label, 12.5, ink));
            rows.Children.Add(head);
            foreach (var c in cards)
            {
                var row = new Grid { Height = 33 * S, Margin = Th(0, 0, 0, 1), Background = Brushes.Transparent };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var art = Portrait(c.Card, 33 * S, UiKit.StrokeBrush);
                var name = Text(c.Card.DisplayName.Replace("Timewarped ", ""), 15, UiKit.TextPrimary);
                name.FontWeight = FontWeights.SemiBold;      // the weight the other panels' rows are set in
                name.Margin = Th(8, 0, 6, 0); name.TextTrimming = TextTrimming.CharacterEllipsis;
                var coin = Coin(c.Cost, 23 * S);
                Grid.SetColumn(name, 1); Grid.SetColumn(coin, 2);
                row.Children.Add(art); row.Children.Add(name); row.Children.Add(coin);
                var card = c.Card;
                row.MouseEnter += (s, e) => ShowBig(card, row);
                rows.Children.Add(row);
            }
            if (gold) { rows.Margin = Th(0, 0, 0, 12); return rows; }       // on the gold page: no box of its own
            return new Border
            {
                Background = BoxBg, BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7 * S),
                Padding = Th(7, 7, 7, 6), Margin = Th(0, 0, 0, 10), Child = rows
            };
        }

        // The second hero powers: recognised by their pictures, so those are large.
        private FrameworkElement HeroPowerBox(List<TimewarpCard> cards)
        {
            var stack = new StackPanel();
            var head = new DockPanel { Height = 18 * S, Margin = Th(0, 0, 0, 6) };
            var always = Text(Strings.T("timewarp.alwaysOne"), 12.5, UiKit.AccentBrush);
            DockPanel.SetDock(always, Dock.Right);
            head.Children.Add(always);
            head.Children.Add(Caps(Strings.T("timewarp.heroPower"), 12.5, UiKit.AccentBrush));
            stack.Children.Add(head);
            var wrap = new WrapPanel { Margin = Th(0, 0, -7, -7) };
            foreach (var c in cards) wrap.Children.Add(CardIcon(c, 35 * S, 7 * S, 16 * S));
            stack.Children.Add(wrap);
            return stack;
        }

        // A card as a round picture; a 2-Chronum one carries the coin on its corner.
        private FrameworkElement CardIcon(TimewarpCard c, double size, double gap, double coin)
        {
            var cell = new Grid { Width = size, Height = size, Margin = new Thickness(0, 0, gap, gap), Background = Brushes.Transparent };
            var art = Portrait(c.Card, size, UiKit.StrokeBrush);
            cell.Children.Add(art);
            if (c.Cost >= 2)
            {
                var mark = Coin(c.Cost, coin);
                mark.HorizontalAlignment = HorizontalAlignment.Right; mark.VerticalAlignment = VerticalAlignment.Bottom;
                mark.Margin = Th(0, 0, -3, -3);
                cell.Children.Add(mark);
            }
            var card = c.Card;
            cell.MouseEnter += (s, e) => { art.Stroke = UiKit.AccentBrush; art.StrokeThickness = 2; ShowBig(card, cell); };
            cell.MouseLeave += (s, e) => { art.Stroke = UiKit.StrokeBrush; art.StrokeThickness = 1; };
            return cell;
        }

        // ── Pieces ──────────────────────────────────────────────────────────────────────────────

        // Everything is built at the box's real size (S = its scale), not built small and stretched: text
        // laid out at its own size is set on whole pixels and stays sharp.
        private double S => _scale > 0 ? _scale : 1;
        private Thickness Th(double all) => new Thickness(all * S);
        private Thickness Th(double l, double t, double r, double b) => new Thickness(l * S, t * S, r * S, b * S);

        private TextBlock Text(string text, double size, Brush brush) =>
            new TextBlock { Text = text, FontSize = size * S, Foreground = brush, VerticalAlignment = VerticalAlignment.Center };

        private TextBlock Caps(string text, double size, Brush brush)
        {
            var t = Text((text ?? "").ToUpper(System.Globalization.CultureInfo.CurrentCulture), size, brush);
            t.FontWeight = FontWeights.SemiBold;
            return t;
        }

        private static Image Icon(string name, double size)
        {
            var img = new Image { Width = size, Height = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
            try { img.Source = ImageCache.Load(CardStore.TimewarpIconPath(name), 128); } catch { }
            return img;
        }

        private static Ellipse TypeIcon(string type, double size) =>
            new Ellipse { Width = size, Height = size, Fill = TribeIcons.BrushFor(type) ?? Blank, Stroke = TribeIcons.Ring, StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center };

        // The game's Chronum coin with the price on it, in the game's own number face.
        private static Grid Coin(int cost, double size)
        {
            var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            g.Children.Add(Icon("chronum", size));
            var digits = new OpponentBoardPanel.OutlinedText(cost.ToString(), size * 0.6, Brushes.White) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            g.Children.Add(digits);
            return g;
        }

        // A card's portrait as a circle: the game's own art, a little closer in than the whole painting
        // (these are small), and until that answers, or when the game has none, the portrait cut out of
        // our card render.
        private static readonly Rect MinionCrop = new Rect(0.379, 0.143, 0.391, 0.298), SpellCrop = new Rect(0.359, 0.137, 0.422, 0.321);

        private static Ellipse Portrait(BgCard card, double size, Brush ring)
        {
            var art = new Ellipse { Width = size, Height = size, Fill = Blank, Stroke = ring, StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center };
            Assets.GameArt.RequestSmall(card.ExternalId, pic =>
            {
                if (pic != null)
                {
                    double side = Math.Min(pic.Painted.Width, pic.Painted.Height) * 0.8;
                    var view = new Rect(pic.Painted.X + (pic.Painted.Width - side) / 2, pic.Painted.Y + (pic.Painted.Height - side) * 0.42, side, side);
                    art.Fill = new ImageBrush(pic.Image) { Viewbox = view, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill };
                    return;
                }
                Rect crop = card.CardType == "minion" ? MinionCrop : SpellCrop;
                Action<BitmapSource> set = bmp =>
                {
                    if (bmp != null) art.Fill = new ImageBrush(bmp) { Viewbox = crop, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill };
                };
                var hit = CardArt.GetSync(card, false, 256);
                if (hit != null) { set(hit); return; }
                var ui = art.Dispatcher;
                CardArt.LoadAsync(card, false, 256).ContinueWith(t =>
                {
                    if (t.Status != System.Threading.Tasks.TaskStatus.RanToCompletion || t.Result == null) return;
                    ui.BeginInvoke(new Action(() => set(t.Result)));
                });
            });
            return art;
        }

        // ── The full card beside the box ────────────────────────────────────────────────────────

        private void ShowBig(BgCard card, FrameworkElement over)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || card == null) return;
            try
            {
                double w = Math.Round(BigWidth * _scale), h = w * 663.0 / 512.0;
                _big.Width = w;
                ArtImage.SetDecode(_big, 512);
                ArtImage.SetCard(_big, card);
                double left = Canvas.GetLeft(_root), top = over.TransformToAncestor(canvas).Transform(new Point(0, over.ActualHeight / 2)).Y - h / 2;
                double x = left - 12 * _scale - w;
                if (x < 0) x = left + _root.ActualWidth + 12 * _scale;         // no room on the left: the other side
                Canvas.SetLeft(_big, x);
                Canvas.SetTop(_big, Clamp(top, 0, Math.Max(0, canvas.ActualHeight - h)));
                _big.Visibility = Visibility.Visible;
            }
            catch { HideBig(); }
        }

        private void HideBig()
        {
            if (_big.Visibility != Visibility.Collapsed) _big.Visibility = Visibility.Collapsed;
        }

        /// <summary>Takes the full card away once the mouse has left the box (a leave event can be lost
        /// when the overlay turns click-through under the cursor). About every 100 ms, UI thread.</summary>
        public void Tick()
        {
            if (_big.Visibility != Visibility.Visible) return;
            try
            {
                GetCursorPos(out POINT p);
                var tl = _root.PointToScreen(new Point(0, 0));
                var br = _root.PointToScreen(new Point(_root.ActualWidth, _root.ActualHeight));
                if (p.X < tl.X || p.X > br.X || p.Y < tl.Y || p.Y > br.Y) HideBig();
            }
            catch { HideBig(); }
        }

        // ── Size and place ──────────────────────────────────────────────────────────────────────

        private void Layout()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || canvas.ActualHeight <= 0) return;
            if (_scale <= 0)
            {
                if (!PanelDock.CanvasReady) return;                  // never settle a size against the parking window
                _scale = Clamp(DefaultScale * canvas.ActualHeight / 1080.0, MinScale, MaxScale);
                Save();
            }
            // During a resize drag what is built is stretched, for a smooth drag; at rest it is built again at
            // the new size.
            if (_resizing && _builtScale > 0) _scaled.LayoutTransform = new ScaleTransform(_scale / _builtScale, _scale / _builtScale);
            else
            {
                _scaled.LayoutTransform = Transform.Identity;
                if (Math.Abs(_builtScale - S) > 0.0005 && _last != null) { var again = _last; again(); return; }
            }
            // The list has a height of its own that follows the box's size, and scrolls past it: a long list
            // never grows the box over what is under it, and a smaller box is smaller both ways. It also
            // never runs off the bottom of the game.
            double top = Clamp(_yf * canvas.ActualHeight, 0, canvas.ActualHeight);
            double room = canvas.ActualHeight * 0.97 - top - (30 + 8 + 24 + 8 + 22) * S;
            _body.MaxHeight = Math.Max(120 * S, Math.Min(ListHeight * S, room));
            Place();
        }

        private void Place()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) return;
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw <= 0 || ch <= 0 || PanelDock.Holds(this)) return;
            Canvas.SetLeft(_root, Clamp(_xf * cw - _root.ActualWidth, 0, Math.Max(0, cw - _root.ActualWidth)));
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
            HideBig();
            InstallHook();
        }

        private void OnGestureMove()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || _root.Visibility != Visibility.Visible) { CancelGesture(); return; }
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw <= 0 || ch <= 0) return;
            Point cur;
            try { GetCursorPos(out POINT p); cur = canvas.PointFromScreen(new Point(p.X, p.Y)); }
            catch { return; }
            double dx = cur.X - _startCursor.X, dy = cur.Y - _startCursor.Y;
            if (Math.Abs(dx) + Math.Abs(dy) > 3) _moved = true;
            if (!_moved) return;
            if (_dragging)
            {
                Canvas.SetLeft(_root, Clamp(_startLeft + dx, 0, Math.Max(0, cw - _root.ActualWidth)));
                Canvas.SetTop(_root, Clamp(_startTop + dy, 0, Math.Max(0, ch - _root.ActualHeight)));
                PanelDock.Dragging(this);
            }
            else if (_resizing)
            {
                // Drag up or left to scale up; the box keeps its right edge.
                double before = _scale;
                _scale = PanelDock.Resize(before, Clamp(_startScale * (1 - (dx + dy) / 240.0), MinScale, MaxScale), DockScaleFloor, PanelDock.BoxOf(this));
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
            var canvas = HostServices.Overlay?.Canvas;
            if (!persist || canvas == null || canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0) return;
            if (!_moved)
            {
                if (dragged) { try { Toggled?.Invoke(!_open); } catch { } }      // a click on the head, not a drag
                return;
            }
            if (dragged)
            {
                PanelDock.Dropped(this);
                _xf = (Canvas.GetLeft(_root) + _root.ActualWidth) / canvas.ActualWidth;
                _yf = Canvas.GetTop(_root) / canvas.ActualHeight;
            }
            Save();
            Layout();       // built again at the size it was dragged to (its place is left alone while a group holds it)
        }

        private void Save()
        {
            try
            {
                var p = _config.TimewarpHud ?? (_config.TimewarpHud = new HudPlacement());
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
                if (wParam == (IntPtr)WM_MOUSEMOVE) { try { OnGestureMove(); } catch { } }
                else if (wParam == (IntPtr)WM_LBUTTONUP) { try { EndGesture(); } catch { } }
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
