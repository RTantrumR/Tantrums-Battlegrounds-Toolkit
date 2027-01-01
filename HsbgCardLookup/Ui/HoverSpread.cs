using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Game;
using HsbgCardLookup.Host;
using HsbgCardLookup.Localization;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// Cards fanned out over the shop while the game's mouse rests on a card that hands out one of them, for
    /// a second (a mouse passing over cards shows nothing), wherever that card is: the Timewarped tavern,
    /// Bob's shop, the hand, a trinket or hero power slot.
    /// <list type="bullet">
    /// <item>A Timewarped Thief or Master Thief: the player's final board of the last recorded match of the same mode (the
    /// Thief sets the minion to 20/20, so its cards show 20/20; the Master Thief keeps the recorded stats).</item>
    /// <item>A card that gives a Tier 7 minion: the Tier 7 minions this lobby can give (typed ones only when
    /// the lobby has the type; all of them while the lobby's five types are not known).</item>
    /// </list>
    /// Which card is under the mouse comes from the client (<see cref="IClientMemory.HoveredCard"/>); the
    /// spread takes no clicks.
    /// </summary>
    public sealed class HoverSpread
    {
        public const string Thief = "BG34_Treasure_966", MasterThief = "BG34_Treasure_902";
        private static readonly int[] ThiefStats = { 20, 20 };
        // Cards whose text gives a Tier 7 minion, or one "up to Tier 7" (owner, 2026-12-02); true = a golden one.
        private static readonly Dictionary<string, bool> TierSeven = new Dictionary<string, bool>
        {
            { "BG34_Giant_333", false },        // Timewarped Scout
            { "BG34_Treasure_919", false },     // Timewarped Ritual
            { "BG34_Treasure_625", true },      // Timewarped Secrecy: a golden one
            { "BG31_896", false },              // Hallowed Ritual
            { "BG37_324", false },              // Loti, Devilsaur Form
            { "BG27_HERO_801p2", false },       // Choose Your Champion
            { "BG30_MagicItem_993", false },    // Pagle's Fishing Rod
            { "BG36_MagicItem_309", false },    // Wax Lance
            { "BG28_Reward_510", false },       // Secret Culprit
            { "BGS_Treasures_020", false },     // Top Shelf (Darkmoon prize): a Tier higher, up to 7
            { "BG27_HERO_801_Buddy", false },   // Veranus, Stormlord's Mount: a Tier higher, up to 7
        };
        private readonly PluginConfig _config;
        private readonly CardStore _store;
        private readonly Func<bool, SessionGame> _last;   // the last match of the mode (true = Duos)
        private readonly Func<bool> _watched;             // the game on screen is not the player's own
        private Border _root;
        private string _shown;          // what is drawn: card, content and size
        private bool _attached;
        private int _over;              // the hovered entity, and since when
        private DateTime _overSince;

        /// <summary>Test aid: draw the spread as if this card were hovered.</summary>
        public static string TestCard;
        public static Action<string> Log;

        public HoverSpread(PluginConfig config, CardStore store, Func<bool, SessionGame> last, Func<bool> watched) { _config = config; _store = store; _last = last; _watched = watched; }

        // How long the mouse rests on a card before its preview shows (Settings: Hover delay).
        private TimeSpan Hold => TimeSpan.FromMilliseconds(Math.Max(PluginConfig.MinPreviewDelayMs, Math.Min(PluginConfig.MaxPreviewDelayMs, _config.PreviewDelayMs)));

        /// <summary>How far apart the cards stand, as a share of a card's width (Settings: Card spacing).</summary>
        public static double Step(PluginConfig c) => Math.Max(PluginConfig.MinPreviewSpread, Math.Min(PluginConfig.MaxPreviewSpread, c.PreviewSpread)) / 100.0;

        /// <summary>About every 100 ms, on the UI thread.</summary>
        public void Poll()
        {
            try
            {
                string id = TestCard ?? Hovered();
                if (id == null) { Hide(); return; }
                var canvas = HostServices.Overlay?.Canvas;
                if (canvas == null || canvas.ActualHeight < 360) { Hide(); return; }
                if (id == Thief || id == MasterThief)
                {
                    // The last board we know is the player's own: not what a watched player's Thief gives.
                    if (TestCard == null && _watched != null && _watched()) { Hide(); return; }
                    bool duos = false;
                    try { duos = HostServices.Game?.IsBattlegroundsDuosMatch == true; } catch { }
                    var last = _last?.Invoke(duos);
                    if (last == null) { Hide(); return; }
                    Show(canvas, id + "|" + last.StartUtc.Ticks, Strings.T(id == Thief ? "thief.title20" : "thief.title"),
                        () => LastBoard.FromRecord(last.FinalBoard, _store), id == Thief ? ThiefStats : null, true,
                        () => id + " hovered: " + last.FinalBoard.Count + " minions from the match of " + last.StartUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
                }
                else
                {
                    bool golden = TierSeven[id];
                    var pool = TierSevenPool(golden);
                    if (pool.Count == 0) { Hide(); return; }
                    Show(canvas, id + "|" + string.Join(",", pool.Select(m => m.CardId)), Strings.T("tier7.title"), () => pool, null, false,
                        () => id + " hovered: " + pool.Count + " Tier 7 minions");
                }
            }
            catch { Hide(); }
        }

        // The card the game's mouse has rested on for a second, when it is one of ours ("…_G" is a golden copy).
        private string Hovered()
        {
            var g = HostServices.Game; var mem = HostServices.Memory;
            if (g == null || mem == null || !g.IsBattlegroundsMatch) { _over = 0; return null; }
            int over = mem.HoveredCard();
            if (over != _over) { _over = over; _overSince = DateTime.UtcNow; }
            if (over <= 0 || DateTime.UtcNow - _overSince < Hold) return null;
            string id = g.Entity(over)?.CardId;
            if (id == null) return null;
            if (id.EndsWith("_G", StringComparison.Ordinal)) id = id.Substring(0, id.Length - 2);
            if (id == Thief || id == MasterThief) return _config.ShowThiefPreview ? id : null;
            return TierSeven.ContainsKey(id) && _config.ShowTier7Preview ? id : null;
        }

        // The Tier 7 minions this lobby can give: a typed one only when the lobby has its type (all of them
        // while the lobby's five types are not known); Duos-only and Solos-only ones by the mode.
        private List<BoardMinion> TierSevenPool(bool golden)
        {
            var types = new HashSet<string>();
            try
            {
                var races = HostServices.Memory?.LobbyTribes();
                if (races != null) foreach (int r in races) { string n = TribeTally.RaceName(r); if (n != null) types.Add(n); }
            }
            catch { }
            bool known = types.Count >= 5;
            bool duos = false;
            try { duos = HostServices.Game?.IsBattlegroundsDuosMatch == true; } catch { }
            var list = new List<BoardMinion>();
            foreach (var c in _store.Current.Where(c => c.CardType == "minion" && c.Tier == 7 && c.Pool && !string.IsNullOrEmpty(c.ExternalId))
                         .OrderBy(c => c.Name, StringComparer.CurrentCulture))
            {
                if (c.IsDuosOnly && !duos || c.IsSolosOnly && duos) continue;
                var own = (c.MinionTypes ?? new List<string>()).Where(t => !string.IsNullOrEmpty(t) && t != "All").ToList();
                if (known && own.Count > 0 && !own.Any(types.Contains)) continue;
                list.Add(new BoardMinion { CardId = c.ExternalId, Card = c, Golden = golden, KeepText = true });
            }
            return list;
        }

        private void Show(Canvas canvas, string what, string title, Func<List<BoardMinion>> cards, int[] stats, bool ownNumbers, Func<string> logLine)
        {
            double s = Math.Max(0.4, canvas.ActualHeight / 1080.0 * 0.62);
            double step = Step(_config);
            string key = what + "|" + s.ToString("0.###") + "|" + step;
            if (key != _shown)
            {
                _shown = null;     // set once the content is built: a failed build is tried again
                if (_root == null)
                {
                    _root = new Border
                    {
                        Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x0A, 0x0D, 0x14)), BorderBrush = UiKit.StrokeBrush,
                        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), IsHitTestVisible = false,
                        Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.8 },
                    };
                }
                var list = cards();
                // Many cards are drawn smaller, so the fan stays within the game's width.
                double fit = Math.Min(1.0, 0.92 * canvas.ActualWidth / Math.Max(1, (1 + step * (list.Count - 1)) * 250 * s + 28 * s));
                double cs = s * fit;
                var stack = new StackPanel();
                stack.Children.Add(new TextBlock
                {
                    Text = title, Foreground = UiKit.TextSecondary,
                    FontSize = 15 * s / 0.62, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 6 * s)
                });
                stack.Children.Add(LastBoard.Spread(list, cs, stats, ownNumbers, step));
                _root.Child = stack;
                _root.Padding = new Thickness(14 * s, 8 * s, 14 * s, 6 * s);
                _shown = key;
                try { Log?.Invoke("[spread] " + logLine()); } catch { }
            }
            if (!_attached) { canvas.Children.Add(OnOverlay.Of(OnOverlay.Previews, _root)); Panel.SetZIndex(_root, 900); _attached = true; }
            _root.Visibility = Visibility.Visible;
            _root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // At the top, centred: over Bob's portrait and buttons, leaving most of the shop's art in sight.
            Canvas.SetLeft(_root, Math.Max(0, (canvas.ActualWidth - _root.DesiredSize.Width) / 2));
            Canvas.SetTop(_root, canvas.ActualHeight * 0.008);
        }

        private void Hide()
        {
            if (_root != null && _root.Visibility != Visibility.Collapsed) _root.Visibility = Visibility.Collapsed;
        }

        public void CloseAll() { Hide(); }
    }
}
