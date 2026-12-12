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

        private static readonly Design[] Groves =
        {
            new Design
            {
                Name = "Grove", Fps = 6, Outset = 30, Primary = Wood, Fillet = WoodDark,
                Edge = (c, L) =>
                {
                    // The plank: the picture's colours and grain for this side.
                    double thick = GroveRailRows[c.Which].Length / GroveLeafPx;
                    c.Fill(Plank(c, c.Which), 0, -thick, L, thick);

                },
                Corner = c =>
                {
                    // Towards the light, in this corner's own axes.
                    double lx = c.Which == 1 || c.Which == 3 ? 1 : -1, ly = c.Which >= 2 ? 1 : -1;

                    // The two vines that leave this corner, thorns and all, as the picture has them; on a box too
                    // small for one it is drawn smaller about the corner, and not at all under a third of its size.
                    for (int g = 0; g < GroveVineAt.Length; g++)
                    {
                        if ((int)GroveVineAt[g][0] != c.Which) continue;
                        double room = (GroveVineAt[g][1] == 0 ? c.Across : c.Down) / 2, k = Math.Min(1, room / GroveVineAt[g][2]);
                        if (k < 0.33) continue;
                        int vine = g;
                        Show(c, Painted(c, MapKey(5, g, 0), put => Runs(put, GroveVine[vine], GroveVineInk, GroveVineBias)), k);
                    }

                    // The block, the stub of log past it on each arm and the rope cross, as the picture has this corner.
                    int corner = c.Which;
                    Show(c, Painted(c, MapKey(1, corner, 0), put => Runs(put, GroveKnot[corner], GroveWoodInk, GroveKnotBias)));

                    // The leaves that lie by this corner in the picture, each where and in the greens the picture
                    // has it; one that would reach past the middle of the box is left out.
                    for (int g = 0; g < GroveLeafAt.Length; g++)
                    {
                        if ((int)GroveLeafAt[g][0] != c.Which || GroveLeafAt[g][1] > c.Across / 2 || GroveLeafAt[g][2] > c.Down / 2) continue;
                        int leaf = g;
                        Show(c, Painted(c, MapKey(2, g, 0), put => Runs(put, GroveLeaf[leaf], GroveLeafInk, (int)GroveLeafBias)));
                    }

                    // The flower by this corner, as the picture has it, on a light of its own colour that
                    // breathes when the frame moves.
                    for (int g = 0; g < GroveFlowerAt.Length; g++)
                    {
                        var f = GroveFlowerAt[g];
                        if ((int)f[0] != c.Which || f[4] > c.Across / 2 || f[5] > c.Down / 2) continue;
                        int flower = g;
                        c.Halo(f[1] == 1 ? 0xFFA030 : 0xA860F0, f[2], f[3], 15, 0.46 + 0.12 * c.W(0.8, g));
                        Show(c, Painted(c, MapKey(6, g, 0), put => Runs(put, GroveFlower[flower], GroveFlowerInk, GroveFlowerBias)));
                    }

                    // Moss last, over all else, as in the picture: the patches that lie by this corner on its two
                    // arms, each where and in the green the picture has it. A patch past a side's middle is left out.
                    for (int g = 0; g < GroveMossAt.Length; g++)
                    {
                        int side = GroveMossAt[g][0];
                        bool far = GroveMossAt[g][1] == 1, upright = side >= 2;
                        if (upright ? side != (lx > 0 ? 3 : 2) || far != (ly > 0) : side != (ly > 0 ? 1 : 0) || far != (lx > 0)) continue;
                        double reach = (upright ? c.Down : c.Across) / 2;
                        int patch = g;
                        Show(c, Painted(c, MapKey(3, g, (int)Math.Round(reach * 4)), put =>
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

                    // The fireflies the picture has by this corner, each glowing and fading in its own time.
                    for (int i = 0; i < GroveFly.Length; i++)
                    {
                        var f = GroveFly[i];
                        if ((int)f[0] != c.Which || f[1] > c.Across / 2 || f[2] > c.Down / 2) continue;
                        Firefly(c, f[1], f[2], f[3], f[4] * (c.On ? 0.4 + 0.6 * c.Up(1.2 + 0.23 * (i % 4), 1.9 * i) : 1));
                    }
                }
            },
        };
    }
}
