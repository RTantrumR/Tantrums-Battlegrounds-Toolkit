using System;
using HsbgCardLookup.Config;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// Where the player's saved places put the panels, for the viewers' picture of them (<see cref="StreamBoard"/>): a panel stands there
    /// where it stands in the game. It only reads places: they are changed in the game, by a drag or an arrange.
    /// </summary>
    internal static class PanelPlaces
    {
        /// <summary>A place on the picture: fractions of it, a size in percent of the panel's usual one, and the panel it hangs under.</summary>
        public sealed class Spot
        {
            public double X, Y;
            public int Size = 100;
            public string Under;            // null = it stands alone
            public Spot() { }
            public Spot(double x, double y, int size, string under = null) { X = x; Y = y; Size = size; Under = under; }
        }

        /// <summary>The panels that can be joined into one column.</summary>
        public static readonly string[] Strip = { "tribes", "sidebar", "session" };

        /// <summary>Which point of the panel its saved x is.</summary>
        public static double Align(string id) => id == "odds" || id == "boards" ? 0.5
            : id == "turn" || id == "timewarp" || id == "apm" || id == "cards" || id == "gifts" ? 1 : 0;

        /// <summary>The panel whose saved y is its middle, not its top.</summary>
        public static bool Middle(PluginConfig c, string id) => id == "odds" && PillArrange.Placed(c.FightOddsHud);

        /// <summary>Where a panel stands on a picture <paramref name="w"/> x <paramref name="h"/>. The trinkets and the counters have
        /// several places each (<see cref="Trinket"/>, <see cref="EffectsPanel.SeatAt"/>).</summary>
        public static Spot Of(PluginConfig c, string id, double w, double h)
        {
            double unit = Unit(h), at1080 = h / 1080;
            switch (id)
            {
                case "tribes": { var p = c.LobbyTribesHud; return Saved(p, p != null && p.Px > 0 ? p.Px : p?.WF ?? 0, 0, 0.0924, StreamBoard.TribesScale, unit, at1080, Joined(c, id)); }
                case "session": return Saved(c.SessionHud, c.SessionHud?.WF ?? 0, 0.005, 0.008, StreamBoard.SessionScale, unit, at1080, Joined(c, id));
                case "sidebar":
                {
                    var p = c.MmrPanelHud;
                    double wide = p == null ? 0 : p.Px > 0 ? p.Px * unit : p.WF * w;
                    return new Spot(p != null && p.WF > 0 ? p.XF : 0, p != null && p.WF > 0 ? p.YF : 0.1555, Percent(wide > 0 ? wide / StreamBoard.SidebarWidth : at1080), Joined(c, id));
                }
                case "turn": return Saved(c.TurnCounterHud, c.TurnCounterHud?.WF ?? 0, 0.906, 0.0024, StreamBoard.TurnScale, unit, at1080);
                case "timewarp": return Saved(c.TimewarpHud, c.TimewarpHud?.WF ?? 0, 1, 0.0024, StreamBoard.TimewarpScale, unit, at1080);
                case "apm": return Saved(c.ApmHud, c.ApmHud?.WF ?? 0, 0.8, 0.0024, 1, unit, at1080);
                case "cards": return Saved(c.CardBarHud, c.CardBarHud?.WF ?? 0, 1, 0.0454, 1, unit, at1080);
                case "odds":
                {
                    var p = c.FightOddsHud; bool set = PillArrange.Placed(p);
                    return new Spot(set ? p.XF : 0.5, set ? p.YF : 0, Percent(PillArrange.UserScale(p) * at1080));
                }
                case "boards":
                {
                    var p = c.OpponentBoardsHud; bool set = p != null && p.Set && p.WF > 0;
                    double s = p != null && p.Px > 0 ? p.Px * unit : at1080 * (set ? p.WF : 1);
                    return new Spot(set ? p.XF : 0.5, set ? p.YF : 0, Percent(s));
                }
                case "anomaly":
                {
                    double x, y, wide;
                    Card(c.AnomalyHud, w, h, 24, 24, out x, out y, out wide);
                    return new Spot(x / w, y / h, Percent(wide / StreamBoard.CardWidth));
                }
                case "gifts": return new Spot(1 - 10 / w, 10 / h, 100);      // the top right corner (DarkGiftPanel.PlaceTopRight)
                default: return new Spot();
            }
        }

        /// <summary>One of the four trinket cards: its left, top and width.</summary>
        public static void Trinket(PluginConfig c, int i, double w, double h, out double x, out double y, out double wide)
        {
            double std = Math.Min(StreamBoard.CardWidth * h / 1080, w * 0.2), step = std * StreamBoard.CardAspect + 14;
            int rows = Math.Max(1, (int)((h - 48) / step));
            Card(new[] { c.LesserTrinketHud, c.GreaterTrinketHud, c.Trinket3Hud, c.Trinket4Hud }[i], w, h, w - std - 24 - i / rows * (std + 14), 24 + i % rows * step, out x, out y, out wide);
        }

        private static void Card(HudPlacement p, double w, double h, double defX, double defY, out double x, out double y, out double wide)
        {
            bool set = p != null && p.WF > 0;
            x = set ? p.XF * w : defX; y = set ? p.YF * h : defY;
            wide = !set ? Math.Min(StreamBoard.CardWidth * h / 1080, w * 0.2) : p.Px > 0 ? p.Px * Unit(h) : p.WF * w;
        }

        // Saved sizes are in pixels of the game window they were made on: that window's height against the picture's.
        private static double Unit(double h)
        {
            double cw, ch;
            PreviewStage.ResolveSize(out cw, out ch);
            return h / ch;
        }

        /// <summary>The same, for what keeps its sizes elsewhere.</summary>
        public static double UnitOf(double h) => Unit(h);

        private static Spot Saved(HudPlacement p, double scale, double defX, double defY, double std, double unit, double at1080, string under = null)
        {
            bool set = p != null && p.WF > 0;
            return new Spot(set ? p.XF : defX, set ? p.YF : defY, Percent(scale > 0 ? scale * unit / std : at1080), under);
        }

        private static int Percent(double share) => (int)Math.Round(100 * Math.Max(0.2, Math.Min(5, share)));

        // The panel of the left strip this one hangs under, by the dock's saved joins ("child>parent:Side").
        private static string Joined(PluginConfig c, string id)
        {
            if (!c.AssemblePanels || c.PanelLinks == null) return null;
            foreach (string link in c.PanelLinks)
            {
                var p = link.Split('>', ':');
                if (p.Length != 3 || Array.IndexOf(Strip, p[0]) < 0 || Array.IndexOf(Strip, p[1]) < 0) continue;
                if (p[0] == id && p[2] == "Bottom") return p[1];
                if (p[1] == id && p[2] == "Top") return p[0];
            }
            return null;
        }
    }
}
