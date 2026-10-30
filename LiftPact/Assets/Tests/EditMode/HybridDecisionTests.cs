using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using LiftPact.Agents;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Decision;
using LiftPact.Agents.Promises;
using LiftPact.Networking;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Phase 7: the LLM proposes, the policy selects, the engine validates. Covers the merge (offline / llm / both),
    /// the w_llm bonus, illegal ids, failures → fallbackUsed, budget refusals, the game-clock guard, utility-based pact
    /// acceptance, the LLM budget manager and the engine-side honesty audit of spoken claims.
    /// </summary>
    public class HybridDecisionTests
    {
        private LlmHarness h;

        [SetUp] public void SetUp() => h = new LlmHarness();
        [TearDown] public void TearDown() => h.Dispose();

        private static LlmAdvice Advice(LlmDecisionRequest req, AgentTool tool, string spoken = "", System.Func<AgentActionRequest, bool> where = null)
        {
            var a = req.legalActions.First(x => x.tool == tool && (where == null || where(x)));
            return new LlmAdvice
            {
                ok = true, selectedActionId = a.legalActionId, spokenDialogue = spoken, intent = "socialize", shortDecisionReason = "test",
                requestId = "req_test", provider = "fake", model = "fake-1", validation = "ok", latencyMs = 42f, inputTokens = 300, outputTokens = 40,
                candidates = { new LlmCandidateAdvice { legalActionId = a.legalActionId, rationale = "because" } },
            };
        }

        private DecisionRecord Trigger(AgentBrain brain, string trigger)
        {
            int before = brain.DecisionCount;
            brain.Notify(trigger);
            h.clock += 2f;
            brain.Tick();
            return brain.DecisionCount > before ? brain.Records.Last() : null;
        }

        [Test]
        public void SocialTrigger_MergesTheLlmPick_AndThePolicyCanChooseIt()
        {
            var marco = h.AddNpc("npc_marco", "Lobby");
            h.gt.wLlm = 5f; // a strong preference makes the choice deterministic for the test
            var adv = new LlmHarness.FakeAdvisor { answer = req => Advice(req, AgentTool.Speak, "Watch the fuse, everyone.") };
            marco.Advisor = adv;

            var r = Trigger(marco, "betrayal news: Kade broke a promise");
            Assert.IsNotNull(r);
            Assert.AreEqual(1, adv.requests);
            Assert.IsTrue(r.llmRequested && r.llmUsed && !r.fallbackUsed);
            Assert.AreEqual("req_test", r.llmRequestId);
            Assert.AreEqual("fake-1", r.llmModel);
            Assert.AreEqual(300, r.llmInputTokens);
            Assert.AreEqual("test", r.llmShortReason);
            var llm = r.candidates.Single(c => c.source == "llm");
            Assert.IsTrue(llm.terms.Any(t => t.name == "llm" && t.value > 4.9f), "w_llm bonus is an explicit utility term");
            Assert.IsTrue(r.choseLlmSelection);
            Assert.IsTrue(r.steps.Any(s => s.ok && s.request.StartsWith("Speak(")), "the engine validated and executed it");
            Assert.AreSame(r, adv.reported, "the advisor hears the outcome");
            Assert.IsTrue(r.candidates.Any(c => c.source == "offline"), "offline candidates are still in the set");
        }

        [Test]
        public void LlmPickMatchingAnOfflinePlan_IsMarkedBoth()
        {
            var marco = h.AddNpc("npc_marco", "Lobby");
            // The LLM's Wait has the same first step as an offline idle plan (Wander / Wait here): that plan becomes "both"
            // and gets the bonus instead of a duplicate candidate.
            marco.Advisor = new LlmHarness.FakeAdvisor { answer = req => Advice(req, AgentTool.Wait) };
            var r = Trigger(marco, "important claim: something");
            var both = r.candidates.FirstOrDefault(c => c.source == "both");
            Assert.IsNotNull(both, string.Join("; ", r.candidates.Select(c => c.label + "/" + c.source)));
            StringAssert.StartsWith("Wait(", both.plan[0]);
            Assert.IsTrue(both.terms.Any(t => t.name == "llm"));
            Assert.IsFalse(r.candidates.Any(c => c.source == "llm"), "no duplicate LLM-only candidate");
        }

        [Test]
        public void IllegalOrStaleIds_AreIgnored()
        {
            var marco = h.AddNpc("npc_marco", "Lobby");
            marco.Advisor = new LlmHarness.FakeAdvisor
            {
                answer = req => new LlmAdvice
                {
                    ok = true, selectedActionId = "a999", candidates = { new LlmCandidateAdvice { legalActionId = "a999", rationale = "made up" } },
                }
            };
            var r = Trigger(marco, "betrayal news: x");
            Assert.IsTrue(r.llmUsed);
            Assert.IsFalse(r.candidates.Any(c => c.source != "offline"), "an id outside the legal list never becomes a candidate");
            Assert.IsFalse(r.choseLlmSelection);
        }

        [Test]
        public void FailedAdvice_FallsBackToTheOfflineBrain()
        {
            var marco = h.AddNpc("npc_marco", "Lobby");
            marco.Advisor = new LlmHarness.FakeAdvisor { answer = _ => LlmAdvice.Failed("timeout") };
            var r = Trigger(marco, "betrayal news: x");
            Assert.IsTrue(r.llmRequested);
            Assert.IsFalse(r.llmUsed);
            Assert.IsTrue(r.fallbackUsed);
            Assert.AreEqual("timeout", r.fallbackReason);
            Assert.IsTrue(r.candidates.All(c => c.source == "offline"));
            Assert.GreaterOrEqual(r.chosen, 0);
        }

        [Test]
        public void BudgetRefusal_AndRoutineTriggers_StayOffline()
        {
            var marco = h.AddNpc("npc_marco", "Lobby");
            var adv = new LlmHarness.FakeAdvisor { refuse = true };
            marco.Advisor = adv;
            var r = Trigger(marco, "betrayal news: x");
            Assert.IsFalse(r.llmRequested, "a refused call is not a fallback; the offline brain just decides");
            adv.refuse = false;
            adv.answer = req => Advice(req, AgentTool.Wait);
            h.clock += 3f;
            var routine = Trigger(marco, "memory: saw something");
            Assert.AreEqual(0, adv.requests, "non-social triggers never call the LLM");
            Assert.IsFalse(routine.llmRequested);
            Assert.IsNull(AgentBrain.SocialPriority("timer"));
            Assert.AreEqual(LlmPriority.Conversation, AgentBrain.SocialPriority("conversation: hi"));
            Assert.AreEqual(LlmPriority.Betrayal, AgentBrain.SocialPriority("betrayal news: x"));
            Assert.AreEqual(LlmPriority.Routine, AgentBrain.SocialPriority("important claim: x"));
        }

        [Test]
        public void BetrayalNews_ReplacesAPendingRoutineTrigger_OnlyWithAnAdvisor()
        {
            var marco = h.AddNpc("npc_marco", "Lobby");
            var adv = new LlmHarness.FakeAdvisor { answer = req => LlmAdvice.Failed("x") };
            marco.Advisor = adv;
            marco.Notify("memory: saw a pickup");
            marco.Notify("betrayal news: Kade broke a promise");
            h.clock += 2f;
            marco.Tick();
            Assert.AreEqual(1, adv.requests);
            StringAssert.StartsWith("betrayal news", adv.lastRequest.trigger);

            var iris = h.AddNpc("npc_iris", "Lobby");   // offline: the first trigger wins, as in T1
            iris.Notify("memory: saw a pickup");
            iris.Notify("betrayal news: Kade broke a promise");
            h.clock += 2f;
            iris.Tick();
            StringAssert.StartsWith("memory", iris.Records.Last().trigger);
        }

        [Test]
        public void SlowAdvice_TheNpcWaits_ThenTheGameClockGuardDecidesOffline()
        {
            var marco = h.AddNpc("npc_marco", "Lobby");
            var adv = new LlmHarness.FakeAdvisor { deferred = true };
            marco.Advisor = adv;
            int before = marco.DecisionCount;
            marco.Notify("betrayal news: x");
            h.clock += 2f;
            marco.Tick();
            Assert.IsTrue(marco.AwaitingLlm);
            Assert.AreEqual(before, marco.DecisionCount, "no decision while it thinks");
            h.clock += 5f;
            marco.Tick();
            Assert.AreEqual(before, marco.DecisionCount, "still thinking (no timer decision)");
            h.clock += h.gt.llmMaxWaitSeconds;
            marco.Tick();
            Assert.IsFalse(marco.AwaitingLlm);
            var r = marco.Records.Last();
            Assert.IsTrue(r.fallbackUsed);
            StringAssert.Contains("in time", r.fallbackReason);
            int count = marco.DecisionCount;
            adv.pending(new LlmAdvice { ok = true });   // the late answer is ignored
            Assert.AreEqual(count, marco.DecisionCount);
        }

        [Test]
        public void TheGuard_WaitsAsLongAsTheAdvisorNeeds()
        {
            var marco = h.AddNpc("npc_marco", "Lobby");
            marco.Advisor = new LlmHarness.FakeAdvisor { deferred = true, MaxWaitSeconds = 40f };
            marco.Notify("betrayal news: x");
            h.clock += 2f;
            marco.Tick();
            h.clock += 30f;     // past llmMaxWaitSeconds (15), within the slow model's 40
            marco.Tick();
            Assert.IsTrue(marco.AwaitingLlm, "a slow local model gets its time");
            h.clock += 11f;
            marco.Tick();
            Assert.IsFalse(marco.AwaitingLlm);
            Assert.IsTrue(marco.Records.Last().fallbackUsed);
        }

        [Test]
        public void Budget_ShedsLoad_InsteadOfBuildingABacklog()
        {
            LlmBudgetManager.ResetProcessSpend();
            var c = new Clock();
            var b = new LlmBudgetManager(() => c.game, () => c.real) { MaxConcurrent = 1, MaxQueueSeconds = 6f, AgentCooldown = 0f };
            var started = new List<string>();
            var finish = new List<System.Action<float>>();
            b.TryEnqueue(Job("busy", LlmPriority.Routine, started, finish), out _);
            b.TryEnqueue(Job("routine", LlmPriority.Routine, started, finish), out _);
            b.TryEnqueue(Job("betrayal", LlmPriority.Betrayal, started, finish), out _);
            b.TryEnqueue(Job("talk", LlmPriority.Conversation, started, finish, "dialogue", true), out _);
            c.real = 7f;
            b.Pump();
            CollectionAssert.Contains(started, "dropped:routine");
            CollectionAssert.DoesNotContain(started, "dropped:betrayal");
            c.real = 13f;
            b.Pump();
            CollectionAssert.Contains(started, "dropped:betrayal");
            c.real = 300f;
            b.Pump();
            CollectionAssert.DoesNotContain(started, "dropped:talk");
            finish[0](0f);
            b.Pump();
            Assert.AreEqual("talk:Conversation", started.Last(), "a waiting player is never dropped");
        }

        [Test]
        public void InConversation_TheNpcDoesNotWalkAway()
        {
            var marco = h.AddNpc("npc_marco", "Lobby");
            marco.ConversationPartner = LlmHarness.Player;
            LlmDecisionRequest seen = null;
            marco.Advisor = new LlmHarness.FakeAdvisor { answer = req => { seen = req; return LlmAdvice.Failed("x"); } };
            marco.DecideInConversation("conversation: hello");
            Assert.IsNotNull(seen);
            Assert.AreEqual(LlmPriority.Conversation, seen.priority);
            Assert.IsFalse(seen.legalActions.Any(a => a.tool == AgentTool.MoveTo || a.tool == AgentTool.Wait));
            var r = marco.Records.Last();
            Assert.IsTrue(r.candidates.All(c => !c.plan.FirstOrDefault()?.StartsWith("MoveTo") ?? true), string.Join("; ", r.candidates.Select(c => c.label)));
            Assert.IsTrue(r.candidates.Any(c => c.label == "Keep talking"));
            Assert.AreEqual(LlmHarness.Player, r.conversationPartner);
        }

        [Test]
        public void Initiative_AnNpcWarnsThePlayerItTrusts_AndAsksToTalk()
        {
            var marco = h.AddNpc("npc_marco", "Storage");
            h.AddNpc("npc_kade", "Storage");
            h.world.SetCharacterRoom(LlmHarness.Player, "Storage");
            h.Befriend("npc_marco", LlmHarness.Player);
            Assert.IsTrue(h.world.TryPickUpItem("npc_kade", LlmHarness.Fuse, out _)); // Marco sees Kade take the fuse
            var requests = new List<ConversationRequest>();
            var ctx = h.Ctx();
            ctx.onRequestConversation = requests.Add;
            var dc = new DecisionContext
            {
                mind = marco.Mind, tools = ctx, validator = marco.Executor.Validator, self = "npc_marco", room = "Storage",
                peopleHere = h.world.GetCharactersInRoom("Storage"), now = h.clock, trigger = "test", rng = new System.Random(1)
            };
            var warn = CandidateGenerator.Generate(dc).FirstOrDefault(c => c.label.StartsWith("Warn you"));
            Assert.IsNotNull(warn, "a trusted player gets a warning about a thief");
            var exec = new AgentActionExecutor(ctx, "npc_marco", h.bodies["npc_marco"]);
            var step = warn.plan[0].Clone();
            step.agentId = "npc_marco";
            Assert.IsTrue(exec.Execute(step).ok);
            Assert.AreEqual(1, requests.Count);
            Assert.AreEqual("wants to warn you", requests[0].reason);

            h.gt.enableInitiative = false; // experiments: no initiative (needs a human)
            Assert.IsFalse(CandidateGenerator.Generate(dc).Any(c => c.label.StartsWith("Warn you")));
        }

        // ------------------------------------------------------------------ pacts (utility)

        [Test]
        public void RespondToPromise_IsUtilityBased()
        {
            var marco = h.AddNpc("npc_marco", "Lobby");
            h.Befriend("npc_marco", LlmHarness.Player);
            // A valuable, checkable promise from someone Marco trusts: accepted.
            var good = h.promises.Propose(LlmHarness.Player, "npc_marco", CommitmentTerm.Give(LlmHarness.Fuse), null, null, PromiseSource.PlayerUI, out _);
            Assert.IsTrue(marco.RespondToPromise(good, out var why), why);
            Assert.Greater(marco.LastPromiseGain, h.gt.dealMinGain);

            // Same promise, but Marco must first hand over the item his private objective tells him to keep: refused.
            var keeper = h.AddNpc("npc_iris", "Lobby", objective: h.Objective(ObjectivePredicate.HoldItemAtEnd, LlmHarness.Key));
            h.Befriend("npc_iris", LlmHarness.Player);
            h.world.AssignStartingItem(LlmHarness.Key, "npc_iris");
            var costly = h.promises.Propose(LlmHarness.Player, "npc_iris", CommitmentTerm.Meet("Lounge", Deadline.None()), CommitmentTerm.Give(LlmHarness.Key),
                                            null, PromiseSource.PlayerUI, out _);
            Assert.IsFalse(keeper.RespondToPromise(costly, out why), why);
            StringAssert.Contains("not worth", why);

            // Someone it distrusts: the trust gate refuses before utility.
            var kade = h.AddNpc("npc_kade", "Lobby");
            kade.Mind.Relationships.AddEvidence(LlmHarness.Player, 0f, 8f, "test");
            var p = h.promises.Propose(LlmHarness.Player, "npc_kade", CommitmentTerm.Give(LlmHarness.Fuse), null, null, PromiseSource.PlayerUI, out _);
            Assert.IsFalse(kade.RespondToPromise(p, out why));
            StringAssert.Contains("trust", why);
        }

        [Test]
        public void NpcProposals_NeedTheNpcsOwnOk()
        {
            var iris = h.AddNpc("npc_iris", "Lobby", objective: h.Objective(ObjectivePredicate.HoldItemAtEnd, LlmHarness.Key));
            Assert.IsFalse(iris.WouldPropose(CommitmentTerm.Give(LlmHarness.Key), null, LlmHarness.Player, out var g1), $"giving away her objective item: {g1}");
            Assert.IsTrue(iris.WouldPropose(CommitmentTerm.Meet("Lounge", Deadline.None()), null, LlmHarness.Player, out var g2), $"a cheap meeting: {g2}");
        }

        // ------------------------------------------------------------------ honesty audit (engine side)

        [Test]
        public void SpokenClaims_AreAuditedAsTruthfulMistakenOrLies()
        {
            h.AddNpc("npc_marco", "Lobby");
            h.AddNpc("npc_kade", "Storage");
            Assert.IsTrue(h.world.TryPickUpItem("npc_kade", LlmHarness.Fuse, out _));
            Claim C(string s, ClaimPredicate p, string o) => new Claim { subjectId = s, predicate = p, objectId = o, speakerId = "npc_marco" };

            Assert.AreEqual("truthful", h.exchange.AuditSpeech("npc_marco", C("npc_kade", ClaimPredicate.Holds, LlmHarness.Fuse), 0.2f, "test"));
            Assert.AreEqual("mistaken", h.exchange.AuditSpeech("npc_marco", C(LlmHarness.Player, ClaimPredicate.Holds, LlmHarness.Fuse), 0.8f, "test"));
            Assert.AreEqual("lie_told", h.exchange.AuditSpeech("npc_marco", C(LlmHarness.Player, ClaimPredicate.Holds, LlmHarness.Fuse), 0.1f, "test"));
            Assert.AreEqual(3, h.exchange.SpeechAudits.Count);
        }

        // ------------------------------------------------------------------ budget manager

        private class Clock { public float game, real; }

        private static LlmBudgetManager.Job Job(string agent, LlmPriority p, List<string> started, List<System.Action<float>> finish, string endpoint = "decide", bool conv = false) =>
            new LlmBudgetManager.Job
            {
                agentId = agent, priority = p, endpoint = endpoint, inConversation = conv,
                start = done => { started.Add(agent + ":" + p); finish.Add(done); },
                dropped = _ => started.Add("dropped:" + agent),
            };

        [Test]
        public void Budget_TwoInFlight_PriorityOrder_Cooldown_Caps()
        {
            LlmBudgetManager.ResetProcessSpend();
            var c = new Clock();
            var b = new LlmBudgetManager(() => c.game, () => c.real) { MaxConcurrent = 2, AgentCooldown = 15f, RoundCap = 6, CostCapUsd = 1f };
            var started = new List<string>();
            var finish = new List<System.Action<float>>();

            Assert.IsTrue(b.TryEnqueue(Job("a", LlmPriority.Routine, started, finish), out _));
            Assert.IsTrue(b.TryEnqueue(Job("b", LlmPriority.Routine, started, finish), out _));
            Assert.IsTrue(b.TryEnqueue(Job("c", LlmPriority.Routine, started, finish), out _));
            Assert.IsTrue(b.TryEnqueue(Job("d", LlmPriority.Conversation, started, finish, "dialogue", true), out _));
            Assert.AreEqual(2, b.Running, "at most two calls in flight");
            CollectionAssert.AreEqual(new[] { "a:Routine", "b:Routine" }, started);

            finish[0](0.01f);
            b.Pump();
            Assert.AreEqual("d:Conversation", started.Last(), "conversation jumps the queue");

            Assert.IsFalse(b.TryEnqueue(Job("a", LlmPriority.Betrayal, started, finish), out var why));
            Assert.AreEqual("agent cooldown", why);
            c.game += 16f;
            Assert.IsTrue(b.TryEnqueue(Job("a", LlmPriority.Betrayal, started, finish), out _), "cooldown over");
            Assert.IsTrue(b.TryEnqueue(Job("e", LlmPriority.Routine, started, finish, "dialogue", true), out _));
            Assert.IsFalse(b.TryEnqueue(Job("f", LlmPriority.Routine, started, finish, "dialogue", true), out why));
            Assert.AreEqual("round cap", why);

            c.real += 10f;
            b.Pump();
            Assert.IsTrue(started.Contains("dropped:c") || started.Contains("c:Routine"), "a routine job either ran or was dropped after waiting too long");
            Assert.AreEqual(1f, b.CostCapUsd);
            foreach (var f in finish.ToList()) f(2f);
            var b2 = new LlmBudgetManager(() => c.game, () => c.real) { CostCapUsd = 1f };
            Assert.IsFalse(b2.TryEnqueue(Job("z", LlmPriority.Conversation, started, finish, "dialogue", true), out why));
            Assert.AreEqual("budget cap", why, "the spend cap covers the whole process");
            LlmBudgetManager.ResetProcessSpend();
        }

        [Test]
        public void Percentile_NearestRank()
        {
            var xs = new List<float> { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100 };
            Assert.AreEqual(50f, LlmService.Percentile(xs, 0.5f));
            Assert.AreEqual(100f, LlmService.Percentile(xs, 0.95f));
            Assert.AreEqual(0f, LlmService.Percentile(new List<float>(), 0.5f));
        }
    }
}
