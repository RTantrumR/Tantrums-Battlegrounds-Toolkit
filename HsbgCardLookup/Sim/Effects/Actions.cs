using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace HsbgCardLookup.Sim.Effects
{
    // One class per action; a definition names it by its key: { "buff": "friendly:Beast", "atk": "n1", "hp": "n2" }.
    // Every number is a Value (Values.cs). "times" on an action repeats it.

    internal static class A
    {
        public static Value V(JObject o, string key, CompileContext c, Value def = null) =>
            o[key] == null ? def : Definitions.Lit(Value.Parse(o[key], c.Text), c, o);
        public static Selector S(JObject o, string key, CompileContext c) => Selector.Parse((string)o[key], c.TypeBit);
        public static int Eval(Value v, Fight f, EffectContext ctx) => v == null ? 0 : v.Eval(f, ctx.Side, ref ctx.Source, ctx);
    }

    /// <summary>{ "summon": "&lt;card id&gt;" | "child:N", "count": v, "atk": v, "hp": v } — in the dead source's place, else
    /// to its right. A golden source summons the golden token. "atk"/"hp" replace the token's stats. "giveBonusKeywords":
    /// the new minion is then given the source's Bonus Keywords as they are at that moment (Prototype Builder).
    /// "attackTarget": the new minion attacks the trigger's target at once (Jailbird Juggernaut's Golem); "attacks": it attacks at
    /// once, as in its turn (Broodmother's Whelp).</summary>
    [EffectAction("summon")]
    public sealed class Summon : EffectAction
    {
        private int _card; private Value _count, _atk, _hp, _addAtk, _addHp, _times; private bool _copyBest, _golden, _giveBonus, _attackTarget, _attacks, _atEnd;
        private readonly List<EffectAction> _excess = new List<EffectAction>();
        public override void Configure(JObject o, CompileContext c)
        {
            _golden = (bool?)o["golden"] ?? c.Golden;
            _card = c.Token((string)o["summon"], _golden);
            _count = A.V(o, "count", c, Value.One); _atk = A.V(o, "atk", c); _hp = A.V(o, "hp", c); _times = A.V(o, "times", c, Value.One);
            _addAtk = A.V(o, "addAtk", c); _addHp = A.V(o, "addHp", c);
            _copyBest = (bool?)o["copyBest"] ?? false; _giveBonus = (bool?)o["giveBonusKeywords"] ?? false;
            _attackTarget = (bool?)o["attackTarget"] ?? false; _attacks = (bool?)o["attacks"] ?? false;
            _atEnd = (bool?)o["atEnd"] ?? false;      // at the side's right end, not beside the source
            foreach (JObject a in (JArray)o["excess"] ?? new JArray()) _excess.Add(Definitions.Action(a, c));
        }
        public override void Run(Fight f, EffectContext c)
        {
            int n = A.Eval(_count, f, c) * A.Eval(_times, f, c);
            for (int i = 0; i < n; i++)
            {
                var m = f.FreshFor(c.Side, _card);
                // "atk"/"hp" replace the card's own stats; the side's "this game" bonuses stay on top (U'cha's Monkey came
                // out at its 42/42 and then got the Beast bonus: 45/45, game 28 of 1 Dec). "addAtk"/"addHp": "give it
                // this minion's Attack" on top of the token's own (Underrot Infestor's 1/1 Tentacles: 1 + its Attack).
                var own = f.Cards[_card];
                if (_atk != null) m.Attack = A.Eval(_atk, f, c) + (m.Attack - own.Attack);
                if (_hp != null) m.Health = m.MaxHealth = A.Eval(_hp, f, c) + (m.Health - own.Health);
                if (_addAtk != null) m.Attack += A.Eval(_addAtk, f, c);
                if (_addHp != null) { m.Health += A.Eval(_addHp, f, c); m.MaxHealth = m.Health; }
                if (_giveBonus || _attackTarget || _attacks) m.Uid = f.NewUid();
                int slot = c.Slot;
                if (_atEnd) c.Slot = f.Count(c.Side);
                bool placed = f.SummonFor(c, m);
                if (_atEnd) c.Slot = slot;
                if (!placed) { foreach (var a in _excess) a.Run(f, c); continue; }
                if (_giveBonus)
                {
                    var src = f.Get(new MinionRef(c.Side, c.Source.Uid));
                    ulong bonus = src.HasValue ? src.Value.Keywords & f.BonusKeywords : 0;
                    if (bonus != 0) f.GiveKeyword(new MinionRef(c.Side, m.Uid), bonus);
                }
                if (_attackTarget && c.Target.Uid != 0) f.AttackNow(new MinionRef(c.Side, m.Uid), c.Target);
                if (_attacks) f.AttackOutOfTurn(new MinionRef(c.Side, m.Uid));
                // "copyBest": a card whose copies grow with each one summoned (Ancestral Automaton) — the new one
                // matches the strongest copy on the board once the others have grown.
                if (_copyBest && !f.HasGameCount(c.Side, _card)) f.MatchBestCopy(c.Side, _card);   // the count gives it exactly when known
            }
        }
    }

    /// <summary>{ "buff": selector, "atk": v, "hp": v, "count": v (random kinds) } — stats for the rest of the fight.
    /// From a Tavern spell, the side's Tavern spell bonus is added. "deferred": the game gathers these into one
    /// enchantment applied later, so "highest Health" picks don't see them until the next attack (Saronite Colossus).
    /// "having": only those with that keyword ("your minions with Divine Shield"). "card": only that card ("your Flighty Scouts"). "keep": it is the minion's own "has +X/+Y
    /// for each ... this game (wherever this is)", which a Reborn copy has too.
    /// "keyword": given with the stats; a random pick then goes to minions without it as long as there are any (Amber
    /// Guardian: 19 of 19 recorded picks with both kinds of Dragon on the board).</summary>
    [EffectAction("buff")]
    public sealed class Buff : EffectAction
    {
        private Selector _sel; private Value _atk, _hp, _count, _times; private bool _spell, _deferred, _keep; private ulong _keyword, _having; private string _card;
        public override void Configure(JObject o, CompileContext c)
        {
            _sel = A.S(o, "buff", c); _atk = A.V(o, "atk", c); _hp = A.V(o, "hp", c);
            _count = A.V(o, "count", c, Value.One); _times = A.V(o, "times", c, Value.One);
            _spell = (bool?)o["tavernSpell"] ?? false; _deferred = (bool?)o["deferred"] ?? false;
            if (o["having"] != null) { _having = c.Keywords.Bit((string)o["having"]); if (_having == 0) throw new FormatException(c.CardId + ": unknown keyword " + o["having"]); }
            _card = (string)o["card"];
            _keep = (bool?)o["keep"] ?? false;      // its own "this game (wherever this is)" bonus: its Reborn copy has it too (Timewarped Duke)
            if (o["keyword"] != null) { _keyword = c.Keywords.Bit((string)o["keyword"]); if (_keyword == 0) throw new FormatException(c.CardId + ": unknown keyword " + o["keyword"]); }
        }
        public override void Run(Fight f, EffectContext c)
        {
            int atk = A.Eval(_atk, f, c), hp = A.Eval(_hp, f, c);
            if (_spell || c.TavernSpell) { atk += f.Player(c.Side).SpellAtk; hp += f.Player(c.Side).SpellHp; }
            for (int t = A.Eval(_times, f, c); t > 0; t--)
            {
                if (c.HandKey != 0 && _sel.Kind == "self") { f.BuffHand(c.Side, c.HandKey, atk, hp, _keep); continue; }     // a card that acts from the hand
                    foreach (var r in _sel.PickPreferring(f, c, A.Eval(_count, f, c), _keyword)) { if (_having != 0 && !(f.Get(r)?.Has(_having) ?? false)) continue; if (_card != null && !f.IsCard(r, _card)) continue; f.Buff(r, atk, hp); if (_keep) f.Keep(r, atk, hp); if (_deferred) f.AddPendingHealth(r.Uid, hp); if (_keyword != 0) f.GiveKeyword(r, _keyword); }
                f.GainsDone();
            }
        }
    }

    /// <summary>{ "give": selector, "keyword": id, "count": v } — "keywords": [ids], all of them to each minion picked.</summary>
    [EffectAction("give")]
    public sealed class Give : EffectAction
    {
        private Selector _sel; private ulong _bit; private Value _count;
        public override void Configure(JObject o, CompileContext c)
        {
            _sel = A.S(o, "give", c);
            foreach (var k in (JArray)o["keywords"] ?? new JArray(o["keyword"]))
            {
                ulong bit = c.Keywords.Bit((string)k);
                if (bit == 0) throw new FormatException(c.CardId + ": unknown keyword " + k);
                _bit |= bit;
            }
            _count = A.V(o, "count", c, Value.One);
        }
        // A random pick goes to a minion without the keyword: Mummifier gave Reborn to one without it in 79 of 81
        // recorded deaths where both kinds were alive, and nothing when all had it (20 of 20).
        public override void Run(Fight f, EffectContext c) { foreach (var r in _sel.Pick(f, c, A.Eval(_count, f, c), _bit)) f.GiveKeyword(r, _bit); }
    }

    /// <summary>{ "bonusKeyword": selector, "count": v } — a random Bonus Keyword (keywords.json "bonus") it lacks, count times.</summary>
    [EffectAction("bonusKeyword")]
    public sealed class BonusKeyword : EffectAction
    {
        private Selector _sel; private Value _count;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "bonusKeyword", c); _count = A.V(o, "count", c, Value.One); }
        public override void Run(Fight f, EffectContext c)
        {
            int n = A.Eval(_count, f, c);
            foreach (var r in _sel.Pick(f, c)) for (int i = 0; i < n; i++) f.GiveRandomBonusKeyword(r);
        }
    }

    /// <summary>{ "removeBonusKeywords": selector }</summary>
    [EffectAction("removeBonusKeywords")]
    public sealed class RemoveBonusKeywords : EffectAction
    {
        private Selector _sel; private ulong _only;
        // "keywords": only these ("Remove Taunt, Reborn, and Resilient from the target"), else every Bonus Keyword.
        public override void Configure(JObject o, CompileContext c)
        {
            _sel = A.S(o, "removeBonusKeywords", c);
            foreach (var k in (JArray)o["keywords"] ?? new JArray())
            {
                ulong bit = c.Keywords.Bit((string)k);
                if (bit == 0) throw new FormatException(c.CardId + ": unknown keyword " + k);
                _only |= bit;
            }
        }
        public override void Run(Fight f, EffectContext c)
        {
            foreach (var r in _sel.Pick(f, c)) { if (_only != 0) f.RemoveKeywords(r, _only); else f.RemoveBonusKeywords(r); }
        }
    }

    /// <summary>{ "attackNow": selector } — each attacks at once, as in its turn, one after the other, with the deaths of one
    /// attack resolved before the next; a minion that is gone by then doesn't (Wingmen).</summary>
    [EffectAction("attackNow")]
    public sealed class AttackNow : EffectAction
    {
        private Selector _sel;
        public override void Configure(JObject o, CompileContext c) => _sel = A.S(o, "attackNow", c);
        public override void Run(Fight f, EffectContext c) { foreach (var r in _sel.Pick(f, c)) f.AttackOutOfTurn(r); }
    }

    /// <summary>{ "destroy": selector }</summary>
    [EffectAction("destroy")]
    public sealed class Destroy : EffectAction
    {
        private Selector _sel;
        public override void Configure(JObject o, CompileContext c) => _sel = A.S(o, "destroy", c);
        public override void Run(Fight f, EffectContext c) { foreach (var r in _sel.Pick(f, c)) f.Destroy(r); }
    }

    /// <summary>{ "damage": selector, "amount": v, "times": v } — damage from the source (not an attack). "perDead": "Mech" — once for
    /// each of the side's minions of that type that died this combat.</summary>
    [EffectAction("damage")]
    public sealed class DealDamage : EffectAction
    {
        private Selector _sel; private Value _amount, _times, _count; private uint _perDead;
        public override void Configure(JObject o, CompileContext c)
        {
            _sel = A.S(o, "damage", c); _amount = A.V(o, "amount", c); _times = A.V(o, "times", c, Value.One); _count = A.V(o, "count", c);
            if (o["perDead"] != null) { _perDead = c.TypeBit((string)o["perDead"]); if (_perDead == 0) throw new FormatException(c.CardId + ": unknown type " + o["perDead"]); }
        }
        public override void Run(Fight f, EffectContext c)
        {
            for (int t = A.Eval(_times, f, c) * (_perDead == 0 ? 1 : f.DeadCount(c.Side, _perDead)); t > 0; t--)
            {
                int amount = A.Eval(_amount, f, c);
                var all = _sel.Pick(f, c, _count == null ? 1 : A.Eval(_count, f, c));
                if (_count != null) { int n = A.Eval(_count, f, c); while (all.Count > n) all.RemoveAt(f.Random.Next(all.Count)); }
                foreach (var r in all) f.EffectDamage(c, r, amount);
            }
        }
    }

    /// <summary>{ "triggerDeathrattles": selector, "times": v }</summary>
    [EffectAction("triggerDeathrattles")]
    public sealed class TriggerDeathrattles : EffectAction
    {
        private Selector _sel; private Value _times, _count;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "triggerDeathrattles", c); _times = A.V(o, "times", c, Value.One); _count = A.V(o, "count", c, Value.One); }
        public override void Run(Fight f, EffectContext c)
        {
            int n = A.Eval(_times, f, c);
            foreach (var r in _sel.Pick(f, c, A.Eval(_count, f, c))) for (int i = 0; i < n; i++) f.TriggerDeathrattles(r);
        }
    }

    /// <summary>{ "bloodGems": selector, "count": v } — each gem gives the side's Blood Gem stats.</summary>
    [EffectAction("bloodGems")]
    public sealed class BloodGems : EffectAction
    {
        private Selector _sel; private Value _count;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "bloodGems", c); _count = A.V(o, "count", c, Value.One); }
        public override void Run(Fight f, EffectContext c)
        {
            var p = f.Player(c.Side); int n = A.Eval(_count, f, c);
            foreach (var r in _sel.Pick(f, c))
                for (int k = 0; k < n; k++) { f.Buff(r, p.GemAtk, p.GemHp); f.GemPlayed(r); }
        }
    }

    /// <summary>{ "heroDamage": v } — damage to the side's own hero, inside the fight.</summary>
    [EffectAction("heroDamage")]
    public sealed class HeroDamage : EffectAction
    {
        private Value _amount;
        public override void Configure(JObject o, CompileContext c) => _amount = A.V(o, "heroDamage", c);
        public override void Run(Fight f, EffectContext c) => f.HeroDamaged(c.Side, A.Eval(_amount, f, c));
    }

    /// <summary>{ "gemBonus": true, "atk": v, "hp": v } — the side's Blood Gems give more from now on.</summary>
    [EffectAction("gemBonus")]
    public sealed class GemBonus : EffectAction
    {
        private Value _atk, _hp;
        public override void Configure(JObject o, CompileContext c) { _atk = A.V(o, "atk", c); _hp = A.V(o, "hp", c); }
        public override void Run(Fight f, EffectContext c) { var p = f.Player(c.Side); p.GemAtk += A.Eval(_atk, f, c); p.GemHp += A.Eval(_hp, f, c); }
    }

    /// <summary>{ "typeBonus": "Beast", "atk": v, "hp": v } — the side's minions of that type have more "this game,
    /// wherever they are": the ones summoned later in the fight get it too (pair it with a buff for those on the board).
    /// "standing": it is what the side's minions have in play only (Hammer of Twilight): a card in the hand has it once it comes in.</summary>
    [EffectAction("typeBonus")]
    public sealed class TypeBonus : EffectAction
    {
        private uint _type; private Value _atk, _hp; private bool _standing;
        public override void Configure(JObject o, CompileContext c)
        {
            _atk = A.V(o, "atk", c); _hp = A.V(o, "hp", c); _standing = (bool?)o["standing"] ?? false;
            if ((string)o["typeBonus"] == "any") return;           // every minion, any type or none
            _type = c.TypeBit((string)o["typeBonus"]); if (_type == 0) throw new FormatException(c.CardId + ": unknown type " + o["typeBonus"]);
        }
        public override void Run(Fight f, EffectContext c)
        {
            int atk = A.Eval(_atk, f, c), hp = A.Eval(_hp, f, c);
            // A Tavern spell's comes with the side's Tavern spell bonus: a Goldrinn's Blessing of +1/+1 with a bonus of +0/+2
            // raised the side's Beast total by +1/+3 (1 Dec game 28).
            if (c.TavernSpell) { atk += f.Player(c.Side).SpellAtk; hp += f.Player(c.Side).SpellHp; }
            if (_standing) f.Player(c.Side).AddStanding(_type, atk, hp);
            else if (_type == 0) f.AddAnyBonus(c.Side, atk, hp);
            else f.AddTypeBonus(c.Side, _type, atk, hp);
        }
    }

    /// <summary>{ "spellBonus": true, "atk": v, "hp": v } — the side's Tavern spells give more from now on.</summary>
    [EffectAction("spellBonus")]
    public sealed class SpellBonus : EffectAction
    {
        private Value _atk, _hp;
        public override void Configure(JObject o, CompileContext c) { _atk = A.V(o, "atk", c); _hp = A.V(o, "hp", c); }
        public override void Run(Fight f, EffectContext c) { var p = f.Player(c.Side); p.SpellAtk += A.Eval(_atk, f, c); p.SpellHp += A.Eval(_hp, f, c); }
    }

    /// <summary>{ "buffDeity": true, "atk": v, "hp": v } — the side's Deity: on the board if awake, and its waking stats.</summary>
    [EffectAction("buffDeity")]
    public sealed class BuffDeity : EffectAction
    {
        private Value _atk, _hp;
        public override void Configure(JObject o, CompileContext c) { _atk = A.V(o, "atk", c); _hp = A.V(o, "hp", c); }
        public override void Run(Fight f, EffectContext c) => f.BuffDeity(c.Side, A.Eval(_atk, f, c), A.Eval(_hp, f, c));
    }

    /// <summary>{ "gainAttackOf": selector, "times": v } — the source gains that minion's Attack (golden: "double").</summary>
    [EffectAction("gainAttackOf")]
    public sealed class GainAttackOf : EffectAction
    {
        private Selector _sel; private Value _times;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "gainAttackOf", c); _times = A.V(o, "times", c, Value.One); }
        public override void Run(Fight f, EffectContext c)
        {
            if (!c.SourceAlive) return;
            int gain = 0, k = A.Eval(_times, f, c);
            foreach (var r in _sel.Pick(f, c)) { var m = f.Get(r); if (m.HasValue) gain += m.Value.Attack * k; }
            f.Buff(new MinionRef(c.Side, c.Source.Uid), gain, 0);
        }
    }

    /// <summary>{ "attackToHealth": selector, "goldenTargets": selector } — each gains Health equal to its own Attack (Master Gadrin).</summary>
    [EffectAction("attackToHealth")]
    public sealed class AttackToHealth : EffectAction
    {
        private Selector _sel;
        public override void Configure(JObject o, CompileContext c) => _sel = A.S(o, c.Golden && o["goldenTargets"] != null ? "goldenTargets" : "attackToHealth", c);
        public override void Run(Fight f, EffectContext c) { foreach (var r in _sel.Pick(f, c)) { var m = f.Get(r); if (m.HasValue) f.Buff(r, 0, m.Value.Attack); } }
    }

    /// <summary>{ "doubleAttack": selector, "times": v } — its Attack is multiplied by times+1 ("double" 2, golden "triple" 3).</summary>
    [EffectAction("multiplyAttack")]
    public sealed class MultiplyAttack : EffectAction
    {
        private Selector _sel; private Value _factor;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "multiplyAttack", c); _factor = A.V(o, "factor", c); }
        public override void Run(Fight f, EffectContext c)
        {
            int k = A.Eval(_factor, f, c);
            foreach (var r in _sel.Pick(f, c)) { var m = f.Get(r); if (m.HasValue) f.Buff(r, m.Value.Attack * (k - 1), 0); }
        }
    }

    /// <summary>{ "multiplyHealth": selector, "factor": v, "card": id } — its full Health is multiplied ("card": only that card's).</summary>
    [EffectAction("multiplyHealth")]
    public sealed class MultiplyHealth : EffectAction
    {
        private Selector _sel; private Value _factor; private string _card;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "multiplyHealth", c); _factor = A.V(o, "factor", c); _card = (string)o["card"]; }
        public override void Run(Fight f, EffectContext c)
        {
            int k = A.Eval(_factor, f, c);
            foreach (var r in _sel.Pick(f, c)) { var m = f.Get(r); if (m.HasValue && (_card == null || f.IsCard(r, _card))) f.Buff(r, 0, Math.Max(m.Value.MaxHealth, m.Value.Health) * (k - 1)); }
        }
    }

    /// <summary>{ "gainHalfAttackAsHealth": selector } — each gains Health equal to half its Attack, rounded up (Bronze Timepiece: 53
    /// gave 27, 71 gave 36 and 66 gave 33, 24 Nov game 1103 rounds 11 and 13).</summary>
    [EffectAction("gainHalfAttackAsHealth")]
    public sealed class GainHalfAttackAsHealth : EffectAction
    {
        private Selector _sel;
        public override void Configure(JObject o, CompileContext c) => _sel = A.S(o, "gainHalfAttackAsHealth", c);
        public override void Run(Fight f, EffectContext c)
        {
            foreach (var r in _sel.Pick(f, c)) { var m = f.Get(r); if (m.HasValue) f.Buff(r, 0, (m.Value.Attack + 1) / 2); }
        }
    }

    /// <summary>{ "cast": "&lt;spell id&gt;", "times": v, "by": "you" | "minion", "on": selector } — the spell's own actions (spells.json), from the
    /// source. "by" is who casts it, read from the caster's text: "Cast X" without a subject = the player ("you", the
    /// default: Timecap'n Hooktail 14 of 14, Living Azerite 80 of 80), "this casts X" / "it casts X" = the minion: the spell
    /// acts in full, and nothing that says "you cast" reacts (Sha of Fear 0 of 6, Spell Siphon 0 of 140). "on": the minion it is cast on.</summary>
    [EffectAction("cast")]
    public sealed class Cast : EffectAction
    {
        private Spell _spell; private Value _times; private bool _you; private Selector _on;
        public override void Configure(JObject o, CompileContext c)
        {
            _spell = c.Spell((string)o["cast"]); _times = A.V(o, "times", c, Value.One);
            string by = (string)o["by"] ?? "you"; _you = by == "you";
            if (!_you && by != "minion") throw new FormatException(c.CardId + ": cast by " + by);
            if (o["on"] != null) _on = A.S(o, "on", c);
        }
        public override void Run(Fight f, EffectContext c)
        {
            var on = default(MinionRef); int runs = A.Eval(_times, f, c);
            if (_on != null)
            {
                var picked = _on.Pick(f, c); if (picked.Count == 0) return;
                on = picked[0]; if (_you) runs *= f.TargetedSpellRuns(c.Side);
            }
            if (_you && _spell.TavernSpell) runs += A.Eval(_times, f, c) * f.TavernSpellMore(c.Side);
            bool keep = c.TavernSpell; c.TavernSpell = _spell.TavernSpell;
            for (int t = runs; t > 0; t--)
            {
                f.SpellCast(c.Side, _spell, _you, on, after: false);
                foreach (var a in _spell.Actions) a.Run(f, c);
                f.SpellCast(c.Side, _spell, _you, on, after: true);
            }
            c.TavernSpell = keep;
        }
    }

    /// <summary>{ "excessDamage": "targetAdjacent", "count": v } — the attack's excess damage to that many of the
    /// target's neighbours (random when fewer are asked than there are).</summary>
    [EffectAction("excessDamage")]
    public sealed class ExcessDamage : EffectAction
    {
        private Selector _sel; private Value _count;
        public override void Configure(JObject o, CompileContext c) { _sel = A.S(o, "excessDamage", c); _count = A.V(o, "count", c, Value.One); }
        public override void Run(Fight f, EffectContext c)
        {
            if (c.Excess <= 0) return;
            var all = _sel.Pick(f, c);
            int n = A.Eval(_count, f, c);
            while (all.Count > n) all.RemoveAt(f.Random.Next(all.Count));
            foreach (var r in all) f.EffectDamage(c, r, c.Excess);
        }
    }
}
