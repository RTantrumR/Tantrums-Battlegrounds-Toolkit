using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Game;
using HsbgCardLookup.Localization;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// Settings' small pictures of what a switch does: one looping storyboard each, running only while
    /// the picture is on screen, and each follows the settings it stands next to (the page rebuilds or
    /// refreshes it).
    ///
    /// Owner's rules (2026-11-22): a picture shows the game as the player will see it — a real frame
    /// captured from a replay (data/demos), the toolkit's real panels and card renders over it, never a
    /// stand-in shape — and the whole interaction the setting changes. It takes only the room it needs:
    /// a picture that fits beside its label sits in the row (the turn counter), the rest get a stage.
    /// </summary>
    internal static class SettingsDemos
    {
        public const double StageW = 474;     // with its border, the page's width while the scrollbar shows
        private static readonly Brush StageBg = Frozen(Color.FromRgb(0x1B, 0x22, 0x2E));
        private static readonly Brush BoxBg = Frozen(Color.FromArgb(0xDC, 0x0A, 0x0D, 0x14));

        // ── The pieces every picture is made of ─────────────────────────────────────────────────

        /// <summary>The bordered box a picture sits in.</summary>
        public static Border Stage(UIElement child, double wide = StageW) => new Border
        {
            Child = child, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 2, 0, 12),
            Background = StageBg, BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left, Width = wide + 2, ClipToBounds = true
        };

        /// <summary>One looping pass of <paramref name="seconds"/>; values are held between keys and eased into.</summary>
        private sealed class Loop
        {
            private readonly Storyboard _story = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
            private readonly double _seconds;
            public double Seconds => _seconds;
            public Loop(double seconds) { _seconds = seconds; }

            public void Keys(DependencyObject target, object property, double[] times, double[] values) =>
                Keys(target, property, times, values, null);

            /// <summary>As above; <paramref name="eases"/>[i], when given, is how key i is reached
            /// (null = the usual ease in and out).</summary>
            public void Keys(DependencyObject target, object property, double[] times, double[] values, IEasingFunction[] eases)
            {
                var k = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(_seconds) };
                for (int i = 0; i < times.Length; i++)
                    k.KeyFrames.Add(new EasingDoubleKeyFrame(values[i], KeyTime.FromTimeSpan(TimeSpan.FromSeconds(times[i])),
                        (eases != null && i < eases.Length ? eases[i] : null) ?? new CubicEase { EasingMode = EasingMode.EaseInOut }));
                Add(k, target, property);
            }

            /// <summary>A value that jumps at the given times (a corner radius, say): values[i] from times[i] on.</summary>
            public void Steps(DependencyObject target, object property, double[] times, object[] values)
            {
                var k = new ObjectAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(_seconds) };
                for (int i = 0; i < times.Length; i++)
                    k.KeyFrames.Add(new DiscreteObjectKeyFrame(values[i], KeyTime.FromTimeSpan(TimeSpan.FromSeconds(times[i]))));
                Add(k, target, property);
            }

            private void Add(Timeline line, DependencyObject target, object property)
            {
                Storyboard.SetTarget(line, target);
                Storyboard.SetTargetProperty(line, property as PropertyPath ?? new PropertyPath((DependencyProperty)property));
                _story.Children.Add(line);
            }

            /// <summary>Opacity 0 → 1 at <paramref name="on"/>, back to 0 at <paramref name="off"/> (0.3 s each way).</summary>
            public void Show(UIElement target, double on, double off, double full = 1)
            {
                target.Opacity = 0;
                Keys(target, UIElement.OpacityProperty,
                    new[] { 0, on, on + 0.3, off, off + 0.3, _seconds }, new[] { 0.0, 0, full, full, 0, 0 });
            }

            public void Move(UIElement target, double[] times, double[] xs, double[] ys)
            {
                Keys(target, Canvas.LeftProperty, times, xs);
                Keys(target, Canvas.TopProperty, times, ys);
            }

            public void Run(FrameworkElement stage)
            {
                stage.Loaded += (s, e) => { try { _story.Begin(stage, true); } catch { } };
                stage.Unloaded += (s, e) => { try { _story.Stop(stage); } catch { } };
            }

            /// <summary>For a loop put together once the stage is on screen: begin now, and again
            /// whenever it comes back.</summary>
            public void RunNow(FrameworkElement stage)
            {
                try { _story.Begin(stage, true); } catch { }
                Run(stage);
            }

            /// <summary>Test aid: hold the loop at <paramref name="t"/> seconds, applied at once (to render frames).</summary>
            public void SeekTo(FrameworkElement stage, double t)
            {
                _story.Pause(stage);
                _story.SeekAlignedToLastTick(stage, TimeSpan.FromSeconds(t), TimeSeekOrigin.BeginTime);
            }
        }

        private static Path Cursor() => new Path
        {
            Data = Geometry.Parse("M0 0 L0 16 L4.5 12 L7.5 19 L10 18 L7 11 L13 11 Z"),
            Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1, StrokeLineJoin = PenLineJoin.Round,
            Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Opacity = 0.6 }
        };

        // A click: a ring that opens out from the cursor's tip and fades.
        private static Ellipse Click(Canvas stage, Loop loop, double x, double y, double at)
        {
            var ring = new Ellipse
            {
                Width = 26, Height = 26, Stroke = UiKit.AccentBrush, StrokeThickness = 2, Opacity = 0,
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.2, 0.2)
            };
            Canvas.SetLeft(ring, x - 13); Canvas.SetTop(ring, y - 13);
            stage.Children.Add(ring);
            loop.Keys(ring, UIElement.OpacityProperty, new[] { 0, at, at + 0.05, at + 0.45, loop.Seconds }, new[] { 0.0, 0, 1, 0, 0 });
            loop.Keys(ring, new PropertyPath("RenderTransform.ScaleX"), new[] { 0, at, at + 0.45, loop.Seconds }, new[] { 0.2, 0.2, 1, 1 });
            loop.Keys(ring, new PropertyPath("RenderTransform.ScaleY"), new[] { 0, at, at + 0.45, loop.Seconds }, new[] { 0.2, 0.2, 1, 1 });
            return ring;
        }

        private static void Put(Canvas stage, UIElement el, double x, double y)
        {
            Canvas.SetLeft(el, x); Canvas.SetTop(el, y);
            stage.Children.Add(el);
        }

        // ── Turn counter: the box itself, at its real size ──────────────────────────────────────

        public static FrameworkElement TurnCounterStage(bool combat)
        {
            var box = TurnCounter(combat);
            box.Margin = new Thickness(0);
            box.HorizontalAlignment = HorizontalAlignment.Center;
            return Stage(new Grid { MinHeight = 76, Children = { box } });
        }

        /// <summary><paramref name="combat"/>: a turn, then its fight, over and over.</summary>
        public static FrameworkElement TurnCounter(bool combat = false)
        {
            Func<string, TextBlock> says = key => new TextBlock
            {
                Text = Strings.F(key, 7), Foreground = PanelInk.For("turn").Bright, FontWeight = FontWeights.SemiBold, FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center
            };
            var words = new Grid { Children = { says("turnCounter.text") } };
            var box = new Border
            {
                Background = PanelInk.For("turn").Background(BoxBg), BorderBrush = PanelInk.For("turn").Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 4, 10, 5), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false, Child = words
            };
            if (combat)
            {
                words.Children.Add(says("turnCounter.combat"));
                var loop = new Loop(4);
                for (int i = 0; i < 2; i++)
                    loop.Steps(words.Children[i], UIElement.VisibilityProperty, new[] { 0.0, 2 }, new object[] { i == 0 ? Visibility.Visible : Visibility.Hidden, i == 0 ? Visibility.Hidden : Visibility.Visible });
                loop.Run(box);
            }
            PanelFrame.Attach(box);
            return box;
        }

        // ── A real game frame ──────────────────────────────────────────────────────────────────

        // Captured from a replay at 1920×1080 (the game's own render: no overlay, no replay controls),
        // cropped to game pixels x 200..1620, y 0..760: the leaderboard column on the left, the tavern
        // under the top edge where the board hangs.
        private const double FrameX = 200, FrameW = 1420, FrameH = 760;
        // The third leaderboard portrait's centre in that capture, in game pixels.
        private static readonly Point PortraitThree = new Point(295, 395);

        private static Image GameFrame(double width)
        {
            var img = new Image { Width = width, Height = width * FrameH / FrameW, Stretch = Stretch.Fill, IsHitTestVisible = false };
            try
            {
                string path = CardStore.DemoAssetPath("game-leaderboard");
                if (path != null) img.Source = ImageCache.Load(path, (int)Math.Min(FrameW, Math.Ceiling(width * 2)));
            }
            catch { }
            return img;
        }

        /// <summary>A sample box with room around it for the frame it wears, which takes none of its own.</summary>
        private static Border Framed(FrameworkElement sample, PluginConfig config)
        {
            var room = new Border { Child = sample };
            Action<Size> fit = s => room.Padding = new Thickness(12 + 0.8 * PanelFrame.OutsetOf(config.PanelFrame, s.Width, s.Height));
            sample.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            fit(sample.DesiredSize);      // before it joins the page, whose folds need its height at once
            sample.SizeChanged += (s, e) => fit(e.NewSize);
            return room;
        }

        // ── Lobby types: the box itself, by the layout, look and banned-types settings ──────────

        public static FrameworkElement LobbyTypes(PluginConfig config, out Action refresh)
        {
            var box = LobbyTribesPanel.Preview(config, out refresh);
            return Stage(new Grid { MinHeight = 76, Children = { Framed(box, config) } });
        }

        // ── Deity pin: switched on and off, a Deity at a time (the patch notes) ──────────────────

        /// <summary>The pin on the coin of a shop frame, coming and going: C'Thun, the game's own coin, Y'Shaarj, the coin,
        /// N'Zoth, the coin.</summary>
        public static FrameworkElement DeityLoop(CardStore store, double width)
        {
            List<UIElement> pins;
            // Close in on the coin and the top of the portrait under it.
            var frame = DeityCoin.Samples(store, width, new[] { 130610, 132532, 132510 }, out pins, new Rect(903, 681, 110, 110));
            var loop = new Loop(2.4 * Math.Max(1, pins.Count));
            for (int i = 0; i < pins.Count; i++) loop.Show(pins[i], 2.4 * i + 0.2, 2.4 * i + 1.5);
            loop.Run(frame);
            return new Border { Child = frame, CornerRadius = new CornerRadius(6), ClipToBounds = true };
        }

        // ── APM: the box itself, with the rows switched on ──────────────────────────────────────

        public static FrameworkElement Apm(PluginConfig config, out Action refresh)
        {
            var box = ApmPanel.Preview(config, out refresh);
            return Stage(new Grid { MinHeight = 130, Children = { Framed(box, config) } });
        }

        // ── Session Recap: the box itself, filling up with a session's matches ─────────────────────

        public static FrameworkElement Session(PluginConfig config, CardStore store, out Action refresh, bool still = false)
        {
            var box = SessionPanel.Preview(config, store, System.Windows.Threading.Dispatcher.CurrentDispatcher, out refresh, still);
            return Stage(new Grid { MinHeight = 120, Children = { Framed(box, config) } });
        }

        // ── Opponents' boards: the game's own leaderboard, the toolkit's real board and card ─────
        //
        // Over the replay frame, at the scale they have over a 1080-high game: the cursor rests on the
        // third portrait and that player's board hangs from the top edge. With pinning on, a click keeps
        // it open, the cursor moves onto a minion and its big card opens under it, and a click on the
        // board lets it go. With pinning off the board goes when the cursor leaves the portrait (and a
        // minion can't be reached), so that loop stops there.

        public static FrameworkElement BoardsHover(bool pin, PluginConfig config, CardStore store)
        {
            double k = StageW / FrameW;
            double len = pin ? 7.2 : 4.8;
            var stage = new Canvas { Width = StageW, Height = Math.Round(FrameH * k) };
            var loop = new Loop(len);

            // Everything in game pixels, scaled down as one.
            var game = new Canvas { Width = FrameW, Height = FrameH, RenderTransform = new ScaleTransform(k, k) };
            game.Children.Add(GameFrame(FrameW));
            stage.Children.Add(game);

            FrameworkElement card; Point centre; double cardTop;
            // The fourth minion: its card opens over the middle of the tavern, clear of the portraits.
            var board = OpponentBoardPanel.DemoBoard(config, store, 3, out card, out centre, out cardTop);
            double boardLeft = 960 - FrameX - board.DesiredSize.Width / 2;   // hangs from the top edge, centred
            Put(game, board, boardLeft, 0);
            double cardW = double.IsNaN(card.Width) ? 250 : card.Width;
            Put(game, card, Math.Max(0, Math.Min(boardLeft + centre.X - cardW / 2, FrameW - cardW)), cardTop);

            // Cursor and click rings stay at the stage's own size, so they read at this scale.
            var portrait = new Point((PortraitThree.X - FrameX) * k, PortraitThree.Y * k);
            var minion = new Point((boardLeft + centre.X) * k, (centre.Y + 18) * k);
            var rest = new Point(StageW * 0.62, stage.Height * 0.82);
            var cursor = Cursor();
            if (pin)
            {
                loop.Move(cursor, new[] { 0, 0.3, 1.0, 1.6, 2.4, 5.0, 5.7, len },
                    new[] { rest.X, rest.X, portrait.X, portrait.X, minion.X, minion.X, rest.X, rest.X },
                    new[] { rest.Y, rest.Y, portrait.Y, portrait.Y, minion.Y, minion.Y, rest.Y, rest.Y });
                Click(stage, loop, portrait.X, portrait.Y, 1.15);
                loop.Show(board, 1.2, 4.95);
                loop.Show(card, 2.5, 4.95);
                Click(stage, loop, minion.X, minion.Y, 4.9);
            }
            else
            {
                loop.Move(cursor, new[] { 0, 0.3, 1.0, 2.8, 3.4, len },
                    new[] { rest.X, rest.X, portrait.X, portrait.X, rest.X, rest.X },
                    new[] { rest.Y, rest.Y, portrait.Y, portrait.Y, rest.Y, rest.Y });
                loop.Show(board, 1.0, 2.8);
                card.Visibility = Visibility.Collapsed;
            }
            // The cursor goes last so it passes over everything.
            Put(stage, cursor, rest.X, rest.Y);
            loop.Run(stage);
            return Stage(stage);
        }

        // ── Card search: the key opens it over the game, a card is dragged out, the key closes it ─

        public static FrameworkElement SearchFlow(PluginConfig config, CardStore store)
        {
            const double len = 6.6;
            var stage = new Canvas { Width = StageW, Height = 176 };
            var loop = new Loop(len);
            bool drag = config.DragFromGrid || config.DragFromDetail;

            // The game it opens over: the replay frame from its top edge.
            Put(stage, GameFrame(StageW), 0, 0);

            string key = string.IsNullOrEmpty(config.BrowserKey) || config.BrowserKey == "None" ? "—" : config.BrowserKey;
            var cap = new Border
            {
                MinWidth = 44, Height = 34, Padding = new Thickness(9, 0, 9, 0), CornerRadius = new CornerRadius(6),
                Background = Frozen(Color.FromRgb(0x2A, 0x33, 0x45)), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1, 1, 1, 3),
                Child = new TextBlock { Text = key, Foreground = UiKit.TextPrimary, FontWeight = FontWeights.SemiBold, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            Put(stage, cap, 22, 128);
            double closeAt = drag ? 4.4 : 3.2;
            // A press: the cap sinks two pixels and lights up.
            loop.Keys(cap, Canvas.TopProperty,
                new[] { 0, 0.5, 0.6, 0.85, 0.95, closeAt, closeAt + 0.1, closeAt + 0.35, closeAt + 0.45, len },
                new[] { 128.0, 128, 130, 130, 128, 128, 130, 130, 128, 128 });
            var glow = new Rectangle { Width = 60, Height = 44, RadiusX = 9, RadiusY = 9, Fill = UiKit.AccentBrush, Opacity = 0, Effect = new BlurEffect { Radius = 12 } };
            Put(stage, glow, 14, 123);
            stage.Children.Remove(glow); stage.Children.Insert(1, glow);
            loop.Keys(glow, UIElement.OpacityProperty,
                new[] { 0, 0.5, 0.65, 1.0, closeAt, closeAt + 0.15, closeAt + 0.5, len }, new[] { 0.0, 0, 0.55, 0, 0, 0.55, 0, 0 });

            // The search as it is laid out: the search box, three columns of cards, the chosen card on
            // the right. Real card renders from the art pack.
            var ids = DemoCards.Minions(store, new[] { "BG36_364", "BG25_001", "BG29_813", "BG27_005", "BG33_822", "BG36_369" }
                .Select(id => new DemoCards.Want(id)).ToList()).Select(c => c?.ExternalId ?? "").ToArray();
            const double ow = 252, oh = 152, ox = 104, oy = 10, artW = 40, cellW = 46, cellH = 58, detailW = 78;
            var overlay = new Border
            {
                Width = ow, Height = oh, Background = Frozen(UiKit.PanelBg), BorderBrush = UiKit.StrokeBrush,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), ClipToBounds = true
            };
            var inside = new Canvas();
            overlay.Child = inside;
            Put(inside, new Border
            {
                Width = ow - 20, Height = 18, Background = Frozen(UiKit.FieldBg), BorderBrush = UiKit.AccentBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Child = new TextBlock { Text = "🔍", FontSize = 8, Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0) }
            }, 9, 8);
            for (int i = 0; i < ids.Length; i++)
                Put(inside, Art(store, ids[i], artW), 9 + i % 3 * cellW, 34 + i / 3 * cellH);
            Put(inside, Art(store, ids[0], detailW), ow - detailW - 14, 34);
            Put(stage, overlay, ox, oy);
            loop.Show(overlay, 0.75, closeAt + 0.15);

            if (drag)
            {
                // The chosen card is pulled out of the detail column (or out of the grid) and left on the screen.
                bool fromDetail = config.DragFromDetail;
                double fromX = ox + (fromDetail ? ow - detailW - 14 : 9), fromY = oy + 34, fromW = fromDetail ? detailW : artW;
                const double toX = 380, toY = 44;
                var card = Art(store, ids[0], detailW);
                Put(stage, card, fromX, fromY);
                loop.Move(card, new[] { 0, 2.0, 3.2, len }, new[] { fromX, fromX, toX, toX }, new[] { fromY, fromY, toY, toY });
                // "Hide dragged cards with app": it goes with the overlay, or it stays a while longer.
                loop.Show(card, 1.9, config.HideDraggedWithApp ? closeAt + 0.15 : len - 0.6);
                var cursor = Cursor();
                Put(stage, cursor, 300, 160);
                double grabX = fromX + fromW / 2, grabY = fromY + fromW * 0.6;
                loop.Move(cursor, new[] { 0, 1.2, 2.0, 3.2, 3.9, len },
                    new[] { 300.0, 300, grabX, toX + detailW / 2, 330, 330 }, new[] { 160.0, 160, grabY, toY + detailW * 0.6, 160, 160 });
            }
            loop.Run(stage);
            return Stage(stage);
        }

        // A card render as the search shows it (the art pack's WebP, or the CDN's), at a width.
        private static Image Art(CardStore store, string id, double width)
        {
            var img = new Image { Width = width, Height = width * 672.0 / 512.0, Stretch = Stretch.Uniform, IsHitTestVisible = false };
            try
            {
                var c = store?.Lookup(id);
                if (c != null) { ArtImage.SetDecode(img, (int)Math.Ceiling(width * 2)); ArtImage.SetCard(img, c); }
            }
            catch { }
            return img;
        }

        // ── Assemble panels: the real lobby types box dragged onto the real sidebar, and joined ────
        //
        // The game's left edge (data/demos/game-left.jpg: game pixels x 0..960 of the same capture,
        // full height, Replay Watcher's bar patched out) with the sidebar just right of the leaderboard.
        // Two passes, as the owner asked (2026-11-22): a one-row box with the lobby's types joins the
        // sidebar's top, then a one-column box with the banned types too joins its side. Each time the
        // cursor carries the box within reach, the two edges that will meet light up and an outline
        // shows the place, as PanelDock offers a join; on the drop the join plays as PanelDock plays it:
        // the smaller of the two is brought up to the other's width (on top) or height (at the side) by
        // SIZE, its text and icons growing with it (PanelDock.Join), so the two read as one panel with
        // no band left over; the box is pulled the last stretch in (BackEase 0.55, 260 ms), the meeting
        // corners square off, the sidebar is nudged, a line of light runs along the seam, sparks fly.

        private const double LeftW = 960, LeftH = 1080;
        private static readonly Color Spark = Color.FromRgb(0x7F, 0xE3, 0xFF);
        private const double PassLen = 5.8;

        private sealed class JoinPass
        {
            public Border Box;
            public bool Stacked;          // true: on the sidebar's top; false: at its right side
            public double T0;             // when the pass starts in the loop
            public Border Ghost;
            public Rectangle BarA, BarB, Seam;
            public readonly List<Rectangle> Sparks = new List<Rectangle>();
            public ScaleTransform Grow;   // the box's size, when it is the smaller one
        }

        public static FrameworkElement Assemble(PluginConfig config)
        {
            double k = StageW / 760;
            var stage = new Canvas { Width = StageW, Height = Math.Round(330 * k) };

            // Game pixels: a 1920×1080 canvas (the panels size and place themselves by it), shifted and
            // scaled to the part in view once the panels are laid out.
            var shift = new TranslateTransform();
            var zoom = new ScaleTransform(k, k);
            var game = new Canvas
            {
                Width = 1920, Height = 1080, IsHitTestVisible = false,
                RenderTransform = new TransformGroup { Children = { shift, zoom } }
            };
            var frame = new Image { Width = LeftW, Height = LeftH, Stretch = Stretch.Fill };
            try
            {
                string path = CardStore.DemoAssetPath("game-left");
                if (path != null) frame.Source = ImageCache.Load(path, (int)Math.Min(LeftW, Math.Ceiling(StageW * 2.5)));
            }
            catch { }
            Put(game, frame, 0, 0);
            stage.Children.Add(game);

            // The sidebar, the real one, with its sample standings and the settings' content switches
            // (the rating shown when nothing else is assigned to it, as its own preview does).
            var side = new MmrSidePanel(game);
            // Just right of the leaderboard, over the tavern, at its default size: there is room there
            // for a box on its top and one at its side (at its default spot by the screen's left edge, a
            // box at its side would land on the leaderboard portraits).
            side.Place(392 / 1920.0, 0.30, 210 / 1920.0);
            bool rating = config.MmrInPanel || !config.PanelInUse;
            side.NameMode = config.PanelNameMode;
            side.ShowRating = rating;
            side.ShowDeltas = rating && config.ShowMmrDeltas;
            side.ShowTiers = Game.BgMmr.TiersInPanelFor(config);
            side.ShowTribes = Game.BgMmr.TribesInPanelFor(config);
            side.DimDead = config.DimDeadPlayers;
            side.SetStandings(MmrSidePanel.SampleRows(false));

            // The types boxes, the real ones, in the user's look.
            Func<string, bool, Border> types = (layout, banned) =>
            {
                Action unused;
                var demo = new PluginConfig { LobbyTribesLayout = layout, LobbyTribesStyle = config.LobbyTribesStyle, ShowLobbyTribes = true, ShowBannedTribes = banned };
                return LobbyTribesPanel.Preview(demo, out unused) as Border;
            };
            var passes = new List<JoinPass>
            {
                new JoinPass { Box = types("1x5", false), Stacked = true, T0 = 0 },
                new JoinPass { Box = types("5x1", true), Stacked = false, T0 = PassLen },
            };
            if (passes.Any(p => p.Box == null)) return Stage(stage);
            foreach (var p in passes)
            {
                p.Box.Opacity = 0;
                p.Grow = new ScaleTransform(1, 1);
                p.Box.RenderTransform = p.Grow;
                game.Children.Add(p.Box);
                // PanelDock's offer and join pieces, one set per pass.
                p.Ghost = new Border
                {
                    BorderBrush = new SolidColorBrush(Spark), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(7),
                    Background = new SolidColorBrush(Color.FromArgb(0x22, Spark.R, Spark.G, Spark.B)), Opacity = 0
                };
                p.BarA = SparkBar(); p.BarB = SparkBar();
                p.Seam = new Rectangle
                {
                    Fill = Brushes.White, RadiusX = 2, RadiusY = 2, Opacity = 0,
                    Effect = new DropShadowEffect { Color = Spark, BlurRadius = 22, ShadowDepth = 0, Opacity = 1 },
                    RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(p.Stacked ? 0 : 1, p.Stacked ? 1 : 0)
                };
                foreach (UIElement el in new UIElement[] { p.Ghost, p.BarA, p.BarB, p.Seam }) game.Children.Add(el);
                for (int i = 0; i < 9; i++)
                {
                    var spark = new Rectangle { Fill = new SolidColorBrush(i % 3 == 0 ? Colors.White : Spark), Opacity = 0 };
                    p.Sparks.Add(spark);
                    game.Children.Add(spark);
                }
            }
            var cursor = Cursor();
            Put(stage, cursor, StageW * 0.78, stage.Height * 0.8);

            // The panels' sizes and the sidebar's place are only known once laid out, which in a folded block is not when the
            // page loads but when it first shows.
            EventHandler laidOut = null;
            laidOut = (s, e) =>
            {
                if (side.Bounds.Height <= 0 || passes.Any(p => p.Box.ActualHeight <= 0)) return;
                stage.LayoutUpdated -= laidOut;
                try { Choreograph(stage, shift, zoom, side, passes, cursor, config.AssemblePanels ? config.AssembleFit : "None", PanelFrame.OutsetOf(config.PanelFrame)); }
                catch { }
            };
            stage.LayoutUpdated += laidOut;
            return Stage(stage);
        }

        private static Rectangle SparkBar() => new Rectangle
        {
            Fill = new SolidColorBrush(Spark), RadiusX = 2, RadiusY = 2, Opacity = 0,
            Effect = new DropShadowEffect { Color = Spark, BlurRadius = 14, ShadowDepth = 0, Opacity = 1 }
        };

        private static void Choreograph(Canvas stage, TranslateTransform shift, ScaleTransform zoom, MmrSidePanel side,
            List<JoinPass> passes, UIElement cursor, string fit, double reach)
        {
            // As the "Joined boxes" setting: Scale brings the smaller box up to the other's width (on
            // top) or height (at the side) by size, text and all; Stretch stretches its frame along that
            // edge with the text at its size; anything else ("None") joins them as they are.
            bool scale = fit == "Scale", stretch = fit != "Scale" && fit != "None";
            double len = PassLen * passes.Count;
            var loop = new Loop(len);
            var sb = side.Bounds;
            var root = side.DockRoot;
            var r = root.CornerRadius;
            var snap = new BackEase { Amplitude = 0.55, EasingMode = EasingMode.EaseOut };
            IEasingFunction none = null;
            // Within a pass: show, grab, carry, offer, drop, pulled in, rest, fade, put back unseen.
            const double grab = 0.8, carried = 1.9, drop = 2.6, pulled = 2.86, fade = 5.0, back = 5.4;

            // Where everything goes, pass by pass, in game pixels. At the drop the smaller of the two is
            // scaled up to the other's width (on top) or height (at the side), from its top-left corner.
            var geo = new List<double[]>();  // startX, startY, nearX, nearY, landX, landY, bw, bh, boxScale, sideScale, boxW, boxH, sideW, sideH (after the join)
            double top = sb.Y - 30, bottom = sb.Bottom + 20, right = sb.Right + 20;
            foreach (var p in passes)
            {
                double bw = p.Box.ActualWidth, bh = p.Box.ActualHeight;
                double mine = p.Stacked ? bw : bh, its = p.Stacked ? sb.Width : sb.Height;
                double boxScale = scale && mine < its ? its / mine : 1, sideScale = scale && its < mine ? mine / its : 1;
                double boxW = bw * boxScale, boxH = bh * boxScale, sideW = sb.Width * sideScale, sideH = sb.Height * sideScale;
                if (stretch && p.Stacked) { boxW = sideW = Math.Max(bw, sb.Width); }
                if (stretch && !p.Stacked) { boxH = sideH = Math.Max(bh, sb.Height); }
                double landX = p.Stacked ? sb.X : sb.X + sideW;
                double landY = p.Stacked ? sb.Y - boxH : sb.Y;
                double nearX = p.Stacked ? sb.X + 14 : sb.Right + 18, nearY = p.Stacked ? sb.Y - bh - 18 : sb.Y + 14;
                double startX = p.Stacked ? sb.X + 80 : sb.Right + 70, startY = p.Stacked ? nearY - 92 : sb.Y - 40;
                geo.Add(new[] { startX, startY, nearX, nearY, landX, landY, bw, bh, boxScale, sideScale, boxW, boxH, sideW, sideH });
                top = Math.Min(top, Math.Min(startY, landY) - 24);
                bottom = Math.Max(bottom, Math.Max(startY + bh, Math.Max(nearY + bh, Math.Max(sb.Y + sideH, landY + boxH))) + 20);
                right = Math.Max(right, Math.Max(startX + bw, Math.Max(landX + boxW, sb.X + sideW)) + 24);
            }
            // The view: from the screen's left edge to whatever the joined panels need, no narrower than
            // the leaderboard and the sidebar want to be readable.
            double viewW = Math.Max(760, Math.Min(LeftW, right));
            double k = StageW / viewW;
            top = Math.Max(0, top); bottom = Math.Min(LeftH, bottom + reach * 0.6);      // a frame's lower pieces hang under the boxes
            zoom.ScaleX = k; zoom.ScaleY = k;
            shift.Y = -top;
            stage.Height = Math.Round((bottom - top) * k);
            Func<double, double, Point> onStage = (x, y) => new Point(x * k, (y - top) * k);
            var rest = new Point(StageW * 0.8, stage.Height * 0.85);

            // The sidebar: shown for each pass, sized and squared where the box joins it, nudged on the join.
            var sideOpacity = new List<double[]> { new[] { 0.0, 0 } };
            var sideSize = new List<double[]> { new[] { 0.0, 1 } };
            var sideWide = new List<double[]> { new[] { 0.0, 0 } };    // Stretch: the sidebar's least size (0 = its own)
            var sideTall = new List<double[]> { new[] { 0.0, 0 } };
            var nudgeKeys = new List<double[]> { new[] { 0.0, 1 } };
            var cornerTimes = new List<double> { 0 };
            var cornerValues = new List<object> { r };
            var cursorKeys = new List<double[]> { new[] { 0.0, rest.X, rest.Y } };

            for (int n = 0; n < passes.Count; n++)
            {
                var p = passes[n]; var g = geo[n]; double t = p.T0;
                double startX = g[0], startY = g[1], nearX = g[2], nearY = g[3], landX = g[4], landY = g[5];
                double bw = g[6], bh = g[7], boxScale = g[8], sideScale = g[9], boxW = g[10], boxH = g[11], sideW = g[12], sideH = g[13];

                // The box: carried in, pulled into place with the overshoot, brought up to size, corners squared.
                double[] times = { 0, t + 0.9, t + carried, t + drop, t + pulled, t + back, t + back + 0.01, len };
                loop.Keys(p.Box, Canvas.LeftProperty, times, new[] { startX, startX, nearX, nearX, landX, landX, startX, startX }, new[] { none, none, none, none, snap });
                loop.Keys(p.Box, Canvas.TopProperty, times, new[] { startY, startY, nearY, nearY, landY, landY, startY, startY }, new[] { none, none, none, none, snap });
                double[] sizeTimes = { 0, t + drop, t + drop + 0.16, t + back, t + back + 0.01, len };
                var sizeValues = new[] { 1, 1, boxScale, boxScale, 1, 1 };
                // Through the element: a storyboard aimed at the transform object itself does nothing.
                loop.Keys(p.Box, new PropertyPath("RenderTransform.ScaleX"), sizeTimes, sizeValues);
                loop.Keys(p.Box, new PropertyPath("RenderTransform.ScaleY"), sizeTimes, sizeValues);
                if (stretch)
                {
                    // The frame stretched along the seam; what is inside keeps its size.
                    // As PanelDock stretches: through the least width / height, the box laying itself out in it.
                    loop.Keys(p.Box, FrameworkElement.MinWidthProperty, sizeTimes, new[] { 0, 0, boxW, boxW, 0, 0 });
                    loop.Keys(p.Box, FrameworkElement.MinHeightProperty, sizeTimes, new[] { 0, 0, boxH, boxH, 0, 0 });
                }
                loop.Show(p.Box, t + 0.05, t + fade);
                loop.Steps(p.Box, Border.CornerRadiusProperty, new[] { 0, t + drop, t + back },
                    new object[] { new CornerRadius(7), p.Stacked ? new CornerRadius(7, 7, 0, 0) : new CornerRadius(0, 7, 7, 0), new CornerRadius(7) });

                sideOpacity.Add(new[] { t + 0.05, 0 }); sideOpacity.Add(new[] { t + 0.35, 1 });
                sideOpacity.Add(new[] { t + fade, 1 }); sideOpacity.Add(new[] { t + fade + 0.3, 0 });
                sideSize.Add(new[] { t + drop, 1 }); sideSize.Add(new[] { t + drop + 0.16, sideScale });
                sideSize.Add(new[] { t + back, sideScale }); sideSize.Add(new[] { t + back + 0.01, 1 });
                sideWide.Add(new[] { t + drop, sb.Width }); sideWide.Add(new[] { t + drop + 0.16, sideW });
                sideWide.Add(new[] { t + back, sideW }); sideWide.Add(new[] { t + back + 0.01, 0 });
                sideTall.Add(new[] { t + drop, sb.Height }); sideTall.Add(new[] { t + drop + 0.16, sideH });
                sideTall.Add(new[] { t + back, sideH }); sideTall.Add(new[] { t + back + 0.01, 0 });
                nudgeKeys.Add(new[] { t + drop + 0.18, 1 }); nudgeKeys.Add(new[] { t + drop + 0.29, 1.03 }); nudgeKeys.Add(new[] { t + drop + 0.40, 1 });
                cornerTimes.Add(t + drop);
                cornerValues.Add(p.Stacked ? new CornerRadius(0, 0, r.BottomRight, r.BottomLeft) : new CornerRadius(r.TopLeft, 0, 0, r.BottomLeft));
                cornerTimes.Add(t + back); cornerValues.Add(r);

                // The offer, while the box is held within reach (PanelDock.PlaceOffer): the outline of its
                // place beside the sidebar as it is now, as wide (or tall) as the larger of the two, and the
                // two edges that will meet, pulsing.
                if (p.Stacked)
                {
                    Edge(p.Ghost, sb.X, sb.Y - bh, Math.Max(bw, sb.Width), bh);
                    Edge(p.BarA, nearX, nearY + bh - 1.5, bw, 3);
                    Edge(p.BarB, sb.X, sb.Y - 1.5, sb.Width, 3);
                }
                else
                {
                    Edge(p.Ghost, sb.Right, sb.Y, bw, Math.Max(bh, sb.Height));
                    Edge(p.BarA, nearX - 1.5, nearY, 3, bh);
                    Edge(p.BarB, sb.Right - 1.5, sb.Y, 3, sb.Height);
                }
                double on = t + carried + 0.05;
                loop.Keys(p.Ghost, UIElement.OpacityProperty, new[] { 0, on, on + 0.01, t + drop, t + drop + 0.01, len }, new[] { 0.0, 0, 1, 1, 0, 0 });
                foreach (var b in new[] { p.BarA, p.BarB })
                    loop.Keys(b, UIElement.OpacityProperty, new[] { 0, on, on + 0.01, on + 0.21, on + 0.42, on + 0.63, t + drop, t + drop + 0.01, len },
                        new[] { 0.0, 0, 1, 0.45, 1, 0.45, 1, 0, 0 });

                // The seam of the joined panel lit from its middle out, then faded; sparks jump off it.
                double sx, sy, sl;
                if (p.Stacked) { sx = sb.X; sy = sb.Y; sl = Math.Max(boxW, sideW); Edge(p.Seam, sx, sy - 2, sl, 4); }
                else { sx = landX; sy = sb.Y; sl = Math.Max(boxH, sideH); Edge(p.Seam, sx - 2, sy, 4, sl); }
                loop.Keys(p.Seam, new PropertyPath(p.Stacked ? "RenderTransform.ScaleX" : "RenderTransform.ScaleY"),
                    new[] { 0, t + drop + 0.14, t + drop + 0.32, t + drop + 0.8, t + drop + 0.81, len }, new[] { 0.0, 0, 1, 1, 0, 0 });
                loop.Keys(p.Seam, UIElement.OpacityProperty, new[] { 0, t + drop + 0.13, t + drop + 0.14, t + drop + 0.33, t + drop + 0.75, len },
                    new[] { 0.0, 0, 1, 1, 0, 0 });
                var rnd = new Random(7 + n);
                for (int i = 0; i < p.Sparks.Count; i++)
                {
                    var spark = p.Sparks[i];
                    double size = 3 + rnd.NextDouble() * 3, along = (i + 0.5) / p.Sparks.Count * sl;
                    spark.Width = size; spark.Height = size;
                    double x = p.Stacked ? sx + along : sx - size / 2, y = p.Stacked ? sy - size / 2 : sy + along;
                    double start = t + drop + 0.24 + rnd.NextDouble() * 0.12, time = 0.32 + rnd.NextDouble() * 0.16;
                    double off = (i % 2 == 0 ? -1 : 1) * (14 + rnd.NextDouble() * 18), drift = (rnd.NextDouble() - 0.5) * 20;
                    double toX = p.Stacked ? x + drift : x + off, toY = p.Stacked ? y + off : y + drift;
                    loop.Keys(spark, Canvas.LeftProperty, new[] { 0, start, start + time, len }, new[] { x, x, toX, toX });
                    loop.Keys(spark, Canvas.TopProperty, new[] { 0, start, start + time, len }, new[] { y, y, toY, toY });
                    loop.Keys(spark, UIElement.OpacityProperty, new[] { 0, start, start + 0.02, start + time, len }, new[] { 0.0, 0, 1, 0, 0 });
                }

                // The cursor takes the box by its middle, carries it, lets go and leaves.
                Point at = onStage(startX + bw / 2, startY + bh / 2), near = onStage(nearX + bw / 2, nearY + bh / 2);
                cursorKeys.Add(new[] { t + 0.3, rest.X, rest.Y });
                cursorKeys.Add(new[] { t + grab, at.X, at.Y });
                cursorKeys.Add(new[] { t + 0.9, at.X, at.Y });
                cursorKeys.Add(new[] { t + carried, near.X, near.Y });
                cursorKeys.Add(new[] { t + drop + 0.1, near.X, near.Y });
                cursorKeys.Add(new[] { t + drop + 0.8, rest.X, rest.Y });
                Click(stage, loop, at.X, at.Y, t + grab + 0.02);
            }

            Action<DependencyObject, object, List<double[]>> keys = (target, property, list) =>
            {
                list.Add(new[] { len, list[list.Count - 1][1] });
                loop.Keys(target, property, list.Select(a => a[0]).ToArray(), list.Select(a => a[1]).ToArray());
            };
            root.Opacity = 0;
            keys(root, UIElement.OpacityProperty, sideOpacity);
            // Its size from its top-left corner (where it stays), then the nudge about its middle.
            var grow = new ScaleTransform(1, 1);
            var nudge = new ScaleTransform(1, 1, sb.Width / 2, sb.Height / 2);
            root.RenderTransformOrigin = new Point(0, 0);
            root.RenderTransform = new TransformGroup { Children = { nudge, grow } };
            keys(root, new PropertyPath("RenderTransform.Children[1].ScaleY"), new List<double[]>(sideSize));
            keys(root, new PropertyPath("RenderTransform.Children[1].ScaleX"), sideSize);
            keys(root, new PropertyPath("RenderTransform.Children[0].ScaleY"), new List<double[]>(nudgeKeys));
            keys(root, new PropertyPath("RenderTransform.Children[0].ScaleX"), nudgeKeys);
            if (stretch)
            {
                keys(root, FrameworkElement.MinWidthProperty, sideWide);
                keys(root, FrameworkElement.MinHeightProperty, sideTall);
            }
            loop.Steps(root, Border.CornerRadiusProperty, cornerTimes.ToArray(), cornerValues.ToArray());
            cursorKeys.Add(new[] { len, rest.X, rest.Y });
            loop.Move(cursor, cursorKeys.Select(a => a[0]).ToArray(), cursorKeys.Select(a => a[1]).ToArray(), cursorKeys.Select(a => a[2]).ToArray());
            stage.Children.Remove(cursor); stage.Children.Add(cursor);
            loop.RunNow(stage);
            AssembleSeek = t => loop.SeekTo(stage, t);
            AssembleLength = len;
            AssembleView = stage.Parent as FrameworkElement ?? stage;
        }

        /// <summary>Test aid: the last "Assemble panels" picture built — hold it at a time, its loop
        /// length, the element to render (to make frames of it).</summary>
        internal static Action<double> AssembleSeek;

        /// <summary>Test aid: the last card-preview picture built under each name ("thief", "tier7"), to make frames of it.</summary>
        internal sealed class FrameHook { public Action<double> Seek; public double Length; public FrameworkElement View; }
        internal static readonly System.Collections.Generic.Dictionary<string, FrameHook> Frames = new System.Collections.Generic.Dictionary<string, FrameHook>();
        internal static double AssembleLength;
        internal static FrameworkElement AssembleView;

        private static void Edge(FrameworkElement el, double x, double y, double w, double h)
        {
            Canvas.SetLeft(el, x); Canvas.SetTop(el, y); el.Width = Math.Max(0, w); el.Height = Math.Max(0, h);
        }

        // ── Card previews (1.2.1): a real Timewarped tavern, the cursor rests on a card, the cards fan out ──
        //
        // A frame of the owner's replay 20261201_221712_game80 with its Timewarped tavern open (the game's own
        // render), cropped to game pixels x 300..1620, y 52..700: the replay bar's strip is cut away. The cursor
        // rests on the Thief or the Scout, the card's own render opens where the game puts its tooltip, and
        // after the delay the settings set the toolkit's real spread fans out.
        private const double TavernX = 300, TavernY = 52, TavernW = 1320, TavernH = 648;
        private static readonly Point ThiefAt = new Point(960, 392), ScoutAt = new Point(1097, 397);

        // The owner's final board of 2026-12-01 22:58 (a real match), the Thief's sample "last game".
        private static readonly string[][] SampleBoard =
        {
            new[] { "BG34_Giant_072", "452", "441", "t", "3" }, new[] { "BG36_344", "324", "313", "et", "6" },
            new[] { "BG36_344", "60", "59", "et", "6" }, new[] { "BG_LOE_077", "153", "151", "e", "5" },
            new[] { "BG33_823", "166", "161", "et", "6" }, new[] { "BG37_Giant_902", "344", "450", "t", "5" },
        };

        // Each card while it is in the game, else one of the same tier (DemoCards); the stats stay as recorded.
        private static System.Collections.Generic.List<Game.RecordedMinion> SampleRecord(CardStore store)
        {
            var cards = DemoCards.Minions(store, SampleBoard.Select(m => new DemoCards.Want(m[0], int.Parse(m[4]))).ToList());
            var list = new System.Collections.Generic.List<Game.RecordedMinion>();
            for (int i = 0; i < SampleBoard.Length; i++)
            {
                var m = SampleBoard[i]; var c = cards[i];
                // Two copies of one card stay two copies of its stand-in.
                int first = Array.FindIndex(SampleBoard, x => x[0] == m[0]);
                if (first < i) c = cards[first];
                list.Add(new Game.RecordedMinion { Card = c?.ExternalId ?? m[0], Attack = int.Parse(m[1]), Health = int.Parse(m[2]), Keywords = m[3], Tier = c?.Tier ?? int.Parse(m[4]) });
            }
            return list;
        }

        public static FrameworkElement ThiefPreview(PluginConfig config, CardStore store) =>
            Preview("thief", config, store, "BG34_Treasure_966", ThiefAt, Strings.T("thief.title20"),
                LastBoard.FromRecord(SampleRecord(store), store), new[] { 20, 20 }, true);

        public static FrameworkElement Tier7Preview(PluginConfig config, CardStore store)
        {
            // That lobby's types: Aberration, Beast, Demon, Elemental, Undead.
            var types = new[] { "Aberration", "Beast", "Demon", "Elemental", "Undead" };
            var pool = store.Current.Where(c => c.CardType == "minion" && c.Tier == 7 && c.Pool && !c.IsDuosOnly && !string.IsNullOrEmpty(c.ExternalId))
                .Where(c => { var own = (c.MinionTypes ?? new System.Collections.Generic.List<string>()).Where(t => !string.IsNullOrEmpty(t) && t != "All").ToList(); return own.Count == 0 || own.Any(types.Contains); })
                .OrderBy(c => c.Name, StringComparer.CurrentCulture)
                .Select(c => new BoardMinion { CardId = c.ExternalId, Card = c, KeepText = true }).ToList();
            return Preview("tier7", config, store, "BG34_Giant_333", ScoutAt, Strings.T("tier7.title"), pool, null, false);
        }

        private static FrameworkElement Preview(string name, PluginConfig config, CardStore store, string hoveredCard, Point card, string title,
            System.Collections.Generic.List<BoardMinion> cards, int[] stats, bool ownNumbers)
        {
            double k = StageW / TavernW;
            var stage = new Canvas { Width = StageW, Height = Math.Round(TavernH * k), ClipToBounds = true };
            var game = new Canvas { Width = TavernW, Height = TavernH, RenderTransform = new ScaleTransform(k, k) };
            stage.Children.Add(game);
            var tavern = new Image { Width = TavernW, Height = TavernH, Stretch = Stretch.Fill, IsHitTestVisible = false };
            try { string path = CardStore.DemoAssetPath("tavern-timewarp"); if (path != null) tavern.Source = ImageCache.Load(path, (int)Math.Min(TavernW, Math.Ceiling(StageW * 2.5))); } catch { }
            Put(game, tavern, 0, 0);
            // The game's tooltip: the hovered card, 275 px wide, to its left (measured on the live captures).
            var hovered = OpponentBoardPanel.Card(store.Lookup(hoveredCard), false, null, 1.1);
            Put(game, hovered, card.X - TavernX - 132 - 275, 225 - TavernY);

            // The spread exactly as the overlay draws it over a 1080-high game.
            double s = 0.62, step = HoverSpread.Step(config);
            double fit = Math.Min(1.0, 0.92 * 1920 / Math.Max(1, (1 + step * (cards.Count - 1)) * 250 * s + 28 * s));
            var spread = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x0A, 0x0D, 0x14)), BorderBrush = UiKit.StrokeBrush,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), IsHitTestVisible = false,
                Padding = new Thickness(14 * s, 8 * s, 14 * s, 6 * s)
            };
            var col = new StackPanel();
            col.Children.Add(new TextBlock { Text = title, Foreground = UiKit.TextSecondary, FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6 * s) });
            col.Children.Add(LastBoard.Spread(cards, s * fit, stats, ownNumbers, step));
            spread.Child = col;
            spread.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Put(game, spread, 960 - TavernX - spread.DesiredSize.Width / 2, 0);   // at the frame's top edge (just under the cut strip)

            // Cursor in stage pixels: from the lower right onto the card, it rests there, then leaves.
            double delay = Math.Max(PluginConfig.MinPreviewDelayMs, Math.Min(PluginConfig.MaxPreviewDelayMs, config.PreviewDelayMs)) / 1000.0;
            double arrive = 0.9, shown = arrive + delay, leave = shown + 3.2, len = leave + 1.4;
            var rest = new Point(StageW * 0.86, stage.Height * 0.86);
            var on = new Point((card.X - TavernX) * k, (card.Y - TavernY) * k);
            var loop = new Loop(len);
            var cursor = Cursor();
            loop.Move(cursor, new[] { 0, 0.3, arrive, leave, leave + 0.6, len }, new[] { rest.X, rest.X, on.X, on.X, rest.X, rest.X }, new[] { rest.Y, rest.Y, on.Y, on.Y, rest.Y, rest.Y });
            // The game's own tooltip comes with the hover; the spread after the delay.
            hovered.Opacity = 0;
            loop.Keys(hovered, UIElement.OpacityProperty, new[] { 0, arrive, arrive + 0.15, leave, leave + 0.15, len }, new[] { 0.0, 0, 1, 1, 0, 0 });
            loop.Show(spread, shown, leave);
            Put(stage, cursor, rest.X, rest.Y);
            loop.Run(stage);
            var view = Stage(stage);
            Frames[name] = new FrameHook { Seek = t => loop.SeekTo(stage, t), Length = len, View = view };
            return view;
        }

        // ── Session panel: the cursor rests on the newest match, its final board opens beside the box ──
        public static FrameworkElement SessionBoard(PluginConfig config, CardStore store)
        {
            const double s = 0.64, bs = 0.37;
            FrameworkElement row;
            var box = SessionPanel.SampleBox(config, store, System.Windows.Threading.Dispatcher.CurrentDispatcher, s, out row);
            var board = SessionPanel.BoardBox(LastBoard.FromRecord(SampleRecord(store), store), bs);
            var stage = new Canvas { Width = StageW, ClipToBounds = true };
            box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            board.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            stage.Height = Math.Max(box.DesiredSize.Height, board.DesiredSize.Height) + 24;
            Put(stage, box, 12, 12);
            box.Arrange(new Rect(box.DesiredSize));
            Point rowAt = row != null ? row.TranslatePoint(new Point(0, 0), box) : new Point(0, 40);
            double rowH = row != null ? row.ActualHeight : 30;
            double bx = 12 + box.DesiredSize.Width + 6, by = Math.Max(4, 12 + rowAt.Y + rowH / 2 - board.DesiredSize.Height / 2);
            Put(stage, board, bx, by);

            double len = 5.2;
            var loop = new Loop(len);
            var cursor = Cursor();
            var rest = new Point(StageW * 0.85, stage.Height * 0.85);
            var on = new Point(12 + box.DesiredSize.Width * 0.55, 12 + rowAt.Y + rowH * 0.55);
            loop.Move(cursor, new[] { 0, 0.3, 1.0, 3.6, 4.2, len }, new[] { rest.X, rest.X, on.X, on.X, rest.X, rest.X }, new[] { rest.Y, rest.Y, on.Y, on.Y, rest.Y, rest.Y });
            loop.Show(board, 1.0, 3.6);
            Put(stage, cursor, rest.X, rest.Y);
            loop.Run(stage);
            return Stage(stage);
        }

        // ── Timewarp box: two frames of the owner's replay 20261201_225714_game125 (turn 5, a Timewarped
        // Revelation in hand), the real box over them. Side: game pixels x 1400..1920, y 40..640; hand:
        // x 640..1340, y 430..1080, the box where a player might have dragged it. ──

        // An element on show from `on` to `off` (and from the loop's start when on is 0), switched in 0.12 s.
        private static void Span(Loop loop, UIElement el, double on, double off)
        {
            el.Opacity = on <= 0 ? 1 : 0;
            loop.Keys(el, UIElement.OpacityProperty, new[] { 0, Math.Max(0, on - 0.01), on + 0.12, off, off + 0.12, loop.Seconds },
                new[] { on <= 0 ? 1.0 : 0, on <= 0 ? 1.0 : 0, 1, 1, 0, 0 });
        }

        // w x h: the part of the game shown, wide pixels of the page across; the frame itself is fullW x fullH and shown from
        // its right end (Side: the box stands there) and its foot (hand: the cards).
        private static Canvas TimewarpStage(string frame, double w, double h, out Canvas game, double wide = StageW, double fullW = 0, double fullH = 0, bool foot = false)
        {
            double k = wide / w;
            if (fullW == 0) { fullW = w; fullH = h; }
            var stage = new Canvas { Width = wide, Height = Math.Round(h * k), ClipToBounds = true };
            game = new Canvas { Width = w, Height = h, RenderTransform = new ScaleTransform(k, k) };
            stage.Children.Add(game);
            var back = new Image { Width = fullW, Height = fullH, Stretch = Stretch.Fill, IsHitTestVisible = false };
            try { string path = CardStore.DemoAssetPath(frame); if (path != null) back.Source = ImageCache.Load(path, (int)fullW); } catch { }
            Put(game, back, w - fullW, foot ? h - fullH : 0);
            return stage;
        }

        /// <summary>The marker, a click opens the list (or it opens by itself, by the setting), its second page, the Major's list, closed again.</summary>
        public static FrameworkElement TimewarpBox(PluginConfig config, CardStore store, double wide = StageW)
        {
            // Narrow, beside its settings: the box and a strip of the game round it, the list shorter.
            bool narrow = wide < StageW;
            double W = narrow ? 290 : 520, H = narrow ? 520 : 600, right = W - 12, top = 14;
            double k = wide / W;
            Canvas game;
            var stage = TimewarpStage("timewarp-side", W, H, out game, wide, 520, 600);
            Game.TimewarpPool minor, major;
            Game.TimewarpWatcher.SamplePools(store, out minor, out major);
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            Func<bool, bool, int, FrameworkElement> box = (open, viewMajor, page) =>
            {
                var b = TimewarpPanel.SampleBox(config, ui, minor, major, 1, 4, open, viewMajor, page, 1.0, narrow ? 390 : 470);
                b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Put(game, b, right - b.DesiredSize.Width, top);
                return b;
            };
            var marker = box(false, false, 0);
            var offered = box(true, false, 0);
            var minions = box(true, false, 1);
            var majors = box(true, true, 0);

            const double len = 11.4, tOpen = 1.1, tPage = 4.0, tMajor = 6.4, tClose = 9.2;
            var loop = new Loop(len);
            loop.Keys(marker, UIElement.OpacityProperty, new[] { 0, tOpen, tOpen + 0.12, tClose, tClose + 0.12, len }, new[] { 1.0, 1, 0, 0, 1, 1 });
            Span(loop, offered, tOpen, tPage);
            Span(loop, minions, tPage, tMajor);
            Span(loop, majors, tMajor, tClose);

            // Where the cursor goes, in stage pixels: the marker, the Minions tab, the Major half, the head's medallion.
            double left = right - offered.DesiredSize.Width, mw = marker.DesiredSize.Width;
            var rest = new Point(wide * 0.30, stage.Height * 0.78);
            bool itself = config.TimewarpAutoOpen;      // on the turn before: no click
            var onMarker = itself ? rest : new Point((right - mw * 0.5) * k, (top + 27) * k);
            var onTab = new Point((left + offered.DesiredSize.Width * 0.72) * k, (top + 62) * k);
            var onMajor = new Point((left + 132) * k, (top + 27) * k);
            var onHead = new Point((left + 26) * k, (top + 27) * k);
            var cursor = Cursor();
            loop.Move(cursor,
                new[] { 0, 0.3, tOpen - 0.15, tPage - 0.9, tPage - 0.15, tMajor - 0.9, tMajor - 0.15, tClose - 0.9, tClose - 0.15, tClose + 0.5, tClose + 1.2, len },
                new[] { rest.X, rest.X, onMarker.X, onMarker.X, onTab.X, onTab.X, onMajor.X, onMajor.X, onHead.X, onHead.X, rest.X, rest.X },
                new[] { rest.Y, rest.Y, onMarker.Y, onMarker.Y, onTab.Y, onTab.Y, onMajor.Y, onMajor.Y, onHead.Y, onHead.Y, rest.Y, rest.Y });
            if (!itself) Click(stage, loop, onMarker.X, onMarker.Y, tOpen - 0.05);
            Click(stage, loop, onTab.X, onTab.Y, tPage - 0.05);
            Click(stage, loop, onMajor.X, onMajor.Y, tMajor - 0.05);
            Click(stage, loop, onHead.X, onHead.Y, tClose - 0.05);
            Put(stage, cursor, rest.X, rest.Y);
            loop.Run(stage);
            var view = Stage(stage, wide);
            Frames["timewarp"] = new FrameHook { Seek = t => loop.SeekTo(stage, t), Length = len, View = view };
            return view;
        }

        /// <summary>The quick card bar with the turn counter and the Timewarp marker on it, as a first start joins them: tier 3
        /// clicked (its cards by type), Dragon added, Spells instead of it, a card's name typed, the Timewarp list opened in
        /// the same place from its marker, and closed.</summary>
        public static FrameworkElement CardBar(PluginConfig config, CardStore store, double wide = StageW)
        {
            double W = wide < StageW ? 292 : 520;
            const double H = 600, barW = 278, rowH = 50;
            double left = W - barW;
            const double listH = H - rowH - 127 - 14;       // the bar is 127 high; the list ends short of the picture's foot
            double k = wide / W;
            Canvas game;
            var stage = TimewarpStage("timewarp-side", W, H, out game, wide, 520, 600);
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var lobby = new[] { "Aberration", "Beast", "Dragon", "Pirate", "Undead" };
            Game.TimewarpPool minor, major;
            Game.TimewarpWatcher.SamplePools(store, out minor, out major);

            // The row on the bar: each half of it, the boxes sharing the line between them (and the bar the one under them).
            var turn = new Border
            {
                Background = PanelInk.For("turn").Background(BoxBg), BorderBrush = PanelInk.For("turn").Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7, 0, 0, 0),
                Width = barW / 2, Height = rowH, IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = Strings.F("turnCounter.text", 5), Foreground = PanelInk.For("turn").Bright, FontWeight = FontWeights.SemiBold, FontSize = 24.8,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
            var marker = TimewarpPanel.SampleOnBar(ui, minor, major, 1, barW / 2 + 1);
            marker.Height = rowH;
            // No frames: the steps stand in one place, and the hidden ones would count as neighbours of the one on show.
            Action<FrameworkElement> plain = el =>
            {
                if (el is Border own) PanelFrame.SetDesign(own, "None");
                foreach (var inner in (el as Panel)?.Children.OfType<Border>() ?? Enumerable.Empty<Border>()) PanelFrame.SetDesign(inner, "None");
            };
            plain(marker);

            Func<int, string, string, FrameworkElement> box = (tier, type, text) =>
            {
                var b = CardBarPanel.SampleBox(config, store, ui, lobby, tier, type, 1.0, listH, text, true);
                plain(b);
                Put(game, b, left, rowH - 1);
                return b;
            };
            // What is typed: the first letters of a card of the list, in the card language.
            var named = Game.CardBarPool.Pool(store, lobby, false).Where(c => c.Tier == 4 && (c.DisplayName ?? "").Length >= 3).OrderBy(c => c.Id).FirstOrDefault();
            string word = named?.DisplayName ?? "";
            Func<int, string> typed = n => word.Substring(0, Math.Min(n, word.Length)).TrimEnd();

            const double len = 18.5, tTier = 1.2, tType = 3.6, tSpells = 6.0, tField = 8.6, tText = 9.3, tWarp = 12.8, tClose = 16.3;
            var states = new[]
            {
                new { View = box(0, null, null), On = -1.0, Off = tTier }, new { View = box(3, null, null), On = tTier, Off = tType },
                new { View = box(3, "Dragon", null), On = tType, Off = tSpells }, new { View = box(3, Game.CardBarPool.Spells, null), On = tSpells, Off = tField },
                new { View = box(3, Game.CardBarPool.Spells, ""), On = tField, Off = tText },
                new { View = box(3, Game.CardBarPool.Spells, typed(2)), On = tText, Off = tText + 0.3 }, new { View = box(3, Game.CardBarPool.Spells, typed(3)), On = tText + 0.3, Off = tText + 0.6 },
                new { View = box(3, Game.CardBarPool.Spells, typed(5)), On = tText + 0.6, Off = tWarp },
                new { View = box(0, null, null), On = tWarp, Off = len + 1 },       // emptied as the Timewarp list opens, and as the loop begins
            };
            var warp = TimewarpPanel.SampleUnderBar(config, ui, minor, major, 1, 4, false, barW, listH);
            plain(warp);
            states[0].View.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Put(game, warp, left, rowH - 1 + states[0].View.DesiredSize.Height - 1);
            Put(game, turn, left, 0);
            Put(game, marker, left + barW / 2 - 1, 0);

            var loop = new Loop(len);
            // One state goes as the next comes, at once: two bars one through the other would darken the box.
            Action<UIElement, double, double> span = (el, on, off) =>
            {
                el.Opacity = on <= 0 ? 1 : 0;
                if (on <= 0) loop.Steps(el, UIElement.OpacityProperty, new[] { 0, off }, new object[] { 1.0, 0.0 });
                else if (off >= len) loop.Steps(el, UIElement.OpacityProperty, new[] { 0, on }, new object[] { 0.0, 1.0 });
                else loop.Steps(el, UIElement.OpacityProperty, new[] { 0, on, off }, new object[] { 0.0, 1.0, 0.0 });
            };
            foreach (var s in states) span(s.View, s.On, s.Off);
            span(warp, tWarp, tClose);

            // Where the clicks land, in stage pixels: seven columns across the bar's inside (its border, padding and the rows' -2 edges).
            double col = (barW - 2 - 12 + 4) / 7.0, x0 = left + 1 + 6 - 2, top = rowH - 1;
            Func<int, double> chipX = i => (x0 + col * (i + 0.5)) * k;
            double tierY = (top + 1 + 6 + 34 + 6 + 18) * k, typeY = (top + 1 + 6 + 34 + 6 + 36 + 6 + 15.5) * k;
            var rest = new Point(wide * 0.30, stage.Height * 0.78);
            var at = new[]
            {
                new Point(chipX(2), tierY), new Point(chipX(2), typeY), new Point(chipX(6), typeY), new Point((left + barW * 0.45) * k, (top + 1 + 6 + 17) * k),
                new Point((left + barW * 0.75) * k, rowH / 2 * k), new Point((left + barW * 0.75) * k, rowH / 2 * k)
            };
            var when = new[] { tTier, tType, tSpells, tField, tWarp, tClose };
            var times = new System.Collections.Generic.List<double> { 0, 0.3 };
            var path = new System.Collections.Generic.List<Point> { rest, rest };
            for (int i = 0; i < at.Length; i++)
            {
                if (i > 0) { times.Add(when[i] - 0.9); path.Add(at[i - 1]); }
                times.Add(when[i] - 0.15); path.Add(at[i]);
            }
            times.Add(tClose + 0.5); path.Add(at[at.Length - 1]);
            times.Add(tClose + 1.2); path.Add(rest);
            times.Add(len); path.Add(rest);
            var cursor = Cursor();
            loop.Move(cursor, times.ToArray(), path.Select(q => q.X).ToArray(), path.Select(q => q.Y).ToArray());
            for (int i = 0; i < at.Length; i++) Click(stage, loop, at[i].X, at[i].Y, when[i] - 0.05);
            Put(stage, cursor, rest.X, rest.Y);
            loop.Run(stage);
            var view = Stage(stage, wide);
            Frames["cardbar"] = new FrameHook { Seek = t => loop.SeekTo(stage, t), Length = len, View = view };
            return view;
        }

        /// <summary>The cursor rests on a card that hands out Timewarped cards: its own list; a right click keeps it; Back to all.</summary>
        public static FrameworkElement TimewarpGift(PluginConfig config, CardStore store, bool whole = true)
        {
            // Not whole: without the strip of board over the card, the list shorter.
            double cut = whole ? 0 : 145;
            double W = 700, H = 650 - cut, right = W - 10, top = 10, list = 520 - cut;
            double k = StageW / W;
            Canvas game;
            var stage = TimewarpStage("timewarp-hand", W, H, out game, StageW, 700, 650, true);
            Game.TimewarpPool minor, major;
            Game.TimewarpWatcher.SamplePools(store, out minor, out major);
            // The Revelation of that frame while the game has it, else any card that hands out Timewarped cards.
            var giver = store.Lookup("BG34_Treasure_953");
            var gift = Game.TimewarpRules.Current.Gift(giver);
            if (gift == null)
                foreach (var c in store.Current)
                {
                    gift = Game.TimewarpRules.Current.Gift(c);
                    if (gift != null) { giver = c; break; }
                }
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            Func<bool, FrameworkElement> box = pinned =>
            {
                var b = gift == null
                    ? TimewarpPanel.SampleBox(config, ui, minor, major, 1, 4, false, false, 0, 1.0, list)
                    : TimewarpPanel.SampleBox(config, ui, minor, major, 1, 4, true, false, 0, 1.0, list, gift, giver, pinned);
                b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Put(game, b, right - b.DesiredSize.Width, top);
                return b;
            };
            var marker = TimewarpPanel.SampleBox(config, ui, minor, major, 1, 4, false, false, 0, 1.0, list);
            marker.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Put(game, marker, right - marker.DesiredSize.Width, top);
            var passing = box(false);
            var kept = box(true);
            // The game's own tooltip of the card in hand: its render, above the card.
            var hovered = OpponentBoardPanel.Card(giver, false, null, 1.0);
            Put(game, hovered, 60, 150 - cut);

            const double len = 10.2, tOn = 1.0, tList = 1.7, tKeep = 3.6, tOff = 4.4, tBack = 8.0;
            var loop = new Loop(len);
            loop.Keys(marker, UIElement.OpacityProperty, new[] { 0, tList, tList + 0.12, tBack, tBack + 0.12, len }, new[] { 1.0, 1, 0, 0, 1, 1 });
            Span(loop, passing, tList, tKeep);
            Span(loop, kept, tKeep, tBack);
            hovered.Opacity = 0;
            loop.Keys(hovered, UIElement.OpacityProperty, new[] { 0, tOn, tOn + 0.15, tOff, tOff + 0.15, len }, new[] { 0.0, 0, 1, 1, 0, 0 });

            double left = right - kept.DesiredSize.Width;
            var rest = new Point(StageW * 0.52, stage.Height * 0.86);
            var onCard = new Point(232 * k, (612 - cut) * k);            // the Revelation in hand
            var onBack = new Point((left + 62) * k, (top + 106) * k);
            var cursor = Cursor();
            loop.Move(cursor,
                new[] { 0, 0.3, tOn, tOff, tOff + 0.6, tBack - 0.9, tBack - 0.15, tBack + 0.5, tBack + 1.2, len },
                new[] { rest.X, rest.X, onCard.X, onCard.X, rest.X, rest.X, onBack.X, onBack.X, rest.X, rest.X },
                new[] { rest.Y, rest.Y, onCard.Y, onCard.Y, rest.Y, rest.Y, onBack.Y, onBack.Y, rest.Y, rest.Y });
            Click(stage, loop, onCard.X, onCard.Y, tKeep - 0.05);
            Click(stage, loop, onBack.X, onBack.Y, tBack - 0.05);
            Put(stage, cursor, rest.X, rest.Y);
            loop.Run(stage);
            var view = Stage(stage);
            Frames["timewarpGift"] = new FrameHook { Seek = t => loop.SeekTo(stage, t), Length = len, View = view };
            return view;
        }

        // ── Fight odds: whole through a fight, a small entry in the shop that opens it again ─────

        /// <summary>The box by itself, still, with the two transparencies of the Look sliders: nothing behind it
        /// but the stage, nothing moving (owner, 2026-12-04: the animation distracts where the look is set).</summary>
        public static FrameworkElement FightOddsLook(PluginConfig config)
        {
            var box = FightOddsBox.Build(FightOddsBox.Sample(), 1, config.FightOddsBackTransparency);
            box.Opacity = (100 - Math.Max(0, Math.Min(80, config.FightOddsTransparency))) / 100.0;
            box.HorizontalAlignment = HorizontalAlignment.Center;
            box.IsHitTestVisible = false;
            return Stage(new Border { Padding = new Thickness(12, 0, 12, 14), Child = box });
        }

        /// <summary>The box over a fight; the shop comes back and it folds into "View last battle"; a click opens
        /// it, a click on it folds it back. Frames: the game's top middle, game pixels x 680..1240, y 0..280.</summary>
        public static FrameworkElement FightOdds(PluginConfig config, bool? autoOpen = null)
        {
            const double W = 560, H = 280;
            double k = StageW / W;
            Canvas game;
            var stage = TimewarpStage("odds-fight", W, H, out game);
            var shop = new Image { Width = W, Height = H, Stretch = Stretch.Fill, IsHitTestVisible = false, Opacity = 0 };
            try { string path = CardStore.DemoAssetPath("odds-shop"); if (path != null) shop.Source = ImageCache.Load(path, (int)W); } catch { }
            Put(game, shop, 0, 0);

            var sample = FightOddsBox.Sample();
            int back = config == null ? 5 : config.FightOddsBackTransparency;
            double whole = (100 - Math.Max(0, Math.Min(80, config == null ? 0 : config.FightOddsTransparency))) / 100.0;
            bool auto = autoOpen ?? (config == null || config.FightOddsAutoOpen);
            var box = FightOddsBox.Build(sample, 1, back);
            var entry = FightOddsBox.BuildTab(1, back);
            var entryNow = FightOddsBox.BuildTab(1, back, true);
            box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            entry.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double bw = box.Width, bh = box.DesiredSize.Height, ew = entry.DesiredSize.Width, eh = entry.DesiredSize.Height;
            box.RenderTransformOrigin = new Point(0.5, 0);
            box.RenderTransform = new ScaleTransform(1, 1);
            entry.Opacity = 0;
            entryNow.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // The whole-box transparency is on a layer of its own, under the pieces' own fades.
            var layer = new Canvas { Width = W, Height = H, Opacity = whole, IsHitTestVisible = false };
            Put(game, layer, 0, 0);
            Put(layer, box, (W - bw) / 2, 0);
            Put(layer, entry, (W - ew) / 2, 0);
            Put(layer, entryNow, (W - entryNow.DesiredSize.Width) / 2, 0);

            // The fight; the shop is back (fold); a click on the entry (open); a click on the box (fold); the next fight.
            const double len = 12.0, tShop = 3.0, tOpen = 5.4, tFold = 8.4, tFight = 10.8, d = 0.17;
            var loop = new Loop(len);
            loop.Keys(shop, UIElement.OpacityProperty, new[] { 0, tShop, tShop + 0.3, tFight, tFight + 0.3, len }, new[] { 0.0, 0, 1, 1, 0, 0 });
            var times = new[] { 0, tShop, tShop + d, tOpen, tOpen + d, tFold, tFold + d, tFight, tFight + d, len };
            double sx = ew / bw, sy = eh / bh;
            // In a fight: the whole box, or with "Open in a fight" off its entry.
            double f = auto ? 1 : 0, fx = auto ? 1 : sx, fy = auto ? 1 : sy;
            loop.Keys(box, new PropertyPath("RenderTransform.ScaleX"), times, new[] { fx, fx, sx, sx, 1, 1, sx, sx, fx, fx });
            loop.Keys(box, new PropertyPath("RenderTransform.ScaleY"), times, new[] { fy, fy, sy, sy, 1, 1, sy, sy, fy, fy });
            loop.Keys(box, UIElement.OpacityProperty, times, new[] { f, f, 0, 0, 1, 1, 0, 0, f, f });
            loop.Keys(entry, UIElement.OpacityProperty, times, new[] { 0.0, 0, 1, 1, 0, 0, 1, 1, 0, 0 });
            entryNow.Opacity = 1 - f;
            loop.Keys(entryNow, UIElement.OpacityProperty, times, new[] { 1 - f, 1 - f, 0, 0, 0, 0, 0, 0, 1 - f, 1 - f });

            var rest = new Point(StageW * 0.72, stage.Height * 0.74);
            var onEntry = new Point(W / 2 * k, eh * 0.55 * k);
            var onBox = new Point((W / 2 + 40) * k, bh * 0.45 * k);
            var cursor = Cursor();
            loop.Move(cursor,
                new[] { 0, tShop + 0.5, tOpen - 0.2, tOpen + 0.9, tFold - 0.2, tFold + 0.7, tFold + 1.5, len },
                new[] { rest.X, rest.X, onEntry.X, onEntry.X, onBox.X, onBox.X, rest.X, rest.X },
                new[] { rest.Y, rest.Y, onEntry.Y, onEntry.Y, onBox.Y, onBox.Y, rest.Y, rest.Y });
            Click(stage, loop, onEntry.X, onEntry.Y, tOpen - 0.05);
            Click(stage, loop, onBox.X, onBox.Y, tFold - 0.05);
            Put(stage, cursor, rest.X, rest.Y);
            loop.Run(stage);
            var view = Stage(stage);
            Frames["odds"] = new FrameHook { Seek = t => loop.SeekTo(stage, t), Length = len, View = view };
            return view;
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    }
}
