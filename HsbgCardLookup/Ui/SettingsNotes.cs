using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HsbgCardLookup.Data;
using HsbgCardLookup.Localization;
using Newtonsoft.Json;

namespace HsbgCardLookup.Ui
{
    // The patch notes on the App & updates page: what each version brought, one card per change with a
    // picture and a "Show me" button that opens the setting it is about. The notes ship with the toolkit
    // (data\patchnotes\notes.json + pictures); their words are catalog keys, so every language has them.
    public partial class SettingsWindow
    {
        private sealed class NotesFile
        {
            [JsonProperty("versions")] public List<NotesVersion> Versions { get; set; }
        }

        private sealed class NotesVersion
        {
            [JsonProperty("version")] public string Version { get; set; }
            [JsonProperty("releaseUrl")] public string ReleaseUrl { get; set; }
            [JsonProperty("entries")] public List<NotesEntry> Entries { get; set; }
        }

        private sealed class NotesEntry
        {
            [JsonProperty("id")] public string Id { get; set; }
            [JsonProperty("image")] public string Image { get; set; }
            [JsonProperty("images")] public List<string> Images { get; set; }
            /// <summary>Settings pictures drawn live in place of a picture file, so none is packed twice:
            /// "thief", "tier7", "session", "sessionBoard", "timewarp", "timewarpGift", "odds".</summary>
            [JsonProperty("demos")] public List<string> Demos { get; set; }
            [JsonProperty("page")] public string Page { get; set; }
            [JsonProperty("row")] public string Row { get; set; }
            [JsonProperty("text")] public string Text { get; set; }
            /// <summary>The picture (a demo) stands at the left, small, with the words beside it.</summary>
            [JsonProperty("side")] public bool Side { get; set; }
        }

        private static NotesFile _notes;
        private static bool _notesRead;

        private static NotesFile Notes()
        {
            if (_notesRead) return _notes;
            _notesRead = true;
            try
            {
                var path = CardStore.BundledDataPath(Path.Combine("patchnotes", "notes.json"));
                if (path != null) _notes = JsonConvert.DeserializeObject<NotesFile>(File.ReadAllText(path));
            }
            catch { _notes = null; }
            return _notes;
        }

        /// <summary>The newest version the notes describe (null without notes).</summary>
        private static string NewestNotes() => Notes()?.Versions?.FirstOrDefault()?.Version;

        /// <summary>Notes the player has not opened yet: the App &amp; updates tab says "New".</summary>
        private bool NotesUnseen()
        {
            var newest = NewestNotes();
            return newest != null && !string.Equals(_config.NotesSeen, newest, StringComparison.Ordinal);
        }

        private void MarkNotesSeen()
        {
            var newest = NewestNotes();
            if (newest == null || string.Equals(_config.NotesSeen, newest, StringComparison.Ordinal)) return;
            _config.NotesSeen = newest;
            try { _config.Save(); } catch { }
        }

        // "notes.v110.session.title" for version 1.1.0, entry "session".
        private static string NoteKey(NotesVersion v, NotesEntry e, string part) =>
            "notes.v" + new string((v.Version ?? "").Where(char.IsDigit).ToArray()) + "." + e.Id + "." + part;

        private FrameworkElement _firstNote;       // the newest version's first card, on the page now

        private void AddNotes(StackPanel stack)
        {
            var file = Notes();
            if (file?.Versions == null || file.Versions.Count == 0) return;
            // The newest version's cards are open; an older version is its heading alone until clicked, its cards (their
            // pictures are the page's slowest part) not made before then, unless a search goes through them.
            bool newest = true;
            _firstNote = null;
            foreach (var v in file.Versions)
            {
                if (v?.Entries == null) continue;
                var cards = new StackPanel { Visibility = newest ? Visibility.Visible : Visibility.Collapsed };
                Action fill = () =>
                {
                    if (cards.Children.Count > 0) return;
                    foreach (var e in v.Entries)
                        if (e != null && !string.IsNullOrEmpty(e.Id)) cards.Children.Add(NoteCard(v, e));
                };
                if (newest || _indexing || _term.Length > 0) fill();
                if (newest && cards.Children.Count > 0) _firstNote = (FrameworkElement)cards.Children[0];

                var head = new DockPanel { Margin = new Thickness(0, 4, 0, 8) };
                if (!string.IsNullOrEmpty(v.ReleaseUrl))
                {
                    var all = LinkText(Strings.T("settings.notes.allNotes"), v.ReleaseUrl);
                    DockPanel.SetDock(all, Dock.Right);
                    head.Children.Add(all);
                }
                // A chevron that points right while closed and down while open.
                var turn = new RotateTransform(newest ? 90 : 0);
                var arrow = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M0,0 L5,5 L0,10"), Stroke = UiKit.TextSecondary, StrokeThickness = 1.8,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                    Width = 10, Height = 10, Margin = new Thickness(2, 1, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                    RenderTransformOrigin = new Point(0.25, 0.5), RenderTransform = turn
                };
                var name = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left };
                name.Children.Add(arrow);
                name.Children.Add(new TextBlock
                {
                    Text = Strings.F("settings.notes.version", v.Version), Foreground = UiKit.TextPrimary,
                    FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center
                });
                name.MouseLeftButtonUp += (s, a) =>
                {
                    bool open = cards.Visibility != Visibility.Visible;
                    if (open) fill();
                    cards.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                    turn.Angle = open ? 90 : 0;
                };
                head.Children.Add(name);
                stack.Children.Add(head);
                stack.Children.Add(cards);
                newest = false;
            }
        }

        private static TextBlock LinkText(string text, string url)
        {
            var link = new TextBlock
            {
                Text = text + "  ↗", Foreground = UiKit.AccentBrush, FontSize = 13, Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
            link.MouseEnter += (s, a) => link.TextDecorations = TextDecorations.Underline;
            link.MouseLeave += (s, a) => link.TextDecorations = null;
            link.MouseLeftButtonUp += (s, a) => { try { System.Diagnostics.Process.Start(url); } catch { } };
            return link;
        }

        // One change as a card. "Show me" sits in the card's top-right corner. A wide picture takes the
        // card's whole width with the words under it; a tall one stands at the left with the words beside it.
        private UIElement NoteCard(NotesVersion v, NotesEntry e)
        {
            var pictures = new List<System.Windows.Media.Imaging.BitmapImage>();
            foreach (var name in (e.Images ?? new List<string>()).Concat(new[] { e.Image }))
            {
                if (string.IsNullOrEmpty(name)) continue;
                try
                {
                    var path = CardStore.BundledDataPath(Path.Combine("patchnotes", name));
                    if (path != null) pictures.Add(ImageCache.Load(path, 0));
                }
                catch { }
            }
            var bmp = pictures.FirstOrDefault();
            bool wide = bmp != null && bmp.PixelWidth >= 1.3 * bmp.PixelHeight;

            // The title, with "Show me" at its right.
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock
            {
                Text = Strings.T(NoteKey(v, e, "title")), Foreground = UiKit.TextPrimary, FontSize = 15, FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
            });
            var open = PageFor(e.Page);
            if (open != null)
            {
                var show = SmallButton(Strings.T("settings.notes.showMe"), () => GoToSetting(open, e.Row != null ? Strings.T(e.Row) : e.Text));
                show.VerticalAlignment = VerticalAlignment.Top;
                show.Margin = new Thickness(10, 0, 0, 0);
                Grid.SetColumn(show, 1);
                head.Children.Add(show);
            }
            var text = new TextBlock { Foreground = UiKit.TextSecondary, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
            // A setting's name between ** and ** stands out from the sentence it is in.
            string[] parts = Strings.T(NoteKey(v, e, "text")).Split(new[] { "**" }, StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0) continue;
                var run = new System.Windows.Documents.Run(parts[i]);
                if (i % 2 == 1 && parts.Length % 2 == 1) { run.Foreground = UiKit.TextPrimary; run.FontWeight = FontWeights.SemiBold; }
                text.Inlines.Add(run);
            }

            UIElement body;
            var beside = e.Side && bmp == null ? Demos(e).FirstOrDefault() : null;
            if (beside != null)
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.Children.Add(new Viewbox { Child = beside, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxWidth = 190, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 14, 0) });
                var col = new StackPanel();
                Grid.SetColumn(col, 1);
                col.Children.Add(head);
                col.Children.Add(text);
                grid.Children.Add(col);
                body = grid;
            }
            else if (bmp == null || wide)
            {
                var col = new StackPanel();
                col.Children.Add(head);
                foreach (var pic in pictures)
                {
                    // As wide as the card, but never blown up past half again its own size; several stack.
                    var img = new Image { Source = pic, Stretch = Stretch.Uniform, MaxWidth = pic.PixelWidth * 1.5, HorizontalAlignment = HorizontalAlignment.Left };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    col.Children.Add(new Border { Child = img, CornerRadius = new CornerRadius(6), ClipToBounds = true, Margin = new Thickness(0, ReferenceEquals(pic, bmp) ? 10 : 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left });
                }
                foreach (var demo in Demos(e))
                    col.Children.Add(new Viewbox { Child = demo, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) });
                col.Children.Add(text);
                body = col;
            }
            else
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var img = new Image { Source = bmp, Stretch = Stretch.Uniform, MaxWidth = 170, MaxHeight = 280, VerticalAlignment = VerticalAlignment.Top };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                grid.Children.Add(new Border { Child = img, CornerRadius = new CornerRadius(6), ClipToBounds = true, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top });
                var col = new StackPanel();
                Grid.SetColumn(col, 1);
                col.Children.Add(head);
                col.Children.Add(text);
                grid.Children.Add(col);
                body = grid;
            }

            return new Border
            {
                Child = body, Background = UiKit.Br(UiKit.RowBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 8)
            };
        }

        // The settings pages' own live pictures for a note (SettingsDemos), unknown names left out.
        private List<FrameworkElement> Demos(NotesEntry e)
        {
            var list = new List<FrameworkElement>();
            foreach (var name in e.Demos ?? new List<string>())
            {
                try
                {
                    FrameworkElement el = null; Action unused;
                    switch (name)
                    {
                        case "thief": el = SettingsDemos.ThiefPreview(_config, _store); break;
                        case "tier7": el = SettingsDemos.Tier7Preview(_config, _store); break;
                        case "session": el = SettingsDemos.Session(_config, _store, out unused, true); break;
                        case "sessionBoard": el = SettingsDemos.SessionBoard(_config, _store); break;
                        case "timewarp": el = SettingsDemos.TimewarpBox(_config, _store); break;
                        case "timewarpGift": el = SettingsDemos.TimewarpGift(_config, _store); break;
                        case "odds": el = SettingsDemos.FightOdds(_config); break;
                        case "counters131": el = NewCounters("beast", "ooze", "automaton"); break;
                        case "timewarpMarker": el = TimewarpMarkerAlone(); break;
                        case "cardbar": el = SettingsDemos.CardBar(_config, _store); break;
                        case "typeIcons": el = TypeIconLooks(); break;
                        case "fills": el = FillLooks(); break;
                        case "apm": el = ApmPanel.Preview(_config, out unused); el.Margin = new Thickness(14); break;
                        case "deity": el = SettingsDemos.DeityLoop(_store, 190); break;
                        case "textColours": el = TextColourLooks(); break;
                        case "sessionStill": case "sessionGraph":      // the graph shown whatever the player has
                        {
                            FrameworkElement row;
                            el = SettingsDemos.Stage(new Border { Padding = new Thickness(0, 12, 0, 12), HorizontalAlignment = HorizontalAlignment.Center, Child = SessionPanel.SampleBox(_config, _store, Dispatcher, 1, out row, name == "sessionGraph") });
                            break;
                        }
                        case "groupOutline": el = GroupOutline(); break;
                    }
                    if (el != null) list.Add(el);
                }
                catch { }
            }
            return list;
        }

        // The looks of the type icons, a line each.
        private static FrameworkElement TypeIconLooks()
        {
            var both = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
            foreach (string look in TribeIcons.Looks)
            {
                var line = IconLine(look, 29, 2);
                line.Margin = new Thickness(0, 0, 0, 8);
                both.Children.Add(line);
            }
            return both;
        }

        // Counters as a match draws them, side by side, each with its example number.
        private FrameworkElement NewCounters(params string[] ids)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 4, 0, 4) };
            foreach (string id in ids)
            {
                var kind = Game.MatchEffects.Kinds.FirstOrDefault(k => k.Id == id);
                if (kind == null) continue;
                var box = EffectsPanel.Preview(kind.IconCard, kind.Sample, _config.EffectRounding, _config.EffectTransparency, 1.15);
                box.Margin = new Thickness(0, 0, 10, 0);
                row.Children.Add(box);
            }
            return row;
        }

        // The Timewarp marker with its countdown switched off: the emblem alone.
        private FrameworkElement TimewarpMarkerAlone()
        {
            Game.TimewarpPool minor, major;
            Game.TimewarpWatcher.SamplePools(_store, out minor, out major);
            var marker = TimewarpPanel.SampleBox(new Config.PluginConfig { TimewarpCountdown = false }, Dispatcher, minor, major, 1, 4, false, false, 0, 1.0, 470);
            Plain(marker);
            return new Border { Child = marker, Padding = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Left };
        }

        // A picture's box without the chosen frame: the card is about the box, not about frames.
        private static void Plain(FrameworkElement host)
        {
            PanelFrame.SetDesign(host as Border ?? (host as Panel)?.Children.OfType<Border>().FirstOrDefault(), "None");
        }

        // A group being moved outside a match: the session box, and the outlines the dock draws for the
        // group's boxes that have nothing to show yet (PanelDock.Outlines' own look).
        private FrameworkElement GroupOutline()
        {
            Action unused;
            var session = SessionPanel.Preview(_config, _store, Dispatcher, out unused, true);
            session.HorizontalAlignment = HorizontalAlignment.Left;
            session.Margin = new Thickness(0);
            var spark = Color.FromRgb(0x7F, 0xE3, 0xFF);
            Func<double, FrameworkElement> outline = high => new System.Windows.Shapes.Rectangle
            {
                Height = high, Stroke = new SolidColorBrush(spark), StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 3 },
                Fill = new SolidColorBrush(Color.FromArgb(0x18, spark.R, spark.G, spark.B)), RadiusX = 7, RadiusY = 7
            };
            var all = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
            all.Children.Add(outline(84));
            all.Children.Add(session);
            all.Children.Add(outline(150));
            Plain(session);
            return new Border { Child = all, Padding = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Left };
        }

        /// <summary>Test aid: the n-th (0-based, all versions) entry's "Show me".</summary>
        public void TestNote(int n)
        {
            var all = (Notes()?.Versions ?? new List<NotesVersion>()).SelectMany(v => v.Entries ?? new List<NotesEntry>()).ToList();
            if (n < 0 || n >= all.Count) return;
            var e = all[n]; var open = PageFor(e.Page);
            if (open != null) GoToSetting(open, e.Row != null ? Strings.T(e.Row) : e.Text);
        }

        private Action PageFor(string page)
        {
            switch (page)
            {
                case "panels": return () => { _panelsTab = 0; BuildPanels(); };
                case "previews": return () => { _panelsTab = 1; BuildPanels(); };
                case "apm": return BuildApm;
                case "session": return BuildSession;
                case "stream": return BuildStreaming;
                case "huds": return BuildHuds;
                case "deity": return BuildDeity;
                case "counters": return BuildCounters;
                case "customization": return () => { _customTab = 0; BuildCustomization(); };
                case "frames": return () => { _customTab = CustomTabAt("frames"); BuildCustomization(); };
                case "typeicons": return () => { _customTab = CustomTabAt("typeicons"); BuildCustomization(); };
                case "fills": return () => { _customTab = CustomTabAt("fills"); BuildCustomization(); };
                case "mmr": return BuildMmr;
                case "boards": return BuildBoards;
                case "odds": return BuildOdds;
                case "gifts": return BuildDarkGifts;
                case "search": return BuildCardBar;
                case "trinkets": return BuildTrinkets;
                case "anomaly": return BuildAnomaly;
                case "timewarp": return BuildTimewarp;
                case "tools": return BuildTools;
                case "config": return BuildConfig;
                case "data": return BuildMatchData;
                case "app": return BuildUpdates;
                case "language": return BuildLanguage;
                default: return null;
            }
        }

        // Opens a page and points at one setting on it: scrolled into view, the rest of the page dimmed
        // for a moment, as a search for it would.
        private void GoToSetting(Action page, string label)
        {
            page();
            if (string.IsNullOrEmpty(label)) return;
            // After the page is laid out: its rows have their places then.
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
            {
                if (_pageRoot == null) return;
                var rows = new List<FrameworkElement>();
                for (int i = 1; i < _pageRoot.Children.Count; i++)
                {
                    var child = _pageRoot.Children[i] as FrameworkElement;
                    if (child != null && !ReferenceEquals(child, _statusHost)) Flatten(child, rows);
                }
                // The row with exactly this label; a paragraph that mentions it may stand above.
                var target = rows.FirstOrDefault(r => AllText(r).Split('\n').Any(line => string.Equals(line.Trim(), label.Trim(), StringComparison.OrdinalIgnoreCase)))
                    ?? rows.FirstOrDefault(r => AllText(r).IndexOf(label, StringComparison.OrdinalIgnoreCase) >= 0);
                if (target == null) return;
                var block = BlockOf(target);
                if (block != null && !block.Open) OpenBlock(block);
                FreePlace();
                foreach (var r in rows) r.Opacity = ReferenceEquals(r, target) ? 1 : 0.22;
                ScrollNearTop(target);
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.8) };
                timer.Tick += (s, a) => { timer.Stop(); foreach (var r in rows) r.Opacity = 1; };
                timer.Start();
            }));
        }

        // The page scrolled so the row stands a little below its top edge, not wherever "bring into view"
        // stops (the window's bottom edge, for a row further down).
        private static void ScrollNearTop(FrameworkElement row, double above = 48)
        {
            try
            {
                DependencyObject d = row;
                while (d != null && !(d is ScrollViewer)) d = VisualTreeHelper.GetParent(d);
                var sv = d as ScrollViewer;
                if (sv == null) { row.BringIntoView(); return; }
                double y = row.TransformToAncestor(sv).Transform(new Point(0, 0)).Y + sv.VerticalOffset;
                sv.ScrollToVerticalOffset(Math.Max(0, y - above));
            }
            catch { try { row.BringIntoView(); } catch { } }
        }

        private static void Flatten(FrameworkElement el, List<FrameworkElement> into)
        {
            if (ReferenceEquals(el.Tag, StripTag)) return;
            var block = el.Tag as SettingsBlock;
            if (block != null)      // its rows, then its name: a setting named as its block is found as the setting
            {
                foreach (var c in block.Rows.Children.OfType<FrameworkElement>()) Flatten(c, into);
                into.Add(block.Head);
                return;
            }
            var inner = (Panel)RowsOf(el) ?? el as System.Windows.Controls.Primitives.UniformGrid;     // a grid of tiles: each tile is a row of its own
            if (inner != null) { foreach (var c in inner.Children.OfType<FrameworkElement>()) Flatten(c, into); return; }
            into.Add(el);
        }

        // Every word a row shows, whatever its colour (a ready-made config's name is drawn in its own).
        private static string AllText(DependencyObject node)
        {
            var sb = new System.Text.StringBuilder();
            Action<DependencyObject> walk = null;
            walk = d =>
            {
                if (d is TextBlock t) { sb.Append(t.Text).Append('\n'); return; }
                foreach (object c in LogicalTreeHelper.GetChildren(d)) if (c is DependencyObject o) walk(o);
            };
            walk(node);
            return sb.ToString();
        }
    }
}
