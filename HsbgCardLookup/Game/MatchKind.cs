using System;
using HsbgCardLookup.Host;

namespace HsbgCardLookup.Game
{
    /// <summary>
    /// Whose game is on screen: the player's own (live), or a watched one (a spectated friend's, or a replay).
    /// The one place a function asks. The rule (docs/standalone/watched-games.md): what reads the game on screen
    /// works in both; what writes the player's history (the match record, its fights file, the rating, the report)
    /// works in a live match only; what shows the player's history as part of the game on screen is off in a
    /// watched one.
    /// </summary>
    public sealed class MatchKind
    {
        private readonly IClientMemory _memory;
        private bool _watched;

        public MatchKind(IGameState game, IClientMemory memory)
        {
            _memory = memory;
            if (game != null) game.GameStarted += () => _watched = false;
        }

        /// <summary>The game on screen, or the one that just ended, is not the player's own. Kept from the first
        /// look until the next game begins: the client's flag goes with the game object, and the game's rating
        /// comes after its end.</summary>
        public bool Watched
        {
            get
            {
                if (!_watched) { try { _watched = _memory != null && _memory.IsSpectating; } catch { } }
                return _watched;
            }
        }
    }
}
