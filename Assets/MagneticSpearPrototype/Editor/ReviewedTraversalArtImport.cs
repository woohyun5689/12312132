using System;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;

namespace MagneticSpearPrototype.Editor
{
    // Slice the supplied sheet through importer metadata; retain every source pixel.
    public static class ReviewedTraversalArtImport
    {
        public const string SheetPath = "Assets/MagneticSpearPrototype/Art/ReviewedTraversal/WallHang.png";
        public const string LibraryPath = "Assets/MagneticSpearPrototype/Resources/ReviewedTraversal/CharacterLibrary.asset";

        [CliCommand("reviewed_traversal_art_import", "Import the supplied two-pose wall-hanging sheet without modifying its PNG or existing motion libraries.")]
        public static object Import()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play before importing traversal art.");
            AssetDatabase.ImportAsset(SheetPath, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(SheetPath) as TextureImporter;
            if (!importer) throw new InvalidOperationException("WallHang.png is missing.");
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit = 32f;
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.crunchedCompression = false;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.npotScale = TextureImporterNPOTScale.None;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);
#pragma warning disable CS0618
            importer.spritesheet = new[]
            {
                new SpriteMetaData { name = "wall_hang_00", rect = new Rect(0, 0, 75, 80),
                    alignment = (int)SpriteAlignment.Custom, pivot = new Vector2(48.5f / 75f, 52.5f / 80f) },
                new SpriteMetaData { name = "wall_hang_01", rect = new Rect(75, 0, 75, 80),
                    alignment = (int)SpriteAlignment.Custom, pivot = new Vector2(55.5f / 75f, 52.5f / 80f) }
            };
#pragma warning restore CS0618
            importer.SaveAndReimport();
            var sprites = AssetDatabase.LoadAllAssetsAtPath(SheetPath).OfType<Sprite>().OrderBy(s => s.name).ToArray();
            if (sprites.Length != 2) throw new InvalidOperationException("Expected two hanging poses.");
            var folder = Path.GetDirectoryName(LibraryPath).Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/MagneticSpearPrototype/Resources", "ReviewedTraversal");
            var library = AssetDatabase.LoadAssetAtPath<ReviewedCharacterLibrary>(LibraryPath);
            if (!library)
            {
                library = ScriptableObject.CreateInstance<ReviewedCharacterLibrary>();
                AssetDatabase.CreateAsset(library, LibraryPath);
            }
            library.sprites = sprites;
            library.clips = new[] { Clip("wall_grab", sprites[0], .12f), Clip("wall_hold", sprites[1], .4f) };
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssetIfDirty(library);
            return new { imported = true, source = SheetPath, library = LibraryPath, frames = sprites.Select(s => s.name).ToArray() };
        }

        private static ReviewedCharacterLibrary.Clip Clip(string id, Sprite sprite, float duration) => new()
        {
            id = id, alignmentMode = "hand", loop = id == "wall_hold",
            frames = new[] { new ReviewedCharacterLibrary.Frame { sprite = sprite, durationSeconds = duration } }
        };
    }
}
