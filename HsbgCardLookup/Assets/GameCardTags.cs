using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace HsbgCardLookup.Assets
{
    /// <summary>
    /// Cards' tags as the installed game's own card table lists them (Data\Win\dbf.unity3d, the CARD_TAG
    /// table: card number, tag, value), so they are always those of the patch the player has. Our card
    /// data from the site has a card's printed minion type; what the game's rules go by is often a
    /// tag the card never shows (which type a Timewarped card is offered with, for one).
    ///
    /// The table holds every tag of every card (270,000 rows); only the cards that carry one of the
    /// tags asked for at <see cref="Start"/> are kept, with all their tags. Read once per game file on a
    /// below-normal-priority thread; until it is done, and when the file can't be read, every card
    /// answers null and the caller does without.
    /// </summary>
    public static class GameCardTags
    {
        private static readonly object Gate = new object();
        private static string _stamp;                                   // the file this table was read from: path, size, date
        private static volatile Dictionary<int, Dictionary<int, int>> _cards;
        private static volatile Dictionary<int, int[]> _printed;       // see Has
        private static bool _reading;

        /// <summary>True once a table is in memory.</summary>
        public static bool Ready => _cards != null;

        /// <summary>The card's tags by tag number; null until the table is read or when the card isn't kept.</summary>
        public static Dictionary<int, int> Of(int dbfId)
        {
            var cards = _cards;
            Dictionary<int, int> tags;
            return cards != null && cards.TryGetValue(dbfId, out tags) ? tags : null;
        }

        /// <summary>Whether a card with a Tavern tier (every Battlegrounds minion) has that tag: true = its own, false = the
        /// table has no such tag for it, null = can't be told: the table isn't read, the card isn't in it, or it only
        /// names the tag. The table keeps one row per card and tag, and a card whose text names a keyword can have that
        /// row marked as a reference whether it has the keyword (Sewer Rat's Deathrattle, Young Mukla's Battlecry: their
        /// entities carry the tags in every recorded game) or not (Timewarped Future Fighter's Battlecry).</summary>
        public static bool? Has(int dbfId, int tag) => Has(_printed, dbfId, tag);

        /// <summary>The same question asked of a table <see cref="Read"/> filled.</summary>
        public static bool? Has(Dictionary<int, int[]> printed, int dbfId, int tag)
        {
            int[] tags;
            if (printed == null || !printed.TryGetValue(dbfId, out tags)) return null;
            return Array.IndexOf(tags, tag) >= 0 ? true : Array.IndexOf(tags, -tag) >= 0 ? (bool?)null : false;
        }

        /// <summary>Every kept card's number.</summary>
        public static ICollection<int> Cards()
        {
            var cards = _cards;
            return cards != null ? (ICollection<int>)cards.Keys : new int[0];
        }

        /// <summary>
        /// Reads the table in the background unless this game file is already read (or being read).
        /// <paramref name="dataDir"/> is the game's Data\Win folder; a card is kept when it carries any of
        /// <paramref name="markers"/>.
        /// </summary>
        public static void Start(string dataDir, int[] markers, Action<string> log)
        {
            if (string.IsNullOrEmpty(dataDir)) return;
            string file = Path.Combine(dataDir, "dbf.unity3d");
            string stamp;
            try { var info = new FileInfo(file); if (!info.Exists) return; stamp = file + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks; }
            catch { return; }
            lock (Gate)
            {
                if (_reading || stamp == _stamp) return;
                _reading = true;
            }
            var worker = new Thread(() =>
            {
                Dictionary<int, Dictionary<int, int>> cards = null;
                var printed = new Dictionary<int, int[]>();
                var sw = Stopwatch.StartNew();
                try { cards = Read(file, markers, printed); }
                catch (Exception ex) { log?.Invoke("[tags] " + ex.GetType().Name + ": " + ex.Message); }
                if (cards != null) log?.Invoke("[tags] " + cards.Count + " cards kept from the game's card table in " + sw.ElapsedMilliseconds + " ms");
                else log?.Invoke("[tags] the game's card table could not be read");
                lock (Gate)
                {
                    if (cards != null) { _cards = cards; _printed = printed; _stamp = stamp; }      // a failed read is tried again at the next ask
                    _reading = false;
                }
            }) { IsBackground = true, Name = "game-card-tags", Priority = ThreadPriority.BelowNormal };
            worker.Start();
        }

        /// <summary>The table read here and now; null when the file holds no table laid out as expected.
        /// <paramref name="printed"/> is filled with the tag numbers of every card with a Tavern tier, a tag the card only
        /// names as a negative number (for <see cref="Has(int, int)"/>).</summary>
        public static Dictionary<int, Dictionary<int, int>> Read(string file, int[] markers, Dictionary<int, int[]> printed = null)
        {
            var wantName = new HashSet<string> { "m_Name" };
            using (var bundle = new UnityBundle(file))
                foreach (var entry in bundle.Entries)
                {
                    if (entry.Path.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) || entry.Path.EndsWith(".resource", StringComparison.OrdinalIgnoreCase)) continue;
                    var assets = new SerializedAssets(bundle, entry);
                    foreach (var o in assets.Objects)
                    {
                        if (assets.ClassIds[o.Type] != SerializedAssets.ClassMonoBehaviour || !assets.HasField(o.Type, "Records")) continue;
                        // The name is among the first fields: the head is enough to tell the table from the
                        // other 235 (the CARD table next to it is 86 MB).
                        object name;
                        if (!SerializedAssets.Fields(assets.Trees[o.Type], assets.Head(o, 256), wantName).TryGetValue("m_Name", out name)
                            || Encoding.UTF8.GetString((byte[])name) != "CARD_TAG") continue;
                        return Rows(assets.Trees[o.Type], assets.Data(o), markers, printed);
                    }
                }
            return null;
        }

        // A row's layout is taken from the object's own type tree (field offsets, row size) and checked
        // against the object's size, so a changed table reads as "no table", never as wrong numbers.
        private const int TagTavernTier = 1440;
        private static Dictionary<int, Dictionary<int, int>> Rows(SerializedAssets.Node[] tree, byte[] d, int[] markers, Dictionary<int, int[]> printed)
        {
            int records = -1;
            for (int i = 0; i < tree.Length; i++) if (tree[i].Level == 1 && tree[i].Name == "Records") { records = i; break; }
            if (records < 0 || records + 3 >= tree.Length || !tree[records + 1].IsArray) return null;
            int element = records + 3, level = tree[element].Level;
            int offCard = -1, offTag = -1, offValue = -1, offNamed = -1, size = 0;
            for (int i = element + 1; i < tree.Length && tree[i].Level > level; i++)
            {
                if (tree[i].Level != level + 1 || tree[i].ByteSize <= 0) return null;       // a nested field: not the flat row we know
                if (tree[i].Name == "m_cardId") offCard = size;
                else if (tree[i].Name == "m_tagId") offTag = size;
                else if (tree[i].Name == "m_tagValue") offValue = size;
                else if (tree[i].Name == "m_isReferenceTag") offNamed = size;
                size += tree[i].ByteSize;
                if ((tree[i].Meta & 0x4000) != 0) size = (size + 3) & ~3;
            }
            if (offCard < 0 || offTag < 0 || offValue < 0 || size <= 0) return null;

            // A MonoBehaviour opens with its owner (12 bytes), enabled (4), script (12), then its name.
            if (d.Length < 40) return null;
            int nameLen = BitConverter.ToInt32(d, 28);
            if (nameLen < 0 || nameLen > 64) return null;
            int pos = (32 + nameLen + 3) & ~3;
            int count = BitConverter.ToInt32(d, pos); pos += 4;
            if (count <= 0 || (long)pos + (long)count * size > d.Length || d.Length - (pos + (long)count * size) > 8) return null;

            var keep = new HashSet<int>();
            var marks = new HashSet<int>(markers ?? new int[0]);
            for (int r = 0, at = pos; r < count; r++, at += size)
                if (marks.Contains(BitConverter.ToInt32(d, at + offTag))) keep.Add(BitConverter.ToInt32(d, at + offCard));
            var cards = new Dictionary<int, Dictionary<int, int>>();
            for (int r = 0, at = pos; r < count; r++, at += size)
            {
                int card = BitConverter.ToInt32(d, at + offCard);
                if (!keep.Contains(card)) continue;
                Dictionary<int, int> tags;
                if (!cards.TryGetValue(card, out tags)) cards[card] = tags = new Dictionary<int, int>();
                tags[BitConverter.ToInt32(d, at + offTag)] = BitConverter.ToInt32(d, at + offValue);
            }
            if (printed != null && offNamed >= 0)
            {
                var tiered = new Dictionary<int, List<int>>();
                for (int r = 0, at = pos; r < count; r++, at += size)
                    if (BitConverter.ToInt32(d, at + offTag) == TagTavernTier) tiered[BitConverter.ToInt32(d, at + offCard)] = new List<int>();
                for (int r = 0, at = pos; r < count; r++, at += size)
                {
                    List<int> l;
                    if (!tiered.TryGetValue(BitConverter.ToInt32(d, at + offCard), out l) || BitConverter.ToInt32(d, at + offValue) <= 0) continue;
                    int tag = BitConverter.ToInt32(d, at + offTag);
                    l.Add(d[at + offNamed] != 0 ? -tag : tag);
                }
                foreach (var kv in tiered) printed[kv.Key] = kv.Value.ToArray();
            }
            return cards;
        }
    }
}
