using UnityEditor;
using UnityEngine;

namespace MagneticSpearPrototype.Editor
{
    public sealed class IpolsDialogAssetImporter : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/MagneticSpearPrototype/Resources/IpolsDialogs/")) return;
            var texture = (TextureImporter)assetImporter;
            texture.textureType = TextureImporterType.Default;
            texture.sRGBTexture = true;
            texture.alphaSource = TextureImporterAlphaSource.FromInput;
            texture.alphaIsTransparency = true;
            texture.mipmapEnabled = false;
            texture.isReadable = false;
            texture.npotScale = TextureImporterNPOTScale.None;
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.maxTextureSize = 2048;
            texture.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }
}
