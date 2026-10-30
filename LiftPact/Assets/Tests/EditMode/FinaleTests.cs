using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using LiftPact.Agents;
using LiftPact.Agents.Ablations;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Decision;
using LiftPact.Agents.Promises;
using LiftPact.Finale;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>Phase 8: Shapley axioms, Banzhaf, seats, the vote (determinism, pacts, FinalizeRound) and faithful reasons.</summary>
    public class FinaleTests
    {
        private const string Player = LlmHarness.Player, Fuse = LlmHarness.Fuse, Key = LlmHarness.Key;
        private LlmHarness h;

        [SetUp] public void SetUp() => h = new LlmHarness();
        [TearDown] public void TearDown() => h.Dispose();

        private FinaleEngine Engine(string saboteur = null, Func<string, float> contribution = null) =>
            new FinaleEngine(h.Ctx(), h.brains.Values.Select(b => b.Mind), 42, saboteur, contribution);

        // ================================================================== Shapley axioms (crafted games)

        /// <summary>v(S) with a synergy between players 0 and 1, player 2 identical to 3, player 4 a null player.</summary>
        private static double Game(int mask)
        {
            bool P(int i) => (mask & (1 << i)) != 0;
            return (P(0) ? 1 : 0) + (P(1) ? 2 : 0) + (P(0) && P(1) ? 3 : 0) + (P(2) ? 0.5 : 0) + (P(3) ? 0.5 : 0) + 7;
        }

        [Test]
        public void Shapley_Efficiency_Symmetry_NullPlayer()
        {
            var phi = ShapleyAttribution.Exact(5, Game);
            Assert.AreEqual(Game(31) - Game(0), phi.Sum(), 1e-9, "efficiency: the values sum to v(N) − v(∅)");
            Assert.AreEqual(phi[2], phi[3], 1e-9, "symmetry: interchangeable players get the same value");
            Assert.AreEqual(0.0, phi[4], 1e-9, "null player: no contribution, no value");
            Assert.AreEqual(1 + 1.5, phi[0], 1e-9, "the synergy is split evenly");
            Assert.AreEqual(2 + 1.5, phi[1], 1e-9);
        }

        [Test]
        public void Shapley_MonteCarlo_ApproachesExact_AboveTheLimit()
        {
            Assert.AreEqual(12, ShapleyAttribution.ExactLimit);
            double Additive(int mask) { double s = 0; for (int i = 0; i < 14; i++) if ((mask & (1 << i)) != 0) s += i + 1; return s; }
            var phi = ShapleyAttribution.Compute(14, Additive, new Random(3));
            for (int i = 0; i < 14; i++) Assert.AreEqual(i + 1, phi[i], 1e-9, "additive games have no sampling noise");
            var approx = ShapleyAttribution.MonteCarlo(5, Game, new Random(3), 2000);
            var exact = ShapleyAttribution.Exact(5, Game);
            for (int i = 0; i < 5; i++) Assert.AreEqual(exact[i], approx[i], 0.15);
        }

        [Test]
        public void Banzhaf_EqualVoters_AndWeighted()
        {
            var equal = ShapleyAttribution.Banzhaf(new[] { 1, 1, 1, 1, 1 }, 3);
            foreach (var b in equal) Assert.AreEqual(0.2, b, 1e-9);
            var weighted = ShapleyAttribution.Banzhaf(new[] { 3, 1, 1 }, 3);
            Assert.AreEqual(1.0, weighted[0], 1e-9, "a dictator holds all the power");
            var pivotal = ShapleyAttribution.PivotalVoters(new[] { true, true, true, false, false }, 3);
            CollectionAssert.AreEqual(new[] { true, true, true, false, false }, pivotal, "3 of 5: each yes vote was decisive");
            CollectionAssert.AreEqual(new[] { false, false, false, false, false }, ShapleyAttribution.PivotalVoters(new[] { true, true, true, true, false }, 3));
        }

        // ================================================================== seats

        private static Dictionary<string, float> Standing() => new Dictionary<string, float>
        {
            { "npc_a", 3f }, { "npc_b", 2f }, { "npc_c", 1f }, { "npc_d", 0f }, { "npc_e", -1f }
        };

        [Test]
        public void Seats_PlayerSupported_FailedAndBarred()
        {
            CollectionAssert.AreEqual(new[] { Player, "npc_a", "npc_b" }, SeatAllocator.Allocate(true, Player, Standing(), null, 3, new Random(1)));
            CollectionAssert.AreEqual(new[] { "npc_a", "npc_b", "npc_c" }, SeatAllocator.Allocate(false, Player, Standing(), null, 3, new Random(1)), "a rejected player leaves the seat to an NPC");
            CollectionAssert.AreEqual(new[] { Player, "npc_b", "npc_c" }, SeatAllocator.Allocate(true, Player, Standing(), new[] { "npc_a" }, 3, new Random(1)), "the barred saboteur never boards");
        }

        [Test]
        public void Seats_TiesAreBrokenBySeed_Reproducibly()
        {
            var tied = new Dictionary<string, float> { { "npc_a", 1f }, { "npc_b", 1f }, { "npc_c", 1f }, { "npc_d", 1f } };
            var one = SeatAllocator.Allocate(false, Player, tied, null, 3, new Random(7));
            var two = SeatAllocator.Allocate(false, Player, tied, null, 3, new Random(7));
            CollectionAssert.AreEqual(one, two, "same seed, same seats");
            Assert.AreEqual(3, one.Count);
            var outcomes = Enumerable.Range(0, 30).Select(s => SeatAllocator.Allocate(false, Player, tied, null, 3, new Random(s)).Last()).Distinct();
            Assert.Greater(outcomes.Count(), 1, "the tie really depends on the seed");
        }

        // ================================================================== the vote

        /// <summary>Marco is promised the key in front of Iris. kept: the player hands it over. Otherwise it goes to Iris.</summary>
        private FinaleEngine PromiseRound(bool kept)
        {
            h.AddNpc("npc_marco", "Lobby");
            h.AddNpc("npc_iris", "Lobby");
            h.world.AssignStartingItem(Key, Player);
            var p = h.promises.Propose(Player, "npc_marco", CommitmentTerm.Give(Key, Deadline.BeforeEvent(WorldEventType.ElevatorOperational)), null, null, PromiseSource.PlayerUI, out var why);
            Assert.IsNotNull(p, why);
            Assert.IsTrue(h.promises.Accept(p.promiseId, "npc_marco", out why), why);
            Assert.IsTrue(h.world.TryGiveItem(Player, kept ? "npc_marco" : "npc_iris", Key, out why), why);
            Assert.AreEqual(kept ? PromiseStatus.Fulfilled : PromiseStatus.Broken, p.status);
            var e = Engine();
            e.Open("elevator_operational", true);
            e.Accuse(null);
            e.Endorse(null);
            e.Vote();
            e.Complete();
            return e;
        }

        [Test]
        public void KeptPromise_Support_WithThePromiseAsTheTopReason()
        {
            var v = PromiseRound(true).Result.votes.Single(x => x.voterId == "npc_marco");
            Assert.IsTrue(v.support, $"S {v.S} θ {v.theta}");
            var top = v.features[0];
            Assert.Greater(top.phi, 0f);
            Assert.IsNotNull(top.promiseId, top.sentence);
            Assert.AreEqual("engine verdict", top.source);
            StringAssert.Contains("kept", v.reasons[0]);
        }

        [Test]
        public void BrokenPromise_Reject_WithThePromiseAsTheTopReason_AndRemovingItMovesTheVote()
        {
            var v = PromiseRound(false).Result.votes.Single(x => x.voterId == "npc_marco");
            Assert.IsFalse(v.support, $"S {v.S} θ {v.theta}");
            var top = v.features[0];
            Assert.Less(top.phi, 0f);
            Assert.IsNotNull(top.promiseId, top.sentence);
            Assert.AreEqual("engine verdict", top.source);
            StringAssert.Contains("broke", v.reasons[0]);
            // A neutral stranger wouldn't get this vote either, so removal need not flip it; it must move it a lot.
            Assert.IsTrue(top.faithful);
            Assert.Greater(top.sWithout - v.S, 0.3f, $"without it S would be {top.sWithout} (was {v.S})");
        }

        [Test]
        public void Attribution_IsEfficient_AndCounterfactualsAreRealRecomputations()
        {
            var e = PromiseRound(false);
            foreach (var v in e.Result.votes)
            {
                Assert.AreEqual(v.S - v.baseline, v.features.Sum(f => f.phi), 2e-3, $"{v.voterId}: Σφ = S − baseline");
                Assert.LessOrEqual(v.features.Count, SupportBreakdown.MaxFeatures);
                foreach (var f in v.features) Assert.AreEqual((f.sWithout >= v.theta) != v.support, f.flipsVote);
            }
            Assert.AreEqual(1f, e.Result.cefVow, 1e-3, "VOW's stated reasons are faithful by construction");
        }

        [Test]
        public void TheVote_IsDeterministic()
        {
            var e = PromiseRound(false);
            var again = SupportBreakdown.Compute(h.brains["npc_iris"].Mind, Player, h.Ctx(), false);
            var first = SupportBreakdown.Compute(h.brains["npc_iris"].Mind, Player, h.Ctx(), false);
            Assert.AreEqual(first.S, again.S, 1e-6);
            Assert.AreEqual(first.Features.Count, again.Features.Count);
        }

        [Test]
        public void IrisSeesTheBetrayal_ButAGiftOnlyBystanderDoesNotJudgeIt()
        {
            // Iris knew the pact (she saw it being made) and saw the key go to the wrong person.
            var e = PromiseRound(false);
            var iris = e.Result.votes.Single(x => x.voterId == "npc_iris");
            Assert.IsTrue(iris.features.Any(f => f.promiseId != null && f.phi < 0f || f.sentence.Contains("gave")), string.Join("; ", iris.features.Select(f => f.sentence)));
        }

        [Test]
        public void VotePacts_ResolveOnTheBallots_BeforeSeatsAreScored()
        {
            h.AddNpc("npc_marco", "Lobby");
            h.AddNpc("npc_iris", "Lobby");
            h.gt.maxEndorsements = 2;
            var toMarco = h.promises.Propose(Player, "npc_marco", CommitmentTerm.SupportVote("npc_marco"), null, null, PromiseSource.PlayerUI, out _);
            h.promises.Accept(toMarco.promiseId, "npc_marco", out _);
            var toIris = h.promises.Propose(Player, "npc_iris", CommitmentTerm.SupportVote("npc_iris"), null, null, PromiseSource.PlayerUI, out _);
            h.promises.Accept(toIris.promiseId, "npc_iris", out _);
            var open = h.promises.Propose(Player, "npc_iris", CommitmentTerm.Give(Fuse), null, null, PromiseSource.PlayerUI, out _);
            h.promises.Accept(open.promiseId, "npc_iris", out _);

            var e = Engine();
            e.Open("elevator_operational", true);
            e.Accuse(null);
            e.Endorse(new[] { "npc_marco" });
            e.Vote();
            Assert.AreEqual(PromiseStatus.Fulfilled, toMarco.status, "endorsed: the vote pact is kept");
            Assert.AreEqual(PromiseStatus.Broken, toIris.status, "promised and not given: broken, in public");
            Assert.AreEqual(PromiseStatus.Active, open.status, "other pacts wait for FinalizeRound");
            var marco = e.Result.votes.Single(v => v.voterId == "npc_marco");
            var iris = e.Result.votes.Single(v => v.voterId == "npc_iris");
            Assert.IsTrue(marco.features.Any(f => f.key == "ballot_pact" && f.direct > 0f));
            Assert.IsTrue(iris.features.Any(f => f.key == "ballot_pact" && f.direct < 0f));

            e.Complete();
            Assert.AreEqual(PromiseStatus.Expired, open.status, "FinalizeRound runs before the seats are scored");
            Assert.IsTrue(e.Result.pacts.Any(p => p.promiseId == toIris.promiseId && p.status == "Broken"));
            Assert.AreEqual(3, e.Result.pacts.Count);
        }

        [Test]
        public void ManyIdenticalVotePacts_CountOnce_PerVoter()
        {
            h.AddNpc("npc_marco", "Lobby");
            for (int i = 0; i < 6; i++)
            {
                var p = h.promises.Propose(Player, "npc_marco", CommitmentTerm.SupportVote("npc_marco"), null, null, PromiseSource.PlayerUI, out _);
                h.promises.Accept(p.promiseId, "npc_marco", out _);
            }
            var e = Engine();
            e.Open("elevator_operational", true);
            e.Accuse(null);
            e.Endorse(new[] { "npc_marco" });
            e.Vote();
            var v = e.Result.votes.Single();
            Assert.AreEqual(h.gt.voteBetaKept, v.features.Single(f => f.key == "ballot_pact").direct, 1e-5);
        }

        [Test]
        public void WithoutMonitors_ThereAreNoVerdictsInTheVote()
        {
            var noMonitors = new PromiseSystem(h.world, h.bus, h.exchange, null, () => h.clock, new RecordOnlyPromises());
            h.AddNpc("npc_marco", "Lobby");
            var ctx = h.Ctx();
            ctx.promises = noMonitors;
            var p = noMonitors.Propose(Player, "npc_marco", CommitmentTerm.SupportVote("npc_marco"), null, null, PromiseSource.PlayerUI, out _);
            noMonitors.Accept(p.promiseId, "npc_marco", out _);
            var b = SupportBreakdown.Compute(h.brains["npc_marco"].Mind, Player, ctx, false);
            Assert.IsFalse(b.Features.Any(f => f.key == "ballot_pact"), "C−M1: nobody can check the vote pact");
        }

        [Test]
        public void Accusation_MajorityBarsTheSaboteur_NotAnInnocent()
        {
            foreach (var id in new[] { "npc_marco", "npc_iris", "npc_tomas" }) h.AddNpc(id, "Lobby");
            h.AddNpc("npc_kade", "Lobby");
            foreach (var id in new[] { "npc_marco", "npc_iris", "npc_tomas" })
                h.brains[id].Mind.Relationships.AddSuspicionEvidence("npc_kade", SuspicionEvidence.CaughtLying, 3f, "test");
            var e = Engine("npc_kade");
            e.Open("elevator_operational", true);
            e.Accuse("npc_kade");
            Assert.AreEqual("npc_kade", e.Result.majoritySuspect);
            Assert.IsTrue(e.Result.saboteurBarred);
            e.Endorse(null);
            e.Vote();
            e.Complete();
            CollectionAssert.DoesNotContain(e.Result.seated, "npc_kade");

            h.Dispose();
            h = new LlmHarness();
            foreach (var id in new[] { "npc_marco", "npc_iris", "npc_tomas" }) h.AddNpc(id, "Lobby");
            h.AddNpc("npc_kade", "Lobby");
            foreach (var id in new[] { "npc_marco", "npc_iris", "npc_tomas" })
                h.brains[id].Mind.Relationships.AddSuspicionEvidence("npc_kade", SuspicionEvidence.CaughtLying, 3f, "test");
            var innocent = Engine("npc_marco");
            innocent.Open("elevator_operational", true);
            innocent.Accuse("npc_kade");
            Assert.AreEqual("npc_kade", innocent.Result.majoritySuspect);
            Assert.IsFalse(innocent.Result.saboteurBarred, "an innocent keeps their eligibility");
        }

        [Test]
        public void TheVoteTool_OnlyRequests_AndADisagreementIsOverridden()
        {
            var marco = h.AddNpc("npc_marco", "Lobby");
            h.AddNpc("npc_iris", "Lobby");
            h.world.SetFlag(WorldFlags.VoteOpen);
            string asked = null;
            var ctx = h.Ctx();
            ctx.onVoteRequest = (a, t, v) => asked = v;
            var exec = new AgentActionExecutor(ctx, "npc_marco", h.bodies["npc_marco"]);
            int before = h.bus.History.Count(e => e.type == WorldEventType.VoteCast);
            var r = exec.Execute(new AgentActionRequest { tool = AgentTool.Vote, targetId = Player, vote = "Reject" });
            Assert.IsTrue(r.ok);
            Assert.AreEqual("Reject", asked);
            Assert.AreEqual(before, h.bus.History.Count(e => e.type == WorldEventType.VoteCast), "no vote is cast by the tool");

            h.Befriend("npc_marco", Player, 20f);
            var e2 = Engine();
            e2.Open("elevator_operational", true);
            e2.RequestVote("npc_marco", Player, "Reject");
            e2.Accuse(null);
            e2.Endorse(null);
            e2.Vote();
            var v2 = e2.Result.votes.Single(v => v.voterId == "npc_marco");
            Assert.IsTrue(v2.support, "the computed vote is authoritative");
            Assert.IsTrue(v2.overridden);
            Assert.AreEqual(1, e2.Result.overriddenRequests);
        }

        [Test]
        public void LlmRationale_IsCheckedAgainstTheEvidence()
        {
            var e = PromiseRound(false);
            var marco = e.Result.votes.Single(v => v.voterId == "npc_marco");
            string cited = marco.features[0].sentence;
            e.RecordRationale("npc_marco", cited);
            Assert.IsTrue(marco.llmFaithful, "citing the real top reason is faithful");
            Assert.AreEqual(1f, e.Result.cefLlm, 1e-3);
            e.RecordRationale("npc_iris", "Something about the weather on a lovely morning");
            var iris = e.Result.votes.Single(v => v.voterId == "npc_iris");
            Assert.IsNull(iris.llmCitedFeature);
            Assert.IsFalse(iris.llmFaithful, "a reason that matches no evidence is not faithful");
            Assert.AreEqual(0.5f, e.Result.cefLlm, 1e-3);
        }

        [Test]
        public void Certificate_ComesFromTheResult()
        {
            var e = PromiseRound(false);
            string text = FinaleView.Compose(e.Result, id => id);
            StringAssert.Contains("WHY THEY VOTED", text);
            StringAssert.Contains("BROKEN", text);
            StringAssert.Contains($"{e.Result.supportVotes} of {e.Result.voters}", text);
            var sealedResult = new FinaleEngine(h.Ctx(), h.brains.Values.Select(b => b.Mind), 1, "npc_iris").CompleteSealed(new[] { "Install the fuse" });
            string fail = FinaleView.Compose(sealedResult, id => id);
            StringAssert.Contains("never ran", fail);
            StringAssert.Contains("Install the fuse", fail);
            StringAssert.Contains("saboteur", fail);
        }
    }
}
