using UnityEngine;

namespace LiftPact.Player
{
    /// <summary>Player torch (F to toggle): keeps the blackout readable and adds horror atmosphere. Visual only.</summary>
    [RequireComponent(typeof(Light))]
    public class Flashlight : MonoBehaviour
    {
        [SerializeField] private bool startOn = true;
        private Light torch;

        private void Awake()
        {
            torch = GetComponent<Light>();
            torch.enabled = startOn;
        }

        private void Update()
        {
            if (InputReader.FlashlightTogglePressed && !FirstPersonController.InputBlocked) torch.enabled = !torch.enabled;
        }
    }
}
