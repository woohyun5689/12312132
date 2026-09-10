using UnityEngine;

namespace MagneticSpearPrototype
{
    // A saved authoring receipt, not a runtime map generator.
    [DisallowMultipleComponent]
    public sealed class FoundryCharacterScaleRecord : MonoBehaviour
    {
        [InspectorName("지형 좌표 압축 배율")] public float terrainScale = .5f;
        [InspectorName("캐릭터 기준 키(m)")] public float characterHeight = 2f;
        [InspectorName("적용 단계")] public int phase;
        [InspectorName("적용 전 씬 백업")] public string backup;
        public int originalCells, compactCells, mixedMaterialCells;
        [HideInInspector] public bool previousRuleAuto, previousSurfaceAuto;
        [HideInInspector] public bool environmentRepaired;
        [HideInInspector] public string[] scaledRoots;
    }
}
