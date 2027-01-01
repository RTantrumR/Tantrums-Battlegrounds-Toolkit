using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HsbgCardLookup.Host;

namespace Toolkit.Standalone
{
    /// <summary>
    /// A transparent, never-activated window kept exactly over Hearthstone's client area. Its
    /// <see cref="Surface"/> canvas is what the plugin's own features draw on: the standalone counterpart
    /// of the overlay canvas. Three states (<see cref="Glue"/>):
    /// - Hearthstone (or one of the toolkit's own windows over it, like the F3 search) in front: drawn in
    ///   the topmost band, clickable elements take clicks.
    /// - Hearthstone on screen but another window in front (the player on a second monitor, OBS, chat):
    ///   drawn one layer over Hearthstone, under every window above the game, click-through. A window
    ///   moved over the game covers the overlay with it, and a capture of the overlay keeps its picture.
    /// - Hearthstone minimized or not running: faded to fully transparent.
    ///
    /// Streaming: this window is what OBS captures, the way the overlay is captured. It is not a
    /// tool window (OBS's Window Capture list skips those), its title is fixed and never translated (OBS
    /// finds the window again by it), and it is never hidden, only faded, because OBS stops capturing a
    /// hidden window. It is first shown at Hearthstone's place and size, never as a small parked window:
    /// a Windows Graphics Capture started on a 10x10 window can stay stuck on that empty size until the
    /// window next redraws (docs/standalone/obs-capture.md). The other toolkit windows over the game (F3
    /// search, floating cards) are mirrored onto it under their real windows, so one capture carries everything.
    /// The UI thread's name puts "Chrome" into WPF's window class, which OBS's defaults read as "capture
    /// this with Windows Graphics Capture, find it by title" (see Program.Main).
    ///
    /// Clicks: the window is click-through (WS_EX_TRANSPARENT) except while the cursor is over an
    /// element registered with <see cref="RegisterClickable"/>; then it takes real mouse input. It is
    /// WS_EX_NOACTIVATE and answers WM_MOUSEACTIVATE with MA_NOACTIVATE, so a click never moves the
    /// foreground off Hearthstone. The same idea the overlay uses for plugin elements.
    ///
    /// Client panels: while Hearthstone's friends list or its Esc game menu is open, the part of the
    /// surface that panel covers is cut out (<see cref="SetCovered"/>).
    /// </summary>
    internal sealed class OverlayWindow : Window
    {
        public const string WindowTitle = "Tantrum's BG Toolkit - Overlay";

        public readonly Canvas Surface = new Canvas();
        private readonly Canvas _mirrorLayer = new Canvas { IsHitTestVisible = false };
        private readonly Dictionary<Window, System.Windows.Shapes.Rectangle> _mirrors = new Dictionary<Window, System.Windows.Shapes.Rectangle>();
        private readonly int _pid = System.Diagnostics.Process.GetCurrentProcess().Id;
        private bool _drawn, _behind;
        // Wine: when a click on the overlay last handed the focus back to Hearthstone (see ReturnFocusToHearthstone).
        private DateTime _focusReturnedAt = DateTime.MinValue;

        /// <summary>Hearthstone or one of our windows over it is in front (as of the last glue tick; the
        /// foreground hook runs one on every change). UI thread.</summary>
        public bool InFront { get; private set; }

        /// <summary>Test switch (--ignore-focus): draw in the topmost band even when Hearthstone isn't the foreground window.</summary>
        public bool IgnoreFocus;
        public Action<string> Log;

        private int _lastX = int.MinValue, _lastY, _lastW, _lastH;
        private readonly List<WeakReference<FrameworkElement>> _clickable = new List<WeakReference<FrameworkElement>>();
        private bool _clickThrough = true;
        private readonly DispatcherTimer _glue;
        private static readonly TimeSpan ShownRate = TimeSpan.FromMilliseconds(16), HiddenRate = TimeSpan.FromMilliseconds(250);
        private WinEventProc _onForeground;     // held: the hook calls it from native code
        private IntPtr _foregroundHook;
        private bool _friendsListCover, _gameMenuCover, _chatCover, _chatLogCover, _bookCover;
        private Point? _deityCoin;              // the mouse on a Deity's coin whose card the game shows, in Surface coordinates

        public OverlayWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            Title = WindowTitle;
            Opacity = 0;
            Left = -10000; Top = -10000; Width = 10; Height = 10;
            var root = new Grid();
            root.Children.Add(Surface);
            root.Children.Add(_mirrorLayer);
            Content = root;
            Surface.SizeChanged += (s, e) => { UpdateMask(); };

            SourceInitialized += (s, e) =>
            {
                MakeClickThrough();
                HwndSource.FromHwnd(Hwnd)?.AddHook(WndProc);
                // Alt-tab back into Hearthstone shows the overlay at once, without polling fast for it.
                _onForeground = (hook, ev, hwnd, obj, child, thread, time) => Glue();
                _foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _onForeground, 0, 0, WINEVENT_OUTOFCONTEXT);
            };
            Closed += (s, e) => { if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook); };

            // Glue: follow the HS window and its z-order. 60 Hz while in front (window moves, hover over
            // clickable elements); 4 Hz otherwise, when the foreground hook does the waking.
            _glue = new DispatcherTimer(DispatcherPriority.Render) { Interval = HiddenRate };
            _glue.Tick += (s, e) => Glue();
            _glue.Start();
            // The handle now, the window shown later: the glue places it over Hearthstone before its first Show.
            new WindowInteropHelper(this).EnsureHandle();
        }

        private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("user32")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
        [DllImport("user32")] private static extern bool UnhookWinEvent(IntPtr hook);
        private const uint EVENT_SYSTEM_FOREGROUND = 3, WINEVENT_OUTOFCONTEXT = 0;

        private const int GWL_EXSTYLE = -20, GWL_STYLE = -16, WS_DISABLED = 0x8000000;
        private const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000;
        private static readonly IntPtr HWND_TOP = IntPtr.Zero, HWND_TOPMOST = new IntPtr(-1), HWND_NOTOPMOST = new IntPtr(-2);
        private const uint SWP_NOACTIVATE = 0x10, GW_HWNDPREV = 3;
        [DllImport("user32")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32")] private static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32")] private static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
        [DllImport("user32")] private static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("user32")] private static extern bool GetCursorPos(out POINT p);
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        private const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3, VK_LBUTTON = 1, VK_RBUTTON = 2;
        [DllImport("user32")] private static extern short GetAsyncKeyState(int vKey);

        private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_MOUSEACTIVATE) { handled = true; return new IntPtr(MA_NOACTIVATE); }
            return IntPtr.Zero;
        }

        /// <summary>
        /// Cuts the areas of Hearthstone's open panels out of the surface: the friends list on the left,
        /// the game menu in the middle, the chat, the Battlegrounds book. The mirrors of our own windows
        /// stay whole, since those windows sit above the game on screen too.
        /// </summary>
        public void SetCovered(bool friendsList, bool gameMenu, bool chat, bool chatLog, bool book)
        {
            if (friendsList == _friendsListCover && gameMenu == _gameMenuCover && chat == _chatCover && chatLog == _chatLogCover && book == _bookCover) return;
            _friendsListCover = friendsList; _gameMenuCover = gameMenu; _chatCover = chat; _chatLogCover = chatLog; _bookCover = book;
            UpdateMask();
            Log?.Invoke("client panels: friends list " + (friendsList ? "open" : "closed") + ", game menu " + (gameMenu ? "open" : "closed")
                + ", chat " + (chat ? chatLog ? "open with its log" : "open" : "closed") + ", book " + (book ? "open" : "closed"));
        }

        /// <summary>Cuts the card the game shows beside a Deity's coin out of the surface while the mouse is on the coin.</summary>
        public void SetDeityCard(bool shown)
        {
            Point? at = null;
            POINT c;
            if (shown && GetCursorPos(out c)) try { at = Surface.PointFromScreen(new Point(c.X, c.Y)); } catch { }
            if (at == null && _deityCoin == null) return;
            _deityCoin = at;
            UpdateMask();
            Log?.Invoke("deity card: " + (at == null ? "gone" : "shown"));
        }

        // The panels' areas on the surface. The client scales its UI with the window height and anchors
        // the friends list to the left edge and the game menu to the centre, so sizes are fractions of
        // the height: friends list 0.38 h wide from 0.27 h to 0.95 h; game menu 0.37 h wide from 0.25 h
        // to 0.61 h (the friends list measured on 1920x1080, see docs/standalone/client-panels.md).
        private List<Rect> CoveredAreas()
        {
            var list = new List<Rect>(2);
            double w = Surface.ActualWidth, h = Surface.ActualHeight;
            if (w <= 0 || h <= 0) return list;
            if (_friendsListCover) list.Add(new Rect(0, 0.27 * h, 0.38 * h, 0.68 * h));
            if (_gameMenuCover) list.Add(new Rect(w / 2 - 0.185 * h, 0.25 * h, 0.37 * h, 0.36 * h));
            // The chat, centred: its line at the bottom, over it the conversation or else the last message.
            if (_chatCover) { double top = _chatLogCover ? 0.125 : 0.45; list.Add(new Rect(w / 2 - 0.48 * h, top * h, 0.96 * h, (0.755 - top) * h)); }
            // The book with the tabs along its top.
            if (_bookCover) list.Add(new Rect(w / 2 - 0.685 * h, 0.025 * h, 1.34 * h, 0.9 * h));
            // A Deity's card stands to the right of its coin, its keyword boxes beyond it, and the game keeps it on screen.
            // From the coin's middle at 1080p: the card +122..+422, the boxes to +672, 250 up and 215 down; the mouse is
            // anywhere on the coin, 28 either way.
            if (_deityCoin is Point p)
            {
                double k = h / 1080, bottom = Math.Min(h, p.Y + 243 * k), cardTop = Math.Max(0, bottom - 521 * k);
                list.Add(new Rect(p.X + 94 * k, cardTop, 606 * k, bottom - cardTop));
            }
            return list;
        }

        private void UpdateMask()
        {
            var areas = CoveredAreas();
            if (areas.Count == 0) { Surface.OpacityMask = null; return; }
            var full = new Rect(0, 0, Surface.ActualWidth, Surface.ActualHeight);
            Geometry shown = new RectangleGeometry(full);
            foreach (var a in areas) shown = Geometry.Combine(shown, new RectangleGeometry(a), GeometryCombineMode.Exclude, null);
            var brush = new DrawingBrush(new GeometryDrawing(Brushes.Black, null, shown))
            {
                Stretch = Stretch.None,
                ViewboxUnits = BrushMappingMode.Absolute, Viewbox = full,
                ViewportUnits = BrushMappingMode.Absolute, Viewport = full,
                AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top
            };
            brush.Freeze();
            Surface.OpacityMask = brush;
        }

        /// <summary>Lets <paramref name="element"/> take real mouse input while the rest of the window stays click-through.</summary>
        public void RegisterClickable(FrameworkElement element)
        {
            if (element == null) return;
            _clickable.RemoveAll(w => { FrameworkElement e; return !w.TryGetTarget(out e) || e == element; });
            _clickable.Add(new WeakReference<FrameworkElement>(element));
            Log?.Invoke("clickable registered: " + element.GetType().Name + (string.IsNullOrEmpty(element.Name) ? "" : " " + element.Name) + " (" + _clickable.Count + " live)");
        }

        // Is the cursor over any registered element that is actually on screen in this window?
        private FrameworkElement ClickableUnderCursor()
        {
            POINT c;
            if (_clickable.Count == 0 || !GetCursorPos(out c)) return null;
            Point p;
            try { p = Surface.PointFromScreen(new Point(c.X, c.Y)); } catch { return null; }
            foreach (var a in CoveredAreas()) if (a.Contains(p)) return null;      // the client's panel is there
            FrameworkElement hit = null;
            _clickable.RemoveAll(w =>
            {
                FrameworkElement e;
                if (!w.TryGetTarget(out e)) return true;
                // IsHitTestVisible off: the element takes no clicks for now (a locked counter box), so the
                // click goes on to the game.
                if (hit != null || !e.IsLoaded || !e.IsVisible || !e.IsHitTestVisible || e.ActualWidth <= 0 || e.ActualHeight <= 0) return false;
                try
                {
                    if (!Surface.IsAncestorOf(e)) return false;
                    var r = e.TransformToAncestor(Surface).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
                    if (r.Contains(p)) hit = e;
                }
                catch { }
                return false;
            });
            return hit;
        }

        private void SetClickThrough(bool on, FrameworkElement over)
        {
            if (on == _clickThrough) return;
            _clickThrough = on;
            var h = Hwnd;
            int ex = GetWindowLong(h, GWL_EXSTYLE);
            SetWindowLong(h, GWL_EXSTYLE, on ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT);
            // Wine: a click gives the X window focus even with WS_EX_NOACTIVATE, and when another of our windows
            // closes Wine activates the next window in the z-order, this one included. Disabled while
            // click-through, it can't be activated (and handed to the window manager to place).
            if (Wine.Running) SetDisabled(h, on);
            Log?.Invoke(on ? "click-through on" : "clickable: " + (over?.GetType().Name ?? "?") + (string.IsNullOrEmpty(over?.Name) ? "" : " " + over.Name));
        }

        private IntPtr Hwnd => new WindowInteropHelper(this).Handle;

        private void MakeClickThrough()
        {
            var h = Hwnd;
            // No WS_EX_TOOLWINDOW: OBS lists only non-tool windows. It stays out of the taskbar and Alt-Tab
            // anyway: WPF gives a ShowInTaskbar=false window a hidden owner, and it is WS_EX_NOACTIVATE.
            SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE);
            if (Wine.Running) SetDisabled(h, true);
        }

        private static void SetDisabled(IntPtr h, bool disabled)
        {
            int style = GetWindowLong(h, GWL_STYLE);
            SetWindowLong(h, GWL_STYLE, disabled ? style | WS_DISABLED : style & ~WS_DISABLED);
        }

        [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
        [DllImport("user32")] private static extern IntPtr MonitorFromRect(ref RECT r, uint flags);
        [DllImport("user32")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

        // A window covering its whole monitor reads to Windows as a fullscreen app whether or not it is
        // topmost at that moment, and the shell checks right as the foreground changes, before the glue
        // can drop the topmost style: the taskbar then stays down (GitHub issue #5). So over fullscreen
        // Hearthstone the overlay stops one pixel short of the monitor's bottom edge. the overlay is a
        // pixel short in both directions (its GetHearthstoneRect) and never hit this. A window region does
        // not help: the shell goes by the window rect.
        private static int HeightShortOfMonitor(int x, int y, int w, int h)
        {
            var r = new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
            var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(MonitorFromRect(ref r, 2 /* MONITOR_DEFAULTTONEAREST */), ref info)) return h;
            var m = info.rcMonitor;
            bool covers = r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
            return covers ? Math.Max(1, m.Bottom - y - 1) : h;
        }
        private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4;

        // The foreground window is one of ours that sits over the game (the F3 search, a HUD menu): the
        // overlay keeps drawing under it. Not the settings, which the overlay must not cover.
        private bool OwnWindowInFront()
        {
            var fg = GetForegroundWindow();
            int pid;
            if (fg == IntPtr.Zero || GetWindowThreadProcessId(fg, out pid) == 0 || pid != _pid) return false;
            var win = HwndSource.FromHwnd(fg)?.RootVisual as Window;
            // Under Wine the overlay itself can be in front for a moment after a click on it (Glue hands the
            // focus back to the game): that must not fade it.
            return win != null && (win != this || Wine.Running) && win.GetType().Name != "SettingsWindow";
        }

        private void Glue()
        {
            int x, y, w, h; bool fg;
            bool hs = HsWindow.ClientArea(out x, out y, out w, out h, out fg);
            bool ownInFront = hs && !fg && OwnWindowInFront();
            // The focus handed back to Hearthstone after a click on the overlay takes a moment to arrive.
            bool returning = Wine.Running && DateTime.UtcNow - _focusReturnedAt < TimeSpan.FromMilliseconds(500);
            bool front = hs && (fg || ownInFront || IgnoreFocus || returning);
            InFront = front;
            // Follow Hearthstone even while faded, so a capture keeps the game's size. Raise it to the top
            // of the topmost band only while Hearthstone itself is in front: over our own windows it stays
            // where it is, under the F3 search.
            if (hs && (x != _lastX || y != _lastY || w != _lastW || h != _lastH))
            {
                SetWindowPos(Hwnd, HWND_TOPMOST, x, y, w, HeightShortOfMonitor(x, y, w, h), SWP_NOACTIVATE | (fg ? 0 : SWP_NOZORDER));
                _lastX = x; _lastY = y; _lastW = w; _lastH = h;
            }
            if (!IsVisible)
            {
                // Once, and only over Hearthstone (see the class note); from then on faded, never hidden.
                if (!hs) return;
                Show();
                Log?.Invoke("overlay shown at " + x + "," + y + " " + w + "x" + h);
            }
            bool topmost = (GetWindowLong(Hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
            // Not under Wine: it can't see Linux workspaces, so Hearthstone reads as on screen from any of them,
            // and the overlay would stay drawn over the others. There it fades whenever the game isn't in front.
            if (hs && !front && !Wine.Running)
            {
                // Hearthstone on screen, another window in front: one layer over the game, click-through.
                if (!_drawn) { _drawn = true; Opacity = 1; }
                if (!_behind) { _behind = true; Log?.Invoke("overlay behind (one layer over Hearthstone)"); }
                SetClickThrough(true, null);
                KeepAboveHearthstone(topmost);
                if (_glue.Interval != HiddenRate) _glue.Interval = HiddenRate;
                SyncMirrors();
                return;
            }
            bool wasBehind = _behind;
            _behind = false;
            if (!front)
            {
                if (_drawn) { _drawn = false; Opacity = 0; SetClickThrough(true, null); Log?.Invoke("overlay faded (hs=" + hs + " foreground=" + fg + ")"); }
                // Faded, it leaves the topmost band: a topmost window over the whole monitor (fullscreen
                // Hearthstone) reads to Windows as a fullscreen app, and the taskbar stays down under it
                // whatever is in front (GitHub issue #5).
                if (topmost) SetWindowPos(Hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE);
                if (_glue.Interval != HiddenRate) _glue.Interval = HiddenRate;
                return;
            }
            if (_glue.Interval != ShownRate) _glue.Interval = ShownRate;
            if (!_drawn || wasBehind)
            {
                _drawn = true; Opacity = 1;
                if (fg) { SetWindowPos(Hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE); topmost = true; }
                Log?.Invoke("overlay drawn (foreground=" + (fg ? "hs" : ownInFront ? "toolkit" : "ignored") + ")");
            }
            if (!topmost)
            {
                // Back into the topmost band. Under our own window in front (the F3 search): inserted after a
                // topmost window, a window becomes topmost itself, right below it.
                var fgWindow = GetForegroundWindow();
                // (Under Wine the overlay itself can be the foreground: never insert it after itself.)
                var after = fg || !ownInFront || fgWindow == Hwnd ? HWND_TOPMOST : fgWindow;
                SetWindowPos(Hwnd, after, 0, 0, 0, 0, SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE);
            }
            SyncMirrors();
            // While a button is held, keep whatever state the press started in: a drag that outruns its
            // element must not turn the window click-through mid-gesture.
            // (GetAsyncKeyState, not WPF's Mouse: that only knows about presses this window received.)
            if ((GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0 || (GetAsyncKeyState(VK_RBUTTON) & 0x8000) != 0) return;
            // Wine: a click on a clickable element made the overlay the foreground; the game gets it back.
            if (Wine.Running && GetForegroundWindow() == Hwnd) ReturnFocusToHearthstone();
            var over = ClickableUnderCursor();
            SetClickThrough(over == null, over);
        }

        private void ReturnFocusToHearthstone()
        {
            var hs = HsWindow.Find();
            if (hs == IntPtr.Zero) return;
            _focusReturnedAt = DateTime.UtcNow;
            bool done = SetForegroundWindow(hs);
            Log?.Invoke("focus back to Hearthstone after a click on the overlay" + (done ? "" : " (refused)"));
        }

        private static bool IsTopmost(IntPtr h) => (GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;

        // Right above Hearthstone in the z-order, in its band: under every window above the game, so a
        // window brought over it covers the overlay too, and out of the topmost band unless Hearthstone
        // itself is topmost (the taskbar, GitHub issue #5). Checked on every glue tick: another window can
        // be put between the two without the foreground changing.
        private void KeepAboveHearthstone(bool topmost)
        {
            var hs = HsWindow.Find();
            if (hs == IntPtr.Zero) return;
            var me = Hwnd;
            bool hsTopmost = IsTopmost(hs);
            var above = GetWindow(hs, GW_HWNDPREV);
            if (above == me && topmost == hsTopmost) return;
            const uint keep = SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE;
            if (topmost && !hsTopmost) { SetWindowPos(me, HWND_NOTOPMOST, 0, 0, 0, 0, keep); above = GetWindow(hs, GW_HWNDPREV); }
            if (above == me) return;
            // Nothing above the game in its band: the top of that band is right above it. Else, inserted
            // after the window above the game, the overlay lands between the two.
            if (above == IntPtr.Zero || IsTopmost(above) != hsTopmost) SetWindowPos(me, hsTopmost ? HWND_TOPMOST : HWND_TOP, 0, 0, 0, 0, keep);
            else SetWindowPos(me, above, 0, 0, 0, 0, keep);
        }

        // Mirrors of the toolkit's other windows over the game, at their places relative to the game. On
        // screen each sits under its real window; in a capture of this window it is the only copy.
        private void SyncMirrors()
        {
            HashSet<Window> seen = null;
            foreach (Window win in Application.Current.Windows)
            {
                if (win == this || !win.IsVisible || win.WindowState == WindowState.Minimized) continue;
                string type = win.GetType().Name;
                if (type == "SettingsWindow") continue;
                // The settings' closing flight: its copy lagged behind it and, aligned by its content's
                // bounds, was drawn at the window's corner: a second flight from the wrong place (owner,
                // 2026-11-22). Off stream like the settings it comes from.
                if (Equals(win.Tag, HsbgCardLookup.Ui.TrayFlight.NoMirror)) continue;
                var visual = win.Content as Visual;
                if (visual == null) continue;
                Point at;
                try { at = Surface.PointFromScreen(win.PointToScreen(new Point(0, 0))); } catch { continue; }
                (seen ?? (seen = new HashSet<Window>())).Add(win);
                System.Windows.Shapes.Rectangle r;
                if (!_mirrors.TryGetValue(win, out r))
                {
                    r = new System.Windows.Shapes.Rectangle
                    {
                        Fill = new VisualBrush(visual) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }
                    };
                    _mirrors[win] = r;
                    _mirrorLayer.Children.Add(r);
                }
                if (r.Width != win.ActualWidth) r.Width = win.ActualWidth;
                if (r.Height != win.ActualHeight) r.Height = win.ActualHeight;
                if (Canvas.GetLeft(r) != at.X) Canvas.SetLeft(r, at.X);
                if (Canvas.GetTop(r) != at.Y) Canvas.SetTop(r, at.Y);
            }
            if (_mirrors.Count == (seen?.Count ?? 0)) return;
            foreach (var gone in new List<Window>(_mirrors.Keys))
                if (seen == null || !seen.Contains(gone)) { _mirrorLayer.Children.Remove(_mirrors[gone]); _mirrors.Remove(gone); }
        }

        [DllImport("gdi32")] private static extern bool DeleteObject(IntPtr o);

        /// <summary>Hearthstone's own frame (PrintWindow: what the game drew, nothing of ours or of any
        /// window in front of it), frozen; null when it can't be taken.</summary>
        public BitmapSource CaptureGame()
        {
            int x, y, w, h; bool fg;
            if (!HsWindow.ClientArea(out x, out y, out w, out h, out fg) || w <= 0 || h <= 0) return null;
            using (var bmp = new System.Drawing.Bitmap(w, h))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    IntPtr dc = g.GetHdc();
                    bool ok = PrintWindow(HsWindow.Find(), dc, 0x1 | 0x2);   // PW_CLIENTONLY | PW_RENDERFULLCONTENT
                    g.ReleaseHdc(dc);
                    if (!ok) return null;
                }
                IntPtr hb = bmp.GetHbitmap();
                try
                {
                    var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(hb, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
                finally { DeleteObject(hb); }
            }
        }

        /// <summary>Test aid: Hearthstone's own frame (PrintWindow) with this overlay drawn on top, as a PNG.</summary>
        public string SaveComposite(string path)
        {
            int x, y, w, h; bool fg;
            if (!HsWindow.ClientArea(out x, out y, out w, out h, out fg)) return "no HS window";
            using (var bmp = new System.Drawing.Bitmap(w, h))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    IntPtr dc = g.GetHdc();
                    bool ok = PrintWindow(HsWindow.Find(), dc, 0x1 | 0x2);   // PW_CLIENTONLY | PW_RENDERFULLCONTENT
                    g.ReleaseHdc(dc);
                    if (!ok) return "PrintWindow failed";
                    if (ActualWidth > 0)
                    {
                        var dpi = VisualTreeHelper.GetDpi(this);
                        var rtb = new RenderTargetBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
                        rtb.Render((Visual)Content);     // the surface and the mirrors: what a capture gets
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(rtb));
                        using (var ms = new MemoryStream())
                        {
                            enc.Save(ms); ms.Position = 0;
                            using (var over = System.Drawing.Image.FromStream(ms)) g.DrawImage(over, 0, 0, w, h);
                        }
                    }
                }
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
            return "saved " + w + "x" + h + (_drawn ? "" : " (overlay faded on screen, drawn here anyway)");
        }
    }
}
