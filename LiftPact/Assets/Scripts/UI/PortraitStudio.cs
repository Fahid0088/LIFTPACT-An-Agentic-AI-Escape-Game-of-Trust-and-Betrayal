using System;
using System.Collections.Generic;
using UnityEngine;
using LiftPact.Agents;

namespace LiftPact.UI
{
    /// <summary>
    /// Polaroids of the NPCs for the dossier and the board: one small RenderTexture each, retaken when a screen opens. A flash and
    /// a short far plane, so a face reads in the blackout's red light and the background is the NPC's colour, not whoever stands behind.
    /// </summary>
    public class PortraitStudio : IDisposable
    {
        private readonly Dictionary<string, RenderTexture> photos = new Dictionary<string, RenderTexture>();
        private readonly UITheme theme;
        private Camera camera;
        private Light flash;

        public PortraitStudio(UITheme theme) => this.theme = theme;

        public Texture Take(AgentController a)
        {
            if (!photos.TryGetValue(a.AgentId, out var rt))
            {
                rt = new RenderTexture(256, 256, 16) { name = "Polaroid_" + a.AgentId };
                photos[a.AgentId] = rt;
            }
            if (camera == null)
            {
                var go = new GameObject("PolaroidCamera");
                camera = go.AddComponent<Camera>();
                camera.enabled = false;
                camera.fieldOfView = 26f;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 1.7f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                flash = new GameObject("Flash").AddComponent<Light>();
                flash.transform.SetParent(go.transform, false);
                flash.type = LightType.Spot;
                flash.spotAngle = 70f;
                flash.range = 4f;
                flash.intensity = 1.2f;
                flash.color = new Color(1f, 0.96f, 0.9f);
                flash.shadows = LightShadows.None;
                flash.enabled = false;
            }
            var head = DialogueController.HeadOf(a);
            camera.transform.position = head + a.transform.forward * 1.05f + Vector3.up * 0.03f;
            camera.transform.LookAt(head - Vector3.up * 0.06f);
            camera.backgroundColor = Color.Lerp(theme.midnight, a.Profile.signatureColor, 0.3f);
            camera.targetTexture = rt;
            flash.enabled = true;
            camera.Render();
            flash.enabled = false;
            camera.targetTexture = null;
            return rt;
        }

        /// <summary>The last photo, without taking a new one (null before the first).</summary>
        public Texture Last(string agentId) => photos.TryGetValue(agentId, out var rt) ? rt : null;

        public void Dispose()
        {
            foreach (var rt in photos.Values) if (rt != null) rt.Release();
            photos.Clear();
            if (camera != null) UnityEngine.Object.Destroy(camera.gameObject);
        }
    }
}
