using System;
using System.IO;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace LiftPact.UI
{
    /// <summary>Saving a file and copying text, the two things a browser build has to ask the page to do (Plugins/WebGL/LiftPactWeb.jslib).</summary>
    public static class WebBridge
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void LiftPactDownload(string fileName, byte[] bytes, int length);
        [DllImport("__Internal")] private static extern void LiftPactCopyText(string text);
#endif

        /// <summary>Windows and Editor: writes to Pictures/LiftPact and returns the path. Web: starts a browser download and returns the file name.</summary>
        public static string SaveFile(string fileName, byte[] bytes, string directory = null)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            LiftPactDownload(fileName, bytes, bytes.Length);
            return fileName;
#else
            string dir = directory ?? PicturesFolder();
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, fileName);
            File.WriteAllBytes(path, bytes);
            return path;
#endif
        }

        private static string PicturesFolder()
        {
            string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            return string.IsNullOrEmpty(pictures) ? Path.Combine(Application.persistentDataPath, "ShareCards") : Path.Combine(pictures, "LiftPact");
        }

        public static void CopyText(string text)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            LiftPactCopyText(text);
#else
            GUIUtility.systemCopyBuffer = text;
#endif
        }
    }
}
