using UnityEngine;
using UnityEngine.UI;

namespace LiftPact.UI
{
    /// <summary>
    /// Renders a canvas to a texture at an exact size, through a throwaway camera far from the hotel: the share card and the
    /// lobby's physical board. Overlay canvases draw straight to the screen and can't be read back, so the canvas goes through
    /// camera mode for the shot and returns to how it was.
    /// </summary>
    public static class UiCapture
    {
        private static readonly Vector3 Studio = new Vector3(0f, -2000f, 0f);

        /// <summary>Renders into an existing RenderTexture. The canvas must be active.</summary>
        public static void Render(GameObject canvasRoot, RenderTexture target, Color clear)
        {
            var canvas = canvasRoot.GetComponent<Canvas>();
            var scaler = canvasRoot.GetComponent<CanvasScaler>();
            var mode = canvas.renderMode;
            var scaleMode = scaler != null ? scaler.uiScaleMode : CanvasScaler.ScaleMode.ConstantPixelSize;

            var go = new GameObject("UiCaptureCamera");
            go.transform.position = Studio;
            var cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.orthographic = true;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 20f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = clear;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.targetTexture = target;

            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 5f;
            if (scaler != null)
            {
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
                scaler.scaleFactor = target.width / (float)ReferenceWidth(canvasRoot, target.width);
            }
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)canvasRoot.transform);
            Canvas.ForceUpdateCanvases();
            cam.Render();

            cam.targetTexture = null;
            Object.DestroyImmediate(go);
            canvas.renderMode = mode;
            canvas.worldCamera = null;
            if (scaler != null) scaler.uiScaleMode = scaleMode;
        }

        private static int ReferenceWidth(GameObject root, int fallback)
        {
            var size = root.GetComponent<CaptureSize>();
            return size != null ? size.width : fallback;
        }

        /// <summary>A readable copy at w×h pixels.</summary>
        public static Texture2D Grab(GameObject canvasRoot, int w, int h, Color clear)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Render(canvasRoot, rt, clear);
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            rt.Release();
            Object.Destroy(rt);
            return tex;
        }
    }
}
