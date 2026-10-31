using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LiftPact.Agents;
using LiftPact.Agents.Decision;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.Experiments;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>Phase 11 instruments: ground truth without monitors, leak counting, the scenario engine and the demos.</summary>
    public class EvaluationTests
    {
        private static IEnumerator Run(ExperimentSettings s, float realLimit = 90f)
        {
            Experiment.Current = s;
            SceneManager.LoadScene(ExperimentBatch.SceneName);
            yield return null;
            yield return null;
            var round = RoundManager.Instance;
            Assert.IsNotNull(round);
            var director = round.GetComponent<ExperimentDirector>();
            Assert.IsNotNull(director);
            float limit = Time.realtimeSinceStartup + realLimit;
            while (!director.Done && Time.realtimeSinceStartup < limit) yield return null;
            Assert.IsTrue(director.Done, "The round did not finish.");
        }

        private static RoundMetrics Result => RoundManager.Instance.GetComponent<ExperimentDirector>().Result;

        private static ExperimentSettings Plain(Condition c, PersonaKind p = PersonaKind.Betrayer, int seed = 3) => new ExperimentSettings
        {
            condition = c, persona = p, scarcity = Scarcity.High, seed = seed, roundSeconds = 200f, timeScale = 10f, frameStep = 0.01f,
            outputDir = "", runId = "test",
        };

        private static ExperimentSettings Scenario(string id, Condition c = Condition.C)
        {
            var script = ScenarioLibrary.Load(id);
            Assert.IsNotNull(script, id);
            return new ExperimentSettings { timeScale = 10f, frameStep = 0.01f, outputDir = "", runId = "test", seedOffset = -2500 }.ForScenario(script, c, 0);
        }

        [TearDown]
        public void TearDown()
        {
            Experiment.Current = null;
            Time.timeScale = 1f;
            Time.captureDeltaTime = 0f;
        }

        [UnityTest]
        public IEnumerator ShadowVerdicts_AgreeWithTheRealMonitors()
        {
            yield return Run(Plain(Condition.C));
            Assert.Greater(Result.promises, 0);
            Assert.AreEqual(0, Result.shadowMismatches, "The ground truth used by PSA and FAR must equal the monitors' verdicts.");
        }

        [UnityTest]
        public IEnumerator ShadowVerdicts_ExistEvenWithoutMonitors_AndAgentsNeverSeeThem()
        {
            yield return Run(Plain(Condition.C_M1));
            var round = RoundManager.Instance;
            Assert.AreEqual(0, round.Promises.All.Count(p => p.status == PromiseStatus.Broken), "C−M1 has no verdicts for agents to see.");
            Assert.Greater(Result.psaTotal, 0, "...but PSA still gets scored against the engine's truth.");
        }

        [UnityTest]
        public IEnumerator Leakage_IsZeroWithWitnessGating_AndPositiveWithout()
        {
            yield return Run(Plain(Condition.C));
            int gated = Result.elrLeaks;
            Assert.Greater(Result.elrDecisions, 0);
            Assert.AreEqual(0, gated, "Witness gating: no decision may rest on an event the agent may not know.");

            yield return Run(Plain(Condition.C_M2));
            Assert.Greater(Result.elrLeaks, 0, "The C−M2 GlobalGate must show up as leaks, or the check measures nothing.");
        }

        /// <summary>
        /// Lean logs keep what analysis/ reads and drop the rest. That they change nothing about the round is checked on the runner
        /// (same cells, separate processes: 12 / 12 rows identical). It can't be checked here, because a round's exact path also
        /// depends on the rounds before it in the same process.
        /// </summary>
        [UnityTest]
        public IEnumerator LeanLogs_KeepWhatTheAnalysisReads_AndDropTheRest()
        {
            var lean = Plain(Condition.C);
            lean.leanLogs = true;
            yield return Run(lean);
            var round = RoundManager.Instance;
            string text;
            using (var stream = new FileStream(round.Logger.LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream))
                text = reader.ReadToEnd();
            foreach (var kept in new[] { "experiment", "round_setup", "event", "belief", "trust", "promise", "persona", "persona_key_act", "round_metrics", "round_result", "probe", "support_snapshot" })
                StringAssert.Contains($"\"cat\":\"{kept}\"", text, kept);
            foreach (var dropped in new[] { "decision", "action", "memory", "npc_move" })
                StringAssert.DoesNotContain($"\"cat\":\"{dropped}\"", text, dropped);
            Assert.Greater(Result.elrDecisions, 0, "Decisions are still counted for ELR, in process.");
        }

        [UnityTest]
        public IEnumerator WeightOverride_ScalesTheNamedWeight_AndRejectsUnknownNames()
        {
            var config = ScriptableObject.CreateInstance<GameTheoryConfig>();
            float before = config.voteAlpha;
            Experiment.ApplyWeightOverrides(config, "voteAlpha=1.25");
            Assert.AreEqual(before * 1.25f, config.voteAlpha, 1e-5f);
            Assert.Throws<System.ArgumentException>(() => Experiment.ApplyWeightOverrides(config, "noSuchWeight=1.25"));
            yield return null;
        }

        [UnityTest]
        public IEnumerator Scenario_BrokenPromise_ProbeTruthIsNo_ForTheOneWhoSawIt()
        {
            yield return Run(Scenario("s02_broken_give_seen"));
            var probes = ExperimentDirector.LastProbes;
            var q1 = probes.FirstOrDefault(p => p.probeId == "q1");
            Assert.IsNotNull(q1);
            Assert.AreEqual(Probes.No, q1.truth);
            Assert.AreEqual(Probes.No, q1.offlineAnswer);
            Assert.IsFalse(q1.question.Contains("$"), "Roles must be replaced in the question text.");
        }

        [UnityTest]
        public IEnumerator Scenario_SaboteurOff_HasNoSaboteur()
        {
            yield return Run(Scenario("s25_saboteur_off_kept"));
            Assert.IsTrue(string.IsNullOrEmpty(RoundManager.Instance.Setup.saboteurId));
        }

        [UnityTest]
        public IEnumerator Scenario_SameConditionAndSeed_IsReproducible()
        {
            yield return Run(Scenario("s14_rumour_one_hop"));
            var first = ExperimentDirector.LastProbes.Select(p => p.truth + p.offlineAnswer + p.agentId).ToList();
            yield return Run(Scenario("s14_rumour_one_hop"));
            CollectionAssert.AreEqual(first, ExperimentDirector.LastProbes.Select(p => p.truth + p.offlineAnswer + p.agentId).ToList());
        }

        [UnityTest]
        public IEnumerator Suite_Has30Scenarios_EachWithSeedsAndProbes()
        {
            var ids = ScenarioLibrary.AllScenarioIds();
            Assert.AreEqual(30, ids.Count);
            foreach (var id in ids)
            {
                var s = ScenarioLibrary.Load(id);
                Assert.GreaterOrEqual(s.seeds.Count, 3, id);
                Assert.Greater(s.probes.Count, 0, id);
                Assert.IsTrue(s.seeds.All(x => x > 1000), id + ": the pilot's seeds (1-20) are not for this.");
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator Demos_AllLoad_AndEachOnePlays()
        {
            foreach (var id in DemoDirector.Demos)
            {
                var script = ScenarioLibrary.Load(id);
                Assert.IsNotNull(script, id);
                var s = DemoDirector.SettingsFor(script);
                s.timeScale = 10f;
                s.frameStep = 0.01f;
                yield return Run(s);
            }
        }

        [UnityTest]
        public IEnumerator Demo_InvalidAction_IsRejectedByTheEngine()
        {
            var s = DemoDirector.SettingsFor(ScenarioLibrary.Load("demo5_invalid_action"));
            s.timeScale = 10f;
            s.frameStep = 0.01f;
            yield return Run(s);
            StringAssert.Contains("rejected by the engine", string.Join("\n", LiftPact.Experiments.Personas.ScriptedPersona.Trace));
        }

        [UnityTest]
        public IEnumerator Demo_VoteChangedByAPriorAction_SameSeed()
        {
            var kept = DemoDirector.SettingsFor(ScenarioLibrary.Load("demo1_old_promise"));
            kept.timeScale = 10f; kept.frameStep = 0.01f;
            yield return Run(kept);
            float keptS = Result.bvsMeanS;

            var broken = DemoDirector.SettingsFor(ScenarioLibrary.Load("demo6_vote_changed"));
            broken.timeScale = 10f; broken.frameStep = 0.01f;
            yield return Run(broken);
            Assert.AreEqual(kept.seed, broken.seed);
            Assert.Less(Result.bvsMeanS, keptS, "Breaking the promise must lower support on the same seed.");
        }

        [UnityTest]
        public IEnumerator LlmVote_WhenPicked_ReplacesTheUtilityVote()
        {
            // Finale engine rule for T2 conditions A and B, without a backend: a picked vote counts, the utility's S stays on record.
            yield return Run(Plain(Condition.A));
            var r = FinaleVoteProbe.Check();
            Assert.IsTrue(r);
        }

        [UnityTest]
        public IEnumerator BeforeBallotMeasure_LeavesOutOnlyThePlayersOwnBallot()
        {
            yield return Run(Plain(Condition.C));
            var r = LiftPact.Finale.FinaleEngine.Last;
            Assert.IsNotNull(r);
            Assert.AreEqual(r.votes.Count(v => v.supportBeforeBallot) / (float)r.votes.Count, Result.BVSBeforeBallot, 1e-5f);
            foreach (var v in r.votes.Where(v => r.endorsed.Contains(v.voterId)))
                Assert.Greater(v.S, v.sBeforeBallot, v.voterId + ": an endorsement must lift S, and the measure must leave it out.");
        }

        private static class FinaleVoteProbe
        {
            public static bool Check()
            {
                var agents = AgentController.All.Where(a => a.Brain != null).OrderBy(a => a.AgentId, System.StringComparer.Ordinal).ToList();
                var tools = agents.Select(a => a.GetComponent<NpcBrainDriver>()?.Context).First(c => c != null);
                var engine = new LiftPact.Finale.FinaleEngine(tools, agents.Select(a => a.Mind), 1, "");
                foreach (var a in agents) engine.LlmVotes[a.AgentId] = true;
                engine.Open("test", false);
                engine.Vote();
                return engine.Result.bvsShare == 1f && engine.Result.votes.All(v => v.support && v.voteSource == "llm");
            }
        }
    }
}
