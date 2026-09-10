using System;
using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed partial class FoundryBackdropLayers
    {
        [Serializable]
        public sealed class ParallaxIntegrityReport
        {
            public int expected = RendererCount, references, missingRenderers, missingSprites, inactive, disabled;
            public int duplicates, outsideRoot, unexpectedSprites;
            public bool componentActive;
            public string[] failures = Array.Empty<string>();
            public bool Valid => componentActive && failures.Length == 0;
        }

        public Camera TargetCamera => targetCamera;

        /// <summary>Geometry may still be inspected if the first copy was deleted. This does not repair anything.</summary>
        public SpriteRenderer GetLayerSource(int layer)
        {
            if (layer < 0 || layer >= LayerCount || authoredTiles == null) return null;
            for (int i = layer * TilesPerLayer; i < Mathf.Min(authoredTiles.Length, (layer + 1) * TilesPerLayer); i++)
                if (authoredTiles[i] && authoredTiles[i].sprite) return authoredTiles[i];
            return null;
        }

        public Sprite GetReferenceSprite(int index) => parallaxReferenceSprites != null && index >= 0 &&
            index < parallaxReferenceSprites.Length ? parallaxReferenceSprites[index] : null;

        public bool TryGetSavedPiecePose(int index, out Vector3 position, out Vector3 localScale, out Quaternion rotation)
        {
            position = Vector3.zero; localScale = Vector3.one; rotation = Quaternion.identity;
            if (index < 0 || index >= RendererCount || parallaxReferencePositions?.Length != RendererCount ||
                parallaxReferenceScales?.Length != RendererCount || parallaxReferenceRotations?.Length != RendererCount ||
                parallaxReferenceScales[index].x <= 0f || parallaxReferenceScales[index].y <= 0f) return false;
            position = parallaxReferencePositions[index]; localScale = parallaxReferenceScales[index];
            rotation = parallaxReferenceRotations[index]; return true;
        }

        public ParallaxIntegrityReport InspectParallaxIntegrity()
        {
            var report = new ParallaxIntegrityReport { componentActive = enabled && gameObject.activeInHierarchy };
            var failures = new List<string>();
            if (!report.componentActive) failures.Add("원경 컴포넌트 또는 부모가 꺼져 있습니다.");
            if (authoredTiles == null || authoredTiles.Length != RendererCount)
                failures.Add("원경 참조 배열이 27칸이 아닙니다. 현재 " + (authoredTiles?.Length ?? 0));
            var known = new HashSet<SpriteRenderer>();
            for (int i = 0; i < RendererCount; i++)
            {
                var renderer = authoredTiles != null && i < authoredTiles.Length ? authoredTiles[i] : null;
                string label = "원경 " + (i / TilesPerLayer + 1) + "층 " + (i % TilesPerLayer + 1) + "번: ";
                if (!renderer) { report.missingRenderers++; failures.Add(label + "Renderer 참조 누락"); continue; }
                report.references++;
                if (!known.Add(renderer)) { report.duplicates++; failures.Add(label + "중복 참조"); }
                if (!renderer.transform.IsChildOf(transform)) { report.outsideRoot++; failures.Add(label + "원경 부모 밖의 참조"); }
                if (!renderer.sprite) { report.missingSprites++; failures.Add(label + "Sprite 누락"); }
                else
                {
                    var expected = GetReferenceSprite(i);
                    if (!expected) { var source = GetLayerSource(i / TilesPerLayer); expected = source ? source.sprite : null; }
                    if (expected && renderer.sprite != expected) { report.unexpectedSprites++; failures.Add(label + "저장 기준과 다른 Sprite · 직접 편집 보존"); }
                }
                if (!renderer.gameObject.activeInHierarchy) { report.inactive++; failures.Add(label + "GameObject 또는 부모 비활성"); }
                if (!renderer.enabled) { report.disabled++; failures.Add(label + "SpriteRenderer 꺼짐"); }
            }
            report.failures = failures.ToArray(); return report;
        }

        /// <summary>Explicit editor repair binding. It never reflows existing transforms or commits unrelated edits.</summary>
        public void BindRepairedPieces(SpriteRenderer[] tiles, int[] repairedIndices)
        {
            if (Application.isPlaying) throw new InvalidOperationException("원경 복구는 편집 모드에서만 가능합니다.");
            if (tiles == null || tiles.Length != RendererCount) throw new ArgumentException("원경 27개 참조가 필요합니다.");
            var known = new HashSet<SpriteRenderer>();
            foreach (var renderer in tiles)
                if (!renderer || !renderer.sprite || !renderer.transform.IsChildOf(transform) || !known.Add(renderer))
                    throw new InvalidOperationException("복구할 참조가 누락·중복되거나 원경 부모 밖에 있습니다.");
            if (depthTones != null) foreach (var tone in depthTones) tone?.Restore();
            depthTones = null;
            authoredTiles = (SpriteRenderer[])tiles.Clone();
            EnsureParallaxReference();
            foreach (int i in repairedIndices)
            {
                if (i < 0 || i >= RendererCount) throw new ArgumentOutOfRangeException(nameof(repairedIndices));
                parallaxReferencePositions[i] = tiles[i].transform.position;
                parallaxReferenceScales[i] = tiles[i].transform.localScale;
                parallaxReferenceRotations[i] = tiles[i].transform.localRotation;
                parallaxReferenceSprites[i] = tiles[i].sprite;
            }
            ApplyParallaxDepthTones();
        }
    }
}
