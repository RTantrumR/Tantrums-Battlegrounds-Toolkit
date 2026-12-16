using System;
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
        private static readonly string[] CustomTabKeys = { "settings.custom.fonts", "settings.custom.frames", "settings.custom.icons" };
        private static readonly string[] CustomTabIds = { "fonts", "frames", "typeicons" };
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

            switch (_customTab)
            {
                case 1: BuildFramesTab(stack); break;
                case 2: BuildIconsTab(stack); break;
                default: BuildFontsTab(stack); break;
            }
            ShowPage();
        }

        // A page's own tabs: their names on a line that runs the page's width, the open one gold and
        // underlined where it sits on the line. Unlike the Solo | Duos switch (a pill per choice) it reads
        // as tabs even with a single one (owner, 2026-11-29: a lone pill looked like a button).
        private static UIElement SubTabStrip(string[] labels, int current, Action<int> onPick, bool[] isNew = null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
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
            stack.Children.Add(PanelsPreview());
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

            var sessionHost = SessionPanel.Preview(_config, _store, Dispatcher, out refreshSession);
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
