using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HsbgCardLookup.Config;
using HsbgCardLookup.Hotkey;
using HsbgCardLookup.Localization;
using HsbgCardLookup.Update;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// Settings dialog, organized as a
    /// MAIN page of feature categories — each row carries its master On/Off pill and (when the
    /// category has more settings) opens a SUB-PAGE — instead of the old single tall list. While this
    /// window is active the hotkey hook is in CAPTURE mode: every key is swallowed (so pressing F3
    /// here doesn't summon the overlay) and routed to us. Esc goes back / closes; rebinding to an
    /// already-used key STEALS it — the previous owner is set to unbound, with a notice.
    /// </summary>
    public partial class SettingsWindow : Window
    {
        private static readonly string[] Kinds = { "browser", "golden", "focus" };
        private const string Unbound = "None";
        private const string ArtSubfolder = "HsbgCardLookup-art";

        private readonly PluginConfig _config;
        private readonly Data.CardStore _store;   // the previews render real cards
        private readonly CardLanguage _cardLanguage;   // the "Language" row and its status line
        private Action _currentPage;                   // the builder of the page on screen — re-run on a language change
        private string _builtWeb = Strings.Web;        // the catalog language the page on screen was built in
        private readonly HotkeyManager _hotkey;
        private readonly Action _onChanged;
        private readonly Action<ArrangeTarget> _onArrange;   // enter/exit arrange for one feature
        private readonly Dictionary<string, TextBlock> _labels = new Dictionary<string, TextBlock>();
        private readonly Canvas _statusHost;            // what the pages hold: _status on a canvas
        private readonly TextBlock _status;             // single instance, re-parented onto every page
        private string _capturing;   // kind being rebound, or null
        private bool _onSubPage;     // Esc: sub-page → back, main page → close
        private bool _onMainPage;    // so a pushed update-state change can refresh the main page's hint
        private TextBlock _artFolderLabel;   // shows the current art-cache folder
        private Border _artChangeBtn;        // disabled while a move is in progress
        private ArrangeTarget _arranging = ArrangeTarget.None;      // which feature is being positioned
        private ArrangeTarget _arrangeTargetOnPage = ArrangeTarget.None;  // what THIS page's button arranges
        private Border _arrangeBtn;          // the Arrange/Done toggle button (on the current page, if any)
        // Every right-hand control on a settings row (key binding, On/Off pill, cycler, action button)
        // uses this, so their left AND right edges line up down the page.
        private const double ControlW = 106;
        // Tabs down the left, the chosen page on the right (owner, 2026-11-20): no main page to go
        // "Back" to, and the page keeps the width the old single-column window had, plus room.
        // One size for every tab: the height the Portrait/Sidebar page needs (owner, 2026-11-20: a
        // window that resized per tab "jumps around in front of the users"). A longer page scrolls.
        private const double NavW = 266, PageW = 540, WindowH = 875;      // NavW: 232 + the icon column (2026-12-11)
        // Text under a label, one look on every page (owner, 2026-12-11: three sizes in the dimmest colour read as
        // bland and uneven): a paragraph that explains a feature, and the smaller second line inside a row or
        // at a page's foot. UiKit.TextMuted is left for what is not a sentence: paths, versions, ids.
        private const double DescSize = 13.5, SubSize = 12.5;
        private const double StatusH = 35;   // two lines of the 13px status strip (17.3 each)

        private StackPanel _pageRoot;        // page-local: what ShowPage renders (header + status + body)
        private Func<bool> _pageMaster;      // page-local: the master switch gating this page, if any
        private Action _pageRefresh;         // page-local: re-render whatever live preview this page shows
        private DispatcherTimer _applyDebounce;   // see ChangedLive
        private bool _applyPending;
        private MmrPanelPreview _mmrPreview; // page-local: the live MMR side-panel preview
        private PortraitsPreview _portraitsPreview; // page-local: the labels and icons by the portraits
        private HudPreview _hudPreview;      // page-local: the live trinket / anomaly HUD preview
        private DarkGiftPreview _giftPreview; // page-local: the live Dark Gift panel preview
        private TextBlock _arrangeBtnLabel;
        private readonly List<Action> _modeRefresh = new List<Action>();   // Dark-Gift mode row repaints

        private readonly string _currentVersion;
        private readonly Action _checkForUpdates;
        private readonly Action<UpdateNotice> _openDownloadPage;   // the installer download in the browser (notify-only updater)
        private readonly Action<string> _skipUpdate;
        private UpdateNotice _updateNotice;     // most recently pushed state (see RefreshUpdateStatus)
        private bool _onUpdatesPage;
        private StackPanel _updateActionsHost;  // repainted in place, no full page rebuild needed

        internal SettingsWindow(PluginConfig config, Data.CardStore store, CardLanguage cardLanguage,
            HotkeyManager hotkey, Action onChanged, Action<ArrangeTarget> onArrange,
            string currentVersion, Action checkForUpdates, Action<UpdateNotice> openDownloadPage,
            Action<string> skipUpdate)
        {
            _config = config;
            _store = store;
            _cardLanguage = cardLanguage;
            _hotkey = hotkey;
            _onChanged = onChanged;
            _onArrange = onArrange;
            _currentVersion = currentVersion;
            _checkForUpdates = checkForUpdates;
            _openDownloadPage = openDownloadPage;
            _skipUpdate = skipUpdate;

            Title = Strings.F("settings.windowTitle", ToolkitApp.DisplayName);
            // No system frame: the title bar is drawn here (TitleBar), in the window's own colours.
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            try { Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = UiKit.ThinScrollBarStyle(9); } catch { }
            // The window is a transparent sheet over Hearthstone's area (or the whole monitor) and the
            // settings are a panel on it, dragged by the title bar inside it: an OBS capture of this
            // window keeps one size and place, and viewers see the panel move (owner, 2026-11-29).
            // Fully transparent pixels of a layered window let clicks through to whatever is under them.
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            _panel = new Border
            {
                Width = NavW + PageW,
                Height = Math.Max(360, Math.Min(WindowH, SystemParameters.WorkArea.Height - 40)),
                Background = new SolidColorBrush(SettingsChrome.WindowBg)
            };
            _sheet.Children.Add(_panel);
            Content = _sheet;
            SizeToContent = SizeToContent.Manual;
            WindowStartupLocation = WindowStartupLocation.Manual;
            PlaceSheet();
            _panel.MouseMove += (s, e) => DragPanel(e.GetPosition(_sheet));
            _panel.MouseLeftButtonUp += (s, e) => { if (_panel.IsMouseCaptured) _panel.ReleaseMouseCapture(); };
            _panel.LostMouseCapture += (s, e) => _dragFrom = null;
            // An ordinary window: a taskbar button, in Alt-Tab, under whatever is clicked after it
            // (owner, 2026-11-29: always-on-top is for the overlays only). CanMinimize gives the window
            // the minimize style, so its taskbar button folds it away and back like any other app's.
            ResizeMode = ResizeMode.CanMinimize;
            ShowInTaskbar = true;

            // Notice line lives at the top of every page so feedback is immediately visible. Its
            // height is FIXED at two lines: the window sizes to content, so a strip that grew and
            // shrank with each hint moved every row under it on every click (owner, 2026-11-06).
            // Every string that lands here fits two lines at this width in all 13 catalogs (measured
            // with WPF's own layout, 2026-11-06; the "*Hint", "*On", "*Off" keys are the ones that do).
            // A third line would be clipped, not pushed down — keep new hints short.
            _status = new TextBlock
            {
                Foreground = UiKit.AccentBrush, FontSize = 13, Height = StatusH,
                TextWrapping = TextWrapping.Wrap, ClipToBounds = true
            };
            // The line sits on a Canvas, which asks its parent for the same size whatever is on it. Straight in
            // the page's stack, the line's wanted WIDTH changed with every message (a short one is narrow),
            // and the whole page was measured and drawn again on each click: seen as a blink (owner, 2026-12-11).
            _statusHost = new Canvas { Height = StatusH, Margin = new Thickness(0, 6, 0, 12) };
            _statusHost.Children.Add(_status);
            _statusHost.SizeChanged += (s, e) => _status.Width = _statusHost.ActualWidth;

            UiFont.Apply(this);
            BuildMain();

            // While this window is focused our hotkeys are SUPPRESSED (so F3 can't summon the overlay
            // from under the dialog) but nothing is swallowed — the window used to eat every keystroke
            // the whole time it was open, which broke ordinary typing and system shortcuts. Capture
            // mode, which really does swallow keys, now runs only while a rebind is listening.
            _hotkey.KeyCaptured += OnKeyCaptured;
            Activated += (s, e) => _hotkey.Suppress(true);
            Deactivated += (s, e) => { _hotkey.Suppress(false); EndKeyCapture(); };
            // Hidden while arranging: without this the plugin would think the window is still up.
            IsVisibleChanged += (s, e) => { if (!IsVisible) _hotkey.Suppress(false); };
            PreviewKeyDown += OnPreviewKeyDown;
            // Closing the window leaves arrange mode so placeholder boxes never strand. (We do NOT exit
            // on Deactivated — the boxes are topmost/no-activate, so you can alt-tab to the game and keep
            // arranging them over it.)
            // Seen closing, it folds into the logo and flies to the tray icon (a host that has one).
            Closing += (s, e) => TrayFlight.From(this, _panel);
            Closed += (s, e) =>
            {
                FlushPending();
                _hotkey.EndCapture();
                _hotkey.Suppress(false);
                _hotkey.KeyCaptured -= OnKeyCaptured;
                CancelHearthstoneStart();
                if (_arranging != ArrangeTarget.None) { _arranging = ArrangeTarget.None; try { _onArrange?.Invoke(ArrangeTarget.None); } catch { } }
                _mmrPreview?.Close(); _mmrPreview = null;
                _portraitsPreview = null;
                _hudPreview?.Close(); _hudPreview = null;
                _giftPreview?.Close(); _giftPreview = null;
            };
        }

        // ── Languages ─────────────────────────────────────────────────────────────────────────

        /// <summary>The language changed, or its card data arrived. A catalog change retitles and
        /// rebuilds the page on screen (every page is built from the catalog by its builder); the
        /// data arriving only repaints the rows that show it (the status line). UI thread.</summary>
        public void OnLanguageChanged()
        {
            try
            {
                if (Strings.Web != _builtWeb)
                {
                    _builtWeb = Strings.Web;
                    Title = Strings.F("settings.windowTitle", ToolkitApp.DisplayName);
                    _currentPage?.Invoke();
                }
                else foreach (var r in _modeRefresh) { try { r(); } catch { } }
            }
            catch { }
        }

        // The main row's one-liner: the language in use, and whether it was pinned or followed.
        private string CurrentLanguageCaption()
        {
            string name = Locales.NativeName(_cardLanguage?.UiWeb);
            return string.IsNullOrEmpty(_config.Language) && HostHasLanguage ? Strings.F("settings.language.autoCaption", name) : name;
        }

        // Only a host with a language setting of its own can be followed; the standalone has none,
        // so there the Automatic row is not offered and an unset language is English.
        private bool HostHasLanguage => _cardLanguage?.HostCode != null;
        private string PickedLanguage()
        {
            string pick = (_config.Language ?? "").Trim();
            return pick.Length == 0 && !HostHasLanguage ? Locales.English : pick;
        }

        /// <summary>The language page: one row per choice — Automatic under the globe, then English
        /// and the twelve site languages, each with its flag, its own name and its English name and
        /// tag. A click applies at once; the page then rebuilds in that language.</summary>
        private void BuildLanguage()
        {
            _currentPage = BuildLanguage;
            var stack = NewPage(Strings.T("settings.language"), sub: true);

            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.language.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            });

            string auto = Locales.WebFromHost(_cardLanguage?.HostCode);
            if (HostHasLanguage)
                stack.Children.Add(LanguageRow("", Flags.Globe(26, UiKit.TextPrimary), Strings.T("settings.language.autoRow"),
                    Strings.F("settings.language.autoRowHint", Locales.NativeName(auto))));
            stack.Children.Add(LanguageRow(Locales.English, Flags.Flag(Locales.English, 34), "English", "en-US"));
            foreach (var l in Locales.All)
                stack.Children.Add(LanguageRow(l.Web, Flags.Flag(l.Web, 34), l.Native, l.English + "  ·  " + l.Tag));

            _status.Text = CardLanguageStatus();
            _modeRefresh.Add(() => _status.Text = CardLanguageStatus());
            ShowPage();
        }

        // One pick on the language page: mark, name, the line under it; the chosen one is ringed gold
        // with a check at its right. Changed() repaints every row, so the ring moves on a click.
        private UIElement LanguageRow(string value, UIElement mark, string name, string sub)
        {
            var dock = new DockPanel { LastChildFill = true };
            var check = new TextBlock
            {
                Text = "✓", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = UiKit.AccentBrush,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 2, 0)
            };
            DockPanel.SetDock(check, Dock.Right);
            dock.Children.Add(check);

            if (mark is FrameworkElement fe) { fe.Margin = new Thickness(0, 0, 12, 0); fe.VerticalAlignment = VerticalAlignment.Center; }
            DockPanel.SetDock(mark, Dock.Left);
            dock.Children.Add(mark);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = name, Foreground = UiKit.TextPrimary, FontSize = 15 });
            if (!string.IsNullOrEmpty(sub))
                text.Children.Add(new TextBlock { Text = sub, Foreground = UiKit.TextHint, FontSize = SubSize, TextWrapping = TextWrapping.Wrap });
            dock.Children.Add(text);

            var row = new Border
            {
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 7, 10, 7), Margin = new Thickness(0, 0, 0, 6),
                Child = dock, Cursor = Cursors.Hand
            };
            Action repaint = () =>
            {
                bool on = string.Equals(PickedLanguage(), value, StringComparison.OrdinalIgnoreCase);
                row.BorderBrush = on ? UiKit.AccentBrush : UiKit.StrokeBrush;
                row.Background = on ? UiKit.Br(UiKit.PanelActive) : UiKit.Br(UiKit.RowBg);
                check.Visibility = on ? Visibility.Visible : Visibility.Hidden;
            };
            repaint();
            _modeRefresh.Add(repaint);
            row.MouseLeftButtonUp += (s, e) =>
            {
                _config.Language = value;
                Changed();   // applies now; a catalog change rebuilds this page in the new language
            };
            return row;
        }

        // What the card language's data is doing: English, applied, waiting for its first use, or
        // served English by the site (no translation yet).
        private string CardLanguageStatus()
        {
            var cl = _cardLanguage;
            if (cl == null) return "";
            if (cl.Web == Locales.English) return Strings.T("settings.language.status.english");
            string name = Locales.NativeName(cl.Web);
            if (cl.DataEmpty) return Strings.F("settings.language.status.empty", name);
            if (cl.DataApplied) return Strings.F("settings.language.status.ready", name, _store.LocaleCount, _store.LocalePatch);
            return Strings.F("settings.language.status.pending", name);
        }

        // ── Pages ─────────────────────────────────────────────────────────────────────────────

        private StackPanel NewPage(string title, bool sub) => NewPage(title, sub, null, null);

        /// <summary>
        /// Fresh page skeleton: title (with a Back button on sub-pages) + the shared status line.
        ///
        /// A feature page passes its master switch, which lands on the line that NAMES the feature
        /// and governs everything below: while it is off the body is dimmed, LOCKED (no input reaches
        /// it) and ringed by the dashed gold outline this window uses nowhere else. Header and status
        /// line stay outside the body, so Back and the feedback for the switch itself keep working.
        /// </summary>
        private StackPanel NewPage(string title, bool sub, Func<bool> master, Action<bool> setMaster)
        {
            EndKeyCapture();              // navigating away cancels a pending key capture
            FlushPending();               // ...but a pending setting still has to land
            _onSubPage = false;           // no page stack any more: Esc closes
            _onMainPage = false;
            _onUpdatesPage = false; _updateActionsHost = null;   // page-local; rebuilt when its page shows
            // Arranging belongs to the page whose button started it, so leaving that page ends it —
            // otherwise the mode strands with no visible Done button anywhere.
            if (_arranging != ArrangeTarget.None) SetArrange(ArrangeTarget.None);
            CancelHearthstoneStart();   // ...and so does a start of Hearthstone made for it
            _mmrPreview?.Close(); _mmrPreview = null;
            _portraitsPreview = null;
            _hudPreview?.Close(); _hudPreview = null;
            _giftPreview?.Close(); _giftPreview = null;
            _arrangeBtn = null; _arrangeBtnLabel = null;
            _arrangeTargetOnPage = ArrangeTarget.None;
            _pageRefresh = null;   // page-local; rebuilt when its page shows
            _pageMaster = master;
            _modeRefresh.Clear();

            var stack = new StackPanel { Margin = new Thickness(22) };
            // A page in a group (Overlay HUDs): the group's title and its sub-tab strip come first, and the
            // feature's own line, with its switch, under them.
            var group = _group; _group = null;
            if (sub && group != null)
            {
                stack.Children.Add(UiFont.Head(new TextBlock
                {
                    Text = group.Item1, Foreground = UiKit.TextPrimary, FontSize = 20, FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap
                }));
                stack.Children.Add(group.Item2);
            }
            if (sub)
            {
                var head = new DockPanel { LastChildFill = true };
                if (master != null)
                {
                    var pill = TogglePill(master(), setMaster, width: 74, get: master);
                    pill.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(pill, Dock.Right);
                    head.Children.Add(pill);
                }
                head.Children.Add(UiFont.Head(new TextBlock
                {
                    Text = title, Foreground = UiKit.TextPrimary, FontSize = group != null ? 16.5 : 20, FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
                    TextWrapping = TextWrapping.Wrap
                }));
                stack.Children.Add(head);
            }
            else stack.Children.Add(UiFont.Head(UiKit.Title(title, 22)));

            (_statusHost.Parent as Panel)?.Children.Remove(_statusHost);
            stack.Children.Add(_statusHost);

            _pageRoot = stack;
            if (master == null) return stack;

            // The dashed ring sits OUTSIDE the body (negative margin) so switching the feature on and
            // off never moves a single row.
            var body = new StackPanel();
            var dashes = DashedKey(10);
            dashes.Margin = new Thickness(-7, -4, -7, -4);
            var wrap = new Grid();
            wrap.Children.Add(body);
            wrap.Children.Add(dashes);
            stack.Children.Add(wrap);

            Action repaint = () =>
            {
                bool on = master();
                body.Opacity = on ? 1.0 : 0.42;
                // Locked, not just dim: settings for something switched off invite changes that do
                // nothing. IsHitTestVisible as well as IsEnabled, since these rows are Borders with
                // their own click handlers rather than Controls.
                body.IsEnabled = on;
                body.IsHitTestVisible = on;
                dashes.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            };
            repaint();
            _modeRefresh.Add(repaint);
            return body;
        }

        /// <summary>The page the window opens on.</summary>
        private void BuildMain() { BuildPanels(); }

        // The tab column: one entry per page, the one on screen marked; a feature's entry carries a dot
        // for on/off (the switch itself heads its page). Website and Support sit at its foot.
        private UIElement Nav()
        {
            var tabs = new StackPanel();
            _navTabs.Clear();
            tabs.Children.Add(SearchBox());
            tabs.Children.Add(NavTab(Strings.T("settings.panels.title"), BuildPanels, null, NavIcon(IconPanels, BuildPanels), badge: TabNew("odds") || TabNew("timewarp") ? Strings.T("settings.notes.new") : null));
            tabs.Children.Add(NavTab(Strings.T("settings.session.label"), BuildSession, () => _config.ShowSessionPanel, NavIcon(IconSession, BuildSession)));
            tabs.Children.Add(NavTab(Strings.T("settings.counters.title"), BuildCounters, () => _config.ShowEffectsPanel, NavIcon(IconCounters, BuildCounters, 34)));
            tabs.Children.Add(NavTab(Strings.T("settings.mmr.title"), BuildMmr, () => _config.ShowOpponentMmr, NavIcon(IconPortraits, BuildMmr)));
            tabs.Children.Add(NavTab(Strings.T("settings.boards.label"), BuildBoards, () => _config.ShowOpponentBoards, NavIcon(IconBoards, BuildBoards)));
            tabs.Children.Add(NavTab(Strings.T("settings.cardSearch.title"), BuildCardSearch, null, NavIcon(IconSearch, BuildCardSearch), badge: TabNew("cardbar") ? Strings.T("settings.notes.new") : null));
            tabs.Children.Add(NavTab(Strings.T("settings.huds.title"), BuildHuds, () => _config.ShowTrinkets || _config.ShowAnomaly || _config.ShowDarkGifts || _config.DeityPin, NavIcon(IconHuds, BuildHuds)));
            tabs.Children.Add(NavTab(Strings.T("settings.tools.title"), BuildTools, null, NavIcon(IconMods, BuildTools)));
            tabs.Children.Add(NavTab(Strings.T("settings.config.title"), BuildConfig, null, NavIcon(IconConfig, BuildConfig)));
            tabs.Children.Add(NavTab(Strings.T("settings.share.header"), BuildMatchData, () => _config.ShareMatchData, NavIcon(IconMatchData, BuildMatchData)));
            tabs.Children.Add(NavTab(Strings.T("settings.app.title"), BuildUpdates, null, NavIcon(IconUpdates, BuildUpdates), badge: NotesUnseen() ? Strings.T("settings.notes.new") : null));
            tabs.Children.Add(NavTab(Strings.T("settings.custom.title"), BuildCustomization, null, NavIcon(IconFonts, BuildCustomization), badge: TabNew("frames") || TabNew("typeicons") ? Strings.T("settings.notes.new") : null));
            tabs.Children.Add(NavTab(Strings.T("settings.language"), BuildLanguage, null, Flags.Globe(NavIconSize, UiKit.AccentBrush)));
            _navNone = new TextBlock
            {
                Text = Strings.T("settings.search.none"), Foreground = UiKit.TextMuted, FontSize = 13, Margin = new Thickness(12, 6, 0, 0),
                Visibility = Visibility.Collapsed
            };
            tabs.Children.Add(_navNone);
            FilterNav();

            var foot = new StackPanel();
            foot.Children.Add(WebsiteButton());
            foot.Children.Add(SupportButton());

            var column = new DockPanel { LastChildFill = true, Margin = new Thickness(10, 22, 10, 22) };
            DockPanel.SetDock(foot, Dock.Bottom);
            column.Children.Add(foot);
            column.Children.Add(tabs);
            return new Border
            {
                Width = NavW, Child = column, Background = UiKit.Br(Color.FromRgb(0x0D, 0x11, 0x18)),
                BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(0, 0, 1, 0)
            };
        }

        // The tabs' icons, drawn on a 24x24 grid with one 2 px round stroke (the globe's). An icon is the page's
        // subject in one shape, so the column can be read without reading it; the open page's is gold.
        private const double NavIconSize = 22;
        private const string IconPanels = "M5 4h14a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2z M7 8.8q2.5-2.4 5 0t5 0 M7 12.3q2.5-2.4 5 0t5 0 M7 15.8q2.5-2.4 5 0t5 0";
        private const string IconSession = "M3 17l6-6 4 4 8-8 M15 7h6v6";
        private const string IconCounters = "M2 12h6 M5 9v6 M10 8.5L12.5 6.5V18 M15.5 19L19.5 5 M22 12h6 M25 9v6 M30 8.5L32.5 6.5V18";     // "+1/+1" on a 34-wide grid
        private const string IconPortraits = "M3 20V10.5a5.5 5.5 0 0 1 11 0V20z M17.5 7h3.5 M17.5 12h3.5 M17.5 17h3.5";
        private const string IconBoards = "M5 6.5a2.8 4.5 0 1 0 0 9a2.8 4.5 0 1 0 0-9z M12 6.5a2.8 4.5 0 1 0 0 9a2.8 4.5 0 1 0 0-9z M19 6.5a2.8 4.5 0 1 0 0 9a2.8 4.5 0 1 0 0-9z M2.5 19.5h19";
        private const string IconSearch = "M10.5 4a6.5 6.5 0 1 0 0 13a6.5 6.5 0 1 0 0-13z M15.5 15.5L21 21";
        private const string IconHuds = "M5 3h14 M5 21h14 M7 3v2.5c0 3 4.3 5 4.3 6.5S7 15.5 7 18.5V21 M17 3v2.5c0 3-4.3 5-4.3 6.5s4.3 3.5 4.3 6.5V21 M9.5 18.6h5";   // an hourglass: mechanics that come and go by season
        private const string IconMods = "M5 8h4a2.5 2.5 0 1 1 5 0h4v4a2.5 2.5 0 1 1 0 5v4H5z";
        private const string IconConfig = "M4 7h9 M17 7h3 M15 5a2 2 0 1 0 0 4a2 2 0 1 0 0-4z M4 12h3 M11 12h9 M9 10a2 2 0 1 0 0 4a2 2 0 1 0 0-4z M4 17h11 M19 17h1 M17 15a2 2 0 1 0 0 4a2 2 0 1 0 0-4z";
        private const string IconMatchData = "M5 20V13 M12 20V5 M19 20V9";
        private const string IconUpdates = "M18.4 7.2A8 8 0 1 0 20 12 M19 3v4.5h-4.5";
        private const string IconFonts = "M3 6h11 M8.5 6v13 M14 12h7 M17.5 12v7";

        private Brush NavIconBrush(Action page) => _currentPage == page ? UiKit.AccentBrush : UiKit.TextSecondary;

        // gridW: a wider drawing (Counters' "+1/+1") fills the icon column's 30 px instead of a 22 px square.
        private FrameworkElement NavIcon(string data, Action page, double gridW = 24) => new Viewbox
        {
            Width = gridW > 24 ? 30 : NavIconSize, Height = gridW > 24 ? 30 * 24 / gridW : NavIconSize,
            Child = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(data), Stroke = NavIconBrush(page), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Width = gridW, Height = 24, Stretch = Stretch.None
            }
        };

        private UIElement NavTab(string title, Action open, Func<bool> on, UIElement icon = null, string badge = null)
        {
            bool active = _currentPage == open;
            var dock = new DockPanel { LastChildFill = true };
            if (badge != null)
            {
                // A small gold pill: something on the page the player has not seen yet.
                var pill = new Border
                {
                    Background = UiKit.AccentBrush, CornerRadius = new CornerRadius(7), Padding = new Thickness(6, 1, 6, 1),
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0),
                    Child = new TextBlock { Text = badge, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = UiKit.Br(Color.FromRgb(0x14, 0x18, 0x22)) }
                };
                DockPanel.SetDock(pill, Dock.Right);
                dock.Children.Add(pill);
            }
            if (on != null)
            {
                // A small lamp, lit while the page's feature is on. Taller than the row's text: the
                // negative margin keeps the row at the height it had with the old 8 px dot.
                bool lit = on();
                var lamp = new Border { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, -5, -3, -5), Child = Diode.Create(lit) };
                DockPanel.SetDock(lamp, Dock.Right);
                dock.Children.Add(lamp);
                _modeRefresh.Add(() => { bool now = on(); if (now != lit) { lit = now; lamp.Child = Diode.Create(lit); } });
            }
            if (icon != null)
            {
                // One column for every icon, whatever its own width, so the titles line up.
                var fe = new Border { Width = 30, Child = icon, Margin = new Thickness(0, -4, 8, -4), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(fe, Dock.Left);
                dock.Children.Add(fe);
            }
            dock.Children.Add(new TextBlock
            {
                Text = title, FontSize = 15, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
                Foreground = active ? UiKit.TextPrimary : UiKit.TextSecondary, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal
            });
            var tab = new Border
            {
                Child = dock, CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 9, 8, 9), Margin = new Thickness(0, 0, 0, 3),
                Cursor = Cursors.Hand, BorderThickness = new Thickness(1),
                Background = active ? UiKit.Br(UiKit.RowBg) : Brushes.Transparent,
                BorderBrush = active ? UiKit.AccentBrush : Brushes.Transparent
            };
            if (!active)
            {
                tab.MouseEnter += (s, e) => tab.Background = UiKit.Br(UiKit.RowBg);
                tab.MouseLeave += (s, e) => tab.Background = Brushes.Transparent;
            }
            tab.MouseLeftButtonUp += (s, e) => open();
            _navTabs.Add(new KeyValuePair<Action, FrameworkElement>(open, tab));
            return tab;
        }

        // ── Website button: hsbg.cards in its own colours (wood, gold rim, the blue/yellow wordmark) ──

        private static readonly Color SiteWoodDark = Color.FromRgb(0x2A, 0x1A, 0x0A);
        private static readonly Color SiteWoodMid = Color.FromRgb(0x3D, 0x2A, 0x14);
        private static readonly Color SiteGold = Color.FromRgb(0xC9, 0xA9, 0x59);
        private static readonly Color SiteGoldBright = Color.FromRgb(0xE8, 0xD5, 0xA3);
        private static readonly Color SiteWordBlue = Color.FromRgb(0x52, 0xB8, 0xF0);
        private static readonly Color SiteWordYellow = Color.FromRgb(0xFF, 0xD7, 0x00);

        private Border WebsiteButton()
        {
            var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 14 };
            text.Inlines.Add(new System.Windows.Documents.Run(Strings.T("settings.website") + "  ") { Foreground = new SolidColorBrush(SiteGoldBright) });
            text.Inlines.Add(new System.Windows.Documents.Run("hsbg") { Foreground = new SolidColorBrush(SiteWordBlue), FontWeight = FontWeights.Bold });
            text.Inlines.Add(new System.Windows.Documents.Run(".cards") { Foreground = new SolidColorBrush(SiteWordYellow), FontWeight = FontWeights.Bold });
            var b = new Border
            {
                Background = new LinearGradientBrush(SiteWoodMid, SiteWoodDark, 90),
                BorderBrush = new SolidColorBrush(SiteGold), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 8, 16, 8), Cursor = Cursors.Hand,
                Margin = new Thickness(0, 10, 0, 0), Child = text
            };
            text.HorizontalAlignment = HorizontalAlignment.Center;
            b.MouseEnter += (s, e) => b.BorderBrush = new SolidColorBrush(SiteGoldBright);
            b.MouseLeave += (s, e) => b.BorderBrush = new SolidColorBrush(SiteGold);
            b.MouseLeftButtonUp += (s, e) => OpenUrl(Net.AssetClient.SiteBase + Locales.SitePath(Strings.Web, "")
                + "?utm_source=toolkit&utm_medium=settings&utm_campaign=website");
            return b;
        }

        // ── Support button: the site's own "Support us" (dark rose, pink rim, a heart) ──

        private static readonly Color SupportBg = Color.FromRgb(0x3A, 0x1C, 0x2A);
        private static readonly Color SupportBgDark = Color.FromRgb(0x2A, 0x14, 0x1F);
        private static readonly Color SupportRim = Color.FromRgb(0xB8, 0x3F, 0x78);
        private static readonly Color SupportPink = Color.FromRgb(0xF4, 0x8F, 0xB6);

        private Border SupportButton()
        {
            var heart = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M12 21 C5 15 2 12 2 8 A5 5 0 0 1 12 6 A5 5 0 0 1 22 8 C22 12 19 15 12 21 Z"),
                Fill = new SolidColorBrush(SupportPink), Stretch = Stretch.Uniform, Width = 15, Height = 14,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0)
            };
            var text = new TextBlock
            {
                Text = Strings.T("settings.support"), FontSize = 14, FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(SupportPink), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
            };
            var row = new DockPanel { LastChildFill = true, HorizontalAlignment = HorizontalAlignment.Center };
            DockPanel.SetDock(heart, Dock.Left);
            row.Children.Add(heart);
            row.Children.Add(text);
            var b = new Border
            {
                Background = new LinearGradientBrush(SupportBg, SupportBgDark, 90),
                BorderBrush = new SolidColorBrush(SupportRim), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 8, 16, 8), Cursor = Cursors.Hand,
                Margin = new Thickness(0, 8, 0, 0), Child = row
            };
            b.MouseEnter += (s, e) => b.BorderBrush = new SolidColorBrush(SupportPink);
            b.MouseLeave += (s, e) => b.BorderBrush = new SolidColorBrush(SupportRim);
            b.MouseLeftButtonUp += (s, e) => OpenUrl(Net.AssetClient.SiteBase + Locales.SitePath(Strings.Web, "/support")
                + "?utm_source=toolkit&utm_medium=settings&utm_campaign=support");
            return b;
        }

        // ── Title bar: the window has no system frame, so its name, the drag and the close are here ──

        private UIElement TitleBar() => SettingsChrome.TitleBar(Title, Close, BeginPanelDrag);

        // ── The sheet and the panel on it ─────────────────────────────────────────────────────

        private readonly Canvas _sheet = new Canvas();
        private readonly Border _panel;
        private Point? _dragFrom;      // the press, in sheet coordinates, while the title bar is held
        private Point _dragOrigin;     // the panel's place at the press

        /// <summary>The window over Hearthstone's client area when it is big enough for the panel,
        /// else over the whole monitor under the mouse; one pixel short of a monitor it would cover,
        /// like the overlay (a window over a whole monitor reads to Windows as a fullscreen app and
        /// keeps the taskbar down). The panel starts in the middle of the part inside the work area.</summary>
        private void PlaceSheet()
        {
            double w = _panel.Width, h = _panel.Height;
            Rect? hs = null;
            try { hs = Host.HostServices.Overlay?.HearthstoneRect(); } catch { }
            double scale = Dpi.Scale;
            Dpi.Monitor monitor;
            if (!Dpi.MonitorAt(hs.HasValue ? new Point((hs.Value.Left + hs.Value.Width / 2) * scale, (hs.Value.Top + hs.Value.Height / 2) * scale) : (Point?)null, out monitor))
            {
                Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - w) / 2;
                Top = SystemParameters.WorkArea.Top + (SystemParameters.WorkArea.Height - h) / 2;
                Width = w; Height = h;
                _sheet.Width = w; _sheet.Height = h;
                MovePanel(0, 0);
                return;
            }
            Rect screen = Dpi.ToDip(monitor.Bounds, scale), work = Dpi.ToDip(monitor.Work, scale);
            Rect area = SheetArea(screen, hs, scale);
            Left = area.Left; Top = area.Top; Width = area.Width; Height = area.Height;
            _sheet.Width = area.Width; _sheet.Height = area.Height;
            var room = Rect.Intersect(area, work);
            if (room.IsEmpty || room.Width < w || room.Height < h) room = area;
            MovePanel(room.Left - area.Left + (room.Width - w) / 2, room.Top - area.Top + (room.Height - h) / 2);
        }

        // Where the sheet lies on a monitor: over Hearthstone's area when that is given and has room for the
        // panel, else over the whole monitor, one pixel short of it when it would cover it all (see PlaceSheet).
        private Rect SheetArea(Rect screen, Rect? hs, double scale)
        {
            Rect area = hs.HasValue && hs.Value.Width >= _panel.Width && hs.Value.Height >= _panel.Height ? hs.Value : screen;
            if (area.Left <= screen.Left && area.Top <= screen.Top && area.Right >= screen.Right && area.Bottom >= screen.Bottom)
                area.Height = screen.Bottom - area.Top - 1 / scale;
            return area;
        }

        /// <summary>
        /// During a drag the mouse reached another monitor: the sheet moves there (over Hearthstone's area
        /// again when it is back on the game's monitor), so the settings can sit on a second screen. On the
        /// monitor it is already on nothing changes, so one monitor behaves exactly as before. Returns the
        /// mouse in the moved sheet's coordinates; the panel keeps its place on screen until MovePanel
        /// clamps it into the new sheet.
        /// </summary>
        private Point FollowMouse(Point at)
        {
            double scale = Dpi.Scale;
            var mouse = new Point(Left + at.X, Top + at.Y);
            Dpi.Monitor under;
            if (!Dpi.MonitorAt(new Point(mouse.X * scale, mouse.Y * scale), out under)) return at;
            Rect? hs = null;
            try { hs = Host.HostServices.Overlay?.HearthstoneRect(); } catch { }
            Dpi.Monitor game;
            bool gameMonitor = hs.HasValue
                && Dpi.MonitorAt(new Point((hs.Value.Left + hs.Value.Width / 2) * scale, (hs.Value.Top + hs.Value.Height / 2) * scale), out game)
                && game.Bounds == under.Bounds;
            Rect area = SheetArea(Dpi.ToDip(under.Bounds, scale), gameMonitor ? hs : null, scale);
            if (Math.Abs(area.Left - Left) < 0.5 && Math.Abs(area.Top - Top) < 0.5
                && Math.Abs(area.Width - Width) < 0.5 && Math.Abs(area.Height - Height) < 0.5) return at;
            var shift = new Vector(Left - area.Left, Top - area.Top);
            Left = area.Left; Top = area.Top; Width = area.Width; Height = area.Height;
            _sheet.Width = area.Width; _sheet.Height = area.Height;
            return at + shift;
        }

        /// <summary>Shown, restored and in front of everything, Hearthstone included. Windows may refuse
        /// a plain Activate() to a process that isn't in front (a click on the overlay, the tray), and
        /// this window is not topmost: a moment in the topmost band raises it anyway.</summary>
        public void BringToFront()
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Topmost = true;
            Topmost = false;
            Activate();
        }

        private void BeginPanelDrag()
        {
            _dragFrom = Mouse.GetPosition(_sheet);
            _dragOrigin = new Point(Canvas.GetLeft(_panel), Canvas.GetTop(_panel));
            _panel.CaptureMouse();
        }

        private void DragPanel(Point at)
        {
            if (_dragFrom == null || !_panel.IsMouseCaptured) return;
            at = FollowMouse(at);
            MovePanel(_dragOrigin.X + at.X - _dragFrom.Value.X, _dragOrigin.Y + at.Y - _dragFrom.Value.Y);
        }

        // Monitors in device pixels, for PlaceSheet. The toolkit is system-DPI aware (WPF's default), so
        // one scale turns device pixels into the window's units on every monitor.
        private static class Dpi
        {
            public struct Monitor { public Rect Bounds, Work; }
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct POINT { public int X, Y; }
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
            [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
            [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
            [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
            [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForSystem();

            public static double Scale
            {
                get { try { uint d = GetDpiForSystem(); return d > 0 ? d / 96.0 : 1; } catch { return 1; } }
            }

            /// <summary>The monitor at a point in device pixels, or under the mouse when null.</summary>
            public static bool MonitorAt(Point? device, out Monitor monitor)
            {
                monitor = default(Monitor);
                POINT p;
                if (device.HasValue) p = new POINT { X = (int)device.Value.X, Y = (int)device.Value.Y };
                else if (!GetCursorPos(out p)) return false;
                var info = new MONITORINFO { cbSize = global::System.Runtime.InteropServices.Marshal.SizeOf(typeof(MONITORINFO)) };
                if (!GetMonitorInfo(MonitorFromPoint(p, 2 /* MONITOR_DEFAULTTONEAREST */), ref info)) return false;
                monitor.Bounds = new Rect(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right - info.rcMonitor.Left, info.rcMonitor.Bottom - info.rcMonitor.Top);
                monitor.Work = new Rect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right - info.rcWork.Left, info.rcWork.Bottom - info.rcWork.Top);
                return true;
            }

            public static Rect ToDip(Rect device, double scale) => new Rect(device.Left / scale, device.Top / scale, device.Width / scale, device.Height / scale);
        }

        // Whole panel inside the sheet, so its title bar can always be reached.
        private void MovePanel(double x, double y)
        {
            Canvas.SetLeft(_panel, Math.Round(Math.Max(0, Math.Min(x, _sheet.Width - _panel.Width))));
            Canvas.SetTop(_panel, Math.Round(Math.Max(0, Math.Min(y, _sheet.Height - _panel.Height))));
        }

        private static void OpenUrl(string url)
        {
            try { if (!string.IsNullOrEmpty(url)) Process.Start(url); } catch { /* the browser is best-effort */ }
        }

        // ── Mods: the site's catalogue (/api/v1/plugins) and what is installed in Hearthstone's folder ──
        // Downloads go through the browser; the toolkit never downloads or runs files itself. The
        // catalogue comes through SiteCache (2 hours on disk); "check for updates" asks the site now.

        private static List<Net.PluginRow> _catalogue;          // last answer this session
        private bool _modsInstalledTab;                          // which tab the Mods page shows
        private readonly Dictionary<string, string> _modStatus = new Dictionary<string, string>();   // file → result of its last check

        private void BuildTools()
        {
            _currentPage = BuildTools;
            var stack = NewPage(Strings.T("settings.tools.title"), sub: true);

            string hsDir = Mods.InstalledMods.HearthstoneDir();
            var installed = Mods.InstalledMods.Scan(hsDir);

            var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            tabs.Children.Add(Tab(Strings.T("settings.tools.tab.catalogue"), !_modsInstalledTab, () => { _modsInstalledTab = false; BuildTools(); }));
            tabs.Children.Add(Tab(Strings.F("settings.tools.tab.installed", installed.Count), _modsInstalledTab, () => { _modsInstalledTab = true; BuildTools(); }));
            stack.Children.Add(tabs);

            var list = new StackPanel();
            stack.Children.Add(list);

            if (_catalogue != null) FillModsTab(list, hsDir, installed);
            else
            {
                if (!_modsInstalledTab)
                    list.Children.Add(new TextBlock { Text = Strings.T("settings.tools.loading"), Foreground = UiKit.TextMuted, FontSize = 13 });
                else FillModsTab(list, hsDir, installed);
                Task.Run(async () =>
                {
                    var rows = await Net.SiteApi.GetPluginsAsync();
                    _ = Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (rows != null) _catalogue = rows;
                        if (_currentPage != (Action)BuildTools) return;   // the player moved on
                        list.Children.Clear();
                        if (rows == null && !_modsInstalledTab) { CatalogueFailed(list); return; }
                        FillModsTab(list, hsDir, installed);
                    }));
                });
            }

            ShowPage();
        }

        private void FillModsTab(StackPanel list, string hsDir, List<Mods.InstalledMod> installed)
        {
            if (_modsInstalledTab) FillInstalled(list, hsDir, installed);
            else FillCatalogue(list, installed);
        }

        private void CatalogueFailed(StackPanel list)
        {
            list.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.tools.failed"), Foreground = Brushes.IndianRed, FontSize = 13,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
            });
            list.Children.Add(SmallButton(Strings.T("settings.website"), () => OpenUrl(Net.AssetClient.SiteBase + Locales.SitePath(Strings.Web, "/tools"))));
        }

        private static Border Tab(string text, bool active, Action onClick)
        {
            var b = new Border
            {
                Background = active ? UiKit.Br(UiKit.PanelActive) : Brushes.Transparent,
                BorderBrush = active ? UiKit.AccentBrush : UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0),
                Cursor = active ? Cursors.Arrow : Cursors.Hand,
                Child = new TextBlock { Text = text, FontSize = 13.5, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                                        Foreground = active ? UiKit.AccentBrush : UiKit.TextSecondary }
            };
            if (!active) b.MouseLeftButtonUp += (s, e) => { e.Handled = true; onClick(); };
            return b;
        }

        // ── Catalogue tab ──

        private void FillCatalogue(StackPanel list, List<Mods.InstalledMod> installed)
        {
            list.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.tools.intro"), Foreground = UiKit.TextSecondary, FontSize = 13,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6)
            });
            // The risk every mod shares, said once and plainly; a third party's adds its own line on its card.
            list.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.tools.risk.mod"), Foreground = UiKit.AccentBrush, FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12)
            });
            foreach (var t in _catalogue.Where(r => r != null && r.Id != "toolkit"))
                list.Children.Add(ToolCard(t, installed.FirstOrDefault(m => SameMod(m, t))));
        }

        // An installed DLL is a catalogue entry when its product name is the entry's name.
        private static bool SameMod(Mods.InstalledMod m, Net.PluginRow t) =>
            m != null && t != null && !string.IsNullOrEmpty(t.Name) && string.Equals(m.Name, t.Name, StringComparison.OrdinalIgnoreCase);

        // "replay-watcher" → "replayWatcher": catalog key segments are letters and digits only.
        private static string CamelId(string id) =>
            string.Concat((id ?? "").Split('-').Select((p, i) => i == 0 || p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p.Substring(1)));

        private UIElement ToolCard(Net.PluginRow t, Mods.InstalledMod mine)
        {
            var col = new StackPanel();

            var title = new DockPanel();
            var version = new TextBlock
            {
                Text = t.Latest != null ? Strings.F("settings.tools.version", t.Latest.Version) : "",
                Foreground = UiKit.TextMuted, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(version, Dock.Right);
            title.Children.Add(version);
            title.Children.Add(new TextBlock { Text = t.Name, Foreground = UiKit.TextPrimary, FontSize = 15, FontWeight = FontWeights.SemiBold });
            col.Children.Add(title);

            if (mine != null)
            {
                bool behind = t.Latest != null && Mods.InstalledMods.IsOlder(mine.Version, t.Latest.Version);
                col.Children.Add(new TextBlock
                {
                    Text = behind ? Strings.F("settings.tools.installedOld", mine.Version, t.Latest.Version) : Strings.F("settings.tools.installedVersion", mine.Version),
                    Foreground = behind ? UiKit.AccentBrush : new SolidColorBrush(Color.FromRgb(0x4E, 0xCB, 0x8D)), FontSize = 12.5, Margin = new Thickness(0, 3, 0, 0)
                });
            }

            // Our own words for our own tools (in the toolkit's language); the site's text for anything else.
            string descKey = "settings.tools.desc." + CamelId(t.Id), own = Strings.T(descKey);
            string desc = t.Official && own != descKey ? own : t.Description;
            if (!string.IsNullOrEmpty(desc))
                col.Children.Add(new TextBlock { Text = desc, Foreground = UiKit.TextSecondary, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });

            // Someone else's code: said on that mod's own card.
            if (!t.Official)
                col.Children.Add(new TextBlock { Text = Strings.F("settings.tools.risk.thirdParty", t.Author ?? "?"), Foreground = UiKit.AccentBrush, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });

            var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            var download = t.Latest?.Downloads?.FirstOrDefault(d => d != null && d.Platform == "windows" && !string.IsNullOrEmpty(d.Url));
            if (download != null)
                actions.Children.Add(SmallButton(Strings.T("settings.tools.download"), () => OpenUrl(download.Url)));
            else if (!string.IsNullOrEmpty(t.ReleasesUrl))
                actions.Children.Add(SmallButton(Strings.T("settings.tools.releases"), () => OpenUrl(t.ReleasesUrl)));
            if (!string.IsNullOrEmpty(t.Page))
                actions.Children.Add(SmallButton(Strings.T("settings.tools.page"), () => OpenUrl(t.Page + "?utm_source=toolkit&utm_medium=settings&utm_campaign=tools")));
            if (!string.IsNullOrEmpty(t.Repo))
                actions.Children.Add(SmallButton(Strings.T("settings.tools.source"), () => OpenUrl(t.Repo)));
            col.Children.Add(actions);

            return new Border
            {
                Background = UiKit.Br(UiKit.RowBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 0, 10), Child = col
            };
        }

        // ── Installed tab ──

        private void FillInstalled(StackPanel list, string hsDir, List<Mods.InstalledMod> installed)
        {
            if (hsDir == null)
            {
                list.Children.Add(Note(Strings.T("settings.tools.noHearthstone")));
                return;
            }
            if (!Mods.InstalledMods.HasBepInEx(hsDir))
            {
                list.Children.Add(Note(Strings.T("settings.tools.noBepInEx")));
                return;
            }

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var openFolder = SmallButton(Strings.T("settings.tools.openFolder"), () => OpenUrl(System.IO.Path.Combine(hsDir, "BepInEx", "plugins")));
            openFolder.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(openFolder, Dock.Right);
            head.Children.Add(openFolder);
            head.Children.Add(new TextBlock { Text = System.IO.Path.Combine(hsDir, "BepInEx"), Foreground = UiKit.TextMuted, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            list.Children.Add(head);

            if (installed.Count == 0) { list.Children.Add(Note(Strings.T("settings.tools.noMods"))); return; }
            foreach (var m in installed) list.Children.Add(InstalledRow(m));
            list.Children.Add(Note(Strings.T("settings.tools.deleteHint")));
        }

        private static TextBlock Note(string text) => new TextBlock
        {
            Text = text, Foreground = UiKit.TextHint, FontSize = DescSize, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8)
        };

        private UIElement InstalledRow(Mods.InstalledMod m)
        {
            var col = new StackPanel();
            var title = new TextBlock { FontSize = 14.5, TextWrapping = TextWrapping.Wrap };
            title.Inlines.Add(new System.Windows.Documents.Run(m.Name) { Foreground = UiKit.TextPrimary, FontWeight = FontWeights.SemiBold });
            if (!string.IsNullOrEmpty(m.Version))
                title.Inlines.Add(new System.Windows.Documents.Run("   " + m.Version) { Foreground = UiKit.TextMuted, FontSize = 12.5 });
            col.Children.Add(title);

            string meta = m.FileName + (string.IsNullOrEmpty(m.Author) ? "" : "  ·  " + Strings.F("settings.tools.by", m.Author))
                        + (m.Loader == "BepInEx" ? "" : "  ·  " + m.Loader);
            col.Children.Add(new TextBlock { Text = meta, Foreground = UiKit.TextMuted, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });

            if (_modStatus.TryGetValue(m.FullPath, out var status))
                col.Children.Add(StatusLine(m, status));

            var icons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            icons.Children.Add(IconButton("\uED25", Strings.T("settings.tools.showInExplorer"), () => Explore(m.FullPath)));   // folder
            icons.Children.Add(IconButton("\uE72C", Strings.T("settings.tools.checkUpdates"), () => CheckModUpdate(m)));        // refresh
            icons.Children.Add(IconButton("\uE74D", Strings.T("settings.tools.delete"), () => DeleteMod(m)));                  // bin

            var dock = new DockPanel();
            DockPanel.SetDock(icons, Dock.Right);
            dock.Children.Add(icons);
            dock.Children.Add(col);
            return new Border
            {
                Background = UiKit.Br(UiKit.RowBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 10, 10), Margin = new Thickness(0, 0, 0, 8), Child = dock
            };
        }

        // The result of this row's last "check for updates": "checking", "uptodate", "unknown", "failed" or "new:<version>".
        private UIElement StatusLine(Mods.InstalledMod m, string status)
        {
            var green = new SolidColorBrush(Color.FromRgb(0x4E, 0xCB, 0x8D));
            if (status.StartsWith("new:"))
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                row.Children.Add(new TextBlock { Text = Strings.F("settings.tools.status.new", status.Substring(4)), Foreground = UiKit.AccentBrush, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
                var entry = _catalogue?.FirstOrDefault(t => SameMod(m, t));
                var download = entry?.Latest?.Downloads?.FirstOrDefault(d => d != null && d.Platform == "windows" && !string.IsNullOrEmpty(d.Url));
                if (download != null) row.Children.Add(SmallButton(Strings.T("settings.tools.download"), () => OpenUrl(download.Url)));
                return row;
            }
            string key = status == "checking" ? "settings.tools.status.checking" : status == "uptodate" ? "settings.tools.status.upToDate"
                       : status == "unknown" ? "settings.tools.status.notInCatalogue" : "settings.tools.failed";
            return new TextBlock { Text = Strings.T(key), Foreground = status == "uptodate" ? (Brush)green : UiKit.TextMuted, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        }

        private static Border IconButton(string glyph, string tooltip, Action onClick)
        {
            var text = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 15, Foreground = UiKit.TextSecondary, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var b = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(7), Background = Brushes.Transparent, BorderBrush = UiKit.StrokeBrush,
                BorderThickness = new Thickness(1), Margin = new Thickness(4, 0, 0, 0), Cursor = Cursors.Hand, Child = text
            };
            Tip.Set(b, tooltip);
            b.MouseEnter += (s, e) => { b.Background = UiKit.Br(UiKit.RowBgHover); text.Foreground = UiKit.AccentBrush; };
            b.MouseLeave += (s, e) => { b.Background = Brushes.Transparent; text.Foreground = UiKit.TextSecondary; };
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; onClick(); };
            return b;
        }

        private static void Explore(string path)
        {
            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { }
        }

        private void CheckModUpdate(Mods.InstalledMod m)
        {
            _modStatus[m.FullPath] = "checking";
            BuildTools();
            Task.Run(async () =>
            {
                var rows = await Net.SiteApi.GetPluginsAsync(fresh: true);
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (rows != null) _catalogue = rows;
                    var entry = _catalogue?.FirstOrDefault(t => SameMod(m, t));
                    if (_catalogue == null) _modStatus[m.FullPath] = "failed";
                    else if (entry == null || entry.Latest == null) _modStatus[m.FullPath] = "unknown";
                    else if (Mods.InstalledMods.IsOlder(m.Version, entry.Latest.Version)) _modStatus[m.FullPath] = "new:" + entry.Latest.Version;
                    else _modStatus[m.FullPath] = "uptodate";
                    if (_currentPage == (Action)BuildTools) BuildTools();
                }));
            });
        }

        private void DeleteMod(Mods.InstalledMod m)
        {
            var answer = MessageBox.Show(this, Strings.F("settings.tools.deleteConfirm", m.Name, m.FileName),
                Strings.T("settings.tools.delete"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
            try
            {
                Mods.InstalledMods.Recycle(m);
                _status.Text = Strings.F("settings.tools.deleted", m.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, Strings.F("settings.tools.deleteFailed", m.FileName, ex.Message), Strings.T("settings.tools.delete"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            BuildTools();
        }

        // ── Counters (Settings → Counters): the match effects' boxes ─────────────────────────────

        // Everything about the counters on one page: on/off and the lock, the six places, the boxes'
        // look, and each counter with what it counts, its own switch and its own place (a user's idea,
        // 2026-11-29: refreshes by the refresh button, gold under the game's gold).
        private void BuildCounters()
        {
            _currentPage = BuildCounters;
            var stack = NewPage(Strings.T("settings.counters.title"), sub: true, () => _config.ShowEffectsPanel, v =>
            {
                _config.ShowEffectsPanel = v;
                _status.Text = v ? Strings.T("settings.effects.on") : Strings.T("settings.effects.off");
                Changed();
                UpdateArrangeRow();
            });
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.counters.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap
            });

            stack.Children.Add(GroupHeader(Strings.T("settings.counters.placement"), first: true));
            stack.Children.Add(ToggleRow(Strings.T("settings.counters.lock"), _config.LockEffects, v =>
            {
                _config.LockEffects = v;
                _status.Text = v ? Strings.T("settings.counters.lockOn") : Strings.T("settings.counters.lockOff");
                Changed();
            }));
            stack.Children.Add(ArrangeHudRow(ArrangeTarget.Effects, Strings.T("settings.effects.arrangeTitle")));

            stack.Children.Add(GroupHeader(Strings.T("settings.counters.look")));
            var lookPreview = new Border { Height = 60, Margin = new Thickness(0, 0, 0, 8), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 0, 14, 0), Background = CounterBackdrop() };
            Action paintLook = () =>
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                foreach (var id in new[] { "spell", "gold", "refresh" })
                {
                    var k = Game.MatchEffects.Kind(id);
                    var box = EffectsPanel.Preview(k.IconCard, k.Sample, _config.EffectRounding, _config.EffectTransparency, 1.15);
                    box.Margin = new Thickness(0, 0, 14, 0);
                    row.Children.Add(box);
                }
                lookPreview.Child = row;
            };
            paintLook();
            _modeRefresh.Add(paintLook);
            stack.Children.Add(lookPreview);
            stack.Children.Add(SliderRow(Strings.T("settings.counters.rounding"), 100, () => _config.EffectRounding, v => _config.EffectRounding = v,
                v => v >= 100 ? Strings.T("settings.counters.roundingPill") : v <= 0 ? Strings.T("settings.counters.roundingCorners") : v + "%",
                v => Strings.T("settings.counters.lookChanged"), null));
            stack.Children.Add(SliderRow(Strings.T("settings.counters.transparency"), 100, () => _config.EffectTransparency, v => _config.EffectTransparency = v,
                v => v + "%", v => Strings.T("settings.counters.lookChanged"), null));

            stack.Children.Add(GroupHeader(Strings.T("settings.counters.list")));
            foreach (var kind in Game.MatchEffects.Kinds) stack.Children.Add(CounterRow(kind));

            ShowPage();
        }

        // A dark stand-in for the game behind the preview boxes, so their see-through part reads as it
        // does over the board.
        private static Brush CounterBackdrop()
        {
            var b = new LinearGradientBrush(Color.FromRgb(0x4A, 0x3A, 0x2A), Color.FromRgb(0x2A, 0x24, 0x1E), 0);
            b.Freeze();
            return b;
        }

        // One counter: its box as a match draws it, its name and what it counts, its switch, its Arrange
        // and, once it has a place of its own, the cross that sends it back to the six.
        private UIElement CounterRow(Game.EffectKind kind)
        {
            string id = kind.Id;
            Func<bool> on = () => !EffectPinCodec.Off(_config.EffectsOff).Contains(id);
            Func<bool> pinned = () => EffectPinCodec.Pins(_config.EffectPins).ContainsKey(id);

            // Two lines (owner, 2026-11-29): the box and the buttons on top, the name and what it counts under them.
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var boxHost = new Border { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            grid.Children.Add(boxHost);

            var text = new StackPanel { Margin = new Thickness(2, 8, 0, 0) };
            text.Children.Add(new TextBlock { Text = Strings.T("counters." + id + ".name"), Foreground = UiKit.TextPrimary, FontSize = 15, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = Strings.T("counters." + id + ".desc"), Foreground = UiKit.TextHint, FontSize = SubSize, TextWrapping = TextWrapping.Wrap });
            // "Has its own place" and the cross that gives it up, only once it has one: on the top line,
            // right next to the buttons (owner, 2026-11-29).
            var where = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            where.Children.Add(new TextBlock { Text = Strings.T("settings.counters.ownPlace"), Foreground = UiKit.AccentBrush, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
            var remove = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Margin = new Thickness(6, 0, 0, 0), Cursor = Cursors.Hand,
                Background = UiKit.Br(UiKit.RowBg), BorderBrush = UiKit.AccentBrush, BorderThickness = new Thickness(1),
                Child = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M0 0 L6 6 M6 0 L0 6"), Stroke = UiKit.TextPrimary, StrokeThickness = 1.4,
                    Stretch = Stretch.Uniform, Margin = new Thickness(5)
                }
            };
            where.Children.Add(remove);
            Grid.SetColumn(where, 1);
            grid.Children.Add(where);
            Grid.SetRow(text, 1);
            Grid.SetColumnSpan(text, 3);
            grid.Children.Add(text);

            var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Tip.Set(remove, Strings.T("settings.counters.unpin"));
            remove.MouseLeftButtonUp += (s, e) =>
            {
                var pins = EffectPinCodec.Pins(_config.EffectPins);
                if (!pins.Remove(id)) return;
                _config.EffectPins = EffectPinCodec.WritePins(pins);
                try { EffectsPanel.Log?.Invoke("[effects] " + id + " back to the six places (Settings)"); } catch { }
                _status.Text = Strings.F("settings.counters.unpinned", Strings.T("counters." + id + ".name"));
                Changed();
            };

            var arrangeLbl = new TextBlock { Text = Strings.T("settings.common.arrange"), Foreground = UiKit.TextPrimary, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center };
            var arrange = new Border
            {
                Background = UiKit.Br(UiKit.RowBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Padding = new Thickness(0, 5, 0, 5), Width = 90, Margin = new Thickness(0, 0, 8, 0),
                Cursor = Cursors.Hand, Child = arrangeLbl, VerticalAlignment = VerticalAlignment.Center
            };
            Tip.Set(arrange, Strings.T("settings.counters.arrangeHint"));
            arrange.MouseLeftButtonUp += (s, e) =>
            {
                if (!_config.ShowEffectsPanel || !on()) return;
                ArrangeSession.Counter = id;
                SetArrange(ArrangeTarget.EffectPin);
            };
            controls.Children.Add(arrange);

            controls.Children.Add(TogglePill(on(), v =>
            {
                var off = EffectPinCodec.Off(_config.EffectsOff);
                if (v) off.Remove(id); else off.Add(id);
                var ordered = new List<string>();
                foreach (var k in Game.MatchEffects.Kinds) if (off.Contains(k.Id)) ordered.Add(k.Id);
                _config.EffectsOff = EffectPinCodec.WriteOff(ordered);
                _status.Text = Strings.F(v ? "settings.counters.shown" : "settings.counters.hidden", Strings.T("counters." + id + ".name"));
                Changed();
            }, width: 74, get: on));
            Grid.SetColumn(controls, 2);
            grid.Children.Add(controls);

            var rowBorder = new Border
            {
                Background = UiKit.Br(UiKit.RowBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6), Child = grid
            };
            Action repaint = () =>
            {
                bool isOn = on(), isPinned = pinned();
                var box = EffectsPanel.Preview(kind.IconCard, kind.Sample, _config.EffectRounding, _config.EffectTransparency);
                box.Opacity = isOn ? 1 : 0.4;
                boxHost.Child = box;
                where.Visibility = isPinned ? Visibility.Visible : Visibility.Collapsed;
                bool canArrange = isOn && _config.ShowEffectsPanel;
                arrange.IsEnabled = canArrange;
                arrange.Opacity = canArrange ? 1 : 0.5;
                arrange.Cursor = canArrange ? Cursors.Hand : Cursors.Arrow;
            };
            repaint();
            _modeRefresh.Add(repaint);
            return rowBorder;
        }


        // What stays on screen during a match besides the leaderboard's own things: the turn counter,
        // the lobby's minion types, and how those boxes join one another.
        private void BuildPanels()
        {
            _currentPage = BuildPanels;
            var stack = NewPage(Strings.T("settings.panels.title"), sub: true);
            // Two sub-tabs: the panels, and the card previews (owner, 2026-12-02: their pictures pushed the rest down).
            if (PanelsSubTabs(stack)) { ShowPage(); return; }

            stack.Children.Add(GroupHeader(Strings.T("settings.general.turnCounter"), first: true));
            stack.Children.Add(ToggleRow(Strings.T("settings.general.turnCounter"), _config.ShowTurnCounter, v =>
            {
                _config.ShowTurnCounter = v;
                _status.Text = v ? Strings.T("settings.general.turnCounterOn") : Strings.T("settings.general.turnCounterOff");
                Changed();
            }, demo: _indexing ? null : SettingsDemos.TurnCounter()));

            AddApmRows(stack);

            stack.Children.Add(GroupHeader(Strings.T("settings.panels.typesHeader")));
            stack.Children.Add(ToggleRow(Strings.T("settings.lobbyTribes.label"), _config.ShowLobbyTribes, v =>
            {
                _config.ShowLobbyTribes = v;
                _status.Text = v ? Strings.T("settings.lobbyTribes.on") : Strings.T("settings.lobbyTribes.off");
                Changed();
            }));

            // Rows x columns: the captions are the same in every language.
            var typesLayout = CycleRow(Strings.T("settings.lobbyTribes.layout"),
                new[] { "1x5", "5x1", "2x3", "3x2" },
                new[] { "1 × 5", "5 × 1", "2 × 3", "3 × 2" },
                new[]
                {
                    Strings.T("settings.lobbyTribes.layoutRow"), Strings.T("settings.lobbyTribes.layoutColumn"),
                    Strings.T("settings.lobbyTribes.layoutTwoRows"), Strings.T("settings.lobbyTribes.layoutThreeRows")
                },
                () => _config.LobbyTribesLayout, v => _config.LobbyTribesLayout = v);
            FollowPart(typesLayout, () => _config.ShowLobbyTribes);
            stack.Children.Add(typesLayout);

            var typesStyle = CycleRow(Strings.T("settings.lobbyTribes.style"),
                new[] { "IconsText", "Icons", "Text" },
                new[]
                {
                    Strings.T("settings.lobbyTribes.styleBoth"), Strings.T("settings.lobbyTribes.styleIcons"),
                    Strings.T("settings.lobbyTribes.styleText")
                },
                new[]
                {
                    Strings.T("settings.lobbyTribes.styleIconsTextHint"), Strings.T("settings.lobbyTribes.styleIconsHint"),
                    Strings.T("settings.lobbyTribes.styleTextHint")
                },
                () => _config.LobbyTribesStyle == "Icons" || _config.LobbyTribesStyle == "Text" ? _config.LobbyTribesStyle : "IconsText",
                v => _config.LobbyTribesStyle = v);
            FollowPart(typesStyle, () => _config.ShowLobbyTribes);
            stack.Children.Add(typesStyle);

            var typesBanned = ToggleRow(Strings.T("settings.lobbyTribes.banned"), _config.ShowBannedTribes, v =>
            {
                _config.ShowBannedTribes = v;
                _status.Text = v ? Strings.T("settings.lobbyTribes.bannedOn") : Strings.T("settings.lobbyTribes.bannedOff");
                Changed();
            });
            FollowPart(typesBanned, () => _config.ShowLobbyTribes);
            stack.Children.Add(typesBanned);

            if (!_indexing)
            {
                Action redrawTypes;
                stack.Children.Add(SettingsDemos.LobbyTypes(_config, out redrawTypes));
                _modeRefresh.Add(redrawTypes);
            }

            stack.Children.Add(GroupHeader(Strings.T("settings.panels.assembleHeader")));
            stack.Children.Add(ToggleRow(Strings.T("settings.general.assemble"), _config.AssemblePanels, v =>
            {
                _config.AssemblePanels = v;
                _status.Text = v ? Strings.T("settings.general.assembleOn") : Strings.T("settings.general.assembleOff");
                Changed();
            }));
            var matchSizes = CycleRow(Strings.T("settings.general.assembleFit"),
                new[] { "Stretch", "Scale", "None" },
                new[] { Strings.T("settings.general.assembleFitStretch"), Strings.T("settings.general.assembleFitScale"), Strings.T("settings.general.assembleFitNone") },
                new[] { Strings.T("settings.general.assembleFitStretchHint"), Strings.T("settings.general.assembleFitOn"), Strings.T("settings.general.assembleFitOff") },
                () => _config.AssembleFit == "Scale" || _config.AssembleFit == "None" ? _config.AssembleFit : "Stretch", v => _config.AssembleFit = v);
            FollowPart(matchSizes, () => _config.AssemblePanels);
            stack.Children.Add(matchSizes);
            if (!_indexing)
            {
                // Drawn again when the join's behaviour changes (assembling on/off, Joined boxes).
                var assembleHost = new Border();
                string assembleSig = null;
                Action drawAssemble = () =>
                {
                    string sig = _config.AssemblePanels + "|" + _config.AssembleFit;
                    if (sig == assembleSig) return;
                    assembleSig = sig;
                    try { assembleHost.Child = SettingsDemos.Assemble(_config); } catch { }
                };
                drawAssemble();
                stack.Children.Add(assembleHost);
                _modeRefresh.Add(drawAssemble);
            }
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.general.assembleTip"), Foreground = UiKit.TextHint, FontSize = DescSize,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -6, 0, 12)
            });

            ShowPage();
        }

        // Customization: the frame the floating boxes wear. The designs to pick from, each on a box of its
        // own; then the picked one's settings (those of any frame, then its own), and last the real boxes
        // joined as in a match, wearing it.
        private Action _showSections;       // shows the picked frame's settings and hides the others'; the search calls it too
        private void BuildFramesTab(StackPanel stack)
        {
            stack.Children.Add(GroupHeader(Strings.T("settings.panels.frameHeader"), first: true));
            var tiles = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-4, 4, -4, 0) };
            foreach (string name in PanelFrame.Names) tiles.Children.Add(FrameTile(name));
            stack.Children.Add(tiles);

            // A picked frame's settings: what every frame has, then what only this one has. Another frame's are not on the
            // page at all, unless the search looks for one of them.
            var sections = new List<Action>();
            Func<Func<bool>, StackPanel> section = worn =>
            {
                var body = new StackPanel();
                sections.Add(() =>
                {
                    bool on = worn(), sought = false;
                    if (!on && _term.Length > 0)
                    {
                        var text = new System.Text.StringBuilder();
                        Collect(body, text);
                        sought = HoldsText(text.ToString().ToLowerInvariant(), _term);
                    }
                    body.Visibility = on || sought ? Visibility.Visible : Visibility.Collapsed;
                    body.IsEnabled = on;
                });
                stack.Children.Add(body);
                return body;
            };
            Func<int, string> applied = v => Strings.T("settings.panels.frameChanged");

            var look = section(() => PanelFrame.Names.Contains(_config.PanelFrame) && _config.PanelFrame != "None");
            look.Children.Add(GroupHeader(Strings.T("settings.panels.frameLook")));
            look.Children.Add(ToggleRow(Strings.T("settings.panels.frameAnimated"), _config.PanelFrameAnimated, v =>
            {
                _config.PanelFrameAnimated = v;
                _status.Text = Strings.T(!v ? "settings.panels.frameAnimatedOff" : _config.PanelFrame == "Grove" ? "settings.panels.frameAnimatedOn" : "settings.panels.frameAnimatedGlow");
                Changed();
            }));
            look.Children.Add(SliderRow(Strings.T("settings.panels.frameTransparency"), 80,
                () => Clamp(_config.PanelFrameTransparency, 0, 80), v => _config.PanelFrameTransparency = v, v => v + "%", applied, null));
            // 60% to 130% of the design's own size, in steps of 5.
            look.Children.Add(SliderRow(Strings.T("settings.panels.frameSize"), 14,
                () => Clamp((int)Math.Round((_config.PanelFrameWeight - 0.6) / 0.05), 0, 14), v => _config.PanelFrameWeight = Math.Round(0.6 + v * 0.05, 2),
                v => (60 + v * 5) + "%", applied, null));

            Func<string, bool> has = word => Array.IndexOf((_config.PanelFrameOff ?? "").Split(','), word) < 0;
            foreach (string design in PanelFrame.Names)
            {
                string[] parts = PanelFrame.PartsOf(design);
                if (parts.Length == 0 && !PanelFrame.HasGrowth(design)) continue;
                string of = design;
                var own = section(() => _config.PanelFrame == of);
                own.Children.Add(GroupHeader(Strings.F("settings.panels.frameDetails", Strings.T("settings.panels.frame." + design))));
                foreach (string part in parts)
                {
                    string word = design + "." + part;
                    var row = ToggleRow(Strings.T("settings.panels.framePart." + word), has(word), v =>
                    {
                        var off = (_config.PanelFrameOff ?? "").Split(',').Where(w => w.Length > 0 && w != word).ToList();
                        if (!v) off.Add(word);
                        _config.PanelFrameOff = string.Join(",", off);
                        _status.Text = Strings.T("settings.panels.frameChanged");
                        Changed();
                    }, () => has(word));
                    own.Children.Add(row);
                }
                if (PanelFrame.HasGrowth(design))
                    // 25% to 150% of what the design grows by itself, in steps of 25.
                    own.Children.Add(SliderRow(Strings.T("settings.panels.frameGrowth"), 5,
                        () => Clamp((int)Math.Round((_config.PanelFrameGrowth - 25) / 25.0), 0, 5), v => _config.PanelFrameGrowth = 25 + v * 25,
                        v => (25 + v * 25) + "%", applied, null));
            }
            _showSections = () => { foreach (var show in sections) show(); };
            _showSections();
            _modeRefresh.Add(_showSections);

            if (!_indexing)
            {
                // The boxes as a match joins them, drawn again when the frame's reach changes (they keep room for it).
                var host = new Border { Margin = new Thickness(0, 8, 0, 0) };
                string shown = null;
                Action draw = () =>
                {
                    string sig = _config.PanelFrame + "|" + _config.PanelFrameWeight;
                    if (sig == shown) return;
                    shown = sig;
                    try { host.Child = PanelsPreview(); } catch { }
                };
                draw();
                stack.Children.Add(host);
                _modeRefresh.Add(draw);
            }
        }

        // One design: a lobby types box wearing it, its name under it. A click picks it.
        private UIElement FrameTile(string name)
        {
            // The name along the bottom, the box in the middle of what is left, so the names of a row stand level.
            var column = new DockPanel();
            var label = new TextBlock
            {
                Text = Strings.T("settings.panels.frame." + name), FontSize = 13.5, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8)
            };
            DockPanel.SetDock(label, Dock.Bottom);
            column.Children.Add(label);
            Action makeRoom = null;
            if (!_indexing)
            {
                Action unused;
                var demo = new PluginConfig { LobbyTribesLayout = "1x5", LobbyTribesStyle = "Icons", ShowLobbyTribes = true, ShowBannedTribes = false };
                var box = LobbyTribesPanel.Preview(demo, out unused) as Border;
                if (box != null)
                {
                    PanelFrame.SetDesign(box, name);
                    // On a canvas: scaled, the box can come out a hair smaller than it asks for, and is then cut at its own edge, frame and all.
                    box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    var seat = new Canvas { Width = box.DesiredSize.Width, Height = box.DesiredSize.Height };
                    seat.Children.Add(box);
                    var framed = new Border { Child = seat, LayoutTransform = new ScaleTransform(0.8, 0.8) };
                    // Room around the box for the frame, which takes none of its own and grows with the size setting.
                    makeRoom = () =>
                    {
                        double room = Math.Max(0, PanelFrame.OutsetOf(name, seat.Width, seat.Height) - 20);
                        framed.Padding = new Thickness(26 + room, 24 + room, 26 + room, 22 + room);
                    };
                    // Never wider than the tile: what does not fit is drawn smaller.
                    column.Children.Add(new Viewbox { Child = framed, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                }
            }
            var tile = new Border
            {
                Child = column, Margin = new Thickness(4), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1.5),
                Background = UiKit.Br(UiKit.RowBg), Cursor = Cursors.Hand
            };
            Action repaint = () =>
            {
                string current = PanelFrame.Names.Contains(_config.PanelFrame) ? _config.PanelFrame : "None";
                bool picked = current == name;
                tile.BorderBrush = picked ? UiKit.AccentBrush : UiKit.StrokeBrush;
                label.Foreground = picked ? UiKit.AccentBrush : UiKit.TextSecondary;
                makeRoom?.Invoke();
            };
            repaint();
            _modeRefresh.Add(repaint);
            tile.MouseLeftButtonUp += (s, e) =>
            {
                _config.PanelFrame = name;
                _status.Text = Strings.T(name == "None" ? "settings.panels.frameNoneHint" : "settings.panels.frameHint");
                Changed();
            };
            return tile;
        }

        private void BuildCardSearch()
        {
            _currentPage = BuildCardSearch;
            var stack = NewPage(Strings.T("settings.cardSearch.title"), sub: true);
            AddCardBarRows(stack);
            stack.Children.Add(GroupHeader(Strings.T("settings.cardSearch.windowHeader")));

            if (!_indexing)
            {
                Func<string> state = () => _config.BrowserKey + "|" + _config.DragFromDetail + "|" + _config.DragFromGrid + "|" + _config.HideDraggedWithApp;
                string shown = state();
                var flow = new ContentControl { Content = SettingsDemos.SearchFlow(_config, _store), Focusable = false };
                stack.Children.Add(flow);
                _modeRefresh.Add(() =>
                {
                    if (shown == state()) return;
                    shown = state();
                    flow.Content = SettingsDemos.SearchFlow(_config, _store);
                });
            }

            stack.Children.Add(GroupHeader(Strings.T("settings.cardSearch.keysHeader")));
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.cardSearch.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, Margin = new Thickness(0, 0, 0, 12),
                TextWrapping = TextWrapping.Wrap
            });

            stack.Children.Add(KeyRow("browser", Strings.T("settings.cardSearch.keyOpenOverlay")));
            stack.Children.Add(KeyRow("golden", Strings.T("settings.cardSearch.keyToggleGolden")));
            stack.Children.Add(KeyRow("focus", Strings.T("settings.cardSearch.keyFocusSearch")));

            stack.Children.Add(GroupHeader(Strings.T("settings.cardSearch.gameHeader")));
            // Arrange sits on the switch's own line: switching the button on shows at once that it can be placed.
            var arrangeSearch = ArrangeButton(ArrangeTarget.SearchButton);
            arrangeSearch.Margin = new Thickness(0, 0, 8, 0);
            stack.Children.Add(ToggleRow(Strings.T("settings.cardSearch.searchButton"), _config.ShowSearchButton, v =>
            {
                _config.ShowSearchButton = v;
                _status.Text = v
                    ? Strings.T("settings.cardSearch.searchButtonOn")
                    : Strings.T("settings.cardSearch.searchButtonOff");
                Changed();
                UpdateArrangeRow();
            }, demo: arrangeSearch));

            stack.Children.Add(ToggleRow(Strings.T("settings.cardSearch.showDuos"), _config.ShowDuos, v =>
            {
                _config.ShowDuos = v;
                _status.Text = v ? Strings.T("settings.cardSearch.showDuosOn") : Strings.T("settings.cardSearch.showDuosOff");
                Changed();
            }));

            stack.Children.Add(GroupHeader(Strings.T("settings.cardSearch.floatingHeader")));
            stack.Children.Add(ToggleRow(Strings.T("settings.cardSearch.dragFromDetail"), _config.DragFromDetail, v =>
            {
                _config.DragFromDetail = v;
                _status.Text = v
                    ? Strings.T("settings.cardSearch.dragFromDetailOn")
                    : Strings.T("settings.cardSearch.dragFromDetailOff");
                Changed();
            }));

            stack.Children.Add(ToggleRow(Strings.T("settings.cardSearch.dragFromGrid"), _config.DragFromGrid, v =>
            {
                _config.DragFromGrid = v;
                _status.Text = v
                    ? Strings.T("settings.cardSearch.dragFromGridOn")
                    : Strings.T("settings.cardSearch.dragFromGridOff");
                Changed();
            }));

            stack.Children.Add(ToggleRow(Strings.T("settings.cardSearch.hideDraggedWithApp"), _config.HideDraggedWithApp, v =>
            {
                _config.HideDraggedWithApp = v;
                _status.Text = v
                    ? Strings.T("settings.cardSearch.hideDraggedWithAppOn")
                    : Strings.T("settings.cardSearch.hideDraggedWithAppOff");
                Changed();
            }));

            stack.Children.Add(GroupHeader(Strings.T("settings.cardSearch.artHeader")));
            stack.Children.Add(ArtFolderRow());

            ShowPage();
        }

        private void BuildTrinkets()
        {
            _currentPage = BuildHuds; _hudTab = 0; HudGroup();
            var stack = NewPage(Strings.T("settings.trinkets.title"), sub: true, () => _config.ShowTrinkets, v =>
            {
                _config.ShowTrinkets = v;
                _status.Text = v ? Strings.T("settings.trinkets.on") : Strings.T("settings.trinkets.off");
                Changed();
                UpdateArrangeRow();
            });

            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.trinkets.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });

            stack.Children.Add(HudPreviewBlock(isAnomaly: false));

            stack.Children.Add(ArrangeHudRow(ArrangeTarget.Trinkets, Strings.T("settings.trinkets.arrangeTitle")));

            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.trinkets.footer"),
                Foreground = UiKit.TextHint, FontSize = SubSize, Margin = new Thickness(0, 8, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });

            ShowPage();
        }

        private void BuildBoards()
        {
            _currentPage = BuildBoards;
            var stack = NewPage(Strings.T("settings.boards.label"), sub: true, () => _config.ShowOpponentBoards, v =>
            {
                _config.ShowOpponentBoards = v;
                _status.Text = v ? Strings.T("settings.boards.on") : Strings.T("settings.boards.off");
                Changed();
                UpdateArrangeRow();
            });

            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.boards.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });

            stack.Children.Add(ToggleRow(Strings.T("settings.boards.pin"), _config.BoardPinOnClick, v =>
            {
                _config.BoardPinOnClick = v;
                _status.Text = v ? Strings.T("settings.boards.pinOn") : Strings.T("settings.boards.pinOff");
                Changed();
            }));

            // What hovering and clicking a portrait do, by the switch above, over a real game frame with
            // the real sample board and card render (it replaces the separate sample-board picture this
            // page had); redrawn when the switch flips.
            if (!_indexing)
            {
                Func<bool, object> make = pin => { try { return SettingsDemos.BoardsHover(pin, _config, _store); } catch { return null; } };
                bool shownPin = _config.BoardPinOnClick;
                var hover = new ContentControl { Content = make(shownPin), Focusable = false };
                stack.Children.Add(hover);
                _modeRefresh.Add(() =>
                {
                    if (shownPin == _config.BoardPinOnClick) return;
                    shownPin = _config.BoardPinOnClick;
                    hover.Content = make(shownPin);
                });
            }

            stack.Children.Add(ArrangeHudRow(ArrangeTarget.Boards, Strings.T("settings.boards.arrangeTitle")));
            ShowPage();
        }

        private void BuildAnomaly()
        {
            _currentPage = BuildHuds; _hudTab = 1; HudGroup();
            var stack = NewPage(Strings.T("settings.anomaly.title"), sub: true, () => _config.ShowAnomaly, v =>
            {
                _config.ShowAnomaly = v;
                _status.Text = v ? Strings.T("settings.anomaly.on") : Strings.T("settings.anomaly.off");
                Changed();
                UpdateArrangeRow();
            });

            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.anomaly.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });

            stack.Children.Add(HudPreviewBlock(isAnomaly: true));

            stack.Children.Add(ArrangeHudRow(ArrangeTarget.Anomaly, Strings.T("settings.anomaly.arrangeTitle")));

            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.anomaly.footer"),
                Foreground = UiKit.TextHint, FontSize = SubSize, Margin = new Thickness(0, 8, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });

            ShowPage();
        }

        // The lobby's Deity kept on the game's Deity coin all match (Ui\DeityCoin.cs).
        private void BuildDeity()
        {
            _currentPage = BuildHuds; _hudTab = 3; HudGroup();
            var stack = NewPage(Strings.T("settings.deity.title"), sub: true, () => _config.DeityPin, v =>
            {
                _config.DeityPin = v;
                _status.Text = v ? Strings.T("settings.deity.on") : Strings.T("settings.deity.off");
                Changed();
            });

            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.deity.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });

            stack.Children.Add(new Border
            {
                Child = DeityCoin.Sample(_store, 394), HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(6), ClipToBounds = true
            });

            ShowPage();
        }

        private void BuildMmr()
        {
            _currentPage = BuildMmr;
            var stack = NewPage(Strings.T("settings.mmr.title"), sub: true, () => _config.ShowOpponentMmr, v =>
            {
                _config.ShowOpponentMmr = v;
                _status.Text = v ? Strings.T("settings.mmr.on") : Strings.T("settings.mmr.off");
                Changed();
                UpdateArrangeRow();
            });

            // ── What goes where ──────────────────────────────────────────────────────────────
            // No surface switches: each part names its place, and a surface draws when something is
            // assigned to it. The arrange button follows, so the setters have to tell it.
            stack.Children.Add(GroupHeader(Strings.T("settings.mmr.placementHeader"), first: true));

            stack.Children.Add(LocationRow(Strings.T("settings.mmr.rating"), "mmr",
                () => _config.OpponentMmrMode, v => _config.OpponentMmrMode = v));
            stack.Children.Add(LocationRow(Strings.T("settings.mmr.tiers"), "tiers",
                () => _config.TavernTierMode, v => _config.TavernTierMode = v));
            stack.Children.Add(LocationRow(Strings.T("settings.mmr.types"), "types",
                () => _config.OpponentTribeMode, v => _config.OpponentTribeMode = v));
            stack.Children.Add(LocationRow(Strings.T("settings.mmr.names"), "names",
                () => _config.OpponentNameMode, v => _config.OpponentNameMode = v));

            // ── Details ───────────────────────────────────────────────────────────────────────
            // Each detail belongs to one of the parts above and locks when that part is nowhere: the
            // name type to the names, today's delta to the rating.
            stack.Children.Add(GroupHeader(Strings.T("settings.mmr.detailsHeader")));

            var nameType = CycleRow(Strings.T("settings.mmr.nameType"),
                new[] { "Battletags", "Heroes" },
                new[] { Strings.T("settings.mmr.nameTypeBattletags"), Strings.T("settings.mmr.nameTypeHeroes") },
                new[] { Strings.T("settings.mmr.nameTypeBattletagsHint"), Strings.T("settings.mmr.nameTypeHeroesHint") },
                () => _config.OpponentNameType, v => _config.OpponentNameType = v);
            FollowPart(nameType, () => _config.NamesOnPortraits || _config.NamesInPanel);
            stack.Children.Add(nameType);

            var deltas = ToggleRow(Strings.T("settings.mmr.deltas"), _config.ShowMmrDeltas, v =>
            {
                _config.ShowMmrDeltas = v;
                _status.Text = v ? Strings.T("settings.mmr.deltasOn") : Strings.T("settings.mmr.deltasOff");
                Changed();
            });
            FollowPart(deltas, () => _config.MmrOnPortraits || _config.MmrInPanel);
            stack.Children.Add(deltas);

            stack.Children.Add(ToggleRow(Strings.T("settings.mmr.lastOpponent"), _config.ShowLastOpponent, v =>
            {
                _config.ShowLastOpponent = v;
                _status.Text = v
                    ? Strings.T("settings.mmr.lastOpponentOn")
                    : Strings.T("settings.mmr.lastOpponentOff");
                Changed();
            }));

            stack.Children.Add(ToggleRow(Strings.T("settings.mmr.dimDead"), _config.DimDeadPlayers, v =>
            {
                _config.DimDeadPlayers = v;
                _status.Text = v ? Strings.T("settings.mmr.dimDeadOn") : Strings.T("settings.mmr.dimDeadOff");
                Changed();
            }));

            // ── By the portraits: a size for the name / MMR plate and one for the tier and type
            // icons, shown on the game's own leaderboard. The demonstration follows a slider at once;
            // the game follows when the drag settles (ChangedLive).
            stack.Children.Add(GroupHeader(Strings.T("settings.mmr.portraitsHeader")));
            const int sizeStep = 5;
            _portraitsPreview = new PortraitsPreview(_config, 394);
            Func<string, Func<int>, Action<int>, string, Func<bool>, UIElement> sizeRow = (label, get, set, hint, live) =>
                SliderRow(label, (PluginConfig.MaxPortraitSize - PluginConfig.MinPortraitSize) / sizeStep,
                    () => (get() - PluginConfig.MinPortraitSize) / sizeStep,
                    i => { set(PluginConfig.MinPortraitSize + i * sizeStep); _portraitsPreview?.Refresh(); },
                    i => (PluginConfig.MinPortraitSize + i * sizeStep) + "%",
                    i => hint, live);
            stack.Children.Add(sizeRow(Strings.T("settings.mmr.portraitTextSize"),
                () => _config.PortraitTextSize, v => _config.PortraitTextSize = v, Strings.T("settings.mmr.portraitTextSizeHint"),
                () => _config.MmrOnPortraits || _config.NamesOnPortraits));
            stack.Children.Add(sizeRow(Strings.T("settings.mmr.portraitIconSize"),
                () => _config.PortraitIconSize, v => _config.PortraitIconSize = v, Strings.T("settings.mmr.portraitIconSizeHint"),
                () => PluginConfig.OnPortraits(_config.TavernTierMode) || PluginConfig.OnPortraits(_config.OpponentTribeMode)));
            stack.Children.Add(_portraitsPreview.Root);
            _modeRefresh.Add(() => _portraitsPreview?.Refresh());

            stack.Children.Add(Separator());

            // A real panel, at the size it renders in game, over a live frame of the game when it is
            // running. Sized to the page width so the crop stays 16:9.
            _mmrPreview = new MmrPanelPreview(_config, 394, 222);
            stack.Children.Add(TabSwitch(new[] { Strings.T("settings.mmr.previewSolo"), Strings.T("settings.mmr.previewDuos") }, 0, i => _mmrPreview?.SetDuos(i == 1)));
            stack.Children.Add(PreviewBlock(_mmrPreview.Root, () => _mmrPreview?.Refresh(),
                () => _config.PanelInUse,
                () =>
                {
                    _config.OpponentMmrMode = _config.MmrOnPortraits ? "Both" : "Panel";
                    AfterEnable(Strings.T("settings.mmr.panelOnShort"));
                }));

            stack.Children.Add(ArrangeHudRow(ArrangeTarget.MmrPanel, Strings.T("settings.mmr.arrangeTitle")));

            ShowPage();
        }

        // The live HUD preview block: one real card at its real size, sized to the page width. No
        // off-treatment of its own — the only switch that hides this HUD is the page's master, and the
        // whole body already dims and locks under it.
        private UIElement HudPreviewBlock(bool isAnomaly)
        {
            _hudPreview = new HudPreview(_config, _store, isAnomaly, 394);
            _pageRefresh = () => _hudPreview?.Refresh();
            return _hudPreview.Root;
        }

        // A detail row that is greyed and locked while the part it belongs to shows nowhere; repainted
        // with every carousel step, like the master ring.
        private void FollowPart(UIElement row, Func<bool> live)
        {
            Action paint = () =>
            {
                bool on = live();
                row.IsEnabled = on;
                row.IsHitTestVisible = on;
                row.Opacity = on ? 1.0 : 0.42;
            };
            paint();
            _modeRefresh.Add(paint);
        }

        // One Portraits/Sidebar/Both/Off row. Its hints live under settings.mmr.<hintPrefix>*Hint.
        private UIElement LocationRow(string label, string hintPrefix, Func<string> get, Action<string> set) =>
            CycleRow(label,
                new[] { "Portraits", "Panel", "Both", "Off" },
                new[]
                {
                    Strings.T("settings.mmr.locPortraits"), Strings.T("settings.mmr.locPanel"),
                    Strings.T("settings.mmr.locBoth"), Strings.T("settings.mmr.locOff")
                },
                new[]
                {
                    Strings.T("settings.mmr." + hintPrefix + "PortraitsHint"),
                    Strings.T("settings.mmr." + hintPrefix + "PanelHint"),
                    Strings.T("settings.mmr." + hintPrefix + "BothHint"),
                    Strings.T("settings.mmr." + hintPrefix + "OffHint")
                },
                get, v => { set(v); UpdateArrangeRow(); });

        private void BuildDarkGifts()
        {
            _currentPage = BuildHuds; _hudTab = 2; HudGroup();
            var stack = NewPage(Strings.T("settings.darkGifts.title"), sub: true, () => _config.ShowDarkGifts, v =>
            {
                _config.ShowDarkGifts = v;
                _status.Text = v ? Strings.T("settings.darkGifts.on") : Strings.T("settings.darkGifts.off");
                Changed();
                UpdateArrangeRow();
            });

            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.darkGifts.intro"),
                Foreground = UiKit.TextHint, FontSize = DescSize, Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });

            stack.Children.Add(ModeRow("Both", Strings.T("settings.darkGifts.modeBoth"),
                Strings.T("settings.darkGifts.modeBothDesc")));
            stack.Children.Add(ModeRow("Gifts", Strings.T("settings.darkGifts.modeGifts"),
                Strings.T("settings.darkGifts.modeGiftsDesc")));
            stack.Children.Add(ModeRow("Minions", Strings.T("settings.darkGifts.modeMinions"),
                Strings.T("settings.darkGifts.modeMinionsDesc")));

            stack.Children.Add(SliderRow(Strings.T("settings.darkGifts.poolCount"), PluginConfig.MaxDarkGiftPool,
                () => _config.DarkGiftPoolCount,
                v => _config.DarkGiftPoolCount = v,
                v => v == 0 ? Strings.T("settings.darkGifts.poolTribeOnly") : v.ToString(),
                v => v == 0
                    ? Strings.T("settings.darkGifts.poolZeroHint")
                    : Strings.F("settings.darkGifts.poolHint", v),
                // The gift list on its own never draws the pool, so there is nothing for this to size.
                () => !string.Equals(_config.DarkGiftMode, "Gifts", StringComparison.OrdinalIgnoreCase)));

            stack.Children.Add(Separator());

            // The real panel, in the selected mode. The turn is the one thing a preview cannot know and
            // the thing that changes the panel most, so it is a switch rather than a fixed guess.
            _giftPreview = new DarkGiftPreview(_config, _store, 394);
            _pageRefresh = () => _giftPreview?.Refresh();
            stack.Children.Add(_giftPreview.Root);

            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.darkGifts.footer"),
                Foreground = UiKit.TextHint, FontSize = SubSize, Margin = new Thickness(0, 8, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });

            ShowPage();
        }

        // ── Updates ───────────────────────────────────────────────────────────────────────────

        // Short line for the main-page category row — recomputed each time BuildMain runs (including
        // the live refresh RefreshUpdateStatus triggers while this page is the active one).
        private string UpdatesHint()
        {
            if (_updateNotice != null && _updateNotice.AvailableForDownload)
                return Strings.F("settings.updates.availableHint", _updateNotice.AvailableVersion);
            return Strings.F("settings.updates.currentHint", _currentVersion);
        }

        // What the toolkit tells the site about the player's matches.
        private void BuildMatchData()
        {
            _currentPage = BuildMatchData;
            var stack = NewPage(Strings.T("settings.share.header"), sub: true);
            stack.Children.Add(ToggleRow(Strings.T("settings.share.label"), _config.ShareMatchData, v =>
            {
                _config.ShareMatchData = v;
                _status.Text = v ? Strings.T("settings.share.on") : Strings.T("settings.share.off");
                Changed();
            }));
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.share.hint"), Foreground = UiKit.TextHint, FontSize = DescSize,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
            });

            // Everyone's statistics: a plain page of the site. Shown once the site has it.
            if (!string.IsNullOrEmpty(Game.MatchLink.CommunityUrl) || _indexing)
            {
                var open = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 6) };
                open.Children.Add(LinkButton(Strings.T("settings.share.community"), StatsGlyph, UiKit.AccentBrush,
                    Color.FromRgb(0x24, 0x2E, 0x42), Color.FromRgb(0x16, 0x1C, 0x28), UiKit.Accent, Color.FromRgb(0xFF, 0xD9, 0x7A), UiKit.TextPrimary, () =>
                {
                    OpenUrl(Game.MatchLink.CommunityUrl);
                    _status.Text = Strings.T("settings.share.statsOpened");
                }));
                stack.Children.Add(open);
                stack.Children.Add(new TextBlock
                {
                    Text = Strings.T("settings.share.communityHint"), Foreground = UiKit.TextHint, FontSize = DescSize,
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
                });
            }

            // "My account": the player's own matches, behind a sign-in on the site, which also ties this
            // install to that account. Shown once the site has it.
            if (Game.MatchLink.Available || _indexing)
            {
                bool asking = false;
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 6) };
                row.Children.Add(LinkButton(Strings.T("settings.share.stats"), AccountGlyph, Brushes.White,
                    AccountBlue, AccountBlueDeep, AccountRim, Color.FromRgb(0x6C, 0xC0, 0xFF), Brushes.White, () =>
                {
                    if (asking) return;
                    asking = true;
                    _status.Text = Strings.T("settings.share.statsOpening");
                    System.Threading.Tasks.Task.Run(async () =>
                    {
                        string url = null;
                        try { url = await Game.MatchLink.RequestAsync(PluginConfig.DataDir, _currentVersion).ConfigureAwait(false); } catch { }
                        _ = Dispatcher.BeginInvoke(new Action(() =>
                        {
                            asking = false;
                            if (url != null) { OpenUrl(url); _status.Text = Strings.T("settings.share.statsOpened"); }
                            else _status.Text = Strings.T("settings.share.statsFailed");
                        }));
                    });
                }));
                stack.Children.Add(row);
                stack.Children.Add(new TextBlock
                {
                    Text = Strings.T("settings.share.linkHint"), Foreground = UiKit.TextHint, FontSize = DescSize,
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
                });
            }
            ShowPage();
        }

        /// <summary>The App &amp; updates page at the newest version's notes (the notice after an update opens it): they
        /// start below the window's edge, where they could be missed (owner, 2026-12-17).</summary>
        public void ShowWhatsNew()
        {
            BuildUpdates();
            FreePlace();
            _rowWanted = _firstNote;
        }

        private void BuildUpdates()
        {
            _currentPage = BuildUpdates;
            var stack = NewPage(Strings.T("settings.app.title"), sub: true);
            _onUpdatesPage = true;
            MarkNotesSeen();

            // The install's public ID, small in the page's top-right corner: for the rare player asked to
            // read it out (it finds the reports this toolkit sent; it can't claim them like the install key).
            string publicId = null;
            try { publicId = Game.MatchUploader.ReportId(PluginConfig.DataDir); } catch { }
            if (publicId != null && stack.Children.Count > 0 && stack.Children[0] is DockPanel head)
            {
                var idRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                idRow.Children.Add(new TextBlock
                {
                    Text = Strings.T("settings.app.reportId") + " " + publicId, Foreground = UiKit.TextMuted, FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center
                });
                var glyph = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M4,0 h7 a1,1 0 0 1 1,1 v8 h-1.5 v-7.5 h-6.5 z M0,3 h8 a1,1 0 0 1 1,1 v8 a1,1 0 0 1 -1,1 h-7 a1,1 0 0 1 -1,-1 z"),
                    Fill = UiKit.TextMuted, Width = 11, Height = 12, Stretch = Stretch.Uniform
                };
                var copy = new Border { Child = glyph, Padding = new Thickness(5, 3, 5, 3), Margin = new Thickness(4, 0, 0, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent, CornerRadius = new CornerRadius(4) };
                copy.MouseEnter += (s2, e2) => { copy.Background = UiKit.Br(UiKit.RowBg); glyph.Fill = UiKit.TextPrimary; };
                copy.MouseLeave += (s2, e2) => { copy.Background = Brushes.Transparent; glyph.Fill = UiKit.TextMuted; };
                copy.MouseLeftButtonUp += (s2, e2) =>
                {
                    try { Clipboard.SetText(publicId); _status.Text = Strings.F("settings.app.copied", publicId); } catch { }
                };
                Tip.Set(copy, Strings.T("settings.app.copy"));
                idRow.Children.Add(copy);
                DockPanel.SetDock(idRow, Dock.Right);
                head.Children.Insert(0, idRow);
            }

            // Start-up and the bell first: Start with Windows is the standalone's own switch;
            // the in-game bell carries the update news, so it is placed here.
            bool? autostart = null;
            try { autostart = HsbgCardLookup.Host.HostServices.Shell?.StartWithWindows; } catch { }
            stack.Children.Add(GroupHeader(Strings.T("settings.app.startHeader"), first: true));
            if (autostart.HasValue)
            {
                stack.Children.Add(ToggleRow(Strings.T("settings.autostart.label"), autostart.Value, v =>
                {
                    try { HsbgCardLookup.Host.HostServices.Shell.StartWithWindows = v; } catch { }
                    _status.Text = v ? Strings.T("settings.autostart.on") : Strings.T("settings.autostart.off");
                }));
                stack.Children.Add(new TextBlock
                {
                    Text = Strings.T("settings.autostart.hint"), Foreground = UiKit.TextHint, FontSize = DescSize,
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
                });
            }
            // The bell, and which of its news lights a badge (a kind switched off is still listed in its menu).
            stack.Children.Add(ToggleRow(Strings.T("settings.app.bell"), _config.ShowBell, v =>
            {
                _config.ShowBell = v;
                _status.Text = v ? Strings.T("settings.app.bellOn") : Strings.T("settings.app.bellOff");
                Changed();
            }));
            var bellHint = new TextBlock
            {
                Text = Strings.T("settings.app.bellHint"), Foreground = UiKit.TextHint, FontSize = DescSize,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6)
            };
            FollowPart(bellHint, () => _config.ShowBell);
            stack.Children.Add(bellHint);
            foreach (var kind in new[]
            {
                Tuple.Create("bellUpdates", (Func<bool>)(() => _config.BellUpdates), (Action<bool>)(v => _config.BellUpdates = v)),
                Tuple.Create("bellPatches", (Func<bool>)(() => _config.BellPatchNotes), (Action<bool>)(v => _config.BellPatchNotes = v)),
                Tuple.Create("bellNotices", (Func<bool>)(() => _config.BellAnnouncements), (Action<bool>)(v => _config.BellAnnouncements = v)),
            })
            {
                string key = "settings.app." + kind.Item1;
                var set = kind.Item3;
                var row = ToggleRow(Strings.T(key), kind.Item2(), v =>
                {
                    set(v);
                    _status.Text = Strings.T(v ? key + "On" : key + "Off");
                    Changed();
                });
                if (row is FrameworkElement fe) fe.Margin = new Thickness(18, fe.Margin.Top, fe.Margin.Right, fe.Margin.Bottom);
                FollowPart(row, () => _config.ShowBell);
                stack.Children.Add(row);
            }
            stack.Children.Add(ArrangeHudRow(ArrangeTarget.Bell, Strings.T("settings.app.arrangeBellTitle")));
            stack.Children.Add(ToggleRow(Strings.T("settings.app.settingsButton"), _config.ShowSettingsButton, v =>
            {
                _config.ShowSettingsButton = v;
                _status.Text = v ? Strings.T("settings.app.settingsButtonOn") : Strings.T("settings.app.settingsButtonOff");
                Changed();
            }));

            // The installed version with "Check for updates" beside it, and what the last check said.
            stack.Children.Add(GroupHeader(Strings.T("settings.updates.title")));
            // Installed by itself a day after release, outside a match, without being announced (Update\AutoInstall.cs).
            stack.Children.Add(ToggleRow(Strings.T("settings.updates.auto"), _config.AutoInstallUpdates, v =>
            {
                _config.AutoInstallUpdates = v;
                _status.Text = v ? Strings.T("settings.updates.autoOn") : Strings.T("settings.updates.autoOff");
                Changed();
            }));
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("settings.updates.autoHint"), Foreground = UiKit.TextHint, FontSize = DescSize,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
            });
            _updateActionsHost = new StackPanel();
            stack.Children.Add(_updateActionsHost);
            RepaintUpdateArea();

            // Where the toolkit is (program and data in one folder), and moving all of it elsewhere.
            string folder = null;
            try { folder = HsbgCardLookup.Host.HostServices.Shell?.ToolkitFolder; } catch { }
            if (folder != null)
            {
                stack.Children.Add(GroupHeader(Strings.T("settings.folder.title")));
                stack.Children.Add(ToolkitFolderRow(folder));
            }

            // What each version brought, one card per change.
            AddNotes(stack);

            ShowPage();
        }

        // Called by Plugin whenever the known update state changes (background or manual check) — the
        // same push that drives the F3 banner and the in-game badge, so all three never disagree.
        // Only actually repaints when the Updates sub-page is the one showing; the main page's hint
        // text catches up next time BuildMain runs.
        internal void RefreshUpdateStatus(UpdateNotice notice)
        {
            _updateNotice = notice;
            if (_onUpdatesPage) RepaintUpdateArea();
            else if (_onMainPage) BuildMain();
        }

        private void RepaintUpdateArea()
        {
            if (_updateActionsHost == null) return;
            _updateActionsHost.Children.Clear();

            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true };
            bool offer = _updateNotice != null && _updateNotice.AvailableForDownload;
            if (!offer)
            {
                var check = SmallButton(Strings.T("settings.updates.check"), () =>
                {
                    _status.Text = Strings.T("settings.updates.checking");
                    _checkForUpdates();
                });
                check.Margin = new Thickness(10, 0, 0, 0);
                DockPanel.SetDock(check, Dock.Right);
                line.Children.Add(check);
            }
            line.Children.Add(new TextBlock
            {
                Text = Strings.F("settings.updates.installed", _currentVersion), Foreground = UiKit.TextPrimary, FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center
            });
            _updateActionsHost.Children.Add(line);

            if (offer)
            {
                _updateActionsHost.Children.Add(new TextBlock
                {
                    Text = Strings.F("settings.updates.availableText", _updateNotice.AvailableVersion),
                    Foreground = UiKit.AccentBrush, FontSize = 14, Margin = new Thickness(0, 0, 0, 8),
                    TextWrapping = TextWrapping.Wrap
                });
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
                var notice = _updateNotice;
                row.Children.Add(SmallButton(Strings.T("settings.updates.openDownload"), () => _openDownloadPage(notice)));
                row.Children.Add(SmallButton(Strings.T("settings.updates.skipVersion"), () => _skipUpdate(notice.AvailableVersion)));
                _updateActionsHost.Children.Add(row);
                return;
            }

            // A check runs at every start and every 20 minutes; one that finds nothing new says nothing,
            // so the time of the last one is what there is to tell.
            string msg = _updateNotice?.Message;
            if (msg == null)
            {
                DateTime at;
                msg = DateTime.TryParse(_config.LastUpdateCheckUtc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out at)
                    ? Strings.F("settings.updates.lastChecked", at.ToLocalTime().ToString(at.ToLocalTime().Date == DateTime.Today ? "t" : "g", System.Globalization.CultureInfo.CurrentCulture))
                    : Strings.T("settings.updates.checking");
            }
            _updateActionsHost.Children.Add(new TextBlock
            {
                Text = msg, Foreground = (_updateNotice?.IsError ?? false) ? Brushes.IndianRed : UiKit.TextMuted,
                FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
            });
        }

        // The Match data page's two ways out to the site, each in its own colours: a small picture, then the words.
        private static readonly Geometry StatsGlyph = Geometry.Parse("M0,10 h3.4 v6 h-3.4 z M5.3,5 h3.4 v11 h-3.4 z M10.6,0 h3.4 v16 h-3.4 z");
        private static readonly Geometry AccountGlyph = Geometry.Parse("M7,0 a3.8,3.8 0 1 1 0,7.6 a3.8,3.8 0 1 1 0,-7.6 z M0,16 a7,6.4 0 0 1 14,0 z");
        private static readonly Color AccountBlue = Color.FromRgb(0x10, 0x4E, 0x9E), AccountBlueDeep = Color.FromRgb(0x0A, 0x2A, 0x5C),
            AccountRim = Color.FromRgb(0x14, 0x8E, 0xFF);

        private static Border LinkButton(string text, Geometry glyph, Brush glyphFill, Color top, Color bottom, Color rim, Color rimHover, Brush words, Action onClick)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new System.Windows.Shapes.Path { Data = glyph, Fill = glyphFill, Width = 14, Height = 16, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0) });
            row.Children.Add(new TextBlock { Text = text, Foreground = words, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            var b = new Border
            {
                Background = new LinearGradientBrush(top, bottom, 90), BorderBrush = new SolidColorBrush(rim), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 8, 16, 8), Cursor = Cursors.Hand, Child = row, MinWidth = 170
            };
            b.MouseEnter += (s, e) => b.BorderBrush = new SolidColorBrush(rimHover);
            b.MouseLeave += (s, e) => b.BorderBrush = new SolidColorBrush(rim);
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; onClick?.Invoke(); };
            return b;
        }

        private static Border SmallButton(string text, Action onClick)
        {
            var lbl = new TextBlock { Text = text, Foreground = UiKit.TextPrimary, FontSize = 13.5, HorizontalAlignment = HorizontalAlignment.Center };
            var b = new Border
            {
                Background = UiKit.Br(UiKit.RowBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Padding = new Thickness(12, 6, 12, 6), Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 8, 0), Child = lbl
            };
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; onClick?.Invoke(); };
            return b;
        }

        // ── Row builders ──────────────────────────────────────────────────────────────────────

        /// <summary>Apply a setting change: persist/re-apply it as before, then let the current page
        /// refresh anything live it is showing. Every row handler calls this instead of _onChanged so a
        /// new preview can never be left out of a code path by accident.</summary>
        private void Changed()
        {
            _onChanged();
            // Repaint everything on the page that renders a config value. Without this a control only
            // ever repainted when IT was the thing clicked, so a switch that governs other rows (the
            // page master) left them showing the state they had a moment ago.
            foreach (var r in _modeRefresh) { try { r(); } catch { } }
            try { _pageRefresh?.Invoke(); } catch { }
        }

        /// <summary>
        /// Apply a change that arrives in BURSTS — a slider drag, or a held click on a slider track,
        /// which repeats its step several times a second until the thumb reaches the cursor.
        ///
        /// The caller sets the value and its caption on every tick, so the control itself is exact and
        /// immediate. Everything DOWNSTREAM of the value waits for the burst to end, for two reasons,
        /// both found live:
        ///
        ///   • re-rendering per tick FLICKERS hard — the Dark Gift panel's minion grid re-flows between
        ///     one and four columns as the count crosses a row boundary, and every rebuild reloads its
        ///     card art, so a sweep across the track is a strobe of relayouts;
        ///   • one _onChanged is a config write to disk plus a whole ApplySettings, which re-runs the F3
        ///     overlay's pool and re-applies every feature — a dozen of those for one gesture stuttered
        ///     for seconds while Hearthstone was starting and the disk was already busy.
        ///
        /// Trailing edge, restarted by every tick, so a fast sweep redraws exactly ONCE. The interval is
        /// short enough that a single deliberate step still reads as instant.
        /// </summary>
        private void ChangedLive()
        {
            if (_applyDebounce == null)
            {
                _applyDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                _applyDebounce.Tick += (s, e) => FlushPending();
            }
            _applyPending = true;
            _applyDebounce.Stop();
            _applyDebounce.Start();   // restart on every tick: the timer fires once the burst settles
        }

        /// <summary>Apply a pending live change now. Everything that ends a burst or walks away from one
        /// calls this, so a value can never be left unrendered or unsaved: the drag-release, leaving the
        /// page, and closing the window.</summary>
        private void FlushPending()
        {
            _applyDebounce?.Stop();
            if (!_applyPending) return;
            _applyPending = false;
            Changed();
        }

        /// <summary>Show a built page. The window's height is fixed, so the page fills what is left
        /// under the title bar and scrolls when it is longer.</summary>
        private void ShowPage()
        {
            if (_indexing) return;                // being read for the search, not shown
            KeepPlace();
            var page = new ScrollViewer
            {
                Content = _pageRoot,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var both = new DockPanel { LastChildFill = true };
            var nav = Nav();
            DockPanel.SetDock(nav, Dock.Left);
            both.Children.Add(nav);
            both.Children.Add(page);
            var all = new DockPanel { LastChildFill = true };
            var bar = TitleBar();
            DockPanel.SetDock(bar, Dock.Top);
            all.Children.Add(bar);
            all.Children.Add(both);
            _panel.Child = SettingsChrome.Frame(all);
            TakePlace(page);
            MarkPage();
            if (_term.Length > 0 && !_searchTyping)
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() => { try { _searchBox.Focus(); _searchBox.CaretIndex = _searchBox.Text.Length; } catch { } }));
        }

        // A heading that splits a page into groups. Pages used to be one flat list of toggles, which
        // made it impossible to tell a display SURFACE apart from the CONTENT shown on it.
        private static TextBlock GroupHeader(string text, bool first = false) => UiFont.Head(new TextBlock
        {
            Text = text.ToUpperInvariant(),
            Foreground = UiKit.TextSecondary, FontSize = 12, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, first ? 2 : 14, 0, 7)
        });

        /// <summary>
        /// A compact one-line selector: label on the left, "&#x25c4; value &#x25ba;" on the right, in a box the same
        /// width as the key-binding buttons so every right edge on the page lines up. Replaces stacking
        /// one bordered radio-card per option, which cost ~60px each for a single choice. The caption
        /// always re-reads through <paramref name="get"/> so it can't go stale the way
        /// <see cref="TogglePill"/>'s cached state can.
        /// </summary>
        private UIElement CycleRow(string label, string[] values, string[] captions, string[] hints,
                                   Func<string> get, Action<string> set)
        {
            var dock = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 4) };

            // "‹ value ›" with a dot per choice under the value, the current one lit (owner's pick from
            // the style lab, 2026-11-28: the dots show how many choices there are and where you are).
            var valueLbl = UiFont.Body(new TextBlock
            {
                Foreground = UiKit.TextPrimary, FontSize = 13.5, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
            var pips = new Border[values.Length];
            for (int k = 0; k < pips.Length; k++)
            {
                pips[k] = new Border { Width = 5, Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(2, 0, 2, 0) };
                dots.Children.Add(pips[k]);
            }
            var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            middle.Children.Add(valueLbl);
            middle.Children.Add(dots);

            var back = CycleArrow(false); var fwd = CycleArrow(true);
            var box = new DockPanel { LastChildFill = true, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(back, Dock.Left); DockPanel.SetDock(fwd, Dock.Right);
            box.Children.Add(back); box.Children.Add(fwd); box.Children.Add(middle);
            // As wide as its longest choice in this language, never narrower than the other controls.
            double longest = 0;
            foreach (var c in captions)
            {
                valueLbl.Text = c ?? "";
                valueLbl.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                longest = Math.Max(longest, valueLbl.DesiredSize.Width);
            }
            box.Width = Math.Max(ControlW, Math.Ceiling(longest) + 48) + 22;

            int IndexOf(string v)
            {
                for (int i = 0; i < values.Length; i++)
                    if (string.Equals(values[i], v, StringComparison.OrdinalIgnoreCase)) return i;
                return 0;
            }

            Action repaint = () =>
            {
                int cur = IndexOf(get());
                valueLbl.Text = captions[cur];
                for (int k = 0; k < pips.Length; k++) pips[k].Background = k == cur ? UiKit.AccentBrush : UiKit.StrokeBrush;
            };
            repaint();
            _modeRefresh.Add(repaint);

            Action<int> step = dir =>
            {
                int i = (IndexOf(get()) + dir + values.Length) % values.Length;
                set(values[i]);
                foreach (var r in _modeRefresh) r();
                // The caption has to stay short to fit the shared control width, so the explanation
                // lives here rather than in the box.
                _status.Text = hints != null && i < hints.Length ? hints[i] : label;
                Changed();
            };
            // ONE handler, on the box, and the direction comes from WHERE the release landed — not from
            // which glyph caught the event. The arrow glyphs are a few px wide and nothing captures
            // the mouse, so a quick click that let go a pixel off "◄" used to fall through to the
            // box's forward handler: two lefts + two rights no longer round-tripped (live-reported
            // 2026-09-05). The left arrow's whole strip steps back; the value and the right arrow forward.
            const double backZoneW = CycleArrowW;
            box.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                step(e.GetPosition(box).X < backZoneW ? -1 : +1);
            };
            box.Cursor = Cursors.Hand;

            DockPanel.SetDock(box, Dock.Right);
            dock.Children.Add(box);
            dock.Children.Add(new TextBlock
            {
                Text = label, Foreground = UiKit.TextPrimary, FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center
            });
            return dock;
        }

        private const double CycleArrowW = 26;

        // One of a carousel's arrows: a thin chevron that turns gold under the cursor. It takes no
        // click itself; the carousel decides the direction from where the click landed.
        private static Border CycleArrow(bool forward)
        {
            var glyph = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(forward ? "M0 0 L5 5 L0 10" : "M5 0 L0 5 L5 10"), Stroke = UiKit.TextSecondary, StrokeThickness = 1.8,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            var b = new Border { Width = CycleArrowW, Height = 28, Child = glyph, Background = Brushes.Transparent };
            b.MouseEnter += (s, e) => glyph.Stroke = UiKit.AccentBrush;
            b.MouseLeave += (s, e) => glyph.Stroke = UiKit.TextSecondary;
            return b;
        }

        /// <summary>A small segmented switch (e.g. Solo | Duos). Returns the container; the selected
        /// index is owned by the caller through <paramref name="onPick"/>.</summary>
        private static UIElement TabSwitch(string[] labels, int initial, Action<int> onPick)
        {
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 4) };
            var cells = new Border[labels.Length];
            var texts = new TextBlock[labels.Length];
            int current = initial;

            Action paint = () =>
            {
                for (int i = 0; i < cells.Length; i++)
                {
                    bool sel = i == current;
                    cells[i].Background = sel ? UiKit.Br(UiKit.PanelActive) : UiKit.Br(UiKit.RowBg);
                    cells[i].BorderBrush = sel ? UiKit.AccentBrush : UiKit.StrokeBrush;
                    texts[i].Foreground = sel ? UiKit.AccentBrush : UiKit.TextMuted;
                }
            };

            for (int i = 0; i < labels.Length; i++)
            {
                int idx = i;
                texts[i] = new TextBlock
                {
                    Text = labels[i], FontSize = 12.5, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                cells[i] = new Border
                {
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 6, 0),
                    Cursor = Cursors.Hand, Child = texts[i]
                };
                cells[i].MouseLeftButtonUp += (snd, e) =>
                {
                    e.Handled = true;
                    if (current == idx) return;
                    current = idx;
                    paint();
                    try { onPick(idx); } catch { }
                };
                strip.Children.Add(cells[i]);
            }
            paint();
            return strip;
        }

        private static Border Separator() =>
            new Border { Height = 1, Background = UiKit.StrokeBrush, Margin = new Thickness(0, 6, 0, 12) };

        // A main-page category: title + hint on the left; optional master On/Off pill; a chevron and
        // click-to-open when the category has a sub-page.
        private UIElement CategoryRow(string title, string hint, Func<bool> get, Action<bool> set, Action open, UIElement icon = null)
        {
            var dock = new DockPanel { LastChildFill = true };

            if (open != null)
            {
                var chev = new TextBlock
                {
                    Text = "›", FontSize = 22, Foreground = UiKit.TextMuted,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 2, 2)
                };
                DockPanel.SetDock(chev, Dock.Right);
                dock.Children.Add(chev);
            }
            if (get != null)
            {
                var pill = TogglePill(get(), set, width: 74);
                pill.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(pill, Dock.Right);
                dock.Children.Add(pill);
            }

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            var titleText = new TextBlock { Text = title, Foreground = UiKit.TextPrimary, FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
            if (icon == null) left.Children.Add(titleText);
            else
            {
                // The icon says what the row IS (the language row wears the globe), left of the name.
                if (icon is FrameworkElement fe) { fe.Margin = new Thickness(0, 0, 8, 0); fe.VerticalAlignment = VerticalAlignment.Center; }
                var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
                titleRow.Children.Add(icon);
                titleRow.Children.Add(titleText);
                left.Children.Add(titleRow);
            }
            if (!string.IsNullOrEmpty(hint))
                left.Children.Add(new TextBlock
                {
                    Text = hint, Foreground = UiKit.TextHint, FontSize = SubSize, TextWrapping = TextWrapping.Wrap
                });
            dock.Children.Add(left);

            var row = new Border
            {
                Background = UiKit.Br(UiKit.RowBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 8), Child = dock
            };
            if (open != null)
            {
                row.Cursor = Cursors.Hand;
                row.MouseLeftButtonUp += (s, e) => open();   // the pill marks its clicks Handled
            }
            return row;
        }


        /// <summary>
        /// An integer slider: label and live value on one line, the track under it. The value caption
        /// carries the meaning of the ends (0 reads "Tribe only", not "0"), so the row needs no
        /// sentence explaining itself — the hint goes to the status line on change, like every other
        /// row here.
        ///
        /// The value applies AS IT MOVES — a drag and a held track click behave the same, which they
        /// did not when only the drag deferred. What keeps that affordable is <see cref="ChangedLive"/>:
        /// the label and the preview follow every tick, while the config write behind them waits for
        /// the burst to end.
        /// </summary>
        private UIElement SliderRow(string label, int max, Func<int> get, Action<int> set,
                                    Func<int, string> caption, Func<int, string> hint, Func<bool> enabled)
        {
            var valueLbl = new TextBlock
            {
                Foreground = UiKit.AccentBrush, FontSize = 13.5, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right,
                MinWidth = 70
            };
            var head = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(valueLbl, Dock.Right);
            head.Children.Add(valueLbl);
            head.Children.Add(new TextBlock
            {
                Text = label, Foreground = UiKit.TextPrimary, FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center
            });

            var slider = new Slider
            {
                Minimum = 0, Maximum = max,
                SmallChange = 1, LargeChange = 1,
                TickFrequency = 1, IsSnapToTickEnabled = true,
                Margin = new Thickness(0, 6, 0, 0),
                Focusable = false          // the window routes keys elsewhere; this is a mouse control
            };
            try { slider.Style = SliderStyle(); } catch { }
            slider.Value = Clamp(get(), 0, max);

            var row = new StackPanel { Margin = new Thickness(0, 2, 0, 10) };
            row.Children.Add(head);
            row.Children.Add(slider);

            bool suppress = false;
            Action repaint = () =>
            {
                suppress = true;
                int v = Clamp(get(), 0, max);
                if (Math.Abs(slider.Value - v) > 0.01) slider.Value = v;
                suppress = false;
                valueLbl.Text = caption(v);
                bool on = enabled == null || enabled();
                row.Opacity = on ? 1.0 : 0.45;
                row.IsEnabled = on;
            };
            slider.ValueChanged += (s, e) =>
            {
                // A repaint assigning Value must not apply: that calls Changed(), which repaints,
                // which would assign Value again.
                if (suppress) return;
                int v = (int)Math.Round(slider.Value);
                valueLbl.Text = caption(v);
                if (v == get()) return;
                set(v);
                _status.Text = hint(v);
                ChangedLive();
            };
            // Releasing the thumb inside a cooldown would otherwise leave the final value pending.
            slider.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,
                new System.Windows.Controls.Primitives.DragCompletedEventHandler((s, e) => FlushPending()));

            repaint();
            _modeRefresh.Add(repaint);
            return row;
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

        /// <summary>Slider chrome in this window's palette — the stock Windows track and thumb are the
        /// wrong colours entirely against a dark panel. Same technique as UiKit.ThinScrollBarStyle:
        /// the template is parsed from XAML, which is far shorter than assembling it in code. Kept
        /// here rather than in UiKit because settings is the only place with a slider.</summary>
        private static Style SliderStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>" +
                "<Setter Property='Height' Value='22'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='Slider'>" +
                "<Grid Background='Transparent'>" +
                "<Border Height='4' CornerRadius='2' Background='#0A0D14' BorderBrush='#39475E' " +
                "BorderThickness='1' VerticalAlignment='Center'/>" +
                "<Track Name='PART_Track'>" +
                "<Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge'>" +
                "<RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>" +
                "<Border Background='Transparent'>" +
                "<Border Height='4' CornerRadius='2' Background='#E8B54B' VerticalAlignment='Center'/>" +
                "</Border></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>" +
                "<Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge'>" +
                "<RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>" +
                "<Border Background='Transparent'/></ControlTemplate></RepeatButton.Template>" +
                "</RepeatButton></Track.IncreaseRepeatButton>" +
                "<Track.Thumb><Thumb>" +
                "<Thumb.Template><ControlTemplate TargetType='Thumb'>" +
                "<Grid Width='16' Height='16'><Ellipse Fill='#E8B54B' Stroke='#12161E' StrokeThickness='2'/></Grid>" +
                "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "</Track></Grid></ControlTemplate>" +
                "</Setter.Value></Setter></Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        // ---- The switched-off marker -------------------------------------------------------

        /// <summary>
        /// A live preview wrapped in its switched-off treatment, for a surface that has a switch of
        /// its OWN beneath the page master (today: the MMR side panel). Off doesn't blank it — it
        /// still answers "what would this look like" — but it dims, takes the dashed outline, and
        /// becomes clickable: the dimmed thing IS the switch.
        /// </summary>
        private UIElement PreviewBlock(FrameworkElement preview, Action refresh, Func<bool> live, Action enable)
        {
            // The viewport is a fixed width inside a wider page, so a stretched overlay would frame
            // the page instead of the preview. Match its box exactly.
            var dashes = DashedKey(8);
            dashes.Margin = preview.Margin;
            if (!double.IsNaN(preview.Width)) dashes.Width = preview.Width;

            var grid = new Grid();
            grid.Children.Add(preview);
            grid.Children.Add(dashes);

            Action repaint = () =>
            {
                // With the page master off the whole body is already dimmed, locked and ringed;
                // marking this preview a second time inside that would just be nested dashes.
                bool locked = _pageMaster != null && !_pageMaster();
                bool on = locked || live();
                preview.Opacity = on ? 1.0 : 0.45;
                dashes.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
                grid.Cursor = on ? Cursors.Arrow : Cursors.Hand;
            };
            repaint();
            _modeRefresh.Add(repaint);
            // Set here rather than by the page, so a preview can never be added without its own
            // off-state repaint following every settings change.
            _pageRefresh = () => { try { refresh(); } catch { } repaint(); };

            grid.MouseLeftButtonUp += (s, e) =>
            {
                if (live()) return;   // a live preview is for looking at, not a hidden off switch
                e.Handled = true;
                enable();
            };
            return grid;
        }

        /// <summary>Tail of a "switch it on from the preview" click: persist and re-apply exactly as
        /// a pill click would. Changed() repaints the page, so the toggle the click flipped — which is
        /// not the one that was clicked — catches up on its own.</summary>
        private void AfterEnable(string status)
        {
            _status.Text = status;
            Changed();
            UpdateArrangeRow();
        }

        /// <summary>The dashed gold outline that means "switched off — and this is what switches it
        /// on". A WPF Border can't be dashed, so it is a Rectangle laid over whatever it marks.</summary>
        private static System.Windows.Shapes.Rectangle DashedKey(double radius) =>
            new System.Windows.Shapes.Rectangle
            {
                Stroke = UiKit.AccentBrush, StrokeThickness = 1.6,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                RadiusX = radius, RadiusY = radius,
                IsHitTestVisible = false
            };

        // The On/Off pill by itself (marks its click Handled so a category row doesn't also open).
        // `get` (optional) makes the pill re-read the config on repaint instead of trusting the state
        // it cached — needed wherever something OTHER than this pill can flip the same setting.
        // Both words always show, "Off | On", and the lit half says which one holds: the On half
        // dark with a gold word and a gold rim (the gold of today's buttons), the Off half grey
        // (owner's pick from the style lab, 2026-11-28: one look for every on/off was "all the same").
        private static readonly Brush ToggleOnFill = UiKit.Br(Color.FromRgb(0x36, 0x31, 0x26));
        private static readonly Brush ToggleOnRim = UiKit.Br(Color.FromRgb(0xB8, 0x92, 0x3F));
        private static readonly Brush ToggleOnInk = UiKit.Br(Color.FromRgb(0xE8, 0xB5, 0x4B));
        private static readonly Brush ToggleOffFill = UiKit.Br(Color.FromRgb(0x4A, 0x56, 0x6B));

        private Border TogglePill(bool initial, Action<bool> onToggle, double width, Func<bool> get = null)
        {
            bool state = initial;
            var offT = UiFont.Body(new TextBlock { Text = Strings.T("settings.common.off"), FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var onT = UiFont.Body(new TextBlock { Text = Strings.T("settings.common.on"), FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            // Two equal halves, each wide enough for the longer word in this language and face
            // ("Desactivado", "Désactivé"): the control grows rather than cut a word short.
            double word = 0;
            foreach (var t in new[] { offT, onT })
            {
                t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                word = Math.Max(word, t.DesiredSize.Width);
            }
            width = Math.Max(width, 2 * (Math.Ceiling(word) + 12) + 6);
            var offC = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(0, 2, 0, 2), BorderThickness = new Thickness(1), Child = offT };
            var onC = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(0, 2, 0, 2), BorderThickness = new Thickness(1), Child = onT };
            var cells = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            cells.Children.Add(offC); cells.Children.Add(onC);
            var pill = new Border
            {
                CornerRadius = new CornerRadius(7), Padding = new Thickness(2), BorderThickness = new Thickness(1),
                Background = UiKit.Br(UiKit.FieldBg), BorderBrush = UiKit.StrokeBrush,
                Width = width, Cursor = Cursors.Hand, Child = cells
            };
            Action apply = () =>
            {
                if (get != null) state = get();
                onC.Background = state ? ToggleOnFill : Brushes.Transparent;
                onC.BorderBrush = state ? ToggleOnRim : Brushes.Transparent;
                onT.Foreground = state ? ToggleOnInk : UiKit.TextMuted;
                offC.Background = state ? Brushes.Transparent : ToggleOffFill;
                offC.BorderBrush = Brushes.Transparent;
                offT.Foreground = state ? UiKit.TextMuted : UiKit.TextPrimary;
            };
            apply();
            if (get != null) _modeRefresh.Add(apply);
            // onToggle BEFORE apply: a getter-backed pill has to repaint from the value the handler
            // just wrote, not from the one it is replacing.
            pill.MouseLeftButtonUp += (s, e) => { e.Handled = true; state = !state; onToggle(state); apply(); };
            return pill;
        }

        private UIElement KeyRow(string kind, string label)
        {
            var dock = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 10) };

            var lbl = new TextBlock
            {
                Text = Display(GetKey(kind)), Foreground = UiKit.AccentBrush, FontSize = 15,
                FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center
            };
            _labels[kind] = lbl;
            var btn = new Border
            {
                Background = UiKit.Br(UiKit.RowBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Padding = new Thickness(0, 6, 0, 6), Cursor = Cursors.Hand,
                Width = ControlW, Child = lbl   // fixed width so a 1-2 char key doesn't size a tiny/huge box
            };
            btn.MouseLeftButtonUp += (s, e) => BeginCapture(kind);
            DockPanel.SetDock(btn, Dock.Right);
            dock.Children.Add(btn);   // right, fixed width

            dock.Children.Add(new TextBlock
            {
                Text = label, Foreground = UiKit.TextPrimary, FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center
            });   // fills the rest
            return dock;
        }

        // `demo` (optional): a small picture of what the switch does, between the label and the pill —
        // for a picture that fits the row's height; a bigger one goes on a stage under the row.
        private UIElement ToggleRow(string label, bool initial, Action<bool> onToggle, Func<bool> get = null, UIElement demo = null)
        {
            var dock = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 4) };

            var pill = TogglePill(initial, onToggle, width: ControlW, get: get);
            DockPanel.SetDock(pill, Dock.Right);
            dock.Children.Add(pill);
            if (demo != null)
            {
                DockPanel.SetDock(demo, Dock.Right);
                dock.Children.Add(demo);
            }

            dock.Children.Add(new TextBlock
            {
                Text = label, Foreground = UiKit.TextPrimary, FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center
            });
            return dock;
        }

        // Dark-Gift panel display mode — radio-style row; the selected one gets the accent treatment.
        private UIElement ModeRow(string value, string title, string desc) =>
            SelectRow(() => _config.DarkGiftMode, v => _config.DarkGiftMode = v,
                "settings.darkGifts.modeStatus", value, title, desc, null);

        // Radio-style single-select row (one per option; the group shares a config string value).
        // `enabled` (optional) grays the row out and ignores clicks while false — repainted with the
        // rest of the group, so e.g. a "panel only" option can follow the panel toggle live.
        private UIElement SelectRow(Func<string> get, Action<string> set, string statusFormatKey,
            string value, string title, string desc, Func<bool> enabled)
        {
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var titleTb = new TextBlock { Text = title, FontSize = 15 };
            left.Children.Add(titleTb);
            left.Children.Add(new TextBlock
            {
                Text = desc, Foreground = UiKit.TextHint, FontSize = SubSize, TextWrapping = TextWrapping.Wrap
            });

            var row = new Border
            {
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 8),
                Cursor = Cursors.Hand, Child = left
            };
            Action repaint = () =>
            {
                bool on = enabled?.Invoke() ?? true;
                bool sel = string.Equals(get(), value, StringComparison.OrdinalIgnoreCase)
                           || (value == "Both" && string.IsNullOrEmpty(get()));
                row.Background = sel ? UiKit.Br(UiKit.PanelActive) : UiKit.Br(UiKit.RowBg);
                row.BorderBrush = sel ? UiKit.AccentBrush : UiKit.StrokeBrush;
                titleTb.Foreground = sel ? UiKit.AccentBrush : UiKit.TextPrimary;
                row.Opacity = on ? 1.0 : 0.45;
                row.Cursor = on ? Cursors.Hand : Cursors.Arrow;
            };
            repaint();
            _modeRefresh.Add(repaint);
            row.MouseLeftButtonUp += (s, e) =>
            {
                if (!(enabled?.Invoke() ?? true)) return;
                set(value);
                foreach (var r in _modeRefresh) r();
                _status.Text = Strings.F(statusFormatKey, title.ToLowerInvariant());
                Changed();
            };
            return row;
        }

        // ── HUD arrange ("unlock overlay") ──────────────────────────────────────────────────────

        // Shows every enabled HUD box on screen as a draggable/resizable placeholder so the layout can
        // be set up without being in a match. Enabled only when at least one HUD toggle is on. Lives on
        // the Trinket + Anomaly sub-pages (it arranges both HUDs at once).
        private UIElement ArrangeHudRow(ArrangeTarget target, string title)
        {
            var dock = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 2, 0, 4) };
            var btn = ArrangeButton(target);
            DockPanel.SetDock(btn, Dock.Right);
            dock.Children.Add(btn);

            dock.Children.Add(new TextBlock
            {
                Text = title, Foreground = UiKit.TextPrimary, FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), TextWrapping = TextWrapping.Wrap
            });
            return dock;
        }

        // The page's one Arrange button (a page arranges one thing), wired to the session and painted
        // by UpdateArrangeRow.
        private Border ArrangeButton(ArrangeTarget target)
        {
            _arrangeTargetOnPage = target;
            _arrangeBtnLabel = new TextBlock { Text = Strings.T("settings.common.arrange"), Foreground = UiKit.TextPrimary, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center };
            _arrangeBtn = new Border
            {
                Background = UiKit.Br(UiKit.RowBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Padding = new Thickness(0, 6, 0, 6), Cursor = Cursors.Hand,
                Width = ControlW, Child = _arrangeBtnLabel, VerticalAlignment = VerticalAlignment.Center
            };
            _arrangeBtn.MouseLeftButtonUp += (s, e) => ToggleArrange();
            Tip.Set(_arrangeBtn, Strings.T("settings.common.arrangeHint"));   // how an arrange works, the same everywhere
            UpdateArrangeRow();
            return _arrangeBtn;
        }

        private void ToggleArrange()
        {
            if (_arrangeBtn == null || _arrangeTargetOnPage == ArrangeTarget.None) return;
            if (!_arrangeBtn.IsEnabled) return;
            SetArrange(_arranging == _arrangeTargetOnPage ? ArrangeTarget.None : _arrangeTargetOnPage);
        }

        private void SetArrange(ArrangeTarget target)
        {
            // Nothing draws outside the game, so without Hearthstone up it is started first (through
            // Battle.net, as its Play button does) and the arrange begins once its window is there.
            if (target != ArrangeTarget.None && !HearthstoneIsRunning())
            {
                StartHearthstoneThenArrange(target);
                return;
            }

            _arranging = target;

            // Get out of the way: the thing being positioned is over the game, and this window sits
            // over it, so leaving it up would cover the very thing the user is dragging. The overlay's
            // own Done button brings it back (EndArrangeFromOverlay), and Closed/NewPage both end the
            // session, so there is no path that leaves it hidden with no way back.
            if (target != ArrangeTarget.None) Hide();
            else if (!IsVisible) BringToFront();

            try { _onArrange?.Invoke(target); } catch { }
            // A counter may have been given a place of its own, or lost it, while the window was away.
            if (target == ArrangeTarget.None) foreach (var r in _modeRefresh.ToList()) { try { r(); } catch { } }
            _status.Text = target != ArrangeTarget.None
                ? Strings.T("settings.common.arranging")
                : Strings.T("settings.common.positionSaved");
            UpdateArrangeRow();
        }

        /// <summary>The overlay's own Done button was clicked. Ends the session and repaints this
        /// window's button, so the two can't disagree about whether arranging is still running.</summary>
        internal void EndArrangeFromOverlay()
        {
            try { Dispatcher.BeginInvoke(new Action(() => SetArrange(ArrangeTarget.None))); } catch { }
        }

        private System.Threading.CancellationTokenSource _hsLaunch;   // a start of Hearthstone for an arrange, while it runs

        // Arrange was clicked with Hearthstone closed: start it, then begin the arrange on its own once
        // the game's window is up — unless the user left the page, closed the window or started
        // something else meanwhile. A failure gets a dialog: Hearthstone is not running, so there is no
        // overlay for a MessageBox's focus steal to hide.
        private async void StartHearthstoneThenArrange(ArrangeTarget target)
        {
            _status.Text = Strings.T("settings.common.hsStarting");
            if (_hsLaunch != null) return;
            var cts = _hsLaunch = new System.Threading.CancellationTokenSource();
            bool up = false;
            try { up = await HsbgCardLookup.Host.HearthstoneLauncher.StartAsync(HearthstoneIsRunning, cts.Token); }
            catch { }
            if (_hsLaunch == cts) _hsLaunch = null;
            if (cts.IsCancellationRequested) return;
            if (!up)
            {
                _status.Text = Strings.T("settings.common.hsStartFailed");
                MessageBox.Show(this, Strings.T("settings.common.hsStartFailed"),
                    Strings.F("settings.common.arrangeCaption", ToolkitApp.DisplayName),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            // A moment for the game to settle its window (it opens small, then takes its real size).
            try { await System.Threading.Tasks.Task.Delay(3000, cts.Token); } catch { return; }
            if (_arrangeTargetOnPage == target && _arranging == ArrangeTarget.None && IsLoaded)
                SetArrange(target);
        }

        private void CancelHearthstoneStart()
        {
            try { _hsLaunch?.Cancel(); } catch { }
            _hsLaunch = null;
        }

        private static bool HearthstoneIsRunning()
        {
            try { return HsbgCardLookup.Host.HostServices.Shell?.IsHearthstoneRunning == true; }
            catch { return false; }
        }

        // Positioning something that is switched off would be positioning something the user can't
        // see, so the button follows its own feature's toggle. (Null-safe: the button only exists on
        // pages that have something to position.)
        private bool ArrangeTargetEnabled(ArrangeTarget t)
        {
            switch (t)
            {
                case ArrangeTarget.Trinkets: return _config.ShowTrinkets;
                case ArrangeTarget.Anomaly: return _config.ShowAnomaly;
                case ArrangeTarget.MmrPanel: return _config.ShowOpponentMmr && _config.PanelInUse;
                case ArrangeTarget.Boards: return _config.ShowOpponentBoards;
                case ArrangeTarget.SearchButton: return _config.ShowSearchButton;
                case ArrangeTarget.Bell: return true;
                case ArrangeTarget.Odds: return _config.ShowFightOdds;
                case ArrangeTarget.Effects: return _config.ShowEffectsPanel;
                case ArrangeTarget.EffectPin: return _config.ShowEffectsPanel && !EffectPinCodec.Off(_config.EffectsOff).Contains(ArrangeSession.Counter ?? "");
                default: return false;
            }
        }

        private void UpdateArrangeRow()
        {
            bool enabled = ArrangeTargetEnabled(_arrangeTargetOnPage);
            // Switching the feature off mid-arrange ends the session rather than stranding it.
            if (!enabled && _arranging != ArrangeTarget.None && _arranging == _arrangeTargetOnPage)
            {
                SetArrange(ArrangeTarget.None);
                return;   // SetArrange re-enters here
            }
            if (_arrangeBtn == null) return;
            bool on = _arranging != ArrangeTarget.None && _arranging == _arrangeTargetOnPage;
            _arrangeBtn.IsEnabled = enabled;
            _arrangeBtn.Opacity = enabled ? 1.0 : 0.5;
            _arrangeBtn.Cursor = enabled ? Cursors.Hand : Cursors.Arrow;
            _arrangeBtnLabel.Text = on ? Strings.T("settings.common.done") : Strings.T("settings.common.arrange");
            _arrangeBtnLabel.Foreground = on ? UiKit.AccentBrush : UiKit.TextPrimary;
            _arrangeBtn.BorderBrush = on ? UiKit.AccentBrush : UiKit.StrokeBrush;
        }

        // ── The toolkit's own folder: program and data together, moved as one ──────────────────

        private UIElement ToolkitFolderRow(string folder)
        {
            var dock = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 10) };
            var btn = new Border
            {
                Background = UiKit.Br(UiKit.RowBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Padding = new Thickness(0, 6, 0, 6), Cursor = Cursors.Hand,
                Width = ControlW, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = Strings.T("settings.folder.move"), Foreground = UiKit.TextPrimary, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center }
            };
            btn.MouseLeftButtonUp += (s, e) => MoveToolkit(btn);
            DockPanel.SetDock(btn, Dock.Right);
            dock.Children.Add(btn);

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            left.Children.Add(new TextBlock { Text = Strings.T("settings.folder.label"), Foreground = UiKit.TextPrimary, FontSize = 15 });
            var path = new TextBlock { Text = folder, Foreground = UiKit.TextMuted, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300 };
            Tip.Set(path, folder);
            left.Children.Add(path);
            dock.Children.Add(left);
            return dock;
        }

        private void MoveToolkit(Border btn)
        {
            string picked;
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = Strings.T("settings.folder.dialog");
                dlg.ShowNewFolderButton = true;
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK || string.IsNullOrEmpty(dlg.SelectedPath)) return;
                picked = dlg.SelectedPath;
            }
            btn.IsEnabled = false;
            btn.Opacity = 0.5;
            _status.Text = Strings.T("settings.folder.moving");
            try { _config.Save(); } catch { }
            Task.Run(() =>
            {
                string why;
                try { why = HsbgCardLookup.Host.HostServices.Shell.MoveToolkit(picked); } catch (Exception ex) { why = ex.Message; }
                if (why == null) return;      // the copy in the new folder is closing this one
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    btn.IsEnabled = true;
                    btn.Opacity = 1.0;
                    _status.Text = why == "same" ? Strings.T("settings.folder.same")
                        : why == "inside" ? Strings.T("settings.folder.inside")
                        : why == "notempty" ? Strings.T("settings.folder.notEmpty")
                        : Strings.F("settings.folder.failed", why);
                }));
            });
        }

        // ── Art-cache folder (relocate the ~200MB off the system drive) ────────────────────────

        private UIElement ArtFolderRow()
        {
            var dock = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 4) };

            var btnLabel = new TextBlock { Text = Strings.T("settings.cardSearch.artFolderChange"), Foreground = UiKit.TextPrimary, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center };
            _artChangeBtn = new Border
            {
                Background = UiKit.Br(UiKit.RowBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Padding = new Thickness(0, 6, 0, 6), Cursor = Cursors.Hand,
                Width = ControlW, Child = btnLabel, VerticalAlignment = VerticalAlignment.Center
            };
            _artChangeBtn.MouseLeftButtonUp += (s, e) => ChangeArtFolder();
            DockPanel.SetDock(_artChangeBtn, Dock.Right);
            dock.Children.Add(_artChangeBtn);

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            left.Children.Add(new TextBlock { Text = Strings.T("settings.cardSearch.artFolder"), Foreground = UiKit.TextPrimary, FontSize = 15 });
            _artFolderLabel = new TextBlock
            {
                Foreground = UiKit.TextMuted, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300
            };
            left.Children.Add(_artFolderLabel);
            dock.Children.Add(left);

            UpdateArtFolderLabel();
            return dock;
        }

        private void UpdateArtFolderLabel()
        {
            if (_artFolderLabel == null) return;
            _artFolderLabel.Text = CardArt.CacheDir;
            Tip.Set(_artFolderLabel, CardArt.CacheDir);
        }

        private void ChangeArtFolder()
        {
            string picked;
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = Strings.F("settings.cardSearch.artFolderDialog", ArtSubfolder);
                dlg.ShowNewFolderButton = true;
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK || string.IsNullOrEmpty(dlg.SelectedPath)) return;
                picked = dlg.SelectedPath;
            }

            string oldDir = CardArt.CacheDir;
            string newDir = Path.Combine(picked, ArtSubfolder);
            if (PathsEqual(oldDir, newDir)) { _status.Text = Strings.T("settings.cardSearch.artFolderSame"); return; }

            _artChangeBtn.IsEnabled = false;
            _artChangeBtn.Opacity = 0.5;
            _status.Text = Strings.T("settings.cardSearch.artFolderMoving");

            Task.Run(() =>
            {
                bool ok = MoveArt(oldDir, newDir, out string err);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_artChangeBtn != null) { _artChangeBtn.IsEnabled = true; _artChangeBtn.Opacity = 1.0; }
                    if (ok)
                    {
                        CardArt.CacheDir = newDir;
                        _config.ArtCacheDir = newDir;
                        _config.Save();
                        UpdateArtFolderLabel();
                        _status.Text = Strings.T("settings.cardSearch.artFolderChanged");
                    }
                    else
                    {
                        _status.Text = Strings.F("settings.cardSearch.artFolderFailed", err);
                    }
                }));
            });
        }

        // Move the art cache into the new folder: the flat English files (webp + any stray zip) and the
        // locales\<web>\ subtrees of the card languages' renders. Same-drive moves are instant;
        // cross-drive moves copy then delete. Best-effort: a failure leaves the old folder intact so
        // nothing is lost (the caller then keeps the current folder).
        private static bool MoveArt(string oldDir, string newDir, out string err)
        {
            err = null;
            try
            {
                Directory.CreateDirectory(newDir);
                if (Directory.Exists(oldDir) && !PathsEqual(oldDir, newDir))
                {
                    foreach (var f in Directory.GetFiles(oldDir))
                    {
                        var dest = Path.Combine(newDir, Path.GetFileName(f));
                        if (File.Exists(dest)) File.Delete(dest);
                        File.Move(f, dest);
                    }
                    foreach (var dir in Directory.GetDirectories(oldDir))
                        MoveTree(dir, Path.Combine(newDir, Path.GetFileName(dir)));
                    try { if (!Directory.EnumerateFileSystemEntries(oldDir).Any()) Directory.Delete(oldDir); } catch { }
                }
                return true;
            }
            catch (Exception ex) { err = ex.Message; return false; }
        }

        // A whole subtree. Directory.Move cannot cross drives (nor land on an existing folder), so
        // fall back to moving file by file.
        private static void MoveTree(string src, string dest)
        {
            if (!Directory.Exists(dest))
            {
                try { Directory.Move(src, dest); return; }
                catch (IOException) { }
            }
            Directory.CreateDirectory(dest);
            foreach (var f in Directory.GetFiles(src))
            {
                var d = Path.Combine(dest, Path.GetFileName(f));
                if (File.Exists(d)) File.Delete(d);
                File.Move(f, d);
            }
            foreach (var sub in Directory.GetDirectories(src))
                MoveTree(sub, Path.Combine(dest, Path.GetFileName(sub)));
            try { if (!Directory.EnumerateFileSystemEntries(src).Any()) Directory.Delete(src); } catch { }
        }

        private static bool PathsEqual(string a, string b)
        {
            try
            {
                return string.Equals(
                    Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar),
                    Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        }

        // ── Capture ───────────────────────────────────────────────────────────────────────────

        private void BeginCapture(string kind)
        {
            _capturing = kind;
            _hotkey.BeginCapture();   // swallow everything until a key lands or the user cancels
            _labels[kind].Text = Strings.T("settings.cardSearch.pressKey");
            _status.Text = Strings.T("settings.cardSearch.listening");
        }

        /// <summary>Leave rebind listening, whether it completed, was cancelled, or focus moved away.</summary>
        private void EndKeyCapture()
        {
            if (_capturing == null) return;
            var kind = _capturing;
            _capturing = null;
            _hotkey.EndCapture();
            try { _labels[kind].Text = Display(GetKey(kind)); } catch { }
        }

        // Esc used to arrive through the swallow-everything hook. Now that the window gets real
        // keyboard input, it is ordinary WPF input — and it must not fight an active rebind.
        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_capturing != null) return;
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (_term.Length > 0) { _searchBox.Text = ""; return; }      // Esc clears a search before it closes the window
            if (_onSubPage) BuildMain();   // Esc steps back before it closes
            else Close();
        }

        // Fires on the hook thread (the UI thread); marshal to be safe against reentrancy.
        private void OnKeyCaptured(Key key)
        {
            Dispatcher.BeginInvoke(new Action(() => HandleCaptured(key)));
        }

        private void HandleCaptured(Key key)
        {
            if (_capturing == null) return;   // not listening: the hook isn't swallowing anything

            if (key == Key.Escape)
            {
                EndKeyCapture();
                _status.Text = Strings.T("settings.cardSearch.cancelled");
                return;
            }
            if (IsModifier(key))
            {
                _status.Text = (key == Key.LeftAlt || key == Key.RightAlt || key == Key.System)
                    ? Strings.T("settings.cardSearch.altNotBindable")
                    : Strings.T("settings.cardSearch.pressNonModifier");
                return;
            }

            string ks = key.ToString();

            // Steal: if another binding uses this key, unbind it and take the key here.
            var stolen = new List<string>();
            foreach (var other in Kinds)
            {
                if (other == _capturing) continue;
                if (string.Equals(GetKey(other), ks, StringComparison.OrdinalIgnoreCase))
                {
                    SetKey(other, Unbound);
                    stolen.Add(Label(other));
                }
            }

            SetKey(_capturing, ks);
            string bound = _capturing;
            _capturing = null;
            _hotkey.EndCapture();   // the key landed: stop swallowing

            // Refresh every row's display (a stolen one just became unbound).
            foreach (var k in Kinds)
                if (_labels.TryGetValue(k, out var l)) l.Text = Display(GetKey(k));

            _status.Text = stolen.Count == 0
                ? Strings.F("settings.cardSearch.savedBound", Label(bound), ks)
                : Strings.F("settings.cardSearch.savedBoundStolen", Label(bound), ks, string.Join(", ", stolen));

            Changed();
        }

        private static bool IsModifier(Key k) =>
            k == Key.LeftShift || k == Key.RightShift || k == Key.LeftCtrl || k == Key.RightCtrl ||
            k == Key.LeftAlt || k == Key.RightAlt || k == Key.LWin || k == Key.RWin || k == Key.System;

        private static string Display(string ks) =>
            string.IsNullOrEmpty(ks) || ks == Unbound ? "—" : ks;

        // ── Config accessors ─────────────────────────────────────────────────────────────────

        private string GetKey(string kind)
        {
            switch (kind)
            {
                case "browser": return _config.BrowserKey;
                case "golden": return _config.GoldenKey;
                case "focus": return _config.FocusKey;
                default: return "";
            }
        }

        private void SetKey(string kind, string v)
        {
            switch (kind)
            {
                case "browser": _config.BrowserKey = v; break;
                case "golden": _config.GoldenKey = v; break;
                case "focus": _config.FocusKey = v; break;
            }
        }

        private static string Label(string kind)
        {
            switch (kind)
            {
                case "browser": return Strings.T("settings.cardSearch.keyOpenOverlay");
                case "golden": return Strings.T("settings.cardSearch.keyToggleGolden");
                case "focus": return Strings.T("settings.cardSearch.keyFocusSearch");
                default: return kind;
            }
        }
    }
}
