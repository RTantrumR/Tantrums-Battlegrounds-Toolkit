using System;

namespace Toolkit.Standalone
{
    /// <summary>
    /// Tantrum's Battlegrounds Toolkit without HDT. Two modes, one exe:
    ///   (no arguments)  the toolkit, until Exit — what the desktop / Start menu shortcut starts
    ///   --with-hs       the toolkit, closing when Hearthstone closes — what the watcher starts
    ///   --autostart     the watcher: started with Windows, idles in the tray until Hearthstone starts
    ///   --welcome       with --with-hs, from the watcher after a fresh install: the toolkit comes up
    ///                   without Hearthstone to show its settings once, and leaves when they close
    ///   --settings      with --with-hs, from a click on the watcher's tray icon: the same, settings open
    /// Main only dispatches; the watcher never touches WPF, so its process stays small.
    /// Log: %APPDATA%\TantrumsBattlegroundsToolkit\standalone.log.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (Array.IndexOf(args, "--autostart") >= 0) return Watcher.Run();
            if (Array.IndexOf(args, "--feed-states") >= 0) return StateFeed.Run(args);
            if (Array.IndexOf(args, "--sim-tests") >= 0) return SimTests.Run();   // dev: the combat simulator's rule tests
            if (Array.IndexOf(args, "--sim-fights") >= 0 || Array.IndexOf(args, "--sim-pairs") >= 0 || Array.IndexOf(args, "--sim-lint") >= 0 || Array.IndexOf(args, "--sim-fixtures") >= 0 || Array.IndexOf(args, "--sim-trace") >= 0) return SimHarness.Run(args);   // dev: combat simulator harness   // dev: recorded games into the match recorder
            if (Array.IndexOf(args, "--link-test") >= 0)   // dev: --link-test <data folder> <file>: what "My stats" would open (TOOLKIT_LINK_URL)
            {
                int i = Array.IndexOf(args, "--link-test");
                if (args.Length < i + 3) return 2;
                string url = HsbgCardLookup.Game.MatchLink.RequestAsync(args[i + 1], "test").GetAwaiter().GetResult();
                System.IO.File.WriteAllText(args[i + 2], url ?? "(none)");
                return url != null ? 0 : 1;
            }
            // WPF names every window class "HwndWrapper[<exe>;<thread name>;<random GUID>]". OBS's Window
            // Capture, left on its defaults, picks Windows Graphics Capture (the only method that keeps a
            // transparent window's alpha) and finds the window again by title only for classes containing
            // "Chrome"; any other class gets BitBlt (black) and is matched by class, which the GUID changes
            // every run. With this name a streamer picks the overlay in OBS and changes nothing.
            System.Threading.Thread.CurrentThread.Name = "ToolkitUI-Chrome";
            return ToolkitHost.Run(args);
        }
    }
}
