using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using HsbgCardLookup.Data;
using HsbgCardLookup.Game;
using HsbgCardLookup.Host;
using HsbgCardLookup.Localization;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// While the game's mouse is on a Timewarped Thief or Timewarped Master Thief (in the Timewarped tavern,
    /// Bob's shop or the hand), the cards it can Discover are fanned out over the shop: the player's final
    /// board of the last recorded match. The Thief sets the chosen minion to 20/20, so its cards show 20/20;
    /// the Master Thief keeps the minion's stats, so its cards show the recorded ones. Which card is under
    /// the mouse comes from the client (<see cref="IClientMemory.HoveredCard"/>); nothing takes clicks.
    /// </summary>
    public sealed class ThiefSpread
    {
        public const string Thief = "BG34_Treasure_966", MasterThief = "BG34_Treasure_902";
        private static readonly int[] ThiefStats = { 20, 20 };

        private readonly CardStore _store;
        private readonly Func<SessionGame> _last;
        private Border _root;
        private string _shown;          // what is drawn: card, board and size
        private bool _attached;

        /// <summary>Test aid: draw the spread as if this card were hovered.</summary>
        public static string TestCard;
        public static Action<string> Log;

        public ThiefSpread(CardStore store, Func<SessionGame> last) { _store = store; _last = last; }

        /// <summary>About every 100 ms, on the UI thread.</summary>
        public void Poll()
        {
            try
            {
                string id = TestCard ?? HoveredThief();
                if (id == null) { Hide(); return; }
                var last = _last?.Invoke();
                var canvas = HostServices.Overlay?.Canvas;
                if (last == null || canvas == null || canvas.ActualHeight < 360) { Hide(); return; }
                Show(canvas, id, last);
            }
            catch { Hide(); }
        }

        // The Thief under the game's mouse ("…_G" is its golden copy), or null.
        private static string HoveredThief()
        {
            var g = HostServices.Game; var mem = HostServices.Memory;
            if (g == null || mem == null || !g.IsBattlegroundsMatch) return null;
            int over = mem.HoveredCard();
            if (over <= 0) return null;
            string id = g.Entity(over)?.CardId;
            if (id == null) return null;
            if (id.EndsWith("_G", StringComparison.Ordinal)) id = id.Substring(0, id.Length - 2);
            return id == Thief || id == MasterThief ? id : null;
        }

        private void Show(Canvas canvas, string thief, SessionGame last)
        {
            double s = Math.Max(0.4, canvas.ActualHeight / 1080.0 * 0.62);
            string key = thief + "|" + last.StartUtc.Ticks + "|" + s.ToString("0.###");
            if (key != _shown)
            {
                _shown = key;
                try { Log?.Invoke("[thief] " + thief + " hovered: " + last.FinalBoard.Count + " minions from the match of " + last.StartUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm")); } catch { }
                if (_root == null)
                {
                    _root = new Border
                    {
                        Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x0A, 0x0D, 0x14)), BorderBrush = UiKit.StrokeBrush,
                        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), IsHitTestVisible = false,
                        Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.8 },
                    };
                }
                var stack = new StackPanel();
                stack.Children.Add(new TextBlock
                {
                    Text = Strings.T(thief == Thief ? "thief.title20" : "thief.title"), Foreground = UiKit.TextSecondary,
                    FontSize = 15 * s / 0.62, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 6 * s)
                });
                var minions = LastBoard.FromRecord(last.FinalBoard, _store);
                stack.Children.Add(LastBoard.Spread(minions, s, thief == Thief ? ThiefStats : null));
                _root.Child = stack;
                _root.Padding = new Thickness(14 * s, 8 * s, 14 * s, 6 * s);
            }
            if (!_attached) { canvas.Children.Add(_root); Panel.SetZIndex(_root, 900); _attached = true; }
            _root.Visibility = Visibility.Visible;
            _root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // Over the middle of the screen's top half: above Bob's shop, clear of the hovered card's own tooltip.
            Canvas.SetLeft(_root, Math.Max(0, (canvas.ActualWidth - _root.DesiredSize.Width) / 2));
            Canvas.SetTop(_root, canvas.ActualHeight * 0.04);
        }

        private void Hide()
        {
            if (_root != null && _root.Visibility != Visibility.Collapsed) _root.Visibility = Visibility.Collapsed;
        }

        public void CloseAll() { Hide(); }
    }
}
