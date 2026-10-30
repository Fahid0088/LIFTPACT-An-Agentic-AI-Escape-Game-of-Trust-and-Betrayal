using UnityEngine;
using LiftPact.Core;

namespace LiftPact.World
{
    /// <summary>
    /// Keeps at most <see cref="MaxPointLights"/> realtime point lights on, nearest to the camera first; with the flashlight
    /// that's the budget of 8. Lights further away only leak through walls anyway, and their baked bounce stays.
    /// </summary>
    public class LightBudget : MonoBehaviour
    {
        public const int MaxPointLights = 7;

        private Light[] lights;
        private float[] distances;
        private Camera cam;

        private void Start()
        {
            if (Experiment.IsActive) { enabled = false; return; }
            var found = new System.Collections.Generic.List<Light>();
            foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (l.type == LightType.Point && l.GetComponentInParent<LiftPact.Tasks.ElevatorController>() == null) found.Add(l);
            lights = found.ToArray();
            distances = new float[lights.Length];
        }

        private void Update()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            // Insertion sort: a dozen lights, nearly sorted from the last frame, no allocation.
            for (int i = 0; i < lights.Length; i++) distances[i] = (lights[i].transform.position - eye).sqrMagnitude;
            for (int i = 1; i < lights.Length; i++)
            {
                var l = lights[i];
                float d = distances[i];
                int j = i - 1;
                for (; j >= 0 && distances[j] > d; j--)
                {
                    lights[j + 1] = lights[j];
                    distances[j + 1] = distances[j];
                }
                lights[j + 1] = l;
                distances[j + 1] = d;
            }
            for (int i = 0; i < lights.Length; i++) lights[i].enabled = i < MaxPointLights;
        }
    }
}
