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
            TheirHand(); KeptMinion(); ShotMinion();
            Portraits();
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

        // The minion a Timewarped Graverobber keeps. Ours: the set-aside copy its enchantment names, read with the boards. The
        // opponent's: unknown until the Deathrattle's copy arrives (its card), then as it stands in play, less what it got there.
        private static void KeptMinion()
        {
            Func<int, string, int, int, int, EntitySnap> e = (id, card, type, seat, zone) =>
                new EntitySnap { Id = id, CardId = card, Tags = new Dictionary<int, int> { { 202, type }, { 50, seat }, { 49, zone }, { 263, id } } };
            var all = new List<EntitySnap> { e(1, null, 1, 0, 1), e(2, null, 2, 3, 1), e(3, null, 2, 11, 1),
                e(20, "BG28_309", 4, 3, 6), e(30, "BG37_Giant_825", 4, 3, 1), e(31, "BG37_Giant_825e", 6, 3, 1), e(32, "BG37_Giant_825", 4, 3, 6),
                e(40, "BG37_Giant_825", 4, 11, 1), e(41, "BG37_Giant_825e", 6, 11, 1) };
            Action<int, int, int> tag = (id, t, v) => all.First(x => x.Id == id).Tags[t] = v;
            tag(1, 3533, 1); tag(1, 3534, 1); tag(2, 30, 3); tag(3, 30, 11);
            tag(20, 47, 9); tag(20, 45, 2); tag(31, 40, 30); tag(31, 2, 20); tag(32, 1565, 30);
            tag(40, 1565, 15); tag(41, 40, 40); tag(41, 2, 17);
            var game = new StandaloneGameState();
            Action publish = () => game.Publish(new Snapshot
            {
                GameStateAddr = 1, GameEntityId = 1, LocalPlayerEntityId = 2, OpponentPlayerEntityId = 3, Entities = all.ToDictionary(x => x.Id),
                FightEnchantments = all.Where(x => x.Tags.ContainsKey(40)).GroupBy(x => x.Tags[40]).ToDictionary(x => x.Key, x => x.ToList()),
            });
            publish();
            var capture = new HsbgCardLookup.Game.FightCapture(null);
            Func<HsbgCardLookup.Game.FightSide, string> kept = side =>
            {
                var k = side.Minions.SelectMany(m => m.Enchantments ?? new List<HsbgCardLookup.Game.FightEntity>()).Select(x => x.Stored).FirstOrDefault(); int a;
                return k == null ? "?" : k.Card + (k.Tags.TryGetValue(47, out a) ? " " + a + "/" + k.Tags[45] + " e" + (k.Enchantments?.Count ?? 0) : "");
            };
            var got = new List<string>(); int opened = 0;
            capture.Opened = n => opened++;
            capture.Captured = f => got.Add(kept(f.Mine) + " : " + kept(f.Theirs));
            capture.Begin("test");
            var at = new DateTime(2026, 1, 1);
            capture.Observe(game, 5, at);
            tag(1, 3533, 0);
            capture.Observe(game, 5, at.AddMilliseconds(100));
            capture.Observe(game, 5, at.AddSeconds(1));                 // handed in: theirs unknown
            capture.Observe(game, 5, at.AddSeconds(2));
            all.Add(e(50, "BG28_300", 4, 11, 6)); tag(50, 313, 40); tag(50, 47, 1); tag(50, 45, 1); publish();
            capture.Observe(game, 5, at.AddSeconds(3));                 // the packet is in: its card
            capture.Observe(game, 5, at.AddSeconds(4));
            all.Add(e(51, "EBG_Spell_014e", 6, 11, 1)); tag(51, 40, 50); tag(51, 2, 4); tag(51, 1565, 18);
            all.Add(e(52, "BG25_011e2", 6, 11, 1)); tag(52, 40, 50); tag(52, 2, 3);
            tag(50, 49, 1); tag(50, 1565, 17); tag(50, 47, 8); tag(50, 3669, 1); publish();
            capture.Observe(game, 5, at.AddSeconds(5));                 // coming in
            tag(50, 3669, 0);
            capture.Observe(game, 5, at.AddSeconds(6));                 // in play: 8 Attack, 3 of it its side's Undead bonus
            capture.Observe(game, 5, at.AddSeconds(7));
            string seen = string.Join(" | ", got), want = "BG28_309 9/2 e0 : ? | BG28_309 9/2 e0 : BG28_300 | BG28_309 9/2 e0 : BG28_300 5/1 e1";
            Report("Capture: a Graverobber's kept minion, ours from the start, theirs as the fight shows it",
                seen == want && opened == 1 ? new List<string>() : new List<string> { "handed in (opened " + opened + "): " + seen });
        }

        // Lock and Load beside Frostwolf Fervor: only the first one's minion is the shot, first its card, then with what it had
        // on it when it was stored (6/6 of its card, +6/+6), not what it got as it came in, nor its shot's damage.
        private static void ShotMinion()
        {
            Func<int, string, int, int, int, EntitySnap> e = (id, card, type, seat, zone) =>
                new EntitySnap { Id = id, CardId = card, Tags = new Dictionary<int, int> { { 202, type }, { 50, seat }, { 49, zone }, { 263, id } } };
            var all = new List<EntitySnap> { e(1, null, 1, 0, 1), e(2, null, 2, 3, 1), e(3, null, 2, 11, 1),
                e(30, "BG28_300", 4, 3, 1), e(32, "BG28_300", 4, 3, 6), e(40, "BG21_015", 4, 11, 1),
                e(41, "BG22_HERO_002p", 10, 11, 1), e(42, "BG22_HERO_000p_Alt", 10, 11, 1) };
            Action<int, int, int> tag = (id, t, v) => all.First(x => x.Id == id).Tags[t] = v;
            tag(1, 3533, 1); tag(1, 3534, 1); tag(2, 30, 3); tag(3, 30, 11); tag(32, 1565, 30); tag(40, 1565, 15); tag(42, 4, 17);
            var game = new StandaloneGameState();
            Action publish = () => game.Publish(new Snapshot
            {
                GameStateAddr = 1, GameEntityId = 1, LocalPlayerEntityId = 2, OpponentPlayerEntityId = 3, Entities = all.ToDictionary(x => x.Id),
                FightEnchantments = all.Where(x => x.Tags.ContainsKey(40)).GroupBy(x => x.Tags[40]).ToDictionary(x => x.Key, x => x.ToList()),
            });
            publish();
            var capture = new HsbgCardLookup.Game.FightCapture(null);
            var got = new List<string>();
            capture.Captured = f => got.Add(string.Join(",", (f.Theirs.Made ?? new List<HsbgCardLookup.Game.FightEntity>()).Select(m =>
                m.Card + (m.Tags.ContainsKey(45) ? " " + m.Tags[47] + "/" + m.Tags[45] + " e" + (m.Enchantments?.Count ?? 0) + (m.Tags.ContainsKey(44) ? " damaged" : "") : ""))));
            capture.Begin("test");
            var at = new DateTime(2026, 1, 1);
            capture.Observe(game, 5, at);
            tag(1, 3533, 0);
            capture.Observe(game, 5, at.AddMilliseconds(100));
            capture.Observe(game, 5, at.AddSeconds(1));                 // handed in: the shot unknown
            all.Add(e(50, "BG21_015", 4, 11, 1)); tag(50, 313, 41); tag(50, 47, 4); tag(50, 45, 4);
            all.Add(e(51, "BG37_327", 4, 11, 1)); tag(51, 313, 42); tag(51, 47, 6); tag(51, 45, 6); publish();
            capture.Observe(game, 5, at.AddSeconds(2));                 // the packet is in
            capture.Observe(game, 5, at.AddSeconds(3));
            all.Add(e(52, "BG34_854e", 6, 11, 1)); tag(52, 40, 51); tag(52, 2, 6); tag(52, 3, 6); tag(52, 1565, 18);
            all.Add(e(53, "BG34_Giant_362e2", 6, 11, 1)); tag(53, 40, 51); tag(53, 2, 2); tag(53, 3, 1);
            tag(51, 1565, 17); tag(51, 47, 14); tag(51, 45, 13); tag(51, 44, 7); publish();
            capture.Observe(game, 5, at.AddSeconds(4));                 // in play, after its shot
            capture.Observe(game, 5, at.AddSeconds(5));
            string seen = string.Join(" | ", got);
            Report("Capture: Lock and Load's shot, not Frostwolf Fervor's copy, with the buffs it was stored with",
                seen == " | BG37_327 | BG37_327 12/12 e1" ? new List<string>() : new List<string> { "handed in: " + seen });
        }

        // The opponents' rows, read as in a match. A hero is "<entity> <name> <player> <place>" and what else it has
        // ("play", "dead", "first" = fights first, "mate:<player>"); the portraits are the client's list, by player.
        private static void Portraits()
        {
            Rows("a tie broken mid-round: the tags swapped B and C, their portraits did not move",
                false, "10 A 1 1; 11 B 2 3; 12 C 3 2; 13 D 4 4", "1 2 3 4", "1A 2B 3C 4D");
            Rows("two heroes on one place: both have a row", false, "10 A 1 1; 11 B 2 2; 12 C 3 2; 13 D 4 4", "1 3 2 4", "1A 2C 3B 4D");
            Rows("two heroes on one place, no portraits yet", false, "10 A 1 1; 11 B 2 2; 12 C 3 2; 13 D 4 4", "", "1A 2B 3C 4D");
            Rows("the copy of B an old fight left on C's place", false, "10 A 1 1; 11 B 2 2; 20 B 2 3; 30 C 3 3", "", "1A 2B 3C");
            Rows("a portrait still without its hero: by the tags, not half a list", false, "10 A 1 1; 11 B 2 2; 12 C 3 3; 13 D 4 4", "4 3 1", "1A 2B 3C 4D");
            Rows("a dead player's mark stays on their portrait", false, "10 A 1 1 play; 11 B 2 2; 12 C 3 4; 13 D 4 3 dead", "1 2 3 4", "1A 2B 3C 4D*");
            string duos = "10 A 1 2 mate:2; 11 B 2 2 first mate:1; 12 C 3 1 first mate:4; 13 D 4 1 mate:3; 14 E 5 3 mate:6; 15 F 6 3 first mate:5";
            Rows("Duos: teams as their portraits stand, who fights first on top", true, duos, "1 2 3 4 5 6", "1B 1A 2C 2D 3F 3E");
            Rows("Duos: a portrait missing, so teams by the tags", true, duos, "1 2 3 4 5", "1C 1D 2B 2A 3F 3E");
        }

        private static void Rows(string name, bool duos, string heroes, string portraits, string expected)
        {
            var s = new Snapshot { GameStateAddr = 1 };
            foreach (string hero in heroes.Split(';'))
            {
                var w = hero.Trim().Split(' ');
                var tags = new Dictionary<int, int> { { 30, int.Parse(w[2]) }, { 1373, int.Parse(w[3]) }, { 45, 30 }, { 49, w.Contains("play") ? 1 : 6 } };
                if (w.Contains("dead")) tags[44] = 30;
                if (w.Contains("first")) tags[2975] = 1;
                foreach (string mate in w.Where(x => x.StartsWith("mate:"))) tags[2939] = int.Parse(mate.Substring(5));
                s.Entities[int.Parse(w[0])] = new EntitySnap { Id = int.Parse(w[0]), CardId = w[1], Tags = tags };
            }
            foreach (string p in portraits.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) s.Tiles.Add(new TileSnap { PlayerId = int.Parse(p) });
            var game = new StandaloneGameState();
            game.Publish(s);
            HsbgCardLookup.Host.HostServices.Use(game, new StandaloneMemory(game), null, null);
            var mmr = new HsbgCardLookup.Game.BgMmr(new HsbgCardLookup.Config.PluginConfig(), null, null, card => card);
            var rows = (List<HsbgCardLookup.Ui.LeaderboardOverlay.Row>)typeof(HsbgCardLookup.Game.BgMmr)
                .GetMethod(duos ? "ReadStandingsDuos" : "ReadStandings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(mmr, null);
            string got = string.Join(" ", rows.Select(r => r.Place + r.Name + (r.IsDead ? "*" : "")));
            Report("Portraits: " + name, got == expected ? new List<string>() : new List<string> { got + ", not " + expected });
        }

        private static void Report(string name, List<string> problems)
        {
            if (problems.Count == 0) { _pass++; Console.WriteLine("  ok    " + name); }
            else { _fail++; Console.WriteLine("  FAIL  " + name + ": " + string.Join("; ", problems)); }
        }
    }
}
