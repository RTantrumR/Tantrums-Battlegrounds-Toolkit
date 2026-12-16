using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HsbgCardLookup.Sim;

namespace Toolkit.Standalone
{
    /// <summary>
    /// The core's rule tests (--sim-tests): small boards whose outcome follows from the rules alone, each
    /// worked out by hand in its comment. A failure names the rule that broke.
    /// </summary>
    internal static class SimTests
    {
        private static SimData _data;
        private static int _pass, _fail;

        public static int Run()
        {
            _data = SimData.Load();
            Outcome("1/1 vs 1/1 trade: always a tie", B("1/1"), B("1/1"), tie: 1);
            Outcome("2/2 (tier 2) beats 1/1; damage = hero tier 3 + minion tier 2", B("2/2 t2"), B("1/1"), win: 1, dealt: 5, ourTier: 3);
            Outcome("damage is capped: tier 6 + 3 x tier 6 = 24, cap 15", B("9/9 t6", "9/9 t6", "9/9 t6"), B("1/1"), win: 1, dealt: 15, ourTier: 6, cap: 15);
            // They have more minions, so they attack first: their 2/1 trades with ours and their 0/1 is left.
            Outcome("the side with more minions attacks first", B("2/1"), B("2/1", "0/1"), loss: 1);
            Outcome("nobody can attack: a tie with no attacks", B("0/1"), B("0/1"), tie: 1, attacks: 0);
            // Their 1/1s attack our Divine Shield first (they have more): two charges absorb both of their hits.
            Outcome("Divine Shield with 2 charges takes two hits", B("1/1 divineShield:2"), B("1/1", "1/1"), win: 1);
            Outcome("Divine Shield with 1 charge takes one hit", B("1/1 divineShield"), B("1/1", "1/1"), tie: 1);
            // Their left 1/3 hits our 1/2 (now 1/1) and dies to poison; ours then attacks the other 1/3.
            Outcome("Poisonous kills every time it deals damage", B("1/2 poisonous"), B("1/3", "1/3"), tie: 1);
            Outcome("Venomous is spent on its first kill", B("1/2 venomous"), B("1/3", "1/3"), loss: 1);
            Outcome("Reborn comes back once at 1 health", B("1/1 reborn"), B("1/1", "1/1"), tie: 1);
            // They start: a taunt 1/1 hits our 2/4 (2/3) and dies. Windfury kills the other taunt (2/2), then must
            // attack their Resilient 3/2 itself: it takes 2 -> 1 and kills ours. Without Windfury their 3/2 attacks
            // instead, takes the full 2 as the attacker, and the two trade.
            Outcome("Windfury attacks twice in its turn", B("2/4 windfury"), B("1/1 taunt", "1/1 taunt", "3/2 resilient"), loss: 1);
            Outcome("without Windfury the same board ties", B("2/4"), B("1/1 taunt", "1/1 taunt", "3/2 resilient"), tie: 1);
            // A 0-attack Resilient 0/7 takes 4 -> 2 per attack: four attacks instead of two.
            Outcome("Resilient halves attack damage, rounded up", B("4/1"), B("0/7 resilient"), win: 1, attacks: 4);
            Outcome("Resilient does not halve what it takes as the attacker", B("0/8"), B("4/7 resilient"), loss: 1, attacks: 2);
            Targets("Taunt: only the Taunt minion can be picked", B("1/1", "1/1 taunt", "1/1"), new[] { 1 });
            Targets("Stealth: the Stealth minion can't be picked", B("1/1 stealth", "1/1"), new[] { 1 });
            Targets("Stealth: when all are stealthed, any can be picked", B("1/1 stealth", "1/1 stealth"), new[] { 0, 1 });
            Targets("Taunt with Stealth: the visible Taunt", B("1/1 taunt,stealth", "1/1 taunt", "1/1"), new[] { 1 });
            Targets("Taunt with Stealth, no other Taunt: the Taunt draws no attack", B("1/1 taunt,stealth", "1/1", "1/1"), new[] { 1, 2 });
            ShopSpell();
            TheirHand();
            Console.WriteLine();
            Console.WriteLine(_pass + " passed, " + _fail + " failed");
            return _fail == 0 ? 0 : 1;
        }

        // "atk/hp t<tier> kw1,kw2[:charges]" → a minion on its own card (base = the given stats and keywords).
        private static string[] B(params string[] m) => m;

        private static SimInput Input(string[] ours, string[] theirs, int ourTier, int cap)
        {
            var input = new SimInput { DamageCap = cap };
            var sides = new[] { ours, theirs };
            for (int s = 0; s < 2; s++)
            {
                foreach (string spec in sides[s])
                {
                    var parts = spec.Split(' ');
                    var st = parts[0].Split('/');
                    var m = new Minion { Attack = int.Parse(st[0], CultureInfo.InvariantCulture), Health = int.Parse(st[1], CultureInfo.InvariantCulture), Tier = 1 };
                    foreach (string p in parts.Skip(1))
                    {
                        if (p[0] == 't' && char.IsDigit(p[1])) { m.Tier = int.Parse(p.Substring(1), CultureInfo.InvariantCulture); continue; }
                        foreach (string kw in p.Split(','))
                        {
                            var kv = kw.Split(':');
                            ulong bit = _data.Keywords.Bit(kv[0]);
                            if (bit == 0) throw new ArgumentException("no keyword " + kv[0]);
                            m.Keywords |= bit;
                            if (kv[0] == "divineShield") m.Shields = kv.Length > 1 ? int.Parse(kv[1], CultureInfo.InvariantCulture) : 1;
                        }
                    }
                    input.Cards.Add(new SimCard { Id = spec, Name = spec, Attack = m.Attack, Health = m.Health, Tier = m.Tier, Keywords = m.Keywords });
                    m.Card = input.Cards.Count - 1;
                    input.Sides[s].Board.Add(m);
                }
            }
            input.Sides[0].HeroTier = ourTier; input.Sides[1].HeroTier = 1;
            return input;
        }

        private static void Outcome(string name, string[] ours, string[] theirs, double win = 0, double tie = 0, double loss = 0,
            int dealt = -1, int ourTier = 1, int cap = 0, int attacks = -1)
        {
            var input = Input(ours, theirs, ourTier, cap);
            var r = Runner.Run(input, _data, 2000, 1, 10000, 3);
            var problems = new List<string>();
            if (Math.Abs(r.Win - win) > 0.001 || Math.Abs(r.Tie - tie) > 0.001 || Math.Abs(r.Loss - loss) > 0.001)
                problems.Add(string.Format(CultureInfo.InvariantCulture, "W/T/L {0:0.000}/{1:0.000}/{2:0.000}, expected {3}/{4}/{5}", r.Win, r.Tie, r.Loss, win, tie, loss));
            if (dealt >= 0 && Math.Abs(r.AvgDealt - dealt) > 0.001) problems.Add("damage " + r.AvgDealt.ToString("0.00", CultureInfo.InvariantCulture) + ", expected " + dealt);
            if (attacks >= 0)
            {
                var f = new Fight(input, _data, 5); f.Run();
                if (f.AttacksLastRun != attacks) problems.Add("attacks " + f.AttacksLastRun + ", expected " + attacks);
            }
            Report(name, problems);
        }

        private static void Targets(string name, string[] defenders, int[] allowed)
        {
            var input = Input(new[] { "1/1" }, defenders, 1, 0);
            var f = new Fight(input, _data, 9);
            f.Reset();
            var seen = new HashSet<int>();
            for (int k = 0; k < 500; k++) seen.Add(f.PickTarget(1));
            var problems = new List<string>();
            if (!seen.SetEquals(allowed)) problems.Add("picked {" + string.Join(",", seen.OrderBy(x => x)) + "}, expected {" + string.Join(",", allowed) + "}");
            Report(name, problems);
        }

        // The fight capture over a made-up setup: the opponent's seat (Bob's too) holds an Upper Hand waiting in the Secret
        // zone and, as the next shop's spell, a Brood of Nozdormu lying in play. Only the first is the opponent's.
        private static void ShopSpell()
        {
            Func<int, string, int, int, int, EntitySnap> e = (id, card, type, seat, zone) =>
                new EntitySnap { Id = id, CardId = card, Tags = new Dictionary<int, int> { { 202, type }, { 50, seat }, { 49, zone } } };
            var all = new[] { e(1, null, 1, 0, 1), e(2, null, 2, 3, 1), e(3, null, 2, 11, 1), e(10, "BG28_573", 5, 11, 7), e(11, "BG34_889", 42, 11, 1) };
            all[0].Tags[3533] = 1;                                      // the boards are being laid out
            all[1].Tags[30] = 3; all[2].Tags[30] = 11;
            var game = new StandaloneGameState();
            game.Publish(new Snapshot { GameStateAddr = 1, GameEntityId = 1, LocalPlayerEntityId = 2, OpponentPlayerEntityId = 3, Entities = all.ToDictionary(x => x.Id) });
            var capture = new HsbgCardLookup.Game.FightCapture(null);
            HsbgCardLookup.Game.RecordedFight got = null;
            capture.Captured = f => got = f;
            capture.Begin("test");
            capture.Observe(game, 5, new DateTime(2026, 1, 1));
            all[0].Tags[3533] = 0;
            capture.Observe(game, 5, new DateTime(2026, 1, 1));
            capture.Observe(game, 5, new DateTime(2026, 1, 1).AddSeconds(1));
            string others = got == null ? "no fight" : string.Join(",", got.Theirs.Others.Select(o => o.Card));
            Report("Capture: the next shop's spell is not the opponent's card", others == "BG28_573" ? new List<string>() : new List<string> { "the opponent's cards: " + others });
        }

        // The opponent's hand: a gem seen set aside under our seat before it was handed over hidden, and a card whose copy was
        // not caught. It counts as a blank card, and is known once the fight shows it.
        private static void TheirHand()
        {
            Func<int, string, int, int, int, EntitySnap> e = (id, card, type, seat, zone) =>
                new EntitySnap { Id = id, CardId = card, Tags = new Dictionary<int, int> { { 202, type }, { 50, seat }, { 49, zone }, { 263, id } } };
            var all = new[] { e(1, null, 1, 0, 1), e(2, null, 2, 3, 1), e(3, null, 2, 11, 1), e(20, "BG20_GEM", 5, 3, 6), e(21, "", 0, 11, 3) };
            all[0].Tags[3533] = 1; all[0].Tags[3534] = 1;               // the boards are being laid out, the fight is on
            all[1].Tags[30] = 3; all[2].Tags[30] = 11;
            var game = new StandaloneGameState();
            game.Publish(new Snapshot { GameStateAddr = 1, GameEntityId = 1, LocalPlayerEntityId = 2, OpponentPlayerEntityId = 3, Entities = all.ToDictionary(x => x.Id) });
            var capture = new HsbgCardLookup.Game.FightCapture(null);
            var hands = new List<string>();
            capture.Captured = f => hands.Add(string.Join(",", (f.Theirs.Hand ?? new List<HsbgCardLookup.Game.FightEntity>()).Select(h => h.Card == "" ? "?" : h.Card)));
            capture.Begin("test");
            var at = new DateTime(2026, 1, 1);
            capture.Observe(game, 5, at);
            all[3].CardId = ""; all[3].Tags[50] = 11; all[3].Tags[49] = 3;
            capture.Observe(game, 5, at.AddMilliseconds(100));
            all[0].Tags[3533] = 0;
            capture.Observe(game, 5, at.AddMilliseconds(200));
            capture.Observe(game, 5, at.AddSeconds(1));                 // handed in
            capture.Observe(game, 5, at.AddSeconds(2));
            all[4].CardId = "BG36_305"; all[4].Tags[49] = 4;
            capture.Observe(game, 5, at.AddSeconds(3));                 // the discarded card shows
            capture.Observe(game, 5, at.AddSeconds(4));
            string got = string.Join(" | ", hands);
            Report("Capture: an unseen card of the opponent's hand is a blank one until the fight shows it", got == "BG20_GEM,? | BG20_GEM,BG36_305" ? new List<string>() : new List<string> { "hands handed in: " + got });
        }

        private static void Report(string name, List<string> problems)
        {
            if (problems.Count == 0) { _pass++; Console.WriteLine("  ok    " + name); }
            else { _fail++; Console.WriteLine("  FAIL  " + name + ": " + string.Join("; ", problems)); }
        }
    }
}
