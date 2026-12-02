using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HsbgCardLookup.Game;
using HsbgCardLookup.Host;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Sim
{
    /// <summary>
    /// Turns a captured fight (raw tags) or a reported board into a <see cref="SimInput"/>. The only part of
    /// the engine that knows the game's tag numbers; base stats, tiers and keywords come from the card data.
    /// </summary>
    public sealed class BoardBuilder
    {
        private readonly SimData _data;
        private readonly Func<string, BgCard> _byId;
        private readonly Func<int, BgCard> _byNumber;
        private readonly Regex _words;
        private static readonly Regex Markup = new Regex(@"<[^>]+>|\[x\]|\{\d\}|@", RegexOptions.Compiled);

        public BoardBuilder(SimData data, Func<string, BgCard> byId, Func<int, BgCard> byNumber)
        {
            _data = data; _byId = byId; _byNumber = byNumber;
            var words = data.Keywords.ByName.Keys.Concat(data.Keywords.ShopOnly).OrderByDescending(w => w.Length).Select(Regex.Escape);
            _words = new Regex(@"\b(" + string.Join("|", words) + @")\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }

        /// <summary>Phase 1: a card whose text is only keywords (and shop-only words) is fully known.</summary>
        public bool KeywordOnly(BgCard c)
        {
            if (c == null) return false;
            string t = Markup.Replace(c.Text ?? "", " ");
            t = _words.Replace(t, " ");
            return t.Trim(' ', ',', '.', '\n', '\r', '\t').Length == 0;
        }

        // The card behind an id: golden ids end in "_G" or are old-style ids naming their base card by number.
        private BgCard Resolve(string id, int tripledBase, out bool golden)
        {
            golden = false;
            var c = _byId(id);
            if (c != null) return c;
            if (id != null && id.EndsWith("_G", StringComparison.Ordinal)) { golden = true; c = _byId(id.Substring(0, id.Length - 2)); if (c != null) return c; }
            if (tripledBase > 0) { golden = true; return _byNumber(tripledBase); }
            return null;
        }

        private int CardIndex(SimInput input, Dictionary<string, int> index, string id, BgCard c, bool golden, int fallbackAtk, int fallbackHp)
        {
            int i;
            if (index.TryGetValue(id, out i)) return i;
            var sc = new SimCard { Id = id, Name = c?.Name ?? id, Golden = golden };
            if (c != null)
            {
                sc.Attack = (golden ? c.AttackGold : c.Attack) ?? fallbackAtk;
                sc.Health = (golden ? c.HealthGold : c.Health) ?? fallbackHp;
                sc.Tier = c.Tier ?? 1;
                foreach (string k in c.Keywords ?? new List<string>()) { ulong bit; if (_data.Keywords.ByName.TryGetValue(k, out bit)) sc.Keywords |= bit; }
                // The card data's keyword list lacks some (Resilient on 37.2): the text names them too.
                foreach (Match m in _words.Matches(Markup.Replace(c.Text ?? "", " "))) { ulong bit; if (_data.Keywords.ByName.TryGetValue(m.Value, out bit)) sc.Keywords |= bit; }
                sc.Unmodelled = !KeywordOnly(c);
            }
            else { sc.Attack = fallbackAtk; sc.Health = fallbackHp; sc.Tier = 1; sc.Unmodelled = true; }
            input.Cards.Add(sc);
            return index[id] = input.Cards.Count - 1;
        }

        private static int Tag(Dictionary<int, int> t, int tag) { int v; return t != null && t.TryGetValue(tag, out v) ? v : 0; }

        /// <summary>A fight from the fight file, with the round's numbers from the match record.</summary>
        public SimInput FromFight(RecordedFight f, RecordedTurn turn)
        {
            var input = new SimInput();
            var index = new Dictionary<string, int>();
            var sides = new[] { f.Mine, f.Theirs };
            for (int s = 0; s < 2; s++)
            {
                foreach (var e in sides[s].Minions)
                {
                    var t = e.Tags;
                    int atk = Tag(t, Tags.ATK), hp = Tag(t, Tags.HEALTH) - Tag(t, Tags.DAMAGE);
                    bool golden;
                    var c = Resolve(e.Card, Tag(t, Tags.BACON_TRIPLED_BASE_MINION_ID), out golden);
                    golden |= Tag(t, Tags.PREMIUM) > 0;
                    int ci = CardIndex(input, index, e.Card, c, golden, atk, hp);
                    var m = new Minion
                    {
                        Card = ci, Attack = atk, Health = hp,
                        Tier = Tag(t, Tags.TECH_LEVEL) > 0 ? Tag(t, Tags.TECH_LEVEL) : input.Cards[ci].Tier,
                        Keywords = _data.Keywords.FromTags(t),
                    };
                    m.Shields = (m.Keywords & _data.Keywords.Bit("divineShield")) != 0 ? Math.Max(1, Tag(t, Tags.DIVINE_SHIELD)) : 0;
                    input.Sides[s].Board.Add(m);
                    // An effect given by an enchantment (a Deathrattle, a trigger) is not known in phase 1 either.
                    bool granted = !input.Cards[ci].Unmodelled && (Tag(t, Tags.DEATHRATTLE) > 0 || Tag(t, Tags.TRIGGER_VISUAL) > 0 || Tag(t, Tags.RALLY) > 0);
                    if (input.Cards[ci].Unmodelled || granted) Note(input, input.Cards[ci].Name + (granted ? " (enchanted)" : ""));
                }
            }
            input.Sides[0].HeroTier = turn.Tier;
            int tier; input.Sides[1].HeroTier = turn.Tiers.TryGetValue(turn.Opponent, out tier) ? tier : 1;
            input.Sides[0].HeroHealth = turn.Health;
            int hpOpp; input.Sides[1].HeroHealth = turn.Healths.TryGetValue(turn.Opponent, out hpOpp) ? hpOpp : 0;
            // The game entity's damage cap (enabled flag 3403, value 2089: the recorder's own reading).
            if (Tag(f.Game, 3403) > 0) input.DamageCap = Tag(f.Game, 2089);
            return input;
        }

        /// <summary>A reported final board (the recorder's letters for keywords) against another.</summary>
        public SimInput FromReported(IList<RecordedMinion> mine, int myTier, IList<RecordedMinion> theirs, int theirTier, int cap)
        {
            var input = new SimInput { DamageCap = cap };
            var index = new Dictionary<string, int>();
            var boards = new[] { mine, theirs };
            for (int s = 0; s < 2; s++)
            {
                foreach (var r in boards[s])
                {
                    bool golden;
                    var c = Resolve(r.Card, 0, out golden);
                    golden |= r.Golden;
                    int ci = CardIndex(input, index, r.Card, c, golden, r.Attack, r.Health);
                    var m = new Minion { Card = ci, Attack = r.Attack, Health = r.Health, Tier = r.Tier > 0 ? r.Tier : input.Cards[ci].Tier };
                    string kw = r.Keywords ?? "";
                    foreach (var pair in Letters) if (kw.IndexOf(pair.Key) >= 0) m.Keywords |= _data.Keywords.Bit(pair.Value);
                    m.Keywords |= input.Cards[ci].Keywords & _data.Keywords.Bit("resilient");    // no letter for it
                    m.Shields = (m.Keywords & _data.Keywords.Bit("divineShield")) != 0 ? 1 : 0;
                    input.Sides[s].Board.Add(m);
                    bool granted = !input.Cards[ci].Unmodelled && (kw.IndexOf('d') >= 0 || kw.IndexOf('r') >= 0 || kw.IndexOf('t') >= 0);
                    if (input.Cards[ci].Unmodelled || granted) Note(input, input.Cards[ci].Name + (granted ? " (enchanted)" : ""));
                }
            }
            input.Sides[0].HeroTier = myTier; input.Sides[1].HeroTier = theirTier;
            return input;
        }

        // The recorder's keyword letters (MatchRecorder.Minion).
        private static readonly KeyValuePair<char, string>[] Letters =
        {
            new KeyValuePair<char, string>('T', "taunt"), new KeyValuePair<char, string>('D', "divineShield"),
            new KeyValuePair<char, string>('W', "windfury"), new KeyValuePair<char, string>('R', "reborn"),
            new KeyValuePair<char, string>('S', "stealth"), new KeyValuePair<char, string>('P', "poisonous"),
            new KeyValuePair<char, string>('V', "venomous"),
        };

        private static void Note(SimInput input, string name) { if (!input.Unmodelled.Contains(name)) input.Unmodelled.Add(name); }
    }
}
