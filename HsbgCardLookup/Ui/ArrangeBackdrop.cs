using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HsbgCardLookup.Data;
using HsbgCardLookup.Host;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// A shop phase of a real match (data\arrange\shop.jpg) drawn under everything on the overlay while
    /// something is arranged outside a match, so boxes can be placed against the board — the Refresh
    /// button, the gold, the hero — from the menu instead of mid-match (owner, 2026-11-29). In a match the
    /// live board is the reference and nothing is drawn.
    ///
    /// Laid out the way the game lays out its board: the window's height, centred, sides cut or left
    /// black. On a 16:9 window that is the picture exactly. Takes no clicks.
    /// </summary>
    internal sealed class ArrangeBackdrop
    {
        private const double Aspect = 16.0 / 9.0;
        private Border _root;
        private Image _image;
        private bool _attached, _missing;
        private Size _laidOut;

        /// <summary>About every 100 ms, on the UI thread.</summary>
        public void Poll()
        {
            try
            {
                var canvas = HostServices.Overlay?.Canvas;
                var g = HostServices.Game;
                bool want = ArrangeSession.IsActive && canvas != null && PanelDock.CanvasReady
                            && !(g != null && g.IsBattlegroundsMatch) && !_missing;
                if (!want) { if (_root != null) _root.Visibility = Visibility.Collapsed; return; }
                if (_root == null && !Build()) return;
                if (!_attached)
                {
                    canvas.Children.Add(_root);
                    Panel.SetZIndex(_root, -10000);      // under every box and the arrange strip
                    _attached = true;
                }
                var size = new Size(canvas.ActualWidth, canvas.ActualHeight);
                if (size != _laidOut) { Layout(size); _laidOut = size; }
                _root.Visibility = Visibility.Visible;
            }
            catch { }
        }

        private bool Build()
        {
            BitmapImage bmp = null;
            try
            {
                string path = CardStore.ArrangeBackdropPath();
                if (path != null)
                {
                    bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(path);
                    bmp.EndInit();
                    bmp.Freeze();
                }
            }
            catch { bmp = null; }
            if (bmp == null) { _missing = true; return false; }
            _image = new Image { Source = bmp, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            var stage = new Canvas { ClipToBounds = true };
            stage.Children.Add(_image);
            _root = new Border { Background = Brushes.Black, Child = stage, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            return true;
        }

        private void Layout(Size canvas)
        {
            _root.Width = canvas.Width; _root.Height = canvas.Height;
            Canvas.SetLeft(_root, 0); Canvas.SetTop(_root, 0);
            double h = canvas.Height, w = h * Aspect;
            _image.Width = w; _image.Height = h;
            Canvas.SetLeft(_image, (canvas.Width - w) / 2);
            Canvas.SetTop(_image, 0);
        }

        public void Close()
        {
            try
            {
                if (_root != null && _attached) (_root.Parent as Panel)?.Children.Remove(_root);
                _attached = false;
            }
            catch { }
        }
    }
}
