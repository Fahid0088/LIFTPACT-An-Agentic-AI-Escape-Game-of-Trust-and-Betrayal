using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Agents
{
    /// <summary>
    /// Deterministic idle life: walk to a point of interest chosen by the archetype's room preferences,
    /// linger, choose again. Uses a per-NPC random stream derived from the round seed, so the same seed
    /// replays the same choices. Unreachable points (e.g. behind a locked door) are skipped.
    /// Later phases pause this routine whenever the agent is executing a real plan.
    /// </summary>
    [RequireComponent(typeof(NpcController), typeof(AgentController))]
    public class NpcRoutine : MonoBehaviour
    {
        [Serializable]
        private class MoveLog
        {
            public string agentId;
            public string poiId;
            public string roomId;
        }

        private enum Phase { Waiting, Moving, Dwelling }

        [Tooltip("Lets locked-door NavMesh obstacles carve before the first path is planned.")]
        [SerializeField] private float startDelay = 0.75f;
        [SerializeField] private int maxAttempts = 8;
        [SerializeField] private float facePlayerDistance = 2f;
        [SerializeField] private float bondedRoomBonus = 3f;

        public bool Paused { get; set; }
        public string CurrentPoiId => currentPoi != null ? currentPoi.PoiId : null;

        /// <summary>Destinations chosen so far (for tests and the debug panel).</summary>
        public List<string> DestinationHistory { get; } = new List<string>();

        private NpcController mover;
        private AgentController agent;
        private System.Random rng;
        private Phase phase = Phase.Waiting;
        private float timer;
        private PointOfInterest currentPoi;
        private Vector3 standOffset;
        private Transform player;

        private void Awake()
        {
            mover = GetComponent<NpcController>();
            agent = GetComponent<AgentController>();
        }

        private void Start()
        {
            rng = SeedUtil.CreateRng(RoundManager.Instance.Seed, "routine:" + agent.AgentId);

            // Fixed personal offset so NPCs sharing a POI don't stand inside each other.
            float angle = SeedUtil.Derive(0, agent.AgentId) % 360;
            standOffset = Quaternion.Euler(0, angle, 0) * Vector3.forward * 0.45f;

            timer = startDelay;
            mover.Arrived += OnArrived;
            mover.Stuck += ChooseNext;

            foreach (var id in FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None))
                if (id.CharacterId == CharacterIdentity.PlayerId) player = id.transform;
        }

        private void OnDestroy()
        {
            if (mover == null) return;
            mover.Arrived -= OnArrived;
            mover.Stuck -= ChooseNext;
        }

        private void Update()
        {
            if (Paused || phase == Phase.Moving) return;

            // Idle behaviour: face the player when they come close, otherwise face the POI's direction.
            if (player != null && Vector3.Distance(player.position, transform.position) < facePlayerDistance)
                mover.FaceTowards(player.position);
            else if (currentPoi != null)
                mover.FaceTowards(transform.position + currentPoi.transform.forward);

            timer -= Time.deltaTime;
            if (timer <= 0f) ChooseNext();
        }

        private void OnArrived()
        {
            phase = Phase.Dwelling;
            var dwell = agent.Profile.dwellSeconds;
            timer = Mathf.Lerp(dwell.x, dwell.y, (float)rng.NextDouble());
            agent.State.SetSinglePlanStep("Wait", currentPoi != null ? currentPoi.PoiId : null,
                $"Lingering at {currentPoi?.PoiId} ({RoomZone.DisplayNameOf(currentPoi?.RoomId)})");
        }

        private void ChooseNext()
        {
            if (Paused) return;

            // Stable order (by id) + seeded weighted choice => deterministic for a given seed.
            var candidates = PointOfInterest.All.Where(p => p != currentPoi)
                                                .OrderBy(p => p.PoiId, StringComparer.Ordinal).ToList();
            var weights = candidates.Select(Weight).ToArray();

            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                int index = WeightedPick(rng, weights);
                if (index < 0) break;

                var poi = candidates[index];
                if (mover.MoveTo(poi.transform.position + standOffset))
                {
                    currentPoi = poi;
                    phase = Phase.Moving;
                    DestinationHistory.Add(poi.PoiId);
                    agent.State.CurrentGoal = new AgentGoal { type = GoalType.Explore, targetId = poi.RoomId };
                    agent.State.SetSinglePlanStep("MoveTo", poi.PoiId,
                        $"Walk to {poi.PoiId} ({RoomZone.DisplayNameOf(poi.RoomId)})");
                    RoundManager.Instance.Logger.Log("npc_move", new MoveLog { agentId = agent.AgentId, poiId = poi.PoiId, roomId = poi.RoomId });
                    return;
                }
                weights[index] = 0f; // unreachable right now (locked door) — try another
            }

            // Nothing reachable: wait a moment and try again.
            phase = Phase.Dwelling;
            timer = 2f;
        }

        private float Weight(PointOfInterest poi)
        {
            var profile = agent.Profile;
            float w = profile.GetRoomWeight(poi.RoomId);

            // Protector archetype gravitates to wherever the bonded character currently is.
            if (!string.IsNullOrEmpty(profile.bondedCharacterId) &&
                RoundManager.Instance.World.GetCharacterRoom(profile.bondedCharacterId) == poi.RoomId)
                w += bondedRoomBonus;

            return w * poi.Weight;
        }

        /// <summary>Picks an index with probability proportional to its weight. Returns -1 if all weights are 0.</summary>
        public static int WeightedPick(System.Random rng, IReadOnlyList<float> weights)
        {
            float total = 0f;
            foreach (var w in weights) total += Mathf.Max(0f, w);
            if (total <= 0f) return -1;

            double roll = rng.NextDouble() * total;
            for (int i = 0; i < weights.Count; i++)
            {
                roll -= Mathf.Max(0f, weights[i]);
                if (roll < 0) return i;
            }
            for (int i = weights.Count - 1; i >= 0; i--)
                if (weights[i] > 0f) return i;
            return -1;
        }
    }
}
