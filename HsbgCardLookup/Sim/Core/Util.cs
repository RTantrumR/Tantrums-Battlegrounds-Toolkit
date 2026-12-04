using System.Collections.Generic;

namespace HsbgCardLookup.Sim
{
    internal static class SimUtil
    {
        /// <summary>A snapshot of a lazy sequence: effects may change the board while the list is walked.</summary>
        public static List<T> ToArrayList<T>(this IEnumerable<T> e) => new List<T>(e);
    }
}
