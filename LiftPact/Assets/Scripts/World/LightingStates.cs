using UnityEngine;
using UnityEngine.Rendering;
using LiftPact.Core;

namespace LiftPact.World
{
    /// <summary>The baked indirect light of both power states: lightmaps, plus light probes as 27 floats each.</summary>
    public class LightingStates : ScriptableObject
    {
        public Texture2D[] blackoutLightmaps = new Texture2D[0];
        public Texture2D[] poweredLightmaps = new Texture2D[0];
        public float[] blackoutProbes = new float[0];
        public float[] poweredProbes = new float[0];

        public static float[] Flatten(SphericalHarmonicsL2[] probes)
        {
            var flat = new float[probes.Length * 27];
            for (int p = 0; p < probes.Length; p++)
                for (int c = 0; c < 3; c++)
                    for (int i = 0; i < 9; i++)
                        flat[p * 27 + c * 9 + i] = probes[p][c, i];
            return flat;
        }

        public static SphericalHarmonicsL2[] Unflatten(float[] flat)
        {
            var probes = new SphericalHarmonicsL2[flat.Length / 27];
            for (int p = 0; p < probes.Length; p++)
                for (int c = 0; c < 3; c++)
                    for (int i = 0; i < 9; i++)
                        probes[p][c, i] = flat[p * 27 + c * 9 + i];
            return probes;
        }
    }
}
