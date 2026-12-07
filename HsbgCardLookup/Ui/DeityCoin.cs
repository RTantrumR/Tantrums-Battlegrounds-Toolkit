using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Host;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The lobby's Deity, drawn where the game draws its Deity coin (on top of our hero portrait), on the one
    /// occasion the game shows none there: a Timewarp visit on turn 1 (Eternus: "Skip your first turn to visit the
    /// Major Timewarp"). That pick is made around the Deity, and the player had no way to see which one the lobby
    /// has (player report, 2026-12-08). In the lobby's own Timewarps the game's coin is there and can be hovered
    /// (seen on the replay of 5 Dec, round 6), so nothing is drawn then.
    ///
    /// Shown while: turn 1, the Timewarped Tavern is open (game tag 4526), the lobby has Aberrations (only then
    /// does the game have a Deity coin at all: the Eternus game of 1 Dec, without them, had no BG_OldGod entity)
    /// and the game names the Deity (game tag 4902, its card number). Only the portrait; hovering it shows the
    /// Deity's card, as the game's coin does. It reads the screen only, so it also runs in a watched game.
    ///
    /// Placed by the game's own law: the board is fitted to the window's HEIGHT and centred, so a 1080p spot maps
    /// through the height scale from the middle. The coin's spot, measured on 1920x1080 frames of turn 1 and of a
    /// Timewarped Tavern (5 Dec replay): centre (959, 723), 53 px across.
    /// </summary>
    public sealed class DeityCoin
    {
        private const double RefW = 1920, RefH = 1080;
        private const double RefCx = 959, RefCy = 723, RefD = 53;
        private const double BigRefWidth = 250;                 // the hovered card, at 1080p
        private const int TagTimewarpOpen = 4526;               // game entity: 1 while the Timewarped Tavern is open
        private const int RaceAberration = 126;
        private const int CardTypeGame = 1;

        private static readonly Color RimColor = Color.FromRgb(0x9A, 0x93, 0x88);   // the game coin's worn-silver rim

        private readonly CardStore _store;
        private readonly Action<string> _log;
        private Border _root;
        private Ellipse _art;
        private Image _big;
        private bool _attached;
        private int _shownNumber = -1;
        private string _lastSig;
        private DateTime _lastPoll = DateTime.MinValue;

        public DeityCoin(CardStore store, Action<string> log = null) { _store = store; _log = log; }

        // ── Any thread: what to show, marshalled to the canvas thread ────────────────────────────

        public void Poll()
        {
            var now = DateTime.UtcNow;
            if ((now - _lastPoll).TotalMilliseconds < 250) return;
            _lastPoll = now;

            int number = 0;
            try
            {
                var g = HostServices.Game;
                if (g != null && g.IsBattlegroundsMatch && g.TurnNumber == 1 && !ArrangeSession.IsActive)
                {
                    IGameEntity game = null;
                    foreach (var e in g.Entities()) if (e.GetTag(Tags.CARDTYPE) == CardTypeGame) { game = e; break; }
                    var tribes = HostServices.Memory?.LobbyTribes();
                    if (game != null && game.GetTag(TagTimewarpOpen) == 1 && tribes != null && tribes.Contains(RaceAberration))
                        number = game.GetTag(Tags.BACON_GLOBAL_OLD_GOD_DBID);
                }
            }
            catch { number = 0; }     // a patch moving something shows nothing, never throws out of the poll

            BgCard card = null;
            if (number > 0) _store.ById.TryGetValue(number, out card);
            string sig = card == null ? "-" : card.ExternalId;
            if (sig == _lastSig) { if (card != null) OnCanvas(HideBigIfLeft); return; }
            _lastSig = sig;
            try { _log?.Invoke("[deity coin] " + (card == null ? "hidden" : "shown: " + card.Name + " (" + number + ")")); } catch { }
            OnCanvas(() => Apply(card));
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
                    canvas.Children.Remove(_root);
                    canvas.Children.Remove(_big);
                    _attached = false;
                }));
            }
            catch { /* the host may be tearing down */ }
        }

        private static void OnCanvas(Action a)
        {
            try { HostServices.Overlay?.Canvas?.Dispatcher?.BeginInvoke(a); } catch { }
        }

        // ── Canvas thread from here down ─────────────────────────────────────────────────────────

        private void Apply(BgCard card)
        {
            if (card == null)
            {
                if (_root != null) _root.Visibility = Visibility.Collapsed;
                if (_big != null) _big.Visibility = Visibility.Collapsed;
                return;
            }
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) return;
            if (!_attached)
            {
                Build();
                canvas.Children.Add(_root);
                canvas.Children.Add(_big);
                canvas.SizeChanged += OnCanvasSizeChanged;
                _attached = true;
            }
            if (card.Id != _shownNumber)
            {
                _shownNumber = card.Id;
                OpponentBoardPanel.LoadArt(_art, card, false, OpponentBoardPanel.MinionArt);
                ArtImage.SetDecode(_big, 512);
                ArtImage.SetCard(_big, card);
            }
            _root.Visibility = Visibility.Visible;
            Layout();
        }

        private void Build()
        {
            _art = new Ellipse { Fill = new SolidColorBrush(Color.FromRgb(0x1A, 0x21, 0x30)) };
            _root = new Border { Child = _art, BorderBrush = new SolidColorBrush(RimColor), Visibility = Visibility.Collapsed };
            _root.MouseEnter += (s, e) => ShowBig();
            _root.MouseLeave += (s, e) => _big.Visibility = Visibility.Collapsed;
            try { HostServices.Overlay?.SetHitTestVisible(_root); } catch { }
            _big = new Image { Stretch = Stretch.Uniform, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        }

        private void OnCanvasSizeChanged(object s, SizeChangedEventArgs e) => Layout();

        private double Scale(Canvas canvas) => canvas.ActualHeight / RefH;

        private void Layout()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || _root == null) return;
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw < 640 || ch < 360) return;            // the parked 10x10 overlay: nothing to lay out against
            double k = Scale(canvas), d = RefD * k;
            _root.Width = _root.Height = d;
            _root.CornerRadius = new CornerRadius(d / 2);
            _root.BorderThickness = new Thickness(Math.Max(1.0, 3.0 * k));
            Canvas.SetLeft(_root, cw / 2 + (RefCx - RefW / 2) * k - d / 2);
            Canvas.SetTop(_root, ch / 2 + (RefCy - RefH / 2) * k - d / 2);
            if (_big.Visibility == Visibility.Visible) ShowBig();
        }

        // The Deity's card above the coin, as the game shows it when its coin is hovered.
        private void ShowBig()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || _root == null || _root.Visibility != Visibility.Visible) return;
            double k = Scale(canvas), w = Math.Round(BigRefWidth * k), h = w * 663.0 / 512.0;
            _big.Width = w;
            double left = Canvas.GetLeft(_root) + _root.Width / 2 - w / 2, top = Canvas.GetTop(_root) - 8 * k - h;
            Canvas.SetLeft(_big, Math.Max(0, Math.Min(left, canvas.ActualWidth - w)));
            Canvas.SetTop(_big, Math.Max(0, top));
            _big.Visibility = Visibility.Visible;
        }

        // A leave event can be lost when the overlay turns click-through under the cursor.
        private void HideBigIfLeft()
        {
            if (_big == null || _big.Visibility != Visibility.Visible || _root == null) return;
            try
            {
                GetCursorPos(out POINT p);
                var tl = _root.PointToScreen(new Point(0, 0));
                var br = _root.PointToScreen(new Point(_root.ActualWidth, _root.ActualHeight));
                if (p.X < tl.X || p.X > br.X || p.Y < tl.Y || p.Y > br.Y) _big.Visibility = Visibility.Collapsed;
            }
            catch { _big.Visibility = Visibility.Collapsed; }
        }

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    }
}
