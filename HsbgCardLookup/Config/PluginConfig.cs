using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Xml.Serialization;
using HsbgCardLookup.Localization;

namespace HsbgCardLookup.Config
{
    /// <summary>
    /// Persisted plugin settings. Stored as XML under the plugin's data folder so it
    /// survives DLL redeploys (which only replace the bin output).
    /// </summary>
    public class PluginConfig
    {
        // Summon hotkey (WPF Key name). Name kept "BrowserKey" for config back-compat.
        public string BrowserKey { get; set; } = "F3";
        // Toggle golden art; acts only when the search box isn't focused.
        public string GoldenKey { get; set; } = "G";
        // Re-focus the search box; acts only when it isn't already focused.
        public string FocusKey { get; set; } = "S";
        // Whether duos-only cards appear in results/browse.
        public bool ShowDuos { get; set; } = true;
        // The plugin's language — card names, text, art and the game's own words (tribes, keywords,
        // card types) in the search and the filters, AND the plugin's own menus, tooltips and
        // messages. "" = follow the host's own language setting (a host that has one), "en" = English whatever it runs in,
        // or one of the site's card-language codes (Localization.Locales.Cards: de, es, es-mx, fr,
        // it, ja, ko, pl, pt, th, zh-cn, zh-tw). The card data is the site's /api/cards?locale=
        // snapshot, fetched when the language is used; the plugin's texts are bundled catalogs
        // (data\ui\<web>.json). Switching downloads nothing by itself.
        public string Language { get; set; } = "";
        // Magnifying-glass button on the in-game overlay (left of the game's card-list book,
        // bottom-right) that toggles the search — a mouse path for players without the hotkey.
        public bool ShowSearchButton { get; set; } = true;
        // Where the search button and the bell beside it were arranged to: XF/YF = the pill's middle
        // (canvas fractions), WF = a size factor on the game's height scale. Unset = the corner spot;
        // an unarranged bell keeps to the left of the search button, wherever that is.
        public HudPlacement SearchButtonHud { get; set; } = new HudPlacement();
        public HudPlacement BellHud { get; set; } = new HudPlacement();
        // A Settings gear beside the bell (on for upgraders too: a missing setting resolves to this).
        public bool ShowSettingsButton { get; set; } = true;
        // The bell itself, and which news lights a badge on it: a new toolkit version (green), the site's patch
        // notes and its hand-written announcements (yellow). A kind switched off is still listed in the bell's
        // menu (owner, 2026-12-08). On for upgraders too.
        public bool ShowBell { get; set; } = true;
        public bool BellUpdates { get; set; } = true;
        public bool BellPatchNotes { get; set; } = true;
        public bool BellAnnouncements { get; set; } = true;
        // Floating cards dragged onto the screen hide together with the overlay (and reappear when
        // it reopens). When false, they live independently and survive the overlay closing/unfocusing.
        public bool HideDraggedWithApp { get; set; } = true;
        // Allow pulling a floating card out of the detail-pane art (the big portrait). On by default.
        public bool DragFromDetail { get; set; } = true;
        // Allow pulling a floating card straight out of a results-grid cell. Off by default (so a
        // grid click stays a plain select for most users).
        public bool DragFromGrid { get; set; } = false;
        // Last width (in DIPs) a floating card was scaled to, so the next dragged card matches it.
        // 0 = use the card's native size. Persisted for consistency across sessions.
        public double FloatingCardWidth { get; set; } = 0;
        // Dev shortcut: use local public/ PNGs instead of the pack/CDN WebP. Off by default.
        public bool UseLocalDevArt { get; set; } = false;
        // Custom folder for the (large ~200MB) card-art cache. Empty = default (DataDir\art-cache).
        // Lets users move the art off the system drive. Other small files stay in DataDir.
        public string ArtCacheDir { get; set; } = "";

        // Always-on HUD: read the player's current trinkets / lobby anomaly from the game's live state and
        // show each as a floating card. Off by default (opt-in). Each slot's placement+size persists.
        public bool ShowTrinkets { get; set; } = false;
        public bool ShowAnomaly { get; set; } = false;
        public HudPlacement LesserTrinketHud { get; set; } = new HudPlacement();
        public HudPlacement GreaterTrinketHud { get; set; } = new HudPlacement();
        // Boxes 3 and 4: transforms and anomalies can leave a player holding more than the usual pair,
        // so the HUD supports up to four independently-placed trinket boxes. Added after the original
        // two → old configs deserialize the first two and default these (XML back-compat).
        public HudPlacement Trinket3Hud { get; set; } = new HudPlacement();
        public HudPlacement Trinket4Hud { get; set; } = new HudPlacement();
        public HudPlacement AnomalyHud { get; set; } = new HudPlacement();

        // Opt-in master toggle: opponents' Battlegrounds MMR / tiers during a match — read from the
        // lobby roster (client memory) and matched against the hsbg.cards leaderboard (only ~8000+
        // players are listed; others show <8k). On for a first run (see FirstRun). Two display
        // surfaces (the leaderboard portraits and a draggable sidebar) that have no switches of their
        // own: each part says where it goes, and a surface is drawn when something is assigned to it
        // (see PanelInUse) — any combination goes (e.g. tavern tiers only, names-only sidebar, …).
        public bool ShowOpponentMmr { get; set; } = false;
        // Where each opponent's rating (+ today's delta) shows: "Off", "Portraits", "Panel", "Both" —
        // the same location axis as TavernTierMode. Empty means "a config that predates this setting",
        // resolved in Migrate() from the three LEGACY bools below.
        public string OpponentMmrMode { get; set; } = "";
        // LEGACY elements (≤0.8.0): the surface switches and the rating toggle OpponentMmrMode replaced.
        // Kept only so an existing config.xml still parses and migrates; Save() keeps them in sync so
        // rolling the DLL back still reads a sensible value. Do not read them directly.
        public bool ShowMmrLabels { get; set; } = true;
        public bool ShowMmrPanel { get; set; } = false;
        // Where the opponents' names show: "Off", "Portraits", "Panel", "Both" — the same location axis
        // as OpponentMmrMode. Up to 0.8.0 this element was a CONTENT axis ("Players" = battletags,
        // "Heroes" = hero names, "Off"), with the place implied; Migrate() turns those two values into a
        // location here plus OpponentNameType. Empty means "a config that predates the setting".
        public string OpponentNameMode { get; set; } = "";
        // What a name is: "Battletags" or "Heroes" (the hero's card name — nothing identifies the
        // player). Only read where OpponentNameMode puts a name. Empty means "a config that predates
        // the setting", resolved in Migrate(): Heroes where no name showed, as before (streamers
        // usually don't want opponent battletags on screen), else what the old value meant.
        public string OpponentNameType { get; set; } = "";
        // LEGACY element (pre-0.5): the bool this replaced. Kept only so an existing config.xml still
        // parses and migrates; Load() folds it into OpponentNameMode. Save() keeps it in sync so that
        // rolling the DLL back to an older build still reads a sensible value. Do not read it directly.
        public bool ShowOpponentNames { get; set; } = false;
        // LEGACY (≤0.8.0), see OpponentMmrMode.
        public bool ShowMmrRating { get; set; } = true;
        // Content: today's ▲/▼ rating change next to the rating, wherever the rating shows.
        public bool ShowMmrDeltas { get; set; } = true;
        // Where tavern-tier icons show: "Off", "Portraits" (right of each leaderboard portrait),
        // "Panel" (inside the separate list only), "Both" (default). Its own location axis so e.g.
        // a panel-only setup doesn't force icons onto the portraits.
        public string TavernTierMode { get; set; } = "Both";
        // Content: the ⚔ marker on the previously-fought opponent.
        public bool ShowLastOpponent { get; set; } = true;
        // Content: gray out players who are already dead.
        public bool DimDeadPlayers { get; set; } = true;
        // Where each opponent's most common minion type shows (an icon under the tavern-tier icon by
        // the portrait / a column in the panel): "Off", "Portraits", "Panel", "Both" (default) — the
        // same location axis as TavernTierMode. The type comes from the last-known board snapshot
        // of that player, so it is blank until they've been fought once.
        public string OpponentTribeMode { get; set; } = "Both";
        // The player's own sizes for what is drawn by the portraits, in percent of the size the game
        // window gives them: one for the name / MMR plate, one for the tier and type icons. The
        // setters clamp.
        public const int MinPortraitSize = 70, MaxPortraitSize = 135;
        private int _portraitTextSize = 100, _portraitIconSize = 100;
        public int PortraitTextSize
        {
            get { return _portraitTextSize; }
            set { _portraitTextSize = ClampPortraitSize(value); }
        }
        public int PortraitIconSize
        {
            get { return _portraitIconSize; }
            set { _portraitIconSize = ClampPortraitSize(value); }
        }
        private static int ClampPortraitSize(int v) => v < MinPortraitSize ? MinPortraitSize : (v > MaxPortraitSize ? MaxPortraitSize : v);
        // The standings panel's placement (canvas fractions, like the trinket boxes).
        public HudPlacement MmrPanelHud { get; set; } = new HudPlacement();

        // The lobby's minion types as a small box for the whole match; WF holds its scale against a
        // 1080-high window, Px the scale it settled at.
        public bool ShowLobbyTribes { get; set; } = true;
        // How the box lays its five types out, rows x columns: "1x5" (one row), "5x1" (one column),
        // "2x3" (three and two) or "3x2" (two, two and one). Anything else reads as "1x5".
        public string LobbyTribesLayout { get; set; } = "1x5";
        // What a type is drawn as: "IconsText" (icon with its name under it), "Icons" or "Text" (the
        // name alone, in the type's own colour). Anything else reads as "IconsText".
        public string LobbyTribesStyle { get; set; } = "IconsText";
        // The season's types that are NOT in this lobby, as a second, crossed-out block.
        public bool ShowBannedTribes { get; set; }
        public HudPlacement LobbyTribesHud { get; set; } = new HudPlacement();

        // Floating boxes assemble into one when dragged together (lobby types, sidebar, turn counter).
        // PanelLinks holds the joins, "child>parent:Side" (see Ui\PanelDock.cs).
        public bool AssemblePanels { get; set; } = true;
        // What a join does to its boxes: "Stretch" (default: stacked boxes take the widest one's width,
        // side by side the tallest one's height, their text unchanged), "Scale" (the smaller box is
        // enlarged, text and all, until it matches: the rule until 2026-11-26) or "None" (they join at
        // the sizes they have).
        public string AssembleFit { get; set; } = "Stretch";
        // The toolkit's typeface (Settings → Customization, Ui\UiFont.cs): "" = the system's, "shantell"
        // or "cinzel". This PC's own: not in ConfigShare, so a shared preset never changes it.
        public string FontChoice { get; set; } = "";
        // The minion type icons everywhere they are drawn (Ui\TribeIcons.Looks): "Art" = cut from card art, "Book" = the
        // game's own minion book's.
        public string TypeIcons { get; set; } = "Art";
        // The ready-made configs were shown once, unasked: a config written before 1.1 has no such
        // element, so the first start of 1.1 opens the settings on the Config page (the new default
        // layout is one click there). A fresh install is shown them by its own welcome.
        public bool ConfigOffered { get; set; }
        /// <summary>The newest patch-notes version the player has opened on App &amp; updates; the tab says "New" until then.</summary>
        public string NotesSeen { get; set; }
        // Settings an update added, marked "New" on their tab, sub-tab and block until the block is opened once
        // (comma-separated ids the player has opened). A first run has seen nothing else either, so it starts with
        // all of them seen (FirstRun).
        public const string NewTabs = "odds,timewarp,frames,cardbar,typeicons,fills,apm,paneltext,deity,stream";
        public string NewTabsSeen { get; set; } = "";
        /// <summary>This start is the one that offers them.</summary>
        [XmlIgnore] public bool OfferConfig { get; private set; }

        public System.Collections.Generic.List<string> PanelLinks { get; set; } = new System.Collections.Generic.List<string>();

        // The ornamental frame drawn around the floating boxes, outside them: one of Ui\PanelFrame.Names
        // ("None" = no frame; anything else unknown reads as "None"). PanelFrameTint, "#RRGGBB", turns
        // the design's colours to that hue ("" = its own); PanelFrameWeight scales it (0.6 to 1.8).
        public string PanelFrame { get; set; } = "None";
        public string PanelFrameTint { get; set; } = "";
        // Settings → Customization → Fonts: the text tones of the dock boxes (Ui\PanelInk.cs). PanelText, "#RRGGBB", is
        // the bright tone the player picked ("" = automatic). With PanelTextDerive the other tones follow from it;
        // without, PanelTextSecondary/Label/Muted/Line are the player's own ("" = the one derived from the bright).
        public string PanelText { get; set; } = "";
        public bool PanelTextDerive { get; set; } = true;
        public string PanelTextSecondary { get; set; } = "";
        public string PanelTextLabel { get; set; } = "";
        public string PanelTextMuted { get; set; } = "";
        public string PanelTextLine { get; set; } = "";
        // Settings → Customization → Fills: a texture under the dock boxes' text (Ui\PanelFill.cs), "None" or a fill's id;
        // PanelFillStrength, 10 to 100, is how much of the texture shows through the boxes' dark glass.
        public string PanelFill { get; set; } = "None";
        public int PanelFillStrength { get; set; } = 100;
        // The boxes without the fill, by their dock ids joined by commas (Ui\PanelFill.Boxes); "" = it is on every box.
        public string PanelFillOff { get; set; } = "";
        // How see-through the dock boxes' grounds are, with a fill or without, 0 to 100 percent; 14 = as they always were.
        public int PanelBackTransparency { get; set; } = 14;
        public double PanelFrameWeight { get; set; } = 1;
        // PanelFrameTransparency: 0 = the frame as drawn .. 80 = faint (the frame alone, not the box in it).
        // PanelFrameOff: the parts of a design the player switched off, "Design.Part" words joined by commas
        // (Ui\PanelFrame.PartsOf). PanelFrameGrowth: how much grows along a design that has growth, in
        // percent of its own amount (25 to 150).
        public int PanelFrameTransparency { get; set; }
        public string PanelFrameOff { get; set; } = "";
        public int PanelFrameGrowth { get; set; } = 100;
        // Each design's own small cycle (flames flicker, gold glints): off unless the player wants it.
        public bool PanelFrameAnimated { get; set; }

        // The match's turn number in a small box, top right; XF = its RIGHT edge, WF = its scale
        // in pixels terms (settled from the window's height at the first showing, then kept).
        public bool ShowTurnCounter { get; set; } = true;
        // "Combat 7" instead of "Turn 7" while that turn's fight is on.
        public bool TurnCounterCombat { get; set; }
        // The match-long effects, each in a small box at one of six places (Ui\EffectsPanel.cs). A place
        // is XF/YF; the boxes' shared scale is EffectHud1.WF.
        public bool ShowEffectsPanel { get; set; } = true;
        public HudPlacement EffectHud1 { get; set; }
        public HudPlacement EffectHud2 { get; set; }
        public HudPlacement EffectHud3 { get; set; }
        public HudPlacement EffectHud4 { get; set; }
        public HudPlacement EffectHud5 { get; set; }
        public HudPlacement EffectHud6 { get; set; }
        // Settings → Counters. LockEffects: the boxes take no clicks in a match (Arrange still moves them).
        // EffectRounding 0 = rounded corners .. 100 = a pill; EffectTransparency 0 = an opaque box ..
        // 100 = no box (40 was the look before the sliders). EffectsOff: counters switched off, by id
        // ("gem,deity"). EffectPins: counters with a place of their own instead of one of the six
        // ("refresh:0.4:0.2:1.2;gold:0.5:0.9", XF:YF and its own size; no size = not settled yet), kept by EffectPinCodec.
        // The counters are new in 1.2.0: no released config holds these, so their initializers are the
        // owner's setup (2026-11-29) for a fresh install and an update alike: locked, a 60% see-through
        // box, and Free Refreshes, Gold next turn and Max gold at their own places by the game's buttons
        // (no size saved: they take the six's size the first time they show).
        public bool LockEffects { get; set; } = true;
        public int EffectRounding { get; set; } = 100;
        public int EffectTransparency { get; set; } = 60;
        public string EffectsOff { get; set; } = "";
        public string EffectPins { get; set; } = "refresh:0.5567:0.2406;gold:0.6404:0.9551;maxGold:0.7117:0.9566";
        public HudPlacement TurnCounterHud { get; set; } = new HudPlacement();

        // The APM box (Ui\ApmPanel.cs): the player's actions in numbers, a switch per row. ApmNow: this turn's actions
        // per minute of its shop; ApmHighest: the highest that was this match. XF = its RIGHT edge, WF = its scale. On for
        // a fresh install and an update alike (owner, 2026-12-21).
        public bool ShowApmPanel { get; set; } = true;
        public bool ApmNow { get; set; } = true;
        public bool ApmHighest { get; set; } = true;
        public bool ApmTurn { get; set; } = true;
        public bool ApmMatch { get; set; }
        public HudPlacement ApmHud { get; set; } = new HudPlacement();

        // The session box (Ui\SessionPanel.cs): rating at its start and now, and its latest matches,
        // SessionGames of them. XF = its left edge, WF = its scale. SessionResetTicks: matches begun
        // before that moment (UTC ticks) are not of the session ("Start a new session"); 0 = never asked.
        public bool ShowSessionPanel { get; set; } = true;
        public bool SessionShowGames { get; set; } = true;   // the matches under the rating
        public int SessionGames { get; set; } = 5;
        public bool SessionGraph { get; set; } = true;   // the rating's path behind its numbers
        public int SessionGapHours { get; set; } = 4;   // a longer break between matches starts a new session; 0 = never
        public HudPlacement SessionHud { get; set; } = new HudPlacement();
        public long SessionResetTicks { get; set; }
        public bool SessionBoardHover { get; set; } = true;   // a match's final board while the mouse is on its row

        // The Timewarp box (Ui\TimewarpPanel.cs): what the next Timewarped Tavern can offer. Closed it is a
        // small marker with the turns left; open, the list. XF = its RIGHT edge, WF = its scale.
        // TimewarpAutoOpen: it opens by itself on the turn before a Timewarp.
        public bool ShowTimewarpPanel { get; set; } = true;
        public bool TimewarpAutoOpen { get; set; } = true;
        // 1.3.1 switches the opening off once for everybody, whatever it was (owner, 2026-12-12): the list
        // covering the board unasked was not wanted as a default. A player who wants it switches it back on.
        public bool TimewarpAutoOpenOffOnce { get; set; }
        // The head's countdown to the next Timewarp ("in 3 turns"); off leaves the shield alone (a player's
        // request, 2026-12-08). On for upgraders, who had it in 1.3.0; off for a fresh install (FirstRun,
        // owner, 2026-12-12).
        public bool TimewarpCountdown { get; set; } = true;
        // Resting on a card that hands out Timewarped cards narrows the list to what it can give.
        public bool TimewarpCardLists { get; set; } = true;
        public HudPlacement TimewarpHud { get; set; } = new HudPlacement();

        // The quick card bar (Ui\CardBarPanel.cs): a search field, the tiers and the lobby's types, top right; a
        // pick lists those cards under it. XF = its RIGHT edge, WF = its scale. On for a fresh install and an
        // update alike (owner, 2026-12-14). CardBarPlacedOnce: a config from before the bar was given its place
        // once (Migrate), so what the player does with it afterwards stays.
        public bool ShowCardBar { get; set; } = true;
        public HudPlacement CardBarHud { get; set; } = new HudPlacement();
        public bool CardBarPlacedOnce { get; set; }

        // Card previews (Ui\HoverSpread.cs), new in 1.2.1: cards fanned out over a hovered Timewarped Thief /
        // Master Thief (last game's warband) and over a card that gives a Tier 7 minion (the lobby's Tier 7s).
        // PreviewDelayMs: how long the mouse rests on the card first. PreviewSpread: how far apart the cards
        // stand, in percent of a card's width.
        public bool ShowThiefPreview { get; set; } = true;
        public bool ShowTier7Preview { get; set; } = true;
        public int PreviewDelayMs { get; set; } = 1000;
        public int PreviewSpread { get; set; } = 86;
        public const int MinPreviewDelayMs = 300, MaxPreviewDelayMs = 2000, MinPreviewSpread = 55, MaxPreviewSpread = 100;

        // Opponents' last boards: hover a leaderboard portrait to see one; a click pins it only when
        // BoardPinOnClick is on (off by default, owner 2026-11-23).
        // One JSON record per Battlegrounds match in the data folder's match-records\ (Game\MatchRecorder.cs).
        // Local only; the stats pages read them.
        public bool RecordMatches { get; set; } = true;
        // A report of each finished ranked match goes to the site's community stats, with no names in it
        // (Game\MatchUpload.cs). The Setup's page hands its answer over in setup-share.txt.
        public bool ShareMatchData { get; set; } = true;

        public bool ShowOpponentBoards { get; set; } = true;
        public bool BoardPinOnClick { get; set; }
        // XF = the board's middle, YF = its top (canvas fractions), WF = its scale against a
        // 1080-high window, Px the scale it settled at; unset = top-middle.
        public HudPlacement OpponentBoardsHud { get; set; } = new HudPlacement();

        // The fight's odds at the top of the game (Ui\FightOddsBox.cs). XF/YF = the box's middle (canvas
        // fractions), WF = a size factor on the game's height scale; unset = attached to the top middle.
        public bool ShowFightOdds { get; set; } = true;
        // The small button beside the odds that reports them as wrong (Game\OddsReport.cs). Nothing is sent without a click on it.
        public bool OddsReportButton { get; set; } = true;
        public HudPlacement FightOddsHud { get; set; } = new HudPlacement();
        // Off: in a fight the box stays folded until it is clicked. The two transparencies are percentages:
        // of the box's background alone (0 = opaque) and of the whole box, numbers included (0..80).
        public bool FightOddsAutoOpen { get; set; } = true;
        public int FightOddsBackTransparency { get; set; } = 5;
        public int FightOddsTransparency { get; set; }

        // Location axes ("Off"/"Portraits"/"Panel"/"Both"; unknown/empty = Both) → per-surface bools.
        internal static bool OnPortraits(string mode) =>
            string.IsNullOrEmpty(mode)
            || string.Equals(mode, "Both", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mode, "Portraits", StringComparison.OrdinalIgnoreCase);

        internal static bool InPanel(string mode) =>
            string.IsNullOrEmpty(mode)
            || string.Equals(mode, "Both", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mode, "Panel", StringComparison.OrdinalIgnoreCase);

        private bool NameModeIs(string mode) => string.Equals(OpponentNameMode, mode, StringComparison.OrdinalIgnoreCase);

        [XmlIgnore] public bool MmrOnPortraits => OnPortraits(OpponentMmrMode);
        [XmlIgnore] public bool MmrInPanel => InPanel(OpponentMmrMode);
        [XmlIgnore] public bool NamesOnPortraits => OnPortraits(OpponentNameMode);
        [XmlIgnore] public bool NamesInPanel => InPanel(OpponentNameMode);
        /// <summary>Hero names rather than battletags, wherever a name shows.</summary>
        [XmlIgnore] public bool HeroNames => string.Equals(OpponentNameType, "Heroes", StringComparison.OrdinalIgnoreCase);
        /// <summary>What fills the sidebar's name column: "Battletags", "Heroes" or "Off".</summary>
        [XmlIgnore] public string PanelNameMode => NamesInPanel ? (HeroNames ? "Heroes" : "Battletags") : "Off";
        /// <summary>The sidebar is drawn exactly when something is assigned to it.</summary>
        [XmlIgnore] public bool PanelInUse =>
            MmrInPanel || InPanel(TavernTierMode) || InPanel(OpponentTribeMode) || NamesInPanel;
        /// <summary>Something is assigned to the portraits.</summary>
        [XmlIgnore] public bool PortraitsHaveParts =>
            MmrOnPortraits || NamesOnPortraits || OnPortraits(TavernTierMode) || OnPortraits(OpponentTribeMode) || ShowLastOpponent;

        // Opt-in: the Dark Gift list panel, shown while hovering the in-game Dark Discovery button
        // (hover detected via the client's big-card/tooltip state — no screen geometry). Gifts
        // offerable this turn glow; future ones dim; expired ones hide. Off by default.
        public bool ShowDarkGifts { get; set; } = false;
        // The lobby's Deity drawn over the game's Deity coin in the shop phase (Ui\DeityCoin.cs). On for a fresh install
        // and an update alike (owner, 2026-12-22, after trying it; it was off at first).
        public bool DeityPin { get; set; } = true;
        // Panel display mode: "Both" (gift list + minion pool), "Gifts" (list only), "Minions"
        // (pool only — panel hidden entirely when no pool applies). Right-click the panel cycles;
        // also settable in the Dark Gifts settings sub-menu.
        public string DarkGiftMode { get; set; } = "Both";
        /// <summary>How many minions from the guaranteed-tribe pool the panel renders. 0 names the
        /// tribe and draws none of them — the pool is a wall of card art, and a player who only wants
        /// to know WHICH tribe is coming shouldn't have to give up half the screen for it. The setter
        /// clamps, so a hand-edited config can't put an absurd number here and no caller has to
        /// re-check.</summary>
        public const int MaxDarkGiftPool = 12;
        private int _darkGiftPoolCount = 10;
        public int DarkGiftPoolCount
        {
            get { return _darkGiftPoolCount; }
            set { _darkGiftPoolCount = value < 0 ? 0 : (value > MaxDarkGiftPool ? MaxDarkGiftPool : value); }
        }
        public HudPlacement DarkGiftHud { get; set; } = new HudPlacement();

        // Streamer mode (Settings, Streaming; Game\StreamView.cs): every panel's switch asks who sees it, and the viewers' panels are
        // drawn apart from the player's own overlay, at the same places, and shown by OBS as a Browser Source. Off by default: on, it answers on a port of this PC only.
        public bool ShowStreamView { get; set; } = false;
        public const int DefaultStreamPort = 4725;
        private int _streamPort = DefaultStreamPort;
        public int StreamPort
        {
            get { return _streamPort; }
            set { _streamPort = value < 1024 || value > 65535 ? DefaultStreamPort : value; }
        }
        // What the viewers read for a name: "Heroes" (nothing identifies a player) or "Battletags".
        private string _streamNames = "Heroes";
        public string StreamNames { get { return _streamNames; } set { _streamNames = value == "Battletags" ? value : "Heroes"; } }
        // Whose screen shows the other players' ratings a few percent off (Ui\RatingBlur.cs): Off, Mine, Viewers or Both.
        public string StreamBlurRatings { get; set; } = "Off";
        public bool StreamHideRating { get; set; } = false;
        // The panels the viewers see, by id (Ui\PanelScreens.cs); "" = not set up yet: it starts as what is on for the player.
        public string StreamPanels { get; set; } = "";

        // The match recap (0.7.0–0.8.1) is gone: a saved <ShowMatchRecap>, <RecapAutoDismiss>,
        // <RecapHud>, <RecapSeason> or <RecapResetAt> in an older config.xml is ignored, and its
        // records in DataDir\recaps\ are left where they are.

        [XmlIgnore] public Key BrowserKeyParsed => Enum.TryParse(BrowserKey, out Key k) ? k : Key.F3;
        [XmlIgnore] public Key GoldenKeyParsed => Enum.TryParse(GoldenKey, out Key k) ? k : Key.G;
        [XmlIgnore] public Key FocusKeyParsed => Enum.TryParse(FocusKey, out Key k) ? k : Key.S;

        // Content hash (patch-independent) of the last loaded card snapshot — drives the data refresh.
        public string LastDataHash { get; set; } = "";
        // Last GitHub update check (UTC "o"); throttles the check.
        public string LastUpdateCheckUtc { get; set; } = "";
        // The newest release that check knew of ("1.5.0"), for App & updates.
        public string LatestVersion { get; set; } = "";
        // Highest notification id already seen (bell); larger ids are unread.
        public int PatchNoticeLastSeenId { get; set; } = 0;
        // The bell's menu: the newest patch-notes version and the toolkit update already seen there.
        public string PatchSeenVersion { get; set; } = "";
        public string UpdateSeenVersion { get; set; } = "";
        // Aggregate manifest hash of the art pack already applied; a change triggers re-sync.
        public string ArtPackHash { get; set; } = "";
        // Version the user explicitly chose "Skip" for (background checks won't re-offer it or older;
        // the manual "Check for updates" button always reports regardless).
        public string SkippedUpdateVersion { get; set; } = "";
        // Install a newer release by itself, a day after it came out and outside a match (Update\AutoInstall.cs;
        // owner, 2026-11-30). Settings → App & updates → "Install updates automatically".
        public bool AutoInstallUpdates { get; set; } = true;
        // Plugin version of the previous run — a bump means the user just updated, driving the
        // one-time "Updated to vN" notice (replaced the retired staging-marker mechanism).
        public string LastRunVersion { get; set; } = "";

        /// <summary>The HDT plugin's data folder in %APPDATA% (config, caches) — survives DLL redeploys.</summary>
        public static string PluginDataDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "HearthstoneDeckTracker", "HsbgCardLookup");

        /// <summary>Where the host keeps its data (the standalone exe:
        /// %APPDATA%\TantrumsBattlegroundsToolkit). Set first thing, before any other part of the
        /// toolkit runs: the art cache path is fixed the first time it is read.</summary>
        public static string DataDirOverride;

        /// <summary>Writable data folder (config, caches): the host's own, else the HDT plugin's.</summary>
        public static string DataDir => DataDirOverride ?? PluginDataDir;

        private static string Dir => DataDir;

        private static string FilePath => Path.Combine(Dir, "config.xml");

        public static PluginConfig Load()
        {
            PluginConfig config = null;
            try
            {
                if (File.Exists(FilePath))
                {
                    using (var fs = File.OpenRead(FilePath))
                    {
                        config = (PluginConfig)new XmlSerializer(typeof(PluginConfig)).Deserialize(fs);
                        config.Migrate();
                        if (!config.ConfigOffered) { config.ConfigOffered = true; config.OfferConfig = true; }
                    }
                }
            }
            catch { config = null; /* fall through to defaults */ }
            if (config == null)
            {
                config = FirstRun();
                config.Migrate();
            }
            config.ApplySetupLanguage();
            config.ApplySetupShare();
            config.Welcome = TakeWelcome();
            return config;
        }

        /// <summary>True for the one start that follows a fresh install: Setup leaves setup-welcome.txt
        /// next to where config.xml will be, and the toolkit then opens its settings once.</summary>
        [XmlIgnore] public bool Welcome { get; private set; }

        private static bool TakeWelcome()
        {
            try
            {
                var file = Path.Combine(Dir, "setup-welcome.txt");
                if (!File.Exists(file)) return false;
                File.Delete(file);
                return true;
            }
            catch { return false; }
        }

        /// <summary>The Setup wizard's "Toolkit language" page hands its choice over in
        /// setup-language.txt next to config.xml ("" = follow the host, "en", or one of the site's
        /// codes): applied once and deleted. The wizard never writes config.xml itself — an absent
        /// file is how a first run is recognised, by this class and by the wizard.</summary>
        private void ApplySetupLanguage()
        {
            try
            {
                var file = Path.Combine(Dir, "setup-language.txt");
                if (!File.Exists(file)) return;
                string code = File.ReadAllText(file).Trim();
                File.Delete(file);
                if (code.Length == 0 || string.Equals(code, Locales.English, StringComparison.OrdinalIgnoreCase)
                    || Locales.ByWeb(code) != null)
                {
                    Language = code.ToLowerInvariant();
                    Save();
                }
            }
            catch { /* never throw from a plugin */ }
        }

        /// <summary>The Setup wizard's "Match data" page: setup-share.txt holds "1" or "0", applied once and
        /// deleted, like the language.</summary>
        private void ApplySetupShare()
        {
            try
            {
                var file = Path.Combine(Dir, "setup-share.txt");
                if (!File.Exists(file)) return;
                string v = File.ReadAllText(file).Trim();
                File.Delete(file);
                if (v != "0" && v != "1") return;
                ShareMatchData = v == "1";
                Save();
            }
            catch { /* never throw from a plugin */ }
        }

        /// <summary>What a PC with no config.xml starts with: opponents' tavern tiers and minion types
        /// by the portraits, their names and MMR in the standings panel, Dark Gifts on. The property
        /// initializers of settings that older versions already saved are deliberately NOT changed to
        /// this — they are also what an element missing from an older config.xml resolves to, so
        /// changing them would re-arrange an existing user's display.</summary>
        /// <summary>The settings of a fresh install, for the "Default Standalone" ready-made config.</summary>
        public static PluginConfig FreshDefaults() { var c = FirstRun(); c.Migrate(); return c; }

        private static PluginConfig FirstRun()
        {
            return new PluginConfig
            {
                ConfigOffered = true,
                NewTabsSeen = NewTabs,
                ShowOpponentMmr = true,
                OpponentMmrMode = "Panel",
                OpponentNameMode = "Panel",
                OpponentNameType = "Battletags",
                TavernTierMode = "Portraits",
                OpponentTribeMode = "Portraits",
                ShowMmrDeltas = false,        // the owner's own setup (2026-11-27)
                PortraitIconSize = 110,       // …and the icons by the portraits a little larger (2026-11-29)
                ShowDarkGifts = true,
                TimewarpCountdown = false,    // the marker shows its emblem alone (owner, 2026-12-12)
                // The left strip, from under the opponent's name to above the player's: lobby types, the
                // sidebar, the session, as one column (owner, 2026-11-26). The joined boxes sized to one
                // another (owner, 2026-11-27).
                AssembleFit = "Scale",
                // The top right corner: the quick card bar against the right edge, the turn counter on it and the
                // Timewarp marker on the counter's right (the owner's own place for them, 2026-12-15). The bar holds the
                // group: its right edge stays where it is whatever the row on it measures.
                PanelLinks = new System.Collections.Generic.List<string> { "tribes>sidebar:Top", "session>sidebar:Bottom", "turn>cards:Top", "timewarp>turn:Right" },
            };
        }

        /// <summary>Fold retired settings into their replacements after loading. A config written by an
        /// older build has no OpponentNameMode element, so the mode comes from the bool it replaced:
        /// names on → "Players"; names off → "Heroes" rather than "Off", because hiding the battletag
        /// was only ever a way to avoid showing it, not a wish for an empty column.
        ///
        /// A config without OpponentMmrMode had surface switches, and with those gone a saved value that
        /// mentions the sidebar would draw it. So when the old panel switch was off, nothing may be left
        /// assigned to the sidebar: "Both" and an unset axis become "Portraits", "Panel" becomes "Off",
        /// and the name setting — which only the panel ever showed, bar battletags on the portrait
        /// labels — becomes "Portraits" or "Off". The display stays exactly what it was.
        ///
        /// Last, the name CONTENT values of ≤0.8.0 become a location plus OpponentNameType: "Players"
        /// put battletags in the sidebar, and by the portraits only when the MMR was there too; "Heroes"
        /// put hero names in the sidebar. A location value ("Portraits"/"Off" from a 0.8.1 build, or
        /// anything already migrated) is left alone, type included, so this runs once.</summary>
        private void Migrate()
        {
            if (!TimewarpAutoOpenOffOnce) { TimewarpAutoOpen = false; TimewarpAutoOpenOffOnce = true; }
            if (!CardBarPlacedOnce) { CardBarPlacedOnce = true; PlaceCardBar(); }
            if (string.IsNullOrEmpty(OpponentNameMode))
                OpponentNameMode = ShowOpponentNames ? "Players" : "Heroes";
            if (string.IsNullOrEmpty(OpponentMmrMode))
            {
                bool portraits = ShowMmrLabels && ShowMmrRating, panel = ShowMmrPanel && ShowMmrRating;
                OpponentMmrMode = portraits ? (panel ? "Both" : "Portraits") : (panel ? "Panel" : "Off");
                if (!ShowMmrPanel)
                {
                    TavernTierMode = PanelLessMode(TavernTierMode);
                    OpponentTribeMode = PanelLessMode(OpponentTribeMode);
                    // The type keeps what was chosen even where nothing is left to show it.
                    OpponentNameType = NameModeIs("Players") ? "Battletags" : "Heroes";
                    OpponentNameMode = ShowMmrLabels && NameModeIs("Players") ? "Portraits" : "Off";
                }
            }
            if (NameModeIs("Players"))
            {
                OpponentNameType = "Battletags";
                OpponentNameMode = MmrOnPortraits ? "Both" : "Panel";
            }
            else if (NameModeIs("Heroes"))
            {
                OpponentNameType = "Heroes";
                OpponentNameMode = "Panel";
            }
            // A location saved before the type existed (the 0.8.1 builds before it) meant battletags.
            if (string.IsNullOrEmpty(OpponentNameType))
                OpponentNameType = NameModeIs("Off") ? "Heroes" : "Battletags";
        }

        // The quick card bar comes to a config that had none: top right, on its own, under the row where a first start has
        // the turn counter and the Timewarp marker on it (owner, 2026-12-17: not joined for a player who already has the
        // toolkit). That is the Timewarp marker's first place of before: a marker still there, never moved nor joined,
        // goes up into the corner, right above the bar (owner, same day).
        private void PlaceCardBar()
        {
            if (PanelLinks == null) PanelLinks = new System.Collections.Generic.List<string>();
            Func<string, bool> joined = id => PanelLinks.Exists(l => l.StartsWith(id + ">", StringComparison.Ordinal) || l.Contains(">" + id + ":"));
            if (joined("cards") || CardBarHud != null && CardBarHud.WF > 0) return;       // a first start's, or placed already
            CardBarHud = new HudPlacement { Set = true, XF = 1, YF = 0.052 };
            var tw = TimewarpHud;
            if (tw != null && tw.WF > 0 && Math.Abs(tw.XF - 0.9958) < 0.0005 && Math.Abs(tw.YF - 0.052) < 0.0005 && !joined("timewarp"))
            {
                tw.XF = Ui.TimewarpPanel.DefaultXF;
                tw.YF = Ui.TimewarpPanel.DefaultYF;
            }
        }

        private static string PanelLessMode(string m)
        {
            if (string.IsNullOrEmpty(m) || string.Equals(m, "Both", StringComparison.OrdinalIgnoreCase)) return "Portraits";
            if (string.Equals(m, "Panel", StringComparison.OrdinalIgnoreCase)) return "Off";
            return m;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                // Keep the retired bools consistent so an older build reading this file still behaves.
                // (A rolled-back build reads OpponentNameMode as its content axis: "Panel"/"Both"/
                // "Portraits" all mean battletags to it, so hero names come back as battletags there.)
                ShowOpponentNames = !HeroNames && (NamesOnPortraits || NamesInPanel);
                ShowMmrLabels = MmrOnPortraits || NamesOnPortraits;
                ShowMmrPanel = PanelInUse;
                ShowMmrRating = MmrOnPortraits || MmrInPanel;
                using (var fs = File.Create(FilePath))
                    new XmlSerializer(typeof(PluginConfig)).Serialize(fs, this);
            }
            catch { /* never throw from a plugin */ }
        }
    }

    /// <summary>Persisted placement + size for one always-on HUD card (a trinket or the anomaly).
    /// <see cref="Set"/> = the user has moved/sized it at least once; until then a computed default
    /// position is used. Since the HUD moved onto the overlay canvas (0.3.2), the authoritative
    /// placement is the CANVAS FRACTIONS <see cref="XF"/>/<see cref="YF"/> (top-left) +
    /// <see cref="WF"/> (art width), all relative to the canvas size — WF &gt; 0 marks them valid.
    /// X/Y/W are the legacy screen-DIP window placement, kept so an old config converts once
    /// (BgHud → HudCanvasCard.LegacyToFrac) on the first show with a live canvas.</summary>
    /// <summary>The two counter lists in <see cref="PluginConfig"/>: ids switched off, and ids with a place
    /// of their own. Unknown ids, numbers out of range and repeats are dropped on read; a shared config
    /// file holding any of them is refused (<see cref="Valid"/>).</summary>
    public static class EffectPinCodec
    {
        private static bool Known(string id) => Game.MatchEffects.Kind(id) != null;

        public static HashSet<string> Off(string text)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in (text ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) if (Known(id.Trim())) set.Add(id.Trim());
            return set;
        }

        public static string WriteOff(IEnumerable<string> ids) => string.Join(",", ids);

        /// <summary>A counter's own place: canvas fractions, and its own size (0 = not settled yet).</summary>
        public sealed class Pin { public double X, Y, S; }

        public static Dictionary<string, Pin> Pins(string text)
        {
            var map = new Dictionary<string, Pin>(StringComparer.Ordinal);
            foreach (string entry in (text ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = entry.Split(':');
                double x, y, sc = 0;
                if ((parts.Length != 3 && parts.Length != 4) || !Known(parts[0]) || map.ContainsKey(parts[0])) continue;
                if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out x) || !InRange(x)) continue;
                if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out y) || !InRange(y)) continue;
                if (parts.Length == 4 && (!double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out sc) || double.IsNaN(sc) || sc < 0.5 || sc > 3)) continue;
                map[parts[0]] = new Pin { X = x, Y = y, S = sc };
            }
            return map;
        }

        public static string WritePins(IDictionary<string, Pin> pins)
        {
            var parts = new List<string>();
            foreach (var kv in pins)
                parts.Add(kv.Key + ":" + kv.Value.X.ToString("0.####", CultureInfo.InvariantCulture) + ":" + kv.Value.Y.ToString("0.####", CultureInfo.InvariantCulture)
                          + (kv.Value.S > 0 ? ":" + kv.Value.S.ToString("0.###", CultureInfo.InvariantCulture) : ""));
            return string.Join(";", parts);
        }

        private static bool InRange(double v) => !double.IsNaN(v) && v >= 0 && v <= 1;

        /// <summary>A shared config's value says exactly what a read keeps: nothing dropped.</summary>
        public static bool ValidOff(string text)
        {
            var ids = (text ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            return ids.Length == Off(text).Count && text.IndexOf(' ') < 0;
        }

        public static bool ValidPins(string text) =>
            (text ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Length == Pins(text).Count;
    }

    public class HudPlacement
    {
        public bool Set { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; }
        // Never NaN, read or written: a box placed at NaN is drawn at the corner and cannot be dragged
        // (a config written by a build before 2026-11-26 can hold one).
        public double XF { get { return _xf; } set { _xf = Real(value); } }
        public double YF { get { return _yf; } set { _yf = Real(value); } }
        public double WF { get { return _wf; } set { _wf = Real(value); } }
        private double _xf, _yf, _wf;
        private static double Real(double v) => double.IsNaN(v) || double.IsInfinity(v) ? 0 : v;
        // A floating box's size as settled at its first showing (a width in pixels, or a scale):
        // 0 = not settled yet. From then on the game window's size no longer changes the box.
        public double Px { get; set; }
    }
}
