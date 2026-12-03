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
        public const int TagTimewarped = 4408, TagMinorPool = 4466, TagMajorPool = 4467;
        public const int TagHeroPowerOffer = 4502, TagGrantsHeroPower = 2519, TagNeedsFourMinions = 4539, TagCost = 48;
        /// <summary>On a hero power that visits a Timewarp by itself ("On Turn 8, visit the Major Timewarp").</summary>
        public const int TagVisitsTimewarp = 4480;
        /// <summary>What <see cref="Assets.GameCardTags"/> keeps for this feature.</summary>
        public static readonly int[] Markers = { TagTimewarped, TagVisitsTimewarp };

        // Tag → the type a card is offered with. Ten are the old BACON_SUBSET_* tags; Aberration's has no name yet.
        private static readonly KeyValuePair<int, string>[] TieTags =
        {
            new KeyValuePair<int, string>(4757, "Aberration"), new KeyValuePair<int, string>(1594, "Beast"),
            new KeyValuePair<int, string>(1593, "Demon"), new KeyValuePair<int, string>(1591, "Dragon"),
            new KeyValuePair<int, string>(1688, "Elemental"), new KeyValuePair<int, string>(1595, "Mech"),
            new KeyValuePair<int, string>(1592, "Murloc"), new KeyValuePair<int, string>(2272, "Naga"),
            new KeyValuePair<int, string>(1596, "Pirate"), new KeyValuePair<int, string>(1845, "Quilboar"),
            new KeyValuePair<int, string>(2347, "Undead"),
        };

        /// <summary>Minions of one type the player needs for the game to count them "in" it.</summary>
        public static int Threshold(bool major) => major ? 3 : 2;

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
            bool gate = lobbyTypes != null && lobbyTypes.Count > 0;
            var cards = new List<TimewarpCard>();
            foreach (var c in store.All)
            {
                if (c.Categories == null || !c.Categories.Contains("timewarped") || !c.Pool) continue;
                if (duos ? c.IsSolosOnly : c.IsDuosOnly) continue;
                var tags = tagsOf(c.Id);
                if (tags == null || !tags.ContainsKey(major ? TagMajorPool : TagMinorPool)) continue;
                if (tags.ContainsKey(TagNeedsFourMinions) && boardMinions < 4) continue;
                int cost;
                var card = new TimewarpCard
                {
                    Card = c, IsMinion = c.CardType == "minion", HeroPower = tags.ContainsKey(TagHeroPowerOffer),
                    Cost = tags.TryGetValue(TagCost, out cost) ? cost : c.ManaCost ?? 0,
                };
                foreach (var tie in TieTags) if (tags.ContainsKey(tie.Key)) card.Ties.Add(tie.Value);
                if (gate && card.Ties.Count > 0 && !card.Ties.Any(lobbyTypes.Contains)) continue;
                if (card.HeroPower)
                {
                    int grants;
                    if (ownHeroPowers != null && (ownHeroPowers.Count >= 2 || (tags.TryGetValue(TagGrantsHeroPower, out grants) && ownHeroPowers.Contains(grants)))) continue;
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
            if (all > 0) foreach (var tie in TieTags) counts[tie.Value] = (counts.TryGetValue(tie.Value, out int n) ? n : 0) + all;
            return counts;
        }

        /// <summary>A stand-in for the game's tags from our own card data, for a picture drawn while the
        /// game is closed (a settings preview, an arrange): Tier 3 = the Minor pool, Tier 5 = the Major,
        /// a card's one printed type as its tie. Never for a match: the printed type is wrong for a dozen cards.</summary>
        public static Dictionary<int, int> SiteTags(BgCard c)
        {
            if (c == null) return null;
            var tags = new Dictionary<int, int> { { TagTimewarped, 1 }, { TagCost, c.ManaCost ?? 1 } };
            if (c.Tier == 3) tags[TagMinorPool] = 1; else if (c.Tier == 5) tags[TagMajorPool] = 1;
            if (c.ExternalId != null && c.ExternalId.Contains("HeroPowerSpell")) tags[TagHeroPowerOffer] = 1;
            if (c.MinionTypes != null && c.MinionTypes.Count == 1)
                foreach (var tie in TieTags) if (tie.Value == c.MinionTypes[0]) tags[tie.Key] = 1;
            return tags;
        }

        /// <summary>
        /// What a card hands out of a Timewarp's pool, read from its English text: "a 2-Cost minion from the
        /// Minor Timewarp", "a 1-Cost and 2-Cost minion from the Minor Timewarp", "a random 1-Cost card from
        /// the Major Timewarp", "2 Minor Timewarped minions". Null when the text says no such thing.
        /// </summary>
        public static TimewarpGift Gives(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf("Timewarp", StringComparison.Ordinal) < 0) return null;
            // The text carries markup and line breaks of its own, in the middle of the phrase.
            string plain = System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", ""), @"\s+", " ");
            var m = System.Text.RegularExpressions.Regex.Match(plain, @"(?:(\d+)-Cost (?:and (\d+)-Cost )?)?(minion|card)s? from the (Minor|Major) Timewarp");
            if (m.Success)
            {
                var g = new TimewarpGift { Major = m.Groups[4].Value == "Major", MinionsOnly = m.Groups[3].Value == "minion" };
                int n;
                if (int.TryParse(m.Groups[1].Value, out n)) g.Costs.Add(n);
                if (int.TryParse(m.Groups[2].Value, out n)) g.Costs.Add(n);
                return g;
            }
            m = System.Text.RegularExpressions.Regex.Match(plain, @"(Minor|Major) Timewarped minions");
            return m.Success ? new TimewarpGift { Major = m.Groups[1].Value == "Major", MinionsOnly = true } : null;
        }

        /// <summary>The turn a hero power visits a Timewarp by itself and which one, read from its
        /// English text ("On Turn 8, visit the Major Timewarp"); 0 when the text says no such thing.</summary>
        public static int VisitTurn(string heroPowerText, out bool major)
        {
            major = false;
            if (string.IsNullOrEmpty(heroPowerText)) return 0;
            var m = System.Text.RegularExpressions.Regex.Match(heroPowerText, @"On Turn (\d+), visit the (Minor|Major)\b");
            if (!m.Success) return 0;
            major = m.Groups[2].Value == "Major";
            int turn;
            return int.TryParse(m.Groups[1].Value, out turn) ? turn : 0;
        }
    }
}
