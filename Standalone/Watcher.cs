using System;
using System.Diagnostics;
using System.Threading;
using Forms = System.Windows.Forms;

namespace Toolkit.Standalone
{
    /// <summary>
    /// The --autostart mode: started with Windows, it only waits. A tray icon, a timer, no card data and
    /// no WPF. When Hearthstone starts it launches the toolkit (--with-hs), which closes itself again
    /// when Hearthstone does. Its own icon hides while the toolkit (with its own icon) runs. Exit in either
    /// icon's menu ends both; the next sign-in starts it again.
    /// </summary>
    internal static class Watcher
    {
        public static int Run()
        {
            bool fresh;
            using (var mutex = new Mutex(true, Shared.WatcherMutex, out fresh))
            {
                if (!fresh) return 1;
                Shared.LogTag = "[watcher] ";
                Shared.UseOwnDataFolder();
                // Only the language from config.xml, not the whole settings object: XmlSerializer
                // alone would cost the idle process several MB. Likewise only the three tray texts.
                var text = Shared.TrayStrings(Shared.ConfiguredLanguage(),
                    "standalone.tray.waiting", "standalone.tray.startNow", "standalone.tray.exit");
                Shared.Log("waiting for Hearthstone");

                var quit = Shared.OpenQuitSignal();
                var exitAll = new EventWaitHandle(false, EventResetMode.ManualReset, Shared.WatcherQuitEvent);
                exitAll.Reset();
                var tray = new Forms.NotifyIcon
                {
                    Icon = Shared.TrayIcon(),
                    Text = Trim(text["standalone.tray.waiting"]),
                    Visible = true,
                    ContextMenuStrip = TrayMenu.Create()
                };
                int launchedFor = 0;   // the Hearthstone process the toolkit was last started for
                bool trimmed = false;
                Action launch = () =>
                {
                    try { Process.Start(Shared.ExePath, "--with-hs"); Shared.Log("started the toolkit"); }
                    catch (Exception ex) { Shared.Log("could not start the toolkit: " + ex.Message); }
                };
                TrayMenu.Add(tray.ContextMenuStrip, text["standalone.tray.startNow"], (s, e) => launch());
                TrayMenu.Add(tray.ContextMenuStrip, text["standalone.tray.exit"], (s, e) => Forms.Application.Exit());
                // A click brings the toolkit up with its settings open; it leaves again when they close.
                tray.MouseClick += (s, e) =>
                {
                    if (e.Button != Forms.MouseButtons.Left) return;
                    try { Process.Start(Shared.ExePath, "--with-hs --settings"); Shared.Log("tray click: started the toolkit with its settings"); }
                    catch (Exception ex) { Shared.Log("could not start the toolkit: " + ex.Message); }
                };

                // Straight after a fresh install (Setup leaves the marker) the toolkit comes up once without
                // Hearthstone, to show its settings; it leaves again when they close.
                try
                {
                    if (System.IO.File.Exists(System.IO.Path.Combine(Shared.DataDir, "setup-welcome.txt")))
                    { Process.Start(Shared.ExePath, "--with-hs --welcome"); Shared.Log("fresh install: started the toolkit to show its settings"); }
                    // After an update (Setup restarts only this watcher, a silent one restarts nothing until the
                    // next sign-in) the toolkit comes up once to show its notice; it leaves again when that closes.
                    else if (Shared.UpdatedSinceLastRun())
                    { Process.Start(Shared.ExePath, "--with-hs --updated"); Shared.Log("new version: started the toolkit to show its notice"); }
                }
                catch (Exception ex) { Shared.Log("could not start the toolkit: " + ex.Message); }

                var timer = new Forms.Timer { Interval = 3000 };
                timer.Tick += (s, e) =>
                {
                    if (quit.WaitOne(0) || exitAll.WaitOne(0)) { Forms.Application.Exit(); return; }
                    bool toolkitUp = Shared.Exists(Shared.ToolkitMutex);
                    tray.Visible = !toolkitUp;
                    int hs;
                    HsWindow.Find(out hs);
                    // Once per Hearthstone run: a toolkit the player closed stays closed until the next —
                    // also one that was already running when Hearthstone started (begun from a shortcut).
                    if (hs != 0 && toolkitUp) launchedFor = hs;
                    else if (hs != 0 && hs != launchedFor) { launchedFor = hs; launch(); trimmed = false; }
                    // Once everything idle-time has run (start-up, the tray, a launch): give the memory back.
                    if (!trimmed) { trimmed = true; Shared.TrimMemory(); }
                };
                timer.Start();
                Forms.Application.Run();
                timer.Stop();
                tray.Visible = false;
                tray.Dispose();
                Shared.Log("exit");
                return 0;
            }
        }

        // NotifyIcon.Text throws past 63 characters.
        private static string Trim(string s) => s.Length > 63 ? s.Substring(0, 63) : s;
    }
}
