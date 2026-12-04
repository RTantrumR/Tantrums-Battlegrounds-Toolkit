using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using HsbgCardLookup.Data;
using HsbgCardLookup.Game;
using HsbgCardLookup.Sim;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Toolkit.Standalone
{
    /// <summary>
    /// Dev harness for the combat simulator (docs/branches/combat-sim).
    ///   --sim-fights &lt;match-records folder&gt; [runs]   scores the engine on recorded fights against their real results
    ///   --sim-pairs &lt;boards.jsonl.gz&gt; [runs] [build]  every reported board against every other: crashes, endless
    ///                                                  fights, unknown cards, and whether A-vs-B mirrors B-vs-A
    ///   --cards &lt;cards.json&gt;                          card data to use (an /api/cards answer); default: the standalone's cache
    /// Writes its report to the console and to sim-report.txt beside the input.
    /// </summary>
    internal static class SimHarness
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static StringBuilder _out;
        private static void Say(string s = "") { Console.WriteLine(s); _out.AppendLine(s); }

        public static int Run(string[] args)
        {
            _out = new StringBuilder();
            var data = SimData.Load();
            // Card data: --cards <a.json>[;<b.json>…] (/api/cards answers, the first that knows a card wins: a
            // recorded fight of an older patch needs that patch's cards), else the standalone's refreshed cache.
            var stores = new List<CardStore>();
            int ci = Array.IndexOf(args, "--cards");
            var files = ci >= 0 && args.Length > ci + 1 ? args[ci + 1].Split(';') : new string[0];
            if (files.Length == 0) files = new[] { (string)null };
            for (int k = 0; k < files.Length; k++)
            {
                if (files[k] != null)
                {
                    string dir = Path.Combine(Path.GetTempPath(), "toolkit-sim-cards", k.ToString(Inv));
                    Directory.CreateDirectory(Path.Combine(dir, "cache"));
                    File.Copy(files[k], Path.Combine(dir, "cache", "cards.json"), true);
                    HsbgCardLookup.Config.PluginConfig.DataDirOverride = dir;
                }
                else HsbgCardLookup.Config.PluginConfig.DataDirOverride = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TantrumsBattlegroundsToolkit");
                var st = new CardStore();
                if (!st.Load()) { Console.Error.WriteLine("card data: " + st.LoadInfo); return 2; }
                Say("cards: " + st.LoadInfo);
                stores.Add(st);
            }
            Func<string, HsbgCardLookup.Search.BgCard> byId = id => { foreach (var st in stores) { var c = st.Lookup(id); if (c != null) return c; } return null; };
            Func<int, HsbgCardLookup.Search.BgCard> byNumber = n => { foreach (var st in stores) { HsbgCardLookup.Search.BgCard c; if (st.ById.TryGetValue(n, out c)) return c; } return null; };
            var typeNames = stores.SelectMany(st => st.All).SelectMany(c => c.MinionTypes ?? new List<string>()).Distinct().OrderBy(t => t).ToList();
            var builder = new BoardBuilder(data, byId, byNumber, typeNames, stores[0].All);
            Say("keywords: " + string.Join(", ", data.Keywords.Rules.Select(r => r.Id)));
            int i = Array.IndexOf(args, "--sim-fights");
            string report;
            if (Array.IndexOf(args, "--sim-lint") >= 0) return Lint(data, builder, byId);
            int tf = Array.IndexOf(args, "--sim-trace-fight");
            if (tf >= 0) return TraceFight(args[tf + 1], args[tf + 2], int.Parse(args[tf + 3]), Arg(args, tf + 4, 1), data, builder);
            int tr = Array.IndexOf(args, "--sim-trace");
            if (tr >= 0) return TraceRun(args[tr + 1], int.Parse(args[tr + 2]), int.Parse(args[tr + 3]), args.Length > tr + 4 && !args[tr + 4].StartsWith("--") ? args[tr + 4] : "37.2", data, builder);
            int fx = Array.IndexOf(args, "--sim-fixtures");
            if (fx >= 0) return Fixtures(args[fx + 1], data, builder);
            if (i >= 0) { report = Path.Combine(args[i + 1], "sim-report.txt"); Fights(args[i + 1], Arg(args, i + 2, 10000), data, builder); }
            else
            {
                i = Array.IndexOf(args, "--sim-pairs");
                report = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[i + 1])), "sim-pairs-report.txt");
                Pairs(args[i + 1], Arg(args, i + 2, 100), args.Length > i + 3 ? args[i + 3] : "37.2", data, builder);
            }
            File.WriteAllText(report, _out.ToString());
            Console.WriteLine("report: " + report);
            return 0;
        }

        // Every definition against the card data: it compiles (normal and golden), its name is the card's, no
        // card is both defined and listed as shop-only; every literal number is listed with its reason.
        private static int Lint(SimData data, BoardBuilder builder, Func<string, HsbgCardLookup.Search.BgCard> byId)
        {
            int problems = 0;
            builder.CompileAll();
            foreach (var kv in builder.Errors.OrderBy(k => k.Key)) { problems++; Say("ERROR " + kv.Key + ": " + kv.Value); }
            foreach (var kv in data.Defs.Cards)
            {
                var c = builder.CardOrToken(kv.Key); string name = (string)kv.Value["name"];
                if (c != null && name != c.Name) { problems++; Say("NAME " + kv.Key + ": definition says \"" + name + "\", card data \"" + c.Name + "\""); }
                if (data.Defs.NoCombat.ContainsKey(kv.Key)) { problems++; Say("BOTH " + kv.Key + " is defined and listed as shop-only"); }
            }
            foreach (var kv in data.Defs.NoCombat)
            {
                var c = builder.CardOrToken(kv.Key);
                if (c == null) { problems++; Say("NO-COMBAT " + kv.Key + ": not in the card data or tokens.json"); continue; }
                if (!kv.Value.StartsWith(c.Name + " ", StringComparison.Ordinal)) { problems++; Say("NO-COMBAT " + kv.Key + ": listed as \"" + kv.Value + "\", card data \"" + c.Name + "\""); }
            }
            foreach (var kv in data.Defs.Spells) { var c = byId(kv.Key); if (c == null || c.Name != (string)kv.Value["name"]) { problems++; Say("SPELL " + kv.Key + ": name or card missing"); } }
            Say(); Say("literal numbers (" + builder.Literals.Distinct().Count() + "):");
            foreach (var l in builder.Literals.Distinct()) Say("  " + l);
            Say(); Say(string.Format(Inv, "{0} definitions, {1} shop-only, {2} spells, {3} tokens; {4} problems", data.Defs.Cards.Count, data.Defs.NoCombat.Count, data.Defs.Spells.Count, data.Defs.Tokens.Count, problems));
            return problems == 0 ? 0 : 1;
        }

        // Per-card fixtures (tests/sim/fixtures/*.json): a small board built around the card, its outcome worked out
        // by hand in "why". Lists the definitions that have none yet.
        private static int Fixtures(string folder, SimData data, BoardBuilder builder)
        {
            int pass = 0, fail = 0; var covered = new HashSet<string>();
            foreach (string file in Directory.GetFiles(folder, "*.json").OrderBy(x => x))
            {
                foreach (JObject t in JArray.Parse(File.ReadAllText(file)))
                {
                    string name = (string)t["name"];
                    try
                    {
                        var input = builder.FromSpec(t["us"].ToObject<List<string>>(), t["them"].ToObject<List<string>>(), (int?)t["ourTier"] ?? 1, (int?)t["theirTier"] ?? 1, (int?)t["cap"] ?? 0);
                        var res = Runner.Run(input, data, 4000, 1, 10000, 5);
                        var e = (JObject)t["expect"]; var problems = new List<string>();
                        double win = (double?)e["win"] ?? 0, tie = (double?)e["tie"] ?? 0, loss = (double?)e["loss"] ?? 0;
                        if (e["win"] != null || e["tie"] != null || e["loss"] != null)
                            if (Math.Abs(res.Win - win) > 0.02 || Math.Abs(res.Tie - tie) > 0.02 || Math.Abs(res.Loss - loss) > 0.02)
                                problems.Add(string.Format(Inv, "W/T/L {0:0.000}/{1:0.000}/{2:0.000}, expected {3}/{4}/{5}", res.Win, res.Tie, res.Loss, win, tie, loss));
                        if (e["dealt"] != null && Math.Abs(res.AvgDealt - (double)e["dealt"]) > 0.01) problems.Add(string.Format(Inv, "damage {0:0.00}, expected {1}", res.AvgDealt, e["dealt"]));
                        if (e["attacks"] != null)
                        {
                            var f = new Fight(input, data, 21); var seen = new HashSet<int>();
                            for (int k = 0; k < 200; k++) { f.Run(); seen.Add(f.AttacksLastRun); }
                            if (seen.Count != 1 || !seen.Contains((int)e["attacks"])) problems.Add("attacks {" + string.Join(",", seen.OrderBy(x => x)) + "}, expected " + e["attacks"]);
                        }
                        if (problems.Count == 0) { pass++; Say("  ok    " + name); foreach (var c in t["cards"] ?? new JArray()) covered.Add((string)c); }
                        else { fail++; Say("  FAIL  " + name + ": " + string.Join("; ", problems)); }
                    }
                    catch (Exception ex) { fail++; Say("  FAIL  " + name + ": " + ex.Message); }
                }
            }
            var missing = data.Defs.Cards.Keys.Where(k => !covered.Contains(k)).OrderBy(k => k).ToList();
            Say(); Say(pass + " passed, " + fail + " failed; definitions with a passing fixture: " + covered.Count(k => data.Defs.Cards.ContainsKey(k)) + " of " + data.Defs.Cards.Count);
            Say("without one yet: " + string.Join(", ", missing.Select(k => (string)data.Defs.Cards[k]["name"])));
            return fail == 0 ? 0 : 1;
        }

        // One run of reported boards a against b, traced; the first run that hits the attack limit when there is one.
        private static int TraceRun(string path, int a, int b, string build, SimData data, BoardBuilder builder)
        {
            var boards = new List<JObject>();
            using (var r = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress), Encoding.UTF8))
            { string line; while ((line = r.ReadLine()) != null) { if (line.Length == 0) continue; var o = JObject.Parse(line); if (((string)o["build"] ?? "").StartsWith(build, StringComparison.Ordinal) && o["finalBoard"] is JArray x && x.Count > 0) boards.Add(o); } }
            var la = boards[a]["finalBoard"].ToObject<List<RecordedMinion>>(); var lb = boards[b]["finalBoard"].ToObject<List<RecordedMinion>>();
            var input = builder.FromReported(la, Math.Max(1, la.Max(m => m.Tier)), lb, Math.Max(1, lb.Max(m => m.Tier)), 15);
            for (ulong seed = 1; seed < 2000; seed++)
            {
                var log = new List<string>();
                var f = new Fight(input, data, seed) { Trace = log.Add };
                var o = f.Run();
                if (!o.Stopped && seed < 1999) continue;
                Say("seed " + seed + ": result " + o.Result + (o.Stopped ? " (stopped at the attack limit)" : ""));
                foreach (var l in log.Take(70)) Say(l);
                Say("...");
                foreach (var l in log.Skip(Math.Max(70, log.Count - 30))) Say(l);
                return 0;
            }
            return 0;
        }

        // One recorded fight (folder as for --sim-fights, match id, round), one seed, every line of the engine's log.
        private static int TraceFight(string folder, string id, int round, int seed, SimData data, BoardBuilder builder)
        {
            var match = JsonConvert.DeserializeObject<MatchRecord>(File.ReadAllText(Path.Combine(folder, id + ".json")));
            FightRecord fights;
            using (var r = new StreamReader(new GZipStream(File.OpenRead(Path.Combine(folder, FightCapture.FolderName, id + ".json.gz")), CompressionMode.Decompress), Encoding.UTF8))
                fights = JsonConvert.DeserializeObject<FightRecord>(r.ReadToEnd());
            var f = fights.Fights.First(x => x.Number == round);
            var input = builder.FromFight(f, match.Turns.FirstOrDefault(t => t.Number == round));
            for (int s = 0; s < 2; s++)
            {
                var p = input.Sides[s].Player;
                Say((s == 0 ? "us" : "them") + ": deity " + (p.DeityCard >= 0 ? input.Cards[p.DeityCard].Name + " " + p.DeityAtk + "/" + p.DeityHp + " wakes after " + p.DeityCount : "-"));
            }
            var log = new List<string>();
            var o = new Fight(input, data, (ulong)seed) { Trace = log.Add }.Run();
            Say("seed " + seed + ": result " + o.Result + (o.Stopped ? " (stopped at the attack limit)" : ""));
            foreach (var l in log) Say(l);
            return 0;
        }

        private static int Arg(string[] a, int i, int def) { int v; return a.Length > i && int.TryParse(a[i], out v) ? v : def; }

        private sealed class Scored
        {
            public string Match; public int Round; public SimResult R; public string Actual; public bool Approx;
            public List<string> Unknown; public int Dealt, Taken; public SimInput Input;
            public double P(string o) => o == "W" ? R.Win : o == "L" ? R.Loss : R.Tie;
        }

        private static void Fights(string folder, int runs, SimData data, BoardBuilder builder)
        {
            var scored = new List<Scored>();
            int noResult = 0, failed = 0;
            foreach (string fp in Directory.GetFiles(Path.Combine(folder, FightCapture.FolderName), "*.json.gz").OrderBy(x => x))
            {
                string id = Path.GetFileName(fp).Replace(".json.gz", "");
                string mp = Path.Combine(folder, id + ".json");
                if (!File.Exists(mp)) continue;
                var match = JsonConvert.DeserializeObject<MatchRecord>(File.ReadAllText(mp));
                FightRecord fights;
                using (var r = new StreamReader(new GZipStream(File.OpenRead(fp), CompressionMode.Decompress), Encoding.UTF8))
                    fights = JsonConvert.DeserializeObject<FightRecord>(r.ReadToEnd());
                foreach (var f in fights.Fights)
                {
                    var turn = match.Turns.FirstOrDefault(t => t.Number == f.Number);
                    if (turn?.Result == null) { noResult++; continue; }
                    try
                    {
                        var input = builder.FromFight(f, turn);
                        var res = Runner.Run(input, data, runs, 2, 5000);
                        scored.Add(new Scored { Match = id, Round = f.Number, R = res, Actual = turn.Result, Approx = input.Approximate, Unknown = input.Unmodelled, Dealt = turn.Dealt, Taken = turn.Taken, Input = input });
                    }
                    catch (Exception e) { failed++; Say("FAILED " + id + " round " + f.Number + ": " + e.Message); }
                }
            }
            Say(string.Format(Inv, "fights scored {0} (no result {1}, failed {2}); {3} runs each", scored.Count, noResult, failed, runs));
            Score("all", scored);
            Score("fully modelled", scored.Where(s => !s.Approx).ToList());
            Score("approximate", scored.Where(s => s.Approx).ToList());

            Say(); Say("calibration, P(win) predicted vs won (all fights):");
            Calibration(scored, s => s.R.Win, s => s.Actual == "W");
            Say(); Say("calibration, P(loss) predicted vs lost (all fights):");
            Calibration(scored, s => s.R.Loss, s => s.Actual == "L");

            var impossible = scored.Where(s => !s.Approx && s.P(s.Actual) == 0).ToList();
            Say(); Say("fully modelled fights whose real result the engine never produced: " + impossible.Count);
            foreach (var s in impossible.Take(15)) Say("  " + Describe(s));

            var dmg = scored.Where(s => !s.Approx && s.Actual == "W" && s.R.Wins > 0).ToList();
            var dmgL = scored.Where(s => !s.Approx && s.Actual == "L" && s.R.Losses > 0).ToList();
            if (dmg.Count + dmgL.Count > 0)
            {
                Say(); Say(string.Format(Inv, "damage, fully modelled fights: won {0}, mean |avg predicted - real| {1:0.00}; lost {2}, {3:0.00}",
                    dmg.Count, dmg.Count == 0 ? 0 : dmg.Average(s => Math.Abs(s.R.AvgDealt - s.Dealt)),
                    dmgL.Count, dmgL.Count == 0 ? 0 : dmgL.Average(s => Math.Abs(s.R.AvgTaken - s.Taken))));
                foreach (var s in dmg.Where(s => Math.Abs(s.R.AvgDealt - s.Dealt) > 2).Concat(dmgL.Where(s => Math.Abs(s.R.AvgTaken - s.Taken) > 2)).Take(10))
                    Say(string.Format(Inv, "  damage off: {0} round {1}: real {2} {3}, predicted avg dealt {4:0.0} taken {5:0.0}", s.Match, s.Round, s.Actual, s.Actual == "W" ? s.Dealt : s.Taken, s.R.AvgDealt, s.R.AvgTaken));
            }

            Say(); Say(string.Format(Inv, "time per fight ({0} runs, 2 threads): mean {1:0.0} ms, max {2:0.0} ms; stopped runs {3}",
                runs, scored.Average(s => s.R.Ms), scored.Max(s => s.R.Ms), scored.Sum(s => s.R.Stopped)));
            foreach (var s in scored.OrderByDescending(x => x.R.Ms).Take(3))
                Say(string.Format(Inv, "  slow: {0} round {1}: {2:0} ms, {3} runs; cards: {4}", s.Match, s.Round, s.R.Ms, s.R.Runs,
                    string.Join(", ", s.Input.Sides.SelectMany(sd => sd.Board).Select(m => s.Input.Cards[m.Card].Name).Distinct())));
            UnknownTable(scored.SelectMany(s => s.Unknown), scored.Count);
        }

        private static string Describe(Scored s)
        {
            Func<SimSide, string> side = sd => string.Join(", ", sd.Board.Select(m =>
                s.Input.Cards[m.Card].Name + " " + m.Attack + "/" + m.Health));
            return string.Format(Inv, "{0} round {1}: real {2}, predicted W {3:0.000} T {4:0.000} L {5:0.000}\n    us:   {6}\n    them: {7}",
                s.Match, s.Round, s.Actual, s.R.Win, s.R.Tie, s.R.Loss, side(s.Input.Sides[0]), side(s.Input.Sides[1]));
        }

        private static void Score(string name, List<Scored> list)
        {
            if (list.Count == 0) { Say(name + ": none"); return; }
            // Brier over the three outcomes, against a forecaster that always says the set's own frequencies.
            double fw = list.Count(s => s.Actual == "W") / (double)list.Count, ft = list.Count(s => s.Actual == "T") / (double)list.Count, fl = 1 - fw - ft;
            Func<string, double, double, double, double> brier = (a, w, t, l) =>
                Math.Pow(w - (a == "W" ? 1 : 0), 2) + Math.Pow(t - (a == "T" ? 1 : 0), 2) + Math.Pow(l - (a == "L" ? 1 : 0), 2);
            double b = list.Average(s => brier(s.Actual, s.R.Win, s.R.Tie, s.R.Loss));
            double b0 = list.Average(s => brier(s.Actual, fw, ft, fl));
            double ll = list.Average(s => -Math.Log(Math.Max(1e-4, s.P(s.Actual))));
            int top = list.Count(s => { double w = s.R.Win, t = s.R.Tie, l = s.R.Loss; string pick = w >= t && w >= l ? "W" : l >= t ? "L" : "T"; return pick == s.Actual; });
            Say(string.Format(Inv, "{0}: {1} fights (W {2} / T {3} / L {4}); Brier {5:0.000} vs {6:0.000} for always-the-average; log loss {7:0.000}; most likely outcome right {8:0%}",
                name, list.Count, list.Count(s => s.Actual == "W"), list.Count(s => s.Actual == "T"), list.Count(s => s.Actual == "L"), b, b0, ll, top / (double)list.Count));
        }

        private static void Calibration(List<Scored> list, Func<Scored, double> p, Func<Scored, bool> hit)
        {
            for (int k = 0; k < 10; k++)
            {
                double lo = k / 10.0, hi = (k + 1) / 10.0;
                var bin = list.Where(s => p(s) >= lo && (p(s) < hi || (k == 9 && p(s) <= 1))).ToList();
                if (bin.Count == 0) continue;
                Say(string.Format(Inv, "  {0,3:0}-{1,3:0}%: {2,4} fights, predicted {3,5:0.0}%, happened {4,5:0.0}%", lo * 100, hi * 100, bin.Count, bin.Average(p) * 100, bin.Count(hit) * 100.0 / bin.Count));
            }
        }

        private static void UnknownTable(IEnumerable<string> names, int of)
        {
            var top = names.GroupBy(n => n).Select(g => new { g.Key, N = g.Count() }).OrderByDescending(x => x.N).ToList();
            Say(); Say("cards the engine does not act on yet, by fights they are in (" + top.Count + " different):");
            foreach (var x in top.Take(40)) Say(string.Format(Inv, "  {0,5} {1}", x.N, x.Key));
        }

        private static void Pairs(string path, int runs, string build, SimData data, BoardBuilder builder)
        {
            var boards = new List<JObject>();
            using (var r = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress), Encoding.UTF8))
            {
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    var o = JObject.Parse(line);
                    if (((string)o["build"] ?? "").StartsWith(build, StringComparison.Ordinal) && o["finalBoard"] is JArray a && a.Count > 0) boards.Add(o);
                }
            }
            var lists = boards.Select(o => o["finalBoard"].ToObject<List<RecordedMinion>>()).ToList();
            var tiers = lists.Select(l => Math.Max(1, l.Max(m => m.Tier))).ToList();
            var caps = boards.Select(o => (int?)o["mechanics"]?["damageCap"] ?? 0).ToList();
            Say(string.Format(Inv, "{0} boards on build {1}*: {2} pairs, {3} runs each", boards.Count, build, boards.Count * (boards.Count - 1) / 2, runs));

            int pairs = 0, exact = 0, failed = 0; long stopped = 0, fights = 0;
            var longest = new List<Tuple<int, int, int>>();       // max attacks, a, b
            var unknown = new Dictionary<string, int>();
            var sw = Stopwatch.StartNew();
            for (int a = 0; a < lists.Count; a++)
            {
                for (int b = a + 1; b < lists.Count; b++)
                {
                    pairs++;
                    try
                    {
                        var input = builder.FromReported(lists[a], tiers[a], lists[b], tiers[b], Math.Max(caps[a], caps[b]));
                        if (!input.Approximate) exact++;
                        var res = Runner.Run(input, data, runs, 1, 10000, (ulong)pairs);
                        fights += res.Runs; stopped += res.Stopped;
                        longest.Add(Tuple.Create(res.MaxAttacks, a, b));
                        if (longest.Count > 400) longest = longest.OrderByDescending(x => x.Item1).Take(10).ToList();
                        if (res.Stopped > 0 && stopped == res.Stopped) Say("first endless fight: boards " + a + " vs " + b);
                    }
                    catch (Exception e) { if (failed++ < 10) Say("FAILED boards " + a + " vs " + b + ": " + e.Message); }
                }
            }
            int boardsExact = 0;
            for (int a = 0; a < lists.Count; a++)
            {
                var input = builder.FromReported(lists[a], tiers[a], new List<RecordedMinion>(), 1, 0);
                if (!input.Approximate) boardsExact++;
                foreach (var n in input.Unmodelled) { int c; unknown.TryGetValue(n, out c); unknown[n] = c + 1; }
            }
            Say(string.Format(Inv, "boards fully modelled: {0} of {1}", boardsExact, lists.Count));
            Say(string.Format(Inv, "pairs {0}, fully modelled {1} ({2:0.0}%), failed {3}; {4:N0} fights in {5:0.0} s ({6:0} per ms); stopped (endless) {7}",
                pairs, exact, 100.0 * exact / Math.Max(1, pairs), failed, fights, sw.Elapsed.TotalSeconds, fights / Math.Max(1, sw.Elapsed.TotalMilliseconds), stopped));

            var top = longest.OrderByDescending(x => x.Item1).Take(5).ToList();
            Say("longest fights (attacks in one run): " + string.Join(", ", top.Select(x => x.Item1 + " (boards " + x.Item2 + " vs " + x.Item3 + ")")));
            // A board against an exact copy of itself must come out even: W = L within the noise.
            int selfOff = 0; double selfWorst = 0; int selfWorstBoard = -1;
            for (int a = 0; a < lists.Count; a++)
            {
                var res = Runner.Run(builder.FromReported(lists[a], tiers[a], lists[a], tiers[a], 0), data, 4000, 2, 10000, 31);
                double d = Math.Abs(res.Win - res.Loss);
                if (d > 4 * Math.Sqrt(0.5 / 4000)) selfOff++;
                if (d > selfWorst) { selfWorst = d; selfWorstBoard = a; }
            }
            Say(string.Format(Inv, "self check: {0} boards against a copy of themselves, {1} uneven beyond the noise; largest W-L gap {2:0.000} (board {3})", lists.Count, selfOff, selfWorst, selfWorstBoard));
            // A fight seen from the other side must come out mirrored: W(A,B) = L(B,A) within the noise of the runs.
            var rng = new Random(7); int checks = 0, off = 0; double worst = 0; string worstPair = null;
            const int mirrorRuns = 20000;
            for (int k = 0; k < 150 && boards.Count > 1; k++)
            {
                int a = rng.Next(lists.Count), b = rng.Next(lists.Count);
                if (a == b) continue;
                var ab = Runner.Run(builder.FromReported(lists[a], tiers[a], lists[b], tiers[b], 0), data, mirrorRuns, 2, 10000, 11);
                var ba = Runner.Run(builder.FromReported(lists[b], tiers[b], lists[a], tiers[a], 0), data, mirrorRuns, 2, 10000, 12);
                double d = Math.Abs(ab.Win - ba.Loss) + Math.Abs(ab.Loss - ba.Win);
                double noise = 4 * Math.Sqrt(0.25 / mirrorRuns) * 2;
                checks++;
                if (d > noise) off++;
                if (d > worst) { worst = d; worstPair = a + " vs " + b + string.Format(Inv, ": W {0:0.000}/L {1:0.000} mirrored W {2:0.000}/L {3:0.000}", ab.Win, ab.Loss, ba.Win, ba.Loss); }
            }
            Say(string.Format(Inv, "mirror check: {0} pairs, {1} outside the noise; largest gap {2:0.000} ({3})", checks, off, worst, worstPair));
            UnknownTable(unknown.SelectMany(kv => Enumerable.Repeat(kv.Key, kv.Value)), lists.Count);
        }
    }
}
