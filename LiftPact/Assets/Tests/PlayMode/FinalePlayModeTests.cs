using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.Experiments;
using LiftPact.Finale;
using LiftPact.Networking;
using LiftPact.Player;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>Phase 8 in the real scene: the staged finale from the working elevator to the certificate, the sealed ending, and the runner's real BVS.</summary>
    public class FinalePlayModeTests
    {
        private string dir;

        [SetUp]
        public void SetUp()
        {
            dir = ExperimentRound.TempDir();
            LlmService.EnabledOverride = false;
            RoundManager.SeedOverride = 4242;
        }

        [TearDown]
        public void TearDown()
        {
            ExperimentRound.Cleanup(dir);
            LlmService.EnabledOverride = null;
            RoundManager.SeedOverride = null;
            RoundManager.RoundSecondsOverride = null;
            FirstPersonController.InputBlocked = false;
        }

        private static IEnumerator Until(Func<bool> condition, float seconds, string what)
        {
            float limit = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < limit) yield return null;
            Assert.IsTrue(condition(), "timed out waiting for: " + what);
        }

        [UnityTest]
        public IEnumerator ElevatorRuns_TheFinalePlaysThrough_ToTheCertificate()
        {
            SceneManager.LoadScene("Hotel_Greybox");
            yield return null;
            yield return null;
            var director = FinaleDirector.Instance;
            Assert.IsNotNull(director, "the scene has a finale director");
            Assert.AreEqual(FinaleStage.Running, director.Stage);
            RoundManager.Instance.World.MarkElevatorOperational();

            yield return Until(() => director.Stage == FinaleStage.Assembly, 3f, "assembly");
            Assert.IsTrue(AgentController.All.All(a => a.GetComponent<NpcBrainDriver>().InFinale), "the finale took the NPCs over");
            Assert.IsTrue(RoundManager.Instance.World.HasFlag(WorldFlags.VoteOpen), "the Vote tool is legal now");

            // Research-mode skips stand in for the player.
            float limit = Time.realtimeSinceStartup + 40f;
            while (director.Stage != FinaleStage.Results && Time.realtimeSinceStartup < limit)
            {
                director.SkipStep();
                yield return null;
            }
            Assert.AreEqual(FinaleStage.Results, director.Stage);

            var r = director.Result;
            Assert.AreEqual(5, r.voters);
            Assert.AreEqual(5, r.votes.Count);
            Assert.IsTrue(r.finaleReached);
            Assert.IsTrue(r.votes.All(v => v.features.Count > 0), "every vote has its evidence");
            Assert.IsTrue(r.seated.Count == 3, string.Join(",", r.seated));
            Assert.AreEqual(r.supportVotes >= r.quota, r.playerEscaped);
            Assert.AreEqual(5 + 5 + 20, RoundManager.Instance.Events.History.Count(e => e.type == WorldEventType.VoteCast), "player ballots, votes on the player, NPC ballots");
            Assert.IsTrue(director.View.ResultsVisible);
            StringAssert.Contains("WHY THEY VOTED", director.View.CertificateText);
            Assert.AreSame(r, FinaleEngine.Last);
        }

        [UnityTest]
        public IEnumerator FloorSeals_BeforeTheElevatorRuns_FailEnding()
        {
            RoundManager.RoundSecondsOverride = 3f;
            SceneManager.LoadScene("Hotel_Greybox");
            yield return null;
            yield return null;
            var director = FinaleDirector.Instance;
            yield return Until(() => director.Stage == FinaleStage.Results || director.Result != null, 8f, "the seal");
            float limit = Time.realtimeSinceStartup + 10f;
            while (director.Stage != FinaleStage.Results && Time.realtimeSinceStartup < limit)
            {
                director.SkipStep();
                yield return null;
            }
            Assert.AreEqual("sealed", director.Result.endReason);
            Assert.IsFalse(director.Result.finaleReached);
            Assert.IsEmpty(director.Result.votes);
            Assert.AreEqual(3, director.Result.repairsMissing.Count);
            Assert.AreEqual("THE FLOOR SEALED", director.View.CertificateTitle);
        }

        [UnityTest]
        public IEnumerator Runner_RecordsTheRealVote()
        {
            ExperimentDirector d = null;
            yield return ExperimentRound.Run(new ExperimentSettings
            {
                condition = Condition.C, persona = PersonaKind.Betrayer, scarcity = Scarcity.High, seed = 3, roundSeconds = 260f, timeScale = 10f, outputDir = dir, runId = "test"
            }, x => d = x);
            var r = FinaleEngine.Last;
            Assert.IsNotNull(r);
            Assert.AreEqual(5, r.votes.Count);
            Assert.AreEqual(r.supportVotes / 5f, d.Result.BVS, 1e-3);
            Assert.AreEqual(r.bvsMeanS, d.Result.bvsMeanS, 1e-3);
            Assert.AreEqual("Betrayer", r.persona);
            // Not exactly 1: Shapley also credits redundant evidence (a second rumour once trust has saturated).
            Assert.GreaterOrEqual(r.cefVow, 0.5f);
            Assert.GreaterOrEqual(r.cefTop1, 0.5f);
            var file = Directory.GetFiles(dir, "*_result.json", SearchOption.AllDirectories);
            Assert.AreEqual(1, file.Length, "one result JSON per round");
            StringAssert.Contains("\"votes\"", File.ReadAllText(file[0]));
            var csv = File.ReadAllLines(Path.Combine(dir, "test.csv"));
            StringAssert.Contains("BVS", csv[0]);
            Debug.Log($"[LIFTPACT TEST] Betrayer finale: {r.supportVotes}/5, top reason: {r.votes[0].reasons.FirstOrDefault()}");
        }
    }
}
