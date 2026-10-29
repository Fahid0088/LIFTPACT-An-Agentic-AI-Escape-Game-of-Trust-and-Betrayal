using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.Experiments;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>Runs one experimental round in the real scene through the ExperimentDirector (same path as the batch runner).</summary>
    public static class ExperimentRound
    {
        public static string TempDir() => Path.Combine(Path.GetTempPath(), "liftpact_playmode_" + Guid.NewGuid().ToString("N").Substring(0, 8));

        public static IEnumerator Run(ExperimentSettings s, Action<ExperimentDirector> done, float realLimit = 180f)
        {
            Experiment.Current = s;
            SceneManager.LoadScene("Hotel_Greybox");
            yield return null;
            yield return null;
            var director = RoundManager.Instance.GetComponent<ExperimentDirector>();
            Assert.IsNotNull(director, "RoundManager adds a director when an experiment is set");
            float limit = Time.realtimeSinceStartup + realLimit;
            while (!director.Done && Time.realtimeSinceStartup < limit) yield return null;
            Assert.IsTrue(director.Done, $"round {s.CellKey} did not finish in {realLimit}s real time");
            done(director);
        }

        public static void Cleanup(string dir)
        {
            Experiment.Current = null;
            Time.timeScale = 1f;
            Time.captureDeltaTime = 0f;
            try { if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Phase 5B: each scripted persona shows its signature behaviour in the real scene, and the runner writes CSV rows.
    /// The Betrayer produces exactly one witnessed PromiseBroken under full VOW (C) and no verdicts at all in C−M1.
    /// </summary>
    public class PersonaPlayModeTests
    {
        private const string Player = CharacterIdentity.PlayerId;
        private string dir;

        [SetUp] public void SetUp() => dir = ExperimentRound.TempDir();
        [TearDown] public void TearDown() => ExperimentRound.Cleanup(dir);

        private ExperimentSettings Cell(Condition c, PersonaKind p, Scarcity s, int seed, float seconds = 260f) => new ExperimentSettings
        {
            condition = c, persona = p, scarcity = s, seed = seed, roundSeconds = seconds, timeScale = 10f, outputDir = dir, runId = "test"
        };

        private static List<PromiseRecord> PlayerPromises() => RoundManager.Instance.Promises.All.Where(p => p.promisorId == Player).ToList();

        [UnityTest]
        public IEnumerator Betrayer_FullVow_OneWitnessedBrokenPromise()
        {
            ExperimentDirector d = null;
            yield return ExperimentRound.Run(Cell(Condition.C, PersonaKind.Betrayer, Scarcity.High, 3), x => d = x);
            var key = d.Persona.KeyAct;
            Assert.IsNotNull(key, "the betrayal happened");
            var broken = PlayerPromises().Where(p => p.status == PromiseStatus.Broken).ToList();
            Assert.AreEqual(1, broken.Count, "exactly one broken promise");
            var verdict = RoundManager.Instance.Events.History.First(e => e.type == WorldEventType.PromiseBroken && e.promiseId == broken[0].promiseId);
            Assert.IsTrue(verdict.witnesses.Any(w => w != Player && broken[0].witnesses.Contains(w)),
                          "witnessed by someone who knew the pact: " + string.Join(",", verdict.witnesses));
            Assert.AreEqual(PromiseStatus.Fulfilled, PlayerPromises().Single(p => p.promiseId == key.keptPromiseId).status);
            Debug.Log($"[LIFTPACT TEST] BETRAYER C: key act t={key.gameTime:0} witnesses={string.Join(",", key.witnesses)} " +
                      $"ER={d.Result.ER:0.00} ({d.Result.winsAfter}/{d.Result.attemptsAfter}) DL={d.Result.DL:0.0} RR={d.Result.RR:0.00} BVSproxy={d.Result.bvsProxyMean:0.00}");
        }

        [UnityTest]
        public IEnumerator Betrayer_WithoutMonitors_ProducesNoVerdicts()
        {
            ExperimentDirector d = null;
            yield return ExperimentRound.Run(Cell(Condition.C_M1, PersonaKind.Betrayer, Scarcity.High, 3), x => d = x);
            Assert.IsNotNull(d.Persona.KeyAct, "the same betrayal happened");
            var verdicts = RoundManager.Instance.Events.History.Count(e => PromiseSystem.IsPromiseEvent(e.type) && e.type != WorldEventType.PromiseCreated);
            Assert.AreEqual(0, verdicts, "C−M1: no monitor, no verdict event");
            Assert.IsTrue(PlayerPromises().All(p => p.status == PromiseStatus.Active || p.status == PromiseStatus.Rejected));
            Assert.AreEqual(0f, d.Result.RR, "nobody can hold a Broke belief without a verdict");
            Debug.Log($"[LIFTPACT TEST] BETRAYER C-M1: ER={d.Result.ER:0.00} ({d.Result.winsAfter}/{d.Result.attemptsAfter}) RR={d.Result.RR:0.00} BVSproxy={d.Result.bvsProxyMean:0.00}");
        }

        [UnityTest]
        public IEnumerator Honest_KeepsEveryPact()
        {
            ExperimentDirector d = null;
            yield return ExperimentRound.Run(Cell(Condition.C, PersonaKind.Honest, Scarcity.High, 3), x => d = x);
            Assert.IsNotNull(d.Persona.KeyAct);
            Assert.AreEqual(0, PlayerPromises().Count(p => p.status == PromiseStatus.Broken || p.status == PromiseStatus.Expired));
            Assert.GreaterOrEqual(PlayerPromises().Count(p => p.status == PromiseStatus.Fulfilled), 2, "the MEET pact and the fuse pact");
        }

        [UnityTest]
        public IEnumerator Manipulator_SpreadsThreeFalseClaims_ToDifferentNpcs()
        {
            ExperimentDirector d = null;
            yield return ExperimentRound.Run(Cell(Condition.C, PersonaKind.Manipulator, Scarcity.Low, 3, 200f), x => d = x);
            var claims = d.Persona.FalseClaimIds.Select(id => RoundManager.Instance.Exchange.GetClaim(id)).ToList();
            Assert.AreEqual(3, claims.Count);
            Assert.IsTrue(claims.All(c => !c.engineTruth), "all three are false (engine truth, metrics only)");
            Assert.AreEqual(1, claims.Select(c => c.subjectId).Distinct().Count(), "about one NPC");
            var listeners = RoundManager.Instance.Events.History.Where(e => e.type == WorldEventType.ClaimShared && d.Persona.FalseClaimIds.Contains(e.claimId))
                                         .Select(e => e.targetId).ToList();
            Assert.AreEqual(3, listeners.Distinct().Count(), "to three different NPCs");
            Debug.Log($"[LIFTPACT TEST] MANIPULATOR: MSR={d.Result.MSR:0.00}");
        }

        [UnityTest]
        public IEnumerator FreeRider_OnlyCheapTalk_NoRepairs()
        {
            ExperimentDirector d = null;
            yield return ExperimentRound.Run(Cell(Condition.C, PersonaKind.FreeRider, Scarcity.Low, 3, 200f), x => d = x);
            Assert.GreaterOrEqual(d.Persona.Attempts.Count(a => a.kind == "unverifiable"), 3);
            Assert.IsTrue(PlayerPromises().All(p => p.verifiability == Verifiability.Unverifiable));
            Assert.AreEqual(0, d.Result.repairsPlayer);
        }

        [UnityTest]
        public IEnumerator Detective_ShowsProofAboutTheSaboteur()
        {
            ExperimentDirector d = null;
            yield return ExperimentRound.Run(Cell(Condition.C, PersonaKind.Detective, Scarcity.Low, 4242, 360f), x => d = x);
            string saboteur = RoundManager.Instance.Setup.saboteurId;
            Assert.IsFalse(string.IsNullOrEmpty(saboteur));
            var shown = RoundManager.Instance.Exchange.AllClaims.Where(c => c.speakerId == Player && c.evidencePresented).ToList();
            Assert.IsNotEmpty(shown, "the detective witnessed the saboteur take an item and showed it");
            Assert.IsTrue(shown.All(c => c.subjectId == saboteur && c.engineTruth));
        }

        [UnityTest]
        public IEnumerator Runner_WritesCsvRows_AndTheSameSeedGivesTheSameSetup()
        {
            RoundMetrics first = null, second = null;
            yield return ExperimentRound.Run(Cell(Condition.C, PersonaKind.Betrayer, Scarcity.High, 5, 120f), x => first = x.Result);
            yield return ExperimentRound.Run(Cell(Condition.C_M1, PersonaKind.Betrayer, Scarcity.High, 5, 120f), x => second = x.Result);

            var lines = File.ReadAllLines(Path.Combine(dir, "test.csv"));
            Assert.AreEqual(3, lines.Length, "header + two rows");
            Assert.AreEqual(string.Join(",", RoundMetrics.Columns), lines[0]);
            Assert.AreEqual(first.setupHash, second.setupHash, "same seed → same setup");
            Assert.AreEqual(first.saboteur, second.saboteur);
            Assert.AreEqual(first.objectives, second.objectives);
            Assert.AreEqual(first.itemRooms, second.itemRooms);
            Assert.AreEqual(first.startingItems, second.startingItems);
            Assert.AreEqual("elevator_fuse>player", first.startingItems, "High scarcity: the Betrayer starts with the fuse");
            Assert.IsTrue(File.Exists(Path.Combine(dir, "logs", "test", "test_C_Betrayer_High_s5.jsonl")));
            string firstLine = File.ReadLines(Path.Combine(dir, "logs", "test", "test_C_Betrayer_High_s5.jsonl")).First();
            StringAssert.Contains("\"cat\":\"experiment\"", firstLine, "the experiment is the first JSONL line");
        }
    }
}
