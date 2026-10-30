using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Ablations;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Decision;
using LiftPact.Agents.Memory;
using LiftPact.Agents.Promises;
using LiftPact.World;
using Object = UnityEngine.Object;

namespace LiftPact.Tests
{
    /// <summary>
    /// A small engine world without a scene (Phase 7 tests): rooms with anchors, the fuse and the key, NPC minds +
    /// brains with teleporting bodies, and a scriptable ILlmAdvisor.
    /// </summary>
    public class LlmHarness : IDisposable
    {
        public class FakeBody : IAgentBody
        {
            public string agentId;
            public LlmHarness h;
            public Vector3 Position { get; set; }
            public bool IsMoving => false;
            public List<string> said = new List<string>();
            public bool CanReach(Vector3 d) => true;
            public bool MoveTo(Vector3 d)
            {
                Position = d;
                h.world.SetCharacterRoom(agentId, h.RoomAt(d));
                return true;
            }
            public void Stop() { }
            public void Say(string text) => said.Add(text);
            public void SetIdleRoutine(bool active) { }
        }

        /// <summary>Answers RequestDecision with a scripted advice (now, later, or refuses).</summary>
        public class FakeAdvisor : ILlmAdvisor
        {
            public Func<LlmDecisionRequest, LlmAdvice> answer;
            public bool refuse, deferred;
            public LlmDecisionRequest lastRequest;
            public Action<LlmAdvice> pending;
            public DecisionRecord reported;
            public int requests;
            public float MaxWaitSeconds { get; set; }

            public bool RequestDecision(LlmDecisionRequest request, Action<LlmAdvice> onDone)
            {
                if (refuse) return false;
                requests++;
                lastRequest = request;
                if (deferred) { pending = onDone; return true; }
                onDone(answer != null ? answer(request) : LlmAdvice.Failed("no script"));
                return true;
            }

            public void ReportOutcome(LlmDecisionRequest request, LlmAdvice advice, DecisionRecord record) => reported = record;
        }

        public const string Player = CharacterIdentity.PlayerId, Fuse = "elevator_fuse", Key = "maintenance_key";
        public float clock = 10f;
        public readonly WorldEventBus bus;
        public readonly WorldState world;
        public readonly WorldObjectRegistry registry;
        public readonly InformationExchange exchange;
        public readonly PromiseSystem promises;
        public readonly GameTheoryConfig gt;
        public readonly TrustConfig trust;
        public readonly MemoryConfig memoryConfig;
        public readonly Dictionary<string, AgentBrain> brains = new Dictionary<string, AgentBrain>();
        public readonly Dictionary<string, FakeBody> bodies = new Dictionary<string, FakeBody>();
        private readonly List<Object> created = new List<Object>();
        private readonly Dictionary<string, Vector3> anchors = new Dictionary<string, Vector3>
        {
            { "Lobby", new Vector3(0, 0, 0) }, { "Storage", new Vector3(-10, 0, -3) }, { "Lounge", new Vector3(10, 0, -3) },
        };

        public LlmHarness(string saboteur = "npc_kade")
        {
            bus = new WorldEventBus(() => clock);
            world = new WorldState(bus);
            registry = new WorldObjectRegistry();
            foreach (var a in anchors) registry.RegisterRoomAnchor(a.Key, a.Value);
            exchange = new InformationExchange(world, bus, null, () => saboteur);
            promises = new PromiseSystem(world, bus, exchange, null, () => clock);
            gt = GameTheoryConfig.CreateRuntimeDefault();
            trust = TrustConfig.CreateRuntimeDefault();
            memoryConfig = MemoryConfig.CreateRuntimeDefault();
            created.AddRange(new Object[] { gt, trust, memoryConfig });

            world.RegisterCharacter(Player, "You");
            registry.Register(Player, WorldObjectRegistry.Character, () => anchors[world.GetCharacterRoom(Player) ?? "Lobby"]);
            world.SetCharacterRoom(Player, "Lobby");
            world.RegisterItem(Fuse, "Elevator Fuse", false, "Storage");
            world.RegisterItem(Key, "Maintenance Key", false, "Lobby");
            foreach (var item in new[] { Fuse, Key })
            {
                string id = item;
                registry.Register(id, WorldObjectRegistry.Item, () => anchors[world.GetItem(id).roomId ?? "Lobby"]);
            }
        }

        public string RoomAt(Vector3 p) => anchors.OrderBy(a => Vector3.Distance(a.Value, p)).First().Key;

        public ToolContext Ctx() => new ToolContext
        {
            world = world, bus = bus, registry = registry, exchange = exchange, promises = promises, config = gt,
            clock = () => clock, responders = id => brains.TryGetValue(id, out var b) ? b : null
        };

        public AgentBrain AddNpc(string id, string room, float lambda = 10f, AblationProfile ablations = null, ObjectiveDefinition objective = null)
        {
            var profile = ScriptableObject.CreateInstance<AgentProfile>();
            profile.agentId = id;
            profile.displayName = id;
            profile.rationalityLambda = lambda;
            profile.riskTolerance = 0.6f;
            created.Add(profile);
            world.RegisterCharacter(id, id);
            registry.Register(id, WorldObjectRegistry.Character, () => anchors[world.GetCharacterRoom(id) ?? "Lobby"]);
            var setup = new Core.AgentSetup { agentId = id, objective = objective };
            var mind = new AgentMind(new AgentState(profile, setup), world, exchange, memoryConfig, trust, () => clock, ablations);
            bus.OnEvent += mind.HandleEvent;
            var body = new FakeBody { agentId = id, h = this, Position = anchors[room] };
            world.SetCharacterRoom(id, room);
            var brain = new AgentBrain(mind, Ctx(), body, 1234);
            brains[id] = brain;
            bodies[id] = body;
            return brain;
        }

        public ObjectiveDefinition Objective(ObjectivePredicate p, string item = null)
        {
            var o = ScriptableObject.CreateInstance<ObjectiveDefinition>();
            o.objectiveId = p.ToString();
            o.predicate = p;
            o.itemId = item;
            o.description = "Keep the " + item + " for yourself.";
            created.Add(o);
            return o;
        }

        /// <summary>Raises a character's trust in another with direct evidence (as a gift would).</summary>
        public void Befriend(string observer, string target, float r = 6f) =>
            brains[observer].Mind.Relationships.AddEvidence(target, r, 0f, "test");

        public void Dispose()
        {
            foreach (var o in created) Object.DestroyImmediate(o);
            created.Clear();
        }
    }
}
