using System;
using System.Collections.Generic;
using HsbgCardLookup.Host;

namespace HsbgCardLookup.Game
{
    /// <summary>
    /// Counts the player's actions in a Battlegrounds match and works out their APM.
    ///
    /// An action is a decision sent to the server: an option (buy, sell, roll, freeze, tier up, hero power,
    /// play, move, target) or a pick (Discover, trinket, quest). Moving a card about within the tavern is sent
    /// too (lifting it and letting it drop is enough) and is left out. The server numbers its options packets one by
    /// one and the client keeps the packet waiting and the last one dealt with, so what falls between two reads
    /// is still counted. Every shop phase ends with one packet nobody answers.
    ///
    /// APM is of the turn on screen. In its first minute: its actions over its shop time so far. From then on: its
    /// actions of the last 60 seconds, so a late burst can beat a quick start. Between actions it falls all the time.
    /// It starts over with every shop and stands still during a fight.
    /// No clock and no host in here: <see cref="ApmWatcher"/> feeds it.
    /// </summary>
    public sealed class ApmMeter
    {
        /// <summary>How far into a turn the highest starts to follow: before it, one quick click reads as a record.</summary>
        public const double HighestFrom = 10;
        // More options than a hand can answer between two reads: a gap (a replay's jump), not play.
        private const int MaxPerRead = 3;

        public sealed class Round
        {
            public int Number, Actions;
            public double Seconds;                          // of its shop phase
            public double Apm => ApmAt(Seconds);
            internal readonly List<double> Times = new List<double>();     // when each action was, in shop seconds

            /// <summary>The APM so many seconds into the shop, none of them after the last action.</summary>
            internal double ApmAt(double seconds)
            {
                if (seconds <= 60) return Actions * 60 / Math.Max(1, seconds);
                // What is over a minute old is gone. The next one to go fades from the moment the one before it went
                // (the first, from the minute on), so the number runs down to each whole count instead of dropping to it.
                double edge = seconds - 60, before = 0;
                int gone = 0;
                foreach (double at in Times)
                {
                    if (at > edge) return Actions - gone - (edge - before) / (at - before);
                    gone++; before = at;
                }
                return Actions - gone;
            }
        }

        private readonly List<Round> _rounds = new List<Round>();
        private double _last;                               // when the last read was
        private bool _primed, _wasShop, _begun;
        private int _done;                                  // the highest options number dealt with: answered, or dropped
        private long _mark;                                 // the client's record of the last send
        private int _waiting, _pick;                        // the options and the pick waiting at the last read
        private bool _fight, _opening;                      // watched: a fight is on; the coming shop's first options are not in yet

        public double Apm => _rounds.Count > 0 ? _rounds[_rounds.Count - 1].Apm : 0;
        /// <summary><see cref="Apm"/> at a moment between two reads: while a shop is open it keeps falling.</summary>
        public double ApmAt(double now)
        {
            if (_rounds.Count == 0) return 0;
            var r = _rounds[_rounds.Count - 1];
            // Not far past the last read: the next one may say the shop has closed.
            double since = _primed && _wasShop && _begun ? Math.Max(0, Math.Min(0.4, now - _last)) : 0;
            return r.ApmAt(r.Seconds + since);
        }
        /// <summary>The highest <see cref="Apm"/> has been this match, each turn from <see cref="HighestFrom"/> seconds on.</summary>
        public double Highest { get; private set; }
        /// <summary>Actions of the round on screen (its shop phase, and the fight after it).</summary>
        public int ThisTurn => _rounds.Count > 0 ? _rounds[_rounds.Count - 1].Actions : 0;
        public int Total { get; private set; }
        public IList<Round> Rounds => _rounds;

        public void Reset()
        {
            _rounds.Clear();
            Highest = 0; Total = 0; _begun = false;
            Rebase();
        }

        /// <summary>The next read only says where things stand: the game object is a new one (a rejoin), or
        /// reads were missed.</summary>
        public void Rebase() { _primed = false; }

        /// <summary>One look at the client. <paramref name="now"/> is in seconds, from any start.</summary>
        public void Read(ClientActions a, bool shop, bool watched, int turn, double now)
        {
            if (!_primed)
            {
                _primed = true;
                _done = Math.Max(a.Last, a.Waiting - 1); _mark = a.Mark; _waiting = a.Waiting; _pick = a.Pick;
                _opening = a.Waiting == 0; _fight = !shop;
                _last = now; _wasShop = shop;
            }
            if (a.Waiting > 0 || a.Last > 0) _begun = true;        // the first shop is open: the hero pick is not counted
            if (turn > 0 && (_rounds.Count == 0 || turn != _rounds[_rounds.Count - 1].Number)) _rounds.Add(new Round { Number = turn });
            if (shop && _wasShop && _begun && now > _last && _rounds.Count > 0) _rounds[_rounds.Count - 1].Seconds += now - _last;
            _last = now; _wasShop = shop;

            int n = watched ? Watched(a, shop) : Sent(a);
            if (_pick != 0 && a.Pick != _pick) n++;                 // answered, whether or not another came right after it
            _pick = a.Pick;

            if (n > 0)
            {
                Total += n;
                if (_rounds.Count > 0)
                {
                    var r = _rounds[_rounds.Count - 1];
                    r.Actions += n;
                    for (int i = 0; i < n; i++) r.Times.Add(r.Seconds);
                }
            }
            if (_rounds.Count > 0 && _rounds[_rounds.Count - 1].Seconds >= HighestFrom) Highest = Math.Max(Highest, Apm);
        }

        // The player's own game. A send leaves a new record behind (another address: the old one is still held
        // while the new one is made); options dropped unanswered move Last without one.
        private int Sent(ClientActions a)
        {
            int n = 0;
            if (a.Mark != _mark)
            {
                if (a.Mark != 0) { n = a.Last - _done; if (n < 1 || n > MaxPerRead) n = 1; if (a.TavernMove) n--; }
                _mark = a.Mark;
            }
            _done = Math.Max(_done, Math.Max(a.Last, a.Waiting - 1));
            return n;
        }

        // Someone else's game, or a replay: nothing is sent from here, so a next options packet is the answer to
        // an action, but for the first one of each shop. That one usually comes during the fight before it. What the
        // action was is not known here, so moves within the tavern count.
        private int Watched(ClientActions a, bool shop)
        {
            if (!shop && !_fight) _opening = true;
            _fight = !shop;
            int n = a.Waiting - _waiting;
            if (a.Waiting == 0 || n == 0) return 0;
            if (_opening) n--;
            _waiting = a.Waiting; _opening = false;
            return n < 0 || n > MaxPerRead ? 0 : n;
        }
    }
}
