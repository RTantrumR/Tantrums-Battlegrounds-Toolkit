using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Game;
using HsbgCardLookup.Host;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The player's match-long effects (<see cref="MatchEffects"/>), each in a small box of its own:
    /// a card's art and the number. There are six places on the canvas; an effect takes the first
    /// free one when it appears and keeps it while it shows. Dragging a box moves its PLACE (config
    /// <c>EffectHud1</c>..<c>6</c>), so whatever lands there next shows where the player put it; the
    /// corner arrow of any box sizes them all (the scale is kept in <c>EffectHud1.WF</c>); Settings →
    /// Panels' Arrange shows all six with examples and their numbers. Same LL-hook
    /// gesture as <see cref="TurnCounterPanel"/>.
    /// </summary>
    public sealed class EffectsPanel
    {
        public const int Places = 6;
        private const string ReserveText = "+8/+8";
        public static Action<string> Log;

        private const double MinScale = 0.5, MaxScale = 3;
        // Where the places start, on a 1920x1080 client: two columns in the board's corner right of the
        // player's hero. x is kept from the centre line and y from the top, in 1080ths of the height.
        private static readonly double[][] DefaultAt =
        {
            new[] { 1250.0, 836 }, new[] { 1410.0, 836 }, new[] { 1250.0, 880 }, new[] { 1410.0, 880 }, new[] { 1250.0, 924 }, new[] { 1410.0, 924 },
        };

        // A spell's whole picture out of our 512x672 card render: the largest square its art window holds
        // (the board's own crop for a gift is the tight middle of it, which cut Shiny Ring down to its gem).
        private static readonly Rect SpellIcon = new Rect(155 / 512.0, 100 / 672.0, 220 / 512.0, 220 / 672.0);
        private static readonly Brush BoxFill = Frozen(Color.FromArgb(0x99, 0x0A, 0x0D, 0x14));    // see-through (owner, 2026-11-29)
        private static readonly Brush IconRim = Frozen(Color.FromArgb(0x70, 0x00, 0x00, 0x00));
        private static readonly Brush IconFill = Frozen(Color.FromRgb(0x23, 0x2B, 0x3B));

        private sealed class Place
        {
            public int Index;
            public Border Root, Handle;
            public Ellipse Icon;
            public TextBlock Text, Reserve, Number;
            public Border Badge;
            public double XF = -1, YF;      // XF < 0 = never placed: the default
            public string Owner;            // the effect that holds this place for the rest of the match
            public long LastSeen;           // the read in which that effect last showed
            public string Shown, ShownIcon; // what it was last drawn with
        }

        private readonly PluginConfig _config;
        private readonly CardStore _store;
        private readonly Place[] _places = new Place[Places];
        private readonly DispatcherTimer _handleHide;
        private readonly HashSet<string> _held = new HashSet<string>();      // shown since the last shop phase began
        private readonly HashSet<string> _noIcon = new HashSet<string>();    // said once each
        private bool _attached, _arranged;
        private int _tick;
        private long _read;          // counts the reads that drew effects
        private double _scale;       // 0 = not settled yet
        private Place _gesture, _hover;
        private bool _resizing, _moved;
        private Point _startCursor;
        private double _startLeft, _startTop, _startScale;

        public EffectsPanel(PluginConfig config, CardStore store)
        {
            _config = config; _store = store;
            for (int i = 0; i < Places; i++) _places[i] = Build(i);
            _handleHide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _handleHide.Tick += (s, e) => { _handleHide.Stop(); if (!_resizing && _hover != null) _hover.Handle.Visibility = Visibility.Collapsed; };
            LoadPlacement();
        }

        private Place Build(int index)
        {
            var p = new Place { Index = index };
            // A soft dark rim instead of a hard line, and the art scaled down with the smooth filter: the
            // icon's edge read jagged (owner, 2026-11-29).
            p.Icon = new Ellipse { Fill = IconFill, Stroke = IconRim, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(p.Icon, BitmapScalingMode.HighQuality);
            p.Text = new TextBlock { Foreground = UiKit.TextPrimary, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            // While arranging, every box keeps room for a number a little longer than its example, so the
            // places are laid out for the size they grow to (and a lone "4" no longer drew a narrower box).
            // In a match a box hugs its number (owner, 2026-11-29).
            p.Reserve = new TextBlock { Text = ReserveText, FontWeight = FontWeights.SemiBold, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
            var cell = new Grid();
            cell.Children.Add(p.Reserve);
            cell.Children.Add(p.Text);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(p.Icon);
            row.Children.Add(cell);
            // The place's number on its corner while the places are arranged: an effect takes the first free one.
            p.Number = new TextBlock { Text = (index + 1).ToString(), Foreground = Brushes.Black, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            p.Badge = new Border
            {
                Background = UiKit.AccentBrush, Child = p.Number, Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
            };
            var arrow = new Path
            {
                Data = Geometry.Parse("M3 9 L9 3 M9 3 L9 6 M9 3 L6 3"),
                Stroke = Brushes.White, StrokeThickness = 1.6, Stretch = Stretch.Uniform, Margin = new Thickness(3)
            };
            p.Handle = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x00, 0x00, 0x00)),
                BorderBrush = UiKit.AccentBrush, BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed, Cursor = Cursors.SizeNESW, Child = arrow
            };
            var grid = new Grid();
            grid.Children.Add(row);
            grid.Children.Add(p.Badge);
            grid.Children.Add(p.Handle);
            p.Root = new Border
            {
                Background = BoxFill, BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                Visibility = Visibility.Collapsed, Child = grid,
                Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.75 }
            };
            p.Handle.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginGesture(p, true, e); };
            p.Root.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginGesture(p, false, e); };
            p.Root.MouseMove += (s, e) =>
            {
                if (_hover != null && _hover != p) _hover.Handle.Visibility = Visibility.Collapsed;
                _hover = p; p.Handle.Visibility = Visibility.Visible; _handleHide.Stop(); _handleHide.Start();
            };
            try { HostServices.Overlay?.SetHitTestVisible(p.Root); } catch { }
            return p;
        }

        private HudPlacement Saved(int i, bool create)
        {
            switch (i)
            {
                case 0: return _config.EffectHud1 ?? (create ? _config.EffectHud1 = new HudPlacement() : null);
                case 1: return _config.EffectHud2 ?? (create ? _config.EffectHud2 = new HudPlacement() : null);
                case 2: return _config.EffectHud3 ?? (create ? _config.EffectHud3 = new HudPlacement() : null);
                case 3: return _config.EffectHud4 ?? (create ? _config.EffectHud4 = new HudPlacement() : null);
                case 4: return _config.EffectHud5 ?? (create ? _config.EffectHud5 = new HudPlacement() : null);
                default: return _config.EffectHud6 ?? (create ? _config.EffectHud6 = new HudPlacement() : null);
            }
        }

        private void LoadPlacement()
        {
            _scale = 0;
            for (int i = 0; i < Places; i++)
            {
                var h = Saved(i, false);
                _places[i].XF = h != null && h.Set ? h.XF : -1;
                _places[i].YF = h != null && h.Set ? h.YF : 0;
                if (i == 0 && h != null && h.WF > 0) _scale = Clamp(h.WF, MinScale, MaxScale);
            }
        }

        /// <summary>The saved places and size were replaced wholesale (a config import, a preset).</summary>
        public void ReloadPlacement() { LoadPlacement(); foreach (var p in _places) p.Shown = null; }

        public void OnSettingsChanged() { foreach (var p in _places) p.Shown = null; }
        public void CloseAll() { foreach (var p in _places) Hide(p); RemoveHook(); }

        /// <summary>About every 100 ms, on the UI thread; the effects are read every third time.</summary>
        public void Poll()
        {
            try
            {
                if (_tick++ % 3 != 0 || _gesture != null) return;
                var canvas = HostServices.Overlay?.Canvas;
                List<MatchEffect> effects = null;
                // Arranging (Settings, Panels): all six places, each with an example effect and its number.
                bool arranging = ArrangeSession.Active == ArrangeTarget.Effects;
                if (arranging != _arranged) { _arranged = arranging; foreach (var p in _places) p.Shown = null; }
                if (canvas != null && PanelDock.CanvasReady && arranging) effects = Sample();
                else if (canvas != null && PanelDock.CanvasReady && _config.ShowEffectsPanel && !ArrangeSession.IsActive)
                {
                    var g = HostServices.Game;
                    if (g != null && g.IsBattlegroundsMatch)
                    {
                        // An effect that showed in the shop, or at any moment of the fight, stays until the
                        // next shop: its cards die and come back in a fight (a board of Beetles), and the
                        // box must not leave and return with them.
                        bool fight = g.IsBattlegroundsCombatPhase;
                        effects = MatchEffects.Read(g, HostServices.Memory?.LobbyTribes(), fight ? _held : null, IsAberration);
                        if (!fight) _held.Clear();
                        foreach (var e in effects) _held.Add(e.Id);
                    }
                    else
                    {
                        foreach (var p in _places) p.Owner = null;     // out of a match: the next one starts with every place free
                        if (OpponentBoardPanel.TestBoard) effects = Sample();     // the sample board's test aid shows sample effects too
                    }
                }
                if (effects == null) { foreach (var p in _places) Hide(p); return; }
                if (!_attached)
                {
                    foreach (var p in _places) canvas.Children.Add(p.Root);
                    canvas.SizeChanged += (s, e) => { foreach (var p in _places) p.Shown = null; };
                    _attached = true;
                }
                if (_scale <= 0) _scale = Clamp(canvas.ActualHeight / 1080.0, MinScale, MaxScale);

                if (arranging)
                {
                    for (int i = 0; i < Places; i++) Show(_places[i], effects[i], canvas, true);
                    return;
                }

                // An effect keeps its place for the rest of the match, hidden while it is gone, so a box that
                // comes back comes back where it was and none of the others move (owner, 2026-11-29: icons
                // swapping places flicker on stream). A new effect takes the first place nobody holds; when all
                // six are held, the one whose effect has been gone longest gives its place up; when all six
                // show, the new one waits.
                _read++;
                var now = new Dictionary<string, MatchEffect>();
                foreach (var e in effects) if (!now.ContainsKey(e.Id)) now[e.Id] = e;
                foreach (var e in effects)
                {
                    if (!ReferenceEquals(now[e.Id], e)) continue;
                    var at = Array.Find(_places, p => p.Owner == e.Id);
                    if (at == null)
                    {
                        at = Array.Find(_places, p => p.Owner == null);
                        if (at == null)
                            foreach (var p in _places)
                                if (!now.ContainsKey(p.Owner) && (at == null || p.LastSeen < at.LastSeen)) at = p;
                        if (at == null) continue;
                        at.Owner = e.Id;
                    }
                    at.LastSeen = _read;
                }
                foreach (var p in _places)
                {
                    MatchEffect e = null;
                    if (p.Owner != null) now.TryGetValue(p.Owner, out e);
                    if (e == null) { Hide(p); continue; }
                    Show(p, e, canvas, false);
                }
            }
            catch { }
        }

        private static void Hide(Place p)
        {
            if (p.Root.Visibility != Visibility.Collapsed) { p.Root.Visibility = Visibility.Collapsed; p.Shown = null; }
        }

        private static List<MatchEffect> Sample() => new List<MatchEffect>
        {
            new MatchEffect { Id = "spell", IconCard = "BG28_168", Text = "+4/+3" },
            new MatchEffect { Id = "gold", IconCard = "BG28_800", Text = "+2" },
            new MatchEffect { Id = "undead", IconCard = "BG25_011", Text = "+12" },
            new MatchEffect { Id = "gem", IconCard = "BG20_GEM", Text = "+5/+4" },
            new MatchEffect { Id = "shopOne", IconCard = "BG34_444,BG34_857", Text = "+8/+8" },
            new MatchEffect { Id = "refresh", IconCard = "BGS_116", Text = "2" },
        };

        // A pre-cut icon shipped in data\effects\<card id>.webp, decoded once.
        private static readonly Dictionary<string, BitmapSource> Shipped = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        private static BitmapSource ShippedIcon(string cardId)
        {
            if (string.IsNullOrEmpty(cardId)) return null;
            BitmapSource bmp;
            if (Shipped.TryGetValue(cardId, out bmp)) return bmp;
            bmp = null;
            try { var path = CardStore.EffectIconPath(cardId); if (path != null) bmp = WebpDecoder.Decode(System.IO.File.ReadAllBytes(path)); } catch { }
            Shipped[cardId] = bmp;
            return bmp;
        }

        // An Aberration or an all-type minion, by the card data (golden ids come in under their base id).
        private bool IsAberration(string cardId)
        {
            var types = _store.Lookup(cardId)?.MinionTypes;
            return types != null && (types.Contains("Aberration") || types.Contains("All"));
        }

        // An effect in its place; while arranging, with the place's number on its corner.
        private void Show(Place p, MatchEffect e, Canvas canvas, bool arranging)
        {
            string text = e.Text;
            string icon = e.Id + e.IconCard + e.IconNumber;
            string key = icon + "|" + text + "|" + _scale + "|" + arranging;
            if (key == p.Shown && p.Root.Visibility == Visibility.Visible) return;
            p.Shown = key;
            Size(p);
            p.Text.Text = text;
            p.Badge.Visibility = arranging ? Visibility.Visible : Visibility.Collapsed;
            p.Reserve.Visibility = arranging ? Visibility.Hidden : Visibility.Collapsed;
            if (icon != p.ShownIcon)
            {
                p.ShownIcon = icon;
                p.Icon.Fill = IconFill;
                BgCard card = null;
                if (e.IconCard != null)
                    foreach (string id in e.IconCard.Split(',')) { card = _store.Lookup(id); if (card != null) break; }
                else if (e.IconNumber > 0) _store.ById.TryGetValue(e.IconNumber, out card);
                // Our own pre-cut icon (data\effects), drawn at once; else the game's art for a minion, or
                // the picture cut out of our card render for a spell, both of which can take seconds.
                BitmapSource shipped = card != null ? ShippedIcon(card.ExternalId) : null;
                if (shipped == null && card == null && e.IconCard != null)
                    foreach (string id in e.IconCard.Split(',')) { shipped = ShippedIcon(id); if (shipped != null) break; }
                if (shipped != null) p.Icon.Fill = new ImageBrush(shipped) { Stretch = Stretch.UniformToFill };
                else
                {
                    if (_noIcon.Add(e.Id))
                        try { Log?.Invoke("[effects] no shipped icon for " + e.Id + " (" + (card?.ExternalId ?? e.IconCard ?? "#" + e.IconNumber) + ")" + (card == null ? "; the card data has none of them either" : "")); } catch { }
                    if (card != null) OpponentBoardPanel.LoadArt(p.Icon, card, false, card.CardType == "minion" ? OpponentBoardPanel.MinionArt : SpellIcon);
                }
            }
            p.Root.Visibility = Visibility.Visible;
            p.Root.UpdateLayout();
            Position(p, canvas);
        }

        // The box's measures at the current scale.
        private void Size(Place p)
        {
            double s = _scale;
            p.Root.CornerRadius = new CornerRadius(6 * s);
            // The icon fills the box's height, edge to edge (owner, 2026-11-29): the box keeps its height,
            // the art grows from 30 to 36.
            p.Root.Padding = new Thickness(1 * s, 1 * s, 9 * s, 1 * s);
            p.Icon.Width = p.Icon.Height = 36 * s;
            p.Icon.StrokeThickness = 1.5 * s;
            p.Text.FontSize = p.Reserve.FontSize = 17 * s;
            p.Text.Margin = p.Reserve.Margin = new Thickness(6 * s, 0, 0, 0);
            p.Badge.Width = p.Badge.Height = 16 * s;
            p.Badge.CornerRadius = new CornerRadius(8 * s);
            p.Badge.Margin = new Thickness(-5 * s, -5 * s, 0, 0);
            p.Number.FontSize = 10.5 * s;
            p.Handle.Margin = new Thickness(0, -3 * s, -11 * s, 0);
        }

        private void Position(Place p, Canvas canvas)
        {
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw <= 0 || ch <= 0) return;
            double left, top;
            if (p.XF < 0) { left = cw / 2 + (DefaultAt[p.Index][0] - 960) * ch / 1080.0; top = DefaultAt[p.Index][1] * ch / 1080.0; }
            else { left = p.XF * cw; top = p.YF * ch; }
            Canvas.SetLeft(p.Root, Clamp(left, 0, Math.Max(0, cw - p.Root.ActualWidth)));
            Canvas.SetTop(p.Root, Clamp(top, 0, Math.Max(0, ch - p.Root.ActualHeight)));
        }

        // ── Move / resize gestures (LL mouse hook, installed only for the gesture) ───────────────

        private void BeginGesture(Place p, bool resize, MouseButtonEventArgs e)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (!_attached || _gesture != null || canvas == null) return;
            try { _startCursor = e.GetPosition(canvas); } catch { return; }
            _startLeft = Canvas.GetLeft(p.Root); _startTop = Canvas.GetTop(p.Root); _startScale = _scale;
            if (double.IsNaN(_startLeft) || double.IsNaN(_startTop)) return;
            _moved = false; _gesture = p; _resizing = resize;
            InstallHook();
        }

        private void OnGestureMove()
        {
            var canvas = HostServices.Overlay?.Canvas;
            var p = _gesture;
            if (canvas == null || p == null) { EndGesture(false); return; }
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw <= 0 || ch <= 0) return;
            Point cur;
            try { GetCursorPos(out POINT pt); cur = canvas.PointFromScreen(new Point(pt.X, pt.Y)); }
            catch { return; }
            double dx = cur.X - _startCursor.X, dy = cur.Y - _startCursor.Y;
            if (Math.Abs(dx) + Math.Abs(dy) > 1) _moved = true;
            if (!_resizing)
            {
                Canvas.SetLeft(p.Root, Clamp(_startLeft + dx, 0, Math.Max(0, cw - p.Root.ActualWidth)));
                Canvas.SetTop(p.Root, Clamp(_startTop + dy, 0, Math.Max(0, ch - p.Root.ActualHeight)));
            }
            else
            {
                // Drag up or right to scale up: every box follows, each staying at its own place.
                _scale = Clamp(_startScale * (1 + (dx - dy) / 120.0), MinScale, MaxScale);
                foreach (var q in _places) if (q.Root.Visibility == Visibility.Visible) Size(q);
            }
        }

        private void EndGesture(bool persist = true)
        {
            var p = _gesture;
            if (p == null) return;
            bool resized = _resizing;
            _gesture = null; _resizing = false;
            RemoveHook();
            var canvas = HostServices.Overlay?.Canvas;
            foreach (var q in _places) q.Shown = null;       // drawn afresh at the next poll
            // A place is a fraction of the game's window: never one taken from a window of a passing size.
            if (!persist || !_moved || canvas == null || !PanelDock.CanvasReady) return;
            if (!resized)
            {
                p.XF = Canvas.GetLeft(p.Root) / canvas.ActualWidth;
                p.YF = Canvas.GetTop(p.Root) / canvas.ActualHeight;
            }
            Save();
        }

        private void Save()
        {
            try
            {
                for (int i = 0; i < Places; i++)
                {
                    var p = _places[i];
                    if (p.XF < 0 && i > 0) continue;
                    var h = Saved(i, true);
                    if (p.XF >= 0) { h.Set = true; h.XF = p.XF; h.YF = p.YF; }
                    if (i == 0) h.WF = _scale;
                }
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
            catch { _hook = IntPtr.Zero; _proc = null; _gesture = null; _resizing = false; }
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
