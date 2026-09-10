using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class FoundrySurfaceReadability : MonoBehaviour
    {
        [Header("실제 충돌 지형 · 표면 구분")]
        [InspectorName("표면 구분 사용")] public bool Enabled = true;
        [Header("노랑 / 검정 · 창 부착 판정")]
        [Tooltip("일반 타일의 노출면은 노란 금속, 자성 타일의 노출면은 검은 철판으로 표시합니다. 충돌·벽타기 판정은 바꾸지 않습니다.")]
        [InspectorName("노랑=부착 불가 / 검정=부착 가능")]
        public bool YellowBlackSurfaceMode;
        [InspectorName("창 부착 불가 · 노란 금속")]
        public Color NonMagneticTint = new(.64f, .46f, .14f, 1f);
        [InspectorName("창 부착 가능 · 검은 철판")]
        public Color MagneticBlackTint = new(.025f, .03f, .035f, 1f);
        [Range(.125f, .3125f), InspectorName("판정 띠 두께 · 미터")]
        public float ClassificationBandWidth = .25f;
        [Header("기존 회색 / 청록 표시 · 새 구분을 끄면 사용")]
        [Range(.15f, .5f), InspectorName("중성 모서리 밝기")]
        public float NormalLipBrightness = .36f;
        [Range(.04f, .2f), InspectorName("안쪽 금속 밝기")]
        public float PlateBrightness = .105f;
        [InspectorName("창 부착 가능 · 청록색")]
        public Color MagneticTint = new(.16f, .59f, .55f, 1f);
        [Range(0f, 1f), InspectorName("부착 표시 강도")]
        public float MagneticStrength = .82f;
        [Range(0f, 1f), InspectorName("재질 결·이음새 강도")]
        public float DetailStrength = .55f;
        [Tooltip("길·벽을 룰타일로 표시할 때 켭니다. 룰타일의 모서리와 내부 그림을 덮지 않고 실제 창 부착면의 짧은 청록 표시만 남깁니다.")]
        [InspectorName("룰타일 위에 부착 표시만 겹치기")]
        public bool RuleTileOverlayOnly;
        [Tooltip("에디터에서 타일을 칠한 뒤 잠시 멈추면 표면 메시를 갱신합니다. 플레이 중에는 지형을 읽거나 생성하지 않습니다.")]
        [InspectorName("타일 편집 후 표면 자동 갱신")] public bool AutoRebuildInEditor = true;
        [SerializeField, HideInInspector] private bool editorRebuildBound;
        [SerializeField, HideInInspector] private string builtTopologyHash;
        [SerializeField, HideInInspector] private int builtFaceCount;
        [SerializeField, HideInInspector] private MeshRenderer[] surfaceRenderers = new MeshRenderer[0];
        [SerializeField, HideInInspector] private MeshRenderer[] legacyRenderers = new MeshRenderer[0];
        [SerializeField, HideInInspector] private bool[] legacyEnabled = new bool[0];
        private MaterialPropertyBlock block;

        public int RendererCount => surfaceRenderers.Length;
        public int ReplacedRendererCount => legacyRenderers.Length;
        public IReadOnlyList<MeshRenderer> SurfaceRenderers => surfaceRenderers;
        public bool EditorRebuildBound => editorRebuildBound;
        public string BuiltTopologyHash => builtTopologyHash;
        public int BuiltFaceCount => builtFaceCount;

        public void RecordEditorBuild(string topologyHash, int faceCount)
        {
            builtTopologyHash = topologyHash; builtFaceCount = faceCount; editorRebuildBound = true;
        }

        public void Configure(MeshRenderer[] renderers, MeshRenderer[] previous)
        {
            // Updating generated meshes must not resnapshot already-hidden
            // legacy renderers as their original state (which would break disable/Undo).
            var oldStates = new Dictionary<MeshRenderer, bool>();
            for (int i = 0; i < legacyRenderers.Length; i++) if (legacyRenderers[i])
                oldStates[legacyRenderers[i]] = i < legacyEnabled.Length && legacyEnabled[i];
            surfaceRenderers = renderers;
            legacyRenderers = previous;
            legacyEnabled = new bool[previous.Length];
            for (int i = 0; i < previous.Length; i++) legacyEnabled[i] = previous[i] &&
                (oldStates.TryGetValue(previous[i], out bool original) ? original : previous[i].enabled);
            RefreshPresentation();
        }

        private void OnEnable() => RefreshPresentation();
        private void OnValidate() => RefreshPresentation();
        private void Update() => RefreshPresentation();

        // Renderer state/property blocks only. No physics, source artwork,
        // Tilemap, camera, route or authored transform is modified.
        public void RefreshPresentation()
        {
            bool show = Enabled && isActiveAndEnabled;
            block ??= new MaterialPropertyBlock();
            block.SetFloat("_NormalLipBrightness", Mathf.Clamp(NormalLipBrightness, .15f, .5f));
            block.SetFloat("_PlateBrightness", Mathf.Clamp(PlateBrightness, .04f, .2f));
            block.SetColor("_MagneticTint", MagneticTint);
            block.SetFloat("_MagneticStrength", Mathf.Clamp01(MagneticStrength));
            block.SetFloat("_DetailStrength", Mathf.Clamp01(DetailStrength));
            block.SetFloat("_RuleTileOverlayOnly", RuleTileOverlayOnly ? 1f : 0f);
            block.SetFloat("_YellowBlackSurfaceMode", YellowBlackSurfaceMode ? 1f : 0f);
            block.SetColor("_NonMagneticTint", NonMagneticTint);
            block.SetColor("_MagneticBlackTint", MagneticBlackTint);
            block.SetFloat("_ClassificationBandWidth", Mathf.Clamp(ClassificationBandWidth, .125f, .3125f));
            foreach (var renderer in surfaceRenderers)
            {
                if (!renderer) continue;
                renderer.enabled = show;
                renderer.SetPropertyBlock(block);
            }
            for (int i = 0; i < legacyRenderers.Length; i++)
                if (legacyRenderers[i]) legacyRenderers[i].enabled = !show && i < legacyEnabled.Length && legacyEnabled[i];
        }

        private void OnDisable()
        {
            foreach (var renderer in surfaceRenderers) if (renderer) renderer.enabled = false;
            for (int i = 0; i < legacyRenderers.Length; i++)
                if (legacyRenderers[i]) legacyRenderers[i].enabled = i < legacyEnabled.Length && legacyEnabled[i];
        }
    }
}
