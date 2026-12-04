using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using HsbgCardLookup.Host;

namespace HsbgCardLookup.Ui
{
    /// <summary>The fight's win / tie / loss odds in a small box to the right of the opponent's portrait, from when the
    /// engine has them until the shop comes back.</summary>
    public sealed class FightOddsBox
    {
        private Border _root;
        private TextBlock _text, _note;

        public void Show(Game.FightOdds.Result r)
        {
            var g = HostServices.Game;
            if (g == null || !g.IsBattlegroundsMatch || !g.IsBattlegroundsCombatPhase) return;
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null) return;
            if (_root == null)
            {
                _text = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
                _note = new TextBlock { FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xBF, 0xA8)), Margin = new Thickness(0, 2, 0, 0) };
                var stack = new StackPanel();
                stack.Children.Add(_text); stack.Children.Add(_note);
                _root = new Border
                {
                    Child = stack, Padding = new Thickness(10, 5, 10, 6), CornerRadius = new CornerRadius(7),
                    Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x1A, 0x14, 0x10)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0xB8, 0x92, 0x4A)), BorderThickness = new Thickness(1.5),
                    IsHitTestVisible = false, Visibility = Visibility.Collapsed,
                };
                canvas.Children.Add(_root);
                canvas.SizeChanged += (s, e) => { if (_root.Visibility == Visibility.Visible) Layout(); };
            }
            _text.Inlines.Clear();
            Add("Win " + Pct(r.R.Win), Color.FromRgb(0x7C, 0xD9, 0x6A));
            Add("   Tie " + Pct(r.R.Tie), Color.FromRgb(0xC8, 0xC8, 0xC8));
            Add("   Loss " + Pct(r.R.Loss), Color.FromRgb(0xF0, 0x6A, 0x5A));
            string dmg = r.R.Wins > 0 && r.R.Losses > 0 ? string.Format(CultureInfo.InvariantCulture, "deals {0:0.#} · takes {1:0.#}", r.R.AvgDealt, r.R.AvgTaken)
                       : r.R.Wins > 0 ? string.Format(CultureInfo.InvariantCulture, "deals {0:0.#}", r.R.AvgDealt)
                       : r.R.Losses > 0 ? string.Format(CultureInfo.InvariantCulture, "takes {0:0.#}", r.R.AvgTaken) : "";
            _note.Text = r.Approximate ? "approximate: " + string.Join(", ", r.Unmodelled) + (dmg.Length > 0 ? "\n" + dmg : "") : dmg;
            _note.Visibility = _note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _root.Visibility = Visibility.Visible;
            _root.UpdateLayout();
            Layout();
        }

        private void Add(string s, Color c) => _text.Inlines.Add(new Run(s) { Foreground = new SolidColorBrush(c) });
        private static string Pct(double p) => (p * 100).ToString(p > 0 && p < 0.01 ? "0.0" : "0", CultureInfo.InvariantCulture) + "%";

        private void Layout()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || _root == null) return;
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw < 200 || ch < 200) return;
            // The opponent's hero sits top centre in a fight; the box goes to its right.
            Canvas.SetLeft(_root, cw / 2 + ch * 0.10);
            Canvas.SetTop(_root, ch * 0.10);
        }

        /// <summary>Gone when the shop comes back or the match ends.</summary>
        public void Poll()
        {
            if (_root == null || _root.Visibility != Visibility.Visible) return;
            var g = HostServices.Game;
            if (g == null || !g.IsBattlegroundsMatch || !g.IsBattlegroundsCombatPhase) _root.Visibility = Visibility.Collapsed;
        }

        public void Hide() { if (_root != null) _root.Visibility = Visibility.Collapsed; }
    }
}
