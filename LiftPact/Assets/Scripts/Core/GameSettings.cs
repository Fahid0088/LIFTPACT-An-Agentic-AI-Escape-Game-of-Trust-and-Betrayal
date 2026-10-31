using System;
using UnityEngine;

namespace LiftPact.Core
{
    public enum TextSizeOption { S, M, L }
    public enum TextSpeedOption { Slow, Normal, Fast, Instant }

    /// <summary>
    /// The player's settings, kept in PlayerPrefs (these work in Web builds too). Display and input only: nothing here can
    /// reach the world, the NPCs or an experiment. Changed fires after every write.
    /// </summary>
    public static class GameSettings
    {
        public static event Action Changed;

        public static float Sensitivity { get => GetF("sensitivity", 1f); set => SetF("sensitivity", Mathf.Clamp(value, 0.2f, 3f)); }
        public static bool InvertY { get => GetB("invert_y", false); set => SetB("invert_y", value); }
        public static float MasterVolume { get => GetF("vol_master", 1f); set => SetF("vol_master", Mathf.Clamp01(value)); }
        public static float MusicVolume { get => GetF("vol_music", 1f); set => SetF("vol_music", Mathf.Clamp01(value)); }
        public static float SfxVolume { get => GetF("vol_sfx", 1f); set => SetF("vol_sfx", Mathf.Clamp01(value)); }
        public static TextSizeOption TextSize { get => (TextSizeOption)GetI("text_size", (int)TextSizeOption.M); set => SetI("text_size", (int)value); }
        public static TextSpeedOption TextSpeed { get => (TextSpeedOption)GetI("text_speed", (int)TextSpeedOption.Normal); set => SetI("text_speed", (int)value); }
        public static bool ReduceMotion { get => GetB("reduce_motion", false); set => SetB("reduce_motion", value); }
        public static bool Subtitles { get => GetB("subtitles", true); set => SetB("subtitles", value); }
        public static bool FlashlightHold { get => GetB("flashlight_hold", false); set => SetB("flashlight_hold", value); }

        /// <summary>S stays at or above the 18 px body minimum (the theme's smallest size is 20).</summary>
        public static float TextScale => TextSize switch { TextSizeOption.S => 0.9f, TextSizeOption.L => 1.2f, _ => 1f };

        /// <summary>Typewriter speed in characters per second; infinity = no typewriter.</summary>
        public static float TextCps => TextSpeed switch
        {
            TextSpeedOption.Slow => 30f,
            TextSpeedOption.Fast => 120f,
            TextSpeedOption.Instant => float.PositiveInfinity,
            _ => 60f,
        };

        public static bool HintSeen(string id) => GetB("hint_" + id, false);
        public static void MarkHintSeen(string id) { PlayerPrefs.SetInt("hint_" + id, 1); PlayerPrefs.Save(); }

        public static void ResetHints()
        {
            foreach (var id in HintIds) PlayerPrefs.DeleteKey("hint_" + id);
            PlayerPrefs.Save();
        }

        public static readonly string[] HintIds = { "item", "door", "npc", "promise", "betrayal" };

        public static void ResetAll()
        {
            foreach (var key in new[] { "sensitivity", "invert_y", "vol_master", "vol_music", "vol_sfx", "text_size", "text_speed", "reduce_motion", "subtitles", "flashlight_hold" })
                PlayerPrefs.DeleteKey(key);
            ResetHints();
            Changed?.Invoke();
        }

        private static float GetF(string key, float fallback) => PlayerPrefs.GetFloat(key, fallback);
        private static int GetI(string key, int fallback) => PlayerPrefs.GetInt(key, fallback);
        private static bool GetB(string key, bool fallback) => PlayerPrefs.GetInt(key, fallback ? 1 : 0) != 0;
        private static void SetF(string key, float value) { PlayerPrefs.SetFloat(key, value); Saved(); }
        private static void SetI(string key, int value) { PlayerPrefs.SetInt(key, value); Saved(); }
        private static void SetB(string key, bool value) { PlayerPrefs.SetInt(key, value ? 1 : 0); Saved(); }

        private static void Saved()
        {
            PlayerPrefs.Save();
            Changed?.Invoke();
        }
    }
}
