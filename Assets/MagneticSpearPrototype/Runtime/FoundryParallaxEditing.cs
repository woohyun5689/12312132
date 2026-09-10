using System;
using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed partial class FoundryBackdropLayers
    {
        [SerializeField, HideInInspector] private Vector2[] manualLayerOffsets = new Vector2[LayerCount];
        [SerializeField, HideInInspector] private Vector3 manualLayerScales = Vector3.one;
        [SerializeField, HideInInspector] private Vector3[] parallaxReferencePositions, parallaxReferenceScales;
        [SerializeField, HideInInspector] private Quaternion[] parallaxReferenceRotations;
        [SerializeField, HideInInspector] private Sprite[] parallaxReferenceSprites;
        [SerializeField, InspectorName("원경 직접 편집 중 · 레이어 공통 적용 대기")] private bool parallaxManualEditing;
        private bool parallaxPlayWarning;
        public bool ManualEditing => parallaxManualEditing;
        public float GetManualLayerScale(int layer) => Mathf.Max(.05f, manualLayerScales[Mathf.Clamp(layer, 0, 2)]);
        public Vector2 GetManualLayerOffset(int layer) => manualLayerOffsets != null && manualLayerOffsets.Length == 3 ? manualLayerOffsets[Mathf.Clamp(layer, 0, 2)] : Vector2.zero;
        public IReadOnlyList<SpriteRenderer> AuthoredTiles => authoredTiles;
        public bool HasPendingManualEdits
        {
            get
            {
                EnsureParallaxReference();
                if (authoredTiles == null || authoredTiles.Length != RendererCount || parallaxReferencePositions == null) return false;
                for (int i = 0; i < RendererCount; i++) if (authoredTiles[i] && ParallaxPieceChanged(i)) return true;
                return false;
            }
        }
        public void BeginManualEdit() { EnsureParallaxReference(); parallaxManualEditing = true; }

        /// <summary>One representative edited copy controls its entire nine-copy layer.</summary>
        public void CommitManualEdits()
        {
            EnsureParallaxReference();
            if (!targetCamera || authoredTiles == null || authoredTiles.Length != RendererCount)
                throw new InvalidOperationException("카메라와 원경 27장을 먼저 연결하세요.");
            var ratios = new float[3]; var representatives = new int[3];
            var desiredCenters = new Vector2[3];
            for (int layer = 0; layer < 3; layer++)
            {
                representatives[layer] = -1; ratios[layer] = 1f;
                int changed = 0;
                for (int i = layer * 9; i < layer * 9 + 9; i++)
                {
                    var renderer = authoredTiles[i];
                    if (!renderer || !renderer.sprite) throw new InvalidOperationException("원경 복사본 또는 이미지가 빠졌습니다. 등록을 확인하세요.");
                    if (!ParallaxPieceChanged(i)) continue;
                    if (renderer.sprite != parallaxReferenceSprites[i])
                        throw new InvalidOperationException("원경 이미지는 한 장만 교체하지 마세요. 레이어 9장 전체와 투명 여백 기준을 함께 갱신해야 합니다.");
                    if (Quaternion.Angle(renderer.transform.localRotation, parallaxReferenceRotations[i]) > .01f)
                        throw new InvalidOperationException("반복 배경은 회전할 수 없습니다. 현재 편집은 보존했습니다.");
                    var scale = renderer.transform.localScale; var original = parallaxReferenceScales[i];
                    float x = scale.x / Mathf.Max(.0001f, original.x), y = scale.y / Mathf.Max(.0001f, original.y);
                    if (x <= 0f || y <= 0f || Mathf.Abs(x - y) > .01f * Mathf.Max(x, y))
                        throw new InvalidOperationException("원경 크기는 X/Y를 같은 비율로 조절하세요. 현재 편집은 보존했습니다.");
                    // Several independent edits are ambiguous. Do not silently pick
                    // one and destroy another; the workbench gives a clear remedy.
                    if (++changed > 1)
                        throw new InvalidOperationException((layer + 1) + "번 원경 레이어에서 여러 복사본이 바뀌었습니다. 한 장만 편집하거나 레이어 공통 위치·크기 입력을 사용하세요. 현재 편집은 보존했습니다.");
                    representatives[layer] = i; ratios[layer] = x;
                    desiredCenters[layer] = renderer.bounds.center;
                }
            }
            // Validate every layer before committing any layer.
            for (int layer = 0; layer < 3; layer++)
            {
                int representative = representatives[layer];
                if (representative < 0) continue;
                manualLayerScales[layer] = GetManualLayerScale(layer) * ratios[layer];
                float halfHeight = targetCamera.orthographicSize, halfWidth = halfHeight * targetCamera.aspect;
                if (TryGetPlane(layer, targetCamera.transform.position, halfHeight, halfWidth, out var span, out var origin, out var cell))
                {
                    int piece = representative % 9;
                    var predicted = origin + new Vector2((cell.x + piece % 3 - 1) * span.x, (cell.y + piece / 3 - 1) * span.y);
                    manualLayerOffsets[layer] += desiredCenters[layer] - predicted;
                }
            }
            parallaxManualEditing = false; parallaxPlayWarning = false;
            CaptureParallaxReference(); // Prevent intentional reflow from looking like another manual edit.
            RefreshPositions();
        }
        public void SetManualLayerAdjustment(int layer, Vector2 offset, float scale)
        {
            if (layer < 0 || layer > 2 || float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0f ||
                float.IsNaN(offset.x) || float.IsInfinity(offset.x) || float.IsNaN(offset.y) || float.IsInfinity(offset.y))
                throw new ArgumentOutOfRangeException(nameof(layer));
            if (HasPendingManualEdits) throw new InvalidOperationException("먼저 직접 옮긴 원경을 확정하세요. 현재 편집은 보존했습니다.");
            manualLayerOffsets[layer] = offset; manualLayerScales[layer] = scale;
            parallaxManualEditing = false;
            RefreshPositions();
        }
        private bool ParallaxPieceChanged(int i)
        {
            var renderer = authoredTiles[i];
            return (renderer.transform.position - parallaxReferencePositions[i]).sqrMagnitude > .000001f ||
                (renderer.transform.localScale - parallaxReferenceScales[i]).sqrMagnitude > .000001f ||
                Quaternion.Angle(renderer.transform.localRotation, parallaxReferenceRotations[i]) > .01f ||
                renderer.sprite != parallaxReferenceSprites[i];
        }
        private void EnsureParallaxReference()
        {
            if (manualLayerOffsets == null || manualLayerOffsets.Length != 3) manualLayerOffsets = new Vector2[3];
            if (manualLayerScales == Vector3.zero) manualLayerScales = Vector3.one;
            if (authoredTiles == null || authoredTiles.Length != RendererCount) return;
            if (parallaxReferencePositions == null || parallaxReferencePositions.Length != RendererCount ||
                parallaxReferenceScales == null || parallaxReferenceScales.Length != RendererCount ||
                parallaxReferenceRotations == null || parallaxReferenceRotations.Length != RendererCount ||
                parallaxReferenceSprites == null || parallaxReferenceSprites.Length != RendererCount) CaptureParallaxReference();
        }
        private void CaptureParallaxReference()
        {
            if (parallaxReferencePositions == null || parallaxReferencePositions.Length != RendererCount) parallaxReferencePositions = new Vector3[RendererCount];
            if (parallaxReferenceScales == null || parallaxReferenceScales.Length != RendererCount) parallaxReferenceScales = new Vector3[RendererCount];
            if (parallaxReferenceRotations == null || parallaxReferenceRotations.Length != RendererCount) parallaxReferenceRotations = new Quaternion[RendererCount];
            if (parallaxReferenceSprites == null || parallaxReferenceSprites.Length != RendererCount) parallaxReferenceSprites = new Sprite[RendererCount];
            if (authoredTiles == null || authoredTiles.Length != RendererCount) return;
            for (int i = 0; i < RendererCount; i++) if (authoredTiles[i])
            {
                parallaxReferencePositions[i] = authoredTiles[i].transform.position;
                parallaxReferenceScales[i] = authoredTiles[i].transform.localScale;
                parallaxReferenceRotations[i] = authoredTiles[i].transform.localRotation;
                parallaxReferenceSprites[i] = authoredTiles[i].sprite;
            }
        }
        private void ApplyParallaxDepthTones()
        {
            if (authoredTiles == null || authoredTiles.Length != RendererCount) return;
            if (depthTones == null || depthTones.Length != RendererCount)
            {
                depthTones = new FoundryBackdropDepthTone[RendererCount];
                for (int i = 0; i < RendererCount; i++) depthTones[i] = new FoundryBackdropDepthTone(authoredTiles[i], i / 9, false);
            }
            var profile = FoundryBackdropDepthProfile.Current;
            foreach (var tone in depthTones) tone?.Apply(profile);
        }
    }
}
