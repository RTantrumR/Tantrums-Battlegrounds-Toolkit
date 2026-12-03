using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HsbgCardLookup.Host;
using HsbgCardLookup.Net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HsbgCardLookup.Game
{
    /// <summary>
    /// The report of one finished match for the site's community stats, cut from the local record: the
    /// lobby, our pick and result, each round's fight result, the final board and all eight players without names.
    /// Shape and rules: docs/branches/match-stats/upload-spec.md.
    /// </summary>
    public static class MatchUpload
    {
        public const int PayloadVersion = 1;
        private const int GameTypeRanked = 23, TagArmor = 292;

        /// <summary>Ranked solo matches played to their end. Duos and custom lobbies are not sent.</summary>
        public static bool Wanted(MatchRecord r) =>
            r != null && r.Finished && !r.Duos && r.GameType == GameTypeRanked && r.Place > 0 && r.Turns.Count > 0;

        public static JObject Build(MatchRecord r, string client, string install)
        {
            var o = new JObject
            {
                ["v"] = PayloadVersion,
                ["client"] = client,
                ["install"] = install,
                ["startUtc"] = r.StartUtc,
            };
            if (r.EndUtc != null) o["endUtc"] = r.EndUtc.Value;
            if (r.Build != null) o["build"] = r.Build;
            if (r.Region != null) o["region"] = r.Region;
            o["duos"] = r.Duos;
            o["gameType"] = r.GameType;
            o["season"] = r.Season;
            o["ratingSeason"] = r.RatingSeason;
            o["types"] = new JArray(r.Types);
            o["mechanics"] = JObject.FromObject(r.Mechanics);
            o["hero"] = r.Hero;
            o["heroOffers"] = JToken.FromObject(r.HeroOffers);
            o["heroPowers"] = new JArray(r.HeroPowers);
            o["trinkets"] = new JArray(r.Trinkets);
            o["place"] = r.Place;
            if (r.RatingAfter != null) o["rating"] = r.RatingAfter.Value;
            if (r.RatingChange != null) o["ratingChange"] = r.RatingChange.Value;
            // The round the match ended in. After a rejoin some rounds were not seen: the fights and
            // tier timings below then cover only the rounds that were.
            o["rounds"] = r.Turns[r.Turns.Count - 1].Number;
            if (r.Reconnects > 0) { o["reconnects"] = r.Reconnects; o["roundsSeen"] = r.Turns.Count; }

            int won = 0, lost = 0, tied = 0;
            var tierTurns = new JObject();
            foreach (var t in r.Turns)
            {
                if (t.Result == "W") won++; else if (t.Result == "L") lost++; else if (t.Result == "T") tied++;
                string tier = t.Tier.ToString();
                if (t.Tier > 0 && tierTurns[tier] == null) tierTurns[tier] = t.Number;
            }
            o["fights"] = new JObject { ["W"] = won, ["L"] = lost, ["T"] = tied };
            o["roundResults"] = RoundResults(r);
            o["tierTurns"] = tierTurns;

            var players = new JArray();
            foreach (var p in r.Players)
            {
                var q = new JObject { ["hero"] = p.Hero, ["picked"] = p.Picked, ["place"] = p.Place };
                if (p.Me) q["me"] = true;
                if (p.Types != null && p.Types.Count > 0) q["types"] = JObject.FromObject(p.Types);
                if (p.Deity != null && !p.Me) q["deity"] = JObject.FromObject(p.Deity);
                // The hero's tags as last seen: what it had left, and its tavern.
                int hp, dmg, armor, tier;
                if (p.Tags != null && p.Tags.TryGetValue(Tags.HEALTH, out hp))
                {
                    p.Tags.TryGetValue(Tags.DAMAGE, out dmg); p.Tags.TryGetValue(TagArmor, out armor);
                    q["health"] = hp - dmg + armor;
                }
                if (p.Tags != null && p.Tags.TryGetValue(Tags.PLAYER_TECH_LEVEL, out tier) && tier > 0) q["tier"] = tier;
                players.Add(q);
            }
            o["players"] = players;
            o["opponents"] = Opponents(r);
            o["finalBoard"] = JToken.FromObject(r.FinalBoard);
            if (r.Deity != null) o["deity"] = JObject.FromObject(r.Deity);
            if (r.Timewarps != null && r.Timewarps.Count > 0) o["timewarps"] = JToken.FromObject(r.Timewarps);
            // Whatever else of ours was in play during the match besides minions, hero powers and trinkets:
            // a quest, its reward, a buddy meter, a secret, or a system a later patch brings (back). Each card
            // once, with the game's own card type number, so the site needs no new field per system.
            var known = new HashSet<string>(r.HeroPowers.Concat(r.Trinkets));
            var other = new JArray(); var seen = new HashSet<string>();
            foreach (var t in r.Turns)
                foreach (var c in t.Cards)
                    if (c.Card != null && !known.Contains(c.Card) && seen.Add(c.Card))
                        other.Add(new JObject { ["card"] = c.Card, ["type"] = c.Type, ["n"] = t.Number });
            if (other.Count > 0) o["otherCards"] = other;
            return o;
        }

        /// <summary>
        /// Who each round's fight was against, one entry per round from round 1 (null for a round not seen):
        /// <c>p</c> = their index in <c>players</c>, their hero, their hero powers in that fight, and their minion
        /// types as the game counted that fight's board (TAG_RACE id → count). No board of theirs is sent.
        /// </summary>
        public static JArray Opponents(MatchRecord r)
        {
            var list = new JArray();
            int last = r.Turns.Count == 0 ? 0 : r.Turns[r.Turns.Count - 1].Number;
            var byRound = new Dictionary<int, RecordedTurn>();
            foreach (var t in r.Turns) if (t.Number >= 1) byRound[t.Number] = t;
            for (int n = 1; n <= last; n++)
            {
                RecordedTurn t;
                if (!byRound.TryGetValue(n, out t) || t.Opponent <= 0) { list.Add(JValue.CreateNull()); continue; }
                var q = new JObject();
                int idx = r.Players.FindIndex(x => x.PlayerId == t.Opponent);
                if (idx >= 0) q["p"] = idx;
                if (!string.IsNullOrEmpty(t.OpponentHero)) q["hero"] = t.OpponentHero;
                if (t.OpponentHeroPowers != null && t.OpponentHeroPowers.Count > 0) q["heroPowers"] = new JArray(t.OpponentHeroPowers);
                if (t.OpponentTypes != null && t.OpponentTypes.Count > 0) q["types"] = JObject.FromObject(t.OpponentTypes);
                list.Add(q);
            }
            return list;
        }

        /// <summary>
        /// Each round's fight, one letter per round from round 1 to the last: W, L, T, or "-" for a round the
        /// toolkit did not see (a rejoin) or whose fight it could not read. A site can draw the win rate by round
        /// from it.
        /// </summary>
        public static string RoundResults(MatchRecord r)
        {
            int last = r.Turns.Count == 0 ? 0 : r.Turns[r.Turns.Count - 1].Number;
            var s = new char[Math.Max(0, last)];
            for (int i = 0; i < s.Length; i++) s[i] = '-';
            foreach (var t in r.Turns)
                if (t.Number >= 1 && t.Number <= last && (t.Result == "W" || t.Result == "L" || t.Result == "T"))
                    s[t.Number - 1] = t.Result[0];
            return new string(s);
        }
    }

    /// <summary>
    /// "My stats": asks the site for a one-time address that ties this install's reports to whoever signs
    /// in there, and hands it to the browser. The install key goes in the request's body only, never into
    /// an address; the answer's address carries a short-lived code instead.
    /// </summary>
    public static class MatchLink
    {
        /// <summary>Where the request goes (owner, 2026-12-03). Empty = the button is not shown.</summary>
        public const string DefaultEndpoint = AssetClient.SiteBase + "/api/v1/matches/link";

        public static string Endpoint
        {
            get
            {
                string test = Environment.GetEnvironmentVariable("TOOLKIT_LINK_URL");
                return string.IsNullOrEmpty(test) ? DefaultEndpoint : test;
            }
        }

        public static bool Available => !string.IsNullOrEmpty(Endpoint);

        /// <summary>The site's page of everyone's statistics, open without a sign-in. Empty = the button
        /// is not shown.</summary>
        public const string DefaultCommunityUrl = AssetClient.SiteBase + "/stats/heroes";

        public static string CommunityUrl
        {
            get
            {
                string test = Environment.GetEnvironmentVariable("TOOLKIT_STATS_URL");
                return string.IsNullOrEmpty(test) ? DefaultCommunityUrl : test;
            }
        }

        /// <summary>The address to open, or null when the site didn't give a usable one.</summary>
        public static async Task<string> RequestAsync(string dataDir, string client)
        {
            string endpoint = Endpoint;
            if (string.IsNullOrEmpty(endpoint)) return null;
            var body = new JObject { ["install"] = MatchUploader.InstallKey(dataDir), ["client"] = client };
            string answer = await AssetClient.PostJsonAsync(endpoint, body.ToString(Formatting.None)).ConfigureAwait(false);
            if (string.IsNullOrEmpty(answer)) return null;
            try
            {
                string url = (string)JObject.Parse(answer).SelectToken("data.url");
                return Trusted(url, endpoint) ? url : null;
            }
            catch { return null; }
        }

        // Only a web address on the host we asked (or the site itself) is handed to the browser.
        private static bool Trusted(string url, string endpoint)
        {
            Uri u, e, site;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp)) return false;
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out e) || !Uri.TryCreate(AssetClient.SiteBase, UriKind.Absolute, out site)) return false;
            if (u.Scheme == Uri.UriSchemeHttp && !u.IsLoopback) return false;
            return string.Equals(u.Host, e.Host, StringComparison.OrdinalIgnoreCase) || string.Equals(u.Host, site.Host, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Sends the reports, one POST each. A report is a file in <c>match-uploads\</c> until the site takes
    /// it, so a match played offline (or before the site listens) goes out at a later start.
    /// </summary>
    public sealed class MatchUploader
    {
        public const string FolderName = "match-uploads";
        /// <summary>Where reports go. Empty = nothing is sent and reports wait on disk.</summary>
        public const string DefaultEndpoint = AssetClient.SiteBase + "/api/v1/matches";
        private const int Keep = 50;                  // waiting reports, the site's allowance for a day; older ones are dropped
        private const int RatingWaitSec = 60;         // the rating packet can follow the match's end
        private const int IdleSec = 30, RetrySec = 300;

        private readonly string _folder, _client, _install, _endpoint;
        private readonly Func<bool> _enabled;
        private readonly Action<string> _log;
        private DateTime _next = DateTime.MinValue;
        private volatile bool _busy;

        public MatchUploader(string dataDir, string client, Func<bool> enabled, Action<string> log, string endpoint = null)
        {
            _folder = Path.Combine(dataDir, FolderName);
            _client = client; _enabled = enabled; _log = log;
            _endpoint = string.IsNullOrEmpty(endpoint) ? DefaultEndpoint : endpoint;
            _install = InstallKey(dataDir);
        }

        // A random key made once per install: tells one toolkit's reports from another's, names nobody.
        public static string InstallKey(string dataDir)
        {
            string file = Path.Combine(dataDir, "install-id.txt");
            try
            {
                if (File.Exists(file))
                {
                    string have = File.ReadAllText(file).Trim();
                    if (have.Length == 32) return have;
                }
                string made = Guid.NewGuid().ToString("N");
                Directory.CreateDirectory(dataDir);
                File.WriteAllText(file, made);
                return made;
            }
            catch { return Guid.NewGuid().ToString("N"); }
        }

        /// <summary>The install's public report ID ("3F9A-C21E"): the first 8 hex digits of the SHA-256 of
        /// its install key (lower-case hex, as sent), upper-cased. Shown to the player to quote when asking
        /// about their reports; the site finds them by hashing the stored keys the same way. Unlike the key
        /// itself it can't be used to claim an install's reports.</summary>
        public static string ReportId(string dataDir)
        {
            try
            {
                using (var sha = System.Security.Cryptography.SHA256.Create())
                {
                    var hash = sha.ComputeHash(System.Text.Encoding.ASCII.GetBytes(InstallKey(dataDir)));
                    string hex = BitConverter.ToString(hash, 0, 4).Replace("-", "");
                    return hex.Substring(0, 4) + "-" + hex.Substring(4, 4);
                }
            }
            catch { return null; }
        }

        /// <summary>A match was written (again when its rating arrives): its report replaces the waiting one.</summary>
        public void Enqueue(MatchRecord rec)
        {
            try
            {
                if (!_enabled() || !MatchUpload.Wanted(rec)) return;
                string path = Path.Combine(_folder, rec.Id + ".json");
                if (File.Exists(path + ".sent")) return;          // gone out already, before a late rating
                Directory.CreateDirectory(_folder);
                File.WriteAllText(path, MatchUpload.Build(rec, _client, _install).ToString(Formatting.None));
                _next = DateTime.MinValue;
            }
            catch (Exception e) { _log?.Invoke("[upload] queue failed: " + e.Message); }
        }

        /// <summary>From the toolkit's poll; cheap unless something waits.</summary>
        public void Tick()
        {
            if (_busy || DateTime.UtcNow < _next) return;
            _next = DateTime.UtcNow.AddSeconds(IdleSec);
            try
            {
                if (!Directory.Exists(_folder)) return;
                if (!_enabled())
                {
                    foreach (string f in Directory.GetFiles(_folder)) File.Delete(f);     // sharing switched off: nothing waits
                    return;
                }
                foreach (string f in Directory.GetFiles(_folder, "*.sent"))
                    if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-1)) File.Delete(f);
                var waiting = Directory.GetFiles(_folder, "*.json").OrderBy(f => f, StringComparer.Ordinal).ToList();
                while (waiting.Count > Keep) { File.Delete(waiting[0]); waiting.RemoveAt(0); }
                if (waiting.Count == 0 || string.IsNullOrEmpty(_endpoint)) return;
                _busy = true;
                Task.Run(() => Send(waiting));
            }
            catch (Exception e) { _log?.Invoke("[upload] " + e.Message); }
        }

        private async Task Send(List<string> files)
        {
            try
            {
                foreach (string file in files)
                {
                    string json = File.ReadAllText(file);
                    // No rating in it yet: give the game's packet a minute before the report leaves without one.
                    if (json.IndexOf("\"rating\":", StringComparison.Ordinal) < 0
                        && (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalSeconds < RatingWaitSec) continue;
                    int status = await AssetClient.PostJsonGzipAsync(_endpoint, json).ConfigureAwait(false);
                    bool taken = status >= 200 && status < 300;
                    bool refused = status == 400 || status == 409 || status == 422;     // it will never be taken: don't resend
                    string id = Path.GetFileNameWithoutExtension(file);
                    if (taken || refused)
                    {
                        File.WriteAllText(file + ".sent", status.ToString());
                        File.Delete(file);
                        _log?.Invoke("[upload] " + id + (taken ? " sent" : " refused " + status));
                    }
                    else
                    {
                        _log?.Invoke("[upload] " + id + " not sent (" + status + "), later");
                        _next = DateTime.UtcNow.AddSeconds(RetrySec);
                        break;
                    }
                }
            }
            catch (Exception e) { _log?.Invoke("[upload] " + e.Message); }
            finally { _busy = false; }
        }
    }
}
