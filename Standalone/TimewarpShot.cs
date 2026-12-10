using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HsbgCardLookup.Config;
using HsbgCardLookup.Game;
using HsbgCardLookup.Host;
using HsbgCardLookup.Ui;

namespace Toolkit.Standalone
{
    /// <summary>
    /// dev: the Timewarp box as the toolkit really draws it, into a picture, with Hearthstone closed.
    ///   --timewarp-shot <game Data\Win folder> <minor|major> <lobby types, comma-separated or -> <board "Beast:3,Pirate:1" or ->
    ///                   <minions on board> <turns left> <open|closed> <backdrop picture or -> <output png> [seconds to wait for art]
    /// The pool comes from the installed game's card tags and the card data in use, the portraits from
    /// the game's own art, the box from <see cref="TimewarpPanel"/> on a 1920x1080 canvas (the backdrop
    /// stretched to it). Settings are a throwaway copy: the real config is never written.
    /// </summary>
    internal static class TimewarpShot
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
            int i = Array.IndexOf(args, "--timewarp-shot");
            if (args.Length < i + 10) return 2;
            string outFile = args[i + 9];
            var log = new List<string>();
            try
            {
                PluginConfig.DataDirOverride = Shared.DataDir;                    // the card data in use
                var store = new HsbgCardLookup.Data.CardStore(); store.Load(); log.Add("cards: " + store.LoadInfo);
                HsbgCardLookup.Localization.Strings.SetLocale(null);
                string scratch = Path.Combine(Path.GetTempPath(), "toolkit-timewarp-shot");
                Directory.CreateDirectory(scratch);
                PluginConfig.DataDirOverride = scratch;                           // …and nothing of ours written to the real folder
                var config = new PluginConfig();
                string scale = Environment.GetEnvironmentVariable("TOOLKIT_TW_SCALE");      // the box at another size than the default
                if (!string.IsNullOrEmpty(scale)) config.TimewarpHud = new HudPlacement { Set = true, XF = 0.9958, YF = 0.052, WF = double.Parse(scale, System.Globalization.CultureInfo.InvariantCulture) };

                var table = HsbgCardLookup.Assets.GameCardTags.Read(Path.Combine(args[i + 1], "dbf.unity3d"), TimewarpOffers.Markers);
                if (table == null) { log.Add("the game's card table could not be read"); return 1; }
                var lobby = args[i + 3] == "-" ? new string[0] : args[i + 3].Split(',');
                var board = new Dictionary<string, int>();
                if (args[i + 4] != "-") foreach (string p in args[i + 4].Split(',')) { var kv = p.Split(':'); board[kv[0]] = int.Parse(kv[1]); }
                Func<int, Dictionary<int, int>> tagsOf = id => { Dictionary<int, int> t; return table.TryGetValue(id, out t) ? t : null; };
                bool nextMajor = args[i + 2] == "major";
                var minor = TimewarpOffers.Build(store, tagsOf, false, lobby, board, int.Parse(args[i + 5]), false, new int[0]);
                var major = TimewarpOffers.Build(store, tagsOf, true, lobby, board, int.Parse(args[i + 5]), false, new int[0]);
                log.Add("pools: minor " + minor.Count + " cards, major " + major.Count);
                // TOOLKIT_TW_GIFT = the name of a card whose text hands out Timewarped cards: its cards are lit.
                TimewarpGift gift = null;
                string giver = Environment.GetEnvironmentVariable("TOOLKIT_TW_GIFT"); HsbgCardLookup.Search.BgCard giverCard = null;
                if (!string.IsNullOrEmpty(giver))
                    foreach (var c in store.All) if (c.Name == giver) { giverCard = c; gift = TimewarpRules.Current.Gift(c); log.Add("gift of " + giver + ": " + (gift?.Key ?? "none")); break; }

                var canvas = new Canvas { Width = 1920, Height = 1080, Background = Brushes.Black, ClipToBounds = true };
                if (args[i + 8] != "-")
                    canvas.Children.Add(new Image { Source = new BitmapImage(new Uri(Path.GetFullPath(args[i + 8]))), Width = 1920, Height = 1080, Stretch = Stretch.Fill });
                var window = new Window
                {
                    Content = canvas, Width = 1920, Height = 1080, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false, ShowActivated = false, Left = -30000, Top = -30000, WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                HostServices.Use(null, null, new Surface { Canvas = canvas }, new Shell { DataDir = args[i + 1] });
                OpponentBoardPanel.StartArt(store, canvas.Dispatcher, s => log.Add(s));

                var panel = new TimewarpPanel(config, canvas.Dispatcher);
                int ahead = int.Parse(args[i + 6]), after = ahead < 0 ? -1 : ahead + 3;
                panel.Show(minor, major, nextMajor, nextMajor ? -1 : ahead, nextMajor ? ahead : after, args[i + 7] == "open", "shot", t => t, gift, giverCard, Environment.GetEnvironmentVariable("TOOLKIT_TW_PIN") == "1");
                string page = Environment.GetEnvironmentVariable("TOOLKIT_TW_PAGE");        // a page other than the first
                if (!string.IsNullOrEmpty(page)) panel.ShowPage(int.Parse(page));

                // The art arrives from a background thread: let the window run until it has.
                double wait = args.Length > i + 10 ? double.Parse(args[i + 10], System.Globalization.CultureInfo.InvariantCulture) : 8;
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(wait) };
                timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                Dispatcher.PushFrame(frame);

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
