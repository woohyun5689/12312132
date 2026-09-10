using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>
    /// One-shot completion of an origin-based world resize, called by the owning
    /// migration AFTER source terrain has been rerasterized on the unchanged .5m
    /// grid, non-overlapping environment roots have already been scaled, and the
    /// camera has its new position/framing. Stage, Grid and actor scales stay 1.
    ///
    /// Call Repair(scale) exactly once per migration. It joins the caller's Undo
    /// group; it does not scale any environment root, regenerate content, save a
    /// scene/asset, or touch local backdrop Entry/Joint placement records. Existing
    /// parallax manual edits must be committed before the caller starts resizing.
    ///
    /// After this helper: rebuild derived terrain, remount/check backdrop roofs,
    /// gate headers and decor clearance. Unmatched props remain in place and active
    /// exactly as before; returned warnings identify work that still needs review.
    /// </summary>
    public static class FoundryCharacterScaleEnvironment
    {
        private const string ScenePath = "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity";
        private const float CablePlateInsetFraction = 194f / 393f;
        private const float MaximumMountCorrection = .75f;
        private static readonly HashSet<int> repairedSceneHandles = new();

        private sealed class ParallaxPlan
        {
            public FoundryBackdropLayers layers;
            public SerializedObject serialized;
            public Vector2 previousOrigin;
            public float previousWidth;
            public int alreadyScaledCopies;
        }

        private sealed class PropMove
        {
            public SpriteRenderer renderer;
            public Vector3 before, after;
            public string mount;
        }

        private sealed class RoofMarginFit
        {
            public FoundryBackdropDepthLayout layout;
            public SpriteRenderer renderer;
            public Bounds before;
            public float targetWidth, factor;
        }

        public static object Repair(float scale)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0f || scale >= 1f)
                throw new InvalidOperationException("축소된 IronFoundry 편집 씬과 0보다 크고 1보다 작은 비율이 필요합니다.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath || EditorSceneManager.IsPreviewScene(scene))
                throw new InvalidOperationException("현재 IronFoundry 씬에서만 환경 축소 기록을 갱신합니다.");
            if (repairedSceneHandles.Contains(scene.handle))
                throw new InvalidOperationException("이 씬의 환경 배율 기록은 이미 갱신했습니다. 같은 마이그레이션에서 두 번 호출하지 마세요.");
            var stage = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<FoundryStageController>(true)).Single();
            var grid = stage.transform.Find("GRID - 0.5m Tiles");
            var normal = grid ? grid.Find("01_Steel_NoStick")?.GetComponent<Tilemap>() : null;
            var magnetic = grid ? grid.Find("02_Cyan_Stickable")?.GetComponent<Tilemap>() : null;
            if (!normal || !magnetic || !Near(stage.transform.lossyScale, Vector3.one) || !Near(grid.lossyScale, Vector3.one))
                throw new InvalidOperationException("Stage와 Grid 배율을 유지하고 두 원본 지형을 먼저 재배치하세요.");
            var origin = normal.CellToWorld(Vector3Int.zero);
            if (!Near(normal.CellToWorld(Vector3Int.right) - origin, Vector3.right * .5f) ||
                !Near(normal.CellToWorld(Vector3Int.up) - origin, Vector3.up * .5f))
                throw new InvalidOperationException("원본 지형의 월드 격자는 0.5m여야 합니다.");

            // Validate the small set of persisted references and plan every prop
            // correction before changing any world-space receipt.
            var layouts = stage.GetComponentsInChildren<FoundryBackdropDepthLayout>(true);
            var districts = stage.GetComponentsInChildren<FoundryBackdropDistrictState>(true);
            var parallax = stage.GetComponentsInChildren<FoundryBackdropLayers>(true).Select(l => PlanParallax(l, scale)).ToArray();
            var warnings = new List<string>();
            var moves = PlanPropMounts(scene, normal, magnetic, warnings, out int activeProps, out int inactiveProps, out int wallProps);
            int roofEntries = 0, districtGroups = 0;

            foreach (var layout in layouts)
            {
                Undo.RecordObject(layout, "축소된 배경의 월드 지붕 기록");
                foreach (var entry in layout.Entries)
                {
                    if (entry == null) continue;
                    entry.roofLeft *= scale; entry.roofRight *= scale; entry.roofY *= scale;
                    // A scaled ancestor already transforms roofLocalBottom and
                    // BasePosition/BaseScale in the correct local coordinate space.
                    roofEntries++;
                }
                EditorUtility.SetDirty(layout);
            }
            foreach (var district in districts)
            {
                Undo.RecordObject(district, "축소된 지구의 월드 지붕 기록");
                foreach (var group in district.groups ?? Array.Empty<FoundryBackdropDistrictState.Group>())
                {
                    if (group == null) continue;
                    group.roofLeft *= scale; group.roofRight *= scale; group.roofY *= scale;
                    districtGroups++;
                }
                EditorUtility.SetDirty(district);
            }
            foreach (var plan in parallax) ApplyParallax(plan, scale);
            foreach (var move in moves)
            {
                Undo.RecordObject(move.renderer.transform, "축소된 소품의 실제 지지면 높이");
                move.renderer.transform.position = move.after;
                PrefabUtility.RecordPrefabInstancePropertyModifications(move.renderer.transform);
                EditorUtility.SetDirty(move.renderer.transform);
            }
            repairedSceneHandles.Add(scene.handle);
            EditorSceneManager.MarkSceneDirty(scene);
            return new
            {
                repaired = true, scale, roofEntries, districtGroups,
                parallax = parallax.Select(p => new { p.previousOrigin, origin = p.layers.ReferenceOrigin,
                    p.previousWidth, width = p.previousWidth * scale, p.alreadyScaledCopies }).ToArray(),
                activeProps, inactiveProps, wallPropsPreserved = wallProps,
                roofPropsMoved = moves.Count(m => m.mount == "roof"), cablesMoved = moves.Count(m => m.mount == "ceiling"),
                moves = moves.Select(m => new { path = HierarchyPath(m.renderer.transform), m.mount, m.before, m.after }).ToArray(),
                warnings = warnings.ToArray(), localBackdropRecordsUnchanged = true,
                savedScene = false, savedAssets = false
            };
        }

        /// <summary>
        /// Repeatable follow-up AFTER Repair(scale) and the source tile resize have
        /// completed. Reconnects existing skyline entries to live roofs using the
        /// established .32m inset/.35m margin, then adjusts supported decor in Y
        /// only. Does not scale roots, parallax records or prop hierarchies; the
        /// existing roof API may update a skyline's scale limit (reported below).
        /// During the completed phase-4 half-scale migration only, a previously
        /// mounted skyline still at the scaled .16m inset may shrink uniformly to
        /// restore the original .35m side margins on its SAME recorded live roof.
        /// does not regenerate, delete, activate/deactivate, save, or run clearance
        /// repair. The caller owns the backup and Undo group. Run roof checks and
        /// decor clearance preflight afterwards; fixed actor landing/start margins,
        /// gate gaps and wall backing are deliberately left for that separate pass.
        /// </summary>
        public static object RepairMountsAfterScale()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("플레이를 멈춘 뒤 축소된 배경과 소품을 재연결하세요.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath || EditorSceneManager.IsPreviewScene(scene))
                throw new InvalidOperationException("현재 IronFoundry 씬에서만 장착면을 재연결합니다.");
            var stage = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<FoundryStageController>(true)).Single();
            var grid = stage.transform.Find("GRID - 0.5m Tiles");
            var normal = grid ? grid.Find("01_Steel_NoStick")?.GetComponent<Tilemap>() : null;
            var magnetic = grid ? grid.Find("02_Cyan_Stickable")?.GetComponent<Tilemap>() : null;
            if (!normal || !magnetic || !Near(stage.transform.lossyScale, Vector3.one) || !Near(grid.lossyScale, Vector3.one))
                throw new InvalidOperationException("배율 1의 Stage/Grid와 두 원본 지형이 필요합니다.");
            var maps = new[] { normal, magnetic };
            foreach (var map in maps)
            {
                var origin = map.CellToWorld(Vector3Int.zero);
                // The existing roof reader expresses cell coordinates as .5m
                // world coordinates, so reject a translated/rotated source grid.
                if (!Near(origin, Vector3.zero) ||
                    !Near(map.CellToWorld(Vector3Int.right) - origin, Vector3.right * .5f) ||
                    !Near(map.CellToWorld(Vector3Int.up) - origin, Vector3.up * .5f))
                    throw new InvalidOperationException("원본 지형은 원점 기준 0.5m 월드 격자여야 합니다.");
            }
            var layouts = stage.GetComponentsInChildren<FoundryBackdropDepthLayout>(true);
            if (layouts.Length == 0 || layouts.Any(l => l.GetComponentsInChildren<Collider2D>(true).Length != 0))
                throw new InvalidOperationException("충돌 없는 기존 배경 배치 기록이 필요합니다.");
            // Resolve the active route before any changes. Historical inactive
            // sixteen-section receipts coexist with the current campaign route.
            FindActiveRoute(stage);
            var backdropBefore = layouts.SelectMany(l => l.GetComponentsInChildren<SpriteRenderer>(true)).Distinct()
                .Select(r => new { renderer = r, position = r.transform.position, size = r.bounds.size,
                    activeSelf = r.gameObject.activeSelf, enabled = r.enabled }).ToArray();
            var propRoot = scene.GetRootGameObjects().SingleOrDefault(r => r.name == "FoundryVideoDecor");
            var propBefore = (propRoot ? propRoot.GetComponentsInChildren<SpriteRenderer>(true) : Array.Empty<SpriteRenderer>())
                .Select(r => new { renderer = r, localScale = r.transform.localScale, rotation = r.transform.localRotation,
                    activeSelf = r.gameObject.activeSelf, enabled = r.enabled }).ToArray();
            var results = new List<FoundryBackdropRoofPass.ReconnectResult>();
            var warnings = new List<string>();
            var marginFits = PlanScaledRoofMarginFits(stage, layouts, maps, warnings);
            foreach (var layout in layouts)
            {
                Undo.RecordObject(layout, "축소 후 실제 지붕에 배경 재연결");
                var transforms = layout.GetComponentsInChildren<SpriteRenderer>(true).Select(r => (Object)r.transform).ToArray();
                if (transforms.Length > 0) Undo.RecordObjects(transforms, "축소 후 기존 배경 장착면 보정");
                foreach (var fit in marginFits.Where(f => f.layout == layout))
                {
                    var t = fit.renderer.transform;
                    t.localScale = ScaleXY(t.localScale, fit.factor);
                    var resized = fit.renderer.bounds;
                    // Preserve its existing world bottom and horizontal centre;
                    // only the following owner API changes the mounting anchor.
                    t.position += new Vector3(fit.before.center.x - resized.center.x, fit.before.min.y - resized.min.y, 0f);
                }
                if (marginFits.Any(f => f.layout == layout)) layout.CommitManualEdits();
                var result = FoundryBackdropRoofPass.ReconnectLayout(layout, maps);
                results.Add(result);
                warnings.AddRange(result.warnings);
                EditorUtility.SetDirty(layout);
                foreach (var item in transforms)
                {
                    PrefabUtility.RecordPrefabInstancePropertyModifications(item);
                    EditorUtility.SetDirty(item);
                }
            }
            // Read actual world bounds AFTER roof reconnection. Existing inactive
            // instances and wall-mounted props are never moved by this Y-only pass.
            var moves = PlanPropMounts(scene, normal, magnetic, warnings, out int activeProps, out int inactiveProps, out int wallProps);
            foreach (var move in moves)
            {
                Undo.RecordObject(move.renderer.transform, "축소 후 소품 실제 지지면 높이");
                move.renderer.transform.position = move.after;
                PrefabUtility.RecordPrefabInstancePropertyModifications(move.renderer.transform);
                EditorUtility.SetDirty(move.renderer.transform);
            }
            var backdropChanges = backdropBefore.Where(b => !Near(b.position, b.renderer.transform.position) ||
                    !Near(b.size, b.renderer.bounds.size)).ToArray();
            var sizeChanges = backdropBefore.Where(b => !Near(b.size, b.renderer.bounds.size)).ToArray();
            // SetRoofAttachment is the existing owner's API: it may recalculate a
            // roof scale limit. Report such changes instead of silently claiming
            // the reconnection preserves every skyline's size.
            if (sizeChanges.Length > 0)
                warnings.Add("기존 지붕 재연결 API가 배경 배율 한도를 갱신했습니다: " + sizeChanges.Length + "개 (sizeChanges 확인)");
            EditorSceneManager.MarkSceneDirty(scene);
            return new
            {
                repaired = true, repeatable = true, layouts = results.ToArray(),
                scaledRoofMarginFits = marginFits.Select(f => new { path = HierarchyPath(f.renderer.transform),
                    beforeWidth = f.before.size.x, f.targetWidth, f.factor, mounted = f.layout.Entries.Any(e => e.renderer == f.renderer && e.roofMounted) }).ToArray(),
                backdropsMoved = backdropChanges.Length,
                maximumBackdropDisplacement = backdropBefore.Length == 0 ? 0f : backdropBefore.Max(b => Vector3.Distance(b.position, b.renderer.transform.position)),
                sizeChanges = sizeChanges.Select(b => new { path = HierarchyPath(b.renderer.transform), before = b.size, after = b.renderer.bounds.size }).ToArray(),
                activeProps, inactiveProps, wallPropsPreserved = wallProps,
                roofPropsMoved = moves.Count(m => m.mount == "roof"), cablesMoved = moves.Count(m => m.mount == "ceiling"),
                moves = moves.Select(m => new { path = HierarchyPath(m.renderer.transform), m.mount, m.before, m.after }).ToArray(),
                activationStatesPreserved = backdropBefore.All(b => b.activeSelf == b.renderer.gameObject.activeSelf && b.enabled == b.renderer.enabled) &&
                    propBefore.All(p => p.activeSelf == p.renderer.gameObject.activeSelf && p.enabled == p.renderer.enabled),
                propSizeAndRotationPreserved = propBefore.All(p => Near(p.localScale, p.renderer.transform.localScale) &&
                    Quaternion.Angle(p.rotation, p.renderer.transform.localRotation) < .001f),
                warnings = warnings.ToArray(), clearanceApplied = false, savedScene = false, savedAssets = false
            };
        }

        private static List<RoofMarginFit> PlanScaledRoofMarginFits(FoundryStageController stage,
            FoundryBackdropDepthLayout[] layouts, Tilemap[] maps, List<string> warnings)
        {
            var fits = new List<RoofMarginFit>();
            var receipt = stage.GetComponent<FoundryCharacterScaleRecord>();
            if (!receipt || receipt.phase != 4 || !receipt.environmentRepaired || Mathf.Abs(receipt.terrainScale - .5f) > .0001f)
                return fits;
            var candidates = layouts.SelectMany(l => l.Entries.Where(e => e != null && !e.roofMounted && e.hadRoofAttachment &&
                e.scaleSilhouette && e.renderer && e.renderer.sprite && e.renderer.gameObject.activeInHierarchy)
                .Select(e => new { layout = l, entry = e })).ToArray();
            if (candidates.Length == 0) return fits;
            var roofs = FoundryBackdropRoofPass.ReadRoofSpans(maps);
            bool Solid(float x, float y) => maps.Any(m => m.HasTile(m.WorldToCell(new Vector3(x, y, 0f))));
            foreach (var item in candidates)
            {
                var entry = item.entry;
                var renderer = entry.renderer;
                var t = renderer.transform;
                var b = renderer.bounds;
                // Exact migration signature, not a general "make it fit" pass.
                // Preserve rotations, later manual edits and moved roofs. A
                // horizontal sprite flip is retained: actual renderer bounds
                // already include it, and the resize remains uniform.
                if (!renderer.enabled || renderer.drawMode != SpriteDrawMode.Simple || renderer.flipY ||
                    Quaternion.Angle(t.rotation, Quaternion.identity) > .01f || t.lossyScale.x <= 0f || t.lossyScale.y <= 0f ||
                    !entry.hasAppliedPose || !Near(t.localPosition, entry.lastAppliedLocalPosition) ||
                    !Near(t.localScale, entry.lastAppliedLocalScale) ||
                    Quaternion.Angle(t.localRotation, entry.lastAppliedLocalRotation) > .01f ||
                    renderer.sprite != entry.lastAppliedSprite || t.parent != entry.lastAppliedParent ||
                    Mathf.Abs(b.min.y - (entry.roofY - .16f)) > .012f) continue;
                var roof = roofs.FirstOrDefault(r => Mathf.Abs(r.left - entry.roofLeft) < .001f &&
                    Mathf.Abs(r.right - entry.roofRight) < .001f && Mathf.Abs(r.y - entry.roofY) < .001f);
                if (roof == null) continue;
                float width = 2f * Mathf.Min(b.center.x - roof.left - .35f,
                    roof.right - .35f - b.center.x) - .002f;
                float excess = b.size.x - width;
                if (width <= 0f || excess <= .002f || excess > .36f || width / b.size.x < .9f ||
                    b.min.x < roof.left + .15f || b.max.x > roof.right - .15f ||
                    b.center.x - width * .5f < roof.left + .35f || b.center.x + width * .5f > roof.right - .35f) continue;
                bool supported = true;
                int samples = Mathf.Max(1, Mathf.CeilToInt(width / .125f));
                for (int i = 0; i <= samples && supported; i++)
                {
                    float x = Mathf.Lerp(b.center.x - width * .5f + .002f, b.center.x + width * .5f - .002f, i / (float)samples);
                    supported = Solid(x, roof.y - .10f) && Solid(x, roof.y - .42f) && !Solid(x, roof.y + .10f);
                }
                if (!supported) continue;
                fits.Add(new RoofMarginFit { layout = item.layout, renderer = renderer, before = b,
                    targetWidth = width, factor = width / b.size.x });
            }
            if (candidates.Length != fits.Count)
                warnings.Add("미접지 배경 중 축소 여백 보정의 엄격한 조건 밖인 항목은 보존했습니다: " + (candidates.Length - fits.Count) + "개");
            return fits;
        }

        private static ParallaxPlan PlanParallax(FoundryBackdropLayers layers, float scale)
        {
            var serialized = new SerializedObject(layers);
            foreach (string field in new[] { "referenceOrigin", "tileWidth", "manualLayerOffsets", "parallaxManualEditing",
                "parallaxReferencePositions", "parallaxReferenceScales", "parallaxReferenceRotations", "parallaxReferenceSprites" })
                if (serialized.FindProperty(field) == null) throw new InvalidOperationException("원경 저장 필드 누락: " + field);
            if (layers.ManualEditing || layers.AuthoredTiles.Count != FoundryBackdropLayers.RendererCount || !layers.TargetCamera)
                throw new InvalidOperationException("원경 직접 편집을 축소 전에 확정하고 원래 27장과 카메라를 연결하세요.");
            if (serialized.FindProperty("manualLayerOffsets").arraySize != 3)
                throw new InvalidOperationException("원경 레이어 이동 기록이 3개여야 합니다.");
            var plan = new ParallaxPlan { layers = layers, serialized = serialized,
                previousOrigin = layers.ReferenceOrigin, previousWidth = serialized.FindProperty("tileWidth").floatValue };
            if (plan.previousWidth * scale < 1f) throw new InvalidOperationException("축소된 원경 월드 폭은 1m 이상이어야 합니다.");
            for (int i = 0; i < layers.AuthoredTiles.Count; i++)
            {
                var renderer = layers.AuthoredTiles[i];
                if (!renderer || !renderer.sprite || renderer.sprite != layers.GetReferenceSprite(i) ||
                    !layers.TryGetSavedPiecePose(i, out var position, out var localScale, out var rotation))
                    throw new InvalidOperationException("원경 원본과 저장 기준을 확인하세요: " + i);
                bool scaled = Near(renderer.transform.position, ScaleXY(position, scale));
                if ((!scaled && !Near(renderer.transform.position, position)) ||
                    (!Near(renderer.transform.localScale, localScale) && !Near(renderer.transform.localScale, ScaleXY(localScale, scale))) ||
                    Quaternion.Angle(renderer.transform.localRotation, rotation) > .01f)
                    throw new InvalidOperationException("전체 축소 외의 미확정 원경 편집이 있습니다: " + renderer.name);
                var parentScale = renderer.transform.parent ? renderer.transform.parent.lossyScale : Vector3.one;
                if (parentScale.x <= 0f || parentScale.y <= 0f ||
                    Quaternion.Angle(renderer.transform.parent ? renderer.transform.parent.rotation : Quaternion.identity, Quaternion.identity) > .01f)
                    throw new InvalidOperationException("원경 부모는 회전 없이 양수 배율이어야 합니다.");
                if (scaled) plan.alreadyScaledCopies++;
            }
            return plan;
        }

        private static void ApplyParallax(ParallaxPlan plan, float scale)
        {
            var layers = plan.layers;
            Undo.RecordObject(layers, "축소된 패럴랙스 월드 기준");
            Undo.RecordObjects(layers.AuthoredTiles.Select(r => (Object)r.transform).ToArray(), "축소된 패럴랙스 27장 재배치");
            var serialized = plan.serialized;
            serialized.Update();
            serialized.FindProperty("referenceOrigin").vector2Value = plan.previousOrigin * scale;
            serialized.FindProperty("tileWidth").floatValue = plan.previousWidth * scale;
            var offsets = serialized.FindProperty("manualLayerOffsets");
            for (int i = 0; i < offsets.arraySize; i++) offsets.GetArrayElementAtIndex(i).vector2Value *= scale;
            // Accept only the verified whole-world resize, not arbitrary copy edits.
            var positions = serialized.FindProperty("parallaxReferencePositions");
            var scales = serialized.FindProperty("parallaxReferenceScales");
            var rotations = serialized.FindProperty("parallaxReferenceRotations");
            var sprites = serialized.FindProperty("parallaxReferenceSprites");
            positions.arraySize = scales.arraySize = rotations.arraySize = sprites.arraySize = layers.AuthoredTiles.Count;
            for (int i = 0; i < layers.AuthoredTiles.Count; i++)
            {
                var renderer = layers.AuthoredTiles[i];
                positions.GetArrayElementAtIndex(i).vector3Value = renderer.transform.position;
                scales.GetArrayElementAtIndex(i).vector3Value = renderer.transform.localScale;
                rotations.GetArrayElementAtIndex(i).quaternionValue = renderer.transform.localRotation;
                sprites.GetArrayElementAtIndex(i).objectReferenceValue = renderer.sprite;
            }
            serialized.FindProperty("parallaxManualEditing").boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            layers.RefreshPositions();
            EditorUtility.SetDirty(layers);
            foreach (var renderer in layers.AuthoredTiles) EditorUtility.SetDirty(renderer.transform);
        }

        private static List<PropMove> PlanPropMounts(Scene scene, Tilemap normal, Tilemap magnetic,
            List<string> warnings, out int active, out int inactive, out int wall)
        {
            active = inactive = wall = 0;
            var moves = new List<PropMove>();
            var root = scene.GetRootGameObjects().SingleOrDefault(r => r.name == "FoundryVideoDecor");
            if (!root) { warnings.Add("FoundryVideoDecor 루트가 없어 소품 지지 보정을 건너뛰었습니다."); return moves; }
            var prefabs = FoundryDecorPropAssets.PropNames.ToDictionary(n => n, n => AssetDatabase.LoadAssetAtPath<GameObject>(FoundryDecorPropAssets.PrefabPath(n)));
            var opaque = new Dictionary<string, Bounds>();
            var stage = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<FoundryStageController>(true)).Single();
            var route = FindActiveRoute(stage);
            bool Solid(float x, float y) => normal.HasTile(normal.WorldToCell(new Vector3(x, y, 0f))) || magnetic.HasTile(magnetic.WorldToCell(new Vector3(x, y, 0f)));
            foreach (var renderer in root.GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (!renderer.gameObject.activeInHierarchy || !renderer.enabled || renderer.color.a <= .001f) { inactive++; continue; }
                active++;
                var group = renderer.transform.parent;
                string mount = group && group.name.StartsWith("Roof", StringComparison.Ordinal) ? "roof" :
                    group && group.name.StartsWith("Ceiling", StringComparison.Ordinal) ? "ceiling" :
                    group && group.name.StartsWith("Wall", StringComparison.Ordinal) ? "wall" : null;
                if (mount == "wall") { wall++; continue; } // Backing/clearance remains the separate preflight's responsibility.
                var source = PrefabUtility.GetCorrespondingObjectFromSource(renderer.gameObject);
                string name = prefabs.FirstOrDefault(p => p.Value && p.Value == source).Key;
                if (mount == null || name == null || !renderer.sprite || renderer.drawMode != SpriteDrawMode.Simple ||
                    renderer.flipX || renderer.flipY || Quaternion.Angle(renderer.transform.rotation, Quaternion.identity) > .01f ||
                    renderer.GetComponents<Collider2D>().Length != 0 || (mount == "ceiling" && name != "HangingCables"))
                { warnings.Add("소품 구조를 보존하고 자동 높이 보정 제외: " + HierarchyPath(renderer.transform)); continue; }
                if (!opaque.TryGetValue(name, out var local)) opaque[name] = local = FoundryDecorPropAssets.GetOpaqueLocalBounds(name);
                var lossy = renderer.transform.lossyScale;
                if (lossy.x <= 0f || lossy.y <= 0f || Mathf.Abs(lossy.x - lossy.y) > .001f)
                { warnings.Add("소품의 비균일 배율을 보존: " + HierarchyPath(renderer.transform)); continue; }
                var bounds = new Bounds(renderer.transform.TransformPoint(local.center), Vector3.Scale(local.size, lossy));
                float currentSurface = mount == "ceiling" ? bounds.max.y - bounds.size.y * CablePlateInsetFraction - .03f : bounds.min.y;
                var candidates = Enumerable.Range(-2, 5).Select(i => (Mathf.Round(currentSurface * 2f) + i) * .5f)
                    .Where(y => Mathf.Abs(y - currentSurface) <= MaximumMountCorrection)
                    .OrderBy(y => Mathf.Abs(y - currentSurface));
                bool found = false;
                foreach (float surface in candidates)
                {
                    float shift = surface - currentSurface;
                    var proposed = bounds; proposed.center += Vector3.up * shift;
                    if (!Supported(proposed, surface, mount == "ceiling", Solid)) continue;
                    if (mount == "roof") WarnStandingClearance(renderer, proposed, stage, route, warnings);
                    if (Mathf.Abs(shift) > .001f) moves.Add(new PropMove { renderer = renderer, mount = mount,
                        before = renderer.transform.position, after = renderer.transform.position + Vector3.up * shift });
                    found = true; break;
                }
                if (!found) warnings.Add("현재 활성 상태를 유지; 가까운 연속 지지면 없음: " + HierarchyPath(renderer.transform));
            }
            return moves;
        }

        private static bool Supported(Bounds b, float surface, bool ceiling, Func<float, float, bool> solid)
        {
            if (ceiling)
            {
                foreach (float xf in new[] { 36f / 1942f, 1906f / 1942f })
                foreach (float yf in new[] { 33f / 393f, 176f / 393f })
                {
                    float x = b.min.x + b.size.x * xf, y = b.max.y - b.size.y * yf;
                    foreach (float dx in new[] { -.025f, 0f, .025f })
                    foreach (float dy in new[] { -.025f, 0f, .025f }) if (!solid(x + dx, y + dy)) return false;
                    if (!solid(x, surface + .06f) || solid(x, surface - .06f)) return false;
                }
            }
            // Match FoundryVideoPropLayout.CableBoltsSupported/DecorSupported
            // physical probes exactly; standing clearance is diagnosed separately
            // and must not make this Y-only pass jump to a different surface.
            if (ceiling)
            {
                for (float x = b.min.x + .08f; x < b.max.x; x += .3f)
                for (float y = b.min.y + .05f; y < surface - .06f; y += .2f)
                    if (solid(x, y)) return false;
                return true;
            }
            for (float x = b.min.x + .08f; x < b.max.x; x += .35f)
            for (float y = b.min.y + .12f; y < b.max.y - .12f; y += .4f)
                if (solid(x, y)) return false;
            for (float x = b.min.x + .06f; x < b.max.x; x += .25f)
                if (!solid(x, b.min.y - .12f)) return false;
            return true;
        }

        private static void WarnStandingClearance(SpriteRenderer renderer, Bounds bounds, FoundryStageController stage,
            FoundryCampaignRoute route, List<string> warnings)
        {
            var roomRoot = renderer.transform.parent ? renderer.transform.parent.parent : null;
            if (!roomRoot || !roomRoot.name.StartsWith("Stage", StringComparison.Ordinal) ||
                !int.TryParse(roomRoot.name.Substring(5), out int room) || !route)
            {
                warnings.Add("지지 높이만 보정; 구역 착지 공간은 별도 검사 필요: " + HierarchyPath(renderer.transform));
                return;
            }
            var section = route.sections.SingleOrDefault(s => s.roomNumber == room);
            bool landing = section != null && (section.safeLandings ?? Array.Empty<Vector2>()).Any(p =>
                Mathf.Abs(p.y - bounds.min.y - .05f) < .2f && p.x + 1.9f > bounds.min.x && p.x - 1.9f < bounds.max.x);
            var spawn = stage.playerStart ? stage.playerStart.position : Vector3.zero;
            bool start = stage.playerStart && Mathf.Abs(spawn.y - bounds.min.y - .05f) < .2f &&
                spawn.x + 1.2f > bounds.min.x && spawn.x - 1.2f < bounds.max.x;
            if (landing || start)
                warnings.Add("실제 지지 있음; 고정 캐릭터 " + (start ? "시작" : "착지") +
                    " 공간 충돌은 수평 clearance 검사 필요: " + HierarchyPath(renderer.transform));
        }

        private static FoundryCampaignRoute FindActiveRoute(FoundryStageController stage) =>
            stage.GetComponentsInChildren<FoundryCampaignRoute>(true).SingleOrDefault(r =>
                r.isActiveAndEnabled && r.sections != null && r.sections.Length == 16);

        private static Vector3 ScaleXY(Vector3 value, float scale) => new Vector3(value.x * scale, value.y * scale, value.z);
        private static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < .00001f;
        private static string HierarchyPath(Transform item) => item.parent ? HierarchyPath(item.parent) + "/" + item.name : item.name;
    }
}
