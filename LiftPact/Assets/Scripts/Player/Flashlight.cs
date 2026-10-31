using UnityEngine;
using LiftPact.Core;

namespace LiftPact.Player
{
    /// <summary>Player torch (F toggles, or hold F in Settings): keeps the blackout readable and adds horror atmosphere. Visual only.</summary>
    [RequireComponent(typeof(Light))]
    public class Flashlight : MonoBehaviour
    {
        private const float FullFrom = 3.5f, Dimmest = 0.06f;

        [SerializeField] private bool startOn = true;
        private Light torch;
        private float brightest;

        private void Awake()
        {
            torch = GetComponent<Light>();
            torch.enabled = startOn;
            brightest = torch.intensity;
        }

        /// <summary>
        /// Light falls off with the square of distance, so a torch tuned for across a room blinds at arm's length: faces go white
        /// and a board's writing disappears. Inside FullFrom it dims by that same square, keeping what it lights evenly exposed.
        /// </summary>
        public static float CloseFactor(float distance) => Mathf.Max(Dimmest, Mathf.Clamp01(distance / FullFrom) * Mathf.Clamp01(distance / FullFrom));

        private void Dim()
        {
            float d = Physics.Raycast(transform.position, transform.forward, out var hit, FullFrom, ~0, QueryTriggerInteraction.Ignore) ? hit.distance : FullFrom;
            torch.intensity = Mathf.MoveTowards(torch.intensity, brightest * CloseFactor(d), brightest * 3f * Time.unscaledDeltaTime);
        }

        private void Update()
        {
            if (torch.enabled) Dim();
            if (FirstPersonController.InputBlocked) return;
            if (GameSettings.FlashlightHold) torch.enabled = InputReader.FlashlightHeld;
            else if (InputReader.FlashlightTogglePressed) torch.enabled = !torch.enabled;
        }
    }
}
