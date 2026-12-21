using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using HsbgCardLookup.Host;

namespace HsbgCardLookup.Game
{
    /// <summary>Feeds the match on screen to <see cref="ApmMeter"/>. Works in a watched game too (the numbers are the
    /// watched player's); only the player's own matches are recorded, by <see cref="MatchRecorder"/>.</summary>
    public sealed class ApmWatcher
    {
        private const int TagHeroEntity = 27;

        private readonly IGameState _game;
        private readonly IClientMemory _memory;
        private readonly MatchKind _kind;
        private readonly Action<string> _log;
        private readonly ApmMeter _meter = new ApmMeter();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private bool _on, _unsure = true;       // a game is under way; it is not known yet whether it is the same match
        private bool _watched;
        private string _hero;
        private int _turn;

        public ApmWatcher(IGameState game, IClientMemory memory, MatchKind kind, Action<string> log)
        {
            _game = game; _memory = memory; _kind = kind; _log = log;
            if (game == null) return;
            game.GameStarted += () => { _on = true; _unsure = true; };
            game.GameEnded += () => { if (_on && !_unsure) Say("[apm] match"); _on = false; };
        }

        /// <summary>The match on screen, or the one that just ended; null before its first shop.</summary>
        public ApmMeter Match => _unsure ? null : _meter;

        /// <summary>The turn's APM at this very moment.</summary>
        public double ApmNow => _unsure ? 0 : _meter.ApmAt(_clock.Elapsed.TotalSeconds);

        /// <summary>About every 100 ms, on the UI thread.</summary>
        public void Poll()
        {
            if (!_on || _game == null || _memory == null || !_game.IsBattlegroundsMatch) return;
            int turn = _game.TurnNumber;
            if (turn <= 0) return;                              // heroes are still being picked
            var me = _game.PlayerEntity;
            string hero = me == null ? null : _game.Entity(me.GetTag(TagHeroEntity))?.CardId;
            bool watched = _kind.Watched;
            if (_unsure || watched != _watched)
            {
                if (hero == null) return;
                // A rejoin shows the same hero, no earlier than the round it was left in.
                if (turn > 1 && turn >= _turn && hero == _hero && watched == _watched) _meter.Rebase(); else _meter.Reset();
                _unsure = false; _watched = watched;
            }
            if (hero != null) _hero = hero;
            if (turn != _turn && _turn > 0 && _meter.Rounds.Count > 0) Say("[apm] round " + _turn);
            _turn = turn;
            _meter.Read(_memory.Actions(), !_game.IsBattlegroundsCombatPhase, watched, turn, _clock.Elapsed.TotalSeconds);
        }

        private void Say(string what)
        {
            var last = _meter.Rounds.LastOrDefault();
            _log?.Invoke(string.Format(CultureInfo.InvariantCulture, "{0}: {1} actions in {2:0} s; {3:0.0} APM, highest {4:0.0}; match {5}{6}",
                what, last?.Actions ?? 0, last?.Seconds ?? 0, _meter.Apm, _meter.Highest, _meter.Total, _watched ? " (watched)" : ""));
        }
    }
}
