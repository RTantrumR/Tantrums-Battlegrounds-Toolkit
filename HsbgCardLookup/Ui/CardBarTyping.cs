using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The quick card bar's typing: the overlay takes no keys (it never activates), so a click on the bar's field
    /// opens this small window exactly over the field's text, holding a real text box
    /// (native typing, any IME), the way the F3 window takes the foreground. What is typed goes to the bar as it is
    /// typed. Esc empties it and gives Hearthstone the keys back; Enter keeps the first card beside the list; any
    /// other window taking the foreground (a click on the game or another program, Alt+Tab) empties and closes it
    /// too, so the list it opened folds up (owner, 2026-12-14). Out of the OBS mirror: the bar's own field shows the
    /// text under it.
    /// </summary>
    internal sealed class CardBarTyping : Window
    {
        private readonly TextBox _box;
        private bool _quiet;            // the text is being set from outside: not sent back

        /// <summary>The text as typed.</summary>
        public event Action<string> Typed;
        /// <summary>Enter.</summary>
        public event Action Enter;
        /// <summary>Closed; true when the keys go back to Hearthstone (Esc), false when another window
        /// took them.</summary>
        public event Action<bool> Ended;

        public CardBarTyping()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = true;
            Tag = TrayFlight.NoMirror;          // the overlay's mirror for OBS: the bar's field already shows the text
            _box = new TextBox
            {
                CaretBrush = UiKit.AccentBrush,
                BorderThickness = new Thickness(0), Padding = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center,
                SelectionBrush = UiKit.AccentBrush
            };
            Content = _box;
            _box.TextChanged += (s, e) => { if (!_quiet) { try { Typed?.Invoke(_box.Text); } catch { } } };
            _box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; _box.Text = ""; End(true); }
                else if (e.Key == Key.Enter) { e.Handled = true; try { Enter?.Invoke(); } catch { } }
            };
            SourceInitialized += (s, e) =>
            {
                try
                {
                    var h = new WindowInteropHelper(this).Handle;
                    SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW);
                }
                catch { }
            };
            // Clicks on the overlay (the bar's chips, its list) and on floating cards never take the foreground, so
            // they leave this open. WPF's Deactivated alone is not enough: it fires only if WPF counted the window
            // active, which the forced foreground grab does not always leave it, so the foreground hook (ShowAt)
            // is what closes it; Deactivated is the second way.
            Deactivated += (s, e) => Lost();
            _onForeground = (hook, ev, hwnd, obj, child, thread, time) => Lost();
        }

        // The foreground is somewhere else now: the keys went there; the text is emptied so its list folds up.
        private void Lost()
        {
            if (_opening || !IsVisible) return;
            try { if (GetForegroundWindow() == new WindowInteropHelper(this).Handle) return; } catch { }
            _box.Text = "";
            End(false);
        }

        public bool Open => IsVisible;

        private bool _opening;

        /// <summary>Over <paramref name="text"/> (screen pixels: the field's text area), in the field's look, holding
        /// <paramref name="current"/>; takes the keyboard.</summary>
        public void ShowAt(Rect text, double fontSize, FontFamily font, string current)
        {
            _quiet = true;
            _box.Text = current ?? "";
            _quiet = false;
            _box.Background = new SolidColorBrush(PanelInk.For("cards").Field(UiKit.FieldBg)); _box.Foreground = PanelInk.For("cards").Bright;      // as the field it covers
            _box.FontSize = fontSize;
            if (font != null) _box.FontFamily = font;
            _box.CaretIndex = _box.Text.Length;
            _opening = true; _at = null;
            try
            {
                if (!IsVisible) { Left = -30000; Top = -30000; Width = 10; Height = 10; Show(); }
                var h = new WindowInteropHelper(this).Handle;
                SetWindowPos(h, HWND_TOPMOST, (int)Math.Round(text.X), (int)Math.Round(text.Y), (int)Math.Round(text.Width), (int)Math.Round(text.Height), 0);
                ForceForeground(h);
                Activate();
                _box.Focus();
                Keyboard.Focus(_box);
                if (_foregroundHook == IntPtr.Zero)
                    _foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _onForeground, 0, 0, WINEVENT_OUTOFCONTEXT);
            }
            catch { }
            finally { _opening = false; }
        }

        /// <summary>The field is there now (the bar was moved or sized): over it again, the keyboard left as it is.</summary>
        public void MoveTo(Rect text, double fontSize)
        {
            if (!IsVisible || text.IsEmpty) return;
            if (Math.Abs(_box.FontSize - fontSize) > 0.01) _box.FontSize = fontSize;
            string at = (int)Math.Round(text.X) + "," + (int)Math.Round(text.Y) + "," + (int)Math.Round(text.Width) + "," + (int)Math.Round(text.Height);
            if (at == _at) return;
            _at = at;
            SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, (int)Math.Round(text.X), (int)Math.Round(text.Y), (int)Math.Round(text.Width), (int)Math.Round(text.Height), SWP_NOZORDER | SWP_NOACTIVATE);
        }
        private string _at;         // where MoveTo last put it

        /// <summary>The bar's text changed by a click there (a chip, the ✕): the box follows without sending it back.</summary>
        public void SetText(string text)
        {
            if (_box.Text == (text ?? "")) return;
            _quiet = true;
            _box.Text = text ?? "";
            _box.CaretIndex = _box.Text.Length;
            _quiet = false;
        }

        /// <summary>Closes it; <paramref name="giveBack"/>: the keys go back to Hearthstone.</summary>
        public void End(bool giveBack)
        {
            if (!IsVisible) return;
            if (_foregroundHook != IntPtr.Zero) { try { UnhookWinEvent(_foregroundHook); } catch { } _foregroundHook = IntPtr.Zero; }
            Hide();
            try { Ended?.Invoke(giveBack); } catch { }
        }

        // The foreground from our background process, as the F3 window takes it (OverlayBase): the lock timeout
        // zeroed and the input of the foreground thread attached for the call.
        private static void ForceForeground(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            IntPtr saved = IntPtr.Zero;
            bool got = SystemParametersInfo(SPI_GETFOREGROUNDLOCKTIMEOUT, 0, ref saved, 0);
            if (got) SystemParametersInfo(SPI_SETFOREGROUNDLOCKTIMEOUT, 0, IntPtr.Zero, SPIF_SENDCHANGE);
            IntPtr fore = GetForegroundWindow();
            uint foreThread = fore == IntPtr.Zero ? 0u : GetWindowThreadProcessId(fore, out _);
            uint ours = GetCurrentThreadId();
            bool attached = foreThread != 0 && foreThread != ours && AttachThreadInput(foreThread, ours, true);
            try { SetForegroundWindow(hwnd); BringWindowToTop(hwnd); SetFocus(hwnd); }
            finally
            {
                if (attached) AttachThreadInput(foreThread, ours, false);
                if (got) SystemParametersInfo(SPI_SETFOREGROUNDLOCKTIMEOUT, 0, saved, SPIF_SENDCHANGE);
            }
        }

        // Foreground changes, while open: delivered on this thread's message loop.
        private IntPtr _foregroundHook;
        private readonly WinEventProc _onForeground;     // kept alive as long as the hook
        private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        private const uint EVENT_SYSTEM_FOREGROUND = 3, WINEVENT_OUTOFCONTEXT = 0;

        private const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80;
        private const uint SPI_GETFOREGROUNDLOCKTIMEOUT = 0x2000, SPI_SETFOREGROUNDLOCKTIMEOUT = 0x2001, SPIF_SENDCHANGE = 0x2;
        private const uint SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr h);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, ref IntPtr value, uint ini);
        [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint ini);
    }
}
