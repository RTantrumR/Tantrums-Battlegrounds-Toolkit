using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using HsbgCardLookup;
using HsbgCardLookup.Config;
using HsbgCardLookup.Host;
using HsbgCardLookup.Localization;
using Forms = System.Windows.Forms;

namespace Toolkit.Standalone
{
    /// <summary>
    /// The toolkit mode: our memory reader feeds the host seams, our own window over Hearthstone is the
    /// overlay surface, and the plugin's whole ToolkitApp runs on top, unchanged. Started by hand (a
    /// shortcut) it stays until Exit; started by the watcher (--with-hs) it closes when Hearthstone does.
    /// </summary>
    internal static class ToolkitHost
    {
        public static int Run(string[] args)
        {
            bool fresh;
            using (var mutex = new Mutex(true, Shared.ToolkitMutex, out fresh))
            {
                Shared.UseOwnDataFolder();
                if (!fresh) { Shared.Log("=== refused: another instance is running (args: " + string.Join(" ", args) + ")"); return 1; }
                bool ignoreFocus = Array.IndexOf(args, "--ignore-focus") >= 0;
                bool withHs = Array.IndexOf(args, "--with-hs") >= 0;
                bool welcome = Array.IndexOf(args, "--welcome") >= 0;
                bool showSettings = Array.IndexOf(args, "--settings") >= 0;   // the watcher's tray icon was clicked
                bool updated = Array.IndexOf(args, "--updated") >= 0;         // the watcher saw a new version: its notice
                Shared.Log("=== start" + (withHs ? " (with Hearthstone)" : "") + (ignoreFocus ? " (TEST MODE: --ignore-focus)" : "") + (HsbgCardLookup.Host.Wine.Running ? " (Wine)" : ""));
                Action<string> log = Shared.Log;

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var ui = app.Dispatcher;
                // A mistake in one click handler or panel must not close the whole toolkit mid-match: log it
                // and carry on. The first 20 are logged in full, then one in a thousand, so a fault that
                // repeats every frame cannot fill the disk.
                int uiFaults = 0;
                app.DispatcherUnhandledException += (s, e) =>
                {
                    int n = Interlocked.Increment(ref uiFaults);
                    if (n <= 20 || n % 1000 == 0) Shared.Log("!! UI error #" + n + " (kept running): " + e.Exception);
                    e.Handled = true;
                };
                System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => { Shared.Log("!! background task error: " + e.Exception?.GetBaseException()); e.SetObserved(); };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Shared.Log("!! fatal: " + e.ExceptionObject);
                var overlay = new OverlayWindow { IgnoreFocus = ignoreFocus, Log = log };

                // The host seams, then the plugin's own pieces exactly as its OnLoad builds them.
                var game = new StandaloneGameState { HoldLost = TimeSpan.FromSeconds(5) };     // a lost read keeps the match up 5 s
                HostServices.Use(game, new StandaloneMemory(game), new StandaloneOverlay(overlay), new StandaloneShell());

                // Three parts, as the plugin reports it: the updater compares and stores this string.
                var v = typeof(ToolkitApp).Assembly.GetName().Version;
                var toolkit = new ToolkitApp(new Version(v.Major, v.Minor, v.Build), log);

                var reader = new GameReader(log);
                if (Array.IndexOf(args, "--dump-entities") >= 0)
                {
                    reader.DumpPath = Path.Combine(Shared.ExeDir, "entities-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".jsonl");
                    Shared.Log("TEST MODE: dumping entities to " + reader.DumpPath);
                }
                var tray = new Forms.NotifyIcon
                {
                    Icon = Shared.TrayIcon(),
                    Text = ignoreFocus ? "TEST MODE (draws without focus)" : ToolkitApp.DisplayName,
                    Visible = true,
                    ContextMenuStrip = TrayMenu.Create()
                };
                HsbgCardLookup.Ui.TrayFlight.LogoPath = Path.Combine(Shared.ExeDir, "toolkit.ico");
                HsbgCardLookup.Ui.TrayFlight.Target = () =>
                {
                    var place = TrayPlace.Of(tray);
                    Shared.Log("settings closing: tray icon at " + (place.HasValue ? place.Value.ToString() : "unknown") + " (" + TrayPlace.Found + ")");
                    return place;
                };
                Forms.ToolStripItem searchItem = null, settingsItem = null, exitItem = null;
                Action relabel = () =>
                {
                    searchItem.Text = Strings.T("plugin.menu.openOverlay");
                    settingsItem.Text = Strings.T("plugin.settings");
                    exitItem.Text = Strings.T("standalone.tray.exit");
                };
                searchItem = TrayMenu.Add(tray.ContextMenuStrip, "", (s, e) => toolkit.ToggleSearch());
                settingsItem = TrayMenu.Add(tray.ContextMenuStrip, "", (s, e) => ui.BeginInvoke(new Action(toolkit.OpenSettings)));
                exitItem = TrayMenu.Add(tray.ContextMenuStrip, "", (s, e) => { Shared.Log("tray: exit"); Shared.CloseWatcher(); app.Shutdown(); });
                // A click opens the settings, a double click the card search: the click waits out the
                // double-click time first, since a double click begins with one.
                var clickWait = new Forms.Timer { Interval = Forms.SystemInformation.DoubleClickTime };
                clickWait.Tick += (s, e) => { clickWait.Stop(); ui.BeginInvoke(new Action(toolkit.OpenSettings)); };
                tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) { clickWait.Stop(); clickWait.Start(); } };
                tray.DoubleClick += (s, e) => { clickWait.Stop(); toolkit.ToggleSearch(); };
                toolkit.LanguageChanged += relabel;

                // Setup's "close down" signal.
                var quit = Shared.OpenQuitSignal();
                var stop = new ManualResetEvent(false);
                var quitWatch = new Thread(() =>
                {
                    if (WaitHandle.WaitAny(new WaitHandle[] { quit, stop }) == 0)
                    {
                        Shared.Log("Setup asked the toolkit to close");
                        ui.BeginInvoke(new Action(app.Shutdown));
                    }
                }) { IsBackground = true, Name = "quit" };

                // Started by the player (a shortcut, not the watcher): once the first read tells what there is,
                // a notice in the corner says the toolkit runs and what it waits for. None when a match is on:
                // the overlay itself shows then.
                bool startNotice = !withHs;
                DateTime startNoticeBy = DateTime.MaxValue;
                Action<Snapshot> decideStartNotice = snap =>
                {
                    if (!startNotice) return;
                    if (startNoticeBy == DateTime.MaxValue) startNoticeBy = DateTime.UtcNow.AddSeconds(5);
                    if (snap != null) { startNotice = false; if (!snap.IsBattlegrounds) toolkit.ShowStartNotice(true); }
                    else if (!Shared.HearthstoneRunning()) { startNotice = false; toolkit.ShowStartNotice(false); }
                    else if (DateTime.UtcNow >= startNoticeBy) { startNotice = false; toolkit.ShowStartNotice(true); }   // still loading
                };

                // Reader thread: a snapshot every 250 ms during a Battlegrounds game, handed to the UI thread;
                // every second otherwise (menus, other modes, no Hearthstone), when it only watches for one.
                var worker = new Thread(() =>
                {
                    string lastSummary = null;
                    int wait = 250, reads = 0, bigCard = 0;
                    Snapshot last = null;
                    // A Deity's card comes up at once as the mouse reaches the coin: told from the quick look, not the walk.
                    Action look = () =>
                    {
                        bool deities = last != null && last.Entities.Values.Any(IsDeityCoin);
                        if (deities || GameReader.GlanceWanted) reader.LookQuickly();
                        int big = deities ? reader.BigCardId : 0;
                        if (big == bigCard) return;
                        bigCard = big;
                        EntitySnap e;
                        bool deity = big != 0 && last.Entities.TryGetValue(big, out e) && IsDeityCoin(e);
                        ui.BeginInvoke(new Action(() => overlay.SetDeityCard(deity)));
                    };
                    while (true)
                    {
                        // Between two snapshots of a match, a quick look at what the game shows large, when asked for.
                        bool end = false;
                        if (wait == 250) for (int i = 0; i < 4 && !(end = stop.WaitOne(50)); i++) look();
                        if (end || stop.WaitOne(wait == 250 ? 50 : wait)) break;
                        if (wait == 250) look();
                        var snap = reader.Read();
                        wait = snap != null && snap.IsBattlegrounds ? 250 : 1000;
                        last = wait == 250 ? snap : null;
                        if (last == null) look();
                        string summary = Summary(snap);
                        if (summary != lastSummary) { Shared.Log(summary); lastSummary = summary; }
                        ui.BeginInvoke(new Action(() =>
                        {
                            game.Publish(snap);
                            decideStartNotice(snap);
                            overlay.SetCovered(snap != null && snap.FriendsListOpen, snap != null && snap.GameMenuOpen,
                                snap != null && snap.ChatOpen, snap != null && snap.ChatLogOpen, snap != null && snap.BookOpen);
                        }));
                        // A match's reads leave about 1 MB a second behind. Left alone it is collected only every 6 MB or
                        // so, each time from fresh pages: collected once a second the same few are used over.
                        if (wait == 250 && ++reads % 4 == 0) GC.Collect(1, GCCollectionMode.Forced);
                    }
                }) { IsBackground = true, Name = "reader" };

                // The toolkit's tick, every 100 ms on the UI thread.
                // Every 5 s also: close with Hearthstone (when the watcher started us), and warn once per
                // HDT run when HDT has this toolkit's plugin on too (two of everything otherwise).
                DateTime lastSlow = DateTime.MinValue, hsGoneSince = DateTime.MinValue, trimAt = DateTime.UtcNow.AddSeconds(30);
                bool sawHs = false, wasBg = false, trimmed = false;
                int warnedForHdt = 0;
                var poll = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(100) };
                poll.Tick += (s, e) =>
                {
                    try { toolkit.Update(); } catch (Exception ex) { Shared.Log("ToolkitApp.Update: " + ex.Message); }
                    if ((DateTime.UtcNow - lastSlow).TotalSeconds < 5) return;
                    lastSlow = DateTime.UtcNow;

                    // Give memory back once start-up has settled, once a minute in a match, and a little after each
                    // Battlegrounds game (its snapshots and the overlay's match elements are garbage then). In between
                    // the pages not used lately go back too (what is in use comes back by itself), but not while the
                    // player is in a window of ours: the card search, the settings.
                    bool bg = game.IsBattlegroundsMatch;
                    if (wasBg && !bg) trimAt = DateTime.UtcNow.AddSeconds(10);
                    if (bg && trimAt == DateTime.MinValue) trimAt = DateTime.UtcNow.AddSeconds(60);
                    wasBg = bg;
                    if (trimAt != DateTime.MinValue && DateTime.UtcNow >= trimAt)
                    {
                        trimAt = DateTime.MinValue; trimmed = true;
                        Shared.TrimMemory();
                        if (!bg) Shared.Log("memory trimmed: " + (GC.GetTotalMemory(false) >> 20) + " MB managed");
                    }
                    else if (trimmed && !Shared.OwnWindowInFront()) Shared.GivePagesBack();

                    if (withHs)
                    {
                        if (Shared.HearthstoneRunning()) { sawHs = true; hsGoneSince = DateTime.MinValue; }
                        else if (sawHs)
                        {
                            if (hsGoneSince == DateTime.MinValue) hsGoneSince = DateTime.UtcNow;
                            else if ((DateTime.UtcNow - hsGoneSince).TotalSeconds >= 10) { Shared.Log("Hearthstone closed: closing too"); app.Shutdown(); return; }
                        }
                    }

                    int hdtPid = Shared.ProcessId("HearthstoneDeckTracker.exe");
                    if (hdtPid != 0 && hdtPid != warnedForHdt && Shared.HdtPluginActive())
                    {
                        warnedForHdt = hdtPid;
                        Shared.Log("both running: HDT has the toolkit's plugin on");
                        tray.ShowBalloonTip(15000, ToolkitApp.DisplayName, Strings.T("standalone.bothRunning"), Forms.ToolTipIcon.Warning);
                    }

                    // Test aid: cursor.txt next to the exe ("x y" or "x y down", canvas units; "off" ends it)
                    // stands in for the mouse over the opponents' boards.
                    string cursorFile = Path.Combine(Shared.ExeDir, "cursor.txt");
                    if (File.Exists(cursorFile))
                    {
                        try
                        {
                            var parts = File.ReadAllText(cursorFile).Trim().Split(' ');
                            File.Delete(cursorFile);
                            if (parts.Length >= 2)
                            {
                                HsbgCardLookup.Ui.OpponentBoardPanel.TestCursor = new Point(double.Parse(parts[0]), double.Parse(parts[1]));
                                HsbgCardLookup.Ui.OpponentBoardPanel.TestDown = parts.Length > 2;
                            }
                            else HsbgCardLookup.Ui.OpponentBoardPanel.TestCursor = null;
                        }
                        catch { }
                    }

                    // Test aid: dock.trigger ("child parent Side", or "child apart") joins two boxes.
                    string dockFile = Path.Combine(Shared.ExeDir, "dock.trigger");
                    if (File.Exists(dockFile))
                    {
                        try
                        {
                            string[] parts = File.ReadAllText(dockFile).Trim().Split(' ');
                            File.Delete(dockFile);
                            HsbgCardLookup.Ui.PanelDock.TestJoin(parts[0], parts.Length > 2 ? parts[1] : null, parts.Length > 2 ? parts[2] : null);
                        }
                        catch { }
                    }

                    // Test aid: cardbar.trigger (CardBarPanel.TestCommand: "lobby …;tier 3;type Beast;text …;keepfirst").
                    string cardBarFile = Path.Combine(Shared.ExeDir, "cardbar.trigger");
                    if (File.Exists(cardBarFile))
                    {
                        try
                        {
                            string text = File.ReadAllText(cardBarFile).Trim();
                            File.Delete(cardBarFile);
                            Shared.Log("cardbar: " + text);
                            toolkit.TestCardBar(text);
                        }
                        catch { }
                    }

                    // Test aid: stall.trigger ("<ms>") holds the UI thread that long, as a slow moment would:
                    // what a gesture's mouse hook has to survive (Windows drops a hook that answers late).
                    string stallFile = Path.Combine(Shared.ExeDir, "stall.trigger");
                    if (File.Exists(stallFile))
                    {
                        int ms = 0; try { int.TryParse(File.ReadAllText(stallFile).Trim(), out ms); } catch { }
                        try { File.Delete(stallFile); } catch { }
                        Shared.Log("stall: " + ms + " ms");
                        if (ms > 0) Thread.Sleep(Math.Min(ms, 10000));
                    }

                    // Test aid: settings.trigger next to the exe opens the settings window.
                    string settingsFile = Path.Combine(Shared.ExeDir, "settings.trigger");
                    if (File.Exists(settingsFile))
                    {
                        // A word in the file goes into the settings' search box.
                        string term = ""; try { term = File.ReadAllText(settingsFile).Trim(); } catch { }
                        try { File.Delete(settingsFile); } catch { }
                        if (term.Length > 0) toolkit.OpenSettings(term); else toolkit.OpenSettings();
                    }

                    // Test aid: set.trigger holds "Name=value" lines; they are set and applied as in the settings.
                    string setFile = Path.Combine(Shared.ExeDir, "set.trigger");
                    if (File.Exists(setFile))
                    {
                        string lines = ""; try { lines = File.ReadAllText(setFile); } catch { }
                        try { File.Delete(setFile); } catch { }
                        Shared.Log("set: " + toolkit.TestSet(lines));
                    }

                    // Test aid: traymenu.trigger ("x,y" in screen pixels) opens the tray icon's menu there.
                    string trayMenuFile = Path.Combine(Shared.ExeDir, "traymenu.trigger");
                    if (File.Exists(trayMenuFile))
                    {
                        string at = ""; try { at = File.ReadAllText(trayMenuFile); } catch { }
                        try { File.Delete(trayMenuFile); } catch { }
                        var xy = at.Split(',');
                        int x, y;
                        if (at.StartsWith("png ", StringComparison.Ordinal))
                            Shared.Log("traymenu: " + TrayMenu.Render(tray.ContextMenuStrip, at.Substring(4).Trim(), 1));
                        else if (xy.Length == 2 && int.TryParse(xy[0].Trim(), out x) && int.TryParse(xy[1].Trim(), out y))
                            tray.ContextMenuStrip.Show(new System.Drawing.Point(x, y));
                    }

                    // Test aid: tribesmenu.trigger opens the lobby types box's layout menu under the cursor.
                    string menuFile = Path.Combine(Shared.ExeDir, "tribesmenu.trigger");
                    if (File.Exists(menuFile))
                    {
                        try { File.Delete(menuFile); } catch { }
                        HsbgCardLookup.Ui.LobbyTribesPanel.TestMenu();
                    }

                    // Test aid: testboard.trigger next to the exe switches a fixed sample board on or off.
                    string sampleFile = Path.Combine(Shared.ExeDir, "testboard.trigger");
                    if (File.Exists(sampleFile))
                    {
                        string title = "";
                        try { title = File.ReadAllText(sampleFile).Trim(); File.Delete(sampleFile); } catch { }
                        HsbgCardLookup.Ui.OpponentBoardPanel.TestTitle = title;   // its content, if any, captions the board
                        HsbgCardLookup.Ui.OpponentBoardPanel.TestBoard = !HsbgCardLookup.Ui.OpponentBoardPanel.TestBoard;
                    }

                    // Test aid: scene.trigger plays a scene for the dock's boxes ("menu", "start"; empty = the game).
                    string sceneFile = Path.Combine(Shared.ExeDir, "scene.trigger");
                    if (File.Exists(sceneFile))
                    {
                        string scene = "";
                        try { scene = File.ReadAllText(sceneFile).Trim(); File.Delete(sceneFile); } catch { }
                        HsbgCardLookup.Ui.PanelDock.TestScene = scene == "menu" || scene == "start" ? scene : null;
                        Shared.Log("scene: " + (HsbgCardLookup.Ui.PanelDock.TestScene ?? "the game"));
                    }

                    // Test aid: samplesession.trigger switches the sample session on or off, without the sample board.
                    string sessionFile = Path.Combine(Shared.ExeDir, "samplesession.trigger");
                    if (File.Exists(sessionFile))
                    {
                        try { File.Delete(sessionFile); } catch { }
                        HsbgCardLookup.Ui.SessionPanel.TestSession = !HsbgCardLookup.Ui.SessionPanel.TestSession;
                    }

                    // Test aid: drop a file named snap.trigger next to the exe to get snap.png.
                    string trigger = Path.Combine(Shared.ExeDir, "snap.trigger");
                    if (File.Exists(trigger))
                    {
                        try { File.Delete(trigger); } catch { }
                        Shared.Log("snap: " + overlay.SaveComposite(Path.Combine(Shared.ExeDir, "snap.png")));
                    }
                };

                // Started only to show the settings (--welcome, --settings) or an update's notice (--updated):
                // with them closed and no Hearthstone there is nothing to stay for, and the watcher that started
                // us goes on waiting.
                Action leaveIfIdle = () =>
                {
                    if (Shared.HearthstoneRunning()) return;
                    Shared.Log("nothing to show, no Hearthstone: closing");
                    app.Shutdown();
                };
                if (updated)
                    toolkit.NoticeClosed += leaveIfIdle;
                if (welcome || showSettings || updated)
                    toolkit.SettingsClosed += () =>
                    {
                        if (Shared.HearthstoneRunning()) return;
                        Shared.Log("settings closed, no Hearthstone: closing");
                        // After the settings' own flight to the tray has played.
                        var leave = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(900) };
                        leave.Tick += (s, e) => { leave.Stop(); app.Shutdown(); };
                        leave.Start();
                    };
                app.Startup += (s, e) =>
                {
                    toolkit.Start(ui); relabel(); worker.Start(); quitWatch.Start(); poll.Start();
                    if (showSettings) ui.BeginInvoke(new Action(toolkit.OpenSettings));
                    if (updated && !toolkit.UpdateNoticeShown) ui.BeginInvoke(leaveIfIdle);
                };
                app.Exit += (s, e) =>
                {
                    stop.Set(); poll.Stop();
                    try { toolkit.Stop(); } catch (Exception ex) { Shared.Log("ToolkitApp.Stop: " + ex.Message); }
                    tray.Visible = false; tray.Dispose(); reader.Dispose(); Shared.Log("=== exit");
                };
                app.Run();
                return 0;
            }
        }

        private static int Turn(Snapshot s)
        {
            EntitySnap g; int t;
            return s.Entities.TryGetValue(s.GameEntityId, out g) && g.Tags.TryGetValue(20, out t) ? t : -1;   // TURN
        }


        // A Deity's coin on a hero's portrait: its countdown entity, or the card of the coin, in the secret zone.
        private static bool IsDeityCoin(EntitySnap e)
        {
            int zone, sigil;
            return e.Tags != null && e.Tags.TryGetValue(49, out zone) && zone == 7
                && (e.CardId == "BG_OldGod" || e.Tags.TryGetValue(4922, out sigil) && sigil != 0);
        }

        // One line per change of what matters, so the log shows what the features were given.
        private static string Summary(Snapshot s)
        {
            if (s == null) return "no read";
            if (s.GameStateAddr == 0) return "region=" + s.Region + " no game, scene " + s.SceneMode + (s.HasOwnRating ? ", rating " + s.OwnRating + " / duos " + s.OwnDuosRating : ", no rating");
            return "region=" + s.Region + " game 0x" + s.GameStateAddr.ToString("X") + " tiles=" + s.Tiles.Count
                + " duoTeams=" + s.TeamsWithTwo + " over=" + s.HoveredHeroEntityId + " me=" + s.LocalPlayerEntityId + " opp=" + s.OpponentPlayerEntityId + " lobby=" + s.Lobby.Count + " tribes=[" + string.Join(",", s.LobbyTribes) + "]"
                + " entities~" + (s.Entities.Count / 25 * 25) + " turn=" + Turn(s) + " readMs~" + (s.ReadMs / 10 * 10);
        }
    }
}
