using System.IO;
using UnityEditor;
using UnityEngine;

namespace MagneticSpearPrototype.Editor
{
    public sealed class SuppliedUnarmedCharacterImport : AssetPostprocessor
    {
        private const string Folder = "Assets/MagneticSpearPrototype/Resources/ReviewedUnarmed/";

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder, System.StringComparison.Ordinal)) return;
            var frames = FramesFor(Path.GetFileNameWithoutExtension(assetPath));
            if (frames == null) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
            // The supplied previews are exactly 4x the existing 24-PPU sheets.
            importer.spritePixelsPerUnit = 96f;
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 2048;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.crunchedCompression = false;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteGenerateFallbackPhysicsShape = false;
            importer.SetTextureSettings(settings);
#pragma warning disable CS0618
            importer.spritesheet = frames;
#pragma warning restore CS0618
            var platform = importer.GetDefaultPlatformTextureSettings();
            platform.format = TextureImporterFormat.RGBA32;
            platform.textureCompression = TextureImporterCompression.Uncompressed;
            platform.maxTextureSize = 2048;
            importer.SetPlatformTextureSettings(platform);
        }

        // Reuse the original sheet's frame boundaries and foot anchors, scaled
        // together. In particular, jump preview heights must not move the body.
        private static SpriteMetaData[] FramesFor(string sheet) => sheet switch
        {
            "idle" => new[]
            {
                Frame("idle_00", 2, 0, 54, 48, 28),
                Frame("idle_01", 81, 0, 54, 48, 28),
                Frame("idle_02", 159, 0, 53, 47, 28),
                Frame("idle_03", 239, 0, 52, 46, 28),
                Frame("idle_04", 324, 0, 45, 58, 24),
                Frame("idle_05", 398, 0, 45, 56, 24)
            },
            "run" => new[]
            {
                Frame("run_00", 15, 0, 54, 48, 27),
                Frame("run_01", 89, 0, 54, 46, 27),
                Frame("run_02", 158, 0, 54, 44, 28),
                Frame("run_03", 233, 0, 54, 48, 27),
                Frame("run_04", 306, 0, 54, 46, 27),
                Frame("run_05", 384, 0, 54, 44, 28)
            },
            "jump" => new[]
            {
                Frame("jump_00", 20, 0, 55, 49, 27),
                Frame("jump_01", 80, 35, 42, 57, 20),
                Frame("jump_02", 145, 19, 42, 57, 20),
                Frame("jump_03", 211, 4, 47, 57, 25)
            },
            "double_jump" => new[]
            {
                Frame("double_jump_00", 0, 0, 96, 96, 40, 20),
                Frame("double_jump_01", 96, 0, 96, 96, 40, 20),
                Frame("double_jump_02", 192, 0, 96, 96, 40, 20)
            },
            _ => null
        };

        private static SpriteMetaData Frame(string name, float x, float y,
            float width, float height, float pivotX, float pivotY = 0f) => new()
        {
            name = "unarmed_" + name,
            rect = new Rect(x * 4f, y * 4f, width * 4f, height * 4f),
            alignment = (int)SpriteAlignment.Custom,
            pivot = new Vector2(pivotX / width, pivotY / height)
        };
    }
}
