using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HsbgCardLookup.Data;
using HsbgCardLookup.Game;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// A recorded final board (a match record's <c>finalBoard</c>) drawn the two ways the toolkit draws a
    /// board: as the game's minion ovals in a row (the Session panel's hover) and as cards fanned out (over
    /// a hovered Timewarped Thief). The pieces are <see cref="OpponentBoardPanel"/>'s own.
    /// </summary>
    internal static class LastBoard
    {
        private static readonly Regex EnchantmentSuffix = new Regex(@"e\d*$", RegexOptions.Compiled);
        private const double CellW = 124, CellH = 156, CardW = 250;

        /// <summary>The recorded minions as the board panels' minions.</summary>
        public static List<BoardMinion> FromRecord(IList<RecordedMinion> board, CardStore store)
        {
            var list = new List<BoardMinion>();
            if (board == null) return list;
            Dictionary<string, BgCard> gifts = null;
            foreach (var r in board)
            {
                if (r == null || string.IsNullOrEmpty(r.Card)) continue;
                string kw = r.Keywords ?? "";
                var m = new BoardMinion
                {
                    CardId = r.Card, TextId = r.Card, KeepText = true,
                    Attack = r.Attack, Health = r.Health, Golden = r.Golden, Tier = r.Tier,
                    Taunt = kw.IndexOf('T') >= 0, DivineShield = kw.IndexOf('D') >= 0, Windfury = kw.IndexOf('W') >= 0, Reborn = kw.IndexOf('R') >= 0,
                    Stealth = kw.IndexOf('S') >= 0, Poisonous = kw.IndexOf('P') >= 0, Venomous = kw.IndexOf('V') >= 0 || kw.IndexOf('P') >= 0,
                    Legendary = kw.IndexOf('e') >= 0, Deathrattle = kw.IndexOf('d') >= 0, Rally = kw.IndexOf('r') >= 0, Trigger = kw.IndexOf('t') >= 0,
                };
                try
                {
                    m.Card = store?.Lookup(r.Card);
                    if (m.Card == null && r.Card.EndsWith("_G", StringComparison.Ordinal)) m.Card = store?.Lookup(r.Card.Substring(0, r.Card.Length - 2));
                }
                catch { }
                // A Dark Gift is named by its enchantment: the gift's id plus "e<digits>".
                if (r.DarkGift && r.Enchantments != null && store != null)
                {
                    if (gifts == null)
                        gifts = store.All.Where(c => c.Categories != null && c.Categories.Contains("darkgift") && !string.IsNullOrEmpty(c.ExternalId))
                            .GroupBy(c => c.ExternalId).ToDictionary(x => x.Key, x => x.First());
                    foreach (var kv in r.Enchantments)
                    {
                        BgCard gift;
                        if (gifts.TryGetValue(EnchantmentSuffix.Replace(kv.Key, ""), out gift) && !m.Gifts.Contains(gift)) m.Gifts.Add(gift);
                    }
                }
                list.Add(m);
            }
            return list;
        }

        /// <summary>The minions as the game's ovals, side by side, at scale <paramref name="s"/> (1 = a
        /// 1080-high game's size).</summary>
        public static FrameworkElement Row(IList<BoardMinion> minions, double s)
        {
            var row = new Canvas { Width = Math.Max(1, minions.Count) * CellW * s, Height = CellH * s, IsHitTestVisible = false };
            for (int i = 0; i < minions.Count; i++)
            {
                var cell = OpponentBoardPanel.Minion(minions[i], s);
                Canvas.SetLeft(cell, i * CellW * s);
                row.Children.Add(cell);
            }
            return row;
        }

        /// <summary>The minions as cards fanned out like a hand, at scale <paramref name="s"/>; with
        /// <paramref name="stats"/> every card shows those numbers instead of its own; with
        /// <paramref name="ownNumbers"/> false each shows the render untouched (a card's base stats).</summary>
        public static FrameworkElement Spread(IList<BoardMinion> minions, double s, int[] stats = null, bool ownNumbers = true, double stepShare = 0.86)
        {
            int n = minions.Count;
            double w = CardW * s, h = w * 672.0 / 512.0, step = w * stepShare;   // 0.86: each card's health gem stays in sight
            double spreadAngle = n <= 1 ? 0 : Math.Min(5.0, 30.0 / (n - 1));    // degrees between neighbours
            double lift = h * 0.08;                                              // the middle card stands this much higher
            var fan = new Canvas { Width = w + Math.Max(0, n - 1) * step, Height = h + lift + w * 0.22, IsHitTestVisible = false };
            for (int i = 0; i < n; i++)
            {
                var m = minions[i];
                if (stats != null) m = new BoardMinion
                {
                    CardId = m.CardId, Card = m.Card, Golden = m.Golden, Tier = m.Tier, TextId = m.TextId, KeepText = true,
                    Attack = stats[0], Health = stats[1],
                };
                var card = OpponentBoardPanel.Card(m.Card, m.Golden, ownNumbers ? m : null, s);   // without: the render's own numbers
                double t = n <= 1 ? 0 : i - (n - 1) / 2.0;                    // -3..3 for seven
                card.RenderTransformOrigin = new Point(0.5, 1.0);
                card.RenderTransform = new RotateTransform(t * spreadAngle);
                Canvas.SetLeft(card, i * step);
                double edge = n <= 1 ? 0 : Math.Abs(t) / ((n - 1) / 2.0);      // 0 in the middle, 1 at the ends
                Canvas.SetTop(card, lift * edge * edge);
                fan.Children.Add(card);
            }
            return fan;
        }
    }
}
