using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Game;
using HsbgCardLookup.Host;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The player's match-long effects (<see cref="MatchEffects"/>) on a plate that covers the board's
    /// stone corner right of the player's hero. The plate is part of the board, not a box: it follows
    /// the game window and cannot be moved, sized or joined, and the mouse passes through it. It is
    /// drawn only while there is an effect to show.
    /// </summary>
    public sealed class EffectsPanel
    {
        // The corner's outline on a 1920x1080 client (measured on a frame of 37.0). The board is laid
        // out from the window's height and centred, so a point is kept as x from the centre line and y
        // from the top, both in 1080ths of the height.
        private const double CentreX = 960, Full = 1080;
        private const double Right = 1570, RowHeight = 46;
        // Rows of effects, bottom up: { top, left edge inside the outline at that height }.
        private static readonly double[][] Rows =
        {
            new[] { 914.0, 1246 }, new[] { 866.0, 1224 }, new[] { 818.0, 1274 }, new[] { 770.0, 1374 }, new[] { 722.0, 1474 },
        };

        private static readonly Brush PlateFill = Frozen(Color.FromArgb(0xEB, 0x12, 0x1B, 0x33));
        private static readonly Brush IconFill = Frozen(Color.FromRgb(0x23, 0x2B, 0x3B));

        private readonly PluginConfig _config;
        private readonly CardStore _store;
        private readonly Canvas _root = new Canvas { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        private bool _attached;
        private int _tick;
        private string _shown;
        private readonly HashSet<string> _held = new HashSet<string>();      // shown since the last shop phase began

        public EffectsPanel(PluginConfig config, CardStore store) { _config = config; _store = store; }

        /// <summary>About every 100 ms, on the UI thread; the effects are read every third time.</summary>
        public void Poll()
        {
            try
            {
                if (_tick++ % 3 != 0) return;
                var canvas = HostServices.Overlay?.Canvas;
                List<MatchEffect> effects = null;
                if (canvas != null && _config.ShowEffectsPanel && !ArrangeSession.IsActive)
                {
                    var g = HostServices.Game;
                    if (g != null && g.IsBattlegroundsMatch)
                    {
                        // An effect that showed in the shop, or at any moment of the fight, stays until the
                        // next shop: its cards die and come back in a fight (a board of Beetles), and the
                        // chip must not leave and return with them.
                        bool fight = g.IsBattlegroundsCombatPhase;
                        effects = MatchEffects.Read(g, HostServices.Memory?.LobbyTribes(), fight ? _held : null);
                        if (!fight) _held.Clear();
                        foreach (var e in effects) _held.Add(e.Id);
                    }
                    else if (OpponentBoardPanel.TestBoard) effects = Sample();     // the sample board's test aid shows sample effects too
                }
                if (effects == null || effects.Count == 0 || canvas.ActualHeight < 360) { Hide(); return; }

                var sig = new StringBuilder().Append(canvas.ActualWidth).Append('x').Append(canvas.ActualHeight);
                foreach (var e in effects) sig.Append('|').Append(e.Id).Append(e.IconNumber).Append(':').Append(e.Text);
                if (!_attached) { canvas.Children.Insert(0, _root); _attached = true; }      // under every box
                if (sig.ToString() != _shown) { _shown = sig.ToString(); Build(effects, canvas.ActualWidth, canvas.ActualHeight); }
                if (_root.Visibility != Visibility.Visible) _root.Visibility = Visibility.Visible;
            }
            catch { }
        }

        public void OnSettingsChanged() { _shown = null; }
        public void CloseAll() { Hide(); }

        private void Hide()
        {
            if (_root.Visibility != Visibility.Collapsed) _root.Visibility = Visibility.Collapsed;
        }

        private static List<MatchEffect> Sample() => new List<MatchEffect>
        {
            new MatchEffect { Id = "spell", IconCard = "BG28_168", Text = "+4/+3" },
            new MatchEffect { Id = "gold", IconCard = "BG28_800", Text = "+2" },
            new MatchEffect { Id = "undead", IconCard = "BG25_011", Text = "+12" },
            new MatchEffect { Id = "gem", IconCard = "BG20_GEM", Text = "+5/+4" },
            new MatchEffect { Id = "shop", IconCard = "BG25_041", Text = "+2/+2" },
        };

        private void Build(List<MatchEffect> effects, double w, double h)
        {
            double k = h / Full, ox = w / 2;
            Func<double, double, Point> at = (px, py) => new Point(ox + (px - CentreX) * k, py * k);
            _root.Children.Clear();

            var outline = new PathFigure { StartPoint = at(1250, 822), IsClosed = true };
            outline.Segments.Add(new LineSegment(at(1500, 703), true));
            outline.Segments.Add(new LineSegment(at(1548, 693), true));
            outline.Segments.Add(new QuadraticBezierSegment(at(1579, 693), at(1579, 720), true));     // the two right corners: plain rounded
            outline.Segments.Add(new LineSegment(at(1579, 948), true));
            outline.Segments.Add(new QuadraticBezierSegment(at(1579, 966), at(1561, 966), true));
            outline.Segments.Add(new LineSegment(at(1242, 966), true));
            outline.Segments.Add(new LineSegment(at(1214, 934), true));
            outline.Segments.Add(new LineSegment(at(1212, 872), true));
            outline.Segments.Add(new QuadraticBezierSegment(at(1216, 838), at(1250, 822), true));
            var plate = new PathGeometry();
            plate.Figures.Add(outline);
            _root.Children.Add(new Path { Data = plate, Fill = PlateFill, Stroke = UiKit.StrokeBrush, StrokeThickness = Math.Max(1, 1.5 * k) });

            int row = 0;
            double x = Rows[0][1];
            foreach (var e in effects)
            {
                var chip = Chip(e, k);
                chip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double cw = chip.DesiredSize.Width / k;
                while (row < Rows.Length && x + cw > Right) { row++; if (row < Rows.Length) x = Rows[row][1]; }
                if (row >= Rows.Length) break;       // the corner is full
                var p = at(x, Rows[row][0]);
                Canvas.SetLeft(chip, p.X);
                Canvas.SetTop(chip, p.Y + (RowHeight * k - chip.DesiredSize.Height) / 2);
                _root.Children.Add(chip);
                x += cw + 12;
            }
        }

        private UIElement Chip(MatchEffect e, double k)
        {
            var icon = new Ellipse { Width = 40 * k, Height = 40 * k, Fill = IconFill, Stroke = UiKit.StrokeBrush, StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center };
            BgCard card = null;
            if (e.IconCard != null) card = _store.Lookup(e.IconCard);
            else if (e.IconNumber > 0) _store.ById.TryGetValue(e.IconNumber, out card);
            // The game's own art for a minion; a spell's comes out of our card render.
            if (card != null) OpponentBoardPanel.LoadArt(icon, card, false, card.CardType == "minion" ? OpponentBoardPanel.MinionArt : OpponentBoardPanel.SpellArt);
            var text = new TextBlock
            {
                Text = e.Text, Foreground = UiKit.TextPrimary, FontWeight = FontWeights.SemiBold, FontSize = 20 * k,
                Margin = new Thickness(6 * k, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
            };
            var chip = new StackPanel { Orientation = Orientation.Horizontal };
            chip.Children.Add(icon);
            chip.Children.Add(text);
            return chip;
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    }
}
