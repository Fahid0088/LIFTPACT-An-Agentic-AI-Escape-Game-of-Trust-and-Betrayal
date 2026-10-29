using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>Round seeding must be reproducible: same seed → same saboteur, objectives, relationships.</summary>
    public class RoundSetupTests
    {
        private readonly List<Object> created = new List<Object>();
        private RoundConfig config;
        private AgentProfile[] cast;

        private T Make<T>() where T : ScriptableObject
        {
            var o = ScriptableObject.CreateInstance<T>();
            created.Add(o);
            return o;
        }

        private ObjectiveDefinition Objective(string id)
        {
            var o = Make<ObjectiveDefinition>();
            o.objectiveId = id;
            return o;
        }

        private AgentProfile Profile(string id, bool eligible)
        {
            var p = Make<AgentProfile>();
            p.agentId = id;
            p.saboteurEligible = eligible;
            p.privateObjectivePool = new[] { Objective(id + "_a"), Objective(id + "_b") };
            return p;
        }

        [SetUp]
        public void SetUp()
        {
            config = Make<RoundConfig>();
            config.enableSaboteur = true;
            config.saboteurObjective = Objective("obj_sabotage");
            config.relationshipJitter = 10;
            // Deliberately unsorted: setup must not depend on list order.
            cast = new[] { Profile("npc_kade", true), Profile("npc_iris", false), Profile("npc_marco", true),
                           Profile("npc_vivian", true), Profile("npc_tomas", false) };
            cast[1].initialRelationships = new[] { new RelationshipBias { characterId = "npc_tomas", trustBias = 20 } };
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created) Object.DestroyImmediate(o);
            created.Clear();
        }

        private static string Fingerprint(RoundSetupResult r) =>
            r.saboteurId + "|" + string.Join(";", r.agents.Select(a =>
                a.agentId + ":" + a.objectiveId + ":" + string.Join(",", a.relationships.Select(x => x.characterId + "=" + x.trustBias))));

        [Test]
        public void SameSeed_GivesIdenticalSetup()
        {
            var a = RoundSetup.Run(1234, config, cast, new[] { CharacterIdentity.PlayerId });
            var b = RoundSetup.Run(1234, config, cast.Reverse().ToArray(), new[] { CharacterIdentity.PlayerId });
            Assert.AreEqual(Fingerprint(a), Fingerprint(b));
        }

        [Test]
        public void DifferentSeeds_VarySetup()
        {
            var fingerprints = Enumerable.Range(1, 20)
                .Select(s => Fingerprint(RoundSetup.Run(s, config, cast, new[] { CharacterIdentity.PlayerId })))
                .Distinct().Count();
            Assert.Greater(fingerprints, 1);
        }

        [Test]
        public void Saboteur_IsEligible_AndGetsSaboteurObjective()
        {
            for (int seed = 1; seed <= 50; seed++)
            {
                var r = RoundSetup.Run(seed, config, cast);
                var sab = r.ForAgent(r.saboteurId);
                Assert.IsNotNull(sab, "a saboteur must be chosen when enabled");
                Assert.IsTrue(cast.First(p => p.agentId == r.saboteurId).saboteurEligible);
                Assert.AreEqual("obj_sabotage", sab.objectiveId);
                Assert.AreEqual(1, r.agents.Count(x => x.isSaboteur));
            }
        }

        [Test]
        public void SaboteurDisabled_NoSaboteur()
        {
            config.enableSaboteur = false;
            var r = RoundSetup.Run(99, config, cast);
            Assert.AreEqual("", r.saboteurId);
            Assert.IsFalse(r.agents.Any(a => a.isSaboteur));
            Assert.IsFalse(r.agents.Any(a => a.objectiveId == "obj_sabotage"));
        }

        [Test]
        public void Relationships_IncludePlayer_AndStayWithinJitter()
        {
            var r = RoundSetup.Run(7, config, cast, new[] { CharacterIdentity.PlayerId });
            var iris = r.ForAgent("npc_iris");
            Assert.AreEqual(5, iris.relationships.Count); // 4 other NPCs + player
            int toTomas = iris.relationships.First(x => x.characterId == "npc_tomas").trustBias;
            Assert.That(toTomas, Is.InRange(10, 30));
        }

        [Test]
        public void SeedUtil_IsStable()
        {
            Assert.AreEqual(SeedUtil.Derive(42, "routine:npc_marco"), SeedUtil.Derive(42, "routine:npc_marco"));
            Assert.AreNotEqual(SeedUtil.Derive(42, "routine:npc_marco"), SeedUtil.Derive(42, "routine:npc_iris"));
        }

        [Test]
        public void WeightedPick_IsDeterministic_AndRespectsZeroWeights()
        {
            var weights = new float[] { 0f, 2f, 0f, 1f };
            var r1 = new System.Random(5);
            var r2 = new System.Random(5);
            for (int i = 0; i < 100; i++)
            {
                int a = NpcRoutine.WeightedPick(r1, weights);
                Assert.AreEqual(a, NpcRoutine.WeightedPick(r2, weights));
                Assert.That(a == 1 || a == 3);
            }
            Assert.AreEqual(-1, NpcRoutine.WeightedPick(r1, new float[] { 0f, 0f }));
        }
    }
}
