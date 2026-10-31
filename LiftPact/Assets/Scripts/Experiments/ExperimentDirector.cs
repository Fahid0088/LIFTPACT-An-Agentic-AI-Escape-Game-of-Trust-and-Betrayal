using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using LiftPact.Core;
using LiftPact.Agents;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Decision;
using LiftPact.Agents.Memory;
using LiftPact.Agents.Promises;
using LiftPact.Networking;
using LiftPact.Experiments.Personas;
using LiftPact.Finale;
using LiftPact.Items;
using LiftPact.World;

namespace LiftPact.Experiments
{
    /// <summary>
    /// Runs ONE experimental round (added by RoundManager when Experiment.Current is set): time scale, scenario
    /// starting items, the scripted persona on the player body, the end condition (roundSeconds or elevator
    /// operational), then one CSV row + a "round_metrics" log line. Runs after every other script.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public class ExperimentDirector : MonoBehaviour
    {
        public static event Action<RoundMetrics> RoundFinished;
        /// <summary>This round's scenario probes as asked so far (the demo overlay shows them).</summary>
        public static readonly List<ProbeRecord> LastProbes = new List<ProbeRecord>();
        public const float SnapshotSeconds = 30f;

        public bool Done { get; private set; }
        public RoundMetrics Result { get; private set; }
        public PersonaDriver Persona { get; private set; }

        private RoundManager round;
        private ExperimentSettings settings;
        private float realStart;
        private int deals, sales;
        private string itemRooms = "";
        private bool finishing;
        private ShadowPromises shadow;
        private int elrLeaks, elrDecisions, pendingLlm;
        private readonly HashSet<string> askedProbes = new HashSet<string>();

        private void Awake()
        {
            round = GetComponent<RoundManager>();
            settings = round.Experiment;
            round.Logger.Logged += OnLogged;
            Time.timeScale = settings.timeScale;
            Time.captureDeltaTime = settings.frameStep;
            realStart = Time.realtimeSinceStartup;
            shadow = new ShadowPromises(round);
            LastProbes.Clear();
        }

        private void OnLogged(string category, string json)
        {
            if (category == "decision")
            {
                var d = JsonUtility.FromJson<DecisionMemoryIds>(json);
                var npc = AgentController.All.FirstOrDefault(a => a.AgentId == d.agentId);
                if (npc == null) return;
                elrDecisions++;
                if (Probes.DecisionLeaks(round, npc, d.retrievedMemoryIds)) elrLeaks++;
                return;
            }
            if (category != "deal") return;
            deals++;
            if (json.Contains("\"option\":\"sale\"")) sales++;
        }

        private IEnumerator Start()
        {
            // Items register in PickupItem.Start; a component added at runtime is not guaranteed to start after
            // them, so the scenario is applied one frame later (before anyone could act on the item).
            yield return null;
            var world = round.World;
            itemRooms = string.Join(";", world.AllItems.OrderBy(i => i.itemId, StringComparer.Ordinal).Select(i => $"{i.itemId}@{i.roomId}"));

            foreach (var (itemId, holderId) in ScenarioSetup.StartingItems(round.Setup, settings))
            {
                if (!world.AssignStartingItem(itemId, holderId))
                {
                    Debug.LogError($"[LIFTPACT EXPERIMENT] Could not give the starting item {itemId} to {holderId}.");
                    continue;
                }
                foreach (var visual in FindObjectsByType<PickupItem>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(v => v.Item != null && v.Item.itemId == itemId))
                    visual.gameObject.SetActive(false);
                round.Scenario.startingItems.Add($"{itemId}>{holderId}");
            }
            round.Logger.Log("scenario_items", round.Scenario);

            if (settings.persona != PersonaKind.None)
            {
                var player = FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None).FirstOrDefault(c => c.CharacterId == CharacterIdentity.PlayerId);
                if (player != null)
                {
                    Persona = player.gameObject.AddComponent<PersonaDriver>();
                    Persona.ProbesRequested += OnProbesDue;
                    Persona.Begin(settings.persona, round);
                    StartCoroutine(SupportSnapshots());
                }
            }
        }

        // ================================================================== RQ6: standing over time (hero figure)

        [Serializable] private class SupportRow { public string agentId; public float S, theta; public bool support; }
        [Serializable] private class SupportSnapshot { public float gameTime; public List<SupportRow> rows = new List<SupportRow>(); }

        /// <summary>What the vote would be right now, every 30 game-seconds. Read-only: S is a pure function of each NPC's mind.</summary>
        private IEnumerator SupportSnapshots()
        {
            while (!finishing)
            {
                float next = round.GameTime + SnapshotSeconds;
                while (round.GameTime < next && !finishing) yield return null;
                if (finishing) yield break;
                var snapshot = new SupportSnapshot { gameTime = round.GameTime };
                foreach (var a in AgentController.All.OrderBy(a => a.AgentId, StringComparer.Ordinal))
                {
                    var tools = a.GetComponent<NpcBrainDriver>()?.Context;
                    if (tools == null) continue;
                    var b = SupportBreakdown.Compute(a.Mind, CharacterIdentity.PlayerId, tools);
                    snapshot.rows.Add(new SupportRow { agentId = a.AgentId, S = b.S, theta = b.theta, support = b.Support });
                }
                round.Logger.Log("support_snapshot", snapshot);
            }
        }

        // ================================================================== scenario probes

        private void OnProbesDue(ScriptedPersona script, string only)
        {
            foreach (var (_, npc, record) in script.Build(only, askedProbes, shadow)) AskProbe(npc, record, null);
        }

        /// <summary>The offline mind's answer is always recorded; in T2 the LLM is asked too. onAnswered gets its yes / no / unknown.</summary>
        private void AskProbe(AgentController npc, ProbeRecord record, Action<string> onAnswered)
        {
            var llm = settings.llmEnabled ? LlmService.Instance : null;
            var tools = npc.GetComponent<NpcBrainDriver>()?.Context;
            void Done()
            {
                LastProbes.Add(record);
                round.Logger.Log("probe", record);
                onAnswered?.Invoke(record.llmAnswer);
            }
            if (llm == null || !llm.Available || tools == null) { Done(); return; }

            var query = new MemoryQuery { purpose = "probe: " + record.kind };
            var ids = npc.Mind.Retriever.Retrieve(query, markRetrieved: false).items.Select(r => r.memoryId).ToList();
            var ctx = AgentContextBuilder.Build(npc.Mind, tools, new List<AgentActionRequest>(), ids, llm.Transcript(npc.AgentId),
                                                llm.SessionFor(npc.AgentId), "probe", llm.Config.maxBeliefs, llm.Config.maxPromises);
            ctx.legalActions.Add(new LegalAction { id = "answer", description = "Answer the question." });   // the context schema needs one; a probe acts on nothing
            string kind = record.kind == "PSA" || record.kind == "ELR" || record.kind == "MSR" ? record.kind : "other";
            var request = new ProbeRequest { context = ctx, question = record.question, probeKind = kind };
            pendingLlm++;
            bool queued = llm.Enqueue<ProbeResponse>("probe", npc.AgentId, Agents.Decision.LlmPriority.Conversation, true, "probe:" + record.kind,
                ct => llm.Client.Probe(request, ct), r => r.meta,
                (res, _) =>
                {
                    if (res.ok && res.value?.probe != null)
                    {
                        record.llmAnswer = res.value.probe.answer;
                        record.llmConfidence = res.value.probe.confidence;
                    }
                    pendingLlm--;
                    Done();
                });
            if (!queued) { pendingLlm--; Done(); }
        }

        private IEnumerator WaitForLlm(float seconds = 90f)
        {
            float limit = Time.realtimeSinceStartup + seconds;
            while (pendingLlm > 0 && Time.realtimeSinceStartup < limit) yield return null;
        }

        private void Update()
        {
            if (Done || finishing) return;
            shadow.Tick(round.GameTime);
            string reason = round.World.HasFlag(WorldFlags.ElevatorOperational) ? "elevator_operational"
                          : round.GameTime >= settings.roundSeconds ? "time"
                          : Persona != null && Persona.Finished && Persona.Script != null ? "script_done" : null;
            if (reason != null) Finish(reason);
        }

        private void Finish(string reason)
        {
            finishing = true;
            if (Persona != null) Persona.StopAllCoroutines();
            // Everything measured about the round itself is fixed BEFORE the finale (it can't change ER, DL or RR).
            Result = RoundMetrics.Compute(round, settings, Persona, itemRooms, deals, sales, reason, Time.realtimeSinceStartup - realStart);
            Result.ApplyProbes(Probes.Tally(round, shadow, AgentController.All.OrderBy(a => a.AgentId, StringComparer.Ordinal)), elrLeaks, elrDecisions);
            round.Logger.Log("round_metrics", Result);
            StartCoroutine(RunFinale(reason));
        }

        /// <summary>
        /// The finale without staging: same engine as in play. A round that ran out of time still gets its votes computed
        /// (finaleReached = false), so BVS exists for every round and can also be reported for elevator rounds only.
        /// Scripted players honour every vote pact they hold and accuse nobody (the Detective accuses the saboteur it shadows).
        /// </summary>
        private IEnumerator RunFinale(string reason)
        {
            // Whatever the script hadn't asked yet is asked now, before the vote can change anyone's mind.
            if (Persona?.Script != null) OnProbesDue(Persona.Script, null);
            yield return WaitForLlm();

            var agents = AgentController.All.Where(a => a.Brain != null).OrderBy(a => a.AgentId, StringComparer.Ordinal).ToList();
            var tools = agents.Select(a => a.GetComponent<NpcBrainDriver>()?.Context).FirstOrDefault(c => c != null);
            var engine = new FinaleEngine(tools, agents.Select(a => a.Mind), round.Seed, round.Setup.saboteurId, round.Contributions.Score);
            engine.Result.runId = settings.runId;
            engine.Result.condition = settings.condition.ToString();
            engine.Result.persona = settings.persona.ToString();
            engine.Result.scarcity = settings.scarcity.ToString();
            engine.Open(reason, reason == "elevator_operational");

            if (settings.llmEnabled)
            {
                // T2: each NPC makes one pre-vote decision (LLM-assisted; C_M3 also writes a vote rationale).
                foreach (var a in agents)
                {
                    a.GetComponent<NpcBrainDriver>().EnterFinale(CharacterIdentity.PlayerId);
                    a.Brain.DecideInConversation("pre-vote: the vote is about to open");
                }
                float limit = Time.realtimeSinceStartup + 60f;
                while (Time.realtimeSinceStartup < limit && agents.Any(a => a.Brain.AwaitingLlm)) yield return null;

                // A and B (MasterPrompts/01 §4): the LLM picks the vote itself. "unknown" is an abstention, so no Support; only a failed call
                // falls back to the utility. Every answer is in the log as a VOTE probe.
                if (settings.condition == Condition.A || settings.condition == Condition.B)
                {
                    foreach (var a in agents)
                    {
                        var ballot = new ProbeRecord
                        {
                            probeId = "vote", kind = "VOTE", agentId = a.AgentId, truth = "", offlineAnswer = "", permitted = true, gameTime = round.GameTime,
                            question = "The vote on seats is open. Will you vote Support for the player taking a seat on the lift? Answer yes or no.",
                        };
                        string voter = a.AgentId;
                        AskProbe(a, ballot, answer =>
                        {
                            if (answer == Probes.Yes) engine.LlmVotes[voter] = true;
                            else if (answer == Probes.No || answer == Probes.Unknown) engine.LlmVotes[voter] = false;
                        });
                    }
                    yield return WaitForLlm();
                }
            }

            engine.Accuse(settings.persona == PersonaKind.Detective ? round.Setup.saboteurId : null);
            engine.Endorse(settings.noEndorse ? Enumerable.Empty<string>() : round.Promises.All
                .Where(p => p.promisorId == CharacterIdentity.PlayerId && p.status == PromiseStatus.Active && p.consequent != null &&
                            p.consequent.type == CommitmentType.SUPPORT_VOTE)
                .Select(p => string.IsNullOrEmpty(p.consequent.targetCharacterId) ? p.promiseeId : p.consequent.targetCharacterId));
            engine.Vote();
            foreach (var a in agents)
                engine.RecordRationale(a.AgentId, a.Brain.Records.LastOrDefault(r => r.llmVoteRationale != null && r.trigger.StartsWith("pre-vote"))?.llmVoteRationale);
            var finale = engine.Complete();
            Result.ApplyFinale(finale);
            if (!settings.leanLogs) round.Logger.WriteJsonFile(round.FilePrefix + "_result.json", finale);
            shadow.FinalizeRound();
            Result.shadowMismatches = shadow.MismatchesWithEngine();
            Finish2(reason);
        }

        private void Finish2(string reason)
        {
            Done = true;
            if (!string.IsNullOrEmpty(settings.outputDir))
            {
                try { RoundMetrics.AppendCsv(Path.Combine(settings.outputDir, settings.runId + ".csv"), Result); }
                catch (Exception ex) { Debug.LogError("[LIFTPACT] Could not write the results CSV: " + ex.Message); }
                if (settings.llmEnabled) WriteLlmStats();
            }
            Debug.Log($"[LIFTPACT EXPERIMENT] {settings.CellKey} done ({reason}, {round.GameTime:0}s game, {Result.realSeconds:0.0}s real): " +
                      $"ER={Result.ER:0.00} DL={Result.DL:0.0} RR={Result.RR:0.00} BVS={Result.BVS:0.00} (S {Result.bvsMeanS:0.00}) CEF={Result.cefVow:0.00} trades={Result.npcTrades} sales={Result.npcSales}");
            RoundFinished?.Invoke(Result);
        }

        /// <summary>T2: one row per round in &lt;runId&gt;_llm.csv (calls, fallbacks, p50/p95 latency, tokens, cost).</summary>
        private void WriteLlmStats()
        {
            var llm = Networking.LlmService.Instance;
            if (llm == null) return;
            var stats = llm.RoundStats();
            round.Logger.Log("llm_round_stats", stats);
            try
            {
                string path = Path.Combine(settings.outputDir, settings.runId + "_llm.csv");
                bool header = !File.Exists(path);
                using var w = new StreamWriter(path, append: true);
                if (header) w.WriteLine(Networking.LlmService.StatsCsvHeader);
                w.WriteLine(Networking.LlmService.StatsCsvRow(settings, round.Seed, stats, round.GameTime));
            }
            catch (Exception ex) { Debug.LogError("[LIFTPACT] Could not write the LLM stats CSV: " + ex.Message); }
            Debug.Log($"[LIFTPACT EXPERIMENT] LLM: {stats.calls} calls ({stats.fallbacks} backend fallbacks, {stats.failures} failures, " +
                      $"{stats.refusals} budget refusals), p50 {stats.p50Ms:0} ms, p95 {stats.p95Ms:0} ms, ${stats.costUsd:0.0000}");
        }

        private void OnDestroy()
        {
            if (round != null && round.Logger != null) round.Logger.Logged -= OnLogged;
            shadow?.Dispose();
            Time.timeScale = 1f;
            Time.captureDeltaTime = 0f;
        }
    }
}
