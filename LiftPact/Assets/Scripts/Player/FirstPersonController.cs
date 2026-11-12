using UnityEngine;
using LiftPact.Core;

namespace LiftPact.Player
{
    /// <summary>
    /// Simple first-person movement: WASD, mouse look, Shift to walk faster.
    /// Look only works while the cursor is locked (click the game view to lock; browsers require a click).
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class FirstPersonController : MonoBehaviour
    {
        [SerializeField] private Transform cameraPivot;
        [SerializeField] private float walkSpeed = 3.2f;
        [SerializeField] private float sprintSpeed = 5.2f;
        [SerializeField] private float lookSensitivity = 0.12f;
        [SerializeField] private float gravity = -18f;

        /// <summary>Set by UI (pause menu, dialogue) to freeze movement and look.</summary>
        public static bool InputBlocked { get; set; }

        private CharacterController controller;
        private float pitch;
        private float verticalVelocity;

        public void Configure(Transform pivot) => cameraPivot = pivot;

        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            InputBlocked = false;
        }

        private void Update()
        {
            if (!InputBlocked && Cursor.lockState != CursorLockMode.Locked && InputReader.ClickPressed)
                SetCursorLocked(true);

            bool canControl = !InputBlocked && Cursor.lockState == CursorLockMode.Locked;

            if (canControl) Look();
            Move(canControl ? InputReader.Move : Vector2.zero);
        }

        private void Look()
        {
            Vector2 delta = InputReader.LookDelta * lookSensitivity * GameSettings.Sensitivity;
            transform.Rotate(0f, delta.x, 0f);
            pitch = Mathf.Clamp(pitch + (GameSettings.InvertY ? delta.y : -delta.y), -80f, 80f);
            if (cameraPivot != null) cameraPivot.localEulerAngles = new Vector3(pitch, 0f, 0f);
        }

        private void Move(Vector2 input)
        {
            float speed = InputReader.SprintHeld ? sprintSpeed : walkSpeed;
            Vector3 horizontal = (transform.right * input.x + transform.forward * input.y) * speed;

            if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
            verticalVelocity += gravity * Time.deltaTime;

            controller.Move((horizontal + Vector3.up * verticalVelocity) * Time.deltaTime);
        }

        /// <summary>Softly turns body (yaw) and camera (pitch) toward a point; t = blend this frame (dialogue framing).</summary>
        public void LookTowards(Vector3 point, float t)
        {
            Vector3 eye = cameraPivot != null ? cameraPivot.position : transform.position;
            Vector3 dir = point - eye;
            Vector3 flat = new Vector3(dir.x, 0f, dir.z);
            if (flat.sqrMagnitude > 0.0001f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat), t);
            float targetPitch = -Mathf.Atan2(dir.y, flat.magnitude) * Mathf.Rad2Deg;
            pitch = Mathf.Lerp(pitch, Mathf.Clamp(targetPitch, -80f, 80f), t);
            if (cameraPivot != null) cameraPivot.localEulerAngles = new Vector3(pitch, 0f, 0f);
        }

        /// <summary>The game asked for the pointer lock and hasn't released it: losing it now came from outside (a browser's Esc, alt-tab).</summary>
        public static bool WantsLock { get; private set; }

        public static void SetCursorLocked(bool locked)
        {
            WantsLock = locked;
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }
    }
}
