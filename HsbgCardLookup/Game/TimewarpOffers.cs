using System;
using System.Collections.Generic;
using System.Linq;
using HsbgCardLookup.Data;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Game
{
    /// <summary>One card the Timewarped Tavern can put on offer.</summary>
    public sealed class TimewarpCard
    {
        public BgCard Card;
        /// <summary>Its price in Chronum.</summary>
        public int Cost;
        /// <summary>The minion types the game offers it with (tribe values, "Beast"); empty = any lobby.</summary>
        public List<string> Ties = new List<string>();
        public bool IsMinion;
        /// <summary>A "Power of X": the Minor Timewarp's second hero power.</summary>
        public bool HeroPower;
    }

    /// <summary>What a card hands out of a Timewarp's pool ("Discover a 2-Cost minion from the Minor Timewarp").</summary>
    public sealed class TimewarpGift
    {
        public bool Major;
        /// <summary>The prices it picks from; empty = any.</summary>
        public List<int> Costs = new List<int>();
        public bool MinionsOnly;
        public string Key => (Major ? "M" : "m") + string.Join("", Costs) + (MinionsOnly ? "n" : "c");
        /// <summary>Whether a card of that pool is one it can hand out. A second hero power never is.</summary>
        public bool Covers(TimewarpCard c) => c != null && !c.HeroPower && (!MinionsOnly || c.IsMinion) && (Costs.Count == 0 || Costs.Contains(c.Cost));
    }

    /// <summary>The cards tied to one minion type.</summary>
    public sealed class TimewarpGroup
    {
        public string Type;
        public List<TimewarpCard> Cards = new List<TimewarpCard>();
    }

    /// <summary>What a Timewarp can offer this player, sorted the way the panel shows it.</summary>
    public sealed class TimewarpPool
    {
        public bool Major;
        /// <summary>The player's most common type(s), when there are enough of them on the board for the
        /// game to offer at least one card of that type; empty otherwise.</summary>
        public List<TimewarpGroup> Main = new List<TimewarpGroup>();
        /// <summary>The second hero powers (the Minor Timewarp always offers one); empty at the Major
        /// and when the player already has two.</summary>
        public List<TimewarpCard> HeroPowers = new List<TimewarpCard>();
        /// <summary>The lobby's other types.</summary>
        public List<TimewarpGroup> Types = new List<TimewarpGroup>();
        /// <summary>Minions the game offers in any lobby.</summary>
        public List<TimewarpCard> AnyLobby = new List<TimewarpCard>();
        public List<TimewarpCard> Spells = new List<TimewarpCard>();

        public int Count => Main.Sum(g => g.Cards.Count) + HeroPowers.Count + Types.Sum(g => g.Cards.Count) + AnyLobby.Count + Spells.Count;
    }

    /// <summary>
    /// Which cards the Timewarped Tavern can offer, from the game's own card tags (see
    /// docs/research/timewarp-offers.md for where each rule comes from):
    ///   - a card is in the Minor or the Major pool by a tag, and tied to minion types by the same
    ///     tags Bob's tavern has always used (not by its printed type: Timewarped Greenskeeper is a
    ///     Dragon offered in every lobby, Timewarped Graverobber has no type and comes with Undead);
    ///   - a tied card needs one of its types in the lobby;
    ///   - with 2 minions of a type on the board before the Minor (3 before the Major), at least one
    ///     of the three minions offered is tied to the most common type;
    ///   - the Minor always offers one second hero power, never the one the player has.
    /// Pure: no game reads here, so the panel, its settings picture and the checks all run this.
    /// </summary>
    public static class TimewarpOffers
    {
        private static TimewarpRules Rules => TimewarpRules.Current;
        /// <summary>What <see cref="Assets.GameCardTags"/> keeps for this feature.</summary>
        public static int[] Markers => new[] { Rules.CardTags.Timewarped, Rules.CardTags.VisitsTimewarp };

        /// <summary>Minions of one type the player needs for the game to count them "in" it.</summary>
        public static int Threshold(bool major) => major ? Rules.OwnTypeMinions.Major : Rules.OwnTypeMinions.Minor;

        /// <summary>
        /// The pool for one Timewarp. <paramref name="tagsOf"/> answers a card number with the game's tags
        /// (null for a card it doesn't know: the card is left out). <paramref name="lobbyTypes"/> may be
        /// empty (not read yet): then no type is ruled out. <paramref name="boardTypes"/> counts the
        /// player's minions per type; <paramref name="ownHeroPowers"/> are the card numbers of the hero
        /// powers the player has.
        /// </summary>
        public static TimewarpPool Build(CardStore store, Func<int, Dictionary<int, int>> tagsOf, bool major,
            ICollection<string> lobbyTypes, IDictionary<string, int> boardTypes, int boardMinions, bool duos, ICollection<int> ownHeroPowers)
        {
            var pool = new TimewarpPool { Major = major };
            var ct = Rules.CardTags;
            bool gate = lobbyTypes != null && lobbyTypes.Count > 0;
            var cards = new List<TimewarpCard>();
            foreach (var c in store.All)
            {
                if (c.Categories == null || !c.Categories.Contains("timewarped") || !c.Pool) continue;
                if (duos ? c.IsSolosOnly : c.IsDuosOnly) continue;
                var tags = tagsOf(c.Id);
                if (tags == null || !tags.ContainsKey(major ? ct.MajorPool : ct.MinorPool)) continue;
                if (tags.ContainsKey(ct.NeedsFourMinions) && boardMinions < 4) continue;
                int cost;
                var card = new TimewarpCard
                {
                    Card = c, IsMinion = c.CardType == "minion", HeroPower = tags.ContainsKey(ct.HeroPowerOffer),
                    Cost = tags.TryGetValue(ct.Cost, out cost) ? cost : c.ManaCost ?? 0,
                };
                foreach (var tie in Rules.TieTags) if (tags.ContainsKey(tie.Value)) card.Ties.Add(tie.Key);
                if (gate && card.Ties.Count > 0 && !card.Ties.Any(lobbyTypes.Contains)) continue;
                if (card.HeroPower)
                {
                    int grants;
                    if (ownHeroPowers != null && (ownHeroPowers.Count >= 2 || (tags.TryGetValue(ct.GrantsHeroPower, out grants) && ownHeroPowers.Contains(grants)))) continue;
                }
                cards.Add(card);
            }
            cards.Sort((a, b) => a.Cost != b.Cost ? a.Cost.CompareTo(b.Cost) : string.Compare(a.Card.DisplayName, b.Card.DisplayName, StringComparison.CurrentCultureIgnoreCase));

            // The most common type(s) on the board, when there are enough of them.
            var main = new List<string>();
            if (boardTypes != null && boardTypes.Count > 0)
            {
                int top = boardTypes.Values.Max();
                if (top >= Threshold(major))
                    main = boardTypes.Where(kv => kv.Value == top && (!gate || lobbyTypes.Contains(kv.Key))).Select(kv => kv.Key).OrderBy(t => t, StringComparer.Ordinal).ToList();
            }

            var byType = new Dictionary<string, TimewarpGroup>();
            foreach (var card in cards)
            {
                if (card.HeroPower) { pool.HeroPowers.Add(card); continue; }
                if (!card.IsMinion) { pool.Spells.Add(card); continue; }
                if (card.Ties.Count == 0) { pool.AnyLobby.Add(card); continue; }
                // A card tied to two types goes with the player's own type if it is one of them, else with
                // the first of its types the lobby has.
                string type = card.Ties.FirstOrDefault(main.Contains) ?? card.Ties.FirstOrDefault(t => !gate || lobbyTypes.Contains(t));
                TimewarpGroup g;
                if (!byType.TryGetValue(type, out g)) byType[type] = g = new TimewarpGroup { Type = type };
                g.Cards.Add(card);
            }
            foreach (var g in byType.Values.OrderBy(x => x.Type, StringComparer.Ordinal))
                (main.Contains(g.Type) ? pool.Main : pool.Types).Add(g);
            return pool;
        }

        /// <summary>The player's minions per type, counted as the game's own "4 Beasts" does: a minion
        /// of every type counts for each.</summary>
        public static Dictionary<string, int> BoardTypes(IEnumerable<BgCard> minions)
        {
            var counts = new Dictionary<string, int>();
            int all = 0;
            foreach (var c in minions)
            {
                if (c?.MinionTypes == null) continue;
                if (c.MinionTypes.Contains("All")) { all++; continue; }
                foreach (string t in c.MinionTypes)
                    if (!string.IsNullOrEmpty(t)) counts[t] = (counts.TryGetValue(t, out int n) ? n : 0) + 1;
            }
            if (all > 0) foreach (string type in Rules.TieTags.Keys) counts[type] = (counts.TryGetValue(type, out int n) ? n : 0) + all;
            return counts;
        }

        /// <summary>A stand-in for the game's tags from our own card data, for a picture drawn while the
        /// game is closed (a settings preview, an arrange): Tier 3 = the Minor pool, Tier 5 = the Major,
        /// a card's one printed type as its tie. Never for a match: the printed type is wrong for a dozen cards.</summary>
        public static Dictionary<int, int> SiteTags(BgCard c)
        {
            if (c == null) return null;
            var ct = Rules.CardTags;
            var tags = new Dictionary<int, int> { { ct.Timewarped, 1 }, { ct.Cost, c.ManaCost ?? 1 } };
            if (c.Tier == 3) tags[ct.MinorPool] = 1; else if (c.Tier == 5) tags[ct.MajorPool] = 1;
            if (c.ExternalId != null && c.ExternalId.Contains("HeroPowerSpell")) tags[ct.HeroPowerOffer] = 1;
            if (c.MinionTypes != null && c.MinionTypes.Count == 1)
                { int tie; if (Rules.TieTags.TryGetValue(c.MinionTypes[0], out tie)) tags[tie] = 1; }
            return tags;
        }
    }
}
