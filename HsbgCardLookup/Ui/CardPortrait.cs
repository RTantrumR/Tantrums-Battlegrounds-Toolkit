using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// A card's portrait as a circle, for the rows of a list: the game's own art, and until that answers,
    /// or when the game has none, the portrait cut out of our card render.
    /// </summary>
    internal static class CardPortrait
    {
        private static readonly Brush Blank = Frozen(Color.FromRgb(0x1A, 0x21, 0x30));
        private static readonly Rect MinionCrop = new Rect(0.379, 0.143, 0.391, 0.298), SpellCrop = new Rect(0.359, 0.137, 0.422, 0.321);

        /// <summary>
        /// The circle: a square of the painting's shorter side times <paramref name="zoom"/> (1 = the whole
        /// painting, less = closer in), centred across and placed at <paramref name="down"/> of the room left
        /// up and down (0.5 = centred).
        /// </summary>
        public static Ellipse Make(BgCard card, double size, Brush ring, double zoom, double down)
        {
            var art = new Ellipse { Width = size, Height = size, Fill = Blank, Stroke = ring, StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center };
            Assets.GameArt.RequestSmall(card.ExternalId, pic =>
            {
                if (pic != null)
                {
                    double side = Math.Min(pic.Painted.Width, pic.Painted.Height) * zoom;
                    var view = new Rect(pic.Painted.X + (pic.Painted.Width - side) / 2, pic.Painted.Y + (pic.Painted.Height - side) * down, side, side);
                    art.Fill = new ImageBrush(pic.Image) { Viewbox = view, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill };
                    return;
                }
                Rect crop = card.CardType == "minion" ? MinionCrop : SpellCrop;
                Action<BitmapSource> set = bmp =>
                {
                    if (bmp != null) art.Fill = new ImageBrush(bmp) { Viewbox = crop, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill };
                };
                var hit = CardArt.GetSync(card, false, 256);
                if (hit != null) { set(hit); return; }
                var ui = art.Dispatcher;
                CardArt.LoadAsync(card, false, 256).ContinueWith(t =>
                {
                    if (t.Status != System.Threading.Tasks.TaskStatus.RanToCompletion || t.Result == null) return;
                    ui.BeginInvoke(new Action(() => set(t.Result)));
                });
            });
            return art;
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    }
}
