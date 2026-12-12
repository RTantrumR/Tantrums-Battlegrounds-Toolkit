using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using HsbgCardLookup.Host;
using HsbgCardLookup.Localization;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Game
{
    /// <summary>One match-long effect as the effects panel shows it.</summary>
    public sealed class MatchEffect
    {
        public string Id;         // stable: the panel keeps a chip per id
        public string IconCard;   // the card whose icon stands for it: data\effects\<id>.webp, shipped with the toolkit
        public int IconNumber;    // …or that card's number (dbf id), when the game names it so (the Deity)
        public string Text;       // "+3/+2", "+2", "4"
    }

    /// <summary>One kind of counter as Settings lists it: its icon and an example of its number.</summary>
    public sealed class EffectKind
    {
        public string Id, IconCard;
        private readonly string _sample, _format;
        public EffectKind(string id, string icon, string sample, string format = null) { Id = id; IconCard = icon; _sample = sample; _format = format; }
        /// <summary>The example number, worded in the current language when the counter's text has words.</summary>
        public string Sample => _format == null ? _sample : Strings.F(_format, _sample);
    }

    /// <summary>
    /// The player's match-long effects ("your Tavern spells give an extra +1/+1", "your Undead have
    /// +4 Attack"), read from where the game keeps them: tags on the local Player entity, and the
    /// enchantments attached to it (script data 1 = attack or the count, 2 = health). An effect is
    /// listed only when it has a value AND matters right now: its minion type is in the lobby, or one
    /// of its cards is on the player's board or in hand.
    /// </summary>
    public static class MatchEffects
    {
        public static Action<string> Log;
        private static string _fodderSaid;

        private const int TagZone = 49, ZonePlay = 1, ZoneHand = 3, CardTypeGame = 1, CardTypeMinion = 4, TagCardRace = 200;
        private const int RaceUndead = 11, RaceElemental = 18, RaceBeast = 20, RaceAll = 26, RaceQuilboar = 43, RaceAberration = 126;

        // On the Player entity.
        private const int SpellAttack = 3989, SpellHealth = 3990;            // TAVERN_SPELL_*_INCREASE
        private const int ElementalAttack = 4002, ElementalHealth = 4001;    // BACON_ELEMENTAL_BUFF*VALUE
        private const int GemAttack = 1844, GemHealth = 2827;                // BACON_BLOODGEMBUFF*VALUE: on top of the gem's own +1/+1
        private const int GoldNextTurn = 4286;                               // BACON_PLAYER_EXTRA_GOLD_NEXT_TURN
        private const int Resources = 26, MaxGold = 3148;                    // this turn's gold; its cap (10 until raised; HDT reads 3148 too)
        private const int VolumizerAttack = 4468, VolumizerHealth = 4469;    // BACON_VOLUMIZER_*_BUFF
        private const int LobsterBuff = 4803;                                // BACON_TASTY_LOBSTER_BUFF
        private const int FreeRefreshes = 4536;                              // BACON_FREE_REFRESH_COUNT, on its enchantment
        private const int FodderInRefresh = 4664;                            // BACON_FODDERS_IN_REFRESH (HDT reads this one)
        private const int ScriptData3 = 2889;                                // TAG_SCRIPT_DATA_NUM_3

        // Each effect has ONE icon, the card that is its mechanic, cut and shipped in data\effects
        // (tools/effect-icons.py): no alternatives, since a missing file would be missing whatever the
        // season's card data holds (owner, 2026-11-29).
        // Cards that make an effect matter while they are on the board or in hand.
        // A Volumizer magnetized onto a Mech is an enchantment on it ("BG34_170te", "BG34_170t2e": seen on a replay).
        private static readonly string[] VolumizerCards = { "BG34_170", "BG34_171", "BG34_173", "BG34_176", "BG34_PreMadeChamp_038" };
        private static readonly string[] BeetleCards = { "BG28_603", "BG31_801", "BG31_803", "BG31_807", "BG31_808", "BG31_809", "BG32_204", "BG36_209", "BG34_Giant_687", "BG32_MagicItem_860" };
        private const int BeetleAttack = 2, BeetleHealth = 2;                // the token's own size
        private static readonly string[] LobsterCards = { "BG36_202", "BG36_210" };
        // Ancestral Automatons: the minion itself and what summons one (Auto Assembler, also magnetized as "BG32_172e";
        // Prototype Builder; Automaton Portrait).
        private static readonly string[] AutomatonCards = { "BG_TTN_401", "BG32_172", "BG37_018", "BG30_MagicItem_303" };

        /// <summary>Every counter <see cref="Read"/> can list, in the order Settings shows them. The Deity's
        /// icon here is C'Thun's: in a match it is the lobby's own Deity.</summary>
        public static readonly EffectKind[] Kinds =
        {
            new EffectKind("spell", "BG28_168", "+4/+3"),
            new EffectKind("gold", "BG28_800", "+2 (+5)"),
            new EffectKind("maxGold", "BG28_805", "12", "counters.maxGold.text"),
            new EffectKind("refresh", "BGS_116", "2"),
            new EffectKind("fodder", "BG35_150t", "2"),
            new EffectKind("shop", "BG28_886", "+4/+4"),
            new EffectKind("shopOne", "BG34_444", "+8/+8"),
            new EffectKind("barrage", "BG34_689", "+2/+2"),
            new EffectKind("gem", "BG20_GEM", "+3/+3"),
            new EffectKind("undead", "BG25_011", "+12"),
            new EffectKind("beast", "BG37_320", "+11/+11"),
            new EffectKind("elemental", "BG32_841", "+4/+0"),
            new EffectKind("elementalShop", "BG28_707", "+6/+4"),
            new EffectKind("whelp", "BG22_HERO_305t", "+6/+6"),
            new EffectKind("deity", "BGFYM_000", "14/14"),
            new EffectKind("volumizer", "BG34_170t", "+3/+3"),
            new EffectKind("lobster", "BG36_202", "+8/+4"),
            new EffectKind("beetle", "BG28_603t", "8/6"),
            new EffectKind("ooze", "BG36_305", "+12/+6"),
            new EffectKind("automaton", "BG_TTN_401", "23/14"),
        };

        public static EffectKind Kind(string id)
        {
            foreach (var k in Kinds) if (k.Id == id) return k;
            return null;
        }

        /// <param name="keep">Ids of effects to list whether or not their cards are around: in a fight the
        /// minion that made an effect matter may die, and the effect should not leave with it.</param>
        /// <param name="aberration">Whether a card id is an Aberration or an all-type minion (the card data).</param>
        /// <param name="card">Our card data by card id: the numbers of a card's text (a step of "+2/+1") and its stats.</param>
        public static List<MatchEffect> Read(IGameState g, IList<int> lobbyTribes, ICollection<string> keep = null, Func<string, bool> aberration = null, Func<string, BgCard> card = null)
        {
            var list = new List<MatchEffect>();
            var me = g?.PlayerEntity;
            if (me == null) return list;
            var ench = g.PlayerEnchantments();
            Func<int, bool> lobby = race => lobbyTribes != null && lobbyTribes.Contains(race);

            // Tavern spells' extra stats.
            Stats(list, "spell", "BG28_168", me.GetTag(SpellAttack), me.GetTag(SpellHealth));

            // Gold for the next turn; each Overconfidence may add 3 more (a won or tied fight).
            int gold = me.GetTag(GoldNextTurn), maybe = 3 * Count(ench, "BG28_884e");
            if (gold != 0 || maybe > 0)
                list.Add(new MatchEffect { Id = "gold", IconCard = "BG28_800", Text = Signed(gold) + (maybe > 0 ? " (" + Signed(gold + maybe) + ")" : "") });

            // The most gold a turn can give, once Strike Oil and the like have raised it past 10: shown
            // until the gold per turn has climbed to it (seen live 2026-11-29: a Corrupted Coin set both
            // RESOURCES and 3148 to 12 at once, so nothing showed; HDT's rule is the same).
            int cap = me.GetTag(MaxGold);
            if (cap > 10 && cap > me.GetTag(Resources))
                list.Add(new MatchEffect { Id = "maxGold", IconCard = "BG28_805", Text = Strings.F("counters.maxGold.text", cap.ToString(CultureInfo.InvariantCulture)) });

            if (lobby(RaceQuilboar))
            {
                int a = me.GetTag(GemAttack), h = me.GetTag(GemHealth);
                if (a != 0 || h != 0) Stats(list, "gem", "BG20_GEM", 1 + a, 1 + h);
            }

            if (lobby(RaceUndead)) Stats(list, "undead", "BG25_011", Sum(ench, "BG25_011pe", Tags.TAG_SCRIPT_DATA_NUM_1), 0, attackOnly: true);

            // "Your Beasts have +X/+X this game" (Goldrinn, Goldrinn's Blessing, Elder Moonbeast): the game keeps the total on
            // the Player's BG34_Giant_362pe (script data 1/2; 3/3 then 9/9 after Goldrinn died, live game of 11 Dec).
            if (lobby(RaceBeast)) Stats(list, "beast", "BG37_320", Sum(ench, "BG34_Giant_362pe", Tags.TAG_SCRIPT_DATA_NUM_1), Sum(ench, "BG34_Giant_362pe", Tags.TAG_SCRIPT_DATA_NUM_2));

            if (lobby(RaceElemental))
            {
                Stats(list, "elemental", "BG32_841", me.GetTag(ElementalAttack), me.GetTag(ElementalHealth));
                Stats(list, "elementalShop", "BG28_707",
                    Sum(ench, "BG_ShopBuff_Elemental", Tags.TAG_SCRIPT_DATA_NUM_1) + Sum(ench, "BG30_MagicItem_544pe", Tags.TAG_SCRIPT_DATA_NUM_1),
                    Sum(ench, "BG_ShopBuff_Elemental", Tags.TAG_SCRIPT_DATA_NUM_2) + Sum(ench, "BG30_MagicItem_544pe", Tags.TAG_SCRIPT_DATA_NUM_2));
            }

            // The tavern's minions come with extra stats.
            Stats(list, "shop", "BG28_886", Sum(ench, "BG_ShopBuff", Tags.TAG_SCRIPT_DATA_NUM_1), Sum(ench, "BG_ShopBuff", Tags.TAG_SCRIPT_DATA_NUM_2));

            // Smaller buffs of the same kind: a random tavern minion, Whelps, Blood Gem Barrage.
            Stats(list, "shopOne", "BG34_444", Sum(ench, "BG34_854pe", Tags.TAG_SCRIPT_DATA_NUM_1), Sum(ench, "BG34_854pe", Tags.TAG_SCRIPT_DATA_NUM_2));
            Stats(list, "whelp", "BG22_HERO_305t", Sum(ench, "BG34_402pe", Tags.TAG_SCRIPT_DATA_NUM_1), Sum(ench, "BG34_402pe", Tags.TAG_SCRIPT_DATA_NUM_2));
            Stats(list, "barrage", "BG34_689", Sum(ench, "BG34_689e2", Tags.TAG_SCRIPT_DATA_NUM_1), Sum(ench, "BG34_689e2", Tags.TAG_SCRIPT_DATA_NUM_2));

            int free = Sum(ench, "Bacon_Free_Refresh_Player_Ench", FreeRefreshes);
            if (free > 0) list.Add(new MatchEffect { Id = "refresh", IconCard = "BGS_116", Text = free.ToString(CultureInfo.InvariantCulture) });

            // Demon Fodder: how many Fodders the NEXT refresh will hold ("add a Fodder to your next 3
            // Refreshes", stacking). The player's "BG35_150pe" keeps the Fodders of each of the next three
            // refreshes in its script data 1-3; live logs (2026-11-29) show them shift left on every
            // refresh (4/3/3 -> 3/3/0 -> 3/0/0 -> 0/0/0), so script data 1 is the next one. Tag 4664
            // stayed 0 throughout. The raw values are still logged on change.
            int f1 = Sum(ench, "BG35_150pe", Tags.TAG_SCRIPT_DATA_NUM_1), f2 = Sum(ench, "BG35_150pe", Tags.TAG_SCRIPT_DATA_NUM_2), f3 = Sum(ench, "BG35_150pe", ScriptData3);
            string raw = f1 + "/" + f2 + "/" + f3 + ", tag 4664 player " + me.GetTag(FodderInRefresh) + " ench " + Sum(ench, "BG35_150pe", FodderInRefresh);
            if (raw != _fodderSaid && (f1 + f2 + f3 > 0 || me.GetTag(FodderInRefresh) > 0 || Count(ench, "BG35_150pe") > 0))
            {
                _fodderSaid = raw;
                try { Log?.Invoke("[effects] fodder: BG35_150pe x" + Count(ench, "BG35_150pe") + " script data " + raw); } catch { }
            }
            if (f1 > 0) list.Add(new MatchEffect { Id = "fodder", IconCard = "BG35_150t", Text = f1.ToString(CultureInfo.InvariantCulture) });

            // The Deity's size, in a lobby that has one: once it has grown past its first 1/1, and while an
            // Aberration (or an all-type minion) is on the board. One is enough: Reborn and Deathrattles can
            // summon the Deity several times over (owner, 2026-11-29).
            if (lobby(RaceAberration))
            {
                int a = me.GetTag(Tags.BACON_OLD_GOD_ATTACK), h = me.GetTag(Tags.BACON_OLD_GOD_HEALTH);
                if ((a > 1 || h > 1) && (Kept(keep, "deity") || AberrationOnBoard(g, aberration)))
                {
                    int number = 0;      // which Deity: a card's number on the game entity
                    foreach (var e in g.Entities()) if (e.GetTag(Tags.CARDTYPE) == CardTypeGame) { number = e.GetTag(Tags.BACON_GLOBAL_OLD_GOD_DBID); break; }
                    list.Add(new MatchEffect { Id = "deity", IconNumber = number, Text = a + "/" + h });
                }
            }

            // Growing Ooze: what the next one gives when discarded. The Player's BG36_305pe counts the Oozes discarded this
            // game (script data 1), and each adds the card's own step again: with 5 discarded, the next two gave +12/+6
            // and +14/+7 (an opponent's, 10 Dec game 2382 round 11); ours went 0 -> 1 on its first discard (4 Dec game 3506).
            if (lobby(RaceAberration))
            {
                int oozes = Sum(ench, "BG36_305pe", Tags.TAG_SCRIPT_DATA_NUM_1);
                if (oozes > 0)
                {
                    int sa = 2, sh = 1;
                    Step(card, "BG36_305", ref sa, ref sh);
                    Stats(list, "ooze", "BG36_305", sa * (oozes + 1), sh * (oozes + 1));
                }
            }

            // Effects that matter only while their cards are around.
            int va = me.GetTag(VolumizerAttack), vh = me.GetTag(VolumizerHealth), lob = me.GetTag(LobsterBuff);
            int ba = Sum(ench, "BG31_808pe", Tags.TAG_SCRIPT_DATA_NUM_1), bh = Sum(ench, "BG31_808pe", Tags.TAG_SCRIPT_DATA_NUM_2);
            // Ancestral Automatons summoned this game: the Player's BG_TTN_401pe, script data 1. The next one comes at its
            // base size plus one step per Automaton before it (5 Dec game 4133, steps of +3/+2 then: 6/6, 9/8, 12/10, 18/14).
            int autos = Sum(ench, "BG_TTN_401pe", Tags.TAG_SCRIPT_DATA_NUM_1);
            if (va != 0 || vh != 0 || lob != 0 || ba != 0 || bh != 0 || autos > 0)
            {
                HashSet<string> board;
                var mine = OwnCards(g, out board);
                if ((va != 0 || vh != 0) && (Kept(keep, "volumizer") || Has(mine, VolumizerCards))) Stats(list, "volumizer", "BG34_170t", va, vh);
                if (lob != 0 && (Kept(keep, "lobster") || Has(mine, LobsterCards))) Stats(list, "lobster", "BG36_202", 2 * (1 + lob), 1 + lob);     // the next lobster gives +2/+1 per step: its own script data read 18/9 at a tag of 8
                // Beetles: the size the next one is summoned with, while something of theirs is on the board.
                if ((ba != 0 || bh != 0) && (Kept(keep, "beetle") || Has(board, BeetleCards)))
                    list.Add(new MatchEffect { Id = "beetle", IconCard = "BG28_603t", Text = (BeetleAttack + ba) + "/" + (BeetleHealth + bh) });
                // Automatons: the size the next one comes with, while one or a card that summons one is on the board or in hand.
                if (autos > 0 && (Kept(keep, "automaton") || Has(mine, AutomatonCards)))
                {
                    var auto = card?.Invoke("BG_TTN_401");
                    int sa = 4, sh = 2;
                    Step(card, "BG_TTN_401", ref sa, ref sh);
                    list.Add(new MatchEffect { Id = "automaton", IconCard = "BG_TTN_401", Text = ((auto?.Attack ?? 3) + sa * autos) + "/" + ((auto?.Health ?? 4) + sh * autos) });
                }
            }
            return list;
        }

        private static void Stats(List<MatchEffect> list, string id, string icon, int attack, int health, bool attackOnly = false)
        {
            if (attack == 0 && health == 0) return;
            list.Add(new MatchEffect { Id = id, IconCard = icon, Text = attackOnly ? Signed(attack) : Signed(attack) + "/" + Signed(health) });
        }

        // The first "+A/+H" of a card's English text ("give your minions +2/+1"), kept as it is when the text has none.
        private static readonly Regex StatStep = new Regex(@"\+(\d+)/\+(\d+)", RegexOptions.Compiled);
        private static void Step(Func<string, BgCard> card, string id, ref int attack, ref int health)
        {
            string text = null;
            try { text = card?.Invoke(id)?.Text; } catch { }
            var m = StatStep.Match(Regex.Replace(text ?? "", "<[^>]+>", ""));
            if (!m.Success) return;
            attack = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            health = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        }

        private static bool Kept(ICollection<string> keep, string id) => keep != null && keep.Contains(id);

        private static string Signed(int v) => (v >= 0 ? "+" : "") + v.ToString(CultureInfo.InvariantCulture);

        private static int Sum(IList<IGameEntity> ench, string card, int tag)
        {
            int sum = 0;
            foreach (var e in ench) if (e.CardId == card) sum += e.GetTag(tag);
            return sum;
        }

        private static int Count(IList<IGameEntity> ench, string card)
        {
            int n = 0;
            foreach (var e in ench) if (e.CardId == card) n++;
            return n;
        }

        // Card ids on the player's board and in hand (and of what is attached to the board's minions),
        // golden ones under their base id; <paramref name="board"/> is the part that is in play.
        private static HashSet<string> OwnCards(IGameState g, out HashSet<string> board)
        {
            var set = new HashSet<string>();
            board = new HashSet<string>();
            int me = g.PlayerId;
            if (me == 0) return set;
            foreach (var e in g.Entities())
            {
                if (e.GetTag(Tags.CONTROLLER) != me || string.IsNullOrEmpty(e.CardId)) continue;
                int zone = e.GetTag(TagZone);
                if (zone != ZonePlay && zone != ZoneHand) continue;
                string id = e.CardId.EndsWith("_G", StringComparison.Ordinal) ? e.CardId.Substring(0, e.CardId.Length - 2) : e.CardId;
                set.Add(id);
                if (zone != ZonePlay) continue;
                board.Add(id);
                foreach (string on in g.EnchantmentsOf(e.Id)) { set.Add(on); board.Add(on); }
            }
            return set;
        }

        // An Aberration or an all-type minion on the player's board: its race tag, or its card's types.
        private static bool AberrationOnBoard(IGameState g, Func<string, bool> aberration)
        {
            int me = g.PlayerId;
            if (me == 0) return false;
            foreach (var e in g.Entities())
            {
                if (e.GetTag(Tags.CONTROLLER) != me || e.GetTag(TagZone) != ZonePlay || e.GetTag(Tags.CARDTYPE) != CardTypeMinion) continue;
                int race = e.GetTag(TagCardRace);
                if (race == RaceAberration || race == RaceAll) return true;
                if (aberration == null || string.IsNullOrEmpty(e.CardId)) continue;
                string id = e.CardId.EndsWith("_G", StringComparison.Ordinal) ? e.CardId.Substring(0, e.CardId.Length - 2) : e.CardId;
                if (aberration(id)) return true;
            }
            return false;
        }

        // A card itself, or one made from it (a token "BG34_170t2").
        private static bool Has(HashSet<string> mine, string[] cards)
        {
            foreach (string id in mine)
                foreach (string c in cards)
                    if (id.StartsWith(c, StringComparison.Ordinal)) return true;
            return false;
        }
    }
}
