using UnityEditor;
using UnityEngine;

namespace MagneticSpearPrototype.Editor
{
    // Keep the supplied PNG unchanged on disk. Only its imported game texture
    // gains transparency, preserving enclosed dark pixels in the character.
    public sealed class SuppliedMagneticApproachImport : AssetPostprocessor
    {
        private const string ImagePath =
            "Assets/MagneticSpearPrototype/Resources/ReviewedTraversal/MagneticApproach.png";
        private const string ThrowAnglesPath =
            "Assets/MagneticSpearPrototype/Resources/ReviewedTraversal/ThrowAngles.png";
        private const string ThrowUpPath =
            "Assets/MagneticSpearPrototype/Resources/ReviewedTraversal/ThrowUp.png";

        private bool IsSuppliedImage => assetPath == ImagePath ||
            assetPath == ThrowAnglesPath || assetPath == ThrowUpPath;

        private void OnPreprocessTexture()
        {
            if (!IsSuppliedImage) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = assetPath == ThrowAnglesPath
                ? SpriteImportMode.Multiple : SpriteImportMode.Single;
            // Match the roughly 2m body of idle_00 (48px at 24 PPU), using
            // the drawing's visible body length rather than its 1254px canvas.
            // Throw bodies measure about 172px / 152px from hair to feet.
            // Raised hands extend above that body; they must not shrink it.
            importer.spritePixelsPerUnit = assetPath == ImagePath ? 384f :
                assetPath == ThrowAnglesPath ? 86f : 76f;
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
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            // Pelvis in the supplied 1254-square image, measured from bottom left.
            settings.spritePivot = assetPath == ImagePath
                ? new Vector2(565f / 1254f, 518f / 1254f)
                : new Vector2(80f / 158f, 32f / 244f);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteGenerateFallbackPhysicsShape = false;
            importer.SetTextureSettings(settings);
            if (assetPath == ThrowAnglesPath)
            {
                // These are alternative aim poses, not successive animation frames.
                // All three share the same foot baseline and body scale.
#pragma warning disable CS0618
                importer.spritesheet = new[]
                {
                    ThrowFrame("spear_throw_diagonal", 0f, 196f, 90f),
                    ThrowFrame("spear_throw_shallow", 196f, 194f, 282f),
                    ThrowFrame("spear_throw_horizontal", 390f, 218f, 474f)
                };
#pragma warning restore CS0618
            }
            var platform = importer.GetDefaultPlatformTextureSettings();
            platform.format = TextureImporterFormat.RGBA32;
            platform.textureCompression = TextureImporterCompression.Uncompressed;
            platform.maxTextureSize = 2048;
            importer.SetPlatformTextureSettings(platform);
        }

        private void OnPostprocessTexture(Texture2D texture)
        {
            if (!IsSuppliedImage) return;
            var pixels = texture.GetPixels32();
            int width = texture.width, height = texture.height;
            var visited = new bool[pixels.Length];
            var queue = new int[pixels.Length];
            int head = 0, tail = 0;

            void EnqueueBackground(int index)
            {
                if (visited[index]) return;
                visited[index] = true;
                var color = pixels[index];
                if (color.r > 18 || color.g > 18 || color.b > 18) return;
                queue[tail++] = index;
            }

            for (int x = 0; x < width; x++)
            {
                EnqueueBackground(x);
                EnqueueBackground((height - 1) * width + x);
            }
            for (int y = 0; y < height; y++)
            {
                EnqueueBackground(y * width);
                EnqueueBackground(y * width + width - 1);
            }
            while (head < tail)
            {
                int index = queue[head++];
                var color = pixels[index];
                color.a = 0;
                pixels[index] = color;
                int x = index % width, y = index / width;
                if (x > 0) EnqueueBackground(index - 1);
                if (x + 1 < width) EnqueueBackground(index + 1);
                if (y > 0) EnqueueBackground(index - width);
                if (y + 1 < height) EnqueueBackground(index + width);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
        }

        private static SpriteMetaData ThrowFrame(string name, float left, float width, float bodyX) => new()
        {
            name = name,
            rect = new Rect(left, 0f, width, 245f),
            alignment = (int)SpriteAlignment.Custom,
            pivot = new Vector2((bodyX - left) / width, 26f / 245f)
        };
    }
}
