using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace HsbgCardLookup.Sim.Effects
{
    /// <summary>
    /// A number in a definition, never written into it when the game supplies it:
    ///   "n2" / "n2?1"   the 2nd number in the text of the copy on the board (golden text for a golden), else 1;
    ///                    "n-1" the last number, "n-2" the one before it
    ///   "times"          the text's repeat word: "twice"/"double" 2, "triple" 3, "three times" 3, "N times" N; else 1
    ///   "after:Summon"   the number right after that word ("a"/"an" count as 1): "Summon a 2/1 Hand" 1, "Summon two" 2
    ///   "sd1".."sd6"     the minion's own script data (the live numbers its text shows)
    ///   "atk", "hp"      the minion's current Attack / Health
    ///   "friendlyTypes"  how many minion types the minion's side has
    ///   "maxHp", "heroTier", "amount" (what set the trigger off: damage stopped, Attack gained), "gainedAtk", "gainedHp", "otherAtk" / "otherMaxHp" (FriendlyDies: the dead minion's), "otherTier" (the Tier of the trigger's card, or of the one just got), "otherTimes" (2 when the trigger's card is golden, else 1),
    ///   "bestAtk", "bestHp" (the highest among its side's minions, its own too), "ifGolden:A:B" (A when the minion is golden, for an
    ///   enchantment's effect: its text is the same on both; a literal),
    ///   "deityAtk", "deityHp" (the side's Deity), "bonusKinds" (different Bonus Keywords on its side's board)
    ///   "a+b" a sum · "a*b" a product · "a|b" a, or b when a is 0 ("sd1|n1")
    ///   "golden:A:B"     A on a golden copy, B on a normal one, where neither text has the number (a literal)
    ///   a plain integer  a literal: the lint lists every one, and each needs a "why" beside it
    /// </summary>
    public sealed class Value
    {
        public enum Kind { Const, Script, Attack, Health, FriendlyTypes, MaxHealth, HeroTier, Amount, GainedAtk, GainedHp, OtherAtk, OtherMaxHp, OtherTier, OtherTimes, DeityAtk, DeityHp, Product, Either, Sum, BonusKinds, Counter, BestAtk, BestHp, IfGolden }
        public Kind K;
        public int N;
        public Value A, B;             // Product: A * B; Either: A when it is not 0, else B
        public string Source;          // as written, for the lint
        public string Name;            // Counter: rules.json counters' name
        public bool Literal;

        public static readonly Value One = new Value { K = Kind.Const, N = 1, Source = "1" };

        public int Eval(Fight f, int side, ref Minion self) => Eval(f, side, ref self, null);

        public int Eval(Fight f, int side, ref Minion self, EffectContext c)
        {
            switch (K)
            {
                case Kind.Const: return N;
                case Kind.Script: return N == 1 ? self.Sd1 : N == 2 ? self.Sd2 : 0;
                case Kind.Attack: return self.Attack;
                case Kind.Health: return self.Health;
                case Kind.MaxHealth: return Math.Max(self.MaxHealth, self.Health);
                case Kind.FriendlyTypes: return f.TypesOn(side);
                case Kind.HeroTier: return f.HeroTier(side);
                case Kind.Amount: return c?.Amount ?? 0;
                case Kind.GainedAtk: return c?.GainedAtk ?? 0;
                case Kind.GainedHp: return c?.GainedHp ?? 0;
                case Kind.OtherAtk: return c?.OtherAtk ?? 0;
                case Kind.OtherMaxHp: return c?.OtherMaxHp ?? 0;
                case Kind.OtherTier: return c == null || c.OtherCard < 0 ? 0 : f.Cards[c.OtherCard].Tier;
                case Kind.OtherTimes: return c != null && c.OtherCard >= 0 && f.Cards[c.OtherCard].Golden ? 2 : 1;
                case Kind.DeityAtk: return f.Player(side).DeityAtk;
                case Kind.DeityHp: return f.Player(side).DeityHp;
                case Kind.Product: return A.Eval(f, side, ref self, c) * B.Eval(f, side, ref self, c);
                case Kind.Either: { int a = A.Eval(f, side, ref self, c); return a != 0 ? a : B.Eval(f, side, ref self, c); }
                case Kind.Sum: return A.Eval(f, side, ref self, c) + B.Eval(f, side, ref self, c);
                case Kind.BestAtk: return f.Highest(side, true);
                case Kind.BestHp: return f.Highest(side, false);
                case Kind.IfGolden: return f.Cards[self.Card].Golden ? A.N : B.N;
                case Kind.BonusKinds: return f.BonusKinds(side);
                case Kind.Counter: { int n; return f.Player(side).Counters.TryGetValue(Name, out n) ? n : 0; }
            }
            return 0;
        }

        /// <summary>Reads a value against the text of the card it belongs to.</summary>
        public static Value Parse(JToken t, CardText text)
        {
            if (t == null) return null;
            if (t.Type == JTokenType.Integer) return new Value { K = Kind.Const, N = (int)t, Source = t.ToString(), Literal = true };
            string s = (string)t;
            var v = new Value { Source = s };
            // "a+b": a sum (looser than the others); "a*b": a product; "a|b": a unless it is 0, else b ("sd1|n1").
            int plus = s.IndexOf('+');
            if (plus > 0)
            {
                var a = Parse(s.Substring(0, plus), text); var b = Parse(s.Substring(plus + 1), text);
                return new Value { K = Kind.Sum, A = a, B = b, Source = s, Literal = a.Literal || b.Literal };
            }
            int star = s.IndexOf('*'), bar = s.IndexOf('|');
            if (star > 0 || bar > 0)
            {
                int at = star > 0 ? star : bar;
                var a = Parse(s.Substring(0, at), text); var b = Parse(s.Substring(at + 1), text);
                return new Value { K = star > 0 ? Kind.Product : Kind.Either, A = a, B = b, Source = s, Literal = a.Literal || b.Literal };
            }
            // "golden:A:B": A on a golden copy, B on a normal one — only where neither text names the number.
            if (s.StartsWith("golden:", StringComparison.Ordinal))
            {
                var g = s.Split(':');
                return new Value { K = Kind.Const, N = int.Parse(text.Golden ? g[1] : g[2], CultureInfo.InvariantCulture), Source = s, Literal = true };
            }
            if (s.StartsWith("ifGolden:", StringComparison.Ordinal))
            {
                var g = s.Split(':');
                return new Value { K = Kind.IfGolden, A = new Value { N = int.Parse(g[1], CultureInfo.InvariantCulture) }, B = new Value { N = int.Parse(g[2], CultureInfo.InvariantCulture) }, Source = s, Literal = true };
            }
            var m = Regex.Match(s, @"^n(-?\d+)(?:\?(\d+))?$");
            if (m.Success)
            {
                int i = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int? def = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : (int?)null;
                int n = text.Number(i);
                if (n < 0)
                {
                    if (def == null) throw new FormatException("\"" + s + "\": the text has no number " + i + ": " + text.Plain);
                    n = def.Value;
                }
                v.K = Kind.Const; v.N = n; return v;
            }
            if (s == "times") { v.K = Kind.Const; v.N = text.Times(); return v; }
            m = Regex.Match(s, @"^after:(\w+)$");
            if (m.Success)
            {
                int n = text.After(m.Groups[1].Value);
                if (n < 0) throw new FormatException("\"" + s + "\": no number after \"" + m.Groups[1].Value + "\" in: " + text.Plain);
                v.K = Kind.Const; v.N = n; return v;
            }
            m = Regex.Match(s, @"^sd([1-2])$");
            if (m.Success) { v.K = Kind.Script; v.N = m.Groups[1].Value[0] - '0'; return v; }
            if (s == "atk") { v.K = Kind.Attack; return v; }
            if (s == "hp") { v.K = Kind.Health; return v; }
            if (s == "friendlyTypes") { v.K = Kind.FriendlyTypes; return v; }
            if (s == "maxHp") { v.K = Kind.MaxHealth; return v; }
            if (s == "heroTier") { v.K = Kind.HeroTier; return v; }
            if (s == "amount") { v.K = Kind.Amount; return v; }
            if (s == "gainedAtk") { v.K = Kind.GainedAtk; return v; }
            if (s == "gainedHp") { v.K = Kind.GainedHp; return v; }
            if (s == "otherAtk") { v.K = Kind.OtherAtk; return v; }
            if (s == "otherMaxHp") { v.K = Kind.OtherMaxHp; return v; }
            if (s == "otherTier") { v.K = Kind.OtherTier; return v; }
            if (s == "otherTimes") { v.K = Kind.OtherTimes; return v; }
            if (s == "deityAtk") { v.K = Kind.DeityAtk; return v; }
            if (s == "deityHp") { v.K = Kind.DeityHp; return v; }
            if (s == "bestAtk") { v.K = Kind.BestAtk; return v; }
            if (s == "bestHp") { v.K = Kind.BestHp; return v; }
            if (s == "bonusKinds") { v.K = Kind.BonusKinds; return v; }
            // "count:name": the side's game-long count of that name (rules.json counters).
            if (s.StartsWith("count:", StringComparison.Ordinal)) { v.K = Kind.Counter; v.Name = s.Substring(6); return v; }
            throw new FormatException("unknown value \"" + s + "\"");
        }
    }

    /// <summary>A card text read for its numbers: digits and number words, in order.</summary>
    public sealed class CardText
    {
        public readonly string Plain;
        public bool Golden;            // the text is a golden copy's (for "golden:A:B")
        private readonly List<int> _numbers = new List<int>();
        private readonly Dictionary<string, int> _words;
        private static readonly Regex Markup = new Regex(@"<[^>]+>|\[x\]", RegexOptions.Compiled);

        public CardText(string text, Dictionary<string, int> words)
        {
            _words = words;
            Plain = Regex.Replace(Markup.Replace(text ?? "", " "), @"\s+", " ").Trim();
            foreach (Match m in Regex.Matches(Plain, @"\d+|[A-Za-z]+"))
            {
                int n;
                if (char.IsDigit(m.Value[0])) _numbers.Add(int.Parse(m.Value, CultureInfo.InvariantCulture));
                else if (words.TryGetValue(m.Value.ToLowerInvariant(), out n)) _numbers.Add(n);
            }
        }

        /// <summary>The number right after <paramref name="word"/>; "a"/"an" count as 1; -1 when none.</summary>
        public int After(string word)
        {
            var m = Regex.Match(Plain, @"\b" + Regex.Escape(word) + @"\s+(\w+)", RegexOptions.IgnoreCase);
            if (!m.Success) return -1;
            string w = m.Groups[1].Value.ToLowerInvariant();
            int n;
            if (w == "a" || w == "an" || w == "another") return 1;
            if (int.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            return _words.TryGetValue(w, out n) ? n : -1;
        }

        /// <summary>The i-th number (1-based), -1 when there is none.</summary>
        public int Number(int i) =>
            i >= 1 && i <= _numbers.Count ? _numbers[i - 1] : i <= -1 && -i <= _numbers.Count ? _numbers[_numbers.Count + i] : -1;

        public int Times()
        {
            var m = Regex.Match(Plain, @"\b(twice|double|triple|(\w+) times)\b", RegexOptions.IgnoreCase);
            if (!m.Success) return 1;
            string word = m.Groups[1].Value.ToLowerInvariant();
            if (word == "twice" || word == "double") return 2;
            if (word == "triple") return 3;
            string w = m.Groups[2].Value.ToLowerInvariant();
            int n;
            if (int.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            return _words.TryGetValue(w, out n) ? n : 1;
        }
    }
}
