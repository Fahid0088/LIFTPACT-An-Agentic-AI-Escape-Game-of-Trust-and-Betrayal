using UnityEngine;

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
            Vector2 delta = InputReader.LookDelta * lookSensitivity;
            transform.Rotate(0f, delta.x, 0f);
            pitch = Mathf.Clamp(pitch - delta.y, -80f, 80f);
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

        public static void SetCursorLocked(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }
    }
}
