using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Newtonsoft.Json;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Host;
using HsbgCardLookup.Hotkey;
using HsbgCardLookup.Localization;
using HsbgCardLookup.Net;
using HsbgCardLookup.Search;
using HsbgCardLookup.Ui;
using HsbgCardLookup.Update;

namespace HsbgCardLookup
{
    /// <summary>
    /// The toolkit itself, whatever hosts it: the hotkey-summoned card search, the in-match features,
    /// the settings window, background data/art refresh, the notify-only update check and the
    /// notifications bell. A host installs the seams (<see cref="HostServices"/>), then calls
    /// <see cref="Start"/> once on its UI thread, <see cref="Update"/> about every 100 ms and
    /// <see cref="Stop"/> on the way out. The standalone exe is the host.
    /// </summary>
    public sealed class ToolkitApp
    {
        public const string DisplayName = "Tantrum's Battlegrounds Toolkit";

        private readonly Version _version;
        private readonly Action<string> _log;

        private PluginConfig _config;
        private HotkeyManager _hotkey;
        private CardStore _store;
        private IClientMemory _rawMemory;
        private Dispatcher _ui;
        private OverlayLarge _overlayLarge;
        private FloatingCardManager _floating;
        private Game.BgHud _bgHud;                               // always-on trinkets/anomaly HUD
        private Game.BgMmr _bgMmr;                                // opt-in in-match opponent-MMR reader
        private Game.MatchUploader _matchUploader;                // its report to the site's community stats
        private Game.MatchRecorder _matchRecorder;                // one JSON record per match (local; no display)
        private Game.MatchRecorder _watchedReader;                // the same reading of a watched game: memory only
        private Game.MatchKind _matchKind;                        // live or watched: the one place that says
        private Game.FightOdds _fightOdds;                        // the combat simulator on each fight the recorder reads
        private Ui.FightOddsBox _oddsBox;                         // its win / tie / loss odds by the opponent's portrait
        private Game.StreamView _stream;                          // the viewers' own layout, for OBS
        private Game.SeasonCalendar _seasons;
        private Game.OpponentBoards _opponentBoards;              // per opponent, the board they last fought us with
        private Ui.OpponentBoardPanel _boardPanel;                // …shown from the leaderboard portraits
        private Ui.EffectsPanel _effects;                         // match-long effects, on the board's corner by the hero
        private Ui.TurnCounterPanel _turnCounter;                 // the match's turn number, top right
        private Game.ApmWatcher _apm;                            // the player's actions, counted
        private Ui.ApmPanel _apmPanel;                            // …and shown in a box
        private Ui.SessionPanel _sessionPanel;                    // the session: rating then and now, latest matches
        private Game.OddsReporter _oddsReports;                   // odds the player reported as wrong, on their way to the site
        private Ui.HoverSpread _hoverSpread;                      // cards over a hovered Thief (last board) or Tier 7 giver
        private Ui.LobbyTribesPanel _lobbyTribes;                 // the lobby's minion types, whole match
        private Game.TimewarpWatcher _timewarp;                   // what the next Timewarped Tavern can offer
        private Ui.CardBarPanel _cardBar;                         // the quick card bar: tiers, types and a search, top right
        private Ui.CardBarTyping _cardTyping;                     // the bar's text box, a window over its field while typing
        private Game.DarkGiftWatcher _darkGifts;                  // opt-in Dark Gift list (“?” marker by the button)
        private Ui.ArrangeBanner _arrangeBanner;                  // in-game strip shown while positioning
        private readonly Ui.ArrangeBackdrop _arrangeBackdrop = new Ui.ArrangeBackdrop();   // a shop phase behind it, outside a match
        private Ui.SearchButton _searchButton;                    // in-game 🔍 button by the card-list book
        private Ui.NotificationBell _bell;                        // in-game bell left of it: updates + patch notes
        private Ui.DeityCoin _deityCoin;                          // the lobby's Deity on its coin: a turn-1 Timewarp visit, or pinned all match
        private SettingsWindow _settings;
        private CardLanguage _cardLanguage;                      // game content: cards, art, the game's words
        private Dictionary<Key, OverlayBase> _overlays;         // hotkey -> overlay (rebuilt on rewire)
        private readonly Dictionary<Key, DateTime> _lastToggle = new Dictionary<Key, DateTime>();

        /// <summary>The language was applied (UI thread) — a host relabels what it built itself.</summary>
        public event Action LanguageChanged;

        public ToolkitApp(Version version, Action<string> log)
        {
            _version = version;
            _log = log ?? (s => { });
        }

        public CardStore Store => _store;

        private void Log(string message) => _log(message);

        // The season a match belongs to, from the game's own calendar: read from the client when the host
        // can, and kept in seasons.json so it is there before the client has been read.
        private int[] SeasonOf(DateTime utc)
        {
            string file = Path.Combine(PluginConfig.DataDir, "seasons.json");
            if (_seasons == null || _seasons.Seasons.Count == 0)
            {
                var events = HostServices.Memory?.SeasonEvents();
                if (events != null && events.Count > 0)
                {
                    _seasons = Game.SeasonCalendar.From(events);
                    try { Directory.CreateDirectory(PluginConfig.DataDir); File.WriteAllText(file, JsonConvert.SerializeObject(events, Formatting.Indented)); }
                    catch (Exception e) { Log("[seasons] not saved: " + e.Message); }
                }
                else _seasons = Game.SeasonCalendar.Load(file);
            }
            return _seasons?.Of(utc);
        }

        // The installed client's build ("37.0.2.256589"), from the product file Battle.net keeps in the game's
        // folder (the exe's own version is Unity's). A server-side hotfix doesn't change it: a match's patch is
        // told by its date.
        private static string GameBuild()
        {
            string data = HostServices.Shell?.HearthstoneDataDirectory();           // <game>\Data\Win
            if (string.IsNullOrEmpty(data)) return null;
            string root = Path.GetDirectoryName(Path.GetDirectoryName(data.TrimEnd('\\', '/')) ?? "");
            string file = root == null ? null : Path.Combine(root, ".product.db");
            if (file == null || !File.Exists(file)) return null;
            var m = System.Text.RegularExpressions.Regex.Match(System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(file)), @"\d+\.\d+\.\d+\.\d+");
            return m.Success ? m.Value : null;
        }

        /// <summary>Once, on the host's WPF UI thread, after the seams are installed.</summary>
        public void Start(Dispatcher ui)
        {
            _ui = ui;
            _config = PluginConfig.Load();

            _store = new CardStore();
            _store.Load();
            Log("CardStore: " + _store.LoadInfo);
            // Lobby types from Bob's shop when the client's own list can't be read (Game\ShopTribes.cs).
            // The recorder keeps the plain reader (_rawMemory).
            _rawMemory = HostServices.Memory;
            if (_rawMemory != null)
                HostServices.Use(HostServices.Game, new Game.ShopTribesMemory(_rawMemory, HostServices.Game, id => _store.Lookup(id)?.MinionTypes, Log), HostServices.Overlay, HostServices.Shell);

            // The language, before the UI is built so its first render has the right words: the
            // plugin's catalog, the store's overlay from cache, the search words, the art keys — no
            // network; the launch chain below pulls the snapshot once the English data has refreshed.
            _cardLanguage = new CardLanguage(_store, _config, _ui, Log);
            _cardLanguage.Initialize();
            Ui.DarkGiftPanel.SetKeywordHighlight(_cardLanguage.Vocab.Keyword.Values);
            Ui.LobbyTribesPanel.TribeLabel = t => _cardLanguage.Vocab.TribeLabel(t) ?? t;
            Ui.LobbyTribesPanel.Pool = () => _store.PoolTribes();
            Ui.OpponentBoardPanel.TextLanguage = () => Localization.Locales.ByWeb(_cardLanguage.Web)?.Game ?? "enUS";
            Game.TimewarpWatcher.TribeLabel = t => _cardLanguage.Vocab.TribeLabel(t) ?? t;
            Ui.CardBarPanel.TribeLabel = t => _cardLanguage.Vocab.TribeLabel(t) ?? t;
            Game.DarkGiftWatcher.TribeLabel = t => _cardLanguage.Vocab.TribeLabel(t) ?? t;   // reads the live vocabulary

            Ui.TribeIcons.Apply(_config);     // before anything that shows a type icon is built
            Ui.UiFont.Config = _config;   // the typeface of the settings, the notices, the HUD menus and the in-game panels
            Ui.CardArt.UseLocalArt = _config.UseLocalDevArt;   // dev-only local-PNG shortcut, off by default
            if (!string.IsNullOrWhiteSpace(_config.ArtCacheDir)) Ui.CardArt.CacheDir = _config.ArtCacheDir;  // user-relocated art cache
            Ui.WebpDecoder.Log = Log;
            HearthstoneLauncher.Log = Log;

            _hotkey = new HotkeyManager();
            _hotkey.HotkeyPressed += OnHotkeyPressed;

            _floating = new FloatingCardManager(_config);
            _overlayLarge = new OverlayLarge(_store, _config, _cardLanguage, _hotkey, _floating, OpenSettings, CheckForUpdatesInteractive, _version.ToString());
            _bgHud = new Game.BgHud(_store, _config, _ui);
            _bgMmr = new Game.BgMmr(_config, _ui, Log, HeroDisplayName, () => _matchKind != null && _matchKind.Watched);
            _darkGifts = new Game.DarkGiftWatcher(_store, _config, _ui, Log);
            Ui.PanelDock.Init(_config);
            Ui.PanelDock.Log = Log;
            Ui.PanelFrame.Apply(_config);
            Ui.PanelFill.Apply(_config);
            Ui.PanelInk.Apply(_config);
            _lobbyTribes =new Ui.LobbyTribesPanel(_config, _ui);
            _turnCounter = new Ui.TurnCounterPanel(_config, _ui);
            _timewarp = new Game.TimewarpWatcher(_store, _config, _ui, Log);
            _cardBar = new Ui.CardBarPanel(_config, _store, _ui);
            // One place for two lists when the bar and the Timewarp box are joined: opening one folds the other;
            // a card's own Timewarp list takes the place while the game's mouse rests on it, then the bar's comes back.
            Func<bool> joined = () => Ui.PanelDock.SameGroup(_cardBar, _timewarp.Box);
            Func<bool> oneList = () => joined() || _timewarp.Above(_cardBar.BarRect());      // …or the marker stands right above the bar
            _timewarp.Zone = () => oneList() ? _cardBar.Zone() : null;
            _timewarp.ZoneScale = () => _cardBar.DockScale;
            _timewarp.PlaceTaken = () => oneList() && _cardBar.ListOpen;
            _timewarp.OpenedByPlayer += () => { if (oneList()) _cardBar.Clear(); };
            _cardBar.Opened += () => { if (oneList()) _timewarp.Fold(); };
            _cardBar.Yield = () => oneList() && _timewarp.InZone;
            // Turn counter, Timewarp marker with its countdown, and the bar under both: one rectangle (owner, 2026-12-14).
            _timewarp.Bar = () => joined() ? _cardBar.BarRect() : null;
            _timewarp.RowHeight = () => joined() && Ui.PanelDock.Joined(_timewarp.Box, _turnCounter, Ui.DockSide.Right) ? Ui.PanelDock.OwnHeight(_turnCounter.DockRoot) : (double?)null;
            _turnCounter.RowShare = () => joined() && Ui.PanelDock.Joined(_timewarp.Box, _turnCounter, Ui.DockSide.Right) ? _timewarp.HalfRow() : null;
            _cardBar.RowRight = () => joined() ? _timewarp.NaturalRight() : null;
            _cardBar.FieldClicked += OpenCardTyping;
            _cardBar.FieldMoved += () => { if (_cardTyping != null && _cardTyping.Open) _cardTyping.MoveTo(_cardBar.TextRect(), _cardBar.TextFontSize); };
            _cardBar.TextReset += () => _cardTyping?.SetText("");
            _effects = new Ui.EffectsPanel(_config, _store);
            Ui.EffectsPanel.Log = Log;
            Game.MatchEffects.Log = Log;
            _opponentBoards = new Game.OpponentBoards(_store, Log);
            _matchKind = new Game.MatchKind(HostServices.Game, _rawMemory);
            _apm = new Game.ApmWatcher(HostServices.Game, _rawMemory, _matchKind, Log);
            _apmPanel = new Ui.ApmPanel(_config, _ui, _apm);
            if (_config.RecordMatches && HostServices.Game != null)
            {
                _matchRecorder = new Game.MatchRecorder(HostServices.Game, _rawMemory, System.IO.Path.Combine(PluginConfig.DataDir, Game.MatchRecorder.FolderName), Log, _matchKind)
                {
                    SeasonOf = SeasonOf, BuildSource = GameBuild, Apm = () => _apm.Match,
                    RecordSpectated = Environment.GetEnvironmentVariable("TOOLKIT_RECORD_SPECTATED") == "1",
                };
                // A watched game (a spectated friend's, a replay) is read by a recorder of its own that keeps
                // nothing: it is there for what a match's reading feeds (the fight odds).
                if (!_matchRecorder.RecordSpectated)
                    _watchedReader = new Game.MatchRecorder(HostServices.Game, _rawMemory, System.IO.Path.Combine(PluginConfig.DataDir, Game.MatchRecorder.FolderName), s => Log(s.Replace("[recorder]", "[watched]")), _matchKind) { WatchedOnly = true };
            }
            _oddsBox = new Ui.FightOddsBox(_config);
            if (_matchRecorder != null)
            {
                _fightOdds = new Game.FightOdds(_store, a => _ui.BeginInvoke(a), Log);
                _matchRecorder.FightCaptured += _fightOdds.OnFight;
                if (_watchedReader != null) _watchedReader.FightCaptured += _fightOdds.OnFight;
                _fightOdds.Ready += _oddsBox.Show; _fightOdds.Failed += _oddsBox.NoOdds;
                if (_fightOdds.Works)
                {
                    _matchRecorder.FightOpened += _oddsBox.Wait;
                    if (_watchedReader != null) _watchedReader.FightOpened += _oddsBox.Wait;
                }
                _oddsBox.Reports = _oddsReports = new Game.OddsReporter(PluginConfig.DataDir, () => _config.OddsReportButton, () => new Game.OddsReport.About
                {
                    Client = _version.ToString(), ReportId = Game.MatchUploader.ReportId(PluginConfig.DataDir), CardPatch = _store.Patch, Build = GameBuild(),
                    GameType = _rawMemory?.GameType ?? 0, Duos = HostServices.Game?.IsBattlegroundsDuosMatch == true, Watched = _matchKind.Watched
                }, Log);
            }
            if (_matchRecorder != null)
            {
                // A watched game recorded for a test leaves only when a test address is given.
                string testUrl = Environment.GetEnvironmentVariable("TOOLKIT_UPLOAD_URL");
                if (!_matchRecorder.RecordSpectated || !string.IsNullOrEmpty(testUrl))
                {
                    _matchUploader = new Game.MatchUploader(PluginConfig.DataDir, _version.ToString(), () => _config.ShareMatchData, Log, testUrl);
                    _matchRecorder.Saved = _matchUploader.Enqueue;
                }
            }
            _sessionPanel = new Ui.SessionPanel(_config, _store,
                new Game.MatchSession(System.IO.Path.Combine(PluginConfig.DataDir, Game.MatchRecorder.FolderName), a => _ui.BeginInvoke(a), Log), _ui);
            if (_matchRecorder != null) _matchRecorder.Saved += r => _sessionPanel.MatchSaved();
            _hoverSpread = new Ui.HoverSpread(_config, _store, duos => _sessionPanel.Session.LastBoard(duos), () => _matchKind.Watched);
            Ui.HoverSpread.Log = Log;
            Ui.HudContextMenu.OpenSettings = id => { OpenSettings(); _settings?.ShowPanel(id); };
            _boardPanel = new Ui.OpponentBoardPanel(_config, _store, _opponentBoards, Log);
            _stream = new Game.StreamView(_config, _store, _ui, _bgMmr, _bgHud, _sessionPanel, Log) { Apm = _apm, Effects = _effects, Timewarp = _timewarp, Boards = _opponentBoards, BoardNames = _boardPanel };
            if (_timewarp != null) _timewarp.StreamWants = () => _stream.Wants("timewarp");
            _bgMmr.StreamWants = () => _stream.Watched;
            if (_fightOdds != null) _fightOdds.Ready += _stream.OnOdds;
            _searchButton = new Ui.SearchButton(_config, ToggleSearch, Log);
            _bell = new Ui.NotificationBell(_config, OpenDownloadPage, SkipVersion, OpenSettings, Log);
            _deityCoin = new Ui.DeityCoin(_store, _config, Log);
            ApplyOverlayFont();
            // Pre-realize the HWND so the first F3 summons in one press (no handle-creation race).
            new System.Windows.Interop.WindowInteropHelper(_overlayLarge).EnsureHandle();

            RewireHotkeys();
            _hotkey.Install();

            // Every surface that shows card names, art or the plugin's own words follows a language
            // change through this event — the one place the fan-out lives.
            _cardLanguage.Changed += OnCardLanguageChanged;

            Log($"OnLoad  (overlay={_config.BrowserKey}, hook installed = {_hotkey.IsInstalled})");

            // Background, best-effort (offline / failures are no-ops): data refresh, the update
            // check (notify-only), notifications, and the card-art sync. The art sync runs AFTER
            // the data refresh, not beside it: it diffs the manifest against the cards the store
            // knows, so on the launch that brings new cards it must see the new list, or their art
            // waits for the next launch (or first view).
            Task.Run(async () => { await RefreshDataAsync(); await _cardLanguage.EnsureDataAsync(launch: true); await RefreshArtPackAsync(); await RefreshLocaleArtAsync(used: true); });
            // Read before the update check records this version as the last one run.
            var lastRun = Updater.ParseVersion(_config.LastRunVersion);
            Task.Run(() => CheckForUpdateAsync());
            Task.Run(() => CheckNoticesAsync());

            // The start after a fresh install shows the settings once, unasked, on the Config page:
            // that they exist is the first thing a new user should learn, and the ready-made configs
            // are what a player with another tracker needs first.
            if (_config.Welcome) { Log("fresh install: opening the settings once, on Config"); OpenSettings(); _settings?.ShowConfigPage(); }
            else if (_config.OfferConfig)
            {
                // The first start of 1.1 on settings from before it (an earlier version's, or the HDT
                // plugin's): the ready-made configs, with the new default layout on top.
                Log("settings from before 1.1: opening the settings once, on Config");
                try { _config.Save(); } catch { }
                OpenSettings(); _settings?.ShowConfigPage();
            }
            _shownAtStart = _settings != null;

            // The first start of a newer version: a notice in the corner, until it is clicked (it opens
            // the App & updates page, where the patch notes are) or closed. Not after a fresh install,
            // whose settings are open anyway, and not after a downgrade.
            if (!_config.Welcome && lastRun != null && lastRun < _version)
            {
                Log("updated from " + lastRun + " to " + _version + ": notice shown");
                UpdateNoticeShown = _shownAtStart = true;
                Ui.Notice.Show(Strings.F("notice.updated", lastRun.ToString(), _version.ToString()), Strings.T("notice.whatsNew"), null,
                    () => { OpenSettings(); _settings?.ShowWhatsNew(); },
                    () => NoticeClosed?.Invoke());
            }
        }

        private bool _shownAtStart;   // the settings or the update notice came up at start

        /// <summary>This start showed the notice of an update.</summary>
        public bool UpdateNoticeShown { get; private set; }

        /// <summary>A notice was closed with its × (not clicked). UI thread.</summary>
        public event Action NoticeClosed;

        /// <summary>The host was started by the player: a short notice in the corner says it is running and
        /// what it waits for, unless the start already showed something (the settings, an update's notice).
        /// A click opens the settings. UI thread.</summary>
        public void ShowStartNotice(bool hearthstoneRunning)
        {
            if (_shownAtStart || _settings != null) return;
            _shownAtStart = true;
            Log("start notice: " + (hearthstoneRunning ? "waiting for a match" : "waiting for Hearthstone"));
            Ui.Notice.Show(Strings.T(hearthstoneRunning ? "notice.waitingMatch" : "notice.waitingHs"), Strings.T("notice.openSettings"),
                TimeSpan.FromSeconds(5), OpenSettings);
        }

        /// <summary>About every 100 ms, on the UI thread.</summary>
        public void Update()
        {
            _bgHud?.Poll();      // throttled read of trinkets/anomaly → always-on HUD
            _bgMmr?.Poll();      // opt-in in-match opponent-MMR reader
            _opponentBoards?.Poll(); // remembers each opponent's board as a fight begins
            _matchUploader?.Tick();
            _oddsReports?.Poll();
            _apm?.Poll();            // the player's actions (before the recorder, which keeps them)
            _matchRecorder?.Poll();  // the match record
            _watchedReader?.Poll();  // a watched game, read the same way and kept nowhere
            _boardPanel?.Poll();     // …and shows one from a leaderboard portrait
            _lobbyTribes?.Poll(); // the lobby's minion types box
            _turnCounter?.Poll(); // the turn number
            _apmPanel?.Poll();    // the player's actions per minute
            _timewarp?.Poll();    // what the next Timewarp can offer
            _cardBar?.Poll();     // the quick card bar (after the Timewarp box: it reads whether that list holds the place under it)
            if (_cardTyping != null && _cardTyping.Open && _cardBar?.Shown != true) _cardTyping.End(false);     // the bar went (the match ended)
            _effects?.Poll();     // the match-long effects
            _oddsBox?.Poll();     // the fight's odds box: gone when the shop is back, a sample while it is arranged
            _arrangeBackdrop.Poll(); // a shop phase behind an arrange outside a match
            _sessionPanel?.Poll(); // the session box
            _stream?.Poll();       // the viewers' layout (after what it reads)
            _hoverSpread?.Poll();  // cards over a hovered Thief or Tier 7 giver
            Ui.PanelDock.Layout(); // boxes assembled into one stay together
            _darkGifts?.Poll();  // opt-in Dark Gift list (“?” marker above the Dark Discovery button)
            _searchButton?.Poll(); // in-game 🔍 button by the card-list book (shows during a BG match)
            _bell?.Poll();         // the bell beside it
            _deityCoin?.Poll();    // the Deity on its coin
            PollBackgroundUpdateCheck(); // re-attempt every 20 min so a long session isn't frozen at launch-time state
            _cardLanguage?.PollHost();      // following the host's language setting: re-read it once a minute
            EnsureCardDataWhenInMatch();   // a match is on and the card language's data isn't here yet → fetch it
        }

        /// <summary>On the way out; any thread.</summary>
        public void Stop()
        {
            _hotkey?.Uninstall();
            _ui?.Invoke(() =>
            {
                _settings?.Close(); _settings = null;
                Ui.ArrangeSession.Set(Ui.ArrangeTarget.None);   // never leave a session latched
                _arrangeBanner?.Close(); _arrangeBanner = null;
                _arrangeBackdrop.Close();
                _floating?.CloseAll();
                _bgHud?.CloseAll();
                _bgMmr?.CloseAll();
                _darkGifts?.CloseAll();
                _lobbyTribes?.CloseAll();
                _turnCounter?.CloseAll();
                _apmPanel?.CloseAll();
                _timewarp?.CloseAll();
                _cardBar?.CloseAll();
                try { _cardTyping?.Close(); } catch { }
                _effects?.CloseAll();
                _sessionPanel?.CloseAll();
                _hoverSpread?.CloseAll();
                _boardPanel?.CloseAll();
                _oddsBox?.CloseAll();
                _stream?.Close();
                _searchButton?.CloseAll();
                _bell?.CloseAll();
                _deityCoin?.CloseAll();
                _overlayLarge?.Close();
                _overlays = null;
            });
        }

        private async Task RefreshArtPackAsync()
        {
            try
            {
                bool updated = await Ui.ArtPack.EnsureAsync(_store, _config);
                if (updated)
                {
                    _ui?.BeginInvoke(new Action(() => _overlayLarge?.RefreshPool()));
                    Log("Art pack updated + unpacked");
                }
            }
            catch (Exception ex) { Log("RefreshArtPackAsync error: " + ex.Message); }
        }

        // The card language's renders, checked once per language per run: at launch, and when the language changes.
        // used: the language is being used (the launch, the card search opened), not just picked in the settings;
        // only then is its zip downloaded, as nothing is pulled by flipping through the languages.
        private readonly HashSet<string> _localeArtChecked = new HashSet<string>();
        private async Task RefreshLocaleArtAsync(bool used)
        {
            try
            {
                string web = _cardLanguage?.Web;
                if (string.IsNullOrEmpty(web) || web == Locales.English) return;
                bool first;
                lock (_localeArtChecked) first = _localeArtChecked.Add(web);
                bool zip = used && Ui.ArtPack.LocaleZipWaiting(web);
                if (!first && !zip) return;
                if (await Ui.ArtPack.EnsureLocaleAsync(web, _store, zip))
                {
                    _ui?.BeginInvoke(new Action(() => _overlayLarge?.RefreshPool()));
                    Log("Card language: " + web + " renders refreshed");
                }
            }
            catch (Exception ex) { Log("RefreshLocaleArtAsync error: " + ex.Message); }
        }

        // Notices are one-per-file at /plugin/notifications/{id}.json; no directory listing, so probe
        // ids upward from the last-seen one, tolerating a few gaps (removed files).
        private const int NoticeMaxGap = 5;
        private const int NoticeMaxScan = 100;

        private async Task CheckNoticesAsync()
        {
            try
            {
                // One cacheable request: the site folds every active notice, in every language, into
                // feed.json. The per-id probe is the pre-feed path, kept only for a site that has not
                // shipped the feed yet (no feed → probe), never run beside it.
                var feed = await SiteCache.GetJsonAsync<PluginNoticeFeed>(AssetClient.SiteBase + "/plugin/notifications/feed.json");
                List<PluginNotice> found;
                if (feed?.Notices != null)
                {
                    found = feed.Notices.Where(n => n != null && n.Id > 0).OrderBy(n => n.Id).ToList();
                    Log($"Notices: feed has {found.Count} (generated {feed.GeneratedAt ?? "?"})");
                }
                else { Log("Notices: no feed yet (site not deployed, or offline) — probing ids"); found = await ProbeNoticesAsync(); }
                if (found.Count == 0) return;
                _bell?.SetNotices(found);
            }
            catch (Exception ex) { Log("CheckNoticesAsync error: " + ex.Message); }
        }

        // Pre-feed path: ids upward from the last-seen one, each its own file.
        private async Task<List<PluginNotice>> ProbeNoticesAsync()
        {
            var found = new List<PluginNotice>();
            int id = _config.PatchNoticeLastSeenId + 1;
            int misses = 0, scanned = 0;
            while (misses < NoticeMaxGap && scanned < NoticeMaxScan)
            {
                var n = await AssetClient.GetJsonAsync<PluginNotice>(AssetClient.SiteBase + "/plugin/notifications/" + id + ".json");
                scanned++;
                if (n == null) { misses++; id++; continue; }
                misses = 0;
                n.Id = id;                 // the filename is the authoritative id
                found.Add(n);
                id++;
            }
            if (found.Count > 0) Log($"Notices: probed {found.Count} (from id {_config.PatchNoticeLastSeenId + 1})");
            return found;
        }

        // ── Update state: one source of truth, pushed to every surface that can show it ──────────
        // (the F3 banner, the Settings "Updates" page, and the in-game badge by the search button —
        // see PushUpdateUi). Since v0.4.0 the updater only ever NOTIFIES — installing is the user's
        // own browser + the Setup wizard (see Updater's class comment for why the in-plugin
        // download/stage/apply pipeline was removed). A background check never pops a dialog; the
        // only MessageBox left is HandleManualNotice's plugins-menu fallback.
        private UpdateNotice _lastUpdateNotice;

        private async Task CheckForUpdateAsync()
        {
            try
            {
                var notice = await Updater.RunAsync(_version, _config);
                if (notice == null) return;
                Log("Update: " + (notice.AvailableForDownload
                    ? $"v{notice.AvailableVersion} available"
                    : notice.Message.Replace("\n", " | ")));
                // With auto-update on, a newer version is nobody's business (owner, 2026-11-30): no bell, no
                // banner. It installs itself a day after it came out, never during a match; until then the
                // 20-minute check simply tries again. Only a try that FAILED (download, digest) tells the player,
                // so they can get it by hand. "Check for updates" still reports it at once.
                AutoInstall.Log = Log;
                if (notice.AvailableForDownload && _config.AutoInstallUpdates && AutoInstall.Handles(notice))
                {
                    bool started = await AutoInstall.TryAsync(notice,
                        () => { try { var g = HostServices.Game; return g != null && g.IsBattlegroundsMatch; } catch { return false; } },
                        v => _ui?.BeginInvoke(new Action(() => Ui.Notice.Show(Strings.F("notice.updating", v), Strings.T("notice.updatingHint"), null, null))));
                    if (!started && !AutoInstall.Handles(notice))
                    {
                        Log("Update: installing v" + notice.AvailableVersion + " by itself failed; the player is told");
                        _ui?.BeginInvoke(new Action(() => SetUpdateState(notice)));
                    }
                    return;
                }
                _ui?.BeginInvoke(new Action(() => SetUpdateState(notice)));
            }
            catch (Exception ex) { Log("CheckForUpdateAsync error: " + ex.Message); }
        }

        // Start checks exactly once, at launch — with no periodic re-check, a session that outlives
        // that check's cache window (very common — BG sessions run 30min-4h, and plenty of
        // people leave the toolkit running for days) would never learn about a release that ships mid-session.
        // Re-attempt every 20 minutes of uptime; Updater.RunAsync's 2-hour disk cache (SiteCache) is the
        // real gate: most attempts are answered from disk with no network call at all.
        private DateTime _lastUpdateAttempt = DateTime.MinValue;
        private void PollBackgroundUpdateCheck()
        {
            var now = DateTime.UtcNow;
            if ((now - _lastUpdateAttempt).TotalMinutes < 20) return;
            _lastUpdateAttempt = now;
            Task.Run(() => CheckForUpdateAsync());
            Task.Run(() => CheckPatchAsync());   // patch notes go up while people play
        }

        // The newest patch-notes page, for the bell. No throttle of our own: the site caches the
        // answer for 5 minutes and this runs at launch and every 20 minutes.
        private async Task CheckPatchAsync()
        {
            try
            {
                var patch = await SiteApi.GetLatestPatchAsync();
                if (patch == null || string.IsNullOrEmpty(patch.Version)) return;
                Log("Patch notes: latest " + patch.Version + " (" + (patch.PublishedAt ?? "?") + ")");
                _bell?.SetPatch(patch);
            }
            catch (Exception ex) { Log("CheckPatchAsync error: " + ex.Message); }
        }

        // Set the current known state and push it to every surface.
        private void SetUpdateState(UpdateNotice notice)
        {
            _lastUpdateNotice = notice;
            PushUpdateUi();
        }

        // Renders _lastUpdateNotice onto every live surface. UI-thread only.
        private void PushUpdateUi()
        {
            var notice = _lastUpdateNotice;

            if (notice != null && notice.AvailableForDownload)
                _overlayLarge?.SetUpdateOfferNotice(notice.AvailableVersion, notice.Url,
                    () => OpenDownloadPage(notice.DownloadUrl), () => SkipVersion(notice.AvailableVersion));
            else if (notice != null)
                _overlayLarge?.SetUpdateNotice(notice.Message, notice.IsError, notice.Url, notice.LinkLabel);
            else
                _overlayLarge?.SetUpdateNotice(null, false, null);

            _settings?.RefreshUpdateStatus(notice);
            _bell?.SetUpdateState(notice);
        }

        // The user's whole "get the update" action: open the release's Setup wizard download in the
        // browser (the release page when a release ships none) — the browser (with its own
        // MotW/SmartScreen handling) is the delivery channel. Deliberately does NOT clear the offer:
        // it stays until the user skips it or actually installs (the version bump clears it on the
        // next launch).
        private void OpenDownloadPage(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(
                    url ?? "https://github.com/" + Updater.GitHubRepo + "/releases/latest");
            }
            catch (Exception ex) { Log("OpenDownloadPage error: " + ex.Message); }
        }

        // User-triggered "Check for updates" — wired to the host's menu, the overlay toolbar's ⟳
        // icon, and the Settings "Updates" page. Bypasses the 2-hour cache and always gives feedback
        // (incl. "up to date" / "couldn't check"). Runs off the UI thread.
        public void CheckForUpdatesInteractive()
        {
            if (_overlayLarge?.IsVisible == true)
                _overlayLarge.SetUpdateNotice(Strings.T("plugin.checkingForUpdates"), false, null);
            Task.Run(async () =>
            {
                UpdateNotice notice = null;
                try { notice = await Updater.RunAsync(_version, _config, manual: true); }
                catch (Exception ex) { Log("CheckForUpdatesInteractive error: " + ex.Message); }
                _ui?.BeginInvoke(new Action(() => HandleManualNotice(notice)));
            });
        }

        private void SkipVersion(string version)
        {
            Updater.Skip(_config, version);
            SetUpdateState(null);
        }

        // Show the manual-check result. Banner/Settings/badge always get it via SetUpdateState; a
        // MessageBox is ONLY added on top when the overlay is closed — reachable exclusively from
        // the host's menu (the toolbar ⟳ and Settings' button both require a window that's
        // already focused, so overlayOpen is true and this fallback never fires for them).
        private void HandleManualNotice(UpdateNotice notice)
        {
            if (notice == null)
                notice = new UpdateNotice("plugin.updateCheckFailed", new object[0], true, null);

            bool overlayOpen = _overlayLarge?.IsVisible == true;
            SetUpdateState(notice);

            if (overlayOpen) return;           // the banner already shows the result

            string title = Strings.F("plugin.updatesTitle", DisplayName);
            if (notice.AvailableForDownload)
            {
                var ans = MessageBox.Show(
                    Strings.F("plugin.openReleasesPrompt", Strings.F("updates.versionAvailable", notice.AvailableVersion)),
                    title, MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (ans == MessageBoxResult.Yes)
                    try { System.Diagnostics.Process.Start(notice.Url); } catch { }
            }
            else if (!string.IsNullOrEmpty(notice.Url))
            {
                var ans = MessageBox.Show(Strings.F("plugin.openReleasesPrompt", notice.Message),
                    title, MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (ans == MessageBoxResult.Yes)
                    try { System.Diagnostics.Process.Start(notice.Url); } catch { }
            }
            else
            {
                MessageBox.Show(notice.Message, title,
                    MessageBoxButton.OK, notice.IsError ? MessageBoxImage.Warning : MessageBoxImage.Information);
            }
        }

        // Refresh card data from the API when its content hash changes (patch-independent, since the
        // site edits data between patches); persist to cache and reload the overlay.
        private async Task RefreshDataAsync()
        {
            try
            {
                var json = await AssetClient.GetStringAsync(AssetClient.SiteBase + "/api/cards");
                if (string.IsNullOrEmpty(json)) return;

                CardsFile file;
                try { file = JsonConvert.DeserializeObject<CardsFile>(json); }
                catch { return; }
                if (file?.Cards == null || file.Cards.Count == 0) return;

                // Hash {patch,cards} only — the API's volatile fetchedAt would otherwise churn it.
                string hash = ContentHash(JsonConvert.SerializeObject(file));
                if (string.Equals(hash, _config.LastDataHash, StringComparison.Ordinal))
                {
                    Log($"Data check: unchanged (patch {file.Patch})");
                    return;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(CardStore.CachePath));
                File.WriteAllText(CardStore.CachePath, json);
                _config.LastDataHash = hash;
                _config.Save();

                _ui?.Invoke(() =>
                {
                    _store.Load();                 // now reads the freshly-written cache copy (and re-lays the card language)
                    _cardLanguage?.OnEnglishReloaded();
                    _overlayLarge?.RefreshPool();
                });
                Log($"Data refreshed: patch {file.Patch} ({_store.LoadInfo})");
            }
            catch (Exception ex) { Log("RefreshDataAsync error: " + ex.Message); }
        }

        private static string ContentHash(string s)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(s)));
        }

        /// <summary>(Re)build the hotkey->overlay map and the hook's registered keys from config.</summary>
        private void RewireHotkeys()
        {
            var key = _config.BrowserKeyParsed;
            _overlays = new Dictionary<Key, OverlayBase>();
            if (key != Key.None) _overlays[key] = _overlayLarge;   // unbound = not registered
            _hotkey.ClearKeys();
            foreach (var k in _overlays.Keys) _hotkey.AddKey(k);
        }

        /// <summary>Open or close the card search — the in-game 🔍 button, a host's menu. Any thread.</summary>
        public void ToggleSearch()
        {
            _ui?.BeginInvoke(new Action(() =>
            {
                if (_overlays != null)
                    foreach (var w in _overlays.Values) { if (!ReferenceEquals(w, _overlayLarge)) w.HideIfOpen(); }
                NoteCardsNeeded();
                Task.Run(() => RefreshLocaleArtAsync(used: true));
                _overlayLarge?.Toggle();
            }));
        }

        // ── Languages ────────────────────────────────────────────────────────────────────────────

        // Hero names for the standings panel, in the card language (null → the host's English name).
        private string HeroDisplayName(string cardId) => _store?.Lookup(cardId)?.DisplayName;

        // The language switched (setting, client, or its snapshot arrived): everything that shows
        // card names, art, the game's words or the plugin's own texts follows — what is built once
        // relabels, what is cached is re-pushed. UI thread.
        private void OnCardLanguageChanged()
        {
            Ui.DarkGiftPanel.SetKeywordHighlight(_cardLanguage.Vocab.Keyword.Values);
            LanguageChanged?.Invoke();
            _overlayLarge?.OnLanguageChanged();
            _darkGifts?.OnLanguageChanged();
            _lobbyTribes?.OnLanguageChanged();
            _turnCounter?.OnLanguageChanged();
            _apmPanel?.OnLanguageChanged();
            _timewarp?.OnLanguageChanged();
            _cardBar?.OnLanguageChanged();
            _sessionPanel?.OnLanguageChanged();
            _boardPanel?.OnLanguageChanged();
            _bgHud?.OnLanguageChanged();
            _bgMmr?.OnLanguageChanged();
            _searchButton?.Relabel();
            _bell?.Relabel();
            _arrangeBanner?.Relabel();
            _settings?.OnLanguageChanged();
            PushUpdateUi();   // the cached notice renders through its catalog key
            // A switch happens in Settings, whose pictures show cards by name, and the search may be open:
            // the language is being USED, so pull its snapshot now if it is missing or from an older patch
            // (a current one costs nothing). Otherwise the cards added since read English.
            NoteCardsNeeded();
            Task.Run(() => RefreshLocaleArtAsync(used: false));
            Log("Language applied: " + _cardLanguage.Describe());
        }

        // The card language's snapshot is pulled only when the language is actually used — never on
        // a settings flip. "Used" = the card search is opened or already open while the language
        // changes, or a Battlegrounds match is on (Update). The service dedupes and backs off;
        // this is a cheap hint.
        private void NoteCardsNeeded()
        {
            if (_cardLanguage == null || _cardLanguage.DataCurrent) return;
            Task.Run(() => _cardLanguage.EnsureDataAsync());
        }

        private DateTime _lastDataNeedCheck = DateTime.MinValue;
        private void EnsureCardDataWhenInMatch()
        {
            if (_cardLanguage == null || _cardLanguage.DataCurrent) return;
            var now = DateTime.UtcNow;
            if ((now - _lastDataNeedCheck).TotalSeconds < 5) return;
            _lastDataNeedCheck = now;
            bool inBg = false;
            try { var g = HostServices.Game; inBg = g != null && g.IsBattlegroundsMatch; } catch { }
            if (inBg) Task.Run(() => _cardLanguage.EnsureDataAsync());
        }

        private void ApplySettings()
        {
            _config.Save();
            _cardLanguage?.Refresh();   // no-op unless the resolved language changed; a change applies from cache, downloads nothing
            RewireHotkeys();
            _overlayLarge?.RefreshPool();   // pick up a Show-Duos change live
            _floating?.OnSettingChanged();  // reconcile floating-card visibility (Hide-with-app toggle)
            ReapplyFeatures();
        }

        // The settings were replaced wholesale (a config import, a preset): the boxes that read their
        // place and size once are closed, to be built again from the new values, or told to re-read.
        private void ReloadLayout()
        {
            try { _bgHud?.CloseAll(); } catch { }
            try { _bgMmr?.CloseAll(); } catch { }
            Ui.PanelDock.Init(_config);
            _lobbyTribes?.ReloadPlacement();
            _turnCounter?.ReloadPlacement();
            _apmPanel?.ReloadPlacement();
            _timewarp?.ReloadPlacement();
            _cardBar?.ReloadPlacement();
            _effects?.ReloadPlacement();
            _sessionPanel?.ReloadPlacement();
            _boardPanel?.ReloadPlacement();
            _oddsBox?.OnSettingsChanged();
            ApplySettings();
        }

        // Re-evaluate every canvas feature against the current settings AND the current arrange
        // session. Split out of ApplySettings so entering/leaving arrange can reuse it WITHOUT
        // _config.Save() — that separation is what keeps a temporary force-on out of config.xml.
        // The in-game panels' typeface: set on the overlay canvas, which every panel's text inherits.
        // Only a change touches it (it re-lays out every panel), and the dock re-fits after it.
        private string _overlayFont;
        private void ApplyOverlayFont()
        {
            var canvas = HostServices.Overlay?.Canvas;
            string id = _config.FontChoice ?? "";
            if (canvas == null || id == _overlayFont) return;
            _overlayFont = id;
            var pick = Ui.UiFont.Pick(id);
            Log("font: " + pick.Name + (pick.Body == null ? "" : " (drawn at " + pick.BodyScale.ToString("0.00") + "x, headings " + pick.HeadScale.ToString("0.00") + "x)"));
            canvas.Dispatcher.BeginInvoke(new Action(() =>
            {
                Ui.UiFont.Apply(canvas, Ui.UiFont.Pick(id));
                Ui.PanelDock.Invalidate();
            }));
        }

        private void ReapplyFeatures()
        {
            ApplyOverlayFont();
            if (Ui.TribeIcons.Apply(_config)) _overlayLarge?.OnTypeIconsChanged();      // before the panels below draw again
            Ui.PanelFill.Apply(_config);                                                 // the boxes' fill and text tones, likewise
            Ui.PanelInk.Apply(_config);
            _bgHud?.OnSettingsChanged();    // show/hide the trinkets/anomaly HUD per its toggles
            _bgMmr?.OnSettingsChanged();    // opponent-MMR reader on/off
            _darkGifts?.OnSettingsChanged(); // Dark Gift panel on/off
            _lobbyTribes?.OnSettingsChanged();
            _turnCounter?.OnSettingsChanged();
            _apmPanel?.OnSettingsChanged();
            _timewarp?.OnSettingsChanged();
            _cardBar?.OnSettingsChanged();
            _effects?.OnSettingsChanged();
            _sessionPanel?.OnSettingsChanged();
            Ui.PanelFrame.Apply(_config);
            Ui.PanelDock.Invalidate();
            _boardPanel?.OnSettingsChanged();
            _oddsBox?.OnSettingsChanged();
            _searchButton?.OnSettingsChanged(); // in-game search button on/off
            _stream?.OnSettingsChanged();       // after the look settings above: its panels wear them too
            _bell?.OnSettingsChanged();         // stands down during an arrange session
        }

        // Enter/leave arrange mode for ONE feature. Everything else on the canvas stands down for the
        // duration (see ArrangeSession), and Hearthstone is brought forward because the overlay only
        // draws while the game has focus — otherwise the user would click Arrange and see nothing.
        private void SetArrangeMode(Ui.ArrangeTarget target)
        {
            Ui.ArrangeSession.Set(target);
            if (target != Ui.ArrangeTarget.None)
            {
                // The host's own helper: it restores a minimized window and satisfies Windows'
                // foreground lock, which a bare SetForegroundWindow from a background process does not.
                try { HostServices.Shell?.BringHearthstoneToForeground(); } catch { }
            }
            _bgHud?.SetArrange(target);
            _bgMmr?.SetArrange(target);
            ReapplyFeatures();

            // A Done button on the overlay itself: clicking back into the settings window would take
            // focus off Hearthstone, and the overlay hides the moment that happens.
            if (_arrangeBanner == null) _arrangeBanner = new Ui.ArrangeBanner(() => _settings?.EndArrangeFromOverlay(), ResetArranged);
            _arrangeBanner.Show(target);
        }

        // "Restore default" on the arrange strip: the arranged feature forgets its saved place and
        // size and is drawn again where and as large as a first run shows it.
        private void ResetArranged(Ui.ArrangeTarget target)
        {
            switch (target)
            {
                case Ui.ArrangeTarget.Trinkets:
                    _config.LesserTrinketHud = new HudPlacement(); _config.GreaterTrinketHud = new HudPlacement();
                    _config.Trinket3Hud = new HudPlacement(); _config.Trinket4Hud = new HudPlacement();
                    break;
                case Ui.ArrangeTarget.Anomaly: _config.AnomalyHud = new HudPlacement(); break;
                case Ui.ArrangeTarget.MmrPanel: _config.MmrPanelHud = new HudPlacement(); break;
                case Ui.ArrangeTarget.Boards: _config.OpponentBoardsHud = new HudPlacement(); break;
                case Ui.ArrangeTarget.SearchButton: _config.SearchButtonHud = new HudPlacement(); break;
                case Ui.ArrangeTarget.Bell: _config.BellHud = new HudPlacement(); break;
                case Ui.ArrangeTarget.Odds: _config.FightOddsHud = new HudPlacement(); break;
                case Ui.ArrangeTarget.Effects:
                    _config.EffectHud1 = new HudPlacement(); _config.EffectHud2 = new HudPlacement(); _config.EffectHud3 = new HudPlacement();
                    _config.EffectHud4 = new HudPlacement(); _config.EffectHud5 = new HudPlacement(); _config.EffectHud6 = new HudPlacement();
                    break;
                case Ui.ArrangeTarget.EffectPin:      // the counter goes back to the six places
                    var pins = EffectPinCodec.Pins(_config.EffectPins);
                    pins.Remove(Ui.ArrangeSession.Counter ?? "");
                    _config.EffectPins = EffectPinCodec.WritePins(pins);
                    break;
                default: return;
            }
            Log("arrange: " + target + " restored to its default place");
            ReloadLayout();
            // ReloadLayout closed the HUD and sidebar boxes; the session is still on, so they come back.
            _bgHud?.SetArrange(target);
            _bgMmr?.SetArrange(target);
            ReapplyFeatures();
        }

        // The quick card bar's typing window over its field: the keys come to it until Esc or a click elsewhere.
        private void OpenCardTyping()
        {
            if (_cardBar == null || !_cardBar.Shown) return;
            if (_cardTyping == null)
            {
                _cardTyping = new Ui.CardBarTyping();
                _cardTyping.Typed += t => _cardBar.SetText(t);
                _cardTyping.Enter += () => _cardBar.KeepFirst();
                _cardTyping.Ended += back =>
                {
                    _cardBar.SetTyping(false);
                    if (back) { try { HostServices.Shell?.BringHearthstoneToForeground(); } catch { } }    // hiding alone does not hand the keys back
                };
            }
            _cardBar.SetTyping(true);
            try { HostServices.Overlay?.Canvas?.UpdateLayout(); } catch { }
            var r = _cardBar.TextRect();
            if (r.IsEmpty) { _cardBar.SetTyping(false); return; }
            _cardTyping.ShowAt(r, _cardBar.TextFontSize, _cardBar.TextFont, _cardBar.Text);
        }

        private void OnHotkeyPressed(Key key, string foreground)
        {
            Log($"Hotkey {key} pressed  (foreground = {foreground})");

            // Debounce per key: auto-repeat sends repeated WM_KEYDOWNs while held.
            var now = DateTime.UtcNow;
            if (_lastToggle.TryGetValue(key, out DateTime last) && (now - last).TotalMilliseconds < 300)
                return;
            _lastToggle[key] = now;

            // Hook callback should return fast; marshal UI work asynchronously.
            _ui?.BeginInvoke(new Action(() =>
            {
                if (_overlays == null || !_overlays.TryGetValue(key, out OverlayBase target)) return;
                // Only one variant open at a time — hide the others, then toggle this one.
                foreach (var w in _overlays.Values)
                    if (!ReferenceEquals(w, target)) w.HideIfOpen();
                NoteCardsNeeded();
                target.Toggle();
            }));
        }

        /// <summary>Test aid: drives the quick card bar as clicks and typing would (CardBarPanel.TestCommand). UI thread.</summary>
        public void TestCardBar(string commands)
        {
            // "timewarp open|close": a click on the Timewarp box's head; "typing": the bar's field clicked.
            if (commands.StartsWith("timewarp ", StringComparison.Ordinal)) { _timewarp?.TestToggle(commands.EndsWith("open", StringComparison.Ordinal)); return; }
            if (commands == "typing") { OpenCardTyping(); return; }
            _cardBar?.TestCommand(commands);
        }

        /// <summary>Test aid: "Name=value" lines set those settings and apply them as a click in the
        /// settings window would (bool, int, double or string properties of the config). Returns what it
        /// did, one entry per line. UI thread.</summary>
        public string TestSet(string lines)
        {
            var done = new List<string>();
            foreach (var raw in (lines ?? "").Split('\n'))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string name = line.Substring(0, eq).Trim(), value = line.Substring(eq + 1).Trim();
                var prop = typeof(PluginConfig).GetProperty(name);
                try
                {
                    object v = prop == null ? null
                        : prop.PropertyType == typeof(bool) ? bool.Parse(value)
                        : prop.PropertyType == typeof(int) ? int.Parse(value, System.Globalization.CultureInfo.InvariantCulture)
                        : prop.PropertyType == typeof(double) ? double.Parse(value, System.Globalization.CultureInfo.InvariantCulture)
                        : prop.PropertyType == typeof(string) ? (object)value : null;
                    if (v == null || !prop.CanWrite) { done.Add(name + ": not settable"); continue; }
                    prop.SetValue(_config, v);
                    done.Add(name + "=" + value);
                }
                catch (Exception ex) { done.Add(name + ": " + ex.Message); }
            }
            ApplySettings();
            return string.Join(", ", done);
        }

        /// <summary>Open (or focus) the settings window. UI thread.</summary>
        /// <summary>Test aid: open the settings with that typed into their search box.</summary>
        /// "snap <page>" opens that page instead and saves it as settings.png beside the program; "close" closes the window;
        /// "quiet" opens it without taking the focus (to film it while the PC is in use).
        public void OpenSettings(string search)
        {
            if (search == "close") { try { _settings?.Close(); } catch { } return; }
            if (search == "quiet") { _quietOpen = true; try { OpenSettings(); } finally { _quietOpen = false; } return; }
            if (search == "f3") { ToggleSearch(); return; }      // the card search as its key opens it
            if (search.StartsWith("frames ", StringComparison.Ordinal))
            {
                // "frames <fps> <scale> <folder>": the Assemble panels picture's loop as PNG frames.
                var a = search.Substring(7).Trim().Split(new[] { ' ' }, 3);
                int fps; double scale;
                if (a.Length == 3 && int.TryParse(a[0], out fps) && double.TryParse(a[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out scale))
                    try { _settings?.TestFrames(a[2], fps, scale); } catch { }
                return;
            }
            if (search.StartsWith("framesof ", StringComparison.Ordinal))
            {
                // "framesof <demo> <fps> <scale> <folder>": a settings picture's loop as PNG frames (assemble, thief, tier7).
                var a = search.Substring(9).Trim().Split(new[] { ' ' }, 4);
                int fps; double scale;
                if (a.Length == 4 && int.TryParse(a[1], out fps) && double.TryParse(a[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out scale))
                    try { _settings?.TestFrames(a[3], fps, scale, a[0]); } catch { }
                return;
            }
            if (search.StartsWith("tip ", StringComparison.Ordinal))
            {
                // The n-th styled tooltip on the open page, opened as a hover would (to picture it).
                int n; if (int.TryParse(search.Substring(4).Trim(), out n)) try { _settings?.TestTip(n); } catch { }
                return;
            }
            if (search == "whatsnew") { OpenSettings(); _settings?.ShowWhatsNew(); return; }      // as a click on the update's notice
            if (search.StartsWith("note ", StringComparison.Ordinal))
            {
                // "note N": the N-th patch-notes entry's "Show me", as its button does.
                int n; if (int.TryParse(search.Substring(5).Trim(), out n)) try { _settings?.TestNote(n); _settings?.TestSnap("current full@0.6", System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.png")); } catch { }
                return;
            }
            if (search.StartsWith("ready ", StringComparison.Ordinal))
            {
                // "ready <name>": a ready-made config applied as its button does (settings opened unseen if closed).
                if (_settings == null) { _quietOpen = _snapOpen = true; try { OpenSettings(); } finally { _quietOpen = _snapOpen = false; } }
                try { _settings?.TestReady(search.Substring(6).Trim()); } catch { }
                return;
            }
            if (search.StartsWith("move ", StringComparison.Ordinal))
            {
                // "move <folder>": the toolkit moved there as Settings' Move button does after its folder dialog.
                string to = search.Substring(5).Trim();
                try { _config.Save(); } catch { }
                System.Threading.Tasks.Task.Run(() =>
                {
                    string why;
                    try { why = Host.HostServices.Shell.MoveToolkit(to); } catch (Exception ex) { why = ex.Message; }
                    Log("move test aid: " + to + ": " + (why ?? "started"));
                });
                return;
            }
            if (search.StartsWith("arrange ", StringComparison.Ordinal))
            {
                // Test aid: "arrange effects" | "arrange pin <counter id>" | "arrange <target>" | "arrange done": an arrange as its
                // button starts it, without the settings window (the strip's Done needs the window: use "done").
                var a = search.Substring(8).Trim().Split(' ');
                if (a[0] == "done") SetArrangeMode(Ui.ArrangeTarget.None);
                else if (a[0] == "effects") SetArrangeMode(Ui.ArrangeTarget.Effects);
                else if (a[0] == "pin" && a.Length > 1) { Ui.ArrangeSession.Counter = a[1]; SetArrangeMode(Ui.ArrangeTarget.EffectPin); }
                else { Ui.ArrangeTarget t; if (Enum.TryParse(a[0], true, out t)) SetArrangeMode(t); }     // any target by name: mmrpanel, trinkets, bell…
                Log("arrange test aid: " + search);
                return;
            }
            if (search == "f3quiet")
            {
                // The card search on screen without taking the focus (to film it while the PC is in use).
                try { if (!_overlayLarge.IsVisible) { _overlayLarge.ShowActivated = false; _overlayLarge.Show(); } } catch { }
                return;
            }
            bool snap = search.StartsWith("snap ", StringComparison.Ordinal);
            if (snap)
            {
                // A snap never takes the focus and is never seen: opened quietly outside every screen (the
                // picture is rendered from the window's visuals), or left as it is when already open.
                if (_settings == null) { _quietOpen = _snapOpen = true; try { OpenSettings(); } finally { _quietOpen = _snapOpen = false; } }
            }
            else OpenSettings();
            try
            {
                if (snap)
                    _settings?.TestSnap(search.Substring(5).Trim(), System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.png"));
                else _settings?.TestSearch(search);
            }
            catch (Exception e) { Log("settings trigger failed: " + e); }
        }

        /// <summary>The settings window has closed. UI thread.</summary>
        public event Action SettingsClosed;
        private bool _quietOpen, _snapOpen;

        public void OpenSettings()
        {
            // Shown too, not just activated: the window hides itself while a HUD is being arranged, and
            // Activate() alone would do nothing visible. Raised as well: it is not topmost, so it may sit
            // behind the game or be minimized.
            if (_settings != null) { _settings.BringToFront(); return; }
            _settings = new SettingsWindow(_config, _store, _cardLanguage, _hotkey, ApplySettings, SetArrangeMode,
            _version.ToString(), CheckForUpdatesInteractive,
            n => OpenDownloadPage(n?.DownloadUrl), SkipVersion);
            _settings.OddsReports = _oddsReports?.Available == true;
            _settings.ReloadLayout = ReloadLayout;
            _settings.Closed += (s, e) => { _settings = null; SettingsClosed?.Invoke(); };
            if (_quietOpen) _settings.ShowActivated = false;
            if (_snapOpen)
            {
                _settings.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
                _settings.Left = System.Windows.SystemParameters.VirtualScreenLeft - 4000;
                _settings.Top = 0;
            }
            if (_quietOpen) _settings.Show(); else _settings.BringToFront();
            _settings.RefreshUpdateStatus(_lastUpdateNotice);   // seed with what's already known
        }
    }
}
