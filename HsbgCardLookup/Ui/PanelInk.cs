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

        /// <summary>Takes the tones from the settings. True when any changed. Call before the boxes draw again.</summary>
        public static bool Apply(PluginConfig config)
        {
            return Set(DefaultBright, DefaultSecondary, DefaultLabel, DefaultMuted, DefaultLine);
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
