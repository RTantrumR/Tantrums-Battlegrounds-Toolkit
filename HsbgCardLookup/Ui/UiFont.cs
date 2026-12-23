using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using HsbgCardLookup.Config;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The toolkit's typeface, picked on Settings → Customization: today's (the system's), Shantell Sans,
    /// or Cinzel with Cinzel Decorative headings. It is set on a whole window or surface and every text
    /// in it inherits it — the settings window, the corner notices, the HUD menus and the overlay canvas
    /// the in-game panels are drawn on. Icon glyphs set their own font (Segoe MDL2) and keep it.
    ///
    /// Every box was laid out for Segoe UI, and a face set at the same size can run much wider (Cinzel's
    /// capitals) and spill out of it. So each face is drawn scaled to Segoe UI's width: a composite
    /// font maps it with a Scale measured on a line of the toolkit's own words, then falls back to
    /// Segoe UI for what the face lacks (Cinzel has no Cyrillic). The files and their OFL licences ship
    /// in data\fonts.
    /// </summary>
    internal static class UiFont
    {
        internal sealed class Choice
        {
            public string Id, Name;
            public FontFamily Body, Head;   // null = the system's own, untouched
            public double BodyScale = 1, HeadScale = 1;
        }

        /// <summary>The player's settings (FontChoice); set once at start.</summary>
        internal static PluginConfig Config;

        // Under Wine the default UI face is Tahoma, and Wine Mono's WPF draws the paragraph-end mark: Tahoma shows
        // it as a box at the end of every wrapped line, Arial draws nothing. Null on Windows.
        private static readonly FontFamily WineFace = Host.Wine.Running ? new FontFamily("Arial, Global User Interface") : null;

        private static Choice[] _all;

        // Measured against Segoe UI: words the panels and the settings actually show, upper and lower case.
        private const string Sample = "Beast Dragon Mech Murloc Undead Elemental Session Recap Turn 7 8421 Settings";

        /// <summary>Every choice, today's first.</summary>
        internal static Choice[] All
        {
            get
            {
                if (_all != null) return _all;
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "fonts") + Path.DirectorySeparatorChar;
                var shantell = new Choice { Id = "shantell", Name = "Shantell Sans" };
                shantell.Body = shantell.Head = Scaled(dir, "Shantell Sans", out shantell.BodyScale);
                shantell.HeadScale = shantell.BodyScale;
                var cinzel = new Choice { Id = "cinzel", Name = "Cinzel" };
                cinzel.Body = Scaled(dir, "Cinzel", out cinzel.BodyScale);
                cinzel.Head = Scaled(dir, "Cinzel Decorative", out cinzel.HeadScale);
                return _all = new[] { new Choice { Id = "", Name = "Segoe UI" }, shantell, cinzel };
            }
        }

        // The face from its file, scaled to Segoe UI's width, with Segoe UI behind it for missing letters.
        private static FontFamily Scaled(string dir, string family, out double scale)
        {
            string target = new Uri(dir).AbsoluteUri + "#" + family;
            scale = 1;
            try
            {
                double segoe = Width(new FontFamily("Segoe UI")), face = Width(new FontFamily(new Uri(dir), "./#" + family));
                if (segoe > 0 && face > 0) scale = Math.Max(0.7, Math.Min(1.15, segoe / face));
            }
            catch { }
            var ff = new FontFamily();
            ff.FamilyNames[XmlLanguage.GetLanguage("en-us")] = family;
            ff.FamilyMaps.Add(new FontFamilyMap { Target = target, Scale = scale });
            // A letter the face lacks falls through, map by map: Segoe UI (Cyrillic, like the rest of the
            // window today), then WPF's own composite, which reaches the system's Japanese, Korean,
            // Chinese and Thai fonts the way an unset font does.
            ff.FamilyMaps.Add(new FontFamilyMap { Target = "Segoe UI" });
            ff.FamilyMaps.Add(new FontFamilyMap { Target = "Global User Interface" });
            return ff;
        }

        private static double Width(FontFamily family) =>
            new FormattedText(Sample, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(family, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 100, Brushes.White, 1.0).WidthIncludingTrailingWhitespace;

        internal static Choice Pick(string id)
        {
            foreach (var c in All) if (c.Id == (id ?? "")) return c;
            return All[0];
        }

        internal static Choice Current => Pick(Config?.FontChoice);

        /// <summary>The current typeface on everything inside <paramref name="el"/> (today's: the
        /// property cleared, so it is exactly what it was before this setting existed).</summary>
        internal static void Apply(FrameworkElement el) => Apply(el, Current);

        internal static void Apply(FrameworkElement el, Choice c)
        {
            if (el == null) return;
            var face = c.Body ?? WineFace;
            if (face == null) el.ClearValue(TextElement.FontFamilyProperty);
            else el.SetValue(TextElement.FontFamilyProperty, face);
        }

        /// <summary>Under Wine, puts Arial on a window or popup root that sets no face of its own.</summary>
        internal static void WineDefault(FrameworkElement el)
        {
            if (WineFace == null || el == null || el.ReadLocalValue(TextElement.FontFamilyProperty) != DependencyProperty.UnsetValue) return;
            el.SetValue(TextElement.FontFamilyProperty, WineFace);
        }

        /// <summary>Puts the current face on a text that is measured before it joins its window (where it
        /// would inherit the face): without this it measures in the system's font and is drawn in another.
        /// Today's face clears it, so a text measured again after a change back is not left on the old one.</summary>
        internal static T Body<T>(T t) where T : TextBlock
        {
            var face = Current.Body ?? WineFace;
            if (face != null) t.FontFamily = face;
            else t.ClearValue(TextBlock.FontFamilyProperty);
            return t;
        }

        /// <summary>A heading (page title, group header, a window's name) in the heading face.</summary>
        internal static TextBlock Head(TextBlock t) => Head(t, Current);

        internal static TextBlock Head(TextBlock t, Choice c)
        {
            if (c.Head != null) t.FontFamily = c.Head;
            return t;
        }
    }
}
