using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HsbgCardLookup.Host;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The full card shown beside a panel for a row of its list, a minion with its golden version: the regular one
    /// next to the panel, the golden one past it. Always wholly on the game's window and clear of the panel's frame
    /// (<see cref="PanelFrame.ReachOf"/>): on the left where there is room for all of it, else on the right, else on
    /// the side with more room and drawn smaller. Placed by the pictures' real sizes, again as each one arrives
    /// (renders are trimmed and come in several shapes).
    /// </summary>
    internal sealed class CardPreview
    {
        private const double Shape = 672.0 / 512.0;         // height to width of a render not loaded yet
        private const double Edge = 4;                      // px kept free to the window's edge
        private const double LeastShare = 0.6;              // smaller than this with its golden version, a card goes without it
        private static readonly HashSet<int> NoGolden = new HashSet<int>();     // listed, but the file is not there

        private readonly Canvas _root = new Canvas { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        private readonly Image _plain = Picture(), _gold = Picture();
        private BgCard _card;
        private Border _box;
        private double _width, _gap, _level;                // a card's width, its distance to the frame, its middle below the panel's top
        private string _placed;

        private static Image Picture()
        {
            var img = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false, UseLayoutRounding = true, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);     // a render is drawn at under half its size
            return img;
        }

        public CardPreview() { _root.Children.Add(_gold); _root.Children.Add(_plain); }

        /// <summary>Puts it on the overlay, over the dock's boxes and their lists.</summary>
        public void Attach(Canvas canvas, string panel) { canvas.Children.Add(OnOverlay.Of(panel, _root)); Panel.SetZIndex(_root, 520); }

        public bool Visible => _root.Visibility == Visibility.Visible;

        public void Hide() { if (Visible) _root.Visibility = Visibility.Collapsed; }

        /// <summary>Shows the card beside <paramref name="box"/>, its middle level with <paramref name="middle"/> (canvas px)
        /// where the window allows it.</summary>
        public void Show(BgCard card, Border box, double middle, double width, double gap)
        {
            if (card == null || box == null) { Hide(); return; }
            _box = box; _width = width; _gap = gap; _level = middle - Canvas.GetTop(box);
            if (!ReferenceEquals(card, _card) || _plain.Source == null)
            {
                _card = card;
                _plain.Source = _gold.Source = null;
                Load(card, false);
                if (Gilded(card)) Load(card, true);
            }
            _placed = null;
            _root.Visibility = Visibility.Visible;
            Place();
        }

        /// <summary>The panel was moved: a card kept beside it goes along.</summary>
        public void Follow() { if (Visible) Place(); }

        /// <summary>The language of the renders changed: the next card is loaded anew.</summary>
        public void Forget() { _card = null; Hide(); }

        private static bool Gilded(BgCard card) => card.CardType == "minion" && !string.IsNullOrEmpty(card.ImageGold) && !NoGolden.Contains(card.Id);

        private void Load(BgCard card, bool golden)
        {
            var img = golden ? _gold : _plain;
            var have = CardArt.GetSync(card, golden, 512);
            if (have != null && (!golden || CardArt.HasGoldenFile(card))) { img.Source = have; return; }
            CardArt.LoadAsync(card, golden, 512).ContinueWith(t =>
            {
                var bmp = t.Result;
                // A golden render that is not there comes back as the regular one: not shown twice.
                bool missing = golden && bmp != null && !CardArt.HasGoldenFile(card);
                img.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (missing) NoGolden.Add(card.Id);
                    if (!ReferenceEquals(_card, card)) return;
                    if (bmp != null && !missing) img.Source = bmp;
                    _placed = null;
                    if (Visible) Place();
                }));
            }, TaskContinuationOptions.OnlyOnRanToCompletion);
        }

        private static double ShapeOf(Image img)
        {
            var b = img.Source as BitmapSource;
            return b == null || b.PixelWidth <= 0 ? Shape : (double)b.PixelHeight / b.PixelWidth;
        }

        private void Place()
        {
            var canvas = HostServices.Overlay?.Canvas;
            if (canvas == null || _box == null || _card == null) return;
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight, boxLeft = Canvas.GetLeft(_box), boxTop = Canvas.GetTop(_box);
            if (cw <= 0 || ch <= 0 || double.IsNaN(boxLeft) || double.IsNaN(boxTop)) return;
            double off = _gap + PanelFrame.ReachOf(_box), leftRoom = boxLeft - off - Edge, rightRoom = cw - Edge - (boxLeft + _box.ActualWidth + off);
            string key = boxLeft + "," + boxTop + "," + _box.ActualWidth + "," + off + "," + cw + "x" + ch;
            if (key == _placed) return;
            _placed = key;

            // Two versions of one card stand equally high. Room is kept for the golden one from the start, so the
            // regular one does not change sides when it comes.
            bool gold = Gilded(_card);
            double high = _width * ShapeOf(_plain), between = Math.Round(_width * 0.03), goldWide = high / ShapeOf(_gold);
            double room = Math.Max(leftRoom, rightRoom), all = _width + (gold ? between + goldWide : 0);
            if (gold && all > room && room / all < LeastShare) { gold = false; all = _width; }
            bool left = leftRoom >= all || rightRoom < all && leftRoom >= rightRoom;
            double k = Math.Min(1, Math.Min(Math.Max(room, 40) / all, (ch - 2 * Edge) / high));
            double w = _width * k, h = high * k, g = goldWide * k, gap = between * k;
            double x = left ? boxLeft - off - w : boxLeft + _box.ActualWidth + off;
            double y = Math.Max(Edge, Math.Min(boxTop + _level - h / 2, ch - Edge - h));
            Put(_plain, x, y, w, h);
            Put(_gold, left ? x - gap - g : x + w + gap, y, g, h);
            _gold.Visibility = gold && _gold.Source != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private static void Put(Image img, double x, double y, double w, double h)
        {
            Canvas.SetLeft(img, x); Canvas.SetTop(img, y); img.Width = w; img.Height = h;
        }
    }
}
