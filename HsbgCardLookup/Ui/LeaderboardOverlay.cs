using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using HsbgCardLookup.Data;
using HsbgCardLookup.Host;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// Per-portrait MMR labels for the BG leaderboard, drawn inside the overlay canvas
    /// (<c>HostServices.Overlay?.Canvas</c>). Solo and duos layouts (<see cref="IsDuos"/> picks the slot
    /// arrays). Reference geometry adapted from HDT-BGMMRPlugin (MIT) — see NOTICE (repo root).
    /// </summary>
    public sealed class LeaderboardOverlay
    {
        public sealed class Row
        {
            public string Name;
            public string HeroName;     // hero card name — shown in place of Name under OpponentNameType "Heroes"
            public int Place;           // leaderboard place; in duos both teammates share one
            public int Rating;          // 0 = below the leaderboard cutoff (shown as BelowCutoff)
            public bool IsSelf;         // the player's own row
            public Row Copy() => (Row)MemberwiseClone();
            public bool RatingHidden;   // the stream layout keeps this rating from the viewers: a dash
            public bool RatingPending;  // leaderboard blob not loaded yet → show "…" instead of BelowCutoff
            public int Delta;
            public int TavernTier;      // 1..7; 0 = unknown (icon hidden)
            public string Tribe;        // the game's "most common minion type" for this player: a tribe
                                        // name, TribeTally.Mixed ("All") or TribeTally.None; null = no data
            public int TribeCount;      // the number the game shows with it ("4 Beasts"); 0 = none shown
            public bool IsDead;
            public bool IsLastOpponent;
            public bool IsCurrentOpponent;
        }

        /// <summary>What stands for the rating of a player the leaderboard (8000 and up) does not list.</summary>
        public const string BelowCutoff = "<8k";

        private const int MaxSlots = 8;

        // Reference geometry at a 1920×1080 game area, from HDT-BGMMRPlugin (see NOTICE).
        private const double RefW = 1920.0, RefH = 1080.0;
        private static readonly double[] RefSlotLeft = { 255.00, 252.14, 249.29, 246.43, 243.57, 240.71, 237.86, 235.00 };
        private static readonly double[] RefSlotTop = { 168.0, 260.0, 355.0, 445.0, 540.0, 633.0, 727.0, 822.0 };
        // Duos: each team is ONE 156px block holding two glued 78px player cells; a player's health
        // bar straddles the split between them. Values below = cellTop + 13 on the LOWER cell of each
        // team (odd indices) and cellTop + 9 on the UPPER one (even indices) — so after the layout's
        // bottom-anchoring (−RefLabelUp) the lower label lands 8px inside its cell's top and the
        // upper one 4px higher still. The pair is deliberately NOT symmetric (user direction): the
        // upper cell's top edge is the block's outer frame border, which is thicker than the internal
        // split below it, so an equal numeric inset reads as the top label sitting lower.
        //
        // Round 5 (2026-08-24) — block tops 162.6 / 356.1 / 549.6 / 743.1, TEAM PITCH 193.5.
        // Round 4 shipped pitch 195, which drifted the labels ~2px lower per team — barely visible on
        // team 1, ~7px onto the portrait by team 4. Method, and why it beats rounds 1-4:
        //   * The measurement no longer trusts ANY assumed coordinate. Our own 8 plates render at
        //     known ref positions and measured exactly 90px wide (= RefLabelW), which proves the
        //     capture is 1:1 with the 1080p reference AND solves the crop origin: ref_y = crop_y +
        //     118.6, consistent to 1px across all 8. The +30 offset that showed up on plates 0-1 is
        //     the current-opponent shift, an independent check that the fit is real.
        //   * Pitch was fitted BEFORE the offset (the rule rounds 1-3 broke), by matched-filtering
        //     three independent landmark families down the column — health bar, block top border,
        //     block bottom border — rather than eyeballing one edge. All three agree: 193.5 / 192.5 /
        //     195.0, mean 193.6. The health bar is the strongest signal (correlation 0.65-1.00) and
        //     gives 193.5 on its own.
        //   * Team 1 is EXCLUDED from the fit: it was the current opponent, whose tile the game draws
        //     enlarged, and it sits +2px off the line the other three define. Fitting it in would bake
        //     a transient distortion into the permanent geometry.
        // Health-bar residuals against the shipped numbers: +0.5 / -1.0 / +0.5 on teams 2-4.
        private static readonly double[] DuosRefSlotLeft = { 245.0, 245.0, 242.0, 242.0, 239.0, 239.0, 236.0, 236.0 };
        private static readonly double[] DuosRefSlotTop = { 171.6, 253.6, 365.1, 447.1, 558.6, 640.6, 752.1, 834.1 };
        // Label grew 5px UPWARD from the original 28px (bottom edge stays put on the portrait) to fit
        // a larger, readable font. Without names it's a single line, so it shrinks to RefLabelH1 —
        // still bottom-anchored, so the rating sits where it always did.
        private const double RefLabelW = 90.0, RefLabelH = 33.0, RefLabelUp = 5.0;
        private const double RefLabelH1 = 20.0;
        // …and then sits 10px higher still (user-tuned) — a lone rating line reads better a touch
        // above where the two-line label's bottom edge was.
        private const double RefNoNameLift = 10.0;
        private const double RefOpponentShift = 30.0;
        private const double RefTierH = 35.0;
        private const double RefPortraitMid = 38.0;   // slot top → the portrait's vertical centre
        // Minion-type icon: a round art directly UNDER the tier icon, with the game's count ("4" of
        // "4 Beasts") as a bold number to its right. Sized to LOOK the same as the tier icon: the
        // shield PNG fills a 35px box but its body measures ~29×32 on screen, and a disc fills its box
        // entirely — an equal 35px disc read clearly bigger (user screenshot 2026-09-05), a 24px one
        // clearly smaller. 30px ≈ the shield's visible width; centred under the shield's 33px box.
        // Fits the slot pitch (solo 92px, duos 78-82px: label −5 + tier 35 + type 30 = 60).
        // When it shows, the ⚔ marker (which used to sit under the tier) moves right of icon + count.
        private const double RefTribeH = 30.0;
        private const double RefTribeGap = 3.0;
        private const double RefTribeCountW = 16.0;   // room reserved for a one-digit count

        private readonly Border[] _labels = new Border[MaxSlots];
        private readonly TextBlock[] _names = new TextBlock[MaxSlots];
        private readonly TextBlock[] _ratings = new TextBlock[MaxSlots];
        private readonly TextBlock[] _arrows = new TextBlock[MaxSlots];
        private readonly Image[] _tiers = new Image[MaxSlots];
        private readonly Ellipse[] _tribes = new Ellipse[MaxSlots];   // round type icon (ImageBrush fill)
        private readonly TextBlock[] _tribeCounts = new TextBlock[MaxSlots];
        private readonly TextBlock[] _lastOpp = new TextBlock[MaxSlots];
        private readonly bool[] _shifted = new bool[MaxSlots];

        private bool _attached;
        private readonly Canvas _host;      // a canvas of our own (the settings demonstration); null = the overlay's
        private Canvas Host => _host ?? HostServices.Overlay?.Canvas;

        /// <summary>The player's own sizes for what is drawn by the portraits (config PortraitTextSize
        /// and PortraitIconSize, 0.70..1.35), on top of the game window's scale. Each part grows about
        /// its own anchor: the plate from its bottom edge, centred on the portrait; the tier and type
        /// icons about the middle of the pair, from the portrait's (or a wider plate's) right edge.</summary>
        public double PlateScale { get; set; } = 1;
        public double IconScale { get; set; } = 1;
        // The tier + type pair is 65 px tall at 1080p and duos cells are 78 px apart: past this the
        // icons of two teammates would run into each other.
        private const double DuosMaxIconScale = 1.2;
        private const double RefLabelRise = 8.0;      // how far a larger plate may rise above its usual top

        /// <summary>Per-part content switches (set from config before <see cref="SetStandings"/>).
        /// The label box renders only the enabled lines (and hides entirely when names, rating AND
        /// deltas are all off — e.g. the "tavern tiers only" setup); a single-line label shrinks to
        /// <see cref="RefLabelH1"/> and lifts <see cref="RefNoNameLift"/>.</summary>
        public bool ShowNames { get; set; }
        /// <summary>The name line carries the hero's name instead of the battletag.</summary>
        public bool HeroNames { get; set; }
        public bool ShowRating { get; set; } = true;
        public bool ShowDeltas { get; set; } = true;
        public bool ShowTiers { get; set; } = true;
        public bool ShowTribes { get; set; } = true;
        public bool ShowLastOpp { get; set; } = true;
        public bool DimDead { get; set; } = true;
        /// <summary>Duos layout: teamed slot geometry (rows arrive team-ordered from BgMmr).</summary>
        public bool IsDuos { get; set; }

        // A delta arrow only renders when that player actually moved today (and isn't dimmed), so
        // ShowDeltas being ON does NOT mean a second line exists: with the rating hidden and a lobby
        // full of players below the leaderboard cutoff, every delta is 0 and the reserved line stays
        // empty — the name then floats centred in a box sized for content that never arrives.
        // _anyDelta records whether the last fill actually put an arrow on screen, so the box is only
        // two lines tall when there really are two. Set from SetStandings, read here.
        private bool _anyDelta;

        private bool TwoLines => ShowNames && (ShowRating || _anyDelta);
        private bool BoxVisible => ShowNames || ShowRating || ShowDeltas;

        private static readonly Brush LabelBg = Frozen(Color.FromArgb(0xDC, 0x0A, 0x0D, 0x14));
        private static readonly Brush Muted = Frozen(Color.FromRgb(0x9A, 0xA3, 0xB4));
        private static readonly Brush Dead = Frozen(Color.FromRgb(0x91, 0x91, 0x91));
        private static readonly Brush Up = Frozen(Color.FromRgb(0x4A, 0xDE, 0x80));
        private static readonly Brush Down = Frozen(Color.FromRgb(0xF8, 0x71, 0x71));
        private static readonly Brush Swords = Frozen(Color.FromRgb(0xF5, 0xC4, 0x51));

        public LeaderboardOverlay(Canvas host = null)
        {
            _host = host;
            for (int i = 0; i < MaxSlots; i++)
            {
                var name = new TextBlock
                {
                    Foreground = Brushes.White, FontWeight = FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                    TextWrapping = TextWrapping.NoWrap
                };
                var rating = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                var arrow = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0) };
                var line2 = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                line2.Children.Add(rating); line2.Children.Add(arrow);
                var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                stack.Children.Add(name); stack.Children.Add(line2);
                var border = new Border
                {
                    Background = LabelBg,
                    Child = stack,
                    Visibility = Visibility.Collapsed,
                    IsHitTestVisible = false,
                    Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.75 }
                };
                var tier = new Image
                {
                    Stretch = Stretch.Uniform, IsHitTestVisible = false, Visibility = Visibility.Collapsed
                };
                RenderOptions.SetBitmapScalingMode(tier, BitmapScalingMode.HighQuality);
                var tribe = new Ellipse
                {
                    Stroke = TribeIcons.Ring, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
                    Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.8 }
                };
                var tribeCount = new TextBlock
                {
                    Foreground = Brushes.White, FontWeight = FontWeights.Bold,
                    IsHitTestVisible = false, Visibility = Visibility.Collapsed,
                    Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.9 }
                };
                var swords = new TextBlock
                {
                    Text = "⚔", Foreground = Swords, FontWeight = FontWeights.Bold,
                    IsHitTestVisible = false, Visibility = Visibility.Collapsed,
                    Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.9 }
                };
                _names[i] = name; _ratings[i] = rating; _arrows[i] = arrow;
                _labels[i] = border; _tiers[i] = tier; _tribes[i] = tribe; _tribeCounts[i] = tribeCount; _lastOpp[i] = swords;
            }
        }

        /// <summary>Add our elements to the overlay canvas. Canvas (UI) thread only.</summary>
        public void Attach()
        {
            if (_attached) return;
            var canvas = Host;
            if (canvas == null) return;
            for (int i = 0; i < MaxSlots; i++)
            {
                canvas.Children.Add(_labels[i]);
                canvas.Children.Add(_tiers[i]);
                canvas.Children.Add(_tribes[i]);
                canvas.Children.Add(_tribeCounts[i]);
                canvas.Children.Add(_lastOpp[i]);
            }
            canvas.SizeChanged += OnCanvasSizeChanged;
            _attached = true;
        }

        /// <summary>Remove our elements from the overlay canvas. Canvas (UI) thread only.</summary>
        public void Detach()
        {
            if (!_attached) return;
            _attached = false;
            try
            {
                var canvas = Host;
                if (canvas == null) return;
                canvas.SizeChanged -= OnCanvasSizeChanged;
                for (int i = 0; i < MaxSlots; i++)
                {
                    canvas.Children.Remove(_labels[i]);
                    canvas.Children.Remove(_tiers[i]);
                    canvas.Children.Remove(_tribes[i]);
                    canvas.Children.Remove(_tribeCounts[i]);
                    canvas.Children.Remove(_lastOpp[i]);
                }
            }
            catch { /* the overlay may already be going away */ }
        }

        private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e) => UpdateLayout();

        /// <summary>Fill + show labels for the current standings (row 0 = 1st place). Canvas thread.
        /// Empty/null hides everything.</summary>
        /// <summary>Faded while something is arranged (ArrangeSession): every part's opacity is multiplied by it.</summary>
        public double Fade = 1;

        public void SetStandings(IReadOnlyList<Row> rows)
        {
            if (!_attached) Attach();
            int n = rows?.Count ?? 0;
            // Recomputed over the whole fill, then used by TwoLines: one height for all 8 plates, so
            // the column can't go ragged just because a single player happens to have moved today.
            _anyDelta = false;
            for (int i = 0; i < MaxSlots; i++)
            {
                if (i >= n) { HideSlot(i); continue; }
                var r = rows[i];
                _shifted[i] = r.IsCurrentOpponent;

                bool dim = DimDead && r.IsDead;
                _names[i].Text = HeroNames ? (r.HeroName ?? "") : (r.Name ?? "");
                _names[i].Foreground = dim ? Dead : Brushes.White;
                _names[i].Visibility = ShowNames ? Visibility.Visible : Visibility.Collapsed;
                _ratings[i].Text = r.RatingHidden ? "—" : r.RatingPending ? "…" : (r.Rating > 0 ? r.Rating.ToString() : BelowCutoff);
                _ratings[i].Foreground = dim ? Dead : (!r.RatingPending && r.Rating > 0 ? UiKit.AccentBrush : Muted);
                _ratings[i].Visibility = ShowRating ? Visibility.Visible : Visibility.Collapsed;
                if (ShowDeltas && r.Delta != 0 && !dim)
                {
                    _arrows[i].Text = (r.Delta > 0 ? "▲" : "▼") + Math.Abs(r.Delta);
                    _arrows[i].Foreground = r.Delta > 0 ? Up : Down;
                    _arrows[i].Visibility = Visibility.Visible;
                    _anyDelta = true;
                }
                else _arrows[i].Visibility = Visibility.Collapsed;

                _labels[i].Opacity = (dim ? 0.65 : 1.0) * Fade;
                _labels[i].Visibility = BoxVisible ? Visibility.Visible : Visibility.Collapsed;

                if (ShowTiers && r.TavernTier >= 1 && r.TavernTier <= 7)
                {
                    var icon = TierIcon(r.TavernTier);
                    if (icon != null)
                    {
                        _tiers[i].Source = icon;
                        _tiers[i].Opacity = (dim ? 0.65 : 1.0) * Fade;
                        _tiers[i].Visibility = Visibility.Visible;
                    }
                    else _tiers[i].Visibility = Visibility.Collapsed;
                }
                else _tiers[i].Visibility = Visibility.Collapsed;

                var tribeIcon = ShowTribes ? TribeIcons.BrushFor(r.Tribe) : null;
                _tribes[i].Fill = tribeIcon;
                _tribes[i].Opacity = (dim ? 0.65 : 1.0) * Fade;
                _tribes[i].Visibility = tribeIcon != null ? Visibility.Visible : Visibility.Collapsed;
                bool showCount = tribeIcon != null && r.TribeCount > 0;
                _tribeCounts[i].Text = showCount ? r.TribeCount.ToString() : "";
                _tribeCounts[i].Foreground = dim ? Dead : Brushes.White;
                _tribeCounts[i].Visibility = showCount ? Visibility.Visible : Visibility.Collapsed;
                _tribeCounts[i].Opacity = Fade;

                _lastOpp[i].Visibility = ShowLastOpp && r.IsLastOpponent ? Visibility.Visible : Visibility.Collapsed;
                _lastOpp[i].Opacity = Fade;
            }
            UpdateLayout();
        }

        public void HideAll()
        {
            for (int i = 0; i < MaxSlots; i++) HideSlot(i);
        }

        private void HideSlot(int i)
        {
            _shifted[i] = false;
            _labels[i].Visibility = Visibility.Collapsed;
            _tiers[i].Visibility = Visibility.Collapsed;
            _tribes[i].Visibility = Visibility.Collapsed;
            _tribeCounts[i].Visibility = Visibility.Collapsed;
            _lastOpp[i].Visibility = Visibility.Collapsed;
        }

        private void UpdateLayout()
        {
            var canvas = Host;
            if (canvas == null) return;
            double cw = canvas.ActualWidth, ch = canvas.ActualHeight;
            if (cw <= 0 || ch <= 0) return;

            var board = BoardRect(cw, ch);
            double contentW = board.Width, contentH = board.Height;
            double contentLeft = board.X, contentTop = board.Y;
            double scale = Math.Max(0.60, Math.Min(contentH / RefH, 2.00));

            double refH = TwoLines ? RefLabelH : RefLabelH1;
            double lift = TwoLines ? 0.0 : RefNoNameLift;
            double ki = Math.Max(0.5, Math.Min(IconScale, 2.0));
            double ls = scale * Math.Max(0.5, Math.Min(PlateScale, 2.0));         // the plate and its text
            double si = scale * (IsDuos ? Math.Min(ki, DuosMaxIconScale) : ki);   // the icons and their numbers

            for (int i = 0; i < MaxSlots; i++)
            {
                var b = _labels[i];
                // Width stays fixed for every slot on purpose — a column of equal-width plates reads
                // better than one that ragged-edges itself to each battletag. Only the HEIGHT follows
                // the content (see TwoLines).
                b.Width = RefLabelW * ls;
                b.Height = refH * ls;
                b.CornerRadius = new CornerRadius(4.0 * ls);
                b.Padding = new Thickness(2.0 * ls, 0, 2.0 * ls, 0);
                _names[i].FontSize = 11.5 * ls;
                _ratings[i].FontSize = 11.5 * ls;
                _arrows[i].FontSize = 9.5 * ls;

                double refSlotLeft = IsDuos ? DuosRefSlotLeft[i] : RefSlotLeft[i];
                double refSlotTop = IsDuos ? DuosRefSlotTop[i] : RefSlotTop[i];
                double refLeft = refSlotLeft + (_shifted[i] ? RefOpponentShift : 0.0);
                // Where the plate sits at the player's size 1; a larger or smaller one keeps the same
                // bottom edge and the same middle.
                double left1 = contentLeft + (refLeft / RefW) * contentW;
                // Bottom-anchored: a shorter (name-less) label keeps the same bottom edge, then lifts.
                double top1 = contentTop + ((refSlotTop - RefLabelUp + (RefLabelH - refH) - lift) / RefH) * contentH;
                double left = left1 - RefLabelW * (ls - scale) * 0.5;
                double top = top1 - refH * (ls - scale);
                // ...but it rises no further than the gap to the portrait above (9 px at 1080p between
                // that portrait's frame and a two-line plate); the rest of a larger plate goes downwards.
                double highest = contentTop + ((refSlotTop - RefLabelUp - RefLabelRise) / RefH) * contentH;
                if (top < highest && top < top1) top = Math.Min(top1, highest);
                Canvas.SetLeft(b, left);
                Canvas.SetTop(b, top);

                var t = _tiers[i];
                t.Height = RefTierH * si;
                // Right of the portrait, and of the plate when that has grown wider than the portrait.
                double tierLeft = BoxVisible && ls > scale ? left + RefLabelW * ls : left1 + RefLabelW * scale;
                // With a plate the tier sits beside it. With none (tiers/types only) the pair is centred
                // on the portrait instead: measured 2026-11-19 at 1080p, portrait centres are slot top + 38.
                double tierTop1 = BoxVisible
                    ? top1 + (refH - RefTierH) * 0.5 * scale
                    : contentTop + ((refSlotTop + RefPortraitMid - (RefTierH + RefTribeH) * 0.5) / RefH) * contentH;
                // The pair grows about its own middle, so it stays level with its portrait.
                double tierTop = tierTop1 - (RefTierH + RefTribeH) * 0.5 * (si - scale);
                Canvas.SetLeft(t, tierLeft);
                Canvas.SetTop(t, tierTop);

                // Minion type: directly under the tier icon, sharing its left edge; its count sits
                // right of it, vertically centred on the icon.
                var m = _tribes[i];
                m.Width = m.Height = RefTribeH * si;
                m.StrokeThickness = 1.5 * si;
                double tribeTop = tierTop + RefTierH * si;
                // The shield's box is 33 wide (35 tall × the PNG's 96:102); centre the disc under it.
                double tribeLeft = tierLeft + (RefTierH * (96.0 / 102.0) - RefTribeH) * 0.5 * si;
                Canvas.SetLeft(m, tribeLeft);
                Canvas.SetTop(m, tribeTop);

                var c = _tribeCounts[i];
                c.FontSize = 16.0 * si;
                c.Height = RefTribeH * si;
                c.Padding = new Thickness(0, 4.0 * si, 0, 0);
                double countLeft = tribeLeft + (RefTribeH + RefTribeGap) * si;
                Canvas.SetLeft(c, countLeft);
                Canvas.SetTop(c, tribeTop);

                // ⚔ keeps its old spot under the tier unless the type icon is there — then it steps
                // right of the icon (and its count, when shown), so nothing overlaps.
                var s = _lastOpp[i];
                s.FontSize = 16.0 * si;
                bool tribeShown = m.Visibility == Visibility.Visible;
                bool countShown = c.Visibility == Visibility.Visible;
                double swordsLeft = !tribeShown ? tierLeft + 4.0 * si
                    : countShown ? countLeft + (RefTribeCountW + RefTribeGap) * si
                    : countLeft;
                Canvas.SetLeft(s, swordsLeft);
                Canvas.SetTop(s, tribeTop);
            }
        }

        /// <summary>Where the game draws the portrait of leaderboard slot <paramref name="slot"/> (solo), in
        /// canvas units; the next opponent's tile sits further right.</summary>
        public static Rect PortraitRect(Canvas canvas, int slot, bool nextOpponent)
        {
            if (canvas == null || slot < 0 || slot >= MaxSlots) return Rect.Empty;
            var board = BoardRect(canvas.ActualWidth, canvas.ActualHeight);
            double left = board.X + ((RefSlotLeft[slot] + (nextOpponent ? RefOpponentShift : 0.0)) / RefW) * board.Width;
            double top = board.Y + ((RefSlotTop[slot] + RefPortraitMid - 42.0) / RefH) * board.Height;
            return new Rect(left, top, RefLabelW / RefW * board.Width, 84.0 / RefH * board.Height);
        }

        /// <summary>Where the game draws its 1920x1080 board in a canvas of this size: the window's HEIGHT, centred.
        /// A wider window shows more at the sides; a narrower one (16:10, e.g. 2560x1600) cuts them. It is not
        /// letterboxed: a player's 2560x1600 frame had every portrait where this puts it (2026-12-06).</summary>
        internal static Rect BoardRect(double cw, double ch)
        {
            double w = ch * (RefW / RefH);
            return new Rect((cw - w) / 2.0, 0, w, ch);
        }

        private static ImageSource TierIcon(int tier)
        {
            try { return ImageCache.Load(CardStore.TierIconPath(tier), 64); }
            catch { return null; }
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    }
}
