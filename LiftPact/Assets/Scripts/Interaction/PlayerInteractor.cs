using UnityEngine;
using LiftPact.Player;
using LiftPact.World;

namespace LiftPact.Interaction
{
    /// <summary>Raycasts from the camera, exposes the current prompt to the HUD and handles the E key.</summary>
    public class PlayerInteractor : MonoBehaviour
    {
        [SerializeField] private Camera viewCamera;
        [SerializeField] private float reach = 2.6f;

        public string CurrentPrompt { get; private set; }
        /// <summary>What the player is looking at, if it can be used (hints).</summary>
        public IInteractable CurrentTarget => target;
        public string LastFeedback { get; private set; }
        public float LastFeedbackTime { get; private set; } = -100f;

        private CharacterIdentity identity;
        private IInteractable target;

        public void Configure(Camera cam) => viewCamera = cam;

        private void Awake()
        {
            identity = GetComponent<CharacterIdentity>();
            if (viewCamera == null) viewCamera = GetComponentInChildren<Camera>();
        }

        private void Update()
        {
            FindTarget();

            if (target != null && !FirstPersonController.InputBlocked && InputReader.InteractPressed)
            {
                string feedback = target.Interact(identity.CharacterId);
                if (!string.IsNullOrEmpty(feedback)) ShowFeedback(feedback);
            }
        }

        private void FindTarget()
        {
            target = null;
            CurrentPrompt = null;
            if (viewCamera == null) return;

            var ray = new Ray(viewCamera.transform.position, viewCamera.transform.forward);
            if (!Physics.Raycast(ray, out var hit, reach, ~0, QueryTriggerInteraction.Ignore)) return;

            var interactable = hit.collider.GetComponentInParent<IInteractable>();
            if (interactable == null) return;

            string prompt = interactable.GetPrompt(identity.CharacterId);
            if (string.IsNullOrEmpty(prompt)) return;

            target = interactable;
            CurrentPrompt = prompt;
        }

        public void ShowFeedback(string message)
        {
            LastFeedback = message;
            LastFeedbackTime = Time.unscaledTime;
        }
    }
}
