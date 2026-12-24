using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HsbgCardLookup.Game;
using HsbgCardLookup.Sim;
using HsbgCardLookup.Ui;

namespace Toolkit.Standalone
{
    /// <summary>
    /// dev: the fight odds box as the toolkit draws it, into a picture, with Hearthstone closed.
    ///   --odds-shot &lt;backdrop picture or -&gt; &lt;output png&gt; &lt;fight&gt; [&lt;fight&gt; ...]
    /// A fight is "[tab:]wins,ties,losses,avg dealt,avg taken,lethal dealt,lethal taken[,unknown card]" in runs. One fight is
    /// drawn at the top centre of a 1920x1080 canvas; several are stacked down it at twice the size; "tab:" draws the small entry the box folds into in the shop,
    /// "wait:" the box while its odds are worked out (the numbers are not used).
    /// </summary>
    internal static class OddsShot
    {
        private static int Demo(string[] args, int i)
        {
            HsbgCardLookup.Localization.Strings.SetLocale(null);
            Action<double> seek;
            // TOOLKIT_DEMO = timewarp | timewarpGift: that Settings picture instead (needs the card data in use).
            string which = Environment.GetEnvironmentVariable("TOOLKIT_DEMO") ?? "odds";
            HsbgCardLookup.Data.CardStore store = null;
            if (which != "odds")
            {
                HsbgCardLookup.Config.PluginConfig.DataDirOverride = Shared.DataDir;
                store = new HsbgCardLookup.Data.CardStore(); store.Load();
                HsbgCardLookup.Config.PluginConfig.DataDirOverride = Path.Combine(Path.GetTempPath(), "toolkit-demo-shot");
                Directory.CreateDirectory(HsbgCardLookup.Config.PluginConfig.DataDirOverride);
            }
            FrameworkElement view;
            try { view = FightOddsBox.SettingsPicture(out seek, which, store); }
            catch (Exception ex) { File.WriteAllText(args[i + 1] + ".log", ex.ToString()); return 1; }
            var window = new Window
            {
                Content = view, SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, ShowActivated = false, Left = -30000, Top = -30000, WindowStartupLocation = WindowStartupLocation.Manual,
                Background = new SolidColorBrush(Color.FromRgb(0x10, 0x14, 0x1C)),
            };
            window.Show();
            for (int k = i + 2; k < args.Length; k++)
            {
                seek(double.Parse(args[k], CultureInfo.InvariantCulture));
                window.UpdateLayout();
                window.Dispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                int w = (int)Math.Ceiling(view.ActualWidth), h = (int)Math.Ceiling(view.ActualHeight);
                var shot = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                shot.Render(view);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(shot));
                using (var f = File.Create(args[i + 1].Replace(".png", "-" + args[k] + ".png"))) png.Save(f);
            }
            window.Close();
            return 0;
        }

        public static int Run(string[] args)
        {
            int demo = Array.IndexOf(args, "--odds-demo");      // --odds-demo <output png> <seconds into the loop> ...: the Settings picture
            if (demo >= 0) return Demo(args, demo);
            int i = Array.IndexOf(args, "--odds-shot");
            if (args.Length < i + 4) return 2;
            var inv = CultureInfo.InvariantCulture;
            HsbgCardLookup.Localization.Strings.SetLocale(null);
            var canvas = new Canvas { Width = 1920, Height = 1080, Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x24, 0x30)), ClipToBounds = true };
            if (args[i + 1] != "-")
                canvas.Children.Add(new Image { Source = new BitmapImage(new Uri(Path.GetFullPath(args[i + 1]))), Width = 1920, Height = 1080, Stretch = Stretch.Fill });
            int n = args.Length - (i + 3);
            for (int k = 0; k < n; k++)
            {
                bool tab = args[i + 3 + k].StartsWith("tab:");
                bool wait = args[i + 3 + k].StartsWith("wait:"); RotateTransform spin;
                string[] p = args[i + 3 + k].Substring(tab ? 4 : wait ? 5 : 0).Split(',');
                int w = int.Parse(p[0]), t = int.Parse(p[1]), l = int.Parse(p[2]);
                var r = new SimResult
                {
                    Runs = w + t + l, Wins = w, Ties = t, Losses = l,
                    DamageDealt = (long)Math.Round(double.Parse(p[3], inv) * w), DamageTaken = (long)Math.Round(double.Parse(p[4], inv) * l),
                    LethalDealt = int.Parse(p[5]), LethalTaken = int.Parse(p[6]),
                };
                var res = new FightOdds.Result { Round = 1, R = r, Approximate = p.Length > 7, Unmodelled = p.Length > 7 ? new List<string> { p[7] } : new List<string>() };
                var box = tab ? FightOddsBox.BuildTab(n == 1 ? 1 : 2) : wait ? FightOddsBox.BuildWaiting(n == 1 ? 1 : 2, 5, out spin) : FightOddsBox.Build(res, n == 1 ? 1 : 2);
                box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(box, (1920 - box.DesiredSize.Width) / 2);
                Canvas.SetTop(box, n == 1 ? 0 : 20 + k * 210);
                canvas.Children.Add(box);
            }
            canvas.Measure(new Size(1920, 1080)); canvas.Arrange(new Rect(0, 0, 1920, 1080)); canvas.UpdateLayout();
            var shot = new RenderTargetBitmap(1920, 1080, 96, 96, PixelFormats.Pbgra32);
            shot.Render(canvas);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(shot));
            using (var f = File.Create(args[i + 2])) png.Save(f);
            return 0;
        }
    }
}
