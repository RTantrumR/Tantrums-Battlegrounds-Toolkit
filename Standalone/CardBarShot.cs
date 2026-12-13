using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HsbgCardLookup.Config;
using HsbgCardLookup.Host;
using HsbgCardLookup.Ui;

namespace Toolkit.Standalone
{
    /// <summary>
    /// dev: the quick card bar as the toolkit really draws it, into a picture, with Hearthstone closed.
    ///   --card-bar-shot <game Data\Win folder or -> <commands, as CardBarPanel.TestCommand, or -> <backdrop picture or -> <output png> [seconds to wait for art]
    /// e.g. "lobby Beast,Dragon,Mech,Murloc,Undead;tier 3". On a 1920x1080 canvas, a match played by the
    /// dock's test scene; the portraits from the game's own art when its folder is given. Settings are a
    /// throwaway copy (TOOLKIT_CB_SCALE = another size): the real config is never written.
    /// </summary>
    internal static class CardBarShot
    {
        private sealed class Surface : IOverlaySurface
        {
            public Canvas Canvas { get; set; }
            public Dispatcher Dispatcher => Canvas.Dispatcher;
            public void SetHitTestVisible(UIElement element) { }
            public BitmapSource CaptureGame() => null;
            public Rect? HearthstoneRect() => null;
            public bool InFront => true;
        }

        private sealed class Shell : IHostShell
        {
            public string DataDir;
            public bool IsHearthstoneRunning => false;
            public void BringHearthstoneToForeground() { }
            public string HostLanguage() => null;
            public bool? StartWithWindows { get { return null; } set { } }
            public string HearthstoneDataDirectory() => DataDir;
            public string ToolkitFolder => null;
            public string MoveToolkit(string picked) => "";
        }

        public static int Run(string[] args)
        {
            int i = Array.IndexOf(args, "--card-bar-shot");
            if (args.Length < i + 5) return 2;
            string outFile = args[i + 4];
            var log = new List<string>();
            try
            {
                PluginConfig.DataDirOverride = Shared.DataDir;                    // the card data in use
                var store = new HsbgCardLookup.Data.CardStore(); store.Load(); log.Add("cards: " + store.LoadInfo);
                HsbgCardLookup.Localization.Strings.SetLocale(null);
                string scratch = Path.Combine(Path.GetTempPath(), "toolkit-card-bar-shot");
                Directory.CreateDirectory(scratch);
                PluginConfig.DataDirOverride = scratch;                           // …and nothing of ours written to the real folder
                var config = new PluginConfig();
                string scale = Environment.GetEnvironmentVariable("TOOLKIT_CB_SCALE");
                if (!string.IsNullOrEmpty(scale)) config.CardBarHud = new HudPlacement { Set = true, XF = 0.9958, YF = 0.046, WF = double.Parse(scale, System.Globalization.CultureInfo.InvariantCulture) };

                var canvas = new Canvas { Width = 1920, Height = 1080, Background = Brushes.Black, ClipToBounds = true };
                if (args[i + 3] != "-")
                    canvas.Children.Add(new Image { Source = new BitmapImage(new Uri(Path.GetFullPath(args[i + 3]))), Width = 1920, Height = 1080, Stretch = Stretch.Fill });
                var window = new Window
                {
                    Content = canvas, Width = 1920, Height = 1080, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false, ShowActivated = false, Left = -30000, Top = -30000, WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                HostServices.Use(null, null, new Surface { Canvas = canvas }, new Shell { DataDir = args[i + 1] == "-" ? null : args[i + 1] });
                if (args[i + 1] != "-") OpponentBoardPanel.StartArt(store, canvas.Dispatcher, s => log.Add(s));
                PanelDock.TestScene = "start";                                    // a match, with no game behind it

                var bar = new CardBarPanel(config, store, canvas.Dispatcher);
                canvas.UpdateLayout();
                bar.Poll();
                canvas.UpdateLayout();
                if (args[i + 2] != "-") bar.TestCommand(args[i + 2]);
                bar.Poll();

                double wait = args.Length > i + 5 ? double.Parse(args[i + 5], System.Globalization.CultureInfo.InvariantCulture) : 6;
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(wait) };
                timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                Dispatcher.PushFrame(frame);
                bar.Poll();

                canvas.UpdateLayout();
                var shot = new RenderTargetBitmap(1920, 1080, 96, 96, PixelFormats.Pbgra32);
                shot.Render(canvas);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(shot));
                using (var f = File.Create(outFile)) png.Save(f);
                window.Close();
                log.Add("saved " + outFile);
                return 0;
            }
            catch (Exception ex) { log.Add(ex.ToString()); return 1; }
            finally { try { File.WriteAllLines(outFile + ".log", log); } catch { } }
        }
    }
}
