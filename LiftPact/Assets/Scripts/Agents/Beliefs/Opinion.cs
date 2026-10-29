using System;
using UnityEngine;

namespace LiftPact.Agents.Beliefs
{
    /// <summary>
    /// A Subjective Logic binomial opinion (Jøsang, 2016): belief b, disbelief d, uncertainty u (b + d + u = 1)
    /// and base rate a (prior probability). Unlike a single trust number it can say "I don't know yet" (high u),
    /// which is what makes rumours from strangers weak and eyewitness evidence strong. VOW Mechanism 2.
    /// </summary>
    [Serializable]
    public struct Opinion
    {
        public float b, d, u, a;

        /// <summary>Non-informative prior weight W in the beta mapping.</summary>
        public const float W = 2f;

        public Opinion(float belief, float disbelief, float uncertainty, float baseRate = 0.5f)
        {
            b = belief; d = disbelief; u = uncertainty; a = baseRate;
            Normalize();
        }

        /// <summary>Projected probability E = b + a·u.</summary>
        public float Expectation => b + a * u;

        /// <summary>UI trust value in [-100, 100] = round((2E − 1)·100).</summary>
        public int TrustScore => Mathf.RoundToInt((2f * Expectation - 1f) * 100f);

        public static Opinion Vacuous(float baseRate = 0.5f) => new Opinion(0f, 0f, 1f, baseRate);

        /// <summary>Beta mapping from evidence: r positive and s negative observations.</summary>
        public static Opinion FromEvidence(float r, float s, float baseRate = 0.5f)
        {
            r = Mathf.Max(0f, r);
            s = Mathf.Max(0f, s);
            float total = r + s + W;
            return new Opinion(r / total, s / total, W / total, baseRate);
        }

        /// <summary>
        /// Trust discounting (uncertainty-favouring): A's trust in B discounts B's opinion about x.
        ///   b = b_AB·b_Bx,  d = b_AB·d_Bx,  u = d_AB + u_AB + b_AB·u_Bx,  a = a_Bx.
        /// Applied repeatedly along a provenance chain (each hop already holds its discounted opinion).
        /// </summary>
        public static Opinion Discount(Opinion trustAB, Opinion opinionBx)
        {
            return new Opinion(
                trustAB.b * opinionBx.b,
                trustAB.b * opinionBx.d,
                trustAB.d + trustAB.u + trustAB.b * opinionBx.u,
                opinionBx.a);
        }

        /// <summary>
        /// Cumulative fusion of two INDEPENDENT opinions (callers must skip dependent sources):
        ///   k = u_A + u_B − u_A·u_B,  b = (b_A·u_B + b_B·u_A)/k,  d = (d_A·u_B + d_B·u_A)/k,  u = u_A·u_B/k.
        /// When both are dogmatic (u = 0, so k = 0) the limit is the plain average.
        /// </summary>
        public static Opinion Fuse(Opinion A, Opinion B)
        {
            float k = A.u + B.u - A.u * B.u;
            if (k <= 1e-6f)
                return new Opinion((A.b + B.b) / 2f, (A.d + B.d) / 2f, 0f, (A.a + B.a) / 2f);

            float baseDen = A.u + B.u - 2f * A.u * B.u;
            float a = baseDen <= 1e-6f
                ? (A.a + B.a) / 2f
                : (A.a * B.u + B.a * A.u - (A.a + B.a) * A.u * B.u) / baseDen;

            return new Opinion((A.b * B.u + B.b * A.u) / k, (A.d * B.u + B.d * A.u) / k, A.u * B.u / k, a);
        }

        /// <summary>Keeps b + d + u = 1 against floating-point drift; clamps to [0, 1].</summary>
        private void Normalize()
        {
            b = Mathf.Max(0f, b); d = Mathf.Max(0f, d); u = Mathf.Max(0f, u);
            float sum = b + d + u;
            if (sum <= 1e-6f) { b = 0f; d = 0f; u = 1f; }
            else { b /= sum; d /= sum; u /= sum; }
            a = Mathf.Clamp01(a);
        }

        public override string ToString() => $"(b {b:0.00}, d {d:0.00}, u {u:0.00}, a {a:0.00} → E {Expectation:0.00})";
    }
}
