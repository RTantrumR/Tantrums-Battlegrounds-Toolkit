using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HsbgCardLookup.Localization;

namespace HsbgCardLookup.Ui
{
    // The settings' tree: tab, sub-tab, block. A block is one feature: its name with its lamp and its on/off switch,
    // its other settings, its picture. With none open a page shows every block's name and picture. Opening one puts its settings over its picture
    // and folds the others to their names, each still in its place; clicking the open one's name folds it again.
    // The open block's picture stays in view while its switches scroll, so every change is seen as it is made.
    // Which block is open is kept per page as long as the window lives; the one a page names as its start is open from the
    // first. A page's only block has nothing to make room for or to stand apart from: always open, no arrow, no box. How one state turns into the other: SettingsFold.cs.
    // A block is a feature with a switch of its own, or a tool of its own. What only tunes a feature goes into its block, and a
    // page that is one feature has no blocks at all.
    public partial class SettingsWindow
    {
        private sealed class SettingsBlock
        {
            public string Id, Name, Fresh;          // Fresh: what it is called among the new settings, null = not new
            public Border Root, Head, Shelf;        // Shelf: what the picture stands on
            public StackPanel Rows;
            public FoldBox RowsBox, ShelfBox;       // how much of each shows
            public Border Switch;                   // its on/off in the name's line, null = nothing to switch
            public TextBlock Title;
            public System.Windows.Shapes.Path Arrow;
            public readonly TranslateTransform Lift = new TranslateTransform();
            public readonly RotateTransform Turn = new RotateTransform();
            public bool Open, Start;
            public double RowsFrom, ShelfFrom, TurnFrom, LiftFrom, FadeFrom;        // where a fold under way began
        }

        private const double BlockPad = 9;
        private const double RowsKept = 76;         // two switches: what a pinned picture always leaves in view
        private static readonly Brush BlockBg = UiKit.Br(Color.FromRgb(0x15, 0x1B, 0x27));

        private readonly List<SettingsBlock> _blocks = new List<SettingsBlock>();     // the page's, in order
        private readonly Dictionary<string, string> _openBlocks = new Dictionary<string, string>();      // by page; "" = the player folded them all

        /// <summary>A block at the end of the page; its switches go into what this returns.
        /// <paramref name="live"/>: the picture is dimmed while it says false (the feature is off).
        /// <paramref name="lamp"/>: a lamp by the name, lit while it says true.
        /// <paramref name="flip"/>: sets what the lamp shows: an on/off switch beside it, there open or not.
        /// <paramref name="start"/>: open until the player opens or folds one.
        /// <paramref name="small"/>: a picture small enough for the name's own line, in view always.
        /// <paramref name="fresh"/>: its id among the new settings (IsNew): marked "New" until opened.
        /// <paramref name="panel"/>: the panel its switch shows (PanelScreens): a streamer picks there who sees it.</summary>
        private StackPanel AddBlock(StackPanel page, string id, string name, UIElement picture, Func<bool> live = null,
            Func<bool> lamp = null, Action<bool> flip = null, bool start = false, UIElement small = null, string fresh = null, string panel = null)
        {
            _screensOf = panel ?? _pageScreensOf;
            live = PanelScreens.Live(_config, _screensOf, live);
            var b = new SettingsBlock { Id = id, Name = name, Rows = new StackPanel(), Start = start, Fresh = fresh };
            b.Title = new TextBlock
            {
                Text = name, Foreground = UiKit.TextPrimary, FontSize = 15.5, FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
            };
            UiFont.Head(b.Title);
            b.Arrow = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M0 0 L5 5 L0 10"), Stroke = UiKit.TextSecondary, StrokeThickness = 1.8,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = b.Turn
            };
            var line = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(b.Arrow, Dock.Right);
            line.Children.Add(b.Arrow);
            if (flip != null)
            {
                b.Switch = panel == null ? TogglePill(lamp(), flip, width: 74, get: lamp) : ScreensPill(panel, lamp, flip);
                b.Switch.VerticalAlignment = VerticalAlignment.Center;
                b.Switch.Margin = new Thickness(8, -4, 2, -4);
                DockPanel.SetDock(b.Switch, Dock.Right);
                line.Children.Add(b.Switch);
            }
            if (lamp != null)
            {
                if (panel != null) lamp = SeenBy(panel, lamp);
                // The side menu's lamp, as there taller than the line.
                bool lit = lamp();
                var seat = new Border { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, -5, 0, -5), Child = Diode.Create(lit) };
                DockPanel.SetDock(seat, Dock.Right);
                line.Children.Add(seat);
                _modeRefresh.Add(() => { bool now = lamp(); if (now != lit) { lit = now; seat.Child = Diode.Create(lit); } });
            }
            if (fresh != null)
            {
                var pill = NewPill(() => IsNew(fresh));
                DockPanel.SetDock(pill, Dock.Right);
                line.Children.Add(pill);
            }
            if (small != null) { DockPanel.SetDock(small, Dock.Left); line.Children.Add(small); }
            line.Children.Add(b.Title);
            b.Head = new Border { Child = line, Padding = new Thickness(BlockPad, 9, BlockPad, 9), Background = Brushes.Transparent, Cursor = Cursors.Hand };

            b.Rows.Margin = new Thickness(BlockPad, 0, BlockPad, 0);
            b.Shelf = new Border
            {
                Child = picture, Background = BlockBg, Padding = new Thickness(BlockPad, 8, BlockPad, 0),
                BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Brushes.Transparent,
                CornerRadius = new CornerRadius(0, 0, 9, 9)
            };
            b.RowsBox = new FoldBox { Child = b.Rows };
            b.ShelfBox = new FoldBox { Child = b.Shelf, RenderTransform = b.Lift };
            var all = new StackPanel();
            all.Children.Add(b.Head); all.Children.Add(b.RowsBox); all.Children.Add(b.ShelfBox);
            b.Root = new Border
            {
                Child = all, Tag = b, Background = BlockBg, BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Margin = new Thickness(-BlockPad - 1, 0, -BlockPad - 1, 8)
            };
            b.Root.MouseEnter += (s, e) => { if (!b.Open) b.Root.BorderBrush = UiKit.AccentBrush; };
            b.Root.MouseLeave += (s, e) => b.Root.BorderBrush = UiKit.StrokeBrush;
            // Folded, the whole block opens it, picture included; open, only its name folds it.
            b.Head.MouseLeftButtonUp += (s, e) => { e.Handled = true; if (_blocks.Count > 1) OpenBlock(b.Open ? null : b, true); };
            b.Root.MouseLeftButtonUp += (s, e) => { if (!b.Open) { e.Handled = true; OpenBlock(b, true); } };

            if (live != null && picture != null)
            {
                Action dim = () => picture.Opacity = live() ? 1 : 0.42;
                dim();
                _modeRefresh.Add(dim);
            }
            // A picture is laid out only while it shows: drawn again once it does.
            b.Shelf.IsVisibleChanged += (s, e) => { if (b.Shelf.IsVisible) RepaintSoon(); };
            string open;
            b.Open = _openBlocks.TryGetValue(PageName(), out open) && open == id;
            _blocks.Add(b);
            page.Children.Add(b.Root);
            PaintBlocks();
            return b.Rows;
        }

        private bool _repaintWaits;
        private void RepaintSoon()
        {
            if (_repaintWaits) return;
            _repaintWaits = true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(RepaintWaiting));
        }

        private void RepaintWaiting()
        {
            if (!_repaintWaits) return;
            _repaintWaits = false;
            foreach (var r in _modeRefresh.ToList()) { try { r(); } catch { } }
            try { _pageRefresh?.Invoke(); } catch { }
        }

        // The page is whole: its only block is open for good, and with nothing opened or folded on it yet its start block opens.
        private void OpenStart()
        {
            if (_blocks.Count == 1)
            {
                var only = _blocks[0];
                only.Open = true;
                only.Arrow.Visibility = Visibility.Collapsed;
                PaintBlocks();
                only.Head.Cursor = Cursors.Arrow;
                only.Root.Background = Brushes.Transparent;
                only.Root.BorderThickness = new Thickness(0);
                only.Root.Margin = new Thickness(-BlockPad, 0, -BlockPad, 8);
                only.Shelf.Background = _panel.Background;      // the settings scroll under a pinned picture
            }
            else if (!_openBlocks.ContainsKey(PageName()))
            {
                var start = _blocks.FirstOrDefault(b => b.Start);
                if (start != null) { start.Open = true; PaintBlocks(); }
            }
            SeeOpen();
        }

        private void OpenBlock(string id) => OpenBlock(_blocks.FirstOrDefault(b => b.Id == id));

        /// <summary>Open one block of the page (null = none) and fold the others, <paramref name="smooth"/>ly or at once.</summary>
        private void OpenBlock(SettingsBlock open, bool smooth = false)
        {
            if (_blocks.Count == 1) open = _blocks[0];
            EndKeyCapture();        // a key asked for in a block that folds
            smooth = smooth && CanFold();
            if (smooth) KeepFold(); else EndFold();
            var was = _blocks.FirstOrDefault(b => b.Open);
            foreach (var b in _blocks) b.Open = ReferenceEquals(b, open);
            _openBlocks[PageName()] = open?.Id ?? "";
            var seen = open ?? was;
            bool inPage = _pageScroll != null && seen != null && _pageScroll.IsAncestorOf(seen.Root);
            double before = inPage ? TopOf(seen.Root) : 0;
            if (smooth) SetSpare(0);
            PaintBlocks(smooth && inPage);
            SeeOpen();
            if (!inPage) return;
            // The blocks above it changed height: its name back in view, at the top when it does not fit below.
            _pageScroll.UpdateLayout();
            double y = TopOf(seen.Root);
            if (y < 0 || y + seen.Root.ActualHeight > _pageScroll.ViewportHeight)
            {
                FreePlace();
                _pageScroll.ScrollToVerticalOffset(Math.Max(0, _pageScroll.VerticalOffset + y - 8));
                _pageScroll.UpdateLayout();
            }
            PinPicture();
            if (smooth) StartFold(seen, before);
        }

        // How far under the page window's top edge an element stands.
        private double TopOf(FrameworkElement el) => el.TransformToAncestor(_pageScroll).Transform(new Point()).Y;

        // The picture shows: of the open block, and of all with none open.
        private bool ShelfShows(SettingsBlock b) => b.Shelf.Child != null && (b.Open || !_blocks.Any(x => x.Open));

        // The blocks as they stand with nothing on the move. About to fold: what goes stays laid out, at no height.
        private void PaintBlocks(bool folding = false)
        {
            bool none = !_blocks.Any(b => b.Open);
            foreach (var b in _blocks)
            {
                bool shelf = ShelfShows(b);
                b.RowsBox.Part = b.Open ? 1 : 0;
                b.ShelfBox.Part = shelf ? 1 : 0;
                b.Rows.Opacity = b.Shelf.Opacity = 1;
                b.Rows.Visibility = b.Open || folding && b.RowsFrom > 0 ? Visibility.Visible : Visibility.Collapsed;
                b.Shelf.Visibility = shelf || folding && b.ShelfFrom > 0 ? Visibility.Visible : Visibility.Collapsed;
                b.Shelf.IsHitTestVisible = b.Open;
                b.Root.Cursor = b.Open ? Cursors.Arrow : Cursors.Hand;
                b.Title.Opacity = b.Open || none ? 1 : 0.8;
                b.Arrow.Stroke = b.Open ? UiKit.AccentBrush : UiKit.TextSecondary;
                b.Turn.Angle = b.Open ? 90 : 0;
                if (!b.Open) { b.Lift.Y = 0; b.Shelf.BorderBrush = Brushes.Transparent; }
            }
        }

        // The open block's picture held at the window's bottom edge while its own place is still below it.
        private void PinPicture()
        {
            var b = _blocks.FirstOrDefault(x => x.Open);
            if (b == null || b.Shelf.Child == null || _pageScroll == null || !_pageScroll.IsAncestorOf(b.Rows)) return;
            double rows = b.RowsBox.ActualHeight;
            double top = TopOf(b.RowsBox);
            double under = top + rows + b.ShelfBox.ActualHeight - _pageScroll.ViewportHeight;
            double lift = Math.Max(0, Math.Min(under, rows - Math.Min(rows, RowsKept)));
            b.Lift.Y = -lift;
            b.Shelf.BorderBrush = lift > 0 ? UiKit.StrokeBrush : Brushes.Transparent;
        }

        // The block an element of the page belongs to, null outside any.
        private SettingsBlock BlockOf(FrameworkElement el) =>
            _blocks.FirstOrDefault(b => ReferenceEquals(b.Head, el) || b.Rows.IsAncestorOf(el));

        // A paragraph over or under a block's switches.
        private static TextBlock Words(string key, bool foot = false) => new TextBlock
        {
            Text = Strings.T(key), Foreground = UiKit.TextHint, FontSize = foot ? SubSize : DescSize,
            Margin = foot ? new Thickness(0, 8, 0, 6) : new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap
        };

        // A tall picture at the right of the settings it shows, never over them: returns the column at its left, theirs.
        // The search and "Show me" read that column's rows (RowsOf takes a grid's first child).
        private const double BesideW = 212;
        private static StackPanel Beside(StackPanel rows, UIElement picture)
        {
            var left = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            var both = new Grid();
            both.ColumnDefinitions.Add(new ColumnDefinition());
            both.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(BesideW) });
            both.Children.Add(left);
            if (picture is FrameworkElement at) { at.VerticalAlignment = VerticalAlignment.Top; Grid.SetColumn(at, 1); both.Children.Add(at); }
            rows.Children.Add(both);
            return left;
        }

        // A switch in that column: under its label where the language's Off and On ("Desactivado") would leave the label no room.
        private static UIElement Narrow(UIElement toggleRow)
        {
            var pill = (FrameworkElement)((DockPanel)toggleRow).Children[0];
            if (pill.Width <= 125) return toggleRow;
            DockPanel.SetDock(pill, Dock.Bottom);
            pill.HorizontalAlignment = HorizontalAlignment.Right;
            pill.Margin = new Thickness(0, 3, 0, 4);
            return toggleRow;
        }

        // A heading among one feature's settings, found by the search as their names are.
        private static TextBlock Section(string key, bool first = false)
        {
            var head = GroupHeader(Strings.T(key), first);
            head.Foreground = UiKit.TextPrimary;
            return head;
        }

        // ── "New" marks ───────────────────────────────────────────────────────────────────────

        private readonly List<Action> _newMarks = new List<Action>();       // each pill on screen: shown or gone by what is still new

        // The patch notes, or a setting an update added (PluginConfig.NewTabs), that the player has not opened yet.
        private bool IsNew(string id) => id == "notes" ? NotesUnseen() : TabNew(id);

        // A small gold pill, there while something is new.
        private Border NewPill(Func<bool> isNew)
        {
            var pill = new Border
            {
                Background = UiKit.AccentBrush, CornerRadius = new CornerRadius(7), Padding = new Thickness(6, 1, 6, 1),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0),
                Child = new TextBlock { Text = Strings.T("settings.notes.new"), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = UiKit.Br(Color.FromRgb(0x14, 0x18, 0x22)) }
            };
            Action show = () => pill.Visibility = isNew() ? Visibility.Visible : Visibility.Collapsed;
            show();
            _newMarks.Add(show);
            return pill;
        }

        // What each of a page's sub-tabs (or the page itself) has among the new settings; null = nothing.
        private string[] NewIds(Action page) =>
            page == (Action)BuildPanels ? new[] { null, null, "odds", "timewarp", "apm" } : page == (Action)BuildCardSearch ? new[] { "cardbar", null }
            : page == (Action)BuildHuds ? new[] { null, null, null, "deity" } : page == (Action)BuildCustomization ? new[] { "paneltext", "frames", "fills", "typeicons" }
            : page == (Action)BuildUpdates ? new[] { "notes" } : page == (Action)BuildStreaming ? new[] { "stream" } : new string[0];

        private bool HasNew(Action page) => NewIds(page).Any(id => id != null && IsNew(id));

        // The open block is no longer new. A search that opened it says nothing about the player having seen it.
        private void SeeOpen()
        {
            string id = _blocks.FirstOrDefault(b => b.Open)?.Fresh;
            if (_indexing || _term.Length > 0 || id == null || !IsNew(id)) return;
            if (id == "notes") MarkNotesSeen(); else MarkTabSeen(id);
            foreach (var show in _newMarks) show();
        }

        // ── Sub-tabs ──────────────────────────────────────────────────────────────────────────

        private static readonly object StripTag = new object();      // marks a page's sub-tab strip: not one of its rows
        private readonly Dictionary<Action, string[]> _tabText = new Dictionary<Action, string[]>();       // each sub-tab's searchable text (EnsureIndex)

        private string[] SubTabKeys(Action page) =>
            page == (Action)BuildPanels ? PanelsTabKeys : page == (Action)BuildCardSearch ? SearchTabKeys
            : page == (Action)BuildHuds ? HudTabKeys : page == (Action)BuildCustomization ? CustomTabKeys : null;

        private int SubTab(Action page) =>
            page == (Action)BuildPanels ? _panelsTab : page == (Action)BuildCardSearch ? _searchTab
            : page == (Action)BuildHuds ? _hudTab : page == (Action)BuildCustomization ? _customTab : 0;

        private void SetSubTab(Action page, int i)
        {
            if (page == (Action)BuildPanels) _panelsTab = i;
            else if (page == (Action)BuildCardSearch) _searchTab = i;
            else if (page == (Action)BuildHuds) _hudTab = i;
            else if (page == (Action)BuildCustomization) _customTab = i;
        }

        // A search term the open sub-tab lacks: the first one that has it opens instead.
        private void JumpToHit()
        {
            string[] texts;
            if (_indexing || _term.Length == 0 || !_tabText.TryGetValue(_currentPage, out texts) || HoldsText(texts[SubTab(_currentPage)], _term)) return;
            int i = Array.FindIndex(texts, t => HoldsText(t, _term));
            if (i >= 0) SetSubTab(_currentPage, i);
        }

        private UIElement Strip()
        {
            var page = _currentPage;
            var ids = NewIds(page);
            return SubTabStrip(SubTabKeys(page).Select(k => Strings.T(k)).ToArray(), SubTab(page), i => { SetSubTab(page, i); page(); },
                i => i < ids.Length && ids[i] != null ? NewPill(() => IsNew(ids[i])) : null);
        }
    }
}
