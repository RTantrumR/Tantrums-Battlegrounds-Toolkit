using System;
using System.Collections.Generic;
using System.Linq;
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
    /// corner arrow of any box sizes them all (the scale is kept in <c>EffectHud1.WF</c>).
    /// A counter can also have a place of its own (Settings → Counters, <c>EffectPins</c>): it is drawn
    /// there and never takes one of the six. Counters switched off there (<c>EffectsOff</c>) are not
    /// drawn at all, and <c>LockEffects</c> makes the boxes let clicks through to the game outside
    /// Arrange. Same LL-hook gesture as <see cref="TurnCounterPanel"/>.
    /// </summary>
    public sealed class EffectsPanel
    {
        public const int Places = 6;
        private const string ReserveText = "+8/+8";
        public static Action<string> Log;

        private const double MinScale = 0.5, MaxScale = 3;
        // The boxes' first size, x the window's height / 1080: the owner's (2026-11-29). Settled at the
        // first showing and kept from then on.
        private const double DefaultScale = 1.083;
        // Where the places start, on a 1920x1080 client: two columns in the board's corner right of the
        // player's hero. x is kept from the centre line and y from the top, in 1080ths of the height.
        private static readonly double[][] DefaultAt =
        {
            new[] { 1250.0, 836 }, new[] { 1410.0, 836 }, new[] { 1250.0, 880 }, new[] { 1410.0, 880 }, new[] { 1250.0, 924 }, new[] { 1410.0, 924 },
        };

        private static readonly Brush IconRim = Frozen(Color.FromArgb(0x70, 0x00, 0x00, 0x00));
        private static readonly Brush IconFill = Frozen(Color.FromRgb(0x23, 0x2B, 0x3B));
        // A spell's whole picture out of our 512x672 card render: the largest square its art window holds.
        private static readonly Rect SpellIcon = new Rect(155 / 512.0, 100 / 672.0, 220 / 512.0, 220 / 672.0);

        private sealed class Place
        {
            public int Index;               // 0..5 for the six; -1 for a counter's own place
            public string Pin;              // that counter's id
            public Border Root, Handle, Badge, Remove;
            public Ellipse Icon;
            public TextBlock Text, Reserve, Number;
            public double XF = -1, YF;      // XF < 0 = never placed: the default
            public double Scale;            // a counter's own place: its own size (0 = not settled yet); the six share _scale
            public string Owner;            // the effect that holds this place for the rest of the match
            public long LastSeen;           // the read in which that effect last showed
            public string Shown, ShownIcon; // what it was last drawn with
        }

        private readonly PluginConfig _config;
        private readonly CardStore _store;
        private readonly Place[] _places = new Place[Places];
        private readonly Dictionary<string, Place> _pins = new Dictionary<string, Place>(StringComparer.Ordinal);
        private Place _trial;        // the counter being arranged before it has a place of its own
        private HashSet<string> _off = new HashSet<string>(StringComparer.Ordinal);
        private readonly DispatcherTimer _handleHide;
        private readonly HashSet<string> _held = new HashSet<string>();      // shown since the last shop phase began
        private readonly HashSet<string> _noIcon = new HashSet<string>();    // said once each
        private bool _attached;
        private int _arrangeMode;    // 0 none, 1 the six places, 2 one counter's own place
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
            for (int i = 0; i < Places; i++) _places[i] = Build(i, null);
            _handleHide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _handleHide.Tick += (s, e) => { _handleHide.Stop(); if (!_resizing && _hover != null) _hover.Handle.Visibility = Visibility.Collapsed; };
            LoadPlacement();
        }

        private Place Build(int index, string pin)
        {
            var p = new Place { Index = index, Pin = pin };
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
            // A counter's own place, while arranging: a cross on the corner gives the place up, and the
            // counter goes back to the six.
            var cross = new Path
            {
                Data = Geometry.Parse("M0 0 L6 6 M6 0 L0 6"), Stroke = Brushes.White, StrokeThickness = 1.6,
                Stretch = Stretch.Uniform, Margin = new Thickness(4)
            };
            p.Remove = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0xA8, 0x2A, 0x2A)), BorderBrush = Brushes.White,
                BorderThickness = new Thickness(1), Child = cross, Visibility = Visibility.Collapsed, Cursor = Cursors.Hand,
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
            grid.Children.Add(p.Remove);
            grid.Children.Add(p.Handle);
            p.Root = new Border
            {
                BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed, Child = grid,
                Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.75 }
            };
            p.Remove.MouseLeftButtonDown += (s, e) => { e.Handled = true; if (p.Pin != null) Unpin(p.Pin); };
            p.Handle.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginGesture(p, true, e); };
            p.Root.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginGesture(p, false, e); };
            p.Root.MouseRightButtonUp += (s, e) =>
            {
                if (_arrangeMode != 0) return;
                e.Handled = true;
                HudContextMenu.ShowMenu(new[] { HudContextMenu.SettingsItem("counters") }, 0);
            };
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
            LoadCounters();
        }

        // The counters switched off and the counters' own places, from the config.
        private void LoadCounters()
        {
            _off = EffectPinCodec.Off(_config.EffectsOff);
            var pins = EffectPinCodec.Pins(_config.EffectPins);
            foreach (var id in new List<string>(_pins.Keys))
                if (!pins.ContainsKey(id)) Drop(_pins[id]);
            foreach (var kv in pins)
            {
                Place p;
                if (!_pins.TryGetValue(kv.Key, out p))
                {
                    p = Build(-1, kv.Key);
                    _pins[kv.Key] = p;
                }
                p.XF = kv.Value.X; p.YF = kv.Value.Y; p.Scale = kv.Value.S; p.Shown = null;
            }
            if (_trial != null && _pins.ContainsKey(_trial.Pin)) { Drop(_trial); _trial = null; }
        }

        private void Drop(Place p)
        {
            Hide(p);
            if (p == _hover) _hover = null;
            Place held;
            if (p.Pin != null && _pins.TryGetValue(p.Pin, out held) && held == p) _pins.Remove(p.Pin);
            (p.Root.Parent as Panel)?.Children.Remove(p.Root);
        }

        // A counter gives up its own place: it shows in the six again.
        private void Unpin(string id)
        {
            Place p;
            if (!_pins.TryGetValue(id, out p)) return;
            Drop(p);
            SavePins();
            try { _config.Save(); } catch { }
            try { Log?.Invoke("[effects] " + id + " back to the six places"); } catch { }
        }

        /// <summary>The saved places and size were replaced wholesale (a config import, a preset).</summary>
        public void ReloadPlacement() { LoadPlacement(); foreach (var p in All()) p.Shown = null; }

        public void OnSettingsChanged() { LoadCounters(); foreach (var p in All()) p.Shown = null; }
        public void CloseAll() { foreach (var p in All()) Hide(p); RemoveHook(); }

        private IEnumerable<Place> All()
        {
            foreach (var p in _places) yield return p;
            foreach (var p in _pins.Values) yield return p;
            if (_trial != null) yield return _trial;
        }

        /// <summary>About every 100 ms, on the UI thread; the effects are read every third time.</summary>
        public void Poll()
        {
            try
            {
                if (_tick++ % 3 != 0 || _gesture != null) return;
                var canvas = HostServices.Overlay?.Canvas;
                bool ready = canvas != null && PanelDock.CanvasReady;
                // Arranging: the six places, each with an example and its number, and the counters' own
                // places; or one counter alone, at its own place (Settings → Counters).
                // 3: something else is arranged; the counters are drawn for context (ArrangeSession).
                int mode = ArrangeSession.Active == ArrangeTarget.Effects ? 1 : ArrangeSession.Active == ArrangeTarget.EffectPin ? 2 : ArrangeSession.IsActive ? 3 : 0;
                if (mode != _arrangeMode) { _arrangeMode = mode; foreach (var p in All()) p.Shown = null; }
                bool liveContext = false;
                if (mode == 3)
                {
                    var g3 = HostServices.Game;
                    liveContext = _config.ShowEffectsPanel && g3 != null && g3.IsBattlegroundsMatch;
                    if (!liveContext)
                    {
                        var shown3 = new HashSet<Place>();
                        if (ready && _config.ShowEffectsPanel) { Attach(canvas); ContextPlaces(canvas, shown3); }
                        foreach (var p in All()) if (!shown3.Contains(p)) Hide(p);
                        return;
                    }
                }
                if (mode == 1 || mode == 2)
                {
                    var shown = new HashSet<Place>();
                    if (ready)
                    {
                        Attach(canvas);
                        if (mode == 1) ArrangePlaces(canvas, shown);
                        else ArrangeCounter(canvas, ArrangeSession.Counter, shown);
                    }
                    foreach (var p in All()) if (!shown.Contains(p)) Hide(p);
                    return;
                }
                if (_trial != null) { Drop(_trial); _trial = null; }

                List<MatchEffect> effects = null;
                if (ready && _config.ShowEffectsPanel && (!ArrangeSession.IsActive || liveContext))
                {
                    var g = HostServices.Game;
                    if (g != null && g.IsBattlegroundsMatch)
                    {
                        // An effect that showed in the shop, or at any moment of the fight, stays until the
                        // next shop: its cards die and come back in a fight (a board of Beetles), and the
                        // box must not leave and return with them.
                        bool fight = g.IsBattlegroundsCombatPhase;
                        effects = MatchEffects.Read(g, HostServices.Memory?.LobbyTribes(), fight ? _held : null, IsAberration, _store.Lookup);
                        if (!fight) _held.Clear();
                        foreach (var e in effects) _held.Add(e.Id);
                    }
                    else
                    {
                        foreach (var p in _places) p.Owner = null;     // out of a match: the next one starts with every place free
                        if (OpponentBoardPanel.TestBoard) effects = Sample(Places);     // the sample board's test aid shows sample effects too
                    }
                }
                if (effects == null) { foreach (var p in All()) Hide(p); return; }
                Attach(canvas);

                var now = new Dictionary<string, MatchEffect>();
                foreach (var e in effects) if (!now.ContainsKey(e.Id) && !_off.Contains(e.Id)) now[e.Id] = e;

                // A counter with a place of its own is drawn there, and only there.
                foreach (var pin in _pins.Values)
                {
                    MatchEffect e;
                    if (now.TryGetValue(pin.Pin, out e)) Show(pin, e, canvas, false, liveContext);
                    else Hide(pin);
                }

                Seat(effects, now);
                foreach (var p in _places)
                {
                    MatchEffect e = null;
                    if (p.Owner != null && !_pins.ContainsKey(p.Owner)) now.TryGetValue(p.Owner, out e);
                    if (e == null) { Hide(p); continue; }
                    Show(p, e, canvas, false, liveContext);
                }
            }
            catch { }
        }

        // An effect keeps its place for the rest of the match, hidden while it is gone, so a box that
        // comes back comes back where it was and none of the others move (owner, 2026-11-29: icons
        // swapping places flicker on stream). A new effect takes the first place nobody holds; when all
        // six are held, the one whose effect has been gone longest gives its place up; when all six
        // show, the new one waits.
        private void Seat(IList<MatchEffect> effects, Dictionary<string, MatchEffect> now)
        {
            _read++;
            foreach (var e in effects)
            {
                MatchEffect first;
                if (!now.TryGetValue(e.Id, out first) || !ReferenceEquals(first, e) || _pins.ContainsKey(e.Id)) continue;
                var at = Array.Find(_places, p => p.Owner == e.Id);
                if (at == null)
                {
                    at = Array.Find(_places, p => p.Owner == null);
                    if (at == null)
                        foreach (var p in _places)
                            if (!Holds(now, p.Owner) && (at == null || p.LastSeen < at.LastSeen)) at = p;
                    if (at == null) continue;
                    at.Owner = e.Id;
                }
                at.LastSeen = _read;
            }
        }

        /// <summary>The counters of the match on screen that are switched on, each with its place, for the viewers: one of the six
        /// by number, or -1 for its own. <paramref name="held"/> is the caller's own memory of what showed since the last shop.</summary>
        internal List<KeyValuePair<int, MatchEffect>> Now(HashSet<string> held)
        {
            var list = new List<KeyValuePair<int, MatchEffect>>();
            var g = HostServices.Game;
            if (g == null || !g.IsBattlegroundsMatch) { held.Clear(); foreach (var p in _places) p.Owner = null; return list; }
            bool fight = g.IsBattlegroundsCombatPhase;
            var all = MatchEffects.Read(g, HostServices.Memory?.LobbyTribes(), fight ? held : null, IsAberration, _store.Lookup);
            if (!fight) held.Clear();
            var now = new Dictionary<string, MatchEffect>();
            foreach (var e in all) { held.Add(e.Id); if (!now.ContainsKey(e.Id) && !_off.Contains(e.Id)) now[e.Id] = e; }
            Seat(all, now);
            foreach (var e in now.Values)
            {
                int at = _pins.ContainsKey(e.Id) ? -1 : Array.FindIndex(_places, p => p.Owner == e.Id);
                if (at >= 0 || _pins.ContainsKey(e.Id)) list.Add(new KeyValuePair<int, MatchEffect>(at, e));
            }
            return list;
        }

        /// <summary>Examples at their places, as an arrange shows them.</summary>
        internal static List<KeyValuePair<int, MatchEffect>> Examples(PluginConfig config)
        {
            var off = EffectPinCodec.Off(config.EffectsOff); var pins = EffectPinCodec.Pins(config.EffectPins);
            return MatchEffects.Kinds.Where(k => !off.Contains(k.Id) && !pins.ContainsKey(k.Id)).Take(Places).Select((k, i) => new KeyValuePair<int, MatchEffect>(i, Example(k.Id)))
                .Concat(pins.Keys.Where(id => !off.Contains(id)).Select(id => new KeyValuePair<int, MatchEffect>(-1, Example(id)))).ToList();
        }

        /// <summary>Where a counter's place is on a picture that size, and its size there; <paramref name="unit"/>: the picture's height
        /// against the game's.</summary>
        internal static Point SeatAt(PluginConfig config, int seat, string id, double w, double h, double unit, out double scale)
        {
            var huds = new[] { config.EffectHud1, config.EffectHud2, config.EffectHud3, config.EffectHud4, config.EffectHud5, config.EffectHud6 };
            scale = huds[0] != null && huds[0].WF > 0 ? huds[0].WF * unit : DefaultScale * h / 1080;
            EffectPinCodec.Pin pin;
            if (seat < 0)
            {
                if (!EffectPinCodec.Pins(config.EffectPins).TryGetValue(id, out pin)) return new Point(w / 2, h * 0.45);
                if (pin.S > 0) scale = pin.S * unit;
                return new Point(pin.X * w, pin.Y * h);
            }
            var p = huds[seat];
            return p != null && p.Set && p.XF >= 0 ? new Point(p.XF * w, p.YF * h) : new Point(w / 2 + (DefaultAt[seat][0] - 960) * h / 1080, DefaultAt[seat][1] * h / 1080);
        }

        // Whether a place's owner is drawn there now (a counter given its own place since no longer is).
        private bool Holds(Dictionary<string, MatchEffect> now, string owner) => now.ContainsKey(owner) && !_pins.ContainsKey(owner);

        private void Attach(Canvas canvas)
        {
            if (!_attached)
            {
                canvas.SizeChanged += (s, e) => { foreach (var p in All()) p.Shown = null; };
                _attached = true;
            }
            if (_scale <= 0) _scale = Clamp(DefaultScale * canvas.ActualHeight / 1080.0, MinScale, MaxScale);     // again after a reload
        }

        // The six places with examples of the counters that use them, and every counter's own place.
        private void ArrangePlaces(Canvas canvas, HashSet<Place> shown)
        {
            var examples = Sample(Places);
            for (int i = 0; i < Places; i++) { Show(_places[i], examples[i], canvas, true); shown.Add(_places[i]); }
            foreach (var pin in _pins.Values)
                if (!_off.Contains(pin.Pin)) { Show(pin, Example(pin.Pin), canvas, true); shown.Add(pin); }
        }

        // Something else is arranged, out of a match: the six places with examples and the own places,
        // faded and taking no clicks.
        private void ContextPlaces(Canvas canvas, HashSet<Place> shown)
        {
            var examples = Sample(Places);
            for (int i = 0; i < Places; i++) { Show(_places[i], examples[i], canvas, true, context: true); shown.Add(_places[i]); }
            foreach (var pin in _pins.Values)
                if (!_off.Contains(pin.Pin)) { Show(pin, Example(pin.Pin), canvas, true, context: true); shown.Add(pin); }
        }

        // One counter: at its own place, or in the middle of the screen until it is dragged there. The six
        // places and the other counters' own places are drawn around it, faded and taking no clicks, so it
        // is placed against them (owner, 2026-11-29).
        private void ArrangeCounter(Canvas canvas, string id, HashSet<Place> shown)
        {
            if (MatchEffects.Kind(id) == null) return;
            var examples = Sample(Places, id);
            for (int i = 0; i < Places; i++) { Show(_places[i], examples[i], canvas, true, context: true); shown.Add(_places[i]); }
            foreach (var other in _pins.Values)
                if (other.Pin != id && !_off.Contains(other.Pin)) { Show(other, Example(other.Pin), canvas, true, context: true); shown.Add(other); }
            Place p;
            if (!_pins.TryGetValue(id, out p))
            {
                if (_trial == null || _trial.Pin != id) { if (_trial != null) Drop(_trial); _trial = Build(-1, id); }
                p = _trial;
            }
            Show(p, Example(id), canvas, true);
            shown.Add(p);
        }

        private static void Hide(Place p)
        {
            if (p.Root.Visibility != Visibility.Collapsed) { p.Root.Visibility = Visibility.Collapsed; p.Shown = null; }
        }

        private static MatchEffect Example(string id)
        {
            var k = MatchEffects.Kind(id);
            return new MatchEffect { Id = id, IconCard = k?.IconCard, Text = k?.Sample ?? "" };
        }

        // Examples for the six places: the counters that would use them first (switched on, no place of
        // their own), then any others.
        private List<MatchEffect> Sample(int count, string except = null)
        {
            var list = new List<MatchEffect>();
            foreach (var k in MatchEffects.Kinds)
                if (list.Count < count && k.Id != except && !_off.Contains(k.Id) && !_pins.ContainsKey(k.Id)) list.Add(Example(k.Id));
            foreach (var k in MatchEffects.Kinds)
                if (list.Count < count && k.Id != except && (_off.Contains(k.Id) || _pins.ContainsKey(k.Id))) list.Add(Example(k.Id));
            return list;
        }

        // A pre-cut icon shipped in data\effects\<card id>.webp, decoded once.
        private static readonly Dictionary<string, BitmapSource> Shipped = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        private static BitmapSource ShippedIcon(string cardId)
        {
            if (string.IsNullOrEmpty(cardId)) return null;
            BitmapSource bmp;
            lock (Shipped) if (Shipped.TryGetValue(cardId, out bmp)) return bmp;
            bmp = null;
            try { var path = CardStore.EffectIconPath(cardId); if (path != null) bmp = WebpDecoder.Decode(System.IO.File.ReadAllBytes(path)); } catch { }
            lock (Shipped) Shipped[cardId] = bmp;     // frozen: Settings' window and the overlay both draw it
            return bmp;
        }

        /// <summary>A counter's icon as its box paints it (Settings' rows use it too).</summary>
        public static Brush IconBrush(string cardId)
        {
            var art = ShippedIcon(cardId);
            return art != null ? (Brush)new ImageBrush(art) { Stretch = Stretch.UniformToFill } : IconFill;
        }

        // An Aberration or an all-type minion, by the card data (golden ids come in under their base id).
        private bool IsAberration(string cardId)
        {
            var types = _store.Lookup(cardId)?.MinionTypes;
            return types != null && (types.Contains("Aberration") || types.Contains("All"));
        }

        // An effect in its place; while arranging, with the place's number (the six) or the cross that
        // gives the place up (a counter's own) on its corner.
        // context: drawn around the counter being arranged, faded, taking no clicks.
        private void Show(Place p, MatchEffect e, Canvas canvas, bool arranging, bool context = false)
        {
            string text = e.Text;
            string icon = e.Id + e.IconCard + e.IconNumber;
            bool pinned = p.Pin != null && _pins.ContainsKey(p.Pin);
            bool clicks = !context && (arranging || !_config.LockEffects);
            // An own place keeps its own size (owner, 2026-11-29: resizing the six resized them too). One
            // placed before sizes were kept, or the counter being placed, starts at the six's size: an own
            // place settles it once and saves it, from then on the six no longer move it.
            if (p.Pin != null && p.Scale <= 0 && _scale > 0)
            {
                p.Scale = _scale;
                if (pinned) { SavePins(); try { _config.Save(); } catch { } }
            }
            string key = icon + "|" + text + "|" + ScaleOf(p) + "|" + arranging + "|" + pinned + "|" + clicks + "|" + context + "|" + _config.EffectRounding + "|" + _config.EffectTransparency;
            if (key == p.Shown && p.Root.Visibility == Visibility.Visible) return;
            p.Shown = key;
            if (p.Root.Parent == null) canvas.Children.Add(OnOverlay.Of("counters", p.Root));
            Size(p);
            p.Text.Text = text;
            p.Badge.Visibility = arranging && !context && p.Pin == null ? Visibility.Visible : Visibility.Collapsed;
            p.Remove.Visibility = arranging && !context && pinned ? Visibility.Visible : Visibility.Collapsed;
            p.Root.Opacity = context ? ArrangeSession.ContextOpacity : 1;
            p.Reserve.Visibility = arranging ? Visibility.Hidden : Visibility.Collapsed;
            // Locked: the box takes no clicks, so a click on it in a match goes to the game.
            p.Root.IsHitTestVisible = clicks;
            if (!clicks) p.Handle.Visibility = Visibility.Collapsed;
            if (icon != p.ShownIcon)
            {
                p.ShownIcon = icon;
                p.Icon.Fill = IconFill;
                // The effect's own pre-cut icon (data\effects), drawn at once. The Deity is named by its
                // number: the card data gives its id.
                string id = e.IconCard;
                BgCard card = null;
                if (id == null && e.IconNumber > 0 && _store.ById.TryGetValue(e.IconNumber, out card)) id = card.ExternalId;
                var art = ShippedIcon(id);
                if (art != null) p.Icon.Fill = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
                else
                {
                    // None cut for it (a Deity a patch added, N'Zoth on 37.2): the game's own art, else our
                    // card render's art window (owner, 2026-12-01).
                    if (card == null && id != null) card = _store.Lookup(id);
                    if (_noIcon.Add(e.Id))
                        try { Log?.Invoke("[effects] no icon file for " + e.Id + " (" + (id ?? "#" + e.IconNumber) + ")" + (card == null ? ", not in the card data either" : ", drawing the card's art")); } catch { }
                    if (card != null) OpponentBoardPanel.LoadArt(p.Icon, card, false, card.CardType == "minion" ? OpponentBoardPanel.MinionArt : SpellIcon);
                }
            }
            p.Root.Visibility = Visibility.Visible;
            p.Root.UpdateLayout();
            Position(p, canvas);
        }

        // The box's measures at the current scale, in the look Settings → Counters picks.
        private void Size(Place p)
        {
            double s = ScaleOf(p);
            double k = Look(p.Root, p.Icon, p.Text, s, _config.EffectRounding, _config.EffectTransparency);
            p.Reserve.FontSize = p.Text.FontSize;
            p.Reserve.Margin = p.Text.Margin;
            p.Badge.Width = p.Badge.Height = 16 * s;
            p.Badge.CornerRadius = new CornerRadius(8 * s);
            p.Badge.Margin = new Thickness(-5 * s, -5 * s, 0, 0);
            p.Number.FontSize = 10.5 * s;
            p.Remove.Width = p.Remove.Height = 16 * s;
            p.Remove.CornerRadius = new CornerRadius(8 * s);
            p.Remove.Margin = new Thickness(-5 * s, -5 * s, 0, 0);
            p.Handle.Margin = new Thickness(0, -3 * s, (-11 - 5 * k) * s, 0);
        }

        // The look shared by the boxes and Settings' preview of them. Returns the rounding as 0..1.
        // Rounding 100 is a pill (owner, 2026-11-29): both ends arched, the left one around the icon;
        // 0 is the rounded box the panel began with. Transparency 40 is the see-through box of 2026-11-29.
        private static double Look(Border root, Ellipse icon, TextBlock text, double s, int rounding, int transparency)
        {
            double k = Math.Max(0, Math.Min(100, rounding)) / 100.0;
            int t = Math.Max(0, Math.Min(100, transparency));
            // Half the box's height at 100: icon 36 + padding 2 + border 2.
            root.CornerRadius = new CornerRadius(6 * s + (13 * s + 1) * k);
            // The icon fills the box's height, edge to edge (owner, 2026-11-29); the arch needs room on the right.
            root.Padding = new Thickness(1 * s, 1 * s, (9 + 5 * k) * s, 1 * s);
            root.Background = BoxFill(t);
            root.BorderBrush = BoxStroke(t);
            icon.Width = icon.Height = 36 * s;
            icon.StrokeThickness = 1.5 * s;
            text.FontSize = 17 * s;
            text.Margin = new Thickness(6 * s, 0, 0, 0);
            return k;
        }

        private static readonly Dictionary<int, Brush> Fills = new Dictionary<int, Brush>(), Strokes = new Dictionary<int, Brush>();
        private static Brush BoxFill(int t)
        {
            Brush b;
            lock (Fills) if (!Fills.TryGetValue(t, out b)) Fills[t] = b = Frozen(Color.FromArgb((byte)Math.Round(255 * (100 - t) / 100.0), 0x0A, 0x0D, 0x14));
            return b;
        }
        // The outline fades with the box once it is more than 40% see-through, and is gone with it at 100.
        private static Brush BoxStroke(int t)
        {
            Brush b;
            lock (Strokes) if (!Strokes.TryGetValue(t, out b))
            {
                var c = UiKit.StrokeBrush.Clone();
                c.Opacity = Math.Min(1.0, (100 - t) / 60.0);
                c.Freeze();
                Strokes[t] = b = c;
            }
            return b;
        }

        /// <summary>One box as a match draws it, for Settings: the counter's icon and an example number.</summary>
        public static FrameworkElement Preview(string iconCard, string text, int rounding, int transparency, double scale = 1)
        {
            var icon = new Ellipse { Fill = IconBrush(iconCard), Stroke = IconRim, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            var tb = new TextBlock { Text = text, Foreground = UiKit.TextPrimary, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(icon);
            row.Children.Add(tb);
            var root = new Border
            {
                BorderThickness = new Thickness(1), Child = row, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.75 }
            };
            Look(root, icon, tb, scale, rounding, transparency);
            return root;
        }

        private void Position(Place p, Canvas canvas)
        {
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw <= 0 || ch <= 0) return;
            double left, top;
            if (p.XF >= 0) { left = p.XF * cw; top = p.YF * ch; }
            else if (p.Index < 0) { left = (cw - p.Root.ActualWidth) / 2; top = ch * 0.45; }      // a counter not yet placed: mid-screen
            else { left = cw / 2 + (DefaultAt[p.Index][0] - 960) * ch / 1080.0; top = DefaultAt[p.Index][1] * ch / 1080.0; }
            Canvas.SetLeft(p.Root, Clamp(left, 0, Math.Max(0, cw - p.Root.ActualWidth)));
            Canvas.SetTop(p.Root, Clamp(top, 0, Math.Max(0, ch - p.Root.ActualHeight)));
        }

        // A box's size: a counter's own place has its own, the six share one.
        private double ScaleOf(Place p) => p.Pin != null && p.Scale > 0 ? p.Scale : _scale;

        // ── Move / resize gestures (LL mouse hook, installed only for the gesture) ───────────────

        private void BeginGesture(Place p, bool resize, MouseButtonEventArgs e)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (!_attached || _gesture != null || canvas == null) return;
            if (_config.LockEffects && _arrangeMode == 0) return;       // locked: nothing moves in a match
            try { _startCursor = e.GetPosition(canvas); } catch { return; }
            _startLeft = Canvas.GetLeft(p.Root); _startTop = Canvas.GetTop(p.Root); _startScale = ScaleOf(p);
            if (double.IsNaN(_startLeft) || double.IsNaN(_startTop)) return;
            _moved = false; _gesture = p; _resizing = resize;
            InstallHook();
            try { Log?.Invoke("[effects] " + (resize ? "resize" : "move") + " begins on " + (p.Pin ?? "place " + (p.Index + 1)) + " at scale " + _startScale.ToString("0.###") + (_hook == IntPtr.Zero ? " (no mouse hook!)" : "")); } catch { }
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
                // Drag up or right to scale up. A counter's own place sizes alone; any of the six sizes all
                // six, each staying at its own place.
                double now = p.Pin != null ? ScaleOf(p) : _scale;
                var box = new Rect(Canvas.GetLeft(p.Root), Canvas.GetTop(p.Root), p.Root.ActualWidth, p.Root.ActualHeight);
                double sc = PanelDock.Resize(now, Clamp(_startScale * (1 + (dx - dy) / 120.0), MinScale, MaxScale),
                    Math.Max(MinScale, PanelDock.StandardShare(DefaultScale)), box);
                if (p.Pin != null) { p.Scale = sc; Size(p); }
                else
                {
                    _scale = sc;
                    foreach (var q in _places) if (q.Root.Visibility == Visibility.Visible) Size(q);
                }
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
            foreach (var q in All()) q.Shown = null;       // drawn afresh at the next poll
            try { Log?.Invoke("[effects] " + (resized ? "resize" : "move") + " ends on " + (p.Pin ?? "place " + (p.Index + 1)) + " at scale " + ScaleOf(p).ToString("0.###") + (_moved ? "" : " (not moved)")); } catch { }
            // A place is a fraction of the game's window: never one taken from a window of a passing size.
            if (!persist || !_moved || canvas == null || !PanelDock.CanvasReady) return;
            if (!resized || p == _trial)
            {
                p.XF = Canvas.GetLeft(p.Root) / canvas.ActualWidth;
                p.YF = Canvas.GetTop(p.Root) / canvas.ActualHeight;
                // The counter being arranged, moved or sized for the first time: that is now its own place.
                if (p == _trial) { _pins[p.Pin] = p; _trial = null; try { Log?.Invoke("[effects] " + p.Pin + " has a place of its own"); } catch { } }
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
                SavePins();
                _config.Save();
            }
            catch { }
        }

        private void SavePins()
        {
            var pins = new Dictionary<string, EffectPinCodec.Pin>(StringComparer.Ordinal);
            foreach (var kv in _pins)
                if (kv.Value.XF >= 0) pins[kv.Key] = new EffectPinCodec.Pin { X = kv.Value.XF, Y = kv.Value.YF, S = kv.Value.Scale > 0 ? Clamp(kv.Value.Scale, MinScale, MaxScale) : 0 };
            _config.EffectPins = EffectPinCodec.WritePins(pins);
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
