using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace HsbgCardLookup.Sim.Effects
{
    /// <summary>When an effect runs. See docs/branches/combat-sim/combat-sim.md, "Card tree".</summary>
    public enum Trigger
    {
        StartOfCombat,      // before the first attack
        HeroPowerStartOfCombat,     // a hero power's Start of Combat on the minion it marked: with the hero powers, before every minion's
        Deathrattle,        // when it dies (Titus-type auras add runs)
        Rally,              // it attacks: before the damage (seen in recorded fights, 2026-12-02)
        Avenge,             // after N friendly minions died while it was there; counts again
        FriendlyAttacks,    // a friendly minion, this one too (of a type, or with Rally), attacks: before the damage ("other": not this one)
        Attacked,           // it is attacked: before the damage
        KillsByAttack,      // it attacked and killed the target (excess damage known)
        Summoned,           // a friendly minion was summoned (of a type)
        AfterSummoned,      // the same, for a text that says "After you summon": read from the text, run once every "whenever" has
        ExcessSummon,       // a friendly summon found the board full
        FriendlyDies,       // another friendly minion died (of a type, or with a Deathrattle)
        TakesDamage,        // it took damage (after the hit)
        FriendlyKills,      // a friendly minion killed an enemy
        FriendlyGainsBonusKeyword,  // a friendly minion gained a Bonus Keyword it lacked
        FriendlyLosesShield,        // a friendly minion lost a Divine Shield ("other": not this one)
        ShieldPrevents,     // a friendly Divine Shield took a hit: value "amount" = the damage it stopped
        StatsGained,        // it gained stats: values "gainedAtk" / "gainedHp"
        FriendlyGainsAttack,        // a friendly minion gained Attack
        GemPlayed,          // a Blood Gem was played on it
        DeathrattleTriggered,       // a friendly Deathrattle ran (one run each)
        SpaceEachCombat,    // the first time this combat its side has space (after Start of Combat, after each death phase)
        Awakens,            // the Deity woke up
        CardAdded,          // a card was added to the side's hand
        CastsTavernSpell,   // the side's player cast a Tavern spell: before the spell acts ("whenever"), or on.after once it has ("after")
        FriendlyAttacked,   // a friendly minion (this one too) is attacked: before the damage
        FriendlyGemPlayed,  // a Blood Gem was played on a friendly minion (this one too)
        FriendlyStatsGained,        // another friendly minion gained stats: values "gainedAtk" / "gainedHp"
        Battlecry,          // only when something makes it trigger in a fight (Timewarped Rylak, Timewarped Greenskeeper)
        BattlecryTriggered, // a friendly Battlecry ran (one run each)
        MinionDies,         // another minion died, on either side
        FriendlyReborn,     // a friendly minion came back with Reborn
        StartOfCombatInHand,        // "Start of Combat: If this minion is in your hand" (the hand card is the context's)
        Discarded,          // "If you discard this": the hand card itself, as it leaves the hand
        FriendlyDiscard,    // "Whenever you discard a card"
        FriendlyDamaged,    // a Secret's: a friendly minion took damage from a living enemy minion (on.min = the least amount)
        DealsDamage,        // it dealt damage to an enemy (after the hit, also when that hit killed it): value "amount"
        Settled,            // what just acted is over: an attack's damage has landed (its dead still on the board), a Deathrattle,
                            // a summon or another effect has resolved (Missions that wait for a state; on.atk, "if": "boardFull")
        SpellCastOn,        // the player casts a spell on it ("whenever you cast a spell on this"; on.by "any": whoever casts it). A Blood Gem is GemPlayed
        FriendlySpellCastOn,        // the player casts a spell on a friendly minion (of a type), this one too
        HeroDamaged,        // the side's hero took damage inside the fight (Dream Inquisitor): value "amount"
        Magnetized,         // a Mech was magnetized to a friendly minion (the trigger's other), this one too
        FriendlyHasAttacked,        // a friendly minion's attack is over: its damage has landed, its dead are still on the board ("after a friendly Quilboar attacks")
        LastDies,           // the side's last minion has died, and all its death set off is over: once a fight
        Opens,              // a hand card's countdown (its script data 1) reached 0 (a Lockbox)
    }

    /// <summary>A standing rule while the minion lives: "your Deathrattles trigger an extra time", cleave.</summary>
    public enum Aura { TargetedSpellTimes, DeathrattleExtra, Cleave, ImmuneWhileAttacking, BattlecryExtra, FirstAttacksImmune, BattlecryMore, FirstDeathrattleExtra, TavernSpellMore, ExtraGems, GainsTimes }

    /// <summary>Whose gains a GainsTimes aura multiplies: its own, its neighbours', every friendly minion's.</summary>
    public enum AuraReach { Self, Adjacent, Friendly }

    /// <summary>Names an action class for a definition's "do".</summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class EffectActionAttribute : Attribute
    {
        public string Name { get; }
        public EffectActionAttribute(string name) { Name = name; }
    }

    /// <summary>What an action needs while it is read: its card's text, token lookup, type names.</summary>
    public sealed class CompileContext
    {
        public CardText Text;
        public bool Golden;
        public Func<string, bool, int> Token;   // card id (or "child:N"), golden? → card table index
        public Func<string, uint> TypeBit;
        public Func<string, Spell> Spell;
        /// <summary>A pool of random minions → card table indices.</summary>
        public Func<PoolFilter, Pool> Pool;
        /// <summary>A granted effect set ("from" an enchantment in enchantments.json, or a card's own) → card table index.</summary>
        public Func<string, int> Granted;
        /// <summary>The definition gives plain copies: the fight's golden cards need their normal ones (SimCard.PlainTwin).</summary>
        public Action NeedsPlain;
        /// <summary>The minion an enchantment keeps (action "summonStored").</summary>
        public StoredMinion Stored;
        public KeywordRegistry Keywords;
        public List<string> Literals;           // "card: value" for the lint
        public string CardId;
    }

    /// <summary>A minion kept by an enchantment, as it will come in: one object, filled in while the fight is built.</summary>
    public sealed class StoredMinion { public Minion M; public bool AsPrinted; }     // AsPrinted: only its card counts

    /// <summary>Which minions "a random ..." means: of the tavern, with that type ("typed": any type), keyword and tier, golden;
    /// or the cards listed.</summary>
    public sealed class PoolFilter
    {
        public string Type, Keyword; public int Tier; public bool Typed, Golden; public string[] Cards;
        public string Key => Type + "|" + Keyword + "|" + Tier + (Typed ? "|typed" : "") + (Golden ? "|G" : "") + (Cards == null ? "" : "|" + string.Join(",", Cards));
    }

    /// <summary>The minions of a filter. One of them can itself name the pool while it is being read (Deathly Striker is an
    /// Undead): it then holds this object, whose cards are filled in once all are read.</summary>
    public sealed class Pool { public int[] Cards; }

    /// <summary>A pool a side gets cards from. No card got in the recorded fights (some 100 from Headhunter Gryphon, Deathly
    /// Striker, MechGyver, Gentle Djinni and opened Lockboxes) was above the player's own Tavern tier, so higher ones are left
    /// out unless the text names the tier or the cards. "of" narrows it to what the side has as the card is got: "commonType" (its
    /// most common type), "newType" (a type it doesn't control), "nextTier" (one tier above its own), "ownTier" (its own tier).</summary>
    public sealed class GotPool
    {
        private readonly Pool _pool; private readonly bool _anyTier; private readonly string _of;
        public int[] Cards => _pool.Cards;
        public GotPool(JObject filter, CompileContext c)
        {
            var tier = A.V(filter, "tier", c);
            _pool = c.Pool(new PoolFilter
            {
                Type = (string)filter["type"], Keyword = (string)filter["keyword"], Tier = tier?.N ?? 0,
                Typed = (bool?)filter["typed"] ?? false, Golden = (bool?)filter["golden"] ?? false, Cards = filter["cards"]?.ToObject<string[]>(),
            });
            _of = (string)filter["of"];
            if (_of != null && _of != "commonType" && _of != "newType" && _of != "nextTier" && _of != "ownTier") throw new FormatException(c.CardId + ": a pool \"of\" " + _of);
            _anyTier = tier != null || filter["cards"] != null;
        }
        /// <summary>One of them at random, as a card table index.</summary>
        public int Pick(Fight f, int side)
        {
            var cards = _pool.Cards; int tier = f.HeroTier(side), n = 0;
            uint types = _of == "commonType" ? f.CommonType(side) : _of == "newType" ? ~f.TypesMask(side) : 0;
            if (!_anyTier) foreach (int x in cards) if (Fits(f.Cards[x], tier, types)) n++;
            if (n == 0) return cards[f.Random.Next(cards.Length)];
            int k = f.Random.Next(n);
            foreach (int x in cards) if (Fits(f.Cards[x], tier, types) && k-- == 0) return x;
            return cards[0];
        }
        private bool Fits(SimCard c, int tier, uint types) => (_of == "nextTier" ? c.Tier == tier + 1 : _of == "ownTier" ? c.Tier == tier : c.Tier <= tier) && (types == 0 || (c.Types & types) != 0);
    }

    /// <summary>One thing an effect does.</summary>
    public abstract class EffectAction
    {
        public abstract void Configure(JObject o, CompileContext c);
        public abstract void Run(Fight f, EffectContext c);
    }

    public sealed class Effect
    {
        public Trigger On;
        public int Count;               // Avenge's N
        public uint Types;              // Summoned / FriendlyAttacks / FriendlyDies: of these types (0 = any)
        public bool NeedsRally, NeedsDeathrattle;
        public bool NoType;             // watchers: only a minion with no type ("type": "none")
        public bool AnyCaster;          // SpellCastOn: also a spell that a minion casts ("spells are cast on this", without "you")
        public bool After;              // a spell's watchers: once the spell has acted ("after you cast"), not before it ("whenever you cast")
        public bool Other;              // watchers: not when the minion that set it off is this one
        public bool Self;               // watchers: only when it is this one ("Whenever this kills a minion")
        public bool Different;          // watchers: nor when it is this card, normal or golden ("a different friendly minion")
        public string CardFilter;       // watchers: only for this card id (golden or not; its skins "_SKIN_" too)
        public ulong KeywordFilter;     // watchers: only when the minion that set it off has this keyword
        public Value Limit;             // at most this many runs per combat ("(2 times per combat.)"); null = no limit
        public string Condition;        // "otherGolden": another friendly Golden minion is on the board; "gainedAttack": the stats gained include Attack; "space": a Secret that waits for room; "boardFull": Settled, the side's board has just been filled; "heroTier": the trigger's card is of the player's own Tier; "differentTypes": the side has "ifCount" minions with different types; "spell": FriendlyDiscard, the card was a spell
        public int ConditionCount;
        public int Death;               // a Secret's FriendlyDies: only the side's N-th death of the fight ("death")
        public Value Times = Value.One; // the whole effect, repeated (golden "twice")
        public int MinAmount;           // FriendlyDamaged: only a hit of at least this much
        public int Nth;                 // runs only the N-th time it is set off each combat ("a second minion")
        public int MinAttack;           // Settled: only while the minion has at least this much Attack
        public bool AfterDeaths;        // a Secret's FriendlyDies: once the whole death phase has acted, before Reborn (Avenge)
        public readonly List<EffectAction> Actions = new List<EffectAction>();
    }

    public sealed class AuraDef
    {
        public Aura Kind; public Value Amount = Value.One;
        public uint Types;      // BattlecryMore: only the Battlecries of minions of these types; GainsTimes: only their gains (0 = any)
        public AuraReach To;    // GainsTimes
        public bool Counted;    // BattlecryMore: each use takes one of its script data 1 ("One Battlecry each turn ... (1 left!)")
    }

    /// <summary>"Your Undead have +20 Attack": what every minion of the side (of a type; 0 = any) has while the card is in play.</summary>
    public sealed class StandingDef { public uint Types; public Value Atk, Hp; }

    /// <summary>A card's compiled definition (one per card table entry: the golden copy reads its own text).</summary>
    public sealed class CardDef
    {
        public readonly List<Effect> Effects = new List<Effect>();
        public readonly List<AuraDef> Auras = new List<AuraDef>();
        public readonly List<StandingDef> Standing = new List<StandingDef>();
        /// <summary>One bit per trigger its effects use (a fast "does it care?").</summary>
        public ulong Mask;
        /// <summary>Script data of a fresh copy ("freshSd1", "freshSd2"), where its card's own is not zero: an open Mission on
        /// one that comes into play during a fight, or a number the game has counted up ("Improved by each Tavern spell you've
        /// cast this game": "n1+n1*count:tavernSpells").</summary>
        public Value Fresh1, Fresh2;
        /// <summary>"Your Tavern spells give an extra +X/+Y" while the minion lives ("spellAura").</summary>
        public int SpellAtk, SpellHp;
        /// <summary>Effects that run while the card is in the hand ("in": "hand", or "anywhere": on the board too), and their
        /// triggers' bits.</summary>
        public readonly List<Effect> HandEffects = new List<Effect>();
        public ulong HandMask;
        public bool Has(Trigger t) => (Mask & (1UL << (int)t)) != 0;
    }

    /// <summary>A spell an effect casts ("cast"), with its own effects run as if by the caster.</summary>
    public sealed class Spell
    {
        public string Id;
        public bool TavernSpell;        // Tavern spell bonuses add to its buffs
        public readonly List<EffectAction> Actions = new List<EffectAction>();
    }

    /// <summary>
    /// The definitions in data/sim: cards/*.json (card id → effects), no-combat.json (cards reviewed as acting
    /// only in the shop), spells.json, numbers.json (number words). Read once; compiled per card table entry.
    /// </summary>
    public sealed class Definitions
    {
        public readonly Dictionary<string, JObject> Cards = new Dictionary<string, JObject>(StringComparer.Ordinal);
        public readonly Dictionary<string, string> NoCombat = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly Dictionary<string, JObject> Spells = new Dictionary<string, JObject>(StringComparer.Ordinal);
        /// <summary>Effects an enchantment gives the minion it sits on (enchantments.json): id → a definition.</summary>
        public readonly Dictionary<string, JObject> Enchantments = new Dictionary<string, JObject>(StringComparer.Ordinal);
        public readonly Dictionary<string, int> NumberWords = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>Tokens the card data lacks (tokens.json): id → its printed card.</summary>
        public readonly Dictionary<string, JObject> Tokens = new Dictionary<string, JObject>(StringComparer.Ordinal);
        /// <summary>Old-style golden ids (TB_BaconUps_045) → the base card's id (golden-ids.json).</summary>
        public readonly Dictionary<string, string> GoldenIds = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly Dictionary<string, string> FileOf = new Dictionary<string, string>(StringComparer.Ordinal);
        private static Dictionary<string, Type> _actions;

        public static Definitions Load(string folder)
        {
            var d = new Definitions();
            foreach (var kv in (JObject)JObject.Parse(File.ReadAllText(Path.Combine(folder, "numbers.json")))["words"])
                d.NumberWords[kv.Key] = (int)kv.Value;
            string cards = Path.Combine(folder, "cards");
            if (Directory.Exists(cards))
                foreach (string file in Directory.GetFiles(cards, "*.json").OrderBy(x => x))
                    foreach (var kv in JObject.Parse(File.ReadAllText(file)))
                    {
                        if (kv.Key.StartsWith("_", StringComparison.Ordinal)) continue;
                        if (d.Cards.ContainsKey(kv.Key)) throw new InvalidDataException(kv.Key + " is defined twice (" + d.FileOf[kv.Key] + ", " + Path.GetFileName(file) + ")");
                        d.Cards[kv.Key] = (JObject)kv.Value; d.FileOf[kv.Key] = Path.GetFileName(file);
                    }
            string nc = Path.Combine(folder, "no-combat.json");
            if (File.Exists(nc))
                foreach (var kv in (JObject)JObject.Parse(File.ReadAllText(nc))["cards"]) d.NoCombat[kv.Key] = (string)kv.Value;
            string tk = Path.Combine(folder, "tokens.json");
            if (File.Exists(tk))
                foreach (var kv in JObject.Parse(File.ReadAllText(tk))) if (!kv.Key.StartsWith("_", StringComparison.Ordinal)) d.Tokens[kv.Key] = (JObject)kv.Value;
            string en = Path.Combine(folder, "enchantments.json");
            if (File.Exists(en))
                foreach (var kv in JObject.Parse(File.ReadAllText(en))) if (!kv.Key.StartsWith("_", StringComparison.Ordinal)) d.Enchantments[kv.Key] = (JObject)kv.Value;
            string gi = Path.Combine(folder, "golden-ids.json");
            if (File.Exists(gi))
                foreach (var kv in (JObject)JObject.Parse(File.ReadAllText(gi))["ids"]) d.GoldenIds[kv.Key] = (string)kv.Value;
            string sp = Path.Combine(folder, "spells.json");
            if (File.Exists(sp))
                foreach (var kv in JObject.Parse(File.ReadAllText(sp))) if (!kv.Key.StartsWith("_", StringComparison.Ordinal)) d.Spells[kv.Key] = (JObject)kv.Value;
            return d;
        }

        private static Dictionary<string, Type> ActionTypes()
        {
            if (_actions != null) return _actions;
            return _actions = typeof(EffectAction).Assembly.GetTypes()
                .Where(t => !t.IsAbstract && typeof(EffectAction).IsAssignableFrom(t))
                .Select(t => new { t, a = t.GetCustomAttribute<EffectActionAttribute>() })
                .Where(x => x.a != null).ToDictionary(x => x.a.Name, x => x.t);
        }

        /// <summary>Builds one action from its JSON: the action's name is the object's first key it knows.</summary>
        public static EffectAction Action(JObject o, CompileContext c)
        {
            var types = ActionTypes();
            foreach (var p in o.Properties())
            {
                Type t;
                if (!types.TryGetValue(p.Name, out t)) continue;
                var a = (EffectAction)Activator.CreateInstance(t);
                a.Configure(o, c);
                return a;
            }
            throw new FormatException(c.CardId + ": no known action in " + o.ToString(Newtonsoft.Json.Formatting.None));
        }

        public CardDef Compile(string id, CompileContext c)
        {
            JObject j;
            if (!Cards.TryGetValue(id, out j) && !Enchantments.TryGetValue(id, out j)) return null;
            c.CardId = id;
            var def = new CardDef();
            def.Fresh1 = Lit(Value.Parse(j["freshSd1"], c.Text), c, j); def.Fresh2 = Lit(Value.Parse(j["freshSd2"], c.Text), c, j);
            if (j["spellAura"] is JObject sa) { def.SpellAtk = Lit(Value.Parse(sa["atk"], c.Text), c, sa).N; def.SpellHp = Lit(Value.Parse(sa["hp"], c.Text), c, sa).N; }
            foreach (JObject a in (JArray)j["auras"] ?? new JArray())
            {
                Aura kind;
                if (!Enum.TryParse((string)a["aura"], true, out kind)) throw new FormatException(id + ": unknown aura " + a["aura"]);
                var ad = new AuraDef { Kind = kind };
                if (a["amount"] != null) ad.Amount = Lit(Value.Parse(a["amount"], c.Text), c, a);
                if (a["type"] != null) { ad.Types = c.TypeBit((string)a["type"]); if (ad.Types == 0) throw new FormatException(id + ": unknown type " + a["type"]); }
                ad.Counted = (bool?)a["counted"] ?? false;
                if (a["to"] != null && !Enum.TryParse((string)a["to"], true, out ad.To)) throw new FormatException(id + ": unknown reach " + a["to"]);
                def.Auras.Add(ad);
            }
            foreach (JObject a in (JArray)j["standing"] ?? new JArray())
            {
                var sd = new StandingDef { Atk = Lit(Value.Parse(a["atk"], c.Text), c, a), Hp = Lit(Value.Parse(a["hp"], c.Text), c, a) };
                if (a["type"] != null) { sd.Types = c.TypeBit((string)a["type"]); if (sd.Types == 0) throw new FormatException(id + ": unknown type " + a["type"]); }
                def.Standing.Add(sd);
            }
            foreach (JObject e in (JArray)j["effects"] ?? new JArray())
            {
                var eff = new Effect();
                var on = e["on"]; string where = null;
                string name = on.Type == JTokenType.String ? (string)on : (string)((JObject)on)["trigger"];
                if (!Enum.TryParse(name, true, out eff.On)) throw new FormatException(id + ": unknown trigger " + name);
                if (eff.On == Trigger.Summoned && c.Text.Plain.IndexOf("After you summon", StringComparison.OrdinalIgnoreCase) >= 0) eff.On = Trigger.AfterSummoned;
                if (on is JObject oo)
                {
                    if (oo["count"] != null) eff.Count = Lit(Value.Parse(oo["count"], c.Text), c, oo).N;
                    if ((string)oo["type"] == "none") eff.NoType = true;
                    else if (oo["type"] != null) { eff.Types = c.TypeBit((string)oo["type"]); if (eff.Types == 0) throw new FormatException(id + ": unknown type " + oo["type"]); }
                    eff.NeedsRally = (bool?)oo["rally"] ?? false;
                    eff.NeedsDeathrattle = (bool?)oo["deathrattle"] ?? false;
                    eff.Other = (bool?)oo["other"] ?? false;
                    eff.After = (bool?)oo["after"] ?? false;
                    string by = (string)oo["by"] ?? "you"; eff.AnyCaster = by == "any";
                    if (!eff.AnyCaster && by != "you") throw new FormatException(id + ": a spell cast by " + by);
                    eff.Different = (bool?)oo["different"] ?? false;
                    eff.Self = (bool?)oo["self"] ?? false;
                    where = (string)oo["in"];
                    if (where != null && where != "hand" && where != "anywhere") throw new FormatException(id + ": \"in\" is \"hand\" or \"anywhere\"");
                    eff.CardFilter = (string)oo["card"];
                    if (oo["min"] != null) eff.MinAmount = (int)oo["min"];
                    if (oo["atk"] != null) eff.MinAttack = Lit(Value.Parse(oo["atk"], c.Text), c, oo).N;
                    if (oo["keyword"] != null) { eff.KeywordFilter = c.Keywords.Bit((string)oo["keyword"]); if (eff.KeywordFilter == 0) throw new FormatException(id + ": unknown keyword " + oo["keyword"]); }
                }
                if (eff.On == Trigger.Avenge && eff.Count <= 0) throw new FormatException(id + ": Avenge needs a count");
                if (e["times"] != null) eff.Times = Lit(Value.Parse(e["times"], c.Text), c, e);
                if (e["limit"] != null) eff.Limit = Lit(Value.Parse(e["limit"], c.Text), c, e);
                if (eff.On == Trigger.SpaceEachCombat && eff.Limit == null) eff.Limit = Value.One;
                eff.AfterDeaths = (bool?)e["afterDeaths"] ?? false;
                if (e["nth"] != null) eff.Nth = Lit(Value.Parse(e["nth"], c.Text), c, e).N;
                eff.Condition = (string)e["if"];
                if (eff.Condition != null && eff.Condition != "otherGolden" && eff.Condition != "gainedAttack" && eff.Condition != "space" && eff.Condition != "boardFull" && eff.Condition != "heroTier" && eff.Condition != "differentTypes" && eff.Condition != "spell") throw new FormatException(id + ": unknown condition " + eff.Condition);
                if (e["ifCount"] != null) eff.ConditionCount = Lit(Value.Parse(e["ifCount"], c.Text), c, e).N;
                if (e["death"] != null) eff.Death = Lit(Value.Parse(e["death"], c.Text), c, e).N;
                foreach (JObject a in (JArray)e["do"]) eff.Actions.Add(Action(a, c));
                if (where != null) { def.HandEffects.Add(eff); def.HandMask |= 1UL << (int)eff.On; }
                if (where == "hand") continue;
                def.Effects.Add(eff);
                def.Mask |= 1UL << (int)eff.On;
            }
            return def;
        }

        public Spell CompileSpell(string id, CompileContext c)
        {
            JObject j;
            if (!Spells.TryGetValue(id, out j)) throw new FormatException("spell " + id + " has no definition in spells.json");
            var s = new Spell { Id = id, TavernSpell = (bool?)j["tavernSpell"] ?? false };
            var keep = c.CardId; c.CardId = id;
            foreach (JObject a in (JArray)j["do"]) s.Actions.Add(Action(a, c));
            c.CardId = keep;
            return s;
        }

        /// <summary>Notes a literal for the lint; a literal must sit next to a "why".</summary>
        public static Value Lit(Value v, CompileContext c, JObject owner)
        {
            if (v != null && v.Literal)
            {
                if (owner?["why"] == null) throw new FormatException(c.CardId + ": literal " + v.Source + " without a \"why\"");
                c.Literals?.Add(c.CardId + ": " + v.Source + " (" + owner["why"] + ")");
            }
            return v;
        }
    }
}
