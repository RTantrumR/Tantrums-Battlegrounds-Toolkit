using System;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Game;
using HsbgCardLookup.Ui;

namespace Toolkit.Standalone
{
    /// <summary>
    /// dev: the stream layout with sample data, with Hearthstone closed.
    ///   --stream-shot &lt;backdrop picture or -&gt; &lt;output png or -&gt; &lt;seconds to serve it&gt; [Name=value ...]
    /// Draws it into a picture 1920x1080 and serves it at its address meanwhile, for a look in OBS or a browser. Each
    /// Name=value sets that setting first (StreamNames=Off, PanelFrame=Grove ...). Nothing is saved.
    /// </summary>
    internal static class StreamShot
    {
        public static int Run(string[] args)
        {
            int i = Array.IndexOf(args, "--stream-shot");
            if (args.Length < i + 4) return 2;
            double seconds;
            if (!double.TryParse(args[i + 3], NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)) return 2;
            PluginConfig.DataDirOverride = Path.Combine(Path.GetTempPath(), "toolkit-stream-shot");
            Directory.CreateDirectory(PluginConfig.DataDirOverride);
            var ui = Dispatcher.CurrentDispatcher;
            Action<string> log = s => Console.WriteLine(s);
            var config = PluginConfig.FreshDefaults();
            config.ShowStreamView = true;
            for (int k = i + 4; k < args.Length; k++)
            {
                int eq = args[k].IndexOf('=');
                var prop = eq > 0 ? typeof(PluginConfig).GetProperty(args[k].Substring(0, eq)) : null;
                if (prop == null) { log("no such setting: " + args[k]); return 2; }
                prop.SetValue(config, Convert.ChangeType(args[k].Substring(eq + 1), prop.PropertyType, CultureInfo.InvariantCulture));
            }
            HsbgCardLookup.Localization.Strings.SetLocale(null);
            var store = new CardStore(); store.Load();
            string trouble = StreamView.SamplePicture(config, store, ui, args[i + 1], args[i + 2], () => Pump(ui), log);
            if (trouble != null) { log(trouble); return 1; }
            if (seconds > 0)
            {
                var view = new StreamView(config, store, ui, null, null, null, log) { TestScene = StreamScene.Sample(store, config) };
                if (view.PortTaken) return 1;
                log("serving " + view.Address);
                var until = DateTime.UtcNow.AddSeconds(seconds);
                while (DateTime.UtcNow < until) { view.Poll(); Pump(ui); }
                view.Close();
            }
            return 0;
        }

        private static void Pump(Dispatcher ui)
        {
            ui.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            System.Threading.Thread.Sleep(50);
        }
    }
}
