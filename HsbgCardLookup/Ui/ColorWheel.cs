using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// A colour picker, as wide as its place: a hue and saturation disc, and beside it a sample the caller gives, a
    /// brightness bar and the colour as #RRGGBB, which can be typed. <see cref="Picked"/> fires with every change, a drag included, so a caller applying it to the boxes
    /// goes through SettingsWindow.ChangedLive (owner, 2026-12-21: any of 256³ colours, for the panel text).
    /// </summary>
    public sealed class ColorWheel : DockPanel
    {
        public event Action<Color> Picked;

        private readonly double _d;
        private readonly Canvas _disc;
        private readonly Ellipse _discMark;
        private readonly Canvas _barRoom;
        private readonly Border _bar;
        private readonly LinearGradientBrush _barFill;
        private readonly Border _barMark;
        private readonly TextBox _hex;
        private readonly Border _swatch;
        private double _h, _s, _v = 1;
        private bool _typing;

        public ColorWheel(Color start, UIElement sample, double size = 168)
        {
            _d = size;
            LastChildFill = true;

            _disc = new Canvas { Width = _d, Height = _d, Cursor = Cursors.Cross, Background = Brushes.Transparent };
            _disc.Children.Add(new Image { Source = Disc((int)_d), Width = _d, Height = _d });
            _discMark = new Ellipse { Width = 12, Height = 12, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
            _disc.Children.Add(_discMark);
            Drag(_disc, p =>
            {
                double dx = p.X - _d / 2, dy = p.Y - _d / 2, r = Math.Sqrt(dx * dx + dy * dy) / (_d / 2);
                _h = (Math.Atan2(dy, dx) * 180 / Math.PI + 360) % 360;
                _s = Math.Min(1, r);
                Changed();
            });

            _barFill = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            _barFill.GradientStops.Add(new GradientStop(Colors.Black, 0));
            _barFill.GradientStops.Add(new GradientStop(Colors.White, 1));
            _barMark = new Border { Width = 6, Height = 20, BorderBrush = Brushes.White, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(2), IsHitTestVisible = false };
            _barRoom = new Canvas { Height = 20, Margin = new Thickness(0, 12, 0, 10), Cursor = Cursors.SizeWE, Background = Brushes.Transparent };
            _bar = new Border { Height = 14, CornerRadius = new CornerRadius(7), Background = _barFill, BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1) };
            Canvas.SetTop(_bar, 3);
            _barRoom.Children.Add(_bar);
            _barRoom.Children.Add(_barMark);
            _barRoom.SizeChanged += (s, e) => { _bar.Width = _barRoom.ActualWidth; PlaceBarMark(); };
            Drag(_barRoom, p => { _v = Math.Max(0, Math.Min(1, (p.X - 3) / Math.Max(1, _barRoom.ActualWidth - 6))); Changed(); });

            _swatch = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(5), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0) };
            _hex = new TextBox
            {
                Width = 86, FontSize = 14, Padding = new Thickness(6, 3, 6, 3), VerticalContentAlignment = VerticalAlignment.Center,
                Background = UiKit.Br(UiKit.RowBg), Foreground = UiKit.TextPrimary, BorderBrush = UiKit.StrokeBrush, CaretBrush = UiKit.TextPrimary,
                FontFamily = new FontFamily("Consolas"), MaxLength = 7
            };
            _hex.TextChanged += (s, e) =>
            {
                if (_typing) return;
                Color c;
                if (TryParse(_hex.Text, out c)) { _typing = true; try { Set(c, false); Picked?.Invoke(c); } finally { _typing = false; } }
            };
            var hexRow = new StackPanel { Orientation = Orientation.Horizontal };
            hexRow.Children.Add(_swatch);
            hexRow.Children.Add(_hex);

            _disc.Margin = new Thickness(0, 0, 18, 0);
            _disc.VerticalAlignment = VerticalAlignment.Top;
            SetDock(_disc, Dock.Left);
            Children.Add(_disc);
            var side = new DockPanel { LastChildFill = true };
            SetDock(hexRow, Dock.Bottom);
            SetDock(_barRoom, Dock.Bottom);
            side.Children.Add(hexRow);
            side.Children.Add(_barRoom);
            side.Children.Add(sample);
            Children.Add(side);
            Set(start, true);
        }

        public Color Value => FromHsv(_h, _s, _v);

        /// <summary>Shows a colour without telling anyone.</summary>
        public void Set(Color c, bool writeHex = true)
        {
            ToHsv(c, out _h, out _s, out _v);
            Draw(writeHex);
        }

        private void Changed()
        {
            Draw(true);
            Picked?.Invoke(Value);
        }

        private void Draw(bool writeHex)
        {
            double r = _s * _d / 2, a = _h * Math.PI / 180;
            Canvas.SetLeft(_discMark, _d / 2 + r * Math.Cos(a) - 6);
            Canvas.SetTop(_discMark, _d / 2 + r * Math.Sin(a) - 6);
            _barFill.GradientStops[1].Color = FromHsv(_h, _s, 1);
            PlaceBarMark();
            var c = Value;
            _swatch.Background = new SolidColorBrush(c);
            if (writeHex && !_typing) { _typing = true; try { _hex.Text = Hex(c); } finally { _typing = false; } }
        }

        private void PlaceBarMark() => Canvas.SetLeft(_barMark, _v * Math.Max(0, _barRoom.ActualWidth - 6));

        // A press, then every move until the release, in the element's own coordinates.
        private static void Drag(FrameworkElement el, Action<Point> at)
        {
            el.MouseLeftButtonDown += (s, e) => { el.CaptureMouse(); at(e.GetPosition(el)); e.Handled = true; };
            el.MouseMove += (s, e) => { if (el.IsMouseCaptured) at(e.GetPosition(el)); };
            el.MouseLeftButtonUp += (s, e) => { if (el.IsMouseCaptured) el.ReleaseMouseCapture(); };
        }

        // The disc at full brightness: hue round it, saturation out from the middle, smoothed at the rim.
        private static BitmapSource Disc(int n)
        {
            var px = new byte[n * n * 4];
            double c = (n - 1) / 2.0;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double dx = x - c, dy = y - c, r = Math.Sqrt(dx * dx + dy * dy) / c;
                    if (r > 1.0 + 1.0 / c) continue;
                    var col = FromHsv((Math.Atan2(dy, dx) * 180 / Math.PI + 360) % 360, Math.Min(1, r), 1);
                    double alpha = Math.Max(0, Math.Min(1, (1.0 - r) * c + 1));
                    int i = (y * n + x) * 4;
                    px[i] = (byte)(col.B * alpha); px[i + 1] = (byte)(col.G * alpha); px[i + 2] = (byte)(col.R * alpha); px[i + 3] = (byte)(255 * alpha);
                }
            var bmp = BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4);
            bmp.Freeze();
            return bmp;
        }

        public static string Hex(Color c) => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");

        public static bool TryParse(string s, out Color c)
        {
            c = Colors.White;
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim().TrimStart('#');
            int v;
            if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return false;
            c = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return true;
        }

        public static Color FromHsv(double h, double s, double v)
        {
            double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c, r, g, b;
            if (h < 60) { r = c; g = x; b = 0; } else if (h < 120) { r = x; g = c; b = 0; } else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; } else if (h < 300) { r = x; g = 0; b = c; } else { r = c; g = 0; b = x; }
            return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
        }

        public static void ToHsv(Color col, out double h, out double s, out double v)
        {
            double r = col.R / 255.0, g = col.G / 255.0, b = col.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            v = max; s = max <= 0 ? 0 : d / max;
            if (d <= 0) h = 0;
            else if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }
    }
}
