using System;
using System.Collections.Generic;
using System.Linq;
using LiftPact.Agents.Decision;

namespace LiftPact.Networking
{
    /// <summary>
    /// Decides WHICH LLM calls happen: at most N in flight (default 2), a per-agent cooldown outside conversations
    /// (default 15 game s), a per-round cap and a spending cap (gameplay / experiment, per process), with a priority
    /// queue: conversation &gt; betrayal &gt; routine (FIFO within a priority). Jobs that wait too long are dropped
    /// (routine after MaxQueueSeconds, betrayal after twice that; a conversation is never dropped), so a slow model
    /// sheds load instead of building a backlog.
    /// Plain C# with injected clocks, so EditMode tests drive it directly.
    /// </summary>
    public class LlmBudgetManager
    {
        public class Job
        {
            public string agentId;
            public string endpoint;
            public LlmPriority priority;
            public bool inConversation;
            /// <summary>Starts the call; it MUST call the given Action(costUsd) exactly once when finished.</summary>
            public Action<Action<float>> start;
            /// <summary>Called instead of start when the job is dropped from the queue.</summary>
            public Action<string> dropped;
            internal float enqueuedAtReal;
            internal long order;
        }

        public int MaxConcurrent { get; set; } = 2;
        public float AgentCooldown { get; set; } = 15f;
        public int RoundCap { get; set; } = 250;
        public float MaxQueueSeconds { get; set; } = 6f;
        public float CostCapUsd { get; set; } = 2f;

        /// <summary>Spent in this process (survives round reloads of a batch, like the backend's daily cap).</summary>
        public static float ProcessSpentUsd { get; private set; }

        public int Running { get; private set; }
        public int Started { get; private set; }
        public int Completed { get; private set; }
        public float RoundSpentUsd { get; private set; }
        public Dictionary<string, int> Refusals { get; } = new Dictionary<string, int>();
        public int Queued => queue.Count;

        private readonly Func<float> gameClock, realClock;
        private readonly List<Job> queue = new List<Job>();
        private readonly Dictionary<string, float> lastDecide = new Dictionary<string, float>();
        private long nextOrder;

        public LlmBudgetManager(Func<float> gameClock, Func<float> realClock)
        {
            this.gameClock = gameClock;
            this.realClock = realClock;
        }

        /// <summary>Accepts or refuses a job now. Refused jobs never run (the caller stays offline).</summary>
        public bool TryEnqueue(Job job, out string refusal)
        {
            refusal = null;
            if (Started + queue.Count >= RoundCap) refusal = "round cap";
            else if (ProcessSpentUsd >= CostCapUsd) refusal = "budget cap";
            else if (job.endpoint == "decide" && !job.inConversation && job.priority != LlmPriority.Conversation &&
                     lastDecide.TryGetValue(job.agentId, out var t) && gameClock() - t < AgentCooldown) refusal = "agent cooldown";
            else if (job.endpoint == "decide" && queue.Any(q => q.agentId == job.agentId && q.endpoint == "decide")) refusal = "already queued";

            if (refusal != null)
            {
                Refusals[refusal] = Refusals.TryGetValue(refusal, out var n) ? n + 1 : 1;
                return false;
            }
            if (job.endpoint == "decide") lastDecide[job.agentId] = gameClock();
            job.enqueuedAtReal = realClock();
            job.order = nextOrder++;
            queue.Add(job);
            Pump();
            return true;
        }

        /// <summary>Starts queued jobs while slots are free and drops stale routine jobs. Call every frame.</summary>
        public void Pump()
        {
            float now = realClock();
            foreach (var stale in queue.Where(j => j.priority != LlmPriority.Conversation &&
                                                   now - j.enqueuedAtReal > MaxQueueSeconds * (j.priority == LlmPriority.Routine ? 1f : 2f)).ToList())
            {
                queue.Remove(stale);
                Refusals["queue timeout"] = Refusals.TryGetValue("queue timeout", out var n) ? n + 1 : 1;
                stale.dropped?.Invoke("waited too long for a free LLM slot");
            }
            while (Running < MaxConcurrent && queue.Count > 0)
            {
                var job = queue.OrderBy(j => (int)j.priority).ThenBy(j => j.order).First();
                queue.Remove(job);
                Running++;
                Started++;
                bool finished = false;
                job.start(cost =>
                {
                    if (finished) return;
                    finished = true;
                    Running--;
                    Completed++;
                    RoundSpentUsd += cost;
                    ProcessSpentUsd += cost;
                });
            }
        }

        /// <summary>Drops everything still waiting (scene unload / backend went offline).</summary>
        public void Flush(string reason)
        {
            foreach (var job in queue.ToList()) job.dropped?.Invoke(reason);
            queue.Clear();
        }

        /// <summary>Tests only: forget the process-wide spend.</summary>
        public static void ResetProcessSpend() => ProcessSpentUsd = 0f;
    }
}
