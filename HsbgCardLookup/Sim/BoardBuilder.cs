using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HsbgCardLookup.Game;
using HsbgCardLookup.Host;
using HsbgCardLookup.Search;
using HsbgCardLookup.Sim.Effects;

namespace HsbgCardLookup.Sim
{
    /// <summary>
    /// Turns a captured fight (raw tags) or a reported board into a <see cref="SimInput"/>. The only part of
    /// the engine that knows the game's tag numbers; base stats, tiers, types and texts come from the card data,
    /// effects from the definitions (data/sim).
    /// </summary>
    public sealed class BoardBuilder
    {
        private readonly SimData _data;
        private readonly Func<string, BgCard> _byId;
        private readonly Func<int, BgCard> _byNumber;
        private readonly Regex _words;
        // Words that mark a given text as acting inside a fight (GrantsFightText).
        private static readonly Regex FightWords = new Regex(@"Start of Combat|in combat|this combat|each combat|next combat|Deathrattle|Avenge|Rally|attacks|is attacked|dies", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // "(Improved by each card you've discarded this game!)": the count is the game's, so a Reborn copy has it too
        // (game 1905 of 3 Dec round 11: a Reborn Timewarped Converter gave N'Zoth +48/+48 again, not its card's +4/+4).
        // "Has +X/+Y for each ... this game (wherever this is)": the minion's own game-long bonus, part of its stats.
        // "Has +1/+1 for every 3 Gold you've spent this game" (Malorne) is one too.
        private static readonly Regex WhereverBonus = new Regex(@"Has\s+\+(\d+)/\+(\d+)\s+for\s+(?:each\s[^(]*this\s+game\s*\(wherever\s+this\s+is\)|every\s+\d+\s+Gold\s[^(.]*this\s+game)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex GameWideImprovement = new Regex(@"Improved\s+by\s[^)]*this\s+game", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex InHandWords = new Regex(@"in your hand", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Markup = new Regex(@"<[^>]+>|\[x\]|\{\d\}|@", RegexOptions.Compiled);
        // The game's tag numbers this reads: script data, Blood Gem and Tavern spell bonuses, Deity.
        private const int TagSd1 = 2, TagSd2 = 3, TagGemAtk = 1844, TagGemHp = 2827, TagSpellAtk = 3989, TagSpellHp = 3990,
            TagDeityAtk = 4914, TagDeityHp = 4915, TagDeityCard = 4902, TagDamageCapOn = 3403, TagDamageCap = 2089,
            TagDeityCountdownHp = 2889;   // the countdown entity's Health tag
        private readonly string[] _typeNames;
        private bool _deityFromPlayerOnly;   // the fight file has no countdown entities, but our Player shows a Deity
        private readonly Dictionary<string, uint> _typeBit = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        private readonly int _gemAtk = 1, _gemHp = 1;
        /// <summary>"card: value (why)" for every literal number a compiled definition used (the lint).</summary>
        public readonly List<string> Literals = new List<string>();
        /// <summary>Definitions that failed to compile, with the reason (the lint).</summary>
        public readonly Dictionary<string, string> Errors = new Dictionary<string, string>();

        private readonly List<BgCard> _all;
        private readonly Dictionary<int, string> _countTags = new Dictionary<int, string>();    // a Player tag → the count it is (rules.json counters)
        private readonly Func<int, int, bool?> _gameHas;

        /// <param name="all">every card the card data has, for random-summon pools</param>
        /// <param name="gameHas">(card number, tag): whether the card has it by the game's own card table, null = it can't say
        /// (GameCardTags.Has); without it the card data's keyword lists stand</param>
        public BoardBuilder(SimData data, Func<string, BgCard> byId, Func<int, BgCard> byNumber, IEnumerable<string> typeNames, IEnumerable<BgCard> all = null, Func<int, int, bool?> gameHas = null)
        {
            _gameHas = gameHas;
            _data = data; _byId = byId; _byNumber = byNumber; _all = all?.ToList() ?? new List<BgCard>();
            foreach (var kv in data.Rules.Counters) if (kv.Value.StartsWith(CounterTag, StringComparison.Ordinal)) _countTags[int.Parse(kv.Value.Substring(CounterTag.Length))] = kv.Key;
            var words = data.Keywords.ByName.Keys.Concat(data.Keywords.ShopOnly).OrderByDescending(w => w.Length).Select(Regex.Escape);
            _words = new Regex(@"\b(" + string.Join("|", words) + @")\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
            _typeNames = typeNames.Where(t => !t.Equals("All", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            for (int i = 0; i < _typeNames.Length; i++) _typeBit[_typeNames[i]] = 1u << i;
            var gem = data.Rules.BloodGemCard == null ? null : byId(data.Rules.BloodGemCard);
            if (gem != null)
            {
                var t = new CardText(gem.Text, data.Defs.NumberWords);
                if (t.Number(1) > 0) _gemAtk = t.Number(1);
                if (t.Number(2) > 0) _gemHp = t.Number(2);
            }
        }

        public uint TypeBit(string name) { uint b; return _typeBit.TryGetValue(name, out b) ? b : 0; }

        /// <summary>Whether a card has a keyword: the game's card table first, then keywords.json's corrections, then the
        /// card data's keyword list.</summary>
        public bool HasKeyword(BgCard c, string word)
        {
            int tag; Dictionary<string, bool> fix; bool v;
            bool? game = _gameHas != null && c.Id > 0 && _data.Keywords.TagOf.TryGetValue(word, out tag) ? _gameHas(c.Id, tag) : null;
            if (game.HasValue) return game.Value;
            if (c.ExternalId != null && _data.Keywords.Corrections.TryGetValue(c.ExternalId, out fix) && fix.TryGetValue(word, out v)) return v;
            return Listed(c).Contains(word);
        }

        // The keywords the card data gives a card. Its keyword list lacks some (Resilient on 37.2): those are taken from the
        // text's leading lines that are nothing but keyword names ("<b>Taunt</b>, <b>Resilient</b>"), never from an effect
        // naming one (Defense Mechanism's "give a different friendly minion Divine Shield" gave its Reborn copy a shield:
        // 1687 r9).
        private readonly Dictionary<BgCard, HashSet<string>> _listed = new Dictionary<BgCard, HashSet<string>>();
        private HashSet<string> Listed(BgCard c)
        {
            HashSet<string> words;
            if (_listed.TryGetValue(c, out words)) return words;
            _listed[c] = words = new HashSet<string>(c.Keywords ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var line in (c.Text ?? "").Split(new[] { '\n' }))
            {
                var parts = Markup.Replace(line, " ").Split(',').Select(x => x.Trim().TrimEnd('.').Trim()).Where(x => x.Length > 0).ToList();
                if (parts.Count == 0) continue;
                if (parts.Any(x => !KeywordName.IsMatch(x))) break;
                words.UnionWith(parts);
            }
            return words;
        }

        // A Deity card: its text, markup removed, holds rules.json's deity.mark.
        private bool IsDeity(BgCard c) =>
            c != null && !string.IsNullOrEmpty(_data.Rules.DeityMark) && Regex.Replace(Markup.Replace(c.Text ?? "", ""), @"\s+", " ").Contains(_data.Rules.DeityMark);

        /// <summary>Phase 1's test: a card whose text is only keywords (and shop-only words).</summary>
        public bool KeywordOnly(BgCard c)
        {
            if (c == null) return false;
            string t = Markup.Replace(c.Text ?? "", " ");
            t = _words.Replace(t, " ");
            return t.Trim(' ', ',', '.', '\n', '\r', '\t').Length == 0;
        }

        private static readonly Regex GoldenToken = new Regex(@"^(.+)_G([a-z]\w*)$", RegexOptions.Compiled);

        // The card behind an id: golden ids end in "_G" or are old-style ids naming their base card by number.
        private BgCard Resolve(string id, int tripledBase, out bool golden)
        {
            golden = false;
            var c = (id == null ? null : Overridden(id)) ?? _byId(id);
            if (c != null) return c;
            if (id != null && id.EndsWith("_G", StringComparison.Ordinal)) { golden = true; c = _byId(id.Substring(0, id.Length - 2)); if (c != null) return c; }
            if (tripledBase > 0) { golden = true; c = _byNumber(tripledBase); if (c != null) return c; }
            string baseId;
            if (id != null && _data.Defs.GoldenIds.TryGetValue(id, out baseId))
            {
                golden = true;
                c = Overridden(baseId) ?? _byId(baseId) ?? TokenCard(baseId);
                if (c != null) return c;
                golden = false;
            }
            if (id != null && id.EndsWith("_G", StringComparison.Ordinal)) { var t = TokenCard(id.Substring(0, id.Length - 2)); if (t != null) { golden = true; return t; } }
            // A golden token named "<base>_G<suffix>" (BG34_636_Gt is the golden BG34_636t).
            var gt = id == null ? null : GoldenToken.Match(id);
            if (gt != null && gt.Success)
            {
                string b = gt.Groups[1].Value + gt.Groups[2].Value;
                c = Overridden(b) ?? _byId(b) ?? TokenCard(b);
                if (c != null) { golden = true; return c; }
            }
            return id == null ? null : TokenCard(id);
        }

        /// <summary>One fight's card table: entries by (base card id, golden), tokens added as definitions name them.</summary>
        private sealed class Table
        {
            public SimInput Input;
            public readonly Dictionary<string, int> Index = new Dictionary<string, int>();
            public readonly Dictionary<string, Spell> Spells = new Dictionary<string, Spell>();
            public readonly Dictionary<string, Pool> Pools = new Dictionary<string, Pool>();
            public readonly Dictionary<string, int> Granted = new Dictionary<string, int>();
            public bool Plain;      // a definition gives plain copies
            public readonly List<KeyValuePair<int, StoredMinion>> Stored = new List<KeyValuePair<int, StoredMinion>>();   // side -> a minion one of its enchantments keeps
        }

        private int CardIndex(Table tb, string id, BgCard c, bool golden, int fallbackAtk, int fallbackHp)
        {
            string key = (c?.ExternalId ?? id) + (golden ? "|G" : "");
            int i;
            if (tb.Index.TryGetValue(key, out i)) return i;
            var input = tb.Input;
            var sc = new SimCard { Id = c?.ExternalId ?? id, Name = c?.Name ?? id, Golden = golden };
            input.Cards.Add(sc);
            i = tb.Index[key] = input.Cards.Count - 1;      // registered first: a definition may name its own card
            if (c != null)
            {
                sc.Attack = (golden ? c.AttackGold : c.Attack) ?? fallbackAtk;
                sc.Health = (golden ? c.HealthGold : c.Health) ?? fallbackHp;
                sc.Tier = c.Tier ?? 1;
                sc.IsDeity = IsDeity(c);
                sc.IsSecret = Markup.Replace(c.Text ?? "", "").TrimStart().StartsWith("Secret:", StringComparison.Ordinal);
                sc.IsMinion = c.CardType == null || c.CardType == "minion";      // tokens.json gives no card type
                sc.GameScript = GameWideImprovement.IsMatch(Markup.Replace(c.Text ?? "", " "));
                sc.HasBattlecry = HasKeyword(c, "Battlecry"); sc.HasDeathrattle = HasKeyword(c, "Deathrattle"); sc.HasRally = HasKeyword(c, "Rally");
                foreach (var k in _data.Keywords.ByName) if (HasKeyword(c, k.Key)) sc.Keywords |= k.Value;
                foreach (string t in c.MinionTypes ?? new List<string>())
                {
                    if (t.Equals("All", StringComparison.OrdinalIgnoreCase)) { sc.AllTypes = true; foreach (var b in _typeBit.Values) sc.Types |= b; }
                    else sc.Types |= TypeBit(t);
                }
                var text = new CardText(golden && !string.IsNullOrEmpty(c.TextGold) ? c.TextGold : c.Text, _data.Defs.NumberWords) { Golden = golden };
                try
                {
                    sc.Def = _data.Defs.Compile(sc.Id, Context(tb, c, text, golden));
                    // Constants now; what counts something this game is worked out for the side as the copy comes in (FreshFor).
                    if (sc.Def?.Fresh1 != null && sc.Def.Fresh1.K == Value.Kind.Const) sc.Sd1 = sc.Def.Fresh1.N;
                }
                catch (Exception e) { Errors[sc.Id] = e.Message; sc.Def = null; }
                sc.Unmodelled = sc.Def == null && !_data.Defs.NoCombat.ContainsKey(sc.Id) && !KeywordOnly(c);
            }
            else { sc.Attack = fallbackAtk; sc.Health = fallbackHp; sc.Tier = 1; sc.Unmodelled = true; }
            return i;
        }

        private CompileContext Context(Table tb, BgCard c, CardText text, bool golden) => new CompileContext
        {
            Text = text, Golden = golden, Keywords = _data.Keywords, TypeBit = TypeBit, Literals = Literals,
            Token = (tok, g) => Token(tb, c, tok, g), Spell = sp => SpellOf(tb, sp, text, golden),
            Pool = p => PoolOf(tb, p), Granted = id => GrantedOf(tb, id), NeedsPlain = () => tb.Plain = true,
        };

        // A pool of random minions: tavern minions of the current card data that pass the filter (Duos-only ones left out). The
        // lobby's types are not taken into account (approximate), the side's Tavern tier by who picks from it (GotPool).
        private Pool PoolOf(Table tb, PoolFilter p)
        {
            string key = p.Key, type = p.Type, keyword = p.Keyword;
            Pool pool;
            if (tb.Pools.TryGetValue(key, out pool)) return pool;      // also while it is being built, for a pool card that names it
            pool = tb.Pools[key] = new Pool();
            var cards = p.Cards != null ? p.Cards.Select(id => Overridden(id) ?? _byId(id) ?? TokenCard(id) ?? throw new FormatException("a pool names " + id + ", in neither the card data nor tokens.json")).ToList() : _all.Where(x => x.CardType == "minion" && x.Pool && !x.IsDuosOnly && x.Categories != null && x.Categories.Contains("tavern")
                                        && (type == null || (x.MinionTypes ?? new List<string>()).Any(t => t.Equals(type, StringComparison.OrdinalIgnoreCase) || t == "All"))
                                        && (keyword == null || HasKeyword(x, keyword))
                                        && (p.Tier == 0 || x.Tier == p.Tier) && (!p.Typed || (x.MinionTypes ?? new List<string>()).Count > 0)
                                        && !IsDeity(x)).ToList();      // last: it is the slow one
            if (cards.Count == 0) throw new FormatException("the random pool " + key + " is empty");
            pool.Cards = cards.Select(x => CardIndex(tb, x.ExternalId, x, p.Golden, x.Attack ?? 0, x.Health ?? 1)).ToArray();
            return pool;
        }

        // A definition granted to minions: an enchantment's (enchantments.json) or a card's own. "sd1InText": the
        // enchantment's text takes its own script data 1 for "{sd1}" (Battlecruiser upgrades bought again add into it),
        // one compiled entry per value.
        // stored: the minion it keeps, one entry for each.
        private int GrantedOf(Table tb, string id, int sd1 = int.MinValue, StoredMinion stored = null)
        {
            int i;
            string key = sd1 == int.MinValue ? id : id + "|" + sd1;
            if (stored == null && tb.Granted.TryGetValue(key, out i)) return i;
            var card = _byId(id);
            if (card != null) return tb.Granted[id] = CardIndex(tb, id, card, false, card.Attack ?? 0, card.Health ?? 1);
            if (!_data.Defs.Enchantments.ContainsKey(id)) throw new FormatException(id + " is neither a card nor in enchantments.json");
            var sc = new SimCard { Id = id, Name = id };
            tb.Input.Cards.Add(sc);
            i = tb.Input.Cards.Count - 1;
            if (stored == null) tb.Granted[key] = i;
            var j = _data.Defs.Enchantments[id];
            string words = (string)j["text"] ?? "";
            if (sd1 != int.MinValue) words = words.Replace("{sd1}", sd1.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var text = new CardText(words, _data.Defs.NumberWords);
            var ctx = Context(tb, new BgCard { ExternalId = id, Name = id, Text = words }, text, false);
            ctx.Stored = stored;
            sc.Def = _data.Defs.Compile(id, ctx);
            return i;
        }

        // A token a definition summons: a card id or "child:N" (the N-th card the card data lists as made by this one).
        private int Token(Table tb, BgCard owner, string tok, bool golden)
        {
            BgCard c;
            if (tok.StartsWith("child:", StringComparison.Ordinal))
            {
                int n = int.Parse(tok.Substring(6));
                if (owner.ChildIds == null || owner.ChildIds.Count <= n) throw new FormatException(owner.ExternalId + ": no child " + n);
                c = _byNumber(owner.ChildIds[n]);
            }
            else c = Overridden(tok) ?? _byId(tok) ?? TokenCard(tok);
            if (c == null) throw new FormatException("token " + tok + " is in neither the card data nor tokens.json");
            return CardIndex(tb, c.ExternalId, c, golden, c.Attack ?? 0, c.Health ?? 1);
        }

        // A token tokens.json corrects ("override": the site's card data has it wrong), else null.
        private BgCard Overridden(string id)
        {
            Newtonsoft.Json.Linq.JObject t;
            return _data.Defs.Tokens.TryGetValue(id, out t) && ((bool?)t["override"] ?? false) ? TokenCard(id) : null;
        }

        // tokens.json's card with that number in the game's card table ("dbf"), else null.
        private BgCard TokenByNumber(int dbf)
        {
            foreach (var kv in _data.Defs.Tokens) if ((int?)kv.Value["dbf"] == dbf) return TokenCard(kv.Key);
            return null;
        }

        // Golden cards for the table's minions, when a card in it makes minions golden in the fight (Sr. Tomb Diver, Captain Sanders,
        // a golden Timewarped Chameleon).
        private void LinkGolden(Table tb)
        {
            var cards = tb.Input.Cards;
            if (!cards.Any(sc => sc.Def != null && sc.Def.Effects.Any(e => e.Actions.Any(a => a is MakeGolden || (a as TransformInto)?.Golden == true)))) return;
            for (int i = 0; i < cards.Count; i++)          // the list grows as golden cards are added; those are skipped
            {
                var sc = cards[i];
                if (sc.Golden || sc.GoldenTwin >= 0 || sc.Id == "vanilla") continue;
                var c = CardOrToken(sc.Id);
                if (c?.AttackGold == null) continue;
                sc.GoldenTwin = CardIndex(tb, sc.Id, c, true, c.AttackGold ?? 0, c.HealthGold ?? 1);
            }
        }

        // The normal cards of the table's golden ones, when a card in it gives plain copies (Disguised Graverobber).
        private void LinkPlain(Table tb)
        {
            var cards = tb.Input.Cards;
            if (!tb.Plain) return;
            for (int i = 0; i < cards.Count; i++)
            {
                var c = cards[i].Golden ? Overridden(cards[i].Id) ?? _byId(cards[i].Id) ?? TokenCard(cards[i].Id) : null;
                if (c != null) cards[i].PlainTwin = CardIndex(tb, c.ExternalId, c, false, c.Attack ?? 0, c.Health ?? 1);
            }
        }

        // The seat's hidden Secrets named in the fight by what they made (FightSide.SecretNumbers), as Secret entities.
        private IEnumerable<FightEntity> NamedSecrets(FightSide side)
        {
            foreach (int dbf in side.SecretNumbers ?? new List<int>())
                foreach (var kv in _data.Defs.Tokens)
                    if ((int?)kv.Value["dbf"] == dbf)
                    {
                        yield return new FightEntity { Card = kv.Key, Tags = new Dictionary<int, int> { { 202, 5 } } };     // CARDTYPE spell
                        break;
                    }
        }

        // A token from tokens.json, as a card.
        private BgCard TokenCard(string id)
        {
            Newtonsoft.Json.Linq.JObject t;
            if (!_data.Defs.Tokens.TryGetValue(id, out t)) return null;
            return new BgCard
            {
                ExternalId = id, Id = (int?)t["dbf"] ?? 0, Name = (string)t["name"], Text = (string)t["text"] ?? "", TextGold = (string)t["textGold"],
                Attack = (int?)t["attack"], Health = (int?)t["health"], AttackGold = (int?)t["attackGold"], HealthGold = (int?)t["healthGold"],
                Tier = (int?)t["tier"] ?? 1, MinionTypes = t["types"]?.ToObject<List<string>>() ?? new List<string>(),
                Keywords = t["keywords"]?.ToObject<List<string>>() ?? new List<string>(),
            };
        }

        private Spell SpellOf(Table tb, string id, CardText ownerText, bool golden)
        {
            Spell s;
            string key = id + (golden ? "|G" : "");
            if (tb.Spells.TryGetValue(key, out s)) return s;
            var card = _byId(id);
            var text = card == null ? ownerText : new CardText(card.Text, _data.Defs.NumberWords);
            var ctx = Context(tb, card ?? new BgCard { ExternalId = id, Name = id }, text, false); ctx.CardId = id;
            s = _data.Defs.CompileSpell(id, ctx);
            return tb.Spells[key] = s;
        }

        private static int Tag(Dictionary<int, int> t, int tag) { int v; return t != null && t.TryGetValue(tag, out v) ? v : 0; }

        private Table NewTable() { var input = new SimInput(); input.TypeBits = _typeBit.Values.ToArray(); return new Table { Input = input }; }

        // rules.json gameCount: the side's count of a card's copies this game, from its Player's counter enchantment
        // (script data 1; none there = 0), with the per-copy Attack and Health from the card's own text (golden text for a golden).
        // Its "your Beasts have +X/+X this game" totals (typeBonus) are read here too: with no such minion on the board
        // nothing else shows them, and the ones that come in later have the bonus.
        private void GameCounts(Table tb, SimSide side, List<FightEntity> playerEnch)
        {
            if (playerEnch == null) return;
            foreach (var en in playerEnch) ReadTypeBonus(side.Player, en.Card, en.Tags);
            foreach (var kv in _data.Rules.Counters)
            {
                if (kv.Value.StartsWith(CounterTag, StringComparison.Ordinal)) continue;
                var en = playerEnch.FirstOrDefault(e => e.Card == kv.Value);
                if (en != null) side.Player.Counters[kv.Key] = Tag(en.Tags, TagSd1);
            }
            foreach (var kv in _data.Rules.GameCount)
            {
                var en = playerEnch.FirstOrDefault(e => e.Card == kv.Value);
                var card = _byId(kv.Key);
                if (card == null) continue;
                // The game makes the counter with the first copy (Ancestral Automaton's in 8 of 8 recorded games): a Player
                // read without one has summoned none yet. Only a fight file without Player enchantments leaves it unknown.
                if (en == null && !tb.Index.ContainsKey(card.ExternalId) && !tb.Index.ContainsKey(card.ExternalId + "|G")) continue;   // no copy can come
                int count = en == null ? 0 : Tag(en.Tags, TagSd1);
                foreach (bool golden in new[] { false, true })
                {
                    var t = new CardText(golden ? card.TextGold : card.Text, _data.Defs.NumberWords);
                    int i = CardIndex(tb, card.ExternalId, card, golden, card.Attack ?? 0, card.Health ?? 1);
                    side.Player.GameCount[i] = new[] { count, t.Number(1), t.Number(2) };
                }
            }
        }

        // What the side's living minions add to its Tavern spells (Enchanted Sentinel, Timewarped Lubber). Our Player's tag holds
        // it. An opponent's "Bacon_TagTransferPlayerE" doesn't: the game adds it as the fight's copies come in (the enchantment
        // without the tag, the Player at 2/2 with two Sentinels: 3 Dec game 1687 and 4 Dec game 3060, round 12). With no Player
        // to read, it is all that is known.
        private static void SpellAuras(Table tb, SimSide side, bool added)
        {
            int atk = 0, hp = 0;
            foreach (var m in side.Board) { var d = tb.Input.Cards[m.Card].Def; atk += m.SpellAtk + (d?.SpellAtk ?? 0); hp += m.SpellHp + (d?.SpellHp ?? 0); }
            var p = side.Player;
            if (added) { p.SpellAtk += atk; p.SpellHp += hp; }
            else { p.SpellAtk = Math.Max(p.SpellAtk, atk); p.SpellHp = Math.Max(p.SpellHp, hp); }
        }

        // rules.json counters that are a tag of the Player itself ("tag:3088"); without its tags they stay unknown.
        private const string CounterTag = "tag:";
        private void TagCounts(SimSide side, Dictionary<int, int> player)
        {
            if (player == null) return;
            foreach (int tag in _countTags.Keys) side.Player.Counters[_countTags[tag]] = Tag(player, tag);
        }

        // rules.json gameDeaths: as gameCount, for a card that counts its copies that died this game (Eternal Knight).
        private void DeathCounts(Table tb, SimSide side, List<FightEntity> playerEnch)
        {
            if (playerEnch == null) return;
            foreach (var kv in _data.Rules.GameDeaths)
            {
                var card = CardOrToken(kv.Key);
                // Only where a copy is, or can come, into the fight: its index is there once a board or a definition names it.
                if (card == null || (!tb.Index.ContainsKey(kv.Key) && !tb.Index.ContainsKey(kv.Key + "|G"))) continue;
                var en = playerEnch.FirstOrDefault(e => e.Card == kv.Value);
                foreach (bool golden in new[] { false, true })
                {
                    var t = new CardText(golden ? card.TextGold : card.Text, _data.Defs.NumberWords);
                    int i = CardIndex(tb, kv.Key, card, golden, card.Attack ?? 0, card.Health ?? 1);
                    tb.Input.Cards[i].CountsDeaths = true;
                    side.Player.GameCount[i] = new[] { en == null ? 0 : Tag(en.Tags, TagSd1), t.Number(1), t.Number(2) };
                }
            }
        }

        // An enchantment the engine doesn't know whose card hands out a quoted fight effect ("Give an Undead 'Deathrattle:
        // Summon two 1/1 Skeletons.'": Unholy Ritual's BG37_900e). The card is the enchantment's id without its "e…" end.
        private static readonly Regex KeywordName = new Regex(@"^[A-Z][A-Za-z'\-]*( [A-Z][A-Za-z'\-]*){0,2}$", RegexOptions.Compiled);
        private static readonly Regex EnchantmentSuffix = new Regex(@"(_G)?e\d*$", RegexOptions.Compiled);
        private static readonly Regex Quoted = new Regex("\"([^\"]+)\"", RegexOptions.Compiled);
        // What a given text can hold besides FightWords that changes a fight ("Has +3/+3 for each Battlecry you've triggered",
        // "This is Reborn with full Health", "Make your Battlecruiser's Yamato Cannon trigger twice"), and the sentences of it
        // that act only between fights.
        private static readonly Regex GivenWords = new Regex(@"Immune|with full|Battlecr(y|ies)|discard|you've cast|you cast|you summon|takes damage|kills|trigger twice", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ShopSentence = new Regex(@"(At the (end|start) of|In \d+ turns|(Whenever|After) you (play|buy|sell|Magnetize|Discover))[^.]*\.?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private bool GrantsFightText(string enchantment, Dictionary<int, int> tags)
        {
            var c = _byId(EnchantmentSuffix.Replace(enchantment, "")) ?? _byNumber(Tag(tags, TagCreatorCard));
            if (c == null) return false;
            string text = Regex.Replace(Markup.Replace(c.Text ?? "", " "), @"\s+", " ");
            Func<string, bool> acts = t => { t = ShopSentence.Replace(t, ""); return FightWords.IsMatch(t) || GivenWords.IsMatch(t); };
            // A Dark Gift (BG36_MidGameEffect_*) or a Battlecruiser upgrade says what the minion carrying it does, unquoted.
            if (c.ExternalId.IndexOf("MidGameEffect", StringComparison.Ordinal) >= 0 || (c.Categories != null && c.Categories.Contains("battlecruiser"))) return acts(text);
            foreach (Match q in Quoted.Matches(text))
                if (acts(q.Groups[1].Value)) return true;
            return false;
        }
        private const int CardTypeTrinket = 44;
        private const int TagCreatorCard = 1284;    // CREATOR_DBID: the card that made an enchantment, whose id need not hold that card's

        // An enchantment that changes another one on the same minion ("repeats") is read after it.
        private int ReadOrder(string enchantment) =>
            enchantment != null && _data.Defs.Enchantments.ContainsKey(enchantment) && _data.Defs.Enchantments[enchantment]["repeats"] != null ? 1 : 0;

        // The opponent's Player tags as this fight uses them. Bob's seat is one Player entity for every opponent, and
        // the capture reads it when the setup starts; the server sets this opponent's values a packet later from the
        // "Bacon_TagTransferPlayerE" enchantment on it: each tag the enchantment carries, and 0 for one it leaves out
        // (10 Dec game 2382: round 14's Player read 1/2 from an earlier opponent where the enchantment has 65/63, and
        // Runic Arcanist's Shiny Rings gave +66/+64 each; rounds 8 and 12 set a left-out tag to 0). Seen for the Tavern
        // spell bonus and the game-long counts (an opponent's U'cha and Tainted Tormentor match the enchantment's, 11 of 11):
        // the Blood Gem tags are left as read.
        private const int TagPlayerTier = 1377;     // PLAYER_TECH_LEVEL on a Player entity
        private const int TagCreator = 313;
        private const int TagStoredEntity = 4;      // on Lock and Load: the entity of the minion it holds (hidden from us)
        private const int TagStitchedOther = 471;   // on "Stitched" (ICC_828e): the Creation's other half, a card number
        private const string TagTransfer = "Bacon_TagTransferPlayerE";
        private Dictionary<int, int> Transferred(Dictionary<int, int> player, List<FightEntity> playerEnch)
        {
            var tr = playerEnch?.FirstOrDefault(e => e.Card == TagTransfer && e.Tags != null);
            if (tr == null || player == null) return player;
            var p = new Dictionary<int, int>(player);
            foreach (int t in new[] { TagSpellAtk, TagSpellHp }.Concat(_countTags.Keys)) { int v; p[t] = tr.Tags.TryGetValue(t, out v) ? v : 0; }
            return p;
        }

        // A side's numbers from its Player entity's tags, and its Deity: the lobby's card (game entity), its stats and
        // countdown from the side's countdown entity (script data 1 = deaths left, 2 = Attack, tag 2889 = Health),
        // else the Player's BACON_OLD_GOD_* and the card's own Deity (N).
        private void Player(Table tb, SimSide side, Dictionary<int, int> player, Dictionary<int, int> game, FightEntity countdown, bool isOurs)
        {
            var p = side.Player;
            p.SpellAtk = Tag(player, TagSpellAtk); p.SpellHp = Tag(player, TagSpellHp);
            p.GemAtk = _gemAtk + Tag(player, TagGemAtk); p.GemHp = _gemHp + Tag(player, TagGemHp);
            int deity = Tag(game, TagDeityCard), atk = Tag(player, TagDeityAtk), hp = Tag(player, TagDeityHp), left = -1;
            if (countdown?.Tags != null && Tag(countdown.Tags, TagSd2) > 0 && Tag(countdown.Tags, TagDeityCountdownHp) > 0)
            { atk = Tag(countdown.Tags, TagSd2); hp = Tag(countdown.Tags, TagDeityCountdownHp); left = Tag(countdown.Tags, TagSd1); }
            if (deity > 0)
            {
                var card = _byNumber(deity);
                if (card != null && atk > 0 && hp > 0)
                {
                    p.DeityCard = CardIndex(tb, card.ExternalId, card, GoldenDeity(tb, side), atk, hp);
                    p.DeityAtk = atk; p.DeityHp = hp;
                    // The countdown entity's count is taken as it reads, 0 included: an opponent's can come into a fight
                    // partly or wholly counted (script data 1 = 0 with tag 534 = 4 of 535 = 4, 9 Dec game 2221 round 13:
                    // Y'Shaarj came in at the right end on the first death that made room; 2 left of 3 in game 2382 round 13).
                    p.DeityCount = left >= 0 ? left : new CardText(card.Text, _data.Defs.NumberWords).Number(1);
                    p.DeityWaiting = left == 0;
                    p.DeityWakeTypes = TypeBit(_data.Rules.DeityWokenBy ?? "");
                }
                // The game entity names a Deity card in every lobby; a lobby has one only where the side has a
                // countdown entity. A fight file from before the capture took it has none: then the Player's stats
                // are all there is, and when they are 0 the Deity can't be told from no Deity.
                else if (card != null && countdown == null && _deityFromPlayerOnly && side.Board.Any(m => (tb.Input.Cards[m.Card].Types & TypeBit(_data.Rules.DeityWokenBy ?? "")) != 0))
                    Note(tb.Input, "Deity (" + (isOurs ? "our" : "their") + " stats not captured)");
            }
        }

        // Its own "wherever this is" bonus, for its Reborn copy: as many whole steps of its text's +X/+Y as its
        // stats hold above its card's (a 24/24 Timewarped Duke, +4/+4 per discard, came back 24/21: 1 Dec game 28
        // round 7). Other buffs on it can make this too much; a card with a gameCount is counted there instead.
        private void KeepOwnBonus(ref Minion m, SimCard sc, BgCard c, bool golden)
        {
            if (c == null || _data.Rules.GameCount.ContainsKey(c.ExternalId)) return;
            var wb = WhereverBonus.Match(Markup.Replace((golden ? c.TextGold : c.Text) ?? "", " "));
            if (!wb.Success) return;
            int x = int.Parse(wb.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), y = int.Parse(wb.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            int steps = Math.Min(x > 0 ? (m.Attack - sc.Attack) / x : int.MaxValue, y > 0 ? (m.MaxHealth - sc.Health) / y : int.MaxValue);
            if (steps > 0 && steps != int.MaxValue) { m.KeepAtk = steps * x; m.KeepHp = steps * y; }
        }

        // A type's "this game, wherever they are" total off the enchantment that holds it, on a minion or on the Player:
        // the largest one read is the side's.
        private void ReadTypeBonus(PlayerState p, string enchantment, Dictionary<int, int> tags)
        {
            string type;
            if (enchantment == null || !_data.Rules.TypeBonus.TryGetValue(enchantment, out type)) return;
            uint bit = TypeBit(type);
            for (int b = 0; b < 32; b++)
                if ((bit & (1u << b)) != 0) { p.TypeAtk[b] = Math.Max(p.TypeAtk[b], Tag(tags, TagSd1)); p.TypeHp[b] = Math.Max(p.TypeHp[b], Tag(tags, TagSd2)); }
        }

        /// <summary>One enchantment on a minion: a type's bonus it carries, or the effect it gives (enchantments.json).
        /// tags are its own (script data); a reported board has none, so a definition reading them runs on zeroes and a
        /// copied Deathrattle is unknown. True when it gave an effect.</summary>
        // Magnetic minions of one kind on a minion are one enchantment, their stats added up, and each one's Deathrattle still triggers:
        // an Ancestral Automaton with Auto Assemblers at 6/6 and 4/4 triggered five times (16 Dec game 875 round 13), one with 10/9 twice
        // eight times (5 Dec game 4133 round 13). One that had been buffed looks the same (4/4 and 40/40 triggered once, 4 Dec game 3060
        // round 12): the minion's tag 3670, how many are on it in all, tells them apart (right on 118 of 122 recorded minions, the others
        // had a buffed one). On a golden minion it counts only some of them, so there it is just the most there can be.
        private const int TagMagnetized = 3670;
        private static int MostStacked(int[] one, FightEntity en) => Math.Max(1, Math.Min(one[0] > 0 ? Tag(en.Tags, TagSd1) / one[0] : int.MaxValue, one[1] > 0 ? Tag(en.Tags, TagSd2) / one[1] : int.MaxValue));
        private void StackedAgain(Table tb, SimInput input, ref Minion m, FightEntity host, FightEntity en, bool golden)
        {
            int all = Tag(host.Tags, TagMagnetized); int[] one;
            if (all <= 1 || en.Card == null || !_data.Rules.Magnetic.TryGetValue(en.Card, out one)) return;
            Newtonsoft.Json.Linq.JObject d;
            if (!_data.Defs.Enchantments.TryGetValue(en.Card, out d) || d["effects"] == null) return;
            int rest = 0;
            foreach (var x in host.Enchantments)
                if (x != en && x.Card != null && _data.Rules.Magnetic.ContainsKey(x.Card)) rest += golden ? 1 : MostStacked(_data.Rules.Magnetic[x.Card], x);
            int n = Math.Min(MostStacked(one, en), golden ? all : all - rest);
            for (int k = 1; k < n; k++) m.AddGrant(GrantedOf(tb, en.Card) + 1, input.MoreGrants);
        }

        private bool Enchant(Table tb, SimInput input, int s, ref Minion m, SimCard sc, string card, Dictionary<int, int> tags, FightEntity stored = null)
        {
            if (card == null) return false;
            ReadTypeBonus(input.Sides[s].Player, card, tags);
            if (!_data.Defs.Enchantments.ContainsKey(card))
            {
                if (GrantsFightText(card, tags)) Note(input, sc.Name + " (enchanted: " + card + ")");
                return false;
            }
            if (_data.Defs.Enchantments[card]["noCombat"] != null) return (bool?)_data.Defs.Enchantments[card]["gives"] ?? false;      // known to change nothing in a fight
            // A Festergut Creation's mark: its other half (tag 471, a card number) gives its Reborn copy its Attack.
            if ((bool?)_data.Defs.Enchantments[card]["stitched"] ?? false)
            {
                int half = Tag(tags, TagStitchedOther);
                var other = half > 0 ? (_byNumber(half) ?? TokenByNumber(half)) : null;
                if (other == null) Note(input, sc.Name + " (a Creation's other half unknown)");
                else m.KeepAtk += other.Attack ?? 0;
                return false;
            }
            // "Is Reborn with full stats and Bonus Keywords" (Dark Gift: Persisting Horror; a Battlecruiser's Ultra-Capacitor): it has that from the start of the
            // fight, whatever kills it first.
            if ((bool?)_data.Defs.Enchantments[card]["fullReborn"] ?? false) { m.FullReborn = true; m.Keywords |= _data.Keywords.Bit("reborn"); return true; }
            // "Your Tavern spells give an extra +X/+Y" while the minion lives: its script data.
            if ((bool?)_data.Defs.Enchantments[card]["spellAura"] ?? false) { m.SpellAtk += Tag(tags, TagSd1); m.SpellHp += Tag(tags, TagSd2); return false; }
            // "Make your Battlecruiser's Yamato Cannon trigger twice" (Missile Pod): what that enchantment gave is there once more.
            var again = (string)_data.Defs.Enchantments[card]["repeats"];
            if (again != null)
            {
                foreach (int g in new[] { m.G1, m.G2, m.G3 }.Concat(m.More == 0 ? new int[0] : input.MoreGrants[m.More - 1].Where((x, k) => k % 2 == 0)))
                    if (g > 0 && input.Cards[g - 1].Id == again) { m.AddGrant(g, input.MoreGrants); break; }
                return true;
            }
            // "Has all minion types" (Dark Gift: Amalgamation): the minion gets its own all-types copy of its card entry.
            if ((bool?)_data.Defs.Enchantments[card]["allTypes"] ?? false) { m.Card = AllTypesOf(tb, m.Card); return false; }
            // An enchantment naming a card by dbf id in its script data: the minion has that card's Deathrattle
            // (Cunning Chameleon's copy).
            var copy = (string)_data.Defs.Enchantments[card]["copyDeathrattleFrom"];
            if (copy != null)
            {
                var from = _byNumber(Tag(tags, copy == "sd1" ? TagSd1 : TagSd2));
                if (from == null) { Note(input, sc.Name + " (copied Deathrattle unknown)"); return false; }
                m.AddGrant(-(GrantedOf(tb, from.ExternalId) + 1), input.MoreGrants);
                return true;
            }
            // "Summon a copy of {0}": the minion it keeps, as the capture read it. An opponent's is known only once its Deathrattle
            // shows it; a report never has it.
            if ((bool?)_data.Defs.Enchantments[card]["keepsMinion"] ?? false)
            {
                if (stored == null) { Note(input, sc.Name + " (its stored minion unknown)"); input.AwaitsReveal |= tags != null; return true; }
                var kept = new StoredMinion { M = Kept(tb, input, s, stored) };
                tb.Stored.Add(new KeyValuePair<int, StoredMinion>(s, kept));
                m.AddGrant(GrantedOf(tb, card, stored: kept) + 1, input.MoreGrants);
                return true;
            }
            // Its numbers in its own script data: a report without them (site boards) leaves the fight approximate.
            int sd1 = int.MinValue;
            if ((bool?)_data.Defs.Enchantments[card]["sd1InText"] ?? false)
            {
                sd1 = Tag(tags, TagSd1);
                if (sd1 <= 0) { Note(input, sc.Name + " (enchanted: " + card + ", its number unknown)"); return false; }
            }
            m.AddGrant(GrantedOf(tb, card, sd1) + 1, input.MoreGrants);
            return true;
        }

        // A minion an enchantment keeps, as a copy of it comes in: its own stats, damage too (a Mummifier kept at 1 of 2 Health came
        // back so, 22 Dec game 7254 round 8), and its enchantments. "Left": the side's bonuses are added as it comes in, since a
        // set-aside minion doesn't have them (kept at 5 Attack, in play at 6 and 8 with Undead at +1 and +3, rounds 7 and 8).
        private Minion Kept(Table tb, SimInput input, int s, FightEntity e)
        {
            SimCard sc; bool granted; Minion m;
            if (e.Tags.ContainsKey(Tags.HEALTH)) m = ReadMinion(tb, input, s, e, out sc, out granted);
            else
            {
                bool golden; granted = false;
                var c = Resolve(e.Card, Tag(e.Tags, Tags.BACON_TRIPLED_BASE_MINION_ID), out golden);
                int ci = CardIndex(tb, e.Card, c, golden || Tag(e.Tags, Tags.PREMIUM) > 0, 0, 1);
                sc = input.Cards[ci];
                m = new Minion
                {
                    Card = ci, Attack = sc.Attack, Health = sc.Health, MaxHealth = sc.Health, Tier = sc.Tier, Keywords = sc.Keywords, Sd1 = sc.Sd1, Sd2 = sc.Sd2,
                    DeathrattleTag = sc.HasDeathrattle, RallyTag = sc.HasRally, BattlecryTag = sc.HasBattlecry,
                    Shields = (sc.Keywords & _data.Keywords.Bit("divineShield")) != 0 ? 1 : 0,
                };
                Note(input, sc.Name + " (its buffs, not shown yet)"); input.Refines = true;
            }
            if (sc.Unmodelled || granted) Note(input, sc.Name + (granted ? " (enchanted)" : ""));
            m.Health = Math.Max(1, m.Health); m.Left = true;
            return m;
        }

        // What a kept minion already has of its side's count of its card ("for each other ... this game"): all but itself.
        private static void KeptCounts(Table tb)
        {
            foreach (var k in tb.Stored)
            {
                int[] gc; int card = k.Value.M.Card;
                if (!tb.Input.Sides[k.Key].Player.GameCount.TryGetValue(card, out gc)) continue;
                int had = tb.Input.Cards[card].CountsDeaths ? gc[0] : Math.Max(0, gc[0] - 1);
                if (k.Value.M.Attack < tb.Input.Cards[card].Attack + had * gc[1]) continue;      // the printed card alone
                k.Value.M.LeftAtk = had * gc[1]; k.Value.M.LeftHp = had * gc[2];
            }
        }

        // A card entry's copy that has every minion type (same definition and numbers).
        private int AllTypesOf(Table tb, int ci)
        {
            var o = tb.Input.Cards[ci];
            if (o.AllTypes) return ci;
            string key = o.Id + (o.Golden ? "|G" : "") + "|All";
            int i;
            if (tb.Index.TryGetValue(key, out i)) return i;
            var sc = new SimCard
            {
                Id = o.Id, Name = o.Name, Attack = o.Attack, Health = o.Health, Tier = o.Tier, Keywords = o.Keywords, Golden = o.Golden,
                Unmodelled = o.Unmodelled, AllTypes = true, Sd1 = o.Sd1, Sd2 = o.Sd2, Def = o.Def, IsDeity = o.IsDeity, HasBattlecry = o.HasBattlecry, HasDeathrattle = o.HasDeathrattle, HasRally = o.HasRally, GameScript = o.GameScript,
            };
            foreach (var b in _typeBit.Values) sc.Types |= b;
            tb.Input.Cards.Add(sc);
            return tb.Index[key] = tb.Input.Cards.Count - 1;
        }

        // A hand card that is no minion. One with a definition keeps its count in script data 1 (a Lockbox's turns left; a
        // report without it: as a new one).
        private HandCard HandOther(Table tb, string id, int sd1)
        {
            var c = id != null && _data.Defs.Cards.ContainsKey(id) ? _byId(id) : null;
            if (c == null) return new HandCard(id);
            int i = CardIndex(tb, id, c, false, 0, 0);
            return new HandCard(id, i, sd1 > 0 ? sd1 : tb.Input.Cards[i].Sd1);
        }

        // One of a side's other cards that act in the fight, once per card, with the count it starts at.
        // again: each copy acts for itself (two Funeral Wreaths each gave their card: 14 Oct game 77777 round 12).
        private static void AddOther(SimSide side, int card, int count, bool again = false)
        {
            if (!again && side.Others.Contains(card)) return;
            side.Others.Add(card); side.OtherCounts.Add(count);
        }

        // "Your Undead have +20 Attack" of a side's trinket: the minions on the board have it in their stats; what comes in during
        // the fight gets it, tokens, Reborn copies and the Deity (25 Oct game 4822 rounds 11-14 beside a Hammer of Twilight, 28 Nov
        // game 4770 round 12 beside an Artisanal Urn). sd1, sd2: the trinket's own numbers.
        private static void Standing(Table tb, SimSide side, int card, int sd1, int sd2)
        {
            var def = tb.Input.Cards[card].Def;
            if (def == null) return;
            Func<Value, int> v = x => x == null ? 0 : x.K == Value.Kind.Script ? (x.N == 1 ? sd1 : sd2) : x.N;
            foreach (var st in def.Standing) side.Player.AddStanding(st.Types, v(st.Atk), v(st.Hp));
        }

        // "Your Brann Bronzebeards are both Murlocs and Dragons" ("giveTypes"): those minions of the side get a card entry with the types.
        private void GiveTypes(Table tb)
        {
            foreach (var side in tb.Input.Sides)
                foreach (int o in side.Others)
                {
                    Newtonsoft.Json.Linq.JObject d;
                    if (!_data.Defs.Cards.TryGetValue(tb.Input.Cards[o].Id, out d) || d["giveTypes"] == null) continue;
                    string id = (string)d["giveTypes"]["card"]; uint types = 0;
                    foreach (var t in d["giveTypes"]["types"]) types |= TypeBit((string)t);
                    for (int i = 0; i < side.Board.Count; i++)
                    {
                        var m = side.Board[i]; var c = tb.Input.Cards[m.Card];
                        if (c.Id != id || (c.Types & types) == types) continue;
                        string key = c.Id + (c.Golden ? "|G" : "") + "|" + types; int at;
                        if (!tb.Index.TryGetValue(key, out at))
                        {
                            var typed = c.Clone(); typed.Types |= types;
                            tb.Input.Cards.Add(typed); at = tb.Index[key] = tb.Input.Cards.Count - 1;
                        }
                        m.Card = at; side.Board[i] = m;
                    }
                }
        }

        // The side's Deity is golden (Mask of Ancient Ones: a golden C'Thun woke, 8 Nov log2145067759 rounds 9-11).
        private bool GoldenDeity(Table tb, SimSide side) =>
            side.Others.Any(o => _data.Defs.Cards.ContainsKey(tb.Input.Cards[o].Id) && ((bool?)_data.Defs.Cards[tb.Input.Cards[o].Id]["goldenDeity"] ?? false));

        // A hero power's skin or lettered variant ("TB_BaconShop_HP_041h": A Tale of Kings on Murlocs) is that hero power.
        private static readonly Regex Variant = new Regex(@"(?<=\d)[a-z]$|_SKIN_.*$", RegexOptions.Compiled);
        private bool Reviewed(string id) => _data.Defs.Cards.ContainsKey(id) || _data.Defs.NoCombat.ContainsKey(id);

        // A count that a side keeps for a minion of its own ("sideCard": Timewarped Boar's "every third friendly Timewarped Boar"),
        // as one of the side's other cards. The minions show what is left of it as their script data 1.
        private void SideCards(Table tb)
        {
            foreach (var side in tb.Input.Sides)
                foreach (var m in side.Board)
                {
                    Newtonsoft.Json.Linq.JObject d;
                    if (!_data.Defs.Cards.TryGetValue(tb.Input.Cards[m.Card].Id, out d) || d["sideCard"] == null) continue;
                    string id = (string)d["sideCard"];
                    int i = CardIndex(tb, id, TokenCard(id), false, 0, 1);
                    AddOther(side, i, m.Sd1 > 0 ? m.Sd1 : tb.Input.Cards[i].Sd1);
                }
        }

        // Whether a card on that side's board or in its hand brings hand minions into the fight.
        private static bool SummonsFromHand(SimInput input, SimSide side) =>
            side.Board.Select(m => m.Card).Concat(side.Hand.Where(h => h.IsMinion).Select(h => h.Card))
                .Any(i => input.Cards[i].Def != null && input.Cards[i].Def.Effects.Any(e => e.Actions.Any(a => a is SummonFromHand || a is SummonHandCopy)));

        // A minion of a fight file with everything on it. granted: it has an effect, given by an enchantment, that is not modelled.
        private Minion ReadMinion(Table tb, SimInput input, int s, FightEntity e, out SimCard sc, out bool granted)
        {
            var t = e.Tags;
            int atk = Tag(t, Tags.ATK), hp = Tag(t, Tags.HEALTH) - Tag(t, Tags.DAMAGE);
            bool golden;
            var c = Resolve(e.Card, Tag(t, Tags.BACON_TRIPLED_BASE_MINION_ID), out golden);
            golden |= Tag(t, Tags.PREMIUM) > 0;
            int ci = CardIndex(tb, e.Card, c, golden, atk, hp);
            sc = input.Cards[ci];
            var m = new Minion
            {
                Card = ci, Attack = atk, Health = hp,
                Tier = Tag(t, Tags.TECH_LEVEL) > 0 ? Tag(t, Tags.TECH_LEVEL) : sc.Tier,
                Keywords = _data.Keywords.FromTags(t), Sd1 = Tag(t, TagSd1), Sd2 = Tag(t, TagSd2),
                DeathrattleTag = Tag(t, Tags.DEATHRATTLE) > 0, RallyTag = Tag(t, Tags.RALLY) > 0, BattlecryTag = Tag(t, Tags.BATTLECRY) > 0,
                MaxHealth = Math.Max(Tag(t, Tags.HEALTH), hp),
            };
            // "openTag": a Mission is done once the minion has lost this tag, whatever its script data says (Patron Gatherer).
            Newtonsoft.Json.Linq.JObject own;
            if (c != null && _data.Defs.Cards.TryGetValue(c.ExternalId, out own) && own["openTag"] != null && Tag(t, (int)own["openTag"]) == 0) m.Sd1 = 0;
            KeepOwnBonus(ref m, sc, c, golden);
            // Effects its enchantments give it (enchantments.json): Timewarped Nightmare's gift, and the like.
            bool grantedAll = false;
            if (e.Enchantments != null)
                foreach (var en in e.Enchantments.OrderBy(x => ReadOrder(x.Card))) { grantedAll |= Enchant(tb, input, s, ref m, sc, en.Card, en.Tags, en.Stored); StackedAgain(tb, input, ref m, e, en, golden); }
            m.Shields = (m.Keywords & _data.Keywords.Bit("divineShield")) != 0 ? Math.Max(1, Tag(t, Tags.DIVINE_SHIELD)) : 0;
            // An effect given by an enchantment (a Deathrattle, a Rally, a trigger) that the card has not of its own.
            granted = !sc.Unmodelled && !grantedAll && ((m.DeathrattleTag && !sc.HasDeathrattle) || (m.RallyTag && !sc.HasRally)
                           || (Tag(t, Tags.TRIGGER_VISUAL) > 0 && sc.Def == null && !_data.Defs.NoCombat.ContainsKey(sc.Id)));
            return m;
        }

        /// <summary>A fight from the fight file, with the round's numbers from the match record.</summary>
        public SimInput FromFight(RecordedFight f, RecordedTurn turn)
        {
            var tb = NewTable(); var input = tb.Input;
            var sides = new[] { f.Mine, f.Theirs };
            // Each side's hand as the fight starts: ours from the fight file, the opponent's the copies the game sends while the
            // fight is set up (FightCapture.OpponentHand). A hand minion is read exactly as one on the board: a copy of it
            // summoned in the fight has its keywords and effects too.
            // A card the fight itself adds sits in the hand already while the fight is set up: it was made after the
            // opponent's fight copies, so its entity id is higher (game of 4 Dec 13:40, round 8: a Lockbox and four Staffs).
            int madeInFight = f.Theirs.Minions.Count > 0 ? f.Theirs.Minions.Min(x => x.Id) : int.MaxValue;
            var handNotes = new[] { new List<string>(), new List<string>() };
            for (int s = 0; s < 2; s++)
            {
                var hand = (sides[s].Hand ?? new List<FightEntity>()).Where(h => h.Id <= madeInFight).ToList();
                int boardCount = sides[s].Minions.Count, at = 0;
                foreach (var e in sides[s].Minions.Concat(hand))
                {
                    var t = e.Tags;
                    bool inHand = at++ >= boardCount; int noted = input.Unmodelled.Count;
                    if (inHand && Tag(t, Tags.CARDTYPE) != 4) { input.Sides[s].Hand.Add(HandOther(tb, e.Card, Tag(t, TagSd1))); continue; }
                    SimCard sc; bool granted;
                    var m = ReadMinion(tb, input, s, e, out sc, out granted);
                    if (inHand)
                    {
                        input.Sides[s].Hand.Add(new HandCard(e.Card, m));
                        // What its enchantments hold unknown matters only when it can come into the fight (below). A hand card
                        // that acts from the hand in a fight, not modelled: approximate.
                        handNotes[s].AddRange(input.Unmodelled.Skip(noted).Select(x => x + " (in hand)"));
                        input.Unmodelled.RemoveRange(noted, input.Unmodelled.Count - noted);
                        bool g; var c = sc.Unmodelled ? Resolve(e.Card, Tag(t, Tags.BACON_TRIPLED_BASE_MINION_ID), out g) : null;
                        if (c != null && InHandWords.IsMatch(Markup.Replace(c.Text ?? "", " "))) Note(input, c.Name + " (in hand)");
                        continue;
                    }
                    input.Sides[s].Board.Add(m);
                    if (sc.Unmodelled || granted) Note(input, sc.Name + (granted ? " (enchanted)" : ""));
                }
                if (handNotes[s].Count > 0 && SummonsFromHand(input, input.Sides[s])) foreach (string n in handNotes[s]) Note(input, n);
            }
            // Hero powers, waiting spells, trinkets, quest rewards and the like: those in cards/others.json act in the
            // fight (once per card: a seat can hold two entities of one hero power); any other that no-combat.json does not
            // list makes the fight approximate, as a minion does.
            var standing = new List<Action>();
            for (int s = 0; s < 2; s++)
                foreach (var other in sides[s].Others.Concat(NamedSecrets(sides[s])))
                {
                    var o = other;
                    if (Tag(o.Tags, Tags.CARDTYPE) == 3 || string.IsNullOrEmpty(o.Card)) continue;     // the hero itself
                    if (FightCapture.IsShopSpell(Tag(o.Tags, Tags.CARDTYPE), Tag(o.Tags, Tags.ZONE))) continue;     // Bob's next shop, in fight files from before the capture left it out
                    if (!Reviewed(o.Card) && _byId(o.Card) == null) o = new FightEntity { Id = o.Id, Card = Variant.Replace(o.Card, ""), Tags = o.Tags };
                    if (_data.Defs.NoCombat.ContainsKey(o.Card)) continue;
                    if (_data.Defs.Cards.ContainsKey(o.Card))
                    {
                        // "(Unlocks on Turn 7.)": it acts from that round's fight on (Frostwolf Fervor, Stormpike Strength:
                        // their first triggers in the Power logs of 8-13 Nov were all in round 7 or later).
                        int fromRound = (int?)_data.Defs.Cards[o.Card]["fromRound"] ?? 0;
                        if (f.Number < fromRound) continue;
                        // "made": the card makes minions the client learns of only from the fight's own packet (Lock and
                        // Load). Before that packet they are missing: the fight is approximate when one is stored (tag 4).
                        if ((bool?)_data.Defs.Cards[o.Card]["made"] ?? false)
                        {
                            foreach (var me in (sides[s].Made ?? new List<FightEntity>()).Where(x => Tag(x.Tags, TagCreator) == 0 || Tag(x.Tags, TagCreator) == o.Id))
                            {
                                bool mg; var mc = Resolve(me.Card, Tag(me.Tags, Tags.BACON_TRIPLED_BASE_MINION_ID), out mg);
                                mg |= Tag(me.Tags, Tags.PREMIUM) > 0;
                                if (mc == null) { Note(input, me.Card + " (made by " + o.Card + ")"); continue; }
                                if (me.Enchantments != null)
                                {
                                    var kept = new StoredMinion { M = Kept(tb, input, s, me) };
                                    tb.Stored.Add(new KeyValuePair<int, StoredMinion>(s, kept)); input.Sides[s].Made.Add(kept);
                                    continue;
                                }
                                input.Sides[s].Made.Add(new StoredMinion { M = new Minion { Card = CardIndex(tb, me.Card, mc, mg, mc.Attack ?? 0, mc.Health ?? 1) }, AsPrinted = true });
                                if (!me.Tags.ContainsKey(Tags.HEALTH)) { Note(input, mc.Name + " (its buffs, not shown yet)"); input.Refines = true; }
                            }
                            if (input.Sides[s].Made.Count == 0 && Tag(o.Tags, TagStoredEntity) != 0)
                            {
                                Note(input, (string)_data.Defs.Cards[o.Card]["name"] + " (its minion is not shown yet)");
                                input.AwaitsReveal = true;
                            }
                        }
                        var oc = _byId(o.Card) ?? TokenCard(o.Card);      // a Secret is in tokens.json: the card data has none
                        int oi = oc == null ? -1 : CardIndex(tb, oc.ExternalId, oc, false, 0, 1);
                        // "countTag": the number its text shows is another tag than script data 1 (Wax Warband's is 2889: 1, 4 and 6
                        // in three fights that gave +1/+1, +4/+4 and +6/+6).
                        int? countTag = (int?)_data.Defs.Cards[o.Card]["countTag"]; int count = Tag(o.Tags, countTag ?? TagSd1);
                        if (countTag != null && count <= 0) Note(input, (string)_data.Defs.Cards[o.Card]["name"] + " (its number unknown)");
                        if (oi >= 0)
                        {
                            AddOther(input.Sides[s], oi, count, Tag(o.Tags, Tags.CARDTYPE) == CardTypeTrinket);
                            var sd = input.Sides[s]; standing.Add(() => Standing(tb, sd, oi, Tag(o.Tags, TagSd1), Tag(o.Tags, TagSd2)));
                        }
                        continue;
                    }
                    var c = _byId(o.Card) ?? TokenCard(o.Card);
                    Note(input, c == null ? o.Card : c.Name + " (" + (c.CardType ?? "card") + ")");
                }
            SideCards(tb);
            input.Sides[0].HeroTier = turn.Tier;
            // An old fight file without our hand: the match record's ids.
            if (f.Mine.Hand == null && turn.Hand != null) foreach (var id in turn.Hand) input.Sides[0].Hand.Add(HandOther(tb, id, 0));
            // A Secret of theirs whose card is not known yet: the fight's own packet shows it when it goes off.
            if (f.Theirs.HiddenSecrets != null && f.Theirs.HiddenSecrets.Count > 0) { Note(input, "a hidden Secret"); input.AwaitsReveal = true; }
            // Cards of theirs never shown count as blank ones. When a minion of theirs discards (Timewarped Replicator), the
            // fight's own packet shows a discarded card that does something (a Growing Ooze): worth waiting for.
            if (input.Sides[1].Hand.Any(h => h.Id == "") && input.Sides[1].Board.Any(m => input.Cards[m.Card].Def != null && input.Cards[m.Card].Def.Effects.Any(e => e.Actions.Any(a => a is Discard))))
                input.AwaitsReveal = true;
            // The opponent's tavern tier: their fight Player's own (PLAYER_TECH_LEVEL, set for this opponent as the setup
            // ends), else the match record's. The record lags in a live game: an opponent who had just gone to tier 2 was
            // still 1 there, and a loss read 3 damage where the game dealt 4 (owner, live, 2026-12-10). In 188 fed fights
            // the two agree.
            int tier = f.Theirs.Player != null ? Tag(f.Theirs.Player, TagPlayerTier) : 0;
            if (tier <= 0 && !turn.Tiers.TryGetValue(turn.Opponent, out tier)) tier = 1;
            input.Sides[1].HeroTier = tier;
            input.Sides[0].HeroHealth = turn.Health;
            int hpOpp; input.Sides[1].HeroHealth = turn.Healths.TryGetValue(turn.Opponent, out hpOpp) ? hpOpp : 0;
            bool ghost = turn.Healths.ContainsKey(turn.Opponent) && hpOpp <= 0;
            _deityFromPlayerOnly = f.Mine.Deity == null && f.Theirs.Deity == null && f.Mine.Player != null && Tag(f.Mine.Player, TagDeityAtk) > 0;
            Player(tb, input.Sides[0], f.Mine.Player, f.Game, f.Mine.Deity, true);
            Player(tb, input.Sides[1], Transferred(f.Theirs.Player, f.Theirs.PlayerEnchantments), f.Game, f.Theirs.Deity, false);
            input.Sides[1].Player.Ghost = ghost;
            SpellAuras(tb, input.Sides[0], false);
            SpellAuras(tb, input.Sides[1], f.Theirs.Player != null && f.Theirs.PlayerEnchantments != null && f.Theirs.PlayerEnchantments.Any(e => e.Card == TagTransfer && e.Tags != null));
            GameCounts(tb, input.Sides[0], f.Mine.PlayerEnchantments);
            GameCounts(tb, input.Sides[1], f.Theirs.PlayerEnchantments);
            TagCounts(input.Sides[0], f.Mine.Player);
            TagCounts(input.Sides[1], Transferred(f.Theirs.Player, f.Theirs.PlayerEnchantments));
            DeathCounts(tb, input.Sides[0], f.Mine.PlayerEnchantments);
            DeathCounts(tb, input.Sides[1], f.Theirs.PlayerEnchantments);
            foreach (var add in standing) add();       // on top of the "this game" totals
            KeptCounts(tb);
            GiveTypes(tb);
            if (Tag(f.Game, TagDamageCapOn) > 0) input.DamageCap = Tag(f.Game, TagDamageCap);
            LinkGolden(tb); LinkPlain(tb);
            return input;
        }

        /// <summary>A reported final board (the recorder's letters for keywords) against another.</summary>
        public SimInput FromReported(IList<RecordedMinion> mine, int myTier, IList<RecordedMinion> theirs, int theirTier, int cap)
        {
            var tb = NewTable(); var input = tb.Input; input.DamageCap = cap;
            var boards = new[] { mine, theirs };
            for (int s = 0; s < 2; s++)
            {
                foreach (var r in boards[s])
                {
                    bool golden;
                    var c = Resolve(r.Card, 0, out golden);
                    golden |= r.Golden;
                    int ci = CardIndex(tb, r.Card, c, golden, r.Attack, r.Health);
                    var sc = input.Cards[ci];
                    var m = new Minion { Card = ci, Attack = r.Attack, Health = r.Health, MaxHealth = r.Health, Tier = r.Tier > 0 ? r.Tier : sc.Tier };
                    string kw = r.Keywords ?? "";
                    foreach (var pair in Letters) if (kw.IndexOf(pair.Key) >= 0) m.Keywords |= _data.Keywords.Bit(pair.Value);
                    m.Keywords |= sc.Keywords & _data.Keywords.Bit("resilient");    // no letter for it
                    m.Shields = (m.Keywords & _data.Keywords.Bit("divineShield")) != 0 ? 1 : 0;
                    m.DeathrattleTag = kw.IndexOf('d') >= 0; m.RallyTag = kw.IndexOf('r') >= 0;
                    m.BattlecryTag = sc.HasBattlecry;              // no letter for it
                    bool grantedAll = false;
                    if (r.Enchantments != null)
                        foreach (var en in r.Enchantments.OrderBy(x => ReadOrder(x.Key)))
                            for (int k = 0; k < Math.Max(1, en.Value); k++) grantedAll |= Enchant(tb, input, s, ref m, sc, en.Key, null);
                    input.Sides[s].Board.Add(m);
                    bool granted = !sc.Unmodelled && !grantedAll && ((m.DeathrattleTag && !sc.HasDeathrattle) || (m.RallyTag && !sc.HasRally)
                                   || (kw.IndexOf('t') >= 0 && sc.Def == null && !_data.Defs.NoCombat.ContainsKey(sc.Id)));
                    if (sc.Unmodelled || granted) Note(input, sc.Name + (granted ? " (enchanted)" : ""));
                }
            }
            SideCards(tb);
            input.Sides[0].HeroTier = myTier; input.Sides[1].HeroTier = theirTier;
            input.Sides[0].Player.GemAtk = input.Sides[1].Player.GemAtk = _gemAtk;
            input.Sides[0].Player.GemHp = input.Sides[1].Player.GemHp = _gemHp;
            foreach (var side in input.Sides) SpellAuras(tb, side, false);
            LinkGolden(tb); LinkPlain(tb);
            return input;
        }

        /// <summary>
        /// A test board from short specs: "&lt;card id | vanilla&gt; atk/hp [t&lt;tier&gt;] [keyword ids,…] [golden] [sd=a,b]".
        /// Keywords are only the ones written (a card's own are not added), so a fixture says exactly what it means.
        /// "ench=&lt;id&gt;[:sd1[:sd2]]" puts an enchantment on the minion (as in a fight file; may be repeated), "dr" / "rally" a
        /// DEATHRATTLE / RALLY tag its card doesn't have, "stored=&lt;card id&gt;:atk/hp[:golden]" the minion its enchantments keep. A side's Player: {"spell":[a,h], "gem":[a,h], "ench":{"&lt;id&gt;":sd1 | [sd1,sd2]}}: what its Tavern spells
        /// and Blood Gems add, and its Player's enchantments (an empty "ench" = read, and none there); "deity":[id,a,h,left] its Deity,
        /// "count":{name:n} its game-long counts (rules.json counters).
        /// </summary>
        public SimInput FromSpec(IList<string> us, IList<string> them, int ourTier, int theirTier, int cap, IList<string> usHand = null,
            IList<string> usOthers = null, IList<string> themOthers = null, Newtonsoft.Json.Linq.JObject usPlayer = null, Newtonsoft.Json.Linq.JObject themPlayer = null)
        {
            var tb = NewTable(); var input = tb.Input; input.DamageCap = cap;
            // Each seat's other cards (hero powers, Secrets) by id, "sd=n" the count one has left (else a new one's).
            var others = new[] { usOthers, themOthers }; var standing = new List<Action>();
            for (int s = 0; s < 2; s++)
                foreach (string spec in others[s] ?? new string[0])
                {
                    var parts = spec.Split(' '); string id = parts[0];
                    var oc = _byId(id) ?? TokenCard(id);
                    if (oc == null) throw new FormatException("fixture: no card " + id);
                    int oi = CardIndex(tb, oc.ExternalId, oc, false, 0, 1);
                    var sds = parts.Length > 1 ? parts[1].Substring(3).Split(',').Select(int.Parse).ToArray() : new[] { input.Cards[oi].Sd1 };
                    AddOther(input.Sides[s], oi, sds[0], oc.CardType == "trinket");
                    var os = input.Sides[s]; standing.Add(() => Standing(tb, os, oi, sds[0], sds.Length > 1 ? sds[1] : 0));
                }
            // Our hand, left to right: a minion as on the board ("cardId a/h ..."), anything else "cardId [sd=a]".
            var boards = new[] { us, them };
            for (int s = 0; s < 2; s++)
            {
                int at = 0;
                foreach (string spec in boards[s].Concat(s == 0 && usHand != null ? usHand : new string[0]))
                {
                    var parts = spec.Split(' ');
                    bool inHand = at++ >= boards[s].Count;
                    if (inHand && (parts.Length < 2 || parts[1].IndexOf('/') < 0))
                    {
                        input.Sides[s].Hand.Add(HandOther(tb, parts[0], parts.Length < 2 ? 0 : int.Parse(parts[1].Substring(3))));
                        continue;
                    }
                    var st = parts[1].Split('/');
                    int atk = int.Parse(st[0]), hp = int.Parse(st[1]);
                    bool golden = parts.Contains("golden");
                    int ci; BgCard from = null;
                    if (parts[0] == "vanilla")
                    {
                        input.Cards.Add(new SimCard { Id = "vanilla", Name = "vanilla " + atk + "/" + hp, Attack = atk, Health = hp, Tier = 1 });
                        ci = input.Cards.Count - 1;
                    }
                    else
                    {
                        bool g; var c = Resolve(parts[0], 0, out g);
                        if (c == null) throw new FormatException("fixture: no card " + parts[0]);
                        ci = CardIndex(tb, parts[0], c, golden || g, atk, hp); from = c;
                    }
                    var m = new Minion
                    {
                        Card = ci, Attack = atk, Health = hp, MaxHealth = hp, Tier = input.Cards[ci].Tier,
                        BattlecryTag = input.Cards[ci].HasBattlecry, DeathrattleTag = input.Cards[ci].HasDeathrattle, RallyTag = input.Cards[ci].HasRally,
                    };
                    KeepOwnBonus(ref m, input.Cards[ci], from, input.Cards[ci].Golden);
                    var ench = new List<string>(); FightEntity stored = null;
                    foreach (string p in parts.Skip(2))
                    {
                        if (p.StartsWith("stored=", StringComparison.Ordinal))
                        {
                            var v = p.Substring(7).Split(':'); var at2 = v[1].Split('/'); bool kg; var kc = Resolve(v[0], 0, out kg);
                            stored = new FightEntity { Card = v[0], Tags = new Dictionary<int, int> { { Tags.ATK, int.Parse(at2[0]) }, { Tags.HEALTH, int.Parse(at2[1]) }, { Tags.PREMIUM, v.Length > 2 ? 1 : 0 }, { Tags.DEATHRATTLE, kc != null && HasKeyword(kc, "Deathrattle") ? 1 : 0 } } };
                            continue;
                        }
                        if (p == "golden") continue;
                        if (p == "dr") { m.DeathrattleTag = true; continue; }
                        if (p == "rally") { m.RallyTag = true; continue; }
                        if (p.StartsWith("ench=", StringComparison.Ordinal)) { ench.Add(p.Substring(5)); continue; }
                        if (p.Length > 1 && p[0] == 't' && char.IsDigit(p[1])) { m.Tier = int.Parse(p.Substring(1)); continue; }
                        if (p.StartsWith("sd=", StringComparison.Ordinal)) { var v = p.Substring(3).Split(','); m.Sd1 = int.Parse(v[0]); if (v.Length > 1) m.Sd2 = int.Parse(v[1]); continue; }
                        foreach (string k in p.Split(','))
                        {
                            ulong bit = _data.Keywords.Bit(k);
                            if (bit == 0) throw new FormatException("fixture: no keyword " + k);
                            m.Keywords |= bit;
                        }
                    }
                    foreach (string en in ench.OrderBy(x => ReadOrder(x.Split(':')[0])))
                    {
                        var v = en.Split(':');
                        Enchant(tb, input, s, ref m, input.Cards[ci], v[0], ScriptTags(v.Skip(1).Select(int.Parse).ToArray()), stored);
                    }
                    m.Shields = (m.Keywords & _data.Keywords.Bit("divineShield")) != 0 ? 1 : 0;
                    if (inHand) input.Sides[s].Hand.Add(new HandCard(parts[0], m)); else input.Sides[s].Board.Add(m);
                }
            }
            SideCards(tb);
            input.Sides[0].HeroTier = ourTier; input.Sides[1].HeroTier = theirTier;
            foreach (var side in input.Sides) { side.Player.GemAtk = _gemAtk; side.Player.GemHp = _gemHp; }
            var players = new[] { usPlayer, themPlayer };
            for (int s = 0; s < 2; s++)
            {
                if (players[s] == null) continue;
                var pl = input.Sides[s].Player;
                if (players[s]["spell"] != null) { pl.SpellAtk = (int)players[s]["spell"][0]; pl.SpellHp = (int)players[s]["spell"][1]; }
                if (players[s]["gem"] != null) { pl.GemAtk = _gemAtk + (int)players[s]["gem"][0]; pl.GemHp = _gemHp + (int)players[s]["gem"][1]; }
                foreach (var n in (players[s]["count"] as Newtonsoft.Json.Linq.JObject)?.Properties() ?? Enumerable.Empty<Newtonsoft.Json.Linq.JProperty>()) pl.Counters[n.Name] = (int)n.Value;
                // Its Deity asleep: [card id, Attack, Health, deaths left].
                if (players[s]["deity"] != null)
                {
                    var dc = _byId((string)players[s]["deity"][0]);
                    if (dc == null) throw new FormatException("fixture: no card " + players[s]["deity"][0]);
                    pl.DeityAtk = (int)players[s]["deity"][1]; pl.DeityHp = (int)players[s]["deity"][2]; pl.DeityCount = (int)players[s]["deity"][3];
                    pl.DeityCard = CardIndex(tb, dc.ExternalId, dc, GoldenDeity(tb, input.Sides[s]), pl.DeityAtk, pl.DeityHp); pl.DeityWakeTypes = TypeBit(_data.Rules.DeityWokenBy ?? "");
                }
                var on = players[s]["ench"] as Newtonsoft.Json.Linq.JObject;
                if (on != null)
                {
                    var list = on.Properties().Select(e => new FightEntity
                    {
                        Card = e.Name, Tags = ScriptTags(e.Value is Newtonsoft.Json.Linq.JArray ? e.Value.ToObject<int[]>() : new[] { (int)e.Value }),
                    }).ToList();
                    GameCounts(tb, input.Sides[s], list);
                    DeathCounts(tb, input.Sides[s], list);
                }
            }
            foreach (var add in standing) add();
            GiveTypes(tb);
            foreach (var side in input.Sides) SpellAuras(tb, side, false);
            LinkGolden(tb); LinkPlain(tb);
            return input;
        }

        private static Dictionary<int, int> ScriptTags(int[] v)
        {
            var t = new Dictionary<int, int>();
            if (v.Length > 0) t[TagSd1] = v[0];
            if (v.Length > 1) t[TagSd2] = v[1];
            return t;
        }

        /// <summary>A card of the card data, else a token of tokens.json (for the lint).</summary>
        public HsbgCardLookup.Search.BgCard CardOrToken(string id) => _byId(id) ?? TokenCard(id);

        /// <summary>Compiles every definition once against the card data (the lint's check).</summary>
        public void CompileAll()
        {
            foreach (var id in _data.Defs.Cards.Keys.ToList())
            {
                var c = _byId(id) ?? TokenCard(id);
                if (c == null) { Errors[id] = "not in the card data or tokens.json"; continue; }
                var tb = NewTable();
                CardIndex(tb, id, c, false, 0, 0);
                CardIndex(tb, id, c, true, 0, 0);
            }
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
