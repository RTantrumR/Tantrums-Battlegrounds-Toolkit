using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HsbgCardLookup.Localization;

namespace HsbgCardLookup.Ui
{
    // Settings → Customization: one entry in the tab column whose page opens with a strip of its own
    // sub-tabs (owner, 2026-11-29: more is planned there). A sub-tab is an entry in CustomTabs and a
    // builder that fills the page under the strip.
    //
    // Fonts: the toolkit's typeface (Ui\UiFont.cs), with a preview of what it changes right under the
    // choice: a switch and a carousel of this window, and the real in-game panels (lobby types, turn
    // counter, session, sidebar) drawn in the picked face. A click on a font applies it everywhere at
    // once and rebuilds the page in it.
    public partial class SettingsWindow
    {
        // The sub-tabs: their name keys and builders, in strip order; the open one is kept while the
        // window lives, so a rebuild (a font click) stays on it.
        private static readonly string[] CustomTabKeys = { "settings.custom.fonts", "settings.custom.frames", "settings.custom.fills", "settings.custom.icons" };
        private static readonly string[] CustomTabIds = { "fonts", "frames", "fills", "typeicons" };
        private static int CustomTabAt(string id) => Math.Max(0, Array.IndexOf(CustomTabIds, id));
        private int _customTab;
        private string[] _customText;       // each sub-tab's searchable text (SettingsSearch.EnsureIndex)

        // The example controls' own state: they work, but change no setting.
        private bool _sampleSwitch = true;
        private string _sampleChoice = "Icons";

        private void BuildCustomization()
        {
            _currentPage = BuildCustomization;
            // A search that only another sub-tab holds opens that one.
            if (!_indexing && _term.Length > 0 && _customText != null && !HoldsText(_customText[_customTab] ?? "", _term))
                for (int i = 0; i < _customText.Length; i++)
                    if (HoldsText(_customText[i] ?? "", _term)) { _customTab = i; break; }
            var stack = NewPage(Strings.T("settings.custom.title"), sub: true);

            var labels = new string[CustomTabKeys.Length];
            for (int i = 0; i < labels.Length; i++) labels[i] = Strings.T(CustomTabKeys[i]);
            if (!_indexing) MarkTabSeen(CustomTabIds[_customTab]);
            stack.Children.Add(SubTabStrip(labels, _customTab, i => { _customTab = i; BuildCustomization(); }, CustomTabIds.Select(TabNew).ToArray()));

            switch (CustomTabIds[_customTab])
            {
                case "frames": BuildFramesTab(stack); break;
                case "fills": BuildFillsTab(stack); break;
                case "typeicons": BuildIconsTab(stack); break;
                default: BuildFontsTab(stack); break;
            }
            ShowPage();
        }

        // A page's own tabs: their names on a line that runs the page's width, the open one gold and
        // underlined where it sits on the line. Unlike the Solo | Duos switch (a pill per choice) it reads
        // as tabs even with a single one (owner, 2026-11-29: a lone pill looked like a button).
        private static UIElement SubTabStrip(string[] labels, int current, Action<int> onPick, bool[] isNew = null)
        {
            // A second line when the names are too long for one (five tabs in Italian or Spanish).
            var row = new WrapPanel();
            for (int i = 0; i < labels.Length; i++)
            {
                int idx = i;
                bool open = i == current;
                var text = new TextBlock
                {
                    Text = labels[i], FontSize = 14.5, FontWeight = FontWeights.SemiBold,
                    Foreground = open ? UiKit.AccentBrush : UiKit.TextSecondary
                };
                UIElement face = text;
                if (isNew != null && i < isNew.Length && isNew[i])
                {
                    // The nav tabs' gold pill: a tab an update added that the player has not opened yet.
                    var both = new StackPanel { Orientation = Orientation.Horizontal };
                    both.Children.Add(text);
                    both.Children.Add(new Border
                    {
                        Background = UiKit.AccentBrush, CornerRadius = new CornerRadius(7), Padding = new Thickness(6, 1, 6, 1),
                        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0),
                        Child = new TextBlock { Text = Strings.T("settings.notes.new"), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = UiKit.Br(Color.FromRgb(0x14, 0x18, 0x22)) }
                    });
                    face = both;
                }
                var tab = new Border
                {
                    Child = face, Padding = new Thickness(2, 0, 2, 7), Margin = new Thickness(0, 0, 22, -1),
                    BorderThickness = new Thickness(0, 0, 0, 2), Background = Brushes.Transparent,
                    BorderBrush = open ? UiKit.AccentBrush : Brushes.Transparent
                };
                if (!open)
                {
                    tab.Cursor = Cursors.Hand;
                    tab.MouseEnter += (s, e) => text.Foreground = UiKit.TextPrimary;
                    tab.MouseLeave += (s, e) => text.Foreground = UiKit.TextSecondary;
                    tab.MouseLeftButtonUp += (s, e) => { e.Handled = true; onPick(idx); };
                }
                row.Children.Add(tab);
            }
            // The line the tabs stand on, the whole width of the page.
            return new Border
            {
                Child = row, BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(0, 0, 0, 1),
                Margin = new Thickness(0, 0, 0, 14)
            };
        }

        private void BuildFontsTab(StackPanel stack)
        {
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.custom.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });

            foreach (var choice in UiFont.All) stack.Children.Add(FontRow(choice));

            // ── The panels' text colours (Ui\PanelInk.cs): one colour and the rest derived from it, or each tone its own.
            _inkPaints.Clear();
            stack.Children.Add(GroupHeader(Strings.T("settings.custom.panelText")));
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.custom.panelTextIntro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
            });
            stack.Children.Add(InkRow(Strings.T("settings.custom.textColour"), PanelInk.Tone.Bright));
            stack.Children.Add(ToggleRow(Strings.T("settings.custom.textDerive"), _config.PanelTextDerive, v =>
            {
                _config.PanelTextDerive = v;
                PanelInk.Apply(_config);
                Changed();
                BuildCustomization();
            }));
            if (!_config.PanelTextDerive)
            {
                stack.Children.Add(InkRow(Strings.T("settings.custom.toneSecondary"), PanelInk.Tone.Secondary));
                stack.Children.Add(InkRow(Strings.T("settings.custom.toneLabel"), PanelInk.Tone.Label));
                stack.Children.Add(InkRow(Strings.T("settings.custom.toneMuted"), PanelInk.Tone.Muted));
                stack.Children.Add(InkRow(Strings.T("settings.custom.toneLine"), PanelInk.Tone.Line));
            }
            var back = new TextBlock
            {
                Text = Strings.T("settings.custom.backToAuto"), Foreground = UiKit.AccentBrush, FontSize = 14, Cursor = Cursors.Hand,
                Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left
            };
            back.MouseLeftButtonUp += (s, e) =>
            {
                foreach (PanelInk.Tone t in Enum.GetValues(typeof(PanelInk.Tone))) OwnTone(t, "");
                InkChanged(null);
            };
            Action showBack = () => back.Visibility = _config.PanelText + _config.PanelTextSecondary + _config.PanelTextLabel + _config.PanelTextMuted + _config.PanelTextLine != ""
                ? Visibility.Visible : Visibility.Collapsed;
            showBack();
            _inkPaints.Add(w => showBack());
            stack.Children.Add(back);

            stack.Children.Add(GroupHeader(Strings.T("settings.custom.preview")));
            stack.Children.Add(ToggleRow(Strings.T("settings.custom.sampleSwitch"), _sampleSwitch, v => _sampleSwitch = v, () => _sampleSwitch));
            stack.Children.Add(CycleRow(Strings.T("settings.custom.sampleChoice"),
                new[] { "IconsText", "Icons", "Text" },
                new[] { Strings.T("settings.lobbyTribes.styleBoth"), Strings.T("settings.lobbyTribes.styleIcons"), Strings.T("settings.lobbyTribes.styleText") },
                null, () => _sampleChoice, v => _sampleChoice = v));

            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.panels.title"), Foreground = UiKit.TextSecondary, FontSize = 13,
                Margin = new Thickness(0, 10, 0, 4)
            });
            _inkPreview = new Border { Child = PanelsPreview() };
            stack.Children.Add(_inkPreview);
        }

        private Border _inkPreview;     // the Fonts tab's panels picture, drawn again when a text colour changes
        private Action _openInkWheel;   // a test aid (settings snap "inkwheel"): the text colour's wheel, opened
        private readonly System.Collections.Generic.List<Action<ColorWheel>> _inkPaints = new System.Collections.Generic.List<Action<ColorWheel>>();   // each tone row follows a change; the wheel it came from, or null

        // The player's own colour for a tone, "" = none; set first when a value is given.
        private string OwnTone(PanelInk.Tone tone, string set = null)
        {
            switch (tone)
            {
                case PanelInk.Tone.Bright: if (set != null) _config.PanelText = set; return _config.PanelText ?? "";
                case PanelInk.Tone.Secondary: if (set != null) _config.PanelTextSecondary = set; return _config.PanelTextSecondary ?? "";
                case PanelInk.Tone.Label: if (set != null) _config.PanelTextLabel = set; return _config.PanelTextLabel ?? "";
                case PanelInk.Tone.Muted: if (set != null) _config.PanelTextMuted = set; return _config.PanelTextMuted ?? "";
                default: if (set != null) _config.PanelTextLine = set; return _config.PanelTextLine ?? "";
            }
        }

        // A tone was set or let go: the rows, the picture under them and the panels follow.
        private void InkChanged(ColorWheel from)
        {
            bool changed = PanelInk.Apply(_config);
            foreach (var p in _inkPaints) p(from);
            if (changed && _inkPreview != null) _inkPreview.Child = PanelsPreview();
            ChangedLive();
        }

        // A tone's row: its name, a swatch of the colour on show that opens the colour wheel under the row, and a reset
        // beside it while the colour is the player's own.
        private UIElement InkRow(string label, PanelInk.Tone tone)
        {
            var column = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
            var row = new DockPanel { LastChildFill = true };
            var hex = new TextBlock { FontSize = 12, FontFamily = new FontFamily("Consolas"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var swatch = new Border
            {
                Width = ControlW, Height = 26, CornerRadius = new CornerRadius(6), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand, Child = hex
            };
            var reset = SmallButton(Strings.T("settings.custom.toneReset"), () => { OwnTone(tone, ""); InkChanged(null); });
            reset.Padding = new Thickness(12, 3, 12, 3); reset.VerticalAlignment = VerticalAlignment.Center;      // the swatch's height
            ColorWheel wheel = null;
            // The tone's words on the panels' own ground, or its line there.
            var word = new TextBlock { Text = label, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(12, 0, 12, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var sample = new Border { Child = word, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), SnapsToDevicePixels = true };
            Action paint = () =>
            {
                var c = PanelInk.Current(tone);
                reset.Visibility = OwnTone(tone).Length > 0 ? Visibility.Visible : Visibility.Hidden;
                word.Foreground = tone == PanelInk.Tone.Line ? PanelInk.Shown.Bright : UiKit.Br(c);
                sample.BorderBrush = PanelInk.Shown.Line;
                sample.Background = PanelInk.Shown.Background(UiKit.Br(Color.FromArgb(0xDC, 0x0A, 0x0D, 0x14)));
                swatch.Background = UiKit.Br(c);
                hex.Text = ColorWheel.Hex(c);
                hex.Foreground = c.R * 0.3 + c.G * 0.59 + c.B * 0.11 > 140 ? Brushes.Black : Brushes.White;
            };
            paint();
            _inkPaints.Add(from => { paint(); if (wheel != null && wheel != from) wheel.Set(PanelInk.Current(tone)); });
            DockPanel.SetDock(swatch, Dock.Right);
            row.Children.Add(swatch);
            DockPanel.SetDock(reset, Dock.Right);
            row.Children.Add(reset);
            row.Children.Add(new TextBlock { Text = label, Foreground = UiKit.TextPrimary, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) });
            column.Children.Add(row);

            var host = new Border { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 14) };
            Action toggle = null;
            swatch.MouseLeftButtonUp += (s, e) => { e.Handled = true; toggle(); };
            if (tone == PanelInk.Tone.Bright) _openInkWheel = () => toggle();
            toggle = () =>
            {
                if (host.Child == null)
                {
                    wheel = new ColorWheel(PanelInk.Current(tone), sample);
                    wheel.Picked += c => { OwnTone(tone, ColorWheel.Hex(c)); InkChanged(wheel); };
                    host.Child = wheel;
                }
                host.Visibility = host.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            };
            column.Children.Add(host);
            return column;
        }

        // The panel fills (Ui\PanelFill.cs): a tile for each, how much of it shows, and the real panels wearing it.
        private void BuildFillsTab(StackPanel stack)
        {
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.fills.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
            });
            var preview = new Border { Child = FillsPicture() };
            bool waiting = false;
            Action redraw = () =>
            {
                PanelFill.Apply(_config);
                PanelInk.Apply(_config);
                // Once for all the steps a slider made meanwhile: the drag stays smooth.
                if (waiting) return;
                waiting = true;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() => { waiting = false; preview.Child = FillsPicture(); }));
            };
            stack.Children.Add(StayInView(preview));
            stack.Children.Add(GroupHeader(Strings.T("settings.fills.header"), first: true));
            var tiles = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(-4, 4, -4, 0) };
            foreach (string id in PanelFill.Names) tiles.Children.Add(FillTile(id, redraw));

            var strength = SliderRow(Strings.T("settings.fills.strength"), (PanelFill.MaxStrength - PanelFill.MinStrength) / 5,
                () => (Math.Max(PanelFill.MinStrength, Math.Min(PanelFill.MaxStrength, _config.PanelFillStrength)) - PanelFill.MinStrength) / 5,
                v => { _config.PanelFillStrength = PanelFill.MinStrength + v * 5; redraw(); },
                v => (PanelFill.MinStrength + v * 5) + "%", v => Strings.T("settings.fills.changed"), () => _config.PanelFill != "None");
            stack.Children.Add(strength);      // over the fills: under them it sat below the fold
            stack.Children.Add(SliderRow(Strings.T("settings.odds.backTransparency"), 50,
                () => Clamp(_config.PanelBackTransparency, 0, 100) / 2, v => { _config.PanelBackTransparency = v * 2; redraw(); },
                v => v * 2 + "%", v => Strings.T("settings.fills.backChanged"), null));
            stack.Children.Add(FillBoxes(redraw));
            stack.Children.Add(tiles);
        }

        // All seven panels over a shop phase, small enough to stay in view: a click on this page shows here at once, in a
        // match or not. As they stand in a match: the types over the session, the sidebar, and the row of the turn counter
        // and the Timewarp marker on the quick search bar, with the APM panel under it. Without frames: the grounds are what counts.
        private UIElement FillsPicture()
        {
            const double pad = 14, colA = 255, colB = 262, barW = 278, rowH = 50, W = pad * 4 + colA + colB + barW, H = 338;
            double k = SettingsDemos.StageW / W;
            var game = new Canvas { Width = W, Height = H, RenderTransform = new ScaleTransform(k, k), IsHitTestVisible = false };
            Action<FrameworkElement, double, double> put = (el, x, y) => { el.Margin = new Thickness(0); Canvas.SetLeft(el, x); Canvas.SetTop(el, y); game.Children.Add(el); };
            Action<FrameworkElement> plain = el =>
            {
                if (el is Border own) PanelFrame.SetDesign(own, "None");
                foreach (var inner in (el as Panel)?.Children.OfType<Border>() ?? Enumerable.Empty<Border>()) PanelFrame.SetDesign(inner, "None");
            };
            Func<FrameworkElement, Border> boxOf = host => host as Border ?? (host as Panel)?.Children.OfType<Border>().FirstOrDefault();
            try
            {
                var back = new Image { Width = W, Height = W * 9 / 16, Stretch = Stretch.Fill };
                string path = Data.CardStore.ArrangeBackdropPath();
                if (path != null) back.Source = ImageCache.Load(path, (int)W);
                put(back, 0, -60);

                Action refresh;
                var types = LobbyTribesPanel.Preview(_config, out refresh);
                plain(types);
                if (boxOf(types) != null) { boxOf(types).MinWidth = colA; boxOf(types).CornerRadius = new CornerRadius(7, 7, 0, 0); }
                put(types, pad, pad);
                types.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                FrameworkElement row;
                var session = SessionPanel.SampleBox(_config, _store, Dispatcher, 1, out row);
                session.MinWidth = colA; session.CornerRadius = new CornerRadius(0, 0, 7, 7);
                put(session, pad, pad + types.DesiredSize.Height - 1);

                var seat = new Canvas { Width = 1920, Height = 1080 };
                var side = new MmrSidePanel(seat) { NameMode = _config.PanelNameMode, ShowDeltas = false, ShowTribes = false };
                side.Place(0, 0, colB / 1920);
                PanelFrame.Plain(side.DockRoot);      // the live panel itself: as the samples beside it
                put(seat, pad * 2 + colA, pad);
                seat.Measure(new Size(1920, 1080)); seat.Arrange(new Rect(0, 0, 1920, 1080));
                side.SetStandings(MmrSidePanel.SampleRows(false));

                double right = pad * 3 + colA + colB;
                var turn = SettingsDemos.TurnCounter();
                plain(turn);
                var turnBox = boxOf(turn);
                if (turnBox != null) { turnBox.Width = barW / 2; turnBox.Height = rowH; turnBox.CornerRadius = new CornerRadius(7, 0, 0, 0); }
                var words = turnBox?.Child as TextBlock ?? (turnBox?.Child as Panel)?.Children.OfType<TextBlock>().FirstOrDefault();
                if (words != null) { words.HorizontalAlignment = HorizontalAlignment.Center; words.VerticalAlignment = VerticalAlignment.Center; words.FontSize = 22; }
                put(turn, right, pad);
                Game.TimewarpPool minor, major;
                Game.TimewarpWatcher.SamplePools(_store, out minor, out major);
                var marker = TimewarpPanel.SampleOnBar(Dispatcher, minor, major, 1, barW / 2 + 1);
                marker.Height = rowH;
                plain(marker);
                put(marker, right + barW / 2 - 1, pad);
                var bar = CardBarPanel.SampleBox(_config, _store, Dispatcher, new[] { "Beast", "Dragon", "Mech", "Murloc", "Undead" }, 0, null, 1, 0, null, true);
                plain(bar);
                put(bar, right, pad + rowH - 1);
                var apm = ApmPanel.Preview(_config, out refresh);
                plain(apm);
                apm.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                put(apm, right + barW - apm.DesiredSize.Width, pad + rowH + 127 + 10);
            }
            catch { }
            var stage = SettingsDemos.Stage(new Canvas { Width = SettingsDemos.StageW, Height = Math.Round(H * k), ClipToBounds = true, Children = { game } });
            stage.Margin = new Thickness(0);
            return stage;
        }

        // The patch notes' picture of the fills: the lobby types on the Session Recap, joined, once in Starry void and once
        // in Warm planks, over a shop phase. The fills at full strength and not see-through at all, whatever the player has
        // set (owner, 2026-12-22); the text in the colours the panels have now.
        private FrameworkElement FillLooks()
        {
            const double pad = 16;
            var game = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
            var back = new Image { Stretch = Stretch.UniformToFill };
            string path = Data.CardStore.ArrangeBackdropPath();
            if (path != null) back.Source = ImageCache.Load(path, 960);
            game.Children.Add(back);
            var full = new Config.PluginConfig { PanelFillStrength = PanelFill.MaxStrength };
            string[] ids = { "void", "fireFestival" };
            var groups = new List<Tuple<FrameworkElement, Border, Border>>();
            double wide = 0;
            foreach (string id in ids)
            {
                var fill = PanelFill.All.First(f => f.Id == id);
                Action refresh;
                var types = LobbyTribesPanel.Preview(_config, out refresh);
                var typesBox = types as Border ?? (types as Panel)?.Children.OfType<Border>().FirstOrDefault();
                FrameworkElement row;
                var session = SessionPanel.SampleBox(_config, _store, Dispatcher, 1, out row);
                foreach (var box in new[] { typesBox, session })
                {
                    if (box == null) continue;
                    PanelFrame.Plain(box);
                    box.Background = PanelFill.Sample(fill, full, 1, true);
                    box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    wide = Math.Max(wide, box.DesiredSize.Width);
                }
                if (typesBox != null) typesBox.CornerRadius = new CornerRadius(7, 7, 0, 0);
                session.CornerRadius = new CornerRadius(0, 0, 7, 7);
                types.Margin = new Thickness(0);
                groups.Add(Tuple.Create(types, typesBox, session));
            }
            double tall = 0;
            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                if (g.Item2 != null) g.Item2.MinWidth = wide;
                g.Item3.MinWidth = wide;
                double x = pad + i * (wide + pad);
                Canvas.SetLeft(g.Item1, x); Canvas.SetTop(g.Item1, pad);
                game.Children.Add(g.Item1);
                g.Item1.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(g.Item3, x); Canvas.SetTop(g.Item3, pad + g.Item1.DesiredSize.Height - 1);
                game.Children.Add(g.Item3);
                g.Item3.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                tall = Math.Max(tall, g.Item1.DesiredSize.Height - 1 + g.Item3.DesiredSize.Height);
            }
            // Drawn at the panels' own size, then fitted to the page's width.
            double W = pad + groups.Count * (wide + pad), H = Math.Ceiling(tall + 2 * pad), k = SettingsDemos.StageW / W;
            game.Width = back.Width = W; game.Height = back.Height = H;
            game.LayoutTransform = new ScaleTransform(k, k);
            var stage = SettingsDemos.Stage(game);
            stage.Margin = new Thickness(0);
            return stage;
        }

        // The patch notes' picture of the text colours: the Session Recap twice, each in a colour of its own with the other
        // tones following from it, on the panels' plain ground whatever fill or colour the player has.
        private FrameworkElement TextColourLooks()
        {
            const double pad = 16;
            var game = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
            var back = new Image { Stretch = Stretch.UniformToFill };
            string path = Data.CardStore.ArrangeBackdropPath();
            if (path != null) back.Source = ImageCache.Load(path, 960);
            game.Children.Add(back);
            var from = PanelInk.For("session");
            double x = pad, tall = 0;
            foreach (var colour in new[] { Color.FromRgb(0xFA, 0xB6, 0x00), Color.FromRgb(0x00, 0xFF, 0xE6) })
            {
                FrameworkElement row;
                var box = SessionPanel.SampleBox(_config, _store, Dispatcher, 1, out row);
                PanelFrame.Plain(box);
                box.Background = UiKit.Br(PanelFill.Glass);
                var tones = PanelInk.Tones(colour, PanelFill.Glass).Select(c => (Brush)UiKit.Br(c)).ToArray();
                var swap = new Dictionary<Brush, Brush> { { from.Bright, tones[0] }, { from.Secondary, tones[1] }, { from.Label, tones[2] }, { from.Muted, tones[3] }, { from.Line, tones[4] } };
                Recolour(box, swap);
                Canvas.SetLeft(box, x); Canvas.SetTop(box, pad);
                game.Children.Add(box);
                box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                x += box.DesiredSize.Width + pad;
                tall = Math.Max(tall, box.DesiredSize.Height);
            }
            double W = x, H = Math.Ceiling(tall + 2 * pad), k = SettingsDemos.StageW / W;
            game.Width = back.Width = W; game.Height = back.Height = H;
            game.LayoutTransform = new ScaleTransform(k, k);
            var stage = SettingsDemos.Stage(game);
            stage.Margin = new Thickness(0);
            return stage;
        }

        // Every text, line and edge under an element that is drawn with one of those brushes takes the other.
        private static void Recolour(DependencyObject el, Dictionary<Brush, Brush> swap)
        {
            Brush to;
            var text = el as TextBlock;
            if (text != null && text.Foreground != null && swap.TryGetValue(text.Foreground, out to)) text.Foreground = to;
            var shape = el as System.Windows.Shapes.Shape;
            if (shape != null)
            {
                if (shape.Fill != null && swap.TryGetValue(shape.Fill, out to)) shape.Fill = to;
                if (shape.Stroke != null && swap.TryGetValue(shape.Stroke, out to)) shape.Stroke = to;
            }
            var border = el as Border;
            if (border != null && border.BorderBrush != null && swap.TryGetValue(border.BorderBrush, out to)) border.BorderBrush = to;
            foreach (var child in LogicalTreeHelper.GetChildren(el).OfType<DependencyObject>()) Recolour(child, swap);
        }

        // Keeps a part of the page at the top of the window while the rest scrolls on under it.
        private FrameworkElement StayInView(FrameworkElement part)
        {
            var move = new TranslateTransform();
            var host = new Border { Child = part, Padding = new Thickness(0, 6, 0, 8), Margin = new Thickness(0, 0, 0, 4), Background = _panel.Background, RenderTransform = move };
            Panel.SetZIndex(host, 10);
            ScrollViewer view = null;
            host.Loaded += (s, e) =>
            {
                if (view != null) return;
                DependencyObject up = host;
                while (up != null && !(up is ScrollViewer)) up = VisualTreeHelper.GetParent(up);
                view = up as ScrollViewer;
                if (view == null) return;
                Action keep = () =>
                {
                    try { double y = host.TranslatePoint(new Point(), view).Y - move.Y; move.Y = y < 0 ? -y : 0; } catch { }
                };
                view.ScrollChanged += (s2, e2) => keep();
                keep();
            };
            return host;
        }

        // Which panels wear the fill: a chip each, gold-edged = it does.
        private UIElement FillBoxes(Action redraw)
        {
            var names = new Dictionary<string, string>
            {
                { "sidebar", "settings.fills.sidebar" }, { "tribes", "settings.mmr.types" }, { "turn", "settings.general.turnCounter" }, { "session", "settings.session.header" },
                { "apm", "apm.now" }, { "timewarp", "settings.timewarp.title" }, { "cards", "settings.cardBar.title" },
            };
            var column = new StackPanel { Margin = new Thickness(0, 2, 0, 4) };
            column.Children.Add(new TextBlock { Text = Strings.T("settings.fills.boxes"), Foreground = UiKit.TextPrimary, FontSize = 15, Margin = new Thickness(0, 0, 0, 7) });
            var chips = new WrapPanel();
            foreach (string id in PanelFill.Boxes)
            {
                string box = id;
                bool on = Array.IndexOf((_config.PanelFillOff ?? "").Split(','), box) < 0;
                var text = new TextBlock { Text = Strings.T(names[box]), FontSize = 13.5, FontWeight = FontWeights.SemiBold };
                var chip = new Border
                {
                    Child = text, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(8), Padding = new Thickness(11, 4, 11, 5),
                    Margin = new Thickness(0, 0, 6, 6), Background = UiKit.Br(UiKit.RowBg), Cursor = Cursors.Hand
                };
                // Picked as a fill's tile is: gold edge and words, the ground left dark.
                Action dress = () => { chip.BorderBrush = on ? UiKit.AccentBrush : UiKit.StrokeBrush; text.Foreground = on ? UiKit.AccentBrush : UiKit.TextMuted; };
                dress();
                chip.MouseLeftButtonUp += (s, e) =>
                {
                    on = !on;
                    dress();
                    // Read again on each click, in the boxes' own order.
                    var off = (_config.PanelFillOff ?? "").Split(',').Where(b => b != box).ToList();
                    if (!on) off.Add(box);
                    _config.PanelFillOff = string.Join(",", PanelFill.Boxes.Where(off.Contains));
                    _status.Text = Strings.T("settings.fills.changed");
                    redraw();
                    Changed();
                };
                chips.Children.Add(chip);
            }
            column.Children.Add(chips);
            Action paint = () => { bool any = _config.PanelFill != "None"; column.Opacity = any ? 1 : 0.45; column.IsEnabled = any; };
            paint();
            _modeRefresh.Add(paint);
            return column;
        }

        // A fill's tile: a little box wearing it with sample text in its colours, and its name under it.
        private UIElement FillTile(string id, Action redraw)
        {
            var column = new StackPanel();
            var fill = PanelFill.All.FirstOrDefault(f => f.Id == id);
            Color text = PanelFill.TextOn(fill, _config);
            var sample = new Border
            {
                Height = 44, Margin = new Thickness(10, 10, 10, 6), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
                BorderBrush = UiKit.Br(PanelInk.DefaultLine),
                Background = fill == null ? UiKit.Br(Color.FromArgb(0xDC, 0x0A, 0x0D, 0x14)) : PanelFill.Sample(fill, _config, 0.7),
                Child = new TextBlock { Text = "6521 → 6612", Foreground = UiKit.Br(text), FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            column.Children.Add(sample);
            var label = new TextBlock
            {
                Text = Strings.T("settings.fills." + id), FontSize = 13, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(4, 0, 4, 8), TextTrimming = TextTrimming.CharacterEllipsis
            };
            column.Children.Add(label);
            var tile = new Border
            {
                Child = column, Margin = new Thickness(4), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1.5),
                Background = UiKit.Br(UiKit.RowBg), Cursor = Cursors.Hand
            };
            int drawn = _config.PanelFillStrength;
            Action repaint = () =>
            {
                bool picked = (PanelFill.IsName(_config.PanelFill) ? _config.PanelFill : "None") == id;
                tile.BorderBrush = picked ? UiKit.AccentBrush : UiKit.StrokeBrush;
                label.Foreground = picked ? UiKit.AccentBrush : UiKit.TextSecondary;
                if (fill != null && drawn != _config.PanelFillStrength) { drawn = _config.PanelFillStrength; sample.Background = PanelFill.Sample(fill, _config, 0.7); }      // read again from its file
            };
            repaint();
            _modeRefresh.Add(repaint);
            tile.MouseLeftButtonUp += (s, e) =>
            {
                _config.PanelFill = id;
                _status.Text = Strings.T("settings.fills.changed");
                redraw();
                Changed();
            };
            return tile;
        }

        // The minion type icons, wherever the toolkit draws them: the two looks, each with every icon it has in the round
        // form the panels show them in. A click picks one.
        private void BuildIconsTab(StackPanel stack)
        {
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.typeIcons.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });
            stack.Children.Add(GroupHeader(Strings.T("settings.typeIcons.header"), first: true));
            foreach (string look in TribeIcons.Looks) stack.Children.Add(IconsRow(look));
        }

        private UIElement IconsRow(string look)
        {
            var check = new TextBlock
            {
                Text = "✓", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = UiKit.AccentBrush,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 2, 0)
            };
            var name = new TextBlock { Text = Strings.T("settings.typeIcons." + look), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var head = new DockPanel { Height = 24, Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(check, Dock.Right);
            head.Children.Add(check);
            head.Children.Add(name);
            var column = new StackPanel();
            column.Children.Add(head);
            if (!_indexing) column.Children.Add(IconLine(look, 29, 2));

            var row = new Border
            {
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 7, 10, 10), Margin = new Thickness(0, 0, 0, 8),
                Child = column, Cursor = Cursors.Hand
            };
            Action repaint = () =>
            {
                bool on = (_config.TypeIcons == "Book" ? "Book" : "Art") == look;
                row.BorderBrush = on ? UiKit.AccentBrush : UiKit.StrokeBrush;
                row.Background = on ? UiKit.Br(UiKit.PanelActive) : UiKit.Br(UiKit.RowBg);
                name.Foreground = on ? UiKit.TextPrimary : UiKit.TextSecondary;
                check.Visibility = on ? Visibility.Visible : Visibility.Hidden;
            };
            repaint();
            _modeRefresh.Add(repaint);
            row.MouseLeftButtonUp += (s, e) =>
            {
                if (_config.TypeIcons == look) return;
                _config.TypeIcons = look;
                _status.Text = Strings.T("settings.typeIcons.changed");
                Changed();
            };
            return row;
        }

        // Every type icon of a look in one line, as round as the panels draw them.
        internal static FrameworkElement IconLine(string look, double size, double gap)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
            foreach (string type in new[] { "Aberration", "Beast", "Demon", "Dragon", "Elemental", "Mech", "Murloc", "Naga", "Pirate", "Quilboar", "Undead", "All", "Neutral" })
                line.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = size, Height = size, Margin = new Thickness(0, 0, gap * 2, 0),
                    Fill = TribeIcons.BrushFor(type, look), Stroke = TribeIcons.Ring, StrokeThickness = Math.Max(1, size / 30)
                });
            RenderOptions.SetBitmapScalingMode(line, BitmapScalingMode.HighQuality);
            return line;
        }

        // One font: its name in its heading face, a line of the toolkit's own words in its text face;
        // the chosen one is ringed gold with a check, like a language.
        private UIElement FontRow(UiFont.Choice choice)
        {
            var dock = new DockPanel { LastChildFill = true };
            var check = new TextBlock
            {
                Text = "✓", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = UiKit.AccentBrush,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 2, 0)
            };
            DockPanel.SetDock(check, Dock.Right);
            dock.Children.Add(check);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Text = choice.Name, Foreground = UiKit.TextPrimary, FontSize = 17 };
            var sample = new TextBlock
            {
                Text = Strings.T("session.title") + "  ·  " + Strings.F("turnCounter.text", 7) + "  ·  8 421",
                Foreground = UiKit.TextSecondary, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis
            };
            if (choice.Head != null) name.FontFamily = choice.Head;
            else name.FontFamily = SystemFonts.MessageFontFamily;
            sample.FontFamily = choice.Body ?? SystemFonts.MessageFontFamily;
            text.Children.Add(name);
            if (choice.Body == null)
                text.Children.Add(new TextBlock { Text = Strings.T("settings.custom.systemFont"), Foreground = UiKit.TextMuted, FontSize = 11.5, FontFamily = SystemFonts.MessageFontFamily });
            text.Children.Add(sample);
            dock.Children.Add(text);

            var row = new Border
            {
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 7, 10, 7), Margin = new Thickness(0, 0, 0, 6),
                Child = dock, Cursor = Cursors.Hand
            };
            bool on = UiFont.Current == choice;
            row.BorderBrush = on ? UiKit.AccentBrush : UiKit.StrokeBrush;
            row.Background = on ? UiKit.Br(UiKit.PanelActive) : UiKit.Br(UiKit.RowBg);
            check.Visibility = on ? Visibility.Visible : Visibility.Hidden;
            row.MouseLeftButtonUp += (s, e) =>
            {
                if (UiFont.Current == choice) return;
                _config.FontChoice = choice.Id;
                UiFont.Apply(this);
                Changed();   // saves it and puts it on the in-game panels
                // Everything on the page was measured and its headings set in the old face: build it
                // again (ShowPage rebuilds the title bar and the tabs too).
                Dispatcher.BeginInvoke(new Action(BuildCustomization));
            };
            return row;
        }

        // The in-game panels at the size they have over a 1080-high game, in the window's face (which is
        // the one they get in game): the lobby types with the turn counter joined on their right and the
        // session joined under them, as a player assembles them, then the sidebar on its own. Joined for
        // real (shared width, squared corners), so a frame shows here what it does at a seam.
        private UIElement PanelsPreview()
        {
            double room = PanelFrame.OutsetOf(_config.PanelFrame);      // what the chosen frame reaches past a box
            var all = new StackPanel { Margin = new Thickness(12) };
            // The joined boxes, laid out at their own size on a canvas (short of room, WPF would cut them at their edges,
            // frames and all) and drawn smaller when they and the frame are wider than the picture.
            var group = new StackPanel();
            var seat = new Canvas();
            seat.Children.Add(group);
            all.Children.Add(seat);

            var top = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            Action refreshTypes, refreshSession;
            var typesHost = LobbyTribesPanel.Preview(_config, out refreshTypes);
            typesHost.Margin = new Thickness(0);
            typesHost.VerticalAlignment = VerticalAlignment.Top;
            top.Children.Add(typesHost);
            var turnHost = SettingsDemos.TurnCounter();
            turnHost.Margin = new Thickness(0);
            turnHost.VerticalAlignment = VerticalAlignment.Top;
            top.Children.Add(turnHost);
            group.Children.Add(top);

            var sessionHost = SessionPanel.Preview(_config, _store, Dispatcher, out refreshSession, true);
            sessionHost.HorizontalAlignment = HorizontalAlignment.Left;
            sessionHost.Margin = new Thickness(0);
            group.Children.Add(sessionHost);

            // Each picture is its framed box, or a holder with that box in it (the session keeps room for all its rows).
            Func<FrameworkElement, Border> boxOf = host => host as Border ?? (host as Panel)?.Children.OfType<Border>().FirstOrDefault();
            Border types = boxOf(typesHost), turn = boxOf(turnHost), session = boxOf(sessionHost);
            if (types == null || turn == null || session == null) return SettingsDemos.Stage(all);
            session.HorizontalAlignment = HorizontalAlignment.Left;

            // What PanelDock does for joined boxes in a match: stacked boxes take the wider one's width,
            // corners on a seam are squared. (A frame finds its neighbours by itself.)
            Action<Border, bool, bool, bool, bool> square = (box, tl, tr, br, bl) =>
            {
                var want = new CornerRadius(tl ? 0 : 7, tr ? 0 : 7, br ? 0 : 7, bl ? 0 : 7);
                if (box.CornerRadius != want) box.CornerRadius = want;
            };
            double shown = 0; seat.Height = 0;
            all.LayoutUpdated += (s, e) =>
            {
                double tw = types.ActualWidth, th = types.ActualHeight, uh = turn.ActualHeight, sw = session.ActualWidth;
                if (tw < 4 || th < 4 || uh < 4 || sw < 4) return;
                double wide = Math.Ceiling(Math.Max(tw, sw));
                if (Math.Abs(tw - sw) > 0.5)
                {
                    if (types.MinWidth != wide) types.MinWidth = wide;
                    if (session.MinWidth != wide) session.MinWidth = wide;
                    return;                                             // laid out again at the shared width
                }
                square(types, false, true, true, true);
                square(turn, true, false, false, uh <= th + 1.5);
                square(session, true, true, false, false);
                double w = group.ActualWidth + 2 * room, h = group.ActualHeight + 2 * room + 8, k = Math.Min(1, (SettingsDemos.StageW - 24) / w);
                if (Math.Abs(seat.Height - h * k) < 0.5 && Math.Abs(shown - k) < 0.001) return;
                shown = k; seat.Height = h * k;
                group.RenderTransform = new MatrixTransform(k, 0, 0, k, room * k, room * k);
            };

            var sidebar = new MmrPanelPreview(_config, SettingsDemos.StageW - 24, 230);
            all.Children.Add(sidebar.Root);

            return SettingsDemos.Stage(all);
        }
    }
}
