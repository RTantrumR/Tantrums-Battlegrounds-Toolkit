using System;
using System.Collections.Generic;
using System.Linq;
using HsbgCardLookup.Sim.Effects;

namespace HsbgCardLookup.Sim
{
    /// <summary>A side's numbers that effects read and change during a fight.</summary>
    public sealed class PlayerState
    {
        public int SpellAtk, SpellHp;   // what the side's Tavern spells add (TAVERN_SPELL_*_INCREASE)
        public int GemAtk = 1, GemHp = 1;   // what one Blood Gem gives
        public int DeityCard = -1;      // card table index of the side's Deity; -1 = none
        public int DeityAtk, DeityHp;   // its stats when it wakes
        public int DeityCount;          // friendly Aberrations that must die before it wakes
        public bool Ghost;              // the side's player is out of the match: its last board fights on
        public bool DeityWaiting;       // its count is done but the board was full: it wakes once there is space
        public uint DeityWakeTypes;     // the type whose deaths count (rules.json deity.wokenBy)
        /// <summary>"Your Beasts have +X/+X this game": per type bit index, what a fresh minion of that type gets.</summary>
        public int[] TypeAtk = new int[32], TypeHp = new int[32];
        /// <summary>"Your minions have +X Attack for the rest of this combat": what every fresh minion gets, any type or none.</summary>
        public int AnyAtk, AnyHp;
        /// <summary>rules.json gameCount: card index -> { copies summoned this game, Attack and Health per copy }.</summary>
        public Dictionary<int, int[]> GameCount = new Dictionary<int, int[]>();
        /// <summary>rules.json counters: name -> the side's count this game (value "count:name", action "addCount").</summary>
        public Dictionary<string, int> Counters = new Dictionary<string, int>();
        public PlayerState Copy()
        {
            var c = (PlayerState)MemberwiseClone();
            c.TypeAtk = (int[])TypeAtk.Clone(); c.TypeHp = (int[])TypeHp.Clone();
            c.GameCount = GameCount.ToDictionary(kv => kv.Key, kv => (int[])kv.Value.Clone());
            c.Counters = new Dictionary<string, int>(Counters);
            return c;
        }
    }

    /// <summary>A card in a hand: its id, and for a minion the minion it is there (stats, keywords, what was granted to it,
    /// script data), so a copy of it summoned in the fight is all of that. For any other card M only holds its card table index
    /// when the engine knows the card (else -1) and its script data (the turns a Lockbox has left).</summary>
    public struct HandCard
    {
        public string Id; public Minion M;
        public int Card => IsMinion ? M.Card : -1;
        public int Attack => M.Attack; public int Health => M.Health;
        public int Key;     // its own number in the fight: places in the hand move, a link or an effect finds this very card by it
        /// <summary>A copy of it was summoned "for this combat only": it stays in the hand, but no other such summon picks it.</summary>
        public bool Summoned;
        public bool IsMinion;
        public HandCard(string id, int card = -1, int sd1 = 0) : this() { Id = id; M.Card = card; M.Sd1 = sd1; }
        public HandCard(string id, Minion m) : this() { Id = id; M = m; M.Uid = 0; M.EntryAtk = M.EntryHp = 0; IsMinion = true; }
    }

    /// <summary>One side as a fight starts.</summary>
    public sealed class SimSide
    {
        public readonly List<Minion> Board = new List<Minion>();
        public int HeroTier;
        /// <summary>Health plus armor, for the lethal chance; 0 = unknown.</summary>
        public int HeroHealth;
        public PlayerState Player = new PlayerState();
        /// <summary>The cards in the side's hand as the fight starts, left to right (ours from the fight file or the
        /// match record; the opponent's unknown).</summary>
        public readonly List<HandCard> Hand = new List<HandCard>();
        /// <summary>Card table indexes of the side's hero power, waiting spells and trinkets that act in a fight (cards/others.json).</summary>
        public readonly List<int> Others = new List<int>();
        /// <summary>The count each of them starts the fight with (its script data 1: "9 left!"), in the same order.</summary>
        public readonly List<int> OtherCounts = new List<int>();
        /// <summary>Card table indexes of the minions the side's hero power makes in the fight (Lock and Load), known
        /// once the fight's own packet has shown them.</summary>
        public readonly List<int> Made = new List<int>();
    }

    /// <summary>A fight to simulate: both sides (0 = ours), the card table, the damage cap.</summary>
    public sealed class SimInput
    {
        public readonly SimSide[] Sides = { new SimSide(), new SimSide() };
        public readonly List<SimCard> Cards = new List<SimCard>();
        /// <summary>The most damage a hero takes from one fight; 0 = no cap.</summary>
        public int DamageCap;
        /// <summary>Cards in the fight the engine does not act on yet (their names): the odds are approximate.</summary>
        public readonly List<string> Unmodelled = new List<string>();
        public bool Approximate => Unmodelled.Count > 0;
        /// <summary>A card of the fight is still hidden and the fight's own packet may show it (Lock and Load's stored
        /// minion): odds from this input are held back until the fight is handed in again, or a short wait runs out.</summary>
        public bool AwaitsReveal;
        /// <summary>Minion type bits that exist (the "All" type is all of them).</summary>
        public uint[] TypeBits = new uint[0];
    }

    /// <summary>How one run of a fight ended, from side 0's point of view.</summary>
    public struct FightOutcome
    {
        public int Result;      // 1 side 0 won, 0 tie, -1 side 0 lost
        public int Damage;      // dealt to the losing hero
        public bool Stopped;    // ran past the attack limit
        public int Attacks;     // attacks made
    }

    /// <summary>
    /// Plays one fight between two boards, once per <see cref="Run"/>. Knows the fight's shared rules:
    /// who attacks first and next, how a target is picked, damage both ways, deaths and what fills their
    /// places, the hero damage. Everything a keyword or a card adds goes through the rule hooks and the
    /// card definitions (Effects/).
    /// </summary>
    public sealed class Fight
    {
        public readonly SimCard[] Cards;
        public readonly SimData Data;
        public readonly uint[] TypeBits;
        private readonly SimInput _input;
        private readonly Minion[][] _start = new Minion[2][];
        private readonly Minion[][] _b = new Minion[2][];
        private readonly HandCard[][] _startHand = new HandCard[2][];
        private readonly int[] _n = new int[2];
        private readonly PlayerState[] _player = new PlayerState[2];
        private readonly Rng _rng;
        private int _uid, _attacksMade;
        private readonly int[] _sideAttacks = new int[2];   // attacks each side has made this fight (before this one)
        // Health from "deferred" buffs given since the last attack began, by minion uid (Saronite Colossus).
        private readonly Dictionary<int, int> _pendingHp = new Dictionary<int, int>();
        private readonly HashSet<int>[] _othersUsed = { new HashSet<int>(), new HashSet<int>() };        // Secrets that have gone off this fight
        private readonly HashSet<int>[] _othersSpaceDone = { new HashSet<int>(), new HashSet<int>() };   // hero powers' space effects run this fight
        private bool _startOfCombat;        // Start of Combat is resolving: "once you have space" waits for its end
        public int PendingHealth(int uid) { int v; return _pendingHp.Count > 0 && _pendingHp.TryGetValue(uid, out v) ? v : 0; }
        public void AddPendingHealth(int uid, int hp) { if (hp > 0) _pendingHp[uid] = PendingHealth(uid) + hp; }
        private readonly KeywordRegistry _kw;
        private readonly ulong _shieldBit, _bonusBits;
        private readonly ulong[] _bonusList;
        private int _depth;             // effect nesting guard
        private bool _anySettled;      // a card of this fight waits for a state (Trigger.Settled): else it is never looked for
        private readonly bool[] _filled = new bool[2];      // a summon took the side's last place and nothing has settled since
        private int _attacking;         // an attack is being made: states are looked at once its damage has landed
        private bool _settling;
        private readonly int[][] _otherCount = new int[2][];    // what is left of each of SimSide.Others' counts in this run
        private readonly ulong[] _standingMask = new ulong[2];  // triggers of a side's others that act every time (CardDef.Standing)
        private ulong _handMask;                // triggers that a card of this fight watches from the hand (CardDef.HandMask)
        private List<KeyValuePair<int, int>> _gains = new List<KeyValuePair<int, int>>();   // side, card: minions the running action has given stats to
        private readonly List<Minion>[] _died = { new List<Minion>(), new List<Minion>() };   // this combat, in order
        // Damage taken and shields lost during a hit, run once the hit is over (a rule holds a ref into the board then).
        private struct Pending { public int Kind, Side, Uid, Amount, SourceSide, SourceUid; }
        private List<Pending> _pending = new List<Pending>(8);
        private const int PendingDamage = 0, PendingShield = 1;

        public Fight(SimInput input, SimData data, ulong seed)
        {
            _input = input; Data = data; _kw = data.Keywords; _shieldBit = _kw.Bit("divineShield");
            _bonusList = _kw.BonusBits.ToArray();
            foreach (var b in _bonusList) _bonusBits |= b;
            Cards = input.Cards.ToArray();
            TypeBits = input.TypeBits;
            _rng = new Rng(seed);
            int cap = data.Rules.BoardSize;
            for (int s = 0; s < 2; s++)
            {
                _start[s] = input.Sides[s].Board.ToArray();
                foreach (var m in _start[s]) { Meet(m.Card); foreach (int g in new[] { m.G1, m.G2, m.G3 }) if (g != 0) Meet(Math.Abs(g) - 1); }
                _startHand[s] = input.Sides[s].Hand.ToArray();
                for (int i = 0; i < _startHand[s].Length; i++) { _startHand[s][i].Key = ++_startKeys; Meet(_startHand[s][i].M.Card); }
                _otherCount[s] = new int[input.Sides[s].Others.Count];
                foreach (int o in input.Sides[s].Others) if (Cards[o].Def != null && Cards[o].Def.Standing) _standingMask[s] |= Cards[o].Def.Mask;
                _b[s] = new Minion[cap];
            }
        }

        // A card that is in the fight from now on: which triggers have to be looked for at all. The card table also holds whole
        // pools ("a random Beast") of cards that mostly never come in.
        private void Meet(int card)
        {
            var def = card < 0 ? null : Cards[card].Def;
            if (def == null) return;
            _anySettled |= def.Has(Trigger.Settled); _handMask |= def.HandMask;
        }

        public Rng Random => _rng;
        /// <summary>A debug log of one run (attacks, deaths, summons); null = off.</summary>
        public Action<string> Trace;
        /// <summary>Guided replay (harness): given the attacking side and index and the legal targets' mask, the
        /// defender's index to use, or -1 to pick at random.</summary>
        public Func<int, int, int, int> GuideTarget;
        /// <summary>Guided replay: given a side and a random pool (card indexes), the index of the pool card to summon,
        /// or -1 to pick at random.</summary>
        public Func<int, int[], int> GuidePick;
        /// <summary>Harness: an attack is about to be made (attacking side, its index, defending side, its index).</summary>
        public Action<int, int, int, int> AttackHook;
        /// <summary>Harness: a minion came into play during the fight (side, its place).</summary>
        public Action<int, int> SummonHook;
        /// <summary>Harness: an attack's damage is about to land, after everything that triggers on the attack.</summary>
        public Action<int, int, int, int> DamageHook;
        private string Name(int side, int i) => (side == 0 ? "us:" : "them:") + Cards[_b[side][i].Card].Name + " " + _b[side][i].Attack + "/" + _b[side][i].Health + (_b[side][i].Shields > 0 ? " DS" + _b[side][i].Shields : "");
        /// <summary>Attacks made in the last run (tests).</summary>
        public int AttacksLastRun { get; private set; }
        public Minion[] Board(int side) => _b[side];
        public int Count(int side) => _n[side];
        public PlayerState Player(int side) => _player[side];
        public int HeroTier(int side) => _input.Sides[side].HeroTier;

        /// <summary>Board indices of a side's living minions that carry <paramref name="bit"/>.</summary>
        public int MaskWith(int side, ulong bit)
        {
            int m = 0; var b = _b[side];
            for (int i = 0; i < _n[side]; i++) if ((b[i].Keywords & bit) != 0 && !b[i].Dead) m |= 1 << i;
            return m;
        }

        public int IndexOf(int side, int uid)
        {
            var b = _b[side];
            for (int i = 0; i < _n[side]; i++) if (b[i].Uid == uid) return i;
            return -1;
        }

        public Minion? Get(MinionRef r) { int i = IndexOf(r.Side, r.Uid); return i < 0 ? (Minion?)null : _b[r.Side][i]; }

        /// <summary>The minion types on a side's living minions, as bits (an All-type minion has each).</summary>
        public uint TypesMask(int side)
        {
            uint have = 0;
            for (int i = 0; i < _n[side]; i++) if (!_b[side][i].Dead) have |= Cards[_b[side][i].Card].Types;
            return have;
        }

        /// <summary>The type most of a side's living minions have, as a bit; a random one of those that tie, 0 when none has one.</summary>
        public uint CommonType(int side)
        {
            uint best = 0; int most = 0, ties = 0;
            foreach (uint bit in TypeBits)
            {
                int n = 0;
                for (int i = 0; i < _n[side]; i++) if (!_b[side][i].Dead && (Cards[_b[side][i].Card].Types & bit) != 0) n++;
                if (n == 0 || n < most) continue;
                ties = n == most ? ties + 1 : 1; most = n;
                if (_rng.Next(ties) == 0) best = bit;
            }
            return best;
        }

        /// <summary>How many minion types a side's living minions cover; an All-type minion fills one missing type.</summary>
        public int TypesOn(int side)
        {
            uint have = 0; int all = 0, all1 = 0; var b = _b[side];
            foreach (uint bit in TypeBits) all1++;
            for (int i = 0; i < _n[side]; i++)
            {
                if (b[i].Dead) continue;
                uint t = Cards[b[i].Card].Types;
                if (Cards[b[i].Card].AllTypes) all++; else have |= t;
            }
            int n = 0; foreach (uint bit in TypeBits) if ((have & bit) != 0) n++;
            return Math.Min(all1, n + all);
        }

        public bool HasDeathrattle(int side, ref Minion m)
        {
            return m.DeathrattleTag || Cares(ref m, Trigger.Deathrattle);
        }

        // A minion's definitions: its card's, then what was granted to it (true = only its Deathrattle counts).
        private IEnumerable<KeyValuePair<CardDef, bool>> DefsOf(Minion m)
        {
            var own = Cards[m.Card].Def;
            if (own != null) yield return new KeyValuePair<CardDef, bool>(own, false);
            foreach (int g in new[] { m.G1, m.G2, m.G3 })
            {
                if (g == 0) continue;
                var d = Cards[Math.Abs(g) - 1].Def;
                if (d != null) yield return new KeyValuePair<CardDef, bool>(d, g < 0);
            }
        }

        private IEnumerable<Effect> EffectsOf(Minion m, Trigger t)
        {
            foreach (var d in DefsOf(m))
                foreach (var e in d.Key.Effects)
                    if (e.On == t && (!d.Value || t == Trigger.Deathrattle)) yield return e;
        }

        private bool Watches(Minion m) => Cards[m.Card].Def != null || m.G1 != 0;

        private static readonly List<Effect> NoEffects = new List<Effect>(0);

        // The effects a minion has on a trigger, as a list of their own (effects may change the board while it is
        // walked): its card's, then what was granted to it. No list is made when there are none.
        private List<Effect> Collect(Minion m, Trigger t)
        {
            List<Effect> r = null;
            ulong bit = 1UL << (int)t;
            var own = Cards[m.Card].Def;
            if (own != null && (own.Mask & bit) != 0)
                foreach (var e in own.Effects) if (e.On == t) (r ?? (r = new List<Effect>(2))).Add(e);
            if (m.G1 != 0) for (int k = 0; k < Math.Max(1, (int)m.N1); k++) AddGranted(m.G1, t, bit, ref r);
            if (m.G2 != 0) for (int k = 0; k < Math.Max(1, (int)m.N2); k++) AddGranted(m.G2, t, bit, ref r);
            if (m.G3 != 0) for (int k = 0; k < Math.Max(1, (int)m.N3); k++) AddGranted(m.G3, t, bit, ref r);
            return r ?? NoEffects;
        }

        private void AddGranted(int g, Trigger t, ulong bit, ref List<Effect> r)
        {
            if (g < 0 && t != Trigger.Deathrattle) return;
            var d = Cards[Math.Abs(g) - 1].Def;
            if (d == null || (d.Mask & bit) == 0) return;
            foreach (var e in d.Effects) if (e.On == t) (r ?? (r = new List<Effect>(2))).Add(e);
        }

        // Whether a minion (its card, or what was granted to it) has an effect on this trigger: checked before any list is made.
        private bool Cares(ref Minion m, Trigger t)
        {
            ulong bit = 1UL << (int)t;
            var own = Cards[m.Card].Def;
            if (own != null && (own.Mask & bit) != 0) return true;
            if (m.G1 == 0) return false;
            return GrantedCares(m.G1, t, bit) || GrantedCares(m.G2, t, bit) || GrantedCares(m.G3, t, bit);
        }

        private bool GrantedCares(int g, Trigger t, ulong bit)
        {
            if (g == 0 || (g < 0 && t != Trigger.Deathrattle)) return false;
            var d = Cards[Math.Abs(g) - 1].Def;
            return d != null && (d.Mask & bit) != 0;
        }

        private bool SideCares(int side, Trigger t)
        {
            for (int i = 0; i < _n[side]; i++) if (!_b[side][i].Dead && Cares(ref _b[side][i], t)) return true;
            return false;
        }

        /// <summary>A fresh minion as its card is printed.</summary>
        public Minion FromCard(int card, int tier)
        {
            var c = Cards[card];
            return new Minion
            {
                Card = card, Attack = c.Attack, Health = c.Health, Tier = tier > 0 ? tier : c.Tier,
                Keywords = c.Keywords, Shields = (c.Keywords & _shieldBit) != 0 ? 1 : 0, Sd1 = c.Sd1, Sd2 = c.Sd2, MaxHealth = c.Health,
            };
        }

        /// <summary>A fresh minion of a card for a side: as printed, plus the side's "this game" bonuses for its types.</summary>
        public Minion FreshFor(int side, int card, int tier = 0)
        {
            var m = FromCard(card, tier);
            var p = _player[side];
            int[] gc;
            if (p.GameCount.TryGetValue(card, out gc)) { m.Attack += gc[0] * gc[1]; m.Health += gc[0] * gc[2]; m.MaxHealth = m.Health; }
            if (p.AnyAtk != 0 || p.AnyHp != 0) { m.Attack += p.AnyAtk; m.Health += p.AnyHp; m.EntryAtk += p.AnyAtk; m.EntryHp += p.AnyHp; m.MaxHealth = m.Health; }
            uint types = Cards[card].Types;
            if (types == 0) return m;
            for (int b = 0; b < 32; b++)
                if ((types & (1u << b)) != 0 && (p.TypeAtk[b] != 0 || p.TypeHp[b] != 0)) { m.Attack += p.TypeAtk[b]; m.Health += p.TypeHp[b]; m.EntryAtk += p.TypeAtk[b]; m.EntryHp += p.TypeHp[b]; }
            m.MaxHealth = m.Health;
            return m;
        }

        private void CountSummon(int side, int card) { int[] gc; if (_player[side].GameCount.TryGetValue(card, out gc)) gc[0]++; }

        /// <summary>Whether the side's count of this card's copies this game is known (rules.json gameCount).</summary>
        public bool HasGameCount(int side, int card) => _player[side].GameCount.ContainsKey(card);

        /// <summary>The Health a fresh copy of this card gets on top of its card's: the side's "this game" type bonuses
        /// and its gameCount.</summary>
        public int FreshHealthBonus(int side, int card)
        {
            var p = _player[side]; int hp = 0; int[] gc;
            if (p.GameCount.TryGetValue(card, out gc)) hp += gc[0] * gc[2];
            uint types = Cards[card].Types;
            for (int b = 0; b < 32; b++) if ((types & (1u << b)) != 0) hp += p.TypeHp[b];
            return hp;
        }

        /// <summary>A side's "this game" bonus for a type grows (its minions on the board get it from the buff itself, those in
        /// its hand here: "wherever they are". 1 Dec game 125 round 9: a Goldrinn's Blessing cast in the fight raised the
        /// Beast bonus of the hand cards with that of the board).</summary>
        public void AddAnyBonus(int side, int atk, int hp) { _player[side].AnyAtk += atk; _player[side].AnyHp += hp; BuffHandAll(side, 0, atk, hp); }

        public void AddTypeBonus(int side, uint typeBit, int atk, int hp)
        {
            for (int b = 0; b < 32; b++) if ((typeBit & (1u << b)) != 0) { _player[side].TypeAtk[b] += atk; _player[side].TypeHp[b] += hp; BuffHandAll(side, 1u << b, atk, hp); }
        }

        // ── changes effects make ────────────────────────────────────────────────────────────

        /// <summary>Its Health set to a value (also its max Health): "Set a minion's Health to 1".</summary>
        public void SetHealth(MinionRef r, int hp)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0 || hp <= 0) return;
            _b[r.Side][i].Health = _b[r.Side][i].MaxHealth = hp;
        }

        public void Buff(MinionRef r, int atk, int hp)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            int before = _b[r.Side][i].Attack;
            Trace?.Invoke("      buff " + Name(r.Side, i) + " " + (atk >= 0 ? "+" : "") + atk + "/" + (hp >= 0 ? "+" : "") + hp);
            _b[r.Side][i].Attack = Math.Max(0, before + atk);
            _b[r.Side][i].Health += hp;
            // Health given raises the full Health by as much, damaged or not (a minion at 5 of 10 given +10 is at 15 of 20).
            if (hp > 0) _b[r.Side][i].MaxHealth = Math.Max(_b[r.Side][i].MaxHealth + hp, _b[r.Side][i].Health);
            int gainedAtk = _b[r.Side][i].Attack - before;
            if (gainedAtk <= 0 && hp <= 0) return;
            var m = _b[r.Side][i];
            if (WatchesGainsFromHand) _gains.Add(new KeyValuePair<int, int>(r.Side, m.Card));
            if (Cares(ref m, Trigger.StatsGained))
                foreach (var e in Collect(m, Trigger.StatsGained))
                {
                    i = IndexOf(r.Side, r.Uid); if (i < 0) break;
                    Run(e, new EffectContext { Side = r.Side, Source = _b[r.Side][i], SourceAlive = true, GainedAtk = Math.Max(0, gainedAtk), GainedHp = Math.Max(0, hp) });
                }
            if (gainedAtk > 0 && SideCares(r.Side, Trigger.FriendlyGainsAttack)) Watch(r.Side, Trigger.FriendlyGainsAttack, r, -1, amount: gainedAtk);
            if (SideCares(r.Side, Trigger.FriendlyStatsGained)) Watch(r.Side, Trigger.FriendlyStatsGained, r, r.Uid, gainedAtk: Math.Max(0, gainedAtk), gainedHp: Math.Max(0, hp));
        }

        /// <summary>Makes a living minion golden in the fight: its base card's stats are added once (its buffs stay), up to
        /// the golden card's own when those are still higher; it gains the golden card's keywords. False when it can't be
        /// (already golden, no golden card, dead). Seen: a 7/10 Timewarped Recycler (2/7 card) became a golden 9/17 by Sr.
        /// Tomb Diver (4 Dec game 2443 round 9).</summary>
        public bool MakeGolden(MinionRef r)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0 || _b[r.Side][i].Dead) return false;
            var card = Cards[_b[r.Side][i].Card];
            if (card.Golden || card.GoldenTwin < 0) return false;
            var g = Cards[card.GoldenTwin];
            int addAtk = Math.Max(card.Attack, g.Attack - _b[r.Side][i].Attack);
            int addHp = Math.Max(card.Health, g.Health - _b[r.Side][i].MaxHealth);
            Trace?.Invoke("      golden " + Name(r.Side, i));
            _b[r.Side][i].Card = card.GoldenTwin;
            ulong gained = g.Keywords & ~_b[r.Side][i].Keywords;
            if (gained != 0) GiveKeyword(r, gained);
            Buff(r, addAtk, addHp);
            return true;
        }

        // Minions an effect keeps for later, by the uid of the minion that keeps them (Stitched Salvager).
        private readonly Dictionary<int, List<Minion>> _remembered = new Dictionary<int, List<Minion>>();

        /// <summary>Keeps an exact copy of a minion as it is now, for the minion with uid <paramref name="keeper"/>.</summary>
        public void Remember(int keeper, Minion m)
        {
            List<Minion> l;
            if (!_remembered.TryGetValue(keeper, out l)) _remembered[keeper] = l = new List<Minion>();
            l.Add(m);
        }

        public List<Minion> Remembered(int keeper) { List<Minion> l; return _remembered.TryGetValue(keeper, out l) ? l : null; }

        // Exact copies waiting for their side to have space (Rapid Reanimation: "Destroy it. Once you have space,
        // resummon an exact copy").
        private readonly List<Minion>[] _reanimate = { new List<Minion>(), new List<Minion>() };
        /// <summary>An exact copy of the minion kept for when its side has space, and the minion destroyed.</summary>
        public void Reanimate(MinionRef r)
        {
            var m = Get(r); if (!m.HasValue) return;
            var copy = m.Value; copy.Uid = 0; copy.Uses = 0; copy.AvengeCount = 0;
            _reanimate[r.Side].Add(copy);
            Destroy(r);
        }

        /// <summary>The keywords that count as Bonus Keywords (keywords.json "bonus").</summary>
        public ulong BonusKeywords => _bonusBits;

        /// <summary>A minion attacks a target now, out of turn (Jailbird Juggernaut's Golem): the usual attack, with its
        /// triggers. The attack that set it off goes on only if its target is still alive.</summary>
        /// <summary>The minions the side's hero power makes in this fight (action "summonMade").</summary>
        public List<int> Made(int side) => _input.Sides[side].Made;

        /// <summary>A minion attacks at once, out of turn, as many times as its keywords give; its side's attack order
        /// goes on from where it was (Lock and Load: a Crackling Cyclone attacked twice the moment it came in, before
        /// anyone's turn, 4 Dec game 3506 round 2; a Straight Shot did between two turns, round 7).</summary>
        public void AttackOutOfTurn(MinionRef attacker)
        {
            int i = IndexOf(attacker.Side, attacker.Uid);
            if (i < 0 || _b[attacker.Side][i].Dead) return;
            int ptr = _ptr[attacker.Side], last = _lastUid[attacker.Side];
            Turn(attacker.Side, i);
            _ptr[attacker.Side] = Math.Min(ptr, _n[attacker.Side]); _lastUid[attacker.Side] = last;
        }

        public void AttackNow(MinionRef attacker, MinionRef target)
        {
            int i = IndexOf(attacker.Side, attacker.Uid), t = IndexOf(target.Side, target.Uid);
            if (i < 0 || t < 0 || _b[attacker.Side][i].Dead || _b[target.Side][t].Dead) return;
            Attack(attacker.Side, i, target.Side, t);
        }

        /// <summary>A uid for a minion an effect is about to summon, so it can act on it afterwards.</summary>
        public int NewUid() => ++_uid;

        public void GiveKeyword(MinionRef r, ulong bit)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            ulong had = _b[r.Side][i].Keywords;
            _b[r.Side][i].Keywords |= bit;
            if ((bit & _shieldBit) != 0 && _b[r.Side][i].Shields == 0) _b[r.Side][i].Shields = 1;
            if ((bit & _bonusBits & ~had) != 0) Watch(r.Side, Trigger.FriendlyGainsBonusKeyword, r, -1);
        }

        /// <summary>Divine Shield; one that already has it takes <paramref name="more"/> more hits.</summary>
        public void AddShields(MinionRef r, int more)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            if (_b[r.Side][i].Has(_shieldBit)) _b[r.Side][i].Shields += more;
            else GiveKeyword(r, _shieldBit);
        }

        /// <summary>The newest copy of a card takes the stats of the strongest copy on the board (see Summon "copyBest").</summary>
        public void MatchBestCopy(int side, int card)
        {
            int best = -1, newest = -1;
            for (int i = 0; i < _n[side]; i++)
            {
                if (_b[side][i].Card != card || _b[side][i].Dead) continue;
                if (newest < 0 || _b[side][i].Uid > _b[side][newest].Uid) newest = i;
                if (best < 0 || _b[side][i].Attack > _b[side][best].Attack) best = i;
            }
            if (best < 0 || newest == best) return;
            _b[side][newest].Attack = _b[side][best].Attack; _b[side][newest].Health = _b[side][newest].MaxHealth = _b[side][best].MaxHealth;
        }

        /// <summary>Stats it just gained are its own "has +X/+Y for each ... this game (wherever this is)": its Reborn copy has them.</summary>
        public void Keep(MinionRef r, int atk, int hp)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            _b[r.Side][i].KeepAtk += atk; _b[r.Side][i].KeepHp += hp;
        }

        public void SetFullReborn(MinionRef r) { int i = IndexOf(r.Side, r.Uid); if (i >= 0) _b[r.Side][i].FullReborn = true; }

        /// <summary>An effect's source as it is now, for its script data: a living minion, a card in the hand, or one of the side's
        /// other cards (a hero power). Null when there is none.</summary>
        public Minion? ScriptOf(EffectContext c)
        {
            if (c.OtherPower > 0) return new Minion { Sd1 = _otherCount[c.Side][c.OtherPower - 1] };
            if (c.HandKey != 0) { int i = HandIndexOf(c.Side, c.HandKey); return i < 0 ? (Minion?)null : _hand[c.Side][i].M; }
            return c.SourceAlive ? Get(new MinionRef(c.Side, c.Source.Uid)) : null;
        }

        public void AddScript(EffectContext c, int n, int amount)
        {
            if (c.OtherPower > 0) { if (n == 1) _otherCount[c.Side][c.OtherPower - 1] += amount; return; }
            if (c.HandKey != 0)
            {
                int k = HandIndexOf(c.Side, c.HandKey); if (k < 0) return;
                var h = _hand[c.Side][k]; if (n == 1) h.M.Sd1 += amount; else if (n == 2) h.M.Sd2 += amount;
                _hand[c.Side][k] = h; return;
            }
            int i = IndexOf(c.Side, c.Source.Uid); if (i < 0) return;
            if (n == 1) _b[c.Side][i].Sd1 += amount; else if (n == 2) _b[c.Side][i].Sd2 += amount;
        }

        /// <summary>The minion becomes a copy of another (card, stats, keywords, what was granted); keeps its place.</summary>
        public void Transform(MinionRef self, MinionRef into)
        {
            int i = IndexOf(self.Side, self.Uid); var t = Get(into);
            if (i < 0 || !t.HasValue) return;
            var m = t.Value; m.Uid = self.Uid; m.Uses = 0; m.AvengeCount = 0; Meet(m.Card);
            _b[self.Side][i] = m;
        }

        /// <summary>Gives a minion another definition's effects (card table index); drOnly: only its Deathrattle.</summary>
        public void Grant(MinionRef r, int def, bool drOnly)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0 || def < 0) return;
            int code = drOnly ? -(def + 1) : def + 1; Meet(def);
            _b[r.Side][i].AddGrant(code);
        }

        /// <summary>A card was added to the side's hand (only watchers care).</summary>
        public void CardAdded(int side) => Watch(side, Trigger.CardAdded, default(MinionRef), -1);

        private readonly List<HandCard>[] _hand = { new List<HandCard>(), new List<HandCard>() };
        /// <summary>The side's hand now, left to right (actions may take cards out of it).</summary>
        public List<HandCard> Hand(int side) => _hand[side];
        /// <summary>A card into the side's hand: false when the hand is full (the card is lost).</summary>
        public bool AddToHand(int side, HandCard card)
        {
            if (_hand[side].Count >= Data.Rules.HandSize) return false;
            if (card.Key == 0) card.Key = ++_handKeys;
            Meet(card.M.Card);
            _hand[side].Add(card);
            return true;
        }

        /// <summary>The card discarded last, for what reacts to it ("gain its Bonus Keywords and stats", "get a copy of it").</summary>
        public HandCard Discarded { get; private set; }
        /// <summary>A hand card is discarded: its own "if you discard this" runs, then the side's "whenever you discard a card"
        /// (the Growing Ooze's gift landed before the next card left the hand, 10 Dec game 2382 round 11).</summary>
        public void Discard(int side, int key)
        {
            int at = HandIndexOf(side, key); if (at < 0) return;
            var h = _hand[side][at]; _hand[side].RemoveAt(at);
            Discarded = h;
            var def = h.Card >= 0 ? Cards[h.Card].Def : null;
            if (def != null && def.Has(Trigger.Discarded))
                foreach (var e in def.Effects)
                    if (e.On == Trigger.Discarded) Run(e, new EffectContext { Side = side, SourceAlive = false });
            Watch(side, Trigger.FriendlyDiscard, default(MinionRef), -1);
        }

        /// <summary>The place of that card in the side's hand now, -1 when it has left it.</summary>
        public int HandIndexOf(int side, int key) => _hand[side].FindIndex(h => h.Key == key);

        /// <summary>A minion in the side's hand gains stats; the hand keeps them, so what is picked by stats or summoned from
        /// it later in the fight has them. keep: see Keep.</summary>
        public void BuffHand(int side, int key, int atk, int hp, bool keep = false)
        {
            int i = HandIndexOf(side, key); if (i < 0 || !_hand[side][i].IsMinion) return;
            var h = _hand[side][i];
            Trace?.Invoke("      hand buff " + (side == 0 ? "us:" : "them:") + Cards[h.Card].Name + " " + h.Attack + "/" + h.Health + " +" + atk + "/+" + hp);
            if (keep) { h.M.KeepAtk += atk; h.M.KeepHp += hp; }
            h.M.Attack = Math.Max(0, h.M.Attack + atk); h.M.Health += hp; h.M.MaxHealth = Math.Max(h.M.MaxHealth + hp, h.M.Health);
            _hand[side][i] = h;
        }

        private void BuffHandAll(int side, uint types, int atk, int hp)
        {
            foreach (var h in _hand[side].ToArray()) if (h.IsMinion && (types == 0 || (Cards[h.Card].Types & types) != 0)) BuffHand(side, h.Key, atk, hp);
        }

        // Effects that watch from the hand (an effect's "in": "hand" or "anywhere"): run with the hand card as their source.
        // others: the minions that set the trigger off, by card; an effect runs once when one of them passes its filters.
        private void WatchHand(int side, Trigger t, List<int> others)
        {
            List<int> keys = null; ulong bit = 1UL << (int)t;
            foreach (var h in _hand[side]) if (h.IsMinion && Cards[h.Card].Def != null && (Cards[h.Card].Def.HandMask & bit) != 0) (keys ?? (keys = new List<int>())).Add(h.Key);
            if (keys == null) return;
            foreach (int key in keys)
            {
                int i = HandIndexOf(side, key); if (i < 0) continue;
                foreach (var e in Cards[_hand[side][i].Card].Def.HandEffects)
                {
                    i = HandIndexOf(side, key); if (i < 0) break;
                    if (e.On != t) continue;
                    var h = _hand[side][i];
                    if ((e.Types != 0 || e.CardFilter != null || e.Different)
                        && !others.Exists(o => o >= 0 && (e.Types == 0 || (Cards[o].Types & e.Types) != 0) && (e.CardFilter == null || IsCard(Cards[o].Id, e.CardFilter)) && (!e.Different || Cards[o].Id != Cards[h.Card].Id))) continue;
                    Run(e, new EffectContext { Side = side, Source = h.M, HandKey = key });
                }
            }
        }

        /// <summary>The key of the side's left-most hand card of that id, 0 when it holds none.</summary>
        public int HandKeyOf(int side, string cardId) { int i = _hand[side].FindIndex(h => h.Id == cardId); return i < 0 ? 0 : _hand[side][i].Key; }

        /// <summary>A fresh card for the side's hand: a minion with the side's "this game, wherever they are" bonuses.</summary>
        public HandCard HandCardOf(int side, int card) =>
            Cards[card].IsMinion ? new HandCard(Cards[card].Id, FreshFor(side, card)) : new HandCard(Cards[card].Id, card, Cards[card].Sd1);

        /// <summary>The side gets a plain copy of a card: the normal one, without enchantments.</summary>
        public bool GetPlainCopy(int side, int card) => GetCard(side, HandCardOf(side, Cards[card].PlainTwin >= 0 ? Cards[card].PlainTwin : card));

        /// <summary>The side gets a card: "whenever a card is added to your hand" follows, unless the hand was full.</summary>
        public bool GetCard(int side, HandCard h) { if (!AddToHand(side, h)) return false; CardAdded(side); return true; }

        /// <summary>The turns a hand card counts down (its script data 1) get fewer; at 0 it opens (Trigger.Opens).</summary>
        public void HandSooner(int side, int key, int turns)
        {
            int i = HandIndexOf(side, key); if (i < 0) return;
            var h = _hand[side][i]; h.M.Sd1 -= turns; _hand[side][i] = h;
            if (h.M.Sd1 > 0 || h.M.Card < 0 || Cards[h.M.Card].Def == null) return;
            foreach (var e in Cards[h.M.Card].Def.HandEffects) if (e.On == Trigger.Opens) Run(e, new EffectContext { Side = side, Source = h.M, HandKey = key });
        }

        /// <summary>A hand card turns into another in its place, which counts as a card got: a Lockbox that opened set Peggy
        /// Sturdybone off (6 Dec game 5817 round 8).</summary>
        public void HandBecomes(int side, int key, int card)
        {
            int i = HandIndexOf(side, key); if (i < 0) return;
            var h = HandCardOf(side, card); h.Key = key; _hand[side][i] = h; Meet(h.M.Card);
            CardAdded(side);
        }

        private bool WatchesGainsFromHand => (_handMask & (1UL << (int)Trigger.FriendlyStatsGained)) != 0;
        /// <summary>One giving of stats is over: a buff on several minions at once is one event for a card in the hand (14 Dec
        /// game 2827 round 9: Timewarped Mrrrglr's stats for two Murlocs set the Timewarped Astrogill in the hand off once).
        /// Stats given to minions in the hand are none (there, Very Hungry Winterfinner's and Murcules's buffs didn't).</summary>
        public void GainsDone()
        {
            if (_gains.Count == 0) return;
            var g = _gains; _gains = new List<KeyValuePair<int, int>>();
            for (int s = 0; s < 2; s++) if (g.Exists(x => x.Key == s)) WatchHand(s, Trigger.FriendlyStatsGained, g.Where(x => x.Key == s).Select(x => x.Value).ToList());
        }

        private int _handKeys, _startKeys;      // the last key given out; the last of the starting hands
        private readonly Dictionary<int, List<int>> _links = new Dictionary<int, List<int>>();
        /// <summary>A card got from a pool into the hand, linked to the minion that got it ("Get a random Undead.
        /// Deathrattle: Summon it from your hand": Deathly Striker).</summary>
        public bool GetLinked(int side, int card, int sourceUid)
        {
            var h = new HandCard(Cards[card].Id, FreshFor(side, card)) { Key = ++_handKeys };
            if (!AddToHand(side, h)) return false;
            List<int> l; if (!_links.TryGetValue(sourceUid, out l)) _links[sourceUid] = l = new List<int>();
            l.Add(h.Key);
            return true;
        }
        /// <summary>The cards linked to that minion that are in the side's hand, to be summoned "for this combat only": every one it
        /// got in the fight (up to four in the recorded ones), as copies. The cards stay in the hand, and one summoned once
        /// isn't again: 11 Dec game 634 round 8, a Monstrous Macaw set a Striker's Deathrattle off and its own death later
        /// summoned nothing, with the card in the hand and room on the board.</summary>
        public List<HandCard> SummonLinked(int side, int sourceUid)
        {
            var r = new List<HandCard>(); List<int> l;
            if (!_links.TryGetValue(sourceUid, out l)) return r;
            foreach (int key in l) { int i = _hand[side].FindIndex(h => h.Key == key); if (i < 0 || _hand[side][i].Summoned) continue; var card = _hand[side][i]; card.Summoned = true; _hand[side][i] = card; r.Add(card); }
            return r;
        }

        /// <summary>A minion summoned from the hand for this combat: a copy of the hand card with its stats, keywords and every
        /// enchantment (14 Dec game 2827 round 9: Diremuck Forager's and Flighty Scout's copies of a golden Scout came in with
        /// copies of its five enchantments).</summary>
        public Minion FromHand(int side, HandCard h)
        {
            var m = h.M;
            m.Health = m.MaxHealth = Math.Max(1, m.Health);
            return m;
        }
        /// <summary>The side cast a Tavern spell.</summary>
        public void TavernSpellCast(int side) => Watch(side, Trigger.CastsTavernSpell, default(MinionRef), -1);

        /// <summary>A Blood Gem was played on the minion.</summary>
        public void GemPlayed(MinionRef r)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            var m = _b[r.Side][i];
            if (Cares(ref m, Trigger.GemPlayed))
                foreach (var e in Collect(m, Trigger.GemPlayed))
                {
                    i = IndexOf(r.Side, r.Uid); if (i < 0) break;
                    Run(e, new EffectContext { Side = r.Side, Source = _b[r.Side][i], SourceAlive = true });
                }
            Watch(r.Side, Trigger.FriendlyGemPlayed, r, -1);
            GainsDone();       // each gem is a spell of its own (assumed: no Astrogill was in a hand while gems were played)
        }

        /// <summary>The side's first minions of a type (0 = any) that died this combat, Deities left out.</summary>
        public List<Minion> DiedThisCombat(int side, uint types, int count)
        {
            var r = new List<Minion>();
            foreach (var d in _died[side])
            {
                if (r.Count >= count) break;
                if (d.Card == _player[side].DeityCard || Cards[d.Card].IsDeity) continue;
                if (types != 0 && (Cards[d.Card].Types & types) == 0) continue;
                r.Add(d);
            }
            return r;
        }

        public void GiveRandomBonusKeyword(MinionRef r)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            int n = 0; foreach (var b in _bonusList) if ((_b[r.Side][i].Keywords & b) == 0) n++;
            if (n == 0) return;
            int pick = _rng.Next(n);
            foreach (var b in _bonusList) if ((_b[r.Side][i].Keywords & b) == 0 && pick-- == 0) { GiveKeyword(r, b); return; }
        }

        public void RemoveBonusKeywords(MinionRef r) => RemoveKeywords(r, _bonusBits);

        public void RemoveKeywords(MinionRef r, ulong bits)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            _b[r.Side][i].Keywords &= ~bits;
            if ((bits & _shieldBit) != 0) _b[r.Side][i].Shields = 0;
        }

        public void BuffDeity(int side, int atk, int hp)
        {
            var p = _player[side];
            if (p.DeityCard < 0) return;
            p.DeityAtk += atk; p.DeityHp += hp;
            for (int i = 0; i < _n[side]; i++) if (_b[side][i].Card == p.DeityCard && !_b[side][i].Dead) { _b[side][i].Attack += atk; _b[side][i].Health += hp; }
        }

        public void Destroy(MinionRef r) { int i = IndexOf(r.Side, r.Uid); if (i >= 0) _b[r.Side][i].Destroyed = true; }

        /// <summary>Damage from an effect (not an attack); the source is its killer, and its Poisonous counts.</summary>
        public void EffectDamage(EffectContext c, MinionRef r, int amount)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0 || amount <= 0) return;
            int si = c.SourceAlive ? IndexOf(c.Side, c.Source.Uid) : -1;
            int dealt = Hit(r.Side, i, new Damage { Amount = amount, Defending = false, SourceSide = c.Side, SourceIndex = si }, c.Source.Uid);
            if (si >= 0) foreach (var rule in _kw.Dealing) if (_b[c.Side][si].Has(rule.Bit)) rule.AfterDealing(this, c.Side, si, r.Side, i, dealt);
            Flush();
        }

        // Runs what a hit left waiting: "whenever this takes damage", shields lost and what they stopped.
        private void Flush()
        {
            while (_pending.Count > 0)
            {
                var list = _pending; _pending = new List<Pending>(8);
                foreach (var ev in list)
                {
                    var r = new MinionRef(ev.Side, ev.Uid);
                    if (ev.Kind == PendingDamage)
                    {
                        if (ev.SourceUid != 0 && ev.SourceSide != ev.Side) { DamageSecrets(ev); DamageDealt(ev); }
                        int i = IndexOf(ev.Side, ev.Uid); if (i < 0) continue;
                        var m = _b[ev.Side][i];
                        if (!Cares(ref m, Trigger.TakesDamage)) continue;
                        foreach (var e in Collect(m, Trigger.TakesDamage))
                        {
                            i = IndexOf(ev.Side, ev.Uid); if (i < 0) break;
                            Run(e, new EffectContext { Side = ev.Side, Source = _b[ev.Side][i], SourceAlive = true, Amount = ev.Amount });
                        }
                    }
                    else
                    {
                        Watch(ev.Side, Trigger.FriendlyLosesShield, r, -1);
                        Watch(ev.Side, Trigger.ShieldPrevents, r, -1, amount: ev.Amount);
                    }
                }
            }
        }

        /// <summary>Puts a minion on a side at <paramref name="pos"/>; false when the board is full.</summary>
        public bool Summon(int side, int pos, Minion m) => Summon(side, pos, m, false);

        // leftOfCursor: a summon into the place of a dead minion that stood left of the cursor (its Deathrattle runs, and a
        // Deity wakes, while it still holds that place), so the cursor moves right past it whatever the index.
        private bool Summon(int side, int pos, Minion m, bool leftOfCursor)
        {
            var b = _b[side]; int n = _n[side];
            if (n >= b.Length) return false;
            if (pos < 0) pos = 0; if (pos > n) pos = n;
            Array.Copy(b, pos, b, pos + 1, n - pos);
            if (m.Uid == 0) m.Uid = ++_uid;
            b[pos] = m; _n[side] = n + 1; Meet(m.Card);
            if (_n[side] == b.Length) _filled[side] = true;
            if (pos < _ptr[side] || leftOfCursor) _ptr[side]++;
            Trace?.Invoke("  summon " + Name(side, pos) + " at " + pos);
            SummonHook?.Invoke(side, pos);
            // Its side's "this game" type bonus reaches a fresh minion as it comes in, and counts as stats it gained: a
            // Reborn Timewarped Sergeant (8/5, +1 Attack from the Undead bonus) improved its Deathrattle once more
            // (+6 Health, not +3: 4 Dec game 2443 round 11). Only the minion's own "after this gains" is run.
            if (b[pos].EntryAtk != 0 || b[pos].EntryHp != 0)
            {
                int ga = Math.Max(0, b[pos].EntryAtk), gh = Math.Max(0, b[pos].EntryHp), uid = b[pos].Uid;
                b[pos].EntryAtk = b[pos].EntryHp = 0;
                var fresh = b[pos];
                if ((ga > 0 || gh > 0) && Cares(ref fresh, Trigger.StatsGained))
                    foreach (var e in Collect(fresh, Trigger.StatsGained))
                    {
                        int at = IndexOf(side, uid); if (at < 0) break;
                        Run(e, new EffectContext { Side = side, Source = _b[side][at], SourceAlive = true, GainedAtk = ga, GainedHp = gh });
                    }
            }
            return true;
        }

        /// <summary>A summon no effect makes (Reborn, a Deity waking) that still counts as one: fires the side's
        /// "summoned" watchers. Read from the 3 Dec logs: Erupting Eyestalk grew on both.</summary>
        public bool SummonCounted(int side, int pos, Minion m, bool leftOfCursor = false, bool reborn = false)
        {
            if (m.Uid == 0) m.Uid = ++_uid;   // a struct: Summon's own copy would get the uid, and the watchers need it
            // A Reborn copy that finds the board full is an excess summon (game 2443 of 4 Dec round 10: a Reborn
            // Warghoul and Ossifier each gave Saronite Colossus one more trigger after their Deathrattles filled the board).
            if (!Summon(side, pos, m, leftOfCursor))
            {
                if (reborn) Trace?.Invoke("      excess " + (side == 0 ? "us:" : "them:") + Cards[m.Card].Name + " (Reborn)");
                if (reborn) Watch(side, Trigger.ExcessSummon, new MinionRef(side, m.Uid), -1, otherTypes: Cards[m.Card].Types, otherCard: m.Card);
                return false;
            }
            CountSummon(side, m.Card);
            Watch(side, Trigger.Summoned, new MinionRef(side, m.Uid), m.Uid);
            if (reborn) Watch(side, Trigger.FriendlyReborn, new MinionRef(side, m.Uid), m.Uid);
            Settle();
            return true;
        }

        /// <summary>A summon by an effect: in the dead source's place, else to the right of the source (after what
        /// it already summoned). Fires the side's "summoned" and "excess summon" watchers.</summary>
        public bool SummonFor(EffectContext c, Minion m)
        {
            int pos;
            if (c.Slot >= 0) pos = c.Slot;
            else
            {
                int i = c.SourceAlive ? IndexOf(c.Side, c.Source.Uid) : -1;
                pos = i < 0 ? _n[c.Side] : i + 1 + c.Placed;
            }
            if (m.Uid == 0) m.Uid = ++_uid;
            if (m.MaxHealth < m.Health) m.MaxHealth = m.Health;
            // A living source's summon that lands right on the cursor goes in before it: the minion the cursor was on still
            // attacks next (a Prototype Builder's Automaton took the place of the Flighty Scout that had just died
            // attacking, and the next Scout attacked, not the Automaton: 5 Dec game 4133 round 6). What a dead minion's own
            // Deathrattle puts in its place, its Reborn copy and a woken Deity do attack next.
            if (!Summon(c.Side, pos, m, c.Slot >= 0 ? c.SlotLeftOfCursor : pos == _ptr[c.Side])) { Trace?.Invoke("      excess " + (c.Side == 0 ? "us:" : "them:") + Cards[m.Card].Name); Watch(c.Side, Trigger.ExcessSummon, new MinionRef(c.Side, m.Uid), -1, otherTypes: Cards[m.Card].Types, otherCard: m.Card); return false; }
            if (c.Slot >= 0) c.Slot++; else c.Placed++;
            CountSummon(c.Side, m.Card);
            Watch(c.Side, Trigger.Summoned, new MinionRef(c.Side, m.Uid), m.Uid);
            return true;
        }

        /// <summary>Runs a living minion's Deathrattles now ("trigger your left-most Deathrattle"); summons go to its right.</summary>
        public void TriggerDeathrattles(MinionRef r)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            var m = _b[r.Side][i];
            // A Deathrattle made to trigger counts for Titus-type auras like one that fires on death (assumed).
            var c = new EffectContext { Side = r.Side, Source = m, SourceAlive = true, Times = DeathrattleRuns(r.Side) };
            int ran = 0;
            foreach (var e in Collect(m, Trigger.Deathrattle)) { Run(e, c); ran++; }
            if (ran > 0 || m.DeathrattleTag) for (int k = 0; k < c.Times; k++) Watch(r.Side, Trigger.DeathrattleTriggered, r, -1);
        }

        // ── running effects ─────────────────────────────────────────────────────────────────

        private void Run(Effect e, EffectContext c)
        {
            if (_depth >= 64) return;
            if (e.Condition == "gainedAttack" && c.GainedAtk <= 0) return;
            if (e.Condition == "otherGolden")
            {
                bool any = false;
                for (int i = 0; i < _n[c.Side]; i++) if (_b[c.Side][i].Uid != c.Source.Uid && !_b[c.Side][i].Dead && Cards[_b[c.Side][i].Card].Golden) { any = true; break; }
                if (!any) return;
            }
            if (e.Limit != null && c.SourceAlive)
            {
                int i = IndexOf(c.Side, c.Source.Uid);
                if (i < 0 || _b[c.Side][i].Uses >= e.Limit.Eval(this, c.Side, ref _b[c.Side][i], c)) return;
                _b[c.Side][i].Uses++;
            }
            if (e.Nth > 0)
            {
                int i = c.SourceAlive ? IndexOf(c.Side, c.Source.Uid) : -1;
                if (i < 0 || ++_b[c.Side][i].Uses != e.Nth) return;
            }
            _depth++;
            var outer = _gains;
            if (WatchesGainsFromHand) _gains = new List<KeyValuePair<int, int>>();      // an effect set off by a buff is its own event
            int times = e.Times.Eval(this, c.Side, ref c.Source, c) * Math.Max(1, c.Times);
            for (int t = 0; t < times; t++)
                foreach (var a in e.Actions)
                {
                    if (c.SourceAlive) { var now = Get(new MinionRef(c.Side, c.Source.Uid)); if (now.HasValue) c.Source = now.Value; }
                    a.Run(this, c);
                    GainsDone();
                }
            _gains = outer;
            _depth--;
            Settle();
        }

        /// <summary>Missions that wait for a state (Trigger.Settled), once nothing is resolving any more. Read from logs:
        /// - Scarlet Survivor taken past 6 Attack by a Bonker's gems got its Divine Shield after that attack's damage and before
        ///   its deaths; taken there by another effect, right after that effect and before the next one waiting;
        /// - Patron Gatherer's Mission was met as the second Skeleton of a Harmless Bonehead took the last place, and its buff
        ///   ran when that Deathrattle was over, for all seven minions (1 Dec, a Bonehead destroyed in the shop).
        /// A minion the attack has killed still counts (a Treasure Parrot's Mission ended with the hit it died from, 14 Dec
        /// game 2827 round 7).</summary>
        private void Settle()
        {
            if (!_anySettled || _settling || _depth > 0 || _attacking > 0) return;
            _settling = true;
            bool ran = true;
            for (int round = 0; ran && round < 8; round++)      // a Mission's buff can meet another's state
            {
                ran = false;
                bool full0 = _filled[0], full1 = _filled[1];
                _filled[0] = _filled[1] = false;
                for (int s = 0; s < 2; s++)
                {
                    bool full = s == 0 ? full0 : full1;
                    var uids = new List<int>();
                    for (int i = 0; i < _n[s]; i++) if (Cares(ref _b[s][i], Trigger.Settled)) uids.Add(_b[s][i].Uid);
                    foreach (int uid in uids)
                    {
                        int i = IndexOf(s, uid); if (i < 0) continue;
                        foreach (var e in Collect(_b[s][i], Trigger.Settled))
                        {
                            i = IndexOf(s, uid); if (i < 0) break;
                            if (e.Condition == "boardFull" && !full) continue;
                            if (_b[s][i].Attack < e.MinAttack) continue;
                            int sd1 = _b[s][i].Sd1, sd2 = _b[s][i].Sd2;
                            Run(e, new EffectContext { Side = s, Source = _b[s][i], SourceAlive = true });
                            i = IndexOf(s, uid);
                            ran |= i >= 0 && (_b[s][i].Sd1 != sd1 || _b[s][i].Sd2 != sd2);
                        }
                    }
                }
            }
            _settling = false;
        }

        private void Fire(int side, int index, Trigger t, EffectContext c)
        {
            var m = _b[side][index];
            if (!Cares(ref m, t)) return;
            foreach (var e in Collect(m, t)) Run(e, c);
        }

        /// <summary>The living minions of a side that watch for <paramref name="t"/> (a summon, an attack, a death).</summary>
        private void Watch(int side, Trigger t, MinionRef other, int exceptUid, bool otherHasRally = false, bool otherHasDeathrattle = false,
            uint otherTypes = 0, int amount = 0, int otherCard = -1, int gainedAtk = 0, int gainedHp = 0, int otherAtk = 0, int otherMaxHp = 0, int victimCard = -1)
        {
            if (((_handMask | _standingMask[side]) & (1UL << (int)t)) != 0) WatchOffBoard(side, t, other, otherCard, victimCard);
            if (!SideCares(side, t)) return;
            ulong otherKeywords = 0;
            if (other.Uid != 0)
            {
                var o = Get(other);
                if (o.HasValue) { if (otherTypes == 0) otherTypes = Cards[o.Value.Card].Types; if (otherCard < 0) otherCard = o.Value.Card; otherKeywords = o.Value.Keywords; }
            }
            List<int> uids = null;
            for (int i = 0; i < _n[side]; i++)
                if (!_b[side][i].Dead && _b[side][i].Uid != exceptUid && Cares(ref _b[side][i], t))
                    (uids ?? (uids = new List<int>())).Add(_b[side][i].Uid);
            if (uids == null) return;
            foreach (int uid in uids)
            {
                int i = IndexOf(side, uid); if (i < 0) continue;
                foreach (var e in Collect(_b[side][i], t))
                {
                    if (e.Types != 0 && (otherTypes & e.Types) == 0) continue;
                    if (e.NeedsRally && !otherHasRally) continue;
                    if (e.NeedsDeathrattle && !otherHasDeathrattle) continue;
                    if (e.Other && uid == other.Uid) continue;
                    if (e.Self && uid != other.Uid) continue;
                    if (e.CardFilter != null && (otherCard < 0 || !IsCard(Cards[otherCard].Id, e.CardFilter))) continue;
                    if (e.KeywordFilter != 0 && (otherKeywords & e.KeywordFilter) == 0) continue;
                    i = IndexOf(side, uid); if (i < 0) break;
                    Run(e, new EffectContext { Side = side, Source = _b[side][i], SourceAlive = true, Other = other, Amount = amount, OtherCard = otherCard, GainedAtk = gainedAtk, GainedHp = gainedHp, OtherAtk = otherAtk, OtherMaxHp = otherMaxHp, VictimCard = victimCard });
                }
            }
        }

        // What watches a trigger without being on the board: the side's hero power and the like, then its hand. (A method of its
        // own: Watch is called all the time and mostly has nothing to do.)
        private void WatchOffBoard(int side, Trigger t, MinionRef other, int otherCard, int victimCard)
        {
            if (otherCard < 0) { int i = IndexOf(other.Side, other.Uid); if (i >= 0) otherCard = _b[other.Side][i].Card; }
            if ((_standingMask[side] & (1UL << (int)t)) != 0) WatchOthers(side, t, other, otherCard, victimCard);
            if ((_handMask & (1UL << (int)t)) != 0 && t != Trigger.FriendlyStatsGained) WatchHand(side, t, new List<int> { otherCard });
        }

        // A side's other cards that act every time (a hero power: "After 9 friendly minions die"), on the triggers minions watch.
        // They have no minion: the source only holds their count.
        private void WatchOthers(int side, Trigger t, MinionRef other, int otherCard, int victimCard)
        {
            var others = _input.Sides[side].Others;
            for (int k = 0; k < others.Count; k++)
            {
                var def = Cards[others[k]].Def;
                if (def == null || !def.Standing || !def.Has(t)) continue;
                foreach (var e in def.Effects)
                {
                    if (e.On != t || (e.Types != 0 && (otherCard < 0 || (Cards[otherCard].Types & e.Types) == 0))) continue;
                    if (e.CardFilter != null && (otherCard < 0 || !IsCard(Cards[otherCard].Id, e.CardFilter))) continue;
                    Run(e, new EffectContext { Side = side, SourceAlive = false, OtherPower = k + 1, Other = other, OtherCard = otherCard, VictimCard = victimCard });
                }
            }
        }

        /// <summary>The card, or one of its skins ("TB_BaconShop_HP_033t_SKIN_D" is an Amalgam).</summary>
        private static bool IsCard(string id, string card) =>
            id == card || (id.StartsWith(card, StringComparison.Ordinal) && string.CompareOrdinal(id, card.Length, "_SKIN_", 0, 6) == 0);

        private int DeathrattleRuns(int side) => Runs(side, Aura.DeathrattleExtra);

        // 1 + what the side's living auras of that kind add (Titus for Deathrattles, Brann for Battlecries).
        private int Runs(int side, Aura kind)
        {
            int runs = 1;
            for (int i = 0; i < _n[side]; i++)
            {
                if (_b[side][i].Dead) continue;
                for (int k = 0; k < 4; k++)
                {
                    var def = DefOf(ref _b[side][i], k); if (def == null) continue;
                    int n = k == 0 ? 1 : GrantCount(ref _b[side][i], k);
                    foreach (var a in def.Auras) if (a.Kind == kind) runs += n * a.Amount.Eval(this, side, ref _b[side][i]);
                }
            }
            return runs;
        }

        // Brann's "Your Battlecries trigger twice" (golden: three times): its amount is the number of runs, and Branns
        // don't add up, the most wins (Hearthstone's rule; not yet seen in a Battlegrounds log).
        private int BattlecryRuns(int side)
        {
            int runs = 1;
            for (int i = 0; i < _n[side]; i++)
            {
                if (_b[side][i].Dead) continue;
                for (int k = 0; k < 4; k++)
                {
                    var def = DefOf(ref _b[side][i], k); if (def == null) continue;
                    foreach (var a in def.Auras) if (a.Kind == Aura.BattlecryExtra) runs = Math.Max(runs, a.Amount.Eval(this, side, ref _b[side][i]));
                }
            }
            return runs;
        }

        /// <summary>The number of different Bonus Keywords on the side's living minions.</summary>
        public int BonusKinds(int side)
        {
            ulong all = 0;
            for (int i = 0; i < _n[side]; i++) if (!_b[side][i].Dead) all |= _b[side][i].Keywords & _bonusBits;
            int n = 0; while (all != 0) { all &= all - 1; n++; }
            return n;
        }

        /// <summary>The minion's Battlecry runs now, as often as the side's Brann-type auras say (assumed: Brann
        /// counts for a Battlecry triggered in a fight as it does when the minion is played).</summary>
        public void TriggerBattlecry(MinionRef r)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            var m = _b[r.Side][i];
            var c = new EffectContext { Side = r.Side, Source = m, SourceAlive = true, Times = BattlecryRuns(r.Side) };
            foreach (var e in Collect(m, Trigger.Battlecry)) Run(e, c);
            if (Cards[m.Card].HasBattlecry) for (int k = 0; k < c.Times; k++) Watch(r.Side, Trigger.BattlecryTriggered, r, -1);
        }

        private bool HasAura(int side, int index, Aura kind)
        {
            for (int k = 0; k < 4; k++)
            {
                var def = DefOf(ref _b[side][index], k); if (def == null) continue;
                foreach (var a in def.Auras) if (a.Kind == kind) return true;
            }
            return false;
        }

        // A minion's definitions: 0 = its card's own, 1-3 = those granted to it (a copied Deathrattle brings no auras).
        private CardDef DefOf(ref Minion m, int k)
        {
            if (k == 0) return Cards[m.Card].Def;
            int g = k == 1 ? m.G1 : k == 2 ? m.G2 : m.G3;
            return g > 0 ? Cards[g - 1].Def : null;
        }
        private static int GrantCount(ref Minion m, int k) => Math.Max(1, (int)(k == 1 ? m.N1 : k == 2 ? m.N2 : m.N3));

        // Eclipsion Illidari: the side's first N attacks (N from its living minions' auras) are Immune while Attacking.
        private bool FirstAttackImmune(int side) => _sideAttacks[side] < Runs(side, Aura.FirstAttacksImmune) - 1;

        // ── the fight ───────────────────────────────────────────────────────────────────────

        /// <summary>Sets the boards up as the fight starts, without playing it (tests of targeting).</summary>
        public void Reset()
        {
            for (int s = 0; s < 2; s++)
            {
                _n[s] = Math.Min(_start[s].Length, _b[s].Length);
                Array.Copy(_start[s], _b[s], _n[s]);
                _player[s] = _input.Sides[s].Player.Copy();
                for (int i = 0; i < _otherCount[s].Length; i++) _otherCount[s][i] = i < _input.Sides[s].OtherCounts.Count ? _input.Sides[s].OtherCounts[i] : 0;
            }
            _lastUid[0] = _lastUid[1] = 0; _ptr[0] = _ptr[1] = 0;
            for (int s = 0; s < 2; s++) { _hand[s].Clear(); if (_startHand[s].Length > 0) _hand[s].AddRange(_startHand[s]); }
            _links.Clear(); _handKeys = _startKeys; _gains.Clear();
            _filled[0] = _filled[1] = false; _attacking = 0; _settling = false;
            _uid = 0; _attacksMade = 0; _sideAttacks[0] = _sideAttacks[1] = 0; _pendingHp.Clear(); _othersSpaceDone[0].Clear(); _othersSpaceDone[1].Clear(); _othersUsed[0].Clear(); _othersUsed[1].Clear(); _depth = 0; _died[0].Clear(); _died[1].Clear(); _pending.Clear(); _remembered.Clear();
            _reanimate[0].Clear(); _reanimate[1].Clear();
            for (int s = 0; s < 2; s++) for (int i = 0; i < _n[s]; i++) _b[s][i].Uid = ++_uid;
        }

        public FightOutcome Run()
        {
            Reset();
            var outcome = new FightOutcome();
            StartOfCombat();
            int side = _n[0] > _n[1] ? 0 : _n[1] > _n[0] ? 1 : _rng.Next(2);
            int attacks = 0;
            while (_n[0] > 0 && _n[1] > 0)
            {
                if (++attacks > Data.Rules.MaxAttacks) { outcome.Stopped = true; break; }
                int a = NextAttacker(side);
                if (a < 0)
                {
                    if (NextAttacker(1 - side) < 0) break;      // neither side can attack: a tie
                    side = 1 - side;
                    continue;
                }
                Turn(side, a);
                side = 1 - side;
            }
            AttacksLastRun = _attacksMade;
            outcome.Attacks = _attacksMade;

            if (_n[0] > 0 && _n[1] == 0) { outcome.Result = 1; outcome.Damage = HeroDamage(0); }
            else if (_n[1] > 0 && _n[0] == 0) { outcome.Result = -1; outcome.Damage = HeroDamage(1); }
            return outcome;
        }

        // Start of Combat: the sides in random order (recorded fights show both orders), each left to right.
        private void StartOfCombat()
        {
            Settle();       // a state met before the fight is no news in it (a reported board doesn't say the Mission is done)
            _startOfCombat = true;
            int first = _rng.Next(2);
            // Hero powers, waiting spells, trinkets: before the minions (assumed), with no source minion.
            for (int k = 0; k < 2; k++)
            {
                int s = k == 0 ? first : 1 - first;
                foreach (int card in _input.Sides[s].Others)
                {
                    var def = Cards[card].Def;
                    if (def == null) continue;
                    foreach (var e in def.Effects)
                        if (e.On == Trigger.StartOfCombat) { Run(e, new EffectContext { Side = s, SourceAlive = false }); ResolveDeaths(s); }
                }
            }
            // Hand cards' "Start of Combat: If this minion is in your hand" (Flighty Scout): after the Deity and hero
            // powers, before the minions (Power logs of 8-9 Nov and 3 Dec, 30 fights).
            for (int k = 0; k < 2; k++)
            {
                int s = k == 0 ? first : 1 - first;
                for (int h = 0; h < _hand[s].Count; h++)
                {
                    int card = _hand[s][h].Card, key = _hand[s][h].Key;
                    var def = card >= 0 ? Cards[card].Def : null;
                    if (def == null || !def.Has(Trigger.StartOfCombatInHand)) continue;
                    foreach (var e in def.Effects)
                        if (e.On == Trigger.StartOfCombatInHand) { Run(e, new EffectContext { Side = s, SourceAlive = false, HandKey = key }); ResolveDeaths(s); }
                }
            }
            for (int k = 0; k < 2; k++)
            {
                int s = k == 0 ? first : 1 - first;
                var uids = new List<int>();
                for (int i = 0; i < _n[s]; i++) uids.Add(_b[s][i].Uid);
                foreach (int uid in uids)
                {
                    int i = IndexOf(s, uid);
                    if (i < 0 || _b[s][i].Dead) continue;
                    if (!Cares(ref _b[s][i], Trigger.StartOfCombat)) continue;      // its card's or a granted one (a Dark Gift)
                    Fire(s, i, Trigger.StartOfCombat, new EffectContext { Side = s, Source = _b[s][i], SourceAlive = true });
                    ResolveDeaths(s);
                }
            }
            _startOfCombat = false;
            Space();
        }

        // "Once you have space each combat": each such effect runs the first time its side has room (limit 1 by default),
        // only once every Start of Combat effect has resolved (a recent patch's notes; 14 Dec game 2827 round 9: Diremuck
        // Forager summoned after both Flighty Scouts, Timewarped Mrrrglr and the in-hand Astrogill had acted).
        private void Space()
        {
            // Reanimated copies first, at the right end (assumed: the log doesn't show where they come back).
            for (int s = 0; s < 2 && !_startOfCombat; s++)
                while (_reanimate[s].Count > 0 && _n[s] < _b[s].Length)
                {
                    var m = _reanimate[s][0]; _reanimate[s].RemoveAt(0);
                    SummonCounted(s, _n[s], m);
                }
            // A Deity whose count finished on a full board wakes now, at the right end (game 1687 of 3 Dec round 10: the
            // count reached 0 as Underrot Infestor's Tentacles filled the board; C'Thun came in last when one died).
            for (int s = 0; s < 2; s++)
            {
                var p = _player[s];
                if (!p.DeityWaiting || _n[s] >= _b[s].Length) continue;
                p.DeityWaiting = false;
                var god = FromCard(p.DeityCard, 0); god.Attack = p.DeityAtk; god.Health = god.MaxHealth = p.DeityHp; god.Uid = ++_uid;
                if (!SummonCounted(s, _n[s], god)) continue;
                int gi = IndexOf(s, god.Uid);
                if (gi >= 0) Fire(s, gi, Trigger.Awakens, new EffectContext { Side = s, Source = _b[s][gi], SourceAlive = true });
            }
            if (_startOfCombat) return;
            // Hero powers' "once you have space each combat" (no source minion): once each, before the minions' (assumed).
            for (int s = 0; s < 2; s++)
                foreach (int card in _input.Sides[s].Others)
                {
                    var def = Cards[card].Def;
                    if (_n[s] >= _b[s].Length || def == null || !def.Has(Trigger.SpaceEachCombat) || _othersSpaceDone[s].Contains(card)) continue;
                    _othersSpaceDone[s].Add(card);
                    foreach (var e in def.Effects) if (e.On == Trigger.SpaceEachCombat) Run(e, new EffectContext { Side = s, SourceAlive = false });
                }
            for (int s = 0; s < 2; s++)
            {
                if (_n[s] >= _b[s].Length || !SideCares(s, Trigger.SpaceEachCombat)) continue;
                var uids = new List<int>();
                for (int i = 0; i < _n[s]; i++) if (!_b[s][i].Dead && Cares(ref _b[s][i], Trigger.SpaceEachCombat)) uids.Add(_b[s][i].Uid);
                foreach (int uid in uids)
                {
                    if (_n[s] >= _b[s].Length) break;
                    int i = IndexOf(s, uid); if (i < 0) continue;
                    foreach (var e in Collect(_b[s][i], Trigger.SpaceEachCombat))
                    {
                        // One summon per free place: what is left of its limit waits for the next one (a golden Diremuck
                        // Forager's counter went from 2 to 1 as one place was free, 5 Dec game 4133 round 12), and a run that
                        // brought nothing in (no Murloc in the hand yet) is not used up.
                        int before;
                        do
                        {
                            i = IndexOf(s, uid); if (i < 0 || _n[s] >= _b[s].Length) break;
                            before = _n[s]; int uses = _b[s][i].Uses;
                            Run(e, new EffectContext { Side = s, Source = _b[s][i], SourceAlive = true });
                            i = IndexOf(s, uid);
                            if (i >= 0 && _n[s] <= before) _b[s][i].Uses = uses;
                        }
                        while (_n[s] > before);
                    }
                }
            }
        }

        // The winner's tavern tier plus its surviving minions' tiers, up to the cap.
        private int HeroDamage(int winner)
        {
            int d = _input.Sides[winner].HeroTier;
            for (int i = 0; i < _n[winner]; i++) d += _b[winner][i].Tier;
            return _input.DamageCap > 0 ? Math.Min(d, _input.DamageCap) : d;
        }

        // The attack cursor, a place on each side's board, read from 88 recorded 37.2 fights with --sim-guide
        // (2026-12-04; the "already attacked" flags it replaces followed 42 of 86 fights exactly, this 46):
        // - it stays on a minion while it attacks, and moves just past it if it survives;
        // - a death left of it moves it left, a minion put in left of it moves it right;
        // - a Deathrattle's summons and a woken Deity go in while the dead minion still holds its place: those of a
        //   minion that stood left of the cursor go in left of it;
        // - Reborn comes back after the minion is gone, on its place;
        // - the side's last attacker counts as standing on the cursor: what takes its place attacks next.
        // The attacker is the first minion with Attack from the cursor, else from the left (a new cycle).
        private readonly int[] _lastUid = new int[2], _ptr = new int[2];

        private int NextAttacker(int side)
        {
            var b = _b[side]; int n = _n[side];
            for (int i = _ptr[side]; i < n; i++) if (b[i].Attack > 0) return i;
            for (int i = 0; i < n; i++) if (b[i].Attack > 0) return i;
            return -1;
        }

        // One minion's turn: as many attacks as its keywords give, while it lives and has targets.
        private int _guideSide = -1, _guideIndex;   // the attacker GuideTarget is asked about

        private void Turn(int side, int index)
        {
            int uid = _b[side][index].Uid;
            _lastUid[side] = uid; _ptr[side] = index;
            int count = 1;
            foreach (var r in _kw.Counting) if (_b[side][index].Has(r.Bit) && r.Attacks > count) count = r.Attacks;
            for (int k = 0; k < count; k++)
            {
                int i = IndexOf(side, uid);
                if (i < 0 || _b[side][i].Attack <= 0 || _n[1 - side] == 0) break;
                _guideSide = side; _guideIndex = i;
                int t = PickTarget(1 - side);
                _guideSide = -1;
                if (t < 0) break;
                Attack(side, i, 1 - side, t);
                _attacksMade++;
                ResolveDeaths(side);
            }
            int at = IndexOf(side, uid);
            if (at >= 0) _ptr[side] = at + 1;     // a survivor: the cursor moves past it; else it stays on its place
        }

        /// <summary>The defender an attack on <paramref name="side"/> picks now (public for tests).</summary>
        public int PickTarget(int side)
        {
            int mask = 0;
            for (int i = 0; i < _n[side]; i++) if (!_b[side][i].Dead) mask |= 1 << i;
            foreach (var r in _kw.Targeting) mask = r.FilterTargets(this, side, mask);
            if (mask == 0) return -1;
            if (GuideTarget != null && _guideSide >= 0) { int g = GuideTarget(_guideSide, _guideIndex, mask); if (g >= 0 && (mask & (1 << g)) != 0) return g; }
            int count = 0;
            for (int m = mask; m != 0; m &= m - 1) count++;
            int pick = _rng.Next(count);
            for (int i = 0; i < _n[side]; i++)
                if ((mask & (1 << i)) != 0 && pick-- == 0) return i;
            return -1;
        }

        private void Attack(int s, int i, int d, int t)
        {
            _attacking++;
            AttackAndDamage(s, i, d, t);
            _attacking--;
            Settle();
        }

        private void AttackAndDamage(int s, int i, int d, int t)
        {
            _pendingHp.Clear();
            foreach (var r in _kw.Attacking) if (_b[s][i].Has(r.Bit)) r.OnAttack(this, ref _b[s][i]);
            int au = _b[s][i].Uid, du = _b[d][t].Uid;
            var target = new MinionRef(d, du);
            Trace?.Invoke("attack " + Name(s, i) + " -> " + Name(d, t));
            AttackHook?.Invoke(s, i, d, t);
            // Before the damage: the attacker's Rally, its side's "whenever a friendly minion attacks", the defender's "is attacked".
            Fire(s, i, Trigger.Rally, new EffectContext { Side = s, Source = _b[s][i], SourceAlive = true, Target = target });
            i = IndexOf(s, au);
            if (i >= 0)
            {
                var def = Cards[_b[s][i].Card].Def;
                bool rally = _b[s][i].RallyTag || (def != null && def.Has(Trigger.Rally));
                Watch(s, Trigger.FriendlyAttacks, new MinionRef(s, au), au, otherHasRally: rally);
            }
            t = IndexOf(d, du);
            if (t >= 0) Fire(d, t, Trigger.Attacked, new EffectContext { Side = d, Source = _b[d][t], SourceAlive = true, Target = new MinionRef(s, au) });
            if (IndexOf(d, du) >= 0) Watch(d, Trigger.FriendlyAttacked, target, -1);
            // The defending side's Secrets ("when one of your minions is attacked"): each goes off once, before the damage,
            // with the attacked minion as its subject (Pack Tactics summoned its 3/3 copy before the hit landed and the
            // copy attacked next, 5 Dec game 4133 round 3). One that summons waits for room ("if": "space").
            t = IndexOf(d, du);
            if (t >= 0)
                foreach (int card in _input.Sides[d].Others)
                {
                    var odef = Cards[card].Def;
                    if (odef == null || !odef.Has(Trigger.FriendlyAttacked) || _othersUsed[d].Contains(card)) continue;
                    bool ran = false;
                    foreach (var e in odef.Effects)
                    {
                        if (e.On != Trigger.FriendlyAttacked) continue;
                        if (e.Condition == "space" && _n[d] >= _b[d].Length) continue;
                        int at = IndexOf(d, du); if (at < 0) break;
                        Run(e, new EffectContext { Side = d, Source = _b[d][at], SourceAlive = true, Target = new MinionRef(s, au) });
                        ran = true;
                    }
                    if (ran) _othersUsed[d].Add(card);
                }
            i = IndexOf(s, au); t = IndexOf(d, du);
            if (i < 0 || t < 0 || _b[s][i].Dead || _b[d][t].Dead) return;

            DamageHook?.Invoke(s, i, d, t);
            var toDefender = new Damage { Amount = _b[s][i].Attack, Defending = true, SourceSide = s, SourceIndex = i };
            bool immune = HasAura(s, i, Aura.ImmuneWhileAttacking) || FirstAttackImmune(s);
            _sideAttacks[s]++;
            var toAttacker = new Damage { Amount = immune ? 0 : _b[d][t].Attack, Defending = false, SourceSide = d, SourceIndex = t };
            bool defenderWasAlive = _b[d][t].Health > 0;
            int dealtToDefender = Hit(d, t, toDefender, au);
            int dealtToAttacker = Hit(s, i, toAttacker, du);
            if (HasAura(s, i, Aura.Cleave))
            {
                int atk = _b[s][i].Attack;
                if (t > 0) Hit(d, t - 1, new Damage { Amount = atk, SourceSide = s, SourceIndex = i }, au);
                if (t + 1 < _n[d]) Hit(d, t + 1, new Damage { Amount = atk, SourceSide = s, SourceIndex = i }, au);
            }
            foreach (var r in _kw.Dealing)
            {
                if (_b[s][i].Has(r.Bit)) r.AfterDealing(this, s, i, d, t, dealtToDefender);
                if (_b[d][t].Has(r.Bit)) r.AfterDealing(this, d, t, s, i, dealtToAttacker);
            }
            if (defenderWasAlive && _b[d][t].Health <= 0)
                Fire(s, i, Trigger.KillsByAttack, new EffectContext { Side = s, Source = _b[s][i], SourceAlive = true, Target = target, Excess = -_b[d][t].Health });
            Flush();
        }

        /// <summary>Damage to one minion through the rules of its keywords; returns what was dealt.</summary>
        public int Hit(int side, int index, Damage dmg, int sourceUid = 0)
        {
            foreach (var r in _kw.Damaging) if (_b[side][index].Has(r.Bit)) r.BeforeDamage(this, side, ref _b[side][index], ref dmg);
            if (dmg.Amount <= 0) return 0;
            bool alive = _b[side][index].Health > 0;
            _b[side][index].Health -= dmg.Amount;
            if (alive && _b[side][index].Health <= 0 && sourceUid != 0) _b[side][index].KilledBy = sourceUid;
            _pending.Add(new Pending { Kind = PendingDamage, Side = side, Uid = _b[side][index].Uid, Amount = dmg.Amount, SourceSide = dmg.SourceSide, SourceUid = sourceUid });
            return dmg.Amount;
        }

        /// <summary>A minion lost a Divine Shield that stopped <paramref name="prevented"/> damage (run after the hit).</summary>
        public void ShieldLost(int side, ref Minion m, int prevented) =>
            _pending.Add(new Pending { Kind = PendingShield, Side = side, Uid = m.Uid, Amount = prevented });

        private struct Death { public int Side, Slot; public Minion M; public bool LeftOfCursor; }
        private struct LaterDeath { public int Side, Pos; public Minion M; public bool LeftOfCursor; }
        /// <summary>The minion whose death keywords run now stood left of its side's attack cursor (Reborn's copy goes in left of it).</summary>
        public bool DyingLeftOfCursor { get; private set; }
        private readonly List<Death> _deaths = new List<Death>(14);

        // Removes the dead, the active side's first, and lets them act, left to right: Deathrattles (run once
        // more per Titus-type aura on their side) in the dead minion's place, the Deity's countdown, the side's death
        // watchers (Avenge, "whenever a friendly minion dies"); keyword rules (Reborn) after every death of the phase.
        private void ResolveDeaths(int active)
        {
            for (int round = 0; round < 32; round++)
            {
                var deaths = new List<Death>();
                for (int k = 0; k < 2; k++)
                {
                    int s = k == 0 ? active : 1 - active;
                    var b = _b[s]; int keep = 0, left = 0;
                    for (int i = 0; i < _n[s]; i++)
                    {
                        // The side's last attacker counts as standing on the cursor: what takes its place attacks next.
                        if (b[i].Dead) { deaths.Add(new Death { Side = s, Slot = keep, M = b[i], LeftOfCursor = i < _ptr[s] && b[i].Uid != _lastUid[s] }); if (i < _ptr[s]) left++; }
                        else b[keep++] = b[i];
                    }
                    _n[s] = keep;
                    _ptr[s] -= left;
                }
                if (deaths.Count == 0) { Space(); return; }
                int shiftSide = -1, shift = 0;
                // Reborn and the other dying keywords wait until every death of the phase has run its Deathrattles (game
                // 80 of 1 Dec round 8: Handless Forsaken's Hand, then Ossifier's Skeleton filled the board, and neither
                // Reborn copy found room). Each goes in at its own place, moved right by the copies before it.
                var awoken = new List<MinionRef>();
                var later = new List<LaterDeath>();
                foreach (var death in deaths)
                {
                    if (death.Side != shiftSide) { shiftSide = death.Side; shift = 0; }
                    int pos = death.Slot + shift, start = pos;
                    var dead = death.M;
                    var def = Cards[dead.Card].Def;
                    Trace?.Invoke("  dies " + (death.Side == 0 ? "us:" : "them:") + Cards[dead.Card].Name);
                    _died[death.Side].Add(dead);
                    var drs = Cares(ref dead, Trigger.Deathrattle) ? Collect(dead, Trigger.Deathrattle) : null;
                    int drRuns = 0;
                    if (drs != null && drs.Count > 0)
                    {
                        var c = new EffectContext { Side = death.Side, Source = dead, SourceAlive = false, Slot = pos, SlotLeftOfCursor = death.LeftOfCursor, Times = DeathrattleRuns(death.Side) };
                        foreach (var e in drs) Run(e, c);
                        pos = c.Slot; drRuns = c.Times;
                    }
                    else if (dead.DeathrattleTag) drRuns = DeathrattleRuns(death.Side);
                    // The Deity: woken by the death of a friendly Aberration (not a Deity), in that minion's place,
                    // before its Reborn copy: a Faceless Necromancer dying with Reborn as the third Aberration put N'Zoth
                    // first (N'Zoth attacked next; 3 Dec, game 1905 round 5).
                    var p = _player[death.Side];
                    int woken = 0;
                    if (p.DeityCard >= 0 && p.DeityCount > 0 && (Cards[dead.Card].Types & p.DeityWakeTypes) != 0 && dead.Card != p.DeityCard)
                    {
                        if (--p.DeityCount == 0)
                        {
                            var god = FromCard(p.DeityCard, 0); god.Attack = p.DeityAtk; god.Health = god.MaxHealth = p.DeityHp;
                            god.Uid = ++_uid;
                            if (SummonCounted(death.Side, pos, god, death.LeftOfCursor)) { pos++; woken = god.Uid; }
                            else p.DeityWaiting = true;
                        }
                    }
                    foreach (var r in _kw.Dying) if (dead.Has(r.Bit)) { later.Add(new LaterDeath { Side = death.Side, Pos = pos, M = dead, LeftOfCursor = death.LeftOfCursor }); break; }
                    shift += pos - start;
                    var deadRef = new MinionRef(death.Side, dead.Uid);
                    bool dr = dead.DeathrattleTag || (drs != null && drs.Count > 0);
                    for (int k = 0; k < drRuns; k++) Watch(death.Side, Trigger.DeathrattleTriggered, deadRef, -1, otherTypes: Cards[dead.Card].Types, otherCard: dead.Card);
                    Watch(death.Side, Trigger.FriendlyDies, deadRef, dead.Uid, otherHasDeathrattle: dr, otherTypes: Cards[dead.Card].Types, otherCard: dead.Card,
                          otherAtk: dead.Attack, otherMaxHp: Math.Max(dead.MaxHealth, 1));
                    Watch(death.Side, Trigger.MinionDies, deadRef, dead.Uid);
                    Watch(1 - death.Side, Trigger.MinionDies, deadRef, -1);
                    if (dead.KilledBy != 0)
                    {
                        Watch(1 - death.Side, Trigger.FriendlyKills, new MinionRef(1 - death.Side, dead.KilledBy), -1, victimCard: dead.Card);
                        if (deaths.Count > 1) KilledAndDied(deaths, 1 - death.Side, dead.KilledBy, dead.Card);
                    }
                    Avenge(death.Side);
                    // The side's "when a friendly minion dies" Secrets: once each, after the minion's Deathrattles and the
                    // Avenges it counted, before its Reborn copy (Redemption's copy came in right of Underrot Spawn's
                    // Tentacle, 25 Oct game 4793 rounds 3 and 4).
                    int beforeSecrets = pos;
                    pos = DeathSecrets(death.Side, dead, pos, death.LeftOfCursor, false);
                    shift += pos - beforeSecrets;
                    if (woken != 0) awoken.Add(new MinionRef(death.Side, woken));
                }
                // Secrets that wait for the whole death phase (Avenge: a random friendly minion, tokens just summoned included).
                for (int s = 0; s < 2; s++)
                    foreach (var death in deaths)
                        if (death.Side == s) { DeathSecrets(s, death.M, _n[s], false, true); break; }
                int laterSide = -1, added = 0;
                foreach (var ld in later)
                {
                    if (ld.Side != laterSide) { laterSide = ld.Side; added = 0; }
                    int p = ld.Pos + added, st = p; var dm = ld.M;
                    DyingLeftOfCursor = ld.LeftOfCursor;
                    foreach (var r in _kw.Dying) if (dm.Has(r.Bit)) r.OnDeath(this, ld.Side, ref dm, ref p);
                    added += p - st;
                }
                // The Deity's own "after this awakens" resolves after the phase's Avenges and Reborn copies: a Merciless
                // Warden's Avenge on the waking death hit for its Attack before C'Thun's split reached it (live game of
                // 4 Dec 13:40, round 14), and the dying Faceless Necromancer's Reborn copy took a share of the split (10/1
                // became 716/584, one sixth of C'Thun's 4239/3498: 4 Dec game 3506 round 14).
                foreach (var w in awoken)
                {
                    int gi = IndexOf(w.Side, w.Uid);
                    if (gi >= 0) Fire(w.Side, gi, Trigger.Awakens, new EffectContext { Side = w.Side, Source = _b[w.Side][gi], SourceAlive = true });
                }
            }
        }

        // "Whenever this kills", for a minion that died on the same hit (it runs before the deaths in the game: Timewarped
        // Murcules, 14 Dec game 2827 round 9).
        private void KilledAndDied(List<Death> deaths, int side, int uid, int victimCard)
        {
            foreach (var k in deaths)
            {
                if (k.Side != side || k.M.Uid != uid) continue;
                foreach (var e in Collect(k.M, Trigger.FriendlyKills))
                    if (e.Self) Run(e, new EffectContext { Side = side, Source = k.M, SourceAlive = false, OtherCard = k.M.Card, VictimCard = victimCard });
            }
        }

        // A side's Secrets on a friendly death (Trigger.FriendlyDies): each goes off once per combat; one that summons waits
        // for room ("if": "space") and stays armed. Returns the slot after what they summoned.
        private int DeathSecrets(int side, Minion dead, int pos, bool leftOfCursor, bool afterDeaths)
        {
            foreach (int card in _input.Sides[side].Others)
            {
                var def = Cards[card].Def;
                if (def == null || def.Standing || !def.Has(Trigger.FriendlyDies) || _othersUsed[side].Contains(card)) continue;
                bool ran = false;
                foreach (var e in def.Effects)
                {
                    if (e.On != Trigger.FriendlyDies || e.AfterDeaths != afterDeaths) continue;
                    if (e.Condition == "space" && _n[side] >= _b[side].Length) continue;
                    var c = new EffectContext { Side = side, Source = dead, SourceAlive = false, Slot = pos, SlotLeftOfCursor = leftOfCursor };
                    Run(e, c);
                    pos = c.Slot; ran = true;
                }
                if (ran) _othersUsed[side].Add(card);
            }
            return pos;
        }

        // A side's Secrets on a hit one of its minions took from a living enemy minion (Reckoning: 3 or more destroys it).
        private void DamageSecrets(Pending ev)
        {
            foreach (int card in _input.Sides[ev.Side].Others)
            {
                var def = Cards[card].Def;
                if (def == null || !def.Has(Trigger.FriendlyDamaged) || _othersUsed[ev.Side].Contains(card)) continue;
                bool ran = false;
                foreach (var e in def.Effects)
                {
                    if (e.On != Trigger.FriendlyDamaged || ev.Amount < e.MinAmount) continue;
                    int si = IndexOf(ev.SourceSide, ev.SourceUid);
                    if (si < 0 || _b[ev.SourceSide][si].Dead) continue;
                    Run(e, new EffectContext { Side = ev.Side, SourceAlive = false, Target = new MinionRef(ev.SourceSide, ev.SourceUid), Amount = ev.Amount });
                    ran = true;
                }
                if (ran) _othersUsed[ev.Side].Add(card);
            }
        }

        // "Once this deals N damage": the minion that dealt it, dying or not (a Treasure Parrot's Mission ended with the hit
        // it died from, 14 Dec game 2827 round 7). Damage beyond the target's Health counts too.
        private void DamageDealt(Pending ev)
        {
            int i = IndexOf(ev.SourceSide, ev.SourceUid);
            if (i < 0 || !Cares(ref _b[ev.SourceSide][i], Trigger.DealsDamage)) return;
            foreach (var e in Collect(_b[ev.SourceSide][i], Trigger.DealsDamage))
            {
                i = IndexOf(ev.SourceSide, ev.SourceUid); if (i < 0) return;
                Run(e, new EffectContext { Side = ev.SourceSide, Source = _b[ev.SourceSide][i], SourceAlive = true, Amount = ev.Amount });
            }
        }

        // Every living minion with Avenge on that side counts the death; at its count it fires and starts again.
        private void Avenge(int side)
        {
            var uids = new List<int>();
            for (int i = 0; i < _n[side]; i++) if (!_b[side][i].Dead && Cares(ref _b[side][i], Trigger.Avenge)) uids.Add(_b[side][i].Uid);
            foreach (int uid in uids)
            {
                int i = IndexOf(side, uid); if (i < 0) continue;
                foreach (var e in Collect(_b[side][i], Trigger.Avenge))
                {
                    i = IndexOf(side, uid); if (i < 0) break;
                    if (++_b[side][i].AvengeCount < e.Count) continue;
                    _b[side][i].AvengeCount = 0;
                    Run(e, new EffectContext { Side = side, Source = _b[side][i], SourceAlive = true });
                }
            }
        }
    }

    /// <summary>xorshift64*: small, fast, seedable, one per thread.</summary>
    public sealed class Rng
    {
        private ulong _s;
        public Rng(ulong seed) { _s = seed == 0 ? 0x9E3779B97F4A7C15UL : seed; }
        public ulong NextU()
        {
            _s ^= _s >> 12; _s ^= _s << 25; _s ^= _s >> 27;
            return _s * 0x2545F4914F6CDD1DUL;
        }
        /// <summary>0 ≤ value &lt; n.</summary>
        public int Next(int n) => (int)((NextU() >> 33) % (ulong)n);
    }
}
