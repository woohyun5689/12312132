using Unity.Pipeline.Commands;
using UnityEditor;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryStructuralBorderAssets
    {
        public const string TexturePath = "Assets/MagneticSpearPrototype/Art/FoundryInterior/FoundryStructuralBorders.png";

        [MenuItem("Tools/자기창/화면/회색 철판·노란 비부착 프레임 배치")]
        [CliCommand("foundry_apply_structural_borders", "Place native sprites from the approved generated image along existing terrain, then save the presentation assets and scene. No tests or play mode.")]
        public static object Apply() => FoundryPlacedFrameAssets.Apply();
    }
}
