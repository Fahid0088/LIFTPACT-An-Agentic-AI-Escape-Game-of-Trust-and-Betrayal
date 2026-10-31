using TMPro;
using UnityEngine;
using LiftPact.Core;

namespace LiftPact.UI
{
    /// <summary>The floating name over an NPC: for telling people apart across a room, so it goes away up close, in a conversation and before the round.</summary>
    [RequireComponent(typeof(TextMeshPro))]
    public class NpcNameLabel : MonoBehaviour
    {
        private const float HideWithin = 2.6f;

        private Renderer label;
        private Camera cam;

        private void Awake()
        {
            label = GetComponent<Renderer>();
            if (Experiment.IsActive) enabled = false;
        }

        private void LateUpdate()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null) return;
            bool show = !GameFlow.InFrontEnd && !DialogueController.IsOpen && (cam.transform.position - transform.position).sqrMagnitude > HideWithin * HideWithin;
            if (label.enabled != show) label.enabled = show;
        }
    }
}
