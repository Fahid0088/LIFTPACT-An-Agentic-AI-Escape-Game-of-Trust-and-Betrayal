using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Memory;
using LiftPact.Agents.Promises;
using LiftPact.World;

namespace LiftPact.Agents.Ablations
{
    // VOW ablations (MasterPrompts/01 §4) as strategies. Each mechanism is swapped out in its real code path:
    //   M1 → IPromiseMonitoring (PromiseSystem), M2 → IPerceptionGate (AgentPerception / AgentMind) + ITrustCalculus
    //   (RelationshipModel / BeliefSystem), condition A → IMemoryHorizon (MemoryRetriever).
    // Agents only receive the strategies; they never learn which condition or persona is running.

    /// <summary>The set of mechanism implementations one round runs with.</summary>
    public class AblationProfile
    {
        public string name = "C";
        public IPromiseMonitoring promises = new MonitoredPromises();
        public IPerceptionGate perception = new WitnessGate();
        public ITrustCalculus trust = new SubjectiveLogicTrust();
        public IMemoryHorizon memoryHorizon = new UnlimitedHorizon();

        /// <summary>Full VOW (condition C): the game's normal behaviour.</summary>
        public static AblationProfile Full => new AblationProfile();
    }

    // ================================================================== M1: promise monitoring

    public interface IPromiseMonitoring
    {
        /// <summary>Does the engine attach runtime monitors (and so publish verdicts) for this promise?</summary>
        bool Monitors(PromiseRecord p);
        /// <summary>Monitor state shown for promises that are recorded but not monitored.</summary>
        string UnmonitoredState { get; }
    }

    /// <summary>VOW M1: every DSL-compiled promise gets a runtime monitor.</summary>
    public class MonitoredPromises : IPromiseMonitoring
    {
        public bool Monitors(PromiseRecord p) => p.verifiability == Verifiability.Verifiable;
        public string UnmonitoredState => "unverifiable (not monitored)";
    }

    /// <summary>
    /// M1 off (C−M1, A, B): promises are proposed, accepted and remembered (PromiseCreated) like any memory, but no
    /// monitor runs and no verdict event is ever published. A broken promise stays an ordinary, unexplained act.
    /// </summary>
    public class RecordOnlyPromises : IPromiseMonitoring
    {
        public bool Monitors(PromiseRecord p) => false;
        public string UnmonitoredState => "record only (no monitor)";
    }

    // ================================================================== M2a: perception

    public interface IPerceptionGate
    {
        /// <summary>Does this agent perceive the event at all? <paramref name="witnessed"/> = first-hand.</summary>
        bool Perceives(WorldEvent e, string selfId, out bool witnessed);
        /// <summary>Does this agent (not the listener) overhear a claim shared in this event?</summary>
        bool Overhears(WorldEvent e, string selfId);
    }

    /// <summary>VOW M2: an agent knows only what it witnessed (same room) or what was public.</summary>
    public class WitnessGate : IPerceptionGate
    {
        public bool Perceives(WorldEvent e, string selfId, out bool witnessed)
        {
            witnessed = e.witnesses != null && e.witnesses.Contains(selfId);
            return witnessed || e.isPublic;
        }

        public bool Overhears(WorldEvent e, string selfId) => e.witnesses != null && e.witnesses.Contains(selfId);
    }

    /// <summary>M2 off (C−M2): global memory — every agent perceives every event as if it had been there.</summary>
    public class GlobalGate : IPerceptionGate
    {
        public bool Perceives(WorldEvent e, string selfId, out bool witnessed)
        {
            witnessed = true;
            return true;
        }

        public bool Overhears(WorldEvent e, string selfId) => true;
    }

    // ================================================================== M2b: trust representation

    public interface ITrustCalculus
    {
        /// <summary>Trust opinion from positive (r) and negative (s) evidence counts.</summary>
        Opinion FromEvidence(float r, float s);
        /// <summary>A's view of x, given A's trust in B and B's opinion about x.</summary>
        Opinion Discount(Opinion trustAB, Opinion opinionBx);
        /// <summary>Combines two independent opinions.</summary>
        Opinion Fuse(Opinion a, Opinion b);
    }

    /// <summary>VOW M2: Subjective Logic (beta mapping, uncertainty-favouring discounting, cumulative fusion).</summary>
    public class SubjectiveLogicTrust : ITrustCalculus
    {
        public Opinion FromEvidence(float r, float s) => Opinion.FromEvidence(r, s);
        public Opinion Discount(Opinion trustAB, Opinion opinionBx) => Opinion.Discount(trustAB, opinionBx);
        public Opinion Fuse(Opinion a, Opinion b) => Opinion.Fuse(a, b);
    }

    /// <summary>
    /// M2 off (scalar trust): trust is one number with no uncertainty. The number is the same expectation the SL
    /// opinion would give, so only the representation changes. Discounting multiplies expectations; fusion averages.
    /// </summary>
    public class ScalarTrust : ITrustCalculus
    {
        private static Opinion Dogmatic(float e, float a) => new Opinion(e, 1f - e, 0f, a);

        public Opinion FromEvidence(float r, float s) => Dogmatic(Opinion.FromEvidence(r, s).Expectation, 0.5f);
        public Opinion Discount(Opinion trustAB, Opinion opinionBx) => Dogmatic(trustAB.Expectation * opinionBx.Expectation, opinionBx.a);
        public Opinion Fuse(Opinion a, Opinion b) => Dogmatic((a.Expectation + b.Expectation) / 2f, (a.a + b.a) / 2f);
    }

    // ================================================================== condition A: memory horizon

    public interface IMemoryHorizon
    {
        /// <summary>Can this memory still be retrieved at game time <paramref name="now"/>?</summary>
        bool Available(AgentMemory m, float now);
    }

    public class UnlimitedHorizon : IMemoryHorizon
    {
        public bool Available(AgentMemory m, float now) => true;
    }

    /// <summary>Condition A (offline approximation of chat-only memory): only the last N seconds are retrievable.</summary>
    public class ShortTermHorizon : IMemoryHorizon
    {
        public readonly float seconds;
        public ShortTermHorizon(float seconds) { this.seconds = seconds; }
        public bool Available(AgentMemory m, float now) => now - m.gameTime <= seconds;
    }
}
