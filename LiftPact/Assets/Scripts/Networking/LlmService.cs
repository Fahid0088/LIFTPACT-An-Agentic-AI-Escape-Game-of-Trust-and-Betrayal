using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Decision;
using LiftPact.Core;

namespace LiftPact.Networking
{
    /// <summary>One backend call as Unity saw it (logged as "llm_call"; T2 cost / latency come from these lines).</summary>
    [Serializable]
    public class LlmCallRecord
    {
        public float gameTime;
        public string endpoint, agentId, trigger, priority, condition, framing;
        public bool ok, fallback, timedOut, cancelled;
        public long status;
        public float clientLatencyMs, backendLatencyMs;
        public string requestId, provider, model, validation, fallbackReason, error;
        public int inputTokens, outputTokens;
        public float costUsd;
    }

    /// <summary>Per-round LLM statistics (T2 smoke run, Inspector).</summary>
    public class LlmRoundStats
    {
        public bool enabled, backendAvailable;
        public int calls, ok, fallbacks, failures, decideCalls, dialogueCalls, extractCalls;
        public int refusals;
        public float p50Ms, p95Ms, costUsd;
        public int inputTokens, outputTokens;
        public string provider, model;
    }

    /// <summary>
    /// The game's single door to the LLM backend: health check, typed client, budget, call log, per-NPC advisors.
    /// Enabled in normal play when BackendConfig.enabledInPlay is set, and in experiments when llmEnabled is set.
    /// Offline (backend not running, kill switch, budget spent) everything falls back to the offline brain at once.
    /// No API key ever exists on this side.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public class LlmService : MonoBehaviour
    {
        public static LlmService Instance { get; private set; }

        /// <summary>Tests: replaces UnityWebRequest (set before the scene loads).</summary>
        public static Func<ILlmTransport> TransportOverride { get; set; }
        /// <summary>Tests / tools: force the service on (true) or off (false) regardless of config.</summary>
        public static bool? EnabledOverride { get; set; }
        /// <summary>Tests / tools: talk to this base URL instead of the configured one.</summary>
        public static string BaseUrlOverride { get; set; }

        [SerializeField] private BackendConfig config;

        public BackendConfig Config => config;
        public LlmApiClient Client { get; private set; }
        public LlmBudgetManager Budget { get; private set; }
        public bool Enabled { get; private set; }
        public bool Healthy { get; private set; }
        public bool Available => Enabled && Healthy;
        public string Status { get; private set; } = "starting";
        public HealthResponse LastHealth { get; private set; }
        public IReadOnlyList<LlmCallRecord> Calls => calls;
        public string BaseUrl { get; private set; }
        /// <summary>The longest an NPC should wait for a decide answer (real seconds): queue + request + margin.</summary>
        public float DecisionWaitSeconds => Client.TimeoutSeconds + Budget.MaxQueueSeconds * 2f + 2f;

        private readonly List<LlmCallRecord> calls = new List<LlmCallRecord>();
        private readonly Dictionary<string, LlmAdvisor> advisors = new Dictionary<string, LlmAdvisor>();
        private readonly Dictionary<string, List<DialogueLine>> transcripts = new Dictionary<string, List<DialogueLine>>();
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private float nextHealthCheck, nextWire;
        private bool checking, alive = true;

        public void Configure(BackendConfig backend) => config = backend;

        private void Awake()
        {
            Instance = this;
            if (config == null) config = BackendConfig.CreateRuntimeDefault();
            var exp = Experiment.Current;
            Enabled = EnabledOverride ?? (exp != null ? exp.llmEnabled : config.enabledInPlay);
            BaseUrl = !string.IsNullOrEmpty(BaseUrlOverride) ? BaseUrlOverride
                    : exp != null && !string.IsNullOrEmpty(exp.backendUrl) ? exp.backendUrl : config.baseUrl;
            var transport = TransportOverride != null ? TransportOverride() : new UnityWebRequestTransport(() => BaseUrl);
            Client = new LlmApiClient(transport, config.timeoutSeconds);
            Budget = new LlmBudgetManager(() => RoundManager.Instance != null ? RoundManager.Instance.GameTime : Time.time, () => Time.realtimeSinceStartup)
            {
                MaxConcurrent = config.maxConcurrentCalls, AgentCooldown = config.agentCooldownSeconds, RoundCap = config.maxCallsPerRound,
                MaxQueueSeconds = config.maxQueueSeconds, CostCapUsd = exp != null ? config.experimentBudgetUsd : config.gameplayBudgetUsd,
            };
            Status = Enabled ? "checking the backend…" : "off (offline brain only)";
            Wanted = Enabled;
            if (exp == null && Application.platform == RuntimePlatform.WebGLPlayer && string.IsNullOrEmpty(BaseUrlOverride))
            {
                Enabled = false;          // until StreamingAssets/backend.json says where the backend is
                Status = "reading backend.json…";
                StartCoroutine(LoadWebSettings());
            }
        }

        /// <summary>The player wants the AI (normal play with the backend on). False = offline by design, so no "quieter" notice.</summary>
        public bool Wanted { get; private set; }
        /// <summary>At least one health check has finished.</summary>
        public bool Checked { get; private set; }
        /// <summary>The AI should be on but isn't (offline, kill switch, budget spent, busy): the game says so in-world.</summary>
        public bool Degraded => Wanted && Checked && !Available;

        private System.Collections.IEnumerator LoadWebSettings()
        {
            var url = Application.streamingAssetsPath + "/" + WebBackendSettings.FileName;
            using var request = UnityEngine.Networking.UnityWebRequest.Get(url);
            yield return request.SendWebRequest();
            WebBackendSettings settings = null;
            if (request.result == UnityEngine.Networking.UnityWebRequest.Result.Success)
            {
                try { settings = JsonUtility.FromJson<WebBackendSettings>(request.downloadHandler.text); }
                catch (Exception) { settings = null; }
            }
            if (settings != null && settings.enabled && !string.IsNullOrEmpty(settings.baseUrl))
            {
                BaseUrl = settings.baseUrl;
                Enabled = true;
                Status = "checking the backend…";
            }
            else
            {
                Wanted = false;
                Status = "off (no backend configured: offline brain only)";
            }
        }

        private void OnDestroy()
        {
            alive = false;
            lifetime.Cancel();
            Budget?.Flush("scene ended");
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (!Enabled) return;
            if (!Healthy && !checking && Time.realtimeSinceStartup >= nextHealthCheck) _ = CheckHealth();
            Budget.Pump();
            if (Time.realtimeSinceStartup >= nextWire)
            {
                nextWire = Time.realtimeSinceStartup + 0.5f;
                foreach (var a in AgentController.All)
                    if (a != null && a.Brain != null && a.Brain.Advisor == null) a.Brain.Advisor = AdvisorFor(a);
            }
        }

        public LlmAdvisor AdvisorFor(AgentController agent)
        {
            if (agent == null) return null;
            if (!advisors.TryGetValue(agent.AgentId, out var adv)) advisors[agent.AgentId] = adv = new LlmAdvisor(this, agent);
            return adv;
        }

        public LlmAdvisor AdvisorFor(string agentId) => agentId != null && advisors.TryGetValue(agentId, out var a) ? a : null;

        private async Awaitable CheckHealth()
        {
            checking = true;
            var r = await Client.Health(lifetime.Token);
            checking = false;
            if (!alive) return;
            LastHealth = r.value;
            Checked = true;
            Healthy = r.ok && r.value != null && r.value.status == "ok" && !r.value.killSwitch && !r.value.degraded;
            Status = Healthy ? $"online · {r.value.provider} · {r.value.gameplayModel}" :
                     r.ok && r.value != null && r.value.killSwitch ? "kill switch on (offline brain only)" :
                     r.ok && r.value != null && r.value.degraded ? "budget spent or busy (offline brain only)" : $"offline ({r.error}) — offline brain only";
            if (!Healthy) nextHealthCheck = Time.realtimeSinceStartup + config.healthRetrySeconds;
            else if (r.value.local)
            {
                Budget.MaxConcurrent = config.localMaxConcurrentCalls;
                Budget.AgentCooldown = config.localAgentCooldownSeconds;
                Client.TimeoutSeconds = config.localTimeoutSeconds;
                Status += " (local model: one call at a time)";
            }
            RoundManager.Instance?.Logger.LogMessage("llm", $"backend {BaseUrl}: {Status}");
        }

        // ------------------------------------------------------------------ sessions + transcripts

        public LlmSession SessionFor(string agentId)
        {
            var exp = Experiment.Current;
            var round = RoundManager.Instance;
            return new LlmSession
            {
                // Experiments key their resume cache on the cell; normal play gets a random id per round, nothing else.
                sessionId = exp != null ? $"{(round != null ? round.FilePrefix : "round")}_{agentId}" : $"{(round != null ? round.SessionId : "round")}_{agentId}",
                runId = exp?.runId ?? "",
                runKind = exp != null ? "experiment" : "gameplay",
                modelTier = config.modelTier,
                condition = (exp?.condition ?? Condition.C).ToString(),
                promiseFraming = exp != null && !string.IsNullOrEmpty(exp.promiseFraming) ? exp.promiseFraming : config.promiseFraming,
            };
        }

        /// <summary>The player ↔ NPC dialogue so far (the dialogue UI appends to it; contexts send the last 6 lines).</summary>
        public List<DialogueLine> Transcript(string npcId)
        {
            if (!transcripts.TryGetValue(npcId, out var t)) transcripts[npcId] = t = new List<DialogueLine>();
            return t;
        }

        // ------------------------------------------------------------------ calls

        /// <summary>
        /// Queues one backend call through the budget. False = refused now (offline, cap, cooldown): onDone is NOT called.
        /// True = onDone is called exactly once, later (also when the call is dropped or fails).
        /// </summary>
        public bool Enqueue<T>(string endpoint, string agentId, LlmPriority priority, bool inConversation, string trigger,
                               Func<CancellationToken, Awaitable<LlmResult<T>>> call, Func<T, CallMeta> meta,
                               Action<LlmResult<T>, LlmCallRecord> onDone, CancellationToken ct = default) where T : class
        {
            if (!Available) return false;
            var session = SessionFor(agentId);
            var rec = new LlmCallRecord
            {
                endpoint = endpoint, agentId = agentId, trigger = trigger, priority = priority.ToString(),
                condition = session.condition, framing = session.promiseFraming,
            };
            var job = new LlmBudgetManager.Job
            {
                agentId = agentId, endpoint = endpoint, priority = priority, inConversation = inConversation,
                start = done => _ = Run(call, meta, onDone, done, rec, ct),
                dropped = reason =>
                {
                    rec.error = reason;
                    if (alive) onDone(new LlmResult<T> { error = reason }, rec);
                },
            };
            return Budget.TryEnqueue(job, out _);
        }

        private async Awaitable Run<T>(Func<CancellationToken, Awaitable<LlmResult<T>>> call, Func<T, CallMeta> meta,
                                       Action<LlmResult<T>, LlmCallRecord> onDone, Action<float> done, LlmCallRecord rec,
                                       CancellationToken ct) where T : class
        {
            LlmResult<T> res;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
            try { res = await call(linked.Token); }
            catch (Exception ex) { res = new LlmResult<T> { error = "exception: " + ex.Message }; }

            var m = res.ok && res.value != null ? meta(res.value) : null;
            rec.gameTime = RoundManager.Instance != null ? RoundManager.Instance.GameTime : 0f;
            rec.ok = res.ok;
            rec.status = res.status;
            rec.timedOut = res.timedOut;
            rec.cancelled = res.cancelled;
            rec.clientLatencyMs = res.latencyMs;
            rec.error = res.error;
            if (m != null)
            {
                rec.requestId = m.requestId; rec.provider = m.provider; rec.model = m.model; rec.validation = m.validation;
                rec.fallback = m.fallback; rec.fallbackReason = m.fallbackReason; rec.backendLatencyMs = m.latencyMs;
                rec.inputTokens = m.inputTokens; rec.outputTokens = m.outputTokens; rec.costUsd = m.costUsd;
            }
            done(rec.costUsd);
            if (!alive) return;
            calls.Add(rec);
            RoundManager.Instance?.Logger.Log("llm_call", rec);
            // Kill switch, today's budget spent, or the shared limit reached: play offline until a later health check says otherwise.
            if (m != null && m.fallback && m.fallbackReason != null &&
                (m.fallbackReason.StartsWith("kill_switch") || m.fallbackReason.StartsWith("daily_budget") || m.fallbackReason.StartsWith("busy")))
            {
                Healthy = false;
                Status = $"{m.fallbackReason} (offline brain only)";
                nextHealthCheck = Time.realtimeSinceStartup + 60f;
            }
            // Connection refused / DNS: the backend went away. Stop calling until a health check succeeds.
            if (!res.ok && !res.cancelled && res.status == 0 && !res.timedOut) { Healthy = false; Status = $"offline ({res.error})"; nextHealthCheck = Time.realtimeSinceStartup + 2f; }
            try { onDone(res, rec); }
            catch (Exception ex) { Debug.LogWarning($"[LIFTPACT] LLM callback failed: {ex.Message}"); }
        }

        // ------------------------------------------------------------------ statistics

        public LlmRoundStats RoundStats()
        {
            var s = new LlmRoundStats { enabled = Enabled, backendAvailable = Healthy, refusals = Budget?.Refusals.Values.Sum() ?? 0 };
            var done = calls.Where(c => !c.cancelled).ToList();
            s.calls = done.Count;
            s.ok = done.Count(c => c.ok && !c.fallback);
            s.fallbacks = done.Count(c => c.ok && c.fallback);
            s.failures = done.Count(c => !c.ok);
            s.decideCalls = done.Count(c => c.endpoint == "decide");
            s.dialogueCalls = done.Count(c => c.endpoint == "dialogue");
            s.extractCalls = done.Count(c => c.endpoint.StartsWith("extract"));
            s.costUsd = done.Sum(c => c.costUsd);
            s.inputTokens = done.Sum(c => c.inputTokens);
            s.outputTokens = done.Sum(c => c.outputTokens);
            var lat = done.Where(c => c.ok).Select(c => c.clientLatencyMs).OrderBy(x => x).ToList();
            s.p50Ms = Percentile(lat, 0.5f);
            s.p95Ms = Percentile(lat, 0.95f);
            s.provider = done.LastOrDefault(c => c.provider != null)?.provider ?? LastHealth?.provider;
            s.model = done.LastOrDefault(c => c.model != null)?.model ?? LastHealth?.gameplayModel;
            return s;
        }

        /// <summary>Nearest-rank percentile (0 for an empty list).</summary>
        public static float Percentile(List<float> sorted, float q)
        {
            if (sorted.Count == 0) return 0f;
            int rank = Mathf.Clamp(Mathf.CeilToInt(q * sorted.Count) - 1, 0, sorted.Count - 1);
            return sorted[rank];
        }

        public static string StatsCsvHeader =>
            "runId,seed,condition,persona,scarcity,llmEnabled,backendAvailable,provider,model,calls,ok,fallbacks,failures,refusals," +
            "decideCalls,dialogueCalls,extractCalls,p50Ms,p95Ms,inputTokens,outputTokens,costUsd,roundSeconds";

        public static string StatsCsvRow(ExperimentSettings e, int seed, LlmRoundStats s, float roundSeconds)
        {
            string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            return string.Join(",", e.runId, seed, e.condition, e.persona, e.scarcity, s.enabled, s.backendAvailable, s.provider ?? "",
                               s.model ?? "", s.calls, s.ok, s.fallbacks, s.failures, s.refusals, s.decideCalls, s.dialogueCalls,
                               s.extractCalls, F(s.p50Ms), F(s.p95Ms), s.inputTokens, s.outputTokens, s.costUsd.ToString("0.######", CultureInfo.InvariantCulture),
                               F(roundSeconds));
        }
    }
}
