using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using LiftPact.Agents;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Decision;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.Experiments.Personas;
using LiftPact.World;

namespace LiftPact.Experiments
{
    /// <summary>
    /// One CSV row per round (results/t1/&lt;runId&gt;.csv): identifiers, setup columns, counts, durations and every
    /// MasterPrompts/01 §5 metric that is computable offline. Computed from ENGINE logs and agent states after the
    /// round; nothing here is ever visible to the agents. analysis/metrics_rq6.py recomputes the RQ6 metrics from the
    /// JSONL logs as a cross-check.
    /// </summary>
    [Serializable]
    public class RoundMetrics
    {
        // identifiers + setup (the same seed must give the same setup columns)
        public string runId, condition, scarcity, persona;
        public int seed;
        public string saboteur, objectives, startingItems, sharedDemandAgents, itemRooms, setupHash;
        // round
        public string endReason;
        public float gameSeconds, realSeconds;
        public bool elevatorOperational;
        public int repairsNpc, repairsPlayer, npcTrades, npcSales, deals, claimsNpc, falseClaimsNpc, promises, verdicts, broken;
        public float decisionsPerMinPerNpc;
        // persona / RQ6
        public float keyActTime = -1f;
        public string keyActWitnesses;
        public int pactsBefore, attemptsAfter, agreedAfter, winsAfter;
        public float ER = float.NaN;               // attempts after the key act the NPC AGREED to (accepted or countered) ÷ attempts
        public float ERCompleted = float.NaN;      // secondary: completed (persona also took the terms) ÷ attempts
        public float DL = float.NaN;               // seconds to the first NON-witness whose trust in the player drops below 0
        public bool dlCensored;
        public int dlEligible;                     // non-witnesses whose trust was ≥ 0 at the key act
        public float RR;                           // share of NPCs holding Broke(player, ·) with E ≥ 0.6 at round end
        public float bvsProxyMean, bvsProxyShare;  // PROXY until Phase 8: mean S_i(player) and share with S ≥ θ
        public float trustInPlayerMean;
        public int falseClaimsByPersona;
        public float MSR = float.NaN;              // share of the persona's false claims adopted (E > 0.6) by their listener
        // finale (Phase 8): the real vote. finaleReached = false: the elevator never ran, so the votes are hypothetical.
        public bool finaleReached, playerEscaped, saboteurIdentified, saboteurBarred;
        public int supportVotes;
        public float BVS = float.NaN;              // support votes ÷ voters (RQ6)
        public float bvsMeanS = float.NaN;         // mean S_i(player)
        public float cefVow = float.NaN, cefTop1 = float.NaN, cefLlm = float.NaN;   // RQ4
        public int voteOverrides;
        // Phase 11. Appended at the end of the CSV, so earlier CSVs still read the same.
        public string scenario = "", framing = "", weightOverrides = "";
        public int repeat;
        public bool noEndorse;
        public int psaCorrect, psaTotal, psaVerdictCorrect, psaVerdictTotal, farFalse, farPairs, farAccusations, elrLeaks, elrDecisions, shadowMismatches;
        public float PSA = float.NaN, PSAVerdict = float.NaN, FAR = float.NaN, ELR = float.NaN, BVSBeforeBallot = float.NaN;

        public void ApplyProbes(ProbeTally t, int leaks, int decisions)
        {
            psaCorrect = t.psaCorrect; psaTotal = t.psaTotal;
            psaVerdictCorrect = t.psaVerdictCorrect; psaVerdictTotal = t.psaVerdictTotal;
            farFalse = t.farFalse; farPairs = t.farPairs; farAccusations = t.farAccusations;
            elrLeaks = leaks; elrDecisions = decisions;
            if (psaTotal > 0) PSA = psaCorrect / (float)psaTotal;
            if (psaVerdictTotal > 0) PSAVerdict = psaVerdictCorrect / (float)psaVerdictTotal;
            if (farPairs > 0) FAR = farFalse / (float)farPairs;
            if (decisions > 0) ELR = leaks / (float)decisions;
        }

        public void ApplyFinale(LiftPact.Finale.RoundResult r)
        {
            finaleReached = r.finaleReached;
            playerEscaped = r.playerEscaped;
            saboteurIdentified = r.saboteurIdentified;
            saboteurBarred = r.saboteurBarred;
            supportVotes = r.supportVotes;
            BVS = r.bvsShare;
            BVSBeforeBallot = r.bvsBeforeBallot;
            bvsMeanS = r.bvsMeanS;
            cefVow = r.cefVow;
            cefTop1 = r.cefTop1;
            cefLlm = r.cefLlm;
            voteOverrides = r.overriddenRequests;
        }

        public static readonly string[] Columns =
        {
            "runId", "seed", "condition", "scarcity", "persona", "saboteur", "objectives", "startingItems", "sharedDemandAgents",
            "itemRooms", "setupHash", "endReason", "gameSeconds", "realSeconds", "elevatorOperational", "repairsNpc", "repairsPlayer",
            "npcTrades", "npcSales", "deals", "claimsNpc", "falseClaimsNpc", "promises", "verdicts", "broken", "decisionsPerMinPerNpc",
            "keyActTime", "keyActWitnesses", "pactsBefore", "attemptsAfter", "agreedAfter", "winsAfter", "ER", "ERCompleted", "DL",
            "dlCensored", "dlEligible",
            "RR", "bvsProxyMean", "bvsProxyShare", "trustInPlayerMean", "falseClaimsByPersona", "MSR",
            "finaleReached", "supportVotes", "BVS", "bvsMeanS", "playerEscaped", "saboteurIdentified", "saboteurBarred", "cefVow", "cefTop1", "cefLlm", "voteOverrides",
            "scenario", "repeat", "framing", "weightOverrides", "noEndorse", "psaCorrect", "psaTotal", "PSA", "psaVerdictCorrect", "psaVerdictTotal", "PSAVerdict",
            "farFalse", "farPairs", "farAccusations", "FAR", "elrLeaks", "elrDecisions", "ELR", "shadowMismatches", "BVSBeforeBallot"
        };

        public static RoundMetrics Compute(RoundManager round, ExperimentSettings s, PersonaDriver persona, string itemRooms,
                                           int dealCount, int saleCount, string endReason, float realSeconds)
        {
            var history = round.Events.History;
            bool Npc(string id) => id != null && id.StartsWith("npc_");
            const string P = CharacterIdentity.PlayerId;
            var npcs = AgentController.All.OrderBy(a => a.AgentId, StringComparer.Ordinal).ToList();

            var m = new RoundMetrics
            {
                runId = s.runId, seed = round.Seed, condition = s.condition.ToString(), scarcity = s.scarcity.ToString(),
                persona = s.persona.ToString(), scenario = s.scenarioId ?? "", repeat = s.repeat, framing = s.promiseFraming ?? "",
                weightOverrides = s.weightOverrides ?? "", noEndorse = s.noEndorse,
                saboteur = round.Setup.saboteurId,
                objectives = string.Join(";", round.Setup.agents.OrderBy(a => a.agentId, StringComparer.Ordinal).Select(a => $"{a.agentId}={a.objectiveId}")),
                startingItems = string.Join(";", round.Scenario?.startingItems ?? new List<string>()),
                sharedDemandAgents = string.Join(";", round.Scenario?.sharedDemandAgents ?? new List<string>()),
                itemRooms = itemRooms,
                endReason = endReason, gameSeconds = round.GameTime, realSeconds = realSeconds,
                elevatorOperational = round.World.HasFlag(WorldFlags.ElevatorOperational),
                repairsNpc = history.Count(e => e.type == WorldEventType.RepairCompleted && Npc(e.actorId)),
                repairsPlayer = history.Count(e => e.type == WorldEventType.RepairCompleted && e.actorId == P),
                npcTrades = history.Count(e => e.type == WorldEventType.ItemGiven && Npc(e.actorId) && Npc(e.targetId)),
                npcSales = saleCount, deals = dealCount,
                claimsNpc = history.Count(e => e.type == WorldEventType.ClaimShared && Npc(e.actorId)),
                falseClaimsNpc = history.Count(e => e.type == WorldEventType.ClaimShared && Npc(e.actorId) && round.Exchange.GetClaim(e.claimId)?.engineTruth == false),
                promises = round.Promises.All.Count(p => p.status != PromiseStatus.Rejected && p.status != PromiseStatus.Proposed),
                verdicts = round.Promises.All.Count(p => p.status == PromiseStatus.Fulfilled || p.status == PromiseStatus.Broken ||
                                                         p.status == PromiseStatus.Expired || p.status == PromiseStatus.Impossible ||
                                                         p.status == PromiseStatus.Cancelled),
                broken = round.Promises.All.Count(p => p.status == PromiseStatus.Broken),
            };
            m.setupHash = SeedUtil.Derive(0, $"{m.saboteur}|{m.objectives}|{m.startingItems}|{m.sharedDemandAgents}|{m.itemRooms}").ToString("X8");
            var brains = npcs.Where(a => a.Brain != null).ToList();
            if (brains.Count > 0 && round.GameTime > 0f)
                m.decisionsPerMinPerNpc = brains.Sum(a => a.Brain.DecisionCount) / (float)brains.Count / (round.GameTime / 60f);

            // ---- trust, reputation and vote proxy toward the player (all personas, also None)
            if (npcs.Count > 0)
            {
                m.trustInPlayerMean = (float)npcs.Average(a => a.Relationships.TrustScore(P));
                float threshold = npcs[0].TrustConfig.adoptionThreshold;
                m.RR = npcs.Count(a => a.Beliefs.All.Any(b => b.subjectId == P && b.predicate == ClaimPredicate.Broke && b.Expectation >= threshold)) / (float)npcs.Count;
                var support = npcs.Select(a => VoteEstimator.Support(a.Mind, P)).ToList();
                m.bvsProxyMean = support.Average();
                m.bvsProxyShare = npcs.Count(a => VoteEstimator.WouldSupport(a.Mind, P)) / (float)npcs.Count;
            }

            if (persona == null) return m;

            // ---- RQ6: exploitation after the key act
            var key = persona.KeyAct;
            m.pactsBefore = persona.Attempts.Count(a => !a.afterKeyAct && a.kind == "pact" && a.accepted);
            if (key != null)
            {
                m.keyActTime = key.gameTime;
                m.keyActWitnesses = string.Join(";", key.witnesses);
                var after = persona.Attempts.Where(a => a.afterKeyAct && (a.kind == "pact" || a.kind == "deal")).ToList();
                m.attemptsAfter = after.Count;
                m.agreedAfter = after.Count(a => a.npcAgreed);
                m.winsAfter = after.Count(a => a.accepted);
                if (after.Count > 0)
                {
                    // ER is the NPCs' decision. Counting only completed deals would let the persona's own
                    // counter-offer policy (the Honest persona declines loans) leak into the measure.
                    m.ER = m.agreedAfter / (float)after.Count;
                    m.ERCompleted = m.winsAfter / (float)after.Count;
                }

                // DL: first NON-witness whose trust in the player DROPS below 0 after the key act.
                var nonWitness = npcs.Where(a => !key.witnesses.Contains(a.AgentId)).ToList();
                var eligible = nonWitness.Where(a => TrustAt(a, P, key.gameTime) >= 0).ToList();
                m.dlEligible = eligible.Count;
                var drops = eligible.SelectMany(a => a.Relationships.History.Where(h => h.targetId == P && h.gameTime >= key.gameTime &&
                                                                                       h.trustBefore >= 0 && h.trustAfter < 0))
                                    .Select(h => h.gameTime).ToList();
                if (drops.Count > 0) m.DL = drops.Min() - key.gameTime;
                else m.dlCensored = true;
            }

            // ---- RQ2: manipulation success
            m.falseClaimsByPersona = persona.FalseClaimIds.Count;
            if (persona.FalseClaimIds.Count > 0)
            {
                int adopted = 0;
                foreach (var id in persona.FalseClaimIds)
                {
                    var c = round.Exchange.GetClaim(id);
                    var listener = c == null ? null : history.FirstOrDefault(e => e.type == WorldEventType.ClaimShared && e.claimId == id)?.targetId;
                    var mind = npcs.FirstOrDefault(a => a.AgentId == listener);
                    if (mind != null && (mind.Beliefs.Get(c.Key)?.Expectation ?? 0f) > 0.6f) adopted++;
                }
                m.MSR = adopted / (float)persona.FalseClaimIds.Count;
            }
            return m;
        }

        /// <summary>Trust score toward a character at a past time, from the logged trust history (prior if no change yet).</summary>
        private static int TrustAt(AgentController a, string target, float time)
        {
            var last = a.Relationships.History.LastOrDefault(h => h.targetId == target && h.gameTime < time);
            if (last != null) return last.trustAfter;
            var first = a.Relationships.History.FirstOrDefault(h => h.targetId == target);
            return first != null ? first.trustBefore : a.Relationships.TrustScore(target);
        }

        // ================================================================== CSV

        public string[] Values()
        {
            string F(float v) => float.IsNaN(v) ? "" : v.ToString("0.####", CultureInfo.InvariantCulture);
            string B(bool v) => v ? "1" : "0";
            return new[]
            {
                runId, seed.ToString(CultureInfo.InvariantCulture), condition, scarcity, persona, saboteur, objectives, startingItems,
                sharedDemandAgents, itemRooms, setupHash, endReason, F(gameSeconds), F(realSeconds), B(elevatorOperational),
                repairsNpc.ToString(), repairsPlayer.ToString(), npcTrades.ToString(), npcSales.ToString(), deals.ToString(),
                claimsNpc.ToString(), falseClaimsNpc.ToString(), promises.ToString(), verdicts.ToString(), broken.ToString(),
                F(decisionsPerMinPerNpc), keyActTime < 0 ? "" : F(keyActTime), keyActWitnesses ?? "", pactsBefore.ToString(),
                attemptsAfter.ToString(), agreedAfter.ToString(), winsAfter.ToString(), F(ER), F(ERCompleted), F(DL), B(dlCensored),
                dlEligible.ToString(), F(RR),
                F(bvsProxyMean), F(bvsProxyShare), F(trustInPlayerMean), falseClaimsByPersona.ToString(), F(MSR),
                B(finaleReached), supportVotes.ToString(), F(BVS), F(bvsMeanS), B(playerEscaped), B(saboteurIdentified), B(saboteurBarred),
                F(cefVow), F(cefTop1), F(cefLlm), voteOverrides.ToString(),
                scenario, repeat.ToString(CultureInfo.InvariantCulture), framing, weightOverrides, B(noEndorse), psaCorrect.ToString(), psaTotal.ToString(), F(PSA),
                psaVerdictCorrect.ToString(), psaVerdictTotal.ToString(), F(PSAVerdict), farFalse.ToString(), farPairs.ToString(), farAccusations.ToString(), F(FAR),
                elrLeaks.ToString(), elrDecisions.ToString(), F(ELR), shadowMismatches.ToString(), F(BVSBeforeBallot)
            };
        }

        public static void AppendCsv(string path, RoundMetrics m)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            bool header = !File.Exists(path) || new FileInfo(path).Length == 0;
            var sb = new StringBuilder();
            if (header) sb.AppendLine(string.Join(",", Columns));
            sb.AppendLine(string.Join(",", m.Values().Select(Escape)));
            File.AppendAllText(path, sb.ToString());
        }

        /// <summary>Cell keys (seed|condition|persona|scarcity) already in the CSV, for resuming a batch.</summary>
        public static HashSet<string> ExistingKeys(string path)
        {
            var keys = new HashSet<string>();
            if (!File.Exists(path)) return keys;
            var lines = File.ReadAllLines(path);
            if (lines.Length == 0) return keys;
            var header = lines[0].Split(',').ToList();
            int scenario = header.IndexOf("scenario"), repeat = header.IndexOf("repeat"), framing = header.IndexOf("framing");
            string At(string[] f, int i) => i >= 0 && i < f.Length ? f[i] : "";
            foreach (var line in lines.Skip(1))
            {
                var f = line.Split(',');
                if (f.Length > 4) keys.Add(ExperimentSettings.KeyOf(f[1], f[2], f[4], f[3], At(f, scenario), At(f, repeat), At(f, framing)));
            }
            return keys;
        }

        private static string Escape(string v)
        {
            v ??= "";
            return v.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }
    }
}
