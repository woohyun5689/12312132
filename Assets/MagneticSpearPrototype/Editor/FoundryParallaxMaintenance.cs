using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Inspection is read-only; missing copies are created only by the explicit repair action.</summary>
    public static class FoundryParallaxMaintenance
    {
        private sealed class RepairPlan
        {
            public int index;
            public SpriteRenderer current, donor, orphan;
            public Sprite sprite;
            public Vector3 position, scale;
            public Quaternion rotation;
        }

        [CliCommand("foundry_parallax_integrity", "Inspect all 27 actual authored references, including missing renderer/sprite, inactive GameObject, disabled renderer, duplicate or foreign references. Never repairs anything.")]
        public static object Status()
        {
            var backdrop = Find();
            var report = backdrop.InspectParallaxIntegrity();
            return new { passed = report.Valid, integrity = report,
                pendingManualEdits = backdrop.HasPendingManualEdits, saved = false,
                preview = FoundryParallaxScenePreview.Status() };
        }

        [CliCommand("foundry_repair_parallax_pieces", "Explicit Undoable repair of missing/empty/disabled authored parallax copies. Reuses existing original layer sprites and materials, preserves surviving poses and pending edits, never reflows or saves the scene.")]
        public static object Apply() => Repair(Find());

        public static FoundryBackdropLayers Find()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var backdrop = stage ? stage.GetComponentInChildren<FoundryBackdropLayers>(true) : null;
            if (!backdrop) throw new InvalidOperationException("현재 Foundry 씬의 원경 컴포넌트가 필요합니다.");
            return backdrop;
        }

        public static object Repair(FoundryBackdropLayers backdrop)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Play를 멈춘 뒤 원경 조각을 복구하세요.");
            var before = backdrop.InspectParallaxIntegrity();
            if (before.Valid) return new { repaired = false, reason = "27개 원경 참조가 모두 정상입니다.", saved = false, integrity = before };
            if (backdrop.AuthoredTiles == null || backdrop.AuthoredTiles.Count != FoundryBackdropLayers.RendererCount ||
                before.duplicates > 0 || before.outsideRoot > 0 || before.unexpectedSprites > 0)
                throw new InvalidOperationException("배열 크기·중복·부모 밖 참조 또는 직접 교체한 Sprite는 자동으로 덮어쓰지 않습니다. Inspector에서 확인하세요.");
            if (backdrop.transform.parent && !backdrop.transform.parent.gameObject.activeInHierarchy)
                throw new InvalidOperationException("스테이지 부모가 꺼져 있습니다. 원경 복구에서 스테이지 전체를 켜지는 않습니다.");
            var tiles = backdrop.AuthoredTiles.ToArray();
            var known = new HashSet<SpriteRenderer>(tiles.Where(r => r));
            var unused = backdrop.GetComponentsInChildren<SpriteRenderer>(true).Where(r => !known.Contains(r)).ToArray();
            var plans = new List<RepairPlan>();
            for (int i = 0; i < tiles.Length; i++)
            {
                if (tiles[i] && tiles[i].sprite) continue;
                var donor = backdrop.GetLayerSource(i / FoundryBackdropLayers.TilesPerLayer);
                if (!donor || !donor.sharedMaterial || !donor.transform.parent)
                    throw new InvalidOperationException((i / 9 + 1) + "층에 살아 있는 원본 조각이 없습니다. 전체 레이어를 추측해서 만들지 않습니다.");
                var sprite = backdrop.GetReferenceSprite(i);
                if (!sprite) sprite = donor.sprite;
                if (!backdrop.TryGetSavedPiecePose(i, out var position, out var scale, out var rotation))
                    throw new InvalidOperationException((i + 1) + "번 조각의 저장된 배치 기준이 없습니다. 다른 편집을 보존하기 위해 복구를 중단합니다.");
                // A cleared reference is different from a deleted object. Rebind
                // the unique old object at its saved pose instead of duplicating it.
                var matches = unused.Where(r => r && r.sprite == sprite && r.transform.parent == donor.transform.parent &&
                    (r.transform.position - position).sqrMagnitude < .000001f &&
                    (r.transform.localScale - scale).sqrMagnitude < .000001f &&
                    Quaternion.Angle(r.transform.localRotation, rotation) < .01f).ToArray();
                if (!tiles[i] && matches.Length > 1) throw new InvalidOperationException("누락 참조 위치에 동일한 조각이 여러 개 있습니다. 중복을 먼저 확인하세요.");
                plans.Add(new RepairPlan { index = i, current = tiles[i], donor = donor, sprite = sprite,
                    orphan = !tiles[i] && matches.Length == 1 ? matches[0] : null,
                    position = position, scale = scale, rotation = rotation });
            }

            FoundryParallaxScenePreview.Cleanup();
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("누락·꺼진 원경 조각만 복구");
            Undo.RecordObject(backdrop, "원경 27개 참조 복구");
            int created = 0, rebound = 0;
            try
            {
                foreach (var plan in plans)
                {
                    var renderer = plan.current;
                    if (!renderer)
                    {
                        renderer = plan.orphan;
                        if (renderer) rebound++;
                        else
                        {
                            var go = new GameObject("원경 복구 · " + (plan.index / 9 + 1) + "층 " + (plan.index % 9 + 1).ToString("00") + "번");
                            go.transform.SetParent(plan.donor.transform.parent, false);
                            go.transform.position = plan.position; go.transform.localScale = plan.scale; go.transform.localRotation = plan.rotation;
                            renderer = go.AddComponent<SpriteRenderer>();
                            renderer.sharedMaterial = plan.donor.sharedMaterial; renderer.color = plan.donor.color;
                            renderer.sortingLayerID = plan.donor.sortingLayerID; renderer.sortingOrder = plan.donor.sortingOrder;
                            renderer.drawMode = SpriteDrawMode.Simple; renderer.flipX = plan.donor.flipX; renderer.flipY = plan.donor.flipY;
                            renderer.maskInteraction = plan.donor.maskInteraction;
                            Undo.RegisterCreatedObjectUndo(go, "원래 위치에 누락 원경 조각 복구"); created++;
                        }
                    }
                    Undo.RecordObject(renderer, "누락 원경 이미지 복구");
                    renderer.sprite = plan.sprite; tiles[plan.index] = renderer;
                }
                Undo.RecordObject(backdrop.gameObject, "원경 표시 복구");
                backdrop.gameObject.SetActive(true); backdrop.enabled = true;
                foreach (var renderer in tiles)
                {
                    Undo.RecordObject(renderer, "원경 Renderer 켜기"); renderer.enabled = true;
                    for (var parent = renderer.transform; parent && parent.IsChildOf(backdrop.transform); parent = parent.parent)
                        if (!parent.gameObject.activeSelf) { Undo.RecordObject(parent.gameObject, "원경 조각 부모 켜기"); parent.gameObject.SetActive(true); }
                }
                // Only a created/rebound reference needs a new pose baseline.
                // Restoring an empty sprite must not swallow a simultaneous move.
                backdrop.BindRepairedPieces(tiles, plans.Where(p => !p.current).Select(p => p.index).ToArray());
                EditorUtility.SetDirty(backdrop); EditorSceneManager.MarkSceneDirty(backdrop.gameObject.scene);
                Undo.CollapseUndoOperations(group); SceneView.RepaintAll();
                var after = backdrop.InspectParallaxIntegrity();
                return new { repaired = true, created, rebound, restoredSprites = plans.Count,
                    activated = before.inactive, enabledRenderers = before.disabled, saved = false,
                    pendingManualEdits = backdrop.HasPendingManualEdits, integrity = after, passed = after.Valid };
            }
            catch { Undo.RevertAllDownToGroup(group); throw; }
        }
    }
}
