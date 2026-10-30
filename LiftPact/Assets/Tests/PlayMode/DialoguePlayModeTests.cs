using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using LiftPact.Agents;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.Networking;
using LiftPact.UI;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Phase 7 in the real scene with an in-process mock backend:
    ///   a conversation → a pact sealed from dialogue (DSL, monitor attached) → the NPC acts through the validator;
    ///   the backend dying mid-conversation → fallback barks, no exceptions; a backend that never existed → offline play.
    /// </summary>
    public class DialoguePlayModeTests
    {
        private const string Player = CharacterIdentity.PlayerId;
        private MockLlmTransport mock;

        [SetUp]
        public void SetUp()
        {
            mock = new MockLlmTransport();
            LlmService.TransportOverride = () => mock;
            LlmService.EnabledOverride = true;
            RoundManager.SeedOverride = 4242;
            LlmBudgetManager.ResetProcessSpend();
        }

        [TearDown]
        public void TearDown()
        {
            if (DialogueController.IsOpen) DialogueController.Instance.Close("test end");
            LlmService.TransportOverride = null;
            LlmService.EnabledOverride = null;
            LlmService.BaseUrlOverride = null;
            RoundManager.SeedOverride = null;
        }

        private static IEnumerator Until(Func<bool> condition, float seconds, string what)
        {
            float limit = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < limit) yield return null;
            Assert.IsTrue(condition(), "timed out waiting for: " + what);
        }

        private static IEnumerator LoadScene()
        {
            SceneManager.LoadScene("Hotel_Greybox");
            yield return null;
            yield return null;
        }

        /// <summary>The NPC that trusts the player most, with the player placed right in front of it, dialogue open.</summary>
        private static IEnumerator OpenWithFriendliestNpc(Action<AgentController> done)
        {
            var npc = AgentController.All.Where(a => a.Brain != null)
                                     .OrderByDescending(a => a.Relationships.Trust(Player).Expectation).ThenBy(a => a.AgentId).First();
            var player = UnityEngine.Object.FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None).First(c => c.CharacterId == Player);
            var cc = player.GetComponent<CharacterController>();
            cc.enabled = false;
            player.transform.position = npc.transform.position + npc.transform.forward * 1.2f;
            cc.enabled = true;
            Assert.IsTrue(DialogueController.Instance.Open(npc), "dialogue opens");
            var world = RoundManager.Instance.World;
            yield return Until(() => world.GetCharacterRoom(Player) != null && world.GetCharacterRoom(Player) == world.GetCharacterRoom(npc.AgentId), 3f, "player and NPC in the same room");
            done(npc);
        }

        private static string LastNpcLine(AgentController npc) =>
            LlmService.Instance.Transcript(npc.AgentId).LastOrDefault(l => l.speakerId == npc.AgentId)?.text;

        [UnityTest]
        public IEnumerator Conversation_SealsAPact_AndTheNpcActsThroughTheValidator()
        {
            mock.Handlers["/v1/promise/extract"] = json =>
            {
                var r = JsonUtility.FromJson<ExtractPromiseRequest>(json);
                var x = new PromiseExtraction { isPromise = r.speakerId == Player, verifiable = r.speakerId == Player, promisorId = r.speakerId, promiseeId = r.listenerId, confidence = 0.9f };
                if (x.verifiable)
                    x.consequent = new CommitmentTermOut { type = "GIVE", itemId = "elevator_fuse", deadline = new DeadlineOut { kind = "BeforeEvent", eventType = "ElevatorOperational" } };
                string body = JsonUtility.ToJson(new ExtractPromiseResponse { extraction = x, meta = MockLlmTransport.Meta("/v1/promise/extract") });
                return MockLlmTransport.Json.Null(body, x.verifiable ? new[] { "antecedent" } : new[] { "consequent", "antecedent" });
            };
            yield return LoadScene();
            yield return Until(() => LlmService.Instance != null && LlmService.Instance.Available, 5f, "mock backend healthy");

            AgentController npc = null;
            yield return OpenWithFriendliestNpc(x => npc = x);
            var dlg = DialogueController.Instance;
            Assert.AreEqual(Player, npc.Brain.ConversationPartner, "the NPC stays in the conversation");
            Assert.IsTrue(dlg.View.panel.gameObject.activeSelf, "the themed panel is visible");

            _ = dlg.PlayerTurn("I'll give you the elevator fuse before the elevator is fixed.", extract: true);
            yield return Until(() => !dlg.Busy, 10f, "the turn to finish");
            Assert.AreEqual("I hear you.", LastNpcLine(npc), "the NPC replied through /dialogue/respond");
            Assert.IsTrue(dlg.View.CardOpen, "a verifiable promise shows the Seal-the-pact card");
            StringAssert.Contains("GIVE(elevator_fuse", dlg.View.cardDsl.text);

            dlg.View.cardConfirm.onClick.Invoke();
            var promises = RoundManager.Instance.Promises;
            var p = promises.All.Last(x => x.promisorId == Player && x.promiseeId == npc.AgentId);
            Assert.AreEqual(PromiseSource.LlmExtracted, p.source);
            Assert.AreEqual(CommitmentType.GIVE, p.consequent.type);
            Assert.AreEqual(PromiseStatus.Active, p.status, $"{npc.AgentId} accepted (gain {npc.Brain.LastPromiseGain:0.00})");
            Assert.IsTrue(promises.IsMonitored(p), "an engine monitor is attached (VOW M1)");
            Assert.AreSame(p, dlg.LastPact);

            yield return Until(() => npc.Brain.Records.Any(r => r.llmRequested && r.conversationPartner == Player), 5f, "the NPC's conversation decision");
            var rec = npc.Brain.Records.Last(r => r.llmRequested && r.conversationPartner == Player);
            Assert.IsTrue(rec.llmUsed, rec.fallbackReason);
            Assert.IsTrue(rec.steps.Count > 0, "the chosen action went through the executor (validator first)");
            Assert.IsFalse(rec.steps.Any(s => s.request.StartsWith("MoveTo")), "it doesn't walk away mid-conversation");

            var paths = mock.Requests.Select(r => r.path).ToList();
            CollectionAssert.IsSubsetOf(new[] { "/v1/promise/extract", "/v1/claim/extract", "/v1/dialogue/respond", "/v1/agent/decide" }, paths);

            // The next decision's context contains the sealed pact (from the NPC's own knowledge: it is a party to it).
            yield return Until(() => !npc.Brain.AwaitingLlm, 5f, "the first decision to finish");
            int before = mock.Requests.Count(r => r.path == "/v1/agent/decide");
            npc.Brain.DecideInConversation("conversation: after the pact");
            yield return Until(() => mock.Requests.Count(r => r.path == "/v1/agent/decide") > before, 5f, "a second decide call");
            var decide = JsonUtility.FromJson<AgentContext>(mock.Requests.Last(r => r.path == "/v1/agent/decide").json);
            Assert.AreEqual(npc.AgentId, decide.agentId);
            Assert.AreEqual("C", decide.condition);
            Assert.IsTrue(decide.legalActions.Count > 0);
            Assert.IsTrue(decide.promises.Any(x => x.id == p.promiseId && x.verifiability == "verifiable"), "the new pact is in its context");

            dlg.Close();
            Assert.IsNull(npc.Brain.ConversationPartner);
            Assert.IsFalse(DialogueController.IsOpen);
        }

        [UnityTest]
        public IEnumerator BackendDiesMidConversation_FallbackBarks_NoExceptions()
        {
            yield return LoadScene();
            yield return Until(() => LlmService.Instance != null && LlmService.Instance.Available, 5f, "mock backend healthy");
            AgentController npc = null;
            yield return OpenWithFriendliestNpc(x => npc = x);
            var dlg = DialogueController.Instance;

            _ = dlg.PlayerTurn("Hello there.", extract: true);
            yield return Until(() => !dlg.Busy, 10f, "first turn");
            Assert.AreEqual("I hear you.", LastNpcLine(npc));

            mock.Offline = true; // the backend process is killed
            _ = dlg.PlayerTurn("Are you still there?", extract: true);
            yield return Until(() => !dlg.Busy, 10f, "second turn");
            string bark = LastNpcLine(npc);
            Assert.IsFalse(string.IsNullOrEmpty(bark));
            Assert.AreNotEqual("I hear you.", bark, "an in-character fallback bark");
            yield return Until(() => !LlmService.Instance.Available, 3f, "the service notices the backend is gone");

            _ = dlg.PlayerTurn("What do you know about the elevator fuse?", extract: true);
            yield return Until(() => !dlg.Busy, 10f, "third turn (offline)");
            Assert.IsFalse(string.IsNullOrEmpty(LastNpcLine(npc)), "offline answers come from the NPC's own knowledge");
            Assert.IsTrue(npc.Brain.Records.Last().conversationPartner == Player, "the brain still decided (offline)");
            dlg.Close();
        }

        [UnityTest]
        public IEnumerator NoBackend_RealHttp_GameStaysPlayable()
        {
            LlmService.TransportOverride = null;                 // real UnityWebRequest…
            LlmService.BaseUrlOverride = "http://127.0.0.1:9";   // …to a port where nothing listens
            yield return LoadScene();
            yield return Until(() => LlmService.Instance != null && LlmService.Instance.Status.StartsWith("offline"), 15f, "health check fails");
            Assert.IsFalse(LlmService.Instance.Available);
            AgentController npc = null;
            yield return OpenWithFriendliestNpc(x => npc = x);
            var dlg = DialogueController.Instance;
            _ = dlg.PlayerTurn("Have you seen the maintenance key?", extract: true);
            yield return Until(() => !dlg.Busy, 5f, "an offline turn");
            Assert.IsFalse(string.IsNullOrEmpty(LastNpcLine(npc)));
            Assert.AreEqual(0, LlmService.Instance.Calls.Count, "no calls are made to an offline backend");
            dlg.Close();
        }
    }
}
