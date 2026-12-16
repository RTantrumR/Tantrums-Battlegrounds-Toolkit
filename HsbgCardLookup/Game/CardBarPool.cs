using System;
using System.Collections.Generic;
using System.Linq;
using HsbgCardLookup.Data;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Game
{
    /// <summary>One group of the quick card bar's list: a tier's or a type's cards, under its line.</summary>
    public sealed class CardBarSection
    {
        /// <summary>The tier the section is about (1-7), 0 when it is about a type.</summary>
        public int Tier;
        /// <summary>A minion type ("Beast"), <see cref="CardBarPool.Neutral"/> or <see cref="CardBarPool.Spells"/>; null for a tier's section.</summary>
        public string Type;
        /// <summary>Drawn under a line naming it; false for a list of one section (the lit chips already say it) and for search results.</summary>
        public bool Head;
        /// <summary>Each row also shows the card's tier (search results with no tier asked for).</summary>
        public bool RowTiers;
        public List<BgCard> Cards = new List<BgCard>();
    }

    /// <summary>
    /// What the quick card bar lists (owner's calls, docs/ideas/quick-card-bar.md): the tavern's minions and
    /// spells of this lobby, by a picked tier and/or type, or what is typed.
    ///   - a tier alone: a section per lobby type (a minion with two types in both), Neutral/All (no type, or
    ///     every type), Spells;
    ///   - a type alone: a section per tier, 1 to 7;
    ///   - both: one section;
    ///   - typed text: one list, the search's order, no section line.
    /// Until the lobby's five types are known nothing is left out by type: the sections are then every type
    /// of the season. No UI here, so the rules can be checked without a match (--card-bar-check).
    /// </summary>
    public static class CardBarPool
    {
        public const string Neutral = "Neutral", Spells = "Spells";

        /// <summary>The lobby's types are all known (the list is narrowed to them).</summary>
        public static bool Known(IList<string> lobby) => lobby != null && lobby.Count >= 5;

        /// <summary>The typed text is worth a search: two characters or more, since nothing a player looks for is shorter
        /// ("t1", "be"), or a single Chinese, Japanese or Korean one, which can be a word (the game's Chinese for Dragon is one).</summary>
        public static bool Asks(string text)
        {
            text = (text ?? "").Trim();
            return text.Length > 1 || text.Length == 1 && text[0] >= '\u2E80';
        }

        /// <summary>The cards Bob can sell in this lobby: tavern minions and spells with a tier, of the mode
        /// (Solos / Duos) and, once the lobby's types are known, a minion only when it has one of them, every
        /// type, or none.</summary>
        public static List<BgCard> Pool(CardStore store, IList<string> lobby, bool duos)
        {
            bool known = Known(lobby);
            var list = new List<BgCard>();
            foreach (var c in store.Current)
            {
                if (c.Tier == null || c.Tier < 1 || c.Tier > 7 || !CardStore.IsTavern(c)) continue;
                if (c.CardType != "minion" && c.CardType != "spell") continue;
                if (c.IsDuosOnly && !duos || c.IsSolosOnly && duos) continue;
                if (known && c.CardType == "minion")
                {
                    var own = Types(c);
                    if (own.Count > 0 && !own.Contains("All") && !own.Any(lobby.Contains)) continue;
                }
                list.Add(c);
            }
            return list;
        }

        /// <summary>The sections for a pick (<paramref name="tier"/> 0 = none, <paramref name="type"/> null = none)
        /// or, when <paramref name="text"/> holds anything, for what is typed (the picks are then not used;
        /// <paramref name="parsed"/> says which tier and types the text names). <paramref name="seasonTypes"/>
        /// stands in for the lobby's while it is not known.</summary>
        public static List<CardBarSection> Sections(List<BgCard> pool, IList<string> lobby, IList<string> seasonTypes, int tier, string type, string text, out ParsedQuery parsed)
        {
            parsed = null;
            var sections = new List<CardBarSection>();
            if (!string.IsNullOrWhiteSpace(text))
            {
                var r = SearchEngine.Smart(pool, text);
                parsed = r.Parsed;
                var cards = r.Cards;
                // "neutral" is the Neutral/All chip's word: minions, not the spells the search also finds with no type.
                if (parsed != null && parsed.Tribes.Contains(Neutral) && parsed.CardTypes.Count == 0) cards = cards.Where(c => c.CardType == "minion").ToList();
                // Cards named so first, then those whose text says it, each in the search's order (owner's mock).
                var words = (SearchEngine.Fold(parsed?.NameQuery ?? "")).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length > 0)
                    cards = cards.OrderBy(c => words.All(w => c.SearchName.Contains(w) || (c.SearchNameEn != null && c.SearchNameEn.Contains(w))) ? 0 : 1).ToList();
                if (cards.Count > 0) sections.Add(new CardBarSection { Head = false, RowTiers = parsed?.Tier == null, Cards = cards });
                return sections;
            }
            if (tier == 0 && type == null) return sections;

            if (tier > 0 && type == null)
            {
                var ofTier = pool.Where(c => c.Tier == tier).ToList();
                foreach (string t in Known(lobby) ? lobby : seasonTypes)
                    Add(sections, new CardBarSection { Type = t, Head = true }, ofTier.Where(c => c.CardType == "minion" && Types(c).Contains(t)));
                Add(sections, new CardBarSection { Type = Neutral, Head = true }, ofTier.Where(c => In(c, Neutral)));
                Add(sections, new CardBarSection { Type = Spells, Head = true }, ofTier.Where(c => In(c, Spells)));
            }
            else if (tier > 0)
                Add(sections, new CardBarSection { Type = type, Head = false }, pool.Where(c => c.Tier == tier && In(c, type)));
            else
                for (int t = 1; t <= 7; t++)
                    Add(sections, new CardBarSection { Tier = t, Head = true }, pool.Where(c => c.Tier == t && In(c, type)));
            // A list of one section needs no line naming it: the lit chips say it.
            if (sections.Count == 1) sections[0].Head = false;
            return sections;
        }

        /// <summary>The card belongs under a type's chip: Spells = a spell; Neutral = a minion with no type or
        /// every type; a type = a minion of it, or of every type.</summary>
        public static bool In(BgCard c, string type)
        {
            if (type == Spells) return c.CardType == "spell";
            if (c.CardType != "minion") return false;
            var own = Types(c);
            if (type == Neutral) return own.Count == 0 || own.Contains("All");
            return own.Contains(type) || own.Contains("All");
        }

        private static List<string> Types(BgCard c) =>
            (c.MinionTypes ?? new List<string>()).Where(t => !string.IsNullOrEmpty(t)).ToList();

        private static void Add(List<CardBarSection> to, CardBarSection s, IEnumerable<BgCard> cards)
        {
            s.Cards = cards.OrderBy(c => c.DisplayName, StringComparer.CurrentCulture).ToList();
            if (s.Cards.Count > 0) to.Add(s);
        }

        /// <summary>The lobby's types from the game (memory, else Bob's shop), in a steady order.</summary>
        public static List<string> LobbyTypes()
        {
            var names = new List<string>();
            try
            {
                var races = Host.HostServices.Memory?.LobbyTribes();
                if (races != null)
                    foreach (int r in races) { string n = TribeTally.RaceName(r); if (n != null && !names.Contains(n)) names.Add(n); }
            }
            catch { }
            names.Sort(StringComparer.Ordinal);
            return names;
        }
    }
}
