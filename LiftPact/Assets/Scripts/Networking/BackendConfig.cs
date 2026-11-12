using UnityEngine;

namespace LiftPact.Networking
{
    /// <summary>
    /// StreamingAssets/backend.json in a Web build: where the hosted backend is. Read at start, so the address can be changed in
    /// the uploaded files without rebuilding. Empty or missing = the offline brain only. Never holds a key.
    /// </summary>
    [System.Serializable]
    public class WebBackendSettings
    {
        public const string FileName = "backend.json";
        public string baseUrl = "";
        public bool enabled;
    }

    /// <summary>
    /// Where the LLM backend runs and how much Unity may use it. Holds NO keys: the backend reads its provider key from
    /// its own environment (backend/.env). Create via Assets ▸ Create ▸ LiftPact ▸ Backend Config (Data/BackendConfig.asset).
    /// </summary>
    [CreateAssetMenu(menuName = "LiftPact/Backend Config", fileName = "BackendConfig")]
    public class BackendConfig : ScriptableObject
    {
        [Tooltip("Base URL of the FastAPI backend (uvicorn app.main:app --port 8000).")]
        public string baseUrl = "http://127.0.0.1:8000";
        [Tooltip("Use the backend during normal play. Without it (or when it is offline) the offline brain runs alone.")]
        public bool enabledInPlay = true;
        [Tooltip("Per-request timeout (seconds).")]
        public float timeoutSeconds = 10f;
        [Tooltip("Seconds between health checks while the backend is unreachable.")]
        public float healthRetrySeconds = 20f;

        [Header("Budget (Unity side; the backend enforces its own caps too)")]
        public int maxConcurrentCalls = 2;
        [Tooltip("Game seconds between two decide calls of one NPC outside a conversation.")]
        public float agentCooldownSeconds = 15f;
        public int maxCallsPerRound = 250;
        [Tooltip("Routine requests waiting longer than this (real seconds) are dropped (the offline brain decides).")]
        public float maxQueueSeconds = 6f;
        [Tooltip("Spending cap for normal play in this process (USD; local models cost 0).")]
        public float gameplayBudgetUsd = 2f;
        [Tooltip("Spending cap for an experiment process (USD), mirrors the backend's BUDGET_EXPERIMENT_USD.")]
        public float experimentBudgetUsd = 10f;

        [Header("Slow local models (the backend's /health says local = true)")]
        [Tooltip("A local model answers one call at a time; a second one would only wait behind it.")]
        public int localMaxConcurrentCalls = 1;
        public float localTimeoutSeconds = 25f;
        [Tooltip("Game seconds between two decide calls of one NPC: five NPCs mustn't ask faster than the model answers.")]
        public float localAgentCooldownSeconds = 30f;

        [Header("Context")]
        [Tooltip("verified = engine-checked promises are labelled as such; unverifiable = all promises shown as cheap talk.")]
        public string promiseFraming = "verified";
        [Tooltip("gameplay = fast model; strong = replication model.")]
        public string modelTier = "gameplay";
        public int maxBeliefs = 8;
        public int maxPromises = 8;

        public static BackendConfig CreateRuntimeDefault()
        {
            var c = CreateInstance<BackendConfig>();
            c.name = "BackendConfig (runtime default)";
            return c;
        }
    }
}
