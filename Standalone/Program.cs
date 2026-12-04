using System;
using System.Linq;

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
    /// Log: userdata\standalone.log next to the exe (Shared.DataDir).
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // Started by the copy in the old folder after "Move the toolkit": finish the move first, before
            // anything reads the data folder.
            int moved = Array.IndexOf(args, "--moved-from");
            if (moved >= 0 && moved + 1 < args.Length)
            {
                if (!Relocate.Finish(args[moved + 1])) return 1;
                var rest = new System.Collections.Generic.List<string>(args);
                rest.RemoveRange(moved, 2);
                args = rest.ToArray();
            }
            int failed = Array.IndexOf(args, "--move-failed");
            if (failed >= 0 && failed + 1 < args.Length) Shared.Log("!! moving the toolkit failed, still here: " + args[failed + 1]);
            if (Array.IndexOf(args, "--autostart") >= 0) return Watcher.Run();
            if (Array.IndexOf(args, "--feed-states") >= 0) return StateFeed.Run(args);
            if (Array.IndexOf(args, "--sim-tests") >= 0) return SimTests.Run();   // dev: the combat simulator's rule tests
            if (args.Any(x => x.StartsWith("--sim-", StringComparison.Ordinal))) return SimHarness.Run(args);   // dev: combat simulator harness (any --sim- flag, so a new or mistyped one never starts the toolkit)   // dev: recorded games into the match recorder
            if (Array.IndexOf(args, "--link-test") >= 0)   // dev: --link-test <data folder> <file>: what "My stats" would open (TOOLKIT_LINK_URL)
            {
                int i = Array.IndexOf(args, "--link-test");
                if (args.Length < i + 3) return 2;
                string url = HsbgCardLookup.Game.MatchLink.RequestAsync(args[i + 1], "test").GetAwaiter().GetResult();
                System.IO.File.WriteAllText(args[i + 2], url ?? "(none)");
                return url != null ? 0 : 1;
            }
            if (Array.IndexOf(args, "--timewarp-pool") >= 0) return TimewarpPool(args);
            if (Array.IndexOf(args, "--timewarp-check") >= 0) return TimewarpCheck(args);
            if (Array.IndexOf(args, "--timewarp-shot") >= 0) return TimewarpShot.Run(args);   // dev: the Timewarp box into a picture
            if (Array.IndexOf(args, "--odds-shot") >= 0 || Array.IndexOf(args, "--odds-demo") >= 0) return OddsShot.Run(args);           // dev: the fight odds box into a picture
            // WPF names every window class "HwndWrapper[<exe>;<thread name>;<random GUID>]". OBS's Window
            // Capture, left on its defaults, picks Windows Graphics Capture (the only method that keeps a
            // transparent window's alpha) and finds the window again by title only for classes containing
            // "Chrome"; any other class gets BitBlt (black) and is matched by class, which the GUID changes
            // every run. With this name a streamer picks the overlay in OBS and changes nothing.
            System.Threading.Thread.CurrentThread.Name = "ToolkitUI-Chrome";
            return ToolkitHost.Run(args);
        }

        // dev: --timewarp-check <game Data\Win folder or -> <output file>
        // data/timewarp/rules.json held against the card data in use and the installed game's card tags: run it
        // after a patch. Exit 0 = nothing to look at, 1 = lines starting "!!" in the output.
        private static int TimewarpCheck(string[] args)
        {
            int i = Array.IndexOf(args, "--timewarp-check");
            if (args.Length < i + 3) return 2;
            var o = new System.Collections.Generic.List<string>();
            try
            {
                HsbgCardLookup.Config.PluginConfig.DataDirOverride = Shared.DataDir;
                var store = new HsbgCardLookup.Data.CardStore(); store.Load(); o.Add("cards: " + store.LoadInfo);
                var rules = HsbgCardLookup.Game.TimewarpRules.Current;
                System.Collections.Generic.Dictionary<int, System.Collections.Generic.Dictionary<int, int>> table = null;
                if (args[i + 1] != "-")
                {
                    table = HsbgCardLookup.Assets.GameCardTags.Read(System.IO.Path.Combine(args[i + 1], "dbf.unity3d"), HsbgCardLookup.Game.TimewarpOffers.Markers);
                    o.Add("game card table: " + (table == null ? "not read" : table.Count + " cards kept"));
                    if (table == null) return 1;
                }
                int flagged = rules.Check(store, table == null ? (Func<int, System.Collections.Generic.Dictionary<int, int>>)null
                    : id => { System.Collections.Generic.Dictionary<int, int> t; return table.TryGetValue(id, out t) ? t : null; }, table?.Keys, o);
                o.Add(flagged == 0 ? "OK: nothing to look at" : flagged + " to look at (lines starting !!)");
                return flagged == 0 ? 0 : 1;
            }
            catch (Exception ex) { o.Add(ex.ToString()); return 1; }
            finally { System.IO.File.WriteAllLines(args[i + 2], o); }
        }

        // dev: --timewarp-pool <game Data\Win folder> <minor|major> <lobby types, comma-separated or -> <board "Beast:3,Pirate:1" or ->
        //      <minions on board> <output file> [duos]
        // What the Timewarp panel would list, from the installed game's card tags and the card data in use.
        private static int TimewarpPool(string[] args)
        {
            int i = Array.IndexOf(args, "--timewarp-pool");
            if (args.Length < i + 7) return 2;
            var o = new System.Collections.Generic.List<string>();
            try
            {
                HsbgCardLookup.Config.PluginConfig.DataDirOverride = Shared.DataDir;      // the standalone's own card data, as in a real run
                var store = new HsbgCardLookup.Data.CardStore(); store.Load(); o.Add("cards: " + store.LoadInfo);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var table = HsbgCardLookup.Assets.GameCardTags.Read(System.IO.Path.Combine(args[i + 1], "dbf.unity3d"), HsbgCardLookup.Game.TimewarpOffers.Markers);
                o.Add("game card table: " + (table == null ? "not read" : table.Count + " cards kept") + ", " + sw.ElapsedMilliseconds + " ms");
                if (table == null) return 1;
                var lobby = args[i + 3] == "-" ? new string[0] : args[i + 3].Split(',');
                var board = new System.Collections.Generic.Dictionary<string, int>();
                if (args[i + 4] != "-") foreach (string p in args[i + 4].Split(',')) { var kv = p.Split(':'); board[kv[0]] = int.Parse(kv[1]); }
                var pool = HsbgCardLookup.Game.TimewarpOffers.Build(store, id => { System.Collections.Generic.Dictionary<int, int> t; return table.TryGetValue(id, out t) ? t : null; },
                    args[i + 2] == "major", lobby, board, int.Parse(args[i + 5]), Array.IndexOf(args, "duos") > i, new int[0]);
                Func<System.Collections.Generic.IEnumerable<HsbgCardLookup.Game.TimewarpCard>, string> list = cs =>
                    string.Join(", ", System.Linq.Enumerable.Select(cs, c => c.Card.Name.Replace("Timewarped ", "") + "(" + c.Cost + ")"));
                o.Add((pool.Major ? "Major" : "Minor") + ", " + pool.Count + " cards");
                foreach (var g in pool.Main) o.Add("MAIN " + g.Type + " " + g.Cards.Count + ": " + list(g.Cards));
                o.Add("hero powers " + pool.HeroPowers.Count + ": " + list(pool.HeroPowers));
                foreach (var g in pool.Types) o.Add(g.Type + " " + g.Cards.Count + ": " + list(g.Cards));
                o.Add("any lobby " + pool.AnyLobby.Count + ": " + list(pool.AnyLobby));
                o.Add("spells " + pool.Spells.Count + ": " + list(pool.Spells));
                return 0;
            }
            catch (Exception ex) { o.Add(ex.ToString()); return 1; }
            finally { System.IO.File.WriteAllLines(args[i + 6], o); }
        }
    }
}
