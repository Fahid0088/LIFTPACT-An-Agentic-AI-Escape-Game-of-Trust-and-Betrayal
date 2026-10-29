using System;
using UnityEngine;
using UnityEngine.AI;

namespace LiftPact.Agents
{
    /// <summary>
    /// Low-level NPC movement on the NavMesh. Deterministic Unity navigation only — the LLM never moves NPCs
    /// directly; later phases call MoveTo through the validated MoveTo tool.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class NpcController : MonoBehaviour
    {
        [SerializeField] private float stuckSeconds = 4f;
        [SerializeField] private float arrivalTolerance = 0.25f;

        /// <summary>Destinations inside obstacles (a generator, a desk) snap to the nearest walkable point within this radius.</summary>
        private const float SampleRadius = 2.0f;

        public event Action Arrived;
        public event Action Stuck;

        public bool IsMoving { get; private set; }
        public Vector3 Destination { get; private set; }

        private NavMeshAgent agent;
        private float stuckTimer;
        private Vector3 lastPosition;

        public NavMeshAgent Agent => agent;

        private void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
        }

        /// <summary>
        /// Starts moving if a COMPLETE path exists (e.g. not blocked by a locked door).
        /// Returns false without moving when the destination is unreachable.
        /// </summary>
        public bool MoveTo(Vector3 destination)
        {
            if (!agent.isOnNavMesh) return false;
            if (!NavMesh.SamplePosition(destination, out var hit, SampleRadius, NavMesh.AllAreas)) return false;

            var path = new NavMeshPath();
            if (!agent.CalculatePath(hit.position, path) || path.status != NavMeshPathStatus.PathComplete) return false;

            agent.SetPath(path);
            Destination = hit.position;
            IsMoving = true;
            stuckTimer = 0f;
            lastPosition = transform.position;
            return true;
        }

        /// <summary>True if a complete NavMesh path exists (no locked door in the way).</summary>
        public bool CanReach(Vector3 destination)
        {
            if (!agent.isOnNavMesh) return false;
            if (!NavMesh.SamplePosition(destination, out var hit, SampleRadius, NavMesh.AllAreas)) return false;
            var path = new NavMeshPath();
            return agent.CalculatePath(hit.position, path) && path.status == NavMeshPathStatus.PathComplete;
        }

        public void Stop()
        {
            if (agent.isOnNavMesh) agent.ResetPath();
            IsMoving = false;
        }

        /// <summary>Turns smoothly toward a world point (used while idle at a POI or facing the player).</summary>
        public void FaceTowards(Vector3 point, float degreesPerSecond = 240f)
        {
            Vector3 dir = point - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return;
            var target = Quaternion.LookRotation(dir);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, degreesPerSecond * Time.deltaTime);
        }

        private void Update()
        {
            if (!IsMoving) return;

            if (!agent.pathPending && agent.remainingDistance <= agent.stoppingDistance + arrivalTolerance)
            {
                IsMoving = false;
                Arrived?.Invoke();
                return;
            }

            // Stuck detection: barely moved for stuckSeconds while a path is active.
            if ((transform.position - lastPosition).sqrMagnitude < 0.0025f) stuckTimer += Time.deltaTime;
            else stuckTimer = 0f;
            lastPosition = transform.position;

            if (stuckTimer >= stuckSeconds)
            {
                Stop();
                Stuck?.Invoke();
            }
        }
    }
}
