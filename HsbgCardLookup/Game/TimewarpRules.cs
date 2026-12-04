using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HsbgCardLookup.Data;
using HsbgCardLookup.Search;
using Newtonsoft.Json;

namespace HsbgCardLookup.Game
{
    /// <summary>
    /// What the Timewarp box knows that the game does not hand it: the tag numbers it reads, the turns
    /// and thresholds, and how a card's text says it hands out Timewarped cards or visits a Timewarp.
    /// All of it is data\timewarp\rules.json, so a patch that renumbers a tag or words a card
    /// differently is an edit of that file; <see cref="Check"/> (dev: --timewarp-check) says what to edit.
    /// A missing or broken file reads as "no rules": the box then lists nothing.
    /// </summary>
    public sealed class TimewarpRules
    {
        public sealed class CardTagSet { public int Timewarped, MinorPool, MajorPool, Cost, HeroPowerOffer, GrantsHeroPower, NeedsFourMinions, VisitsTimewarp; }
        public sealed class GameTagSet { public int System, Countdown, Visits, Open; }
        public sealed class PerPool { public int Minor, Major; }
        public sealed class Turns { public int Minor, MajorAfterMinor; }
        /// <summary>One wording, as a pattern over the card's plain English text. Named groups: pool
        /// (Minor|Major), cost (any number of them), what (minion|card), turn.</summary>
        public sealed class Wording
        {
            public string About, Text;
            [JsonIgnore] public Regex Pattern;
        }
        public sealed class GiftSpec { public string Pool, What; public List<int> Costs; }
        public sealed class VisitSpec { public string Pool; public int Turn; }
        /// <summary>One card told apart by hand: the text is not asked. With neither gift nor visit it
        /// is a card that names a Timewarp and does neither.</summary>
        public sealed class CardRule { public string Why; public GiftSpec Gift; public VisitSpec Visit; }

        public CardTagSet CardTags = new CardTagSet();
        /// <summary>Minion type → the tag a card tied to it carries.</summary>
        public Dictionary<string, int> TieTags = new Dictionary<string, int>();
        public GameTagSet GameTags = new GameTagSet();
        /// <summary>Minions of one type on the board for the game to count the player "in" it.</summary>
        public PerPool OwnTypeMinions = new PerPool();
        /// <summary>The lobby's own Timewarps, before the game's countdown is set.</summary>
        public Turns LobbyTurns = new Turns();
        public List<Wording> Gifts = new List<Wording>();
        public List<Wording> Visits = new List<Wording>();
        /// <summary>By card id.</summary>
        public Dictionary<string, CardRule> Cards = new Dictionary<string, CardRule>();
        /// <summary>Card numbers of past seasons' Timewarped cards, which keep their pool tags in the game's
        /// table. Only <see cref="Check"/> reads it: what is offered is still our card data's call.</summary>
        public HashSet<int> Retired = new HashSet<int>();

        /// <summary>Why the file gave no rules; null when it was read.</summary>
        public static string Problem { get; private set; }

        private static TimewarpRules _current;
        public static TimewarpRules Current => _current ?? (_current = Load(CardStore.BundledDataPath(Path.Combine("timewarp", "rules.json"))));

        public static TimewarpRules Load(string path)
        {
            try
            {
                if (path == null) throw new FileNotFoundException("data\\timewarp\\rules.json is missing");
                var r = JsonConvert.DeserializeObject<TimewarpRules>(File.ReadAllText(path));
                foreach (var w in r.Gifts.Concat(r.Visits)) w.Pattern = new Regex(w.Text);
                Problem = null;
                return r;
            }
            catch (Exception ex)
            {
                Problem = ex.Message;
                return new TimewarpRules();
            }
        }

        /// <summary>A card's text without its markup and line breaks (they fall in the middle of a phrase).</summary>
        public static string Plain(string text) => string.IsNullOrEmpty(text) ? "" : Regex.Replace(Regex.Replace(text, "<[^>]+>", ""), @"\s+", " ");

        /// <summary>What a card hands out of a Timewarp's pool; null when it hands out nothing.</summary>
        public TimewarpGift Gift(BgCard card) => card == null ? null : Gift(card.ExternalId, card.Text);

        public TimewarpGift Gift(string cardId, string text)
        {
            CardRule rule;
            if (cardId != null && Cards.TryGetValue(cardId, out rule))
                return rule.Gift == null ? null : new TimewarpGift { Major = IsMajor(rule.Gift.Pool), MinionsOnly = rule.Gift.What == "minion", Costs = rule.Gift.Costs ?? new List<int>() };
            string plain = Plain(text);
            foreach (var w in Gifts)
            {
                var m = w.Pattern.Match(plain);
                if (!m.Success) continue;
                var g = new TimewarpGift { Major = IsMajor(m.Groups["pool"].Value), MinionsOnly = m.Groups["what"].Value == "minion" };
                foreach (Capture c in m.Groups["cost"].Captures) g.Costs.Add(int.Parse(c.Value));
                return g;
            }
            return null;
        }

        /// <summary>The turn a hero power visits a Timewarp by itself and which one; 0 when it visits none.</summary>
        public int VisitTurn(BgCard card, out bool major)
        {
            major = false;
            if (card == null) return 0;
            CardRule rule;
            if (card.ExternalId != null && Cards.TryGetValue(card.ExternalId, out rule))
            {
                if (rule.Visit == null) return 0;
                major = IsMajor(rule.Visit.Pool);
                return rule.Visit.Turn;
            }
            string plain = Plain(card.Text);
            foreach (var w in Visits)
            {
                var m = w.Pattern.Match(plain);
                if (!m.Success) continue;
                major = IsMajor(m.Groups["pool"].Value);
                return int.Parse(m.Groups["turn"].Value);
            }
            return 0;
        }

        private static bool IsMajor(string pool) => string.Equals(pool, "Major", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The rules held against the card data in use and, when given, the installed game's card tags.
        /// Lines starting "!!" are what a person has to look at (the count is returned): a card that
        /// names a Timewarp and falls under no rule, a rule for a card that is gone, a golden text that
        /// says something else than the plain one, a Timewarped card the two sources disagree on.
        /// </summary>
        public int Check(CardStore store, Func<int, Dictionary<int, int>> tagsOf, IEnumerable<int> taggedCards, List<string> o)
        {
            int flagged = 0;
            Action<string> flag = s => { flagged++; o.Add("!! " + s); };
            if (Problem != null) flag("rules.json was not read: " + Problem);

            o.Add("== Cards whose text names a Timewarp or Chronum ==");
            var seen = new HashSet<string>();
            foreach (var c in store.All.OrderBy(x => x.CardType).ThenBy(x => x.Name))
            {
                string plain = Plain(c.Text);
                if (plain.IndexOf("Timewarp", StringComparison.OrdinalIgnoreCase) < 0 && plain.IndexOf("Chronum", StringComparison.OrdinalIgnoreCase) < 0) continue;
                seen.Add(c.ExternalId ?? "");
                bool major;
                var gift = Gift(c);
                int turn = VisitTurn(c, out major);
                CardRule rule;
                bool byHand = Cards.TryGetValue(c.ExternalId ?? "", out rule);
                string verdict = gift != null ? "gives " + Describe(gift)
                    : turn > 0 ? "visits the " + (major ? "Major" : "Minor") + " on turn " + turn
                    : byHand ? "nothing (" + rule.Why + ")" : null;
                string line = c.ExternalId + " | " + c.Name + " | " + c.CardType + " | " + (verdict ?? "NO RULE") + (byHand && (gift != null || turn > 0) ? " (by hand)" : "") + "\n     " + plain;
                if (verdict == null) flag(line + "\n     add a wording to gifts/visits, or the card to \"cards\""); else o.Add(line);
                var gold = string.IsNullOrEmpty(c.TextGold) ? null : Gift(c.ExternalId, c.TextGold);
                if (!byHand && !string.IsNullOrEmpty(c.TextGold) && (gold?.Key ?? "-") != (gift?.Key ?? "-"))
                    flag(c.ExternalId + " " + c.Name + ": golden text gives " + (gold == null ? "nothing" : Describe(gold)) + "\n     " + Plain(c.TextGold));
            }
            foreach (var id in Cards.Keys)
                if (!seen.Contains(id)) flag("\"cards\" has " + id + " (" + Cards[id].Why + "): no such card names a Timewarp in the card data any more");

            if (tagsOf == null) { o.Add("== Game card table not given: pools not checked =="); return flagged; }
            o.Add("== Timewarped cards: our card data against the game's tags ==");
            var ours = new HashSet<int>();
            int minor = 0, majorN = 0;
            foreach (var c in store.All)
            {
                if (c.Categories == null || !c.Categories.Contains("timewarped") || !c.Pool) continue;
                ours.Add(c.Id);
                var tags = tagsOf(c.Id);
                bool mi = tags != null && tags.ContainsKey(CardTags.MinorPool), ma = tags != null && tags.ContainsKey(CardTags.MajorPool);
                if (mi) minor++;
                if (ma) majorN++;
                if (tags == null) flag(c.ExternalId + " " + c.Name + ": Timewarped in our data, not in the game's table");
                else if (mi == ma) flag(c.ExternalId + " " + c.Name + ": " + (mi ? "in both pools" : "in neither pool") + " by the game's tags");
                else if (!tags.ContainsKey(CardTags.Cost)) flag(c.ExternalId + " " + c.Name + ": no price tag");
            }
            o.Add("Minor " + minor + ", Major " + majorN + " of " + ours.Count + " Timewarped cards in our data");
            // The game's Timewarped cards our data lacks. Cards of past seasons keep their pool tags (nothing in
            // the table tells them from cards on offer), so the known ones are listed in "retired"; any other
            // is a card the game offers and our card data has not got.
            int retired = 0;
            foreach (int id in taggedCards ?? new int[0])
            {
                if (ours.Contains(id)) continue;
                var tags = tagsOf(id);
                if (tags == null || !tags.ContainsKey(CardTags.Timewarped) || !(tags.ContainsKey(CardTags.MinorPool) || tags.ContainsKey(CardTags.MajorPool))) continue;
                if (Retired.Contains(id)) { retired++; continue; }
                BgCard known;
                flag("in the game's " + (tags.ContainsKey(CardTags.MajorPool) ? "Major" : "Minor") + " pool, not in ours: card number " + id
                    + (store.ById.TryGetValue(id, out known) ? " " + known.ExternalId + " " + known.Name + " (in our data, not marked Timewarped / in pool)" : " (not in our card data)")
                    + ": the card data (hsbg.cards) lacks it, or it left the pool (then add its number to \"retired\")");
            }
            o.Add(retired + " past seasons' cards still carry pool tags (\"retired\")");
            foreach (int id in Retired) if (ours.Contains(id)) flag("\"retired\" has card number " + id + ", which our card data offers again: remove it there");
            return flagged;
        }

        private static string Describe(TimewarpGift g) =>
            (g.Costs.Count == 0 ? "any cost" : string.Join(" and ", g.Costs) + "-Cost") + (g.MinionsOnly ? " minions" : " cards") + " of the " + (g.Major ? "Major" : "Minor");
    }
}
