using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Newtonsoft.Json;
using HsbgCardLookup.Config;
using HsbgCardLookup.Net;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The site's index of where card art is served from (hsbg.cards/toolkit-art.json): the image host,
    /// and per language the live hash list and the current zip. Read once per launch by
    /// <see cref="ArtPack"/>; the last good copy is kept for a launch the site does not answer.
    /// Without a usable index (none published, another version, not parseable) everything is fetched
    /// from the site itself at the addresses the toolkit has always used.
    /// </summary>
    internal sealed class ArtIndex
    {
        [JsonProperty("version")] public int Version { get; set; }
        [JsonProperty("origin")] public string Origin { get; set; }
        [JsonProperty("languages")] public Dictionary<string, Language> Languages { get; set; }

        internal sealed class Language
        {
            [JsonProperty("hashes")] public string Hashes { get; set; }
            [JsonProperty("zip")] public Zip Zip { get; set; }
        }

        internal sealed class Zip
        {
            [JsonProperty("url")] public string Url { get; set; }
            [JsonProperty("bytes")] public long Bytes { get; set; }
            [JsonProperty("sha256")] public string Sha256 { get; set; }
            [JsonProperty("hashes")] public string Hashes { get; set; }   // the list the zip was built from
        }

        /// <summary>The index in use, or null. Set by <see cref="LoadAsync"/>.</summary>
        public static ArtIndex Current { get; private set; }

        private static string CachePath => Path.Combine(PluginConfig.DataDir, "cache", "toolkit-art.json");

        /// <summary>The language's entry ("en", or a card language's web code), or null.</summary>
        public static Language For(string web)
        {
            var index = Current;
            Language l = null;
            if (index != null) index.Languages.TryGetValue(web, out l);
            return l;
        }

        public static async Task LoadAsync()
        {
            // Test aid: TOOLKIT_ART_INDEX names a file to read in place of the site's index.
            string file = Environment.GetEnvironmentVariable("TOOLKIT_ART_INDEX");
            if (!string.IsNullOrEmpty(file)) { try { Current = Parse(File.ReadAllText(file)); } catch { Current = null; } return; }
            string json = await AssetClient.GetStringAsync(
                AssetClient.SiteBase + "/toolkit-art.json?_=" + DateTime.UtcNow.Ticks).ConfigureAwait(false);
            if (json != null)
            {
                // The site answered: its word stands, also when that word is "no index for you".
                Current = Parse(json);
                try
                {
                    if (Current != null) { Directory.CreateDirectory(Path.GetDirectoryName(CachePath)); File.WriteAllText(CachePath, json); }
                    else if (File.Exists(CachePath)) File.Delete(CachePath);
                }
                catch { }
                return;
            }
            try { if (File.Exists(CachePath)) Current = Parse(File.ReadAllText(CachePath)); }
            catch { }
        }

        internal static ArtIndex Parse(string json)
        {
            try
            {
                var index = JsonConvert.DeserializeObject<ArtIndex>(json);
                if (index == null || index.Version != 1 || index.Languages == null) return null;
                if (!IsHttps(index.Origin)) return null;
                index.Origin = index.Origin.TrimEnd('/');
                return index;
            }
            catch { return null; }
        }

        internal static bool IsHttps(string url) =>
            !string.IsNullOrEmpty(url) && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }
}
