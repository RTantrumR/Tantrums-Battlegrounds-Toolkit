using System;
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
        private static readonly string[] CustomTabKeys = { "settings.custom.fonts", "settings.custom.frames" };
        private int _customTab;

        // The example controls' own state: they work, but change no setting.
        private bool _sampleSwitch = true;
        private string _sampleChoice = "Icons";

        private void BuildCustomization()
        {
            _currentPage = BuildCustomization;
            var stack = NewPage(Strings.T("settings.custom.title"), sub: true);

            var labels = new string[CustomTabKeys.Length];
            for (int i = 0; i < labels.Length; i++) labels[i] = Strings.T(CustomTabKeys[i]);
            stack.Children.Add(SubTabStrip(labels, _customTab, i => { _customTab = i; BuildCustomization(); }));

            switch (_customTab)
            {
                case 1: BuildFramesTab(stack); break;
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
        // the one they get in game): the lobby types and the turn counter side by side, the session under
        // them, then the sidebar.
        private UIElement PanelsPreview()
        {
            var all = new StackPanel { Margin = new Thickness(12) };

            var top = new WrapPanel();
            Action refreshTypes, refreshSession;
            var types = LobbyTribesPanel.Preview(_config, out refreshTypes);
            types.Margin = new Thickness(0, 0, 10, 8);
            top.Children.Add(types);
            var turn = SettingsDemos.TurnCounter();
            turn.VerticalAlignment = VerticalAlignment.Top;
            top.Children.Add(turn);
            all.Children.Add(top);

            var session = SessionPanel.Preview(_config, _store, Dispatcher, out refreshSession);
            session.HorizontalAlignment = HorizontalAlignment.Left;
            session.Margin = new Thickness(0, 0, 0, 8);
            all.Children.Add(session);

            var sidebar = new MmrPanelPreview(_config, SettingsDemos.StageW - 24, 230);
            all.Children.Add(sidebar.Root);

            return SettingsDemos.Stage(all);
        }
    }
}
