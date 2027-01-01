using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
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
    /// The quick card bar, top right by default (docs/ideas/quick-card-bar.md): a search field, the seven
    /// tiers and the lobby's types (the five, Neutral/All, Spells) as chips. A click on a chip picks it, a
    /// click again drops it; with a pick, or text typed, the cards (<see cref="CardBarPool"/>) drop down under
    /// the bar, each a row: round picture, name, a spell's cost. The mouse on a row shows its full card
    /// beside the list; a click keeps it there.
    ///
    /// A dock box (id "cards", joined under the turn counter by default). The drop-down is NOT part of the box:
    /// it is its own element on the canvas, under the bar and never wider, so the bar's size never depends on
    /// what it lists and the boxes joined to it stay where they are. The Timewarp box, when it is in the bar's
    /// group, opens its list in the same place (<see cref="Zone"/>); opening one folds the other.
    ///
    /// Moved by dragging the bar's background, scaled by the arrow in its top-left corner (config
    /// <c>CardBarHud</c>: XF = its RIGHT edge). Everything is built at its real size for a 1080-high game.
    /// </summary>
    public sealed class CardBarPanel : IDockPanel, IDockHangs
    {
        /// <summary>A list hangs from the bar's bottom edge: its own, or the Timewarp box's in the same place.</summary>
        public bool Hangs
        {
            get { bool other = false; try { other = Yield?.Invoke() == true; } catch { } return _drop.Visibility == Visibility.Visible || other; }
        }
        /// <summary>A row stands on the bar's whole top edge (the turn counter and the Timewarp marker stretched to it).</summary>
        public bool Carries { get { double? end = null; try { end = RowRight?.Invoke(); } catch { } return end != null; } }
        public double Gives => 0;
        public Border Hung => _drop.Visibility == Visibility.Visible ? _drop : null;
        public void Follow()
        {
            PlaceDrop();
            _big.Follow();
            if (_typing) { try { FieldMoved?.Invoke(); } catch { } }
        }
        public string DockId => "cards";
        private static PanelLook Look => PanelInk.For("cards");      // its fill, if it wears one, and the text tones on it
        public bool DockStretches(bool stacked) => false;
        public double DockLength(bool stacked) => stacked ? _root.ActualWidth : _root.ActualHeight;
        public Border DockRoot => _root;
        public double DockScaleFloor => Math.Max(MinScale, PanelDock.StandardShare(DefaultScale));
        public double DockScaleCeiling => MaxScale;
        public double DockScale
        {
            get { return _scale; }
            set { _scale = Clamp(value, MinScale, MaxScale); if (_root.Visibility != Visibility.Collapsed) Layout(); Save(); }
        }
        public void DockMoveTo(double left, double top, bool save)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0) return;
            Canvas.SetLeft(_root, left); Canvas.SetTop(_root, top);
            _xf = (left + _root.ActualWidth) / canvas.ActualWidth; _yf = top / canvas.ActualHeight;
            PlaceDrop();
            if (save) Save();
        }

        private const double BarWidth = 278;        // the bar at scale 1, its border included; the drop-down is as wide
        private const double MinScale = 0.4, MaxScale = 3, DefaultScale = 1.0;
        private const double DefaultXF = 1, DefaultYF = 0.0454;      // the top right corner, with room above for the turn counter's row (the owner's own place, 2026-12-15)
        private const double BigWidth = 240;        // the full card beside the list, at scale 1
        private const int ScrollBarRoom = 7;

        /// <summary>The card language's word for a type ("Beast" → "Wildtier"); null = the English value.</summary>
        public static Func<string, string> TribeLabel;

        private readonly PluginConfig _config;
        private readonly CardStore _store;
        private readonly Dispatcher _ui;
        private readonly bool _sample;
        private readonly Border _root;
        private readonly Grid _scaled;
        private readonly StackPanel _stack;
        private readonly Border _handle;
        private readonly DispatcherTimer _handleHide;
        private readonly Border _drop;              // the list under the bar
        private readonly ScrollViewer _scroll;
        private readonly StackPanel _list;
        private readonly CardPreview _big = new CardPreview();

        private bool _attached;
        private double _xf = DefaultXF, _yf = DefaultYF, _scale;      // _scale 0 = not settled yet
        private double _builtScale;
        private bool _dragging, _resizing, _moved;
        private Point _startCursor;
        private double _startLeft, _startTop, _startScale;

        // What is picked and typed, and what the list was built for.
        private int _tier;                  // 0 = none
        private string _type;               // a type, Neutral, Spells; null = none
        private string _text = "";          // as typed
        private string Query => CardBarPool.Asks(_text) ? _text : "";        // what of it is searched for
        private bool _typing;               // the typing window is open over the field
        private BgCard _keep;               // the card whose full card stays beside the list
        private List<string> _lobby = new List<string>();
        private bool _duos;
        private DateTime _nextRead = DateTime.MinValue;
        private string _barSig, _listSig;
        private string _asked;              // what _sections answers, and from which pool
        private List<BgCard> _askedOf;
        private List<CardBarSection> _sections;
        private ParsedQuery _parsed;
        private int _keptId;                // the card the rows show as kept, 0 = none
        private List<BgCard> _pool;
        private string _poolSig;
        private List<string> _season;

        private static readonly Brush PanelBg = Frozen(Color.FromArgb(0xDC, 0x0A, 0x0D, 0x14));
        private static readonly Brush DropBg = Frozen(Color.FromArgb(0xF2, 0x10, 0x14, 0x1C));
        private static readonly Brush ChipBg = Frozen(UiKit.RowBg);
        private static readonly Brush ChipHover = Frozen(UiKit.RowBgHover);
        private static readonly Brush ChipOn = Frozen(Color.FromArgb(0x2E, 0xE8, 0xB5, 0x4B));
        private static readonly Brush ChipLit = Frozen(Color.FromArgb(0x1A, 0xE8, 0xB5, 0x4B));
        private static readonly Brush RowFill = Frozen(Color.FromArgb(0x0B, 0xFF, 0xFF, 0xFF));
        private static readonly Brush RowKept = Frozen(Color.FromArgb(0x2E, 0xE8, 0xB5, 0x4B));
        private static readonly Brush FaceRing = Frozen(Color.FromArgb(0x99, 0x00, 0x00, 0x00));

        /// <summary>The list opened by the player's hand (a pick, or text typed): a Timewarp list in the same
        /// place folds.</summary>
        public event Action Opened;
        /// <summary>A click on the field: the typing window opens over it (<see cref="TextRect"/>). The only way in: the
        /// search key stays the full search window's (owner, 2026-12-14: players have it bound and learned).</summary>
        public event Action FieldClicked;
        /// <summary>The bar was laid out while the typing window is open: the window goes where the field is.</summary>
        public event Action FieldMoved;
        /// <summary>A chip was clicked while text was typed: the text is gone (the typing window empties).</summary>
        public event Action TextReset;
        /// <summary>Asked each poll: another list holds the place under the bar now (the Timewarp list of a
        /// card the game's mouse rests on); the bar's list waits, its picks kept.</summary>
        public Func<bool> Yield;

        public CardBarPanel(PluginConfig config, CardStore store, Dispatcher ui) : this(config, store, ui, false) { }

        private CardBarPanel(PluginConfig config, CardStore store, Dispatcher ui, bool sample)
        {
            _config = config; _store = store; _ui = ui; _sample = sample;

            _stack = new StackPanel();
            var arrow = new Path { Data = Geometry.Parse("M9 9 L3 3 M3 3 L3 6 M3 3 L6 3"), Stroke = Brushes.White, StrokeThickness = 1.6, Stretch = Stretch.Uniform, Margin = new Thickness(4) };
            _handle = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x00, 0x00, 0x00)),
                BorderBrush = UiKit.AccentBrush, BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed, Cursor = Cursors.SizeNWSE, Child = arrow
            };
            _scaled = new Grid();
            _scaled.Children.Add(_stack);
            _scaled.Children.Add(_handle);
            _root = new Border
            {
                Background = Look.Background(PanelBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1),
                Visibility = Visibility.Collapsed, UseLayoutRounding = true, SnapsToDevicePixels = true,      // no shadow effect: it draws the box through a bitmap
                Child = _scaled
            };
            TextOptions.SetTextFormattingMode(_root, TextFormattingMode.Display);
            RenderOptions.SetBitmapScalingMode(_root, BitmapScalingMode.HighQuality);

            _list = new StackPanel();
            _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            _drop = new Border
            {
                Background = Look.Background(DropBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1),
                Visibility = Visibility.Collapsed, UseLayoutRounding = true, SnapsToDevicePixels = true, Child = _scroll
            };
            TextOptions.SetTextFormattingMode(_drop, TextFormattingMode.Display);
            RenderOptions.SetBitmapScalingMode(_drop, BitmapScalingMode.HighQuality);
            try { _drop.Resources[typeof(ScrollBar)] = UiKit.ThinScrollBarStyle(ScrollBarRoom, true); } catch { }
            if (sample) return;

            PanelFrame.Attach(_root);
            PanelFrame.Attach(_drop);       // the list is framed with the bar: touching, the two get one outline
            PanelDock.Register(this);       // after the Border exists
            _root.SizeChanged += (s, e) => { if (!_dragging && !_resizing) { Place(); PlaceDrop(); } };
            _handleHide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _handleHide.Tick += (s, e) => { _handleHide.Stop(); if (!_resizing) _handle.Visibility = Visibility.Collapsed; };
            _handle.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginGesture(true, e); };
            _root.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginGesture(false, e); };
            _root.MouseMove += (s, e) =>
            {
                if (PanelDock.Grouped(this)) { _handle.Visibility = Visibility.Collapsed; return; }     // an assembled group has one arrow of its own
                _handle.Visibility = Visibility.Visible; _handleHide.Stop(); _handleHide.Start();
            };
            _drop.MouseLeave += (s, e) => { if (_keep == null) HideBig(); };
            _scroll.ScrollChanged += (s, e) => FillSeen();
            try { HostServices.Overlay?.SetHitTestVisible(_root); HostServices.Overlay?.SetHitTestVisible(_drop); } catch { }
            var game = HostServices.Game;
            if (game != null) game.GameStarted += () => _ui.BeginInvoke(new Action(ResetMatch));
            LoadPlacement();
        }

        /// <summary>
        /// The bar as a match draws it, for a settings picture: built by the same code at <paramref name="scale"/> for that
        /// lobby and pick, its list (if a pick opens one) under it at most <paramref name="listHeight"/> high (at scale 1);
        /// not on the overlay and deaf to the mouse. <paramref name="text"/>: typed into its field (empty = the field just
        /// clicked, null = untouched). <paramref name="under"/>: other boxes stand on it, its top corners are square.
        /// </summary>
        internal static FrameworkElement SampleBox(PluginConfig config, CardStore store, Dispatcher ui, IList<string> lobby, int tier, string type, double scale, double listHeight, string text = null, bool under = false)
        {
            var p = new CardBarPanel(config, store, ui, true) { _scale = scale, _tier = tier, _type = type, _text = text ?? "", _typing = text != null, _lobby = lobby.OrderBy(t => t, StringComparer.Ordinal).ToList() };
            PanelFrame.Attach(p._root);
            PanelFrame.Attach(p._drop);
            p._root.Visibility = Visibility.Visible;
            p.Render(true);
            var stack = new StackPanel { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left };
            stack.Children.Add(p._root);
            if (p._drop.Visibility == Visibility.Visible)
            {
                p._drop.Margin = new Thickness(0, -1, 0, 0);            // flush, on the bar's bottom border line
                p._root.CornerRadius = new CornerRadius(7 * scale, 7 * scale, 0, 0);
                p._drop.MaxHeight = listHeight * scale;
                stack.Children.Add(p._drop);
            }
            if (under) p._root.CornerRadius = new CornerRadius(0, 0, p._root.CornerRadius.BottomRight, p._root.CornerRadius.BottomLeft);
            return stack;
        }

        // ── State the toolkit drives ────────────────────────────────────────────────────────────

        /// <summary>The bar's list is open: something is picked or typed.</summary>
        public bool ListOpen => _tier > 0 || _type != null || Query.Length > 0;
        /// <summary>The bar's list is on screen now (not waiting for another one).</summary>
        public bool ListShown => _drop.Visibility == Visibility.Visible;
        public bool Shown => _root.Visibility == Visibility.Visible;
        public string Text => _text;

        /// <summary>Drops the picks, the text and the kept card (the Timewarp list opened in the same place).</summary>
        public void Clear()
        {
            if (!ListOpen && _keep == null && _text.Length == 0) return;
            bool hadText = _text.Length > 0;
            _tier = 0; _type = null; _text = ""; _keep = null;
            HideBig();
            if (hadText) { try { TextReset?.Invoke(); } catch { } }
            Refresh();
        }

        /// <summary>What the typing window holds; empty closes the list (unless a chip is picked).</summary>
        public void SetText(string text)
        {
            text = text ?? "";
            if (text == _text) return;
            bool was = ListOpen;
            string before = Query;
            _text = text;
            if (Query != before) { _keep = null; HideBig(); }       // a first letter alone changes nothing but the field
            if (!was && ListOpen) { try { Opened?.Invoke(); } catch { } }
            Refresh();
        }

        /// <summary>The typing window opened or closed over the field (the field's edge is gold while it is open).</summary>
        public void SetTyping(bool typing) { if (typing == _typing) return; _typing = typing; Refresh(); }

        /// <summary>Enter in the typing window: the first card listed is kept beside the list.</summary>
        public void KeepFirst()
        {
            if (!ListShown || _shownCards.Count == 0) return;
            var first = _shownCards[0];
            _keep = first.Key;
            Refresh();
            if (_keep != null) { _drop.UpdateLayout(); ShowBig(first.Key, first.Value); }
        }

        /// <summary>The field's text area on the screen, in physical pixels: where the typing window goes. Empty
        /// while the bar is not drawn.</summary>
        public Rect TextRect()
        {
            try
            {
                if (_fieldText == null || !_fieldText.IsVisible) return Rect.Empty;
                var host = (FrameworkElement)_fieldText.Parent;
                var tl = _fieldText.PointToScreen(new Point(0, (_fieldText.ActualHeight - host.ActualHeight) / 2 + 2));
                var br = _fieldText.PointToScreen(new Point(_fieldText.ActualWidth, (_fieldText.ActualHeight + host.ActualHeight) / 2 - 2));
                return new Rect(tl, br);
            }
            catch { return Rect.Empty; }
        }
        /// <summary>The field text's size and face, for the typing window to match.</summary>
        public double TextFontSize => _fieldText?.FontSize ?? 15;
        public FontFamily TextFont => _fieldText?.FontFamily;

        /// <summary>Where the right end of the row standing on the bar would be (the Timewarp marker beside the turn
        /// counter, at its own width), or null: the bar stretches to it when it is further right, so the boxes make
        /// one rectangle.</summary>
        public Func<double?> RowRight;

        /// <summary>The bar on the canvas (canvas pixels); null while it is not drawn.</summary>
        public Rect? BarRect()
        {
            double left = Canvas.GetLeft(_root), top = Canvas.GetTop(_root);
            if (_root.Visibility != Visibility.Visible || double.IsNaN(left) || double.IsNaN(top)) return null;
            return new Rect(left, top, _root.ActualWidth, _root.ActualHeight);
        }

        // The bar as wide as the row on it, when that row is wider than the bar's own width.
        private void FitToRow()
        {
            if (_dragging || _resizing) return;
            double? end = null;
            try { end = RowRight?.Invoke(); } catch { }
            double left = Canvas.GetLeft(_root), min = 0;
            if (end != null && !double.IsNaN(left)) min = Math.Max(0, end.Value - left - _root.Padding.Left - _root.Padding.Right - _root.BorderThickness.Left - _root.BorderThickness.Right);
            if (Math.Abs(_stack.MinWidth - min) > 0.5) _stack.MinWidth = min;
        }

        /// <summary>The place under the bar where a list drops down (canvas pixels): the bar's width, flush under it
        /// (on its bottom border line), ending above the bottom right corner's buttons. Null while the bar is not on screen.</summary>
        public Rect? Zone()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || _root.Visibility != Visibility.Visible || canvas.ActualHeight <= 0) return null;
            double left = Canvas.GetLeft(_root), top = Canvas.GetTop(_root);
            if (double.IsNaN(left) || double.IsNaN(top)) return null;
            double y = top + _root.ActualHeight - 1;
            double h = PanelDock.ListBottom(_root, y, 160 * S) - y;
            if (h < 120 * S) return null;
            return new Rect(left, y, _root.ActualWidth, h);
        }

        /// <summary>Test aid (cardbar.trigger beside the exe, and --card-bar-shot): "lobby Beast,Dragon,…" sets the
        /// lobby's types (and reads no more from the game), "tier 3" / "type Beast" click that chip, "text t3 beast"
        /// types, "keepfirst" is Enter, "typing on|off" the typing window, "clear". Several joined by ';'.</summary>
        public void TestCommand(string commands)
        {
            foreach (string raw in (commands ?? "").Split(';'))
            {
                string c = raw.Trim();
                int sp = c.IndexOf(' ');
                string verb = sp < 0 ? c : c.Substring(0, sp), arg = sp < 0 ? "" : c.Substring(sp + 1).Trim();
                switch (verb)
                {
                    case "lobby": _lobby = arg.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).OrderBy(x => x, StringComparer.Ordinal).ToList(); _testLobby = true; _pool = null; break;
                    case "tier": int t; if (int.TryParse(arg, out t)) Pick(t, _type, true); break;
                    case "type": Pick(_tier, arg, false); break;
                    case "text": SetText(arg); break;
                    case "keepfirst": KeepFirst(); break;
                    case "typing": SetTyping(arg == "on"); break;
                    case "clear": Clear(); break;
                }
            }
        }
        private bool _testLobby;

        public void OnSettingsChanged() { _barSig = _listSig = null; }
        public void OnLanguageChanged() { _big.Forget(); _barSig = _listSig = null; _pool = null; _season = null; }
        /// <summary>The saved place and size were replaced wholesale (a config import, a preset).</summary>
        public void ReloadPlacement() { LoadPlacement(); if (_root.Visibility != Visibility.Collapsed) Layout(); }
        public void CloseAll() { _ui.Invoke(new Action(() => { Hide(); RemoveHook(); })); }

        private void ResetMatch()
        {
            _tier = 0; _type = null; _text = ""; _keep = null; _lobby = new List<string>(); _nextRead = DateTime.MinValue;
            _pool = null; HideBig();
            try { TextReset?.Invoke(); } catch { }
        }

        // ── Poll ────────────────────────────────────────────────────────────────────────────────

        /// <summary>About every 100 ms, UI thread.</summary>
        public void Poll()
        {
            try
            {
                Tick();
                bool ctx = ArrangeSession.Context;
                if (_config.ShowCardBar) ReadAhead();
                if (!_config.ShowCardBar || (ArrangeSession.IsActive && !ctx)) { Hide(); return; }
                var g = HostServices.Game;
                bool match = false;
                try { match = PanelDock.TestInMatch(g != null && g.IsBattlegroundsGame); } catch { }
                if (!PanelDock.CanvasReady) { Hide(); return; }
                if (!match && !ctx)
                {
                    // Out of a match laid out but not drawn, so a box joined to it keeps its place.
                    if (ListOpen || _lobby.Count > 0) { ResetMatch(); _testLobby = false; }
                    Show(false);
                    return;
                }
                if (match && PanelDock.TestScene == null && !_testLobby)
                {
                    if (_lobby.Count < 5 && DateTime.UtcNow >= _nextRead)
                    {
                        _nextRead = DateTime.UtcNow.AddSeconds(1);
                        var read = CardBarPool.LobbyTypes();
                        if (read.Count > _lobby.Count) _lobby = read;
                    }
                    try { _duos = g.IsBattlegroundsDuosMatch; } catch { }
                }
                else if (!match && !_testLobby) { _lobby = new List<string> { "Aberration", "Beast", "Dragon", "Pirate", "Undead" }; _duos = false; }    // a sample for an arrange, as the Timewarp box's
                Show(true);
                FitToRow();
                // Back to its own place when it holds the group: the dock draws a group that reaches past the window for
                // a moment (the row on the bar being shared out anew) further in, and nothing else would bring it back.
                if (!_dragging && !_resizing) Place();
                ArrangeSession.Fade(_root);
                ArrangeSession.Fade(_drop);
            }
            catch { }
        }

        // The portraits of every card the season's lobbies can list, read once as soon as the game's folder is known
        // (in the menu), as the Timewarp list's are: a list opens with its pictures in place.
        private bool _readAhead;
        private DateTime _readAheadTried = DateTime.MinValue;
        private void ReadAhead()
        {
            if (_readAhead || (DateTime.UtcNow - _readAheadTried).TotalSeconds < 2) return;
            _readAheadTried = DateTime.UtcNow;
            if (HostServices.Shell?.HearthstoneDataDirectory() == null) return;
            OpponentBoardPanel.StartArt(_store, _ui, PanelDock.Log);
            if (!Assets.GameArt.Started) return;
            _readAhead = true;
            Assets.GameArt.PreloadSmall(new[] { false, true }.SelectMany(duos => CardBarPool.Pool(_store, null, duos)).Select(c => c.ExternalId)
                .Where(id => !string.IsNullOrEmpty(id)).Distinct().ToList(), "the card bar");
        }

        private void Hide()
        {
            CancelGesture();
            if (_root.Visibility != Visibility.Collapsed) _root.Visibility = Visibility.Collapsed;
            if (_drop.Visibility != Visibility.Collapsed) _drop.Visibility = Visibility.Collapsed;
            HideBig();
        }

        private void Show(bool drawn)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) return;
            if (!_attached)
            {
                canvas.Children.Add(OnOverlay.Of("cards", _root));
                canvas.Children.Add(OnOverlay.Of("cards", _drop));
                _big.Attach(canvas, "cards");
                Panel.SetZIndex(_drop, 510);        // over the dock's boxes (500): it drops down over what is under the bar
                canvas.SizeChanged += (s, e) => { if (_root.Visibility != Visibility.Collapsed) Layout(); };
                _attached = true;
            }
            if (_scale <= 0)
            {
                _scale = Clamp(DefaultScale * canvas.ActualHeight / 1080.0, MinScale, MaxScale);
                Save();
            }
            var want = drawn ? Visibility.Visible : Visibility.Hidden;
            bool first = _root.Visibility == Visibility.Collapsed;
            if (_root.Visibility != want) _root.Visibility = want;
            bool changed = Render(drawn);
            if ((changed || first) && !_dragging && !_resizing) Layout();
            else PlaceDrop();
        }

        private void Refresh() { if (_root.Visibility == Visibility.Visible) { Render(true); PlaceDrop(); } }

        // ── Building ────────────────────────────────────────────────────────────────────────────

        private Border _field;
        private TextBlock _fieldText;
        private readonly List<KeyValuePair<BgCard, FrameworkElement>> _shownCards = new List<KeyValuePair<BgCard, FrameworkElement>>();

        // Builds what changed: the bar (chips, field) and the list. True when the bar was built again.
        private bool Render(bool drawn)
        {
            ParsedQuery parsed = null;
            List<CardBarSection> sections = null;
            bool open = drawn && ListOpen;
            string lobbyKey = string.Join(",", _lobby) + "|" + _duos;
            if (open)
            {
                // Asked ten times a second while the list is open: worked out again only for another pick, text or pool.
                var pool = Pool(lobbyKey);
                string asked = _tier + "|" + _type + "|" + Query;
                if (asked != _asked || !ReferenceEquals(pool, _askedOf))
                {
                    _asked = asked; _askedOf = pool;
                    _sections = CardBarPool.Sections(pool, _lobby, Season(), _tier, _type, Query, out _parsed);
                }
                sections = _sections; parsed = _parsed;
            }
            string lit = parsed == null ? "" : (parsed.Tier?.ToString() ?? "") + "/" + string.Join(",", parsed.Tribes) + "/" + string.Join(",", parsed.CardTypes);
            string barSig = lobbyKey + "|" + _tier + "|" + _type + "|" + (_text.Length > 0) + (Query.Length > 0) + "|" + lit + "|" + _typing + "|" + PanelInk.Version + "|" + Strings.Web + "|" + S.ToString("F4");
            bool built = false;
            if (barSig != _barSig) { _barSig = barSig; BuildBar(parsed); built = true; }
            else if (_text.Length > 0 && _fieldText.Text != _text) _fieldText.Text = _text;        // the next letter: the chips stay

            bool yield = false;
            try { yield = Yield?.Invoke() == true; } catch { }
            bool showList = open && !yield;
            string pickSig = _tier + "|" + _type + "|" + Query + "|" + PanelInk.Version + "|" + lobbyKey + "|" + Strings.Web + "|" + S.ToString("F4");
            if (showList && pickSig != _listSig)
            {
                _listSig = pickSig;
                Fill(sections);
                _scroll.ScrollToTop();
            }
            if (showList && _keptId != (_keep?.Id ?? 0)) { _keptId = _keep?.Id ?? 0; foreach (var kv in _shownCards) Dress(kv.Key, (Border)kv.Value); }
            var dropWant = showList ? Visibility.Visible : Visibility.Collapsed;
            if (_drop.Visibility != dropWant) _drop.Visibility = dropWant;
            if (!showList) { if (!open) { _keep = null; _shownCards.Clear(); _blank.Clear(); _listSig = null; } HideBig(); }
            return built;
        }

        private List<BgCard> Pool(string lobbyKey)
        {
            string sig = lobbyKey + "|" + _store.Current.Count + "|" + Strings.Web + "|" + _store.LocaleWeb;
            if (_pool == null || sig != _poolSig) { _pool = CardBarPool.Pool(_store, _lobby, _duos); _poolSig = sig; }
            return _pool;
        }

        private List<string> Season()
        {
            if (_season == null) { _season = _store.PoolTribes(); _season.Sort(StringComparer.Ordinal); }
            return _season;
        }

        // The bar: the field, the tier chips, the type chips. Everything at its real size (S).
        private void BuildBar(ParsedQuery parsed)
        {
            _builtScale = S;
            _root.BorderBrush = _drop.BorderBrush = Look.Line;
            _root.Background = Look.Background(PanelBg); PanelFill.Align(_root);
            _drop.Background = Look.Background(DropBg); PanelFill.Align(_drop);
            bool typed = Query.Length > 0;
            _stack.Children.Clear();
            _stack.Width = (BarWidth - 12) * S - 2;        // the bar's width less its padding and border
            _root.CornerRadius = new CornerRadius(7 * S);
            _root.Padding = Th(6);
            _handle.Margin = new Thickness(-6 * S - 7, -6 * S - 7, 0, 0);

            _field = Field();
            _stack.Children.Add(_field);

            var tiers = new UniformGrid { Rows = 1, Columns = 7, Margin = Th(-2, 6, -2, 0) };
            for (int n = 1; n <= 7; n++)
            {
                int t = n;
                bool on = !typed && _tier == t, lit = typed && parsed?.Tier == t;
                var img = new Image { Width = 26 * S, Height = 28 * S, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                try { img.Source = ImageCache.Load(CardStore.TierIconPath(t), 64); } catch { }
                tiers.Children.Add(Chip(img, 36, Strings.F("cardBar.tier", t), on, lit, typed && !lit, () => Pick(t, _type, true)));
            }
            _stack.Children.Add(tiers);

            var types = new UniformGrid { Rows = 1, Columns = 7, Margin = Th(-2, 6, -2, 0) };
            var shown = _lobby.Take(5).ToList();
            foreach (string y in shown) types.Children.Add(TypeChip(y, parsed, typed));
            for (int k = shown.Count; k < 5; k++)
                types.Children.Add(new Ellipse { Width = 24 * S, Height = 24 * S, Stroke = Look.Line, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 2 }, Margin = Th(2, 2, 2, 2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            types.Children.Add(TypeChip(CardBarPool.Neutral, parsed, typed));
            types.Children.Add(TypeChip(CardBarPool.Spells, parsed, typed));
            _stack.Children.Add(types);
        }

        private FrameworkElement TypeChip(string type, ParsedQuery parsed, bool typed)
        {
            bool lit = typed && parsed != null && (type == CardBarPool.Spells ? parsed.CardTypes.Contains("spell")
                : type == CardBarPool.Neutral ? parsed.Tribes.Contains("Neutral") || parsed.Tribes.Contains("All") : parsed.Tribes.Contains(type));
            bool on = !typed && _type == type;
            var face = new Ellipse { Width = 26 * S, Height = 26 * S, Fill = TypeBrush(type), Stroke = TribeIcons.Ring, StrokeThickness = 1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            return Chip(face, 31, TypeName(type), on, lit, typed && !lit, () => Pick(_tier, type, false));
        }

        // A click on a chip: the same chip again drops it; any chip drops the typed text (the picks made
        // before it was typed, dimmed meanwhile, are back).
        private void Pick(int tier, string type, bool tierChip)
        {
            bool was = ListOpen;
            bool hadText = _text.Length > 0;
            if (hadText) _text = "";
            if (tierChip) _tier = _tier == tier ? 0 : tier;
            else _type = _type == type ? null : type;
            _keep = null; HideBig();
            if (hadText) { try { TextReset?.Invoke(); } catch { } }
            if (ListOpen && (!was || hadText)) { try { Opened?.Invoke(); } catch { } }
            Refresh();
        }

        // A chip: plain, picked (gold), lit by the typed text (dashed gold) or dimmed while text is typed.
        private FrameworkElement Chip(FrameworkElement face, double height, string tip, bool on, bool lit, bool dim, Action click)
        {
            var grid = new Grid();
            grid.Children.Add(face);
            if (lit) grid.Children.Add(new Rectangle { Stroke = UiKit.AccentBrush, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 2 }, RadiusX = 8 * S, RadiusY = 8 * S, IsHitTestVisible = false });
            var chip = new Border
            {
                Height = height * S, Margin = Th(2, 0, 2, 0), CornerRadius = new CornerRadius(8 * S), Cursor = Cursors.Hand,
                Background = on ? ChipOn : lit ? ChipLit : Look.Inner(ChipBg), BorderBrush = on ? UiKit.AccentBrush : Look.Line,
                BorderThickness = new Thickness(lit ? 0 : Math.Max(1, Math.Round((on ? 1.5 : 1) * S))), Opacity = dim ? 0.4 : 1, Child = grid
            };
            if (!on && !lit)
            {
                chip.MouseEnter += (s, e) => { chip.Background = Look.InnerHover(ChipHover); chip.BorderBrush = Look.Muted; };
                chip.MouseLeave += (s, e) => { chip.Background = Look.Inner(ChipBg); chip.BorderBrush = Look.Line; };
            }
            chip.MouseLeftButtonDown += (s, e) => { e.Handled = true; click(); };
            Tip.Set(chip, tip);
            return chip;
        }

        // The search field: a look-alike (the overlay takes no keys); a click opens the typing window over it.
        private Border Field()
        {
            var dock = new DockPanel { LastChildFill = true };
            var glass = new Path
            {
                Data = Geometry.Parse("M4,10.5 A6.5,6.5 0 1 1 17,10.5 A6.5,6.5 0 1 1 4,10.5 M15.5,15.5 L21,21"), Stroke = Look.Label, StrokeThickness = 2.2 * S,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 16 * S, Height = 16 * S, Stretch = Stretch.Uniform, Margin = Th(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(glass, Dock.Left);
            dock.Children.Add(glass);

            if (_text.Length > 0 || _typing)       // kept while typing, so the text's room does not change under the typing window
            {
                var clear = IconButton("M2,2 L10,10 M10,2 L2,10", 12, () => { SetText(""); try { TextReset?.Invoke(); } catch { } });
                Tip.Set(clear, Strings.T("cardBar.clear"));
                DockPanel.SetDock(clear, Dock.Right);
                dock.Children.Add(clear);
            }
            var text = _fieldText = new TextBlock
            {
                Text = _text.Length > 0 ? _text : Strings.T("cardBar.search"), FontSize = 15 * S,
                Foreground = _text.Length > 0 ? Look.Bright : Look.Label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            };
            dock.Children.Add(text);
            var field = new Border
            {
                Height = 34 * S, Background = Frozen(Look.Field(UiKit.FieldBg)), BorderBrush = _typing ? UiKit.AccentBrush : Look.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8 * S), Padding = Th(9, 0, 5, 0), Cursor = Cursors.IBeam, Child = dock
            };
            field.MouseLeftButtonDown += (s, e) => { e.Handled = true; try { FieldClicked?.Invoke(); } catch { } };
            return field;
        }

        private FrameworkElement IconButton(string path, double size, Action click)
        {
            var icon = new Path
            {
                Data = Geometry.Parse(path), Stroke = Look.Label, StrokeThickness = 2 * S, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round, Width = size * S, Height = size * S, Stretch = Stretch.Uniform
            };
            var b = new Border { Child = icon, Padding = Th(4), CornerRadius = new CornerRadius(6 * S), Background = Brushes.Transparent, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
            b.MouseEnter += (s, e) => { icon.Stroke = UiKit.AccentBrush; b.Background = Look.InnerHover(ChipHover); };
            b.MouseLeave += (s, e) => { icon.Stroke = Look.Label; b.Background = Brushes.Transparent; };
            b.MouseLeftButtonDown += (s, e) => { e.Handled = true; click(); };
            return b;
        }

        // ── The list ────────────────────────────────────────────────────────────────────────────

        private void Fill(List<CardBarSection> sections)
        {
            _list.Children.Clear();
            _shownCards.Clear(); _blank.Clear();
            _drop.Width = Math.Max(0, _root.ActualWidth > 0 ? _root.ActualWidth : BarWidth * S);
            _drop.CornerRadius = new CornerRadius(0, 0, 7 * S, 7 * S);       // its top on the bar's bottom edge
            _list.Margin = Th(8, 2, 6, 8);
            if (sections == null || sections.Count == 0)
            {
                _list.Children.Add(new TextBlock { Text = Strings.T("cardBar.empty"), FontSize = 14 * S, Foreground = Look.Label, Margin = Th(4, 14, 4, 6), TextWrapping = TextWrapping.Wrap });
                return;
            }
            foreach (var s in sections)
            {
                if (s.Head) _list.Children.Add(Head(s));
                else _list.Children.Add(new Border { Height = 6 * S });
                foreach (var c in s.Cards) _list.Children.Add(Row(c, s.RowTiers));
            }
            // What fits under the bar is filled at once, the rest as it is scrolled to (all of it in a settings picture).
            double room = _sample ? double.MaxValue : Zone()?.Height ?? 1080;
            for (int i = 0; i < _blank.Count && i * RowStep < room; i++) FillRow(i);
        }

        // A row is its frame alone until it is near what the list shows: one letter can list two hundred cards.
        private readonly List<Action> _blank = new List<Action>();      // per row of _shownCards what fills it; null = filled
        private double RowStep => 42 * S;
        private void FillRow(int i) { var fill = _blank[i]; if (fill == null) return; _blank[i] = null; fill(); }
        private void FillSeen()
        {
            double top = _scroll.VerticalOffset - _scroll.ViewportHeight / 2, bottom = _scroll.VerticalOffset + _scroll.ViewportHeight * 1.5;
            for (int i = 0; i < _blank.Count; i++)
            {
                if (_blank[i] == null) continue;
                double y = _shownCards[i].Value.TranslatePoint(new Point(), _list).Y;
                if (y > bottom) break;
                if (y + RowStep >= top) FillRow(i);
            }
        }

        // How a row looks at rest: the kept card's gold, the others' plain.
        private void Dress(BgCard c, Border row)
        {
            bool kept = _keep != null && _keep.Id == c.Id;
            row.Background = kept ? RowKept : RowFill;
            row.BorderBrush = kept ? UiKit.AccentBrush : null;
            row.BorderThickness = new Thickness(kept ? 1 : 0);
        }

        // A section's line: the tier's or type's icon, its name in gold capitals, a rule to the right.
        private FrameworkElement Head(CardBarSection s)
        {
            var head = new DockPanel { LastChildFill = true, Margin = Th(2, 12, 2, 6) };
            FrameworkElement icon;
            if (s.Tier > 0)
            {
                var img = new Image { Width = 28 * S, Height = 30 * S, Stretch = Stretch.Uniform };
                try { img.Source = ImageCache.Load(CardStore.TierIconPath(s.Tier), 64); } catch { }
                icon = img;
            }
            else icon = new Ellipse { Width = 30 * S, Height = 30 * S, Fill = TypeBrush(s.Type), Stroke = TribeIcons.Ring, StrokeThickness = 1 };
            icon.Margin = Th(0, 0, 8, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(icon, Dock.Left);
            head.Children.Add(icon);
            string title = s.Tier > 0 ? Strings.F("cardBar.tier", s.Tier) : TypeName(s.Type);
            var text = new TextBlock
            {
                Text = (title ?? "").ToUpper(System.Globalization.CultureInfo.CurrentCulture), FontSize = 16.5 * S, FontWeight = FontWeights.Bold,
                Foreground = UiKit.AccentBrush, VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(text, Dock.Left);
            head.Children.Add(text);
            head.Children.Add(new Border { Height = 1, Background = Look.Line, Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center, Margin = Th(8, 0, 0, 0) });
            return head;
        }

        // A card: its round picture, its name, its tier when the list is not by tier, a spell's cost.
        private FrameworkElement Row(BgCard c, bool tier)
        {
            var row = new Border { Height = 40 * S, Margin = Th(0, 0, 0, 2), Padding = Th(4, 0, 7, 0), CornerRadius = new CornerRadius(7 * S), Cursor = Cursors.Hand };
            Dress(c, row);
            row.MouseEnter += (s, e) => { if (_keep != null && _keep.Id == c.Id) return; row.Background = Look.InnerHover(ChipHover); if (_keep == null) ShowBig(c, row); };
            row.MouseLeave += (s, e) => Dress(c, row);
            row.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                bool release = _keep != null && _keep.Id == c.Id;
                _keep = release ? null : c;
                Refresh();
                if (release) row.Background = Look.InnerHover(ChipHover);        // let go, but the mouse is still on it
                ShowBig(c, row);
            };
            _shownCards.Add(new KeyValuePair<BgCard, FrameworkElement>(c, row));
            _blank.Add(() => row.Child = RowInside(c, tier));
            return row;
        }

        private FrameworkElement RowInside(BgCard c, bool tier)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bool spell = c.CardType == "spell";
            var face = CardPortrait.Make(c, 34 * S, FaceRing, spell ? 1.0 : 0.85, spell ? 0.5 : 0.42);
            grid.Children.Add(face);
            var name = new TextBlock
            {
                Text = c.DisplayName, FontSize = 15 * S, FontWeight = FontWeights.SemiBold, Foreground = Look.Bright,
                Margin = Th(9, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(name, 1);
            grid.Children.Add(name);
            if (tier && c.Tier > 0)
            {
                var img = new Image { Width = 18 * S, Height = 19 * S, Stretch = Stretch.Uniform, Margin = Th(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                try { img.Source = ImageCache.Load(CardStore.TierIconPath(c.Tier.Value), 64); } catch { }
                Grid.SetColumn(img, 2);
                grid.Children.Add(img);
            }
            if (spell && c.ManaCost.HasValue)
            {
                var coin = Coin(c.ManaCost.Value, 22 * S);
                coin.Margin = Th(5, 0, 0, 0);
                Grid.SetColumn(coin, 3);
                grid.Children.Add(coin);
            }
            return grid;
        }

        // The game's gold coin with the cost on it, in the game's own number face.
        private static Grid Coin(int cost, double size)
        {
            var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            var img = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
            try { img.Source = ImageCache.Load(CardStore.CardBarIconPath("coin"), 64); } catch { }
            g.Children.Add(img);
            g.Children.Add(new OpponentBoardPanel.OutlinedText(cost.ToString(), size * 0.6, Brushes.White) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            return g;
        }

        private static ImageBrush _spellsBrush;
        private static bool _spellsTried;
        private static Brush TypeBrush(string type)
        {
            if (type != CardBarPool.Spells) return (Brush)TribeIcons.BrushFor(type) ?? ChipBg;
            if (!_spellsTried)
            {
                _spellsTried = true;
                try
                {
                    var src = ImageCache.Load(CardStore.CardBarIconPath("spells"), 64);
                    if (src != null) { _spellsBrush = new ImageBrush(src) { Stretch = Stretch.UniformToFill }; _spellsBrush.Freeze(); }
                }
                catch { }
            }
            return (Brush)_spellsBrush ?? ChipBg;
        }

        private static string TypeName(string type)
        {
            if (type == CardBarPool.Neutral) return Strings.T("cardBar.neutral");
            if (type == CardBarPool.Spells) return Strings.T("cardBar.spells");
            try { return TribeLabel?.Invoke(type) ?? type; } catch { return type; }
        }

        // ── The full card beside the list ───────────────────────────────────────────────────────

        private void ShowBig(BgCard card, FrameworkElement over)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || card == null || _drop.Visibility != Visibility.Visible) return;
            try
            {
                double middle = over.TransformToAncestor(canvas).Transform(new Point(0, over.ActualHeight / 2)).Y;
                _big.Show(card, _drop, middle, Math.Round(BigWidth * S), 18 * S);
            }
            catch { HideBig(); }
        }

        private void HideBig()
        {
            _big.Hide();
        }

        // A leave event can be lost when the overlay turns click-through under the cursor: the full card of a
        // row the mouse is no longer on goes here.
        private void Tick()
        {
            if (!_big.Visible || _keep != null) return;
            try
            {
                GetCursorPos(out POINT p);
                var tl = _drop.PointToScreen(new Point(0, 0));
                var br = _drop.PointToScreen(new Point(_drop.ActualWidth, _drop.ActualHeight));
                if (p.X < tl.X || p.X > br.X || p.Y < tl.Y || p.Y > br.Y) HideBig();
            }
            catch { HideBig(); }
        }

        // ── Size and place ──────────────────────────────────────────────────────────────────────

        private double S => _scale > 0 ? _scale : 1;
        private Thickness Th(double all) => new Thickness(all * S);
        private Thickness Th(double l, double t, double r, double b) => new Thickness(l * S, t * S, r * S, b * S);

        private void LoadPlacement()
        {
            _xf = DefaultXF; _yf = DefaultYF; _scale = 0;
            var p = _config.CardBarHud;
            if (p != null && p.WF > 0) { _xf = p.XF; _yf = p.YF; _scale = Clamp(p.WF, MinScale, MaxScale); }
            else if (p != null && p.Set && p.XF > 0) { _xf = p.XF; _yf = p.YF; }        // a place given, its size still to be settled
        }

        private void Layout()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || canvas.ActualHeight <= 0) return;
            if (_scale <= 0)
            {
                if (!PanelDock.CanvasReady) return;
                _scale = Clamp(DefaultScale * canvas.ActualHeight / 1080.0, MinScale, MaxScale);
                Save();
            }
            // During a resize drag what is built is stretched, for a smooth drag; at rest it is built again.
            if (_resizing && _builtScale > 0) _scaled.LayoutTransform = new ScaleTransform(_scale / _builtScale, _scale / _builtScale);
            else
            {
                _scaled.LayoutTransform = Transform.Identity;
                if (Math.Abs(_builtScale - S) > 0.0005) { _barSig = _listSig = null; Render(_root.Visibility == Visibility.Visible); }
            }
            Place();
            PlaceDrop();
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

        // The list under the bar, as wide as the bar, down to where Zone ends at most.
        private void PlaceDrop()
        {
            if (_drop.Visibility != Visibility.Visible) return;
            var zone = Zone();
            if (zone == null) { _drop.Visibility = Visibility.Collapsed; HideBig(); return; }
            var z = zone.Value;
            if (!(Math.Abs(Canvas.GetLeft(_drop) - z.X) <= 0.4)) Canvas.SetLeft(_drop, z.X);
            if (!(Math.Abs(Canvas.GetTop(_drop) - z.Y) <= 0.4)) Canvas.SetTop(_drop, z.Y);
            if (Math.Abs(_drop.Width - z.Width) > 0.4) _drop.Width = z.Width;
            if (Math.Abs(_drop.MaxHeight - z.Height) > 0.4) _drop.MaxHeight = z.Height;
        }

        private void Save()
        {
            if (_sample) return;
            try
            {
                var p = _config.CardBarHud ?? (_config.CardBarHud = new HudPlacement());
                p.Set = true; p.XF = _xf; p.YF = _yf; p.WF = _scale;
                _config.Save();
            }
            catch { }
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        // ── Move / resize gestures (LL mouse hook, installed only for the gesture) ───────────────

        private void CancelGesture()
        {
            if (!_dragging && !_resizing) return;
            _dragging = _resizing = false;
            RemoveHook();
            _scale = _startScale;
            LoadPlacement();
            if (_scale <= 0) _scale = _startScale;
        }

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
                Follow();               // on its own too, with the assembling switched off
            }
            else if (_resizing)
            {
                // Drag up or left to scale up; the bar keeps its right edge.
                double before = _scale;
                _scale = PanelDock.Resize(before, Clamp(_startScale * (1 - (dx + dy) / 240.0), MinScale, MaxScale), DockScaleFloor, PanelDock.BoxOf(this), this);
                Layout();
                PanelDock.Scaled(this, _scale / before);
                Follow();
            }
        }

        private void EndGesture()
        {
            if (!_dragging && !_resizing) return;
            bool dragged = _dragging;
            _dragging = _resizing = false;
            RemoveHook();
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0 || !_moved) return;
            if (dragged)
            {
                PanelDock.Dropped(this);
                _xf = (Canvas.GetLeft(_root) + _root.ActualWidth) / canvas.ActualWidth;
                _yf = Canvas.GetTop(_root) / canvas.ActualHeight;
            }
            Save();
            Layout();
            Follow();
        }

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
