using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LiftPact.Agents;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Phase 5 acceptance with the LLM disabled: let the five NPCs run on their own for ~4 game minutes (no player
    /// input) and measure what they do. Logs the numbers used in DEVELOPMENT_STATUS (decisions per minute, etc.).
    /// </summary>
    public class AutonomyPlayModeTests
    {
        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            RoundManager.SeedOverride = null;
        }

        private struct RunStats { public int repairs, trades, claims, lies, hides, asks, rejected; public float perMinute; public string line; }

        private static IEnumerator RunSeed(int seed, System.Action<RunStats> done)
        {
            RoundManager.SeedOverride = seed;
            SceneManager.LoadScene("Hotel_Greybox");
            yield return null;
            yield return null;

            var round = RoundManager.Instance;
            Time.timeScale = 10f;
            float end = Time.realtimeSinceStartup + 30f; // ≈ 240 game seconds
            while (Time.realtimeSinceStartup < end && round.GameTime < 240f) yield return null;
            Time.timeScale = 1f;

            var history = round.Events.History;
            bool Npc(string id) => id != null && id.StartsWith("npc_");
            var brains = AgentController.All.Where(a => a.Brain != null).ToList();
            string saboteur = round.Setup.saboteurId;
            var st = new RunStats
            {
                repairs = history.Count(e => e.type == WorldEventType.RepairCompleted && Npc(e.actorId)),
                trades = history.Count(e => e.type == WorldEventType.ItemGiven && Npc(e.actorId) && Npc(e.targetId)),
                claims = history.Count(e => e.type == WorldEventType.ClaimShared && Npc(e.actorId)),
                lies = history.Count(e => e.type == WorldEventType.ClaimShared && Npc(e.actorId) && !round.Exchange.GetClaim(e.claimId).engineTruth),
                hides = history.Count(e => e.type == WorldEventType.ItemDropped && e.actorId == saboteur),
                asks = brains.Sum(a => a.Brain.Records.Count(r => r.action != null && r.action.Contains("RequestItem"))),
                rejected = history.Count(e => e.type == WorldEventType.ActionRejected && Npc(e.actorId)),
                perMinute = brains.Sum(a => a.Brain.DecisionCount) / (float)brains.Count / (round.GameTime / 60f),
            };
            string suspect = saboteur == null ? "-" : brains.Where(a => a.AgentId != saboteur)
                .Select(a => $"{a.AgentId}:{a.Relationships.Suspicion(saboteur):0}%").Aggregate((x, y) => x + " " + y);
            st.line = $"seed {seed}: t={round.GameTime:0}s flags=[{string.Join(",", round.World.Flags)}] npc repairs={st.repairs} " +
                      $"npc→npc trades={st.trades} deal promises={round.Promises.All.Count(p => p.source == PromiseSource.NpcDeal)} asks={st.asks} " +
                      $"claims={st.claims} false claims={st.lies} saboteur={saboteur} hides={st.hides} rejected={st.rejected} " +
                      $"decisions/min/NPC={st.perMinute:0.0} suspicion of saboteur: {suspect}";
            Debug.Log("[LIFTPACT TEST] AUTONOMY " + st.line);
            done(st);
        }

        [UnityTest]
        public IEnumerator NpcsRepairTradeAndGossip_OnTheirOwn()
        {
            var all = new System.Collections.Generic.List<RunStats>();
            foreach (int seed in new[] { 4242, 777, 2026 })
                yield return RunSeed(seed, s => all.Add(s));

            Assert.GreaterOrEqual(all.Sum(s => s.repairs), 1, "NPCs should help with at least one repair");
            Assert.IsTrue(all.All(s => s.claims >= 1), "NPCs should gossip in every run");
            Assert.IsTrue(all.All(s => s.perMinute > 1f), "agents keep deciding");
            Debug.Log($"[LIFTPACT TEST] AUTONOMY total: repairs={all.Sum(s => s.repairs)} trades={all.Sum(s => s.trades)} asks={all.Sum(s => s.asks)} " +
                      $"hides={all.Sum(s => s.hides)} lies={all.Sum(s => s.lies)}");
        }

        /// <summary>
        /// Phase 5B: the same NPC-only rounds (no persona) under Low and High scarcity, through the experiment
        /// director. Reports NPC↔NPC trades for both; the numbers go into DEVELOPMENT_STATUS as measured.
        /// </summary>
        [UnityTest]
        public IEnumerator NpcTrades_LowVersusHighScarcity()
        {
            string dir = ExperimentRound.TempDir();
            var rows = new System.Collections.Generic.List<Experiments.RoundMetrics>();
            try
            {
                foreach (var scarcity in new[] { Scarcity.Low, Scarcity.High })
                foreach (int seed in new[] { 4242, 777, 2026 })
                    yield return ExperimentRound.Run(new ExperimentSettings
                    {
                        condition = Condition.C, persona = PersonaKind.None, scarcity = scarcity, seed = seed,
                        roundSeconds = 240f, timeScale = 10f, outputDir = dir, runId = "autonomy"
                    }, d => rows.Add(d.Result));
            }
            finally { ExperimentRound.Cleanup(dir); }

            foreach (var r in rows)
                Debug.Log($"[LIFTPACT TEST] SCARCITY {r.scarcity} seed {r.seed}: npc→npc trades={r.npcTrades} sales={r.npcSales} deals={r.deals} " +
                          $"repairs={r.repairsNpc} claims={r.claimsNpc} t={r.gameSeconds:0}s ({r.endReason}) start={r.startingItems} shared={r.sharedDemandAgents}");
            Debug.Log($"[LIFTPACT TEST] SCARCITY totals: Low trades={rows.Where(r => r.scarcity == "Low").Sum(r => r.npcTrades)} " +
                      $"High trades={rows.Where(r => r.scarcity == "High").Sum(r => r.npcTrades)} (sales {rows.Where(r => r.scarcity == "High").Sum(r => r.npcSales)})");
            Assert.AreEqual(6, rows.Count);
            Assert.IsTrue(rows.All(r => r.decisionsPerMinPerNpc > 1f), "agents keep deciding");
        }
    }
}
