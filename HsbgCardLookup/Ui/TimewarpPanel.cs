using System;
using System.Collections.Generic;
using System.Linq;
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
    public sealed class TimewarpPanel : IDockPanel, IDockHangs
    {
        /// <summary>Stretched to the quick card bar's edge, the bar is flush under it: its bottom corners are squared.</summary>
        public bool Hangs { get { Rect b; return OnBar(out b); } }
        public bool Carries => false;
        public double Gives => _body.Visibility == Visibility.Visible && !_detached ? Math.Max(0, _body.ActualHeight - 120 * S) : 0;
        public Border Hung => InZone ? _drop : null;
        public void Follow()
        {
            if (!InZone) return;
            Rect? zone = null;
            try { zone = Zone?.Invoke(); } catch { }
            if (zone != null) PlaceInZone(zone.Value);      // gone: the next poll takes the list back under the head
        }
        // A dock box (it can be joined to the turn counter and the others): it neither stretches nor is
        // fitted, since its size changes as it opens.
        public string DockId => "timewarp";
        private static PanelLook Look => PanelInk.For("timewarp");      // its fill, if it wears one, and the text tones on it
        public bool DockStretches(bool stacked) => false;
        public double DockLength(bool stacked) => stacked ? _root.ActualWidth : _root.ActualHeight;
        public Border DockRoot => _root;
        public double DockScaleFloor => Math.Max(MinScale, PanelDock.StandardShare(DefaultScale));
        public double DockScaleCeiling => MaxScale;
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
        private const double MinScale = 0.4, MaxScale = 3, DefaultScale = 0.954;      // the owner's size for it, as high as the turn counter beside it
        internal const double DefaultXF = 1, DefaultYF = 0.0024;      // the top right corner, right above the quick card bar
        private const int ScrollBarRoom = 5;        // what the list's scroll bar takes (it does not follow the box's size)
        private const double ListHeight = 720;      // the most of the list that shows at once, at scale 1; the rest scrolls
        private const double BigWidth = 220;       // the full card beside the box, at scale 1

        private readonly PluginConfig _config;
        private readonly Dispatcher _ui;
        private readonly Border _root;
        private readonly Grid _scaled;              // everything, under one scale
        private readonly Grid _head;
        private readonly TextBlock _when;
        private readonly StackPanel _kinds;         // the head's Minor | Major switch (open only)
        private readonly Image _shield;      // the head's symbol: the Timewarp medallion
        private readonly ScrollViewer _body;
        private StackPanel _list;           // the page on show
        // Pages already built (for a language and a size: _builtFor), by their cards and page: turning to one, a card's own
        // list and the countdown moving on build nothing again, and a page keeps its scroll place.
        private readonly Dictionary<string, StackPanel> _built = new Dictionary<string, StackPanel>();
        private string _builtFor;
        private readonly System.Windows.Controls.Primitives.UniformGrid _tabs;
        private bool _pageMajor;
        private int _page;                          // the page shown; the first again each time the box opens
        private readonly Border _handle;
        private readonly DispatcherTimer _handleHide;
        private readonly CardPreview _big = new CardPreview();                // the full card of what the mouse is on
        // The list's place under the quick card bar, when this box is in the bar's group (<see cref="Zone"/>):
        // the tabs and the list move into _drop there, and the box keeps the size of its marker.
        private readonly StackPanel _stack;
        private readonly Border _drop;
        private readonly StackPanel _dropStack;
        private bool _detached;

        /// <summary>Where the list drops down instead of under the head: the place under the quick card bar
        /// (canvas pixels), or null for under the head.</summary>
        public Func<Rect?> Zone;
        /// <summary>The quick card bar's own scale: the list in the place under it is built at that, not at this box's.</summary>
        public Func<double> ZoneScale;
        // Under the bar the list is the bar's own: its width, its scale, its rows' sizes (owner, 2026-12-16). The width of
        // the place (canvas px; 0 = the list is under the head) and the bar's scale, as the list was last built for them.
        private double _zoneWidth, _zoneScale;
        private bool _listing;              // what is being built now belongs to the list, not to the marker
        private bool Wide => _zoneWidth > 0;
        private double Pick(double underHead, double underBar) => Wide ? underBar : underHead;
        // The list's width at its scale: under the bar the bar's inside less 8 each side, the scroll bar in the right one.
        private double ListWidth => Wide ? Math.Max(120, (_zoneWidth - 2) / ListScale - 16) : Width - 22;
        private double ListScale => Wide && _zoneScale > 0 ? _zoneScale : _scale > 0 ? _scale : 1;
        private void Listing(Action build) { bool was = _listing; _listing = true; try { build(); } finally { _listing = was; } }

        /// <summary>The list is on screen in the place under the bar.</summary>
        public bool InZone => _drop != null && _drop.Visibility == Visibility.Visible;

        private bool _attached, _open;
        private string _shownSig;
        private double _xf = DefaultXF, _yf = DefaultYF, _scale;   // _scale 0 = not settled yet
        private bool _dragging, _resizing, _moved;
        private Point _startCursor;
        private double _startLeft, _startTop, _startScale;

        private static readonly Brush PanelBg = Frozen(Color.FromArgb(0xDC, 0x0A, 0x0D, 0x14));      // the dock boxes' own (owner, 2026-12-14)
        private static readonly Brush DropBg = Frozen(Color.FromArgb(0xF2, 0x10, 0x14, 0x1C));       // the list under the quick card bar, as the bar's own
        private static readonly Brush BoxBg = Frozen(Color.FromRgb(0x1A, 0x21, 0x30));
        private static readonly Brush KindOn = Frozen(Color.FromArgb(0x33, 0xE8, 0xB5, 0x4B));
        private static readonly Brush PillBg = Frozen(Color.FromRgb(0x0B, 0x0F, 0x17));
        private const double PassingOpacity = 0.62;
        private static readonly Brush Blank = Frozen(Color.FromRgb(0x1A, 0x21, 0x30));

        /// <summary>The player opened or closed the box by its head.</summary>
        public event Action<bool> Toggled;

        public TimewarpPanel(PluginConfig config, Dispatcher ui) : this(config, ui, false) { }

        // sample: a box of its own for a settings picture, never on the overlay nor among the dock's boxes.
        private TimewarpPanel(PluginConfig config, Dispatcher ui, bool sample)
        {
            _config = config; _ui = ui;

            var shield = _shield = Icon("medallion", 26);
            shield.Margin = new Thickness(0, 0, 7, 0);
            _kinds = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            _when = new TextBlock { Foreground = UiKit.AccentBrush, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            _head = new Grid { Height = 26, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            _head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(_kinds, 1); Grid.SetColumn(_when, 2);
            _head.Children.Add(shield); _head.Children.Add(_kinds); _head.Children.Add(_when);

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
            var stack = _stack = new StackPanel();
            stack.Children.Add(_head);
            stack.Children.Add(_tabs);
            stack.Children.Add(_body);
            _scaled = new Grid();
            _scaled.Children.Add(stack);
            _dropStack = new StackPanel();
            _drop = new Border
            {
                Background = Look.Background(DropBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed,
                UseLayoutRounding = true, SnapsToDevicePixels = true, Child = _dropStack
            };
            TextOptions.SetTextFormattingMode(_drop, TextFormattingMode.Display);
            RenderOptions.SetBitmapScalingMode(_drop, BitmapScalingMode.HighQuality);
            _scaled.Children.Add(_handle);
            _root = new Border
            {
                Background = Look.Background(PanelBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Visibility = Visibility.Collapsed,
                UseLayoutRounding = true, SnapsToDevicePixels = true,      // and no shadow effect: an effect draws the box through a bitmap and its text goes soft
                Child = _scaled
            };
            TextOptions.SetTextFormattingMode(_root, TextFormattingMode.Display);      // glyphs on whole pixels: sharp at small sizes
            RenderOptions.SetBitmapScalingMode(_root, BitmapScalingMode.HighQuality);
            PanelFrame.Attach(_root);
            PanelFrame.Attach(_drop);       // under the quick card bar, framed with it as one piece
            if (!sample) PanelDock.Register(this);
            try { _root.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = UiKit.ThinScrollBarStyle(ScrollBarRoom, true); } catch { }      // thin: it is there to show where the list is, the wheel scrolls it
            try { _drop.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = UiKit.ThinScrollBarStyle(ScrollBarRoom, true); } catch { }
            // A settings picture places its box itself: on the overlay's coordinates it would leave the picture.
            if (!sample) _root.SizeChanged += (s, e) => { if (!_dragging && !_resizing) Place(); };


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
            _drop.MouseLeave += (s, e) => HideBig();
            if (sample) return;
            try { HostServices.Overlay?.SetHitTestVisible(_root); HostServices.Overlay?.SetHitTestVisible(_drop); } catch { }

            LoadPlacement();
        }

        /// <summary>
        /// The box as a match draws it, for a settings picture: built by the same code at <paramref name="scale"/>,
        /// its list at most <paramref name="listHeight"/> high (at scale 1), not on the overlay and deaf to the mouse.
        /// </summary>
        internal static FrameworkElement SampleBox(PluginConfig config, Dispatcher ui, TimewarpPool minor, TimewarpPool major, int minorLeft, int majorLeft,
            bool open, bool viewMajor, int page, double scale, double listHeight, TimewarpGift gift = null, BgCard giver = null, bool pinned = false)
        {
            var p = new TimewarpPanel(config, ui, true) { _scale = scale, _page = page };
            bool view = gift != null ? gift.Major : viewMajor;
            var pool = (view ? major : minor) ?? major ?? minor;
            bool shows = open || gift != null;
            p.Draw(pool, pool.Major, false, (shows ? pool.Major : false) ? majorLeft : minorLeft, shows, t => { try { return Game.TimewarpWatcher.TribeLabel?.Invoke(t) ?? t; } catch { return t; } }, gift, giver, pinned, true, "sample");
            p._body.MaxHeight = listHeight * scale;
            p._root.Visibility = Visibility.Visible;
            p._root.IsHitTestVisible = false;
            return p._root;
        }

        /// <summary>For a settings picture: the marker as it stands on the quick card bar without its countdown,
        /// <paramref name="width"/> wide, the medallion in its middle (FitToBar).</summary>
        internal static FrameworkElement SampleOnBar(Dispatcher ui, TimewarpPool minor, TimewarpPool major, int minorLeft, double width)
        {
            var p = new TimewarpPanel(new PluginConfig { TimewarpCountdown = false }, ui, true) { _scale = DefaultScale };
            var pool = minor ?? major;
            p.Draw(pool, pool.Major, false, minorLeft, false, t => t, null, null, false, true, "sample");
            p._head.MinWidth = Math.Max(0, width - p._root.Padding.Left - p._root.Padding.Right - 2);
            Grid.SetColumnSpan(p._shield, 3);
            p._shield.HorizontalAlignment = HorizontalAlignment.Center;
            p._root.CornerRadius = new CornerRadius(0, 7, 0, 0);
            p._root.Visibility = Visibility.Visible;
            p._root.IsHitTestVisible = false;
            return p._root;
        }

        /// <summary>For a settings picture: the open list in its place under the quick card bar, as wide as the bar
        /// (at scale 1) and at most <paramref name="height"/> high.</summary>
        internal static FrameworkElement SampleUnderBar(PluginConfig config, Dispatcher ui, TimewarpPool minor, TimewarpPool major, int minorLeft, int majorLeft,
            bool viewMajor, double width, double height)
        {
            var p = new TimewarpPanel(config, ui, true) { _scale = DefaultScale, _zoneWidth = width, _zoneScale = 1 };
            var pool = (viewMajor ? major : minor) ?? major ?? minor;
            p.Draw(pool, pool.Major, false, pool.Major ? majorLeft : minorLeft, true, t => { try { return Game.TimewarpWatcher.TribeLabel?.Invoke(t) ?? t; } catch { return t; } }, null, null, false, true, "sample");
            p.PlaceList(new Rect(0, 0, width, height));
            p._drop.IsHitTestVisible = false;
            return p._drop;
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
            if (_drop.Visibility != Visibility.Collapsed) _drop.Visibility = Visibility.Collapsed;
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
        public void Fade() { ArrangeSession.Fade(_root); ArrangeSession.Fade(_drop); }

        /// <summary>
        /// Draws the box: its head always, the list when <paramref name="open"/>. <paramref name="sig"/>
        /// names everything the list depends on; the rows are rebuilt only when it changes. UI thread.
        /// </summary>
        /// <remarks>
        /// Both Timewarps' pools are given: the list shows the next one (<paramref name="nextMajor"/>) until
        /// the player picks the other in the head, and the one <paramref name="gift"/> picks from while a
        /// card that hands out Timewarped cards is under the game's mouse, or was kept with a right click
        /// (<paramref name="pinned"/>): the list is then only what that card (<paramref name="giver"/>, its
        /// name) can give, and what the player was looking at comes back when it ends.
        /// <paramref name="minorLeft"/> / <paramref name="majorLeft"/>: the turns to that kind's nearest
        /// Timewarp (0 = this turn, below 0 = none ahead); each list shows its own.
        /// </remarks>
        public void Show(TimewarpPool minor, TimewarpPool major, bool nextMajor, int minorLeft, int majorLeft, bool open, string sig, Func<string, string> typeLabel,
            TimewarpGift gift = null, BgCard giver = null, bool pinned = false)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || (minor == null && major == null)) return;
            // The player's pick lasts the turn it was made on: when the countdowns move (a turn passed, a
            // Timewarp came) the list follows the next Timewarp again.
            string when = minorLeft + "/" + majorLeft;
            if (nextMajor != _nextMajor || when != _viewWhen) { _nextMajor = nextMajor; _viewWhen = when; _viewMajor = null; }
            bool view = gift != null ? gift.Major : (_viewMajor ?? nextMajor);
            var pool = (view ? major : minor) ?? major ?? minor;
            view = pool.Major;
            if (!_attached)
            {
                canvas.Children.Add(OnOverlay.Of("timewarp", _root));
                canvas.Children.Add(OnOverlay.Of("timewarp", _drop));
                _big.Attach(canvas, "timewarp");
                Panel.SetZIndex(_drop, 510);        // over the dock's boxes, as the bar's own list
                canvas.SizeChanged += (s, e) => { if (_root.Visibility == Visibility.Visible) Layout(); };
                _attached = true;
            }
            if (_scale <= 0 && PanelDock.CanvasReady && canvas.ActualHeight > 0)         // settled before anything is built at it
            {
                _scale = Clamp(DefaultScale * canvas.ActualHeight / 1080.0, MinScale, MaxScale);
                Save();
            }
            _last = () => { _shownSig = null; Show(minor, major, nextMajor, minorLeft, majorLeft, _open, sig, typeLabel, gift, giver, pinned); };
            // The first page each time it opens, and for the other Timewarp. A card's own list changes neither
            // the page nor the place in it: both are back when that list goes.
            bool toTop = false;
            if (gift == null)
            {
                if ((open && !_open && !_giftShown) || view != _pageMajor) { _page = 0; _keptScroll = 0; toTop = true; }
                _pageMajor = view;
            }
            // The marker counts down to the next Timewarp, an open list to its own.
            int turnsLeft = (open ? view : nextMajor) ? majorLeft : minorLeft;
            Rect? zone = null;
            if (!_dragging && !_resizing)
            {
                if (open || gift != null) { try { zone = Zone?.Invoke(); } catch { } }
                _zoneWidth = zone == null ? 0 : Math.Round(zone.Value.Width);
                try { _zoneScale = zone == null ? 0 : ZoneScale?.Invoke() ?? 0; } catch { _zoneScale = 0; }
            }
            string builtFor = Strings.Web + "|" + TribeIcons.Look + "|" + _scale.ToString("F4") + "|" + _zoneWidth + "|" + _zoneScale.ToString("F4");
            string full = builtFor + "|" + sig + "|" + open + "|" + minorLeft + "/" + majorLeft + "|" + _config.TimewarpCountdown + "|" + Strings.Web + "|" + _scale.ToString("F4") + "|" + _page + "|" + view + nextMajor + "|" + gift?.Key + giver?.Id + pinned + "|" + PanelInk.Version;
            bool changed = full != _shownSig;
            if (changed)
            {
                _shownSig = full;
                _root.BorderBrush = Look.Line; _drop.BorderBrush = Look.Line; _drop.Background = Look.Background(DropBg); PanelFill.Align(_drop);
                _root.Background = Look.Background(PanelBg); PanelFill.Align(_root);
                Draw(pool, view, nextMajor, turnsLeft, open, typeLabel, gift, giver, pinned, toTop, builtFor);
            }
            bool shown = _root.Visibility == Visibility.Visible;
            if (!shown) _root.Visibility = Visibility.Visible;
            // Laid out when something changed, never on every poll: a poll in the middle of a drag would
            // put the box back where it was saved.
            if ((changed || !shown || _scale <= 0) && !_dragging && !_resizing) Layout();
            PlaceList(zone);
            FitToBar();
        }

        /// <summary>The quick card bar on the canvas while this box is in its group (null otherwise).</summary>
        public Func<Rect?> Bar;
        /// <summary>The height the turn counter has by itself while the marker stands beside it on the bar; null otherwise.</summary>
        public Func<double?> RowHeight;
        private DateTime _sizedAt;

        // The marker standing on the bar (beside the turn counter, the bar under both): its head stretches to the
        // bar's right edge, so the boxes make one rectangle: emblem left and countdown right, or the emblem alone in the
        // middle where joined boxes are sized to each other (owner, 2026-12-15; before, alone it kept its own size).
        private void FitToBar()
        {
            if (_dragging || _resizing) return;
            double min = 0;
            Rect b;
            bool onBar = OnBar(out b);
            // On the bar, beside the turn counter, the marker is as high as the turn counter is by itself: joined boxes are
            // sized to each other, but neither of these two stretches, so the dock does not do it for them, and a marker sized
            // on its own and put back made the whole row its height. Measured, not worked out from the scales (the turn
            // counter's height goes with the font). One step at a time: the new size is measured only after a layout.
            if (onBar && _config.AssembleFit == "Scale" && !(_body.Visibility == Visibility.Visible && !_detached) && (DateTime.UtcNow - _sizedAt).TotalMilliseconds > 400)
            {
                double row = 0, mine = PanelDock.OwnHeight(_root);
                try { row = RowHeight?.Invoke() ?? 0; } catch { }
                if (row > 0 && mine > 0 && Math.Abs(mine - row) > row * 0.03)
                {
                    double want = Clamp(_scale * row / mine, MinScale, MaxScale);
                    if (Math.Abs(want - _scale) > _scale * 0.005) { _sizedAt = DateTime.UtcNow; DockScale = want; return; }      // laid out again at that size
                }
            }
            // Merged onto the bar the countdown has the room to be a little larger (owner, 2026-12-14).
            double size = (onBar ? 18 : 15) * S;
            if (Math.Abs(_when.FontSize - size) > 0.01) _when.FontSize = size;
            if (onBar) min = Math.Max(0, b.Right - Canvas.GetLeft(_root) - _root.Padding.Left - _root.Padding.Right - _root.BorderThickness.Left - _root.BorderThickness.Right);
            if (Math.Abs(_head.MinWidth - min) > 0.5) _head.MinWidth = min;
            bool middle = _alone = onBar && _when.Visibility != Visibility.Visible && !(_kinds.Parent == _head && _kinds.Visibility == Visibility.Visible);
            if (Grid.GetColumnSpan(_shield) != (middle ? 3 : 1))
            {
                Grid.SetColumnSpan(_shield, middle ? 3 : 1);
                _shield.HorizontalAlignment = middle ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            }
        }

        /// <summary>The marker stands right above the bar, joined or not: its list then opens in the place under the bar,
        /// for under its own head it would lie over the bar.</summary>
        public bool Above(Rect? bar)
        {
            if (bar == null || _root.Visibility != Visibility.Visible) return false;
            double left = Canvas.GetLeft(_root), gap = bar.Value.Top - Canvas.GetTop(_root) - _root.ActualHeight;
            return gap > -6 && gap < 12 && left >= bar.Value.Left - 6 && left + _root.ActualWidth <= bar.Value.Right + 6;
        }

        private bool _alone;
        /// <summary>Half the bar's width while the medallion stands on the bar without its countdown: the turn counter beside it
        /// takes that much, so the two share the row evenly (owner, 2026-12-15). Null otherwise.</summary>
        public double? HalfRow()
        {
            Rect b;
            return _alone && OnBar(out b) ? b.Width / 2 : (double?)null;
        }

        // On the bar: in its group, the countdown on or joined boxes sized to each other, this box's bottom on the bar's top edge and its left over it.
        private bool OnBar(out Rect b)
        {
            b = Rect.Empty;
            Rect? bar = null;
            try { bar = Bar?.Invoke(); } catch { }
            if (bar == null || _when.Visibility != Visibility.Visible && _config.AssembleFit == "None" || _root.Visibility != Visibility.Visible) return false;
            b = bar.Value;
            double left = Canvas.GetLeft(_root), bottom = Canvas.GetTop(_root) + _root.ActualHeight;
            return !double.IsNaN(left) && !double.IsNaN(bottom) && Math.Abs(bottom - b.Top) <= 4 && left > b.Left + 1 && left < b.Right - 20;
        }

        /// <summary>Where this box's right edge would be at its own width, while it stands on the bar
        /// (null otherwise): the bar is stretched to it when it is further right.</summary>
        public double? NaturalRight()
        {
            Rect b;
            if (!OnBar(out b)) return null;
            double head = _shield.ActualWidth + _shield.Margin.Left + _shield.Margin.Right + _when.ActualWidth + _when.Margin.Left + _when.Margin.Right;
            if (_kinds.Parent == _head && _kinds.Visibility == Visibility.Visible) head += _kinds.ActualWidth + _kinds.Margin.Left + _kinds.Margin.Right;
            return Canvas.GetLeft(_root) + head + _root.Padding.Left + _root.Padding.Right + _root.BorderThickness.Left + _root.BorderThickness.Right;
        }

        // The tabs and the list go under the quick card bar while this box is in its group, else under the head.
        private void PlaceList(Rect? zone)
        {
            if (_dragging || _resizing) return;          // the list stays where it is until the gesture ends
            bool detach = zone != null;
            if (detach != _detached)
            {
                _detached = detach;
                ((Panel)_kinds.Parent)?.Children.Remove(_kinds);
                ((Panel)_tabs.Parent)?.Children.Remove(_tabs);
                ((Panel)_body.Parent)?.Children.Remove(_body);
                // Under the bar the Minor | Major switch goes down with the list (as the owner's mock-up has it): in the
                // head it would widen the marker past the bar each time the list opens.
                if (detach) { _dropStack.Children.Add(_kinds); _dropStack.Children.Add(_tabs); _dropStack.Children.Add(_body); }
                else { _head.Children.Add(_kinds); _stack.Children.Add(_tabs); _stack.Children.Add(_body); }
                HideBig();
                if (!detach) Layout();
            }
            if (!detach) { if (_drop.Visibility != Visibility.Collapsed) _drop.Visibility = Visibility.Collapsed; return; }
            double s = ListScale;
            _kinds.Margin = new Thickness(8 * s, 2 * s, 8 * s, 0);
            _tabs.Margin = new Thickness(8 * s, 8 * s, 8 * s, 0);
            _body.Margin = new Thickness(8 * s, 8 * s, 0, 0);
            _drop.Padding = new Thickness(0, 6 * s, 0, 8 * s);
            _drop.CornerRadius = new CornerRadius(0, 0, 7 * s, 7 * s);       // hung from the bar's bottom edge
            PlaceInZone(zone.Value);
            if (_drop.Visibility != Visibility.Visible) _drop.Visibility = Visibility.Visible;
        }

        private void PlaceInZone(Rect z)
        {
            if (!(Math.Abs(_drop.Width - z.Width) <= 0.4)) _drop.Width = z.Width;        // "not within": it has no width before the first time
            if (!(Math.Abs(Canvas.GetLeft(_drop) - z.X) <= 0.4)) Canvas.SetLeft(_drop, z.X);
            if (!(Math.Abs(Canvas.GetTop(_drop) - z.Y) <= 0.4)) Canvas.SetTop(_drop, z.Y);
            double s = ListScale, max = Math.Max(120 * s, Math.Min(ListHeight * s, z.Height - 2 - (6 + 2 + 26 + 8 + 26 + 8 + 8) * s));
            if (Math.Abs(_body.MaxHeight - max) > 0.4) _body.MaxHeight = max;
        }

        // The head and, when open, the list, as they are to be now.
        private void Draw(TimewarpPool pool, bool view, bool nextMajor, int turnsLeft, bool open, Func<string, string> typeLabel, TimewarpGift gift, BgCard giver, bool pinned, bool toTop, string builtFor)
        {
            {
                _open = open;
                SizeHead();
                _kinds.Children.Clear();
                _kinds.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                if (open) Listing(() => { _kinds.Children.Add(Kind(false, view)); _kinds.Children.Add(Kind(true, view)); });
                bool counting = turnsLeft >= 0;
                _when.Visibility = counting && _config.TimewarpCountdown ? Visibility.Visible : Visibility.Collapsed;
                if (!open && _when.Visibility != Visibility.Visible) _shield.Margin = new Thickness(0);      // the shield alone: no gap after it
                _when.Text = turnsLeft <= 0 ? Strings.T("timewarp.thisTurn") : turnsLeft == 1 ? Strings.T("timewarp.nextTurn") : Strings.F("timewarp.inTurns", turnsLeft);
                Tip.Set(_head, open ? null : turnsLeft < 0 ? Strings.T("timewarp.tipNone") : Strings.F("timewarp.tip", Strings.T(nextMajor ? "timewarp.major" : "timewarp.minor"), _when.Text));
                _body.Visibility = _tabs.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                _tabs.Children.Clear();
                HideBig();
                if (gift != null && !_giftShown) _keptScroll = _body.VerticalOffset;
                if (open) Listing(() => Fill(pool, typeLabel ?? (t => t), gift, giver, pinned, builtFor));
                if (open && toTop) _body.ScrollToTop();
                if (gift == null && _giftShown && open && _keptScroll > 0) { _body.UpdateLayout(); _body.ScrollToVerticalOffset(_keptScroll); }
                _giftShown = gift != null;
            }
        }

        private Action _last;       // draws what is on screen again (after a change of size)
        private bool _giftShown;    // the list is one card's own (hovered or kept)
        private double _keptScroll; // where the full list was scrolled to before that
        /// <summary>The player clicked "Back to all" on a kept list.</summary>
        public event Action BackToAll;
        private bool? _viewMajor;   // the Timewarp the player picked in the head; null = the next one
        private bool _nextMajor;
        private string _viewWhen;   // the countdowns the pick was made under

        // One half of the head's Minor | Major switch.
        private FrameworkElement Kind(bool major, bool view)
        {
            bool on = major == view;
            var text = Caps(Strings.T(major ? "timewarp.kind.major" : "timewarp.kind.minor"), Pick(12.5, 13.5), on ? UiKit.AccentBrush : Look.Secondary);
            var half = new Border
            {
                Child = text, Padding = Th(7, 3, 7, 3), Cursor = Cursors.Hand,
                Background = on ? KindOn : Brushes.Transparent, BorderBrush = on ? UiKit.AccentBrush : Look.Line,
                BorderThickness = new Thickness(1), CornerRadius = major ? new CornerRadius(0, 5 * S, 5 * S, 0) : new CornerRadius(5 * S, 0, 0, 5 * S),
                Margin = major ? new Thickness(-1, 0, 0, 0) : new Thickness(0)
            };
            if (Wide) { text.HorizontalAlignment = HorizontalAlignment.Center; half.Height = 26 * S; double all = Math.Floor(ListWidth * S), first = Math.Floor(all / 2); half.Width = major ? all - first + 1 : first; }
            if (on) Panel.SetZIndex(half, 1);
            half.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;       // not a click on the head: the list stays open
                if (on) return;
                _viewMajor = major;
                _last?.Invoke();
            };
            return half;
        }
        private double _builtScale;

        // The head's pieces at the box's size: the same open and closed, so the marker does not change
        // size as the list opens under it.
        private void SizeHead()
        {
            _builtScale = S;
            _head.Height = 30 * S;
            _shield.Width = _shield.Height = 30 * S;
            _shield.Margin = Th(0, 0, 6, 0);
            _kinds.Margin = Th(0, 0, 6, 0);
            _when.FontSize = 15 * S;
            _when.FontWeight = FontWeights.SemiBold;
            _tabs.Margin = Th(0, 8, 0, 0);
            _body.Margin = Th(0, 8, 0, 0);
            _root.Padding = Th(10);
            _root.CornerRadius = new CornerRadius(8 * S);
        }

        // ── The list ────────────────────────────────────────────────────────────────────────────

        // Every card of a pool, group by group: what its pages are built from. (The board changing under an
        // unchanged pool, a minion bought, builds nothing again.)
        private static string Cards(TimewarpPool pool)
        {
            var sb = new System.Text.StringBuilder(pool.Major ? "M" : "m");
            Action<string, List<TimewarpCard>> add = (label, cards) => { sb.Append('|').Append(label).Append(':'); foreach (var c in cards) sb.Append(c.Card.Id).Append(','); };
            foreach (var g in pool.Main) add("o" + g.Type, g.Cards);
            foreach (var g in pool.Types) add("t" + g.Type, g.Cards);
            add("a", pool.AnyLobby); add("s", pool.Spells); add("h", pool.HeroPowers);
            return sb.ToString();
        }

        // Puts the page of that name in the box: the one built before, or a new, empty one (true: fill it).
        private bool Turn(string builtFor, string page)
        {
            if (builtFor != _builtFor || _built.Count > 16) { _built.Clear(); _builtFor = builtFor; }
            StackPanel have;
            bool fresh = !_built.TryGetValue(page, out have);
            if (fresh) _built[page] = have = new StackPanel { Width = ListWidth * S, HorizontalAlignment = HorizontalAlignment.Left };
            _list = have;
            if (!ReferenceEquals(_body.Content, have)) { _body.Content = have; _body.ScrollToTop(); }
            return fresh;
        }

        private void Fill(TimewarpPool pool, Func<string, string> typeLabel, TimewarpGift gift, BgCard giver, bool pinned, string builtFor)
        {
            _body.MinWidth = ListWidth * S + ScrollBarRoom;      // room for the scroll bar on every page: the box keeps one width
            if (gift != null)
            {
                _tabs.Visibility = Visibility.Collapsed;
                if (Turn(builtFor, Cards(pool) + "|gift|" + gift.Key + "|" + giver?.Id + "|" + pinned)) FillGift(pool, typeLabel, gift, giver, pinned);
                return;
            }
            var pages = new List<KeyValuePair<string, Action>>();
            if (pool.Main.Count > 0 || pool.HeroPowers.Count > 0 || pool.Spells.Count > 0)
                pages.Add(new KeyValuePair<string, Action>("timewarp.tab.offered", () =>
                {
                    // What is sure to be offered: the page says so, nothing on it is coloured apart (owner's call).
                    foreach (var g in pool.Main) _list.Children.Add(Section(typeLabel(g.Type), g.Type, Strings.T("timewarp.atLeastOne"), g.Cards));
                    if (pool.HeroPowers.Count > 0) _list.Children.Add(HeroPowerBox(pool.HeroPowers));
                    // Two of the five offers are not minions: a hero power and a spell, or two spells where no
                    // hero power is offered (every one of the 34 recorded visits; docs/research/timewarp-offers.md).
                    if (pool.Spells.Count > 0)
                        _list.Children.Add(Section(Strings.T("timewarp.spells"), null, Strings.T(pool.HeroPowers.Count > 0 ? "timewarp.alwaysOne" : "timewarp.alwaysTwo"), pool.Spells));
                }));
            if (pool.Types.Count > 0 || pool.AnyLobby.Count > 0)
                pages.Add(new KeyValuePair<string, Action>("timewarp.tab.minions", () =>
                {
                    foreach (var g in pool.Types) _list.Children.Add(Section(typeLabel(g.Type), g.Type, g.Cards.Count.ToString(), g.Cards));
                    if (pool.AnyLobby.Count > 0) _list.Children.Add(Section(Strings.T("timewarp.anyLobby"), null, pool.AnyLobby.Count.ToString(), pool.AnyLobby));
                }));
            if (pages.Count == 0) return;
            if (_page >= pages.Count) _page = pages.Count - 1;
            if (_page < 0) _page = 0;
            for (int i = 0; i < pages.Count; i++) _tabs.Children.Add(Tab(Strings.T(pages[i].Key), i));
            _tabs.Visibility = pages.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (!Turn(builtFor, Cards(pool) + "|" + _page)) return;
            pages[_page].Value();
            if (_list.Children.Count > 0) ((FrameworkElement)_list.Children[_list.Children.Count - 1]).Margin = Th(0);
        }

        // Only what one card can hand out (the card under the game's mouse, or the one the player kept
        // with a right click): no pages, the same groups with nothing else in them.
        private void FillGift(TimewarpPool pool, Func<string, string> typeLabel, TimewarpGift gift, BgCard giver, bool pinned)
        {
            var groups = new List<KeyValuePair<string[], List<TimewarpCard>>>();
            Action<string, string, List<TimewarpCard>> add = (label, type, cards) =>
            {
                var some = cards.Where(gift.Covers).ToList();
                if (some.Count > 0) groups.Add(new KeyValuePair<string[], List<TimewarpCard>>(new[] { label, type }, some));
            };
            foreach (var g in pool.Main) add(typeLabel(g.Type), g.Type, g.Cards);
            foreach (var g in pool.Types) add(typeLabel(g.Type), g.Type, g.Cards);
            add(Strings.T("timewarp.anyLobby"), null, pool.AnyLobby);
            add(Strings.T("timewarp.spells"), null, pool.Spells);

            // Whose list this is: the card's picture and name in a dark pill, gold-edged once it is kept.
            var top = new DockPanel { LastChildFill = true };
            var total = Text(groups.Sum(g => g.Value.Count).ToString(), 13.5, UiKit.AccentBrush);
            total.FontWeight = FontWeights.SemiBold; total.Margin = Th(6, 0, 2, 0);
            DockPanel.SetDock(total, Dock.Right);
            top.Children.Add(total);
            if (giver != null) { var face = Portrait(giver, 28 * S, UiKit.AccentBrush); face.Margin = Th(0, 0, 7, 0); top.Children.Add(face); }
            var name = Caps(Strings.F("timewarp.gives", (giver?.DisplayName ?? "").Replace("Timewarped ", "")), 12.5, UiKit.AccentBrush);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            top.Children.Add(name);
            _list.Children.Add(new Border
            {
                Child = top, Background = PillBg, BorderBrush = pinned ? UiKit.AccentBrush : Look.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(17 * S), Padding = Th(4, 3, 8, 3), Margin = Th(0, 0, 0, 8)
            });
            if (pinned)
            {
                var back = new Border
                {
                    Child = Text(Strings.T("timewarp.back"), 13, Look.Bright), Padding = Th(8, 4, 8, 4), Margin = Th(0, 0, 0, 8), Cursor = Cursors.Hand,
                    Background = Look.Inner(BoxBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5 * S), HorizontalAlignment = HorizontalAlignment.Left
                };
                back.MouseLeftButtonDown += (s, e) => { e.Handled = true; try { BackToAll?.Invoke(); } catch { } };
                _list.Children.Add(back);
            }
            else
            {
                var hint = Text(Strings.T("timewarp.pinHint"), 11.5, Look.Muted);
                hint.Margin = Th(0, 0, 0, 8); hint.TextWrapping = TextWrapping.Wrap;
                _list.Children.Add(hint);
            }
            foreach (var g in groups)
            {
                var box = Section(g.Key[0], g.Key[1], g.Value.Count.ToString(), g.Value);
                if (!pinned) box.Opacity = PassingOpacity;        // a list that goes when the mouse does is drawn dimmed
                _list.Children.Add(box);
            }
            if (_list.Children.Count > 0) ((FrameworkElement)_list.Children[_list.Children.Count - 1]).Margin = Th(0);
        }

        // A page's tab: its name, gold with a gold line under it while its page shows.
        private FrameworkElement Tab(string label, int page)
        {
            bool on = page == _page;
            var text = Caps(label, Pick(11.5, 13), on ? UiKit.AccentBrush : Look.Secondary);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            var tab = new Border
            {
                Height = Pick(24, 26) * S, Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = text,
                BorderBrush = on ? UiKit.AccentBrush : Look.Line, BorderThickness = new Thickness(0, 0, 0, Math.Max(1, Math.Round((on ? 2 : 1) * S)))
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
        // card: portrait, name, price.
        private FrameworkElement Section(string label, string type, string note, List<TimewarpCard> cards)
        {
            Brush ink = Look.Secondary;
            var rows = new StackPanel();
            var head = new DockPanel { Height = Pick(18, 22) * S, Margin = Th(0, 0, 0, 5) };
            var count = Text(note, Pick(12.5, 13.5), Look.Muted);
            DockPanel.SetDock(count, Dock.Right);
            head.Children.Add(count);
            if (type != null) { var icon = TypeIcon(type, Pick(18, 22) * S); icon.Margin = Th(0, 0, 6, 0); head.Children.Add(icon); }
            head.Children.Add(Caps(label, Pick(12.5, 14), ink));
            rows.Children.Add(head);
            foreach (var c in cards)
            {
                var row = new Grid { Height = Pick(33, 40) * S, Margin = Th(0, 0, 0, Pick(1, 2)), Background = Brushes.Transparent };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var art = Portrait(c.Card, Pick(33, 34) * S, Look.Line);
                var name = Text(c.Card.DisplayName.Replace("Timewarped ", ""), 15, Look.Bright);
                name.FontWeight = FontWeights.SemiBold;      // the weight the other panels' rows are set in
                name.Margin = Th(8, 0, 6, 0); name.TextTrimming = TextTrimming.CharacterEllipsis;
                var coin = Coin(c.Cost, Pick(23, 28) * S);
                Grid.SetColumn(name, 1); Grid.SetColumn(coin, 2);
                row.Children.Add(art); row.Children.Add(name); row.Children.Add(coin);
                var card = c.Card;
                row.MouseEnter += (s, e) => ShowBig(card, row);
                rows.Children.Add(row);
            }
            return new Border
            {
                Background = Look.Inner(BoxBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7 * S),
                Padding = Th(7, 7, 7, 6), Margin = Th(0, 0, 0, 10), Child = rows
            };
        }

        // The second hero powers: recognised by their pictures, so those are large.
        private FrameworkElement HeroPowerBox(List<TimewarpCard> cards)
        {
            var stack = new StackPanel();
            var head = new DockPanel { Height = Pick(18, 22) * S, Margin = Th(0, 0, 0, 6) };
            var always = Text(Strings.T("timewarp.alwaysOne"), Pick(12.5, 13.5), Look.Muted);
            DockPanel.SetDock(always, Dock.Right);
            head.Children.Add(always);
            head.Children.Add(Caps(Strings.T("timewarp.heroPower"), Pick(12.5, 14), Look.Secondary));
            stack.Children.Add(head);
            // Five in a row; under the bar spread over the whole of its width.
            double size = Pick(35, 40), gap = Wide ? (ListWidth - 2 / S - 16 - 5 * size) / 4 - 0.3 : 7, down = Pick(7, 8);
            var wrap = new WrapPanel { Margin = Th(0, 0, -gap, -down) };
            foreach (var c in cards)
            {
                var icon = CardIcon(c, size * S, gap * S, Pick(16, 18) * S);
                icon.Margin = Th(0, 0, gap, down);
                wrap.Children.Add(icon);
            }
            stack.Children.Add(wrap);
            return new Border
            {
                Background = Look.Inner(BoxBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7 * S),
                Padding = Th(8), Margin = Th(0, 0, 0, 10), Child = stack
            };
        }

        // A card as a round picture; a 2-Chronum one carries the coin on its corner.
        private FrameworkElement CardIcon(TimewarpCard c, double size, double gap, double coin)
        {
            var cell = new Grid { Width = size, Height = size, Margin = new Thickness(0, 0, gap, gap), Background = Brushes.Transparent };
            var art = Portrait(c.Card, size, Look.Line);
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
            cell.MouseLeave += (s, e) => { art.Stroke = Look.Line; art.StrokeThickness = 1; };
            return cell;
        }

        // ── Pieces ──────────────────────────────────────────────────────────────────────────────

        // Everything is built at the box's real size (S = its scale), not built small and stretched: text
        // laid out at its own size is set on whole pixels and stays sharp.
        private double S => _listing ? ListScale : _scale > 0 ? _scale : 1;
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
        // (these are small).
        private static Ellipse Portrait(BgCard card, double size, Brush ring) => CardPortrait.Make(card, size, ring, 0.8, 0.42);

        // ── The full card beside the box ────────────────────────────────────────────────────────

        private void ShowBig(BgCard card, FrameworkElement over)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || card == null) return;
            try
            {
                double middle = over.TransformToAncestor(canvas).Transform(new Point(0, over.ActualHeight / 2)).Y;
                _big.Show(card, _detached ? _drop : _root, middle, Math.Round(_detached ? 240 * ListScale : BigWidth * _scale), _detached ? 18 * ListScale : 12 * _scale);
            }
            catch { HideBig(); }
        }

        public void OnLanguageChanged() { _big.Forget(); }

        private void HideBig()
        {
            _big.Hide();
        }

        /// <summary>Takes the full card away once the mouse has left the box (a leave event can be lost
        /// when the overlay turns click-through under the cursor). About every 100 ms, UI thread.</summary>
        public void Tick()
        {
            if (!_big.Visible) return;
            try
            {
                GetCursorPos(out POINT p);
                Func<FrameworkElement, bool> over = el =>
                {
                    if (!el.IsVisible) return false;
                    var tl = el.PointToScreen(new Point(0, 0));
                    var br = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight));
                    return p.X >= tl.X && p.X <= br.X && p.Y >= tl.Y && p.Y <= br.Y;
                };
                if (!over(_root) && !over(_drop)) HideBig();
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
            double top = PanelDock.Holds(this) && !double.IsNaN(Canvas.GetTop(_root)) ? Canvas.GetTop(_root) : Clamp(_yf * canvas.ActualHeight, 0, canvas.ActualHeight);
            double rest = (30 + 8 + 24 + 8 + 22) * S, room = PanelDock.ListBottom(_root, top, rest + 160 * S) - top - rest;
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
                _scale = PanelDock.Resize(before, Clamp(_startScale * (1 - (dx + dy) / 240.0), MinScale, MaxScale), DockScaleFloor, PanelDock.BoxOf(this), this);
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
