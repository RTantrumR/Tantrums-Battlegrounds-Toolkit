using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HsbgCardLookup.Ui
{
    /// <summary>What is in it, shown from the top down to <see cref="Part"/> (0..1) of its height; the rest is cut off and takes no room.</summary>
    internal sealed class FoldBox : Decorator
    {
        private double _part = 1;

        public double Part
        {
            get { return _part; }
            set { if (_part == value) return; _part = value; InvalidateMeasure(); }
        }

        protected override Size MeasureOverride(Size room)
        {
            if (Child == null) return new Size();
            Child.Measure(new Size(room.Width, double.PositiveInfinity));
            return new Size(Child.DesiredSize.Width, Child.DesiredSize.Height * _part);
        }

        protected override Size ArrangeOverride(Size size)
        {
            Child?.Arrange(new Rect(0, 0, size.Width, Math.Max(size.Height, Child.DesiredSize.Height)));
            return size;
        }

        // Only its height is cut: a frame's glow may reach past the sides.
        protected override Geometry GetLayoutClip(Size slot) =>
            _part < 1 ? new RectangleGeometry(new Rect(-12, 0, RenderSize.Width + 24, RenderSize.Height)) : null;
    }

    // One state of a page's blocks turning into the next: the blocks that fold shrink to their names, the one that opens
    // grows its settings, which push its picture down and come up one after another; folded again, the others' pictures
    // come back one after another. The page scrolls along, so the clicked name moves evenly to where it will stand.
    // A click on the way turns round from wherever things are. At once with Windows' animations off.
    public partial class SettingsWindow
    {
        private const double FoldMs = 380;                          // a height's way
        private const double PictureStep = 70;                      // between two pictures coming back
        private const double RowsAfter = 110, RowStep = 55, RowsSpread = 320, RowFade = 220;     // the settings: the first, the next, the last, how long each

        private bool _folding;
        private bool _foldHolds;            // the page scrolls along, until the player scrolls
        private double _foldAt, _foldEnd;   // ms
        private TimeSpan _foldLast;
        private SettingsBlock _foldSeen;    // the clicked block and where its top goes from and to, in the page's window
        private double _foldTop, _foldTopTo;
        private double _foldSpare;          // room under the page while it is still, or already, too short for where it scrolls
        private readonly List<KeyValuePair<SolidColorBrush, double>> _veils = new List<KeyValuePair<SolidColorBrush, double>>();     // the opening block's rows: how much of each shows, and did at the start

        private bool CanFold() => SystemParameters.ClientAreaAnimation && IsVisible && _pageScroll != null;

        // The wheel glide's curve: a soft start, most of the way early, a slow arrival.
        private static double Ease(double t)
        {
            Func<double, double> spring = x => 1 - (1 + 7 * x) * Math.Exp(-7 * x);
            return t <= 0 ? 0 : t >= 1 ? 1 : spring(t) / spring(1);
        }

        private static double Between(double from, double to, double t) => from + (to - from) * t;

        // Where everything is now, before the blocks are told their next state.
        private void KeepFold()
        {
            HaltFold();
            foreach (var b in _blocks)
            {
                b.RowsFrom = b.RowsBox.Part; b.ShelfFrom = b.ShelfBox.Part; b.TurnFrom = b.Turn.Angle;
                b.LiftFrom = b.Lift.Y; b.FadeFrom = b.Rows.Opacity;
            }
        }

        // The page stands in its next state: back to where it was, and from there on frame by frame.
        private void StartFold(SettingsBlock seen, double top)
        {
            _foldSeen = seen; _foldTop = top; _foldTopTo = TopOf(seen.Root);
            _veils.Clear();
            var open = _blocks.FirstOrDefault(b => b.Open);
            if (open != null)
                foreach (var row in open.Rows.Children.OfType<UIElement>().Where(r => r.Visibility == Visibility.Visible))
                {
                    // A mask, not the row's opacity: that one says whether the row is in use.
                    var veil = row.OpacityMask as SolidColorBrush;
                    if (veil == null && open.RowsFrom > 0) continue;       // caught while it folded, in full view
                    if (veil == null) row.OpacityMask = veil = new SolidColorBrush(Colors.Black) { Opacity = 0 };
                    _veils.Add(new KeyValuePair<SolidColorBrush, double>(veil, veil.Opacity));
                }
            int back = open != null ? 0 : _blocks.Count(b => ShelfShows(b) && b.ShelfFrom < 1);
            _foldEnd = Math.Max(FoldMs + Math.Max(0, back - 1) * PictureStep, _veils.Count == 0 ? 0 : RowsAfter + (_veils.Count - 1) * VeilStep() + RowFade);
            _foldAt = 0; _foldLast = TimeSpan.Zero;
            _folding = _foldHolds = true;
            LayFold();
            RepaintWaiting();       // the pictures coming back are drawn before anything moves: on the way it cost a frame
            CompositionTarget.Rendering += FoldStep;
        }

        private double VeilStep() => _veils.Count < 2 ? 0 : Math.Min(RowStep, RowsSpread / (_veils.Count - 1));

        private void FoldStep(object sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now == _foldLast) return;               // the same frame again
            _foldAt += _foldLast == TimeSpan.Zero ? 1000.0 / 60 : Math.Min((now - _foldLast).TotalMilliseconds, 100);     // on a slow PC fewer steps, not a longer way
            _foldLast = now;
            LayFold();
            if (_foldAt >= _foldEnd) EndFold();
        }

        // Everything as it is at _foldAt.
        private void LayFold()
        {
            double p = Ease(_foldAt / FoldMs);
            bool none = !_blocks.Any(b => b.Open);
            int back = 0;
            foreach (var b in _blocks)
            {
                bool shelf = ShelfShows(b);
                double q = none && shelf && b.ShelfFrom < 1 ? Ease((_foldAt - PictureStep * back++) / FoldMs) : p;
                b.RowsBox.Part = Between(b.RowsFrom, b.Open ? 1 : 0, p);
                b.Rows.Opacity = b.Open && b.RowsFrom == 0 ? 1 : Between(b.FadeFrom, b.Open ? 1 : 0, p);
                b.ShelfBox.Part = b.Shelf.Opacity = Between(b.ShelfFrom, shelf ? 1 : 0, q);
                b.Turn.Angle = Between(b.TurnFrom, b.Open ? 90 : 0, p);
                if (!b.Open) b.Lift.Y = Between(b.LiftFrom, 0, p);
            }
            double step = VeilStep();
            for (int i = 0; i < _veils.Count; i++)
                _veils[i].Key.Opacity = Math.Max(_veils[i].Value, Ease((_foldAt - RowsAfter - i * step) / RowFade));

            if (!_pageScroll.IsAncestorOf(_foldSeen.Root)) return;
            _pageScroll.UpdateLayout();
            if (_foldHolds)
            {
                double to = Math.Max(0, _pageScroll.VerticalOffset + TopOf(_foldSeen.Root) - Between(_foldTop, _foldTopTo, p));
                SetSpare(Math.Max(0, to + _pageScroll.ViewportHeight - (_pageScroll.ExtentHeight - _foldSpare)));
                _pageScroll.ScrollToVerticalOffset(to);
                _pageScroll.UpdateLayout();
            }
            PinPicture();
        }

        private void SetSpare(double room)
        {
            if (room == _foldSpare || _pageRoot == null) return;
            var m = _pageRoot.Margin;
            _pageRoot.Margin = new Thickness(m.Left, m.Top, m.Right, m.Bottom - _foldSpare + room);
            _foldSpare = room;
            _pageScroll.UpdateLayout();
        }

        private void HaltFold()
        {
            if (_folding) CompositionTarget.Rendering -= FoldStep;
            _folding = false;
        }

        // The end of the way, or straight to it.
        private void EndFold()
        {
            if (!_folding) return;
            HaltFold();
            foreach (var b in _blocks) foreach (var row in b.Rows.Children.OfType<UIElement>()) row.OpacityMask = null;
            _veils.Clear();
            SetSpare(0);
            PaintBlocks();
            if (_pageScroll != null) PinPicture();
        }
    }
}
