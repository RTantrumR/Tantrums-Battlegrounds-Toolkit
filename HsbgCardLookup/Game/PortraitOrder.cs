using System;
using System.Collections.Generic;
using System.Linq;
using HsbgCardLookup.Host;

namespace HsbgCardLookup.Game
{
    /// <summary>
    /// Which leaderboard portrait is whose, top to bottom. The client puts its portraits in place order only
    /// as a shop phase starts, while the place tags change whenever the server says so: by the tags alone two
    /// neighbours can wear each other's labels for a whole round. So the client's own list decides.
    /// </summary>
    public static class PortraitOrder
    {
        /// <summary>One hero per player. A fight leaves copies of its heroes behind that keep the place of
        /// that moment; the leaderboard's own hero is the older entity.</summary>
        public static IEnumerable<IGameEntity> Heroes(IGameState g) => g.Entities()
            .Where(e => e.GetTag(Tags.PLAYER_LEADERBOARD_PLACE) > 0 && e.GetTag(Tags.PLAYER_ID) > 0 && !string.IsNullOrEmpty(e.CardId))
            .GroupBy(e => e.GetTag(Tags.PLAYER_ID))
            .Select(p => p.OrderByDescending(e => e.IsInPlay).ThenBy(e => e.Id).First());

        /// <summary>The players as their portraits are drawn. <paramref name="portraits"/> is the client's list
        /// (PLAYER_IDs), used only when every player is on it: with some missing, the rest would move up onto
        /// other players' portraits. Else by place tag.</summary>
        public static List<T> Sort<T>(IEnumerable<T> players, IList<int> portraits, Func<T, int> id, Func<T, int> place)
        {
            var list = players.ToList();
            return portraits != null && list.All(p => portraits.Contains(id(p)))
                ? list.OrderBy(p => portraits.IndexOf(id(p))).ToList()
                : list.OrderBy(place).ThenBy(id).ToList();
        }
    }
}
