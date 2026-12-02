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
        public int Times = 1;          // how many times the trigger fired (Titus) — the effect repeats
        public int Placed;             // summons already put to the right of a living source
        public bool TavernSpell;       // a Tavern spell's actions are running (its buffs get the side's bonus)
        public int Excess;             // an attack's damage beyond what killed its target
    }

    /// <summary>
    /// Picks minions for an action. Written "kind[:Type]", kinds:
    ///   self · target · other (the trigger's minion) · killer
    ///   friendly · otherFriendly · enemy — all of them, optionally of one minion type
    ///   randomFriendly · randomOtherFriendly · randomEnemy — one (actions may ask for more with "count")
    ///   leftmostOtherDeathrattle · highestHealthEnemy · highestHealthFriendly · adjacent (to the source) · targetAdjacent
    ///   allOthers — every minion on both sides but the source
    ///   oneOfEachType — a random friendly minion of each type on the board
    /// </summary>
    public sealed class Selector
    {
        public string Kind;
        public uint Types;              // 0 = any
        public string Source;

        public static Selector Parse(string s, Func<string, uint> typeBit)
        {
            var parts = s.Split(':');
            var sel = new Selector { Kind = parts[0], Source = s };
            if (parts.Length > 1) { sel.Types = typeBit(parts[1]); if (sel.Types == 0) throw new FormatException("unknown minion type in \"" + s + "\""); }
            switch (sel.Kind)
            {
                case "self": case "target": case "other": case "killer":
                case "friendly": case "otherFriendly": case "enemy":
                case "randomFriendly": case "randomOtherFriendly": case "randomEnemy":
                case "leftmostOtherDeathrattle": case "highestHealthEnemy": case "highestHealthFriendly": case "adjacent": case "targetAdjacent":
                case "allOthers":
                case "oneOfEachType":
                    return sel;
            }
            throw new FormatException("unknown selector \"" + s + "\"");
        }

        private bool TypeOk(Fight f, ref Minion m) => Types == 0 || (f.Cards[m.Card].Types & Types) != 0;

        /// <summary>The minions it picks now; <paramref name="count"/> for the random kinds.</summary>
        public List<MinionRef> Pick(Fight f, EffectContext c, int count = 1)
        {
            var r = new List<MinionRef>();
            int me = c.Side, them = 1 - c.Side;
            switch (Kind)
            {
                case "self": if (c.SourceAlive) r.Add(new MinionRef(me, c.Source.Uid)); break;
                case "target": if (c.Target.Uid != 0) r.Add(c.Target); break;
                case "other": if (c.Other.Uid != 0) r.Add(c.Other); break;
                case "killer": if (c.Source.KilledBy != 0) r.Add(new MinionRef(them, c.Source.KilledBy)); break;
                case "friendly": All(f, me, -1, r); break;
                case "otherFriendly": All(f, me, c.Source.Uid, r); break;
                case "enemy": All(f, them, -1, r); break;
                case "randomFriendly": Random(f, me, -1, count, r); break;
                case "randomOtherFriendly": Random(f, me, c.Source.Uid, count, r); break;
                case "randomEnemy": Random(f, them, -1, count, r); break;
                case "leftmostOtherDeathrattle":
                {
                    var b = f.Board(me);
                    for (int i = 0; i < f.Count(me); i++)
                        if (b[i].Uid != c.Source.Uid && !b[i].Dead && f.HasDeathrattle(me, ref b[i]) && TypeOk(f, ref b[i])) { r.Add(new MinionRef(me, b[i].Uid)); break; }
                    break;
                }
                case "allOthers": All(f, me, c.Source.Uid, r); All(f, them, -1, r); break;
                case "highestHealthEnemy":
                case "highestHealthFriendly":
                {
                    int them2 = Kind == "highestHealthEnemy" ? them : me;
                    var b = f.Board(them2); int best = int.MinValue; var ties = new List<int>();
                    for (int i = 0; i < f.Count(them2); i++)
                    {
                        if (b[i].Dead || !TypeOk(f, ref b[i])) continue;
                        if (b[i].Health > best) { best = b[i].Health; ties.Clear(); }
                        if (b[i].Health == best) ties.Add(i);
                    }
                    if (ties.Count > 0) r.Add(new MinionRef(them2, b[ties[f.Random.Next(ties.Count)]].Uid));
                    break;
                }
                case "adjacent":
                {
                    int i = f.IndexOf(me, c.Source.Uid);
                    if (i < 0) break;
                    var b = f.Board(me);
                    if (i > 0) r.Add(new MinionRef(me, b[i - 1].Uid));
                    if (i + 1 < f.Count(me)) r.Add(new MinionRef(me, b[i + 1].Uid));
                    break;
                }
                case "targetAdjacent":
                {
                    if (c.Target.Uid == 0) break;
                    int s = c.Target.Side, i = f.IndexOf(s, c.Target.Uid);
                    if (i < 0) break;
                    var b = f.Board(s);
                    if (i > 0) r.Add(new MinionRef(s, b[i - 1].Uid));
                    if (i + 1 < f.Count(s)) r.Add(new MinionRef(s, b[i + 1].Uid));
                    break;
                }
                case "oneOfEachType":
                {
                    var b = f.Board(me);
                    var taken = new HashSet<int>();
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

        private void Random(Fight f, int side, int exceptUid, int count, List<MinionRef> r)
        {
            var cand = new List<MinionRef>();
            All(f, side, exceptUid, cand);
            for (int k = 0; k < count && cand.Count > 0; k++)
            {
                int i = f.Random.Next(cand.Count);
                r.Add(cand[i]); cand.RemoveAt(i);
            }
        }
    }
}
