using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using HsbgCardLookup.Localization;

namespace HsbgCardLookup.Ui
{
    // Search over the settings: type a word and the tab column keeps only the pages that hold it, and on
    // the open page the rows that hold it stay lit while the rest are dimmed.
    //
    // What a page "holds" is the names it actually shows: each page is built once, off screen, and the
    // labels of its settings are collected (per language; built again after a language change). The mods
    // page is known by its title alone: building it scans a folder and asks the site.
    public partial class SettingsWindow
    {
        private Border _searchField;
        private TextBox _searchBox;
        private string _term = "";
        private bool _indexing, _searchTyping;
        private string _indexWeb;
        private readonly Dictionary<Action, string> _pageText = new Dictionary<Action, string>();
        private readonly List<KeyValuePair<Action, FrameworkElement>> _navTabs = new List<KeyValuePair<Action, FrameworkElement>>();
        private TextBlock _navNone;

        // The one search box, moved into each freshly built tab column (it keeps its text and caret).
        private UIElement SearchBox()
        {
            if (_searchField == null)
            {
                _searchField = UiKit.SearchField(Strings.T("settings.search.placeholder"), out _searchBox, 13);
                _searchField.Margin = new Thickness(0, 0, 0, 12);
                _searchField.Padding = new Thickness(8, 5, 8, 5);
                _searchBox.TextChanged += (s, e) => OnSearchChanged();
            }
            (_searchField.Parent as Panel)?.Children.Remove(_searchField);
            return _searchField;
        }

        /// <summary>Test aid: open the n-th (0-based) styled tooltip on the page under its element, as a
        /// hover would, and close the others; n &lt; 0 closes them all.</summary>
        public void TestTip(int n)
        {
            int i = 0;
            Action<DependencyObject> walk = null;
            walk = d =>
            {
                if (d is FrameworkElement fe && fe.ToolTip is ToolTip tt && tt.Content is Border)
                {
                    tt.PlacementTarget = fe;
                    tt.IsOpen = i++ == n;
                }
                for (int c = 0; c < VisualTreeHelper.GetChildrenCount(d); c++) walk(VisualTreeHelper.GetChild(d, c));
            };
            if (_pageRoot != null) walk(_pageRoot);
        }

        /// <summary>Test aid: render the "Assemble panels" picture's whole loop as numbered PNG frames
        /// (frame00000.png…) into <paramref name="dir"/>, at <paramref name="fps"/> and <paramref name="scale"/>
        /// times its size, by holding its storyboard at each frame's time. Writes done.txt last.</summary>
        public void TestFrames(string dir, int fps, double scale, string demo = "assemble")
        {
            SettingsDemos.AssembleSeek = null;
            SettingsDemos.Frames.Remove(demo ?? "");
            if (demo == "thief" || demo == "tier7") { _panelsTab = 1; BuildPanels(); }      // Card previews
            else if (demo == "timewarp" || demo == "timewarpGift") BuildTimewarp();
            else if (demo == "odds") BuildOdds();
            else if (demo == "cardbar") BuildCardBar();
            else BuildPanels();
            // Card pictures load in the background: the previews wait longer before the first frame.
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(demo == "assemble" ? 1.5 : 4) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                try
                {
                    var seek = SettingsDemos.AssembleSeek; var view = SettingsDemos.AssembleView; double length = SettingsDemos.AssembleLength;
                    SettingsDemos.FrameHook hook;
                    if (demo != "assemble") { seek = null; view = null; if (SettingsDemos.Frames.TryGetValue(demo, out hook)) { seek = hook.Seek; view = hook.View; length = hook.Length; } }
                    if (seek == null || view == null) { System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "done.txt"), "no picture"); return; }
                    System.IO.Directory.CreateDirectory(dir);
                    int count = (int)Math.Round(length * fps);
                    int w = (int)Math.Ceiling(view.ActualWidth * scale), h = (int)Math.Ceiling(view.ActualHeight * scale);
                    for (int i = 0; i < count; i++)
                    {
                        seek(i / (double)fps);
                        view.UpdateLayout();
                        var shot = new DrawingVisual();
                        using (var dc = shot.RenderOpen())
                        {
                            dc.PushTransform(new ScaleTransform(scale, scale));
                            dc.DrawRectangle(new VisualBrush(view) { Stretch = Stretch.None }, null, new Rect(0, 0, view.ActualWidth, view.ActualHeight));
                        }
                        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                        bmp.Render(shot);
                        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                        using (var fs = System.IO.File.Create(System.IO.Path.Combine(dir, "frame" + i.ToString("00000") + ".png"))) png.Save(fs);
                    }
                    System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "done.txt"), count + " frames " + w + "x" + h);
                }
                catch (Exception ex) { try { System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "done.txt"), "failed: " + ex.Message); } catch { } }
            };
            timer.Start();
        }

        /// <summary>Test aid: as if typed into the search box.</summary>
        public void TestSearch(string term) { SearchBox(); _searchBox.Text = term ?? ""; if (_searchField.Parent == null) _currentPage?.Invoke(); }

        /// <summary>Test aid: open a page by name ("panels", "mmr", "boards", "gifts", "search", "app", "trinkets", "anomaly") and save all of it, the
        /// part below the window's edge too, as a PNG. "name@2.5" waits that many seconds first, so a
        /// looping picture is caught mid-pass.</summary>
        /// <summary>Test hook: apply a ready-made config by its name, as its Apply button does.</summary>
        public void TestReady(string name)
        {
            BuildConfig();
            foreach (var r in ReadyConfigs)
                if (string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)) ApplyReady(r);
        }

        public void TestSnap(string page, string path)
        {
            double wait = 0;
            int at = page.IndexOf('@');
            if (at > 0)
            {
                double.TryParse(page.Substring(at + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out wait);
                page = page.Substring(0, at);
            }
            // "<page> full": the whole window (side menu and all) instead of the page alone.
            // "<page> x2": drawn at twice the size (sharper pictures to cut from).
            double zoom = 1;
            if (page.EndsWith(" x2", StringComparison.Ordinal)) { zoom = 2; page = page.Substring(0, page.Length - 3).Trim(); }
            bool full = page.EndsWith(" full", StringComparison.Ordinal);
            if (full) page = page.Substring(0, page.Length - 5).Trim();
            if (page == "current") { } else if (page == "tools") BuildTools(); else if (page == "mmr") BuildMmr(); else if (page == "mmrduos") { BuildMmr(); _mmrPreview?.SetDuos(true); } else if (page == "boards") BuildBoards(); else if (page == "odds") BuildOdds(); else if (page == "search") BuildCardSearch();
            else if (page == "app") BuildUpdates(); else if (page == "gifts") BuildDarkGifts(); else if (page == "config") BuildConfig(); else if (page == "data") BuildMatchData();
            else if (page == "custom") BuildCustomization(); else if (page == "inkwheel") { _customTab = 0; BuildCustomization(); _openInkWheel?.Invoke(); } else if (page == "frames" || page == "typeicons" || page == "fills") { _customTab = CustomTabAt(page); BuildCustomization(); } else if (page == "session") BuildSession(); else if (page == "previews") { _panelsTab = 1; BuildPanels(); } else if (page == "huds") BuildHuds(); else if (page == "trinkets") BuildTrinkets(); else if (page == "anomaly") BuildAnomaly(); else if (page == "deity") BuildDeity(); else if (page == "timewarp") BuildTimewarp(); else if (page == "apm") BuildApm(); else if (page == "cardbar") BuildCardBar(); else if (page == "counters") BuildCounters(); else BuildPanels();
            Action shoot = null;
            // Never on "application idle": the window is not idle while a language or art loads, and the shot never came.
            if (wait <= 0) wait = 0.4;
            if (wait > 0)
            {
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(wait) };
                timer.Tick += (s, e) => { timer.Stop(); shoot(); };
                timer.Start();
            }
            else Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => shoot()));
            shoot = () =>
            {
                try
                {
                    var el = full ? _panel : (FrameworkElement)_pageRoot;
                    int w = (int)Math.Ceiling(el.ActualWidth), h = (int)Math.Ceiling(el.ActualHeight);
                    var shot = new DrawingVisual();
                    using (var dc = shot.RenderOpen())
                    {
                        dc.DrawRectangle(_panel.Background ?? Brushes.Black, null, new Rect(0, 0, w, h));
                        dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.None }, null, new Rect(0, 0, w, h));
                    }
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(w * zoom), (int)(h * zoom), 96 * zoom, 96 * zoom, PixelFormats.Pbgra32);
                    bmp.Render(shot);
                    var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using (var fs = System.IO.File.Create(path)) png.Save(fs);
                }
                catch (Exception e) { try { System.IO.File.WriteAllText(path + ".err", e.ToString()); } catch { } }
            };
        }

        private void OnSearchChanged()
        {
            string term = (_searchBox.Text ?? "").Trim().ToLowerInvariant();
            if (term == _term) return;
            bool cleared = term.Length == 0 && _term.Length > 0;
            _term = term;
            _searchTyping = true;
            try
            {
                if (cleared) { _currentPage?.Invoke(); return; }       // a fresh page: nothing dimmed
                EnsureIndex();
                FilterNav();
                // The open page has nothing to show for it: step to the first page that has.
                var hit = _navTabs.FirstOrDefault(t => Holds(t.Key));
                if (!Holds(_currentPage) && hit.Key != null) hit.Key();
                else MarkPage();
            }
            finally
            {
                _searchTyping = false;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    try { _searchBox.Focus(); _searchBox.CaretIndex = _searchBox.Text.Length; } catch { }
                }));
            }
        }

        private bool Holds(Action page)
        {
            if (_term.Length == 0) return true;
            string text;
            if (page == null || !_pageText.TryGetValue(page, out text)) return false;
            foreach (string word in _term.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (text.IndexOf(word, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        private static bool HoldsText(string text, string term)
        {
            foreach (string word in term.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (text.IndexOf(word, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        // Every page's text, read off the page itself.
        private void EnsureIndex()
        {
            if (_indexWeb == Strings.Web && _pageText.Count > 0) return;
            var open = _currentPage;
            _pageText.Clear();
            _indexing = true;
            try
            {
                foreach (var tab in _navTabs.ToList())
                {
                    if (tab.Key == (Action)BuildTools) { _pageText[tab.Key] = (Strings.T("settings.tools.title") + " bepinex").ToLowerInvariant(); continue; }     // the tab is "Mods" now; its old name still finds it
                    if (tab.Key == (Action)BuildPanels)
                    {
                        int keepPanels = _panelsTab;
                        _panelsText = new string[PanelsTabKeys.Length];
                        for (int i = 0; i < PanelsTabKeys.Length; i++)
                        {
                            try { _panelsTab = i; BuildPanels(); var part = new StringBuilder(); Collect(_pageRoot, part); _panelsText[i] = part.ToString().ToLowerInvariant(); }
                            catch { _panelsText[i] = ""; }
                        }
                        _panelsTab = keepPanels;
                        _pageText[tab.Key] = string.Join(" ", _panelsText);
                        continue;
                    }
                    if (tab.Key == (Action)BuildCustomization)
                    {
                        int keepCustom = _customTab;
                        _customText = new string[CustomTabKeys.Length];
                        for (int i = 0; i < CustomTabKeys.Length; i++)
                        {
                            try { _customTab = i; BuildCustomization(); var part = new StringBuilder(); Collect(_pageRoot, part); _customText[i] = part.ToString().ToLowerInvariant(); }
                            catch { _customText[i] = ""; }
                        }
                        _customTab = keepCustom;
                        _pageText[tab.Key] = string.Join(" ", _customText);
                        continue;
                    }
                    if (tab.Key == (Action)BuildHuds)
                    {
                        // A tab of sub-tabs: every sub-tab's text, each kept too, to open the one that holds the term.
                        int keep = _hudTab;
                        _hudText = new string[HudTabKeys.Length];
                        for (int i = 0; i < HudTabKeys.Length; i++)
                        {
                            try { _hudTab = i; BuildHuds(); var part = new StringBuilder(); Collect(_pageRoot, part); _hudText[i] = part.ToString().ToLowerInvariant(); }
                            catch { _hudText[i] = ""; }
                        }
                        _hudTab = keep;
                        _pageText[tab.Key] = string.Join(" ", _hudText);
                        continue;
                    }
                    try
                    {
                        tab.Key();
                        var sb = new StringBuilder();
                        Collect(_pageRoot, sb);
                        _pageText[tab.Key] = sb.ToString().ToLowerInvariant();
                    }
                    catch { _pageText[tab.Key] = ""; }
                }
                _indexWeb = Strings.Web;
            }
            finally
            {
                _indexing = false;
                _status.Text = "";
                open?.Invoke();           // the page that was open, built for real again
            }
        }

        private static void Collect(DependencyObject node, StringBuilder into)
        {
            if (node == null) return;
            var text = node as TextBlock;
            if (text != null)
            {
                // Names only: a setting's label and a page's title are drawn in the primary text colour;
                // descriptions, hints, group headings and the values on the switches are not, and a
                // search that read those found "turn" on pages with no turn setting at all.
                if (!ReferenceEquals(text.Foreground, UiKit.TextPrimary)) return;
                if (!string.IsNullOrEmpty(text.Text)) into.Append(text.Text).Append('\n');
                else foreach (var run in text.Inlines.OfType<Run>()) into.Append(run.Text).Append(' ');
                return;
            }
            foreach (object child in LogicalTreeHelper.GetChildren(node))
                Collect(child as DependencyObject, into);
        }

        private void FilterNav()
        {
            bool any = false;
            foreach (var tab in _navTabs)
            {
                bool show = Holds(tab.Key);
                any |= show;
                tab.Value.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_navNone != null) _navNone.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        }

        // On the open page: a row that holds the term stays lit, the others step back.
        private void MarkPage()
        {
            if (_term.Length == 0 || _pageRoot == null) return;
            _showSections?.Invoke();
            FrameworkElement first = null;
            for (int i = 0; i < _pageRoot.Children.Count; i++)
            {
                var child = _pageRoot.Children[i] as FrameworkElement;
                if (child == null || i == 0 || ReferenceEquals(child, _statusHost)) continue;     // the page's title and the notice line
                Mark(child, ref first);
            }
            try { first?.BringIntoView(); } catch { }
        }

        private void Mark(FrameworkElement el, ref FrameworkElement first)
        {
            var inner = RowsOf(el);
            if (inner != null)
            {
                foreach (var child in inner.Children.OfType<FrameworkElement>()) Mark(child, ref first);
                return;
            }
            var sb = new StringBuilder();
            Collect(el, sb);
            bool hit = sb.Length > 0 && HoldsText(sb.ToString().ToLowerInvariant(), _term);
            el.Opacity = hit ? 1 : 0.22;
            if (hit && first == null) first = el;
        }

        // A stack of rows (the page's body, or the frame a feature page wraps it in), as opposed to one row.
        private static StackPanel RowsOf(FrameworkElement el)
        {
            var stack = el as StackPanel;
            if (stack != null && stack.Orientation == Orientation.Vertical && stack.Children.Count > 1) return stack;
            var grid = el as Grid;
            if (grid != null && grid.Children.Count > 0)
            {
                stack = grid.Children[0] as StackPanel;
                if (stack != null && stack.Orientation == Orientation.Vertical && stack.Children.Count > 1) return stack;
            }
            return null;
        }
    }
}
