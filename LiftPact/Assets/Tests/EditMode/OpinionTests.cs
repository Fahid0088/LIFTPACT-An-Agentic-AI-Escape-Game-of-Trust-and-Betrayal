using NUnit.Framework;
using LiftPact.Agents.Beliefs;

namespace LiftPact.Tests
{
    /// <summary>Subjective Logic operators against hand-computed values (Jøsang 2016).</summary>
    public class OpinionTests
    {
        private const float Eps = 1e-3f;

        private static void AssertOpinion(Opinion o, float b, float d, float u)
        {
            Assert.AreEqual(b, o.b, Eps, "b");
            Assert.AreEqual(d, o.d, Eps, "d");
            Assert.AreEqual(u, o.u, Eps, "u");
            Assert.AreEqual(1f, o.b + o.d + o.u, 1e-4f, "b + d + u = 1");
        }

        [Test]
        public void FromEvidence_BetaMapping()
        {
            var o = Opinion.FromEvidence(2f, 1f);          // total = 2 + 1 + W(2) = 5
            AssertOpinion(o, 0.4f, 0.2f, 0.4f);
            Assert.AreEqual(0.6f, o.Expectation, Eps);      // 0.4 + 0.5·0.4
            Assert.AreEqual(0, Opinion.Vacuous().TrustScore);
            Assert.AreEqual(83, Opinion.FromEvidence(10f, 0f).TrustScore); // E = 0.917
        }

        [Test]
        public void Discount_KnownValues()
        {
            var trust = new Opinion(0.6f, 0.1f, 0.3f);
            var claim = new Opinion(0.8f, 0.1f, 0.1f, 0.3f);
            var r = Opinion.Discount(trust, claim);
            AssertOpinion(r, 0.48f, 0.06f, 0.46f);           // u = 0.1 + 0.3 + 0.6·0.1
            Assert.AreEqual(0.3f, r.a, Eps, "base rate of the claim is kept");
        }

        [Test]
        public void Discount_ByStranger_IsVacuous()
        {
            var r = Opinion.Discount(Opinion.Vacuous(), new Opinion(1f, 0f, 0f));
            AssertOpinion(r, 0f, 0f, 1f);
        }

        [Test]
        public void Fuse_KnownValues()
        {
            var r = Opinion.Fuse(new Opinion(0.6f, 0.1f, 0.3f), new Opinion(0.4f, 0.2f, 0.4f));
            // k = 0.3 + 0.4 − 0.12 = 0.58
            AssertOpinion(r, 0.36f / 0.58f, 0.10f / 0.58f, 0.12f / 0.58f);
        }

        [Test]
        public void Fuse_IndependentAgreement_ReducesUncertainty()
        {
            var a = new Opinion(0.4f, 0f, 0.6f);
            var fused = Opinion.Fuse(a, a);
            Assert.Less(fused.u, a.u);
            Assert.Greater(fused.b, a.b);
        }

        [Test]
        public void Fuse_Dogmatic_FallsBackToAverage()
        {
            AssertOpinion(Opinion.Fuse(new Opinion(1f, 0f, 0f), new Opinion(0f, 1f, 0f)), 0.5f, 0.5f, 0f);
        }

        [Test]
        public void Operators_AlwaysSumToOne()
        {
            var rng = new System.Random(7);
            for (int i = 0; i < 500; i++)
            {
                var a = Opinion.FromEvidence((float)rng.NextDouble() * 10, (float)rng.NextDouble() * 10, (float)rng.NextDouble());
                var b = Opinion.FromEvidence((float)rng.NextDouble() * 10, (float)rng.NextDouble() * 10, (float)rng.NextDouble());
                foreach (var o in new[] { Opinion.Discount(a, b), Opinion.Fuse(a, b) })
                {
                    Assert.AreEqual(1f, o.b + o.d + o.u, 1e-4f);
                    Assert.That(o.a, Is.InRange(0f, 1f));
                    Assert.That(o.Expectation, Is.InRange(0f, 1f));
                }
            }
        }
    }
}
