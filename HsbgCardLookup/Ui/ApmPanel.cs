using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using HsbgCardLookup.Config;
using HsbgCardLookup.Host;
using HsbgCardLookup.Localization;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The player's actions in numbers: a small table, a row per number the player wants (config <c>ApmNow</c>,
    /// <c>ApmHighest</c>, <c>ApmTurn</c>, <c>ApmMatch</c>), counted by <see cref="Game.ApmWatcher"/>. Lives on the
    /// overlay canvas; moved and scaled like <see cref="TurnCounterPanel"/> (config <c>ApmHud</c>, XF = its RIGHT edge).
    /// </summary>
    public sealed class ApmPanel : IDockPanel
    {
        public string DockId => "apm";
        private static PanelLook Look => PanelInk.For("apm");      // its fill, if it wears one, and the text tones on it
        // Above or below another box it shares that box's width; beside one it keeps its own height (its rows).
        public bool DockStretches(bool stacked) => stacked;
        public double DockLength(bool stacked) => stacked ? _root.ActualWidth : _root.ActualHeight;
        public Border DockRoot => _root;
        public double DockScaleFloor => Math.Max(MinScale, PanelDock.StandardShare(DefaultScale));
        public double DockScaleCeiling => MaxScale;
        public double DockScale
        {
            get { return _scale; }
            set
            {
                _scale = Clamp(value, MinScale, MaxScale); _shown = null;
                if (_root.Visibility != Visibility.Collapsed) Layout();
                Save();
            }
        }
        public void DockMoveTo(double left, double top, bool save)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0) return;
            Canvas.SetLeft(_root, left); Canvas.SetTop(_root, top);
            _xf = (left + _root.ActualWidth) / canvas.ActualWidth; _yf = top / canvas.ActualHeight;
            if (save) Save();
        }

        private const double MinScale = 0.4, MaxScale = 4;
        private const double DefaultScale = 1;
        private const double DefaultXF = 0.8, DefaultYF = 0.0024;     // top, left of the turn counter
        private const double ValueWidth = 50, Gap = 8;                // at scale 1: "188.8", and the room on both sides of the divider

        private readonly PluginConfig _config;
        private readonly Dispatcher _ui;
        private readonly Border _root;
        private readonly StackPanel _body = new StackPanel();
        private readonly List<TextBlock> _values = new List<TextBlock>();
        private readonly Game.ApmWatcher _apm;
        private readonly Border _handle;
        private readonly DispatcherTimer _handleHide;

        private bool _attached;
        private double _xf = DefaultXF, _yf = DefaultYF, _scale;   // _scale 0 = not settled yet
        private bool _dragging, _resizing, _moved;
        private Point _startCursor;
        private double _startLeft, _startTop, _startScale;
        private string _shown;                // what the table was last built from

        private static readonly Brush PanelBg = Frozen(Color.FromArgb(0xDC, 0x0A, 0x0D, 0x14));

        public ApmPanel(PluginConfig config, Dispatcher ui, Game.ApmWatcher apm)
        {
            _config = config; _ui = ui; _apm = apm;
            var arrow = new Path
            {
                Data = Geometry.Parse("M3 9 L9 3 M9 3 L9 6 M9 3 L6 3"),
                Stroke = Brushes.White, StrokeThickness = 1.6, Stretch = Stretch.Uniform, Margin = new Thickness(4)
            };
            _handle = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x00, 0x00, 0x00)),
                BorderBrush = UiKit.AccentBrush, BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -3, -3, 0), Visibility = Visibility.Collapsed,
                Cursor = Cursors.SizeNESW, Child = arrow
            };
            var grid = new Grid();
            grid.Children.Add(_body);
            grid.Children.Add(_handle);
            _root = new Border
            {
                Background = Look.Background(PanelBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Visibility = Visibility.Collapsed,
                Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.75 },
                Child = grid
            };
            PanelFrame.Attach(_root);
            _root.SizeChanged += (s, e) => { if (!_dragging && !_resizing) ClampPosition(); };
            PanelDock.Register(this);

            _handleHide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _handleHide.Tick += (s, e) => { _handleHide.Stop(); if (!_resizing) _handle.Visibility = Visibility.Collapsed; };
            _handle.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginGesture(true, e); };
            _root.MouseLeftButtonDown += (s, e) => { e.Handled = true; BeginGesture(false, e); };
            _root.MouseMove += (s, e) =>
            {
                if (PanelDock.Grouped(this)) { _handle.Visibility = Visibility.Collapsed; return; }     // an assembled group has one arrow of its own
                _handle.Visibility = Visibility.Visible; _handleHide.Stop(); _handleHide.Start();
            };
            try { HostServices.Overlay?.SetHitTestVisible(_root); } catch { }

            _glide = new DispatcherTimer(DispatcherPriority.Render, ui) { Interval = TimeSpan.FromMilliseconds(33) };
            _glide.Tick += (s, e) => { try { Glide(); } catch { _glide.Stop(); } };

            LoadPlacement();
        }

        private void LoadPlacement()
        {
            _xf = DefaultXF; _yf = DefaultYF; _scale = 0;
            var p = _config.ApmHud;
            if (p != null && p.WF > 0) { _xf = p.XF; _yf = p.YF; _scale = Clamp(p.WF, MinScale, MaxScale); }
        }

        /// <summary>The saved place and size were replaced wholesale (a config import, a preset).</summary>
        public void ReloadPlacement() { LoadPlacement(); _shown = null; if (_root.Visibility != Visibility.Collapsed) Layout(); }

        /// <summary>About every 100 ms, on the UI thread.</summary>
        public void Poll()
        {
            try
            {
                bool ctx = ArrangeSession.Context;      // the counters are arranged: drawn for context
                if (!_config.ShowApmPanel || !AnyRow(_config) || (ArrangeSession.IsActive && !ctx)) { Hide(); return; }
                bool drawn = true;
                var m = _apm?.Match; _live = true;
                double[] numbers = m == null ? new double[4] : new[] { m.Apm, m.ThisTurn, m.Total, m.Highest };
                var g = HostServices.Game;
                if (g != null && g.IsBattlegroundsGame) { }
                else if (OpponentBoardPanel.TestBoard || ctx && PanelDock.CanvasReady) { numbers = Sample; _live = false; }
                // Out of a match laid out but not drawn, so the boxes joined to it keep their places (PanelDock.Present).
                else if (PanelDock.CanvasReady) drawn = false;
                else { Hide(); return; }
                Show(numbers, drawn);
                ArrangeSession.Fade(_root);
            }
            catch { }
        }

        public void OnSettingsChanged() { _shown = null; }
        public void OnLanguageChanged() { _shown = null; }
        public void CloseAll() { _ui.Invoke(new Action(() => { Hide(); RemoveHook(); })); }

        private void Hide()
        {
            if (_root.Visibility != Visibility.Collapsed) _root.Visibility = Visibility.Collapsed;
        }

        private void Show(double[] numbers, bool drawn)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || canvas.ActualHeight <= 0) return;
            if (!_attached)
            {
                canvas.Children.Add(OnOverlay.Of("apm", _root));
                canvas.SizeChanged += (s, e) => { if (_root.Visibility != Visibility.Collapsed) Layout(); };
                _attached = true;
            }
            if (_scale <= 0) { _scale = Clamp(DefaultScale * canvas.ActualHeight / 1080.0, MinScale, MaxScale); Save(); }
            string sig = string.Join("|", Strings.Web, _scale.ToString("0.###", CultureInfo.InvariantCulture), _config.ApmNow, _config.ApmHighest, _config.ApmTurn, _config.ApmMatch);
            bool rebuilt = sig != _shown;
            if (rebuilt)
            {
                _shown = sig;
                Fill(_body, _values, _config, _scale);
                _root.BorderBrush = Look.Line;
                _root.Background = Look.Background(PanelBg); PanelFill.Align(_root);
                Layout();
            }
            _numbers = numbers;
            if (rebuilt || !_glide.IsEnabled) { _now = numbers[0]; _highest = numbers[3]; }
            Put(_values, _config, new[] { _now, numbers[1], numbers[2], _highest });
            if (drawn && !_glide.IsEnabled) { _glideAt = DateTime.UtcNow; _glide.Start(); }
            var want = drawn ? Visibility.Visible : Visibility.Hidden;
            if (_root.Visibility != want) { _root.Visibility = want; Layout(); }
            if (rebuilt) PanelDock.Invalidate();
        }

        // ── The two APM numbers run through their tenths instead of jumping ─────────────────────
        //
        // Down with the turn's time, and up to the new number within a third of a second of an action. The whole
        // overlay is composed anew for every change on it, so the text is touched only when a tenth of it changes:
        // often in a turn's first seconds, a few times a second later on, never during a fight.
        private const double GlideSeconds = 0.11;
        private readonly DispatcherTimer _glide;
        private DateTime _glideAt;
        private double[] _numbers = new double[4];
        private double _now, _highest;
        private bool _live;                    // a match's numbers, not the sample's

        private void Glide()
        {
            if (_root.Visibility != Visibility.Visible) { _glide.Stop(); return; }
            var at = DateTime.UtcNow;
            double part = 1 - Math.Exp(-Math.Max(0, (at - _glideAt).TotalSeconds) / GlideSeconds);
            _glideAt = at;
            _now = Toward(_now, _live && _apm != null ? _apm.ApmNow : _numbers[0], part);
            _highest = Toward(_highest, _numbers[3], part);
            Put(_values, _config, new[] { _now, _numbers[1], _numbers[2], _highest });
        }

        private static double Toward(double from, double to, double part)
        {
            double v = from + (to - from) * part;
            return Math.Abs(to - v) < 0.04 ? to : v;
        }

        // ── The table ───────────────────────────────────────────────────────────────────────────

        private static readonly double[] Sample = { 24.3, 13, 187, 31.8 };

        private static bool AnyRow(PluginConfig c) => c.ApmNow || c.ApmHighest || c.ApmTurn || c.ApmMatch;

        // The rows switched on: the words, and which of the four numbers.
        private static IEnumerable<KeyValuePair<string, int>> Rows(PluginConfig c)
        {
            if (c.ApmNow) yield return new KeyValuePair<string, int>("apm.now", 0);
            if (c.ApmTurn) yield return new KeyValuePair<string, int>("apm.turn", 1);
            if (c.ApmMatch) yield return new KeyValuePair<string, int>("apm.match", 2);
            if (c.ApmHighest) yield return new KeyValuePair<string, int>("apm.highest", 3);
        }

        // The Session box's table: a line between the rows, one line down between the words and the numbers.
        // The numbers' column has one width whatever they are, so the box never changes size in a match.
        private static void Fill(StackPanel body, List<TextBlock> values, PluginConfig config, double s)
        {
            body.Children.Clear(); values.Clear();
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ValueWidth * s) });
            int row = 0;
            foreach (var kv in Rows(config))
            {
                if (row > 0)
                {
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var line = new Rectangle { Height = 1, Fill = Look.Line, Opacity = 0.9, SnapsToDevicePixels = true };
                    Grid.SetRow(line, row++); Grid.SetColumnSpan(line, 3);
                    grid.Children.Add(line);
                }
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(25 * s) });
                var name = new TextBlock { Text = Strings.T(kv.Key), Foreground = Look.Secondary, FontSize = 13.5 * s, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(name, row);
                grid.Children.Add(name);
                var value = new TextBlock { Foreground = Look.Bright, FontSize = 16 * s, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(value, row++); Grid.SetColumn(value, 2);
                grid.Children.Add(value);
                values.Add(value);
            }
            var divider = new Rectangle { Width = 1, Fill = Look.Line, Opacity = 0.9, Margin = new Thickness(Gap * s, 0, 0, 0), SnapsToDevicePixels = true };
            Grid.SetColumn(divider, 1); Grid.SetRowSpan(divider, Math.Max(1, row));
            grid.Children.Add(divider);
            body.Children.Add(grid);
        }

        private static void Put(List<TextBlock> values, PluginConfig config, double[] numbers)
        {
            int i = 0;
            foreach (var kv in Rows(config))
            {
                if (i >= values.Count) return;
                string text = numbers[kv.Value].ToString(kv.Value == 0 || kv.Value == 3 ? "0.0" : "0", CultureInfo.InvariantCulture);
                if (values[i].Text != text) values[i].Text = text;
                i++;
            }
        }

        private static Thickness Pad(double s) => new Thickness(9 * s, 2 * s, 3 * s, 2 * s);

        /// <summary>The box with these numbers at a scale, apart from the live one (the stream layout's); null with every row off.</summary>
        internal static Border Box(PluginConfig config, double[] numbers, double s)
        {
            if (!AnyRow(config)) return null;
            var body = new StackPanel(); var values = new List<TextBlock>();
            Fill(body, values, config, s); Put(values, config, numbers);
            var box = new Border
            {
                Background = Look.Background(PanelBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                Padding = Pad(s), Child = body, IsHitTestVisible = false
            };
            PanelFrame.Attach(box); PanelFill.Align(box);
            return box;
        }
        internal static double[] SampleNumbers => (double[])Sample.Clone();

        /// <summary>Its picture in the settings: the box with sample numbers, by the rows switched on.</summary>
        public static FrameworkElement Preview(PluginConfig config, out Action refresh)
        {
            var body = new StackPanel(); var values = new List<TextBlock>();
            var box = new Border
            {
                Background = Look.Background(PanelBg), BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                Padding = Pad(1), Child = body, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            PanelFrame.Attach(box);
            refresh = () =>
            {
                Fill(body, values, config, 1); Put(values, config, Sample);
                box.Visibility = AnyRow(config) ? Visibility.Visible : Visibility.Collapsed;
                box.Opacity = config.ShowApmPanel ? 1 : 0.4;
            };
            refresh();
            return box;
        }

        private void Layout()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || canvas.ActualHeight <= 0) return;
            if (_scale <= 0) return;
            double s = _scale;
            _root.Padding = Pad(s);
            // The arrow sits in the box's own top-right corner whatever the padding has grown to.
            _handle.Margin = new Thickness(0, 2 - 2 * s, 2 - 3 * s, 0);
            ClampPosition();
        }

        private void ClampPosition()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) return;
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw <= 0 || ch <= 0 || PanelDock.Holds(this)) return;
            Canvas.SetLeft(_root, Clamp(_xf * cw - _root.ActualWidth, 0, Math.Max(0, cw - _root.ActualWidth)));
            Canvas.SetTop(_root, Clamp(_yf * ch, 0, Math.Max(0, ch - _root.ActualHeight)));
        }

        // ── Move / resize gestures (LL mouse hook, installed only for the gesture) ───────────────

        private void BeginGesture(bool resize, MouseButtonEventArgs e)
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (!_attached || _dragging || _resizing || canvas == null) return;
            try { _startCursor = e.GetPosition(canvas); } catch { return; }
            _startLeft = Canvas.GetLeft(_root); _startTop = Canvas.GetTop(_root); _startScale = _scale;
            if (double.IsNaN(_startLeft) || double.IsNaN(_startTop)) return;
            _moved = false; _dragging = !resize; _resizing = resize;
            InstallHook();
        }

        private void OnGestureMove()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) { EndGesture(false); return; }
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw <= 0 || ch <= 0) return;
            Point cur;
            try { GetCursorPos(out POINT p); cur = canvas.PointFromScreen(new Point(p.X, p.Y)); }
            catch { return; }
            double dx = cur.X - _startCursor.X, dy = cur.Y - _startCursor.Y;
            if (Math.Abs(dx) + Math.Abs(dy) > 1) _moved = true;
            if (_dragging)
            {
                Canvas.SetLeft(_root, Clamp(_startLeft + dx, 0, Math.Max(0, cw - _root.ActualWidth)));
                Canvas.SetTop(_root, Clamp(_startTop + dy, 0, Math.Max(0, ch - _root.ActualHeight)));
                PanelDock.Dragging(this);
            }
            else if (_resizing)
            {
                // Drag up or right to scale up; the box keeps its right edge (see ClampPosition).
                double before = _scale;
                _shown = null;
                _scale = PanelDock.Resize(before, Clamp(_startScale * (1 + (dx - dy) / 120.0), MinScale, MaxScale), DockScaleFloor, PanelDock.BoxOf(this), this);
                _moved = true;
                Layout();
                PanelDock.Scaled(this, _scale / before);
            }
        }

        private void EndGesture(bool persist = true)
        {
            if (!_dragging && !_resizing) return;
            bool dragged = _dragging;
            _dragging = _resizing = false;
            RemoveHook();
            var canvas = HostServices.Overlay?.Canvas;
            if (!persist || !_moved || canvas == null || canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0) return;
            if (dragged)
            {
                PanelDock.Dropped(this);
                _xf = (Canvas.GetLeft(_root) + _root.ActualWidth) / canvas.ActualWidth;
                _yf = Canvas.GetTop(_root) / canvas.ActualHeight;
            }
            Save();
        }

        private void Save()
        {
            try
            {
                var p = _config.ApmHud ?? (_config.ApmHud = new HudPlacement());
                p.Set = true; p.XF = _xf; p.YF = _yf; p.WF = _scale;
                _config.Save();
            }
            catch { }
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        // ── Gesture hook plumbing (canvas thread; never swallows) ────────────────────────────────

        private IntPtr _hook = IntPtr.Zero;
        private LowLevelMouseProc _proc;
        private readonly GestureMoves _moves = new GestureMoves();

        private void InstallHook()
        {
            if (_hook != IntPtr.Zero) return;
            try { _proc = HookProc; _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0); }
            catch { _hook = IntPtr.Zero; _proc = null; _dragging = _resizing = false; }
        }

        private void RemoveHook()
        {
            if (_hook == IntPtr.Zero) return;
            try { UnhookWindowsHookEx(_hook); } catch { }
            _hook = IntPtr.Zero; _proc = null;
        }

        private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                if (wParam == (IntPtr)WM_MOUSEMOVE) { try { _moves.Moved(OnGestureMove); } catch { } }
                else if (wParam == (IntPtr)WM_LBUTTONUP) { try { _moves.Flush(); EndGesture(); } catch { } }
            }
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
        private const int WH_MOUSE_LL = 14, WM_MOUSEMOVE = 0x0200, WM_LBUTTONUP = 0x0202;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT lpPoint);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetModuleHandle(string lpModuleName);
    }
}
