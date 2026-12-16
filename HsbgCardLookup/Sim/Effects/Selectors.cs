using System;
using System.Collections.Generic;

namespace HsbgCardLookup.Sim.Effects
{
    /// <summary>A minion an effect reaches: its side and its fight-wide id (indices move as boards change).</summary>
    public struct MinionRef
    {
        public int Side, Uid;
        public MinionRef(int side, int uid) { Side = side; Uid = uid; }
    }

    /// <summary>What an effect runs against: its source and the minions the trigger brings along.</summary>
    public sealed class EffectContext
    {
        public int Side;               // the source's side
        public Minion Source;          // the source as it is (a copy: for the dead, as it died)
        public bool SourceAlive;       // the source is on the board (its uid can be looked up)
        public MinionRef Target;       // the attack's target (Rally, whenever attacked)
        public MinionRef Other;        // the summoned minion, the attacker, the minion that died
        public int Slot = -1;          // where summons go: a dead source's place; -1 = right of the source
        public bool SlotLeftOfCursor;  // the dead source stood left of its side's attack cursor: its summons go in left of it
        public int Times = 1;          // how many times the trigger fired (Titus) — the effect repeats
        public int Placed;             // summons already put to the right of a living source
        public bool TavernSpell;       // a Tavern spell's actions are running (its buffs get the side's bonus)
        public int Excess;             // an attack's damage beyond what killed its target
        public int Amount;             // what set the trigger off counted: damage a shield stopped, Attack gained
        public int GainedAtk, GainedHp;    // StatsGained
        public int OtherAtk, OtherMaxHp;   // FriendlyDies: the dead minion's Attack and max Health
        public int HandKey;            // the source is a card in the hand: its HandCard.Key
        public int OtherPower;         // the source is one of the side's other cards (a hero power): its place in SimSide.Others + 1
        public int VictimCard = -1;    // FriendlyKills: card table index of the minion killed
        public int OtherCard = -1;     // card table index of the trigger's minion (also when it is gone)
    }

    /// <summary>
    /// Picks minions for an action. Written "kind[:Type]", kinds:
    ///   self · target · other (the trigger's minion) · killer
    ///   friendly · otherFriendly · enemy — all of them, optionally of one minion type
    ///   randomFriendly · randomOtherFriendly · randomEnemy — one (actions may ask for more with "count")
    ///   randomDifferentFriendly — as randomOtherFriendly, and not the source's card either, normal or golden ("a different ...")
    ///   leftmostOtherDeathrattle · highestHealthEnemy · highestHealthFriendly · highestAttackFriendly · adjacent (to the source) · targetAdjacent
    ///   leftmostDifferentDeathrattles — the first ones ("count") with a Deathrattle that aren't the source's card
    ///   allOthers — every minion on both sides but the source
    ///   leftmostFriendly · rightmostFriendly · leftNeighbor · rightNeighbor (of the source)
    ///   deathNeighbors — beside the source, or beside the place it left when it is dead · deathrattleNeighbors — those
    ///   with a Deathrattle, the source's own card left out · oneOfEachTypeDifferent — as oneOfEachType, not the source's card
    ///   oneOfEachType — a random friendly minion of each type on the board
    ///   leftmostFriendly / rightmostFriendly with a count: that many from that end · endsFriendly — the left- and the right-most
    ///   (one alone once) · lowestAttackFriendly (with a count: that many) · friendlyRally — the Rally minions · leftmostBattlecry
    ///   The type "none": the minions with no type
    /// </summary>
    public sealed class Selector
    {
        public string Kind;
        public uint Types;              // 0 = any
        public bool NoType;             // only minions with no type ("friendly:none")
        public string Source;

        public static Selector Parse(string s, Func<string, uint> typeBit)
        {
            var parts = s.Split(':');
            var sel = new Selector { Kind = parts[0], Source = s };
            if (parts.Length > 1 && parts[1] == "none") sel.NoType = true;
            else if (parts.Length > 1) { sel.Types = typeBit(parts[1]); if (sel.Types == 0) throw new FormatException("unknown minion type in \"" + s + "\""); }
            switch (sel.Kind)
            {
                case "self": case "target": case "other": case "killer":
                case "friendly": case "otherFriendly": case "enemy":
                case "randomFriendly": case "randomOtherFriendly": case "randomDifferentFriendly": case "randomEnemy":
                case "leftmostDifferentDeathrattles":
                case "rightmostBattlecry": case "leftmostBattlecry": case "rightmostDeathrattle":
                case "endsFriendly": case "lowestAttackFriendly": case "friendlyRally":
                case "leftmostOtherDeathrattle": case "highestHealthEnemy": case "highestHealthFriendly": case "highestAttackFriendly": case "adjacent": case "targetAdjacent":
                case "allOthers":
                case "oneOfEachType":
                case "leftmostFriendly": case "rightmostFriendly": case "leftNeighbor": case "rightNeighbor": case "deathNeighbors": case "deathrattleNeighbors":
                case "oneOfEachTypeDifferent":
                    return sel;
            }
            throw new FormatException("unknown selector \"" + s + "\"");
        }

        private bool TypeOk(Fight f, ref Minion m) => NoType ? f.Cards[m.Card].Types == 0 : Types == 0 || (f.Cards[m.Card].Types & Types) != 0;

        /// <summary>As <see cref="Pick"/>, but a random kind that finds too few minions without <paramref name="lacking"/> fills
        /// up with the others.</summary>
        public List<MinionRef> PickPreferring(Fight f, EffectContext c, int count, ulong lacking)
        {
            var r = Pick(f, c, count, lacking);
            if (lacking != 0 && r.Count < count)
                foreach (var m in Pick(f, c, int.MaxValue)) if (r.Count < count && !r.Contains(m)) r.Add(m);
            return r;
        }

        /// <summary>The minions it picks now; <paramref name="count"/> for the random kinds, which skip minions that
        /// already have every keyword of <paramref name="lacking"/>, and those at <paramref name="healthNot"/> Health when there
        /// are others: an effect is not spent where it would do nothing (owner, 2026-12-16).</summary>
        public List<MinionRef> Pick(Fight f, EffectContext c, int count = 1, ulong lacking = 0, int healthNot = 0)
        {
            var r = new List<MinionRef>();
            int me = c.Side, them = 1 - c.Side;
            switch (Kind)
            {
                case "self": if (c.SourceAlive) r.Add(new MinionRef(me, c.Source.Uid)); break;
                case "target": if (c.Target.Uid != 0) r.Add(c.Target); break;
                case "other": if (c.Other.Uid != 0) r.Add(c.Other); break;
                case "killer": if (c.Source.KilledBy != 0) r.Add(new MinionRef(c.Source.KilledBy > 0 ? them : me, System.Math.Abs(c.Source.KilledBy))); break;
                case "friendly": All(f, me, -1, r); break;
                case "otherFriendly": All(f, me, c.Source.Uid, r); break;
                case "enemy": All(f, them, -1, r); break;
                case "randomFriendly": Random(f, me, -1, count, r, lacking); break;
                case "randomOtherFriendly": Random(f, me, c.Source.Uid, count, r, lacking); break;
                case "randomDifferentFriendly": Random(f, me, c.Source.Uid, count, r, lacking, c.Source.Card); break;
                case "randomEnemy": Random(f, them, -1, count, r, lacking, healthNot: healthNot); break;
                case "leftmostOtherDeathrattle":
                {
                    var b = f.Board(me);
                    for (int i = 0; i < f.Count(me); i++)
                        if (b[i].Uid != c.Source.Uid && !b[i].Dead && f.HasDeathrattle(me, ref b[i]) && TypeOk(f, ref b[i])) { r.Add(new MinionRef(me, b[i].Uid)); break; }
                    break;
                }
                case "leftmostDifferentDeathrattles":
                {
                    var b = f.Board(me);
                    for (int i = 0; i < f.Count(me) && r.Count < count; i++)
                        if (!b[i].Dead && !f.SameCard(b[i].Card, c.Source.Card) && f.HasDeathrattle(me, ref b[i]) && TypeOk(f, ref b[i])) r.Add(new MinionRef(me, b[i].Uid));
                    break;
                }
                case "allOthers": All(f, me, c.Source.Uid, r); All(f, them, -1, r); break;
                case "rightmostBattlecry": case "rightmostDeathrattle":
                {
                    var b = f.Board(me);
                    for (int i = f.Count(me) - 1; i >= 0; i--)
                    {
                        if (b[i].Dead || !TypeOk(f, ref b[i])) continue;
                        bool has = Kind == "rightmostBattlecry" ? b[i].BattlecryTag : f.HasDeathrattle(me, ref b[i]);
                        if (has) { r.Add(new MinionRef(me, b[i].Uid)); break; }
                    }
                    break;
                }
                case "leftmostBattlecry":
                {
                    var b = f.Board(me);
                    for (int i = 0; i < f.Count(me); i++) if (!b[i].Dead && b[i].BattlecryTag && TypeOk(f, ref b[i])) { r.Add(new MinionRef(me, b[i].Uid)); break; }
                    break;
                }
                case "friendlyRally": All(f, me, -1, r); r.RemoveAll(x => { var m = f.Get(x).Value; var d = f.Cards[m.Card].Def; return !m.RallyTag && (d == null || !d.Has(Trigger.Rally)); }); break;
                case "endsFriendly": All(f, me, -1, r); if (r.Count > 2) r.RemoveRange(1, r.Count - 2); break;
                case "lowestAttackFriendly":
                {
                    All(f, me, -1, r);
                    while (r.Count > count)     // the highest goes, a random one of those that tie
                    {
                        int top = int.MinValue, at = 0, ties = 0;
                        for (int i = 0; i < r.Count; i++)
                        {
                            int a = f.Get(r[i]).Value.Attack;
                            if (a > top) { top = a; at = i; ties = 1; }
                            else if (a == top && f.Random.Next(++ties) == 0) at = i;
                        }
                        r.RemoveAt(at);
                    }
                    break;
                }
                case "leftmostFriendly": case "rightmostFriendly":
                {
                    var b = f.Board(me); int n = f.Count(me);
                    if (Kind == "leftmostFriendly") { for (int i = 0; i < n; i++) if (!b[i].Dead && TypeOk(f, ref b[i])) { r.Add(new MinionRef(me, b[i].Uid)); if (r.Count >= count) break; } }
                    else for (int i = n - 1; i >= 0; i--) if (!b[i].Dead && TypeOk(f, ref b[i])) { r.Add(new MinionRef(me, b[i].Uid)); if (r.Count >= count) break; }
                    break;
                }
                case "leftNeighbor": case "rightNeighbor":
                {
                    int i = c.SourceAlive ? f.IndexOf(me, c.Source.Uid) : -1;
                    if (i < 0) break;
                    int j = Kind == "leftNeighbor" ? i - 1 : i + 1;
                    if (j >= 0 && j < f.Count(me) && !f.Board(me)[j].Dead && TypeOk(f, ref f.Board(me)[j])) r.Add(new MinionRef(me, f.Board(me)[j].Uid));
                    break;
                }
                case "deathNeighbors": case "deathrattleNeighbors":
                {
                    // The minions on either side of the place a dead source left (its slot in the board after removal,
                    // moved on by what its Deathrattle already put there); of the source itself when its Deathrattle was
                    // triggered while it lives (a Monstrous Macaw on a Timewarped Rylak between two Young Muklas: four
                    // cards to the hand, 11 Dec game 634 round 10).
                    var b = f.Board(me); int n = f.Count(me), left, right;
                    if (c.Slot >= 0) { left = c.Slot - 1 - c.Placed; right = c.Slot; }
                    else
                    {
                        int i = c.SourceAlive ? f.IndexOf(me, c.Source.Uid) : -1;
                        if (i < 0) break;
                        left = i - 1; right = i + 1;
                    }
                    bool Ok(int i) => i >= 0 && i < n && !b[i].Dead && (Kind == "deathNeighbors" || (f.HasDeathrattle(me, ref b[i]) && !f.SameCard(b[i].Card, c.Source.Card)));
                    if (Ok(left)) r.Add(new MinionRef(me, b[left].Uid));
                    if (Ok(right)) r.Add(new MinionRef(me, b[right].Uid));
                    while (r.Count > count) r.RemoveAt(f.Random.Next(r.Count));
                    break;
                }
                case "highestHealthEnemy":
                case "highestHealthFriendly":
                {
                    int them2 = Kind == "highestHealthEnemy" ? them : me;
                    var b = f.Board(them2); int best = int.MinValue; var ties = new List<int>();
                    for (int i = 0; i < f.Count(them2); i++)
                    {
                        if (b[i].Dead || !TypeOk(f, ref b[i])) continue;
                        int h = b[i].Health - f.PendingHealth(b[i].Uid);      // deferred buffs not applied yet
                        if (h > best) { best = h; ties.Clear(); }
                        if (h == best) ties.Add(i);
                    }
                    if (ties.Count > 0) r.Add(new MinionRef(them2, b[ties[f.Random.Next(ties.Count)]].Uid));
                    break;
                }
                case "highestAttackFriendly":
                {
                    var b = f.Board(me); int best = int.MinValue; var ties = new List<int>();
                    for (int i = 0; i < f.Count(me); i++)
                    {
                        if (b[i].Dead || !TypeOk(f, ref b[i])) continue;
                        if (b[i].Attack > best) { best = b[i].Attack; ties.Clear(); }
                        if (b[i].Attack == best) ties.Add(i);
                    }
                    if (ties.Count > 0) r.Add(new MinionRef(me, b[ties[f.Random.Next(ties.Count)]].Uid));
                    break;
                }
                case "adjacent":
                {
                    int i = f.IndexOf(me, c.Source.Uid);
                    if (i < 0) break;
                    var b = f.Board(me);
                    if (i > 0 && TypeOk(f, ref b[i - 1])) r.Add(new MinionRef(me, b[i - 1].Uid));
                    if (i + 1 < f.Count(me) && TypeOk(f, ref b[i + 1])) r.Add(new MinionRef(me, b[i + 1].Uid));
                    break;
                }
                case "targetAdjacent":
                {
                    if (c.Target.Uid == 0) break;
                    int s = c.Target.Side, i = f.IndexOf(s, c.Target.Uid);
                    if (i < 0) break;
                    var b = f.Board(s);
                    if (i > 0 && !b[i - 1].Dead) r.Add(new MinionRef(s, b[i - 1].Uid));
                    if (i + 1 < f.Count(s) && !b[i + 1].Dead) r.Add(new MinionRef(s, b[i + 1].Uid));
                    break;
                }
                case "oneOfEachType":
                case "oneOfEachTypeDifferent":
                {
                    var b = f.Board(me);
                    var taken = new HashSet<int>();
                    if (Kind == "oneOfEachTypeDifferent") for (int i = 0; i < f.Count(me); i++) if (f.SameCard(b[i].Card, c.Source.Card)) taken.Add(b[i].Uid);
                    foreach (uint bit in f.TypeBits)
                    {
                        var cand = new List<int>();
                        for (int i = 0; i < f.Count(me); i++)
                            if (!b[i].Dead && !taken.Contains(b[i].Uid) && (f.Cards[b[i].Card].Types & bit) != 0) cand.Add(i);
                        if (cand.Count == 0) continue;
                        int pick = cand[f.Random.Next(cand.Count)];
                        taken.Add(b[pick].Uid);
                        r.Add(new MinionRef(me, b[pick].Uid));
                    }
                    if (count > 1) while (r.Count > count) r.RemoveAt(f.Random.Next(r.Count));
                    break;
                }
            }
            return r;
        }

        private void All(Fight f, int side, int exceptUid, List<MinionRef> r)
        {
            var b = f.Board(side);
            for (int i = 0; i < f.Count(side); i++)
                if (b[i].Uid != exceptUid && !b[i].Dead && TypeOk(f, ref b[i])) r.Add(new MinionRef(side, b[i].Uid));
        }

        private void Random(Fight f, int side, int exceptUid, int count, List<MinionRef> r, ulong lacking = 0, int exceptCard = -1, int healthNot = 0)
        {
            var cand = new List<MinionRef>();
            var b = f.Board(side);
            for (int i = 0; i < f.Count(side); i++)
                if (b[i].Uid != exceptUid && !b[i].Dead && TypeOk(f, ref b[i]) && (lacking == 0 || (b[i].Keywords & lacking) != lacking) && (exceptCard < 0 || !f.SameCard(b[i].Card, exceptCard))) cand.Add(new MinionRef(side, b[i].Uid));
            if (healthNot > 0 && cand.Exists(x => f.Get(x).Value.Health != healthNot)) cand.RemoveAll(x => f.Get(x).Value.Health == healthNot);
            for (int k = 0; k < count && cand.Count > 0; k++)
            {
                int i = f.Random.Next(cand.Count);
                r.Add(cand[i]); cand.RemoveAt(i);
            }
        }
    }
}
