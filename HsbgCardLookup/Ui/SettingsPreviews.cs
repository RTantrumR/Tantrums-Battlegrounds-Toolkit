using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using HsbgCardLookup.Config;
using HsbgCardLookup.Localization;

namespace HsbgCardLookup.Ui
{
    // Settings pages added for 1.2.1 (owner, 2026-12-02):
    //   Overlay HUDs: one tab for Trinkets, Anomaly and Dark Gifts, each a sub-tab with its own switch.
    //   Session panel: its own tab (it was a group on In-match panels), with the final board on hover.
    //   Card previews: a group on In-match panels for the Timewarped Thief and Tier 7 previews, with their
    //   pictures and the two settings they share (hover delay, card spacing).
    public partial class SettingsWindow
    {
        // A page's group: its title and sub-tab strip, put above the page's own line by the next NewPage.
        private Tuple<string, UIElement> _group;

        private static readonly string[] HudTabKeys = { "settings.trinkets.title", "settings.anomaly.title", "settings.darkGifts.title", "settings.deity.title" };
        private int _hudTab;
        private string[] _hudText;          // each sub-tab's searchable text (SettingsSearch.EnsureIndex)

        private void BuildHuds()
        {
            // A search term the open sub-tab lacks: open the first one that has it.
            if (!_indexing && _term.Length > 0 && _hudText != null && !HoldsText(_hudText[_hudTab] ?? "", _term))
                for (int i = 0; i < _hudText.Length; i++)
                    if (HoldsText(_hudText[i] ?? "", _term)) { _hudTab = i; break; }
            switch (_hudTab)
            {
                case 1: BuildAnomaly(); break;
                case 2: BuildDarkGifts(); break;
                case 3: BuildDeity(); break;
                default: BuildTrinkets(); break;
            }
        }

        // The Timewarp box: what the next Timewarped Tavern can offer (Game\TimewarpWatcher.cs, Ui\TimewarpPanel.cs).
        // A sub-tab of In-match panels (owner, 2026-12-04).
        private void BuildTimewarp() { _panelsTab = 3; BuildPanels(); }

        private void AddTimewarpRows(StackPanel stack)
        {
            stack.Children.Add(ToggleRow(Strings.T("settings.timewarp.title"), _config.ShowTimewarpPanel, v =>
            {
                _config.ShowTimewarpPanel = v;
                _status.Text = v ? Strings.T("settings.timewarp.on") : Strings.T("settings.timewarp.off");
                Changed();
            }));
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.timewarp.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });
            var autoOpen = ToggleRow(Strings.T("settings.timewarp.autoOpen"), _config.TimewarpAutoOpen, v =>
            {
                _config.TimewarpAutoOpen = v;
                _status.Text = v ? Strings.T("settings.timewarp.autoOpenOn") : Strings.T("settings.timewarp.autoOpenOff");
                Changed();
            });
            FollowPart(autoOpen, () => _config.ShowTimewarpPanel);
            stack.Children.Add(autoOpen);
            var countdown = ToggleRow(Strings.T("settings.timewarp.countdown"), _config.TimewarpCountdown, v =>
            {
                _config.TimewarpCountdown = v;
                _status.Text = v ? Strings.T("settings.timewarp.countdownOn") : Strings.T("settings.timewarp.countdownOff");
                Changed();
            });
            FollowPart(countdown, () => _config.ShowTimewarpPanel);
            ((FrameworkElement)countdown).Margin = new Thickness(0, 0, 0, 10);
            stack.Children.Add(countdown);
            // The picture comes after the box's switches: a row under a picture is the one that gets missed (owner, 2026-12-11).
            if (!_indexing) { try { stack.Children.Add(SettingsDemos.TimewarpBox(_config, _store)); } catch { } }
            stack.Children.Add(GroupHeader(Strings.T("settings.timewarp.giftHeader")));
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.timewarp.giftText"),
                Foreground = UiKit.TextHint, FontSize = DescSize, Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });
            if (!_indexing) { try { stack.Children.Add(SettingsDemos.TimewarpGift(_config, _store)); } catch { } }
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.timewarp.footer"),
                Foreground = UiKit.TextHint, FontSize = SubSize, Margin = new Thickness(0, 8, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
        }

        // The APM box (Ui\ApmPanel.cs), its own sub-tab of In-match panels: its switch, and one for each row in it.
        private void BuildApm() { _panelsTab = 4; BuildPanels(); }
        private void AddApmRows(StackPanel stack)
        {
            stack.Children.Add(ToggleRow(Strings.T("settings.apm.label"), _config.ShowApmPanel, v =>
            {
                _config.ShowApmPanel = v;
                _status.Text = Strings.T(v ? "settings.apm.on" : "settings.apm.off");
                Changed();
            }));
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.apm.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });
            Action<string, bool, Action<bool>> row = (key, on, set) =>
            {
                var toggle = ToggleRow(Strings.T(key), on, v =>
                {
                    set(v);
                    _status.Text = Strings.F(v ? "settings.apm.rowOn" : "settings.apm.rowOff", Strings.T(key));
                    Changed();
                });
                FollowPart(toggle, () => _config.ShowApmPanel);
                stack.Children.Add(toggle);
            };
            row("apm.now", _config.ApmNow, v => _config.ApmNow = v);
            row("apm.turn", _config.ApmTurn, v => _config.ApmTurn = v);
            row("apm.match", _config.ApmMatch, v => _config.ApmMatch = v);
            row("apm.highest", _config.ApmHighest, v => _config.ApmHighest = v);
            if (_indexing) return;
            Action redraw;
            stack.Children.Add(SettingsDemos.Apm(_config, out redraw));
            _modeRefresh.Add(redraw);
        }

        // The quick card bar (Ui\CardBarPanel.cs): the top of the Card search page, the F3 search's other half (when it
        // was made, five sub-tabs did not fit In-match panels' strip, which had one line).
        private void BuildCardBar() { BuildCardSearch(); }

        private void AddCardBarRows(StackPanel stack)
        {
            if (!_indexing) MarkTabSeen("cardbar");
            var on = ToggleRow(Strings.T("settings.cardBar.title"), _config.ShowCardBar, v =>
            {
                _config.ShowCardBar = v;
                _status.Text = v ? Strings.T("settings.cardBar.on") : Strings.T("settings.cardBar.off");
                Changed();
            });
            stack.Children.Add(on);
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.cardBar.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });
            if (!_indexing) { try { stack.Children.Add(SettingsDemos.CardBar(_config, _store)); } catch { } }
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.cardBar.typing"),
                Foreground = UiKit.TextHint, FontSize = DescSize, Margin = new Thickness(0, 10, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.cardBar.footer"),
                Foreground = UiKit.TextHint, FontSize = SubSize, Margin = new Thickness(0, 8, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
        }

        // The fight odds box (Game\FightOdds.cs, Ui\FightOddsBox.cs): a sub-tab of In-match panels too.
        private void BuildOdds() { _panelsTab = 2; BuildPanels(); }

        private void AddOddsRows(StackPanel stack)
        {
            stack.Children.Add(ToggleRow(Strings.T("settings.odds.label"), _config.ShowFightOdds, v =>
            {
                _config.ShowFightOdds = v;
                _status.Text = v ? Strings.T("settings.odds.on") : Strings.T("settings.odds.off");
                Changed();
                UpdateArrangeRow();
            }));
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.odds.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });
            var autoOpen = ToggleRow(Strings.T("settings.odds.autoOpen"), _config.FightOddsAutoOpen, v =>
            {
                _config.FightOddsAutoOpen = v;
                _status.Text = v ? Strings.T("settings.odds.autoOpenOn") : Strings.T("settings.odds.autoOpenOff");
                Changed();
            });
            FollowPart(autoOpen, () => _config.ShowFightOdds);
            ((FrameworkElement)autoOpen).Margin = new Thickness(0, 0, 0, 10);
            stack.Children.Add(autoOpen);
            var pictureHost = new Border();      // after the switches, as on the Timewarp tab
            stack.Children.Add(pictureHost);
            stack.Children.Add(ArrangeHudRow(ArrangeTarget.Odds, Strings.T("settings.odds.arrangeTitle")));

            stack.Children.Add(GroupHeader(Strings.T("settings.counters.look")));
            stack.Children.Add(SliderRow(Strings.T("settings.odds.backTransparency"), 100,
                () => Clamp(_config.FightOddsBackTransparency, 0, 100), v => _config.FightOddsBackTransparency = v,
                v => v + "%", v => Strings.T("settings.odds.lookChanged"), () => _config.ShowFightOdds));
            stack.Children.Add(SliderRow(Strings.T("settings.odds.transparency"), 80,
                () => Clamp(_config.FightOddsTransparency, 0, 80), v => _config.FightOddsTransparency = v,
                v => v + "%", v => Strings.T("settings.odds.lookChanged"), () => _config.ShowFightOdds));

            var lookHost = new Border();
            stack.Children.Add(lookHost);

            if (_indexing) return;
            // The moving picture shows what the box does and follows the switch; the still one under the
            // sliders shows its look. Each is drawn again only when what it shows changes.
            string sig = null, lookSig = null;
            Action draw = () =>
            {
                string now = _config.FightOddsAutoOpen.ToString();
                if (now != sig)
                {
                    sig = now;
                    try { pictureHost.Child = SettingsDemos.FightOdds(null, _config.FightOddsAutoOpen); } catch { }
                }
                string look = _config.FightOddsBackTransparency + "|" + _config.FightOddsTransparency;
                if (look != lookSig)
                {
                    lookSig = look;
                    try { lookHost.Child = SettingsDemos.FightOddsLook(_config); } catch { }
                }
            };
            draw();
            _modeRefresh.Add(draw);
        }

        private void HudGroup()
        {
            var labels = HudTabKeys.Select(k => Strings.T(k)).ToArray();
            _group = Tuple.Create(Strings.T("settings.huds.title"), SubTabStrip(labels, _hudTab, i => { _hudTab = i; BuildHuds(); }));
        }

        // ── Session panel ────────────────────────────────────────────────────────────────────

        private void BuildSession()
        {
            _currentPage = BuildSession;
            var stack = NewPage(Strings.T("settings.session.label"), sub: true, () => _config.ShowSessionPanel, v =>
            {
                _config.ShowSessionPanel = v;
                _status.Text = v ? Strings.T("settings.session.on") : Strings.T("settings.session.off");
                Changed();
            });

            var sessionMatches = ToggleRow(Strings.T("settings.session.matches"), _config.SessionShowGames, v =>
            {
                _config.SessionShowGames = v;
                _status.Text = v ? Strings.T("settings.session.matchesOn") : Strings.T("settings.session.matchesOff");
                Changed();
            });
            stack.Children.Add(sessionMatches);
            var counts = Enumerable.Range(SessionPanel.MinGames, SessionPanel.MaxGames - SessionPanel.MinGames + 1).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var sessionGames = CycleRow(Strings.T("settings.session.games"), counts, counts,
                counts.Select(n => Strings.F("settings.session.gamesHint", n)).ToArray(),
                () => _config.SessionGames.ToString(System.Globalization.CultureInfo.InvariantCulture), v => _config.SessionGames = int.Parse(v, System.Globalization.CultureInfo.InvariantCulture));
            FollowPart(sessionGames, () => _config.SessionShowGames);
            stack.Children.Add(sessionGames);
            if (!_indexing)
            {
                Action redrawSession;
                stack.Children.Add(SettingsDemos.Session(_config, _store, out redrawSession));
                _modeRefresh.Add(redrawSession);
            }

            stack.Children.Add(GroupHeader(Strings.T("session.finalBoard")));
            var boardHover = ToggleRow(Strings.T("settings.session.boardHover"), _config.SessionBoardHover, v =>
            {
                _config.SessionBoardHover = v;
                _status.Text = v ? Strings.T("settings.session.boardHoverOn") : Strings.T("settings.session.boardHoverOff");
                Changed();
            });
            FollowPart(boardHover, () => _config.SessionShowGames);
            stack.Children.Add(boardHover);
            if (!_indexing) stack.Children.Add(SettingsDemos.SessionBoard(_config, _store));

            ShowPage();
        }

        // ── Card previews: a sub-tab of In-match panels ─────────────────────────────────────────

        private static readonly string[] PanelsTabKeys = { "settings.panels.tabPanels", "settings.previews.header", "settings.odds.label", "settings.timewarp.title", "apm.now" };
        private static readonly string[] PanelsTabIds = { "panels", "previews", "odds", "timewarp", "apm" };
        private int _panelsTab;

        /// <summary>A tab an update added that the player has not opened yet.</summary>
        private bool TabNew(string id) =>
            ("," + PluginConfig.NewTabs + ",").Contains("," + id + ",") && !("," + (_config.NewTabsSeen ?? "") + ",").Contains("," + id + ",");

        private void MarkTabSeen(string id)
        {
            if (!TabNew(id)) return;
            _config.NewTabsSeen = string.IsNullOrEmpty(_config.NewTabsSeen) ? id : _config.NewTabsSeen + "," + id;
            try { _config.Save(); } catch { }
        }
        private string[] _panelsText;       // each sub-tab's searchable text (SettingsSearch.EnsureIndex)

        // In-match panels' strip; fills the Card previews, Fight odds, Timewarp or APM sub-tab and says so (true), or leaves the page to the panels.
        private bool PanelsSubTabs(StackPanel stack)
        {
            if (!_indexing && _term.Length > 0 && _panelsText != null && !HoldsText(_panelsText[_panelsTab] ?? "", _term))
                for (int i = 0; i < _panelsText.Length; i++)
                    if (HoldsText(_panelsText[i] ?? "", _term)) { _panelsTab = i; break; }
            var labels = PanelsTabKeys.Select(k => Strings.T(k)).ToArray();
            if (!_indexing && _panelsTab >= 2) MarkTabSeen(PanelsTabIds[_panelsTab]);
            stack.Children.Add(SubTabStrip(labels, _panelsTab, i => { _panelsTab = i; BuildPanels(); }, PanelsTabIds.Select(TabNew).ToArray()));
            if (_panelsTab == 1) AddPreviewRows(stack);
            else if (_panelsTab == 2) AddOddsRows(stack);
            else if (_panelsTab == 3) AddTimewarpRows(stack);
            else if (_panelsTab == 4) AddApmRows(stack);
            else return false;
            return true;
        }

        private void AddPreviewRows(StackPanel stack)
        {

            stack.Children.Add(ToggleRow(Strings.T("settings.previews.thief"), _config.ShowThiefPreview, v =>
            {
                _config.ShowThiefPreview = v;
                _status.Text = v ? Strings.T("settings.previews.thiefOn") : Strings.T("settings.previews.thiefOff");
                Changed();
            }));
            var thiefHost = new Border();
            stack.Children.Add(thiefHost);

            stack.Children.Add(ToggleRow(Strings.T("settings.previews.tier7"), _config.ShowTier7Preview, v =>
            {
                _config.ShowTier7Preview = v;
                _status.Text = v ? Strings.T("settings.previews.tier7On") : Strings.T("settings.previews.tier7Off");
                Changed();
            }));
            var tier7Host = new Border();
            stack.Children.Add(tier7Host);

            int delaySteps = (PluginConfig.MaxPreviewDelayMs - PluginConfig.MinPreviewDelayMs) / 100;
            stack.Children.Add(SliderRow(Strings.T("settings.previews.delay"), delaySteps,
                () => (Clamp(_config.PreviewDelayMs, PluginConfig.MinPreviewDelayMs, PluginConfig.MaxPreviewDelayMs) - PluginConfig.MinPreviewDelayMs) / 100,
                v => _config.PreviewDelayMs = PluginConfig.MinPreviewDelayMs + v * 100,
                v => Strings.F("settings.previews.seconds", ((PluginConfig.MinPreviewDelayMs + v * 100) / 1000.0).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture)),
                v => Strings.T("settings.previews.changed"), () => _config.ShowThiefPreview || _config.ShowTier7Preview));
            stack.Children.Add(SliderRow(Strings.T("settings.previews.spacing"), PluginConfig.MaxPreviewSpread - PluginConfig.MinPreviewSpread,
                () => Clamp(_config.PreviewSpread, PluginConfig.MinPreviewSpread, PluginConfig.MaxPreviewSpread) - PluginConfig.MinPreviewSpread,
                v => _config.PreviewSpread = PluginConfig.MinPreviewSpread + v,
                v => (PluginConfig.MinPreviewSpread + v) + "%",
                v => Strings.T("settings.previews.changed"), () => _config.ShowThiefPreview || _config.ShowTier7Preview));

            if (_indexing) return;
            // The pictures follow the delay and the spacing: drawn again when either changes.
            string sig = null;
            Action draw = () =>
            {
                string now = _config.PreviewDelayMs + "|" + _config.PreviewSpread;
                if (now == sig) return;
                sig = now;
                try { thiefHost.Child = SettingsDemos.ThiefPreview(_config, _store); } catch { }
                try { tier7Host.Child = SettingsDemos.Tier7Preview(_config, _store); } catch { }
            };
            draw();
            _modeRefresh.Add(draw);
        }
    }
}
