using System;
using System.Collections.Generic;
using System.Linq;
using HsbgCardLookup.Data;
using HsbgCardLookup.Host;

namespace HsbgCardLookup.Game
{
    /// <summary>
    /// The host's memory reader with one fallback: when the client's own list of the lobby's minion
    /// types can't be read (a patch that moves its field), the types are read from Bob's shop instead.
    /// A minion of Bob's pool (IS_BACON_POOL_MINION) with exactly one type, in Bob's seat during the
    /// shop phase, names a type of this lobby; the list fills as the shop refreshes, so early in a match
    /// it can hold fewer than five. Dual-type minions are left out: one of their types can be out of the
    /// rotation (see <see cref="CardStore.PoolTribes"/>). Every other call goes straight through.
    /// The match recorder keeps the plain reader: it records the first list it gets, and a half-filled
    /// one must not stand for the lobby's.
    /// </summary>
    public sealed class ShopTribesMemory : IClientMemory
    {
        private const int CardTypeGame = 1, CardTypeMinion = 4, ZonePlay = 1, IsBaconPoolMinion = 1456;

        private readonly IClientMemory _inner;
        private readonly IGameState _game;
        private readonly Func<string, IList<string>> _typesOf;
        private readonly Action<string> _log;
        private readonly object _gate = new object();
        private readonly List<int> _seen = new List<int>();
        private readonly HashSet<int> _checked = new HashSet<int>();     // Bob's minions already looked at
        private DateTime _nextScan;
        private bool _active, _said;

        /// <param name="typesOf">A card's minion types by its id; null when the card data doesn't know it.</param>
        public ShopTribesMemory(IClientMemory inner, IGameState game, Func<string, IList<string>> typesOf, Action<string> log)
        {
            _inner = inner; _game = game; _typesOf = typesOf; _log = log;
            if (game != null) game.GameStarted += () => { lock (_gate) Reset(); };
        }

        /// <summary>The clock the scans are paced by (a test harness plays games faster than real time).</summary>
        public Func<DateTime> UtcNow = () => DateTime.UtcNow;

        public IList<int> LobbyTribes()
        {
            var own = _inner?.LobbyTribes();
            if (own != null && own.Count > 0) return own;
            lock (_gate)
            {
                bool bg = false;
                try { bg = _game != null && _game.IsBattlegroundsMatch; } catch { }
                if (!bg) { if (_active) Reset(); return own; }
                _active = true;
                var now = UtcNow();
                if (now >= _nextScan)
                {
                    _nextScan = now.AddMilliseconds(500);
                    try { Scan(); } catch { }
                }
                return _seen.Count > 0 ? new List<int>(_seen) : own;
            }
        }

        private void Reset()
        {
            _seen.Clear(); _checked.Clear(); _active = false; _said = false;
        }

        private void Scan()
        {
            if (_game.IsBattlegroundsCombatPhase) return;
            int bob = _game.OpponentId;
            if (bob <= 0) return;
            var entities = _game.Entities();
            // While a fight's boards are laid out the opposing seat holds the opponent's copies.
            foreach (var e in entities)
                if (e.GetTag(Tags.CARDTYPE) == CardTypeGame && e.GetTag(Tags.BACON_COMBAT_SETUP) == 1) return;
            foreach (var e in entities)
            {
                if (e.GetTag(Tags.CARDTYPE) != CardTypeMinion || e.GetTag(Tags.CONTROLLER) != bob || e.GetTag(Tags.ZONE) != ZonePlay) continue;
                if (e.GetTag(Tags.COPIED_FROM_ENTITY_ID) != 0 || e.GetTag(IsBaconPoolMinion) != 1 || string.IsNullOrEmpty(e.CardId)) continue;
                if (_checked.Contains(e.Id)) continue;
                var types = _typesOf(e.CardId);
                if (types == null) continue;                    // card data not there yet: look again next time
                _checked.Add(e.Id);
                var own = types.Where(t => !string.IsNullOrEmpty(t) && t != "All").ToList();
                if (own.Count != 1) continue;
                int race = TribeTally.RaceId(own[0]);
                if (race <= 0 || _seen.Contains(race)) continue;
                _seen.Add(race);
                if (!_said) { _said = true; Say("[tribes] the client gave no lobby types: reading them from Bob's shop"); }
                Say("[tribes] from the shop (turn " + _game.TurnNumber + ", " + e.CardId + "): " + string.Join(", ", _seen.Select(TribeTally.RaceName)));
            }
        }

        private void Say(string line) { try { _log?.Invoke(line); } catch { } }

        public IList<LobbyPlayer> LobbyPlayers() => _inner?.LobbyPlayers();
        public IRaceReader CreateRaceReader(Action<string> log) => _inner?.CreateRaceReader(log);
        public int HoveredLeaderboardHero() => _inner?.HoveredLeaderboardHero() ?? -1;
        public IList<int> LeaderboardPortraits() => _inner?.LeaderboardPortraits();
        public int HoveredCard() => _inner?.HoveredCard() ?? -1;
        public CardTextRecord CardText(string cardId) => _inner?.CardText(cardId);
        public IList<SeasonEvent> SeasonEvents() => _inner?.SeasonEvents();
        public int[] MatchRatingChange() => _inner?.MatchRatingChange();
        public bool IsSpectating => _inner?.IsSpectating ?? false;
        public int GameType => _inner?.GameType ?? 0;
        public bool OnBattlegroundsMenu => _inner?.OnBattlegroundsMenu ?? false;
        public int? OwnRating(bool duos) => _inner?.OwnRating(duos);
        public CardsOver CardsOver() => _inner?.CardsOver() ?? default(CardsOver);
        public ClientActions Actions() => _inner?.Actions() ?? default(ClientActions);
    }
}
