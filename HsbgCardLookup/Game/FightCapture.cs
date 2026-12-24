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
        /// <summary>On an enchantment that keeps a minion (Timewarped Graverobber's): that minion, with its enchantments. Without
        /// a HEALTH tag only its card is known.</summary>
        [JsonProperty("stored", NullValueHandling = NullValueHandling.Ignore)] public FightEntity Stored;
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
        /// <summary>The set-aside copies that mark our board were not found: the minions are everything in play.</summary>
        [JsonProperty("unsure", DefaultValueHandling = DefaultValueHandling.Ignore)] public bool Unsure;
        /// <summary>Entity ids of the seat's Secrets whose card is not known (the set-aside copy that shows it was not
        /// caught). The fight's own packet shows a Secret as it goes off; until then the fight has an unknown in it.</summary>
        [JsonProperty("hidden", NullValueHandling = NullValueHandling.Ignore)] public List<int> HiddenSecrets;
        /// <summary>Card dbf ids of hidden Secrets named by what they made in the fight: a minion or enchantment whose
        /// CREATOR is the Secret carries the Secret's dbf in CREATOR_DBID (1284). The Secret's own card id is shown and
        /// hidden again within the fight's packet.</summary>
        [JsonProperty("secretDbfs", NullValueHandling = NullValueHandling.Ignore)] public List<int> SecretNumbers;
        /// <summary>Minions the seat's hero power made in the fight itself, as the fight's own packet shows them (Lock and
        /// Load's stored minion is known only then). Taken once that packet is in; the fight is then handed out again.</summary>
        [JsonProperty("made", NullValueHandling = NullValueHandling.Ignore)] public List<FightEntity> Made;
        /// <summary>The seat's Deity countdown entity (BG_OldGod): script data 1 = Aberration deaths left before the
        /// Deity wakes, script data 2 = its Attack, tag 2889 = its Health. Null when there is none.</summary>
        [JsonProperty("deity", NullValueHandling = NullValueHandling.Ignore)] public FightEntity Deity;
        /// <summary>The enchantments on the seat's Player entity (game-long counters).</summary>
        [JsonProperty("playerEnch", NullValueHandling = NullValueHandling.Ignore)] public List<FightEntity> PlayerEnchantments;
        /// <summary>The seat's hand as the fight is set up, left to right, with each card's tags: ours whole; the
        /// opponent's as the game hands it to their seat for the fight, "" for a card never shown (OpponentHand). Choral Mrrrglr, Flighty Scout...</summary>
        [JsonProperty("hand", NullValueHandling = NullValueHandling.Ignore)] public List<FightEntity> Hand;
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
        /// <summary>The setup was not seen: the fight was opened when the enemy's copies showed, so it may
        /// already have been under way.</summary>
        [JsonProperty("late", DefaultValueHandling = DefaultValueHandling.Ignore)] public bool Late;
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
    /// with the minions already in play: the game sets a copy of each aside (zone 6, COPIED_FROM_ENTITY_ID =
    /// the minion) and rebuilds the board from those afterwards. The enemy's are copies made in the opposing
    /// seat, born with their card's base stats and given their real ones in the read where the copy tag
    /// appears (docs/standalone/opponent-boards.md; that seat also holds Bob's next shop, which never gets it).
    ///
    /// The client makes a fight's entities as its packets ARRIVE, ahead of the animation: minions the fight
    /// will summon already sit in our play zone while the setup tag still reads 1 (seen live 2026-12-02).
    /// So our board is the minions in play that have a set-aside copy, not everything in play.
    ///
    /// A rise of the setup tag opens a fight, both sides are read (again in each poll, while the setup lasts:
    /// nothing has attacked yet), and the fight closes a moment after the tag drops. An enemy copy first seen
    /// after the drop is taken once; later ones are summons of the fight itself. A setup too short to be
    /// seen (a replay at 4x) still opens the fight, late, when the enemy's copies show.
    /// </summary>
    public sealed class FightCapture
    {
        public const string FolderName = "fights";
        private const int CardTypeGame = 1, CardTypePlayer = 2, CardTypeMinion = 4, CardTypeSpell = 5, CardTypeEnchantment = 6, CardTypeHoverTarget = 22, CardTypeTavernSpell = 42, ZonePlay = 1, ZoneHand = 3, ZoneSetAside = 6;
        // A Deity's countdown entity (recorded fights, 2026-12-02). Ours lives the whole match in our secret zone;
        // the opponent's is made for each fight under OUR controller, set aside, then handed to their seat, and
        // removed a moment after the setup (their Player shows the Deity's stats for only that moment).
        private const string DeityCountdown = "BG_OldGod";
        private const int ZoneSecret = 7, TagSecret = 219, TagCreator = 313, TagCreatorDbf = 1284, TagFightOn = 3534;
        private bool _awaitFight;       // the boards are handed out; the fight's own packet is still to come
        /// <summary>How long after the setup ends an enemy copy still counts as the board's (a live read is not
        /// atomic). The replay feed sets zero: a log's packets are whole.</summary>
        public static TimeSpan Grace = TimeSpan.FromMilliseconds(300);

        private readonly Action<string> _log;
        private readonly Dictionary<int, FightEntity> _taken = new Dictionary<int, FightEntity>();
        private readonly HashSet<int> _enemySeen = new HashSet<int>();    // every enemy copy met this match
        private readonly HashSet<int> _backupSeen = new HashSet<int>();   // every set-aside copy of ours met this match
        private FightRecord _rec;
        private RecordedFight _cur;
        private bool _setup, _open, _dirty;
        private DateTime _setupEnded;
        private int _restated;     // copies whose stats changed between two reads of one setup (diagnostic)

        public FightCapture(Action<string> log) { _log = log; }

        /// <summary>Called with each fight once its setup is read (both boards, our hand): the odds box starts there.</summary>
        public Action<RecordedFight> Captured;
        /// <summary>Called with a fight's round as its boards start being laid out: Captured follows once they are read.</summary>
        public Action<int> Opened;

        public static string PathFor(string matchFolder, string matchId) =>
            Path.Combine(matchFolder, FolderName, matchId + ".json.gz");

        /// <summary>A new match: nothing kept from the one before.</summary>
        public void Begin(string matchId)
        {
            _rec = new FightRecord { Id = matchId };
            _cur = null; _taken.Clear(); _enemySeen.Clear(); _backupSeen.Clear(); _setup = _open = _dirty = false;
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
            // The fight's own packet: the server sends the whole fight at once, 0.1 to 3.6 s after the boards (166 of 166
            // recorded fights). The client makes its entities as the packet arrives, well before it plays them, so what
            // the setup hid is looked for on every read from then on, and the fight handed out once more when found.
            // (The game's "fight on" tag only drops as the client finishes playing the fight: seen live 2026-12-10, the
            // minion was read 7 s after the boards.) The wait ends with the fight.
            if (_awaitFight && !_open && _cur != null)
            {
                bool over = game == null || game.GetTag(TagFightOn) == 0 || _cur.Number != turn;
                bool found = TakeMade(g, all, _cur.Theirs) | TakeShownSecrets(g, all, _cur.Theirs) | TakeShownHand(all, _cur.Theirs) | TakeStored(g, all, _cur.Theirs);
                if (over || (found && _cur.Theirs.HiddenSecrets == null && !HasBlank(_cur.Theirs) && !KeepsUnknown(_cur.Theirs) && !MadeUnknown(_cur.Theirs))) _awaitFight = false;
                if (found)
                {
                    _dirty = true;
                    _log?.Invoke("[fights] round " + _cur.Number + ": the fight shows " + string.Join(", ", (_cur.Theirs.Made ?? new List<FightEntity>()).Select(m => m.Card + (CardOnly(m) ? " (card only)" : ""))) + " made by their hero power; Secrets "
                        + string.Join(", ", _cur.Theirs.Others.Where(o => Tag(o, TagSecret) > 0).Select(o => o.Card).Concat((_cur.Theirs.SecretNumbers ?? new List<int>()).Select(n => "dbf " + n))) + "; still hidden " + (_cur.Theirs.HiddenSecrets?.Count ?? 0)
                        + "; their hand " + string.Join(", ", (_cur.Theirs.Hand ?? new List<FightEntity>()).Select(h => h.Card == "" ? "?" : h.Card))
                        + "; kept " + string.Join(", ", Keepers(_cur.Theirs).Select(k => k.Value.Stored == null ? "?" : k.Value.Stored.Card + (CardOnly(k.Value.Stored) ? " (card only)" : ""))));
                    try { Captured?.Invoke(_cur); } catch (Exception e) { _log?.Invoke("[fights] odds: " + e.Message); }
                }
            }
            // Our minions that have a set-aside copy (the fight's own board), and the enemy copies not met before.
            var backed = new HashSet<int>();
            bool newEnemy = false, newBackup = false;
            foreach (var e in all)
            {
                // The opponent's Secrets: like their hand cards, each is first a set-aside copy under OUR seat with its
                // card showing, then handed to their secret zone hidden (Pack Tactics, 5 Dec game 4133 round 3).
                if (e.GetTag(TagSecret) > 0 && e.GetTag(Tags.ZONE) == ZoneSetAside && !string.IsNullOrEmpty(e.CardId)) _setAsideSeen[e.Id] = Plain(e);
                // Their hand's other cards too: each is under our seat for about 0.2 s, then handed over hidden (OpponentHand).
                int kind = e.GetTag(Tags.CARDTYPE);
                if ((kind == CardTypeSpell || kind == CardTypeTavernSpell) && e.GetTag(Tags.ZONE) == ZoneSetAside && e.GetTag(Tags.CONTROLLER) == me
                    && !string.IsNullOrEmpty(e.CardId) && !_setAsideSeen.ContainsKey(e.Id)) _setAsideSeen[e.Id] = Plain(e);
                if (kind != CardTypeMinion) continue;
                int from = e.GetTag(Tags.COPIED_FROM_ENTITY_ID), ctrl = e.GetTag(Tags.CONTROLLER), zone = e.GetTag(Tags.ZONE);
                if (zone == ZoneSetAside && from != 0 && !string.IsNullOrEmpty(e.CardId)) _setAsideSeen[e.Id] = WithEnchantments(g, e);   // OpponentHand
                if (from == 0) continue;
                if (ctrl == me && zone == ZoneSetAside) { backed.Add(from); if (_backupSeen.Add(e.Id)) newBackup = true; }
                else if (ctrl == seat && zone == ZonePlay && _enemySeen.Add(e.Id)) newEnemy = true;
            }
            // A missed setup: new enemy copies and new copies of our own board in one read, with no fight open.
            // (A copy summoned during a fight is new too, but our board is not set aside again with it.)
            bool late = !setup && !_setup && !_open && newEnemy && newBackup && (_cur == null || _cur.Number != turn);
            if ((setup && !_setup) || late)
            {
                _cur = new RecordedFight { Number = turn, Opponent = OpponentBoards.NextOpponent(g), Game = game?.AllTags(), Late = late };
                _cur.Mine.Seat = me; _cur.Theirs.Seat = seat;
                _rec.Fights.RemoveAll(f => f.Number == turn);      // a rejoin replays the round's fight
                _rec.Fights.Add(_cur);
                _taken.Clear(); _open = true; _restated = 0; _awaitFight = false;
                try { Opened?.Invoke(turn); } catch (Exception e) { _log?.Invoke("[fights] odds: " + e.Message); }
            }
            if ((_setup && !setup) || late) _setupEnded = now;
            _setup = setup;
            if (_open && !setup && (now - _setupEnded > Grace || now < _setupEnded)) Finish();
            if (!_open || _cur == null) return;

            foreach (var e in all)
            {
                int type = e.GetTag(Tags.CARDTYPE), ctrl = e.GetTag(Tags.CONTROLLER);
                if (ctrl != me && ctrl != seat) continue;
                var side = ctrl == me ? _cur.Mine : _cur.Theirs;
                // The opponent's Player once more as the setup ends: Bob's seat is one Player entity for every opponent, and
                // the server fills in this opponent's values (the Blood Gem and Tavern spell bonuses, the Deity's stats) in
                // the packet that ends the setup. Read earlier it still held the last opponent's: a Tusked Camper's gem was
                // +1/+3 in the game and +1/+1 in the engine (4 Dec game 2443 round 6).
                if (type == CardTypePlayer) { if (setup || side.Player == null || (ctrl == seat && _setupEnded == now)) side.Player = e.AllTags(); continue; }
                if (type != CardTypeMinion || e.GetTag(Tags.ZONE) != ZonePlay) continue;
                if (ctrl == seat && e.GetTag(Tags.COPIED_FROM_ENTITY_ID) == 0) continue;      // Bob's next shop
                if (ctrl == me && backed.Count > 0 && !backed.Contains(e.Id)) continue;       // a summon the fight has yet to play
                if (ctrl == me && backed.Count == 0) _cur.Mine.Unsure = true;                 // no copies to tell by: everything in play
                FightEntity m;
                if (_taken.TryGetValue(e.Id, out m))
                {
                    if (!setup) continue;                          // the fight is on: the first look stands
                    if (m.Tags != null && (Tag(m, Tags.ATK) != e.GetTag(Tags.ATK) || Tag(m, Tags.HEALTH) != e.GetTag(Tags.HEALTH))) _restated++;
                }
                else { _taken[e.Id] = m = new FightEntity { Id = e.Id }; side.Minions.Add(m); }
                m.Card = e.CardId; m.Tags = e.AllTags();
                // The host remembers an enchantment by the target it first had; one since removed (zone 4) is not on the minion.
                var ench = g.EnchantmentEntitiesOf(e.Id).Where(x => x.GetTag(Tags.ZONE) == ZonePlay).Select(Plain).ToList();
                m.Enchantments = ench.Count == 0 ? null : ench;
                Attach(g, all, ench);
            }
            // The Deity countdowns while the fight is set up: the last look at each seat's stands.
            if (setup || _cur.Mine.Deity == null || _cur.Theirs.Deity == null)
                foreach (var e in all)
                {
                    if (e.CardId != DeityCountdown) continue;
                    int ctrl = e.GetTag(Tags.CONTROLLER), zone = e.GetTag(Tags.ZONE);
                    if (ctrl == seat && (zone == ZoneSetAside || zone == ZoneSecret) && (setup || _cur.Theirs.Deity == null)) _cur.Theirs.Deity = Plain(e);
                    else if (ctrl == me && zone == ZoneSecret && (setup || _cur.Mine.Deity == null)) _cur.Mine.Deity = Plain(e);   // not the opponent's copy before its hand-over
                }
            // The opponent's hero power, Start of Combat spells and the like are handed to their seat as the setup
            // ends, often in the packet that ends it (game 80 of 1 Dec, round 6): look once more then, adding only.
            // Our hand while the fight is set up (cards got in the fight come after; a late capture takes its first look).
            if (setup || _cur.Mine.Hand == null)
            {
                // A card the fight will add is in the hand already (the client makes entities as packets arrive): it
                // was made after the opponent's fight copies, so its id is higher.
                int madeInFight = _cur.Theirs.Minions.Count > 0 ? _cur.Theirs.Minions.Min(x => x.Id) : int.MaxValue;
                var hand = all.Where(e => e.GetTag(Tags.CONTROLLER) == me && e.GetTag(Tags.ZONE) == ZoneHand && !string.IsNullOrEmpty(e.CardId) && e.Id < madeInFight)
                              .OrderBy(e => e.GetTag(Tags.ZONE_POSITION)).Select(e => WithEnchantments(g, e)).ToList();
                _cur.Mine.Hand = hand;
            }
            if (setup || _cur.Theirs.Hand == null) _cur.Theirs.Hand = OpponentHand(all, seat) ?? _cur.Theirs.Hand;
            if (setup || _setupEnded == now || _cur.Mine.Others.Count == 0)
            {
                Merge(_cur.Mine.Others, Others(all, me)); Merge(_cur.Theirs.Others, Others(all, seat));
                // Their Secrets, hidden by now: as they were seen set aside.
                var secrets = new List<FightEntity>();
                foreach (var e in all)
                {
                    FightEntity seen;
                    if (e.GetTag(Tags.CONTROLLER) == seat && e.GetTag(Tags.ZONE) == ZoneSecret && string.IsNullOrEmpty(e.CardId) && _setAsideSeen.TryGetValue(e.Id, out seen)) secrets.Add(seen);
                }
                if (secrets.Count > 0) Merge(_cur.Theirs.Others, secrets);
                // A Secret of theirs whose copy was not caught (the copy lives for one packet, under 0.2 s): its card
                // is unknown for now.
                var hidden = new List<int>();
                foreach (var e in all)
                    if (e.GetTag(Tags.CONTROLLER) == seat && e.GetTag(Tags.ZONE) == ZoneSecret && e.GetTag(TagSecret) > 0
                        && string.IsNullOrEmpty(e.CardId) && !_setAsideSeen.ContainsKey(e.Id)) hidden.Add(e.Id);
                _cur.Theirs.HiddenSecrets = hidden.Count > 0 ? hidden : null;
                if (!setup)
                    _log?.Invoke("[fights] round " + _cur.Number + " secrets: " + string.Join(", ", all.Where(e => e.GetTag(TagSecret) > 0 || (e.GetTag(Tags.CONTROLLER) == seat && e.GetTag(Tags.ZONE) == ZoneSecret))
                        .Select(e => e.Id + ":" + (string.IsNullOrEmpty(e.CardId) ? "?" : e.CardId) + " c" + e.GetTag(Tags.CONTROLLER) + " z" + e.GetTag(Tags.ZONE) + " t" + e.GetTag(Tags.CARDTYPE)))
                        + " | kept " + secrets.Count + ", hidden " + hidden.Count);
                // Each seat's Player enchantments (game-long counters such as BG_TTN_401pe, the Automatons summoned
                // this game): the enchantments attached to its Player entity, ours also from the reader's own list.
                foreach (var side in new[] { _cur.Mine, _cur.Theirs })
                {
                    var found = new List<FightEntity>();
                    foreach (var e in all)
                        if (e.GetTag(Tags.CARDTYPE) == CardTypePlayer && e.GetTag(Tags.CONTROLLER) == side.Seat)
                            found.AddRange(g.EnchantmentEntitiesOf(e.Id).Where(x => x.GetTag(Tags.ZONE) == ZonePlay).Select(Plain));
                    if (side == _cur.Mine) found.AddRange(g.PlayerEnchantments().Select(Plain));
                    if (found.Count == 0) continue;
                    if (side.PlayerEnchantments == null) side.PlayerEnchantments = new List<FightEntity>();
                    Merge(side.PlayerEnchantments, found);
                }
            }
            _dirty = true;
        }

        private static int Tag(FightEntity e, int tag) { int v; return e.Tags.TryGetValue(tag, out v) ? v : 0; }

        private static FightEntity Plain(IGameEntity e) => new FightEntity { Id = e.Id, Card = e.CardId, Tags = e.AllTags() };

        // A hand card with the enchantments on it (they are in play, as a board minion's): a copy of it summoned in the fight
        // has them too.
        private static FightEntity WithEnchantments(IGameState g, IGameEntity e)
        {
            var f = Plain(e);
            var ench = g.EnchantmentEntitiesOf(e.Id).Where(x => x.GetTag(Tags.ZONE) == ZonePlay).Select(Plain).ToList();
            if (ench.Count > 0) f.Enchantments = ench;
            return f;
        }

        // The opponent's hand isn't ours to see, but the cards of it that can act in a fight ("Start of Combat: if this
        // is in your hand": Flighty Scout) are handed to their fight seat's hand while the fight is set up (game of 4 Dec
        // 14:41, round 3: two Scouts, copies made by the 8-player enchantment, moved to zone 3 under the opponent's seat).
        // They arrive hidden there (no card id); a packet earlier the same entities were set-aside copies with their card
        // and stats, which the capture remembers. It is their whole hand (2036 cards in the 1364 decoded fights, each shown
        // so first, all made before their board's copies), so one whose copy was not caught is still a card in the hand: it
        // is kept without a card id ("").
        private readonly Dictionary<int, FightEntity> _setAsideSeen = new Dictionary<int, FightEntity>();
        private List<FightEntity> OpponentHand(IEnumerable<IGameEntity> all, int seat)
        {
            var hand = new List<FightEntity>();
            foreach (var e in all.Where(x => x.GetTag(Tags.CONTROLLER) == seat && x.GetTag(Tags.ZONE) == ZoneHand).OrderBy(x => x.GetTag(Tags.ZONE_POSITION)))
            {
                FightEntity seen;
                if (!string.IsNullOrEmpty(e.CardId)) hand.Add(Plain(e));
                else if (_setAsideSeen.TryGetValue(e.Id, out seen)) hand.Add(seen);
                else hand.Add(new FightEntity { Id = e.Id, Card = "", Tags = e.AllTags() });
            }
            return hand.Count == 0 ? null : hand;
        }

        private static void Merge(List<FightEntity> into, List<FightEntity> seen)
        {
            foreach (var e in seen)
            {
                int i = into.FindIndex(x => x.Id == e.Id);
                if (i >= 0) into[i] = e; else into.Add(e);
            }
            into.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        /// <summary>The Tavern spell of a shop: CARDTYPE 42 lying in play. Bob's seat holds the next shop during the fight, so
        /// its spell read as one of the opponent's cards (62 of 100 fights of 4-14 Dec). A spell that waits for the fight is a
        /// CARDTYPE 5 in the Secret zone (Upper Hand, Brood of Nozdormu, Secrets): as 1364 decoded fights began, neither seat
        /// had a 42 in play, and every other type there belonged to the fight (hero, hero power, trinket, reward).</summary>
        public static bool IsShopSpell(int cardType, int zone) => cardType == CardTypeTavernSpell && zone == ZonePlay;

        // A seat's cards in play or in its secret zone (Start of Combat spells such as Brood of Nozdormu wait there)
        // that are neither minions, the Deity's countdown, nor the shop's own controls and spell.
        private static List<FightEntity> Others(IList<IGameEntity> all, int seat)
        {
            var list = new List<FightEntity>();
            foreach (var e in all)
            {
                if (e.GetTag(Tags.CONTROLLER) != seat || string.IsNullOrEmpty(e.CardId) || e.CardId == DeityCountdown) continue;
                int zone = e.GetTag(Tags.ZONE);
                if (zone != ZonePlay && zone != ZoneSecret) continue;
                int type = e.GetTag(Tags.CARDTYPE);
                if (type == CardTypeMinion || type == CardTypeEnchantment || type == CardTypeGame || type == CardTypePlayer || type == CardTypeHoverTarget) continue;
                if (e.CardId.IndexOf("_Button", StringComparison.Ordinal) >= 0 || e.CardId.StartsWith("TB_BaconShop_Drag", StringComparison.Ordinal)) continue;
                if (IsShopSpell(type, zone)) continue;
                list.Add(Plain(e));
            }
            return list.OrderBy(x => x.Id).ToList();
        }

        private void Finish()
        {
            _open = false; _setAsideSeen.Clear();
            if (_cur == null) return;
            foreach (var side in new[] { _cur.Mine, _cur.Theirs })
                side.Minions = side.Minions.OrderBy(m => Tag(m, Tags.ZONE_POSITION)).ToList();
            _log?.Invoke("[fights] round " + _cur.Number + " vs player " + _cur.Opponent + ": " + Line(_cur.Mine) + "  |  " + Line(_cur.Theirs)
                + (_restated > 0 ? "  (" + _restated + " restated during setup)" : "") + (_cur.Late ? "  (late)" : "") + (_cur.Mine.Unsure ? "  (own board unsure)" : ""));
            _dirty = true;
            _awaitFight = true;
            try { Captured?.Invoke(_cur); } catch (Exception e) { _log?.Invoke("[fights] odds: " + e.Message); }
        }

        // Timewarped Graverobber's enchantment keeps the destroyed minion as a set-aside copy of its own, with the minion's
        // enchantments, and holds that copy's entity id in script data 1 (22 Dec game 7254: 3655, 5196 and 7424 in rounds 6 to 8).
        // Its Deathrattle summons an exact copy of it. Ours is there to read from the shop on.
        private static bool Keeps(FightEntity ench) => ench.Card == "BG37_Giant_825e" || ench.Card == "BG37_Giant_825_Ge";
        private static bool CardOnly(FightEntity stored) => !stored.Tags.ContainsKey(Tags.HEALTH);
        private static IEnumerable<KeyValuePair<FightEntity, FightEntity>> Keepers(FightSide side) =>
            side.Minions.SelectMany(m => (m.Enchantments ?? new List<FightEntity>()).Where(Keeps).Select(x => new KeyValuePair<FightEntity, FightEntity>(m, x)));
        private static bool KeepsUnknown(FightSide side) => Keepers(side).Any(k => k.Value.Stored == null || CardOnly(k.Value.Stored));

        private static void Attach(IGameState g, IList<IGameEntity> all, List<FightEntity> enchantments)
        {
            foreach (var x in enchantments)
            {
                if (!Keeps(x)) continue;
                int id = Tag(x, Tags.TAG_SCRIPT_DATA_NUM_1);
                var e = id <= 0 || id >= x.Id ? null : all.FirstOrDefault(y => y.Id == id);      // made before the enchantment
                if (e == null || string.IsNullOrEmpty(e.CardId) || e.GetTag(Tags.CARDTYPE) != CardTypeMinion) continue;
                x.Stored = WithEnchantments(g, e);
                if (x.Stored.Enchantments != null) Attach(g, all, x.Stored.Enchantments);
            }
        }

        // The minion the opponent's Graverobber kept, which only its Deathrattle shows: the summoned copy (CREATOR = the
        // Graverobber, copied from the kept one). Its card as soon as the fight's packet is in; its stats and enchantments once
        // it has come into play. True when something new is known.
        private const int TagComingIn = 3669;      // 1 on a summoned copy until its summon has been worked through
        private static bool TakeStored(IGameState g, IList<IGameEntity> all, FightSide side)
        {
            bool any = false;
            foreach (var k in Keepers(side))
            {
                var x = k.Value;
                if (x.Stored != null && !CardOnly(x.Stored)) continue;
                int id = Tag(x, Tags.TAG_SCRIPT_DATA_NUM_1);
                foreach (var e in all)
                {
                    int from = e.GetTag(Tags.COPIED_FROM_ENTITY_ID);
                    if (e.GetTag(Tags.CARDTYPE) != CardTypeMinion || e.GetTag(TagCreator) != k.Key.Id || string.IsNullOrEmpty(e.CardId)) continue;
                    if (id > 0 ? from != 0 && from != id : e.CardId == k.Key.Card) continue;
                    bool here = from != 0 && e.GetTag(Tags.ZONE) == ZonePlay && e.GetTag(TagComingIn) == 0;
                    if (!here && x.Stored != null) continue;
                    x.Stored = here ? AsKept(g, e) : CardAlone(e);
                    any = true;
                    break;
                }
            }
            return any;
        }

        // A minion the fight's packet holds and has not brought in yet: its card, its stats not yet to be read.
        private static FightEntity CardAlone(IGameEntity e) => new FightEntity
        {
            Id = e.Id, Card = e.CardId,
            Tags = new[] { Tags.CARDTYPE, Tags.PREMIUM, Tags.BACON_TRIPLED_BASE_MINION_ID }.ToDictionary(t => t, t => e.GetTag(t)),
        };

        // A summoned copy as the kept minion was: the enchantments that came with the copy are copies too; what it got as it
        // came in (its side's "this game" bonus) is not, and the engine gives it that itself.
        private static FightEntity AsKept(IGameState g, IGameEntity e)
        {
            var f = WithEnchantments(g, e);
            if (f.Enchantments == null) return f;
            foreach (var x in f.Enchantments.Where(y => Tag(y, Tags.COPIED_FROM_ENTITY_ID) == 0).ToList())
            {
                f.Tags[Tags.ATK] = Tag(f, Tags.ATK) - Tag(x, Tags.TAG_SCRIPT_DATA_NUM_1);
                f.Tags[Tags.HEALTH] = Tag(f, Tags.HEALTH) - Tag(x, Tags.TAG_SCRIPT_DATA_NUM_2);
                f.Enchantments.Remove(x);
            }
            return f;
        }

        private static bool HasBlank(FightSide side) => side.Hand != null && side.Hand.Any(h => h.Card == "");

        // The seat's hand cards that were not known and now show theirs (a Growing Ooze is shown as it is discarded): true
        // when any. Each keeps its place in the hand.
        private static bool TakeShownHand(IList<IGameEntity> all, FightSide side)
        {
            if (!HasBlank(side)) return false;
            bool any = false;
            foreach (var e in all)
            {
                if (string.IsNullOrEmpty(e.CardId)) continue;
                int i = side.Hand.FindIndex(h => h.Id == e.Id && h.Card == "");
                if (i >= 0) { side.Hand[i] = Plain(e); any = true; }
            }
            return any;
        }

        // The seat's Secrets that were hidden and now show their card (a Secret is shown as it goes off): true when any.
        private bool TakeShownSecrets(IGameState g, IList<IGameEntity> all, FightSide side)
        {
            if (side.HiddenSecrets == null || side.HiddenSecrets.Count == 0) return false;
            bool any = false;
            foreach (var e in all)
            {
                if (string.IsNullOrEmpty(e.CardId) || !side.HiddenSecrets.Contains(e.Id)) continue;
                side.HiddenSecrets.Remove(e.Id);
                Merge(side.Others, new List<FightEntity> { Plain(e) });
                any = true;
            }
            // Named by what it made: a minion it summoned (Pack Tactics, Snake Trap) or an enchantment it gave
            // (Autodefense Matrix), each with CREATOR = the Secret and CREATOR_DBID = its card.
            foreach (var e in all)
            {
                if (side.HiddenSecrets.Count == 0) break;
                if (e.GetTag(Tags.CARDTYPE) != CardTypeMinion || e.GetTag(Tags.CONTROLLER) != side.Seat) continue;
                any |= NameSecret(e, side);
                foreach (var x in g.EnchantmentEntitiesOf(e.Id)) any |= NameSecret(x, side);
            }
            if (side.HiddenSecrets.Count == 0) side.HiddenSecrets = null;
            return any;
        }

        private static bool NameSecret(IGameEntity e, FightSide side)
        {
            int creator = e.GetTag(TagCreator), dbf = e.GetTag(TagCreatorDbf);
            if (dbf <= 0 || side.HiddenSecrets.Count == 0 || !side.HiddenSecrets.Remove(creator)) return false;
            if (side.SecretNumbers == null) side.SecretNumbers = new List<int>();
            if (!side.SecretNumbers.Contains(dbf)) side.SecretNumbers.Add(dbf);
            return true;
        }

        // The minion a seat's Lock and Load fires: made by that hero power, not on its board as the fight was set up. Another
        // power's minion is none of it (21 Dec game 5653 round 8: Frostwolf Fervor's copy of a Tarecgosa, on the same side).
        // Its card as soon as the packet is in; its stats and enchantments, the Tavern's included, once it is in play (a Great
        // Direwolf shot at 12/12, same fight). True when something new is known.
        private const string LockAndLoad = "BG22_HERO_000p_Alt";
        private static bool MadeUnknown(FightSide side) => side.Made != null && side.Made.Any(CardOnly);
        private static bool TakeMade(IGameState g, IList<IGameEntity> all, FightSide side)
        {
            var powers = new HashSet<int>(side.Others.Where(o => o.Card == LockAndLoad).Select(o => o.Id));
            if (powers.Count == 0) return false;
            var board = new HashSet<int>(side.Minions.Select(m => m.Id));
            bool any = false;
            foreach (var e in all)
            {
                if (e.GetTag(Tags.CARDTYPE) != CardTypeMinion || e.GetTag(Tags.CONTROLLER) != side.Seat || string.IsNullOrEmpty(e.CardId)) continue;
                if (!powers.Contains(e.GetTag(TagCreator)) || board.Contains(e.Id)) continue;
                int at = side.Made == null ? -1 : side.Made.FindIndex(m => m.Id == e.Id);
                bool here = e.GetTag(Tags.ZONE) == ZonePlay && e.GetTag(Tags.COPIED_FROM_ENTITY_ID) != 0;      // set last, after its stats
                if (at >= 0 && (!here || !CardOnly(side.Made[at]))) continue;
                if (side.Made == null) side.Made = new List<FightEntity>();
                var made = here ? AsKept(g, e) : CardAlone(e);
                made.Tags.Remove(Tags.DAMAGE);      // from its own shot
                if (at >= 0) side.Made[at] = made; else side.Made.Add(made);
                any = true;
            }
            return any;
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
