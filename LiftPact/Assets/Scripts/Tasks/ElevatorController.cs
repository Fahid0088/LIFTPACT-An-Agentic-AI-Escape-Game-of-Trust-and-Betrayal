using UnityEngine;
using UnityEngine.AI;
using LiftPact.Core;
using LiftPact.World;

namespace LiftPact.Tasks
{
    /// <summary>
    /// Watches repair progress. When every required repair flag is set, the engine marks the elevator
    /// operational and opens its doors. Later this is where the final vote is triggered.
    /// </summary>
    public class ElevatorController : MonoBehaviour
    {
        [SerializeField] private string[] requiredTaskIds = new string[0];
        [SerializeField] private Transform leftDoor;
        [SerializeField] private Transform rightDoor;
        [SerializeField] private float doorTravel = 0.95f;
        [SerializeField] private Light elevatorLight;

        private Vector3 leftClosed, rightClosed;
        private bool open;

        public void Configure(string[] taskIds, Transform left, Transform right, Light light)
        {
            requiredTaskIds = taskIds; leftDoor = left; rightDoor = right; elevatorLight = light;
        }

        private void Start()
        {
            if (leftDoor != null) leftClosed = leftDoor.localPosition;
            if (rightDoor != null) rightClosed = rightDoor.localPosition;
            if (elevatorLight != null) elevatorLight.enabled = false;
            RoundManager.Instance.Events.OnEvent += HandleEvent;
        }

        private void OnDestroy()
        {
            if (RoundManager.Instance != null) RoundManager.Instance.Events.OnEvent -= HandleEvent;
        }

        private void HandleEvent(WorldEvent e)
        {
            if (e.type == WorldEventType.RepairCompleted) CheckReady();
            else if (e.type == WorldEventType.ElevatorOperational) OpenDoors();
        }

        private void CheckReady()
        {
            var world = RoundManager.Instance.World;
            foreach (var id in requiredTaskIds)
                if (!world.HasFlag(id)) return;
            world.MarkElevatorOperational(); // publishes ElevatorOperational, which opens the doors
        }

        private void OpenDoors()
        {
            open = true;
            // Closed doors carve the NavMesh so NPCs can't path into the car; opening lifts that.
            foreach (var door in new[] { leftDoor, rightDoor })
                if (door != null && door.TryGetComponent<NavMeshObstacle>(out var obstacle)) obstacle.enabled = false;
            if (elevatorLight != null) elevatorLight.enabled = true;
        }

        /// <summary>The finale: the car leaves with whoever boarded.</summary>
        public void CloseDoors() => open = false;

        private void Update()
        {
            float t = Time.deltaTime * 1.2f;
            if (leftDoor != null)
                leftDoor.localPosition = Vector3.MoveTowards(leftDoor.localPosition,
                    open ? leftClosed + Vector3.left * doorTravel : leftClosed, t);
            if (rightDoor != null)
                rightDoor.localPosition = Vector3.MoveTowards(rightDoor.localPosition,
                    open ? rightClosed + Vector3.right * doorTravel : rightClosed, t);
        }
    }
}
