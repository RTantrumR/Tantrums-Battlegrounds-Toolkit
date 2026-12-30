using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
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
    ///   --sim-pairs &lt;boards.jsonl.gz&gt; [runs] [build | season:N]  every reported board against every other: crashes, endless
    ///                                                  fights, unknown cards, and whether A-vs-B mirrors B-vs-A
    ///   --sim-report &lt;report.json or a folder of them&gt; [runs]  the odds players reported (Game\OddsReport.cs), worked out
    ///                                                  again with the engine as it is now, beside what they saw and what happened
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
            // --game <Data\Win>: which keywords a card has from that game's card table, as in the toolkit; --sim-lint then
            // lists the cards whose keywords in the card data differ from it.
            int gi = Array.IndexOf(args, "--game");
            Dictionary<int, int[]> printed = null;
            if (gi >= 0)
            {
                printed = new Dictionary<int, int[]>();
                if (HsbgCardLookup.Assets.GameCardTags.Read(Path.Combine(args[gi + 1], "dbf.unity3d"), new int[0], printed) == null || printed.Count == 0) { Console.Error.WriteLine("the game's card table could not be read"); return 2; }
                Say("game card table: " + printed.Count + " cards with a Tavern tier");
            }
            Func<int, int, bool?> gameHas = (n, tag) => HsbgCardLookup.Assets.GameCardTags.Has(printed, n, tag);
            var builder = new BoardBuilder(data, byId, byNumber, typeNames, stores[0].All, printed == null ? null : gameHas);
            _byId = byId;
            Say("keywords: " + string.Join(", ", data.Keywords.Rules.Select(r => r.Id)));
            int i = Array.IndexOf(args, "--sim-fights");
            string report;
            if (Array.IndexOf(args, "--sim-lint") >= 0)
                return Lint(data, builder, byId, printed == null ? null : new BoardBuilder(data, byId, byNumber, typeNames, stores[0].All), stores[0].All);
            int gd = Array.IndexOf(args, "--sim-guide");
            if (gd >= 0) return Guide(args[gd + 1], args[gd + 2], Arg(args, gd + 3, 300), args.Length > gd + 4 && !args[gd + 4].StartsWith("--") ? args[gd + 4] : null, data, builder);
            int mt = Array.IndexOf(args, "--sim-match");
            if (mt >= 0) return Match(args[mt + 1], args[mt + 2], Arg(args, mt + 3, 10000), args.Length > mt + 4 && !args[mt + 4].StartsWith("--") ? args[mt + 4] : null, data, builder);
            int tf = Array.IndexOf(args, "--sim-trace-fight");
            if (tf >= 0) return TraceFight(args[tf + 1], args[tf + 2], int.Parse(args[tf + 3]), Arg(args, tf + 4, 1), data, builder);
            int tr = Array.IndexOf(args, "--sim-trace");
            if (tr >= 0) return TraceRun(args[tr + 1], int.Parse(args[tr + 2]), int.Parse(args[tr + 3]), args.Length > tr + 4 && !args[tr + 4].StartsWith("--") ? args[tr + 4] : "37.2", data, builder);
            int ts = Array.IndexOf(args, "--sim-trace-spec");
            if (ts >= 0) return TraceSpec(args[ts + 1], int.Parse(args[ts + 2]), args.Length > ts + 3 && !args[ts + 3].StartsWith("--") ? args[ts + 3] : "loss", data, builder);
            int rp = Array.IndexOf(args, "--sim-report");
            if (rp >= 0) return Reports(args[rp + 1], Arg(args, rp + 2, FightOdds.MaxRuns), data, builder, printed != null);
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
        // With --game: every minion and token whose keywords without the game's table (<paramref name="plain"/>) come out otherwise.
        private static int Lint(SimData data, BoardBuilder builder, Func<string, HsbgCardLookup.Search.BgCard> byId, BoardBuilder plain, IEnumerable<HsbgCardLookup.Search.BgCard> all)
        {
            int problems = 0;
            if (plain != null)
                foreach (var c in all.Where(x => x.CardType == "minion").Concat(data.Defs.Tokens.Keys.Where(k => byId(k) == null).Select(k => builder.CardOrToken(k))))
                    foreach (string w in data.Keywords.TagOf.Keys)
                    {
                        bool has = builder.HasKeyword(c, w);
                        if (has != plain.HasKeyword(c, w)) { problems++; Say("KEYWORD " + c.ExternalId + " " + c.Name + ": " + w + (has ? " in the game's table, not in the card data" : " in the card data, not in the game's table")); }
                    }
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

        // Per-card fixtures (a folder of *.json): a small board built around the card, its outcome worked out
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
                        var input = builder.FromSpec(t["us"].ToObject<List<string>>(), t["them"].ToObject<List<string>>(), (int?)t["ourTier"] ?? 1, (int?)t["theirTier"] ?? 1, (int?)t["cap"] ?? 0, t["usHand"]?.ToObject<List<string>>(),
                            t["usOthers"]?.ToObject<List<string>>(), t["themOthers"]?.ToObject<List<string>>(), t["usPlayer"] as JObject, t["themPlayer"] as JObject);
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

        // One fixture-style fight (a hand-built board, e.g. from a player's screenshot), traced: the first seed whose result
        // is <want> (win, tie, loss), else the last tried. Writes the trace to the console.
        private static int TraceSpec(string file, int index, string want, SimData data, BoardBuilder builder)
        {
            var t = (JObject)JArray.Parse(File.ReadAllText(file))[index];
            var input = builder.FromSpec(t["us"].ToObject<List<string>>(), t["them"].ToObject<List<string>>(), (int?)t["ourTier"] ?? 1, (int?)t["theirTier"] ?? 1, (int?)t["cap"] ?? 0, t["usHand"]?.ToObject<List<string>>(),
                            t["usOthers"]?.ToObject<List<string>>(), t["themOthers"]?.ToObject<List<string>>(), t["usPlayer"] as JObject, t["themPlayer"] as JObject);
            for (ulong seed = 1; seed <= 3000; seed++)
            {
                var log = new List<string>();
                Fight f = null;
                // Before each attack: both boards as they stand (a summon's line shows it before later steps resize it).
                Action<string> trace = l =>
                {
                    if (l.StartsWith("attack ", StringComparison.Ordinal))
                        for (int sd = 0; sd < 2; sd++)
                            log.Add("    " + (sd == 0 ? "us:   " : "them: ") + string.Join(" | ", f.Board(sd).Take(f.Count(sd)).Select(m => f.Cards[m.Card].Name + (f.Cards[m.Card].Golden ? "*" : "") + " " + m.Attack + "/" + m.Health)));
                    log.Add(l);
                };
                f = new Fight(input, data, seed) { Trace = trace };
                var o = f.Run();
                int w = want == "win" ? 1 : want == "tie" ? 0 : -1;
                if (o.Result != w && seed < 3000) continue;
                Console.WriteLine("seed " + seed + ": result " + o.Result);
                foreach (var l in log) Console.WriteLine(l);
                return 0;
            }
            return 0;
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

        private sealed class LoggedAttack { public string side, att, def; public int attAtk, attHp, defAtk, defHp, defPos; public int? attAtk2, attHp2, defAtk2, defHp2; }

        // Guided replay: each recorded fight with the engine's target picks steered to the log's,
        // over up to <seeds> seeds for the other random choices. A fight matches when some seed follows every logged
        // attack, attacker and defender alike, with the same stats, and ends in the real result. Otherwise the best seed's
        // first difference names the rule or card to look at. Only <only> ("match" or "match:round") when given.
        private static int Guide(string folder, string attacksFolder, int seeds, string only, SimData data, BoardBuilder builder)
        {
            int fights = 0, matched = 0, approx = 0;
            // A card by its base id: golden ids end in "_G" or are old-style ids (golden-ids.json).
            Func<string, string> baseId = x => { if (x == null) return null; if (x.EndsWith("_G", StringComparison.Ordinal)) x = x.Substring(0, x.Length - 2);
                // a golden token: BG19_010_Gt is BG19_010t
                int gt = x.IndexOf("_Gt", StringComparison.Ordinal); if (gt > 0) x = x.Remove(gt, 2);
                string b; return data.Defs.GoldenIds.TryGetValue(x, out b) ? b : x; };
            var lines = new List<string>();
            foreach (string fp in Directory.GetFiles(Path.Combine(folder, FightCapture.FolderName), "*.json.gz").OrderBy(x => x))
            {
                string id = Path.GetFileName(fp).Replace(".json.gz", "");
                string ap = Path.Combine(attacksFolder, id + ".json"), mp = Path.Combine(folder, id + ".json");
                if (!File.Exists(ap) || !File.Exists(mp)) continue;
                if (only != null && only.Split(':')[0] != id) continue;
                var logged = JsonConvert.DeserializeObject<Dictionary<string, List<LoggedAttack>>>(File.ReadAllText(ap));
                string sp = Path.Combine(attacksFolder, id + ".summons.json");
                var summoned = File.Exists(sp) ? JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, List<string>>>>(File.ReadAllText(sp)) : null;
                var match = JsonConvert.DeserializeObject<MatchRecord>(File.ReadAllText(mp));
                string gep = Path.Combine(attacksFolder, id + ".ends.json");
                var gEnds = File.Exists(gep) ? JsonConvert.DeserializeObject<Dictionary<string, LoggedEnd>>(File.ReadAllText(gep)) : null;
                FightRecord rec;
                using (var r = new StreamReader(new GZipStream(File.OpenRead(fp), CompressionMode.Decompress), Encoding.UTF8))
                    rec = JsonConvert.DeserializeObject<FightRecord>(r.ReadToEnd());
                foreach (var f in rec.Fights)
                {
                    if (only != null && only.Contains(":") && only.Split(':')[1] != f.Number.ToString(Inv)) continue;
                    var turn = match.Turns.FirstOrDefault(t => t.Number == f.Number);
                    List<LoggedAttack> want;
                    if (turn?.Result == null || !logged.TryGetValue(f.Number.ToString(Inv), out want)) continue;
                    var input = builder.FromFight(f, turn);
                    int real = turn.Result == "W" ? 1 : turn.Result == "L" ? -1 : 0;
                    // The log's own end when the attacks folder has it (the match record calls a won ghost round a tie).
                    if (gEnds != null) { LoggedEnd ge; real = gEnds.TryGetValue(f.Number.ToString(Inv), out ge) && ge != null ? (ge.side == "me" ? 1 : -1) : 0; }
                    int bestK = -1, bestStatsAt = -1; string bestWhy = null, bestStats = null; int bestSeed = 0; bool full = false;
                    // One match:round asked for: after the search, the best seed once more with the engine's trace and
                    // the log's attacks between its lines.
                    bool single = only != null && only.Contains(":"), tracing = false;
                    for (int seed = 1; seed <= seeds + 1; seed++)
                    {
                        if (seed > seeds || full) { if (!single || tracing) break; tracing = true; seed = bestSeed; Say(string.Format(Inv, "{0} round {1}, seed {2}:", id, f.Number, seed)); }
                        int k = 0, statsAt = int.MaxValue; string why = null, statsWhy = null;
                        var fight = new Fight(input, data, Mix(seed));
                        if (tracing) fight.Trace = l => Say("    " + l);
                        // The same check once more right before each attack's damage (the log's stat tags can lag at an attack's
                        // start): a fight's stats agree when they do at every attack's start, or at every attack's damage.
                        string stats2Why = null;
                        fight.DamageHook = (side, i, d, ti) =>
                        {
                            if (why != null || stats2Why != null || k < 1 || k > want.Count) return;
                            var lw = want[k - 1]; var a2 = fight.Board(side)[i]; var b2 = fight.Board(d)[ti];
                            if (lw.attAtk2 == null) { stats2Why = "the log has no stats at the damage"; return; }
                            if (a2.Attack != lw.attAtk2 || a2.Health != lw.attHp2 || b2.Attack != lw.defAtk2 || b2.Health != lw.defHp2)
                                stats2Why = string.Format(Inv, "attack {0} at its damage: log {1}/{2} -> {3}/{4}, engine {5}/{6} -> {7}/{8}", k, lw.attAtk2, lw.attHp2, lw.defAtk2, lw.defHp2, a2.Attack, a2.Health, b2.Attack, b2.Health);
                        };
                        // Random summons: a pool card the log summoned on that side and not yet used.
                        Dictionary<string, List<string>> fs;
                        if (summoned != null && summoned.TryGetValue(f.Number.ToString(Inv), out fs))
                        {
                            var left = new[] { new List<string>(fs.ContainsKey("me") ? fs["me"].Select(baseId) : new string[0]), new List<string>(fs.ContainsKey("them") ? fs["them"].Select(baseId) : new string[0]) };
                            var picked = new[] { new List<string>(), new List<string>() };
                            // The pool card the log summoned soonest (of those not yet taken).
                            fight.GuidePick = (side, pool) =>
                            {
                                int best = -1, bestAt = int.MaxValue;
                                for (int i = 0; i < pool.Length; i++)
                                {
                                    int at = left[side].IndexOf(baseId(fight.Cards[pool[i]].Id));
                                    if (at >= 0 && at < bestAt) { best = i; bestAt = at; }
                                }
                                if (best >= 0) { picked[side].Add(left[side][bestAt]); left[side].RemoveAt(bestAt); }
                                return best;
                            };
                            // A summon that was no random pick (a Reborn copy, a token, a Deity) uses up its own entry of the
                            // log's list, so a later random pick isn't steered to it (a Reborn Goldrinn's entry made Ghastcoiler
                            // "summon" a Goldrinn where the log has two Manasabers, 9 Dec game 2221 round 10).
                            fight.SummonHook = (side, pos) =>
                            {
                                string sid = baseId(fight.Cards[fight.Board(side)[pos].Card].Id);
                                if (!picked[side].Remove(sid)) left[side].Remove(sid);
                            };
                        }
                        fight.GuideTarget = (side, idx, mask) =>
                        {
                            if (tracing && k < want.Count) { var lw = want[k]; Say(string.Format(Inv, "  LOG {0}: {1} {2} {3}/{4} -> {5} {6}/{7}", k + 1, lw.side, Name(lw.att), lw.attAtk, lw.attHp, Name(lw.def), lw.defAtk, lw.defHp)); }
                            if (why != null) return -1;
                            if (k >= want.Count) { why = "the engine attacks again after the log's last attack"; return -1; }
                            var w = want[k]; var a = fight.Board(side)[idx];
                            string aid = fight.Cards[a.Card].Id;
                            if ((side == 0 ? "me" : "them") != w.side || baseId(aid) != baseId(w.att))
                            { why = string.Format(Inv, "attack {0}: log {1} {2} {3}/{4}, engine {5} {6} {7}/{8}", k + 1, w.side, Name(w.att), w.attAtk, w.attHp, side == 0 ? "me" : "them", fight.Cards[a.Card].Name, a.Attack, a.Health); return -1; }
                            if (statsWhy == null && (a.Attack != w.attAtk || a.Health != w.attHp))
                                { statsAt = k; statsWhy = string.Format(Inv, "attack {0}: {1} is {2}/{3} in the log, {4}/{5} in the engine", k + 1, Name(w.att), w.attAtk, w.attHp, a.Attack, a.Health); }
                            // Of the targets with the log's card: the same golden-ness first, then the closest stats, then the
                            // log's board position (1-based; 0 = not recorded).
                            int d = 1 - side, pick = -1, n = fight.Count(d); var b = fight.Board(d); long bestCost = long.MaxValue;
                            for (int i = 0; i < n; i++)
                            {
                                if ((mask & (1 << i)) == 0 || baseId(fight.Cards[b[i].Card].Id) != baseId(w.def)) continue;
                                bool logGolden = w.def != null && (w.def.EndsWith("_G", StringComparison.Ordinal) || data.Defs.GoldenIds.ContainsKey(w.def));
                                long cost = (fight.Cards[b[i].Card].Golden == logGolden ? 0 : 1L << 40)
                                            + 64 * (Math.Abs((long)b[i].Attack - w.defAtk) + Math.Abs((long)b[i].Health - w.defHp))
                                            + (w.defPos > 0 ? Math.Abs(i + 1 - w.defPos) : 0);
                                if (cost < bestCost) { bestCost = cost; pick = i; }
                            }
                            if (pick < 0) { why = string.Format(Inv, "attack {0}: {1} attacks {2} {3}/{4} in the log; the engine can't pick it (targets: {5})", k + 1, Name(w.att), Name(w.def), w.defAtk, w.defHp, string.Join(", ", Enumerable.Range(0, n).Where(i => (mask & (1 << i)) != 0).Select(i => fight.Cards[b[i].Card].Name + " " + b[i].Attack + "/" + b[i].Health))); return -1; }
                            if (statsWhy == null && (b[pick].Attack != w.defAtk || b[pick].Health != w.defHp))
                                { statsAt = k; statsWhy = string.Format(Inv, "attack {0}: defender {1} is {2}/{3} in the log, {4}/{5} in the engine", k + 1, Name(w.def), w.defAtk, w.defHp, b[pick].Attack, b[pick].Health); }
                            k++; return pick;
                        };
                        var o = fight.Run();
                        if (tracing) { Say("  result " + o.Result + ", real " + real); break; }
                        if (why == null && k < want.Count) why = string.Format(Inv, "the engine's fight ended after {0} of the log's {1} attacks", k, want.Count);
                        if (why == null && o.Result != real) why = "every attack followed, but the result is " + (o.Result > 0 ? "W" : o.Result < 0 ? "L" : "T");
                        if (statsWhy != null && stats2Why == null && why == null) { statsWhy = null; statsAt = int.MaxValue; }
                        int score = why == null ? int.MaxValue : k;
                        if (score > bestK || (score == bestK && statsAt > bestStatsAt)) { bestK = score; bestWhy = why; bestStats = statsWhy; bestSeed = seed; bestStatsAt = statsAt; }
                        if (why == null && statsWhy == null) full = true;
                    }
                    fights++; if (input.Approximate) approx++;
                    if (bestWhy == null && bestStats == null) matched++;
                    else lines.Add(string.Format(Inv, "{0} round {1}{2}: {3}{4}{5}", id, f.Number, input.Approximate ? " (approximate: " + string.Join(", ", input.Unmodelled) + ")" : "",
                        bestWhy == null ? "attacks and result follow" : bestWhy, bestStats != null ? "; first stat difference: " + bestStats : "", " [seed " + bestSeed + "]"));
                }
            }
            Say(string.Format(Inv, "guided replay: {0} fights, {1} followed exactly ({2} approximate); {3} seeds at most", fights, matched, approx, seeds));
            foreach (var l in lines) Say("  " + l);
            return 0;
        }

        private static Func<string, HsbgCardLookup.Search.BgCard> _byId;
        private sealed class LoggedEnd { public string side; public int damage; }

        // A run's random seed from its number, mixed as the Runner mixes its own: xorshift started from a small number
        // gives much the same first picks for neighbouring seeds (16 coin flips never came out 8/8 in 300 seeds).
        private static ulong Mix(int seed) => (ulong)seed * 0x9E3779B97F4A7C15UL + 0xD1B54A32D192ED03UL;

        // Unguided check: each recorded fight run <runs> times with nothing steered, every run compared with the server's
        // own fight ( its attacks with both minions' stats, the minions it summoned, how it ended).
        // Per fight: how many runs are the server's fight exactly (every attack, the stats at each, the summons, the
        // result and its damage), how many with the same attacks whatever the stats, and the closest run's first
        // difference. The real result is the log's (the hero's attack that ends a fight), not the match record's.
        private static int Match(string folder, string attacksFolder, int runs, string only, SimData data, BoardBuilder builder)
        {
            Func<string, string> baseId = x => { if (x == null) return null; if (x.EndsWith("_G", StringComparison.Ordinal)) x = x.Substring(0, x.Length - 2);
                int gt = x.IndexOf("_Gt", StringComparison.Ordinal); if (gt > 0) x = x.Remove(gt, 2);
                string b; return data.Defs.GoldenIds.TryGetValue(x, out b) ? b : x; };
            int fights = 0, exactFights = 0, orderFights = 0, resultFights = 0;
            Say("fight\treal\tengine W/T/L %\treal result+damage %\tlog attacks\tidentical runs\tsame attacks\tclosest\tsame summons %\tfirst difference of the closest run");
            foreach (string fp in Directory.GetFiles(Path.Combine(folder, FightCapture.FolderName), "*.json.gz").OrderBy(x => x))
            {
                string id = Path.GetFileName(fp).Replace(".json.gz", "");
                string ap = Path.Combine(attacksFolder, id + ".json"), mp = Path.Combine(folder, id + ".json");
                if (!File.Exists(ap) || !File.Exists(mp)) continue;
                if (only != null && only.Split(':')[0] != id) continue;
                var logged = JsonConvert.DeserializeObject<Dictionary<string, List<LoggedAttack>>>(File.ReadAllText(ap));
                string sp = Path.Combine(attacksFolder, id + ".summons.json"), ep = Path.Combine(attacksFolder, id + ".ends.json");
                var summoned = File.Exists(sp) ? JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, List<string>>>>(File.ReadAllText(sp)) : new Dictionary<string, Dictionary<string, List<string>>>();
                var ends = File.Exists(ep) ? JsonConvert.DeserializeObject<Dictionary<string, LoggedEnd>>(File.ReadAllText(ep)) : null;
                var match = JsonConvert.DeserializeObject<MatchRecord>(File.ReadAllText(mp));
                FightRecord rec;
                using (var r = new StreamReader(new GZipStream(File.OpenRead(fp), CompressionMode.Decompress), Encoding.UTF8))
                    rec = JsonConvert.DeserializeObject<FightRecord>(r.ReadToEnd());
                foreach (var f in rec.Fights)
                {
                    string rn = f.Number.ToString(Inv);
                    if (only != null && only.Contains(":") && only.Split(':')[1] != rn) continue;
                    var turn = match.Turns.FirstOrDefault(t => t.Number == f.Number);
                    List<LoggedAttack> want;
                    if (turn == null || !logged.TryGetValue(rn, out want)) continue;
                    var input = builder.FromFight(f, turn);
                    // The real end: the log's when there is one for the game, else the match record's.
                    int real, realDamage; string note = "";
                    if (ends != null)
                    {
                        LoggedEnd e; ends.TryGetValue(rn, out e);
                        real = e == null ? 0 : e.side == "me" ? 1 : -1; realDamage = e == null ? 0 : e.damage;
                        string recorded = turn.Result ?? "?", fromLog = real > 0 ? "W" : real < 0 ? "L" : "T";
                        if (recorded != fromLog) note = " (the match record says " + recorded + ")";
                    }
                    else { real = turn.Result == "W" ? 1 : turn.Result == "L" ? -1 : 0; realDamage = real > 0 ? turn.Dealt : turn.Taken; }
                    // The log's summons per side, as sorted base ids.
                    var wantSum = new string[2];
                    for (int sd = 0; sd < 2; sd++)
                    {
                        Dictionary<string, List<string>> fs; List<string> l = null;
                        if (summoned.TryGetValue(rn, out fs)) fs.TryGetValue(sd == 0 ? "me" : "them", out l);
                        wantSum[sd] = string.Join(",", (l ?? new List<string>()).Select(baseId).OrderBy(x => x, StringComparer.Ordinal));
                    }
                    int w = 0, t0 = 0, lo = 0, sameEnd = 0, exact = 0, order = 0, sameSum = 0, bestExact = -1, bestCards = -1; string bestWhy = null;
                    for (int seed = 1; seed <= runs; seed++)
                    {
                        var fight = new Fight(input, data, Mix(seed));
                        int k = 0, cardsOk = 0, exactOk = 0; bool cards = true, stats = true; string why = null;
                        var got = new[] { new List<string>(), new List<string>() };
                        fight.SummonHook = (side, pos) => got[side].Add(baseId(fight.Cards[fight.Board(side)[pos].Card].Id));
                        fight.AttackHook = (side, i, d, ti) =>
                        {
                            if (k < want.Count && cards)
                            {
                                var lw = want[k]; var a = fight.Board(side)[i]; var b = fight.Board(d)[ti];
                                string an = fight.Cards[a.Card].Name, bn = fight.Cards[b.Card].Name;
                                if ((side == 0 ? "me" : "them") != lw.side || baseId(fight.Cards[a.Card].Id) != baseId(lw.att) || baseId(fight.Cards[b.Card].Id) != baseId(lw.def))
                                {
                                    cards = false;
                                    why = string.Format(Inv, "attack {0}: log {1} {2} -> {3}, engine {4} {5} -> {6}", k + 1, lw.side, Name(lw.att), Name(lw.def), side == 0 ? "me" : "them", an, bn);
                                }
                                else
                                {
                                    cardsOk++;
                                    if (stats && (a.Attack != lw.attAtk || a.Health != lw.attHp || b.Attack != lw.defAtk || b.Health != lw.defHp))
                                    {
                                        stats = false;
                                        why = string.Format(Inv, "attack {0}: log {1} {2}/{3} -> {4} {5}/{6}, engine {7}/{8} -> {9}/{10}", k + 1, Name(lw.att), lw.attAtk, lw.attHp, Name(lw.def), lw.defAtk, lw.defHp, a.Attack, a.Health, b.Attack, b.Health);
                                    }
                                    if (stats) exactOk++;
                                }
                            }
                            k++;
                        };
                        var o = fight.Run();
                        if (o.Result > 0) w++; else if (o.Result < 0) lo++; else t0++;
                        bool end = o.Result == real && (real == 0 || o.Damage == realDamage);
                        if (end) sameEnd++;
                        bool sums = string.Join(",", got[0].OrderBy(x => x, StringComparer.Ordinal)) == wantSum[0] && string.Join(",", got[1].OrderBy(x => x, StringComparer.Ordinal)) == wantSum[1];
                        if (sums) sameSum++;
                        bool allCards = cards && k == want.Count && o.Result == real;
                        if (allCards) order++;
                        if (allCards && stats && end && sums) exact++;
                        if (why == null && k != want.Count) why = string.Format(Inv, "the engine made {0} attacks, the log {1}", k, want.Count);
                        if (why == null && !end) why = string.Format(Inv, "every attack the same, but it ends {0} {1} (real {2} {3})", o.Result > 0 ? "W" : o.Result < 0 ? "L" : "T", o.Damage, real > 0 ? "W" : real < 0 ? "L" : "T", realDamage);
                        if (why == null && !sums) why = "every attack the same, other summons: us [" + string.Join(",", got[0].OrderBy(x => x, StringComparer.Ordinal).Select(Name)) + "] them [" + string.Join(",", got[1].OrderBy(x => x, StringComparer.Ordinal).Select(Name)) + "]";
                        if (exactOk > bestExact || (exactOk == bestExact && cardsOk > bestCards)) { bestExact = exactOk; bestCards = cardsOk; bestWhy = why; }
                    }
                    fights++; if (exact > 0) exactFights++; if (order > 0) orderFights++; if (sameEnd > 0) resultFights++;
                    Say(string.Format(Inv, "{0} r{1}{2}\t{3} {4}{5}\t{6:0.0}/{7:0.0}/{8:0.0}\t{9:0.0}\t{10}\t{11}\t{12}\t{13}/{10}\t{14:0.0}\t{15}",
                        id, f.Number, input.Approximate ? " ~" : "", real > 0 ? "W" : real < 0 ? "L" : "T", realDamage, note,
                        100.0 * w / runs, 100.0 * t0 / runs, 100.0 * lo / runs, 100.0 * sameEnd / runs, want.Count, exact, order, bestExact, 100.0 * sameSum / runs,
                        exact > 0 ? "" : bestWhy));
                }
            }
            Say(string.Format(Inv, "{0} fights, {1} runs each: the server's fight reproduced exactly at least once in {2}; its attacks in order (stats aside) in {3}; its result and damage in {4}", fights, runs, exactFights, orderFights, resultFights));
            return 0;
        }

        private static string Name(string id) => (id == null || _byId == null ? null : (_byId(id) ?? (id.EndsWith("_G", StringComparison.Ordinal) ? _byId(id.Substring(0, id.Length - 2)) : null))?.Name) ?? id;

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

        // The reports of wrong odds. One at a time: both boards, then the odds as reported, as this engine gives them, and the result.
        // Of a folder also what they have in common: the cards in reported fights most often, those not modelled first.
        private static int Reports(string path, int runs, SimData data, BoardBuilder builder, bool table)
        {
            var files = Directory.Exists(path) ? Directory.GetFiles(path, "*.json").OrderBy(f => f, StringComparer.Ordinal).ToList() : new List<string> { path };
            var seen = new Dictionary<string, int>(); var unknown = new Dictionary<string, int>();
            int same = 0, moved = 0, failed = 0;
            foreach (string file in files)
            {
                try
                {
                    var rep = JObject.Parse(File.ReadAllText(file));
                    if ((int?)rep["v"] != OddsReport.PayloadVersion) { failed++; Say(Path.GetFileName(file) + ": version " + rep["v"] + ", not read"); continue; }
                    RecordedFight f; RecordedTurn t;
                    OddsReport.Read(rep, out f, out t);
                    var odds = rep["odds"]; var act = rep["actual"];
                    var input = builder.FromFight(f, t);
                    var r = Runner.Run(input, data, runs, (int)odds["threads"], 60000, (ulong)odds["seed"]);
                    double all = Math.Max(1, (int)odds["runs"]);
                    Func<double, string> pc = v => (v * 100).ToString("0.0", Inv).PadLeft(5);
                    Say("== " + rep["id"] + "  " + rep["kind"] + "  round " + t.Number + "  toolkit " + rep["client"] + ", cards " + rep["cards"] + ", game " + rep["build"] + ", install " + rep["report"]);
                    for (int s = 0; s < 2; s++)
                        Say((s == 0 ? "   us    " : "   them  ") + string.Join(", ", input.Sides[s].Board.Select(m => input.Cards[m.Card].Name + " " + m.Attack + "/" + m.Health)));
                    Say("            win   tie  loss   runs");
                    Say("   seen  " + pc((int)odds["wins"] / all) + " " + pc((int)odds["ties"] / all) + " " + pc((int)odds["losses"] / all) + "  " + odds["runs"] + " in " + odds["ms"] + " ms" + ((bool)odds["approximate"] ? ", without " + string.Join(", ", odds["unmodelled"].Select(u => (string)u)) : ""));
                    Say("   now   " + pc(r.Win) + " " + pc(r.Tie) + " " + pc(r.Loss) + "  " + r.Runs + (input.Approximate ? ", without " + string.Join(", ", input.Unmodelled) : ""));
                    Say("   real  " + (act == null ? "not known" : (string)act["result"] == "W" ? "won, " + act["dealt"] + " damage" : (string)act["result"] == "L" ? "lost, " + act["taken"] + " damage" : "tied"));
                    var notes = new List<string>();
                    bool digit = r.Runs == (int)odds["runs"] && r.Wins == (int)odds["wins"] && r.Ties == (int)odds["ties"];
                    double off = Math.Max(Math.Abs(r.Win - (int)odds["wins"] / all), Math.Abs(r.Loss - (int)odds["losses"] / all));
                    if (digit) notes.Add("the same to the digit");
                    else if (off < 0.02) notes.Add("the same within chance");
                    else notes.Add("the odds have moved by " + (off * 100).ToString("0.0", Inv) + " points");
                    if (off < 0.02) same++; else moved++;
                    if ((string)rep["engine"] != OddsReport.Engine) notes.Add("other engine data (" + rep["engine"] + ", here " + OddsReport.Engine + ")");
                    if ((bool)odds["gameTable"] != table) notes.Add((bool)odds["gameTable"] ? "they had the game's card table: give --game" : "they had no card table from the game, this run has");
                    if ((int)odds["runs"] < (int)odds["maxRuns"]) notes.Add("their run was cut short by time");
                    if ((int)odds["stopped"] > 0) notes.Add(odds["stopped"] + " runs hit the attack limit");
                    if (f.Late) notes.Add("captured late"); if (f.Mine.Unsure) notes.Add("own board unsure");
                    if (f.Theirs.HiddenSecrets != null) notes.Add("a Secret of theirs was never shown");
                    Say("   " + string.Join("; ", notes)); Say();
                    foreach (string n in input.Sides.SelectMany(s => s.Board).Select(m => input.Cards[m.Card].Name).Distinct()) { int c; seen.TryGetValue(n, out c); seen[n] = c + 1; }
                    foreach (string n in input.Unmodelled.Distinct()) { int c; unknown.TryGetValue(n, out c); unknown[n] = c + 1; }
                }
                catch (Exception e) { failed++; Say(Path.GetFileName(file) + ": " + e.GetType().Name + ": " + e.Message); }
            }
            if (files.Count > 1)
            {
                Say(files.Count + " reports: " + same + " still give the odds that were reported, " + moved + " don't, " + failed + " could not be read");
                if (unknown.Count > 0) Say("not modelled: " + string.Join(", ", unknown.OrderByDescending(k => k.Value).Take(20).Select(k => k.Key + " x" + k.Value)));
                Say("cards in them: " + string.Join(", ", seen.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal).Take(20).Select(k => k.Key + " x" + k.Value)));
            }
            return failed == files.Count ? 1 : 0;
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
            File.WriteAllLines(Path.Combine(folder, "sim-fights.tsv"), new[] { "match\tround\treal\twin\ttie\tloss\tapprox\tavgDealt\tavgTaken\tlethalDealt\tlethalTaken" }
                .Concat(scored.Select(s => string.Format(Inv, "{0}\t{1}\t{2}\t{3:0.000}\t{4:0.000}\t{5:0.000}\t{6}\t{7:0.0}\t{8:0.0}\t{9:0.000}\t{10:0.000}", s.Match, s.Round, s.Actual, s.R.Win, s.R.Tie, s.R.Loss, s.Approx ? 1 : 0,
                    s.R.AvgDealt, s.R.AvgTaken, s.R.Runs == 0 ? 0 : (double)s.R.LethalDealt / s.R.Runs, s.R.Runs == 0 ? 0 : (double)s.R.LethalTaken / s.R.Runs))));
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
                    // "season:N" picks a season's boards (the report's season field), else a build prefix.
                    bool pick = build.StartsWith("season:", StringComparison.Ordinal)
                        ? ((int?)o["season"] ?? 0).ToString(Inv) == build.Substring(7)
                        : ((string)o["build"] ?? "").StartsWith(build, StringComparison.Ordinal);
                    if (pick && o["finalBoard"] is JArray a && a.Count > 0) boards.Add(o);
                }
            }
            var lists = boards.Select(o => o["finalBoard"].ToObject<List<RecordedMinion>>()).ToList();
            var tiers = lists.Select(l => Math.Max(1, l.Max(m => m.Tier))).ToList();
            var caps = boards.Select(o => (int?)o["mechanics"]?["damageCap"] ?? 0).ToList();
            Say(string.Format(Inv, "{0} boards on {1}: {2} pairs, {3} runs each", boards.Count, build, boards.Count * (boards.Count - 1) / 2, runs));

            int pairs = 0, exact = 0, failed = 0; long stopped = 0, fights = 0;
            var longest = new List<Tuple<int, int, int>>();       // max attacks, a, b
            var unknown = new Dictionary<string, int>();
            var sw = Stopwatch.StartNew();
            // A fight that never ends inside one attack never reaches the attack limit: one still running after 5 to 10 s is
            // broken off and counts as failed, with where it was.
            var here = Thread.CurrentThread; int seen = -1;
            using (new Timer(_ => { int now = Volatile.Read(ref pairs); if (now == seen) here.Abort(); seen = now; }, null, 5000, 5000))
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
                    catch (ThreadAbortException e) { Thread.ResetAbort(); if (failed++ < 10) Say("STUCK boards " + a + " vs " + b + ": " + e.StackTrace); }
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
