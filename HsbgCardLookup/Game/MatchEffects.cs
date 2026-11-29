using System;
using System.Collections.Generic;
using System.Globalization;
using HsbgCardLookup.Host;

namespace HsbgCardLookup.Game
{
    /// <summary>One match-long effect as the effects panel shows it.</summary>
    public sealed class MatchEffect
    {
        public string Id;         // stable: the panel keeps a chip per id
        public string IconCard;   // the card whose art stands for it: one id, or several by commas, the first the card data has
        public int IconNumber;    // …or that card's number (dbf id), when the game names it so
        public string Text;       // "+3/+2", "+2", "4"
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
        private const int RaceUndead = 11, RaceElemental = 18, RaceQuilboar = 20, RaceAll = 26, RaceAberration = 126;

        // On the Player entity.
        private const int SpellAttack = 3989, SpellHealth = 3990;            // TAVERN_SPELL_*_INCREASE
        private const int ElementalAttack = 4002, ElementalHealth = 4001;    // BACON_ELEMENTAL_BUFF*VALUE
        private const int GemAttack = 1844, GemHealth = 2827;                // BACON_BLOODGEMBUFF*VALUE: on top of the gem's own +1/+1
        private const int GoldNextTurn = 4286;                               // BACON_PLAYER_EXTRA_GOLD_NEXT_TURN
        private const int VolumizerAttack = 4468, VolumizerHealth = 4469;    // BACON_VOLUMIZER_*_BUFF
        private const int LobsterBuff = 4803;                                // BACON_TASTY_LOBSTER_BUFF
        private const int FreeRefreshes = 4536;                              // BACON_FREE_REFRESH_COUNT, on its enchantment
        private const int FodderInRefresh = 4664;                            // BACON_FODDERS_IN_REFRESH (HDT reads this one)
        private const int ScriptData3 = 2889;                                // TAG_SCRIPT_DATA_NUM_3

        // An icon must be a card the LIVE card data has: the site's list holds the current season's cards
        // only (1466 against the bundled snapshot's 2777), so a card that rotated out is simply not there
        // and its effect drew an empty circle. Hence the alternatives, and the panel's log line when none is found.
        // Cards that make an effect matter while they are on the board or in hand.
        // A Volumizer magnetized onto a Mech is an enchantment on it ("BG34_170te", "BG34_170t2e": seen on a replay).
        private static readonly string[] VolumizerCards = { "BG34_170", "BG34_171", "BG34_173", "BG34_176", "BG34_PreMadeChamp_038" };
        private static readonly string[] BeetleCards = { "BG28_603", "BG31_801", "BG31_803", "BG31_807", "BG31_808", "BG31_809", "BG32_204", "BG36_209", "BG34_Giant_687", "BG32_MagicItem_860" };
        private const int BeetleAttack = 2, BeetleHealth = 2;                // the token's own size
        private static readonly string[] LobsterCards = { "BG36_202", "BG36_210" };

        /// <param name="keep">Ids of effects to list whether or not their cards are around: in a fight the
        /// minion that made an effect matter may die, and the effect should not leave with it.</param>
        /// <param name="aberration">Whether a card id is an Aberration or an all-type minion (the card data).</param>
        public static List<MatchEffect> Read(IGameState g, IList<int> lobbyTribes, ICollection<string> keep = null, Func<string, bool> aberration = null)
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

            if (lobby(RaceQuilboar))
            {
                int a = me.GetTag(GemAttack), h = me.GetTag(GemHealth);
                if (a != 0 || h != 0) Stats(list, "gem", "BG20_GEM", 1 + a, 1 + h);
            }

            if (lobby(RaceUndead)) Stats(list, "undead", "BG25_011", Sum(ench, "BG25_011pe", Tags.TAG_SCRIPT_DATA_NUM_1), 0, attackOnly: true);

            if (lobby(RaceElemental))
            {
                Stats(list, "elemental", "BG32_841,BG34_Giant_686,BGS_116", me.GetTag(ElementalAttack), me.GetTag(ElementalHealth));
                Stats(list, "elementalShop", "BG28_707,BGS_104,BG21_020,BGS_116",
                    Sum(ench, "BG_ShopBuff_Elemental", Tags.TAG_SCRIPT_DATA_NUM_1) + Sum(ench, "BG30_MagicItem_544pe", Tags.TAG_SCRIPT_DATA_NUM_1),
                    Sum(ench, "BG_ShopBuff_Elemental", Tags.TAG_SCRIPT_DATA_NUM_2) + Sum(ench, "BG30_MagicItem_544pe", Tags.TAG_SCRIPT_DATA_NUM_2));
            }

            // The tavern's minions come with extra stats.
            Stats(list, "shop", "BG28_886,BG27_016,BGS_Treasures_013,BG25_041", Sum(ench, "BG_ShopBuff", Tags.TAG_SCRIPT_DATA_NUM_1), Sum(ench, "BG_ShopBuff", Tags.TAG_SCRIPT_DATA_NUM_2));

            // Smaller buffs of the same kind: a random tavern minion, Whelps, Blood Gem Barrage.
            Stats(list, "shopOne", "BG34_444,BG34_857", Sum(ench, "BG34_854pe", Tags.TAG_SCRIPT_DATA_NUM_1), Sum(ench, "BG34_854pe", Tags.TAG_SCRIPT_DATA_NUM_2));
            Stats(list, "whelp", "BG22_HERO_305t,BG34_402", Sum(ench, "BG34_402pe", Tags.TAG_SCRIPT_DATA_NUM_1), Sum(ench, "BG34_402pe", Tags.TAG_SCRIPT_DATA_NUM_2));
            Stats(list, "barrage", "BG34_689", Sum(ench, "BG34_689e2", Tags.TAG_SCRIPT_DATA_NUM_1), Sum(ench, "BG34_689e2", Tags.TAG_SCRIPT_DATA_NUM_2));

            int free = Sum(ench, "Bacon_Free_Refresh_Player_Ench", FreeRefreshes);
            if (free > 0) list.Add(new MatchEffect { Id = "refresh", IconCard = "BGS_116", Text = free.ToString(CultureInfo.InvariantCulture) });

            // Demon Fodder: how many of the next refreshes will hold one ("add a Fodder to your next 3
            // Refreshes"). The player's "BG35_150pe" keeps the Fodders of each of the next three in its
            // script data 1-3 (as Firestone reads it); the count is how many of those are not zero.
            // Not yet seen in our own dumps (no replay of ours had a Fodder card): the raw values are
            // logged on change, with tag 4664 that HDT reads, to settle it on the first live match.
            int f1 = Sum(ench, "BG35_150pe", Tags.TAG_SCRIPT_DATA_NUM_1), f2 = Sum(ench, "BG35_150pe", Tags.TAG_SCRIPT_DATA_NUM_2), f3 = Sum(ench, "BG35_150pe", ScriptData3);
            int refreshes = (f1 > 0 ? 1 : 0) + (f2 > 0 ? 1 : 0) + (f3 > 0 ? 1 : 0);
            string raw = f1 + "/" + f2 + "/" + f3 + ", tag 4664 player " + me.GetTag(FodderInRefresh) + " ench " + Sum(ench, "BG35_150pe", FodderInRefresh);
            if (raw != _fodderSaid && (f1 + f2 + f3 > 0 || me.GetTag(FodderInRefresh) > 0 || Count(ench, "BG35_150pe") > 0))
            {
                _fodderSaid = raw;
                try { Log?.Invoke("[effects] fodder: BG35_150pe x" + Count(ench, "BG35_150pe") + " script data " + raw); } catch { }
            }
            if (refreshes > 0) list.Add(new MatchEffect { Id = "fodder", IconCard = "BG35_150t,BG35_150", Text = refreshes.ToString(CultureInfo.InvariantCulture) });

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

            // Effects that matter only while their cards are around.
            int va = me.GetTag(VolumizerAttack), vh = me.GetTag(VolumizerHealth), lob = me.GetTag(LobsterBuff);
            int ba = Sum(ench, "BG31_808pe", Tags.TAG_SCRIPT_DATA_NUM_1), bh = Sum(ench, "BG31_808pe", Tags.TAG_SCRIPT_DATA_NUM_2);
            if (va != 0 || vh != 0 || lob != 0 || ba != 0 || bh != 0)
            {
                HashSet<string> board;
                var mine = OwnCards(g, out board);
                if ((va != 0 || vh != 0) && (Kept(keep, "volumizer") || Has(mine, VolumizerCards))) Stats(list, "volumizer", "BG34_170t,BG34_170", va, vh);
                if (lob != 0 && (Kept(keep, "lobster") || Has(mine, LobsterCards))) Stats(list, "lobster", "BG36_202", 2 * (1 + lob), 1 + lob);     // the next lobster gives +2/+1 per step: its own script data read 18/9 at a tag of 8
                // Beetles: the size the next one is summoned with, while something of theirs is on the board.
                if ((ba != 0 || bh != 0) && (Kept(keep, "beetle") || Has(board, BeetleCards)))
                    list.Add(new MatchEffect { Id = "beetle", IconCard = "BG28_603t", Text = (BeetleAttack + ba) + "/" + (BeetleHealth + bh) });
            }
            return list;
        }

        private static void Stats(List<MatchEffect> list, string id, string icon, int attack, int health, bool attackOnly = false)
        {
            if (attack == 0 && health == 0) return;
            list.Add(new MatchEffect { Id = id, IconCard = icon, Text = attackOnly ? Signed(attack) : Signed(attack) + "/" + Signed(health) });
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
