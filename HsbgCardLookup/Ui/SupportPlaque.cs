using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml;
using HsbgCardLookup.Data;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The site's Support button: a dark wood board in a thin brass frame, a painted heart on its left and the label
    /// as plain text. Drawn from the site's own pieces (data\support, copied from its components/support-plaque): the
    /// two ends and the heart are stacks of traced outlines, the middle is one column of coloured rows stretched to
    /// the width. All sizes are the art's, in units of the height / 387 (the site's support-plaque.css).
    /// </summary>
    internal static class SupportPlaque
    {
        private const double ArtH = 387, EndW = 189, RailFrom = 183;
        private const double HeartX = 144, HeartY = 50, HeartW = 331, HeartH = 276;
        private const double PadLeft = 545, PadRight = 215;
        private const double Lit = 1.15;                                // under the mouse, as the site's brightness(1.15)
        private static readonly Color Ink = Color.FromRgb(0xE8, 0xD5, 0xA3);

        private sealed class Pieces { public ImageSource Left, Right, Heart; public Brush Rail, Ink; }
        private static Pieces _plain, _lit;
        private static bool _loaded;

        /// <summary>The plaque with that label, so many pixels high; null when its pieces are not there.</summary>
        public static FrameworkElement Create(string label, double height = 40)
        {
            if (!_loaded) { _loaded = true; try { _plain = Load(1); _lit = Load(Lit); } catch { _plain = _lit = null; } }
            if (_plain == null || _lit == null) return null;

            double u = height / ArtH;
            var rail = new System.Windows.Shapes.Rectangle { Margin = new Thickness(RailFrom * u, 0, RailFrom * u, 0) };
            var left = new Image { Width = EndW * u, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left };
            var right = new Image { Width = EndW * u, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Right };
            var heart = new Image
            {
                Width = HeartW * u, Height = HeartH * u, Stretch = Stretch.Fill, Margin = new Thickness(HeartX * u, HeartY * u, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
            };
            var text = new TextBlock { Text = label, FontSize = 14, FontWeight = FontWeights.Bold };
            var grid = new Grid { Height = height, MinWidth = 900 * u, Cursor = System.Windows.Input.Cursors.Hand, Background = Brushes.Transparent, UseLayoutRounding = false };
            grid.Children.Add(rail);
            grid.Children.Add(left);
            grid.Children.Add(right);
            grid.Children.Add(heart);
            // A label longer than its room is set smaller, never cut or wrapped: the board has one line.
            grid.Children.Add(new Viewbox
            {
                Child = text, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(PadLeft * u, 0, PadRight * u, 0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            });

            Action<Pieces> wear = p => { rail.Fill = p.Rail; left.Source = p.Left; right.Source = p.Right; heart.Source = p.Heart; text.Foreground = p.Ink; };
            wear(_plain);
            grid.MouseEnter += (s, e) => wear(_lit);
            grid.MouseLeave += (s, e) => wear(_plain);
            return grid;
        }

        private static Pieces Load(double light)
        {
            var p = new Pieces { Left = Piece("board-left", light), Right = Piece("board-right", light), Heart = Piece("heart", light), Rail = Rail(light), Ink = new SolidColorBrush(Shade(Ink, light)) };
            p.Ink.Freeze();
            return p;
        }

        private static XmlElement Svg(string name)
        {
            string path = CardStore.BundledDataPath(System.IO.Path.Combine("support", name + ".svg"));
            if (path == null) throw new System.IO.FileNotFoundException(name);
            var doc = new XmlDocument { XmlResolver = null };
            doc.Load(path);
            return doc.DocumentElement;
        }

        private static double[] Numbers(string s) =>
            Array.ConvertAll(s.Split(new[] { ' ', ',', '(', ')' }, StringSplitOptions.RemoveEmptyEntries), x => double.Parse(x, CultureInfo.InvariantCulture));

        // A traced piece: its paths one over another, darkest first, inside its view box.
        private static ImageSource Piece(string name, double light)
        {
            var svg = Svg(name);
            var box = Numbers(svg.GetAttribute("viewBox"));
            var frame = new Rect(box[0], box[1], box[2], box[3]);
            var all = new DrawingGroup { ClipGeometry = new RectangleGeometry(frame) };
            all.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(frame)));      // the picture is the view box, not the paths' bounds
            foreach (XmlNode g in svg.ChildNodes)
            {
                var layer = g as XmlElement;
                if (layer == null || layer.LocalName != "g") continue;
                var paths = new DrawingGroup();
                string move = layer.GetAttribute("transform");
                if (move.StartsWith("translate", StringComparison.Ordinal)) { var t = Numbers(move.Substring(9)); paths.Transform = new TranslateTransform(t[0], t.Length > 1 ? t[1] : 0); }
                foreach (XmlNode n in layer.ChildNodes)
                {
                    var path = n as XmlElement;
                    if (path == null || path.LocalName != "path") continue;
                    paths.Children.Add(new GeometryDrawing(new SolidColorBrush(Shade(Hex(path.GetAttribute("fill")), light)), null, Geometry.Parse(path.GetAttribute("d"))));
                }
                all.Children.Add(paths);
            }
            var image = new DrawingImage(all);
            image.Freeze();
            return image;
        }

        // The middle: the rail's rows as one brush, each row a band with hard edges.
        private static Brush Rail(double light)
        {
            var svg = Svg("board-rail");
            double h = Numbers(svg.GetAttribute("viewBox"))[3];
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            foreach (XmlNode n in svg.ChildNodes)
            {
                var row = n as XmlElement;
                if (row == null || row.LocalName != "rect") continue;
                double y = double.Parse(row.GetAttribute("y"), CultureInfo.InvariantCulture), rows = double.Parse(row.GetAttribute("height"), CultureInfo.InvariantCulture);
                var c = Shade(Hex(row.GetAttribute("fill")), light);
                brush.GradientStops.Add(new GradientStop(c, y / h));
                brush.GradientStops.Add(new GradientStop(c, (y + rows) / h));
            }
            brush.Freeze();
            return brush;
        }

        private static Color Hex(string s) => (Color)ColorConverter.ConvertFromString(s);

        private static Color Shade(Color c, double k) =>
            Color.FromRgb((byte)Math.Min(255, Math.Round(c.R * k)), (byte)Math.Min(255, Math.Round(c.G * k)), (byte)Math.Min(255, Math.Round(c.B * k)));
    }
}
