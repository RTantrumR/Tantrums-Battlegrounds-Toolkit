using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace HsbgCardLookup.Ui
{
    // Grove: the owner's picture of a wooden frame, taken apart. Planks, corner blocks with their rope crosses
    // and log stubs, thorny vines, leaves, moss and flowers are mapped from the picture pixel by pixel (the
    // PanelFrameGrove*.cs data files, written by the scripts in docs/branches/panel-frames/sheet) and painted
    // once into bitmaps; only the lights (a flower's glow, the fireflies) are drawn. The picture's four corners
    // differ, so the drawing asks which corner or side it is (see PanelFrame.cs for the rules a design keeps).
    public sealed partial class PanelFrame
    {
        private const int WoodDark = 0x5A3E28, Wood = 0x7D5B3D;
        private const int Fly = 0xFFE38A, FlyGlow = 0xFFB347;

        // A firefly: a soft light and a bright point, this large.
        private static void Firefly(Pencil c, double x, double y, double size, double glow)
        {
            c.Halo(FlyGlow, x, y, 1.6 + size * 2.6, 0.55 * glow);
            c.Dot(Fly, 0, 0, x, y, 0.25 + size * 0.32, Math.Min(1, 0.4 + 0.6 * glow));
        }

        // The parts mapped from the picture are tens of thousands of pixel runs that never change. Drawn as
        // shapes they made every picture of the frame heavy, so each part is painted once into a small bitmap
        // (in the tint's colours) and kept till the tint changes; a frame then draws a few dozen bitmaps.
        private sealed class Sprite { public ImageSource Img; public double X, Y, W, H; }     // its place and size, in units
        private static readonly Dictionary<long, Sprite> GroveShapes = new Dictionary<long, Sprite>();
        private static readonly Dictionary<int, Brush> GrovePlanks = new Dictionary<int, Brush>();
        private static long MapKey(int kind, int a, int n) => ((long)kind << 56) | ((long)a << 32) | (uint)n;
        private static int Argb(Pencil c, int rgb) { var col = c.C(rgb); return (255 << 24) | (col.R << 16) | (col.G << 8) | col.B; }

        // fill(put) names the part's rectangles: put(x, y, width, height, rgb), in picture pixels from the corner.
        private static Sprite Painted(Pencil c, long key, Action<Action<int, int, int, int, int>> fill)
        {
            Sprite s;
            if (GroveShapes.TryGetValue(key, out s)) return s;
            var r = new List<int>();
            fill((x, y, w, h, rgb) => { if (w > 0 && h > 0) { r.Add(x); r.Add(y); r.Add(w); r.Add(h); r.Add(rgb); } });
            if (GroveShapes.Count > 600) GroveShapes.Clear();       // a box being resized can ask for many sizes of moss
            if (r.Count == 0) return GroveShapes[key] = null;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
            for (int i = 0; i < r.Count; i += 5)
            {
                x0 = Math.Min(x0, r[i]); y0 = Math.Min(y0, r[i + 1]); x1 = Math.Max(x1, r[i] + r[i + 2]); y1 = Math.Max(y1, r[i + 1] + r[i + 3]);
            }
            int wide = x1 - x0, high = y1 - y0;
            var px = new int[wide * high];
            for (int i = 0; i < r.Count; i += 5)
            {
                int ink = Argb(c, r[i + 4]);
                for (int y = r[i + 1] - y0; y < r[i + 1] - y0 + r[i + 3]; y++)
                    for (int x = r[i] - x0, at = y * wide + x; x < r[i] - x0 + r[i + 2]; x++, at++) px[at] = ink;
            }
            var bmp = System.Windows.Media.Imaging.BitmapSource.Create(wide, high, 96, 96, PixelFormats.Pbgra32, null, px, wide * 4);
            bmp.Freeze();
            return GroveShapes[key] = new Sprite { Img = bmp, X = x0 / GroveLeafPx, Y = y0 / GroveLeafPx, W = wide / GroveLeafPx, H = high / GroveLeafPx };
        }
        // Runs x, y, length (less a bias), one list per ink.
        private static void Runs(Action<int, int, int, int, int> put, int[][] perInk, int[] inks, int bias)
        {
            for (int ink = 0; ink < inks.Length; ink++)
            {
                var r = perInk[ink];
                for (int i = 0; i < r.Length; i += 3) put(r[i] - bias, r[i + 1] - bias, r[i + 2], 1, inks[ink]);
            }
        }
        // Draws a part, k times its size about the corner.
        private static void Show(Pencil c, Sprite s, double k = 1) { if (s != null) c.Image(s.Img, s.X * k, s.Y * k, s.W * k, s.H * k); }

        // A side's plank as a brush: the stretch the picture shows bare, laid end to end, every other length
        // turned round so the ends meet.
        private static Brush Plank(Pencil c, int side)
        {
            Brush b;
            if (GrovePlanks.TryGetValue(side, out b)) return b;
            var rows = GroveRailRows[side];
            int wide = GroveRailTile[side], high = rows.Length;
            var px = new int[wide * high];
            for (int d = 0; d < high; d++)
            {
                int ink = Argb(c, rows[d]);
                for (int x = 0, at = (high - 1 - d) * wide; x < wide; x++, at++) px[at] = ink;
            }
            for (int n = 0; n < GroveWoodInk.Length; n++)
            {
                var r = GroveRailGrain[side][n];
                int ink = Argb(c, GroveWoodInk[n]);
                for (int i = 0; i < r.Length; i += 3)
                    for (int x = r[i], at = (high - r[i + 1]) * wide + x; x < r[i] + r[i + 2]; x++, at++) px[at] = ink;
            }
            var bmp = System.Windows.Media.Imaging.BitmapSource.Create(wide, high, 96, 96, PixelFormats.Pbgra32, null, px, wide * 4);
            bmp.Freeze();
            b = new ImageBrush(bmp)
            {
                TileMode = TileMode.FlipX, Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, -high / GroveLeafPx, wide / GroveLeafPx, high / GroveLeafPx),
            };
            b.Freeze();
            return GrovePlanks[side] = b;
        }

        // The lashing where the frame steps from one joined box to the other and two rails cross: the picture's
        // top left corner block with its rope cross, without the stubs of log (each would point into a box).
        // Painted about the block's middle.
        private static Sprite Lashing(Pencil c)
        {
            return Painted(c, MapKey(7, 0, 0), put =>
            {
                const int cx = -12, cy = -10, edge = 38;    // the block's middle and where the stubs leave it, in the map's pixels
                var map = GroveKnot[0];
                for (int ink = 0; ink < GroveWoodInk.Length; ink++)
                {
                    var r = map[ink];
                    for (int i = 0; i < r.Length; i += 3)
                    {
                        int x = r[i] - GroveKnotBias, y = r[i + 1] - GroveKnotBias, n = r[i + 2];
                        if (y < -edge) continue;                          // the stub that points up
                        if (x < -edge) { n -= -edge - x; x = -edge; }      // the stub that points left
                        if (n > 0) put(x - cx, y - cy, n, 1, GroveWoodInk[ink]);
                    }
                }
            });
        }

        // The warm light behind the frame, measured on the owner's picture of it: a band brightest under the
        // planks and gone 46 units out, and behind every vine a brighter strand that follows it. It belongs to
        // the moving frame only, where the band breathes and the strands sway.
        private const int GlowInk = 0xDC8C30, StrandInk = 0xF0AA50;
        private static readonly double[] GlowStops = { 0, 0.22, 7, 0.28, 16, 0.19, 25, 0.10, 34, 0.045, 46, 0 };      // units out, strength
        private static readonly double[] GroveStrand = { 18, 0, 26, 1, 33.5, 7.3, 41, 13.4, 48.5, 14.9, 56, 13, 63.4, 7.5, 70.8, 4.3, 78.3, 6.3, 85.7, 12.1, 90, 13 };   // along the arm, out

        // A design's light as a brush: stops are pairs of units out and strength, the last pair where it is gone.
        // shape: 0 fading upwards from y = 0, 1 fading leftwards from x = 0, 2 fading all round the point.
        private static Brush GlowBrush(Pencil c, int ink, double[] stops, int shape, double strength)
        {
            int level = Math.Max(0, Math.Min(24, (int)Math.Round(strength * 24)));
            long key = (1L << 45) | ((long)ink << 8) | (uint)(shape << 5) | (uint)level;
            Brush b;
            if (Inks.TryGetValue(key, out b)) return b;
            double reach = stops[stops.Length - 2];
            GradientBrush g;
            if (shape == 2) g = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, Center = new Point(0, 0), GradientOrigin = new Point(0, 0), RadiusX = reach, RadiusY = reach };
            else g = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = shape == 0 ? new Point(0, -reach) : new Point(-reach, 0) };
            for (int i = 0; i < stops.Length; i += 2) g.GradientStops.Add(new GradientStop(c.C(ink, stops[i + 1] * level / 24.0), stops[i] / reach));
            g.Freeze();
            return Inks[key] = g;
        }

        // The band off this box's own part of a run, and the quarter round a corner the run ends at (drawn
        // with the level run, so once).
        private static void Band(Pencil c, Run run, int ink, double[] stops, double strength)
        {
            double reach = stops[stops.Length - 2];
            int[] startKind = { 0, 2, 0, 1 }, endKind = { 1, 3, 2, 3 };
            bool level = run.Side < 2;
            run.At(run.Offset, startKind[run.Side], () =>
            {
                if (level) c.Fill(GlowBrush(c, ink, stops, 0, strength), 0, -reach, run.Own, reach);
                else c.Fill(GlowBrush(c, ink, stops, 1, strength), -reach, 0, reach, run.Own);
            });
            if (!level) return;
            if (run.StartCorner && run.Offset < 0.5) run.At(0, startKind[run.Side], () => c.Fill(GlowBrush(c, ink, stops, 2, strength), -reach, -reach, reach, reach));
            if (run.EndCorner && run.Offset + run.Own > run.Length - 0.5) run.At(run.Length, endKind[run.Side], () => c.Fill(GlowBrush(c, ink, stops, 2, strength), -reach, -reach, reach, reach));
        }

        // The strand of light behind one vine: wide and faint, then narrower and brighter over it.
        private static void Strand(Pencil c, int arm, double k, double limit, int set)
        {
            if (k < 0.33) return;
            double sway = 1 + 0.12 * c.W(0.55, 1.7 * set + arm), light = Math.Round((0.8 + 0.2 * c.W(0.9, 2.1 * set)) * 16) / 16;
            var xy = new List<double>();
            for (int i = 0; i < GroveStrand.Length; i += 2)
            {
                double along = GroveStrand[i] * k, away = GroveStrand[i + 1] * k * sway;
                if (along > limit) break;
                if (arm == 0) { xy.Add(along); xy.Add(-away); } else { xy.Add(-away); xy.Add(along); }
            }
            if (xy.Count < 4) return;
            var p = xy.ToArray();
            c.Glow(StrandInk, 9 * k, 0.09 * light, p);
            c.Glow(StrandInk, 5 * k, 0.13 * light, p);
            c.Glow(StrandInk, 2.2 * k, 0.20 * light, p);
        }

        private const double SproutEvery = 85;      // at most this far from one vine's foot to the next along a run
        private const double StepClear = 14;        // a run that ends at a step keeps this much clear of the lashing there

        // One arm's growth as the picture has it at this corner (drawn wherever the caller stands it): the light
        // behind its vine (phase -1), the vine (under the corner's pieces, phase 0), its leaves (1), the light of its
        // flower (2), the flower and the moss (3), the fireflies (4): what moves is in phases of its own. k = the vine's size; limit = how far along the
        // arm things may lie (a short run), set = which sprout along the run this is.
        private static void Arm(Pencil c, int phase, int corner, int arm, int vine, double k, double limit, int set)
        {
            if (phase < 0) { Strand(c, arm, k, limit, set); return; }
            if (phase == 0)
            {
                // Thorns and all, as the picture has it; not at all under a third of its size.
                if (k >= 0.33 && Part("Grove.Vines")) Show(c, Painted(c, MapKey(5, vine, 0), put => Runs(put, GroveVine[vine], GroveVineInk, GroveVineBias)), k);
                return;
            }
            // A still frame draws an arm whole, one over the other; a moving one's flowers lie over the next arm's leaves.
            bool whole = !c.On;
            if (whole && phase > 1) return;
            // The leaves on this arm, each where and in the greens the picture has it.
            for (int g = 0; g < GroveLeafAt.Length && phase == 1 && Part("Grove.Leaves"); g++)
            {
                var at = GroveLeafAt[g];
                if ((int)at[0] != corner || (at[1] >= at[2] ? 0 : 1) != arm || Math.Max(at[1], at[2]) > limit) continue;
                int leaf = g;
                Show(c, Painted(c, MapKey(2, g, 0), put => Runs(put, GroveLeaf[leaf], GroveLeafInk, (int)GroveLeafBias)));
            }
            // The arm's flower, on a light of its own colour that breathes when the frame moves; two sprouts in three carry theirs.
            bool lights = Part("Grove.Flowers");
            for (int g = 0; g < GroveFlowerAt.Length && (whole || phase == 2 || phase == 3) && set % 3 != 2 && lights; g++)
            {
                var f = GroveFlowerAt[g];
                if ((int)f[0] != corner || (f[4] >= f[5] ? 0 : 1) != arm || Math.Max(f[4], f[5]) > limit) continue;
                int flower = g;
                if (whole || phase == 2) c.Halo(f[1] == 1 ? 0xFFA030 : 0xA860F0, f[2], f[3], 15, 0.46 + 0.12 * c.W(0.8, g + set));
                if (phase == 2) continue;
                Show(c, Painted(c, MapKey(6, g, 0), put => Runs(put, GroveFlower[flower], GroveFlowerInk, GroveFlowerBias)));
            }
            // Moss over all else, as in the picture.
            bool right = (corner & 1) == 1, bottom = corner >= 2, upright = arm == 1;
            for (int g = 0; g < GroveMossAt.Length && (whole || phase == 3) && Part("Grove.Moss"); g++)
            {
                if (GroveMossAt[g][0] != (upright ? (right ? 3 : 2) : (bottom ? 1 : 0)) || (GroveMossAt[g][1] == 1) != (upright ? bottom : right)) continue;
                int patch = g;
                double reach = limit;
                Show(c, Painted(c, MapKey(3, g, limit > 1e8 ? -1 : (int)Math.Round(reach * 4)), put =>
                {
                    for (int ink = 0; ink < GroveMossInk.Length; ink++)
                    {
                        var r = GroveMoss[patch][ink];
                        for (int i = 0; i < r.Length; i += 4)
                        {
                            if (r[i + 2] > reach) continue;
                            int x0 = (int)Math.Round((r[i] + 0.03) * GroveLeafPx), y0 = (int)Math.Round((r[i + 1] + 0.03) * GroveLeafPx);
                            int x1 = (int)Math.Round((r[i + 2] - 0.03) * GroveLeafPx), y1 = (int)Math.Round((r[i + 3] - 0.03) * GroveLeafPx);
                            if (upright) put(y0, x0, y1 - y0, x1 - x0, GroveMossInk[ink]); else put(x0, y0, x1 - x0, y1 - y0, GroveMossInk[ink]);
                        }
                    }
                }));
            }
            // The fireflies the picture has by this arm, each glowing and fading in its own time.
            for (int i = 0; i < GroveFly.Length && (whole || phase == 4) && lights; i++)
            {
                var f = GroveFly[i];
                if ((int)f[0] != corner || (f[1] >= f[2] ? 0 : 1) != arm || Math.Max(f[1], f[2]) > limit) continue;
                Firefly(c, f[1], f[2], f[3], f[4] * (c.On ? 0.4 + 0.6 * c.Up(1.2 + 0.23 * ((i + set) % 4), 1.9 * i + 2.3 * set) : 1));
            }
        }

        private static readonly Design[] Groves =
        {
            new Design
            {
                Name = "Grove", Fps = 6, Layered = true, Phases = 4, Outset = 30, Primary = Wood, Fillet = WoodDark,
                Slot = 38,      // two lashings facing each other across a gap need that much
                Growth = true, Parts = new[] { "Flowers", "Vines", "Leaves", "Moss", "Knots" },
                Edge = (c, L) =>
                {
                    // The plank: the picture's colours and grain for this side.
                    double thick = GroveRailRows[c.Which].Length / GroveLeafPx;
                    c.Fill(Plank(c, c.Which), 0, -thick, L, thick);

                },
                Joint = (c, quarter) =>
                {
                    // The block sits in the open quarter, where the two boxes' rails cross.
                    if (!Part("Grove.Knots")) return;     // the two rails already overlap in that quarter
                    const double rail = 4.2;
                    double x = quarter == RightBelow || quarter == RightAbove ? rail : -rail, y = quarter == RightBelow || quarter == LeftBelow ? rail : -rail;
                    var s = Lashing(c);
                    if (s != null) c.Image(s.Img, x + s.X, y + s.Y, s.W, s.H);
                },
                // The block, the stub of log past it on each arm and the rope cross, as the picture has this corner.
                Corner = c =>
                {
                    int corner = c.Which;
                    if (!Part("Grove.Knots"))
                    {
                        // No block: the level plank runs on through the corner and the upright one butts against it.
                        int level = corner < 2 ? 0 : 1, upright = (corner & 1) == 1 ? 3 : 2;
                        double wide = GroveRailRows[upright].Length / GroveLeafPx, high = GroveRailRows[level].Length / GroveLeafPx;
                        c.Fill(Plank(c, level), -wide, -high, wide, high);
                        return;
                    }
                    Show(c, Painted(c, MapKey(1, corner, 0), put => Runs(put, GroveKnot[corner], GroveWoodInk, GroveKnotBias)));
                },
                // What grows: from each end of a run where the frame turns a corner, the vine the picture has on
                // that arm of that corner, with its leaves, moss, flower and fireflies. On a run too short for it the
                // vine is drawn smaller; on a longer one more of the same set sprout further along, each foot
                // under the last one's tip, so the growth from the two ends meets in the middle (or, on a run with
                // one such end, covers it all).
                Grow = (c, run) =>
                {
                    if (run.Phase < 0) { if (!c.On) return; Band(c, run, GlowInk, GlowStops, 0.85 + 0.15 * c.W(0.7)); }
                    int arm = run.Side < 2 ? 0 : 1;
                    int[] startKind = { 0, 2, 0, 1 }, endKind = { 1, 3, 2, 3 };
                    // A run between two steps has no corner to grow from: it grows from both lashings instead.
                    bool none = !run.StartCorner && !run.EndCorner, both = none || (run.StartCorner && run.EndCorner);
                    // A vine's foot reaches back past the place it stands, so it stands well clear of a lashing;
                    // a run too short for that stays bare wood.
                    double clear = none ? 42 : 0;
                    if (none && run.Length < 2 * clear + 60) return;
                    for (int end = 0; end < 2; end++)
                    {
                        if (!none && (end == 0 ? !run.StartCorner : !run.EndCorner)) continue;
                        // Every other sprout wears the set of the run's other end, turned round, so a long run
                        // does not repeat one vine over and over.
                        int kind = (end == 0 ? startKind : endKind)[run.Side], other = (end == 0 ? endKind : startKind)[run.Side], vine = -1, vine2 = -1;
                        for (int g = 0; g < GroveVineAt.Length; g++)
                            if ((int)GroveVineAt[g][1] == arm) { if ((int)GroveVineAt[g][0] == kind) vine = g; else if ((int)GroveVineAt[g][0] == other) vine2 = g; }
                        if (vine < 0 || vine2 < 0) continue;
                        double reach = GroveVineAt[vine][2], span = both ? run.Length / 2 - clear : run.Length - StepClear;
                        double k = Math.Min(1, span / reach);
                        // More growth than the picture's: the sprouts stand closer. Less: the run keeps its
                        // spacing and loses the sprouts furthest from the corner, so the wood shows there.
                        int n = k < 1 ? 1 : 1 + (int)Math.Ceiling((span - reach) / (SproutEvery / Math.Max(1, _growth)) - 1e-6);
                        double step = n > 1 ? (span - reach) / (n - 1) : 0;
                        if (_growth < 1) n = Math.Max(1, (int)Math.Round(n * _growth));
                        for (int i = 0; i < n; i++)
                        {
                            // Only what lies on or near this box's own part of the run.
                            double lo = end == 0 ? clear + i * step : run.Length - clear - i * step - reach * k;
                            if (lo + reach * k < run.Offset - 34 || lo > run.Offset + run.Own + 34) continue;
                            int set = i, v = i % 2 == 0 ? vine : vine2, from = i % 2 == 0 ? kind : other;
                            run.At(end == 0 ? clear + i * step : run.Length - clear - i * step, kind, () => Arm(c, run.Phase, from, arm, v, k, k < 1 ? span : 1e9, set));
                        }
                    }
                },
            },
        };
    }
}
