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
        public string IconCard;   // the card whose art stands for it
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
        private const int TagZone = 49, ZonePlay = 1, ZoneHand = 3, CardTypeGame = 1;
        private const int RaceUndead = 11, RaceElemental = 18, RaceQuilboar = 20, RaceAberration = 126;

        // On the Player entity.
        private const int SpellAttack = 3989, SpellHealth = 3990;            // TAVERN_SPELL_*_INCREASE
        private const int ElementalAttack = 4002, ElementalHealth = 4001;    // BACON_ELEMENTAL_BUFF*VALUE
        private const int GemAttack = 1844, GemHealth = 2827;                // BACON_BLOODGEMBUFF*VALUE: on top of the gem's own +1/+1
        private const int GoldNextTurn = 4286;                               // BACON_PLAYER_EXTRA_GOLD_NEXT_TURN
        private const int VolumizerAttack = 4468, VolumizerHealth = 4469;    // BACON_VOLUMIZER_*_BUFF
        private const int LobsterBuff = 4803;                                // BACON_TASTY_LOBSTER_BUFF
        private const int FreeRefreshes = 4536;                              // BACON_FREE_REFRESH_COUNT, on its enchantment

        // Cards that make an effect matter while they are on the board or in hand.
        private static readonly string[] VolumizerCards = { "BG34_170", "BG34_171", "BG34_173", "BG34_176", "BG34_PreMadeChamp_038" };
        private static readonly string[] LobsterCards = { "BG36_202", "BG36_210" };

        public static List<MatchEffect> Read(IGameState g, IList<int> lobbyTribes)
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
                list.Add(new MatchEffect { Id = "gold", IconCard = "BG28_513", Text = Signed(gold) + (maybe > 0 ? " (" + Signed(gold + maybe) + ")" : "") });

            if (lobby(RaceQuilboar))
            {
                int a = me.GetTag(GemAttack), h = me.GetTag(GemHealth);
                if (a != 0 || h != 0) Stats(list, "gem", "BG20_GEM", 1 + a, 1 + h);
            }

            if (lobby(RaceUndead)) Stats(list, "undead", "BG25_007", Sum(ench, "BG25_011pe", Tags.TAG_SCRIPT_DATA_NUM_1), 0, attackOnly: true);

            if (lobby(RaceElemental))
            {
                Stats(list, "elemental", "BG32_841", me.GetTag(ElementalAttack), me.GetTag(ElementalHealth));
                Stats(list, "elementalShop", "BGS_104",
                    Sum(ench, "BG_ShopBuff_Elemental", Tags.TAG_SCRIPT_DATA_NUM_1) + Sum(ench, "BG30_MagicItem_544pe", Tags.TAG_SCRIPT_DATA_NUM_1),
                    Sum(ench, "BG_ShopBuff_Elemental", Tags.TAG_SCRIPT_DATA_NUM_2) + Sum(ench, "BG30_MagicItem_544pe", Tags.TAG_SCRIPT_DATA_NUM_2));
            }

            // The tavern's minions come with extra stats.
            Stats(list, "shop", "BG25_041", Sum(ench, "BG_ShopBuff", Tags.TAG_SCRIPT_DATA_NUM_1), Sum(ench, "BG_ShopBuff", Tags.TAG_SCRIPT_DATA_NUM_2));

            int free = Sum(ench, "Bacon_Free_Refresh_Player_Ench", FreeRefreshes);
            if (free > 0) list.Add(new MatchEffect { Id = "refresh", IconCard = "BGS_116", Text = free.ToString(CultureInfo.InvariantCulture) });

            // The Deity's size, in a lobby that has one.
            if (lobby(RaceAberration))
            {
                int a = me.GetTag(Tags.BACON_OLD_GOD_ATTACK), h = me.GetTag(Tags.BACON_OLD_GOD_HEALTH);
                if (a > 0 || h > 0)
                {
                    int number = 0;      // which Deity: a card's number on the game entity
                    foreach (var e in g.Entities()) if (e.GetTag(Tags.CARDTYPE) == CardTypeGame) { number = e.GetTag(Tags.BACON_GLOBAL_OLD_GOD_DBID); break; }
                    list.Add(new MatchEffect { Id = "deity", IconNumber = number, Text = a + "/" + h });
                }
            }

            // Effects that matter only while their cards are around.
            int va = me.GetTag(VolumizerAttack), vh = me.GetTag(VolumizerHealth), lob = me.GetTag(LobsterBuff);
            if (va != 0 || vh != 0 || lob != 0)
            {
                var mine = OwnCards(g);
                if ((va != 0 || vh != 0) && Has(mine, VolumizerCards)) Stats(list, "volumizer", "BG34_173", va, vh);
                if (lob != 0 && Has(mine, LobsterCards)) Stats(list, "lobster", "BG36_202", 1 + lob, 1 + lob);
            }
            return list;
        }

        private static void Stats(List<MatchEffect> list, string id, string icon, int attack, int health, bool attackOnly = false)
        {
            if (attack == 0 && health == 0) return;
            list.Add(new MatchEffect { Id = id, IconCard = icon, Text = attackOnly ? Signed(attack) : Signed(attack) + "/" + Signed(health) });
        }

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

        // Card ids on the player's board and in hand, golden ones under their base id.
        private static HashSet<string> OwnCards(IGameState g)
        {
            var set = new HashSet<string>();
            int me = g.PlayerId;
            if (me == 0) return set;
            foreach (var e in g.Entities())
            {
                if (e.GetTag(Tags.CONTROLLER) != me || string.IsNullOrEmpty(e.CardId)) continue;
                int zone = e.GetTag(TagZone);
                if (zone != ZonePlay && zone != ZoneHand) continue;
                set.Add(e.CardId.EndsWith("_G", StringComparison.Ordinal) ? e.CardId.Substring(0, e.CardId.Length - 2) : e.CardId);
            }
            return set;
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
