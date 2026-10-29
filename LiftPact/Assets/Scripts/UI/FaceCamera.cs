using UnityEngine;

namespace LiftPact.UI
{
    /// <summary>Billboard: keeps world-space labels (NPC names, emotes) readable from the player's camera.</summary>
    public class FaceCamera : MonoBehaviour
    {
        private Camera cam;

        private void LateUpdate()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null) return;
            transform.rotation = Quaternion.LookRotation(transform.position - cam.transform.position);
        }
    }
}
