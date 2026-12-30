using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using HsbgCardLookup.Assets;
using HsbgCardLookup.Net;
using HsbgCardLookup.Sim;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HsbgCardLookup.Game
{
    /// <summary>
    /// A report of fight odds the player found wrong: everything the engine was given, what it answered and how the fight
    /// really went, so that it can be worked out again to the same numbers (Standalone --sim-report). The fight is the
    /// capture's own (<see cref="RecordedFight"/>): card ids, tags and enchantments of both sides, and of the round what
    /// <see cref="BoardBuilder.FromFight"/> reads. No names, no account, no time and no match id: the opponent is a seat
    /// number. "report" is the install's public report ID, the one App &amp; updates shows, not its key.
    /// </summary>
    public static class OddsReport
    {
        public const int PayloadVersion = 1;
        /// <summary>What the player can say is wrong, in the menu's order.</summary>
        public static readonly string[] Kinds = { "tooHigh", "tooLow", "damage", "other" };

        /// <summary>What a report says of the toolkit and the game.</summary>
        public sealed class About
        {
            public string Client, ReportId, CardPatch, Build;
            public int GameType;
            public bool Duos, Watched;
        }

        public static JObject Build(FightOdds.Result r, string kind, About about)
        {
            if (r?.Fight == null || r.Turn == null || r.R == null || Array.IndexOf(Kinds, kind) < 0) return null;
            var fight = JObject.FromObject(r.Fight);
            var t = r.Turn; var o = r.R;
            int opp = t.Opponent, v;
            var turn = new JObject { ["n"] = t.Number, ["tier"] = t.Tier, ["health"] = t.Health, ["opp"] = opp, ["hand"] = new JArray(t.Hand) };
            // Of the lobby's healths and tiers only the opponent's: the one the engine reads.
            if (t.Healths.TryGetValue(opp, out v)) turn["healths"] = new JObject { [opp.ToString()] = v };
            if (t.Tiers.TryGetValue(opp, out v)) turn["tiers"] = new JObject { [opp.ToString()] = v };
            string engine = Engine;
            var report = new JObject
            {
                ["v"] = PayloadVersion,
                ["id"] = Id(about.ReportId + "|" + about.Client + "|" + engine + "|" + fight.ToString(Formatting.None)),
                ["kind"] = kind,
                ["report"] = about.ReportId,
                ["client"] = about.Client,
                ["engine"] = engine,
                ["cards"] = about.CardPatch,
                ["build"] = about.Build,
                ["gameType"] = about.GameType,
                ["duos"] = about.Duos,
                ["watched"] = about.Watched,
                ["odds"] = new JObject
                {
                    ["runs"] = o.Runs, ["wins"] = o.Wins, ["ties"] = o.Ties, ["losses"] = o.Losses,
                    ["damageDealt"] = o.DamageDealt, ["damageTaken"] = o.DamageTaken, ["lethalDealt"] = o.LethalDealt, ["lethalTaken"] = o.LethalTaken,
                    ["approximate"] = r.Approximate, ["unmodelled"] = new JArray(r.Unmodelled ?? new List<string>()),
                    // How they were worked out.
                    ["maxRuns"] = FightOdds.MaxRuns, ["threads"] = FightOdds.Threads, ["budgetMs"] = FightOdds.BudgetMs, ["seed"] = FightOdds.Seed,
                    ["ms"] = Math.Round(o.Ms), ["stopped"] = o.Stopped, ["attacks"] = o.SumAttacks, ["maxAttacks"] = o.MaxAttacks,
                    ["attempt"] = r.Attempt, ["gameTable"] = r.GameTable, ["cores"] = Environment.ProcessorCount
                },
                ["turn"] = turn,
                ["fight"] = fight
            };
            AddResult(report, t);
            return report;
        }

        /// <summary>How the fight went, once the round is over, or nothing when that was not seen (a jump in a replay). False while it may still come.</summary>
        public static bool AddResult(JObject report, RecordedTurn t)
        {
            if (t == null) return false;
            if (t.Unseen) return true;
            if (t.Result == null) return false;
            report["actual"] = new JObject { ["result"] = t.Result, ["dealt"] = t.Dealt, ["taken"] = t.Taken };
            return true;
        }

        private static string _engine;
        /// <summary>Which engine data gave the odds: the first 12 hex digits of the SHA-256 over data\sim's files, their paths in
        /// ordinal order and their line ends as LF, so a checkout and an install give the same.</summary>
        public static string Engine
        {
            get
            {
                if (_engine != null) return _engine;
                try
                {
                    string root = Path.Combine(Path.GetDirectoryName(typeof(OddsReport).Assembly.Location), "data", "sim");
                    var all = new StringBuilder();
                    foreach (string f in Directory.GetFiles(root, "*.json", SearchOption.AllDirectories).Select(f => f.Substring(root.Length + 1).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal))
                        all.Append(f).Append('\n').Append(File.ReadAllText(Path.Combine(root, f)).Replace("\r\n", "\n")).Append('\n');
                    _engine = Hash(all.ToString(), 12);
                }
                catch { _engine = "?"; }
                return _engine;
            }
        }

        private static string Id(string of) => Hash(of, 20);
        private static string Hash(string of, int digits)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(of))).Replace("-", "").ToLowerInvariant().Substring(0, digits);
        }

        /// <summary>A report's fight and round, for the engine.</summary>
        public static void Read(JObject report, out RecordedFight fight, out RecordedTurn turn)
        {
            fight = report["fight"].ToObject<RecordedFight>();
            turn = report["turn"].ToObject<RecordedTurn>();
        }
    }

    /// <summary>
    /// The reports on their way: one the player asked for waits until its fight's result is known (the next shop, or the
    /// match's end), so that it says what came of the odds, and can be taken back until then. Each is a file in
    /// <c>odds-reports\</c> from the click on, so it goes out later if the site can't be reached or the toolkit is closed.
    /// UI thread, but for the sending.
    /// </summary>
    public sealed class OddsReporter
    {
        public const string FolderName = "odds-reports";
        /// <summary>Where reports go. Empty: no button and no setting for it.</summary>
        public const string DefaultEndpoint = Net.AssetClient.SiteBase + "/api/v1/odds-reports";
        private const int Keep = 20;                                  // waiting reports; the oldest are dropped
        private const int IdleSec = 5, RetrySec = 300;
        private static readonly TimeSpan ResultWait = TimeSpan.FromMinutes(5);      // no result by then (the client was closed): it goes without

        // A watched fight's result comes when the watching gets there: a replay can stand still for as long as its fight is looked at.
        private static bool InMatch { get { try { return Host.HostServices.Game?.IsBattlegroundsMatch == true; } catch { return false; } } }

        public enum State { None, Waiting, Sent }

        private sealed class Open { public string Id; public JObject Report; public RecordedTurn Turn; public DateTime Since; }

        private readonly string _folder, _endpoint;
        private readonly Func<bool> _enabled;
        private readonly Func<OddsReport.About> _about;
        private readonly Action<string> _log;
        private readonly List<Open> _open = new List<Open>();                       // their results still to come
        private readonly Dictionary<RecordedFight, string> _asked = new Dictionary<RecordedFight, string>();
        private readonly HashSet<string> _done = new HashSet<string>();             // sent, or refused for good; under itself
        private DateTime _next = DateTime.MinValue;
        private volatile bool _busy;

        public OddsReporter(string dataDir, Func<bool> enabled, Func<OddsReport.About> about, Action<string> log)
        {
            string test = Environment.GetEnvironmentVariable("TOOLKIT_ODDS_URL");
            _endpoint = string.IsNullOrEmpty(test) ? DefaultEndpoint : test;
            _folder = Path.Combine(dataDir, FolderName);
            _enabled = enabled; _about = about; _log = log;
        }

        /// <summary>The site takes reports (in the settings: the switch is shown).</summary>
        public bool Available => !string.IsNullOrEmpty(_endpoint);
        /// <summary>The button belongs beside these odds.</summary>
        public bool Offers(FightOdds.Result r) => Available && _enabled() && r?.Fight != null && r.Turn != null;

        public State Of(FightOdds.Result r)
        {
            string id;
            if (r?.Fight == null || !_asked.TryGetValue(r.Fight, out id)) return State.None;
            lock (_done) return _done.Contains(id) ? State.Sent : State.Waiting;
        }

        /// <summary>The report can still be taken back: its fight's result isn't in yet.</summary>
        public bool CanTakeBack(FightOdds.Result r)
        {
            string id;
            return r?.Fight != null && _asked.TryGetValue(r.Fight, out id) && _open.Any(o => o.Id == id);
        }

        /// <summary>The player says these odds are wrong. False when it could not be written.</summary>
        public bool Report(FightOdds.Result r, string kind)
        {
            try
            {
                if (!Offers(r) || Of(r) != State.None) return false;
                var json = OddsReport.Build(r, kind, _about());
                if (json == null) return false;
                string id = (string)json["id"];
                // A replay watched again shows the same fight: once is enough.
                bool had;
                lock (_done) had = _done.Contains(id);
                if (had || _open.Any(o => o.Id == id)) { _asked[r.Fight] = id; return true; }
                Directory.CreateDirectory(_folder);
                Write(id, json);
                if (_asked.Count > 100) _asked.Clear();
                _asked[r.Fight] = id;
                if (json["actual"] == null && !r.Turn.Unseen) _open.Add(new Open { Id = id, Report = json, Turn = r.Turn, Since = DateTime.UtcNow });
                else _next = DateTime.MinValue;
                _log?.Invoke("[odds report] " + id + " round " + r.Round + " (" + kind + ")" + (json["actual"] == null ? ", waiting for the result" : ""));
                return true;
            }
            catch (Exception e) { _log?.Invoke("[odds report] not written: " + e.Message); return false; }
        }

        public bool TakeBack(FightOdds.Result r)
        {
            string id;
            if (!CanTakeBack(r) || !_asked.TryGetValue(r.Fight, out id)) return false;
            _open.RemoveAll(o => o.Id == id);
            _asked.Remove(r.Fight);
            try { File.Delete(PathOf(id)); } catch { }
            _log?.Invoke("[odds report] " + id + " taken back");
            return true;
        }

        private string PathOf(string id) => Path.Combine(_folder, id + ".json");
        private void Write(string id, JObject json) => File.WriteAllText(PathOf(id), json.ToString(Formatting.None));

        /// <summary>From the toolkit's poll; cheap unless something waits.</summary>
        public void Poll()
        {
            if (!Available) return;
            var now = DateTime.UtcNow;
            for (int i = _open.Count - 1; i >= 0; i--)
            {
                var o = _open[i];
                bool known = OddsReport.AddResult(o.Report, o.Turn);
                if (!known && (now - o.Since < ResultWait || (bool)o.Report["watched"] && InMatch)) continue;
                try { if (known) Write(o.Id, o.Report); } catch (Exception e) { _log?.Invoke("[odds report] " + e.Message); }
                _open.RemoveAt(i);
                _next = DateTime.MinValue;
            }
            if (_busy || now < _next) return;
            _next = now.AddSeconds(IdleSec);
            try
            {
                if (!Directory.Exists(_folder)) return;
                if (!_enabled())
                {
                    // Switched off: nothing leaves, nothing waits.
                    foreach (string f in Directory.GetFiles(_folder, "*.json")) File.Delete(f);
                    _open.Clear(); _asked.Clear();
                    return;
                }
                var waiting = Directory.GetFiles(_folder, "*.json").Where(f => _open.All(o => o.Id != Path.GetFileNameWithoutExtension(f))).OrderBy(File.GetLastWriteTimeUtc).ToList();
                while (waiting.Count > Keep) { File.Delete(waiting[0]); waiting.RemoveAt(0); }
                if (waiting.Count == 0) return;
                _busy = true;
                Task.Run(() => Send(waiting));
            }
            catch (Exception e) { _log?.Invoke("[odds report] " + e.Message); }
        }

        private async Task Send(List<string> files)
        {
            try
            {
                foreach (string file in files)
                {
                    string id = Path.GetFileNameWithoutExtension(file);
                    int status = await AssetClient.PostJsonGzipAsync(_endpoint, File.ReadAllText(file)).ConfigureAwait(false);
                    bool taken = (status >= 200 && status < 300) || status == 409;                 // 409: the site has it already
                    bool refused = status == 400 || status == 413 || status == 422;              // it will never be taken: don't resend
                    if (!taken && !refused)
                    {
                        _log?.Invoke("[odds report] " + id + " not sent (" + status + "), later");
                        _next = DateTime.UtcNow.AddSeconds(RetrySec);
                        return;
                    }
                    File.Delete(file);
                    lock (_done) _done.Add(id);
                    _log?.Invoke("[odds report] " + id + (taken ? " sent" : " refused " + status));
                }
            }
            catch (Exception e) { _log?.Invoke("[odds report] " + e.Message); }
            finally { _busy = false; }
        }
    }
}
