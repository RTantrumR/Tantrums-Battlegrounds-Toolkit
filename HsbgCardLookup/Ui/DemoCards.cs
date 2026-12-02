using System;
using System.Collections.Generic;
using System.Linq;
using HsbgCardLookup.Data;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The cards the settings pictures and sample panels show, chosen from the current patch's card data by what
    /// each picture needs, so a card or hero leaving the game never leaves a picture with a card that no longer
    /// exists. Each picture names the card it was made with; while the current data still has it in the pool it is
    /// used, otherwise the first card (lowest id, so the picture stays the same from one start to the next) that
    /// meets the criteria, loosened one at a time:
    ///   minions — a tavern minion of the same tier with the wanted keyword, then of the same tier, then any tavern
    ///             minion, then any minion in the pool;
    ///   heroes  — the wanted heroes still offered, then other heroes in the pool;
    ///   Deity   — the wanted card, then any Deity in the pool (its text starts with "Deity": "Deity." on 37.0, "Deity (4)." on 37.2).
    /// </summary>
    internal static class DemoCards
    {
        private static readonly System.Text.RegularExpressions.Regex Markup = new System.Text.RegularExpressions.Regex("<[^>]+>");

        /// <summary>What one picture's minion should be.</summary>
        public sealed class Want
        {
            public string Prefer;   // the card the picture was made with
            public int Tier;        // 0 = any
            public string Keyword;  // one of the card's own keywords as the card data names it ("Deathrattle"), or null
            public Want(string prefer, int tier = 0, string keyword = null) { Prefer = prefer; Tier = tier; Keyword = keyword; }
        }

        /// <summary>The card if the current patch has it in the pool, else null.</summary>
        public static BgCard Active(CardStore store, string id)
        {
            var c = store?.Lookup(id);
            return c != null && c.Pool && store.Current.Contains(c) ? c : null;
        }

        /// <summary>A minion for each want, none twice (unless two wants name the same card on purpose).</summary>
        public static List<BgCard> Minions(CardStore store, IList<Want> wants)
        {
            var taken = new HashSet<string>();
            var picked = new List<BgCard>();
            foreach (var w in wants)
            {
                var c = Minion(store, w, taken);
                if (c != null) taken.Add(c.ExternalId);
                picked.Add(c);
            }
            return picked;
        }

        public static BgCard Minion(CardStore store, Want w, ICollection<string> taken)
        {
            if (store == null) return null;
            var keep = Active(store, w.Prefer);
            if (keep != null) return keep;
            var minions = store.Current.Where(c => c.Pool && c.CardType == "minion" && !c.IsDuosOnly && !string.IsNullOrEmpty(c.ExternalId)
                                                   && (taken == null || !taken.Contains(c.ExternalId)))
                                       .OrderBy(c => c.Id).ToList();
            Func<BgCard, bool> tavern = c => c.Categories != null && c.Categories.Contains("tavern");
            Func<BgCard, bool> tier = c => w.Tier == 0 || c.Tier == w.Tier;
            Func<BgCard, bool> keyword = c => w.Keyword == null || (c.Keywords != null && c.Keywords.Contains(w.Keyword));
            return minions.FirstOrDefault(c => tavern(c) && tier(c) && keyword(c))
                ?? minions.FirstOrDefault(c => tavern(c) && tier(c))
                ?? minions.FirstOrDefault(tavern)
                ?? minions.FirstOrDefault();
        }

        /// <summary><paramref name="count"/> heroes: the wanted ones still offered, in their order, then others.</summary>
        public static List<string> Heroes(CardStore store, IList<string> prefer, int count)
        {
            var list = new List<string>();
            if (store == null) return prefer.Take(count).ToList();
            foreach (var id in prefer)
                if (list.Count < count && Active(store, id) != null && !list.Contains(id)) list.Add(id);
            foreach (var c in store.Current.Where(c => c.IsHero && c.Pool && !string.IsNullOrEmpty(c.ExternalId) && c.ExternalId.IndexOf("_SKIN_", StringComparison.Ordinal) < 0)
                                           .OrderBy(c => c.Id))
            {
                if (list.Count >= count) break;
                if (!list.Contains(c.ExternalId)) list.Add(c.ExternalId);
            }
            return list;
        }

        /// <summary>The wanted Deity (by dbf id) while in the pool, else the first Deity in the pool, else null.</summary>
        public static BgCard Deity(CardStore store, int preferDbf)
        {
            if (store == null) return null;
            BgCard c;
            if (store.ById.TryGetValue(preferDbf, out c) && c != null && c.Pool && store.Current.Contains(c)) return c;
            return store.Current.Where(x => x.Pool && x.CardType == "minion" && Markup.Replace(x.Text ?? "", "").TrimStart().StartsWith("Deity", StringComparison.Ordinal))
                                .OrderBy(x => x.Id).FirstOrDefault();
        }
    }
}
