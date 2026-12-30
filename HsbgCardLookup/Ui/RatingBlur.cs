using System;
using System.Security.Cryptography;
using System.Text;
using HsbgCardLookup.Config;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The other players' ratings a few percent off (Settings, Streaming), so that a number on screen can't be looked up on the public
    /// leaderboard. A player is off by the same share for as long as the toolkit runs: a new one each time could be averaged out.
    /// Only while the viewers read hero names: beside a battletag it would hide nothing.
    /// </summary>
    internal static class RatingBlur
    {
        public const string Off = "Off", Mine = "Mine", Viewers = "Viewers", Both = "Both";
        private const double Least = 0.015, Most = 0.04;
        private const int Lowest = 8000;            // the leaderboard's end: under it the panels say "8000↓"

        private static readonly byte[] Key = NewKey();
        private static byte[] NewKey() { var k = new byte[32]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(k); return k; }

        public static bool For(PluginConfig c, bool viewers) => c.ShowStreamView && c.StreamNames != "Battletags" && (c.StreamBlurRatings == Both || c.StreamBlurRatings == (viewers ? Viewers : Mine));

        /// <summary>The row as it may be read: itself, or a copy with other numbers.</summary>
        public static LeaderboardOverlay.Row Row(LeaderboardOverlay.Row r)
        {
            if (r.IsSelf || r.RatingPending || r.Rating <= 0) return r;
            byte[] h;
            using (var mac = new HMACSHA256(Key)) h = mac.ComputeHash(Encoding.UTF8.GetBytes(r.Name ?? r.HeroName ?? ""));
            double share = Least + (Most - Least) * BitConverter.ToUInt16(h, 0) / 65535.0;
            var copy = r.Copy();
            int by = (int)Math.Round(r.Rating * share);
            copy.Rating = (h[2] & 1) == 0 && r.Rating - by > Lowest ? r.Rating - by : r.Rating + by;
            // Today's change names a player as well as the rating does.
            if (r.Delta != 0)
            {
                int off = Math.Max(1, (int)Math.Round(Math.Abs(r.Delta) * (0.15 + 0.35 * h[3] / 255.0)));
                int size = (h[4] & 1) == 0 && Math.Abs(r.Delta) > off ? Math.Abs(r.Delta) - off : Math.Abs(r.Delta) + off;
                copy.Delta = Math.Sign(r.Delta) * size;
            }
            return copy;
        }
    }
}
