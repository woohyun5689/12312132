using System;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;

namespace MagneticSpearPrototype.Editor
{
    public static class ReviewedPlayerEffectImport
    {
        public const string Art = "Assets/MagneticSpearPrototype/Art/ReviewedPlayerEffects";
        public const string LibraryPath = "Assets/MagneticSpearPrototype/Resources/ReviewedPlayerEffects/Library.asset";
        [Serializable] private sealed class Manifest { public string sourceSha256; public float pixelsPerUnit; public SourceClip[] clips; }
        [Serializable] private sealed class SourceClip { public string id; public SourceFrame[] frames; }
        [Serializable] private sealed class SourceFrame { public int sourceFrame, x, y, width, height; public float pivotX, pivotY, seconds; }

        [CliCommand("reviewed_player_effect_import", "Import the supplied 77 effect frames and create their library. Only owned sprite metadata/library are saved; no scene edits.")]
        public static object Import()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play before importing effects.");
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Art + "/manifest.json"));
            if (manifest.clips.Length != 10) throw new InvalidOperationException("Expected ten supplied effects.");
            var clips = new ReviewedPlayerEffectLibrary.Clip[10];
            for (int i = 0; i < clips.Length; i++)
            {
                var source = manifest.clips[i];
                string path = Art + "/" + source.id + ".png";
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Multiple;
                importer.spritePixelsPerUnit = manifest.pixelsPerUnit;
                importer.filterMode = FilterMode.Point;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.mipmapEnabled = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.maxTextureSize = 2048;
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteGenerateFallbackPhysicsShape = false;
                importer.SetTextureSettings(settings);
#pragma warning disable CS0618
                importer.spritesheet = source.frames.Select((f, index) => new SpriteMetaData {
                    name = source.id + "_" + index.ToString("00"), rect = new Rect(f.x, f.y, f.width, f.height),
                    alignment = (int)SpriteAlignment.Custom, pivot = new Vector2(f.pivotX, f.pivotY) }).ToArray();
#pragma warning restore CS0618
                importer.SaveAndReimport();
                var sprites = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().OrderBy(s => s.name).ToArray();
                if (sprites.Length != source.frames.Length) throw new InvalidOperationException(source.id + " frame count differs.");
                clips[i] = new ReviewedPlayerEffectLibrary.Clip { kind = (PlayerEffectKind)i, frames = sprites,
                    seconds = source.frames.Select(f => f.seconds).ToArray(), duration = source.frames.Sum(f => f.seconds) };
            }
            const string folder = "Assets/MagneticSpearPrototype/Resources/ReviewedPlayerEffects";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/MagneticSpearPrototype/Resources", "ReviewedPlayerEffects");
            var library = AssetDatabase.LoadAssetAtPath<ReviewedPlayerEffectLibrary>(LibraryPath);
            if (!library) { library = ScriptableObject.CreateInstance<ReviewedPlayerEffectLibrary>(); AssetDatabase.CreateAsset(library, LibraryPath); }
            library.sourceSha256 = manifest.sourceSha256;
            library.clips = clips;
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssetIfDirty(library);
            return new { imported = true, clips = clips.Length, frames = clips.Sum(c => c.frames.Length), sourceSha256 = manifest.sourceSha256 };
        }
    }
}
