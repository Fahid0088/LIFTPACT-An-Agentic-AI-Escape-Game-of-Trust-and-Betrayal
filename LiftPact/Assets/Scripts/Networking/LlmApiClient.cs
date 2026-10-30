using System;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Networking;

namespace LiftPact.Networking
{
    /// <summary>One HTTP exchange with the backend (raw JSON; no secrets ever pass through Unity).</summary>
    public class HttpResult
    {
        public bool ok;
        public long status;
        public string body;
        public string error;
        public bool timedOut, cancelled;
        public float latencyMs;
    }

    /// <summary>How JSON reaches the backend: UnityWebRequest in the game, an in-process fake in tests.</summary>
    public interface ILlmTransport
    {
        Awaitable<HttpResult> Send(string method, string path, string json, float timeoutSeconds, CancellationToken ct);
    }

    /// <summary>
    /// UnityWebRequest + Awaitable: runs on the main thread (WebGL-safe, no threads), polls once per frame,
    /// aborts on cancellation (one token per conversation) and on the timeout.
    /// </summary>
    public class UnityWebRequestTransport : ILlmTransport
    {
        private readonly Func<string> baseUrl;

        public UnityWebRequestTransport(Func<string> baseUrl) => this.baseUrl = baseUrl;

        public async Awaitable<HttpResult> Send(string method, string path, string json, float timeoutSeconds, CancellationToken ct)
        {
            float started = Time.realtimeSinceStartup;
            using var req = new UnityWebRequest(baseUrl().TrimEnd('/') + path, method);
            if (json != null)
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                req.SetRequestHeader("Content-Type", "application/json");
            }
            req.downloadHandler = new DownloadHandlerBuffer();
            req.timeout = Mathf.Max(1, Mathf.CeilToInt(timeoutSeconds));

            var op = req.SendWebRequest();
            while (!op.isDone)
            {
                if (ct.IsCancellationRequested)
                {
                    req.Abort();
                    return new HttpResult { cancelled = true, error = "cancelled", latencyMs = Ms(started) };
                }
                await Awaitable.NextFrameAsync();
            }

            var result = new HttpResult
            {
                status = req.responseCode, body = req.downloadHandler?.text, latencyMs = Ms(started),
                ok = req.result == UnityWebRequest.Result.Success && req.responseCode >= 200 && req.responseCode < 300,
            };
            if (!result.ok)
            {
                result.error = req.error ?? $"HTTP {req.responseCode}";
                result.timedOut = result.error.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  result.error.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            return result;
        }

        private static float Ms(float since) => (Time.realtimeSinceStartup - since) * 1000f;
    }

    /// <summary>A typed backend answer: the parsed body plus transport facts (latency, raw text, error).</summary>
    public class LlmResult<T> where T : class
    {
        public bool ok;
        public T value;
        public string error;
        public string raw;
        public long status;
        public float latencyMs;
        public bool timedOut, cancelled;
    }

    /// <summary>
    /// Typed client for the LIFTPACT backend (backend/contract/schema.json). Every method returns a result, never throws:
    /// any failure (offline, timeout, HTTP error, malformed JSON) comes back as ok = false so the caller can fall back.
    /// </summary>
    public class LlmApiClient
    {
        private readonly ILlmTransport transport;
        public float TimeoutSeconds { get; set; }

        public LlmApiClient(ILlmTransport transport, float timeoutSeconds = 10f)
        {
            this.transport = transport;
            TimeoutSeconds = timeoutSeconds;
        }

        public Awaitable<LlmResult<HealthResponse>> Health(CancellationToken ct) => Call<HealthResponse>("GET", "/health", null, ct);
        public Awaitable<LlmResult<DecideResponse>> Decide(AgentContext c, CancellationToken ct) => Call<DecideResponse>("POST", "/v1/agent/decide", c, ct);
        public Awaitable<LlmResult<DialogueResponse>> Respond(DialogueRequest r, CancellationToken ct) => Call<DialogueResponse>("POST", "/v1/dialogue/respond", r, ct);
        public Awaitable<LlmResult<ExtractPromiseResponse>> ExtractPromise(ExtractPromiseRequest r, CancellationToken ct) => Call<ExtractPromiseResponse>("POST", "/v1/promise/extract", r, ct);
        public Awaitable<LlmResult<ExtractClaimResponse>> ExtractClaim(ExtractClaimRequest r, CancellationToken ct) => Call<ExtractClaimResponse>("POST", "/v1/claim/extract", r, ct);
        public Awaitable<LlmResult<ProbeResponse>> Probe(ProbeRequest r, CancellationToken ct) => Call<ProbeResponse>("POST", "/v1/agent/probe", r, ct);

        public async Awaitable<LlmResult<T>> Call<T>(string method, string path, object body, CancellationToken ct) where T : class
        {
            var result = new LlmResult<T>();
            HttpResult http;
            try { http = await transport.Send(method, path, body != null ? JsonUtility.ToJson(body) : null, TimeoutSeconds, ct); }
            catch (Exception ex) { result.error = "transport: " + ex.Message; return result; }

            result.status = http.status;
            result.raw = http.body;
            result.latencyMs = http.latencyMs;
            result.timedOut = http.timedOut;
            result.cancelled = http.cancelled;
            if (!http.ok) { result.error = http.error ?? "request failed"; return result; }
            try
            {
                result.value = JsonUtility.FromJson<T>(http.body);
                result.ok = result.value != null;
                if (!result.ok) result.error = "empty response";
            }
            catch (Exception ex) { result.error = "malformed response: " + ex.Message; }
            return result;
        }
    }
}
