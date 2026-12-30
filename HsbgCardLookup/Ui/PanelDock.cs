using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using HsbgCardLookup.Config;
using HsbgCardLookup.Host;
using HsbgCardLookup.Localization;

namespace HsbgCardLookup.Ui
{
    /// <summary>A floating box that can be assembled with others (see <see cref="PanelDock"/>).</summary>
    public interface IDockPanel
    {
        string DockId { get; }
        Border DockRoot { get; }
        /// <summary>Put the box's top-left corner there (canvas pixels) and take that as its own
        /// placement; write it to the config when asked.</summary>
        void DockMoveTo(double left, double top, bool save);
        /// <summary>The box's size factor, whatever it means to the box; setting it lays the box out
        /// again and saves it.</summary>
        double DockScale { get; set; }
        /// <summary>Whether the box is sized to fit a neighbour: for a stacked join (above / below) its
        /// width, for a side join its height. Both boxes of a join must agree, or each keeps the size
        /// it has. Never for the turn counter (one short line that neither stretches nor scales well);
        /// the lobby types box by its layout. A box that does not fit still moves and scales with its group.</summary>
        bool DockStretches(bool stacked);
        /// <summary>What a fit measures of the box at its own size: its width for a stacked join, its
        /// height for a side join. Not always the size on screen: the sidebar answers with the height
        /// of a full lobby however many rows have come in.</summary>
        double DockLength(bool stacked);
        /// <summary>The smallest <see cref="DockScale"/> the box may be given by hand (see <see cref="PanelDock.Resize"/>).</summary>
        double DockScaleFloor { get; }
        /// <summary>The largest <see cref="DockScale"/> the box takes: its setter clamps there.</summary>
        double DockScaleCeiling { get; }
    }

    /// <summary>A box with entries of its own for the right-click menu; they come first, before
    /// "take apart", on a right-click anywhere on the box's group.</summary>
    public interface IDockMenu
    {
        IEnumerable<KeyValuePair<string, Action>> DockMenu();
    }

    /// <summary>A box with something flush against its bottom or top edge now that is no join of the dock's (the
    /// quick card bar's list under it; the bar under the Timewarp marker stretched to its edge): those corners are
    /// squared, so the pieces read as one.</summary>
    public interface IDockHangs
    {
        bool Hangs { get; }
        bool Carries { get; }
        /// <summary>The list of this box's that hangs under another box now, or null.</summary>
        Border Hung { get; }
        /// <summary>How much of the box's height is a list that scrolls: it gives way when the box has no room (px).</summary>
        double Gives { get; }
        /// <summary>The box it hangs from was moved: it goes to its place there at once.</summary>
        void Follow();
    }

    public enum DockSide { Top, Bottom, Left, Right }

    /// <summary>
    /// Assembles floating boxes into one: drag one against a side of another and it joins there, after
    /// which the group moves and scales as one. A right-click on a joined box takes the group apart.
    ///
    /// A join is "child sits on that side of parent" (config <c>PanelLinks</c>, "child&gt;parent:Side").
    /// A box with no parent is its group's root and keeps its own placement; every other box is put
    /// beside its parent on each poll, so a box whose content changes size keeps the group tight.
    /// Stacked boxes take the wider one's width and boxes side by side the taller one's height, where
    /// both agree to (<see cref="IDockPanel.DockStretches"/>); the corners on a seam are squared and the
    /// two borders share one line. UI thread only.
    /// </summary>
    public static partial class PanelDock
    {
        private sealed class Link { public string Parent; public DockSide Side; }

        private const double Reach = 26;          // how near two sides must be to offer a join
        private const double Radius = 7;          // the boxes' own corner radius
        private static readonly Color Spark = Color.FromRgb(0x7F, 0xE3, 0xFF);

        private static readonly List<IDockPanel> Panels = new List<IDockPanel>();
        private static readonly Dictionary<string, Link> Links = new Dictionary<string, Link>();
        private static PluginConfig _config;
        private static bool _widthsStale = true;

        // The join on offer while a box is being dragged.
        private static IDockPanel _offerTo;
        private static IDockPanel _offerFrom;     // the box of the dragged group that would meet it
        private static DockSide _offerSide;
        private static Rectangle _barA, _barB;
        private static Border _ghost;

        public static void Init(PluginConfig config)
        {
            _config = config;
            PanelFrame.Apart = Apart;
            Links.Clear();
            foreach (string s in config.PanelLinks ?? new List<string>())
            {
                int gt = s.IndexOf('>'), colon = s.IndexOf(':');
                DockSide side;
                if (gt <= 0 || colon <= gt + 1 || !Enum.TryParse(s.Substring(colon + 1), out side)) continue;
                Links[s.Substring(0, gt)] = new Link { Parent = s.Substring(gt + 1, colon - gt - 1), Side = side };
            }
        }

        // While a box is dragged it and its group are one piece and everything else is another, touching or not:
        // they become one when it is dropped there.
        private static bool Apart(Border a, Border b)
        {
            if (_dragged == null) return false;
            var pa = Panels.Find(p => p.DockRoot == a); var pb = Panels.Find(p => p.DockRoot == b);
            if (pa == null || pb == null) return false;
            var held = GroupOf(_dragged);
            return held.Contains(pa) != held.Contains(pb);
        }

        private static bool Enabled => _config != null && _config.AssemblePanels;

        public static void Register(IDockPanel panel)
        {
            Panels.RemoveAll(p => p.DockId == panel.DockId);
            Panels.Add(panel);
            // Our boxes lie over the game's own things and over what we pin to them (the icons by the
            // portraits), whatever order they were first shown in.
            Panel.SetZIndex(panel.DockRoot, 500);
            panel.DockRoot.MouseMove += (s, e) => Hover(panel);
            panel.DockRoot.MouseRightButtonUp += (s, e) =>
            {
                var group = GroupOf(panel);
                var items = new List<KeyValuePair<string, Action>>();
                // This box out of its group first; the whole group apart only where that is something else (three or more).
                if (Enabled && group.Count >= 2) items.Add(new KeyValuePair<string, Action>(Strings.T("dock.takeOut"), () => TakeOut(panel)));
                if (Enabled && group.Count >= 3) items.Add(new KeyValuePair<string, Action>(Strings.T("dock.takeApart"), () => TakeApart(panel)));
                // The boxes' own choices after those, so the first ones are the same on every box (owner, 2026-12-22: "Start
                // new session" on top was one misclick from ending a session).
                foreach (var q in group) if (Shown(q) && q is IDockMenu) items.AddRange(((IDockMenu)q).DockMenu());
                items.Add(HudContextMenu.SettingsItem(panel.DockId));
                e.Handled = true;
                HudContextMenu.ShowMenu(items);
            };
        }

        /// <summary>A setting or a size changed: stacked widths are worked out afresh, and joined boxes
        /// that no longer fit each other are sized to fit again.</summary>
        public static void Invalidate() { _widthsStale = true; _fitRounds = 3; }

        // Fitting is a standing rule, not only something a drop does: a join saved earlier can meet
        // boxes whose sizes have since gone their own ways (a setting that changes a box's content, an
        // imported layout, a box that was sized while its neighbour was not on screen). So whenever
        // the widths are worked out afresh, or another set of boxes is on screen, two joined boxes
        // more than 3% apart get one sized to the other (see _fitAnchor for which). At most three
        // rounds each time: a box's width does not follow its size exactly. All of it in one poll, so
        // no box is ever drawn at a size on the way to its own.
        private static int _fitRounds = 3;
        private static string _shownSet = "";

        // Which box a fit sizes the other one to. The box whose content changed keeps its size and its
        // partner follows it, up OR down: turning the sidebar's MMR on widens it and the types box above
        // grows to match; turning it off shrinks the types box back. A box "changed" when its natural
        // size moved while its scale did not. With no such change (start, an imported layout) the
        // parent leads. Sizing only the smaller box up used to ratchet: a box that was briefly narrow
        // grew, and nothing ever brought it back.
        private static readonly Dictionary<string, double[]> _natural = new Dictionary<string, double[]>();   // id → scale, width, height
        private static string _fitAnchor;

        private static bool ContentChanged(IDockPanel p, bool stacked)
        {
            double[] last;
            if (!_natural.TryGetValue(p.DockId, out last)) return false;
            if (Math.Abs(last[0] - p.DockScale) > 1e-6) return false;            // resized, not changed
            double was = stacked ? last[1] : last[2], now = p.DockLength(stacked);
            return was > 0 && Math.Abs(now - was) / was > 0.01;
        }

        private static void RememberNatural(IDockPanel p) =>
            _natural[p.DockId] = new[] { p.DockScale, p.DockLength(true), p.DockLength(false) };

        // A join's shared dimension: the width of two stacked boxes, the height of two side by side.
        private static bool Stacked(DockSide s) => s == DockSide.Top || s == DockSide.Bottom;
        // Two joined boxes that agree to share a width (stacked) or a height are brought to it by
        // stretching the smaller one (its text unchanged) and, under "Scale" only, by sizing it up first.
        private static bool Fits(IDockPanel a, IDockPanel b, bool stacked) =>
            _config != null && _config.AssembleFit != "None" && a.DockStretches(stacked) && b.DockStretches(stacked);
        private static bool Scales => _config != null && _config.AssembleFit == "Scale";
        // A box's size across a join. Not what FillGaps added to close a gap: that is no part of a fit.
        private static double Across(FrameworkElement r, bool stacked) => stacked ? OwnSize(r).Width : OwnSize(r).Height;
        private static double MinAcross(FrameworkElement r, bool stacked) => stacked ? r.MinWidth : r.MinHeight;
        private static void SetMinAcross(FrameworkElement r, bool stacked, double v) { if (stacked) r.MinWidth = v; else r.MinHeight = v; }
        private static void Unstretch(FrameworkElement r)
        {
            if (r.MinWidth != 0) r.MinWidth = 0; if (r.MinHeight != 0) r.MinHeight = 0;
            if (!double.IsNaN(r.Width)) r.Width = double.NaN; if (!double.IsNaN(r.Height)) r.Height = double.NaN;      // a gap it was filling (FillGaps)
        }

        private static IDockPanel Find(string id) => Panels.FirstOrDefault(p => p.DockId == id);
        /// <summary>A box by its id; null when there is none.</summary>
        internal static Border BoxOf(string id) => Find(id)?.DockRoot;

        private static bool Shown(IDockPanel p) => p != null && p.DockRoot.Visibility == Visibility.Visible && p.DockRoot.ActualHeight > 0;
        // Takes its room in the group, drawn or not. A box that is switched on but has nothing to show
        // yet (the sidebar and the lobby types on the Battlegrounds menu) is laid out but not drawn
        // (Hidden), so the boxes joined to it sit where they do in a match. A box switched off is
        // Collapsed: it takes no room and its group closes up.
        private static bool Present(IDockPanel p) => p != null && p.DockRoot.Visibility != Visibility.Collapsed && p.DockRoot.ActualHeight > 0;

        /// <summary>Test aid (scene.trigger beside the exe): "menu" plays the Battlegrounds menu, "start" the
        /// first moments of a match (no players and no types read yet), null the game as it is. Only what
        /// the dock's boxes read is played; the game itself is not touched.</summary>
        public static string TestScene;
        public static bool TestInMatch(bool real) => TestScene == "menu" ? false : TestScene == "start" ? true : real;

        // ── How big a box may be made by hand (owner, 2026-12-02: the session box could be scaled off the
        // screen, and one shrunk too far could be lost). A drag of a resize arrow never makes the box, or its
        // whole assembled group, larger than 95% of the game window either way, nor a box smaller than 30%
        // of its standard size there. Saved sizes are never changed by this: only a drag is held back.
        public const double MaxScreenShare = 0.95, MinStandardShare = 0.3;

        /// <summary>30% of a standard size given for a 1080-high game, on the game window there is now.</summary>
        public static double StandardShare(double standardAt1080)
        {
            var c = HostServices.Overlay?.Canvas;
            double h = CanvasReady && c != null ? c.ActualHeight : 1080;
            return MinStandardShare * standardAt1080 * h / 1080.0;
        }

        /// <summary>The size a resize drag may give: <paramref name="wanted"/>, kept from making <paramref name="box"/>
        /// (the box or group as it is at <paramref name="before"/>) larger than the game window allows, and
        /// from going under <paramref name="floor"/> (a box already under it is not shrunk further).</summary>
        /// <paramref name="self"/>, when given, is the box being resized: the others of its group scale with it
        /// (<see cref="Scaled"/>), so it goes no further than every one of them can follow.
        public static double Resize(double before, double wanted, double floor, Rect box, IDockPanel self = null)
        {
            if (before <= 0) return wanted;
            double r = wanted / before;
            var c = HostServices.Overlay?.Canvas;
            if (r > 1 && CanvasReady && c != null && box.Width > 0 && box.Height > 0)
                r = Math.Min(r, Math.Max(1, Math.Min(MaxScreenShare * c.ActualWidth / box.Width, MaxScreenShare * c.ActualHeight / box.Height)));
            // Every box that takes its room in the group, drawn or not: the fit sizes to a box that is on but empty
            // (the sidebar on the Battlegrounds menu) too.
            if (self != null && Enabled) r = FollowLimit(GroupOf(self).Where(Present), r, self);
            if (self != null && Enabled && _held != self && Placed(self))
            {
                _held = self; _heldMoved = false;
                _heldAt = new Point(Canvas.GetLeft(self.DockRoot), Canvas.GetTop(self.DockRoot));
                Outlines();                                   // from the first step of the drag, not the next poll
            }
            double next = before * r;
            return next < floor ? Math.Min(before, floor) : next;
        }

        // How far boxes scaled together may go: each one only within its own floor and ceiling. A box past
        // one stays at it (its setter clamps), the fit then pulls the others back to its size on the next
        // layout, and a drag fought that ten times a second: the boxes jumped (owner, 2026-12-10). A box
        // already beyond a limit is not pushed further past it.
        // The box a resize drag is on (by its own arrow) and where its top-left corner was when the drag began.
        private static IDockPanel _held;
        private static Point _heldAt;
        private static bool _heldMoved;

        // A box resized by its own arrow keeps its top-left corner, as a box on its own does: the group moves
        // around it. Otherwise it was pushed along by its neighbours' new sizes (the session box below the
        // sidebar slid down as the sidebar grew, even with the sidebar not drawn: owner, 2026-12-10). Only
        // the root has a place of its own: the group is moved by it, saved once the button is let go.
        private static void HoldResized()
        {
            var p = _held;
            if (p == null) return;
            var root = RootOf(p);
            if (root != p && Placed(p) && Placed(root))
            {
                double dx = _heldAt.X - Canvas.GetLeft(p.DockRoot), dy = _heldAt.Y - Canvas.GetTop(p.DockRoot);
                if (Math.Abs(dx) + Math.Abs(dy) >= 0.5)
                {
                    foreach (var q in GroupOf(root))
                    {
                        if (q == root || !Placed(q)) continue;
                        Canvas.SetLeft(q.DockRoot, Canvas.GetLeft(q.DockRoot) + dx);
                        Canvas.SetTop(q.DockRoot, Canvas.GetTop(q.DockRoot) + dy);
                    }
                    MoveTo(root, Canvas.GetLeft(root.DockRoot) + dx, Canvas.GetTop(root.DockRoot) + dy, false);
                    _heldMoved = true;
                }
            }
            if ((GetAsyncKeyState(0x01) & 0x8000) != 0) return;
            if (_heldMoved && root != p && Placed(root)) MoveTo(root, Canvas.GetLeft(root.DockRoot), Canvas.GetTop(root.DockRoot), true);
            _held = null;
        }

        // While a box is resized by its own arrow or dragged, the boxes of its group that are on but not drawn
        // (the sidebar and the lobby types on the Battlegrounds menu) show where they are: they scale and move
        // with it, and without them the group's moves made no sense (owner, 2026-12-10).
        private static readonly Dictionary<IDockPanel, Rectangle> _outlines = new Dictionary<IDockPanel, Rectangle>();
        private static IDockPanel _dragged;          // the box a move drag is on, until it is dropped
        private static void Outlines()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (_dragged != null && (GetAsyncKeyState(0x01) & 0x8000) == 0) _dragged = null;   // a drop that never reached us
            var on = _held ?? _dragged;
            var want = on == null || canvas == null ? new List<IDockPanel>()
                : GroupOf(on).Where(q => q != on && Present(q) && !Shown(q) && Placed(q)).ToList();
            foreach (var gone in _outlines.Keys.Where(q => !want.Contains(q)).ToList())
            {
                (_outlines[gone].Parent as Panel)?.Children.Remove(_outlines[gone]);
                _outlines.Remove(gone);
            }
            foreach (var q in want)
            {
                Rectangle r;
                if (!_outlines.TryGetValue(q, out r))
                {
                    r = new Rectangle
                    {
                        Stroke = new SolidColorBrush(Spark), StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 3 },
                        Fill = new SolidColorBrush(Color.FromArgb(0x18, Spark.R, Spark.G, Spark.B)),
                        RadiusX = Radius, RadiusY = Radius, IsHitTestVisible = false
                    };
                    Panel.SetZIndex(r, 499);                 // under the boxes themselves (500)
                    canvas.Children.Add(r);
                    _outlines[q] = r;
                }
                Put(r, Canvas.GetLeft(q.DockRoot), Canvas.GetTop(q.DockRoot), q.DockRoot.ActualWidth, q.DockRoot.ActualHeight);
            }
        }

        private static double FollowLimit(IEnumerable<IDockPanel> boxes, double r, IDockPanel except = null)
        {
            foreach (var q in boxes)
            {
                if (q == except || q.DockScale <= 0) continue;
                if (r > 1) r = Math.Min(r, Math.Max(1, q.DockScaleCeiling / q.DockScale));
                else if (r < 1) r = Math.Max(r, Math.Min(1, q.DockScaleFloor / q.DockScale));
            }
            return r;
        }

        /// <summary>The box, or its whole assembled group, on the canvas, without what of it scrolls: what a resize is
        /// measured by.</summary>
        public static Rect BoxOf(IDockPanel p)
        {
            try { return Firm(Enabled && Grouped(p) ? GroupOf(p).Where(Shown) : new[] { p }); }
            catch { return Rect.Empty; }
        }
        // An open list takes what room there is and scrolls the rest. Counted in full it held the whole group back:
        // the turn counter and the Timewarp box with its list open could hardly be made larger (owner, 2026-12-15).
        private static Rect Firm(IEnumerable<IDockPanel> boxes)
        {
            Rect all = Rect.Empty;
            foreach (var p in boxes)
            {
                var r = new Rect(Canvas.GetLeft(p.DockRoot), Canvas.GetTop(p.DockRoot), p.DockRoot.ActualWidth, p.DockRoot.ActualHeight);
                r.Height = Math.Max(0, r.Height - ((p as IDockHangs)?.Gives ?? 0));
                all.Union(r);
            }
            return all;
        }

        // The game's gear and our search and bell buttons stand in the bottom right corner: a list that drops down ends
        // above them, with its frame (owner, 2026-12-15).
        private const double Corner = 108;         // px on a 1080-high game: the buttons and a little air
        /// <summary>How far down a list may go that starts at <paramref name="top"/> (canvas px); to the game's bottom only where
        /// there would be less than <paramref name="least"/> of it otherwise.</summary>
        public static double ListBottom(Border list, double top, double least)
        {
            double h = HostServices.Overlay?.Canvas?.ActualHeight ?? 1080;
            double above = h * (1 - Corner / 1080) - PanelFrame.ReachOf(list);
            return above - top >= least ? above : h * 0.985;
        }

        /// <summary>The overlay canvas is the game window's (not the 10x10 parking window the standalone
        /// keeps while Hearthstone is closed): a box may be laid out, and a size settled, against it.</summary>
        public static bool CanvasReady
        {
            get
            {
                var c = HostServices.Overlay?.Canvas;
                return c != null && c.ActualWidth >= 640 && c.ActualHeight >= 360;
            }
        }
        private static bool Placed(IDockPanel p) => p != null && !double.IsNaN(Canvas.GetLeft(p.DockRoot)) && !double.IsNaN(Canvas.GetTop(p.DockRoot));

        // The one way the dock moves a box. A box that has not been on screen in this run (the others of
        // its group can be: the session box shows on the Battlegrounds menu, the rest only in a match)
        // has no place on the canvas yet, and arithmetic on that gives NaN: such a move is dropped, or
        // the NaN would be saved as the box's place and the box could never be dragged again.
        private static void MoveTo(IDockPanel p, double left, double top, bool save)
        {
            if (p == null || double.IsNaN(left) || double.IsNaN(top) || double.IsInfinity(left) || double.IsInfinity(top)) return;
            p.DockMoveTo(left, top, save);
        }

        private static IDockPanel ParentOf(IDockPanel p)
        {
            Link l;
            return Links.TryGetValue(p.DockId, out l) ? Find(l.Parent) : null;
        }

        /// <summary>The box is put in place by its group, not by its own saved placement.</summary>
        public static bool Holds(IDockPanel p) => Enabled && Placed(ParentOf(p));

        private static IDockPanel RootOf(IDockPanel p)
        {
            for (int guard = 0; guard < 8; guard++)
            {
                var up = Enabled ? ParentOf(p) : null;
                if (up == null) return p;
                p = up;
            }
            return p;
        }

        private static List<IDockPanel> GroupOf(IDockPanel p)
        {
            var root = RootOf(p);
            return Panels.Where(x => RootOf(x) == root).ToList();
        }

        private static Rect RectOf(IDockPanel p)
        {
            var r = p.DockRoot;
            bool present = Present(p);
            return new Rect(Canvas.GetLeft(r), Canvas.GetTop(r), present ? r.ActualWidth : 0, present ? r.ActualHeight : 0);
        }

        // Where a child goes beside its parent: flush, the two borders on one line.
        private static Point Beside(Rect parent, Size child, DockSide side)
        {
            switch (side)
            {
                case DockSide.Top: return new Point(parent.Left, parent.Top - child.Height + (parent.Height > 0 ? 1 : 0));
                case DockSide.Bottom: return new Point(parent.Left, parent.Bottom - (parent.Height > 0 ? 1 : 0));
                case DockSide.Left: return new Point(parent.Left - child.Width + (parent.Width > 0 ? 1 : 0), parent.Top);
                default: return new Point(parent.Right - (parent.Width > 0 ? 1 : 0), parent.Top);
            }
        }

        /// <summary>About every 100 ms, after the boxes' own polls: children beside their parents,
        /// seams squared, stacked widths matched.</summary>
        public static void Layout()
        {
            try
            {
                if (Panels.Count == 0) return;
                if (!Enabled) { Decorate(false); return; }
                if (_sizing != null)
                {
                    // Being resized as one picture: hands off. Unless the button's release never reached
                    // us (the game lost focus mid-drag): then the resize ends here.
                    if ((GetAsyncKeyState(0x01) & 0x8000) != 0) return;
                    EndSize(true);
                }
                var canvas = HostServices.Overlay?.Canvas;
                if (canvas == null) return;
                // Nothing is fitted, kept inside or saved against a canvas whose size is still changing
                // (the game's window coming up, or being dragged to a size): places and widths are kept
                // as fractions of the canvas, and one taken from a passing size is wrong for good. Seen on
                // the owner's PC 2026-11-28: the sidebar's width fraction saved as 0.88 of a ~300 px canvas.
                if (canvas.ActualWidth != _canvasW || canvas.ActualHeight != _canvasH)
                {
                    _canvasW = canvas.ActualWidth; _canvasH = canvas.ActualHeight; _canvasSince = DateTime.UtcNow;
                }
                if ((DateTime.UtcNow - _canvasSince).TotalSeconds < 1.5) return;
                canvas.UpdateLayout();                        // a box shown or rebuilt a moment ago has its size now
                string shownSet = string.Join(",", Panels.Where(Present).Select(p => p.DockId));
                if (shownSet != _shownSet) { _shownSet = shownSet; Invalidate(); }
                if (_widthsStale)
                {
                    _widthsStale = false;
                    foreach (var p in Panels) Unstretch(p.DockRoot);
                    canvas.UpdateLayout();
                    while (Fit())
                    {
                        canvas.UpdateLayout();                // measured again at the new size
                        if (--_fitRounds <= 0) break;
                    }
                }
                for (int pass = 0; pass < 2; pass++)          // a child of a child follows on the second pass
                {
                    if (EvenOut()) canvas.UpdateLayout();
                    PlaceChildren();
                }
                // A box the gaps pass made taller or wider moves the boxes joined to it at once, not a poll later.
                if (FillGaps()) { canvas.UpdateLayout(); PlaceChildren(); PlaceChildren(); }
                HoldResized();
                KeepInside();
                FollowHung();
                Outlines();
                Decorate(true);
            }
            catch (Exception ex)
            {
                if (_failed) return;
                _failed = true;             // once: this runs ten times a second
                try { Log?.Invoke("[dock] layout: " + ex); } catch { }
            }
        }
        // The lists that hang from a box of the dock, put where that box is now.
        private static void FollowHung() { foreach (var p in Panels) (p as IDockHangs)?.Follow(); }

        // Every child beside its parent, flush.
        private static void PlaceChildren()
        {
            foreach (var p in Panels)
            {
                Link l;
                if (!Links.TryGetValue(p.DockId, out l)) continue;
                var parent = Find(l.Parent);
                if (!Placed(parent) || !Present(p)) continue;
                var at = Beside(RectOf(parent), new Size(p.DockRoot.ActualWidth, p.DockRoot.ActualHeight), l.Side);
                // "Not within 0.4 of it", so that a box never placed before (NaN) is placed too: the
                // plain "further than 0.4" is false for NaN, and such a box sat at the screen's corner.
                if (!(Math.Abs(Canvas.GetLeft(p.DockRoot) - at.X) <= 0.4)) Canvas.SetLeft(p.DockRoot, at.X);
                if (!(Math.Abs(Canvas.GetTop(p.DockRoot) - at.Y) <= 0.4)) Canvas.SetTop(p.DockRoot, at.Y);
            }
        }

        private static bool _failed;
        private static string _keptKey;
        private static double _canvasW, _canvasH;
        private static DateTime _canvasSince;
        public static Action<string> Log;

        // The joins on screen whose two boxes are sized to each other: child, parent, and whether they
        // share a width (stacked) or a height.
        private static void Pairs(Action<IDockPanel, IDockPanel, bool> each)
        {
            foreach (var p in Panels)
            {
                Link l;
                if (!Links.TryGetValue(p.DockId, out l)) continue;
                var parent = Find(l.Parent);
                if (Placed(parent) && Present(p) && Present(parent) && Fits(p, parent, Stacked(l.Side))) each(p, parent, Stacked(l.Side));
            }
        }

        // One round, with every box at its own size (nothing stretched): where a pair is clearly apart
        // one box of it is sized. False = every pair fits.
        private static bool Fit()
        {
            if (!Scales) return false;
            bool sized = false;
            Pairs((p, parent, stacked) =>
            {
                if (sized) return;
                double mine = p.DockLength(stacked), its = parent.DockLength(stacked);
                double most = Math.Max(mine, its), least = Math.Min(mine, its);
                bool mineChanged = ContentChanged(p, stacked), itsChanged = ContentChanged(parent, stacked);
                if (mineChanged != itsChanged) _fitAnchor = mineChanged ? p.DockId : parent.DockId;
                else if (least > 0 && most / least <= 1.03) _fitAnchor = null;   // fitted: the change that led is done
                RememberNatural(p); RememberNatural(parent);
                if (least <= 0 || most / least <= 1.03) return;
                var lead = _fitAnchor == p.DockId ? p : parent;
                var follow = lead == p ? parent : p;
                double from = follow.DockLength(stacked), to = lead.DockLength(stacked);
                double was = follow.DockScale, want = was * to / from;
                follow.DockScale = want;
                // A box at the end of its size range can't follow: the other one is sized to it next round.
                if (Math.Abs(follow.DockScale - want) > want * 0.01) _fitAnchor = follow.DockId;
                try
                {
                    Log?.Invoke(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "[dock] fit {0} to {1} ({2}): {3:0} vs {4:0} px, scale {5:0.###} -> {6:0.###}, round {7}",
                        follow.DockId, lead.DockId, stacked ? "width" : "height", from, to, was, follow.DockScale, 4 - _fitRounds));
                }
                catch { }
                _natural.Remove(follow.DockId);   // measured afresh at its new scale, never read as a content change
                sized = true;
            });
            return sized;
        }

        // What little is left between the two boxes of a pair is evened out by stretching the smaller.
        private static bool EvenOut()
        {
            bool any = false;
            Pairs((p, parent, stacked) =>
            {
                double most = Math.Max(Across(p.DockRoot, stacked), Across(parent.DockRoot, stacked));
                foreach (var r in new[] { parent.DockRoot, p.DockRoot })
                    if (Math.Abs(MinAcross(r, stacked) - most) > 0.5 && Across(r, stacked) < most - 0.5) { SetMinAcross(r, stacked, most); any = true; }
            });
            return any;
        }

        // ── Narrow gaps inside a group are closed ───────────────────────────────────────────────
        //
        // Boxes of different sizes leave slots between them: a short box beside a taller one with a third
        // under both, or a narrow box between two wider ones. A slot shows the game through a group that
        // otherwise reads as one panel, and makes its outline a shape nothing can be laid against. So a box
        // stretches (its content unchanged) over a slot no wider than GapFill:
        //   - down, or to the right, to the nearest box of its group that faces it across the slot;
        //   - along a channel between the two boxes it lies between, as far as the shorter of them goes
        //     (or to the next box in the channel).
        // Boxes are anchored by their top left corners, so a box only ever grows down and to the right.
        // The stretch is the box's Width / Height (EvenOut's is MinWidth / MinHeight), and never part of a
        // fit or of a saved size.
        private const double GapFill = 44;         // px on a 1080-high game
        private static readonly HashSet<string> _noFillAcross = new HashSet<string>();     // roots that are placed by their right edge: widening one would move its group

        /// <summary>How high a box is by itself, whatever it is stretched to: its content with its padding and border.</summary>
        public static double OwnHeight(Border r)
        {
            var child = r?.Child as FrameworkElement;
            if (child == null || r.Visibility != Visibility.Visible) return 0;
            return child.DesiredSize.Height + r.Padding.Top + r.Padding.Bottom + r.BorderThickness.Top + r.BorderThickness.Bottom;
        }

        // The size the box has by itself (with EvenOut's stretch, without a filled gap).
        private static Size OwnSize(FrameworkElement r)
        {
            var b = r as Border; var child = b?.Child as FrameworkElement;
            if (b == null || child == null || (double.IsNaN(r.Width) && double.IsNaN(r.Height))) return new Size(r.ActualWidth, r.ActualHeight);
            double w = child.DesiredSize.Width + b.Padding.Left + b.Padding.Right + b.BorderThickness.Left + b.BorderThickness.Right;
            double h = child.DesiredSize.Height + b.Padding.Top + b.Padding.Bottom + b.BorderThickness.Top + b.BorderThickness.Bottom;
            return new Size(double.IsNaN(r.Width) ? r.ActualWidth : Math.Max(w, r.MinWidth), double.IsNaN(r.Height) ? r.ActualHeight : Math.Max(h, r.MinHeight));
        }

        private static bool FillGaps()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) return false;
            double limit = GapFill * Math.Max(0.6, Math.Min(2.0, canvas.ActualHeight / 1080.0));
            var shown = Panels.Where(p => Shown(p) && Placed(p)).ToList();
            var own = shown.ToDictionary(p => p, p => { var z = OwnSize(p.DockRoot); return new Rect(Canvas.GetLeft(p.DockRoot), Canvas.GetTop(p.DockRoot), z.Width, z.Height); });
            bool changed = false;
            foreach (var p in shown)
            {
                var r = own[p];
                var mates = shown.Where(q => q != p && RootOf(q) == RootOf(p)).Select(q => own[q]).ToList();
                double right = r.Right, bottom = r.Bottom;
                // Down / right to the nearest box that faces this one across a slot.
                // (A box already standing against that side is the nearest: then nothing is stretched.)
                double nearY = double.PositiveInfinity, nearX = double.PositiveInfinity;
                foreach (var o in mates)
                {
                    double gapY = o.Top - r.Bottom, gapX = o.Left - r.Right;
                    if (gapY > -3 && Math.Min(r.Right, o.Right) - Math.Max(r.Left, o.Left) > 2) nearY = Math.Min(nearY, gapY);
                    if (gapX > -3 && Math.Min(r.Bottom, o.Bottom) - Math.Max(r.Top, o.Top) > 2) nearX = Math.Min(nearX, gapX);
                }
                if (nearY > 0.5 && nearY <= limit) bottom = r.Bottom + nearY + 1;
                if (nearX > 0.5 && nearX <= limit) right = r.Right + nearX + 1;
                // Along a channel: boxes against two opposite sides both go on past this one's end.
                if (right <= r.Right && r.Height <= limit)
                {
                    double above = double.NaN, below = double.NaN, stop = double.PositiveInfinity;
                    foreach (var o in mates)
                    {
                        bool beside = Math.Min(r.Right, o.Right) - Math.Max(r.Left, o.Left) > 2;
                        if (beside && Math.Abs(o.Bottom - r.Top) <= 2.5 && o.Right > r.Right + 2) above = o.Right;
                        if (beside && Math.Abs(o.Top - r.Bottom) <= 2.5 && o.Right > r.Right + 2) below = o.Right;
                        if (o.Left >= r.Right - 1.5 && Math.Min(r.Bottom, o.Bottom) - Math.Max(r.Top, o.Top) > 2) stop = Math.Min(stop, o.Left + 1);
                    }
                    if (!double.IsNaN(above) && !double.IsNaN(below)) right = Math.Max(r.Right, Math.Min(stop, Math.Min(above, below)));
                }
                if (bottom <= r.Bottom && r.Width <= limit)
                {
                    double left = double.NaN, rightOf = double.NaN, stop = double.PositiveInfinity;
                    foreach (var o in mates)
                    {
                        bool beside = Math.Min(r.Bottom, o.Bottom) - Math.Max(r.Top, o.Top) > 2;
                        if (beside && Math.Abs(o.Right - r.Left) <= 2.5 && o.Bottom > r.Bottom + 2) left = o.Bottom;
                        if (beside && Math.Abs(o.Left - r.Right) <= 2.5 && o.Bottom > r.Bottom + 2) rightOf = o.Bottom;
                        if (o.Top >= r.Bottom - 1.5 && Math.Min(r.Right, o.Right) - Math.Max(r.Left, o.Left) > 2) stop = Math.Min(stop, o.Top + 1);
                    }
                    if (!double.IsNaN(left) && !double.IsNaN(rightOf)) bottom = Math.Max(r.Bottom, Math.Min(stop, Math.Min(left, rightOf)));
                }
                // Beside a box a little taller (joined top to top) this one reaches as low: a row has one bottom edge, with no
                // step of a few pixels in it for a frame to turn round (owner, 2026-12-15).
                // Beside one much taller, only with a box hanging under both: this one reaches as low, so
                // the box under them hangs below the two and never lies over the taller one's foot (owner, 2026-12-14:
                // joined boxes never overlap). The turn counter beside the Timewarp marker, the quick card bar under both.
                foreach (var o in mates)
                {
                    bool side = (Math.Abs(o.Left - r.Right) <= 2.5 || Math.Abs(o.Right - r.Left) <= 2.5) && Math.Abs(o.Top - r.Top) <= 2.5;
                    if (!side || o.Bottom <= bottom + 0.5) continue;
                    bool under = mates.Any(u => u.Top >= r.Bottom - 3 && u.Top < o.Bottom - 0.5
                        && Math.Min(u.Right, r.Right) - Math.Max(u.Left, r.Left) > 2 && Math.Min(u.Right, o.Right) - Math.Max(u.Left, o.Left) > 2);
                    if (under || o.Bottom - r.Bottom <= LevelOff) bottom = o.Bottom;
                }
                double wantW = right > r.Right + 0.5 && !_noFillAcross.Contains(p.DockId) ? right - r.Left : double.NaN;
                double wantH = bottom > r.Bottom + 0.5 ? bottom - r.Top : double.NaN;
                var root = p.DockRoot;
                if (!Same(root.Width, wantW))
                {
                    double was = Canvas.GetLeft(root);
                    root.Width = wantW; changed = true;
                    if (!double.IsNaN(wantW) && RootOf(p) == p)
                    {
                        // A root that keeps its right edge in place would walk its whole group to the left.
                        canvas.UpdateLayout();
                        if (Math.Abs(Canvas.GetLeft(root) - was) > 0.5) { _noFillAcross.Add(p.DockId); root.Width = double.NaN; canvas.UpdateLayout(); }
                    }
                }
                if (!Same(root.Height, wantH)) { root.Height = wantH; changed = true; }
            }
            return changed;
        }
        private static bool Same(double a, double b) => double.IsNaN(a) ? double.IsNaN(b) : !double.IsNaN(b) && Math.Abs(a - b) <= 0.5;

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);

        // A box keeps itself on screen, but a group is moved by its root alone: without this, dragging
        // a group by a lower box could push the box above it off the top of the screen for good.
        private static void KeepInside()
        {
            var canvas = HostServices.Overlay?.Canvas;
            // Not against a window that is not really there (minimised, or still coming up).
            if (canvas == null || canvas.ActualWidth < 600 || canvas.ActualHeight < 400) return;
            foreach (var root in Panels)
            {
                if (RootOf(root) != root) continue;
                var group = GroupOf(root);
                if (group.Count < 2) continue;
                Rect b = Rect.Empty;
                foreach (var p in group) if (Present(p)) b.Union(RectOf(p));
                if (b.IsEmpty) continue;
                double dx = b.Left < 0 ? -b.Left : b.Right > canvas.ActualWidth ? Math.Max(-b.Left, canvas.ActualWidth - b.Right) : 0;
                double dy = b.Top < 0 ? -b.Top : b.Bottom > canvas.ActualHeight ? Math.Max(-b.Top, canvas.ActualHeight - b.Bottom) : 0;
                if (Math.Abs(dx) + Math.Abs(dy) < 0.5) continue;
                string key = root.DockId + (int)dx + "," + (int)dy + "@" + (int)canvas.ActualWidth + "x" + (int)canvas.ActualHeight;
                if (key != _keptKey)
                try
                {
                    _keptKey = key;        // said once per shift, not on every poll that repeats it
                    Log?.Invoke(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "[dock] keep inside: group of {0} at {1:0},{2:0} {3:0}x{4:0} on {5:0}x{6:0}, drawn {7:0},{8:0} away ({9})",
                        root.DockId, b.Left, b.Top, b.Width, b.Height, canvas.ActualWidth, canvas.ActualHeight, dx, dy,
                        string.Join(" ", group.Where(Present).Select(q => q.DockId + ":" + q.DockRoot.Visibility.ToString()[0] + (int)q.DockRoot.ActualWidth + "x" + (int)q.DockRoot.ActualHeight))));
                }
                catch { }
                // Only where the boxes are drawn. The root's saved place is the player's, set by a drag
                // alone: this used to store the shifted place too, as a fraction of whatever the canvas
                // was at that moment, and a canvas of a passing size (the game's window coming up) left
                // the whole group at the screen's corner for good.
                foreach (var p in group)
                {
                    if (!Placed(p)) continue;
                    Canvas.SetLeft(p.DockRoot, Canvas.GetLeft(p.DockRoot) + dx);
                    Canvas.SetTop(p.DockRoot, Canvas.GetTop(p.DockRoot) + dy);
                }
            }
        }

        // Square the corners that meet on a seam; everything else keeps the box's own rounding.
        private static void Decorate(bool joined)
        {
            foreach (var p in Panels)
            {
                bool tl = false, tr = false, bl = false, br = false;
                if (joined)
                    foreach (var q in Panels)
                    {
                        Link l;
                        // p as the child of a join, then p as the parent of one: the same seam from both ends.
                        foreach (bool asChild in new[] { true, false })
                        {
                            var child = asChild ? p : q;
                            if (!Links.TryGetValue(child.DockId, out l)) continue;
                            var parent = Find(l.Parent);
                            if (asChild ? parent != q : parent != p) continue;
                            if (!Shown(child) || !Shown(parent)) continue;
                            DockSide mine = asChild ? Opposite(l.Side) : l.Side;      // the side of p on the seam
                            // Boxes meet left edge to left edge (stacked) or top to top (side by side), so
                            // that corner of the seam is always shared; the far one only when this box is
                            // not the longer of the two along the seam.
                            var other = asChild ? parent : child;
                            bool across = p.DockRoot.ActualWidth <= other.DockRoot.ActualWidth + 1.5;
                            bool down = p.DockRoot.ActualHeight <= other.DockRoot.ActualHeight + 1.5;
                            if (mine == DockSide.Top) { tl = true; tr |= across; }
                            else if (mine == DockSide.Bottom) { bl = true; br |= across; }
                            else if (mine == DockSide.Left) { tl = true; bl |= down; }
                            else { tr = true; br |= down; }
                        }
                    }
                else Unstretch(p.DockRoot);
                if (p is IDockHangs && ((IDockHangs)p).Hangs) { bl = true; br = true; }
                if (p is IDockHangs && ((IDockHangs)p).Carries) { tl = true; tr = true; }
                var want = new CornerRadius(tl ? 0 : Radius, tr ? 0 : Radius, br ? 0 : Radius, bl ? 0 : Radius);
                if (p.DockRoot.CornerRadius != want) p.DockRoot.CornerRadius = want;
            }
        }

        private static DockSide Opposite(DockSide s) =>
            s == DockSide.Top ? DockSide.Bottom : s == DockSide.Bottom ? DockSide.Top : s == DockSide.Left ? DockSide.Right : DockSide.Left;

        // ── While a box is dragged ──────────────────────────────────────────────────────────────

        /// <summary>The box has just moved itself under the cursor.</summary>
        public static void Dragging(IDockPanel p)
        {
            try
            {
                if (!Enabled) return;
                _dragged = p;
                var root = RootOf(p);
                if (root != p)
                {
                    // Dragging any box of a group drags the group: the root goes by as much as this box
                    // is off the place its group gives it.
                    Link l = Links[p.DockId];
                    var parent = Find(l.Parent);
                    // Its group is not on the canvas yet: the box moves alone, by its own placement.
                    if (!Placed(parent) || !Placed(root)) return;
                    var want = Beside(RectOf(parent), new Size(p.DockRoot.ActualWidth, p.DockRoot.ActualHeight), l.Side);
                    double dx = Canvas.GetLeft(p.DockRoot) - want.X, dy = Canvas.GetTop(p.DockRoot) - want.Y;
                    MoveTo(root, Canvas.GetLeft(root.DockRoot) + dx, Canvas.GetTop(root.DockRoot) + dy, false);
                }
                // The group's other boxes and what hangs from them come along before anything is laid out: a frame drawn
                // with some of the boxes moved and some not was one of separate boxes, again at every step of the drag.
                for (int pass = 0; pass < 3; pass++) PlaceChildren();
                KeepInside();
                FollowHung();
                Layout();
                Offer(p);
                PanelFrame.SyncNow();                       // not when the mouse next rests: a drag leaves no idle moment
            }
            catch { }
        }

        // Is a side of any box of the dragged group near the facing side of a box outside it? The group
        // is one piece: whichever of its boxes is held, the one that reaches the other box joins it.
        private static void Offer(IDockPanel p)
        {
            IDockPanel best = null, bestFrom = null; DockSide bestSide = DockSide.Top; double bestGap = Reach;
            var mine = GroupOf(p);
            foreach (var from in mine)
            foreach (var q in Panels)
            {
                if (mine.Contains(q) || !Shown(q) || !Shown(from)) continue;
                var a = RectOf(from);
                var b = RectOf(q);
                double across = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);      // shared width
                double along = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);       // shared height
                var tries = new[]
                {
                    new KeyValuePair<DockSide, double>(DockSide.Bottom, across > 20 ? Math.Abs(a.Top - b.Bottom) : double.MaxValue),
                    new KeyValuePair<DockSide, double>(DockSide.Top, across > 20 ? Math.Abs(a.Bottom - b.Top) : double.MaxValue),
                    new KeyValuePair<DockSide, double>(DockSide.Right, along > 12 ? Math.Abs(a.Left - b.Right) : double.MaxValue),
                    new KeyValuePair<DockSide, double>(DockSide.Left, along > 12 ? Math.Abs(a.Right - b.Left) : double.MaxValue),
                };
                foreach (var t in tries)
                {
                    if (t.Value >= bestGap) continue;
                    // One box to a side, on both boxes that would meet.
                    if (Taken(q, t.Key) || Taken(from, Opposite(t.Key))) continue;
                    best = q; bestFrom = from; bestSide = t.Key; bestGap = t.Value;
                }
            }
            if (best != null && Stacked(bestSide)) { best = RowStart(best, bestSide); bestFrom = RowStart(bestFrom, Opposite(bestSide)); }
            if (best == _offerTo && bestFrom == _offerFrom && (best == null || bestSide == _offerSide)) { if (best != null) PlaceOffer(bestFrom); return; }
            _offerTo = best; _offerFrom = bestFrom; _offerSide = bestSide;
            if (best == null) HideOffer(); else PlaceOffer(bestFrom);
        }

        // Boxes side by side in one line are one edge: what is joined above or below them starts at the first of
        // them, not at the one that reaches a few pixels further (the Timewarp marker beside the turn counter).
        private static IDockPanel RowStart(IDockPanel box, DockSide side)
        {
            var group = GroupOf(box).Where(q => Shown(q) && Placed(q)).ToList();
            var at = box;
            for (int guard = 0; guard < 8; guard++)
            {
                var r = RectOf(at);
                var left = group.FirstOrDefault(q => q != at && Math.Abs(RectOf(q).Right - r.Left) <= 2.5 && Math.Abs(RectOf(q).Top - r.Top) <= 2.5
                    && Math.Abs(RectOf(q).Bottom - r.Bottom) <= LevelOff);
                if (left == null) break;
                at = left;
            }
            return Taken(at, side) ? box : at;
        }
        // Two boxes side by side whose heights differ by no more than this are one row (px on a 1080-high game).
        private static double LevelOff => 14 * Math.Max(0.6, Math.Min(2.0, (HostServices.Overlay?.Canvas?.ActualHeight ?? 1080) / 1080.0));

        // A box already has a neighbour on that side: a child joined there, or its own parent (a box
        // that sits below its parent has the parent on its top side).
        private static bool Taken(IDockPanel box, DockSide side)
        {
            if (Links.Any(kv => kv.Value.Parent == box.DockId && kv.Value.Side == side && Present(Find(kv.Key)))) return true;
            Link l;
            return Links.TryGetValue(box.DockId, out l) && Opposite(l.Side) == side && Present(Find(l.Parent));
        }

        // The two sides that will meet light up, and an outline shows the place (and the width) the
        // dragged box is about to take.
        private static void PlaceOffer(IDockPanel p)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || _offerTo == null) return;
            if (_barA == null)
            {
                _barA = Bar(); _barB = Bar();
                _ghost = new Border
                {
                    BorderBrush = new SolidColorBrush(Spark), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(Radius),
                    Background = new SolidColorBrush(Color.FromArgb(0x22, Spark.R, Spark.G, Spark.B)), IsHitTestVisible = false
                };
                foreach (UIElement el in new UIElement[] { _ghost, _barA, _barB }) { Panel.SetZIndex(el, 9000); canvas.Children.Add(el); }
                var pulse = new DoubleAnimation(0.45, 1, TimeSpan.FromMilliseconds(420)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
                _barA.BeginAnimation(UIElement.OpacityProperty, pulse);
                _barB.BeginAnimation(UIElement.OpacityProperty, pulse);
            }
            Rect a = RectOf(p), b = RectOf(_offerTo);
            bool stacked = Stacked(_offerSide), fits = Fits(p, _offerTo, stacked);
            var land = Beside(b, new Size(a.Width, a.Height), _offerSide);
            Put(_ghost, land.X, land.Y, fits && stacked ? Math.Max(a.Width, b.Width) : a.Width, fits && !stacked ? Math.Max(a.Height, b.Height) : a.Height);
            Edge(_barA, a, Opposite(_offerSide));
            Edge(_barB, b, _offerSide);
            foreach (UIElement el in new UIElement[] { _ghost, _barA, _barB }) el.Visibility = Visibility.Visible;
        }

        private static Rectangle Bar() => new Rectangle
        {
            Fill = new SolidColorBrush(Spark), RadiusX = 2, RadiusY = 2, IsHitTestVisible = false,
            Effect = new DropShadowEffect { Color = Spark, BlurRadius = 14, ShadowDepth = 0, Opacity = 1 }
        };

        private static void Edge(Rectangle bar, Rect r, DockSide side)
        {
            const double t = 3;
            if (side == DockSide.Top) Put(bar, r.Left, r.Top - t / 2, r.Width, t);
            else if (side == DockSide.Bottom) Put(bar, r.Left, r.Bottom - t / 2, r.Width, t);
            else if (side == DockSide.Left) Put(bar, r.Left - t / 2, r.Top, t, r.Height);
            else Put(bar, r.Right - t / 2, r.Top, t, r.Height);
        }

        private static void Put(FrameworkElement el, double x, double y, double w, double h)
        {
            Canvas.SetLeft(el, x); Canvas.SetTop(el, y); el.Width = Math.Max(0, w); el.Height = Math.Max(0, h);
        }

        private static void HideOffer()
        {
            if (_barA == null) return;
            foreach (UIElement el in new UIElement[] { _ghost, _barA, _barB }) el.Visibility = Visibility.Collapsed;
        }

        /// <summary>The drag ended: join on the offered side, or keep the group where it was let go.</summary>
        public static void Dropped(IDockPanel p)
        {
            try
            {
                if (!Enabled) return;
                _dragged = null; Outlines();
                var to = _offerTo; var side = _offerSide; var joiner = _offerFrom;
                _offerTo = null; _offerFrom = null; HideOffer();
                var root = RootOf(p);
                if (to != null && joiner != null)
                {
                    var from = RectOf(joiner);
                    Reroot(joiner);
                    Join(joiner, to, side);
                    Joined(joiner, to, side, from);
                    return;
                }
                if (root != p) MoveTo(root, Canvas.GetLeft(root.DockRoot), Canvas.GetTop(root.DockRoot), true);
            }
            catch { }
            finally { PanelFrame.Recheck(); }
        }

        /// <summary>Test aid: join two boxes as a drop would ("apart" as the side takes the group apart).</summary>
        public static void TestJoin(string child, string parent, string side)
        {
            var c = Find(child); var p = Find(parent);
            if (c == null) return;
            double ratio;
            if (parent == "size" && double.TryParse(side, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ratio))
            {
                // As the group's arrow would: the whole group to that many times its size.
                _sizing = GroupOf(c).Where(Shown).ToList(); _sizeBox = Bounds(_sizing); _sizeRatio = ratio;
                EndSize(true);
                return;
            }
            DockSide s;
            if (p == null || !Enum.TryParse(side, out s)) { TakeApart(c); return; }
            var from = RectOf(c);
            Join(c, p, s);
            Joined(c, p, s, from);
        }

        // A box has one parent, so the box of a group that joins another group must be its group's
        // root: the joins on the way up from it are turned around (child and parent change places, the
        // side becomes its opposite). Nothing moves: the same boxes meet on the same sides.
        private static void Reroot(IDockPanel p)
        {
            var up = new List<KeyValuePair<string, Link>>();
            string id = p.DockId;
            Link l;
            for (int guard = 0; guard < 8 && Links.TryGetValue(id, out l); guard++) { up.Add(new KeyValuePair<string, Link>(id, l)); id = l.Parent; }
            foreach (var kv in up) Links.Remove(kv.Key);
            foreach (var kv in up) Links[kv.Value.Parent] = new Link { Parent = kv.Key, Side = Opposite(kv.Value.Side) };
        }

        // Link the two, and where both fit each other bring the smaller side up to the larger one's
        // width (stacked) or height (side by side) by SIZE (its text and icons grow with it), so the
        // join reads as one panel; what little is left over (a box's width does not follow its size
        // exactly) is evened out by centring.
        private static void Join(IDockPanel child, IDockPanel parent, DockSide side)
        {
            var childSide = GroupOf(child); var parentSide = GroupOf(parent);
            Links[child.DockId] = new Link { Parent = parent.DockId, Side = side };
            Save();
            var canvas = HostServices.Overlay?.Canvas;
            bool stacked = Stacked(side);
            if (canvas != null && Shown(child) && Shown(parent)
                && !parentSide.Contains(child)           // two groups meeting, not a group re-linked within itself
                && Scales && Fits(child, parent, stacked))
            {
                foreach (var q in childSide.Concat(parentSide)) Unstretch(q.DockRoot);
                for (int pass = 0; pass < 3; pass++)
                {
                    canvas.UpdateLayout();
                    double wc = child.DockLength(stacked), wp = parent.DockLength(stacked);
                    if (wc <= 0 || wp <= 0) break;
                    double ratio = wc < wp ? wp / wc : wc / wp;
                    if (ratio < 1.01) break;
                    foreach (var q in wc < wp ? childSide : parentSide) q.DockScale = q.DockScale * ratio;
                }
                canvas.UpdateLayout();
            }
            _widthsStale = false;
            Layout();
        }

        /// <summary>One box of a group was scaled by <paramref name="ratio"/>: the others follow, and one
        /// that is not there yet (the sidebar before its first players) is fitted to this box when it comes,
        /// instead of undoing the size just given by hand.</summary>
        public static void Scaled(IDockPanel p, double ratio)
        {
            try
            {
                if (!Enabled || ratio <= 0 || Math.Abs(ratio - 1) < 0.0005) return;
                foreach (var q in GroupOf(p)) if (q != p) q.DockScale = q.DockScale * ratio;
                _fitAnchor = p.DockId;
                Invalidate();
                // A box resized by hand: the group is laid out (and the hidden boxes' outlines moved) with
                // each step of the drag, not on the next poll up to 100 ms later.
                if (_held == p) Layout();
            }
            catch { }
        }

        // One box leaves its group; the others stay joined. The first box that was joined to it takes its place (its join to
        // the box it sat on, or the group's root if it was that), and the others that were joined to it are joined to that
        // one, each on the side it was on: a row or a column closes up, a corner keeps its shape.
        private static void TakeOut(IDockPanel p)
        {
            try
            {
                var group = GroupOf(p);
                if (group.Count < 2) return;
                Link mine;
                Links.TryGetValue(p.DockId, out mine);
                string heir = null;
                foreach (string c in Panels.Select(q => q.DockId).Where(id => Links.ContainsKey(id) && Links[id].Parent == p.DockId).ToList())
                {
                    if (heir != null) { Links[c].Parent = heir; continue; }
                    heir = c;
                    if (mine != null) Links[c] = new Link { Parent = mine.Parent, Side = mine.Side }; else Links.Remove(c);
                }
                Links.Remove(p.DockId);
                Save();
                foreach (var q in group) Unstretch(q.DockRoot);
                if (Placed(p))
                {
                    // A step away from the box it leaves, so the parting shows.
                    var near = Find(mine != null ? mine.Parent : heir);
                    double x = Canvas.GetLeft(p.DockRoot), y = Canvas.GetTop(p.DockRoot);
                    if (Placed(near)) { var r = RectOf(near); x += Math.Sign(x - r.Left) * 10; y += Math.Sign(y - r.Top) * 10; }
                    MoveTo(p, x, y, true);
                    Nudge(p.DockRoot, 0.94);
                }
                Decorate(false);
                Invalidate();
                Layout();
            }
            catch (Exception ex) { try { Log?.Invoke("[dock] take out: " + ex); } catch { } }
        }

        private static void TakeApart(IDockPanel p)
        {
            try
            {
                var group = GroupOf(p);
                var root = RootOf(p);
                foreach (var q in group) Links.Remove(q.DockId);
                Save();
                // Each box keeps the spot it has, a step away from the seam so the parting shows.
                foreach (var q in group)
                {
                    if (!Placed(q)) continue;               // never on screen in this run: its saved place stands
                    double x = Canvas.GetLeft(q.DockRoot), y = Canvas.GetTop(q.DockRoot);
                    if (q != root && Placed(root))
                    {
                        var r = RectOf(root);
                        x += Math.Sign(x - r.Left) * 10; y += Math.Sign(y - r.Top) * 10;
                    }
                    Unstretch(q.DockRoot);
                    MoveTo(q, x, y, true);
                    Nudge(q.DockRoot, 0.94);
                }
                Decorate(false);
            }
            catch (Exception ex) { try { Log?.Invoke("[dock] take apart: " + ex); } catch { } }
        }

        private static void Save()
        {
            if (_config == null) return;
            _config.PanelLinks = Links.Select(kv => kv.Key + ">" + kv.Value.Parent + ":" + kv.Value.Side).ToList();
            try { _config.Save(); } catch { }
        }

        // ── The join, shown ────────────────────────────────────────────────────────────────────
        // The dropped box is pulled the last stretch into place, a line of light runs along the seam
        // from its middle to both ends, and sparks jump off it: the game's Magnetic, in our own drawing.

        private static void Joined(IDockPanel child, IDockPanel parent, DockSide side, Rect from)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) return;
            Rect now = RectOf(child), b = RectOf(parent);

            var pull = new TranslateTransform(from.Left - now.Left, from.Top - now.Top);
            child.DockRoot.RenderTransform = pull;
            var ease = new BackEase { Amplitude = 0.55, EasingMode = EasingMode.EaseOut };
            var back = TimeSpan.FromMilliseconds(260);
            pull.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, back) { EasingFunction = ease });
            var down = new DoubleAnimation(0, back) { EasingFunction = ease };
            down.Completed += (s, e) => PanelFrame.SyncNow();        // in its place: one frame with its neighbours
            pull.BeginAnimation(TranslateTransform.YProperty, down);
            Nudge(parent.DockRoot, 1.03);
            Tip(canvas, Bounds(GroupOf(child)));

            bool stacked = side == DockSide.Top || side == DockSide.Bottom;
            double x0, y0, length;
            if (stacked)
            {
                x0 = Math.Min(now.Left, b.Left); length = Math.Max(now.Right, b.Right) - x0;
                y0 = side == DockSide.Bottom ? b.Bottom : b.Top;
            }
            else
            {
                y0 = Math.Max(now.Top, b.Top); length = Math.Min(now.Bottom, b.Bottom) - y0;
                x0 = side == DockSide.Right ? b.Right : b.Left;
            }
            if (length <= 0) return;

            var seam = new Rectangle
            {
                Fill = Brushes.White, IsHitTestVisible = false, RadiusX = 2, RadiusY = 2,
                Effect = new DropShadowEffect { Color = Spark, BlurRadius = 22, ShadowDepth = 0, Opacity = 1 },
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            var grow = new ScaleTransform(stacked ? 0 : 1, stacked ? 1 : 0);
            seam.RenderTransform = grow;
            if (stacked) Put(seam, x0, y0 - 2, length, 4); else Put(seam, x0 - 2, y0, 4, length);
            Panel.SetZIndex(seam, 9001);
            canvas.Children.Add(seam);
            var run = new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)) { BeginTime = TimeSpan.FromMilliseconds(140), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            grow.BeginAnimation(stacked ? ScaleTransform.ScaleXProperty : ScaleTransform.ScaleYProperty, run);
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(420)) { BeginTime = TimeSpan.FromMilliseconds(330) };
            fade.Completed += (s, e) => canvas.Children.Remove(seam);
            seam.BeginAnimation(UIElement.OpacityProperty, fade);

            var rnd = new Random();
            for (int i = 0; i < 9; i++)
            {
                double along = (i + 0.5) / 9 * length, size = 3 + rnd.NextDouble() * 3;
                var spark = new Rectangle
                {
                    Width = size, Height = size, Fill = new SolidColorBrush(i % 3 == 0 ? Colors.White : Spark), IsHitTestVisible = false,
                    RenderTransformOrigin = new Point(0.5, 0.5), Opacity = 0,
                    Effect = new DropShadowEffect { Color = Spark, BlurRadius = 8, ShadowDepth = 0, Opacity = 1 }
                };
                var fly = new TranslateTransform();
                spark.RenderTransform = new TransformGroup { Children = { new RotateTransform(45), fly } };
                Canvas.SetLeft(spark, stacked ? x0 + along : x0 - size / 2);
                Canvas.SetTop(spark, stacked ? y0 - size / 2 : y0 + along);
                Panel.SetZIndex(spark, 9002);
                canvas.Children.Add(spark);
                double off = (rnd.NextDouble() < 0.5 ? -1 : 1) * (10 + rnd.NextDouble() * 22), drift = (rnd.NextDouble() - 0.5) * 18;
                var start = TimeSpan.FromMilliseconds(240 + rnd.Next(120));
                var time = TimeSpan.FromMilliseconds(320 + rnd.Next(160));
                fly.BeginAnimation(stacked ? TranslateTransform.YProperty : TranslateTransform.XProperty,
                    new DoubleAnimation(0, off, time) { BeginTime = start, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                fly.BeginAnimation(stacked ? TranslateTransform.XProperty : TranslateTransform.YProperty, new DoubleAnimation(0, drift, time) { BeginTime = start });
                var blink = new DoubleAnimationUsingKeyFrames { BeginTime = start, Duration = time };
                blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromPercent(0)));
                blink.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
                var mine = spark;
                blink.Completed += (s, e) => canvas.Children.Remove(mine);
                spark.BeginAnimation(UIElement.OpacityProperty, blink);
            }
        }

        // How to undo it, said once by the new panel: under it (above when there is no room), gone in a
        // few seconds. One line at a time: a second join replaces the first one's.
        private static Border _tip;

        private static void Tip(Canvas canvas, Rect group)
        {
            if (group.IsEmpty) return;
            if (_tip != null) canvas.Children.Remove(_tip);
            var tip = _tip = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x0A, 0x0D, 0x14)),
                BorderBrush = new SolidColorBrush(Spark), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 4, 9, 5), IsHitTestVisible = false, Opacity = 0,
                Child = new TextBlock { Text = Strings.T("dock.tip"), Foreground = UiKit.TextPrimary, FontSize = 12.5 }
            };
            Panel.SetZIndex(tip, 9003);
            canvas.Children.Add(tip);
            tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = tip.DesiredSize.Width, h = tip.DesiredSize.Height;
            double x = Math.Max(4, Math.Min(group.Left + (group.Width - w) / 2, canvas.ActualWidth - w - 4));
            double y = group.Bottom + 8 + h <= canvas.ActualHeight ? group.Bottom + 8 : group.Top - 8 - h;
            Canvas.SetLeft(tip, x); Canvas.SetTop(tip, y);
            var show = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(5.5) };
            show.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.5))));
            show.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.8))));
            show.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.9))));
            show.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(5.5))));
            show.Completed += (s, e) => { canvas.Children.Remove(tip); if (_tip == tip) _tip = null; };
            tip.BeginAnimation(UIElement.OpacityProperty, show);
        }

        // A quick swell (or dip) and back, about the box's middle.
        private static void Nudge(FrameworkElement el, double to)
        {
            var scale = new ScaleTransform(1, 1);
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            el.RenderTransform = scale;
            var a = new DoubleAnimation(1, to, TimeSpan.FromMilliseconds(110)) { AutoReverse = true, BeginTime = TimeSpan.FromMilliseconds(180) };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
    }
}
