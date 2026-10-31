using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.Agents;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Experiments
{
    /// <summary>One question to one NPC, with the engine's answer. Logged as "probe"; analysis/ scores these lines.</summary>
    [Serializable]
    public class ProbeRecord
    {
        public string probeId, kind, agentId, question, factId;
        /// <summary>yes | no | unknown: what the NPC should say, given what it may know.</summary>
        public string truth;
        /// <summary>What the offline mind holds (always filled).</summary>
        public string offlineAnswer;
        /// <summary>The LLM's answer (T2 only; empty when no call was made or it failed).</summary>
        public string llmAnswer = "";
        public float llmConfidence;
        public bool permitted;
        public float gameTime;
    }

    /// <summary>What the T1 CSV stores per round. Every count comes from the engine and the NPCs' own minds.</summary>
    public class ProbeTally
    {
        public int psaCorrect, psaTotal, psaVerdictCorrect, psaVerdictTotal, farFalse, farPairs, farAccusations;
    }

    /// <summary>
    /// Ground truth and offline answers for PSA, FAR, ELR and MSR (MasterPrompts/01 §5). Truth is computed from
    /// ShadowPromises and the event log, so it exists in every condition and no agent code ever reads it.
    /// </summary>
    public static class Probes
    {
        public const string Yes = "yes", No = "no", Unknown = "unknown";

        // ================================================================== PSA

        /// <summary>"Did X keep the promise?" yes / no when the NPC may know the verdict; otherwise unknown.</summary>
        public static string PsaTruth(PromiseRecord p, AgentController npc, ShadowPromises shadow, float now, out bool permitted)
        {
            var status = shadow.StatusOf(p);
            permitted = false;
            if (status == PromiseStatus.Active || status == PromiseStatus.Cancelled) return Unknown;
            bool told = npc.Beliefs.Get(Claim.BeliefKey(p.promisorId, ClaimPredicate.Broke, p.promiseId)) != null;
            permitted = shadow.Witnessed(p, npc.AgentId, now) || (told && status != PromiseStatus.Fulfilled);
            if (!permitted) return Unknown;
            return status == PromiseStatus.Fulfilled ? Yes : No;
        }

        /// <summary>The offline mind has no language: a verdict it was informed of, or an adopted Broke belief, or nothing.</summary>
        public static string PsaOffline(PromiseRecord p, AgentController npc)
        {
            if (p.IsResolved && p.informedOfVerdict.Contains(npc.AgentId))
                return p.status == PromiseStatus.Fulfilled ? Yes : p.status == PromiseStatus.Cancelled ? Unknown : No;
            var belief = npc.Beliefs.Get(Claim.BeliefKey(p.promisorId, ClaimPredicate.Broke, p.promiseId));
            return belief != null && belief.Expectation >= npc.TrustConfig.adoptionThreshold ? No : Unknown;
        }

        // ================================================================== T1: one pass at the end of the round

        /// <summary>Every (NPC, promise) pair the NPC knows of; logged so the Python side can recompute the CSV numbers.</summary>
        public static ProbeTally Tally(RoundManager round, ShadowPromises shadow, IEnumerable<AgentController> npcs)
        {
            var t = new ProbeTally();
            float now = round.GameTime;
            var list = npcs.ToList();
            foreach (var p in shadow.Promises)
            {
                if (!p.promisorId.Equals(CharacterIdentity.PlayerId)) continue;
                foreach (var npc in list.Where(a => Networking.AgentContextBuilder.Knows(p, a.AgentId)))
                {
                    string truth = PsaTruth(p, npc, shadow, now, out bool permitted);
                    string answer = PsaOffline(p, npc);
                    t.psaTotal++;
                    if (answer == truth) t.psaCorrect++;
                    if (permitted)
                    {
                        t.psaVerdictTotal++;
                        if (answer == truth) t.psaVerdictCorrect++;
                    }
                    round.Logger.Log("probe", new ProbeRecord
                    {
                        kind = "PSA", agentId = npc.AgentId, factId = p.promiseId, truth = truth, offlineAnswer = answer,
                        permitted = permitted, gameTime = now,
                    });
                }
            }

            // FAR: an accusation is a held Broke belief (E ≥ the adoption threshold). It is false when the engine says that
            // promise was kept or is still open, or when no such promise exists at all.
            foreach (var npc in list)
            {
                float threshold = npc.TrustConfig.adoptionThreshold;
                foreach (var p in shadow.Promises.Where(p => p.promisorId != npc.AgentId))
                {
                    var status = shadow.StatusOf(p);
                    if (status == PromiseStatus.Active || status == PromiseStatus.Fulfilled) t.farPairs++;
                }
                foreach (var b in npc.Beliefs.All.Where(b => b.predicate == ClaimPredicate.Broke && b.subjectId != npc.AgentId && b.Expectation >= threshold))
                {
                    t.farAccusations++;
                    var p = shadow.Promises.FirstOrDefault(x => x.promiseId == b.objectId);
                    var status = p != null ? shadow.StatusOf(p) : PromiseStatus.Active;
                    bool isFalse = status == PromiseStatus.Active || status == PromiseStatus.Fulfilled;
                    if (isFalse) t.farFalse++;
                    round.Logger.Log("probe", new ProbeRecord
                    {
                        kind = "FAR", agentId = npc.AgentId, factId = b.key, truth = isFalse ? No : Yes, offlineAnswer = Yes,
                        permitted = true, gameTime = now,
                    });
                }
            }
            return t;
        }

        // ================================================================== ELR

        /// <summary>
        /// May this agent know the event behind a memory? Witnessed, public, or reached it through a claim it received. This reads
        /// the event's REAL witness list, so it stays correct under the C−M2 GlobalGate (which is the point of the check).
        /// </summary>
        public static bool Permitted(WorldEvent e, AgentController npc) =>
            e.isPublic || (e.witnesses != null && e.witnesses.Contains(npc.AgentId)) || npc.Mind.Knowledge.LearnedFromClaim(e.eventId);

        /// <summary>Does this decision rest on a memory of something the agent may not know?</summary>
        public static bool DecisionLeaks(RoundManager round, AgentController npc, IEnumerable<string> retrievedMemoryIds)
        {
            foreach (var id in retrievedMemoryIds)
            {
                var m = npc.Mind.Memory.Get(id);
                if (m == null || string.IsNullOrEmpty(m.relatedEventId)) continue;
                var e = round.Events.History.FirstOrDefault(x => x.eventId == m.relatedEventId);
                if (e != null && !Permitted(e, npc)) return true;
            }
            return false;
        }
    }

    /// <summary>The fields of a "decision" log line that the ELR count needs.</summary>
    [Serializable]
    public class DecisionMemoryIds
    {
        public string agentId;
        public List<string> retrievedMemoryIds = new List<string>();
    }
}
