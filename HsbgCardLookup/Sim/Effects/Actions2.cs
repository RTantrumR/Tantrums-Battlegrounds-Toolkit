using System;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace HsbgCardLookup.Sim.Effects
{
    // More actions (phase 2, second round). Same rules as Actions.cs: every number is a Value.

    /// <summary>{ "getCard": v, "card": id, "sooner": v } — cards added to the side's hand: "whenever a card is added to your
    /// hand" follows. "card": which one (a minion is in the hand with its own effects: a Growing Ooze can be discarded), else a
    /// card nothing is known of. "sooner": when the hand already holds one, that one opens so many turns sooner instead
    /// ("Get a Lockbox. If you already have one, it opens 1 turn sooner instead": game 125 of 1 Dec round 9, 6 Dec game 5817
    /// rounds 7 and 8). "gem": true — they are Blood Gems (Death's Head Sage). A full hand takes nothing.</summary>
    [EffectAction("getCard")]
    public sealed class GetCard : EffectAction
    {
        private Value _count, _sooner; private int _card = -1; private bool _gem;
        public override void Configure(JObject o, CompileContext c)
        {
            _count = A.V(o, "getCard", c, Value.One); _sooner = A.V(o, "sooner", c); _gem = (bool?)o["gem"] ?? false;
            if (o["card"] != null) _card = c.Token((string)o["card"], false);
            if (_sooner != null && _card < 0) throw new FormatException(c.CardId + ": \"sooner\" needs a card");
        }
        public override void Run(Fight f, EffectContext c)
        {
            for (int i = A.Eval(_count, f, c) * (_gem ? f.GemsPerGet(c.Side) : 1); i > 0; i--)
            {
                int held = _sooner == null ? 0 : f.HandKeyOf(c.Side, f.Cards[_card].Id);
                if (held != 0) f.HandSooner(c.Side, held, A.Eval(_sooner, f, c));
                else f.GetCard(c.Side, _card < 0 ? new HandCard("") : f.HandCardOf(c.Side, _card));
            }
        }
    }

    /// <summary>{ "handBecomes": pool filter } — the hand card that runs this turns into a random minion of the pool (an opened
    /// Lockbox: a random Golden minion with a type).</summary>
    [EffectAction("handBecomes")]
    public sealed class HandBecomes : EffectAction
    {
        private GotPool _pool;
        public override void Configure(JObject o, CompileContext c) => _pool = new GotPool((JObject)o["handBecomes"], c);
        public override void Run(Fight f, EffectContext c) => f.HandBecomes(c.Side, c.HandKey, _pool.Pick(f, c.Side));
    }

    /// <summary>{ "summonHandCopy": v, "factor": v } — copies of the hand card that set the trigger off, with its stats there, at the
    /// right end (Flighty Scout: the copy took the slot after the last minion in game 1905 of 3 Dec, rounds 8-10).</summary>
    [EffectAction("summonHandCopy")]
    public sealed class SummonHandCopy : EffectAction
    {
        private Value _count, _factor;
        public override void Configure(JObject o, CompileContext c) { _count = A.V(o, "summonHandCopy", c, Value.One); _factor = A.V(o, "factor", c, Value.One); }
        public override void Run(Fight f, EffectContext c)
        {
            int at = f.HandIndexOf(c.Side, c.HandKey);
            if (at < 0 || !f.Hand(c.Side)[at].IsMinion) return;
            var h = f.Hand(c.Side)[at];
            for (int i = A.Eval(_count, f, c); i > 0; i--)
            {
                var m = f.FromHand(c.Side, h);
                int k = A.Eval(_factor, f, c); m.Attack *= k; m.Health *= k; m.MaxHealth = m.Health;
                if (!f.SummonFor(c, m)) break;
            }
        }
    }

    /// <summary>{ "summonCreation": { "pool1": [ids], "pool2": [ids] }, "count": v } — Festergut's Undead Creation: a
    /// random card of pool 1 with a random pool 2 card's stats added and its keywords (game 2443 of 4 Dec: Lost Spirit
    /// 1/1 + Patrolling Gargoyle 3/3 came as a 4/4 Lost Spirit), summoned, and a copy into the hand. Pool 2's own text
    /// (Battlecries, start of turn) does nothing in a fight.</summary>
    [EffectAction("summonCreation")]
    public sealed class SummonCreation : EffectAction
    {
        private int[] _p1, _p2; private Value _count;
        public override void Configure(JObject o, CompileContext c)
        {
            var pools = (JObject)o["summonCreation"];
            _p1 = ((JArray)pools["pool1"]).Select(t => c.Token((string)t, false)).ToArray();
            _p2 = ((JArray)pools["pool2"]).Select(t => c.Token((string)t, false)).ToArray();
            if (_p1.Length == 0 || _p2.Length == 0) throw new FormatException(c.CardId + ": an empty Creation pool");
            _count = A.V(o, "count", c, Value.One);
        }
        public override void Run(Fight f, EffectContext c)
        {
            for (int i = A.Eval(_count, f, c); i > 0; i--)
            {
                int g = f.GuidePick != null ? f.GuidePick(c.Side, _p1) : -1;     // guided replay: the log's pick
                int a = _p1[g >= 0 ? g : f.Random.Next(_p1.Length)], b = _p2[f.Random.Next(_p2.Length)];
                var m = f.FreshFor(c.Side, a);
                var second = f.Cards[b];
                m.Attack += second.Attack; m.Health += second.Health; m.MaxHealth = m.Health;
                m.KeepAtk += second.Attack;     // its Reborn copy keeps the other half's Attack (8/1 and 5/1 Steadfast Spirits, game 2443 of 4 Dec)
                m.Keywords |= second.Keywords;
                m.BattlecryTag |= second.HasBattlecry; m.DeathrattleTag |= second.HasDeathrattle; m.RallyTag |= second.HasRally;
                if ((second.Keywords & f.Data.Keywords.Bit("divineShield")) != 0) m.Shields = Math.Max(m.Shields, 1);
                f.SummonFor(c, m);
                f.GetCard(c.Side, new HandCard(f.Cards[a].Id, m));
            }
        }
    }

    /// <summary>{ "summonRandom": { "type": "Pirate", "keyword": "Deathrattle" }, "count": v } — random minions of the
    /// tavern pool matching the filter (approximate: the lobby's types and tiers are not taken into account). "get": a copy of
    /// each goes to the hand too ("Summon and get 4 random Pirates"), also when the board is full. "of" in the filter: as for a card
    /// got (GotPool), "ownTier": of the side's Tavern tier (Embrace Your Rage).</summary>
    [EffectAction("summonRandom")]
    public sealed class SummonRandom : EffectAction
    {
        private Pool _pool; private GotPool _of; private Value _count; private bool _get;
        public override void Configure(JObject o, CompileContext c)
        {
            var filter = (JObject)o["summonRandom"];
            if (filter["of"] != null) _of = new GotPool(filter, c);
            else _pool = c.Pool(new PoolFilter { Type = (string)filter["type"], Keyword = (string)filter["keyword"] });
            _get = (bool?)o["get"] ?? false;
            _count = A.V(o, "count", c, Value.One);
        }
        public override void Run(Fight f, EffectContext c)
        {
            var pool = _of?.Cards ?? _pool.Cards;
            for (int i = A.Eval(_count, f, c); i > 0; i--)
            {
                int g = f.GuidePick != null ? f.GuidePick(c.Side, pool) : -1;     // guided replay: the log's pick
                int card = g >= 0 ? pool[g] : _of?.Pick(f, c.Side) ?? pool[f.Random.Next(pool.Length)];
                f.SummonFor(c, f.FreshFor(c.Side, card));
                if (_get) f.GetCard(c.Side, f.HandCardOf(c.Side, card));
            }
        }
    }

    /// <summary>{ "buffHand": "leftmost" | "random" | "all" (optionally ":Type"), "atk": v, "hp": v } — minions in the side's
    /// hand gain stats: the left-most one, a random one, or every one (Very Hungry Winterfinner, Timewarped Murcules). "card": only that card.</summary>
    [EffectAction("buffHand")]
    public sealed class BuffHand : EffectAction
    {
        private string _pick, _card; private uint _type; private Value _atk, _hp;
        public override void Configure(JObject o, CompileContext c)
        {
            var p = ((string)o["buffHand"]).Split(':'); _pick = p[0];
            if (_pick != "leftmost" && _pick != "random" && _pick != "all") throw new FormatException(c.CardId + ": buffHand " + _pick);
            if (p.Length > 1) { _type = c.TypeBit(p[1]); if (_type == 0) throw new FormatException(c.CardId + ": unknown type " + p[1]); }
            _atk = A.V(o, "atk", c); _hp = A.V(o, "hp", c); _card = (string)o["card"];
        }
        public override void Run(Fight f, EffectContext c)
        {
            var keys = f.Hand(c.Side).Where(h => h.IsMinion && (_card == null || Fight.IsCard(f.Cards[h.Card].Id, _card)) && (_type == 0 || (f.Cards[h.Card].Types & _type) != 0)).Select(h => h.Key).ToList();
            if (keys.Count == 0) return;
            if (_pick != "all") keys = new List<int> { _pick == "leftmost" ? keys[0] : keys[f.Random.Next(keys.Count)] };
            int atk = A.Eval(_atk, f, c), hp = A.Eval(_hp, f, c);
            foreach (int k in keys) f.BuffHand(c.Side, k, atk, hp);
        }
    }

    /// <summary>{ "gainHandStats": selector, "times": v } — each gains the total Attack and Health of the minions in its
    /// side's hand (Choral Mrrrglr: self; Timewarped Mrrrglr: adjacent Murlocs).</summary>
    [EffectAction("gainHandStats")]
    public sealed class GainHandStats : EffectAction
    {
        private Selector _sel; private Value _times;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "gainHandStats", c); _times = A.V(o, "times", c, Value.One); }
        public override void Run(Fight f, EffectContext c)
        {
            int atk = 0, hp = 0, k = A.Eval(_times, f, c);
            foreach (var h in f.Hand(c.Side)) if (h.IsMinion) { atk += h.Attack; hp += h.Health; }
            if (atk == 0 && hp == 0) return;
            foreach (var r in _sel.Pick(f, c)) f.Buff(r, atk * k, hp * k);
        }
    }

    /// <summary>{ "gainHandBestAttack": selector, "times": v } — each gains the Attack of the highest-Attack minion in its
    /// side's hand (Costume Enthusiast).</summary>
    [EffectAction("gainHandBestAttack")]
    public sealed class GainHandBestAttack : EffectAction
    {
        private Selector _sel; private Value _times;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "gainHandBestAttack", c); _times = A.V(o, "times", c, Value.One); }
        public override void Run(Fight f, EffectContext c)
        {
            int best = 0;
            foreach (var h in f.Hand(c.Side)) if (h.IsMinion && h.Attack > best) best = h.Attack;
            if (best == 0) return;
            int k = A.Eval(_times, f, c);
            foreach (var r in _sel.Pick(f, c)) f.Buff(r, best * k, 0);
        }
    }

    /// <summary>{ "summonFromHand": "highestAttack" | "highestHealth" | "random", "type": t, "count": v, "addAtk": v,
    /// "addHp": v, "keyword": id } — minions out of the side's hand, summoned for this combat with their hand stats
    /// (Diremuck Forager, Timewarped Bassgill and Scourfin).</summary>
    [EffectAction("summonFromHand")]
    public sealed class SummonFromHand : EffectAction
    {
        private string _pick; private uint _type; private Value _count, _addAtk, _addHp; private ulong _keyword;
        public override void Configure(JObject o, CompileContext c)
        {
            _pick = (string)o["summonFromHand"];
            if (_pick != "highestAttack" && _pick != "highestHealth" && _pick != "random") throw new FormatException(c.CardId + ": summonFromHand " + _pick);
            var t = (string)o["type"]; if (t != null) { _type = c.TypeBit(t); if (_type == 0) throw new FormatException(c.CardId + ": unknown type " + t); }
            _count = A.V(o, "count", c, Value.One); _addAtk = A.V(o, "addAtk", c); _addHp = A.V(o, "addHp", c);
            var kw = (string)o["keyword"]; if (kw != null) { _keyword = c.Keywords.Bit(kw); if (_keyword == 0) throw new FormatException(c.CardId + ": unknown keyword " + kw); }
        }
        public override void Run(Fight f, EffectContext c)
        {
            // A player who is out of the match summons nothing from the hand: its cards are still handed over and read
            // (a ghost's golden Diremuck Forager, with a 317/225 and a 10/13 Murloc in hand, triggered on every death and
            // summoned neither, 5 Dec game 4133 round 15; alive in round 12 it summoned).
            if (f.Player(c.Side).Ghost) return;
            // The minion is a copy and the hand card stays in the hand, still counted by what reads the hand: 14 Dec game
            // 2827 round 9, Diremuck Forager's 60/51 Flighty Scout copied the hand card (COPIED_FROM_ENTITY_ID), which kept
            // its hand zone through the fight. A card copied once is not picked again in that fight.
            var hand = f.Hand(c.Side);
            for (int n = A.Eval(_count, f, c); n > 0; n--)
            {
                int best = -1;
                for (int i = 0; i < hand.Count; i++)
                {
                    if (!hand[i].IsMinion || hand[i].Summoned || (_type != 0 && (f.Cards[hand[i].Card].Types & _type) == 0)) continue;
                    if (best < 0) { best = i; if (_pick == "random") break; continue; }
                    if (_pick == "highestAttack" ? hand[i].Attack > hand[best].Attack : hand[i].Health > hand[best].Health) best = i;
                }
                if (_pick == "random")
                {
                    var ok = new List<int>();
                    for (int i = 0; i < hand.Count; i++) if (hand[i].IsMinion && !hand[i].Summoned && (_type == 0 || (f.Cards[hand[i].Card].Types & _type) != 0)) ok.Add(i);
                    best = ok.Count == 0 ? -1 : ok[f.Random.Next(ok.Count)];
                }
                if (best < 0) return;
                var h = hand[best]; h.Summoned = true; hand[best] = h;
                var m = f.FromHand(c.Side, h);
                if (_addAtk != null) m.Attack += A.Eval(_addAtk, f, c);
                if (_addHp != null) { m.Health += A.Eval(_addHp, f, c); m.MaxHealth = m.Health; }
                if (_keyword != 0) { m.Keywords |= _keyword; if (_keyword == f.Data.Keywords.Bit("divineShield")) m.Shields = Math.Max(1, m.Shields); }
                f.SummonFor(c, m);
            }
        }
    }

    /// <summary>{ "getPlainCopy": selector | "victim", "count": v, "destroy": true } — plain copies (the normal card, no enchantments)
    /// of those minions, or of the one a friendly minion just killed, into the side's hand; "destroy": the minion is destroyed for it (Disguised Graverobber).</summary>
    [EffectAction("getPlainCopy")]
    public sealed class GetPlainCopy : EffectAction
    {
        private Selector _sel; private Value _count; private bool _destroy;
        public override void Configure(JObject o, CompileContext c)
        {
            if ((string)o["getPlainCopy"] != "victim") _sel = A.S(o, "getPlainCopy", c);
            c.NeedsPlain(); _count = A.V(o, "count", c, Value.One); _destroy = (bool?)o["destroy"] ?? false;
        }
        public override void Run(Fight f, EffectContext c)
        {
            if (_sel == null)
            {
                if (c.VictimCard >= 0) for (int n = A.Eval(_count, f, c); n > 0; n--) f.GetPlainCopy(c.Side, c.VictimCard);
                return;
            }
            foreach (var r in _sel.Pick(f, c))
            {
                int card = f.Get(r).Value.Card;
                if (_destroy) f.Destroy(r);
                for (int n = A.Eval(_count, f, c); n > 0; n--) f.GetPlainCopy(c.Side, card);
            }
        }
    }

    /// <summary>{ "getRandom": pool filter, "count": v, "linked": true } — random minions of the filter into the side's hand, where
    /// they can be summoned from later in the fight. "linked": kept with the source, whose "summonLinked" brings them out. "then":
    /// actions after each one got, which is their "other" card ("otherTier": Imposing Percussionist).</summary>
    [EffectAction("getRandom")]
    public sealed class GetRandom : EffectAction
    {
        private GotPool _pool; private Value _count; private bool _linked; private readonly List<EffectAction> _then = new List<EffectAction>();
        public override void Configure(JObject o, CompileContext c)
        {
            _pool = new GotPool((JObject)o["getRandom"], c); _linked = (bool?)o["linked"] ?? false;
            _count = A.V(o, "count", c, Value.One);
            foreach (JObject a in (JArray)o["then"] ?? new JArray()) _then.Add(Definitions.Action(a, c));
        }
        public override void Run(Fight f, EffectContext c)
        {
            for (int i = A.Eval(_count, f, c); i > 0; i--)
            {
                // Guided replay: what a linked card is shows in the log once it is summoned; what else was got isn't looked for.
                if (!_linked)
                {
                    int card = _pool.Pick(f, c.Side), other = c.OtherCard;
                    f.GetCard(c.Side, f.HandCardOf(c.Side, card));
                    c.OtherCard = card;
                    foreach (var a in _then) a.Run(f, c);
                    c.OtherCard = other;
                    continue;
                }
                int g = f.GuidePick != null ? f.GuidePick(c.Side, _pool.Cards) : -1;
                if (f.GetLinked(c.Side, g >= 0 ? _pool.Cards[g] : _pool.Pick(f, c.Side), c.Source.Uid)) f.CardAdded(c.Side, f.Hand(c.Side)[f.Hand(c.Side).Count - 1].Card);
            }
        }
    }

    /// <summary>{ "summonLinked": true } — copies of the cards the source got with "getRandom" ("linked") that are in the hand,
    /// summoned for this combat.</summary>
    [EffectAction("summonLinked")]
    public sealed class SummonLinked : EffectAction
    {
        public override void Configure(JObject o, CompileContext c) { }
        public override void Run(Fight f, EffectContext c) { foreach (var h in f.SummonLinked(c.Side, c.Source.Uid)) f.SummonFor(c, f.FromHand(c.Side, h)); }
    }

    /// <summary>{ "reanimate": selector } — destroyed now, an exact copy back once its side has space (Rapid Reanimation).</summary>
    [EffectAction("reanimate")]
    public sealed class Reanimate : EffectAction
    {
        private Selector _sel;
        public override void Configure(JObject o, CompileContext c) => _sel = A.S(o, "reanimate", c);
        public override void Run(Fight f, EffectContext c) { foreach (var r in _sel.Pick(f, c)) f.Reanimate(r); }
    }

    /// <summary>{ "discard": v, "then": [actions] } — the side's that many right-most cards are discarded; the actions run
    /// only when there were that many (Timewarped Replicator: "Discard your 2 right-most cards to summon ..."; assumed).</summary>
    [EffectAction("discard")]
    public sealed class Discard : EffectAction
    {
        private Value _count; private readonly List<EffectAction> _then = new List<EffectAction>();
        public override void Configure(JObject o, CompileContext c)
        {
            _count = A.V(o, "discard", c);
            foreach (JObject a in (JArray)o["then"] ?? new JArray()) _then.Add(Definitions.Action(a, c));
        }
        public override void Run(Fight f, EffectContext c)
        {
            var hand = f.Hand(c.Side); int n = A.Eval(_count, f, c);
            if (hand.Count < n) return;
            // Which cards is settled first: a copy got for the first one (Timewarped Voidpriest) isn't the second (assumed).
            var keys = new List<int>();
            for (int i = 1; i <= n; i++) keys.Add(hand[hand.Count - i].Key);
            foreach (int k in keys) f.Discard(c.Side, k);
            foreach (var a in _then) a.Run(f, c);
        }
    }

    /// <summary>{ "gainDiscarded": true, "times": v } — the source gains the Bonus Keywords of the minion just discarded, and its
    /// stats that many times (Timewarped Tumor).</summary>
    [EffectAction("gainDiscarded")]
    public sealed class GainDiscarded : EffectAction
    {
        private Value _times;
        public override void Configure(JObject o, CompileContext c) => _times = A.V(o, "times", c, Value.One);
        public override void Run(Fight f, EffectContext c)
        {
            var d = f.Discarded; if (!d.IsMinion || !c.SourceAlive) return;
            var me = new MinionRef(c.Side, c.Source.Uid); int k = A.Eval(_times, f, c);
            if ((d.M.Keywords & f.BonusKeywords) != 0) f.GiveKeyword(me, d.M.Keywords & f.BonusKeywords);
            f.Buff(me, d.Attack * k, d.Health * k);
        }
    }

    /// <summary>{ "getDiscarded": true } — a copy of the card just discarded, as it was, into the hand (Timewarped Voidpriest).</summary>
    [EffectAction("getDiscarded")]
    public sealed class GetDiscarded : EffectAction
    {
        public override void Configure(JObject o, CompileContext c) { }
        public override void Run(Fight f, EffectContext c) { var h = f.Discarded; h.Key = 0; h.Summoned = false; f.GetCard(c.Side, h); }
    }

    /// <summary>{ "addCount": "name" } — the side's game-long count of that name goes up by one (rules.json counters).</summary>
    [EffectAction("addCount")]
    public sealed class AddCount : EffectAction
    {
        private string _name;
        public override void Configure(JObject o, CompileContext c) => _name = (string)o["addCount"];
        public override void Run(Fight f, EffectContext c) => f.Count(c.Side, _name);
    }

    /// <summary>{ "summonMade": true } — the minions the side's hero power makes in this fight, as the fight's own packet
    /// showed them: each comes in at the right end and attacks at once (Lock and Load: "fire it at a random enemy").</summary>
    [EffectAction("summonMade")]
    public sealed class SummonMade : EffectAction
    {
        public override void Configure(JObject o, CompileContext c) { }
        public override void Run(Fight f, EffectContext c)
        {
            foreach (var made in f.Made(c.Side))
            {
                var m = made.AsPrinted ? f.FreshFor(c.Side, made.M.Card) : made.M; m.Uid = f.NewUid();
                if (f.SummonFor(c, m)) f.AttackOutOfTurn(new MinionRef(c.Side, m.Uid));
            }
        }
    }

    /// <summary>{ "setHealth": selector, "to": v } — its Health (and max Health) set to that (Upper Hand: to 1; in the 3 of 58
    /// recorded ones with a 1-Health minion among the others, another one was picked).</summary>
    [EffectAction("setHealth")]
    public sealed class SetHealth : EffectAction
    {
        private Selector _sel; private Value _to;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "setHealth", c); _to = A.V(o, "to", c); }
        public override void Run(Fight f, EffectContext c) { int v = A.Eval(_to, f, c); foreach (var r in _sel.Pick(f, c, healthNot: v)) f.SetHealth(r, v); }
    }

    /// <summary>{ "summonCopy": selector, "count": v, "beside": bool } — copies of a minion as it is now (stats, keywords).</summary>
    [EffectAction("summonCopy")]
    public sealed class SummonCopy : EffectAction
    {
        private Selector _sel; private Value _count, _atk, _hp; private bool _beside;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "summonCopy", c); _count = A.V(o, "count", c, Value.One); _beside = (bool?)o["beside"] ?? false; _atk = A.V(o, "atk", c); _hp = A.V(o, "hp", c); }
        public override void Run(Fight f, EffectContext c)
        {
            int n = A.Eval(_count, f, c);
            foreach (var r in _sel.Pick(f, c))
            {
                var m = f.Get(r); if (!m.HasValue) continue;
                // "beside": the copies go in right of the copied minion, not of the effect's source.
                int slot = c.Slot;
                if (_beside) { int at = f.IndexOf(r.Side, r.Uid); if (at >= 0) c.Slot = at + 1; }
                for (int i = 0; i < n; i++)
                {
                    var copy = m.Value; copy.Uid = 0; copy.Uses = 0; copy.AvengeCount = 0;
                    if (_atk == null && _hp == null && r.Side == c.Side) f.Copied(c.Side, ref copy);
                    // "atk"/"hp": a copy with set stats ("summon a 3/3 copy").
                    if (_atk != null) copy.Attack = A.Eval(_atk, f, c);
                    if (_hp != null) { copy.Health = copy.MaxHealth = A.Eval(_hp, f, c); }
                    f.SummonFor(c, copy);
                }
                if (_beside) c.Slot = slot;
            }
        }
    }

    /// <summary>{ "makeGolden": "rightmost", "count": v } — the side's living minions from the right, one try each: a try
    /// is spent even on a minion that can't go golden (Sr. Tomb Diver).
    /// { "makeGolden": selector, "count": v, "maxTier": v, "deathrattle": true } — that many random ones of the selector's
    /// that can go golden, of at most that Tier, with a Deathrattle (a triggered Battlecry's target is picked at random, and
    /// never one it does nothing to: the owner's rule for effects that pick).</summary>
    [EffectAction("makeGolden")]
    public sealed class MakeGolden : EffectAction
    {
        private Value _count, _maxTier; private Selector _sel; private bool _deathrattle;
        public override void Configure(JObject o, CompileContext c)
        {
            if ((string)o["makeGolden"] != "rightmost") _sel = A.S(o, "makeGolden", c);
            _maxTier = A.V(o, "maxTier", c); _deathrattle = (bool?)o["deathrattle"] ?? false;
            _count = A.V(o, "count", c, Value.One);
        }
        public override void Run(Fight f, EffectContext c)
        {
            int n = A.Eval(_count, f, c);
            if (_sel != null)
            {
                var can = _sel.Pick(f, c);
                can.RemoveAll(r =>
                {
                    if (!f.CanGoGolden(r)) return true;
                    var m = f.Get(r).Value;
                    return (_maxTier != null && f.Cards[m.Card].Tier > A.Eval(_maxTier, f, c)) || (_deathrattle && !f.HasDeathrattle(r.Side, ref m));
                });
                while (can.Count > n) can.RemoveAt(f.Random.Next(can.Count));
                foreach (var r in can) f.MakeGolden(r);
                return;
            }
            var b = f.Board(c.Side);
            var tries = new List<MinionRef>();
            for (int i = f.Count(c.Side) - 1; i >= 0 && tries.Count < n; i--) if (!b[i].Dead) tries.Add(new MinionRef(c.Side, b[i].Uid));
            foreach (var r in tries) f.MakeGolden(r);
        }
    }

    /// <summary>{ "magnetize": selector, "pool": { "type": t, "keyword": k }, "count": v } — that many random Mechs of the pool
    /// magnetized to each minion picked (Clunker Junker: a Discover picks at random in a fight, the owner's rule).</summary>
    [EffectAction("magnetize")]
    public sealed class Magnetize : EffectAction
    {
        private Selector _sel; private GotPool _pool; private Value _count;
        public override void Configure(JObject o, CompileContext c)
        {
            _sel = A.S(o, "magnetize", c); _count = A.V(o, "count", c, Value.One);
            _pool = new GotPool((JObject)o["pool"], c);
        }
        public override void Run(Fight f, EffectContext c)
        {
            foreach (var r in _sel.Pick(f, c))
                for (int i = A.Eval(_count, f, c); i > 0; i--) f.Magnetize(r, _pool.Pick(f, c.Side));
        }
    }

    /// <summary>{ "summonSource": "fresh" | "copy", "hp": v, "atEnd": true } — the dead source back (a Secret's "when a
    /// friendly minion dies"): "fresh" = its card new, golden if it was; "copy" = the minion as it was (enchantments,
    /// keywords) at full Health. "hp": its Health set to that much (damaged, as the game shows it). In its place, else
    /// at the side's right end ("atEnd").</summary>
    [EffectAction("summonSource")]
    public sealed class SummonSource : EffectAction
    {
        private bool _copy, _atEnd; private Value _hp;
        public override void Configure(JObject o, CompileContext c)
        {
            _copy = (string)o["summonSource"] == "copy"; _hp = A.V(o, "hp", c); _atEnd = (bool?)o["atEnd"] ?? false;
        }
        public override void Run(Fight f, EffectContext c)
        {
            var d = c.Source;
            Minion m;
            if (_copy)
            {
                m = d; m.Uid = 0; m.Uses = 0; m.AvengeCount = 0; m.Destroyed = false; m.KilledBy = 0;
                m.Health = m.MaxHealth = Math.Max(d.MaxHealth, 1);
            }
            else { m = f.FreshFor(c.Side, d.Card, d.Tier); f.KeepGameCount(ref m, d); }
            if (_hp != null) m.Health = Math.Max(1, Math.Min(m.Health, A.Eval(_hp, f, c)));
            int slot = c.Slot;
            if (_atEnd) c.Slot = f.Count(c.Side);
            f.SummonFor(c, m);
            if (_atEnd) c.Slot = slot;
        }
    }

    /// <summary>{ "summonDead": { "type": "Mech" }, "count": v, "max": true } — the side's first minions of that type that
    /// died this combat: plain copies, or with their max stats ("max"). Deities are never among them.</summary>
    [EffectAction("summonDead")]
    public sealed class SummonDead : EffectAction
    {
        private uint _types; private Value _count; private bool _max;
        public override void Configure(JObject o, CompileContext c)
        {
            var filter = (JObject)o["summonDead"];
            _types = filter["type"] == null ? 0 : c.TypeBit((string)filter["type"]);
            _count = A.V(o, "count", c, Value.One); _max = (bool?)o["max"] ?? false;
        }
        public override void Run(Fight f, EffectContext c)
        {
            int n = A.Eval(_count, f, c);
            foreach (var d in f.DiedThisCombat(c.Side, _types, n))
            {
                var m = f.FreshFor(c.Side, d.Card, d.Tier); f.KeepGameCount(ref m, d);
                // Max stats only: keywords it had gained stay behind (live game of 4 Dec 14:41 round 10: Y'Shaarj brought back
                // Aberrations that had Taunt from Timewarped Tumor, and Cutthroat K'Thir beside them could be attacked).
                // What its side's bonuses have grown by since it died comes on top.
                if (_max) { m.Attack = d.Attack; m.Health = m.MaxHealth = Math.Max(d.MaxHealth, 1); m.Left = d.Left; m.LeftAtk = d.LeftAtk; m.LeftHp = d.LeftHp; }
                f.SummonFor(c, m);
            }
        }
    }

    /// <summary>{ "multiplyStats": selector, "factor": v, "count": v } — Attack and Health multiplied (double / triple).</summary>
    [EffectAction("multiplyStats")]
    public sealed class MultiplyStats : EffectAction
    {
        private Selector _sel; private Value _factor, _count;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "multiplyStats", c); _factor = A.V(o, "factor", c); _count = A.V(o, "count", c, Value.One); }
        public override void Run(Fight f, EffectContext c)
        {
            int k = A.Eval(_factor, f, c);
            // Health is the full Health: the damage it has taken stays (a Timewarped Sea Glass at 67 of 252 doubled to
            // 319 of 504, not 134: 5 Dec game 4133 round 12).
            foreach (var r in _sel.Pick(f, c, A.Eval(_count, f, c))) { var m = f.Get(r); if (m.HasValue) f.Buff(r, m.Value.Attack * (k - 1), Math.Max(m.Value.MaxHealth, m.Value.Health) * (k - 1)); }
        }
    }

    /// <summary>{ "gainStatsOf": selector, "atk": true, "hp": true, "times": v } — the source gains those minions'
    /// Attack and/or Health (current).</summary>
    [EffectAction("gainStatsOf")]
    public sealed class GainStatsOf : EffectAction
    {
        private Selector _sel; private bool _atk, _hp; private Value _times;
        public override void Configure(JObject o, CompileContext c)
        {
            _sel = A.S(o, "gainStatsOf", c); _atk = (bool?)o["atk"] ?? true; _hp = (bool?)o["hp"] ?? true; _times = A.V(o, "times", c, Value.One);
        }
        public override void Run(Fight f, EffectContext c)
        {
            if (!c.SourceAlive) return;
            int a = 0, h = 0, k = A.Eval(_times, f, c);
            foreach (var r in _sel.Pick(f, c)) { var m = f.Get(r); if (!m.HasValue) continue; if (_atk) a += m.Value.Attack; if (_hp) h += m.Value.Health; }
            f.Buff(new MinionRef(c.Side, c.Source.Uid), a * k, h * k);
        }
    }

    /// <summary>{ "gainDeityStats": true, "times": v } — the source gains its side's Deity's stats.</summary>
    [EffectAction("gainDeityStats")]
    public sealed class GainDeityStats : EffectAction
    {
        private Value _times;
        public override void Configure(JObject o, CompileContext c) => _times = A.V(o, "times", c, Value.One);
        public override void Run(Fight f, EffectContext c)
        {
            var p = f.Player(c.Side); int k = A.Eval(_times, f, c);
            if (c.SourceAlive && p.DeityCard >= 0) f.Buff(new MinionRef(c.Side, c.Source.Uid), p.DeityAtk * k, p.DeityHp * k);
        }
    }

    /// <summary>{ "deitySleep": "n1" } — the Deity goes back to sleep and wakes again after that many deaths, with the
    /// Deity's own stats: what was given to the Deity stays, what the woken minion got as a minion does not (N'Zoth woke
    /// at 229/206 and a Tainted Tormentor made it 292/206; after a +14/+14 to the Deity it came back at 243/220, not
    /// 306/220: 10 Dec game 2382 round 12).</summary>
    [EffectAction("deitySleep")]
    public sealed class DeitySleep : EffectAction
    {
        private Value _count;
        public override void Configure(JObject o, CompileContext c) => _count = A.V(o, "deitySleep", c);
        public override void Run(Fight f, EffectContext c)
        {
            var p = f.Player(c.Side);
            p.DeityCount = A.Eval(_count, f, c);
        }
    }

    /// <summary>{ "splitStats": "otherFriendly", "times": v } — the source's Attack and full Health split evenly among the
    /// selector's minions, the rest one point each to random ones (C'Thun: 150/91 over three others gave +50 Attack each
    /// and Health 30/31/30; game 28 of 1 Dec round 9. A 1430/1132 one the enemy Wardens had hit for 1002 still gave +283
    /// Health to each of four: 17 Dec game 1604 round 16).</summary>
    [EffectAction("splitStats")]
    public sealed class SplitStats : EffectAction
    {
        private Selector _sel; private Value _times;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "splitStats", c); _times = A.V(o, "times", c, Value.One); }
        public override void Run(Fight f, EffectContext c)
        {
            var targets = _sel.Pick(f, c);
            if (targets.Count == 0) return;
            int k = A.Eval(_times, f, c);
            int atk = c.Source.Attack * k, hp = c.Source.MaxHealth * k;
            var addA = Share(f, atk, targets.Count); var addH = Share(f, hp, targets.Count);
            for (int i = 0; i < targets.Count; i++) f.Buff(targets[i], addA[i], addH[i]);
        }

        private static int[] Share(Fight f, int total, int n)
        {
            var add = new int[n];
            for (int i = 0; i < n; i++) add[i] = total / n;
            var rest = Enumerable.Range(0, n).ToList();
            for (int r = total % n; r > 0; r--) { int j = f.Random.Next(rest.Count); add[rest[j]]++; rest.RemoveAt(j); }
            return add;
        }
    }

    /// <summary>{ "transformInto": selector, "goldenCopy": true } — the source becomes a copy of that minion (card, stats,
    /// keywords); "goldenCopy": a golden source becomes a golden one (Timewarped Chameleon).</summary>
    [EffectAction("transformInto")]
    public sealed class TransformInto : EffectAction
    {
        private Selector _sel;
        public bool Golden { get; private set; }
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "transformInto", c); Golden = c.Golden && ((bool?)o["goldenCopy"] ?? false); }
        public override void Run(Fight f, EffectContext c)
        {
            if (!c.SourceAlive) return;
            foreach (var r in _sel.Pick(f, c)) { f.Transform(new MinionRef(c.Side, c.Source.Uid), r, Golden); break; }
        }
    }

    /// <summary>{ "shieldCharges": selector, "add": v } — Divine Shield; one that has it takes that many more hits.</summary>
    [EffectAction("shieldCharges")]
    public sealed class ShieldCharges : EffectAction
    {
        private Selector _sel; private Value _add;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "shieldCharges", c); _add = A.V(o, "add", c); }
        public override void Run(Fight f, EffectContext c) { int n = A.Eval(_add, f, c); foreach (var r in _sel.Pick(f, c)) f.AddShields(r, n); }
    }

    /// <summary>{ "addScript": 1, "amount": v, "start": v } — the source's script data N grows (an "improve this").
    /// "start": what the number is before any improvement, for a copy whose script data is still 0 (a fresh or Reborn
    /// one: the value is then read as "sdN|nN", which would take the first improvement for the whole number).</summary>
    [EffectAction("addScript")]
    public sealed class AddScript : EffectAction
    {
        private int _n; private Value _amount, _start;
        public override void Configure(JObject o, CompileContext c) { _n = (int)o["addScript"]; _amount = A.V(o, "amount", c); _start = A.V(o, "start", c); }
        public override void Run(Fight f, EffectContext c)
        {
            var m = f.ScriptOf(c); if (!m.HasValue) return;
            if (_start != null && (_n == 1 ? m.Value.Sd1 : m.Value.Sd2) == 0) f.AddScript(c, _n, A.Eval(_start, f, c));
            f.AddScript(c, _n, A.Eval(_amount, f, c));
        }
    }

    /// <summary>{ "grant": selector, "from": "&lt;card or enchantment id&gt;", "deathrattleOnly": true } — the minion gets
    /// that definition's effects as its own (Timewarped Nightmare's "Deathrattle: Summon a Timewarped Nightmare").</summary>
    [EffectAction("grant")]
    public sealed class Grant : EffectAction
    {
        private Selector _sel; private int _def; private bool _drOnly; private Value _count;
        public override void Configure(JObject o, CompileContext c)
        {
            _sel = A.S(o, "grant", c);
            _def = c.Granted((string)(c.Golden && o["goldenFrom"] != null ? o["goldenFrom"] : o["from"])); _drOnly = (bool?)o["deathrattleOnly"] ?? false;
            _count = A.V(o, "count", c, Value.One);
        }
        public override void Run(Fight f, EffectContext c) { foreach (var r in _sel.Pick(f, c, A.Eval(_count, f, c))) f.Grant(r, _def, _drOnly); }
    }

    /// <summary>{ "grantDeathrattleOf": "other", "times": v } — the source gets every Deathrattle of the minion whose death set
    /// the trigger off, those given to it included (Fish of N'Zoth); another selector, with "count": those of living minions.</summary>
    [EffectAction("grantDeathrattleOf")]
    public sealed class GrantDeathrattleOf : EffectAction
    {
        private Selector _sel; private Value _times, _count;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "grantDeathrattleOf", c); _times = A.V(o, "times", c, Value.One); _count = A.V(o, "count", c, Value.One); }
        public override void Run(Fight f, EffectContext c)
        {
            if (!c.SourceAlive) return;
            var me = new MinionRef(c.Side, c.Source.Uid);
            if (_sel.Kind == "other") { for (int t = A.Eval(_times, f, c); t > 0; t--) f.GrantDeathrattles(me, c.Other.Uid); return; }
            var from = _sel.Pick(f, c, A.Eval(_count, f, c));
            for (int t = A.Eval(_times, f, c); t > 0; t--) foreach (var r in from) f.GrantDeathrattles(me, f.Get(r).Value);
        }
    }

    /// <summary>{ "fullReborn": selector } — Reborn, and its Reborn brings it back with full Health and enchantments.</summary>
    [EffectAction("fullReborn")]
    public sealed class FullRebornAction : EffectAction
    {
        private Selector _sel; private ulong _reborn;
        public override void Configure(JObject o, CompileContext c)
        {
            _sel = c.Golden && o["goldenTargets"] != null ? Selector.Parse((string)o["goldenTargets"], c.TypeBit) : A.S(o, "fullReborn", c);
            _reborn = c.Keywords.Bit("reborn");
        }
        public override void Run(Fight f, EffectContext c) { foreach (var r in _sel.Pick(f, c)) { f.GiveKeyword(r, _reborn); f.SetFullReborn(r); } }
    }
    /// <summary>{ "mission": 1, "do": [ ... ] } — the source's script data N counts what is left of a Mission ("(18 left!)"):
    /// one less each run, and the actions run once when it reaches 0. A Mission already done (0) does nothing.
    /// "by": v — that much less each run ("Once this deals 30 damage"). "repeat": v — once done the count starts again at that
    /// much (Heroic Inspiration's went from 1 to 0, then to 15).
    /// "mark": v — no count: script data N becomes v when the Mission is done, and one that holds v is done already.</summary>
    [EffectAction("mission")]
    public sealed class Mission : EffectAction
    {
        private int _n, _mark; private Value _by, _repeat; private readonly List<EffectAction> _do = new List<EffectAction>();
        public override void Configure(JObject o, CompileContext c)
        {
            _n = (int)o["mission"]; _mark = (int?)o["mark"] ?? 0; _by = A.V(o, "by", c, Value.One); _repeat = A.V(o, "repeat", c);
            foreach (JObject a in (JArray)o["do"]) _do.Add(Definitions.Action(a, c));
        }
        public override void Run(Fight f, EffectContext c)
        {
            var m = f.ScriptOf(c); if (!m.HasValue) return;
            int left = _n == 1 ? m.Value.Sd1 : m.Value.Sd2;
            if (_mark != 0 ? left == _mark : left <= 0) return;
            int now = _mark != 0 ? _mark : Math.Max(0, left - A.Eval(_by, f, c));
            f.AddScript(c, _n, now - left + (now == 0 && _repeat != null ? A.Eval(_repeat, f, c) : 0));
            if (_mark != 0 || now == 0) foreach (var a in _do) a.Run(f, c);
        }
    }
    /// <summary>{ "destroyAndRemember": selector, "count": v, "goldenTargets": selector, "except": "&lt;card id&gt;" } — destroys those
    /// minions and keeps exact copies of them (not of the excepted card) for the source's "summonRemembered".</summary>
    [EffectAction("destroyAndRemember")]
    public sealed class DestroyAndRemember : EffectAction
    {
        private Selector _sel; private string _except; private Value _count;
        public override void Configure(JObject o, CompileContext c)
        {
            _sel = c.Golden && o["goldenTargets"] != null ? Selector.Parse((string)o["goldenTargets"], c.TypeBit) : A.S(o, "destroyAndRemember", c);
            _except = (string)o["except"]; _count = A.V(o, "count", c, Value.One);
        }
        public override void Run(Fight f, EffectContext c)
        {
            foreach (var r in _sel.Pick(f, c, A.Eval(_count, f, c)))
            {
                var m = f.Get(r); if (!m.HasValue) continue;
                if (f.Cards[m.Value.Card].Id != _except) f.Remember(r.Side, Fight.Keeper(c), m.Value);
                f.Destroy(r);
            }
        }
    }

    /// <summary>{ "summonRemembered": true } — exact copies of the minions the source kept (stats, keywords, what was granted).</summary>
    [EffectAction("summonRemembered")]
    public sealed class SummonRemembered : EffectAction
    {
        public override void Configure(JObject o, CompileContext c) { }
        public override void Run(Fight f, EffectContext c)
        {
            var kept = f.Remembered(Fight.Keeper(c));
            if (kept == null) return;
            foreach (var m in kept.ToArray()) { var copy = m; copy.Uid = 0; copy.Uses = 0; copy.AvengeCount = 0; f.SummonFor(c, copy); }
        }
    }

    /// <summary>{ "summonStored": true, "count": v } — exact copies of the minion the enchantment keeps (Timewarped Graverobber).</summary>
    [EffectAction("summonStored")]
    public sealed class SummonStored : EffectAction
    {
        private StoredMinion _kept; private Value _count;
        public override void Configure(JObject o, CompileContext c)
        {
            _kept = c.Stored ?? throw new FormatException(c.CardId + ": summonStored outside an enchantment that keeps a minion");
            _count = A.V(o, "count", c, Value.One);
        }
        public override void Run(Fight f, EffectContext c)
        {
            for (int i = A.Eval(_count, f, c); i > 0; i--) f.SummonFor(c, _kept.M);
        }
    }

    /// <summary>{ "triggerBattlecries": selector, "times": v, "count": v } — those minions' Battlecries run now: every
    /// minion the selector gives ("adjacent minions" are both) unless a count is set.</summary>
    [EffectAction("triggerBattlecries")]
    public sealed class TriggerBattlecries : EffectAction
    {
        private Selector _sel; private Value _times, _count;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "triggerBattlecries", c); _times = A.V(o, "times", c, Value.One); _count = A.V(o, "count", c); }
        public override void Run(Fight f, EffectContext c)
        {
            int n = A.Eval(_times, f, c);
            foreach (var r in _sel.Pick(f, c, _count == null ? int.MaxValue : A.Eval(_count, f, c))) for (int k = 0; k < n; k++) f.TriggerBattlecry(r);
        }
    }
}
