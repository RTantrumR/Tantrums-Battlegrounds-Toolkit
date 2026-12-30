using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using HsbgCardLookup.Config;
using HsbgCardLookup.Data;
using HsbgCardLookup.Game;
using HsbgCardLookup.Localization;
using HsbgCardLookup.Search;

namespace HsbgCardLookup.Ui
{
    /// <summary>What the stream layout has to show at a moment.</summary>
    public sealed class StreamScene
    {
        public bool InMatch, Duos;
        public int Turn;
        public List<string> Tribes = new List<string>();
        public IReadOnlyList<LeaderboardOverlay.Row> Rows;
        public SessionView Session;
        public FightOdds.Result Odds;               // while a fight is on
        public List<BgCard> Trinkets = new List<BgCard>();
        public BgCard Anomaly;
        public double[] Apm;                        // now, this turn, the match, the highest (ApmPanel's order)
        public List<KeyValuePair<int, MatchEffect>> Counters = new List<KeyValuePair<int, MatchEffect>>();      // by their places (EffectsPanel.Now)
        internal TimewarpView Timewarp;
        public BgCard Deity;                        // in the shop, while the game shows its coin
        public int DeityPlace;                      // the coin's place among the things on the portrait
        public OpponentBoard Board;                 // the next opponent's last board, in the shop
        public string BoardHero;
        public PlayerHistory BoardHistory;
        public string Gifts;                        // names what the Dark Gift list shows; null = there is none
        internal Action<DarkGiftPanel> GiftsInto;
        internal bool IsSample;

        /// <summary>An example with every panel filled: the settings' picture and the dev shot.</summary>
        public static StreamScene Sample(CardStore store, PluginConfig config)
        {
            var rows = MmrSidePanel.SampleRows();
            rows[3].IsSelf = true;
            rows[3].Name = rows[3].HeroName = Strings.T("settings.stream.you");
            TimewarpPool minor, major;
            TimewarpWatcher.SamplePools(store, out minor, out major);
            var deity = DemoCards.Deity(store, 132532);
            if (deity == null) store.ById.TryGetValue(132532, out deity);
            var gifts = new DarkGiftWatcher(store, config, Dispatcher.CurrentDispatcher, null, preview: true);
            return new StreamScene
            {
                IsSample = true, Apm = ApmPanel.SampleNumbers, Deity = deity,
                Counters = EffectsPanel.Examples(config),
                Timewarp = new TimewarpView { Minor = minor, Major = major, MinorLeft = 3, MajorLeft = 6, Sig = "sample" },
                Gifts = "sample", GiftsInto = p => gifts.RenderInto(p, 9, "Beast", false, config.DarkGiftMode),
                InMatch = true, Turn = 7, Rows = rows, Tribes = new List<string> { "Beast", "Dragon", "Mech", "Murloc", "Undead" },
                Session = SessionPanel.Sample(store), Odds = FightOddsBox.Sample(), Anomaly = BgHud.SampleAnomaly(store),
                Trinkets = new[] { BgHud.SampleTrinket(store, false), BgHud.SampleTrinket(store, true) }.Where(c => c != null).ToList(),
            };
        }
    }

    /// <summary>
    /// The viewers' panels on canvases the size of the game, one a layer (the strip's three share theirs, so that joined
    /// boxes wear one frame, as assembled ones do in the game): the toolkit's real boxes (their look, frame,
    /// fill and font as the player has them) where the player has them (<see cref="PanelPlaces"/>). Passive, like the
    /// settings' previews: no overlay canvas, no hit testing, no gestures, nothing written to the config. The stream
    /// (<see cref="StreamView"/>) turns each canvas into a picture; the settings page stacks them over a match.
    /// </summary>
    internal sealed class StreamBoard
    {
        internal const double TribesScale = 0.988, SessionScale = 0.988, TurnScale = 1.458, TimewarpScale = 0.954, CounterScale = 1.083, SidebarWidth = 281, CardWidth = 170;   // the boxes' own first sizes on a 1080-high game
        internal const double CardAspect = 663.0 / 512.0;
        private const double TimewarpList = 1000;   // the Timewarp list whole, at scale 1: viewers can't scroll it
        private const double CardGap = 10;

        private sealed class Seat
        {
            public Canvas Canvas;
            public string Shown;                    // what it was last built from; null = not built
            public FrameworkElement Box;            // the panel, for those that are one element
            public MmrSidePanel Sidebar;
            public LeaderboardOverlay Portraits;
            public Point? At;                       // a panel of several places: where all of them together begin
        }

        private readonly PluginConfig _config;
        private readonly CardStore _store;
        private readonly Dispatcher _ui;
        private readonly Dictionary<string, Seat> _seats = new Dictionary<string, Seat>(StringComparer.Ordinal);

        public double Width { get; private set; }
        public double Height { get; private set; }

        /// <summary>A panel the viewers get as a picture of the player's own (StreamView.Mirrored), and where that one stands.</summary>
        public Func<string, bool> Mirrored;
        public Func<string, Rect> MirroredAt;
        /// <summary>Draws the player's own screen instead, for the settings' picture of the two.</summary>
        public bool ForPlayer;
        // Before streamer mode is first switched on the viewers' screen is what it will start as: the player's.
        public bool On(string id) => ForPlayer || string.IsNullOrEmpty(_config.StreamPanels) ? PanelScreens.Mine(_config, id) : PanelScreens.OnStream(_config, id);
        private bool HideRating => !ForPlayer && _config.StreamHideRating;
        public string[] Ids => PanelScreens.Ids;
        // Of the opponents' numbers each place shows what the player put there, and nothing when that is nothing.
        private bool Draws(string id) => On(id) && Mirrored?.Invoke(id) != true
            && (id != "sidebar" || _config.PanelInUse) && (id != "portraits" || _config.PortraitsHaveParts);

        public StreamBoard(PluginConfig config, CardStore store, Dispatcher ui, double width = 1920, double height = 1080)
        {
            _config = config; _store = store; _ui = ui; Width = width; Height = height;
            foreach (string layer in Layers) _canvases[layer] = new Canvas { Width = width, Height = height, IsHitTestVisible = false };
            foreach (string id in Ids) _seats[id] = new Seat { Canvas = _canvases[LayerOf(id)] };
        }

        /// <summary>What is drawn as one picture, from the bottom up: a panel by its id, or the strip.</summary>
        public static readonly string[] Layers = { "portraits", "deity", "strip", "odds", "trinkets", "anomaly", "turn", "timewarp", "apm", "counters", "cards", "boards", "gifts" };
        public static string LayerOf(string id) => Array.IndexOf(PanelPlaces.Strip, id) >= 0 ? "strip" : id;
        private readonly Dictionary<string, Canvas> _canvases = new Dictionary<string, Canvas>(StringComparer.Ordinal);
        public Canvas CanvasOf(string layer) => _canvases[layer];

        /// <summary>The panels' names as the settings already call them.</summary>
        public static string NameOf(string id)
        {
            switch (id)
            {
                case "portraits": return Strings.T("settings.mmr.portraitsHeader");
                case "tribes": return Strings.T("settings.panels.typesHeader");
                case "sidebar": return Strings.T("settings.mmr.locPanel");
                case "session": return Strings.T("settings.session.label");
                case "odds": return Strings.T("settings.odds.label");
                case "trinkets": return Strings.T("settings.trinkets.title");
                case "anomaly": return Strings.T("settings.anomaly.title");
                case "deity": return Strings.T("settings.deity.title");
                case "boards": return Strings.T("settings.boards.label");
                case "timewarp": return Strings.T("settings.timewarp.title");
                case "apm": return Strings.T("apm.now");
                case "counters": return Strings.T("settings.counters.title");
                case "gifts": return Strings.T("settings.darkGifts.title");
                case "cards": return Strings.T("settings.cardBar.title");
                default: return Strings.T("settings.general.turnCounter");
            }
        }

        private PanelPlaces.Spot PlaceOf(string id) => PanelPlaces.Of(_config, id, Width, Height);

        /// <summary>The game's shape changed.</summary>
        public void Resize(double width, double height)
        {
            if (Math.Abs(width - Width) < 0.5 && Math.Abs(height - Height) < 0.5) return;
            Width = width; Height = height;
            foreach (var c in _canvases.Values) { c.Width = width; c.Height = height; }
            foreach (var seat in _seats.Values) seat.Shown = null;
        }

        /// <summary>The last <see cref="Show"/> stopped at its limit: more has changed than it built.</summary>
        public bool Unfinished { get; private set; }

        /// <summary>Builds what changed, at most <paramref name="most"/> panels of it. Returns the layers it is on.</summary>
        public List<string> Show(StreamScene scene, int most = int.MaxValue)
        {
            Unfinished = false;
            var changed = new List<string>();
            bool strip = false;
            string look = Look();
            foreach (string id in Ids)
            {
                var seat = _seats[id];
                string sig = Signature(id, scene, look);
                if (sig == seat.Shown) continue;
                if (sig.Length > 0 && most-- <= 0) { Unfinished = true; continue; }
                seat.Shown = sig;
                try { Build(id, seat, scene, sig.Length > 0); }
                catch (Exception ex) { Clear(seat); PanelDock.Log?.Invoke("[stream] " + id + ": " + ex.Message); }
                string layer = LayerOf(id);
                strip |= layer == "strip";
                if (!changed.Contains(layer)) changed.Add(layer);
            }
            if (strip)
            {
                MoveStrip();
                foreach (string id in PanelPlaces.Strip) MoveJoined(id);
            }
            return changed;
        }

        // What every panel wears: a change of any of it builds them all again.
        private string Look() => string.Join("/", PanelInk.Version, PanelFill.Version, _config.PanelFrame, _config.PanelFrameTint, _config.PanelFrameWeight.ToString(CultureInfo.InvariantCulture), _config.PanelFrameOff,
            _config.PanelFrameTransparency, _config.PanelFrameGrowth, _config.TypeIcons, _config.FontChoice, _config.PanelBackTransparency, _config.PanelFillOff, Strings.Web,
            // What moves panels that hang on others, or whose places are not one.
            _config.StreamPanels, _config.AssemblePanels, string.Join(",", _config.PanelLinks ?? new List<string>()), PanelPlaces.UnitOf(Height).ToString("0.###", CultureInfo.InvariantCulture));

        private static string At(params HudPlacement[] places) => string.Join(",", places.Select(p => p == null ? "" : p.Set + ":" + p.XF.ToString("0.####", CultureInfo.InvariantCulture) + ":" + p.YF.ToString("0.####", CultureInfo.InvariantCulture) + ":" + p.WF.ToString("0.####", CultureInfo.InvariantCulture) + ":" + p.Px.ToString("0.#", CultureInfo.InvariantCulture))) + "|";

        // "" = nothing to show there.
        private string Signature(string id, StreamScene s, string look)
        {
            var place = PlaceOf(id);
            if (!Draws(id)) return "";
            string head = look + "|" + place.X.ToString("0.####", CultureInfo.InvariantCulture) + "," + place.Y.ToString("0.####", CultureInfo.InvariantCulture) + "," + place.Size + place.Under + "|";
            switch (id)
            {
                case "turn": return s.InMatch && s.Turn > 0 ? head + s.Turn : "";
                case "tribes": return s.InMatch ? head + string.Join(",", s.Tribes) + _config.LobbyTribesLayout + _config.LobbyTribesStyle + _config.ShowBannedTribes : "";
                case "sidebar": return s.InMatch ? head + RowsKey(s) + _config.OpponentNameType + _config.OpponentNameMode + _config.OpponentMmrMode + _config.ShowMmrDeltas + _config.TavernTierMode + _config.OpponentTribeMode + _config.DimDeadPlayers : "";
                case "portraits":
                    return s.InMatch && s.Rows != null && s.Rows.Count > 0
                        ? head + RowsKey(s) + _config.OpponentNameType + _config.OpponentMmrMode + _config.OpponentNameMode + _config.ShowMmrDeltas + _config.TavernTierMode + _config.OpponentTribeMode + _config.ShowLastOpponent + _config.DimDeadPlayers + _config.PortraitTextSize + "," + _config.PortraitIconSize
                        : "";
                case "session":
                    return s.Session == null ? "" : head + _config.StreamHideRating + _config.SessionShowGames + _config.SessionGames + _config.SessionGraph + "|" + s.Session.Start + ">" + s.Session.Current + "|"
                        + string.Join(",", s.Session.Games.Select(g => g.Hero + ":" + g.Place + ":" + g.Change));
                case "odds": return s.Odds == null ? "" : head + s.Odds.Round + ":" + s.Odds.R.Wins + ":" + s.Odds.R.Ties + ":" + s.Odds.R.Losses + _config.FightOddsBackTransparency + "," + _config.FightOddsTransparency;
                case "trinkets": return s.Trinkets.Count == 0 ? "" : head + At(_config.LesserTrinketHud, _config.GreaterTrinketHud, _config.Trinket3Hud, _config.Trinket4Hud) + string.Join(",", s.Trinkets.Select(c => c.ExternalId));
                case "deity": return s.Deity == null ? "" : head + s.Deity.ExternalId + s.DeityPlace;
                case "boards": return s.IsSample ? head : s.Board == null ? "" : head + s.BoardHero + s.Board.PlayerId + "@" + s.Board.Turn + ":" + s.Board.Minions.Count + "#" + s.Board.Deity?.Attack + "/" + s.Board.Deity?.Health + "#" + s.BoardHistory?.Signature();
                case "timewarp": return s.Timewarp == null ? "" : head + s.Timewarp.Sig + s.Timewarp.NextMajor + s.Timewarp.MinorLeft + "," + s.Timewarp.MajorLeft + _config.TimewarpCountdown;
                case "apm": return s.Apm == null ? "" : head + _config.ApmNow + _config.ApmTurn + _config.ApmMatch + _config.ApmHighest + string.Join(",", s.Apm.Select(v => v.ToString("0.0", CultureInfo.InvariantCulture)));
                case "counters": return s.Counters.Count == 0 ? "" : head + _config.EffectRounding + "," + _config.EffectTransparency + _config.EffectPins
                    + At(_config.EffectHud1, _config.EffectHud2, _config.EffectHud3, _config.EffectHud4, _config.EffectHud5, _config.EffectHud6) + string.Join(",", s.Counters.Select(e => e.Key + e.Value.Id + "=" + e.Value.Text));
                case "gifts": return s.Gifts == null ? "" : head + s.Gifts + _config.DarkGiftMode + _config.DarkGiftPoolCount;
                case "cards": return s.InMatch && s.Tribes.Count > 0 ? head + string.Join(",", s.Tribes) : "";
                case "anomaly": return s.Anomaly == null ? "" : head + s.Anomaly.ExternalId;
                default: return "";
            }
        }

        // Only what the viewers may read: with names as heroes, a battletag never gets this far.
        private string RowsKey(StreamScene s) => (s.Duos ? "D" : "S") + _config.StreamNames + _config.StreamHideRating + RatingBlur.For(_config, viewers: !ForPlayer)
            + string.Join(",", (s.Rows ?? new LeaderboardOverlay.Row[0]).Select(r => r.Place + ":" + r.Name + "/" + r.HeroName + "=" + r.Rating + "/" + r.Delta + "/" + r.TavernTier + "/" + r.Tribe + r.TribeCount
                + (r.RatingPending ? "~" : "") + (r.IsDead ? "d" : "") + (r.IsLastOpponent ? "l" : "") + (r.IsCurrentOpponent ? "c" : "") + (r.IsSelf ? "s" : "")));

        private bool Battletags => ForPlayer ? !_config.HeroNames : _config.StreamNames == "Battletags";

        // The rows as this screen has them. A copy: the player's own panels hold the same ones.
        public List<LeaderboardOverlay.Row> RowsOf(IReadOnlyList<LeaderboardOverlay.Row> rows) =>
            (rows ?? new LeaderboardOverlay.Row[0]).Select(r => RatingBlur.For(_config, viewers: !ForPlayer) ? RatingBlur.Row(r) : r).Select(r => new LeaderboardOverlay.Row
            {
                Name = Battletags ? r.Name : null, HeroName = r.HeroName, Place = r.Place, Rating = r.Rating, RatingPending = r.RatingPending,
                RatingHidden = HideRating && r.IsSelf, Delta = r.Delta, TavernTier = r.TavernTier, Tribe = r.Tribe, TribeCount = r.TribeCount,
                IsDead = r.IsDead, IsLastOpponent = r.IsLastOpponent, IsCurrentOpponent = r.IsCurrentOpponent, IsSelf = r.IsSelf
            }).ToList();

        private static void Clear(Seat seat)
        {
            if (seat.Box != null) seat.Canvas.Children.Remove(seat.Box);
            seat.Sidebar?.Close();
            seat.Portraits?.Detach();
            seat.Box = null; seat.Sidebar = null; seat.Portraits = null; seat.At = null;
        }

        private void Build(string id, Seat seat, StreamScene scene, bool any)
        {
            Clear(seat);
            if (!any) return;
            UiFont.Apply(seat.Canvas);          // the strip's as well: a change of font builds them all again
            double k = PlaceOf(id).Size / 100.0;
            FrameworkElement unused;
            switch (id)
            {
                case "portraits":
                {
                    Settle(seat.Canvas);
                    seat.Portraits = new LeaderboardOverlay(seat.Canvas)
                    {
                        IsDuos = scene.Duos, ShowNames = _config.NamesOnPortraits, HeroNames = !Battletags, ShowRating = _config.MmrOnPortraits,
                        ShowDeltas = _config.MmrOnPortraits && _config.ShowMmrDeltas, ShowTiers = BgMmr.TiersOnPortraitsFor(_config), ShowTribes = BgMmr.TribesOnPortraitsFor(_config),
                        ShowLastOpp = _config.ShowLastOpponent, DimDead = _config.DimDeadPlayers, PlateScale = _config.PortraitTextSize / 100.0, IconScale = _config.PortraitIconSize / 100.0
                    };
                    seat.Portraits.SetStandings(RowsOf(scene.Rows));
                    return;
                }
                case "sidebar":
                {
                    Settle(seat.Canvas);        // the panel sizes itself against its canvas
                    seat.Sidebar = new MmrSidePanel(seat.Canvas)
                    {
                        NameMode = _config.PanelNameMode == "Off" ? "Off" : Battletags ? "Battletags" : "Heroes",
                        ShowRating = _config.MmrInPanel, ShowDeltas = _config.ShowMmrDeltas && _config.MmrInPanel,
                        ShowTiers = BgMmr.TiersInPanelFor(_config), ShowTribes = BgMmr.TribesInPanelFor(_config), DimDead = _config.DimDeadPlayers, IsDuos = scene.Duos
                    };
                    seat.Sidebar.Place(0, 0, SidebarWidth * k / Width);
                    seat.Sidebar.SetStandings(RowsOf(scene.Rows));
                    return;
                }
                case "tribes": seat.Box = LobbyTribesPanel.Box(_config, scene.Tribes, TribesScale * k); break;
                case "turn": seat.Box = TurnCounterPanel.Box(scene.Turn, TurnScale * k); break;
                case "session":
                {
                    var view = scene.Session;
                    if (HideRating) view = new SessionView { Games = view.Games, Start = view.Start, Current = view.Current, RatingHidden = true };
                    var box = SessionPanel.Box(_config, _store, _ui, view, SessionScale * k, out unused);
                    PanelFrame.Attach(box); PanelFill.Align(box);
                    seat.Box = box;
                    break;
                }
                case "odds":
                    seat.Box = FightOddsBox.Build(scene.Odds, k, _config.FightOddsBackTransparency);
                    seat.Box.Opacity = (100 - Math.Max(0, Math.Min(80, _config.FightOddsTransparency))) / 100.0;
                    break;
                case "trinkets":
                    seat.Box = Several(seat, scene.Trinkets.Take(4).Select((c, i) =>
                    {
                        double x, y, wide;
                        PanelPlaces.Trinket(_config, i, Width, Height, out x, out y, out wide);
                        return Tuple.Create(CardPicture(c, wide), new Point(x, y), new Size(wide, wide * CardAspect));
                    }));
                    break;
                case "deity":
                    seat.Box = DeityCoin.Coin(scene.Deity, Height / 1080);
                    seat.At = DeityCoin.CoinAt(scene.DeityPlace, Width, Height);
                    break;
                case "boards":
                    seat.Box = OpponentBoardPanel.Box(_config, _store, scene.Board, scene.BoardHero, scene.BoardHistory, k, PlaceOf(id).Y * Height < 0.5);
                    break;
                case "timewarp":
                {
                    // The marker; its list on the turn before a Timewarp and the turn of it.
                    var t = scene.Timewarp;
                    seat.Box = TimewarpPanel.SampleBox(_config, _ui, t.Minor, t.Major, t.MinorLeft, t.MajorLeft, t.Left == 0 || t.Left == 1, t.NextMajor, 0, TimewarpScale * k, TimewarpList);
                    break;
                }
                case "cards": seat.Box = CardBarPanel.SampleBox(_config, _store, _ui, scene.Tribes, 0, null, k, 100); break;
                case "apm": seat.Box = ApmPanel.Box(_config, scene.Apm, k); break;
                case "counters":
                    seat.Box = Several(seat, scene.Counters.Select(e =>
                    {
                        double size;
                        var at = EffectsPanel.SeatAt(_config, e.Key, e.Value.Id, Width, Height, PanelPlaces.UnitOf(Height), out size);
                        var one = EffectsPanel.Preview(e.Value.IconCard, e.Value.Text, _config.EffectRounding, _config.EffectTransparency, size);
                        one.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        return Tuple.Create(one, at, one.DesiredSize);
                    }));
                    break;
                case "gifts":
                {
                    var host = new Canvas { Width = Width, Height = Height };
                    host.Measure(new Size(Width, Height)); host.Arrange(new Rect(0, 0, Width, Height));
                    var list = new DarkGiftPanel(host);
                    scene.GiftsInto?.Invoke(list);
                    host.UpdateLayout();
                    if (!list.IsVisible) break;
                    Action hug = () => { host.UpdateLayout(); var b = list.Bounds; host.Width = b.Width; host.Height = b.Height; };
                    hug();
                    list.Resized += (s, e) => { if (ReferenceEquals(seat.Box, host)) hug(); };
                    host.LayoutTransform = new ScaleTransform(k, k);
                    seat.Box = host;
                    break;
                }
                case "anomaly": seat.Box = CardPicture(scene.Anomaly, CardWidth * k); break;
            }
            if (seat.Box == null) return;
            seat.Canvas.Children.Add(seat.Box);
            // The strip is laid out as a whole once all of it is built (Show). Never from its boxes' own size changes: it
            // makes them itself while it fits their widths, and would call itself for ever.
            if (LayerOf(id) == "strip") return;
            seat.Box.SizeChanged += (s, e) => { if (!ReferenceEquals(seat.Box, s)) return; Move(id); };        // card art that came in
            Move(id);
        }


        private Border RootOf(string id) => _seats[id].Sidebar != null ? _seats[id].Sidebar.DockRoot : _seats[id].Box as Border;

        /// <summary>The panel of the strip this one hangs from now: the nearest one up its joins that is shown; null = none.</summary>
        public string Holder(string id)
        {
            string at = PlaceOf(id).Under;
            while (at != null && RootOf(at) == null) at = PlaceOf(at).Under;
            return at;
        }

        private int Depth(string id) { int n = 0; for (string at = Holder(id); at != null; at = Holder(at)) n++; return n; }

        // The strip: each panel that stands alone at its place, with those joined to it under it, all of one width.
        private bool _moving;
        private void MoveStrip()
        {
            if (_moving) return;
            _moving = true;
            try
            {
                var canvas = _canvases["strip"];
                var shown = PanelPlaces.Strip.Where(id => RootOf(id) != null).OrderBy(Depth).ToList();
                foreach (string id in shown) RootOf(id).MinWidth = 0;
                Settle(canvas);
                foreach (string top in shown.Where(id => Holder(id) == null))
                {
                    var column = shown.Where(id => { string at = id; while (Holder(at) != null) at = Holder(at); return at == top; }).Select(RootOf).ToList();
                    double wide = column.Max(r => r.ActualWidth);
                    foreach (var r in column) r.MinWidth = column.Count > 1 ? wide : 0;
                    Settle(canvas);
                    double high = column.Sum(r => r.ActualHeight) - (column.Count - 1);
                    double left = Clamp(PlaceOf(top).X * Width, 0, Math.Max(0, Width - wide)), y = Clamp(PlaceOf(top).Y * Height, 0, Math.Max(0, Height - high));
                    for (int i = 0; i < column.Count; i++)
                    {
                        double up = i == 0 ? 7 : 0, down = i == column.Count - 1 ? 7 : 0;
                        column[i].CornerRadius = new CornerRadius(up, up, down, down);
                        // The sidebar keeps its own place in step, or its next resize would put it back.
                        var side = shown.Contains("sidebar") && ReferenceEquals(column[i], RootOf("sidebar")) ? _seats["sidebar"].Sidebar : null;
                        if (side != null) side.DockMoveTo(left, y, false);
                        else { Canvas.SetLeft(column[i], left); Canvas.SetTop(column[i], y); }
                        y += column[i].ActualHeight - 1;            // two boxes share the line between them
                    }
                }
                Settle(canvas);
                foreach (string id in shown) PanelFrame.Refresh(RootOf(id));
                Settle(canvas);
            }
            finally { _moving = false; }
        }

        // A card's picture, from the toolkit's own art cache.
        private FrameworkElement CardPicture(BgCard card, double width)
        {
            var img = new Image { Width = width, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            try
            {
                var hit = CardArt.GetSync(card, false, 0);
                if (hit != null) img.Source = hit;
                else CardArt.LoadAsync(card, false, 0).ContinueWith(t =>
                {
                    if (t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result != null) _ui.BeginInvoke(new Action(() => img.Source = t.Result));
                });
            }
            catch { }
            return img;
        }

        // Boxes with a place each, as one panel: a canvas round them all, each kept on the picture.
        private FrameworkElement Several(Seat seat, IEnumerable<Tuple<FrameworkElement, Point, Size>> boxes)
        {
            var list = boxes.Select(b => Tuple.Create(b.Item1, new Rect(new Point(Clamp(b.Item2.X, 0, Math.Max(0, Width - b.Item3.Width)), Clamp(b.Item2.Y, 0, Math.Max(0, Height - b.Item3.Height))), b.Item3))).ToList();
            if (list.Count == 0) return null;
            var all = Rect.Empty;
            foreach (var b in list) all.Union(b.Item2);
            var canvas = new Canvas { Width = all.Width, Height = all.Height };
            foreach (var b in list) { Canvas.SetLeft(b.Item1, b.Item2.X - all.X); Canvas.SetTop(b.Item1, b.Item2.Y - all.Y); canvas.Children.Add(b.Item1); }
            seat.At = all.TopLeft;
            return canvas;
        }

        // A box outside the left strip that is joined to another stands at that one, wherever its own place was.
        private Point? JoinedAt(string id, double w, double h)
        {
            if (!_config.AssemblePanels) return null;
            foreach (string link in _config.PanelLinks ?? new List<string>())
            {
                var p = link.Split('>', ':');
                if (p.Length != 3 || p[0] != id || !_seats.ContainsKey(p[1])) continue;
                var to = Mirrored?.Invoke(p[1]) == true ? MirroredAt(p[1]) : RootOf(p[1]) == null && _seats[p[1]].Box == null ? Rect.Empty : Bounds(p[1]);
                if (to.IsEmpty) continue;
                switch (p[2])       // two boxes share the line between them
                {
                    case "Right": return new Point(to.Right - 1, to.Top);
                    case "Left": return new Point(to.Left - w + 1, to.Top);
                    case "Top": return new Point(to.Left, to.Top - h + 1);
                    case "Bottom": return new Point(to.Left, to.Bottom - 1);
                }
            }
            return null;
        }

        /// <summary>Puts a panel at its place, kept on the canvas whatever size it has.</summary>
        public void Move(string id)
        {
            if (LayerOf(id) == "strip") { MoveStrip(); return; }
            var seat = _seats[id];
            var place = PlaceOf(id);
            if (seat.Box == null) return;
            Settle(seat.Canvas);
            double w = seat.Box.ActualWidth, h = seat.Box.ActualHeight;
            var at = seat.At ?? JoinedAt(id, w, h) ?? new Point(place.X * Width - PanelPlaces.Align(id) * w, place.Y * Height - (PanelPlaces.Middle(_config, id) ? h / 2 : 0));
            double left = Clamp(at.X, 0, Math.Max(0, Width - w)), top = Clamp(at.Y, 0, Math.Max(0, Height - h));
            Canvas.SetLeft(seat.Box, left); Canvas.SetTop(seat.Box, top);
            MoveJoined(id);
        }

        // What hangs on it, outside the strip, comes along.
        private void MoveJoined(string id)
        {
            if (!_config.AssemblePanels) return;
            foreach (string link in _config.PanelLinks ?? new List<string>())
            {
                var p = link.Split('>', ':');
                if (p.Length == 3 && p[1] == id && _seats.ContainsKey(p[0]) && LayerOf(p[0]) != "strip") Move(p[0]);
            }
        }

        // Where a panel stands on the canvas, its frame left out; empty when it shows nothing.
        public Rect Bounds(string id)
        {
            var seat = _seats[id];
            Settle(seat.Canvas);
            if (seat.Sidebar != null) return new Rect(Canvas.GetLeft(seat.Sidebar.DockRoot), Canvas.GetTop(seat.Sidebar.DockRoot), seat.Sidebar.DockRoot.ActualWidth, seat.Sidebar.DockRoot.ActualHeight);
            if (seat.Box != null) return new Rect(Canvas.GetLeft(seat.Box), Canvas.GetTop(seat.Box), seat.Box.ActualWidth, seat.Box.ActualHeight);
            return seat.Portraits != null ? VisualTreeHelper.GetDescendantBounds(seat.Canvas) : Rect.Empty;
        }

        /// <summary>All a layer draws, frames and shadows included; empty when it shows nothing.</summary>
        public Rect Drawn(string layer)
        {
            var canvas = _canvases[layer];
            Settle(canvas);
            var r = VisualTreeHelper.GetDescendantBounds(canvas);
            if (r.IsEmpty || r.Width < 1 || r.Height < 1) return Rect.Empty;
            r.Inflate(6, 6);                        // the boxes' drop shadow
            r.Intersect(new Rect(0, 0, Width, Height));
            return r.IsEmpty ? r : new Rect(new Point(Math.Floor(r.Left), Math.Floor(r.Top)), new Point(Math.Ceiling(r.Right), Math.Ceiling(r.Bottom)));
        }

        // Lays a canvas out: in a window that is the window's own pass; on its own it has to be asked for.
        private void Settle(Canvas canvas)
        {
            if (VisualTreeHelper.GetParent(canvas) == null)
            {
                canvas.Measure(new Size(Width, Height));
                canvas.Arrange(new Rect(0, 0, Width, Height));
            }
            canvas.UpdateLayout();
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
