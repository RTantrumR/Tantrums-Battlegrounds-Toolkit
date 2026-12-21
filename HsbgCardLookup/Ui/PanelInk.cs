using System;
using System.Windows.Media;
using HsbgCardLookup.Config;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The text tones of the dock boxes (sidebar, lobby types, turn counter, session, Timewarp), apart from the
    /// Settings window's <see cref="UiKit"/> ones, so a panel fill can bring its own and a player can pick theirs
    /// (owner, 2026-12-21). Five tones, as the boxes used them before: Bright (names, ratings, counts), Secondary,
    /// Label (the sidebar's place numbers and pending ratings), Muted (captions) and Line (borders, dividers).
    /// Colours that carry a meaning stay where they are: rating up/down, places, gold ratings, a dead player's grey,
    /// type rings, accents.
    ///
    /// The brushes are frozen and replaced on a change, so any thread can draw with them; <see cref="Version"/> goes
    /// up with each change, and a box that built an element once takes the new brush when it sees a new version.
    /// </summary>
    public static class PanelInk
    {
        public static readonly Color DefaultBright = Color.FromRgb(0xF2, 0xF5, 0xFA);      // UiKit.TextPrimary
        public static readonly Color DefaultSecondary = Color.FromRgb(0xB6, 0xC1, 0xD2);   // UiKit.TextSecondary
        public static readonly Color DefaultLabel = Color.FromRgb(0x9A, 0xA3, 0xB4);       // the sidebar's own grey
        public static readonly Color DefaultMuted = Color.FromRgb(0x76, 0x83, 0x96);       // UiKit.TextMuted
        public static readonly Color DefaultLine = Color.FromRgb(0x39, 0x47, 0x5E);        // UiKit.Stroke

        public static Brush Bright { get; private set; } = Frozen(DefaultBright);
        public static Brush Secondary { get; private set; } = Frozen(DefaultSecondary);
        public static Brush Label { get; private set; } = Frozen(DefaultLabel);
        public static Brush Muted { get; private set; } = Frozen(DefaultMuted);
        public static Brush Line { get; private set; } = Frozen(DefaultLine);

        /// <summary>Goes up whenever a tone changes.</summary>
        public static int Version { get; private set; }

        public enum Tone { Bright, Secondary, Label, Muted, Line }

        // How far each tone sits from the bright one toward the box's dark glass, when it is derived from it: about
        // where the toolkit's own greys sit from its own white.
        private static readonly Color Glass = Color.FromRgb(0x0A, 0x0D, 0x14);
        private static readonly double[] Steps = { 0, 0.22, 0.33, 0.48, 0.78 };

        /// <summary>A tone as it follows from a bright colour.</summary>
        public static Color Derived(Color bright, Tone tone)
        {
            double t = Steps[(int)tone];
            Func<byte, byte, byte> mix = (a, b) => (byte)Math.Round(a + (b - a) * t);
            return Color.FromRgb(mix(bright.R, Glass.R), mix(bright.G, Glass.G), mix(bright.B, Glass.B));
        }

        /// <summary>The tone on show now.</summary>
        public static Color Current(Tone tone)
        {
            var b = tone == Tone.Bright ? Bright : tone == Tone.Secondary ? Secondary : tone == Tone.Label ? Label : tone == Tone.Muted ? Muted : Line;
            return ((SolidColorBrush)b).Color;
        }

        /// <summary>Takes the tones from the settings. True when any changed. Call before the boxes draw again.</summary>
        public static bool Apply(PluginConfig config)
        {
            Color own;
            bool picked = ColorWheel.TryParse(config?.PanelText, out own);
            // The base: today's tones (a fill's palette comes in here).
            Color[] tones = { DefaultBright, DefaultSecondary, DefaultLabel, DefaultMuted, DefaultLine };
            if (picked)
            {
                tones[0] = own;
                for (int i = 1; i < tones.Length; i++) tones[i] = Derived(own, (Tone)i);
            }
            if (config != null && !config.PanelTextDerive)
            {
                string[] each = { null, config.PanelTextSecondary, config.PanelTextLabel, config.PanelTextMuted, config.PanelTextLine };
                for (int i = 1; i < tones.Length; i++) { Color c; if (ColorWheel.TryParse(each[i], out c)) tones[i] = c; }
            }
            return Set(tones[0], tones[1], tones[2], tones[3], tones[4]);
        }

        private static bool Set(Color bright, Color secondary, Color label, Color muted, Color line)
        {
            if (Same(Bright, bright) && Same(Secondary, secondary) && Same(Label, label) && Same(Muted, muted) && Same(Line, line)) return false;
            Bright = Frozen(bright); Secondary = Frozen(secondary); Label = Frozen(label); Muted = Frozen(muted); Line = Frozen(line);
            Version++;
            return true;
        }

        private static bool Same(Brush b, Color c) => (b as SolidColorBrush)?.Color == c;

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    }
}
