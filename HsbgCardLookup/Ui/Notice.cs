using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// A small box in the bottom-right corner of the screen, just above the Windows tray, drawn with the
    /// settings window's own pieces (<see cref="SettingsChrome"/>). A click on it runs its action; its ×
    /// only closes it. It never takes the focus: a game in front stays in front.
    /// One at a time: a new one replaces the one on screen.
    /// </summary>
    public static class Notice
    {
        private const double BoxW = 360, Gap = 12, Rise = 18;
        private static Window _current;

        /// <param name="text">The message.</param>
        /// <param name="hint">A smaller line under it: what a click does.</param>
        /// <param name="fadeAfter">Fades out after this long (held while the mouse is over it); null: stays until clicked or closed.</param>
        /// <param name="onClick">A click on the box.</param>
        /// <param name="onClose">Its × was pressed (not called after a click or a fade).</param>
        public static void Show(string text, string hint, TimeSpan? fadeAfter, Action onClick, Action onClose = null)
        {
            Dismiss();

            Window window = null;
            bool closing = false;
            Action fadeOut = null;
            Action close = () =>
            {
                if (closing) return;
                closing = true;
                try { window.Close(); } catch { }
            };

            var message = new TextBlock
            {
                Text = text, Foreground = UiKit.TextPrimary, FontSize = 14, TextWrapping = TextWrapping.Wrap
            };
            var hintLine = new TextBlock
            {
                Text = hint, Foreground = UiKit.AccentBrush, FontSize = 12.5, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 0)
            };
            var lines = new StackPanel();
            lines.Children.Add(message);
            if (!string.IsNullOrEmpty(hint)) lines.Children.Add(hintLine);
            var body = new Border
            {
                Child = lines, Padding = new Thickness(14, 11, 14, 13), Cursor = Cursors.Hand,
                Background = UiKit.Br(SettingsChrome.WindowBg)
            };
            body.MouseEnter += (s, e) => body.Background = UiKit.Br(UiKit.RowBg);
            body.MouseLeave += (s, e) => body.Background = UiKit.Br(SettingsChrome.WindowBg);
            body.MouseLeftButtonUp += (s, e) =>
            {
                if (closing) return;
                close();
                try { onClick?.Invoke(); } catch { }
            };

            UIElement logo = null;
            var logoSource = TrayFlight.LogoImage;
            if (logoSource != null) logo = new System.Windows.Controls.Image { Source = logoSource, Width = 16, Height = 16 };
            var bar = SettingsChrome.TitleBar(ToolkitApp.DisplayName, () =>
            {
                if (closing) return;
                close();
                try { onClose?.Invoke(); } catch { }
            }, null, logo, 30);

            var all = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(bar, Dock.Top);
            all.Children.Add(bar);

            // A notice that closes by itself counts down on the line under its title: a dim gold line
            // that shrinks to nothing as the time runs out, full again while the mouse holds it.
            ScaleTransform left = null;
            if (fadeAfter.HasValue)
            {
                bar.BorderThickness = new Thickness(0);
                left = new ScaleTransform(1, 1);
                var line = new Border
                {
                    Height = 2, Background = UiKit.StrokeBrush,
                    Child = new Border
                    {
                        Background = UiKit.Br(Color.FromArgb(0xA0, UiKit.Accent.R, UiKit.Accent.G, UiKit.Accent.B)),
                        RenderTransform = left, RenderTransformOrigin = new Point(0, 0.5)
                    }
                };
                DockPanel.SetDock(line, Dock.Top);
                all.Children.Add(line);
            }
            all.Children.Add(body);
            var frame = SettingsChrome.Frame(all);
            var shift = new TranslateTransform(0, Rise);
            frame.RenderTransform = shift;
            frame.Opacity = 0;

            window = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                Topmost = true, ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize,
                Tag = TrayFlight.NoMirror,   // short-lived: the standalone's OBS mirror leaves it out
                SizeToContent = SizeToContent.Height, Width = BoxW,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000, Top = -32000,   // placed once its height is known
                Content = frame
            };
            UiFont.Apply(window);
            window.SourceInitialized += (s, e) =>
            {
                try
                {
                    var handle = new WindowInteropHelper(window).Handle;
                    SetWindowLong(handle, GWL_EXSTYLE, GetWindowLong(handle, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
                }
                catch { }
            };

            // The countdown is the line's own animation; each start gets a number, so a run that was
            // replaced (the mouse came over the notice) never fades it.
            int run = 0;
            Action countDown = null, holdCount = null;
            if (fadeAfter.HasValue)
            {
                countDown = () =>
                {
                    if (closing) return;
                    int mine = ++run;
                    var shrink = new DoubleAnimation(1, 0, new Duration(fadeAfter.Value));
                    shrink.Completed += (s, e) => { if (mine == run && !window.IsMouseOver) fadeOut(); };
                    left.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
                };
                holdCount = () =>
                {
                    run++;
                    left.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    left.ScaleX = 1;
                };
                window.MouseEnter += (s, e) => holdCount();
                window.MouseLeave += (s, e) => countDown();
            }
            fadeOut = () =>
            {
                if (closing) return;
                var fade = new DoubleAnimation(frame.Opacity, 0, new Duration(TimeSpan.FromMilliseconds(320)));
                fade.Completed += (s, e) => { if (window.IsMouseOver && !closing) { frame.BeginAnimation(UIElement.OpacityProperty, null); frame.Opacity = 1; holdCount?.Invoke(); } else close(); };
                frame.BeginAnimation(UIElement.OpacityProperty, fade);
            };

            window.Loaded += (s, e) =>
            {
                // The primary screen's work area: the corner just above the taskbar, where the tray is.
                var area = SystemParameters.WorkArea;
                window.Left = area.Right - window.ActualWidth - Gap;
                window.Top = area.Bottom - window.ActualHeight - Gap;
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var time = new Duration(TimeSpan.FromMilliseconds(260));
                frame.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, time));
                shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(Rise, 0, time) { EasingFunction = ease });
                countDown?.Invoke();
            };
            window.Closed += (s, e) =>
            {
                closing = true;
                run++;
                if (_current == window) _current = null;
            };

            _current = window;
            window.Show();
        }

        /// <summary>Closes the notice on screen, if any, without running its actions.</summary>
        public static void Dismiss()
        {
            var w = _current;
            _current = null;
            try { w?.Close(); } catch { }
        }

        /// <summary>A notice is on screen.</summary>
        public static bool Showing => _current != null;

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    }
}
