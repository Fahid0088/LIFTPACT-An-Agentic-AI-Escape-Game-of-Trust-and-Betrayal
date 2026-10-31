using UnityEditor;
using UnityEngine;

namespace LiftPact.EditorTools
{
    /// <summary>
    /// Import rules for everything under Assets/ThirdParty (no manual clicking): models get compressed meshes, no
    /// read/write and no cameras or lights (characters under .../Characters/ get a humanoid rig); textures are capped at
    /// 1024 (UI: 2048) and compressed, normal maps are marked as such; sounds are Vorbis, music streamed, short sounds
    /// decompressed on load. FBX materials convert to URP Lit through URP's own material-description preprocessor.
    /// </summary>
    public class ThirdPartyImportPostprocessor : AssetPostprocessor
    {
        private const string Root = "Assets/ThirdParty/";

        private bool Mine => assetPath.StartsWith(Root);

        private void OnPreprocessModel()
        {
            if (!Mine) return;
            var m = (ModelImporter)assetImporter;
            // The builders merge these; the merged meshes are what ships.
            m.isReadable = assetPath.Contains("/KenneyFurniture/") || assetPath.Contains("/Characters/");
            m.bakeAxisConversion = assetPath.Contains("/Characters/") || assetPath.Contains("/Animations/");
            m.meshCompression = ModelImporterMeshCompression.Medium;
            m.importCameras = false;
            m.importLights = false;
            m.importBlendShapes = false;
            m.importAnimation = assetPath.Contains("/Characters/") || assetPath.Contains("/Animations/");
            if (assetPath.Contains("/Characters/") || assetPath.Contains("/Animations/"))
                m.animationType = ModelImporterAnimationType.Human;
            else
                m.animationType = ModelImporterAnimationType.None;
            m.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        }

        /// <summary>Clips: short names, loop where the name says so, and no drift: NavMesh moves the characters, not the clips.</summary>
        private void OnPreprocessAnimation()
        {
            if (!Mine || !assetPath.Contains("/Animations/")) return;
            var m = (ModelImporter)assetImporter;
            var clips = m.defaultClipAnimations;
            foreach (var c in clips)
            {
                c.name = c.name.Substring(c.name.LastIndexOf('|') + 1);
                c.loopTime = c.name.EndsWith("_Loop") || c.name == "Fixing_Kneeling";
                c.lockRootRotation = true;
                c.lockRootHeightY = true;
                c.lockRootPositionXZ = true;
                c.keepOriginalOrientation = true;
                c.keepOriginalPositionY = true;
                c.keepOriginalPositionXZ = true;
            }
            m.clipAnimations = clips;
        }

        private void OnPreprocessTexture()
        {
            if (!Mine) return;
            var t = (TextureImporter)assetImporter;
            t.isReadable = false;
            t.maxTextureSize = assetPath.Contains("/UI/") ? 2048 : assetPath.Contains("/KenneyParticles/") ? 256 : 1024;
            t.textureCompression = TextureImporterCompression.Compressed;
            t.crunchedCompression = true;
            t.compressionQuality = 60;
            if (assetPath.Contains("/PolyHaven/")) t.anisoLevel = 8; // floors seen at a grazing angle shimmer otherwise
            string lower = assetPath.ToLowerInvariant();
            if (lower.Contains("_nor_gl_")) t.textureType = TextureImporterType.NormalMap;
            if (assetPath.Contains("/KenneyParticles/"))
            {
                // White-on-black masks: the luminance is the shape, so it becomes alpha for particles and decals.
                t.alphaSource = TextureImporterAlphaSource.FromGrayScale;
                t.alphaIsTransparency = true;
                t.wrapMode = TextureWrapMode.Clamp;
            }
        }

        private void OnPreprocessAudio()
        {
            if (!Mine) return;
            var a = (AudioImporter)assetImporter;
            var s = a.defaultSampleSettings;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = 0.6f;
            bool music = assetPath.Contains("/Audio/Music/");
            bool loop = music || assetPath.Contains("/Audio/SciFi/");
            s.loadType = music ? AudioClipLoadType.Streaming : loop ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
            a.defaultSampleSettings = s;
            a.forceToMono = !music;
        }
    }
}
