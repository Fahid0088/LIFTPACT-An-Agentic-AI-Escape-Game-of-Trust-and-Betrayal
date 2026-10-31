using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.Agents;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Decision;
using LiftPact.Agents.Promises;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Finale
{
    /// <summary>
    /// The finale as plain engine logic (same code in the game, the batch runner and tests). Order:
    ///   Open → Accuse → Endorse → Vote → Complete.
    /// Votes are computed from the state BEFORE ballots are published (the player's public endorsement enters as one
    /// feature per voter), then the ballots go out as VoteCast events and resolve SUPPORT/REJECT_VOTE pacts. That way
    /// many identical vote pacts can't pile up evidence, and FinalizeRound runs after the votes and before the seats.
    /// The Vote tool only requests: the computed vote is authoritative and a disagreement is logged.
    /// </summary>
    public class FinaleEngine
    {
        public const string Player = CharacterIdentity.PlayerId;
        /// <summary>The latest finale's result (Inspector, tests).</summary>
        public static RoundResult Last { get; private set; }

        public RoundResult Result { get; }
        public List<SupportBreakdown> Breakdowns { get; } = new List<SupportBreakdown>();

        private readonly ToolContext tools;
        private readonly List<AgentMind> minds;
        private readonly Func<string, float> contribution;
        private readonly Random rng;
        private readonly Dictionary<string, string> requested = new Dictionary<string, string>();
        private readonly Dictionary<string, Dictionary<string, float>> supportForNpc = new Dictionary<string, Dictionary<string, float>>();
        private HashSet<string> endorsed = new HashSet<string>();

        /// <summary>T2 conditions A and B: votes the LLM picked (voter → support). Everyone else votes by the utility.</summary>
        public Dictionary<string, bool> LlmVotes { get; } = new Dictionary<string, bool>();

        private GameTheoryConfig Cfg => tools.config;
        private WorldState World => tools.world;

        public FinaleEngine(ToolContext tools, IEnumerable<AgentMind> minds, int seed, string saboteurId, Func<string, float> contribution = null)
        {
            this.tools = tools;
            this.minds = minds.OrderBy(m => m.AgentId, StringComparer.Ordinal).ToList();
            this.contribution = contribution ?? (_ => 0f);
            rng = SeedUtil.CreateRng(seed, "finale");
            Result = new RoundResult { seed = seed, saboteurId = saboteurId, quota = Cfg.voteQuota, seats = Cfg.seats, voters = this.minds.Count };
        }

        // ================================================================== 1. open

        /// <summary>The vote opens. finaleReached = false marks hypothetical votes (an experiment round that ran out of time).</summary>
        public void Open(string endReason, bool finaleReached)
        {
            Result.endReason = endReason;
            Result.finaleReached = finaleReached;
            Result.gameSeconds = tools.clock();
            World.SetFlag(WorldFlags.VoteOpen);
            tools.logger?.LogMessage("finale_start", endReason);
            NpcSpeech.VoteRequested += OnVoteRequested;
        }

        private void OnVoteRequested(string agent, string target, string vote)
        {
            if (target == Player) requested[agent] = vote;
        }

        /// <summary>Direct hook for tests and tool contexts without the static channel.</summary>
        public void RequestVote(string agent, string target, string vote) => OnVoteRequested(agent, target, vote);

        // ================================================================== 2. accusation

        /// <summary>
        /// Each NPC names its maximum-posterior suspect, the player names one (or nobody). A saboteur named by a majority of
        /// the accusers loses seat eligibility; an innocent who is named keeps theirs (but everyone heard it).
        /// </summary>
        public void Accuse(string playerSuspect)
        {
            var named = new List<(string accuser, string suspect, float p)>();
            foreach (var m in minds)
            {
                var (suspect, p) = World.AllCharacters.Where(id => id != m.AgentId)
                    .Select(id => (id, m.Relationships.Suspicion(id)))
                    .OrderByDescending(x => x.Item2).ThenBy(x => x.id, StringComparer.Ordinal).First();
                named.Add((m.AgentId, suspect, p));
            }
            if (!string.IsNullOrEmpty(playerSuspect) && playerSuspect != Player) named.Add((Player, playerSuspect, 1f));
            Result.playerAccused = playerSuspect ?? "";

            foreach (var (accuser, suspect, p) in named)
            {
                Result.accusations.Add(new AccusationRecord { accuserId = accuser, suspectId = suspect, posterior = p });
                tools.bus.Publish(new WorldEvent
                {
                    type = WorldEventType.NPCAccused, actorId = accuser, targetId = suspect, isPublic = true,
                    roomId = World.GetCharacterRoom(accuser), witnesses = World.AllCharacters.ToList(),
                    description = $"{World.GetDisplayName(accuser)} accused {World.GetDisplayName(suspect)} of sabotage."
                });
            }

            int total = named.Count;
            var top = named.GroupBy(x => x.suspect).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault();
            if (top != null && top.Count() * 2 > total)
            {
                Result.majoritySuspect = top.Key;
                Result.saboteurIdentified = !string.IsNullOrEmpty(Result.saboteurId) && top.Key == Result.saboteurId;
                Result.saboteurBarred = Result.saboteurIdentified;
            }
            tools.logger?.Log("finale_accusations", new AccusationsLog { items = Result.accusations, majority = Result.majoritySuspect, identified = Result.saboteurIdentified });
        }

        [Serializable]
        private class AccusationsLog
        {
            public List<AccusationRecord> items;
            public string majority;
            public bool identified;
        }

        // ================================================================== 3. endorsement

        /// <summary>The player's public ballot (capped at maxEndorsements). Published in Vote(), after S_i is computed.</summary>
        public void Endorse(IEnumerable<string> npcIds)
        {
            var known = new HashSet<string>(minds.Select(m => m.AgentId));
            endorsed = new HashSet<string>((npcIds ?? Enumerable.Empty<string>()).Where(known.Contains).Distinct().Take(Cfg.maxEndorsements));
            Result.endorsed = endorsed.OrderBy(x => x, StringComparer.Ordinal).ToList();
        }

        // ================================================================== 4. vote

        public void Vote()
        {
            bool playerKnown = World.AllCharacters.Contains(Player);
            // NPC ↔ NPC support first (seat standing, and it resolves their own vote pacts).
            foreach (var voter in minds)
            {
                var row = new Dictionary<string, float>();
                foreach (var other in minds.Where(o => o != voter))
                    row[other.AgentId] = SupportBreakdown.Compute(voter, other.AgentId, tools).S;
                supportForNpc[voter.AgentId] = row;
            }

            var votes = new List<bool>();
            foreach (var voter in minds)
            {
                var b = SupportBreakdown.Compute(voter, Player, tools, endorsed.Contains(voter.AgentId));
                Breakdowns.Add(b);
                var record = Attribute(b, voter);
                var beforeBallot = SupportBreakdown.Compute(voter, Player, tools);
                record.supportBeforeBallot = beforeBallot.Support;
                record.sBeforeBallot = beforeBallot.S;
                if (LlmVotes.TryGetValue(voter.AgentId, out bool picked))
                {
                    record.support = picked;
                    record.voteSource = "llm";
                }
                Result.votes.Add(record);
                votes.Add(record.support);
            }

            // Who was decisive (one voter, one vote).
            var banzhaf = ShapleyAttribution.Banzhaf(Enumerable.Repeat(1, votes.Count).ToArray(), Cfg.voteQuota);
            var pivotal = ShapleyAttribution.PivotalVoters(votes.ToArray(), Cfg.voteQuota);
            for (int i = 0; i < Result.votes.Count; i++)
            {
                Result.votes[i].banzhaf = (float)banzhaf[i];
                Result.votes[i].pivotal = pivotal[i];
            }
            Result.supportVotes = votes.Count(v => v);
            Result.bvsShare = votes.Count > 0 ? Result.supportVotes / (float)votes.Count : 0f;
            Result.bvsMeanS = Result.votes.Count > 0 ? Result.votes.Average(v => v.S) : 0f;
            Result.bvsBeforeBallot = Result.votes.Count > 0 ? Result.votes.Count(v => v.supportBeforeBallot) / (float)Result.votes.Count : 0f;
            Result.playerSupported = Result.supportVotes >= Cfg.voteQuota;

            // Ballots go public now: the player's first, then the NPCs'. These events resolve the vote pacts.
            if (playerKnown)
                foreach (var m in minds) Cast(Player, m.AgentId, endorsed.Contains(m.AgentId));
            foreach (var r in Result.votes) Cast(r.voterId, Player, r.support);
            foreach (var voter in minds)
                foreach (var other in supportForNpc[voter.AgentId])
                    Cast(voter.AgentId, other.Key, other.Value >= voter.State.Profile.voteThreshold);
        }

        private void Cast(string voter, string target, bool support)
        {
            string detail = support ? "Support" : "Reject";
            tools.bus.Publish(new WorldEvent
            {
                type = WorldEventType.VoteCast, actorId = voter, targetId = target, detail = detail, isPublic = true,
                roomId = World.GetCharacterRoom(voter), witnesses = World.AllCharacters.ToList(),
                description = $"{World.GetDisplayName(voter)} voted {detail} for {World.GetDisplayName(target)}."
            });
        }

        /// <summary>Shapley values for one vote, the counterfactual check on every feature, and the stated reasons.</summary>
        private VoteRecord Attribute(SupportBreakdown b, AgentMind voter)
        {
            int n = b.Features.Count;
            float s = b.S;
            int full = (1 << n) - 1;
            var phi = ShapleyAttribution.Compute(n, mask => b.Value(mask), rng);
            for (int k = 0; k < n; k++)
            {
                var f = b.Features[k];
                f.phi = (float)phi[k];
                f.sWithout = b.Value(full & ~(1 << k));
                f.flipsVote = (f.sWithout >= b.theta) != (s >= b.theta);
                // Removing a reason for this vote must move S toward (or past) the threshold.
                float toward = s >= b.theta ? s - f.sWithout : f.sWithout - s;
                f.faithful = f.flipsVote || toward >= Cfg.cefMinShift;
            }

            bool support = s >= b.theta;
            var record = new VoteRecord
            {
                voterId = b.voterId, voterName = World.GetDisplayName(b.voterId), S = s, theta = b.theta, baseline = b.Baseline, support = support,
                alwaysOnEvidence = b.AlwaysOnCount, features = b.Features.OrderByDescending(f => Math.Abs(f.phi)).ThenBy(f => f.key, StringComparer.Ordinal).ToList(),
            };
            // A stated reason points the same way as the vote.
            var stated = record.features.Where(f => support ? f.phi > 0f : f.phi < 0f).Take(3).ToList();
            record.statedReasons = stated.Count;
            record.faithfulReasons = stated.Count(f => f.faithful);
            foreach (var f in stated.Take(2)) record.reasons.Add($"{f.sentence} ({f.source}, {f.phi:+0.00;-0.00})");

            if (requested.TryGetValue(b.voterId, out var want))
            {
                record.requestedVote = want;
                record.overridden = (want == "Support") != support;
                if (record.overridden)
                {
                    Result.overriddenRequests++;
                    tools.logger?.Log("VoteRequestOverridden", new OverrideLog { agentId = b.voterId, requested = want, computed = support ? "Support" : "Reject", S = s, theta = b.theta });
                }
            }
            return record;
        }

        [Serializable]
        private class OverrideLog
        {
            public string agentId, requested, computed;
            public float S, theta;
        }

        /// <summary>
        /// C−M3: the LLM's rationale for a vote. We find the evidence it cites (best word overlap with a feature sentence) and
        /// run the same counterfactual check. Citing nothing checkable counts as unfaithful: that is what RQ4 measures.
        /// </summary>
        public void RecordRationale(string voterId, string rationale)
        {
            var vote = Result.votes.FirstOrDefault(v => v.voterId == voterId);
            if (vote == null || string.IsNullOrWhiteSpace(rationale)) return;
            vote.llmRationale = rationale;
            var words = Words(rationale);
            var best = vote.features.Select(f => (f, overlap: Words(f.sentence).Intersect(words).Count()))
                           .Where(x => x.overlap >= 2).OrderByDescending(x => x.overlap).ThenByDescending(x => Math.Abs(x.f.phi)).FirstOrDefault();
            vote.llmCitedFeature = best.f?.sentence;
            vote.llmFaithful = best.f != null && best.f.faithful && (vote.support ? best.f.phi > 0f : best.f.phi < 0f);
            var with = Result.votes.Where(v => !string.IsNullOrEmpty(v.llmRationale)).ToList();
            Result.cefLlm = with.Count(v => v.llmFaithful) / (float)with.Count;
        }

        private static HashSet<string> Words(string text)
        {
            var stop = new HashSet<string> { "the", "and", "you", "your", "for", "that", "this", "with", "have", "has", "was", "are", "but", "not", "they", "them", "from", "who" };
            var set = new HashSet<string>();
            foreach (var w in (text ?? "").ToLowerInvariant().Split(' ', ',', '.', ':', ';', '!', '?', '(', ')', '"', '\''))
            {
                if (w.Length < 3 || stop.Contains(w)) continue;
                set.Add(w.Length > 5 ? w.Substring(0, 5) : w);
            }
            return set;
        }

        // ================================================================== 5. promises + seats + report

        public RoundResult Complete()
        {
            tools.promises?.FinalizeRound();   // every open deadline has passed; verdicts before scoring

            var standing = new Dictionary<string, float>();
            foreach (var m in minds)
            {
                float sum = minds.Where(o => o != m).Sum(o => supportForNpc.TryGetValue(o.AgentId, out var row) && row.TryGetValue(m.AgentId, out var v) ? v : 0f);
                standing[m.AgentId] = sum + contribution(m.AgentId) + (endorsed.Contains(m.AgentId) ? Cfg.endorsementBonus : 0f);
            }
            var barred = new HashSet<string>();
            if (Result.saboteurBarred) barred.Add(Result.saboteurId);
            Result.seated = SeatAllocator.Allocate(Result.playerSupported, Player, standing, barred, Cfg.seats, rng);
            Result.playerEscaped = Result.seated.Contains(Player);
            Result.saboteurEscaped = !string.IsNullOrEmpty(Result.saboteurId) && Result.seated.Contains(Result.saboteurId);
            foreach (var kv in standing.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal))
                Result.standings.Add(new StandingRecord
                {
                    characterId = kv.Key, standing = kv.Value, seated = Result.seated.Contains(kv.Key), barred = barred.Contains(kv.Key), endorsed = endorsed.Contains(kv.Key)
                });
            Result.stability = Stability(standing);
            Result.pacts = PlayerPacts();
            Result.keyMoments = KeyMoments();

            int stated = Result.votes.Sum(v => v.statedReasons);
            if (stated > 0) Result.cefVow = Result.votes.Sum(v => v.faithfulReasons) / (float)stated;
            var withReason = Result.votes.Where(v => v.statedReasons > 0).ToList();
            if (withReason.Count > 0)
                Result.cefTop1 = withReason.Count(v => v.features.First(f => v.support ? f.phi > 0f : f.phi < 0f).faithful) / (float)withReason.Count;

            NpcSpeech.VoteRequested -= OnVoteRequested;
            Last = Result;
            tools.logger?.Log("round_result", Result);
            return Result;
        }

        /// <summary>Hedonic check: for each left-behind NPC, which seated NPC would rather have had them than a co-rider?</summary>
        private List<string> Stability(Dictionary<string, float> standing)
        {
            var report = new List<string>();
            var seatedNpcs = Result.seated.Where(id => id != Player).ToList();
            foreach (var left in standing.Keys.Where(id => !Result.seated.Contains(id)).OrderBy(x => x, StringComparer.Ordinal))
            {
                var fans = new List<string>();
                foreach (var seated in seatedNpcs)
                {
                    if (!supportForNpc.TryGetValue(seated, out var row) || !row.TryGetValue(left, out var forLeft)) continue;
                    var riders = seatedNpcs.Where(o => o != seated && row.ContainsKey(o)).ToList();
                    if (riders.Any(o => row[o] < forLeft)) fans.Add(World.GetDisplayName(seated));
                }
                report.Add(fans.Count > 0
                    ? $"{World.GetDisplayName(left)} was left behind, though {string.Join(" and ", fans)} preferred them to a co-rider (not stable)."
                    : $"{World.GetDisplayName(left)} was left behind, and no seated NPC preferred them (stable).");
            }
            return report;
        }

        private List<PactRecord> PlayerPacts()
        {
            var list = new List<PactRecord>();
            if (tools.promises == null) return list;
            foreach (var p in tools.promises.All.Where(p => (p.promisorId == Player || p.promiseeId == Player) && p.status != PromiseStatus.Rejected && p.status != PromiseStatus.Proposed))
                list.Add(new PactRecord
                {
                    promiseId = p.promiseId, promisorId = p.promisorId, promiseeId = p.promiseeId, terms = tools.promises.Plain(p), status = p.status.ToString(),
                    verifiable = p.verifiability == Verifiability.Verifiable, whoKnew = p.informedOfVerdict.Where(id => id != Player).ToList(),
                });
            return list;
        }

        /// <summary>The moments that mattered most: evidence by total |φ| over all voters.</summary>
        private List<KeyMoment> KeyMoments()
        {
            var moments = new Dictionary<string, KeyMoment>();
            foreach (var f in Result.votes.SelectMany(v => v.features).Where(f => f.gameTime >= 0f))
            {
                string key = f.eventId ?? f.promiseId ?? f.sentence;
                if (key == null) continue;
                if (!moments.TryGetValue(key, out var m)) moments[key] = m = new KeyMoment { gameTime = f.gameTime, sentence = f.sentence };
                m.totalAbsPhi += Math.Abs(f.phi);
            }
            return moments.Values.OrderByDescending(m => m.totalAbsPhi).ThenBy(m => m.gameTime).Take(5).OrderBy(m => m.gameTime).ToList();
        }

        /// <summary>An ending without a vote: the floor sealed before the elevator ran (normal play).</summary>
        public RoundResult CompleteSealed(IEnumerable<string> missingRepairs)
        {
            tools.promises?.FinalizeRound();
            Result.endReason = "sealed";
            Result.finaleReached = false;
            Result.gameSeconds = tools.clock();
            Result.repairsMissing = (missingRepairs ?? Enumerable.Empty<string>()).ToList();
            Result.pacts = PlayerPacts();
            NpcSpeech.VoteRequested -= OnVoteRequested;
            Last = Result;
            tools.logger?.Log("round_result", Result);
            return Result;
        }
    }
}
