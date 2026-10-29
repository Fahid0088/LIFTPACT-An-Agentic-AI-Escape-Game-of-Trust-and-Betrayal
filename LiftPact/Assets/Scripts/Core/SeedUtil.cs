namespace LiftPact.Core
{
    /// <summary>
    /// Derives independent, stable sub-seeds from the round seed (e.g. "setup", "routine:npc_marco").
    /// Each subsystem gets its own random stream, so adding randomness in one system never changes the
    /// outcome of another — and the same round seed always replays the same round.
    /// Uses FNV-1a instead of string.GetHashCode, which is not guaranteed stable across runtimes.
    /// </summary>
    public static class SeedUtil
    {
        public static int Derive(int roundSeed, string salt)
        {
            unchecked
            {
                uint hash = 2166136261;
                foreach (char c in salt)
                {
                    hash ^= c;
                    hash *= 16777619;
                }
                hash ^= (uint)roundSeed;
                hash *= 16777619;
                return (int)(hash & 0x7FFFFFFF);
            }
        }

        public static System.Random CreateRng(int roundSeed, string salt) => new System.Random(Derive(roundSeed, salt));
    }
}
