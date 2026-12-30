using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Game;
using HsbgCardLookup.Localization;

namespace HsbgCardLookup.Ui
{
    // Streamer mode. Its page has what belongs to a stream alone: the switch, how to set OBS up, names. Who sees a panel is asked on that panel's own page, where its on/off switch
    // is: with streamer mode on it reads Off, My screen, Viewers, Both (ScreensPill). A panel has one place, set in the game or with its Arrange button.
    public partial class SettingsWindow
    {
        private string _screensOf, _pageScreensOf;      // the panel whose rows are being added, and the page's (PanelScreens); null = none

        private void BuildStreaming()
        {
            _currentPage = BuildStreaming;
            if (!_indexing) MarkTabSeen("stream");
            var stack = NewPage(Strings.T("settings.streaming.title"), sub: true, () => _config.ShowStreamView, v =>
            {
                _config.ShowStreamView = v;
                if (v) PanelScreens.Begin(_config);
                Changed();
                _status.Text = !v ? Strings.T("settings.streaming.off")
                    : StreamView.Current?.PortTaken == true ? Strings.F("settings.stream.portTaken", _config.StreamPort) : Strings.T("settings.streaming.on");
            });
            stack.Children.Add(Words("settings.streaming.intro"));
            stack.Children.Add(ScreensPicture());

            stack.Children.Add(GroupHeader(Strings.T("settings.streaming.setup")));
            stack.Children.Add(ObsCard());

            stack.Children.Add(GroupHeader(Strings.T("settings.stream.private")));
            if (!_indexing) stack.Children.Add(Following(() => string.Join("|", _config.StreamNames, _config.StreamHideRating, _config.StreamBlurRatings, _config.ShowStreamView), NamesPicture));
            stack.Children.Add(CycleRow(Strings.T("settings.stream.names"), new[] { "Heroes", "Battletags" },
                new[] { Strings.T("settings.mmr.nameTypeHeroes"), Strings.T("settings.mmr.nameTypeBattletags") },
                new[] { Strings.T("settings.stream.namesHeroes"), Strings.T("settings.stream.namesBattletags") },
                () => _config.StreamNames, v => _config.StreamNames = v));
            stack.Children.Add(ToggleRow(Strings.T("settings.stream.hideRating"), _config.StreamHideRating, v =>
            {
                _config.StreamHideRating = v;
                _status.Text = Strings.T(v ? "settings.stream.hideRatingOn" : "settings.stream.hideRatingOff");
                Changed();
            }, get: () => _config.StreamHideRating));
            stack.Children.Add(BlurRow());
            stack.Children.Add(Words("settings.streaming.footer", foot: true));
            ShowPage();
        }

        // ── The page's pictures ─────────────────────────────────────────────────────────────────

        private const double PictureW = 1920, PictureH = 1080;
        private bool _screensMine;                      // the picture shows the player's own screen

        // A turn in the shop as the viewers have it, or the player: the real panels at their places. A panel leads to its own page.
        private UIElement ScreensPicture()
        {
            var all = new StackPanel();
            var empty = Words("settings.streaming.seenNone", foot: true);
            var boards = new StreamBoard[2];
            Action show = () => { };
            var pill = ChoicePill(new[] { "settings.screens.viewers", "settings.screens.mine" }, () => _screensMine ? 1 : 0, i => { _screensMine = i == 1; show(); }, offFirst: false);
            var line = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 4, 0, 6) };
            pill.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(pill, Dock.Right); line.Children.Add(pill);
            var head = GroupHeader(Strings.T("settings.streaming.screen"), true);
            head.Margin = new Thickness(0); head.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(head);
            all.Children.Add(line);
            if (_indexing) return all;

            var game = new Canvas { Width = PictureW, Height = PictureH, ClipToBounds = true };
            try
            {
                var shop = new Image { Width = PictureW, Height = PictureH, Stretch = Stretch.Fill, Source = ImageCache.Load(CardStore.ArrangeBackdropPath(), 0) };
                RenderOptions.SetBitmapScalingMode(shop, BitmapScalingMode.HighQuality);
                game.Children.Add(shop);
            }
            catch { }
            var panels = new Canvas(); var spots = new Canvas();
            game.Children.Add(panels); game.Children.Add(spots);
            all.Children.Add(SettingsDemos.Stage(new Viewbox { Child = game, Stretch = Stretch.Uniform }));
            all.Children.Add(empty);

            bool waits = false, closed = false;
            _closers.Add(() => closed = true);
            Action build = null;
            Action soon = () =>
            {
                if (waits || closed) return;
                waits = true;
                // A panel at a time, after input and drawing: all at once would hold the window for a moment.
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { waits = false; if (!closed) build(); }));
            };
            var scenes = new StreamScene[2];
            build = () =>
            {
                int side = _screensMine ? 1 : 0;
                var board = boards[side];
                if (board == null)
                {
                    boards[side] = board = new StreamBoard(_config, _store, Dispatcher) { ForPlayer = side == 1 };
                    scenes[side] = StreamScene.Sample(_store, _config);
                    scenes[side].Gifts = null;              // up for a choice alone, and over half the screen
                    scenes[side].Timewarp.MinorLeft = 2;    // the marker without its list
                }
                scenes[side].Odds = board.On("boards") ? null : _sampleOdds ?? (_sampleOdds = FightOddsBox.Sample());       // both stand at the top
                board.Show(scenes[side], 1);
                if (panels.Tag != board)
                {
                    panels.Tag = board;
                    panels.Children.Clear();
                    foreach (string layer in StreamBoard.Layers) panels.Children.Add(board.CanvasOf(layer));
                }
                if (board.Unfinished) { soon(); return; }
                Spots(board, spots);
            };
            show = () =>
            {
                empty.Visibility = !_screensMine && !PanelScreens.Ids.Any(id => _config.StreamPanels == "" ? PanelScreens.Mine(_config, id) : PanelScreens.OnStream(_config, id)) ? Visibility.Visible : Visibility.Collapsed;
                spots.Children.Clear();
                soon();
            };
            show(); _modeRefresh.Add(show);
            return all;
        }
        private FightOdds.Result _sampleOdds;

        // What can be clicked on the picture: a frame over each panel, seen under the mouse.
        private void Spots(StreamBoard board, Canvas spots)
        {
            spots.Children.Clear();
            foreach (string id in board.Ids.Where(i => i != "gifts"))
            {
                var at = board.Bounds(id);
                at.Intersect(new Rect(0, 0, PictureW, PictureH));
                if (at.IsEmpty || at.Width < 1 || at.Height < 1) continue;
                at.Inflate(6, 6);
                string panel = id;
                var spot = new Border { Width = at.Width, Height = at.Height, Background = Brushes.Transparent, BorderThickness = new Thickness(6), BorderBrush = Brushes.Transparent, CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand };
                spot.MouseEnter += (s, e) => spot.BorderBrush = UiKit.AccentBrush;
                spot.MouseLeave += (s, e) => spot.BorderBrush = Brushes.Transparent;
                spot.MouseLeftButtonUp += (s, e) => { e.Handled = true; ShowPanel(panel); };
                Tip.Set(spot, StreamBoard.NameOf(id));
                Canvas.SetLeft(spot, at.X); Canvas.SetTop(spot, at.Y);
                spots.Children.Add(spot);
            }
        }

        // The opponents' list as each screen has it, side by side.
        private UIElement NamesPicture()
        {
            var both = new UniformGrid { Columns = 2, Margin = new Thickness(8, 8, 8, 10) };
            foreach (bool mine in new[] { true, false })
            {
                var board = new StreamBoard(_config, _store, Dispatcher) { ForPlayer = mine };
                var rows = MmrSidePanel.SampleRows();
                rows[3].IsSelf = true;
                rows[3].Name = rows[3].HeroName = Strings.T("settings.stream.you");
                var canvas = new Canvas { Width = PictureW, Height = PictureH, IsHitTestVisible = false };
                UiFont.Apply(canvas);
                canvas.Measure(new Size(PictureW, PictureH)); canvas.Arrange(new Rect(0, 0, PictureW, PictureH));
                bool tags = mine ? !_config.HeroNames : _config.StreamNames == "Battletags";
                var list = new MmrSidePanel(canvas) { NameMode = tags ? "Battletags" : "Heroes", ShowRating = true, ShowDeltas = _config.ShowMmrDeltas, ShowTiers = false, ShowTribes = false };
                list.Place(0.3, 0.3, StreamBoard.SidebarWidth / PictureW);
                list.SetStandings(board.RowsOf(rows));
                canvas.UpdateLayout();
                var at = list.Bounds;
                double reach = PanelFrame.ReachOf(list.DockRoot);
                at.Inflate(reach + 4, reach + 4);
                Canvas.SetLeft(canvas, -at.X); Canvas.SetTop(canvas, -at.Y);
                var one = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };
                one.Children.Add(new TextBlock { Text = Strings.T(mine ? "settings.screens.mine" : "settings.screens.viewers"), Foreground = UiKit.TextSecondary, FontSize = SubSize, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) });
                var cut = new Canvas { Width = at.Width, Height = at.Height, ClipToBounds = true };
                cut.Children.Add(canvas);
                one.Children.Add(new Viewbox { Child = cut, Stretch = Stretch.Uniform });
                both.Children.Add(one);
            }
            return SettingsDemos.Stage(both);
        }

        // Setting OBS up: what to do, beside how its list of sources looks once it is done.
        private UIElement ObsCard()
        {
            var steps = new StackPanel();
            steps.Children.Add(Step(1, Words("settings.streaming.step1")));
            var paste = new StackPanel();
            paste.Children.Add(Words("settings.streaming.step2"));
            paste.Children.Add(StreamAddressRow());
            steps.Children.Add(Step(2, paste));
            steps.Children.Add(Step(3, Words("settings.streaming.step3")));
            steps.Children.Add(Step(4, Words("settings.streaming.step4")));

            var list = new StackPanel();
            list.Children.Add(new TextBlock { Text = Strings.T("settings.streaming.sources"), Foreground = UiKit.TextSecondary, FontSize = SubSize, Margin = new Thickness(9, 6, 9, 6) });
            list.Children.Add(Source("\uE774", "settings.streaming.sourceBrowser", UiKit.AccentBrush, true));
            list.Children.Add(Source("\uE7FC", "settings.streaming.sourceGame", UiKit.TextPrimary, true));
            list.Children.Add(Source("\uE737", "settings.streaming.sourceOverlay", UiKit.TextMuted, false));
            var sources = new Border
            {
                Child = list, Width = 172, Background = UiKit.Br(UiKit.FieldBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Margin = new Thickness(14, 0, 0, 0), Padding = new Thickness(0, 0, 0, 4), VerticalAlignment = VerticalAlignment.Top
            };
            var both = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(sources, Dock.Right);
            both.Children.Add(sources); both.Children.Add(steps);
            var all = new StackPanel();
            all.Children.Add(both); all.Children.Add(StreamState());
            return all;
        }

        private static UIElement Source(string glyph, string key, Brush ink, bool shown)
        {
            var icons = new FontFamily("Segoe MDL2 Assets");
            var row = new DockPanel { LastChildFill = true, Margin = new Thickness(9, 5, 9, 5) };
            var kind = new TextBlock { Text = glyph, FontFamily = icons, FontSize = 14, Foreground = ink, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            var eye = new TextBlock { Text = shown ? "\uE7B3" : "\uED1A", FontFamily = icons, FontSize = 14, Foreground = shown ? UiKit.TextSecondary : UiKit.TextMuted, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(kind, Dock.Left); DockPanel.SetDock(eye, Dock.Right);
            row.Children.Add(kind); row.Children.Add(eye);
            row.Children.Add(new TextBlock { Text = Strings.T(key), Foreground = ink, FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            return row;
        }

        // Whose screen has the other players' ratings a little off. Beside a battletag it would hide nothing, so it locks then.
        private UIElement BlurRow()
        {
            string[] ids = { RatingBlur.Off, RatingBlur.Mine, RatingBlur.Viewers, RatingBlur.Both };
            var dock = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 2) };
            var pill = FourPill(() => Math.Max(0, Array.IndexOf(ids, _config.StreamBlurRatings)), i =>
            {
                _config.StreamBlurRatings = ids[i];
                Changed();
                _status.Text = Strings.T("settings.stream.blur" + ids[i]);
            });
            pill.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(pill, Dock.Right); dock.Children.Add(pill);
            dock.Children.Add(new TextBlock { Text = Strings.T("settings.stream.blur"), Foreground = UiKit.TextPrimary, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) });
            var all = new StackPanel();
            var why = Words("settings.stream.blurHint", foot: true);
            why.Margin = new Thickness(0, 2, 0, 6);
            all.Children.Add(dock);
            FollowPart(dock, () => _config.StreamNames != "Battletags");
            all.Children.Add(why);
            Action say = () => why.Text = Strings.T(_config.StreamNames != "Battletags" ? "settings.stream.blurHint" : "settings.stream.blurLocked");
            say(); _modeRefresh.Add(say);
            return all;
        }

        // One step of a how-to: its number in a circle, and what to do.
        private static UIElement Step(int number, UIElement what)
        {
            var row = new DockPanel { LastChildFill = true };
            var badge = new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(12), BorderBrush = UiKit.AccentBrush, BorderThickness = new Thickness(1.2), Margin = new Thickness(0, 0, 11, 0), VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = number.ToString(), Foreground = UiKit.AccentBrush, FontSize = 13, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge); row.Children.Add(what);
            return row;
        }

        /// <summary>The settings on a panel's own page: "Settings for this panel" in a match.</summary>
        public void ShowPanel(string id)
        {
            string block = null; Action page;
            switch (id)
            {
                case "tribes": page = () => { _panelsTab = 0; BuildPanels(); }; block = "types"; break;
                case "turn": page = () => { _panelsTab = 0; BuildPanels(); }; block = "turn"; break;
                case "timewarp": page = BuildTimewarp; break;
                case "apm": page = BuildApm; break;
                case "cards": page = BuildCardBar; break;
                case "session": page = BuildSession; break;
                case "counters": page = BuildCounters; break;
                case "trinkets": page = BuildTrinkets; break;
                case "anomaly": page = BuildAnomaly; break;
                case "gifts": page = BuildDarkGifts; break;
                case "deity": page = () => { _hudTab = 3; BuildHuds(); }; break;
                case "odds": page = BuildOdds; break;
                case "boards": page = BuildBoards; break;
                default: page = BuildMmr; break;
            }
            page();
            if (block != null) OpenBlock(block);
            BringToFront();
        }

        // ── Who sees a panel ────────────────────────────────────────────────────────────────────

        // On for anyone: what lights a panel's lamp and unlocks its page.
        private Func<bool> SeenBy(string panel, Func<bool> mine) => panel == null || mine == null ? mine : () => mine() || PanelScreens.Viewers(_config, panel);

        // The boxes a plain drag in a match moves, with no Arrange button: seen by the viewers alone they can't be reached.
        private static readonly string[] MovedInGame = { "tribes", "turn", "session", "timewarp", "apm", "cards" };

        /// <summary>A panel's switch. In streamer mode it asks who sees the panel; else it is the plain on/off.</summary>
        private Border ScreensPill(string panel, Func<bool> mine, Action<bool> setMine)
        {
            if (!_config.ShowStreamView)
                return TogglePill(mine(), v =>
                {
                    // Set up once, the viewers' side follows, so that streamer mode finds what is on here on for both.
                    if (!string.IsNullOrEmpty(_config.StreamPanels)) PanelScreens.SetViewers(_config, panel, v);
                    setMine(v);
                }, width: 74, get: mine);

            string[] said = { "settings.screens.offSaid", "settings.screens.mineSaid", "settings.screens.viewersSaid", "settings.screens.bothSaid" };
            return FourPill(() => (mine() ? 1 : 0) + (PanelScreens.Viewers(_config, panel) ? 2 : 0), i =>
            {
                PanelScreens.SetViewers(_config, panel, i >= 2);
                bool own = (i & 1) == 1;
                if (own != mine()) setMine(own); else Changed();
                UpdateArrangeRow();
                _status.Text = Strings.T(i == 2 && Array.IndexOf(MovedInGame, panel) >= 0 ? "settings.screens.viewersDrag" : said[i]);
            });
        }

        // Off, My screen, Viewers, Both, by number.
        private Border FourPill(Func<int> get, Action<int> pick) =>
            ChoicePill(new[] { "settings.common.off", "settings.screens.mine", "settings.screens.viewers", "settings.screens.both" }, get, pick, offFirst: true);

        // One of a few words (keys), by number; offFirst: the first is an Off, grey when picked.
        private Border ChoicePill(string[] words, Func<int> get, Action<int> pick, bool offFirst)
        {
            var cells = new StackPanel { Orientation = Orientation.Horizontal };
            var faces = new Border[words.Length]; var texts = new TextBlock[words.Length];
            Action paint = () =>
            {
                int now = get();
                for (int i = 0; i < faces.Length; i++)
                {
                    bool on = i == now;
                    faces[i].Background = !on ? Brushes.Transparent : offFirst && i == 0 ? ToggleOffFill : ToggleOnFill;
                    faces[i].BorderBrush = on && !(offFirst && i == 0) ? ToggleOnRim : Brushes.Transparent;
                    texts[i].Foreground = !on ? UiKit.TextMuted : offFirst && i == 0 ? UiKit.TextPrimary : ToggleOnInk;
                }
            };
            for (int k = 0; k < words.Length; k++)
            {
                int i = k;
                texts[i] = UiFont.Body(new TextBlock { Text = Strings.T(words[i]), FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
                faces[i] = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 2, 7, 2), BorderThickness = new Thickness(1), Child = texts[i] };
                var cell = new Border { Child = faces[i], Padding = new Thickness(i == 0 ? 2 : 0, 2, i == words.Length - 1 ? 2 : 0, 2), Background = Brushes.Transparent };
                cell.MouseLeftButtonUp += (s, e) =>
                {
                    if (get() == i) return;
                    pick(i);
                    paint();
                };
                cells.Children.Add(cell);
            }
            paint(); _modeRefresh.Add(paint);
            var pill = new Border
            {
                CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Background = UiKit.Br(UiKit.FieldBg), BorderBrush = UiKit.StrokeBrush, Cursor = Cursors.Hand, Child = cells
            };
            pill.MouseLeftButtonUp += (s, e) => e.Handled = true;       // nothing behind it hears the click
            return pill;
        }

        // The address to paste into OBS.
        private UIElement StreamAddressRow()
        {
            string address = StreamView.Current?.Address ?? "http://localhost:" + _config.StreamPort + "/";
            var copy = SmallButton(Strings.T("settings.app.copy"), () =>
            {
                try { Clipboard.SetText(address); _status.Text = Strings.F("settings.app.copied", address); } catch { }
            });
            copy.Margin = new Thickness(8, 0, 0, 0); copy.VerticalAlignment = VerticalAlignment.Center;
            var dock = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(copy, Dock.Right);
            dock.Children.Add(copy);
            dock.Children.Add(new TextBlock { Text = address, FontSize = 14, Foreground = UiKit.AccentBrush, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var box = new Border
            {
                Background = UiKit.Br(UiKit.RowBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 5, 5, 5), Margin = new Thickness(0, -4, 0, 10), Child = dock
            };
            Tip.Set(box, Strings.T("settings.stream.addressTip"));
            return box;
        }

        // Whether anything has the address open.
        private UIElement StreamState()
        {
            var lamp = new Border { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 9, 0) };
            var state = new TextBlock { FontSize = DescSize, Foreground = UiKit.TextPrimary, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            bool? lit = null;
            Action paint = () =>
            {
                var s = StreamView.Current;
                bool now = s?.PortTaken != true && s?.Watched == true;
                if (now != lit) { lit = now; lamp.Child = Diode.Create(now); }
                state.Text = s?.PortTaken == true ? Strings.F("settings.stream.portTaken", _config.StreamPort) : Strings.T(now ? "settings.stream.watched" : "settings.stream.waiting");
            };
            paint(); _modeRefresh.Add(paint);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) => paint();
            state.Loaded += (s, e) => timer.Start();
            state.Unloaded += (s, e) => timer.Stop();
            var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 2, 0, 4) };
            DockPanel.SetDock(lamp, Dock.Left);
            row.Children.Add(lamp); row.Children.Add(state);
            return row;
        }
    }
}
