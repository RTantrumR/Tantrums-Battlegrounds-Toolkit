using System;
using System.Collections.Generic;
using System.Linq;
using HsbgCardLookup.Config;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// Who sees a panel: the player, the viewers of their stream, or both. The player's side is each panel's own switch, the
    /// viewers' is <see cref="PluginConfig.StreamPanels"/>. A panel stands in the same place for both. "opponents" is the two
    /// places of the opponents' numbers together, which have one switch and one page.
    /// </summary>
    internal static class PanelScreens
    {
        /// <summary>The panels viewers can have, in the order they are drawn.</summary>
        public static readonly string[] Ids = { "portraits", "deity", "tribes", "sidebar", "session", "odds", "boards", "trinkets", "anomaly", "turn", "timewarp", "apm", "counters", "cards", "gifts" };
        private const string None = "-";        // all switched off, which is not the same as never set up

        private static readonly string[] Opponents = { "portraits", "sidebar" };
        private static string[] Parts(string id) => id == "opponents" ? Opponents : new[] { id };

        /// <summary>On the player's own screen.</summary>
        public static bool Mine(PluginConfig c, string id)
        {
            switch (id)
            {
                case "opponents": case "portraits": case "sidebar": return c.ShowOpponentMmr;
                case "deity": return c.DeityPin;
                case "tribes": return c.ShowLobbyTribes;
                case "session": return c.ShowSessionPanel;
                case "odds": return c.ShowFightOdds;
                case "boards": return c.ShowOpponentBoards;
                case "trinkets": return c.ShowTrinkets;
                case "anomaly": return c.ShowAnomaly;
                case "turn": return c.ShowTurnCounter;
                case "timewarp": return c.ShowTimewarpPanel;
                case "apm": return c.ShowApmPanel;
                case "counters": return c.ShowEffectsPanel;
                case "gifts": return c.ShowDarkGifts;
                case "cards": return c.ShowCardBar;
                default: return false;
            }
        }

        private static void SetMine(PluginConfig c, string id, bool on)
        {
            switch (id)
            {
                case "opponents": c.ShowOpponentMmr = on; break;
                case "deity": c.DeityPin = on; break;
                case "tribes": c.ShowLobbyTribes = on; break;
                case "session": c.ShowSessionPanel = on; break;
                case "odds": c.ShowFightOdds = on; break;
                case "boards": c.ShowOpponentBoards = on; break;
                case "trinkets": c.ShowTrinkets = on; break;
                case "anomaly": c.ShowAnomaly = on; break;
                case "turn": c.ShowTurnCounter = on; break;
                case "timewarp": c.ShowTimewarpPanel = on; break;
                case "apm": c.ShowApmPanel = on; break;
                case "counters": c.ShowEffectsPanel = on; break;
                case "gifts": c.ShowDarkGifts = on; break;
                case "cards": c.ShowCardBar = on; break;
            }
        }

        /// <summary>Whether a panel is on for the viewers, streamer mode being on or off.</summary>
        public static bool OnStream(PluginConfig c, string id) => Array.IndexOf((c.StreamPanels ?? "").Split(','), Parts(id)[0]) >= 0;

        /// <summary>On the viewers' screen; false while there is none.</summary>
        public static bool Viewers(PluginConfig c, string id) => c.ShowStreamView && OnStream(c, id);

        /// <summary>On anyone's screen.</summary>
        public static bool Seen(PluginConfig c, string id) => Mine(c, id) || Viewers(c, id);

        public static void SetViewers(PluginConfig c, string id, bool on)
        {
            Begin(c);
            var parts = Parts(id);
            Write(c, Ids.Where(x => Array.IndexOf(parts, x) >= 0 ? on : OnStream(c, x)));
        }

        /// <summary>The viewers' screen starts as the player's own: what is on there is on for both.</summary>
        public static void Begin(PluginConfig c)
        {
            if (string.IsNullOrEmpty(c.StreamPanels)) Write(c, Ids.Where(x => Mine(c, x)));
        }

        private static void Write(PluginConfig c, IEnumerable<string> on)
        {
            string text = string.Join(",", on);
            c.StreamPanels = text.Length > 0 ? text : None;
        }

        /// <summary>What a setting of the panel asks for before it can be changed: also met while only the viewers see the panel.</summary>
        public static Func<bool> Live(PluginConfig c, string id, Func<bool> live)
        {
            if (id == null || live == null) return live;
            return () =>
            {
                if (live()) return true;
                if (Mine(c, id) || !Viewers(c, id)) return false;
                SetMine(c, id, true);
                try { return live(); } finally { SetMine(c, id, false); }
            };
        }
    }
}
