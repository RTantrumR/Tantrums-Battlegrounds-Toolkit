using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HsbgCardLookup.Ui
{
    // S15: the owner's picture of a stone frame held by four old gods, one at each corner, a crown on top, tusks
    // and a rune below, keystones on the sides and a green glow under it all. Every piece was cut from the picture
    // and kept as our own map (Frames\s15.bin: per piece a palette, an ink per pixel and an alpha); PanelFrameS15Map.cs
    // says where each piece goes, already turned the way its corner or side draws it.
    //
    // What goes where:
    //   - rails along every open side (a tile laid end to end, every other one turned round) and a square of rail
    //     where two meet at a corner; a gem plate at every corner that turns outwards;
    //   - a god only at the four outermost corners of a group of boxes, and only where the corner's sides can hold it;
    //   - on a group's outermost runs: the crown in the middle of the top (the crown alone on a shorter one), the
    //     tusks in the middle of the bottom, a keystone in the middle of each side; a gem near each end of a side;
    //   - on a moving frame, the glow under everything.
    public sealed partial class PanelFrame
    {
        private static readonly Dictionary<int, Brush> S15Brushes = new Dictionary<int, Brush>();
        private const double S15Core = 67.2, S15Fade = 33.6;    // the glow: how far a corner's piece reaches along a run, and over how much of that it hands over to the side's
        private const double S15Half = 121;         // half the picture's box: how far its tusks' corners stand from the middle
        // The keystones, smaller than in the picture and pressed towards the box (owner: at the picture's size they
        // reached too far out, over the game's leaderboard), scaled about the box's edge so they stay centred. Moved out
        // until their inner tips end at that edge: further in they lie over the marks on the sidebar's rows.
        private const double S15KeyScale = 0.55, S15KeyIn = -5;
        // What a god needs of a side that is shorter than its whole group (the turn counter's beside a tall box), in units: alone
        // on it, or sharing it with the god at its other end. Less, and it is left out: it would hang off the side's end. On a
        // group that is small as a whole the frame is smaller and they all stay.
        private const double S15GodAcross = 171, S15GodsAcross = 180, S15GodUp = 110, S15GodsUp = 198;
        // The slab above the top rail is the picture's backdrop between its crown and its two gods. On a top longer than
        // this, or beside a corner too small for its god, they do not cover it and it would lie there as a thick bare bar: the top wears its lip alone, as the bottom does.
        private const double S15SlabMost = 300;
        // The crown's wings: what a top has to have beyond them, and the smallest share of their size they are drawn at.
        private const double S15WingsRoom = 14, S15WingsLeast = 0.6;
        // A side shorter than this (about a god's reach) has no room for the carved rail: it wears the rail's inner lip alone, as deep as the top's.
        private const double S15SideLeast = 90, S15LipL = 9, S15LipR = 6.9;
        private const double S15LightNone = 26, S15LightFull = 44;      // how near a corner a side's light line is out, and fully lit
        private const double S15DentAt = 49, S15CarvingRoom = 23, S15CarvingStep = 42;      // a dent's place from its corner; the least room for one carving; how far apart several stand

        private sealed class S15Piece { public int W, H, Mode; public long At; public int Length; }
        private static S15Piece[] _s15;                 // where each piece lies in the file
        private static BitmapSource[] _s15Bits;         // the pieces drawn so far, at the size in use
        private static double _s15Unit;                 // what they are unpacked for: pixels on screen to a design unit

        private const double S15Finer = 2.5;            // at 1.5 the gods' finest lines were visibly softer
        // A piece is unpacked when it is first drawn, finer than it is drawn by S15Finer (the picture holds about five
        // pixels to a unit: all of it at that size took 20 MB, and every picture of the frame was scaled down from it).
        private static BitmapSource S15Bit(int i)
        {
            if (_s15 == null) _s15 = S15Index();
            if (i >= _s15.Length) return null;
            return _s15Bits[i] ?? (_s15Bits[i] = S15Unpack(_s15[i], S15At[i]));
        }

        // Before a frame is drawn at this many pixels to a unit. The largest in use counts, in steps of a quarter, so a
        // box being resized does not unpack them again each time.
        private static void S15Fit(double unit)
        {
            if (unit <= _s15Unit) return;
            S15Forget();
            _s15Unit = 0.3;
            while (_s15Unit < unit) _s15Unit *= 1.25;
        }
        // The design or its size was changed: unpacked again for what is drawn next, or not at all.
        private static void S15Forget()
        {
            _s15Unit = 0;
            if (_s15Bits != null) _s15Bits = new BitmapSource[_s15Bits.Length];
            S15Brushes.Clear();
        }

        private static Stream S15File()
        {
            var asm = typeof(PanelFrame).Assembly;
            foreach (string n in asm.GetManifestResourceNames())
                if (n.EndsWith("Frames.s15.bin", StringComparison.OrdinalIgnoreCase)) return asm.GetManifestResourceStream(n);
            return null;
        }

        private static S15Piece[] S15Index()
        {
            var all = new S15Piece[0];
            try
            {
                using (var s = S15File())
                using (var br = new BinaryReader(s))
                {
                    if (new string(br.ReadChars(4)) == "S15N")
                    {
                        var read = new S15Piece[br.ReadUInt16()];
                        for (int i = 0; i < read.Length; i++)
                        {
                            var p = read[i] = new S15Piece { W = br.ReadUInt16(), H = br.ReadUInt16(), Mode = br.ReadByte(), At = s.Position };
                            if (p.Mode == 0) s.Seek(768, SeekOrigin.Current);
                            p.Length = br.ReadInt32();
                            s.Seek(p.Length, SeekOrigin.Current);
                        }
                        all = read;
                    }
                }
            }
            catch { }
            _s15Bits = new BitmapSource[all.Length];
            return all;
        }

        // A piece is kept one of two ways: exact (every pixel's colour and alpha, for the gods and the corners, whose small
        // detail a palette blunts) or mapped (a palette of 256 inks, an ink per pixel, an alpha of 16 steps).
        private static BitmapSource S15Unpack(S15Piece piece, double[] at)
        {
            try
            {
                int w = piece.W, h = piece.H, n = w * h;
                byte[] pal = null;
                var raw = new byte[piece.Mode == 1 ? 4 * n : n + (n + 1) / 2];
                using (var s = S15File())
                {
                    s.Position = piece.At;
                    if (piece.Mode == 0) { pal = new byte[768]; s.Read(pal, 0, 768); }
                    s.Seek(4 + 2, SeekOrigin.Current);          // past the length and the zlib header: DeflateStream reads the raw stream
                    using (var ds = new DeflateStream(s, CompressionMode.Decompress))
                        for (int got = 0, k; got < raw.Length && (k = ds.Read(raw, got, raw.Length - got)) > 0; got += k) { }
                }
                var px = new int[n];
                if (piece.Mode == 1)
                {
                    // exact: four planes (blue, green, red, alpha), each row kept as differences from the pixel before
                    for (int pl = 0; pl < 4; pl++)
                        for (int y = 0; y < h; y++)
                        {
                            int row = pl * n + y * w; byte run = 0;
                            for (int x = 0; x < w; x++) { run += raw[row + x]; raw[row + x] = run; }
                        }
                    for (int p = 0; p < n; p++)
                    {
                        int a = raw[3 * n + p];
                        if (a == 0) continue;
                        px[p] = (a << 24) | ((raw[2 * n + p] * a / 255) << 16) | ((raw[n + p] * a / 255) << 8) | (raw[p] * a / 255);
                    }
                }
                else
                    for (int p = 0; p < n; p++)
                    {
                        int lv = (raw[n + (p >> 1)] >> ((p & 1) == 0 ? 4 : 0)) & 15;
                        if (lv == 0) continue;
                        int a = lv * 17, k = raw[p] * 3;
                        px[p] = (a << 24) | ((pal[k + 2] * a / 255) << 16) | ((pal[k + 1] * a / 255) << 8) | (pal[k] * a / 255);
                    }
                int wide = (int)Math.Ceiling(at[2] * _s15Unit * S15Finer), high = (int)Math.Ceiling(at[3] * _s15Unit * S15Finer);
                if (wide < w * 0.9 && high < h * 0.9)
                {
                    px = Turned(Narrowed(Turned(Narrowed(px, w, h, wide), wide, h), h, wide, high), high, wide);
                    w = wide; h = high;
                }
                var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }

        // A picture (alpha multiplied in) made narrower: each new pixel is the mean of the stretch it covers.
        private static int[] Narrowed(int[] px, int w, int h, int wide)
        {
            var to = new int[wide * h];
            double step = (double)w / wide;
            for (int x = 0; x < wide; x++)
            {
                double from = x * step, end = Math.Min(w, from + step);
                int first = (int)from, last = Math.Min(w - 1, (int)Math.Ceiling(end) - 1);
                for (int y = 0; y < h; y++)
                {
                    double a = 0, r = 0, g = 0, b = 0;
                    for (int i = first; i <= last; i++)
                    {
                        int p = px[y * w + i];
                        if (p == 0) continue;
                        double part = Math.Min(end, i + 1) - Math.Max(from, i);
                        a += ((p >> 24) & 255) * part; r += ((p >> 16) & 255) * part; g += ((p >> 8) & 255) * part; b += (p & 255) * part;
                    }
                    if (a > 0) to[y * wide + x] = ((int)(a / step + 0.5) << 24) | ((int)(r / step + 0.5) << 16) | ((int)(g / step + 0.5) << 8) | (int)(b / step + 0.5);
                }
            }
            return to;
        }
        // Rows for columns.
        private static int[] Turned(int[] px, int w, int h)
        {
            var to = new int[px.Length];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) to[x * h + y] = px[y * w + x];
            return to;
        }

        // A piece at its place, k times its size about the point the caller stands at.
        private static void S15(Pencil c, int i, double k = 1)
        {
            var bit = S15Bit(i);
            var a = S15At[i];
            if (bit != null) c.Image(bit, a[0] * k, a[1] * k, a[2] * k, a[3] * k);
        }

        // Which corners have their god: those whose sides can hold it. Two that would have to share a side too short for both
        // both stay away, and one alone on the whole group does too.
        private static bool S15God(Pencil c, int i)
        {
            if (c.Stand == null || !Part("S15.Gods")) return false;
            Func<int, int, double, bool> holds = (k, up, need) => c.Stand[k, up] >= Math.Min(need, 0.9 * (up == 0 ? c.GroupWide : c.GroupHigh));
            var here = new bool[4];
            for (int k = 0; k < 4; k++) here[k] = holds(k, 0, S15GodAcross) && holds(k, 1, S15GodUp);
            var stays = (bool[])here.Clone();
            for (int k = 0; k < 4; k++)
                if ((c.Next[k, 0] && here[k ^ 1] && !holds(k, 0, S15GodsAcross)) || (c.Next[k, 1] && here[k ^ 2] && !holds(k, 1, S15GodsUp))) stays[k] = false;
            return stays[i] && stays.Count(x => x) > 1;
        }

        private static bool S15HasKey(Run run)
        {
            var k = S15At[run.Side == 2 ? S15KeyL : S15KeyR];
            return Part("S15.Keystones") && run.Longest && run.Length >= k[3] * S15KeyScale + 80 && run.Room > -k[0] * S15KeyScale - S15KeyIn + 4;
        }

        // Where along the run its keystone stands: level with the other side's, or as near to that as it fits.
        private static double S15KeyPlace(Run run)
        {
            double half = S15At[run.Side == 2 ? S15KeyL : S15KeyR][3] * S15KeyScale / 2;
            double least = half + (run.StartCorner ? 24 : 12), most = run.Length - half - (run.EndCorner ? 24 : 12);
            return least > most ? run.Length / 2 : Math.Max(least, Math.Min(most, run.Level));
        }

        // What is carved into a side rail, each piece whole and the way round the picture has it: a dent between a corner
        // and its gem, the curved bands that run in under the keystone, and the two carvings by turns in the room left.
        private static void S15Carvings(Pencil c, Run run)
        {
            bool left = run.Side == 2;
            int kind = left ? 0 : 1, dent = left ? S15DentL : S15DentR, arc = left ? S15ArcL : S15ArcR, glyph = left ? S15GlyphLA : S15GlyphRA;
            // All of it stands where the group's longest upright rail has it (Run.RefFrom); what falls off this run is cut off.
            double R = run.RefFrom, L = run.RefLength, gem = S15At[left ? S15GemTL : S15GemTR][1] + S15At[left ? S15GemTL : S15GemTR][3];
            Action<int, double> put = (piece, at) =>
            {
                var a = S15At[piece]; double on = R + at, from = on + a[1], to = from + a[3];
                if (to <= 0 || from >= run.Length || to <= run.Offset || from >= run.Offset + run.Own) return;
                run.At(on, kind, () =>
                {
                    if (from >= 0 && to <= run.Length) S15(c, piece);
                    else c.Clipped(new Rect(-60, -on, 120, run.Length), () => S15(c, piece));
                });
            };
            // the gems are there on a rail of this length (Grow)
            bool gems = L >= 2 * gem + 20;
            double lo = !run.RefStart ? 4 : gems ? gem : 16, hi = L - (!run.RefEnd ? 4 : gems ? gem : 16);
            if (gems && run.RefStart) put(dent, S15DentAt);
            if (gems && run.RefEnd) put(dent, L - S15DentAt);
            Action<double, double, int> row = (from, to, first) =>
            {
                int n = to - from < S15CarvingRoom ? 0 : Math.Max(1, (int)((to - from) / S15CarvingStep));
                for (int i = 0; i < n; i++) put(glyph + (first + i) % 2, from + (i + 0.5) * (to - from) / n);
            };
            // Without a keystone of its own a shorter run still leaves the other side's its place.
            var k = S15At[left ? S15KeyL : S15KeyR];
            bool mine = S15HasKey(run), its = run.RefLength > run.Length + 1 && Part("S15.Keystones") && L >= k[3] * S15KeyScale + 80;
            if (!mine && !its) { row(lo, hi, 0); return; }
            double mid = mine ? S15KeyPlace(run) - R : L / 2, top = mid + S15At[arc][1], bottom = top + S15At[arc][3];
            if (mine && top >= lo && bottom <= hi) put(arc, mid);
            else if (top < lo || bottom > hi) { top = mid + k[1] * S15KeyScale; bottom = top + k[3] * S15KeyScale; }
            row(lo, top, 0); row(bottom, hi, 1);
        }

        // A piece as a brush laid end to end along a side, every other copy turned round.
        private static Brush S15Tile(int i, bool upright)
        {
            Brush b;
            if (S15Brushes.TryGetValue(i, out b)) return b;
            var bit = S15Bit(i);
            if (bit == null) return null;
            var a = S15At[i];
            b = new ImageBrush(bit)
            {
                TileMode = upright ? TileMode.FlipY : TileMode.FlipX, Stretch = Stretch.Fill,
                ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(a[0], a[1], a[2], a[3]),
            };
            b.Freeze();
            return S15Brushes[i] = b;
        }

        // How strongly a side's glow shows along a run: not at all next to a corner (the corner's piece is there),
        // handing over to it in the stretch before, fully elsewhere and at a step.
        private static Brush S15Mask(double length, bool start, bool end, bool level)
        {
            Func<double, double> ramp = t => Math.Max(0, Math.Min(1, (t - (S15Core - S15Fade)) / S15Fade));
            Func<double, double> at = p => Math.Min(start ? ramp(p) : 1, end ? ramp(length - p) : 1);
            var stops = new List<double> { 0, length };
            foreach (double p in new[] { S15Core - S15Fade, S15Core, length - S15Core, length - S15Core + S15Fade })
                if (p > 0 && p < length) stops.Add(p);
            stops.Sort();
            var g = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = level ? new Point(length, 0) : new Point(0, length) };
            foreach (double p in stops) g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(255 * at(p)), 255, 255, 255), length > 0 ? p / length : 0));
            g.Freeze();
            return g;
        }

        // The rails' light lines take the colour of the god at each end of their run (purple top left, amber top
        // right, green bottom left, teal bottom right), strongest by the god and dimmer towards the middle, where
        // one colour hands over to the other.
        private static readonly uint[] S15GodLight = { 0xC236EB, 0xEBA536, 0x42EB36, 0x36EBEB };
        private static readonly Dictionary<long, Brush> S15Lights = new Dictionary<long, Brush>();

        private static Brush S15Light(int side, double length, bool start, bool end)
        {
            long key = ((long)Math.Round(length * 4) << 4) | (uint)(side | (start ? 4 : 0) | (end ? 8 : 0));
            Brush b;
            if (S15Lights.TryGetValue(key, out b)) return b;
            if (S15Lights.Count > 80) S15Lights.Clear();        // a box being resized asks for many lengths
            int from = side == 0 || side == 2 ? 0 : side == 1 ? 2 : 1, to = side == 0 ? 1 : side == 2 ? 2 : 3;
            Func<uint, double, Color> ink = (rgb, k) => Color.FromRgb((byte)(((rgb >> 16) & 255) * k), (byte)(((rgb >> 8) & 255) * k), (byte)((rgb & 255) * k));
            var g = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(Math.Max(1, length), 0) };
            g.GradientStops.Add(new GradientStop(ink(S15GodLight[from], 1), 0));
            g.GradientStops.Add(new GradientStop(ink(S15GodLight[from], 0.62), 0.42));
            g.GradientStops.Add(new GradientStop(ink(S15GodLight[to], 0.62), 0.58));
            g.GradientStops.Add(new GradientStop(ink(S15GodLight[to], 1), 1));
            // up and down a side the light dies away before a corner, as in the picture
            if (side >= 2 && length > 4 * S15LightFull)
            {
                Func<Color, Color> none = x => Color.FromArgb(0, x.R, x.G, x.B);
                Color a = ink(S15GodLight[from], 1), z = ink(S15GodLight[to], 1);
                if (start) { g.GradientStops[0].Color = none(a); g.GradientStops.Add(new GradientStop(none(a), S15LightNone / length)); g.GradientStops.Add(new GradientStop(a, S15LightFull / length)); }
                if (end) { g.GradientStops[3].Color = none(z); g.GradientStops.Add(new GradientStop(z, 1 - S15LightFull / length)); g.GradientStops.Add(new GradientStop(none(z), 1 - S15LightNone / length)); }
            }
            g.Freeze();
            return S15Lights[key] = g;
        }

        private static void S15Glow(Pencil c, Run run)
        {
            int side = run.Side;
            bool level = side < 2;
            int strip = side == 0 ? S15GlowT : side == 1 ? S15GlowB : side == 2 ? S15GlowL : S15GlowR;
            var a = S15At[strip];
            var b = S15Tile(strip, !level);
            double L = run.Length;
            int kind = side == 1 ? 2 : side == 3 ? 1 : 0;
            if (b != null)
            {
                var mask = S15Mask(L, run.StartCorner, run.EndCorner, level);
                run.At(0, kind, () => c.Masked(mask, () =>
                {
                    if (level) c.Fill(b, 0, a[1], L, a[3]); else c.Fill(b, a[0], 0, a[2], L);
                }));
            }
            // A corner's piece: the level run draws what lies beyond the corner's line (y < 0), the upright one what
            // lies beside its side (x < 0, y >= 0), so no part of it is drawn twice.
            if (run.StartCorner) S15GlowCorner(c, run, 0, level ? (side == 0 ? 0 : 2) : (side == 2 ? 0 : 1), level);
            if (run.EndCorner) S15GlowCorner(c, run, L, level ? (side == 0 ? 1 : 3) : (side == 2 ? 2 : 3), level);
        }

        private static void S15GlowCorner(Pencil c, Run run, double along, int kind, bool level)
        {
            int i = S15GlowTL + kind;
            var a = S15At[i];
            var clip = level ? new Rect(a[0], a[1], a[2], -a[1]) : new Rect(a[0], 0, -a[0], a[3] + a[1]);
            run.At(along, kind, () => c.Clipped(clip, () => S15(c, i)));
        }

        private static readonly Design[] S15s =
        {
            new Design
            {
                Name = "S15", Fps = 4, Layered = true, Light = t => 0.86 + 0.14 * Math.Sin(0.7 * t), Outset = 60, Primary = 0x8A5CF0, Fillet = 0,
                Parts = new[] { "Gods", "Crown", "Keystones", "Tusks" },
                GroupRef = 242, GroupRefHigh = S15GodsUp,  // the picture's box: a group narrower than that (or too low for two gods) wears all of it smaller
                Slot = 45,      // the gap the dock itself closes (44 px)
                // The rails are laid along whole runs (in Grow), so their pattern runs on across the boxes of a group.
                Edge = (c, L) => { },
                // The square where a side rail meets the top or bottom one, the corner's gem plate, and at a group's
                // outermost corner its god, tentacles or tail lying along the rails. The gods lie under the crown, the
                // keystones, the tusks and the rune (Grow, phase 1): on a short run those cover what does not fit.
                // The plate lies over its god, so its own outline shows whole; then the god's parts that lie across
                // it are drawn again over it (the purple tentacle, the green claw and tail, the teal teeth), so the
                // plate sits among its god. The amber god only wraps its plate's edges, as in the picture.
                Corner = c =>
                {
                    int i = c.Which;
                    bool god = c.Extreme != null && c.Extreme[i] && S15God(c, i);
                    bool thin = c.Upright != null && c.Upright[i] < S15SideLeast;
                    double lip = (i & 1) == 0 ? S15LipL : S15LipR;
                    if (!thin) S15(c, S15FillTL + i);
                    else
                    {
                        // the top or bottom rail runs on through the corner, to the lip's outer edge
                        int level = i < 2 ? S15RailT : S15RailB; var on = S15Tile(level, false);
                        if (on != null) c.Fill(on, -lip, S15At[level][1], lip, -S15At[level][1]);
                    }
                    S15(c, S15BevelTL + i);         // the rails' inner bands turning across the box's corner, under the god as the rails are
                    if (god) { S15(c, S15AuraTL + i); S15(c, S15GodTL + i); }       // a god's aura is its own piece, under its body
                    S15(c, S15PlateTL + i);
                    int front = i == 0 ? S15FrontTL : i == 2 ? S15FrontBL : i == 3 ? S15FrontBR : -1;
                    if (god && front >= 0) S15(c, front);
                },
                // Two rails cross where the frame steps from one box to another: a square of rail fills the open quarter.
                Joint = (c, quarter) =>
                {
                    var bit = S15Bit(S15FillTL);
                    double s = S15At[S15FillTL][3];     // a rail's depth outside the box (the rail piece itself also reaches a little inside)
                    if (bit != null) c.Image(bit, quarter == RightBelow || quarter == RightAbove ? 0 : -s, quarter == RightBelow || quarter == LeftBelow ? 0 : -s, s, s);
                },
                Grow = (c, run) =>
                {
                    if (run.Phase < 0) { if (c.On) S15Glow(c, run); return; }
                    int side = run.Side;
                    if (run.Phase == 0)
                    {
                        // under the gods: this box's part of the run's rail (tiles counted from the run's start), the
                        // slab along a group's top, a gem near each end of a side that turns a corner
                        int rail = side == 0 ? S15RailT : side == 1 ? S15RailB : side == 2 ? S15RailL : S15RailR;
                        var rb = S15Tile(rail, false);
                        var ra = S15At[rail];
                        bool thin = side >= 2 && run.Length < S15SideLeast;
                        double lip = side == 2 ? S15LipL : S15LipR;
                        if (rb != null)
                            run.At(run.RefFrom, side == 1 ? 2 : side == 3 ? 1 : 0, () =>
                            {
                                var lines = S15Tile(S15LineT + (rail - S15RailT), false);
                                var light = S15Light(side, run.RefLength, run.RefStart, run.RefEnd);
                                double own = run.Offset - run.RefFrom;       // this box's part, counted from the longest rail's start
                                Action lay = () =>
                                {
                                    if (thin) { c.Fill(rb, own, -lip, run.Own, lip + ra[1] + ra[3]); return; }
                                    c.Fill(rb, own, ra[1], run.Own, ra[3]);
                                    if (lines != null) c.Masked(lines, () => c.Fill(light, own, ra[1], run.Own, ra[3]));
                                };
                                if (side >= 2) c.Turned(lay); else lay();
                            });
                        if (side == 0 && run.Main && S15God(c, 0) && S15God(c, 1) && Part("S15.Crown") && run.Length <= S15SlabMost)
                        {
                            var bb = S15Tile(S15Band, false);
                            var ba = S15At[S15Band];
                            if (bb != null) run.At(0, 0, () => c.Fill(bb, run.Offset, ba[1], run.Own, ba[3]));
                        }
                        if (side >= 2 && !thin)
                        {
                            int top = side == 2 ? S15GemTL : S15GemTR, bottom = side == 2 ? S15GemBL : S15GemBR;
                            var g = S15At[top];
                            if (run.RefLength >= 2 * (g[1] + g[3]) + 20)
                            {
                                // level with the other side's; one this run does not hold whole is left out
                                double first = run.RefFrom, last = run.RefFrom + run.RefLength;
                                if (run.RefStart && first + g[1] >= 0 && first + g[1] + g[3] <= run.Length) run.At(first, side == 2 ? 0 : 1, () => S15(c, top));
                                if (run.RefEnd && last - g[1] <= run.Length && last - g[1] - g[3] >= 0) run.At(last, side == 2 ? 2 : 3, () => S15(c, bottom));
                            }
                            S15Carvings(c, run);
                        }
                        return;
                    }
                    // over the gods: the middle pieces of a group's outermost runs, the keystones on its longest sides
                    if (side < 2 && !run.Main) return;
                    if (side >= 2)
                    {
                        int key = side == 2 ? S15KeyL : S15KeyR;
                        var k = S15At[key];
                        double ks = S15KeyScale;
                        var kb = S15Bit(key);
                        if (kb != null && S15HasKey(run))
                            run.At(S15KeyPlace(run), side == 2 ? 0 : 1, () => c.Image(kb, k[0] * ks + S15KeyIn, k[1] * ks, k[2] * ks, k[3] * ks));
                    }
                    else if (side == 0)
                    {
                        // the crown with its wings, wisps and gold leaves, all of it smaller on a top too short for it (the turn
                        // counter's, with or without the Timewarp marker); the crown alone where the wings would be too small
                        double fit = Math.Min(1, (run.Length - S15WingsRoom) / S15At[S15CrownGroup][2]);
                        bool wings = fit >= S15WingsLeast;
                        int pick = wings ? S15CrownGroup : run.Length >= S15At[S15Crown][2] + 20 ? S15Crown : -1;
                        double size = wings ? fit : 1;
                        if (pick >= 0 && Part("S15.Crown") && run.Room > -S15At[pick][1] * size + 4) run.At(run.Length / 2, 0, () => S15(c, pick, size));
                    }
                    else
                    {
                        // tusks and rune together in the middle, as in the picture; the rune alone on a shorter bottom
                        var t = S15At[S15Rune];
                        if (!Part("S15.Tusks") || run.Room <= -t[1] + 4) return;
                        double tusks = 2 * (S15Half - S15At[S15TuskL][0]);
                        if (run.Length >= tusks + 10)
                        {
                            run.At(run.Length / 2 - S15Half, 2, () => S15(c, S15TuskL));
                            run.At(run.Length / 2 + S15Half, 3, () => S15(c, S15TuskR));
                        }
                        if (run.Length >= t[2] + 10) run.At(run.Length / 2, 2, () => S15(c, S15Rune));
                    }
                },
            },
        };
    }
}
