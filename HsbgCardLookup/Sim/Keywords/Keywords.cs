using System;
using Newtonsoft.Json.Linq;

namespace HsbgCardLookup.Sim.Keywords
{
    // One class per keyword rule; data/sim/keywords.json names them and gives their numbers.

    /// <summary>An attack must pick a Taunt minion when the defenders it may pick include one.</summary>
    [KeywordRule("Taunt")]
    public sealed class Taunt : KeywordRule
    {
        public override int FilterTargets(Fight f, int side, int mask)
        {
            int taunts = f.MaskWith(side, Bit) & mask;
            return taunts != 0 ? taunts : mask;
        }
    }

    /// <summary>Can't be picked as an attack's target until it attacks. Assumed: when only Stealth minions are
    /// left they can be picked (no fight is left stuck); not checked against a recorded fight.</summary>
    [KeywordRule("Stealth")]
    public sealed class Stealth : KeywordRule
    {
        public override int FilterTargets(Fight f, int side, int mask)
        {
            int open = mask & ~f.MaskWith(side, Bit);
            return open != 0 ? open : mask;
        }
        public override void OnAttack(Fight f, ref Minion attacker) => attacker.Keywords &= ~Bit;
    }

    /// <summary>Takes the next hit of any size for nothing, once per charge; it is lost with its last charge.</summary>
    [KeywordRule("DivineShield")]
    public sealed class DivineShield : KeywordRule
    {
        public override void BeforeDamage(Fight f, int side, ref Minion target, ref Damage d)
        {
            if (d.Amount <= 0) return;
            int prevented = d.Amount;
            d.Amount = 0;
            bool lost = --target.Shields <= 0;
            if (lost) { target.Shields = 0; target.Keywords &= ~Bit; }
            f.ShieldHit(side, ref target, prevented, lost);
        }
    }

    /// <summary>Windfury and Mega-Windfury: more attacks in the minion's turn.</summary>
    [KeywordRule("ExtraAttacks")]
    public sealed class ExtraAttacks : KeywordRule
    {
        private int _attacks = 1;
        public override void Configure(JObject p) => _attacks = (int)p["attacks"];
        public override int Attacks => _attacks;
    }

    /// <summary>Poisonous and Venomous: any damage it deals to a minion destroys it. Venomous is spent doing so.</summary>
    [KeywordRule("Poison")]
    public sealed class Poison : KeywordRule
    {
        private bool _spent;
        public override void Configure(JObject p) => _spent = (bool)p["spent"];
        public override void AfterDealing(Fight f, int side, int index, int targetSide, int targetIndex, int dealt)
        {
            if (dealt <= 0) return;
            f.KillByPoison(targetSide, targetIndex, side, index);
            if (_spent) f.Board(side)[index].Keywords &= ~Bit;
        }
    }

    /// <summary>Comes back once, in its place, as its card with set health and its card's other keywords.</summary>
    [KeywordRule("Reborn")]
    public sealed class Reborn : KeywordRule
    {
        private int _health = 1;
        public override void Configure(JObject p) => _health = (int)p["health"];
        public override void OnDeath(Fight f, int side, ref Minion dead, ref int pos)
        {
            var copy = f.FreshFor(side, dead.Card, dead.Tier);
            // "This game (wherever this is)" bonuses still count: a Reborn Ancestral Automaton came back at 1 plus its
            // count's Health (1 and 3 Dec: 9/5, 21/13, 48/31 at counts 2, 6 and 15), a Reborn Monstrous Macaw at 1 plus
            // its side's Beast bonus (+1/+3: 5/4, game 28 of 1 Dec).
            // Back at 1 Health by damage: its max Health stays the card's (a Reborn Timewarped Spawn of N'Zoth had Health 7
            // with 6 damage and gave its Deity +7/+7, live game of 4 Dec 14:41 round 10).
            int fullHealth = copy.MaxHealth;
            copy.Health = _health + f.FreshHealthBonus(side, copy.Card);
            copy.MaxHealth = Math.Max(fullHealth, copy.Health);
            f.KeepGameCount(ref copy, dead);
            // Its own "has +X/+Y for each ... this game (wherever this is)" comes back with it, on top of the 1 Health.
            if (dead.KeepAtk != 0 || dead.KeepHp != 0)
            {
                copy.Attack += dead.KeepAtk; copy.Health += dead.KeepHp; copy.MaxHealth += dead.KeepHp;
                copy.KeepAtk = dead.KeepAtk; copy.KeepHp = dead.KeepHp;
            }
            if (dead.Card == f.Player(side).DeityCard) f.DeityBack(side, ref copy);
            // Timewarped Hag's gift and Persisting Horror: back with full Health and enchantments: its stats, the keywords it
            // had, those it has lost too (a used Divine Shield with its charges), its script data.
            if (dead.FullReborn) { copy.SpellAtk = dead.SpellAtk; copy.SpellHp = dead.SpellHp; copy.Left = dead.Left; copy.LeftAtk = dead.LeftAtk; copy.LeftHp = dead.LeftHp; copy.Attack = dead.Attack; copy.Health = copy.MaxHealth = Math.Max(dead.MaxHealth, 1); f.WholeKeywords(ref dead, ref copy); copy.TakeGrants(ref dead); copy.Sd1 = dead.Sd1; copy.Sd2 = dead.Sd2; copy.DeathrattleTag = dead.DeathrattleTag; copy.RallyTag = dead.RallyTag; }
            copy.Keywords &= ~Bit;
            // Left of the attack cursor when the dead minion stood there: in game 210427 of 1 Dec round 7 a Reborn Duke
            // came back left of the cursor and the Necromancer next to it attacked next.
            if (f.SummonCounted(side, pos, copy, f.DyingLeftOfCursor, reborn: true)) pos++;
        }
    }

    /// <summary>Takes half damage, rounded up, from attacks against it; full damage from everything else.</summary>
    [KeywordRule("Resilient")]
    public sealed class Resilient : KeywordRule
    {
        private int _divisor = 2;
        public override void Configure(JObject p) => _divisor = (int)p["divisor"];
        public override void BeforeDamage(Fight f, int side, ref Minion target, ref Damage d)
        {
            if (d.Defending && d.Amount > 0) d.Amount = (d.Amount + _divisor - 1) / _divisor;
        }
    }
}
