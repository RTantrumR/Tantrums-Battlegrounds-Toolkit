using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using HsbgCardLookup.Config;
using HsbgCardLookup.Localization;
using HsbgCardLookup.Host;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// Small magnifying-glass button on HDT's overlay canvas, in the bottom-right corner during a BG
    /// match, sitting right above the game's settings gear. Clicking it toggles the search
    /// overlay — a mouse path for players who don't use (or haven't bound) the summon hotkey.
    /// Update news lives in the <see cref="NotificationBell"/> to its left, which shares this
    /// button's geometry (<see cref="ScaleFor"/> and the reference constants).
    /// </summary>
    public sealed class SearchButton
    {
        // Reference geometry at 1920×1080, measured from a clean screenshot: the game's book pill
        // sits at (1752..1812, 1033..1076) and the gear at (1844..1905, same row) — ~61×43 pills,
        // ~31px apart. Ours has the same size and sits straight above the gear, a small gap over it
        // (owner, 2026-11-19: left of the book it covered the game's own counters on the hero choice).
        // Anchored to the canvas' BOTTOM-RIGHT corner (this corner UI hugs the window corner,
        // unlike the leaderboard column which maps into the centred 16:9 content area).
        // Scaling law = HDT's own (OverlayWindow: LeaderboardTop => Height * 0.15 etc.): HS renders
        // with a fixed vertical world size, so ALL of the game's UI — sizes and corner insets alike —
        // scales with window HEIGHT only. Neither HDT nor HearthMirror can read real UI positions
        // (verified: HearthMirror's API is state-only; HDT's leaderboard "attachment" is exactly this
        // kind of height-fraction constant), so calibrated constants ARE the attachment mechanism.
        internal const double RefBtnW = 61, RefBtnH = 43;
        internal const double RefRightInset = 15;     // canvas right edge → our right edge = the gear's right edge (1920 − 1905)
        internal const double RefBottomInset = 57;    // canvas bottom edge → our bottom edge: 10 px above the gear's top (1033)
        private const double MinScale = 0.60, MaxScale = 2.00;

        /// <summary>Height-based scale only (see the constants' comment) — the game never scales by width.</summary>
        internal static double ScaleFor(double canvasHeight) => Math.Max(MinScale, Math.Min(MaxScale, canvasHeight / 1080.0));

        // Matches the game's pills: near-black face, worn-metal rim, silvery glyph.
        private static readonly Color FaceColor = Color.FromArgb(0xE6, 0x22, 0x1C, 0x18);
        private static readonly Color FaceHover = Color.FromArgb(0xF0, 0x33, 0x2B, 0x25);
        private static readonly Color RimColor = Color.FromRgb(0x8F, 0x88, 0x7E);
        private static readonly Color RimHover = Color.FromRgb(0xEF, 0xEB, 0xE2);
        private static readonly Color GlyphColor = Color.FromRgb(0xC9, 0xC4, 0xBC);

        private readonly PluginConfig _config;
        private readonly Action _toggle;             // toggles the search overlay (wired by Plugin)
        private readonly Action<string> _log;

        private Border _root;
        private Path _glyph;
        private bool _attached;
        private DateTime _lastPoll = DateTime.MinValue;
        private string _lastSig;
        private string _lastLayoutLog;               // dedupe: log geometry only when it changes
        private readonly PillArrange _arrange;       // moving/sizing it from Settings

        public SearchButton(PluginConfig config, Action toggle, Action<string> log = null)
        {
            _config = config;
            _toggle = toggle;
            _log = log;
            _arrange = new PillArrange(config, () => _config.SearchButtonHud ?? (_config.SearchButtonHud = new HudPlacement()), Layout);
        }

        // OnUpdate thread (~100ms), throttled; pure read → marshal to the canvas thread on change.
        public void Poll()
        {
            var now = DateTime.UtcNow;
            if ((now - _lastPoll).TotalMilliseconds < 500) return;
            _lastPoll = now;

            // Being arranged, it shows outside a match too (and even while switched off).
            bool arranging = ArrangeSession.Active == ArrangeTarget.SearchButton;
            bool show = arranging;
            try { show = show || (_config.ShowSearchButton && ArrangeSession.AllowsSearchButton
                       && HostServices.Game != null && HostServices.Game.IsBattlegroundsMatch); }
            catch { }
            // The counters are arranged: drawn for context, out of a match too.
            bool ctx = ArrangeSession.Context && _config.ShowSearchButton;
            show = show || ctx;

            string sig = (show ? "1" : "0") + (arranging ? "a" : "") + (ctx ? "c" : "");
            if (sig == _lastSig) return;
            _lastSig = sig;

            try { HostServices.Overlay?.Canvas?.Dispatcher?.BeginInvoke(new Action(() => Apply(show, arranging))); }
            catch { }
        }

        /// <summary>Settings changed — drop the signature so the next poll re-applies.</summary>
        public void OnSettingsChanged() => _lastSig = null;

        // ── Canvas thread from here down ─────────────────────────────────────────────────────────

        private void Apply(bool show, bool arranging)
        {
            if (!show) { HideIfShown(); return; }
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) return;
            if (!_attached)
            {
                Build();
                canvas.Children.Add(_root);
                _arrange.Attach(canvas, _root);
                canvas.SizeChanged += OnCanvasSizeChanged;
                _attached = true;
            }
            _root.Visibility = Visibility.Visible;
            _arrange.SetArranging(arranging);
            ArrangeSession.Fade(_root, arranging);
            Layout();
        }

        private void HideIfShown()
        {
            if (_attached && _root != null) { _arrange.Hide(); _arrange.SetArranging(false); _root.Visibility = Visibility.Collapsed; }
        }

        public void CloseAll()
        {
            try
            {
                HostServices.Overlay?.Canvas?.Dispatcher?.Invoke(new Action(() =>
                {
                    var canvas = HostServices.Overlay?.Canvas;
                    if (canvas == null || !_attached) return;
                    canvas.SizeChanged -= OnCanvasSizeChanged;
                    _arrange.Detach(canvas);
                    canvas.Children.Remove(_root);
                    _attached = false;
                }));
            }
            catch { /* HDT may be tearing down */ }
        }

        private void OnCanvasSizeChanged(object s, SizeChangedEventArgs e) => Layout();

        private void Build()
        {
            _glyph = new Path
            {
                // Magnifying glass: a circle (two arcs) + a handle stroke toward bottom-right.
                Data = Geometry.Parse("M17,10.5 A6.5,6.5 0 1 1 4,10.5 A6.5,6.5 0 1 1 17,10.5 M15.3,15.3 L21,21"),
                Stroke = new SolidColorBrush(GlyphColor),
                StrokeThickness = 2.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            _root = new Border
            {
                Background = new SolidColorBrush(FaceColor),
                BorderBrush = new SolidColorBrush(RimColor),
                Child = _glyph,
                Cursor = Cursors.Hand
            };
            Tip.Set(_root, Strings.T("searchButton.tooltip"));
            _root.MouseEnter += (s, e) =>
            {
                _root.Background = new SolidColorBrush(FaceHover);
                _root.BorderBrush = new SolidColorBrush(RimHover);
                _glyph.Stroke = new SolidColorBrush(RimHover);
            };
            _root.MouseLeave += (s, e) =>
            {
                _root.Background = new SolidColorBrush(FaceColor);
                _root.BorderBrush = new SolidColorBrush(RimColor);
                _glyph.Stroke = new SolidColorBrush(GlyphColor);
            };
            _root.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                if (_arrange.Arranging) return;          // a press while arranging moves it
                try { _toggle?.Invoke(); } catch { }
            };

            // Register with HDT's hover loop so the overlay window becomes clickable over the button.
            try { HostServices.Overlay?.SetHitTestVisible(_root); } catch { }
        }

        /// <summary>Re-set the set-once tooltip in the current plugin language.</summary>
        public void Relabel()
        {
            try { if (_root != null) Tip.Set(_root, Strings.T("searchButton.tooltip")); }
            catch { }
        }

        /// <summary>Where the button is drawn on a canvas of this size: the arranged spot and size,
        /// else straight above the game's gear. The bell keeps beside this when it was never arranged.</summary>
        internal static Rect RectFor(PluginConfig config, double cw, double ch)
        {
            double baseScale = ScaleFor(ch);
            var p = config?.SearchButtonHud;
            double s = baseScale * PillArrange.UserScale(p);
            double w = RefBtnW * s, h = RefBtnH * s;
            if (PillArrange.Placed(p)) return PillArrange.RectAt(p, cw, ch, w, h);
            return new Rect(cw - RefRightInset * baseScale - w, ch - RefBottomInset * baseScale - h, w, h);
        }

        private void Layout()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || _root == null) return;
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw <= 0 || ch <= 0) return;

            var r = RectFor(_config, cw, ch);
            double scale = ScaleFor(ch) * PillArrange.UserScale(_config.SearchButtonHud);
            double w = r.Width, h = r.Height, left = r.Left, top = r.Top;
            _root.Width = w;
            _root.Height = h;
            _root.CornerRadius = new CornerRadius(h * 0.40);        // the game's pills are flatter than a stadium
            _root.BorderThickness = new Thickness(Math.Max(1.0, 2.2 * scale));
            _glyph.Width = _glyph.Height = h * 0.52;

            Canvas.SetLeft(_root, left);
            Canvas.SetTop(_root, top);
            _arrange.PlaceHandle(left, top, w);

            // One line per geometry change — the ground truth for calibrating against screenshots.
            string sig = $"SearchButton layout: canvas {cw:F0}x{ch:F0}, scale {scale:F3}, rect ({left:F0},{top:F0},{w:F0}x{h:F0})";
            if (sig != _lastLayoutLog) { _lastLayoutLog = sig; _log?.Invoke(sig); }
        }
    }
}
