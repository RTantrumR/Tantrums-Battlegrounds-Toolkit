using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using HsbgCardLookup.Data;

namespace HsbgCardLookup.Localization
{
    /// <summary>
    /// The plugin's own UI strings in the plugin-content language. <c>data\ui\en.json</c> is the key
    /// source; <c>data\ui\&lt;web&gt;.json</c> is a partial overlay — a key it lacks renders English, a
    /// key no catalog has renders as the key itself (visible in the UI, never an exception). All
    /// catalogs are bundled and loaded at start (a few hundred strings each); <see cref="SetLocale"/>
    /// is a reference swap on the UI thread, done by <see cref="CardLanguage"/>.
    ///
    /// Keys are dotted by surface ("settings.cardSearch.title", "overlay.search.placeholder").
    /// Format strings carry {0}-style placeholders and go through <see cref="F"/>; every catalog must
    /// keep the same placeholders as English (tools/check-ui-strings.js holds them to it).
    /// </summary>
    public static class Strings
    {
        private static Dictionary<string, string> _en = new Dictionary<string, string>(StringComparer.Ordinal);
        private static Dictionary<string, string> _active = _en;
        private static readonly Dictionary<string, Dictionary<string, string>> Catalogs =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private static bool _loaded;

        public static string Web { get; private set; } = Locales.English;
        public static string LoadInfo { get; private set; } = "(not loaded)";

        /// <summary>(Re)load every bundled catalog. UI thread, once at start.</summary>
        public static bool Load()
        {
            Catalogs.Clear();
            var loaded = new List<string>();
            foreach (var web in new[] { Locales.English }.Concat(Locales.All.Select(l => l.Web)))
            {
                var cat = Read(CardStore.BundledDataPath(Path.Combine("ui", web + ".json")));
                if (cat == null) continue;
                Catalogs[web] = cat;
                loaded.Add(web + ":" + cat.Count);
            }
            _en = Catalogs.TryGetValue(Locales.English, out var en) ? en : new Dictionary<string, string>(StringComparer.Ordinal);
            _loaded = true;
            SetLocale(Web);
            LoadInfo = loaded.Count == 0 ? "no ui catalogs found (data\\ui\\*.json)" : string.Join(" ", loaded);
            return _en.Count > 0;
        }

        public static void SetLocale(string web)
        {
            Web = string.IsNullOrEmpty(web) ? Locales.English : web;
            _active = Catalogs.TryGetValue(Web, out var cat) ? cat : _en;
        }

        /// <summary>The string for a key in the active language, else English, else the key.</summary>
        public static string T(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            // A host may read texts before the toolkit has loaded
            // CardLanguage.Initialize(): load the bundled catalogs on first use rather than show keys.
            if (!_loaded) Load();
            string s;
            if (_active.TryGetValue(key, out s) && s != null) return s;
            if (_en.TryGetValue(key, out s) && s != null) return s;
            return key;
        }

        /// <summary>T(key) with {0}-style placeholders filled; a malformed template renders unfilled.</summary>
        public static string F(string key, params object[] args)
        {
            string format = T(key);
            try { return string.Format(CultureInfo.InvariantCulture, format, args); }
            catch { return format; }
        }

        /// <summary>
        /// A count in words: "{0} games" from key.one / key.few / key.many / key.other, the form the active
        /// language's plural rule picks for n. Each language's template puts {0} where its grammar wants it.
        /// A form the language lacks falls back to its key.other, a language without the key to English.
        /// </summary>
        public static string P(string key, int n)
        {
            if (string.IsNullOrEmpty(key)) return "";
            if (!_loaded) Load();
            string format = Form(_active, Web, key, n) ?? Form(_en, Locales.English, key, n) ?? key;
            try { return string.Format(CultureInfo.InvariantCulture, format, n); }
            catch { return format; }
        }

        private static string Form(Dictionary<string, string> cat, string web, string key, int n)
        {
            string s;
            if (cat.TryGetValue(key + "." + PluralForm(web, n), out s) && s != null) return s;
            if (cat.TryGetValue(key + ".other", out s) && s != null) return s;
            return null;
        }

        /// <summary>
        /// The plural form of a whole number in a language, by the Unicode CLDR rules for the languages we ship.
        /// tools/check-ui-strings.js holds the same table (which forms each catalog must have).
        /// </summary>
        internal static string PluralForm(string web, int n)
        {
            n = Math.Abs(n);
            int ten = n % 10, hundred = n % 100;
            switch ((web ?? "").ToLowerInvariant())
            {
                case "ja": case "ko": case "th": case "zh-cn": case "zh-tw":
                    return "other";
                case "fr": case "pt":                    // 0 and 1 take the singular (pt = Brazilian Portuguese)
                    return n <= 1 ? "one" : "other";
                case "pl":
                    if (n == 1) return "one";
                    return ten >= 2 && ten <= 4 && (hundred < 12 || hundred > 14) ? "few" : "many";
                case "uk":
                    if (ten == 1 && hundred != 11) return "one";
                    return ten >= 2 && ten <= 4 && (hundred < 12 || hundred > 14) ? "few" : "many";
                default:                                 // en, de, es, es-mx, it
                    return n == 1 ? "one" : "other";
            }
        }

        /// <summary>English keys a catalog lacks — a diagnostic for the log and the check tool.</summary>
        public static IEnumerable<string> MissingKeys(string web)
        {
            if (!Catalogs.TryGetValue(web ?? "", out var cat)) return _en.Keys;
            return _en.Keys.Where(k => !cat.ContainsKey(k));
        }

        private static Dictionary<string, string> Read(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                var raw = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(path));
                if (raw == null) return null;
                var cat = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in raw)
                    if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null) cat[kv.Key] = kv.Value;
                return cat;
            }
            catch { return null; }
        }
    }
}
