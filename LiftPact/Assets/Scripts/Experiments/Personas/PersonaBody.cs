using UnityEngine;
using UnityEngine.AI;
using LiftPact.Player;

namespace LiftPact.Experiments.Personas
{
    /// <summary>
    /// Moves the PLAYER body along NavMesh paths for a scripted persona (no keyboard input). Replaces the
    /// first-person controller for the round; RoomLocator keeps reporting the player's room as usual, so witnesses,
    /// same-room checks and perception work exactly as for a human player.
    /// </summary>
    public class PersonaBody : MonoBehaviour
    {
        public float speed = 3.2f;   // the FirstPersonController walk speed

        private Vector3[] corners = new Vector3[0];
        private int corner;
        private float heightOffset;
        private NavMeshPath path;   // Unity only allows creating it in Awake/Start

        public bool IsMoving => corner < corners.Length;
        public Vector3 Position => transform.position;

        private void Awake()
        {
            path = new NavMeshPath();
            var fps = GetComponent<FirstPersonController>();
            if (fps != null) fps.enabled = false;
            var cc = GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            heightOffset = NavMesh.SamplePosition(transform.position, out var hit, 3f, NavMesh.AllAreas) ? transform.position.y - hit.position.y : 0.05f;
        }

        /// <summary>Plans a complete path to the destination (nearest NavMesh point). False if unreachable.</summary>
        public bool MoveTo(Vector3 destination)
        {
            if (!NavMesh.SamplePosition(transform.position, out var from, 3f, NavMesh.AllAreas)) return false;
            if (!NavMesh.SamplePosition(destination, out var to, 2.5f, NavMesh.AllAreas)) return false;
            if (!NavMesh.CalculatePath(from.position, to.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
                return false;
            corners = path.corners;
            corner = 0;
            return true;
        }

        public void Stop()
        {
            corners = new Vector3[0];
            corner = 0;
        }

        private void Update()
        {
            float step = speed * Time.deltaTime;
            while (step > 0f && corner < corners.Length)
            {
                var target = corners[corner] + Vector3.up * heightOffset;
                var delta = target - transform.position;
                float dist = delta.magnitude;
                if (dist <= step)
                {
                    transform.position = target;
                    step -= dist;
                    corner++;
                }
                else
                {
                    transform.position += delta / dist * step;
                    var flat = new Vector3(delta.x, 0f, delta.z);
                    if (flat.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(flat);
                    step = 0f;
                }
            }
        }
    }
}
