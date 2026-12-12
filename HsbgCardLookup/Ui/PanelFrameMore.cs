using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace HsbgCardLookup.Ui
{
    // The second batch of frame designs (see PanelFrame.cs for the rules a design keeps).
    public sealed partial class PanelFrame
    {
        // A half disc standing on the side at x, bulging away from the box.
        private static Geometry Dome(double x, double foot, double r) => Parsed(string.Format(CultureInfo.InvariantCulture,
            "M {0},{1} A {2},{2} 0 0 1 {3},{1} Z", x - r, -foot, r, x + r));

        // Three quarters of a disc around the corner point: everything but the quarter inside the box.
        private static Geometry Pie(double r) => Parsed(string.Format(CultureInfo.InvariantCulture, "M 0,0 L {0},0 A {0},{0} 0 1 0 0,{0} Z", r));

        private static void Star(Pencil c, int fill, int line, double x, double y, double s)
        {
            if (s < 0.3) return;
            double k = s * 0.26;
            c.Poly(fill, line, 0.5, x, y - s, x + k, y - k, x + s, y, x + k, y + k, x, y + s, x - k, y + k, x - s, y, x - k, y - k);
        }

        // A flame standing on the side at x.
        private static void Flame(Pencil c, int fill, int line, double x, double foot, double half, double h)
        {
            double mid = -(foot + (h - foot) * 0.5);
            c.Curve(fill, line, 0.5, x - half, -foot, x - half * 1.15, mid, x, -h, x + half * 1.15, mid, x + half, -foot);
        }

        // An eye's lids: open, but shut for a moment near the end of every cycle.
        private static double Blink(Pencil c, double period, double offset)
        {
            if (!c.On) return 1;
            double p = ((c.T + offset) / period) % 1;
            return p < 0.93 ? 1 : Math.Abs(1 - 2 * (p - 0.93) / 0.07);
        }

        private static readonly Design[] More =
        {
            // Fire: a bed of embers, flames standing off every side, a tongue of fire on each corner.
            // Moving: every flame flickers on its own beat.
            new Design
            {
                Name = "Fire", Fps = 8, Outset = 15, Primary = 0xF2701D, Fillet = 0x5A1206,
                Edge = (c, L) =>
                {
                    c.Bar(0xF2701D, 0, L, 3, 8, 0.16 + 0.08 * c.W(5));
                    int n = Count(L, 15);
                    // Every flame, then every flame's heart: one ink at a time goes out as one shape.
                    for (int pass = 0; pass < 2; pass++)
                        for (int i = 0; i < n; i++)
                        {
                            int k = Sym(i, n);
                            double x = At(i, n, L), h = (k % 2 == 0 ? 11.5 : 8) * (1 + 0.16 * c.W(7, k * 2.4) + 0.08 * c.W(11.3, k * 1.3));
                            if (pass == 0) Flame(c, 0xF2701D, 0x7A1C08, x, 2.6, 3.6, h);
                            else Flame(c, 0xFFD25A, 0, x, 2.6, 1.8, h * (0.62 + 0.08 * c.W(9, k)));
                        }
                    c.Bar(0x5A1206, 0, L, -1, 3.6); c.Bar(0xE2531B, 0, L, -0.2, 3); c.Bar(0xFFC247, 0, L, 0.7, 1.7);
                },
                Corner = c =>
                {
                    c.Scaled(1 + 0.08 * c.W(6.3, 1), () => c.Twice(() => c.Path(0xF2701D, 0x7A1C08, 0.5, "M 7.5,-3 Q 6,-8.5 1.5,-13 Q 2.8,-7.5 0.5,-3.4 Z")));
                    c.Scaled(1 + 0.07 * c.W(7.1) + 0.04 * c.W(12), () =>
                    {
                        c.Path(0xF2701D, 0x7A1C08, 0.6, "M 3.4,-3.4 Q -3,-7.5 -14,-14 Q -7.5,-3 -3.4,3.4 Q -2,-2 3.4,-3.4 Z");
                        c.Path(0xFFD25A, 0, 0, "M 0.5,-3 Q -3.5,-5.2 -9.5,-9.5 Q -5.2,-3.5 -3,0.5 Q -2,-2 0.5,-3 Z");
                    });
                    c.Mitre(0x5A1206, 3.6);
                    c.Poly(0xE2531B, 0, 0, -3, -3, 1, -3, 1, 1, -3, 1);
                    c.Line(0xFFC247, 1, 1, -1.2, -1.2, -1.2, -1.2, 1);
                }
            },
            // Rastakhan's Rumble: heavy gold, a turquoise stud in every corner, teeth along the sides.
            // Moving: light runs along the gold, the studs flash.
            new Design
            {
                Name = "Rumble", Fps = 10, Outset = 10, Primary = 0x1FA39A, Fillet = 0x3A2606,
                Edge = (c, L) =>
                {
                    int n = Count(L, 13);
                    for (int i = 0; i < n; i++) { double x = At(i, n, L); c.Poly(0xE9B62E, 0x3A2606, 0.5, x - 2.6, -5.6, x, -9, x + 2.6, -5.6); }
                    c.Bar(0x3A2606, 0, L, -1, 6.4); c.Bar(0xE9B62E, 0, L, -0.2, 5.8); c.Bar(0xFFE58A, 0, L, 4.1, 5);
                    c.Bar(0x0C4F4A, 0, L, 0.9, 2.7); c.Bar(0x1FA39A, 0, L, 1.2, 2.4);
                    c.Glint(L, 4.4, 2.8, 5.8);
                },
                Corner = c =>
                {
                    c.Poly(0xE9B62E, 0x3A2606, 0.8, -9.5, -9.5, 7, -9.5, 7, 1, 1, 1, 1, 7, -9.5, 7);
                    c.Line(0xFFE58A, 0.7, -8.2, 5.6, -8.2, -8.2, 5.6, -8.2);
                    c.Poly(0x1FA39A, 0x0C4F4A, 0.7, -7, -7, -1.2, -7, -1.2, -1.2, -7, -1.2);
                    c.Line(0xA8F0E8, 0.7, -6, -3, -6, -6, -3, -6);
                    Star(c, 0xFFFFFF, 0, -4.1, -4.1, 3 * c.Up(1.43, 2.2));
                }
            },
            // Galakrond's Awakening: lilac dragon scales along the sides, scrollwork on the corners.
            // Moving: a shimmer runs over the scales from the middle outwards.
            new Design
            {
                Name = "Scales", Outset = 15, Primary = 0x9C8AD0, Fillet = 0x2A2140,
                Edge = (c, L) =>
                {
                    int n = Count(L, 11);
                    double r = L / n / 2 + 0.5;
                    for (int i = 0; i < n; i++)
                    {
                        double x = At(i, n, L);
                        c.Geo(0x9C8AD0, 0x2A2140, 0.6, Dome(x, 1.8, r));
                        c.Geo(0xFFFFFF, 0, 0, Dome(x, 1.8, r), 0.45 * c.Up(2.2, Sym(i, n) * 0.8));
                        c.Geo(0, 0xD9CFF5, 0.6, Dome(x, 2.6, r * 0.55));
                    }
                    c.Bar(0x2A2140, 0, L, -1, 2.4); c.Bar(0x6B5A9E, 0, L, 0, 1.6);
                },
                Corner = c =>
                {
                    c.Mitre(0x2A2140, 2.4);
                    c.Twice(() => Curl(c, 0x6B5A9E, 0xD9CFF5, 0.92));
                    c.Dot(0x5FB8FF, 0, 0, -4.6, -4.6, 5.2, 0.35 * c.Up(2.2, 1));
                    c.Diamond(0x5FB8FF, 0x16365C, 0.6, -4.6, -4.6, 3);
                    c.Line(0xE4F3FF, 0.6, -5.8, -4.8, -4.6, -6);
                }
            },
            // March of the Lich King: dark saronite with hooked corners and runes burning cold.
            // Moving: the runes light one after another.
            new Design
            {
                Name = "Frostrune", Outset = 11, Primary = 0x7FF3FF, Fillet = 0x0E141C,
                Edge = (c, L) =>
                {
                    c.Bar(0x0E141C, 0, L, -1, 6.2); c.Bar(0x39424F, 0, L, -0.2, 5.6); c.Bar(0x6C7888, 0, L, 4.4, 5.1);
                    int n = Count(L, 22);
                    for (int i = 0; i < n; i++)
                    {
                        double x = At(i, n, L), lit = c.W(1.6, -Sym(i, n) * 0.9);
                        c.Dot(0x7FF3FF, 0, 0, x, -2.4, 3.2 + 0.9 * lit, 0.22 + 0.2 * lit);
                        c.Line(0x7FF3FF, 0.95, x - 2, -1.2, x, -3.6, x + 2, -1.2);
                        c.Glow(0xFFFFFF, 0.95, Math.Max(0, lit), x - 2, -1.2, x, -3.6, x + 2, -1.2);
                    }
                },
                Corner = c =>
                {
                    c.Poly(0x39424F, 0x0E141C, 0.8, -11, -11, 15, -8.5, 8.5, -6.2, 8.5, 1, 1, 1, 1, 8.5, -6.2, 8.5, -8.5, 15);
                    c.Line(0x6C7888, 0.7, 11.5, -7.6, -9, -9, -7.6, 11.5);
                    c.Dot(0x7FF3FF, 0, 0, -4, -4, 4.4 + 1.5 * c.W(1.6, 1.4), 0.25);
                    c.Diamond(0x7FF3FF, 0x0E141C, 0.5, -4, -4, 2.6);
                }
            },
            // Whispers of the Old Gods: tentacles curling off the corners, an eye on every side.
            // Moving: the eyes blink, the suckers pulse.
            new Design
            {
                Name = "Tentacles", Outset = 17, Primary = 0x8A3DB8, Fillet = 0x241032,
                Edge = (c, L) =>
                {
                    c.Bar(0x241032, 0, L, -1, 3.8); c.Bar(0x8A3DB8, 0, L, -0.2, 3.2);
                    int n = Count(L, 11);
                    for (int i = 0; i < n; i++) c.Dot(0xE3B4F0, 0, 0, At(i, n, L), -1.5, 0.85 + 0.3 * c.W(2, Sym(i, n) * 0.7));
                    if (L < 60) return;
                    double m = L / 2, open = Blink(c, 4.3, 0);
                    c.Geo(0x8A3DB8, 0x241032, 0.6, Dome(m, 3, 6.2));
                    c.Oval(0xF4E27A, 0x241032, 0.6, m, -5.4, 2.9, Math.Max(0.3, 2.9 * open));
                    if (open > 0.3) c.Line(0x241032, 1.1, m, -5.4 - 2 * open, m, -5.4 + 2 * open);
                },
                Corner = c =>
                {
                    c.Mitre(0x241032, 3.8);
                    c.Twice(() => Curl(c, 0x8A3DB8, 0xE3B4F0, 1.05));
                    double open = Blink(c, 4.3, 1.7);
                    c.Dot(0xF4E27A, 0x241032, 0.6, -2.6, -2.6, Math.Max(0.5, 2.4 * open));
                    if (open > 0.4) c.Dot(0x241032, 0, 0, -2.6, -2.6, 0.9);
                }
            },
            // Stars: a night-blue band with a gold thread, four-pointed stars hanging off it.
            // Moving: the stars twinkle.
            new Design
            {
                Name = "Stars", Boost = 1.3, Outset = 13, Primary = 0xE8C56A, Fillet = 0x0B1030,
                Edge = (c, L) =>
                {
                    c.Bar(0x0B1030, 0, L, -1, 3.4); c.Bar(0x2A3A8C, 0, L, -0.2, 2.4); c.Bar(0xE8C56A, 0, L, 2.4, 3.2);
                    int n = Count(L, 30);
                    // Every star's halo, then every star. A halo's strength is its own, so halos stay separate.
                    for (int pass = 0; pass < 2; pass++)
                        for (int i = 0; i < n; i++)
                        {
                            int k = Sym(i, n);
                            double x = At(i, n, L), s = (k % 2 == 0 ? 4 : 2.6) * (1 + 0.3 * c.W(2.3, k * 2.1));
                            if (pass == 0) c.Dot(0xFFF1B8, 0, 0, x, -7.6, s + 1.6, 0.18 + 0.1 * c.W(2.3, k * 2.1));
                            else Star(c, 0xFFF1B8, 0x8A6A1E, x, -7.6, s);
                        }
                },
                Corner = c =>
                {
                    c.Mitre(0x0B1030, 3.4);
                    c.Poly(0x2A3A8C, 0, 0, -2.4, -2.4, 1, -2.4, 1, 1, -2.4, 1);
                    c.Line(0xE8C56A, 0.8, 1, -2.8, -2.8, -2.8, -2.8, 1);
                    double s = 6.8 * (1 + 0.12 * c.W(1.4, 0.5));
                    c.Dot(0xFFF1B8, 0, 0, -6.2, -6.2, s + 1.2, 0.16 + 0.1 * c.W(1.4, 0.5));
                    Star(c, 0xFFF1B8, 0x8A6A1E, -6.2, -6.2, s);
                }
            },
            // Bones: the sides laid out in bones, a skull watching from each corner.
            // Moving: the bones rattle in short bursts, the skulls' eyes smoulder.
            new Design
            {
                Name = "Bones", Fps = 10, Outset = 9, Primary = 0xE6DFC8, Fillet = 0x1C1A17,
                Edge = (c, L) =>
                {
                    c.Bar(0x1C1A17, 0, L, -1, 2);
                    int n = Count(L, 30);
                    double w = L / n, burst = c.Up(0.8) * c.Up(0.8);
                    for (int i = 0; i < n; i++)
                    {
                        double x0 = i * w + 3.4, x1 = (i + 1) * w - 3.4, j = 0.7 * burst * c.W(9, Sym(i, n) * 1.9);
                        foreach (double x in new[] { x0, x1 }) { c.Dot(0xE6DFC8, 0x4A4436, 0.5, x, -2.6 - j, 1.9); c.Dot(0xE6DFC8, 0x4A4436, 0.5, x, -5.4 - j, 1.9); }
                        c.Poly(0xE6DFC8, 0, 0, x0, -2.7 - j, x0, -5.3 - j, x1, -5.3 - j, x1, -2.7 - j);
                        c.Line(0x4A4436, 0.5, x0 + 1.6, -5.3 - j, x1 - 1.6, -5.3 - j); c.Line(0x4A4436, 0.5, x0 + 1.6, -2.7 - j, x1 - 1.6, -2.7 - j);
                    }
                },
                Corner = c =>
                {
                    c.Geo(0xE6DFC8, 0x4A4436, 0.7, Pie(7.4));
                    c.Twice(() => { c.Dot(0x1C1A17, 0, 0, -1.2, -4.6, 1.5); c.Dot(0xFF5A3A, 0, 0, -1.2, -4.6, 0.9, c.Up(0.8, 0.6)); });
                    c.Poly(0x1C1A17, 0, 0, -1.2, -1.2, -2.4, -0.4, -0.4, -2.4);
                }
            },
            // Gears: a copper rack along every side, a cog on each corner.
            // Moving: the cogs turn, neighbours against each other.
            new Design
            {
                Name = "Gears", Fps = 10, Outset = 12.5, Primary = 0xC88A36, Fillet = 0x1A1408,
                Edge = (c, L) =>
                {
                    int n = Count(L, 9);
                    double w = L / n;
                    for (int i = 0; i < n; i++) { double x = At(i, n, L); c.Poly(0xC88A36, 0x1A1408, 0.5, x - w * 0.27, -4, x - w * 0.2, -7, x + w * 0.2, -7, x + w * 0.27, -4); }
                    c.Bar(0x1A1408, 0, L, -1, 4.8); c.Bar(0xA9742C, 0, L, -0.2, 4.2); c.Bar(0xE8B866, 0, L, 2.8, 3.6);
                },
                Corner = c =>
                {
                    double spin = c.On ? c.T * 24 : 0;
                    for (int k = 0; k < 8; k++)
                    {
                        double a = (k * 45 + spin) * Math.PI / 180, x = 10 * Math.Cos(a), y = 10 * Math.Sin(a);
                        if (x <= -2.4 || y <= -2.4) c.Dot(0xC88A36, 0x1A1408, 0.5, x, y, 2.3);     // a tooth never reaches into the box
                    }
                    c.Geo(0xC88A36, 0x1A1408, 0.7, Pie(9.4));
                    c.Geo(0, 0xE8B866, 0.7, Arc(7.4));
                    double h = (225 + spin) * Math.PI / 180;
                    c.Dot(0x1A1408, 0, 0, -3.4, -3.4, 2.4); c.Dot(0xE8B866, 0, 0, -3.4 + 1.1 * Math.Cos(h) + 0.78, -3.4 + 1.1 * Math.Sin(h) + 0.78, 0.9);
                }
            },
        };
    }
}
