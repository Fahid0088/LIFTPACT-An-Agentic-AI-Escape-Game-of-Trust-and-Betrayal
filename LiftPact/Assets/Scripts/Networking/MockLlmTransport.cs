using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace LiftPact.Networking
{
    /// <summary>
    /// An in-process stand-in for the backend (PlayMode tests): answers in the backend's JSON shapes after a few
    /// frames, or fails like a dead server. Handlers per path can be replaced by a test. Not used in normal play.
    /// </summary>
    public class MockLlmTransport : ILlmTransport
    {
        /// <summary>Simulates a killed backend: every request fails with "connection refused" (status 0).</summary>
        public bool Offline { get; set; }
        public int DelayFrames { get; set; } = 2;
        public List<(string path, string json)> Requests { get; } = new List<(string, string)>();
        public Dictionary<string, Func<string, string>> Handlers { get; } = new Dictionary<string, Func<string, string>>();

        public MockLlmTransport()
        {
            Handlers["/health"] = _ => JsonUtility.ToJson(new HealthResponse { status = "ok", provider = "unity-mock", gameplayModel = "mock", promptVersion = "mock" });
            Handlers["/v1/agent/decide"] = json =>
            {
                var ctx = JsonUtility.FromJson<AgentContext>(json);
                var pick = ctx.legalActions.FirstOrDefault(a => a.description.StartsWith("Give")) ?? ctx.legalActions.First();
                return JsonUtility.ToJson(new DecideResponse
                {
                    decision = new AgentDecision
                    {
                        spokenDialogue = "", internalIntent = "socialize", selectedActionId = pick.id, shortDecisionReason = "mock",
                        confidence = 0.6f, candidateActions = { new CandidateOut { legalActionId = pick.id, rationale = "mock" } },
                    },
                    meta = Meta("/v1/agent/decide"),
                });
            };
            Handlers["/v1/dialogue/respond"] = _ => JsonUtility.ToJson(new DialogueResponse
            {
                turn = new DialogueTurnOut { reply = "I hear you.", internalIntent = "socialize" }, meta = Meta("/v1/dialogue/respond"),
            });
            Handlers["/v1/promise/extract"] = json =>
            {
                var r = JsonUtility.FromJson<ExtractPromiseRequest>(json);
                return Json.Null(JsonUtility.ToJson(new ExtractPromiseResponse
                {
                    extraction = new PromiseExtraction { isPromise = false, promisorId = r.speakerId, promiseeId = r.listenerId },
                    meta = Meta("/v1/promise/extract"),
                }), "consequent", "antecedent");
            };
            Handlers["/v1/claim/extract"] = _ => JsonUtility.ToJson(new ExtractClaimResponse { extraction = new ClaimExtraction(), meta = Meta("/v1/claim/extract") });
        }

        public static CallMeta Meta(string endpoint) => new CallMeta
        {
            requestId = "mock_" + Guid.NewGuid().ToString("N").Substring(0, 8), endpoint = endpoint, provider = "unity-mock",
            model = "mock", promptVersion = "mock", validation = "ok", inputTokens = 100, outputTokens = 20,
        };

        public async Awaitable<HttpResult> Send(string method, string path, string json, float timeoutSeconds, CancellationToken ct)
        {
            Requests.Add((path, json));
            float started = Time.realtimeSinceStartup;
            for (int i = 0; i < DelayFrames; i++)
            {
                if (ct.IsCancellationRequested) return new HttpResult { cancelled = true, error = "cancelled" };
                await Awaitable.NextFrameAsync();
            }
            float ms = (Time.realtimeSinceStartup - started) * 1000f;
            if (Offline) return new HttpResult { status = 0, error = "Cannot connect to destination host", latencyMs = ms };
            if (!Handlers.TryGetValue(path, out var handler)) return new HttpResult { status = 404, error = "HTTP/1.1 404 Not Found", latencyMs = ms };
            return new HttpResult { ok = true, status = 200, body = handler(json), latencyMs = ms };
        }

        /// <summary>JsonUtility can't write null objects; the backend does ("consequent": null).</summary>
        public static class Json
        {
            public static string Null(string json, params string[] fields)
            {
                foreach (var f in fields)
                {
                    int i = json.IndexOf($"\"{f}\":{{", StringComparison.Ordinal);
                    if (i < 0) continue;
                    int start = i + f.Length + 3, depth = 0, end = start;
                    for (; end < json.Length; end++)
                    {
                        if (json[end] == '{') depth++;
                        else if (json[end] == '}' && --depth == 0) break;
                    }
                    json = json.Substring(0, start) + "null" + json.Substring(end + 1);
                }
                return json;
            }
        }
    }
}
