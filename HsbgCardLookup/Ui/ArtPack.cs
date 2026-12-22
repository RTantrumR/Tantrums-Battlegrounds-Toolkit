using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using HsbgCardLookup.Config;
using HsbgCardLookup.Localization;
using HsbgCardLookup.Net;
using HsbgCardLookup.Search;
using HsbgCardLookup.Data;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// Keeps the local art cache in sync with the website. First install: stream + unpack the full
    /// bulk zip (all-cards.zip, ~200MB). Updates: diff the per-card hash manifest
    /// (all-cards-hashes.json) vs the last-applied hashes and re-fetch only changed cards from the CDN.
    /// Falls back to whole-zip-on-aggregate-change if the manifest isn't published.
    /// </summary>
    internal static class ArtPack
    {
        private static readonly string HashesPath = Path.Combine(PluginConfig.DataDir, "art-hashes.json");

        // Each language's hash list as the site last gave it ("en" = the English one); before the site has
        // answered in this run, the hashes remembered on disk.
        private static readonly ConcurrentDictionary<string, Dictionary<string, string>> Live =
            new ConcurrentDictionary<string, Dictionary<string, string>>();

        /// <summary>The hash a card's render is asked for with on the image host, or null when none is known.</summary>
        internal static string HashFor(string web, int id)
        {
            var list = Live.GetOrAdd(web, w => LoadHashes(w == Locales.English ? HashesPath : LocaleHashesPath(w)));
            return list.TryGetValue(id.ToString(), out var h) && !string.IsNullOrEmpty(h) ? h : null;
        }

        /// <returns>true if art changed on disk — caller should drop caches + refresh.</returns>
        public static async Task<bool> EnsureAsync(CardStore store, PluginConfig config)
        {
            try
            {
                await ArtIndex.LoadAsync().ConfigureAwait(false);
                var en = ArtIndex.For(Locales.English);
                var manifest = await AssetClient.GetJsonAsync<HashManifest>(
                    (ArtIndex.IsHttps(en?.Hashes) ? en.Hashes : AssetClient.SiteBase + "/all-cards-hashes.json")
                    + "?_=" + DateTime.UtcNow.Ticks).ConfigureAwait(false);

                if (manifest?.Cards == null || manifest.Cards.Count == 0)
                    return await EnsureFullPackByAggregate(store, config).ConfigureAwait(false);
                Live[Locales.English] = manifest.Cards;

                // No aggregate early-out: the diff below is a few thousand dictionary lookups and
                // File.Exists calls, and it is the only thing that notices a file missing on disk
                // while the hashes say "applied". Seed the per-card baseline if an old full-pack
                // install never had one, so it goes incremental rather than re-pulling the pack.
                var local = LoadLocalHashes();
                if (local.Count == 0 && HasAnyArt())
                {
                    local = new Dictionary<string, string>(manifest.Cards);
                    SaveLocalHashes(local);
                }
                bool haveArt = local.Count > 0 && HasAnyArt();

                // First install (or wiped cache): the full pack. The index's zip comes with the list it was
                // built from, which is then exactly what is on disk; a zip that fails its check leaves nothing,
                // and every card is fetched singly below. With no index, the site's own zip, whose list is
                // taken to be the live one. Either way the diff below then fetches what the pack lacked.
                bool packed = false;
                if (!haveArt)
                {
                    if (en?.Zip != null)
                        local = await TakeZip(en.Zip, store, CardArt.FullDiskPath).ConfigureAwait(false)
                                ?? new Dictionary<string, string>();
                    else
                    {
                        if (!await DownloadAndUnpackFullPack(store).ConfigureAwait(false)) return false;
                        local = new Dictionary<string, string>(manifest.Cards);
                    }
                    SaveLocalHashes(local);
                    packed = true;
                }

                // Incremental: cards whose art hash changed or is new — among the cards the store
                // actually has. The manifest lists every card the site ever rendered (~2.9k), the
                // API serves only the current pool (~1.4k), and nothing outside the store can be
                // fetched or shown; counting it would make "fully caught up" unreachable.
                // A hash marked applied is not proof the file is on disk: a full-pack install adopts
                // the whole manifest, and the pack has lacked files the manifest lists (hero
                // goldens, 2026-09-23: 81 such cards). So a card whose file is missing counts as
                // changed too — the disk, not the hash file, is the truth.
                var known = store.ById ?? new Dictionary<int, BgCard>();
                Sweep(known);
                var changed = manifest.Cards
                    .Where(kv => int.TryParse(kv.Key, out int id) && known.ContainsKey(id))
                    .Where(kv => !local.TryGetValue(kv.Key, out var h) || h != kv.Value
                                 || !OnDisk(known[int.Parse(kv.Key)]))
                    .Select(kv => kv.Key).ToList();
                if (changed.Count == 0)
                {
                    config.ArtPackHash = manifest.Hash ?? "";
                    config.Save();
                    if (packed) CardArt.ClearMemory();
                    return packed;
                }

                var (ok, written) = await FetchChanged(changed, store, local, manifest.Cards).ConfigureAwait(false);
                SaveLocalHashes(local);                 // persist successes; failed ones retry next launch
                if (ok == changed.Count)                // adopt aggregate only when fully caught up
                {
                    config.ArtPackHash = manifest.Hash ?? "";
                    config.Save();
                }
                // "Updated" means a file landed on disk — a card resolved without a download (dead
                // golden, base already present) must not drop the decoded cache or log an update.
                if (written > 0 || packed) { CardArt.ClearMemory(); return true; }
                return false;
            }
            catch { return false; }
        }

        // Pictures of cards the card data no longer has, in the English folder and every language's: nothing
        // can show them. A folder where most cards would go is left alone: that is a wrong card list, not a patch.
        private static void Sweep(Dictionary<int, BgCard> known)
        {
            try
            {
                if (known.Count == 0 || !Directory.Exists(CardArt.CacheDir)) return;
                var dirs = new List<string> { CardArt.CacheDir };
                string locales = Path.Combine(CardArt.CacheDir, "locales");
                if (Directory.Exists(locales)) dirs.AddRange(Directory.GetDirectories(locales));
                foreach (var dir in dirs)
                {
                    var gone = new List<string>();
                    var kept = new HashSet<int>();
                    var left = new HashSet<int>();
                    foreach (var file in Directory.GetFiles(dir, "*_full*.webp"))
                    {
                        int id = RenderId(Path.GetFileName(file));
                        if (id < 0) continue;
                        if (known.ContainsKey(id)) kept.Add(id);
                        else { left.Add(id); gone.Add(file); }
                    }
                    if (left.Count > kept.Count) continue;
                    foreach (var file in gone) { try { File.Delete(file); } catch { } }
                }
            }
            catch { }
        }

        // "<id>_full.webp" / "<id>_full_g.webp" → the id; -1 for any other file.
        private static int RenderId(string name)
        {
            int cut = name.IndexOf('_');
            if (cut <= 0 || !int.TryParse(name.Substring(0, cut), out int id)) return -1;
            string rest = name.Substring(cut);
            return rest == "_full.webp" || rest == "_full_g.webp" ? id : -1;
        }

        // A zip the index names: download it, check its size and SHA-256 against the index, unpack the cards
        // the store has. Returns the list the zip was built from, or null when any step failed.
        private static async Task<Dictionary<string, string>> TakeZip(ArtIndex.Zip zip, CardStore store, Func<int, bool, string> dest)
        {
            if (!ArtIndex.IsHttps(zip.Url) || !ArtIndex.IsHttps(zip.Hashes)) return null;
            var built = await AssetClient.GetJsonAsync<HashManifest>(zip.Hashes).ConfigureAwait(false);
            if (built?.Cards == null || built.Cards.Count == 0) return null;

            Directory.CreateDirectory(CardArt.CacheDir);
            var zipPath = Path.Combine(CardArt.CacheDir, Path.GetFileName(new Uri(zip.Url).AbsolutePath));
            try
            {
                if (!await AssetClient.StreamToFileAsync(zip.Url, zipPath).ConfigureAwait(false)) return null;
                if (new FileInfo(zipPath).Length != zip.Bytes) return null;
                if (!string.Equals(Sha256(zipPath), zip.Sha256, StringComparison.OrdinalIgnoreCase)) return null;
                return Unpack(zipPath, store, dest) > 0 ? built.Cards : null;
            }
            finally { try { File.Delete(zipPath); } catch { } }
        }

        private static string Sha256(string path)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var fs = File.OpenRead(path))
                return string.Concat(sha.ComputeHash(fs).Select(b => b.ToString("x2")));
        }

        // Base art on disk, plus the golden when the card claims one. A golden the CDN 404s on is
        // never written, so such a card re-enters `changed` each launch — costing one golden GET
        // (a 404) per launch per dead golden, since an unchanged hash skips files already on disk.
        private static bool OnDisk(BgCard c) =>
            File.Exists(CardArt.FullDiskPath(c.Id, false))
            && (string.IsNullOrEmpty(c.ImageGold) || File.Exists(CardArt.FullDiskPath(c.Id, true)));

        // Fetch each changed card's base (+ golden) art; mark `local` for fully-succeeded cards.
        // When the hash is unchanged the card is here only because a file is missing, so files
        // already on disk are kept, not re-downloaded. A golden that 404s counts as done: the site
        // lists goldens it never rendered (spells, a hero sharing its name with a minion) and a 404
        // is a definitive answer, not a transient failure. A missing base is still a failure: that
        // art may yet appear, and the card shows blank.
        private static async Task<(int ok, int written)> FetchChanged(List<string> changedIds, CardStore store,
            Dictionary<string, string> local, Dictionary<string, string> manifest)
        {
            var tasks = changedIds.Select(async idStr =>
            {
                if (!int.TryParse(idStr, out int id) || !store.ById.TryGetValue(id, out var card))
                    return (idStr, success: false, wrote: false);
                bool hashSame = local.TryGetValue(idStr, out var lh) && lh == manifest[idStr];
                bool wrote = false;
                bool okBase = hashSame && File.Exists(CardArt.FullDiskPath(id, false));
                if (!okBase)
                {
                    okBase = await CardArt.FetchToDiskAsync(card, false).ConfigureAwait(false) == CardArt.FetchResult.Ok;
                    wrote |= okBase;
                }
                bool okGold = string.IsNullOrEmpty(card.ImageGold)
                    || (hashSame && File.Exists(CardArt.FullDiskPath(id, true)));
                if (!okGold)
                {
                    var g = await CardArt.FetchToDiskAsync(card, true).ConfigureAwait(false);
                    okGold = g != CardArt.FetchResult.Failed;
                    wrote |= g == CardArt.FetchResult.Ok;
                }
                return (idStr, success: okBase && okGold, wrote);
            }).ToList();

            var results = await Task.WhenAll(tasks).ConfigureAwait(false);
            int ok = 0, written = 0;
            foreach (var (idStr, success, wrote) in results)
            {
                if (success) { local[idStr] = manifest[idStr]; ok++; }
                if (wrote) written++;
            }
            return (ok, written);
        }

        // Full-pack path (first install + no-manifest fallback): re-pull the whole zip when the
        // single aggregate hash (all-cards.json) changes.
        private static async Task<bool> EnsureFullPackByAggregate(CardStore store, PluginConfig config)
        {
            var agg = await AssetClient.GetJsonAsync<HashManifest>(
                AssetClient.SiteBase + "/all-cards.json?_=" + DateTime.UtcNow.Ticks).ConfigureAwait(false);
            if (agg == null || string.IsNullOrEmpty(agg.Hash)) return false;
            if (agg.Hash == config.ArtPackHash) return false;

            if (!await DownloadAndUnpackFullPack(store).ConfigureAwait(false)) return false;
            config.ArtPackHash = agg.Hash;
            config.Save();
            CardArt.ClearMemory();
            return true;
        }

        private static async Task<bool> DownloadAndUnpackFullPack(CardStore store)
        {
            Directory.CreateDirectory(CardArt.CacheDir);
            var zipPath = Path.Combine(CardArt.CacheDir, "all-cards.zip");
            if (!await AssetClient.StreamToFileAsync(AssetClient.SiteBase + "/all-cards.zip", zipPath).ConfigureAwait(false))
                return false;
            int written = Unpack(zipPath, store, CardArt.FullDiskPath);
            try { File.Delete(zipPath); } catch { }
            return written > 0;
        }

        // Entries are flat "<slug>.webp" / "<slug>-golden.webp" (some slugs start with the card's id). dest: where
        // a card's regular or golden render lives.
        private static int Unpack(string zipPath, CardStore store, Func<int, bool, string> dest)
        {
            var byId = store.ById ?? new Dictionary<int, BgCard>();
            var bySlug = new Dictionary<string, BgCard>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in store.All)
                if (!string.IsNullOrEmpty(c.Slug) && !bySlug.ContainsKey(c.Slug)) bySlug[c.Slug] = c;

            int written = 0;
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    if (!entry.Name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) continue;

                    string name = Path.GetFileNameWithoutExtension(entry.Name);
                    bool golden = false;
                    if (name.EndsWith("-golden", StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith("_golden", StringComparison.OrdinalIgnoreCase))
                    {
                        golden = true;
                        name = name.Substring(0, name.Length - "-golden".Length);
                    }

                    int id = ResolveId(name, byId, bySlug);
                    if (id < 0) continue;

                    try
                    {
                        // Beside the file first: a card being read meanwhile sees a whole old or a whole new one.
                        string to = dest(id, golden);
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        entry.ExtractToFile(to + ".part", overwrite: true);
                        if (File.Exists(to)) File.Delete(to);
                        File.Move(to + ".part", to);
                        written++;
                    }
                    catch { }
                }
            }
            return written;
        }

        // ── A card language's renders ──
        // They are fetched one by one as cards are viewed (CardArt.ReadOrFetch): a render the site has since
        // replaced is deleted here, and the next view fetches the new one. The language's zip, when the index
        // has one, fills the folder once.

        private static string LocaleHashesPath(string web) =>
            Path.Combine(PluginConfig.DataDir, "art-hashes." + web + ".json");
        // Holds the address of the zip this install took for the language: it is taken once.
        private static string LocaleZipTakenPath(string web) =>
            Path.Combine(PluginConfig.DataDir, "art-zip." + web + ".txt");
        // Tried in this run, taken or not: a zip that fails is not downloaded again with every opening of the card search.
        private static readonly HashSet<string> ZipsTried = new HashSet<string>();

        /// <summary>The index has a zip for the language that this install has not taken, nor tried in this run.</summary>
        public static bool LocaleZipWaiting(string web)
        {
            if (ArtIndex.For(web)?.Zip == null || File.Exists(LocaleZipTakenPath(web))) return false;
            lock (ZipsTried) return !ZipsTried.Contains(web);
        }

        /// <summary>Check a card language's cached renders against the site's hash list for it
        /// (all-cards-hashes.&lt;web&gt;.json, the English list's shape; one hash per card covers its regular
        /// and golden render) and delete the outdated ones.</summary>
        /// <param name="takeZip">The language is in use (not merely picked in the settings): its zip may be downloaded.</param>
        /// <returns>true if files were deleted or unpacked: the caller refreshes what shows card art.</returns>
        public static async Task<bool> EnsureLocaleAsync(string web, CardStore store, bool takeZip)
        {
            try
            {
                var lang = ArtIndex.For(web);
                var manifest = await AssetClient.GetJsonAsync<HashManifest>(
                    (ArtIndex.IsHttps(lang?.Hashes) ? lang.Hashes : AssetClient.SiteBase + "/all-cards-hashes." + web + ".json")
                    + "?_=" + DateTime.UtcNow.Ticks).ConfigureAwait(false);
                if (manifest?.Cards == null || manifest.Cards.Count == 0) return false;
                Live[web] = manifest.Cards;

                string dir = Path.Combine(CardArt.CacheDir, "locales", web), ledger = LocaleHashesPath(web);
                bool changed = ApplyLocaleHashes(dir, ledger, manifest.Cards) > 0;

                if (takeZip && LocaleZipWaiting(web))
                {
                    bool first;
                    lock (ZipsTried) first = ZipsTried.Add(web);
                    var built = first ? await TakeZip(lang.Zip, store, (id, golden) => CardArt.LocaleDiskPath(web, id, golden)).ConfigureAwait(false) : null;
                    if (built != null)
                    {
                        // What the zip gave is as old as the zip: remember its hashes for those cards, then
                        // drop what the live list has moved past.
                        var had = LoadHashes(ledger);
                        foreach (var kv in built) had[kv.Key] = kv.Value;
                        File.WriteAllText(ledger, JsonConvert.SerializeObject(had));
                        ApplyLocaleHashes(dir, ledger, manifest.Cards);
                        File.WriteAllText(LocaleZipTakenPath(web), lang.Zip.Url);
                        changed = true;
                    }
                }
                if (changed) CardArt.ClearMemory();
                return changed;
            }
            catch { return false; }
        }

        // Delete every cached render whose card's hash differs from the one remembered for it, then remember
        // the site's list. A file with no remembered hash was cached before the lists existed and may be
        // any age, so it goes too: the first check of a language empties its folder. A file that could not
        // be deleted keeps its old entry and is tried again. Later, a card missing from the list has no
        // render in this language: nothing reads its file.
        internal static int ApplyLocaleHashes(string dir, string ledgerPath, Dictionary<string, string> manifest)
        {
            bool first = !File.Exists(ledgerPath);
            var local = LoadHashes(ledgerPath);
            var next = new Dictionary<string, string>(manifest);
            int deleted = 0;
            if (Directory.Exists(dir))
            {
                foreach (var file in Directory.GetFiles(dir, "*.webp"))
                {
                    string name = Path.GetFileName(file);
                    int cut = name.IndexOf('_');
                    if (cut <= 0) continue;
                    string id = name.Substring(0, cut);
                    bool listed = manifest.TryGetValue(id, out var now);
                    bool known = local.TryGetValue(id, out var had);
                    if (!first && (!listed || known && had == now)) continue;
                    try { File.Delete(file); deleted++; }
                    catch { if (known) next[id] = had; else next.Remove(id); }
                }
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ledgerPath));
                File.WriteAllText(ledgerPath, JsonConvert.SerializeObject(next));
            }
            catch { }
            return deleted;
        }

        private static int ResolveId(string name, Dictionary<int, BgCard> byId, Dictionary<string, BgCard> bySlug)
        {
            int dash = name.IndexOf('-');
            if (dash > 0 && int.TryParse(name.Substring(0, dash), out int pid) && byId.ContainsKey(pid))
                return pid;
            return bySlug.TryGetValue(name, out var card) ? card.Id : -1;
        }

        private static bool HasAnyArt()
        {
            try
            {
                return Directory.Exists(CardArt.CacheDir) &&
                       Directory.EnumerateFiles(CardArt.CacheDir, "*.webp").Any();
            }
            catch { return false; }
        }

        private static Dictionary<string, string> LoadLocalHashes() => LoadHashes(HashesPath);

        private static Dictionary<string, string> LoadHashes(string path)
        {
            try
            {
                if (File.Exists(path))
                    return JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(path))
                           ?? new Dictionary<string, string>();
            }
            catch { }
            return new Dictionary<string, string>();
        }

        private static void SaveLocalHashes(Dictionary<string, string> hashes)
        {
            try
            {
                Directory.CreateDirectory(PluginConfig.DataDir);
                File.WriteAllText(HashesPath, JsonConvert.SerializeObject(hashes));
            }
            catch { }
        }

        private sealed class HashManifest
        {
            [JsonProperty("hash")] public string Hash { get; set; }
            [JsonProperty("cards")] public Dictionary<string, string> Cards { get; set; }
        }
    }
}
