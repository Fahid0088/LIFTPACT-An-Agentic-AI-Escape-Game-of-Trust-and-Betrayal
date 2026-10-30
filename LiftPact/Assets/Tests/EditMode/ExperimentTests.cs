using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Decision;
using LiftPact.Core;
using LiftPact.Experiments;

namespace LiftPact.Tests
{
    /// <summary>Phase 5B: experiment settings, the non-circularity config guard, scenarios and the results CSV.</summary>
    public class ExperimentTests
    {
        private readonly List<Object> created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            Experiment.Current = null;
            foreach (var o in created) Object.DestroyImmediate(o);
            created.Clear();
        }

        [Test]
        public void CommandLine_ParsesSingleRunAndMatrix()
        {
            var s = Experiment.FromArgs(new[] { "Runner.exe", "-batchmode", "-condition", "C_M1", "-scarcity", "High", "-persona", "Betrayer",
                                                "-seed", "17", "-timescale", "10", "-out", "results/t1", "-runId", "pilot" });
            Assert.AreEqual(Condition.C_M1, s.condition);
            Assert.AreEqual(Scarcity.High, s.scarcity);
            Assert.AreEqual(PersonaKind.Betrayer, s.persona);
            Assert.AreEqual(17, s.seed);
            Assert.AreEqual(10f, s.timeScale);
            Assert.AreEqual("results/t1", s.outputDir);
            Assert.AreEqual("pilot", s.runId);
            Assert.AreEqual(0f, s.verifiablePromiseBonus, "non-circularity default");

            var m = Experiment.FromArgs(new[] { "-seeds", "1-3,7", "-conditions", "C,C_M1", "-personas", "Betrayer,Honest", "-scarcities", "High" });
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 7 }, m.seeds);
            var cells = m.Expand();
            Assert.AreEqual(4 * 2 * 2, cells.Count);
            Assert.AreEqual(cells.Count, cells.Select(c => c.CellKey).Distinct().Count());
            Assert.IsTrue(cells.All(c => c.seeds.Count == 0 && c.conditions.Count == 0), "cells are single rounds");

            Assert.IsNull(Experiment.FromArgs(new[] { "Game.exe", "-screen-width", "800" }), "normal play has no experiment");
        }

        [Test]
        public void Configure_ForcesVerifiableBonusToZero_AndSellingOnlyWhenScarce()
        {
            var asset = GameTheoryConfig.CreateRuntimeDefault();
            created.Add(asset);
            asset.verifiablePromiseBonus = 0.2f;
            Assert.AreSame(asset, Experiment.Configure(asset), "normal play: unchanged");

            Experiment.Current = new ExperimentSettings { scarcity = Scarcity.High };
            var high = Experiment.Configure(asset);
            created.Add(high);
            Assert.AreEqual(0f, high.verifiablePromiseBonus);
            Assert.IsTrue(high.enableSelling);
            Assert.AreEqual(0.2f, asset.verifiablePromiseBonus, "the asset itself is never changed");

            Experiment.Current = new ExperimentSettings { scarcity = Scarcity.Low };
            var low = Experiment.Configure(asset);
            created.Add(low);
            Assert.IsFalse(low.enableSelling);
            Assert.AreEqual(0f, low.verifiablePromiseBonus);
        }

        private RoundSetupResult Setup(int seed)
        {
            var cast = new List<AgentProfile>();
            foreach (var id in new[] { "npc_iris", "npc_kade", "npc_marco", "npc_tomas", "npc_vivian" })
            {
                var p = ScriptableObject.CreateInstance<AgentProfile>();
                p.agentId = id;
                p.saboteurEligible = id == "npc_kade" || id == "npc_marco";
                created.Add(p);
                cast.Add(p);
            }
            var cfg = ScriptableObject.CreateInstance<RoundConfig>();
            created.Add(cfg);
            return RoundSetup.Run(seed, cfg, cast, new[] { "player" });
        }

        [Test]
        public void Scenario_HighScarcity_IsSeededAndOnlyChangesHighRounds()
        {
            var high = new ExperimentSettings { scarcity = Scarcity.High, persona = PersonaKind.None };
            var a = Setup(11); var b = Setup(11);
            var ra = ScenarioSetup.ApplyObjectives(a, high);
            var rb = ScenarioSetup.ApplyObjectives(b, high);
            Assert.AreEqual(2, ra.sharedDemandAgents.Count);
            CollectionAssert.AreEqual(ra.sharedDemandAgents, rb.sharedDemandAgents, "same seed, same scenario");
            Assert.IsFalse(ra.sharedDemandAgents.Contains(a.saboteurId), "the saboteur keeps its own objective");
            foreach (var id in ra.sharedDemandAgents)
                Assert.AreEqual(ScenarioSetup.SharedDemandItem, a.ForAgent(id).objective.itemId);
            CollectionAssert.AreEqual(ScenarioSetup.StartingItems(a, high), ScenarioSetup.StartingItems(b, high));
            Assert.AreNotEqual("player", ScenarioSetup.StartingItems(a, high)[0].holderId);

            var betrayer = new ExperimentSettings { scarcity = Scarcity.High, persona = PersonaKind.Betrayer };
            Assert.AreEqual(("elevator_fuse", "player"), ScenarioSetup.StartingItems(a, betrayer)[0]);

            var low = Setup(11);
            var objectives = low.agents.Select(x => x.objectiveId).ToList();
            var rl = ScenarioSetup.ApplyObjectives(low, new ExperimentSettings { scarcity = Scarcity.Low });
            Assert.IsEmpty(rl.sharedDemandAgents);
            CollectionAssert.AreEqual(objectives, low.agents.Select(x => x.objectiveId).ToList());
            Assert.IsEmpty(ScenarioSetup.StartingItems(low, new ExperimentSettings { scarcity = Scarcity.Low, persona = PersonaKind.Betrayer }));
        }

        [Test]
        public void ResultsCsv_HasTheExpectedColumns_AndResumesByCell()
        {
            Assert.AreEqual(RoundMetrics.Columns.Length, new RoundMetrics().Values().Length);
            foreach (var col in new[] { "runId", "seed", "condition", "scarcity", "persona", "setupHash", "ER", "DL", "RR", "BVS", "bvsMeanS", "finaleReached", "cefVow", "bvsProxyMean", "npcTrades", "npcSales", "MSR" })
                CollectionAssert.Contains(RoundMetrics.Columns, col);

            string path = Path.Combine(Path.GetTempPath(), "liftpact_test_" + System.Guid.NewGuid().ToString("N") + ".csv");
            try
            {
                var m = new RoundMetrics { runId = "t", seed = 5, condition = "C_M1", scarcity = "High", persona = "Betrayer",
                                           objectives = "npc_iris=a;npc_kade=b", ER = 0.5f };
                RoundMetrics.AppendCsv(path, m);
                RoundMetrics.AppendCsv(path, m);
                var lines = File.ReadAllLines(path);
                Assert.AreEqual(3, lines.Length, "one header + one row per round");
                Assert.AreEqual(string.Join(",", RoundMetrics.Columns), lines[0]);
                var cell = new ExperimentSettings { seed = 5, condition = Condition.C_M1, persona = PersonaKind.Betrayer, scarcity = Scarcity.High };
                CollectionAssert.Contains(RoundMetrics.ExistingKeys(path), cell.CellKey);
            }
            finally { File.Delete(path); }
        }
    }
}
