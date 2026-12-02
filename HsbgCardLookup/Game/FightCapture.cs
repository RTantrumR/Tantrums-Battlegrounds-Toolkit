using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using HsbgCardLookup.Host;
using Newtonsoft.Json;

namespace HsbgCardLookup.Game
{
    /// <summary>One entity of a fight as the client held it: its card and every tag, raw.</summary>
    public sealed class FightEntity
    {
        [JsonProperty("id")] public int Id;
        [JsonProperty("card")] public string Card;
        [JsonProperty("tags")] public Dictionary<int, int> Tags;
        /// <summary>A minion's enchantments, each with its own tags (the numbers a granted effect runs on).</summary>
        [JsonProperty("ench", NullValueHandling = NullValueHandling.Ignore)] public List<FightEntity> Enchantments;
    }

    /// <summary>One side of a fight: a seat (CONTROLLER) and everything of it in play.</summary>
    public sealed class FightSide
    {
        [JsonProperty("seat")] public int Seat;
        /// <summary>The seat's Player entity's tags (the Deity's stats, the match-long counters).</summary>
        [JsonProperty("player", NullValueHandling = NullValueHandling.Ignore)] public Dictionary<int, int> Player;
        /// <summary>The fight's minions, left to right.</summary>
        [JsonProperty("minions")] public List<FightEntity> Minions = new List<FightEntity>();
        /// <summary>The seat's other cards in play: hero, hero powers, trinkets, secrets, quest rewards.</summary>
        [JsonProperty("others")] public List<FightEntity> Others = new List<FightEntity>();
        /// <summary>The enchantments on the Player itself (ours only: the reader keeps no one else's).</summary>
        [JsonProperty("playerEnch", NullValueHandling = NullValueHandling.Ignore)] public List<FightEntity> PlayerEnchantments;
    }

    /// <summary>Both boards as a fight began. Its result is the match record's round of the same number.</summary>
    public sealed class RecordedFight
    {
        [JsonProperty("n")] public int Number;
        /// <summary>The lobby player fought (PLAYER_ID), as in the match record.</summary>
        [JsonProperty("opp")] public int Opponent;
        [JsonProperty("me")] public FightSide Mine = new FightSide();
        [JsonProperty("them")] public FightSide Theirs = new FightSide();
        /// <summary>The game entity's tags at the fight's start (turn, anomalies, damage cap, the Deity).</summary>
        [JsonProperty("game", NullValueHandling = NullValueHandling.Ignore)] public Dictionary<int, int> Game;
    }

    /// <summary>A match's fights: <c>match-records\fights\&lt;match id&gt;.json.gz</c>, next to the match record of the
    /// same id. Local only: the test set a combat simulator is scored on (docs/branches/combat-sim).</summary>
    public sealed class FightRecord
    {
        public const int CurrentVersion = 1;
        [JsonProperty("v")] public int Version = CurrentVersion;
        [JsonProperty("id")] public string Id;
        [JsonProperty("fights")] public List<RecordedFight> Fights = new List<RecordedFight>();
    }

    /// <summary>
    /// Takes both boards of every fight as the game lays them out.
    ///
    /// The game entity holds BACON_COMBAT_SETUP at 1 while a fight's boards are laid out. Our side fights
    /// with the minions already in play (the game sets copies of them aside and rebuilds the board from those
    /// afterwards); the enemy's are copies made in the opposing seat, born with their card's base stats and
    /// given their real ones in the read where COPIED_FROM_ENTITY_ID appears (docs/standalone/opponent-boards.md;
    /// that seat also holds Bob's next shop, which never gets the tag). So: a rise of the setup tag opens a
    /// fight, both sides are read (again in each poll, while the setup lasts: nothing has attacked yet), and
    /// the fight closes a moment after the tag drops. An enemy copy first seen after the drop is taken once;
    /// later ones are summons of the fight itself.
    /// </summary>
    public sealed class FightCapture
    {
        public const string FolderName = "fights";
        private const int CardTypeGame = 1, CardTypePlayer = 2, CardTypeMinion = 4, CardTypeEnchantment = 6, CardTypeHoverTarget = 22, ZonePlay = 1;
        /// <summary>How long after the setup ends an enemy copy still counts as the board's (a live read is not
        /// atomic). The replay feed sets zero: a log's packets are whole.</summary>
        public static TimeSpan Grace = TimeSpan.FromMilliseconds(300);

        private readonly Action<string> _log;
        private readonly Dictionary<int, FightEntity> _taken = new Dictionary<int, FightEntity>();
        private FightRecord _rec;
        private RecordedFight _cur;
        private bool _setup, _open, _dirty;
        private DateTime _setupEnded;
        private int _restated;     // copies whose stats changed between two reads of one setup (diagnostic)

        public FightCapture(Action<string> log) { _log = log; }

        public static string PathFor(string matchFolder, string matchId) =>
            Path.Combine(matchFolder, FolderName, matchId + ".json.gz");

        /// <summary>A new match: nothing kept from the one before.</summary>
        public void Begin(string matchId)
        {
            _rec = new FightRecord { Id = matchId };
            _cur = null; _taken.Clear(); _setup = _open = _dirty = false;
        }

        /// <summary>A match picked up again: its fights so far come back from disk.</summary>
        public void Resume(string matchId, string path)
        {
            Begin(matchId);
            try
            {
                if (!File.Exists(path)) return;
                using (var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress))
                using (var r = new StreamReader(gz, Encoding.UTF8))
                {
                    var rec = JsonConvert.DeserializeObject<FightRecord>(r.ReadToEnd());
                    if (rec != null && rec.Version == FightRecord.CurrentVersion && rec.Id == matchId) _rec = rec;
                }
            }
            catch (Exception e) { _log?.Invoke("[fights] resume failed: " + e.Message); }
        }

        public void End() { _rec = null; _cur = null; _taken.Clear(); _open = _setup = false; }

        public void Observe(IGameState g, int turn, DateTime now)
        {
            if (_rec == null) return;
            int me = g.PlayerId, seat = g.OpponentId;
            if (me <= 0 || seat <= 0) return;
            var all = g.Entities();
            IGameEntity game = null;
            foreach (var e in all) if (e.GetTag(Tags.CARDTYPE) == CardTypeGame) { game = e; break; }
            bool setup = game != null && game.GetTag(Tags.BACON_COMBAT_SETUP) == 1;
            if (setup && !_setup)
            {
                _cur = new RecordedFight { Number = turn, Opponent = OpponentBoards.NextOpponent(g), Game = game.AllTags() };
                _cur.Mine.Seat = me; _cur.Theirs.Seat = seat;
                _rec.Fights.RemoveAll(f => f.Number == turn);      // a rejoin replays the round's fight
                _rec.Fights.Add(_cur);
                _taken.Clear(); _open = true; _restated = 0;
            }
            if (_setup && !setup) _setupEnded = now;
            _setup = setup;
            if (_open && !setup && (now - _setupEnded > Grace || now < _setupEnded)) Finish();
            if (!_open || _cur == null) return;

            foreach (var e in all)
            {
                int type = e.GetTag(Tags.CARDTYPE), ctrl = e.GetTag(Tags.CONTROLLER);
                if (ctrl != me && ctrl != seat) continue;
                var side = ctrl == me ? _cur.Mine : _cur.Theirs;
                if (type == CardTypePlayer) { if (setup || side.Player == null) side.Player = e.AllTags(); continue; }
                if (type != CardTypeMinion || e.GetTag(Tags.ZONE) != ZonePlay) continue;
                if (ctrl == seat && e.GetTag(Tags.COPIED_FROM_ENTITY_ID) == 0) continue;      // Bob's next shop
                if (ctrl == me && !setup && !_taken.ContainsKey(e.Id)) continue;              // ours are all there from the start: a later one is a summon
                FightEntity m;
                if (_taken.TryGetValue(e.Id, out m))
                {
                    if (!setup) continue;                          // the fight is on: the first look stands
                    if (m.Tags != null && (Tag(m, Tags.ATK) != e.GetTag(Tags.ATK) || Tag(m, Tags.HEALTH) != e.GetTag(Tags.HEALTH))) _restated++;
                }
                else { _taken[e.Id] = m = new FightEntity { Id = e.Id }; side.Minions.Add(m); }
                m.Card = e.CardId; m.Tags = e.AllTags();
                var ench = g.EnchantmentEntitiesOf(e.Id);
                m.Enchantments = ench.Count == 0 ? null : ench.Select(Plain).ToList();
            }
            if (setup || _cur.Mine.Others.Count == 0)
            {
                _cur.Mine.Others = Others(all, me); _cur.Theirs.Others = Others(all, seat);
                var own = g.PlayerEnchantments();
                _cur.Mine.PlayerEnchantments = own.Count == 0 ? null : own.Select(Plain).ToList();
            }
            _dirty = true;
        }

        private static int Tag(FightEntity e, int tag) { int v; return e.Tags.TryGetValue(tag, out v) ? v : 0; }

        private static FightEntity Plain(IGameEntity e) => new FightEntity { Id = e.Id, Card = e.CardId, Tags = e.AllTags() };

        // A seat's cards in play that are neither minions nor the shop's own controls.
        private static List<FightEntity> Others(IList<IGameEntity> all, int seat)
        {
            var list = new List<FightEntity>();
            foreach (var e in all)
            {
                if (e.GetTag(Tags.CONTROLLER) != seat || !e.IsInPlay || string.IsNullOrEmpty(e.CardId)) continue;
                int type = e.GetTag(Tags.CARDTYPE);
                if (type == CardTypeMinion || type == CardTypeEnchantment || type == CardTypeGame || type == CardTypePlayer || type == CardTypeHoverTarget) continue;
                if (e.CardId.IndexOf("_Button", StringComparison.Ordinal) >= 0 || e.CardId.StartsWith("TB_BaconShop_Drag", StringComparison.Ordinal)) continue;
                list.Add(Plain(e));
            }
            return list.OrderBy(x => x.Id).ToList();
        }

        private void Finish()
        {
            _open = false;
            if (_cur == null) return;
            foreach (var side in new[] { _cur.Mine, _cur.Theirs })
                side.Minions = side.Minions.OrderBy(m => Tag(m, Tags.ZONE_POSITION)).ToList();
            _log?.Invoke("[fights] round " + _cur.Number + " vs player " + _cur.Opponent + ": " + Line(_cur.Mine) + "  |  " + Line(_cur.Theirs)
                + (_restated > 0 ? "  (" + _restated + " restated during setup)" : ""));
            _dirty = true;
        }

        private static string Line(FightSide s) => s.Minions.Count == 0 ? "(empty)" : string.Join(", ", s.Minions.Select(m =>
            m.Card + " " + Tag(m, Tags.ATK) + "/" + (Tag(m, Tags.HEALTH) - Tag(m, Tags.DAMAGE)) + (m.Enchantments != null ? " e" + m.Enchantments.Count : "")));

        /// <summary>Writes the match's fights when something was added since the last write.</summary>
        public void Write(string path)
        {
            if (_rec == null || !_dirty || _rec.Fights.Count == 0) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp";
                using (var gz = new GZipStream(File.Create(tmp), CompressionLevel.Optimal))
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(_rec, Formatting.None));
                    gz.Write(bytes, 0, bytes.Length);
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                _dirty = false;
            }
            catch (Exception e) { _log?.Invoke("[fights] write failed: " + e.Message); }
        }
    }
}
