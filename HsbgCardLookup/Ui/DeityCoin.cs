using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Host;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The lobby's Deity, drawn where the game draws its Deity coin (on top of our hero portrait).
    ///
    /// Two cases:
    /// - A Timewarp visit on turn 1 (Eternus: "Skip your first turn to visit the Major Timewarp"), where the game
    ///   shows no coin. That pick is made around the Deity, and the player had no way to see which one the lobby
    ///   has (player report, 2026-12-08). Shown while: turn 1, the Timewarped Tavern is open (game tag 4526), the
    ///   lobby has Aberrations (only then does the game have a Deity coin at all: the Eternus game of 1 Dec,
    ///   without them, had no BG_OldGod entity) and the game names the Deity (game tag 4902, its card number).
    ///   Hovering it shows the Deity's card, as the game's coin does.
    /// - Pinned (Settings, <see cref="PluginConfig.DeityPin"/>): over the game's own coin in the SHOP phase, in a
    ///   lobby that has one (our BG_OldGod entity in the secret zone). Gone as the shop ends and back as the next
    ///   one starts (owner, 2026-12-21): in a fight the game's coin shows its own count ("1/3") when one of our
    ///   Aberrations dies, and the pin would hide it. Click-through and no card of its own: the game's coin
    ///   underneath keeps the hover.
    ///
    /// It makes room for the cards the game shows large over it (<see cref="GameCardOver"/>), as the coin itself does.
    ///
    /// It reads the screen only, so it also runs in a watched game. Hidden during an Arrange.
    ///
    /// Placed by the game's own law: the board is fitted to the window's HEIGHT and centred, so a 1080p spot maps
    /// through the height scale from the middle. The coin's spot, measured on 1920x1080 frames of turn 1, of a
    /// Timewarped Tavern, and of shop and fight phases (5 Dec replay): centre (958, 723), 56 px across its dark outline
    /// (its silver rim alone is 54).
    /// </summary>
    public sealed class DeityCoin
    {
        private const double RefW = 1920, RefH = 1080;
        private const double RefCx = 958, RefCy = 723, RefD = 56;
        private const double BigRefWidth = 250;                 // the hovered card, at 1080p
        private const int TagTimewarpOpen = 4526;               // game entity: 1 while the Timewarped Tavern is open
        private const int RaceAberration = 126;
        private const int CardTypeGame = 1;
        private const string DeityCountdown = "BG_OldGod";      // our Deity's countdown entity: the coin
        private const int ZoneSecret = 7;
        // What else can lie on the portrait: the game puts quests before the coin (a quest, a questline, one of Bob's).
        private const int TagQuest = 462, TagQuestline = 1725, TagBobQuest = 2732, TypeTavernSpell = 42;
        // How far the things on the portrait spread, 1080p: half its width, and nine tenths of half its height.
        private const double SpreadX = 75, SpreadY = 80;

        private static readonly Color RimColor = Color.FromRgb(0x9A, 0x93, 0x88);   // the game coin's worn-silver rim

        private readonly CardStore _store;
        private readonly PluginConfig _config;
        private readonly Action<string> _log;
        private Border _root;
        private Ellipse _art;
        private Image _big;
        private bool _attached, _pinned;
        private int _shownNumber = -1;
        private readonly GameCardOver _over = new GameCardOver();
        private DispatcherTimer _look;                          // while it shows
        private string _lastSig;
        private DateTime _lastPoll = DateTime.MinValue;

        public DeityCoin(CardStore store, PluginConfig config, Action<string> log = null) { _store = store; _config = config; _log = log; }

        // ── Any thread: what to show, marshalled to the canvas thread ────────────────────────────

        public void Poll()
        {
            var now = DateTime.UtcNow;
            if ((now - _lastPoll).TotalMilliseconds < 250) return;
            _lastPoll = now;

            int number = 0, place = 0;
            bool pinned = false;
            try
            {
                var g = HostServices.Game;
                if (g != null && g.IsBattlegroundsMatch && !ArrangeSession.IsActive)
                {
                    IGameEntity game = null, coin = null;
                    int me = g.PlayerId;
                    foreach (var e in g.Entities())
                    {
                        if (game == null && e.GetTag(Tags.CARDTYPE) == CardTypeGame) game = e;
                        else if (coin == null && e.CardId == DeityCountdown && e.GetTag(Tags.CONTROLLER) == me && e.GetTag(Tags.ZONE) == ZoneSecret) coin = e;
                    }
                    if (game != null && g.TurnNumber == 1 && game.GetTag(TagTimewarpOpen) == 1)
                    {
                        var tribes = HostServices.Memory?.LobbyTribes();
                        if (tribes != null && tribes.Contains(RaceAberration)) number = game.GetTag(Tags.BACON_GLOBAL_OLD_GOD_DBID);
                    }
                    else if (game != null && coin != null && _config.DeityPin && !g.IsBattlegroundsCombatPhase)
                    {
                        number = game.GetTag(Tags.BACON_GLOBAL_OLD_GOD_DBID);
                        pinned = true;
                        place = PlaceOf(g, coin, me);
                    }
                }
            }
            catch { number = 0; pinned = false; place = 0; }     // a patch moving something shows nothing, never throws out of the poll

            BgCard card = null;
            if (number > 0) _store.ById.TryGetValue(number, out card);
            string sig = card == null ? "-" : card.ExternalId + (pinned ? " pinned " + place : " hover");
            if (sig == _lastSig) { if (card != null && !pinned) OnCanvas(HideBigIfLeft); return; }
            _lastSig = sig;
            try { _log?.Invoke("[deity coin] " + (card == null ? "hidden" : (pinned ? "pinned: " : "shown: ") + card.Name + " (" + number + ")" + (place > 0 ? ", place " + place : ""))); } catch { }
            OnCanvas(() => Apply(card, pinned, place));
        }

        public void CloseAll()
        {
            try
            {
                HostServices.Overlay?.Canvas?.Dispatcher?.Invoke(new Action(() =>
                {
                    var canvas = HostServices.Overlay?.Canvas;
                    if (canvas == null || !_attached) return;
                    _look?.Stop();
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

        // The game's law for what lies on a portrait: the first on top in the middle, then down the sides in pairs, left
        // before right: 0.6 of the way out and 0.36 down, then all the way out and down, then straight down from there.
        private static Vector Spot(int place)
        {
            int level = (place + 1) >> 1;
            double f = level > 2 ? 1 : level == 1 ? 0.6 : level / 2.0;
            return new Vector((place & 1) == 0 ? SpreadX * f : -SpreadX * f, SpreadY * f * f + (level > 2 ? 0.6 * SpreadY * (level - 2) : 0));
        }
        private Vector _off;       // where the coin stands from its usual spot, 1080p

        private void Apply(BgCard card, bool pinned, int place)
        {
            _off = Spot(place);
            if (card == null)
            {
                _look?.Stop();
                if (_root != null) _root.Visibility = Visibility.Collapsed;
                if (_big != null) _big.Visibility = Visibility.Collapsed;
                return;
            }
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) return;
            if (!_attached)
            {
                Build();
                canvas.Children.Add(OnOverlay.Of("deity", _root));
                canvas.Children.Add(OnOverlay.Of("deity", _big));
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
            // Pinned, the game's coin is under ours and shows its own card: ours takes no mouse.
            _pinned = pinned;
            _root.IsHitTestVisible = !pinned;
            if (pinned) _big.Visibility = Visibility.Collapsed;
            _root.Visibility = Visibility.Visible;
            Layout();
            MakeRoom();
            if (_look == null)
            {
                _look = new DispatcherTimer(DispatcherPriority.Render, canvas.Dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
                _look.Tick += (s, e) => MakeRoom();
            }
            _look.Start();
        }

        private void MakeRoom()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || _root == null || _root.Visibility == Visibility.Collapsed) return;
            bool over = false;
            try
            {
                double k = Scale(canvas);
                var memory = HostServices.Memory; var game = HostServices.Game;
                if (k > 0 && memory != null && game != null && GetCursorPos(out POINT p))
                {
                    var at = canvas.PointFromScreen(new Point(p.X, p.Y));
                    var mouse = new Point((at.X - canvas.ActualWidth / 2) / k, (at.Y - canvas.ActualHeight / 2) / k + RefH / 2);
                    over = _over.Covers(new Rect(RefCx + _off.X - RefW / 2 - RefD / 2, RefCy + _off.Y - RefD / 2, RefD, RefD), game, memory.CardsOver(), mouse);
                }
            }
            catch { over = false; }
            var want = over ? Visibility.Hidden : Visibility.Visible;
            if (_root.Visibility != want) _root.Visibility = want;
        }

        private void Build()
        {
            _root = Face(out _art);
            _root.Visibility = Visibility.Collapsed;
            _root.MouseEnter += (s, e) => { if (!_pinned) ShowBig(); };
            _root.MouseLeave += (s, e) => _big.Visibility = Visibility.Collapsed;
            try { HostServices.Overlay?.SetHitTestVisible(_root); } catch { }
            _big = new Image { Stretch = Stretch.Uniform, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        }

        /// <summary>The coin for the viewers' layout and the settings' picture: this Deity's, at <paramref name="k"/> = the game's height / 1080.</summary>
        internal static FrameworkElement Coin(BgCard deity, double k)
        {
            Ellipse art;
            var root = Face(out art);
            root.IsHitTestVisible = false;
            OpponentBoardPanel.LoadArt(art, deity, false, OpponentBoardPanel.MinionArt);
            Fit(root, k);
            return root;
        }
        /// <summary>That coin's left and top on a game that size.</summary>
        internal static Point CoinAt(int place, double w, double h)
        {
            double k = h / RefH; var off = Spot(place);
            return new Point(w / 2 + (RefCx + off.X - RefW / 2 - RefD / 2) * k, (RefCy + off.Y - RefD / 2) * k);
        }

        /// <summary>The Deity whose coin the game shows in the shop on screen now (its card number; 0 = none), and the coin's
        /// place among the things on the portrait.</summary>
        internal static int OnCoin(IGameState g, out int place)
        {
            place = 0;
            if (g == null || !g.IsBattlegroundsMatch || g.IsBattlegroundsCombatPhase) return 0;
            IGameEntity game = null, coin = null;
            int me = g.PlayerId;
            foreach (var e in g.Entities())
            {
                if (game == null && e.GetTag(Tags.CARDTYPE) == CardTypeGame) game = e;
                else if (coin == null && e.CardId == DeityCountdown && e.GetTag(Tags.CONTROLLER) == me && e.GetTag(Tags.ZONE) == ZoneSecret) coin = e;
            }
            if (game == null || coin == null || g.TurnNumber == 1 && game.GetTag(TagTimewarpOpen) == 1) return 0;
            place = PlaceOf(g, coin, me);
            return game.GetTag(Tags.BACON_GLOBAL_OLD_GOD_DBID);
        }

        // Where the coin is among the things on the portrait: quests come first, then each by its place
        // (the game's own order). Alone it is on top in the middle; a hero's quest moves it down the side.
        private static int PlaceOf(IGameState g, IGameEntity coin, int me)
        {
            int place = 0, at = coin.GetTag(Tags.ZONE_POSITION);
            foreach (var e in g.Entities())
            {
                if (e.Id == coin.Id || e.GetTag(Tags.ZONE) != ZoneSecret || e.GetTag(Tags.CONTROLLER) != me) continue;
                bool quest = e.GetTag(TagBobQuest) != 0 || (e.GetTag(TagQuest) != 0 || e.GetTag(TagQuestline) != 0) && e.GetTag(Tags.CARDTYPE) != TypeTavernSpell;
                int its = e.GetTag(Tags.ZONE_POSITION);
                if (quest || its < at || its == at && e.Id < coin.Id) place++;
            }
            return place;
        }

        // The coin as drawn: the portrait in a worn-silver rim.
        private static Border Face(out Ellipse art)
        {
            art = new Ellipse { Fill = new SolidColorBrush(Color.FromRgb(0x1A, 0x21, 0x30)) };
            return new Border { Child = art, BorderBrush = new SolidColorBrush(RimColor) };
        }

        // Its size at k = the game's height / 1080.
        private static void Fit(Border root, double k)
        {
            double d = RefD * k;
            root.Width = root.Height = d;
            root.CornerRadius = new CornerRadius(d / 2);
            root.BorderThickness = new Thickness(Math.Max(1.0, 3.0 * k));
        }

        /// <summary>Settings picture: the pin on our portrait in a replay frame (data/demos/deity-coin.jpg, game pixels
        /// 809..1109 x 660..900 of a 1080p shop).</summary>
        public static FrameworkElement Sample(CardStore store, double width)
        {
            List<UIElement> pins;
            return Samples(store, width, new[] { 132532 }, out pins);
        }

        /// <summary>The same frame with a pin for each of those Deities (card numbers), one over the other, for a picture
        /// that shows them in turn.</summary>
        /// <param name="part">The part of the game to show, in 1080p pixels (inside the frame's 809..1109 x 660..900); null = all of the frame.</param>
        public static FrameworkElement Samples(CardStore store, double width, int[] deities, out List<UIElement> pins, Rect? part = null)
        {
            pins = new List<UIElement>();
            const double FrameW = 300, FrameH = 240;
            var see = part ?? new Rect(809, 660, FrameW, FrameH);
            double FrameX = see.X, FrameY = see.Y, k = width / see.Width;
            var stage = new Canvas { Width = width, Height = Math.Round(see.Height * k), ClipToBounds = true };
            var frame = new Image { Width = FrameW * k, Height = FrameH * k, Stretch = Stretch.Fill, IsHitTestVisible = false };
            Canvas.SetLeft(frame, (809 - see.X) * k); Canvas.SetTop(frame, (660 - see.Y) * k);
            RenderOptions.SetBitmapScalingMode(frame, BitmapScalingMode.HighQuality);
            try { string path = CardStore.DemoAssetPath("deity-coin"); if (path != null) frame.Source = ImageCache.Load(path, 0); } catch { }
            stage.Children.Add(frame);
            foreach (int number in deities)
            {
                var deity = DemoCards.Deity(store, number);
                if (deity == null) continue;
                Ellipse art;
                var root = Face(out art);
                root.IsHitTestVisible = false;
                OpponentBoardPanel.LoadArt(art, deity, false, OpponentBoardPanel.MinionArt);
                Fit(root, k);
                Canvas.SetLeft(root, (RefCx - FrameX) * k - root.Width / 2);
                Canvas.SetTop(root, (RefCy - FrameY) * k - root.Height / 2);
                stage.Children.Add(root);
                pins.Add(root);
            }
            return stage;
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
            Fit(_root, k);
            Canvas.SetLeft(_root, cw / 2 + (RefCx + _off.X - RefW / 2) * k - d / 2);
            Canvas.SetTop(_root, ch / 2 + (RefCy + _off.Y - RefH / 2) * k - d / 2);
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
