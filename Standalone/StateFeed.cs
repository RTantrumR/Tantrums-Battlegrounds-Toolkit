using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using HsbgCardLookup.Game;
using Newtonsoft.Json.Linq;

namespace Toolkit.Standalone
{
    /// <summary>
    /// Dev harness: plays recorded games (state streams made from recordings) into the real match
    /// recorder through the real game-state seam, at the pace the live reader publishes at.
    ///   --feed-states &lt;states folder&gt; &lt;output folder&gt; [seasons.json]
    /// </summary>
    internal static class StateFeed
    {
        private const int PollMs = 250;

        public static int Run(string[] args)
        {
            int i = Array.IndexOf(args, "--feed-states");
            if (args.Length < i + 3) { Console.Error.WriteLine("--feed-states <states folder> <output folder> [seasons.json]"); return 2; }
            string input = args[i + 1], output = args[i + 2];
            var calendar = args.Length > i + 3 ? SeasonCalendar.Load(args[i + 3]) : null;
            var log = new List<string>();
            FightCapture.Grace = TimeSpan.Zero;
            int games = 0, addr = 0;
            // The reports the matches would send: written to <output>\match-uploads, and POSTed when
            // TOOLKIT_UPLOAD_URL names a (test) address.
            string uploadUrl = Environment.GetEnvironmentVariable("TOOLKIT_UPLOAD_URL");
            var uploader = new MatchUploader(output, "feed", () => true, log.Add, uploadUrl);
            // TOOLKIT_FEED_CUT=<round>[,<rounds away>]: the game vanishes at that round's start and comes back
            // that many rounds later (default 0: the same round). TOOLKIT_FEED_RESTART=1: the toolkit restarts too.
            int cutAt = 0, cutAway = 0;
            string cut = Environment.GetEnvironmentVariable("TOOLKIT_FEED_CUT");
            if (!string.IsNullOrEmpty(cut)) { var c = cut.Split(','); int.TryParse(c[0], out cutAt); if (c.Length > 1) int.TryParse(c[1], out cutAway); }
            bool cutRestart = Environment.GetEnvironmentVariable("TOOLKIT_FEED_RESTART") == "1";
            // TOOLKIT_FEED_SHOPTRIBES=1: lobby types read from Bob's shop (the feed has no memory list), logged per game.
            HsbgCardLookup.Data.CardStore store = null;
            if (Environment.GetEnvironmentVariable("TOOLKIT_FEED_SHOPTRIBES") == "1") { store = new HsbgCardLookup.Data.CardStore(); store.Load(); log.Add("CardStore: " + store.LoadInfo); }
            // TOOLKIT_FEED_ODDS=1: each captured fight through the combat simulator, as in a match (results in the log).
            // TOOLKIT_FEED_REPORTS=<folder>: with the odds, each fight's report as it would go to the site, in the order they were fought.
            HsbgCardLookup.Game.FightOdds odds = null;
            var answers = new List<HsbgCardLookup.Game.FightOdds.Result>();
            if (Environment.GetEnvironmentVariable("TOOLKIT_FEED_ODDS") == "1")
            {
                // TOOLKIT_FEED_CARDS=<cards.json>: the card data to use (else the data folder's cache).
                string cardsFile = Environment.GetEnvironmentVariable("TOOLKIT_FEED_CARDS");
                if (!string.IsNullOrEmpty(cardsFile))
                {
                    string dir = Path.Combine(Path.GetTempPath(), "toolkit-feed-cards");
                    Directory.CreateDirectory(Path.Combine(dir, "cache"));
                    File.Copy(cardsFile, Path.Combine(dir, "cache", "cards.json"), true);
                    HsbgCardLookup.Config.PluginConfig.DataDirOverride = dir;
                    store = null;
                }
                if (store == null) { store = new HsbgCardLookup.Data.CardStore(); store.Load(); log.Add("CardStore: " + store.LoadInfo); }
                odds = new HsbgCardLookup.Game.FightOdds(store, a => a(), log.Add) { Synchronous = true };
                odds.Ready += r => { answers.RemoveAll(x => ReferenceEquals(x.Fight, r.Fight)); answers.Add(r); };
            }
            // TOOLKIT_FEED_EFFECTS=1: the local Player's enchantments are passed as the live reader passes them, and the
            // Counters list (every minion type taken as in the lobby) is logged whenever it changes.
            bool feedEffects = Environment.GetEnvironmentVariable("TOOLKIT_FEED_EFFECTS") == "1";
            if (feedEffects && store == null) { store = new HsbgCardLookup.Data.CardStore(); store.Load(); log.Add("CardStore: " + store.LoadInfo); }
            var allTypes = new List<int> { 11, 14, 15, 17, 18, 20, 23, 24, 43, 92, 126 };
            string effectsSaid = null;
            // TOOLKIT_FEED_STREAM=<folder>[|turn,turn...]: the viewers' layout with every panel on, its contents logged as they
            // change and drawn into pictures there in the shop and the fight of those turns. TOOLKIT_FEED_HS=<...\Data\Win> for the Timewarp.
            StreamFeed stream = null;
            string streamTo = Environment.GetEnvironmentVariable("TOOLKIT_FEED_STREAM");
            if (!string.IsNullOrEmpty(streamTo) && store == null) { store = new HsbgCardLookup.Data.CardStore(); store.Load(); }
            // TOOLKIT_FEED_WATCH=<n>[,<rating>,<change>]: the n-th game (from 1) is a watched one (spectated or a
            // replay), with that rating change landing as it ends; the games share one recorder, as in one sitting.
            int watchGame = 0, watchRating = 0, watchChange = 0;
            string watch = Environment.GetEnvironmentVariable("TOOLKIT_FEED_WATCH");
            if (!string.IsNullOrEmpty(watch))
            {
                var w = watch.Split(',');
                int.TryParse(w[0], out watchGame);
                if (w.Length > 2) { int.TryParse(w[1], out watchRating); int.TryParse(w[2], out watchChange); }
            }
            // TOOLKIT_FEED_WATCH_LATE=<ms>[,blank]: the watched game is marked as watched only that long after its first look;
            // "blank": until then the looks show a game and nothing in it, as the client's can while a replay loads.
            int watchLate = 0; bool watchBlank = false;
            string late = Environment.GetEnvironmentVariable("TOOLKIT_FEED_WATCH_LATE");
            if (!string.IsNullOrEmpty(late)) { var w = late.Split(','); int.TryParse(w[0], out watchLate); watchBlank = w.Length > 1 && w[1] == "blank"; }
            StandaloneGameState sharedGame = null; StandaloneMemory sharedMemory = null; MatchRecorder sharedRecorder = null, sharedWatched = null;
            DateTime clock = DateTime.MinValue;
            foreach (string file in Directory.GetFiles(input, "*.states.jsonl.gz").OrderBy(f => f))
            {
                bool watched = games + 1 == watchGame;
                var game = sharedGame ?? new StandaloneGameState();
                var memory = sharedMemory ?? new StandaloneMemory(game);
                if (watchGame > 0) { sharedGame = game; sharedMemory = memory; }
                var shop = store == null ? null : new ShopTribesMemory(memory, game, id => store.Lookup(id)?.MinionTypes, log.Add) { UtcNow = () => clock };
                Func<MatchRecorder> newRecorder = () =>
                {
                    var r = new MatchRecorder(game, memory, output, log.Add) { UtcNow = () => clock };
                    if (calendar != null) r.SeasonOf = calendar.Of;
                    r.Saved = uploader.Enqueue;
                    if (odds != null) r.FightCaptured += odds.OnFight;
                    return r;
                };
                var recorder = sharedRecorder ?? newRecorder();
                if (watchGame > 0) sharedRecorder = recorder;
                // The watched games' reader, as the toolkit runs it beside the recorder.
                if (watchGame > 0 && sharedWatched == null)
                {
                    sharedWatched = new MatchRecorder(game, memory, output, l => log.Add(l.Replace("[recorder]", "[watched]"))) { WatchedOnly = true, UtcNow = () => clock };
                    if (odds != null) sharedWatched.FightCaptured += odds.OnFight;
                }
                int cutState = 0;      // 0 = not yet, 1 = away, 2 = back

                var entities = new Dictionary<int, EntitySnap>();
                int gameEntity = 0, local = 0, opponent = 0, friendly = 0, lastPublish = -PollMs, gameType = 0, firstLook = -1;
                DateTime start = DateTime.MinValue;
                int? rating = null, change = null;
                addr++;
                Action<int> publish = ms =>
                {
                    clock = start.AddMilliseconds(ms);
                    if (cutAt > 0 && cutState < 2 && !watched)
                    {
                        EntitySnap ge; int tag = 0;
                        if (entities.TryGetValue(gameEntity, out ge)) ge.Tags.TryGetValue(20, out tag);
                        int round = (tag + 1) / 2;
                        if (cutState == 0 && round >= cutAt)
                        {
                            cutState = 1;
                            game.Publish(new Snapshot()); recorder.Poll();          // the game is gone
                            if (cutRestart) { game = new StandaloneGameState(); memory = new StandaloneMemory(game); recorder = newRecorder(); }
                            addr++;
                        }
                        if (cutState == 1) { if (round < cutAt + cutAway) { lastPublish = ms; return; } cutState = 2; }
                    }
                    if (firstLook < 0) firstLook = ms;
                    bool unmarked = watched && ms - firstLook < watchLate;
                    if (unmarked && watchBlank) { game.Publish(new Snapshot { GameStateAddr = addr }); recorder.Poll(); sharedWatched?.Poll(); lastPublish = ms; return; }
                    // As the live reader passes them: a face-down entity only while it sits in a hand or Secret zone.
                    var shown = new Dictionary<int, EntitySnap>();
                    foreach (var kv in entities)
                    {
                        int ftype, fzone;
                        kv.Value.Tags.TryGetValue(202, out ftype);
                        if (string.IsNullOrEmpty(kv.Value.CardId) && ftype != 1 && ftype != 2 && ftype != 6 && ftype != 22
                            && (!kv.Value.Tags.TryGetValue(49, out fzone) || (fzone != 3 && fzone != 7))) continue;
                        shown[kv.Key] = kv.Value;
                    }
                    var s = new Snapshot { GameStateAddr = addr, GameEntityId = gameEntity, LocalPlayerEntityId = local, OpponentPlayerEntityId = opponent, Entities = shown, GameType = gameType, Spectating = watched && !unmarked };
                    EntitySnap ended; int state;
                    if (watched && watchChange != 0 && entities.TryGetValue(gameEntity, out ended) && ended.Tags.TryGetValue(204, out state) && state == 3)
                    { s.HasRating = true; s.RatingNew = watchRating; s.RatingChange = watchChange; }
                    for (int t = 0; t < 8; t++) s.Tiles.Add(new TileSnap());
                    // Enchantments in play, by the entity they sit on (CARDTYPE 6, ZONE play, ATTACHED).
                    foreach (var e in entities.Values)
                    {
                        int type, zone, target;
                        if (string.IsNullOrEmpty(e.CardId) || !e.Tags.TryGetValue(202, out type) || type != 6) continue;
                        if (!e.Tags.TryGetValue(49, out zone) || zone != 1 || !e.Tags.TryGetValue(40, out target) || target == 0) continue;
                        List<string> l;
                        if (!s.Enchantments.TryGetValue(target, out l)) s.Enchantments[target] = l = new List<string>();
                        l.Add(e.CardId);
                        if (feedEffects && target == local) s.PlayerEnchantments.Add(e);
                        EntitySnap host;
                        if (!entities.TryGetValue(target, out host)) continue;
                        List<EntitySnap> fl;
                        if (!s.FightEnchantments.TryGetValue(target, out fl)) s.FightEnchantments[target] = fl = new List<EntitySnap>();
                        fl.Add(e);
                    }
                    game.Publish(s);
                    if (feedEffects)
                    {
                        string said = string.Join("  ", MatchEffects.Read(game, allTypes, null, null, store.Lookup).Select(x => x.Id + " " + x.Text));
                        if (said != effectsSaid) { effectsSaid = said; log.Add("[effects] " + Path.GetFileName(file) + " turn " + game.TurnNumber + ": " + said); }
                    }
                    shop?.LobbyTribes();
                    if (!string.IsNullOrEmpty(streamTo) && stream == null) stream = new StreamFeed(streamTo, store, game, shop, log.Add);
                    stream?.Tick(clock);
                    recorder.Poll(); sharedWatched?.Poll();
                    lastPublish = ms;
                };
                int lastMs = 0;
                using (var reader = new StreamReader(new GZipStream(File.OpenRead(file), CompressionMode.Decompress)))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        var o = JObject.Parse(line);
                        if (o["id"] != null)
                        {
                            start = DateTime.ParseExact((string)o["startLocal"], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal).ToUniversalTime();
                            friendly = (int)o["friendly"];
                            string build = (string)o["build"];
                            // PegasusShared.GameType, as GameMgr.m_gameType holds it live.
                            string type = (string)o["gameType"];
                            gameType = type == "GT_BATTLEGROUNDS" ? 23 : type == "GT_BATTLEGROUNDS_FRIENDLY" ? 24
                                : type == "GT_BATTLEGROUNDS_DUO" ? 37 : type == "GT_BATTLEGROUNDS_DUO_FRIENDLY" ? 39 : 0;
                            recorder.BuildSource = () => build;
                            continue;
                        }
                        int ms = (int)o["ms"]; lastMs = ms;
                        if (o["rating"] != null) { rating = (int?)o["rating"]; change = (int?)o["change"]; continue; }
                        if (o["game"] != null)
                        {
                            if (entities.Count > 0 && o["jump"] == null) addr++;      // a rejoin: the client makes a new game object; a replay's jump ("jump": true) does not
                            entities = new Dictionary<int, EntitySnap>();
                            gameEntity = (int)o["game"];
                            foreach (var p in (JObject)o["players"])
                                if (int.Parse(p.Key) == friendly) local = (int)p.Value; else opponent = (int)p.Value;
                            continue;
                        }
                        // The reader would have published before this packet landed.
                        if (ms - lastPublish >= PollMs && entities.Count > 0) publish(ms - 1);
                        int setupWas = 0; EntitySnap gs;
                        if (entities.TryGetValue(gameEntity, out gs)) gs.Tags.TryGetValue(3533, out setupWas);
                        foreach (JArray e in (JArray)o["e"])
                        {
                            int id = (int)e[0];
                            EntitySnap snap;
                            if (!entities.TryGetValue(id, out snap)) entities[id] = snap = new EntitySnap { Id = id, Tags = new Dictionary<int, int>() };
                            snap.CardId = (string)e[1];
                            foreach (var t in (JObject)e[2]) snap.Tags[int.Parse(t.Key)] = (int)t.Value;
                        }
                        // A fight's setup is one or two packets in a log (the live client spreads it over a second):
                        // each end of it is published as it lands, so the recorder sees both boards whole.
                        int setupNow = 0;
                        if (entities.TryGetValue(gameEntity, out gs)) gs.Tags.TryGetValue(3533, out setupNow);
                        if (setupNow != setupWas) publish(ms);
                    }
                }
                publish(lastMs + PollMs);
                if (watched) for (int n = 2; n <= 5; n++) publish(lastMs + n * PollMs);      // the end screen stays a while
                if (shop != null) log.Add("[tribes] " + Path.GetFileName(file) + " final: " + string.Join(",", (shop.LobbyTribes() ?? new List<int>()).OrderBy(r => r)));
                clock = clock.AddSeconds(1);
                game.Publish(new Snapshot());        // the game object is gone
                recorder.Poll(); sharedWatched?.Poll();
                if (rating != null) recorder.RatingChanged(rating.Value, change ?? 0);
                addr++;
                games++;
            }
            if (!string.IsNullOrEmpty(uploadUrl))
            {
                uploader.Tick();
                string waiting = Path.Combine(output, MatchUploader.FolderName);
                for (int n = 0; n < 200 && Directory.Exists(waiting) && Directory.GetFiles(waiting, "*.json").Length > 0; n++)
                    System.Threading.Thread.Sleep(100);
            }
            string reports = Environment.GetEnvironmentVariable("TOOLKIT_FEED_REPORTS");
            if (!string.IsNullOrEmpty(reports))
            {
                Directory.CreateDirectory(reports);
                for (int n = 0; n < answers.Count; n++)
                    File.WriteAllText(Path.Combine(reports, (n + 1).ToString("00") + ".json"), OddsReport.Build(answers[n], "other", new OddsReport.About { Client = "feed", ReportId = "feed", Watched = watchGame > 0 }).ToString(Newtonsoft.Json.Formatting.None));
            }
            File.WriteAllLines(Path.Combine(output, "feed.log"), log);
            return games > 0 ? 0 : 1;
        }
    }
}
