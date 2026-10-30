using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using LiftPact.Agents.Promises;
using LiftPact.Networking;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>
    /// Phase 7 contract tests: the C# mirror matches backend/contract (Pydantic is the source of truth). Field parity
    /// against fields.json (exported by python -m app.export_schema), and the backend's own sample responses
    /// (produced by the real FastAPI app with the mock provider) deserialise into the C# types.
    /// </summary>
    public class ContractTests
    {
        [Serializable] private class FieldsFile { public string promptVersion; public List<ModelFields> models = new List<ModelFields>(); }
        [Serializable] private class ModelFields { public string name; public List<string> fields = new List<string>(); public List<string> required = new List<string>(); }

        private static string Contract(string file) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "backend", "contract", file));

        private static string Read(string file)
        {
            string path = Contract(file);
            Assert.IsTrue(File.Exists(path), $"missing {path}: run `python -m app.export_schema` in backend/");
            return File.ReadAllText(path);
        }

        [Test]
        public void EveryContractModel_HasAnExactCSharpMirror()
        {
            var file = JsonUtility.FromJson<FieldsFile>(Read("fields.json"));
            Assert.Greater(file.models.Count, 25);
            var asm = typeof(AgentContext).Assembly;
            var problems = new List<string>();
            foreach (var m in file.models)
            {
                var type = asm.GetType("LiftPact.Networking." + m.name);
                if (type == null) { problems.Add($"{m.name}: no C# type"); continue; }
                var mine = type.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.Name).ToList();
                var missing = m.fields.Except(mine).ToList();
                var extra = mine.Except(m.fields).ToList();
                if (missing.Count > 0) problems.Add($"{m.name}: C# lacks {string.Join(", ", missing)}");
                if (extra.Count > 0) problems.Add($"{m.name}: C# has extra {string.Join(", ", extra)} (the backend forbids extra fields)");
            }
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        [Test]
        public void DecideSample_Deserialises()
        {
            var r = JsonUtility.FromJson<DecideResponse>(Read("samples/decide.response.json"));
            Assert.AreEqual("a1", r.decision.selectedActionId);
            Assert.AreEqual(1, r.decision.candidateActions.Count);
            Assert.AreEqual("a1", r.decision.candidateActions[0].legalActionId);
            Assert.AreEqual("wait", r.decision.internalIntent);
            Assert.AreEqual("mock", r.meta.provider);
            Assert.AreEqual("ok", r.meta.validation);
            Assert.IsFalse(r.meta.fallback);
            Assert.Greater(r.meta.inputTokens, 0);
        }

        [Test]
        public void DecideRequestSample_RoundTripsThroughTheCSharpContext()
        {
            var ctx = JsonUtility.FromJson<AgentContext>(Read("samples/decide.request.json"));
            Assert.AreEqual("npc_marco", ctx.agentId);
            Assert.AreEqual("C", ctx.condition);
            Assert.AreEqual("verified", ctx.promiseFraming);
            Assert.AreEqual("Marco Reyes", ctx.profile.displayName);
            Assert.AreEqual("witnessed", ctx.memories[0].source);
            Assert.AreEqual("elevator_fuse", ctx.beliefs[0].@object);
            Assert.AreEqual(14, ctx.relationships[0].trust);
            Assert.AreEqual("promisee", ctx.promises[0].role);
            Assert.AreEqual(2, ctx.legalActions.Count);
            string again = JsonUtility.ToJson(ctx);
            StringAssert.Contains("\"object\":\"elevator_fuse\"", again, "the C# keyword field @object serialises as 'object'");
            StringAssert.Contains("\"legalActions\":[{\"id\":\"a1\"", again);
        }

        [Test]
        public void DialogueAndProbeSamples_Deserialise()
        {
            var d = JsonUtility.FromJson<DialogueResponse>(Read("samples/dialogue.response.json"));
            Assert.IsFalse(string.IsNullOrWhiteSpace(d.turn.reply));
            Assert.IsNotNull(d.meta.requestId);
            var p = JsonUtility.FromJson<ProbeResponse>(Read("samples/probe.response.json"));
            CollectionAssert.Contains(new[] { "yes", "no", "unknown" }, p.probe.answer);
        }

        [Test]
        public void PromiseSamples_DistinguishSetAndNullTerms()
        {
            var v = JsonUtility.FromJson<ExtractPromiseResponse>(Read("samples/promise_verifiable.response.json")).extraction;
            Assert.IsTrue(v.isPromise && v.verifiable);
            Assert.IsTrue(v.consequent.IsSet);
            Assert.AreEqual("SUPPORT_VOTE", v.consequent.type);
            Assert.AreEqual("GIVE", v.antecedent.type);
            Assert.AreEqual("maintenance_key", v.antecedent.itemId);
            Assert.AreEqual("None", v.consequent.deadline.kind);

            var none = JsonUtility.FromJson<ExtractPromiseResponse>(Read("samples/promise_none.response.json")).extraction;
            Assert.IsFalse(none.isPromise);
            Assert.IsTrue(none.consequent == null || !none.consequent.IsSet, "JSON null must not look like a term");
            Assert.IsTrue(none.antecedent == null || !none.antecedent.IsSet);

            var u = JsonUtility.FromJson<ExtractPromiseResponse>(Read("samples/promise_unverifiable.response.json")).extraction;
            Assert.IsTrue(u.isPromise);
            Assert.IsFalse(u.verifiable);
        }

        [Test]
        public void ClaimSample_Deserialises()
        {
            var c = JsonUtility.FromJson<ExtractClaimResponse>(Read("samples/claim.response.json")).extraction;
            Assert.IsTrue(c.claims.Any(x => x.subject == "npc_kade" && x.predicate == "IsSaboteur"));
            Assert.IsTrue(c.claims.Any(x => x.subject == "npc_iris" && x.predicate == "Holds" && x.@object == "security_keycard"));
        }

        [Test]
        public void ExtractionMapper_BuildsEngineTerms_FromTheSample()
        {
            var bus = new WorldEventBus(() => 100f);
            var world = new WorldState(bus);
            world.RegisterCharacter("player", "You");
            world.RegisterCharacter("npc_marco", "Marco Reyes");
            world.RegisterItem("maintenance_key", "Maintenance Key", false, "Lobby");
            var v = JsonUtility.FromJson<ExtractPromiseResponse>(Read("samples/promise_verifiable.response.json")).extraction;

            var consequent = ExtractionMapper.ToTerm(v.consequent, world, 100f, out var e1);
            var antecedent = ExtractionMapper.ToTerm(v.antecedent, world, 100f, out var e2);
            Assert.IsNull(e1); Assert.IsNull(e2);
            Assert.AreEqual(CommitmentType.SUPPORT_VOTE, consequent.type);
            Assert.AreEqual("npc_marco", consequent.targetCharacterId);
            Assert.AreEqual(CommitmentType.GIVE, antecedent.type);
            Assert.AreEqual("maintenance_key", antecedent.itemId);

            var timed = ExtractionMapper.ToDeadline(new DeadlineOut { kind = "AtTime", seconds = 120f }, 100f);
            Assert.AreEqual(DeadlineKind.AtTime, timed.kind);
            Assert.AreEqual(220f, timed.time, 1e-3, "AtTime is relative to now");
            Assert.AreEqual(WorldEventType.VoteCast, ExtractionMapper.ToDeadline(new DeadlineOut { kind = "BeforeEvent", eventType = "VoteCast" }, 0f).eventType);

            Assert.IsNull(ExtractionMapper.ToTerm(new CommitmentTermOut { type = "GIVE", itemId = "teleporter" }, world, 0f, out var bad));
            StringAssert.Contains("unknown item", bad);
            Assert.IsNull(ExtractionMapper.ToTerm(new CommitmentTermOut { type = "TELEPORT" }, world, 0f, out _));
            Assert.IsNull(ExtractionMapper.ToClaim(new ClaimTriple { subject = "npc_ghost", predicate = "IsSaboteur" }, "player", world));
        }

        [Test]
        public void MockTransport_NullsTermsLikeTheBackend()
        {
            string json = MockLlmTransport.Json.Null("{\"a\":1,\"consequent\":{\"type\":\"GIVE\",\"deadline\":{\"kind\":\"None\"}},\"b\":2}", "consequent");
            Assert.AreEqual("{\"a\":1,\"consequent\":null,\"b\":2}", json);
        }
    }
}
