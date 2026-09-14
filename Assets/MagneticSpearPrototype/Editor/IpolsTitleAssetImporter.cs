using UnityEditor;

namespace MagneticSpearPrototype.Editor
{
    public sealed class IpolsTitleAssetImporter : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/MagneticSpearPrototype/Resources/IpolsTitle/")) return;
            var texture = (TextureImporter)assetImporter;
            texture.textureType = TextureImporterType.Default;
            texture.sRGBTexture = true;
            texture.alphaSource = TextureImporterAlphaSource.FromInput;
            texture.alphaIsTransparency = true;
            texture.mipmapEnabled = false;
            texture.isReadable = false;
            texture.npotScale = TextureImporterNPOTScale.None;
            texture.filterMode = UnityEngine.FilterMode.Point;
            texture.wrapMode = UnityEngine.TextureWrapMode.Clamp;
            texture.maxTextureSize = 4096;
            texture.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }
}
