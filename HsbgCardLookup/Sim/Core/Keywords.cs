using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace HsbgCardLookup.Sim
{
    /// <summary>Names a keyword rule class for <c>data/sim/keywords.json</c>'s "rule".</summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class KeywordRuleAttribute : Attribute
    {
        public string Name { get; }
        public KeywordRuleAttribute(string name) { Name = name; }
    }

    /// <summary>
    /// One keyword's rules. The fight asks each hook only of the minions that carry the keyword's bit
    /// (targeting asks every rule, since it looks at the whole defending board). Override what applies.
    /// </summary>
    public abstract class KeywordRule
    {
        public string Id { get; internal set; }
        public ulong Bit { get; internal set; }
        /// <summary>Reads the keyword's numbers from its "params".</summary>
        public virtual void Configure(JObject p) { }

        /// <summary>Narrows the defenders an attack may pick (a mask of board indices).</summary>
        public virtual int FilterTargets(Fight f, int side, int mask) => mask;
        /// <summary>A hit is about to land on a minion carrying the keyword.</summary>
        public virtual void BeforeDamage(Fight f, int side, ref Minion target, ref Damage d) { }
        /// <summary>A minion carrying the keyword dealt <paramref name="dealt"/> damage to a minion.</summary>
        public virtual void AfterDealing(Fight f, int side, int index, int targetSide, int targetIndex, int dealt) { }
        /// <summary>How many attacks a minion carrying it makes in its turn.</summary>
        public virtual int Attacks => 1;
        /// <summary>A minion carrying it is about to attack.</summary>
        public virtual void OnAttack(Fight f, ref Minion attacker) { }
        /// <summary>A minion carrying it died; summons go in at <paramref name="pos"/>, which moves on with each.</summary>
        public virtual void OnDeath(Fight f, int side, ref Minion dead, ref int pos) { }
    }

    /// <summary>The keywords of <c>data/sim/keywords.json</c>: each one's bit, tags, words and rule.</summary>
    public sealed class KeywordRegistry
    {
        public readonly List<KeywordRule> Rules = new List<KeywordRule>();
        /// <summary>Game tag → the bit of the keyword it carries.</summary>
        public readonly Dictionary<int, ulong> ByTag = new Dictionary<int, ulong>();
        /// <summary>Keyword word (card data, card text) → its bit.</summary>
        public readonly Dictionary<string, ulong> ByName = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The tags that carry a keyword's count rather than a yes/no (Divine Shield charges).</summary>
        public readonly List<string> ShopOnly = new List<string>();
        public ulong Bit(string id) => Rules.FirstOrDefault(r => r.Id == id)?.Bit ?? 0;
        /// <summary>A keyword word → the game's tag of it, the words without a fight rule too (keywords.json "words").</summary>
        public readonly Dictionary<string, int> TagOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Card id → keyword word → whether the card has it, where the card data's keyword list is wrong.</summary>
        public readonly Dictionary<string, Dictionary<string, bool>> Corrections = new Dictionary<string, Dictionary<string, bool>>();
        /// <summary>The Bonus Keyword pool ("bonus": true): what "a random Bonus Keyword" picks from.</summary>
        public readonly List<ulong> BonusBits = new List<ulong>();

        // Rules by hook, so a hook asks only those that implement it.
        internal KeywordRule[] Targeting, Damaging, Dealing, Attacking, Dying, Counting;

        public static KeywordRegistry Load(string path)
        {
            var reg = new KeywordRegistry();
            var root = JObject.Parse(File.ReadAllText(path));
            var types = typeof(KeywordRule).Assembly.GetTypes()
                .Where(t => !t.IsAbstract && typeof(KeywordRule).IsAssignableFrom(t))
                .Select(t => new { t, a = t.GetCustomAttribute<KeywordRuleAttribute>() })
                .Where(x => x.a != null).ToDictionary(x => x.a.Name, x => x.t);
            int n = 0;
            foreach (JObject k in root["keywords"])
            {
                string rule = (string)k["rule"];
                Type type;
                if (!types.TryGetValue(rule, out type)) throw new InvalidDataException("keywords.json: no rule class named " + rule);
                if (n >= 64) throw new InvalidDataException("keywords.json: more than 64 keywords");
                var r = (KeywordRule)Activator.CreateInstance(type);
                r.Id = (string)k["id"]; r.Bit = 1UL << n++;
                r.Configure(k["params"] as JObject ?? new JObject());
                reg.Rules.Add(r);
                foreach (int tag in k["tags"]) reg.ByTag[tag] = r.Bit;
                foreach (string name in k["names"]) { reg.ByName[name] = r.Bit; reg.TagOf[name] = (int)k["tags"][0]; }
                if ((bool?)k["bonus"] ?? false) reg.BonusBits.Add(r.Bit);
            }
            foreach (string w in (JArray)root["shopOnly"] ?? new JArray()) reg.ShopOnly.Add(w);
            foreach (var w in (JObject)root["words"] ?? new JObject()) reg.TagOf[w.Key] = (int)w.Value;
            foreach (var c in (JObject)root["corrections"] ?? new JObject())
            {
                var words = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                foreach (var w in (JObject)c.Value)
                {
                    if (w.Key.StartsWith("_", StringComparison.Ordinal)) continue;
                    if (!reg.TagOf.ContainsKey(w.Key)) throw new InvalidDataException("keywords.json: " + c.Key + " corrects an unknown keyword " + w.Key);
                    words[w.Key] = (bool)w.Value;
                }
                reg.Corrections[c.Key] = words;
            }
            reg.Targeting = reg.Overriding("FilterTargets");
            reg.Damaging = reg.Overriding("BeforeDamage");
            reg.Dealing = reg.Overriding("AfterDealing");
            reg.Attacking = reg.Overriding("OnAttack");
            reg.Dying = reg.Overriding("OnDeath");
            reg.Counting = reg.Rules.Where(r => r.Attacks != 1).ToArray();
            return reg;
        }

        private KeywordRule[] Overriding(string method) =>
            Rules.Where(r => r.GetType().GetMethod(method).DeclaringType != typeof(KeywordRule)).ToArray();

        /// <summary>The bits a set of tags carries.</summary>
        public ulong FromTags(IDictionary<int, int> tags)
        {
            ulong bits = 0;
            foreach (var kv in ByTag) { int v; if (tags.TryGetValue(kv.Key, out v) && v > 0) bits |= kv.Value; }
            return bits;
        }
    }

    /// <summary>The fight's numeric rules (<c>data/sim/rules.json</c>).</summary>
    public sealed class SimRules
    {
        public int BoardSize = 7;
        public int MaxAttacks = 400;
        public int HandSize = 10;
        public string BloodGemCard;     // the card whose text gives one Blood Gem's base stats
        public string DeityWokenBy;     // the minion type whose deaths wake the Deity
        public string DeityMark;        // text that marks a Deity card
        /// <summary>Enchantment id → the minion type whose "this game, wherever they are" total it carries.</summary>
        public Dictionary<string, string> TypeBonus = new Dictionary<string, string>();
        public Dictionary<string, string> GameCount = new Dictionary<string, string>();   // card id -> its Player counter enchantment
        public Dictionary<string, string> GameDeaths = new Dictionary<string, string>();  // the same for a count of the copies that died
        public Dictionary<string, string> Counters = new Dictionary<string, string>();    // counter name -> its Player enchantment
        public int[] PlayerTags = new int[0];
        /// <summary>Magnetic attachment's enchantment id → what one attached minion adds to its script data 1 and 2.</summary>
        public Dictionary<string, int[]> Magnetic = new Dictionary<string, int[]>();

        public static SimRules Load(string path)
        {
            var o = JObject.Parse(File.ReadAllText(path));
            return new SimRules
            {
                BoardSize = (int)o["boardSize"], MaxAttacks = (int)o["maxAttacks"], HandSize = (int?)o["handSize"] ?? 10,
                BloodGemCard = (string)o["bloodGem"]?["card"], DeityWokenBy = (string)o["deity"]?["wokenBy"], DeityMark = (string)o["deity"]?["mark"],
                TypeBonus = o["typeBonus"]?.ToObject<Dictionary<string, string>>() ?? new Dictionary<string, string>(),
                GameCount = o["gameCount"]?.ToObject<Dictionary<string, string>>() ?? new Dictionary<string, string>(),
                GameDeaths = o["gameDeaths"]?.ToObject<Dictionary<string, string>>() ?? new Dictionary<string, string>(),
                Counters = o["counters"]?.ToObject<Dictionary<string, string>>() ?? new Dictionary<string, string>(),
                Magnetic = o["magnetic"]?.ToObject<Dictionary<string, int[]>>() ?? new Dictionary<string, int[]>(),
            };
        }
    }

    /// <summary>The engine's loaded data: keywords and rules from <c>data/sim</c>.</summary>
    public sealed class SimData
    {
        public KeywordRegistry Keywords;
        public SimRules Rules;
        public Effects.Definitions Defs;
        public string Folder;

        public static SimData Load(string folder = null)
        {
            folder = folder ?? Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "data", "sim");
            return new SimData
            {
                Keywords = KeywordRegistry.Load(Path.Combine(folder, "keywords.json")),
                Rules = SimRules.Load(Path.Combine(folder, "rules.json")),
                Defs = Effects.Definitions.Load(folder),
                Folder = folder,
            };
        }
    }
}
