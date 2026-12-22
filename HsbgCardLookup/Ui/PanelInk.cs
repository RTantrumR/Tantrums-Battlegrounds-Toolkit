using System;
using System.Linq;
using System.Windows.Media;
using HsbgCardLookup.Config;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The text tones of the dock boxes (sidebar, lobby types, turn counter, session, Timewarp), apart from the
    /// Settings window's <see cref="UiKit"/> ones, so a panel fill can bring its own and a player can pick theirs
    /// (owner, 2026-12-21). Five tones, as the boxes used them before: Bright (names, ratings, counts), Secondary,
    /// Label (the sidebar's place numbers and pending ratings), Muted (captions) and Line (borders, dividers); and Dead,
    /// a player who is out, which has no setting of its own and always follows the bright one.
    /// Colours that carry a meaning stay where they are: rating up/down, places, gold ratings, type rings, accents.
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
        internal static readonly Color DefaultDead = Color.FromRgb(0x91, 0x91, 0x91);

        // Two sets: the tones on the fill, and those of a box the player keeps without it.
        private static readonly PanelLook Filled = new PanelLook(true), Plain = new PanelLook(false);

        /// <summary>How that box (its dock id) looks now.</summary>
        public static PanelLook For(string box) => PanelFill.On(box) ? Filled : Plain;
        /// <summary>The look Settings shows a tone in: on the fill, unless no box wears it.</summary>
        public static PanelLook Shown => PanelFill.Boxes.Any(PanelFill.On) ? Filled : Plain;

        /// <summary>Goes up whenever a tone changes.</summary>
        public static int Version { get; private set; }

        public enum Tone { Bright, Secondary, Label, Muted, Line }

        // How far each tone sits from the bright one toward the box's ground (its dark glass, or the fill's own colour),
        // when it is derived from it: about where the toolkit's own greys sit from its own white.
        // The secondary tone (hero names in the Session Recap) stays close to the bright one: a quarter of the way out it
        // read as a different, duller colour beside a picked one (owner, 2026-12-22).
        private static readonly double[] Steps = { 0, 0.08, 0.33, 0.48, 0.78 };
        // A dead player's step, less of it where the text barely stands out as it is (a dark text on a dark fill): their
        // row is see-through as well, and must not vanish.
        private static Color Gone(Color bright, Color ground) => Mix(bright, ground, 0.42 * Math.Min(1, (Contrast(bright, ground) - 1) / 6));
        // ...but never so close to the ground that the text stops reading (WCAG contrast; 4.5 is the floor for small
        // text). Lines have none: they are meant to be faint.
        private static readonly double[] Least = { 0, 6.5, 5.0, 4.5, 0 };
        // A dark text picked to go with a fill would vanish on the dark glass of a box kept without it: under this it stays off.
        private const double PlainLeast = 3;
        private static int _fillSeen = -1;

        /// <summary>A tone as it follows from a bright colour, over a box's ground.</summary>
        private static Color Derived(Color bright, Tone tone, Color g)
        {
            double t = Steps[(int)tone], least = Least[(int)tone];
            Color c = Mix(bright, g, t);
            while (t > 0 && Contrast(c, g) < least) { t = Math.Max(0, t - 0.01); c = Mix(bright, g, t); }
            return c;
        }

        /// <summary>The five tones a bright colour gives over a ground (Bright, Secondary, Label, Muted, Line).</summary>
        internal static Color[] Tones(Color bright, Color ground) =>
            Enum.GetValues(typeof(Tone)).Cast<Tone>().Select(t => t == Tone.Bright ? bright : Derived(bright, t, ground)).ToArray();

        private static Color Mix(Color a, Color b, double t) =>
            Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

        /// <summary>The WCAG contrast ratio of two colours, 1 to 21.</summary>
        public static double Contrast(Color a, Color b)
        {
            double la = Luminance(a), lb = Luminance(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        /// <summary>The WCAG relative luminance, 0 to 1.</summary>
        public static double Luminance(Color c)
        {
            Func<byte, double> ch = v => { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); };
            return 0.2126 * ch(c.R) + 0.7152 * ch(c.G) + 0.0722 * ch(c.B);
        }

        /// <summary>The tone on show now.</summary>
        public static Color Current(Tone tone)
        {
            var l = Shown;
            var b = tone == Tone.Bright ? l.Bright : tone == Tone.Secondary ? l.Secondary : tone == Tone.Label ? l.Label : tone == Tone.Muted ? l.Muted : l.Line;
            return ((SolidColorBrush)b).Color;
        }

        /// <summary>Takes the tones from the settings. True when any changed. Call before the boxes draw again.</summary>
        public static bool Apply(PluginConfig config)
        {
            var fill = PanelFill.Current;
            bool changed = Set(Filled, config, fill?.Text, PanelFill.Ground, 0) | Set(Plain, config, null, PanelFill.Glass, fill == null ? 0 : PlainLeast);
            // A new fill redraws the boxes even when the tones stay (their backgrounds change).
            if (PanelFill.Version != _fillSeen) { _fillSeen = PanelFill.Version; changed = true; }
            if (changed) Version++;
            return changed;
        }

        // One look's tones: from the player's colour, else the fill's text colour, the others following from it toward the
        // ground; the toolkit's own without either. A picked text under the least contrast is left out. True when any changed.
        private static bool Set(PanelLook look, PluginConfig config, Color? fillText, Color ground, double least)
        {
            Color own;
            Color? from = ColorWheel.TryParse(config?.PanelText, out own) && Contrast(own, ground) >= least ? own : fillText;
            Color[] tones = { DefaultBright, DefaultSecondary, DefaultLabel, DefaultMuted, DefaultLine };
            Color dead = DefaultDead;
            if (from != null)
            {
                tones[0] = from.Value;
                for (int i = 1; i < tones.Length; i++) tones[i] = Derived(from.Value, (Tone)i, ground);
                dead = Gone(from.Value, ground);
            }
            if (config != null && !config.PanelTextDerive)
            {
                string[] each = { null, config.PanelTextSecondary, config.PanelTextLabel, config.PanelTextMuted, config.PanelTextLine };
                for (int i = 1; i < tones.Length; i++) { Color c; if (ColorWheel.TryParse(each[i], out c) && ((Tone)i == Tone.Line || Contrast(c, ground) >= least)) tones[i] = c; }
            }
            if (Same(look.Bright, tones[0]) && Same(look.Secondary, tones[1]) && Same(look.Label, tones[2]) && Same(look.Muted, tones[3]) && Same(look.Line, tones[4]) && Same(look.Dead, dead)) return false;
            look.Bright = Frozen(tones[0]); look.Secondary = Frozen(tones[1]); look.Label = Frozen(tones[2]); look.Muted = Frozen(tones[3]); look.Line = Frozen(tones[4]);
            look.Dead = Frozen(dead);
            return true;
        }

        private static bool Same(Brush b, Color c) => (b as SolidColorBrush)?.Color == c;

        internal static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    }

    /// <summary>What a dock box draws itself with: its ground (the fill, or its own dark glass for a box without it) and
    /// the text tones on it. A box asks for its look (<see cref="PanelInk.For"/>) each time it draws.</summary>
    public sealed class PanelLook
    {
        private readonly bool _fill;
        internal PanelLook(bool fill) { _fill = fill; }

        public Brush Bright { get; internal set; } = PanelInk.Frozen(PanelInk.DefaultBright);
        public Brush Secondary { get; internal set; } = PanelInk.Frozen(PanelInk.DefaultSecondary);
        public Brush Label { get; internal set; } = PanelInk.Frozen(PanelInk.DefaultLabel);
        public Brush Muted { get; internal set; } = PanelInk.Frozen(PanelInk.DefaultMuted);
        public Brush Line { get; internal set; } = PanelInk.Frozen(PanelInk.DefaultLine);
        /// <summary>A player who is out (their row is drawn see-through on top of it).</summary>
        public Brush Dead { get; internal set; } = PanelInk.Frozen(PanelInk.DefaultDead);

        public Brush Background(Brush plain) => PanelFill.Background(plain, _fill);
        public Brush Inner(Brush plain) => PanelFill.Inner(plain, _fill);
        public Brush InnerHover(Brush plain) => PanelFill.InnerHover(plain, _fill);
        public Color Field(Color plain) => _fill ? PanelFill.Field(plain) : plain;
    }
}
