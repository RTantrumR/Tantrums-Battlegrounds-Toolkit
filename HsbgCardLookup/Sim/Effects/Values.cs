using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace HsbgCardLookup.Sim.Effects
{
    /// <summary>
    /// A number in a definition, never written into it when the game supplies it:
    ///   "n2" / "n2?1"   the 2nd number in the text of the copy on the board (golden text for a golden), else 1
    ///   "times"          the text's repeat word: "twice"/"double" 2, "triple" 3, "three times" 3, "N times" N; else 1
    ///   "after:Summon"   the number right after that word ("a"/"an" count as 1): "Summon a 2/1 Hand" 1, "Summon two" 2
    ///   "sd1".."sd6"     the minion's own script data (the live numbers its text shows)
    ///   "atk", "hp"      the minion's current Attack / Health
    ///   "friendlyTypes"  how many minion types the minion's side has
    ///   a plain integer  a literal: the lint lists every one, and each needs a "why" beside it
    /// </summary>
    public sealed class Value
    {
        public enum Kind { Const, Script, Attack, Health, FriendlyTypes }
        public Kind K;
        public int N;
        public string Source;          // as written, for the lint
        public bool Literal;

        public static readonly Value One = new Value { K = Kind.Const, N = 1, Source = "1" };

        public int Eval(Fight f, int side, ref Minion self)
        {
            switch (K)
            {
                case Kind.Const: return N;
                case Kind.Script: return N == 1 ? self.Sd1 : N == 2 ? self.Sd2 : 0;
                case Kind.Attack: return self.Attack;
                case Kind.Health: return self.Health;
                case Kind.FriendlyTypes: return f.TypesOn(side);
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
            var m = Regex.Match(s, @"^n(\d+)(?:\?(\d+))?$");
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
            throw new FormatException("unknown value \"" + s + "\"");
        }
    }

    /// <summary>A card text read for its numbers: digits and number words, in order.</summary>
    public sealed class CardText
    {
        public readonly string Plain;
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
            if (w == "a" || w == "an") return 1;
            if (int.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            return _words.TryGetValue(w, out n) ? n : -1;
        }

        /// <summary>The i-th number (1-based), -1 when there is none.</summary>
        public int Number(int i) => i >= 1 && i <= _numbers.Count ? _numbers[i - 1] : -1;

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
