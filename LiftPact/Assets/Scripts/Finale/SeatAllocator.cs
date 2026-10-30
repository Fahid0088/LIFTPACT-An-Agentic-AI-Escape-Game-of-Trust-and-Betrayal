using System;
using System.Collections.Generic;
using System.Linq;

namespace LiftPact.Finale
{
    /// <summary>
    /// Seats after the player vote (design doc §6). Deterministic: the player takes a seat if supported, then the
    /// top-standing eligible NPCs; ties are broken by the round RNG (drawn once per NPC in sorted id order, so the same
    /// seed gives the same result).
    /// </summary>
    public static class SeatAllocator
    {
        public static List<string> Allocate(bool playerSupported, string playerId, IDictionary<string, float> standing,
                                            ICollection<string> barred, int seats, Random rng)
        {
            var result = new List<string>();
            if (playerSupported) result.Add(playerId);
            var tieBreak = standing.Keys.OrderBy(x => x, StringComparer.Ordinal).ToDictionary(x => x, _ => rng.NextDouble());
            foreach (var id in standing.Keys.Where(k => barred == null || !barred.Contains(k))
                                     .OrderByDescending(k => standing[k]).ThenBy(k => tieBreak[k]))
            {
                if (result.Count >= seats) break;
                result.Add(id);
            }
            return result;
        }
    }
}
