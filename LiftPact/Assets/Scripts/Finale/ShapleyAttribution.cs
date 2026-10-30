using System;

namespace LiftPact.Finale
{
    /// <summary>
    /// Shapley values (φ_i = Σ_S |S|!(n−|S|−1)!/n! · [v(S∪{i}) − v(S)]) and Banzhaf power. Exact for n ≤ 12 (2^12 subsets),
    /// Monte-Carlo over permutations above that. Satisfies efficiency: Σφ = v(N) − v(∅) (exactly in the exact case).
    /// </summary>
    public static class ShapleyAttribution
    {
        public const int ExactLimit = 12;
        public const int DefaultPermutations = 2000;

        /// <summary>v takes a bitmask of the players switched on (n ≤ 30).</summary>
        public static double[] Compute(int n, Func<int, double> v, Random rng = null, int permutations = DefaultPermutations) =>
            n <= ExactLimit ? Exact(n, v) : MonteCarlo(n, v, rng ?? new Random(1), permutations);

        public static double[] Exact(int n, Func<int, double> v)
        {
            var phi = new double[n];
            if (n == 0) return phi;
            int size = 1 << n;
            var values = new double[size];
            for (int mask = 0; mask < size; mask++) values[mask] = v(mask);

            var weight = new double[n];      // |S|!(n−|S|−1)!/n!
            for (int s = 0; s < n; s++) weight[s] = 1.0 / (n * Choose(n - 1, s));

            for (int mask = 0; mask < size; mask++)
            {
                int count = PopCount(mask);
                for (int i = 0; i < n; i++)
                    if ((mask & (1 << i)) == 0)
                        phi[i] += weight[count] * (values[mask | (1 << i)] - values[mask]);
            }
            return phi;
        }

        public static double[] MonteCarlo(int n, Func<int, double> v, Random rng, int permutations)
        {
            var phi = new double[n];
            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            for (int p = 0; p < permutations; p++)
            {
                for (int i = n - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    (order[i], order[j]) = (order[j], order[i]);
                }
                int mask = 0;
                double previous = v(0);
                foreach (int i in order)
                {
                    mask |= 1 << i;
                    double value = v(mask);
                    phi[i] += value - previous;
                    previous = value;
                }
            }
            for (int i = 0; i < n; i++) phi[i] /= permutations;
            return phi;
        }

        /// <summary>
        /// Normalised Banzhaf index for a weighted vote: each voter's share of all swings (coalitions it turns from
        /// losing into winning). One voter one vote with quota 3 of 5 gives 0.2 each; PivotalVoters says who was decisive
        /// in the vote that actually happened.
        /// </summary>
        public static double[] Banzhaf(int[] weights, int quota)
        {
            int n = weights.Length;
            var swings = new double[n];
            double total = 0;
            for (int mask = 0; mask < (1 << n); mask++)
            {
                int sum = 0;
                for (int i = 0; i < n; i++) if ((mask & (1 << i)) != 0) sum += weights[i];
                if (sum < quota) continue;
                for (int i = 0; i < n; i++)
                    if ((mask & (1 << i)) != 0 && sum - weights[i] < quota) { swings[i]++; total++; }
            }
            if (total > 0) for (int i = 0; i < n; i++) swings[i] /= total;
            return swings;
        }

        /// <summary>Would changing this one vote have changed the outcome?</summary>
        public static bool[] PivotalVoters(bool[] votes, int quota)
        {
            int yes = 0;
            foreach (bool v in votes) if (v) yes++;
            bool passed = yes >= quota;
            var pivotal = new bool[votes.Length];
            for (int i = 0; i < votes.Length; i++)
                pivotal[i] = ((votes[i] ? yes - 1 : yes + 1) >= quota) != passed;
            return pivotal;
        }

        private static double Choose(int n, int k)
        {
            double c = 1;
            for (int i = 0; i < k; i++) c = c * (n - i) / (i + 1);
            return c;
        }

        private static int PopCount(int x)
        {
            int c = 0;
            while (x != 0) { x &= x - 1; c++; }
            return c;
        }
    }
}
