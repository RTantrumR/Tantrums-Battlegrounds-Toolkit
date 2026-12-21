using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Host;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// A texture filling the dock boxes themselves, under their text (owner, 2026-12-20/21: "just a filling element
    /// of the panels themselves ... an underlaying texture"). Sixteen fills: thirteen cut from the game's own textures
    /// (Battlegrounds board skins, the deck panel's felt, the hero picker's velvet, parchment, a marble tile) and three
    /// made for the toolkit (docs/branches/panel-fills). Each tile is a seamless 256 px picture in data\fills, darkened
    /// at load toward the boxes' dark glass by <see cref="PluginConfig.PanelFillStrength"/>, and each fill names the
    /// text colour that goes with it (<see cref="PanelInk"/> derives the other tones toward the fill's own colour).
    ///
    /// The tile repeats at 128 px on a 1080-high game, and its grain is set by where a box stands on the canvas, so it
    /// runs on across joined boxes.
    /// </summary>
    public static class PanelFill
    {
        public sealed class Fill
        {
            public readonly string Id; public readonly Color Text;
            public Fill(string id, Color text) { Id = id; Text = text; }
        }

        private static Color C(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

        /// <summary>The fills, in the order Settings shows them, each with its text colour: the fill's own hue, but near
        /// white, so it stands out from the fill rather than blending in (owner, 2026-12-21).</summary>
        public static readonly Fill[] All =
        {
            new Fill("void", C(0xF6F0FF)),      // first: the one to show the feature by (owner, 2026-12-22)
            new Fill("fireFestival", C(0xFAF1E2)), new Fill("murlocTavern", C(0xFAF2E6)), new Fill("nomisKitchen", C(0xFAF2E4)),
            new Fill("wondersWood", C(0xFBEFE0)), new Fill("iceforge", C(0xF2F6FC)), new Fill("shipwreck", C(0xF0F8F6)),
            new Fill("cosmic", C(0xF1F3FF)), new Fill("mecha", C(0xF6F0EC)), new Fill("deathwing", C(0xFCF0E9)),
            new Fill("felt", C(0xF8F5E4)), new Fill("velvet", C(0xFCF0EA)), new Fill("parchment", C(0xFDF7E9)),
            new Fill("marble", C(0xF8F8F6)), new Fill("leather", C(0xFAF0E4)), new Fill("steel", C(0xF4F6F9)),
        };

        /// <summary>The setting's words: "None", then the fills' ids.</summary>
        public static readonly string[] Names = new[] { "None" }.Concat(All.Select(f => f.Id)).ToArray();

        public const int DefaultStrength = 100, MinStrength = 10, MaxStrength = 100, DefaultTransparency = 14;
        // The text on a fill reads at least this well (WCAG contrast): a fill lighter than that is darkened as a whole,
        // its grain kept (the light planks, parchment and marble; owner, 2026-12-21: "woods could have slightly darker tone").
        // Past 80% strength the floor eases to 7, so the top of the slider still brings more of the fill out. A dark text
        // the player picked changes nothing here: on a lighter fill the gold, green and red numbers wash out.
        private const double MinContrast = 9, MinContrastFull = 7;
        private const double DarkText = 0.18;           // luminance under which a text counts as dark
        private const double TileOnScreen = 128;        // the 256 px tile's size on a 1080-high game
        internal static readonly Color Glass = Color.FromRgb(0x0A, 0x0D, 0x14);
        private const byte GlassAlpha = 0xDC;           // the boxes' own see-through (their PanelBg)

        /// <summary>The boxes a fill can be on, by their dock ids, in the order Settings shows them.</summary>
        public static readonly string[] Boxes = { "sidebar", "tribes", "turn", "session", "apm", "timewarp", "cards" };
        private static HashSet<string> _off = new HashSet<string>();
        /// <summary>That box wears the fill (when one is picked).</summary>
        public static bool On(string box) => !_off.Contains(box);
        /// <summary>True for what PanelFillOff may say: nothing, or boxes joined by commas.</summary>
        public static bool IsOff(string s) => string.IsNullOrEmpty(s) || s.Split(',').All(Boxes.Contains);

        /// <summary>The fill worn now; null = none.</summary>
        public static Fill Current { get; private set; }
        /// <summary>The worn fill's own colour once darkened (the tones are derived toward it); the glass without one.</summary>
        public static Color Ground { get; private set; } = Glass;
        public static int Version { get; private set; }

        private static ImageSource _tile, _inner, _hover;      // the fill, and its shades for what stands inside a box
        private static bool _darkText;
        private static string _shown, _loaded;
        private static readonly ConditionalWeakTable<Border, object> Aligned = new ConditionalWeakTable<Border, object>();

        public static bool IsName(string s) => Names.Contains(s);

        /// <summary>Takes the fill from the settings. True when it changed. Call before PanelInk.Apply.</summary>
        public static bool Apply(PluginConfig config)
        {
            string id = config != null && IsName(config.PanelFill) ? config.PanelFill : "None";
            int strength = config == null ? DefaultStrength : Math.Max(MinStrength, Math.Min(MaxStrength, config.PanelFillStrength));
            var fill = All.FirstOrDefault(f => f.Id == id);
            bool dark = fill != null && IsDark(TextOn(fill, config));
            string tile = id + "|" + strength + (dark ? "|dark" : "");      // a dark text turns the inner grounds light
            string off = fill == null ? "" : config?.PanelFillOff ?? "";
            double see = (100 - Math.Max(0, Math.Min(100, config?.PanelBackTransparency ?? DefaultTransparency))) / (100.0 - DefaultTransparency);
            string key = tile + "|" + off + "|" + see;
            if (key == _shown) return false;
            _shown = key;
            _see = see;
            _off = new HashSet<string>(off.Split(','));
            if (tile != _loaded) { _loaded = tile; Wear(fill, strength, dark); }
            Version++;
            return true;
        }

        // The tile and its shades, made from the fill's file.
        private static void Wear(Fill fill, int strength, bool dark)
        {
            Color ground = Glass;
            var tile = fill == null ? null : Load(fill, strength / 100.0, out ground);
            _darkText = dark;
            Current = tile == null ? null : fill;
            Ground = tile == null ? Glass : ground;
            _tile = tile;
            _inner = tile == null ? null : Shade(tile, dark, dark ? 0.25 : 0.35);
            _hover = tile == null ? null : Shade(tile, true, dark ? 0.45 : 0.15);
        }

        /// <summary>A box's background: the fill's tile, or <paramref name="plain"/> without one; either as see-through as
        /// <paramref name="plain"/> is, by the background transparency.</summary>
        public static Brush Background(Brush plain, bool fill) => Brush(fill ? _tile : null, 1, AlphaOf(plain)) ?? Glazed(plain);

        /// <summary>The ground of a card or a button inside a box: <paramref name="plain"/> without a fill; on one, the fill in
        /// a darker shade under light text and a lighter one under dark text, so the text keeps reading.</summary>
        public static Brush Inner(Brush plain, bool fill) => Brush(fill ? _inner : null, 1, AlphaOf(plain)) ?? Glazed(plain);
        /// <summary>The same under the mouse.</summary>
        public static Brush InnerHover(Brush plain, bool fill) => Brush(fill ? _hover : null, 1, AlphaOf(plain)) ?? Glazed(plain);

        // PanelBackTransparency against its own default, at which every ground is as the toolkit drew it before the setting:
        // the boxes' glass 14% see-through, the lists under the quick search bar 5%, inner cards solid.
        private static double _see = 1;
        private static byte AlphaOf(Brush plain) => (byte)Math.Round(Math.Min(255, ((SolidColorBrush)plain).Color.A * _see));
        private static Brush Glazed(Brush plain)
        {
            if (_see == 1) return plain;
            var c = ((SolidColorBrush)plain).Color;
            return Frozen(Color.FromArgb(AlphaOf(plain), c.R, c.G, c.B));
        }

        /// <summary>A field's ground: one solid colour, as the typing window laid over the field has to match it.</summary>
        public static Color Field(Color plain)
        {
            if (_tile == null) return plain;
            byte to = _darkText ? (byte)0xFF : (byte)0;
            double t = _darkText ? 0.3 : 0.5;
            Func<byte, byte> mix = v => (byte)Math.Round(v + (to - v) * t);
            return Color.FromRgb(mix(Ground.R), mix(Ground.G), mix(Ground.B));
        }
        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        /// <summary>The text colour on a fill (null = none): the player's own, else the fill's.</summary>
        public static Color TextOn(Fill fill, PluginConfig config)
        {
            Color own;
            return ColorWheel.TryParse(config?.PanelText, out own) ? own : fill?.Text ?? PanelInk.DefaultBright;
        }

        private static bool IsDark(Color text) => PanelInk.Luminance(text) < DarkText;

        /// <summary>A fill's own background whatever is worn (Settings' pictures of each fill).</summary>
        public static Brush Sample(Fill fill, PluginConfig config, double scale = 1, bool solid = false)
        {
            Color ground;
            return Brush(Load(fill, Math.Max(MinStrength, Math.Min(MaxStrength, config.PanelFillStrength)) / 100.0, out ground), scale, solid ? (byte)255 : GlassAlpha);
        }

        private static Brush Brush(ImageSource tile, double scale, byte alpha)
        {
            if (tile == null) return null;
            double k = 1;
            try { var c = HostServices.Overlay?.Canvas; if (c != null && c.ActualHeight >= 360) k = c.ActualHeight / 1080.0; } catch { }
            double t = TileOnScreen * k * scale;
            return new ImageBrush(tile) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, t, t), Stretch = Stretch.Fill, Opacity = alpha / 255.0 };
        }

        /// <summary>Keeps a box's tile in step with where it stands on the canvas, so the grain runs on across joined boxes.</summary>
        public static void Align(Border root)
        {
            if (root == null) return;
            object unused;
            if (Aligned.TryGetValue(root, out unused)) return;
            Aligned.Add(root, null);
            root.LayoutUpdated += (s, e) =>
            {
                var b = root.Background as ImageBrush;
                if (b == null || b.IsFrozen) return;
                var parent = VisualTreeHelper.GetParent(root) as Canvas;
                if (parent == null) return;
                double x = Canvas.GetLeft(root), y = Canvas.GetTop(root), t = b.Viewport.Width;
                if (double.IsNaN(x)) x = 0;
                if (double.IsNaN(y)) y = 0;
                if (t <= 0) return;
                var want = new Rect(-Mod(x, t), -Mod(y, t), t, t);
                if (b.Viewport != want) b.Viewport = want;
            };
        }

        private static Color Scaled(Color c, double k) => Color.FromRgb((byte)Math.Round(c.R * k), (byte)Math.Round(c.G * k), (byte)Math.Round(c.B * k));

        private static double Mod(double a, double m) => ((a % m) + m) % m;

        // The tile mixed toward white or black.
        private static ImageSource Shade(BitmapSource tile, bool white, double t)
        {
            int w = tile.PixelWidth, h = tile.PixelHeight, to = white ? 255 : 0;
            var px = new byte[w * h * 4];
            tile.CopyPixels(px, w * 4, 0);
            for (int i = 0; i < px.Length; i++) if (i % 4 != 3) px[i] = (byte)Math.Round(px[i] + (to - px[i]) * t);
            var made = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
            made.Freeze();
            return made;
        }

        // The tile, mixed toward the boxes' glass: strength = how much of the texture shows. Its mean colour comes back
        // as the ground the text tones are derived toward.
        private static BitmapSource Load(Fill fill, double strength, out Color ground)
        {
            ground = Glass;
            try
            {
                string path = CardStore.BundledDataPath(Path.Combine("fills", fill.Id + ".jpg"));
                if (path == null) return null;
                var src = new BitmapImage();
                src.BeginInit(); src.CacheOption = BitmapCacheOption.OnLoad; src.UriSource = new Uri(path); src.EndInit();
                var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
                var px = new byte[h * stride];
                bgra.CopyPixels(px, stride, 0);
                // The texture under the glass, and its mean colour: the ground the text stands on.
                double sr = 0, sg = 0, sb = 0;
                for (int i = 0; i < px.Length; i += 4)
                {
                    sb += px[i] * strength + Glass.B * (1 - strength); sg += px[i + 1] * strength + Glass.G * (1 - strength); sr += px[i + 2] * strength + Glass.R * (1 - strength);
                }
                long n = px.Length / 4;
                var mean = Color.FromRgb((byte)(sr / n), (byte)(sg / n), (byte)(sb / n));
                // Darker as a whole until the fill's text reads well enough on it.
                double k = 1, least = MinContrast - (MinContrast - MinContrastFull) * Math.Max(0, (strength - 0.8) / 0.2);
                while (k > 0.2 && PanelInk.Contrast(fill.Text, Scaled(mean, k)) < least) k -= 0.01;
                for (int i = 0; i < px.Length; i += 4)
                {
                    double b = (px[i] * strength + Glass.B * (1 - strength)) * k, g = (px[i + 1] * strength + Glass.G * (1 - strength)) * k, r = (px[i + 2] * strength + Glass.R * (1 - strength)) * k;
                    px[i] = (byte)Math.Round(b); px[i + 1] = (byte)Math.Round(g); px[i + 2] = (byte)Math.Round(r); px[i + 3] = 255;      // solid: how see-through it is comes with the brush
                }
                ground = Scaled(mean, k);
                var tile = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, stride);
                tile.Freeze();
                return tile;
            }
            catch { return null; }
        }
    }
}
