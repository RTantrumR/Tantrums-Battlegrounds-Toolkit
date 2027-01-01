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
        private static readonly string[] HudTabKeys = { "settings.trinkets.title", "settings.anomaly.title", "settings.darkGifts.title", "settings.deity.title" };
        private int _hudTab;

        private void BuildHuds()
        {
            _currentPage = BuildHuds;
            JumpToHit();
            var stack = NewPage(Strings.T("settings.huds.title"), sub: true);
            stack.Children.Add(Strip());
            switch (_hudTab)
            {
                case 1: AddAnomalyRows(stack); break;
                case 2: AddDarkGiftRows(stack); break;
                case 3: AddDeityRows(stack); break;
                default: AddTrinketRows(stack); break;
            }
            ShowPage();
        }

        private void BuildTrinkets() { _hudTab = 0; BuildHuds(); }
        private void BuildAnomaly() { _hudTab = 1; BuildHuds(); }
        private void BuildDarkGifts() { _hudTab = 2; BuildHuds(); }
        private void BuildDeity() { _hudTab = 3; BuildHuds(); }

        // The Timewarp box: what the next Timewarped Tavern can offer (Game\TimewarpWatcher.cs, Ui\TimewarpPanel.cs).
        // A sub-tab of In-match panels (owner, 2026-12-04).
        private void BuildTimewarp() { _panelsTab = 3; BuildPanels(); }

        private void AddTimewarpRows(StackPanel page)
        {
            Func<bool> on = () => _config.ShowTimewarpPanel;
            var stack = AddBlock(page, "box", Strings.T("settings.timewarp.title"), null, null, on, v =>
            {
                _config.ShowTimewarpPanel = v;
                _status.Text = v ? Strings.T("settings.timewarp.on") : Strings.T("settings.timewarp.off");
                Changed();
            }, fresh: "timewarp", panel: "timewarp");
            var picture = Following(() => _config.TimewarpCountdown + "|" + _config.TimewarpAutoOpen, () => SettingsDemos.TimewarpBox(_config, _store, BesideW));
            var left = Beside(stack, picture);
            left.Children.Add(Words("settings.timewarp.intro"));
            var autoOpen = ToggleRow(Strings.T("settings.timewarp.autoOpen"), _config.TimewarpAutoOpen, v =>
            {
                _config.TimewarpAutoOpen = v;
                _status.Text = v ? Strings.T("settings.timewarp.autoOpenOn") : Strings.T("settings.timewarp.autoOpenOff");
                Changed();
            });
            FollowPart(autoOpen, () => _config.ShowTimewarpPanel);
            left.Children.Add(Narrow(autoOpen));
            var countdown = ToggleRow(Strings.T("settings.timewarp.countdown"), _config.TimewarpCountdown, v =>
            {
                _config.TimewarpCountdown = v;
                _status.Text = v ? Strings.T("settings.timewarp.countdownOn") : Strings.T("settings.timewarp.countdownOff");
                Changed();
            });
            FollowPart(countdown, () => _config.ShowTimewarpPanel);
            left.Children.Add(Narrow(countdown));
            left.Children.Add(Words("settings.timewarp.footer", foot: true));

            // What a card that hands out Timewarped cards does to the box: switch, words and picture, one row.
            var gift = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var cardLists = ToggleRow(Strings.T("settings.timewarp.giftHeader"), _config.TimewarpCardLists, v =>
            {
                _config.TimewarpCardLists = v;
                _status.Text = v ? Strings.T("settings.timewarp.giftOn") : Strings.T("settings.timewarp.giftOff");
                Changed();
            });
            FollowPart(cardLists, on);
            gift.Children.Add(cardLists);
            gift.Children.Add(Words("settings.timewarp.giftText"));
            var giftPicture = Following(() => _config.TimewarpCountdown.ToString(), () => SettingsDemos.TimewarpGift(_config, _store, whole: false));
            if (giftPicture != null) gift.Children.Add(giftPicture);
            stack.Children.Add(new Border { Child = gift });
            DimPicture(picture, on);
            DimPicture(giftPicture, () => _config.ShowTimewarpPanel && _config.TimewarpCardLists);
        }

        // A picture among the settings, dimmed while its feature is off (a block's own picture: AddBlock's live).
        private void DimPicture(UIElement picture, Func<bool> live)
        {
            if (picture == null) return;
            live = PanelScreens.Live(_config, _screensOf, live);
            Action dim = () => picture.Opacity = live() ? 1 : 0.42;
            dim();
            _modeRefresh.Add(dim);
        }

        // A block's picture: none while the page is only read for the search, or when it can't be drawn.
        private UIElement Picture(Func<UIElement> draw)
        {
            if (_indexing) return null;
            try { return draw(); } catch { return null; }
        }

        // A picture drawn again whenever the settings it shows change; what: those settings, in one string.
        private Border Following(Func<string> what, Func<UIElement> draw)
        {
            if (_indexing) return null;
            var host = new Border();
            string shown = null;
            Action follow = () =>
            {
                string now = what();
                if (now == shown) return;
                shown = now;
                host.Child = Picture(draw);
            };
            follow();
            _modeRefresh.Add(follow);
            return host;
        }

        // The APM box (Ui\ApmPanel.cs), its own sub-tab of In-match panels: its switch, and one for each row in it.
        private void BuildApm() { _panelsTab = 4; BuildPanels(); }
        private void AddApmRows(StackPanel page)
        {
            Action redraw = null;
            Func<bool> shown = () => _config.ShowApmPanel;
            var stack = AddBlock(page, "apm", Strings.T("settings.apm.label"), Picture(() => SettingsDemos.Apm(_config, out redraw)), shown, shown, v =>
            {
                _config.ShowApmPanel = v;
                _status.Text = Strings.T(v ? "settings.apm.on" : "settings.apm.off");
                Changed();
            }, fresh: "apm", panel: "apm");
            if (redraw != null) _modeRefresh.Add(redraw);
            stack.Children.Add(Words("settings.apm.intro"));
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
        }

        // The quick card bar (Ui\CardBarPanel.cs): the Card search page's first sub-tab, the F3 search's other half.
        private void BuildCardBar() { _searchTab = 0; BuildCardSearch(); }

        private void AddCardBarRows(StackPanel page)
        {
            Func<bool> shown = () => _config.ShowCardBar;
            var stack = AddBlock(page, "bar", Strings.T("settings.cardBar.title"), null, null, shown, v =>
            {
                _config.ShowCardBar = v;
                _status.Text = v ? Strings.T("settings.cardBar.on") : Strings.T("settings.cardBar.off");
                Changed();
            }, fresh: "cardbar", panel: "cards");
            var picture = Picture(() => SettingsDemos.CardBar(_config, _store, BesideW));
            DimPicture(picture, shown);
            var left = Beside(stack, picture);
            left.Children.Add(Words("settings.cardBar.intro"));
            left.Children.Add(Words("settings.cardBar.typing"));
            left.Children.Add(Words("settings.cardBar.footer", foot: true));
        }

        // The fight odds box (Game\FightOdds.cs, Ui\FightOddsBox.cs): a sub-tab of In-match panels too.
        private void BuildOdds() { _panelsTab = 2; BuildPanels(); }

        /// <summary>The site takes reports of fight odds: their button has a switch.</summary>
        internal bool OddsReports;

        private void AddOddsRows(StackPanel page)
        {
            Func<bool> on = () => _config.ShowFightOdds;
            var pictureHost = new Border();
            var stack = AddBlock(page, "box", Strings.T("settings.odds.label"), null, null, on, v =>
            {
                _config.ShowFightOdds = v;
                _status.Text = v ? Strings.T("settings.odds.on") : Strings.T("settings.odds.off");
                Changed();
                UpdateArrangeRow();
            }, fresh: "odds", panel: "odds");
            stack.Children.Add(Words("settings.odds.intro"));
            var autoOpen = ToggleRow(Strings.T("settings.odds.autoOpen"), _config.FightOddsAutoOpen, v =>
            {
                _config.FightOddsAutoOpen = v;
                _status.Text = v ? Strings.T("settings.odds.autoOpenOn") : Strings.T("settings.odds.autoOpenOff");
                Changed();
            });
            FollowPart(autoOpen, () => _config.ShowFightOdds);
            ((FrameworkElement)autoOpen).Margin = new Thickness(0, 0, 0, 10);
            stack.Children.Add(autoOpen);
            if (OddsReports)
            {
                var report = ToggleRow(Strings.T("settings.odds.report"), _config.OddsReportButton, v =>
                {
                    _config.OddsReportButton = v;
                    _status.Text = Strings.T(v ? "settings.odds.reportOn" : "settings.odds.reportOff");
                    Changed();
                });
                FollowPart(report, () => _config.ShowFightOdds);
                stack.Children.Add(report);
                stack.Children.Add(Words("settings.odds.reportHint", foot: true));
            }
            stack.Children.Add(pictureHost);
            stack.Children.Add(ArrangeHudRow(ArrangeTarget.Odds, Strings.T("settings.odds.arrangeTitle")));
            stack.Children.Add(SliderRow(Strings.T("settings.odds.backTransparency"), 100,
                () => Clamp(_config.FightOddsBackTransparency, 0, 100), v => _config.FightOddsBackTransparency = v,
                v => v + "%", v => Strings.T("settings.odds.lookChanged"), () => _config.ShowFightOdds));
            stack.Children.Add(SliderRow(Strings.T("settings.odds.transparency"), 80,
                () => Clamp(_config.FightOddsTransparency, 0, 80), v => _config.FightOddsTransparency = v,
                v => v + "%", v => Strings.T("settings.odds.lookChanged"), () => _config.ShowFightOdds));

            if (_indexing) return;
            var lookHost = new Border();
            stack.Children.Add(lookHost);
            DimPicture(pictureHost, on);
            DimPicture(lookHost, on);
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

        // ── Session panel ────────────────────────────────────────────────────────────────────

        // The slider's stops, in hours; 0 = never.
        private static readonly int[] SessionGaps = { 2, 3, 4, 5, 6, 8, 10, 12, 0 };

        private void BuildSession()
        {
            _currentPage = BuildSession;
            var stack = NewPage(Strings.T("settings.session.label"), sub: true, () => _config.ShowSessionPanel, v =>
            {
                _config.ShowSessionPanel = v;
                _status.Text = v ? Strings.T("settings.session.on") : Strings.T("settings.session.off");
                Changed();
            }, "session");

            Func<int, string> gapText = i => SessionGaps[i] == 0 ? Strings.T("settings.session.gapNever") : Strings.F("settings.session.gapHours", SessionGaps[i]);
            stack.Children.Add(SliderRow(Strings.T("settings.session.gap"), SessionGaps.Length - 1,
                () => { int i = Array.FindIndex(SessionGaps, h => h == 0 || h >= _config.SessionGapHours); return _config.SessionGapHours <= 0 ? SessionGaps.Length - 1 : i; },
                i => _config.SessionGapHours = SessionGaps[i], gapText,
                i => SessionGaps[i] == 0 ? Strings.T("settings.session.gapNeverHint") : Strings.F("settings.session.gapHint", gapText(i)), null));

            stack.Children.Add(ToggleRow(Strings.T("settings.session.graph"), _config.SessionGraph, v =>
            {
                _config.SessionGraph = v;
                _status.Text = v ? Strings.T("settings.session.graphOn") : Strings.T("settings.session.graphOff");
                Changed();
            }));

            Action redrawSession = null;
            stack.Children.Add(ToggleRow(Strings.T("settings.session.matches"), _config.SessionShowGames, v =>
            {
                _config.SessionShowGames = v;
                _status.Text = v ? Strings.T("settings.session.matchesOn") : Strings.T("settings.session.matchesOff");
                Changed();
            }));
            var counts = Enumerable.Range(SessionPanel.MinGames, SessionPanel.MaxGames - SessionPanel.MinGames + 1).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var sessionGames = CycleRow(Strings.T("settings.session.games"), counts, counts,
                counts.Select(n => Strings.F("settings.session.gamesHint", n)).ToArray(),
                () => _config.SessionGames.ToString(System.Globalization.CultureInfo.InvariantCulture), v => _config.SessionGames = int.Parse(v, System.Globalization.CultureInfo.InvariantCulture));
            FollowPart(sessionGames, () => _config.SessionShowGames);
            stack.Children.Add(sessionGames);
            var list = Picture(() => SettingsDemos.Session(_config, _store, out redrawSession));
            if (list != null) stack.Children.Add(list);
            if (redrawSession != null) _modeRefresh.Add(redrawSession);

            var boardHover = ToggleRow(Strings.T("settings.session.boardHover"), _config.SessionBoardHover, v =>
            {
                _config.SessionBoardHover = v;
                _status.Text = v ? Strings.T("settings.session.boardHoverOn") : Strings.T("settings.session.boardHoverOff");
                Changed();
            });
            FollowPart(boardHover, () => _config.SessionShowGames);
            stack.Children.Add(boardHover);
            var board = Following(() => _config.SessionGraph.ToString(), () => SettingsDemos.SessionBoard(_config, _store));
            DimPicture(board, () => _config.SessionShowGames && _config.SessionBoardHover);
            if (board != null) stack.Children.Add(board);

            ShowPage();
        }

        // ── Card previews: a sub-tab of In-match panels ─────────────────────────────────────────

        private static readonly string[] PanelsTabKeys = { "settings.panels.tabPanels", "settings.previews.header", "settings.odds.label", "settings.timewarp.title", "apm.now" };
        private int _panelsTab;

        /// <summary>A setting an update added that the player has not opened yet.</summary>
        private bool TabNew(string id) =>
            ("," + PluginConfig.NewTabs + ",").Contains("," + id + ",") && !("," + (_config.NewTabsSeen ?? "") + ",").Contains("," + id + ",");

        private void MarkTabSeen(string id)
        {
            if (!TabNew(id)) return;
            _config.NewTabsSeen = string.IsNullOrEmpty(_config.NewTabsSeen) ? id : _config.NewTabsSeen + "," + id;
            try { _config.Save(); } catch { }
        }

        // In-match panels' strip; fills the Card previews, Fight odds, Timewarp or APM sub-tab and says so (true), or leaves the page to the panels.
        private bool PanelsSubTabs(StackPanel stack)
        {
            stack.Children.Add(Strip());
            if (_panelsTab == 1) AddPreviewRows(stack);
            else if (_panelsTab == 2) AddOddsRows(stack);
            else if (_panelsTab == 3) AddTimewarpRows(stack);
            else if (_panelsTab == 4) AddApmRows(stack);
            else return false;
            return true;
        }

        // One list: the delay and the spacing are both previews', so both stand under them.
        private void AddPreviewRows(StackPanel page)
        {
            Func<bool> thiefOn = () => _config.ShowThiefPreview, tier7On = () => _config.ShowTier7Preview, any = () => thiefOn() || tier7On();
            Func<string> look = () => _config.PreviewDelayMs + "|" + _config.PreviewSpread;
            int delaySteps = (PluginConfig.MaxPreviewDelayMs - PluginConfig.MinPreviewDelayMs) / 100;
            page.Children.Add(SliderRow(Strings.T("settings.previews.delay"), delaySteps,
                () => (Clamp(_config.PreviewDelayMs, PluginConfig.MinPreviewDelayMs, PluginConfig.MaxPreviewDelayMs) - PluginConfig.MinPreviewDelayMs) / 100,
                v => _config.PreviewDelayMs = PluginConfig.MinPreviewDelayMs + v * 100,
                v => Strings.F("settings.previews.seconds", ((PluginConfig.MinPreviewDelayMs + v * 100) / 1000.0).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture)),
                v => Strings.T("settings.previews.changed"), any));
            page.Children.Add(SliderRow(Strings.T("settings.previews.spacing"), PluginConfig.MaxPreviewSpread - PluginConfig.MinPreviewSpread,
                () => Clamp(_config.PreviewSpread, PluginConfig.MinPreviewSpread, PluginConfig.MaxPreviewSpread) - PluginConfig.MinPreviewSpread,
                v => _config.PreviewSpread = PluginConfig.MinPreviewSpread + v,
                v => (PluginConfig.MinPreviewSpread + v) + "%",
                v => Strings.T("settings.previews.changed"), any));

            page.Children.Add(ToggleRow(Strings.T("settings.previews.thief"), _config.ShowThiefPreview, v =>
            {
                _config.ShowThiefPreview = v;
                _status.Text = v ? Strings.T("settings.previews.thiefOn") : Strings.T("settings.previews.thiefOff");
                Changed();
            }));
            var thief = Following(look, () => SettingsDemos.ThiefPreview(_config, _store));
            DimPicture(thief, thiefOn);
            if (thief != null) page.Children.Add(thief);

            page.Children.Add(ToggleRow(Strings.T("settings.previews.tier7"), _config.ShowTier7Preview, v =>
            {
                _config.ShowTier7Preview = v;
                _status.Text = v ? Strings.T("settings.previews.tier7On") : Strings.T("settings.previews.tier7Off");
                Changed();
            }));
            var tier7 = Following(look, () => SettingsDemos.Tier7Preview(_config, _store));
            DimPicture(tier7, tier7On);
            if (tier7 != null) page.Children.Add(tier7);
        }
    }
}
