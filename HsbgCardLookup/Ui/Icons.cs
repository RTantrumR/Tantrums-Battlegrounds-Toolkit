using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace HsbgCardLookup.Ui
{
    /// <summary>The settings' few icons. Segoe MDL2 Assets ships with Windows 10 and 11 only; where it is
    /// missing (Wine, older Windows) each is drawn as a 16x16 outline in the same brush instead of a box.</summary>
    internal static class Icons
    {
        public const string Folder = "\uED25", Refresh = "\uE72C", Delete = "\uE74D", Warning = "\uE7BA", Pin = "\uE840";

        private static readonly Dictionary<string, string> Drawn = new Dictionary<string, string>
        {
            [Folder] = "M1.5,3.5 L6,3.5 L7.5,5 L14.5,5 L14.5,12.5 L1.5,12.5 Z",
            [Refresh] = "M13.5,8 A5.5,5.5 0 1 1 11.9,4.1 M12,1.3 L12,4.3 L9,4.3",
            [Delete] = "M2.5,4 L13.5,4 M6,4 L6,2 L10,2 L10,4 M4,4 L4.8,14 L11.2,14 L12,4 M6.8,6.5 L6.8,11.5 M9.2,6.5 L9.2,11.5",
            [Warning] = "M8,1.8 L14.8,13.8 L1.2,13.8 Z M8,6 L8,9.5 M8,11.5 L8,11.6",
            [Pin] = "M10,1.5 L14.5,6 M11.5,3 L7.5,6.5 L5,6.5 L9.5,11 L9.5,8.5 L13,4.5 M7.2,8.8 L2,14",
        };

        private static bool? _fontPresent;

        private static bool FontPresent
        {
            get
            {
                if (_fontPresent == null)
                {
                    GlyphTypeface face;
                    var typeface = new Typeface(new FontFamily("Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                    _fontPresent = typeface.TryGetGlyphTypeface(out face) && face.CharacterToGlyphMap.ContainsKey(Refresh[0]);
                }
                return _fontPresent.Value;
            }
        }

        public static FrameworkElement Make(string glyph, double size, Brush brush)
        {
            string data;
            if (FontPresent || !Drawn.TryGetValue(glyph, out data))
                return new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size, Foreground = brush };
            var shape = new Path
            {
                Data = Geometry.Parse(data), Stroke = brush, StrokeThickness = 1.3, Width = 16, Height = 16,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            };
            return new Viewbox { Width = size, Height = size, Child = shape };
        }

        public static void SetBrush(FrameworkElement icon, Brush brush)
        {
            var text = icon as TextBlock;
            if (text != null) { text.Foreground = brush; return; }
            var shape = (icon as Viewbox)?.Child as Path;
            if (shape != null) shape.Stroke = brush;
        }
    }
}
