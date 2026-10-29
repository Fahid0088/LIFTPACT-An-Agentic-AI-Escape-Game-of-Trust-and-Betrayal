using System;
using TMPro;
using UnityEngine;
using LiftPact.Agents.Actions;

namespace LiftPact.Agents
{
    /// <summary>Raised whenever a character says something out loud (subtitles for players in the same room).</summary>
    public static class NpcSpeech
    {
        public static event Action<string, string> Said;
        public static void Raise(string speakerId, string text) => Said?.Invoke(speakerId, text);
    }

    /// <summary>The NPC's physical side for the brain: NavMesh movement, idle routine on/off, speech bubble.</summary>
    [RequireComponent(typeof(NpcController), typeof(NpcRoutine))]
    public class NpcBody : MonoBehaviour, IAgentBody
    {
        [SerializeField] private TextMeshPro speechBubble;
        [SerializeField] private float bubbleSeconds = 3.5f;

        private NpcController mover;
        private NpcRoutine routine;
        private float hideBubbleAt;

        public void Configure(TextMeshPro bubble) => speechBubble = bubble;

        private void Awake()
        {
            mover = GetComponent<NpcController>();
            routine = GetComponent<NpcRoutine>();
            if (speechBubble != null) speechBubble.gameObject.SetActive(false);
        }

        private void Update()
        {
            if (speechBubble != null && speechBubble.gameObject.activeSelf && Time.time > hideBubbleAt)
                speechBubble.gameObject.SetActive(false);
        }

        public Vector3 Position => transform.position;
        public bool CanReach(Vector3 destination) => mover.CanReach(destination);
        public bool MoveTo(Vector3 destination) => mover.MoveTo(destination);
        public bool IsMoving => mover.IsMoving;
        public void Stop() => mover.Stop();

        public void SetIdleRoutine(bool active)
        {
            if (routine.Paused == !active) return;
            routine.Paused = !active;
            if (!active && mover.IsMoving) mover.Stop();
        }

        public void Say(string text)
        {
            if (speechBubble == null || string.IsNullOrEmpty(text)) return;
            speechBubble.text = text;
            speechBubble.gameObject.SetActive(true);
            hideBubbleAt = Time.time + bubbleSeconds;
        }
    }
}
