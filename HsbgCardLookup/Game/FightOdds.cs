using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HsbgCardLookup.Assets;
using HsbgCardLookup.Data;
using HsbgCardLookup.Host;
using HsbgCardLookup.Sim;

namespace HsbgCardLookup.Game
{
    /// <summary>The combat simulator in a match: each fight's boards, as the fight capture reads them, run through the
    /// engine off the UI thread; the result comes back on the UI thread.</summary>
    public sealed class FightOdds
    {
        public sealed class Result
        {
            public int Round; public SimResult R; public bool Approximate; public List<string> Unmodelled;
            /// <summary>What they were worked out from, for a report of them (<see cref="OddsReport"/>).</summary>
            public RecordedFight Fight; public RecordedTurn Turn;
            /// <summary>How many times this fight had been handed in by then, and whether the game's own card table was read.</summary>
            public int Attempt; public bool GameTable;
        }

        private readonly SimData _data;
        private readonly BoardBuilder _builder;
        private readonly Action<Action> _ui;
        private readonly Action<string> _log;

        /// <summary>Run on the calling thread (the replay feed's test run), not in the background.</summary>
        public bool Synchronous;
        // With one seed the same fight gives the same odds: a report can be worked out again to the digit.
        public const int MaxRuns = 10000, Threads = 2, BudgetMs = 700, Seed = 1;
        private const int HoldMs = 4000;
        private int _attempt;
        private int _runs;
        // The fight handed in last: whether its odds waited for a card the fight may show, and whether they have been shown
        // without a mark. UI thread.
        private RecordedFight _last; private bool _lastAwaits, _lastShownExact; private DateTime _lastFirst;

        /// <summary>A fight's odds, on the UI thread.</summary>
        public event Action<Result> Ready;
        /// <summary>A fight (its round) that gets no odds, on the UI thread.</summary>
        public event Action<int> Failed;
        /// <summary>Whether fights can be worked out at all (the engine's data was read).</summary>
        public bool Works => _data != null;

        public FightOdds(CardStore store, Action<Action> ui, Action<string> log)
        {
            _ui = ui; _log = log;
            try
            {
                _data = SimData.Load();
                var types = store.All.SelectMany(c => c.MinionTypes ?? new List<string>()).Distinct().OrderBy(t => t).ToList();
                _builder = new BoardBuilder(_data, store.Lookup, n => { HsbgCardLookup.Search.BgCard c; return store.ById.TryGetValue(n, out c) ? c : null; }, types, store.All, GameCardTags.Has);
            }
            catch (Exception e) { _log?.Invoke("[odds] off: " + e.Message); _data = null; }
        }

        public void OnFight(RecordedFight f, RecordedTurn turn)
        {
            if (_data == null || f == null) return;
            if (turn == null) { Failed?.Invoke(f.Number); return; }
            // Which keywords a card has, from the game's own files (the Timewarp list asks for the same read earlier).
            GameCardTags.Start(HostServices.Shell?.HearthstoneDataDirectory(), TimewarpOffers.Markers, _log);
            SimInput input;
            try { input = _builder.FromFight(f, turn); }
            catch (Exception e) { _log?.Invoke("[odds] round " + f.Number + ": " + e.Message); if (f != _last) Failed?.Invoke(f.Number); return; }
            // Handed in again: only odds that waited for what is now shown are worked out again, and an answer already on
            // screen as exact stands (never two different ones for one fight).
            if (f == _last && (!_lastAwaits || _lastShownExact)) return;
            if (f != _last) { _lastFirst = DateTime.UtcNow; _attempt = 0; }
            int attempt = ++_attempt; bool table = GameCardTags.Ready;
            int hold = Math.Max(0, HoldMs - (int)(DateTime.UtcNow - _lastFirst).TotalMilliseconds);     // counted from the boards, however often it is handed in
            _last = f; _lastAwaits = input.AwaitsReveal || input.Refines; _lastShownExact = false;
            int round = f.Number;
            // A fight is handed in again when its own packet shows more (Lock and Load's minion): the later run's result
            // stands, also when the earlier one finishes after it.
            int run = System.Threading.Interlocked.Increment(ref _runs);
            Action work = () =>
            {
                try
                {
                    var r = Runner.Run(input, _data, MaxRuns, Threads, BudgetMs, Seed);
                    _log?.Invoke(string.Format(System.Globalization.CultureInfo.InvariantCulture, "[odds] round {0}: W {1:0.0}% T {2:0.0}% L {3:0.0}% ({4} runs, {5:0} ms){6}",
                        round, r.Win * 100, r.Tie * 100, r.Loss * 100, r.Runs, r.Ms, input.Approximate ? "  approximate: " + string.Join(", ", input.Unmodelled) : ""));
                    var res = new Result { Round = round, R = r, Approximate = input.Approximate, Unmodelled = input.Unmodelled.ToList(), Fight = f, Turn = turn, Attempt = attempt, GameTable = table };
                    Action show = () => _ui(() => { if (run != System.Threading.Volatile.Read(ref _runs)) return; if (f == _last) _lastShownExact = !res.Approximate; Ready?.Invoke(res); });
                    // A fight with a card still hidden that its own packet may show is not shown yet: two different
                    // answers for one fight, a second or two apart, read worse than one a little later (owner, 2026-12-10:
                    // "100% win, then 100% loss"). The fight is handed in again when the card shows; if it doesn't within
                    // the wait (the packet came up to 3.6 s after the boards in 166 recorded fights), this result is shown.
                    if (input.AwaitsReveal && !Synchronous)
                    {
                        _log?.Invoke("[odds] round " + round + ": held until the fight shows its hidden card, " + hold + " ms at most");
                        Task.Delay(hold).ContinueWith(_ => show());
                    }
                    else show();
                }
                catch (Exception e) { _log?.Invoke("[odds] round " + round + " failed: " + e.Message); _ui(() => { if (run == System.Threading.Volatile.Read(ref _runs)) Failed?.Invoke(round); }); }
            };
            if (Synchronous) work(); else Task.Run(work);
        }
    }
}
