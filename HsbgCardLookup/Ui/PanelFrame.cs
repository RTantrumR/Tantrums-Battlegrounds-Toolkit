using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HsbgCardLookup.Config;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// An ornamental frame around a floating box (sidebar, lobby types, turn counter): drawn OUTSIDE the
    /// box's rectangle only, so it never covers what the box shows. A design is two small drawings, one
    /// corner and one edge, in design units (1 unit = 1 px on a 1080-high game); the frame mirrors the
    /// corner to all four corners and lays the edge along all four sides, which is what makes every
    /// design symmetrical and fit any rectangle. An edge's own drawing is symmetrical about its middle.
    /// The element is a child of the box, so it moves, scales, fades and hides with it; it takes no
    /// layout room and no mouse. Joined boxes (PanelDock) tell it which stretch of a side is covered.
    /// </summary>
    public sealed partial class PanelFrame : FrameworkElement
    {
        /// <summary>The designs by their setting word; "None" is no frame.</summary>
        public static readonly string[] Names = { "None", "Grove", "S15" };
        // Drawn and kept, but not offered: a design is one a player can have only once its name is in Names.
        // "Brass", "Thorns", "Vines", "Ice", "Gems", "Steel", "Sandstone", "Circuit", "Arcane", "Fel",
        // "Fire", "Rumble", "Scales", "Frostrune", "Tentacles", "Stars", "Bones", "Gears"

        private static string _design = "None";
        private static Color? _tint;
        private static double _weight = 1;
        private static bool _animated;
        private static double _opacity = 1;     // the frame's own, whatever the box's is
        private static double _growth = 1;      // how much grows, against the design's own amount
        private static readonly HashSet<string> Off = new HashSet<string>(StringComparer.Ordinal);    // "Design.Part" switched off
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        private static System.Windows.Threading.DispatcherTimer _timer;
        /// <summary>A test aid: the animation's time in seconds, instead of the real clock.</summary>
        public static double? TestClock;
        private static readonly List<WeakReference<PanelFrame>> Live = new List<WeakReference<PanelFrame>>();
        private static readonly ConditionalWeakTable<Border, PanelFrame> ByRoot = new ConditionalWeakTable<Border, PanelFrame>();

        private readonly Border _root;
        private System.Windows.Media.Effects.Effect _shadow;   // the box's own drop shadow, taken off while it wears a frame
        private double _unit;       // one design unit in pixels when it was last drawn; 0 = not drawn yet
        private string _drawn;      // what the frame was last drawn from (Plan.Key): drawn again when the boxes round it change
        private string _fixed;      // this frame's own design whatever the setting says (a settings picture); null = the setting's

        // The box's corner rounding, followed so that a change of it draws the frame again: a box whose
        // corners are squared along a side is joined to another there (see Draw).
        private static readonly DependencyProperty RootRadiusProperty = DependencyProperty.Register("RootRadius", typeof(CornerRadius),
            typeof(PanelFrame), new FrameworkPropertyMetadata(new CornerRadius(), FrameworkPropertyMetadataOptions.AffectsRender));

        private PanelFrame(Border root)
        {
            _root = root; _shadow = root.Effect;
            AddVisualChild(_layers);
            IsHitTestVisible = false;
            root.SizeChanged += (s, e) => InvalidateVisual();
            LayoutUpdated += (s, e) => QueueSync();
            SetBinding(RootRadiusProperty, new System.Windows.Data.Binding("CornerRadius") { Source = root });
        }

        /// <summary>A box that always wears this design, whatever the setting is: a picture in Settings.</summary>
        public static void SetDesign(Border root, string name)
        {
            PanelFrame f;
            if (root == null || !ByRoot.TryGetValue(root, out f)) return;
            f._fixed = name ?? "None";
            f.InvalidateVisual();
            Pace();
        }

        /// <summary>A box in a settings picture that is drawn small: no frame, and no shadow either. Without a frame a box gets
        /// its shadow back (Sync), and a shadow draws the box through a bitmap: soft in a scaled picture, and worked out again
        /// with every change in it.</summary>
        public static void Plain(Border root)
        {
            PanelFrame f;
            if (root == null) return;
            if (ByRoot.TryGetValue(root, out f)) { f._shadow = null; f._fixed = "None"; f.InvalidateVisual(); }
            root.Effect = null;
        }

        /// <summary>Gives the box a frame. The box's child becomes (or already is) a Grid the frame joins.</summary>
        public static void Attach(Border root)
        {
            PanelFrame f;
            if (root == null || ByRoot.TryGetValue(root, out f)) return;
            var grid = root.Child as Grid;
            if (grid == null)
            {
                var inner = root.Child;
                root.Child = null;
                grid = new Grid();
                if (inner != null) grid.Children.Add(inner);
                root.Child = grid;
            }
            f = new PanelFrame(root);
            grid.Children.Add(f);
            ByRoot.Add(root, f);
            Live.Add(new WeakReference<PanelFrame>(f));
        }

        /// <summary>A box in no window (the stream layout's) was moved or joined: its frame is drawn for where it stands now. Sync
        /// passes such boxes over, since nothing of theirs is visible.</summary>
        internal static void Refresh(Border root)
        {
            PanelFrame f;
            if (root != null && ByRoot.TryGetValue(root, out f)) f.InvalidateVisual();
        }

        /// <summary>The settings changed: every frame on screen is drawn again.</summary>
        public static void Apply(PluginConfig config)
        {
            string designWas = _design; double weightWas = _weight;
            _design = Find(config?.PanelFrame) == null ? "None" : config.PanelFrame;
            _tint = ParseTint(config?.PanelFrameTint);
            double w = config == null ? 1 : config.PanelFrameWeight;
            _weight = double.IsNaN(w) || w <= 0 ? 1 : Math.Max(0.6, Math.Min(1.8, w));
            _animated = config != null && config.PanelFrameAnimated;
            _opacity = config == null ? 1 : (100 - Math.Max(0, Math.Min(80, config.PanelFrameTransparency))) / 100.0;
            _growth = config == null ? 1 : Math.Max(25, Math.Min(150, config.PanelFrameGrowth)) / 100.0;
            Off.Clear();
            foreach (string word in (config?.PanelFrameOff ?? "").Split(',')) if (word.Length > 0) Off.Add(word);
            Inks.Clear(); Pens.Clear(); Shapes.Clear(); GroveShapes.Clear(); GrovePlanks.Clear();
            if (_design != designWas || _weight < weightWas) S15Forget();
            Redraw();
            Pace();
        }

        // The cycle, and only while there is a frame to move. What it costs is set by how often the frames
        // are drawn, not by how much is in them (measured, see docs): so each design names the slowest
        // rate its motion still reads at, and nothing is drawn faster than that. Settings' pictures of
        // other designs (there only while that page is open) move at 8 a second.
        private static void Pace()
        {
            var design = Find(_design);
            bool pictures = false;
            foreach (var w in Live) { PanelFrame f; if (w.TryGetTarget(out f) && f._fixed != null && f._fixed != "None") { pictures = true; break; } }
            bool run = _animated && (design != null || pictures) && TestClock == null;
            if (run && _timer == null)
            {
                _timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background);
                _timer.Tick += (s, e) => { Redraw(true); if (Find(_design) == null) Pace(); };   // the pictures' page was closed: stop
            }
            if (run) _timer.Interval = TimeSpan.FromMilliseconds(1000.0 / (pictures ? Math.Max(8, design?.Fps ?? 8) : design.Fps));
            if (_timer != null && _timer.IsEnabled != run) { if (run) _timer.Start(); else _timer.Stop(); }
        }

        private static void Redraw(bool shownOnly = false)
        {
            for (int i = Live.Count - 1; i >= 0; i--)
            {
                PanelFrame f;
                if (!Live[i].TryGetTarget(out f)) { Live.RemoveAt(i); continue; }
                if (shownOnly)
                {
                    // Nothing to move on a hidden box, nor while the whole overlay is faded (the game is not in front).
                    if (!f.IsVisible) continue;
                    var window = Window.GetWindow(f);
                    if (window != null && window.Opacity <= 0) continue;
                }
                else
                {
                    // A framed box drops its shadow: the shadow was worked out again with every picture of a
                    // moving frame and with every change inside the box under a still one, and it was most of
                    // the cost (measured). The frame's own dark edge sets the box off instead.
                    var want = (f._fixed ?? _design) == "None" ? f._shadow : null;
                    if (!ReferenceEquals(f._root.Effect, want)) f._root.Effect = want;
                }
                Action draw = shownOnly ? f.Advance : (Action)f.InvalidateVisual;
                if (f.CheckAccess()) draw(); else f.Dispatcher.BeginInvoke(draw);
            }
        }

        /// <summary>How far a design reaches past a box at scale 1, in pixels on a 1080-high game: room a picture leaves round a box.</summary>
        public static double OutsetOf(string name)
        {
            var d = Find(name);
            return d == null ? 0 : d.Outset * d.Boost * _weight;
        }

        /// <summary>The same for a box of that size on its own: a design with a GroupRef is drawn smaller on a small one.</summary>
        public static double OutsetOf(string name, double wide, double high)
        {
            var d = Find(name);
            double full = OutsetOf(name);
            return full <= 0 ? 0 : full * Math.Min(1, Smaller(d, wide / (d.Boost * _weight), high / (d.Boost * _weight)));
        }
        // How much smaller than full size a design is drawn on a group of that size (in its units).
        private static double Smaller(Design d, double wide, double high) =>
            d.GroupRef <= 0 ? 1 : Math.Max(0.3, Math.Min(wide / d.GroupRef, high / d.GroupRefHigh) * _weight);

        /// <summary>How far the frame this box wears reaches past it now, in canvas pixels; 0 without a frame.</summary>
        public static double ReachOf(Border root)
        {
            PanelFrame f;
            if (root == null || !ByRoot.TryGetValue(root, out f)) return 0;
            var d = Find(f._fixed ?? _design);
            return d == null ? 0 : d.Outset * (f._unit > 0 ? f._unit : Unit(root) * d.Boost);
        }

        /// <summary>Where a box's card or board goes beside it on the canvas (its left edge): clear of the box's frame, at
        /// least <paramref name="gap"/> from the box, on the side asked for first when it fits there, else the other. Whatever
        /// a framed box shows beside itself is placed by this.</summary>
        public static double Beside(Border box, double width, double gap, double canvasWidth, bool leftFirst)
        {
            double off = gap + ReachOf(box), left = Canvas.GetLeft(box) - off - width, right = Canvas.GetLeft(box) + box.ActualWidth + off;
            bool leftFits = left >= 0, rightFits = right + width <= canvasWidth;
            bool useLeft = leftFirst ? leftFits || !rightFits : !rightFits;
            return Math.Max(0, Math.Min(useLeft ? left : right, canvasWidth - width));
        }

        /// <summary>The parts of a design a player may switch off, by their setting words ("Vines"); none for most.</summary>
        public static string[] PartsOf(string name) => Find(name)?.Parts ?? new string[0];
        /// <summary>True for a design with growth along its sides, which PanelFrameGrowth makes more or less of.</summary>
        public static bool HasGrowth(string name) => Find(name)?.Growth == true;
        /// <summary>True for what PanelFrameOff may say: nothing, or "Design.Part" words of offered designs, joined by commas.</summary>
        public static bool IsOff(string s)
        {
            if (string.IsNullOrEmpty(s)) return true;
            foreach (string word in s.Split(','))
            {
                int dot = word.IndexOf('.');
                if (dot < 1 || Array.IndexOf(PartsOf(word.Substring(0, dot)), word.Substring(dot + 1)) < 0) return false;
            }
            return true;
        }
        private static bool Part(string word) => !Off.Contains(word);

        // One unit in pixels: the game window's height against 1080 (the box's own canvas), times the weight.
        private static double Unit(Border root)
        {
            double h = (VisualTreeHelper.GetParent(root) as Canvas)?.ActualHeight ?? 0;
            double u = h >= 360 ? Math.Max(0.6, Math.Min(2.0, h / 1080.0)) : 1;
            return u * _weight;
        }

        protected override Size MeasureOverride(Size availableSize) => new Size(0, 0);

        // What is drawn stands in layers, each a picture of its own, so that a moving frame draws again only what moves:
        // 0 the light under it all, 1 the frame, then for a design with more phases its further ones, every other one moving.
        private readonly ContainerVisual _layers = new ContainerVisual();
        private Plan _plan;         // what the layers were last drawn from
        private Design _worn;

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _layers;

        protected override void OnRender(DrawingContext dc)
        {
            var d = Find(_fixed ?? _design);
            double w = _root.ActualWidth, h = _root.ActualHeight;
            _drawn = null; _plan = null; _worn = null;
            double u = 0;
            var plan = d == null || w < 4 || h < 4 ? null : Planned(d, out u);
            if (plan == null) { _layers.Children.Clear(); return; }
            _drawn = plan.Key; _unit = u; _plan = plan; _worn = d;
            if (d.Name == "S15") S15Fit(u * VisualTreeHelper.GetDpi(this).DpiScaleX);

            // This element sits at the box's content corner: inside its border and padding.
            var pad = _root.Padding; var bt = _root.BorderThickness;
            _layers.Transform = new TranslateTransform(-pad.Left - bt.Left, -pad.Top - bt.Top);
            _layers.Opacity = _opacity;     // the whole frame as one picture, so its pieces do not show through each other
            int count = d.Grow == null ? 2 : d.Phases + 1;
            if (_layers.Children.Count != count)
            {
                _layers.Children.Clear();
                for (int i = 0; i < count; i++) _layers.Children.Add(new DrawingVisual());
            }
            for (int i = 0; i < count; i++) DrawLayer(i);
        }

        // The next picture of a moving frame. A design drawn in one piece moves all over, so all of it is drawn again.
        private void Advance()
        {
            if (_plan == null || _worn == null || !_worn.Layered) { InvalidateVisual(); return; }
            for (int i = 0; i < _layers.Children.Count; i += 2)
                if (i == 0 && _worn.Light != null) ((DrawingVisual)_layers.Children[0]).Opacity = _worn.Light(Now);
                else DrawLayer(i);
        }
        private static double Now => TestClock ?? Clock.Elapsed.TotalSeconds;

        private void DrawLayer(int layer)
        {
            var visual = (DrawingVisual)_layers.Children[layer];
            using (var dc = visual.RenderOpen()) Draw(dc, layer);
            visual.Opacity = layer == 0 && _worn.Light != null && _animated ? _worn.Light(Now) : 1;
        }

        private void Draw(DrawingContext dc, int layer)
        {
            var d = _worn; var plan = _plan; double u = _unit, w = _root.ActualWidth, h = _root.ActualHeight;
            var cr = _root.CornerRadius;
            var c = new Pencil(dc, d.Primary, _tint, _animated ? Now : double.NaN) { Wide = w / u, High = h / u, Extreme = plan.Extreme, Stand = plan.Stand, Next = plan.Next, GroupWide = plan.GroupWide, GroupHigh = plan.GroupHigh, Upright = plan.Upright, };
            // What grows along the frame, laid out over each straight run of the whole group's outline: first
            // what lies under the whole frame, then what lies under the corners' pieces, and after them (below) what lies over.
            foreach (var run in plan.Runs)
            {
                int sd = run.Side; double from = run.From, offset = run.Offset;
                run.At = (along, kind, draw) =>
                {
                    double p = from + (along - offset) * u;
                    double x = sd == 0 || sd == 1 ? p : sd == 2 ? 0 : w, y = sd == 0 ? 0 : sd == 1 ? h : p;
                    c.Flush();
                    dc.PushTransform(new MatrixTransform((kind & 1) == 1 ? -u : u, 0, 0, kind >= 2 ? -u : u, x, y));
                    c.Which = kind; draw(); c.Flush();
                    dc.Pop();
                };
            }
            if (layer == 0)
            {
                // A design's light, under all of its frame. It is see-through, so each box draws only what lies off
                // its own part of a run (and round the corner the run ends at): drawn by two boxes it would be twice as bright.
                if (d.Grow != null)
                    foreach (var run in plan.Runs)
                    {
                        double far = 90 * u, a = run.From, b = run.From + run.Own * u;
                        if (run.StartCorner && run.Offset < 0.5) a -= far;
                        if (run.EndCorner && run.Offset + run.Own > run.Length - 0.5) b += far;
                        int sd = run.Side;
                        dc.PushClip(new RectangleGeometry(sd < 2 ? new Rect(a, sd == 0 ? -far : h, b - a, far) : new Rect(sd == 2 ? -far : w, a, far, b - a)));
                        run.Phase = -1; d.Grow(c, run); c.Flush();
                        dc.Pop();
                    }
                return;
            }
            if (layer > 1) { foreach (var run in plan.Runs) { run.Phase = layer; d.Grow(c, run); c.Flush(); } return; }

            // The sliver between a rounded corner and the frame's square inner edge.
            if (d.Fillet != 0)
            {
                var fill = c.B(d.Fillet);
                Fillet(dc, fill, CornerMatrix(0, w, h), cr.TopLeft);
                Fillet(dc, fill, CornerMatrix(1, w, h), cr.TopRight);
                Fillet(dc, fill, CornerMatrix(2, w, h), cr.BottomLeft);
                Fillet(dc, fill, CornerMatrix(3, w, h), cr.BottomRight);
            }

            // Sides, each open stretch of one: x runs along the side, -y points away from the box.
            Matrix[] sides = { new Matrix(1, 0, 0, 1, 0, 0), new Matrix(1, 0, 0, -1, 0, h), new Matrix(0, 1, 1, 0, 0, 0), new Matrix(0, 1, -1, 0, w, 0) };
            for (int side = 0; side < 4; side++)
                foreach (var open in plan.Open[side]) { c.Which = side; Side(dc, c, d, u, sides[side], open[0], open[1] - open[0]); }

            if (d.Grow != null) foreach (var run in plan.Runs) { run.Phase = 0; d.Grow(c, run); c.Flush(); }

            // Corners: the box is the quadrant x > 0, y > 0.
            for (int i = 0; i < 4; i++) if (plan.Corner[i]) { c.Which = i; Corner(dc, c, d.Corner, u, CornerMatrix(i, w, h)); }

            // Where the outline turns inwards two rails cross in the open quarter: the design's to tie.
            if (d.Joint != null)
                foreach (var j in plan.Joints)
                {
                    dc.PushTransform(new TranslateTransform(j[0], j[1]));
                    dc.PushTransform(new ScaleTransform(u, u));
                    c.Which = (int)j[2]; d.Joint(c, (int)j[2]); c.Flush();
                    dc.Pop(); dc.Pop();
                }
            if (d.Grow != null) foreach (var run in plan.Runs) { run.Phase = 1; d.Grow(c, run); c.Flush(); }
        }

        // ── The plan: what a frame draws, worked out from where the framed boxes stand ───────────────
        //
        // The rules every design gets for free. A frame knows nothing of the dock's joins: it looks at
        // the other framed boxes in the same picture, so boxes that merely stand against each other are framed
        // as one too. Boxes near each other that do not touch are not: each keeps its whole frame, and the frames
        // lie over one another. A box being dragged is no part of what it passes (Apart).
        //   1. A stretch of a side that another box lies against has no frame: the frame follows the
        //      outline of the whole group. A side can be covered anywhere along it, by several boxes.
        //   2. At a point of the outline one of four quarters is a box: the frame turns outwards there, and
        //      the box whose corner it is draws the design's Corner.
        //   3. Three quarters are boxes: the outline turns inwards (a step from one box to another). Every
        //      box that touches the point draws the design's Joint in the open quarter, each the same
        //      thing in the same place, so no box's background can hide another's half.
        //   4. Two quarters side by side: an edge running straight on, across a seam. Nothing is drawn
        //      there; the rail goes on.
        //   5. Growth is laid out over each straight run of the outline, however many boxes it crosses;
        //      every box of the run works out the same layout and draws what falls on or near its part.
        //   6. Inside a group, a gap between two of its boxes too narrow for two rails and their lashings (the design's Slot, else 0.7
        //      of its Outset) counts as none.
        //   7. Only boxes that are drawn count. A box kept in place but hidden or fully see-through joins nothing.
        //   8. The frame takes no part in where a box may stand, and may run off the game's edge.

        /// <summary>One straight stretch of the outline of a group of boxes, as the box drawing it sees it:
        /// the whole run, and where this box's own part of it lies.</summary>
        private sealed class Run
        {
            public int Side;                    // 0 top, 1 bottom, 2 left, 3 right
            public int Phase;                   // -1 under the whole frame (light), 0 under the corners' pieces, 1 over them, 2 and on (Design.Phases) over all that
            public double Length, Offset, Own;  // the run, where this box's part starts on it, how long that part is: units
            public bool StartCorner, EndCorner; // the run ends where the frame turns a corner outwards (else at a step inwards)
            public double From;                 // where this box's part starts on its side, px
            public double Room = 1e9;           // how far it is from the run outwards to the nearest box standing in front of it, units
            public bool Main;                   // the run lies on its group's outermost line on that side
            // An upright run is laid out as its stretch of the group's longest upright rail, left or right, so that what is
            // on the two sides stands level: where that rail starts from this run's start and its length (units), whether
            // it starts and ends at a corner, and its middle. A run that reaches past that rail is its own (but for Level).
            public double RefFrom, RefLength, Level;
            public bool RefStart, RefEnd;
            public bool Longest;                // it is its group's longest run on that side (the outermost of equal ones)
            /// <summary>Draws as at a corner of that kind (0 top left, 1 top right, 2 bottom left, 3 bottom right:
            /// the box is the quarter x > 0, y > 0) standing this far along the run.</summary>
            public Action<double, int, Action> At;
        }

        private sealed class Plan
        {
            public readonly List<double[]>[] Open = { new List<double[]>(), new List<double[]>(), new List<double[]>(), new List<double[]>() };   // per side: from, to (px along it)
            public readonly bool[] Corner = new bool[4];
            public readonly List<double[]> Joints = new List<double[]>();     // x, y (px), the open quarter
            public readonly List<Run> Runs = new List<Run>();
            public readonly bool[] Extreme = new bool[4];                     // which of this box's corners are its group's outermost of their kind
            // For the group's outermost corner of each kind, the same for all its boxes: how long the level and the upright side
            // are it stands on (units; 0 = there is none), and whether that side goes on to the next outermost corner.
            public readonly double[,] Stand = new double[4, 2];
            public readonly bool[,] Next = new bool[4, 2];
            public readonly double[] Upright = { 1e9, 1e9, 1e9, 1e9 };       // the length of the upright side each of this box's corners stands on, units
            public double GroupWide, GroupHigh;                              // the group's size, units
            public string Key;
        }

        private static Visual Topmost(DependencyObject o)
        {
            DependencyObject p;
            while ((p = VisualTreeHelper.GetParent(o)) != null) o = p;
            return o as Visual;
        }

        // The box as its topmost ancestor sees it.
        private bool Placed(Visual top, out Rect r)
        {
            r = Rect.Empty;
            double w = _root.ActualWidth, h = _root.ActualHeight;
            if (top == null || w < 4 || h < 4 || _root.Visibility != Visibility.Visible) return false;
            try { r = _root.TransformToAncestor(top).TransformBounds(new Rect(0, 0, w, h)); } catch { return false; }
            return true;
        }

        // A side of a box: where it lies across (at) and from where to where along.
        private static void SideOf(Rect r, int side, out double at, out double lo, out double hi)
        {
            at = side == 0 ? r.Y : side == 1 ? r.Bottom : side == 2 ? r.X : r.Right;
            lo = side < 2 ? r.X : r.Y; hi = side < 2 ? r.Right : r.Bottom;
        }

        // The stretches of a box's side that nothing lies against: no other box, and no slot between two boxes.
        private static List<double[]> OpenOf(List<Rect> all, int box, int side, double near)
        {
            double at, lo, hi;
            SideOf(all[box], side, out at, out lo, out hi);
            var covered = new List<double[]>();
            for (int i = 0; i < all.Count; i++)
            {
                if (i == box) continue;
                // Whatever holds the strip just outside this side covers it: a box standing against it, or a
                // slot it faces into.
                var o = all[i];
                double olo = side < 2 ? o.X : o.Y, ohi = side < 2 ? o.Right : o.Bottom, from0 = side < 2 ? o.Y : o.X, to0 = side < 2 ? o.Bottom : o.Right;
                double outside = at + (side == 0 || side == 2 ? -1 : 1) * (near + 0.5);
                if (outside < from0 - near || outside > to0 + near) continue;
                double a = Math.Max(lo, olo), b = Math.Min(hi, ohi);
                if (b - a > near) covered.Add(new[] { a, b });
            }
            covered.Sort((x, y) => x[0].CompareTo(y[0]));
            var open = new List<double[]>();
            double from = lo, least = 2 * near;
            foreach (var cv in covered)
            {
                if (cv[0] - from >= least) open.Add(new[] { from, cv[0] });
                from = Math.Max(from, cv[1]);
            }
            if (hi - from >= least) open.Add(new[] { from, hi });
            return open;
        }

        // Which of the four quarters round a point are boxes: 1 = left above, 2 = right above, 4 = left below, 8 = right below.
        private static int Quarters(List<Rect> all, double x, double y, double e)
        {
            int mask = 0;
            for (int q = 0; q < 4; q++)
            {
                var p = new Point(x + ((q & 1) == 1 ? e : -e), y + ((q & 2) == 2 ? e : -e));
                foreach (var r in all) if (r.Contains(p)) { mask |= 1 << q; break; }
            }
            return mask;
        }
        private static int Ones(int mask) => (mask & 1) + ((mask >> 1) & 1) + ((mask >> 2) & 1) + ((mask >> 3) & 1);
        // One quarter is a box: the outline turns outwards. (Two boxes that only touch at the point, masks 6
        // and 9, are two steps: a corner piece there would lie on the other box.)
        private static bool Outwards(int mask) => Ones(mask) == 1;

        private Plan Build(Design d, double u)
        {
            var top = Topmost(_root);
            Rect me;
            if (!Placed(top, out me)) return null;
            double w = _root.ActualWidth, h = _root.ActualHeight, s = me.Width / w, near = 1.5 * s, e = 3 * s;

            // The framed boxes in the same picture that wear the same design.
            var near0 = new List<KeyValuePair<PanelFrame, Rect>>();
            foreach (var weak in Live)
            {
                PanelFrame f; Rect r;
                if (!weak.TryGetTarget(out f) || f == this || !f.CheckAccess() || Find(f._fixed ?? _design) != d) continue;
                if (f._root.Opacity > 0.01 && Topmost(f._root) == top && f.Placed(top, out r)) near0.Add(new KeyValuePair<PanelFrame, Rect>(f, r));
            }
            // The group this box belongs to: the boxes that touch it, or touch each other; this one first. Its outline's
            // outermost corners and lines are worked out from geometry alone, the same for every box of it. Two boxes
            // touch where their edges meet, a little overlap allowed (a join's nudge), not where one lies over the other.
            var all = new List<Rect> { me };
            var group = new List<PanelFrame> { this };
            for (int q = 0; q < all.Count; q++)
                for (int i = near0.Count - 1; i >= 0; i--)
                {
                    Rect r = all[q], o = near0[i].Value;
                    double gap = Math.Max(Math.Max(o.X - r.Right, r.X - o.Right), Math.Max(o.Y - r.Bottom, r.Y - o.Bottom));
                    if (gap > near || gap < -8 * s || (Apart != null && Apart(group[q]._root, near0[i].Key._root))) continue;
                    all.Add(o); group.Add(near0[i].Key); near0.RemoveAt(i);
                }
            // A gap between two facing sides too narrow for two rails counts as none: no frame is squeezed into the slot.
            double slot = (d.Slot > 0 ? d.Slot : 0.7 * d.Outset) * u * s;
            // The slots themselves, as if they were boxes: their sides cover what they lie against, and no step of
            // the outline is seen at a slot's inner end.
            var filled = new List<Rect>(all);
            foreach (var r in all)
                foreach (var o in all)
                {
                    double x0 = Math.Max(r.X, o.X), x1 = Math.Min(r.Right, o.Right), y0 = Math.Max(r.Y, o.Y), y1 = Math.Min(r.Bottom, o.Bottom);
                    if (o.Y - r.Bottom > near && o.Y - r.Bottom <= slot && x1 - x0 > near) filled.Add(new Rect(x0, r.Bottom, x1 - x0, o.Y - r.Bottom));
                    if (o.X - r.Right > near && o.X - r.Right <= slot && y1 - y0 > near) filled.Add(new Rect(r.Right, y0, o.X - r.Right, y1 - y0));
                }
            var open = new List<double[]>[all.Count, 4];
            for (int i = 0; i < all.Count; i++) for (int side = 0; side < 4; side++) open[i, side] = OpenOf(filled, i, side, near);

            var plan = new Plan();
            var key = new System.Text.StringBuilder();
            Action<double, double> joint = (x, y) =>
            {
                int mask = Quarters(filled, x, y, e);
                bool pinched = mask == 6 || mask == 9;      // two boxes touching at the point only: both open quarters are steps
                if (Ones(mask) != 3 && !pinched) return;
                double lx = (x - me.X) / s, ly = (y - me.Y) / s;
                int[] quarters = pinched ? (mask == 6 ? new[] { LeftAbove, RightBelow } : new[] { RightAbove, LeftBelow })
                    : new[] { (mask & 8) == 0 ? RightBelow : (mask & 4) == 0 ? LeftBelow : (mask & 2) == 0 ? RightAbove : LeftAbove };
                foreach (int quarter in quarters)
                {
                    bool have = false;
                    foreach (var j in plan.Joints) if (Math.Abs(j[0] - lx) < 2 && Math.Abs(j[1] - ly) < 2 && (int)j[2] == quarter) have = true;
                    if (!have) plan.Joints.Add(new[] { lx, ly, quarter });
                }
            };

            var bb = Rect.Empty;
            foreach (var r in all) bb.Union(r);
            plan.GroupWide = bb.Width / s / u; plan.GroupHigh = bb.Height / s / u;
            var best = new[] { 1e18, 1e18, 1e18, 1e18 }; var bestY = new double[4]; var bestX = new double[4]; var who = new[] { -1, -1, -1, -1 };
            for (int i = 0; i < all.Count; i++)
            {
                var r = all[i];
                double[] gxs = { r.X, r.Right, r.X, r.Right }, gys = { r.Y, r.Y, r.Bottom, r.Bottom };
                for (int k = 0; k < 4; k++)
                {
                    if (!Outwards(Quarters(all, gxs[k], gys[k], e))) continue;
                    double score = ((k & 1) == 0 ? gxs[k] : -gxs[k]) + (k < 2 ? gys[k] : -gys[k]);
                    bool better = score < best[k] - near || (Math.Abs(score - best[k]) <= near &&
                        (gys[k] < bestY[k] - near || (Math.Abs(gys[k] - bestY[k]) <= near && gxs[k] < bestX[k] - near)));
                    if (better) { best[k] = score; bestY[k] = gys[k]; bestX[k] = gxs[k]; who[k] = i; }
                }
            }
            double[] cx = { me.X, me.Right, me.X, me.Right }, cy = { me.Y, me.Y, me.Bottom, me.Bottom };
            for (int i = 0; i < 4; i++)
            {
                // An outward corner, unless a slot makes the place a step: then the lashing alone.
                plan.Corner[i] = Outwards(Quarters(all, cx[i], cy[i], e)) && Ones(Quarters(filled, cx[i], cy[i], e)) != 3;
                joint(cx[i], cy[i]);
                plan.Extreme[i] = plan.Corner[i] && who[i] == 0;
            }
            // A stretch of a side with every stretch of other boxes' same side that lies in line and end to end with it.
            Func<int, double, double, double, double[]> whole = (side, at, a, b) =>
            {
                for (int guard = 0; guard < 12; guard++)
                {
                    bool grew = false;
                    for (int i = 0; i < all.Count; i++)
                    {
                        double oat, olo, ohi;
                        SideOf(all[i], side, out oat, out olo, out ohi);
                        if (Math.Abs(oat - at) > near) continue;
                        foreach (var oo in open[i, side])
                        {
                            if (Math.Abs(oo[1] - a) <= near && oo[0] < a) { a = oo[0]; grew = true; }
                            else if (Math.Abs(oo[0] - b) <= near && oo[1] > b) { b = oo[1]; grew = true; }
                        }
                    }
                    if (!grew) break;
                }
                return new[] { a, b };
            };
            for (int k = 0; k < 4; k++)
                for (int up = 0; up < 2 && who[k] >= 0; up++)
                {
                    int side = up == 0 ? (k < 2 ? 0 : 1) : (k & 1) == 0 ? 2 : 3, next = up == 0 ? k ^ 1 : k ^ 2;
                    bool start = up == 0 ? (k & 1) == 0 : k < 2;
                    double mine = up == 0 ? bestX[k] : bestY[k], cat, clo, chi;
                    SideOf(all[who[k]], side, out cat, out clo, out chi);
                    foreach (var o in open[who[k], side])
                    {
                        if (Math.Abs((start ? o[0] : o[1]) - mine) > 2 * near) continue;
                        var r = whole(side, cat, o[0], o[1]);
                        plan.Stand[k, up] = (r[1] - r[0]) / s / u;
                        plan.Next[k, up] = who[next] >= 0 && Math.Abs((up == 0 ? bestY[next] : bestX[next]) - cat) <= 2 * near && Math.Abs((up == 0 ? bestX[next] : bestY[next]) - (start ? r[1] : r[0])) <= 2 * near;
                    }
                }
            // The longest run on each side, and where it lies. (A small box standing out on a side has the outermost one.)
            var longest = new double[4]; var longAt = new double[4]; var longFrom = new double[4];
            for (int i = 0; i < all.Count; i++)
                for (int side = 0; side < 4; side++)
                {
                    double at, lo, hi, sign = side == 0 || side == 2 ? -1 : 1;
                    SideOf(all[i], side, out at, out lo, out hi);
                    foreach (var o in open[i, side])
                    {
                        var r = whole(side, at, o[0], o[1]); double len = r[1] - r[0];
                        bool same = Math.Abs(len - longest[side]) <= 2 * near;
                        if (same ? (at - longAt[side]) * sign > near || (Math.Abs(at - longAt[side]) <= near && r[0] < longFrom[side] - near) : len > longest[side]) { longest[side] = len; longAt[side] = at; longFrom[side] = r[0]; }
                    }
                }
            int rs = longest[3] > longest[2] + 2 * near ? 3 : 2;
            double refA = longFrom[rs], refB = refA + longest[rs];
            bool refStart = Outwards(Quarters(all, longAt[rs], refA, e)), refEnd = Outwards(Quarters(all, longAt[rs], refB, e));
            for (int side = 0; side < 4; side++)
            {
                double at, lo, hi;
                SideOf(me, side, out at, out lo, out hi);
                foreach (var o in open[0, side])
                {
                    plan.Open[side].Add(new[] { (o[0] - lo) / s, (o[1] - lo) / s });
                    // Where an open stretch ends short of the side's own end, another box's corner stands on this side.
                    foreach (double end in o) if (end - lo > near && hi - end > near) { if (side < 2) joint(end, at); else joint(at, end); }

                    // The run goes on through every box whose same side lies in line and end to end with it.
                    var run = whole(side, at, o[0], o[1]); double a = run[0], b = run[1];
                    // The nearest box standing in front of the run: what reaches further out than that would lie on it.
                    double room = 1e9 * s * u;
                    for (int i = 1; i < all.Count; i++)
                    {
                        var r = all[i];
                        if (side < 2 ? r.X > b - near || r.Right < a + near : r.Y > b - near || r.Bottom < a + near) continue;
                        double gap = side == 0 ? at - r.Bottom : side == 1 ? r.Y - at : side == 2 ? at - r.Right : r.X - at;
                        if (gap > near) room = Math.Min(room, gap);
                    }
                    bool level = side >= 2 && a >= refA - 2 * near && b <= refB + 2 * near;
                    bool startCorner = Outwards(side < 2 ? Quarters(all, a, at, e) : Quarters(all, at, a, e)), endCorner = Outwards(side < 2 ? Quarters(all, b, at, e) : Quarters(all, at, b, e));
                    plan.Runs.Add(new Run
                    {
                        RefFrom = level ? (refA - a) / s / u : 0, RefLength = (level ? refB - refA : b - a) / s / u, Level = (side >= 2 ? (refA + refB) / 2 - a : (b - a) / 2) / s / u,
                        RefStart = level ? refStart : startCorner, RefEnd = level ? refEnd : endCorner,
                        Room = room / s / u,
                        Main = Math.Abs(at - (side == 0 ? bb.Top : side == 1 ? bb.Bottom : side == 2 ? bb.Left : bb.Right)) <= near,
                        Longest = Math.Abs(at - longAt[side]) <= near && Math.Abs(a - longFrom[side]) <= near,
                        Side = side, Length = (b - a) / s / u, Offset = (o[0] - a) / s / u, Own = (o[1] - o[0]) / s / u, From = (o[0] - lo) / s,
                        StartCorner = startCorner, EndCorner = endCorner,
                    });
                }
            }

            for (int i = 0; i < 4; i++)
                foreach (var r in plan.Runs)
                    if (plan.Corner[i] && r.Side == ((i & 1) == 0 ? 2 : 3) && (i < 2 ? r.Offset <= 0.5 : r.Offset + r.Own >= r.Length - 0.5)) plan.Upright[i] = r.Length;

            key.Append(d.Name).Append(Math.Round(w)).Append('x').Append(Math.Round(h)).Append('u').Append(Math.Round(u * 100));
            for (int i = 0; i < 4; i++) key.Append(plan.Corner[i] ? (plan.Extreme[i] ? 'g' : 'c') : '-');
            for (int i = 0; i < 4; i++) for (int up = 0; up < 2; up++) key.Append(plan.Next[i, up] ? 'n' : 'e').Append(Math.Round(plan.Stand[i, up]));
            key.Append('w').Append(Math.Round(plan.GroupWide)).Append('h').Append(Math.Round(plan.GroupHigh));
            for (int side = 0; side < 4; side++) foreach (var o in plan.Open[side]) key.Append('|').Append(side).Append(':').Append(Math.Round(o[0])).Append('-').Append(Math.Round(o[1]));
            foreach (var j in plan.Joints) key.Append("|j").Append(Math.Round(j[0])).Append(',').Append(Math.Round(j[1])).Append(',').Append(j[2]);
            foreach (var r in plan.Runs)
                key.Append("|r").Append(r.Side).Append(Math.Round(r.Length * 4)).Append(',').Append(Math.Round(r.Offset * 4)).Append(r.StartCorner ? 'c' : 's').Append(r.EndCorner ? 'c' : 's').Append(Math.Round(Math.Min(r.Room, 999))).Append(r.Main ? 'M' : 'o').Append(r.Longest ? 'L' : '-').Append(Math.Round(r.RefFrom * 4)).Append(',').Append(Math.Round(r.RefLength * 4)).Append(',').Append(Math.Round(r.Level * 4));
            plan.Key = key.ToString();
            return plan;
        }

        // A design with a GroupRef is drawn smaller, all of it alike, on a group smaller than that. The panel's own size is
        // what counts, not the player's size setting, which comes on top. Past GroupRefHigh a panel's height changes nothing:
        // one that grows a row keeps its frame's size.
        private Plan Planned(Design d, out double u)
        {
            u = Unit(_root) * d.Boost;
            var plan = Build(d, u);
            double k = plan == null ? 1 : Smaller(d, plan.GroupWide, plan.GroupHigh);
            if (k < 1) { u *= k; plan = Build(d, u); }
            return plan;
        }

        // A box moved, was resized, shown or hidden: every frame whose plan that changes is drawn again.
        // Asked after any layout pass, once per burst.
        [ThreadStatic] private static bool _syncQueued;
        /// <summary>Two boxes that are not one piece though they touch just now: the dock says so of a box being dragged.</summary>
        public static Func<Border, Border, bool> Apart;
        /// <summary>What Apart says changed: the frames look at their neighbours again.</summary>
        public static void Recheck()
        {
            foreach (var w in Live) { PanelFrame f; if (w.TryGetTarget(out f) && f.CheckAccess()) { f.QueueSync(); return; } }
        }
        private void QueueSync()
        {
            if (_syncQueued) return;
            _syncQueued = true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(Sync));
        }
        /// <summary>The same, at once.</summary>
        public static void SyncNow() { Sync(); }
        private static void Sync()
        {
            _syncQueued = false;
            for (int i = Live.Count - 1; i >= 0; i--)
            {
                PanelFrame f;
                if (!Live[i].TryGetTarget(out f) || !f.CheckAccess() || !f.IsVisible) continue;
                var d = Find(f._fixed ?? _design);
                if (d == null) continue;
                Plan plan = null;
                double uu;
                try { plan = f.Planned(d, out uu); } catch { }
                if ((plan == null ? null : plan.Key) != f._drawn) f.InvalidateVisual();
            }
        }

        private static Matrix CornerMatrix(int which, double w, double h)
        {
            switch (which)
            {
                case 0: return new Matrix(1, 0, 0, 1, 0, 0);
                case 1: return new Matrix(-1, 0, 0, 1, w, 0);
                case 2: return new Matrix(1, 0, 0, -1, 0, h);
                default: return new Matrix(-1, 0, 0, -1, w, h);
            }
        }

        private static void Side(DrawingContext dc, Pencil c, Design d, double u, Matrix m, double from, double length)
        {
            if (length < 3) return;
            dc.PushTransform(new MatrixTransform(m));
            dc.PushTransform(new TranslateTransform(from, 0));
            dc.PushTransform(new ScaleTransform(u, u));
            d.Edge(c, length / u);
            c.Flush();
            dc.Pop(); dc.Pop(); dc.Pop();
        }

        private static void Corner(DrawingContext dc, Pencil c, Action<Pencil> draw, double u, Matrix m)
        {
            dc.PushTransform(new MatrixTransform(m));
            dc.PushTransform(new ScaleTransform(u, u));
            draw(c);
            c.Flush();
            dc.Pop(); dc.Pop();
        }

        private static void Fillet(DrawingContext dc, Brush fill, Matrix m, double radius)
        {
            if (radius < 1) return;
            var square = new RectangleGeometry(new Rect(0, 0, radius, radius));
            var disc = new EllipseGeometry(new Point(radius, radius), radius - 0.5, radius - 0.5);
            dc.PushTransform(new MatrixTransform(m));
            dc.DrawGeometry(fill, null, new CombinedGeometry(GeometryCombineMode.Exclude, square, disc));
            dc.Pop();
        }

        private static Color? ParseTint(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim().TrimStart('#');
            int v;
            if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return null;
            return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }

        // Inks and fixed shapes are made once and kept: a moving frame is drawn several times a second.
        // Emptied whenever the settings change (a tint turns every colour).
        private static readonly Dictionary<long, Brush> Inks = new Dictionary<long, Brush>();
        private static readonly Dictionary<long, Pen> Pens = new Dictionary<long, Pen>();
        private static readonly Dictionary<string, Geometry> Shapes = new Dictionary<string, Geometry>();

        private static Geometry Parsed(string data)
        {
            Geometry g;
            if (Shapes.TryGetValue(data, out g)) return g;
            if (Shapes.Count > 2000) Shapes.Clear();      // a moving shape's text differs with every picture
            g = Geometry.Parse(data); g.Freeze();
            return Shapes[data] = g;
        }

        /// <summary>True for "" (the design's own colours) and for "#RRGGBB".</summary>
        public static bool IsTint(string s) => string.IsNullOrEmpty(s) || ParseTint(s) != null;

        // ── Drawing in design units ─────────────────────────────────────────────────────────────

        /// <summary>The drawing surface a design gets: shapes in design units, colours through the tint.</summary>
        private sealed class Pencil
        {
            private readonly DrawingContext _dc;
            private readonly double _turn;      // degrees every coloured ink is turned by; NaN = no tint
            private readonly double _sat;

            /// <summary>Seconds on the animation's clock; NaN = the frame stands still.</summary>
            public readonly double T;
            /// <summary>Which side (0 top, 1 bottom, 2 left, 3 right) or corner (0 top left, 1 top right, 2 bottom left, 3 bottom right) is being drawn.</summary>
            public int Which;
            /// <summary>The box's own width and height, in units: a corner piece too long for a short side can be swapped for a small one.</summary>
            public double Wide, High;
            /// <summary>Which of the box's corners are its group's outermost of their kind, and the group's shorter side in units.</summary>
            public bool[] Extreme; public double[,] Stand; public bool[,] Next; public double[] Upright; public double GroupWide, GroupHigh;
            public bool On => !double.IsNaN(T);
            /// <summary>A sine of the clock, -1..1; always 0 on a still frame, so a design's numbers are its still look.</summary>
            public double W(double speed, double phase = 0) => On ? Math.Sin(T * speed + phase) : 0;
            /// <summary>The upper half of that wave, 0..1.</summary>
            public double Up(double speed, double phase = 0) => Math.Max(0, W(speed, phase));
            /// <summary>How far through a cycle of this many seconds, 0..1.</summary>
            public double Loop(double period) => On ? (T / period) % 1 : 0;

            public Pencil(DrawingContext dc, int primary, Color? tint, double time)
            {
                _dc = dc; _turn = double.NaN; T = time;
                if (tint == null) return;
                double h0, s0, l0, h1, s1, l1;
                ToHsl(Rgb(primary), out h0, out s0, out l0); ToHsl(tint.Value, out h1, out s1, out l1);
                _turn = h1 - h0; _sat = s0 > 0.01 ? s1 / s0 : 1;
            }

            private static Color Rgb(int v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);

            public Color C(int rgb, double alpha = 1)
            {
                var col = Rgb(rgb);
                if (!double.IsNaN(_turn))
                {
                    double h, s, l;
                    ToHsl(col, out h, out s, out l);
                    if (s > 0.1) col = FromHsl(h + _turn, Math.Min(1, s * _sat), l);     // greys (steel, stone) stay grey
                }
                col.A = (byte)(alpha * 255);
                return col;
            }

            private static int Byte(double alpha) => alpha >= 1 ? 255 : alpha <= 0 ? 0 : (int)(alpha * 255);
            private static long InkKey(int rgb, double alpha) => ((long)rgb << 8) | (uint)Byte(alpha);
            private static long PenKey(int rgb, double thickness, double alpha) => (InkKey(rgb, alpha) << 16) | (uint)Math.Min(65535, (int)Math.Round(thickness * 200));

            public Brush B(int rgb, double alpha = 1)
            {
                long key = InkKey(rgb, alpha);
                Brush b;
                if (Inks.TryGetValue(key, out b)) return b;
                b = new SolidColorBrush(C(rgb, Byte(alpha) / 255.0)); b.Freeze();
                return Inks[key] = b;
            }
            public Pen P(int rgb, double thickness, double alpha = 1)
            {
                long key = PenKey(rgb, thickness, alpha);
                Pen p;
                if (Pens.TryGetValue(key, out p)) return p;
                p = new Pen(B(rgb, alpha), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                p.Freeze();
                return Pens[key] = p;
            }

            // What a moving frame costs is mostly the NUMBER of separate shapes handed to WPF per picture
            // (measured, see docs), so shapes drawn one after another in the same ink go out as one. Every
            // figure in a batch is wound the same way, so two that overlap fill as their union.
            private StreamGeometry _batch; private StreamGeometryContext _open;
            private long _batchFill, _batchLine; private Brush _batchBrush; private Pen _batchPen;

            private StreamGeometryContext Batch(int fill, double fillAlpha, int line, double thickness, double lineAlpha)
            {
                long kf = fill == 0 ? -1 : InkKey(fill, fillAlpha), kl = line == 0 ? -1 : PenKey(line, thickness, lineAlpha);
                if (_open != null && kf == _batchFill && kl == _batchLine) return _open;
                Flush();
                _batch = new StreamGeometry { FillRule = FillRule.Nonzero }; _open = _batch.Open();
                _batchFill = kf; _batchLine = kl;
                _batchBrush = fill == 0 ? null : B(fill, fillAlpha); _batchPen = line == 0 ? null : P(line, thickness, lineAlpha);
                return _open;
            }

            /// <summary>Hands the shapes gathered so far to WPF. Before anything drawn another way, and before a transform changes.</summary>
            public void Flush()
            {
                if (_open == null) return;
                _open.Close(); _open = null;
                _batch.Freeze();
                _dc.DrawGeometry(_batchBrush, _batchPen, _batch);
            }

            // A closed figure through these points, turned to wind clockwise on screen.
            private static void Figure(StreamGeometryContext s, double[] xy, bool filled, bool closed)
            {
                int n = xy.Length / 2;
                bool flip = false;
                if (closed)
                {
                    double area = 0;
                    for (int i = 0; i < n; i++) { int j = (i + 1) % n; area += xy[2 * i] * xy[2 * j + 1] - xy[2 * j] * xy[2 * i + 1]; }
                    flip = area < 0;
                }
                s.BeginFigure(new Point(xy[flip ? 2 * (n - 1) : 0], xy[flip ? 2 * (n - 1) + 1 : 1]), filled, closed);
                for (int i = 1; i < n; i++) { int k = flip ? n - 1 - i : i; s.LineTo(new Point(xy[2 * k], xy[2 * k + 1]), true, true); }
            }

            /// <summary>A band along the side from x0 to x1, between two distances away from the box.</summary>
            public void Bar(int rgb, double x0, double x1, double near, double far, double alpha = 1)
            {
                if (alpha <= 0 || x1 <= x0) return;
                Figure(Batch(rgb, alpha, 0, 0, 0), new[] { x0, -far, x1, -far, x1, -near, x0, -near }, true, true);
            }

            public void Poly(int fill, int line, double thickness, params double[] xy) => Figure(Batch(fill, 1, line, thickness, 1), xy, true, true);
            public void Line(int rgb, double thickness, params double[] xy) => Figure(Batch(0, 0, rgb, thickness, 1), xy, false, false);
            public void Glow(int rgb, double thickness, double alpha, params double[] xy) { if (alpha > 0) Figure(Batch(0, 0, rgb, thickness, alpha), xy, false, false); }
            public void Dot(int fill, int line, double thickness, double x, double y, double r, double alpha = 1)
            {
                if (alpha <= 0 || r <= 0) return;
                var s = Batch(fill, alpha, line, thickness, 1);
                s.BeginFigure(new Point(x - r, y), true, true);
                s.ArcTo(new Point(x + r, y), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
                s.ArcTo(new Point(x - r, y), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
            }
            public void Diamond(int fill, int line, double thickness, double x, double y, double half) =>
                Poly(fill, line, thickness, x - half, y, x, y - half, x + half, y, x, y + half);
            /// <summary>A closed shape of two curves: from the first point round to the last and straight back
            /// (a flame, a leaf). Points: start, control, tip, control, end.</summary>
            public void Curve(int fill, int line, double thickness, double x0, double y0, double cx1, double cy1, double x1, double y1, double cx2, double cy2, double x2, double y2)
            {
                var s = Batch(fill, 1, line, thickness, 1);
                double[] p = { x0, y0, cx1, cy1, x1, y1, cx2, cy2, x2, y2 };
                double area = 0;
                for (int i = 0; i < 5; i++) { int j = (i + 1) % 5; area += p[2 * i] * p[2 * j + 1] - p[2 * j] * p[2 * i + 1]; }
                bool flip = area < 0;
                s.BeginFigure(flip ? new Point(x2, y2) : new Point(x0, y0), true, true);
                s.QuadraticBezierTo(flip ? new Point(cx2, cy2) : new Point(cx1, cy1), new Point(x1, y1), true, true);
                s.QuadraticBezierTo(flip ? new Point(cx1, cy1) : new Point(cx2, cy2), flip ? new Point(x0, y0) : new Point(x2, y2), true, true);
            }
            public void Path(int fill, int line, double thickness, string data) => Geo(fill, line, thickness, Parsed(data));
            public void Geo(int fill, int line, double thickness, Geometry g, double alpha = 1)
            {
                if (alpha <= 0) return;
                Flush();
                _dc.DrawGeometry(fill == 0 ? null : B(fill, alpha), line == 0 ? null : P(line, thickness, alpha), g);
            }
            public void Oval(int fill, int line, double thickness, double x, double y, double rx, double ry)
            {
                Flush();
                _dc.DrawEllipse(B(fill), line == 0 ? null : P(line, thickness), new Point(x, y), rx, ry);
            }
            /// <summary>A ready-made picture, into this rectangle.</summary>
            public void Image(ImageSource img, double x, double y, double w, double h) { Flush(); _dc.DrawImage(img, new Rect(x, y, w, h)); }
            /// <summary>A rectangle filled with a ready-made brush.</summary>
            public void Fill(Brush b, double x, double y, double w, double h) { Flush(); _dc.DrawRectangle(b, null, new Rect(x, y, w, h)); }
            /// <summary>Closed shapes filled with a ready-made brush as one: where they overlap they are one shape.</summary>
            public void Union(Brush b, IEnumerable<double[]> all)
            {
                Flush();
                var g = new StreamGeometry { FillRule = FillRule.Nonzero };
                using (var s = g.Open()) foreach (var xy in all) Figure(s, xy, true, true);
                g.Freeze();
                _dc.DrawGeometry(b, null, g);
            }
            /// <summary>Draws through a mask: where the mask is see-through, nothing shows.</summary>
            public void Masked(Brush mask, Action draw) { Flush(); _dc.PushOpacityMask(mask); draw(); Flush(); _dc.Pop(); }
            /// <summary>Draws only what falls inside this rectangle.</summary>
            public void Clipped(Rect r, Action draw) { Flush(); _dc.PushClip(new RectangleGeometry(r)); draw(); Flush(); _dc.Pop(); }
            /// <summary>Draws fainter: 1 as it is, 0 not at all.</summary>
            public void Faded(double alpha, Action draw) { Flush(); _dc.PushOpacity(Math.Max(0, Math.Min(1, alpha))); draw(); Flush(); _dc.Pop(); }
            /// <summary>A soft light: full at its centre, fading to nothing at r.</summary>
            public void Halo(int rgb, double x, double y, double r, double alpha)
            {
                if (alpha <= 0 || r <= 0) return;
                Flush();
                long key = InkKey(rgb, alpha) | (1L << 44);
                Brush b;
                if (!Inks.TryGetValue(key, out b))
                {
                    var g = new RadialGradientBrush();
                    g.GradientStops.Add(new GradientStop(C(rgb, Math.Min(1, alpha)), 0));
                    g.GradientStops.Add(new GradientStop(C(rgb, Math.Min(1, alpha) * 0.38), 0.45));
                    g.GradientStops.Add(new GradientStop(C(rgb, 0), 1));
                    g.Freeze();
                    Inks[key] = b = g;
                }
                _dc.DrawEllipse(b, null, new Point(x, y), r, r);
            }
            /// <summary>Draws larger or smaller about the corner point.</summary>
            public void Scaled(double k, Action draw) { Flush(); _dc.PushTransform(new ScaleTransform(k, k)); draw(); Flush(); _dc.Pop(); }
            /// <summary>Draws with x and y changed over: what was drawn along a level side lies along an upright one.</summary>
            public void Turned(Action draw) { Flush(); _dc.PushTransform(new MatrixTransform(0, 1, 1, 0, 0, 0)); draw(); Flush(); _dc.Pop(); }
            /// <summary>Two patches of light running from a side's ends to its middle, once a cycle.</summary>
            public void Glint(double length, double period, double near, double far)
            {
                double q = Loop(period) / 0.4;
                if (!On || q >= 1) return;
                double x = q * (length / 2 + 12) - 12, a = 0.6 * Math.Sin(Math.PI * q);
                Bar(0xFFFFFF, Math.Max(0, x), Math.Min(length / 2, x + 11), near, far, a);
                Bar(0xFFFFFF, Math.Max(length / 2, length - x - 11), Math.Min(length, length - x), near, far, a);
            }

            /// <summary>The square that closes two sides' bands at a corner, out to a distance.</summary>
            public void Mitre(int rgb, double far) => Poly(rgb, 0, 0, -far, -far, 1, -far, 1, 1, -far, 1);

            /// <summary>Draws twice: as given, and mirrored in the corner's diagonal.</summary>
            public void Twice(Action draw)
            {
                draw();
                Flush();
                _dc.PushTransform(new MatrixTransform(0, 1, 1, 0, 0, 0));
                draw();
                Flush();
                _dc.Pop();
            }

            private static void ToHsl(Color c, out double h, out double s, out double l)
            {
                double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
                double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
                l = (max + min) / 2; h = 0; s = 0;
                if (d < 1e-6) return;
                s = d / (1 - Math.Abs(2 * l - 1));
                h = max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
            }

            private static Color FromHsl(double h, double s, double l)
            {
                h = ((h % 360) + 360) % 360;
                double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = l - c / 2;
                double r = 0, g = 0, b = 0;
                if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; }
                else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
                return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
            }
        }

        // ── The designs ────────────────────────────────────────────────────────────────────────

        // Where the frame steps from one joined box to the other, a design's Joint draws about the step's point,
        // x to the right and y down as on screen (never mirrored, so the two boxes of the seam draw the same
        // thing in the same place and neither can hide the other's half). It is told which quarter round the
        // point is open, where the two boxes' rails cross.
        private const int RightBelow = 0, LeftBelow = 1, RightAbove = 2, LeftAbove = 3;

        private sealed class Design
        {
            public string Name;
            public double Boost = 1;             // drawn this much larger than its numbers say
            public double Fps = 6;               // pictures a second when moving: 6 for a slow swell, 8 to 10 where something travels or flickers
            public double Outset;               // the furthest it reaches from the box, in units
            public int Primary;                 // the colour a tint replaces; the others turn with it
            public int Fillet;                  // fills the rounded corner's sliver; 0 = leave it open
            public Action<Pencil, double> Edge; // (pencil, the side's length in units)
            public Action<Pencil> Corner;
            public Action<Pencil, Run> Grow;    // what grows along a run of the group's outline (see Run); called for each of a box's open sides, once per phase
            public bool Layered;                // it moves in its light and its even phases alone: a moving frame draws only those again
            public int Phases = 1;              // the last phase of its growth; those past 1 lie over all the rest, each a layer of its own
            public Func<double, double> Light;  // all its light does is swell: how strong it is at a second of the clock (drawn once then)
            public bool Growth;                 // PanelFrameGrowth changes how much of it there is
            public Action<Pencil, int> Joint;   // (pencil, the open quarter) where the frame steps between joined boxes; null = nothing there
            public double Slot;                 // a gap between boxes up to this wide (units) gets no frame; 0 = 0.7 of Outset
            public double GroupRef, GroupRefHigh;  // drawn smaller, all alike, on a group narrower or lower than this (units at the standard size); 0 = never
            public string[] Parts;              // what a player may switch off, as setting words; the design asks Part("Name.Word")
        }

        private static Design Find(string name)
        {
            if (string.IsNullOrEmpty(name) || name == "None" || Array.IndexOf(Names, name) < 0) return null;
            foreach (var d in Designs) if (d.Name == name) return d;
            foreach (var d in More) if (d.Name == name) return d;
            foreach (var d in Groves) if (d.Name == name) return d;
            foreach (var d in S15s) if (d.Name == name) return d;
            return null;
        }

        // How many of something fit along a side at about this spacing, and where the i-th one sits:
        // evenly spread, so the row is the same read from either end.
        private static int Count(double length, double spacing, int least = 1) => Math.Max(least, (int)Math.Round(length / spacing));
        private static double At(int i, int n, double length) => (i + 0.5) * length / n;
        // The i-th one's distance from the nearer end: a phase taken from it runs the same from both ends.
        private static int Sym(int i, int n) => Math.Min(i, n - 1 - i);

        // A tendril that leaves the corner along one side and curls away from the box.
        private static void Curl(Pencil c, int dark, int light, double k)
        {
            string d = string.Format(CultureInfo.InvariantCulture,
                "M {0},{1} C {2},{3} {4},{5} {6},{7} C {8},{9} {10},{11} {12},{13} C {14},{15} {16},{17} {18},{19}",
                7 * k, -3 * k, -3 * k, -3.5 * k, -9 * k, -6 * k, -9.5 * k, -11 * k,
                -9.8 * k, -15.5 * k, -4.2 * k, -15.5 * k, -4.5 * k, -11.5 * k,
                -4.7 * k, -9.5 * k, -7 * k, -9.6 * k, -6.8 * k, -11.2 * k);
            c.Path(0, dark, 2.6 * k, d);
            c.Path(0, light, 0.7 * k, d);
        }

        private static readonly Design[] Designs =
        {
            // Tavern brass: a gold rail with bolted corner plates (Kobolds and Catacombs' bolts).
            new Design
            {
                Name = "Brass", Fps = 10, Outset = 8.5, Primary = 0xB88A2E, Fillet = 0x6B4E16,
                Edge = (c, L) =>
                {
                    c.Bar(0x2A1C08, 0, L, -1, 5.6); c.Bar(0x9A7426, 0, L, -1, 5);
                    c.Bar(0x6B4E16, 0, L, -1, 0.6); c.Bar(0xF0D078, 0, L, 2.6, 3.8);
                    c.Glint(L, 5, 0.6, 4.8);      // the gold catches the light
                },
                Corner = c =>
                {
                    c.Poly(0xB88A2E, 0x2A1C08, 0.8, -8, -8, 12, -8, 12, 1, 1, 1, 1, 12, -8, 12);
                    c.Line(0xF0D078, 0.7, -6.6, 10.6, -6.6, -6.6, 10.6, -6.6);
                    c.Dot(0xF0D078, 0x2A1C08, 0.7, -3.5, -3.5, 2.3); c.Dot(0xFFFFFF, 0, 0, -4.2, -4.2, 0.8 + 0.9 * c.Up(1.26, 2), 0.7);
                    c.Twice(() => c.Dot(0x6B4E16, 0x2A1C08, 0.5, 8.6, -3.5, 1.3));
                }
            },
            // Witchwood: a dark bramble rail, thorns along it, a tendril curling off every corner.
            new Design
            {
                Name = "Thorns", Outset = 16, Primary = 0x9A6B4A, Fillet = 0x3A2420,
                Edge = (c, L) =>
                {
                    c.Bar(0x3A2420, 0, L, -1, 4); c.Bar(0x9A6B4A, 0, L, 2.2, 3.2);
                    int n = Count(L, 44);
                    for (int i = 0; i < n; i++) { double x = At(i, n, L); c.Poly(0x5A3A2C, 0xC79A6B, 0.5, x - 3, -3.5, x, -(10 + 1.6 * c.W(1.4, Sym(i, n) * 1.1)), x + 3, -3.5); }
                },
                Corner = c =>
                {
                    c.Mitre(0x3A2420, 4);
                    c.Twice(() => Curl(c, 0x5A3A2C, 0xC79A6B, 1));
                    double tip = 8.5 + 1.4 * c.W(1.4, 0.6);
                    c.Poly(0x5A3A2C, 0xC79A6B, 0.5, -2, -5, -tip, -tip, -5, -2);
                }
            },
            // Vines: a green stem winding along every side, a pair of leaves on each crest.
            new Design
            {
                Name = "Vines", Outset = 13.5, Primary = 0x3E8E35, Fillet = 0x1E3B1A,
                Edge = (c, L) =>
                {
                    c.Bar(0x1E3B1A, 0, L, -1, 1.6);
                    int k = Count(L, 34);
                    var pts = new List<double>();
                    for (double x = 0; x <= L + 0.01; x += Math.Min(2, L)) { pts.Add(Math.Min(x, L)); pts.Add(-(4 + (2.6 + 0.6 * c.W(1.1)) * Math.Cos(2 * Math.PI * k * (x - L / 2) / L))); }
                    var stem = pts.ToArray();
                    c.Line(0x2C6A26, 2.4, stem); c.Line(0x8FD46A, 0.7, stem);
                    for (int j = -k; j <= k; j++)
                    {
                        // Crests sit a whole wave apart, counted out from the middle.
                        double x = L / 2 + j * L / k;
                        if (x < 6 || x > L - 6) continue;
                        foreach (int side in new[] { -1, 1 })
                            c.Curve(0x4FAE3F, 0x1E3B1A, 0.5, x, -6, x + side * 5, -8,
                                x + side * (6.5 + 0.8 * c.W(1.1, 0.8)), -(12.5 + 1.5 * c.W(1.1, 0.8)), x + side * 1.5, -11, x, -6);
                    }
                },
                Corner = c =>
                {
                    c.Mitre(0x1E3B1A, 1.6);
                    c.Twice(() => Curl(c, 0x2C6A26, 0x8FD46A, 0.78));
                    c.Scaled(1 + 0.1 * c.W(1.1, 0.8), () =>
                    {
                        c.Path(0x4FAE3F, 0x1E3B1A, 0.5, "M -1.5,-1.5 Q -10,-3.5 -11.5,-11.5 Q -3.5,-10 -1.5,-1.5 Z");
                        c.Line(0x8FD46A, 0.5, -2.5, -2.5, -9.5, -9.5);
                    });
                }
            },
            // The Frozen Throne: a rail of ice, crystals bursting from the corners and the middles.
            new Design
            {
                Name = "Ice", Outset = 15, Primary = 0x9ADBF7, Fillet = 0x153B5C,
                Edge = (c, L) =>
                {
                    c.Bar(0x153B5C, 0, L, -1, 4.2); c.Bar(0x9ADBF7, 0, L, -0.2, 3.4); c.Bar(0xE9F8FF, 0, L, 2.2, 2.9);
                    double m = L / 2;
                    int n = Count(L, 58);
                    for (int i = 0; i < n; i++)
                    {
                        double x = At(i, n, L);
                        if (L >= 70 && Math.Abs(x - m) < 16) continue;
                        c.Poly(0xBFE9FB, 0x153B5C, 0.5, x - 2.4, -3.2, x, -7.5, x + 2.4, -3.2);
                        Star(c, 0xFFFFFF, 0, x, -7.5, 2.6 * c.Up(2.1, Sym(i, n) * 1.7));
                    }
                    if (L < 70) return;
                    foreach (int s in new[] { -1, 1 }) c.Poly(0x9ADBF7, 0x153B5C, 0.5, m + s * 2.5, -3.2, m + s * 9.5, -8.5, m + s * 8, -3.2);
                    c.Poly(0xBFE9FB, 0x153B5C, 0.6, m - 3.4, -3.2, m, -11.5, m + 3.4, -3.2);
                    c.Line(0xFFFFFF, 0.5, m, -4, m, -10);
                    Star(c, 0xFFFFFF, 0, m, -11.5, 3.4 * c.Up(2.1, 2.6));
                },
                Corner = c =>
                {
                    c.Mitre(0x153B5C, 4.2);
                    c.Twice(() => c.Poly(0x9ADBF7, 0x153B5C, 0.6, 6.5, -3.4, 3, -15, -0.5, -4));
                    c.Poly(0xBFE9FB, 0x153B5C, 0.6, 2, -4, -14, -14, -4, 2, -1, -1);
                    c.Line(0xFFFFFF, 0.6, -2.5, -2.5, -12, -12);
                    Star(c, 0xFFFFFF, 0, -13.5, -13.5, 3.8 * c.Up(2.1, 4.4));
                }
            },
            // Karazhan: silver and violet, a red gem set in every corner bracket and every middle.
            new Design
            {
                Name = "Gems", Boost = 1.35, Outset = 9.5, Primary = 0xD8263C, Fillet = 0x2E2147,
                Edge = (c, L) =>
                {
                    c.Bar(0x2E2147, 0, L, -1, 5); c.Bar(0xB9B4C9, 0, L, -0.2, 4.2); c.Bar(0xEDEAF5, 0, L, 2.6, 3.4);
                    if (L < 60) return;
                    double m = L / 2;
                    c.Poly(0xB9B4C9, 0x2E2147, 0.6, m - 9, -4.2, m - 5, -8, m + 5, -8, m + 9, -4.2);
                    c.Dot(0xFF5A6E, 0, 0, m, -4, 5.6, 0.4 * c.Up(1.8));
                    c.Diamond(0xD8263C, 0x5A0E18, 0.6, m, -4, 3.2);
                    c.Line(0xFFB3BD, 0.6, m - 1.6, -4.4, m, -6);
                    Star(c, 0xFFFFFF, 0, m - 1, -5, 2.4 * c.Up(1.8, -0.7));
                },
                Corner = c =>
                {
                    c.Poly(0xB9B4C9, 0x2E2147, 0.8, -9, -9, 16, -9, 12, 1, 1, 1, 1, 12, -9, 16);
                    c.Line(0xEDEAF5, 0.7, -7.6, 11.5, -7.6, -7.6, 11.5, -7.6);
                    c.Dot(0xFF5A6E, 0, 0, -3.6, -3.6, 5, 0.4 * c.Up(1.8, 1.6));
                    c.Diamond(0xD8263C, 0x5A0E18, 0.7, -3.6, -3.6, 3.4);
                    c.Line(0xFFB3BD, 0.6, -5.4, -4, -3.6, -5.8);
                    Star(c, 0xFFFFFF, 0, -4.6, -4.6, 2.6 * c.Up(1.8, 0.9));
                }
            },
            // The Boomsday Project: riveted steel plate with chamfered corners and a red line.
            new Design
            {
                Name = "Steel", Boost = 1.3, Outset = 9.5, Primary = 0xB33A2E, Fillet = 0x1B1F26,
                Edge = (c, L) =>
                {
                    c.Bar(0x1B1F26, 0, L, -1, 6.6); c.Bar(0x7E8794, 0, L, -0.2, 6); c.Bar(0xC3CAD6, 0, L, 4.6, 5.4);
                    c.Bar(0xB33A2E, 0, L, -0.2, 1.1); c.Bar(0xFF7A62, 0, L, -0.2, 1.1, c.Up(2.2));
                    int n = Count(L, 38);
                    for (int i = 0; i < n; i++) { double x = At(i, n, L); c.Dot(0x2A303A, 0, 0, x, -3, 1.25); c.Dot(0xDDE3EC, 0, 0, x - 0.4, -3.4, 0.45); }
                },
                Corner = c =>
                {
                    c.Poly(0x8C95A3, 0x1B1F26, 0.8, -4.5, -9.5, 14, -9.5, 14, 1, 1, 1, 1, 14, -9.5, 14, -9.5, -4.5);
                    c.Line(0xC3CAD6, 0.7, -8.2, 12.5, -8.2, -4, -4, -8.2, 12.5, -8.2);
                    double turn = -Math.PI / 4 + (c.On ? c.T * 0.7 : 0), sx = 1.85 * Math.Cos(turn), sy = 1.85 * Math.Sin(turn);
                    c.Dot(0x4A525E, 0x1B1F26, 0.7, -3.6, -3.6, 2.6); c.Line(0x1B1F26, 0.9, -3.6 - sx, -3.6 - sy, -3.6 + sx, -3.6 + sy);
                    c.Twice(() => { c.Dot(0x2A303A, 0, 0, 10, -4.2, 1.25); c.Dot(0xDDE3EC, 0, 0, 9.6, -4.6, 0.45); });
                }
            },
            // Tombs of Terror: sandstone steps with turquoise inlay.
            new Design
            {
                Name = "Sandstone", Boost = 1.3, Outset = 10, Primary = 0x2FA6A0, Fillet = 0x4A3414,
                Edge = (c, L) =>
                {
                    c.Bar(0x4A3414, 0, L, -1, 5.6); c.Bar(0xCFA75C, 0, L, -0.2, 5); c.Bar(0xE9CE8E, 0, L, 3.4, 4.3);
                    c.Bar(0x2FA6A0, 0, L, 0.4, 1.5); c.Bar(0xA8FFF6, 0, L, 0.4, 1.5, 0.6 * c.Up(0.9, 1.5));
                    if (L < 60) return;
                    double m = L / 2, lift = 1.2 * c.W(0.9);
                    c.Poly(0xCFA75C, 0x4A3414, 0.6, m - 10, -5, m - 10, -7.3, m + 10, -7.3, m + 10, -5);
                    c.Poly(0xCFA75C, 0x4A3414, 0.6, m - 5.5, -6.4, m - 5.5, -9.6 - lift, m + 5.5, -9.6 - lift, m + 5.5, -6.4);
                    c.Diamond(0x2FA6A0, 0x145450, 0.5, m, -7.9 - lift, 1.7);
                },
                Corner = c =>
                {
                    c.Poly(0xCFA75C, 0x4A3414, 0.8, -10, -10, 5, -10, 5, -8, 10, -8, 10, 1, 1, 1, 1, 10, -8, 10, -8, 5, -10, 5);
                    c.Line(0xE9CE8E, 0.7, -8.7, 3.6, -8.7, -8.7, 3.6, -8.7);
                    c.Poly(0x2FA6A0, 0x145450, 0.5, -7.4, -7.4, -1.6, -7.4, -7.4, -1.6);
                }
            },
            // Circuit: a thin lit trace standing off the box, brackets at the corners, ticks between.
            new Design
            {
                Name = "Circuit", Fps = 10, Outset = 9, Primary = 0x5FE1FF, Fillet = 0,
                Edge = (c, L) =>
                {
                    c.Bar(0x5FE1FF, 0, L, 1.4, 5.6, 0.16); c.Bar(0x5FE1FF, 0, L, 3, 3.9);
                    int n = Count(L, 26, 2);
                    for (int i = 1; i < n; i++) { double x = i * L / n; c.Bar(0x5FE1FF, x - 0.45, x + 0.45, 3.9, 6.2, 0.85); }
                    if (c.On)
                    {
                        double p = c.Loop(3.2) * (L / 2);
                        c.Bar(0xFFFFFF, Math.Max(0, p - 5), p, 2.5, 4.4, 0.9); c.Bar(0xFFFFFF, L - p, Math.Min(L, L - p + 5), 2.5, 4.4, 0.9);
                    }
                    if (L >= 80) { double m = L / 2; c.Bar(0x0B1A22, m - 15, m + 15, 2.4, 6.6); c.Bar(0x5FE1FF, m - 13, m + 13, 3, 5.8); c.Bar(0x0B1A22, m - 0.6, m + 0.6, 3, 5.8); }
                },
                Corner = c =>
                {
                    c.Poly(0x5FE1FF, 0, 0, -8, -8, 16, -8, 16, -1.2, -1.2, -1.2, -1.2, 16, -8, 16);
                    c.Poly(0x0B1A22, 0, 0, -6.6, -6.6, 14.6, -6.6, 14.6, -2.6, -2.6, -2.6, -2.6, 14.6, -6.6, 14.6);
                    c.Poly(0x5FE1FF, 0, 0, -5.8, -5.8, 14, -5.8, 14, -3, -3, -3, -3, 14, -5.8, 14);
                    c.Dot(0x0B1A22, 0, 0, -4.4, -4.4, 1.5); c.Dot(0xE8FBFF, 0, 0, -4.4, -4.4, 0.8 + 0.6 * c.Up(1.96, 1.2));
                }
            },
            // Dalaran: a violet band, a ring of arcane light at every corner, runes hanging off the sides.
            new Design
            {
                Name = "Arcane", Outset = 12, Primary = 0xE86BF0, Fillet = 0x1E0F38,
                Edge = (c, L) =>
                {
                    c.Bar(0x1E0F38, 0, L, -1, 3.6); c.Bar(0x5B2F96, 0, L, -0.2, 3); c.Bar(0xE86BF0, 0, L, 3, 3.7);
                    int n = Count(L, 30);
                    for (int i = 0; i < n; i++)
                    {
                        double x = At(i, n, L);
                        bool middle = L >= 60 && Math.Abs(x - L / 2) < 1;
                        double drift = c.W(1.5, Sym(i, n) * 0.9), y = -(7.4 + 1.1 * drift);
                        c.Dot(0xE86BF0, 0, 0, x, y, (middle ? 4.6 : 3) + 0.8 * drift, 0.25 + 0.15 * drift);
                        c.Diamond(0xF3A5F7, 0x1E0F38, 0.4, x, y, middle ? 2.7 : 1.5);
                    }
                },
                Corner = c =>
                {
                    c.Mitre(0x1E0F38, 3.6);
                    c.Geo(0, 0x8A4FD0, 2.2, Arc(6.4)); c.Geo(0, 0xE86BF0, 1.2, Arc(10));
                    c.Geo(0, 0xFFFFFF, 1.2, Arc(10), 0.7 * c.Up(1.5, 2));
                    c.Dot(0xE86BF0, 0, 0, -8.4, -8.4, 4.4 + 1.4 * c.W(1.5, 2), 0.25);
                    c.Diamond(0xF3A5F7, 0x1E0F38, 0.5, -8.4, -8.4, 2.8);
                }
            },
            // Ashes of Outland: slate blocks with fel light showing through the joints.
            new Design
            {
                Name = "Fel", Boost = 1.4, Outset = 8.5, Primary = 0x7CFF4F, Fillet = 0x1F5A14,
                Edge = (c, L) =>
                {
                    c.Bar(0x7CFF4F, 0, L, 3.5, 8, 0.14 + 0.1 * c.W(1.2)); c.Bar(0x1F5A14, 0, L, -1, 4.6); c.Bar(0x7CFF4F, 0, L, 0.2, 4);
                    int n = Count(L, 20);
                    double w = L / n;
                    // Every block, then every block's highlight: one ink at a time goes out as one shape.
                    for (int pass = 0; pass < 2; pass++)
                        for (int i = 0; i < n; i++)
                        {
                            bool tall = Sym(i, n) % 2 == 0;
                            double h = (tall ? 6.4 : 5.2) + 0.8 * c.W(1.2, tall ? 0 : Math.PI), x0 = i * w + 0.55, x1 = (i + 1) * w - 0.55;
                            if (pass == 0) c.Poly(0x6B7384, 0x0C0E12, 0.5, x0, -0.4, x0, -h, x1, -h, x1, -0.4);
                            else c.Bar(0xA4ADBF, x0 + 0.9, x1 - 0.9, h - 1.4, h - 0.7);
                        }
                },
                Corner = c =>
                {
                    c.Poly(0x7A8296, 0x0C0E12, 0.7, -8.5, -8.5, 6, -8.5, 6, 1, 1, 1, 1, 6, -8.5, 6);
                    c.Line(0xA4ADBF, 0.7, -7.3, 4.8, -7.3, -7.3, 4.8, -7.3);
                    c.Dot(0x7CFF4F, 0, 0, -4, -4, 5, 0.3 * c.Up(1.2));
                    c.Line(0x7CFF4F, 1.1, -6.6, -6.6, -1.4, -1.4);
                    c.Twice(() => c.Line(0x7CFF4F, 0.8, -4.2, -4.2, -1.6, -6.4));
                }
            },
        };

        // Three quarters of a ring around the corner point: everything but the quarter inside the box.
        private static Geometry Arc(double r)
        {
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(new Point(r, 0), false, false);
                s.ArcTo(new Point(0, r), new Size(r, r), 0, true, SweepDirection.Counterclockwise, true, true);
            }
            g.Freeze();
            return g;
        }
    }
}
