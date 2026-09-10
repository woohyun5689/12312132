using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>
    /// The source artwork is a skyline strip with a hard, opaque bottom beam.
    /// It is not a floating building module. Hide the WHOLE beam in an existing
    /// roof, and preserve unsuitable pieces inactive. Never invent more ground.
    /// </summary>
    public static class FoundryBackdropRoofPass
    {
        private const float Inset = .32f;
        private const float Margin = .35f;
        // Sprite bounds arithmetic can differ by a few float ULPs at exact fits.
        // This is a numeric tolerance, not permission to shrink an oversized image.
        private const float FootprintTolerance = .002f;
        public sealed class Roof { public float left, right, y; }
        public sealed class ReconnectResult
        {
            public int roofSpans, mounted, retainedManual;
            public string[] warnings;
            public bool passed => warnings.Length == 0;
        }
        private sealed class Placement
        {
            public FoundryBackdropDepthLayout.Entry entry;
            public Roof roof;
            public float x, width, limit, score;
        }

        [MenuItem("Tools/자기창/화면/배경 잘림 수정 · 실제 지붕에 연결")]
        private static void MenuApply() => Apply();

        [CliCommand("foundry_repair_backdrop_roofs", "Back up and reconnect registered backgrounds to CURRENT occupied tile roofs. Repeatable; unmatched later edits stay in place with warnings. No terrain/camera writes, no scene save.")]
        public static object Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈춘 뒤 배경을 연결하세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var layout = stage ? stage.GetComponentInChildren<FoundryBackdropDepthLayout>() : null;
            if (!stage || !layout || !stage.gameObject.scene.path.EndsWith("/IronFoundry.unity"))
                throw new InvalidOperationException("IronFoundry의 활성 도시 배경이 필요합니다.");
            if (layout.GetComponentsInChildren<Collider2D>(true).Length != 0)
                throw new InvalidOperationException("충돌 없는 배경에만 적용할 수 있습니다.");
            if (!layout.HasRoofPlacementHistory) return LegacyFirstApply();
            string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeBackdropReconnect.unity");
            if (!EditorSceneManager.SaveScene(stage.gameObject.scene, backup, true)) throw new IOException("배경 재연결 전 백업 실패");
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("현재 타일맵 지붕에 배경 다시 연결");
            Undo.RecordObject(layout, "배경 편집 확정 및 지붕 기준");
            Undo.RecordObjects(layout.GetComponentsInChildren<SpriteRenderer>(true).Select(r => (Object)r.transform).ToArray(), "현재 배경 재연결");
            var result = ReconnectLayout(layout, Maps(stage));
            EditorUtility.SetDirty(layout); EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            Undo.CollapseUndoOperations(group); SceneView.RepaintAll();
            return new { applied = true, saved = false, backup, result, status = Check() };
        }

        // Preserve the original one-time cleanup contract, including inactive originals.
        private static object LegacyFirstApply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈춘 뒤 배경을 연결하세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var layout = stage ? stage.GetComponentInChildren<FoundryBackdropDepthLayout>() : null;
            if (!stage || !layout || !stage.gameObject.scene.path.EndsWith("/IronFoundry.unity"))
                throw new InvalidOperationException("IronFoundry의 활성 도시 배경이 필요합니다.");
            if (layout.GetComponentsInChildren<Collider2D>(true).Length != 0)
                throw new InvalidOperationException("충돌 없는 배경에만 적용할 수 있습니다.");
            if (layout.Entries.Any(e => e.roofMounted))
                return new { applied = false, reason = "이미 접지됨. 배경 연결 검사를 사용하세요.", status = Check() };
            var maps = Maps(stage);
            var roofs = ReadRoofs(stage, maps);
            var profile = FoundryBackdropDepthProfile.Current;
            var candidates = new List<Placement>();
            foreach (var entry in layout.Entries.Where(e => e.scaleSilhouette && e.renderer))
            {
                var renderer = entry.renderer;
                var sprite = renderer.sprite.bounds;
                var parent = renderer.transform.parent;
                Vector3 original = parent.TransformPoint(entry.authoredLocalPosition + new Vector3(
                    sprite.center.x * entry.authoredLocalScale.x, sprite.min.y * entry.authoredLocalScale.y));
                float authoredWidth = sprite.size.x * entry.authoredLocalScale.x * Mathf.Abs(parent.lossyScale.x);
                float requested = profile ? profile.CityScale(entry.layer) : 1f;
                foreach (var roof in roofs)
                {
                    if (Mathf.Abs(roof.y - original.y) > 32f) continue;
                    float limit = Mathf.Min(requested, (roof.right - roof.left - 2f * Margin) / authoredWidth);
                    // Uniform scale only. A tiny shrunken skyline is not a useful prop.
                    if (limit < requested * .65f) continue;
                    float width = authoredWidth * limit;
                    float x = Mathf.Clamp(original.x, roof.left + Margin + width * .5f,
                        roof.right - Margin - width * .5f);
                    if (Mathf.Abs(x - original.x) > 24f) continue;
                    if (!ContinuousSupport(maps, x - width * .5f, x + width * .5f, roof.y)) continue;
                    candidates.Add(new Placement { entry = entry, roof = roof, x = x, width = width, limit = limit,
                        score = Mathf.Abs(roof.y - original.y) + Mathf.Abs(x - original.x) * .7f +
                            (1f - limit / requested) * 22f });
                }
            }
            var placed = new List<Placement>();
            var used = new HashSet<FoundryBackdropDepthLayout.Entry>();
            foreach (var candidate in candidates.OrderBy(c => c.score))
            {
                if (used.Contains(candidate.entry)) continue;
                // One coherent skyline per visible footprint/depth; returning
                // routes should see that same city rather than another pasted row.
                if (placed.Any(p => p.entry.layer == candidate.entry.layer &&
                    Mathf.Abs(p.roof.y - candidate.roof.y) < .1f &&
                    Mathf.Min(p.x + p.width * .5f, candidate.x + candidate.width * .5f) -
                    Mathf.Max(p.x - p.width * .5f, candidate.x - candidate.width * .5f) >
                    Mathf.Min(p.width, candidate.width) * .20f)) continue;
                used.Add(candidate.entry); placed.Add(candidate);
            }
            var districts = layout.transform.Cast<Transform>().Where(t => t.gameObject.activeSelf).ToArray();
            if (districts.Length != 16 || districts.Any(d => !placed.Any(p => p.entry.renderer.transform.IsChildOf(d))))
                throw new InvalidOperationException("16구역 모두에 연결 가능한 배경이 필요합니다. 아무 변경도 적용하지 않았습니다.");
            string backup = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeBackdropRoofRepair.unity");
            if (!EditorSceneManager.SaveScene(stage.gameObject.scene, backup, true)) throw new IOException("배경 수정 전 백업 실패");
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("도시 배경 하단 전체를 기존 지붕에 연결");
            Undo.RecordObject(layout, "지붕 연결 기준");
            Undo.RecordObjects(layout.Entries.SelectMany(e => new Object[] { e.renderer.transform, e.renderer.gameObject }).ToArray(), "배경 접지와 중복 보존");
            foreach (var entry in layout.Entries)
            {
                if (entry.scaleSilhouette) entry.renderer.gameObject.SetActive(used.Contains(entry));
                else if (entry.renderer.name.Contains(" · 하부 연결동 ")) entry.renderer.gameObject.SetActive(false);
            }
            foreach (var p in placed)
            {
                p.entry.roofMounted = true;
                p.entry.roofLocalBottom = p.entry.renderer.transform.parent.InverseTransformPoint(new Vector3(p.x, p.roof.y - Inset, 0));
                // Reserve only the space actually available about this anchor,
                // so later profile edits cannot expose an overhanging cut edge.
                float authoredWidth = p.width / p.limit;
                p.entry.roofScaleLimit = Mathf.Min(p.x - p.roof.left - Margin, p.roof.right - Margin - p.x) * 2f / authoredWidth;
                p.entry.roofLeft = p.roof.left; p.entry.roofRight = p.roof.right; p.entry.roofY = p.roof.y;
            }
            layout.Refresh();
            EditorUtility.SetDirty(layout);
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            Undo.CollapseUndoOperations(undoGroup);
            SceneView.RepaintAll();
            return new { applied = true, saved = false, backup, roofSpans = roofs.Count,
                mounted = placed.Count, preservedInactiveSilhouettes = layout.Entries.Count(e => e.scaleSilhouette) - placed.Count,
                status = Check() };
        }

        private static Tilemap[] Maps(FoundryStageController stage)
        {
            var maps = stage.GetComponentsInChildren<Tilemap>().Where(m => m.name == "01_Steel_NoStick" || m.name == "02_Cyan_Stickable").ToArray();
            if (maps.Length != 2) throw new InvalidOperationException("기존 두 충돌 타일맵이 필요합니다.");
            return maps;
        }

        [CliCommand("foundry_trim_backdrop_edge_fragment", "Replace only active Spatial_00 city sprite references with a two-pixel narrower native Sprite slice, excluding the accidentally included first column of the neighbouring chimney. Original PNG and Sprite assets remain unchanged.")]
        public static object TrimEdgeFragment()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var layout = stage ? stage.GetComponentInChildren<FoundryBackdropDepthLayout>() : null;
            if (!layout || !layout.Entries.Any(e => e.roofMounted)) throw new InvalidOperationException("접지된 도시 배경이 필요합니다.");
            var targets = layout.Entries.Where(e => e.roofMounted && e.renderer.gameObject.activeInHierarchy &&
                e.renderer.sprite && e.renderer.sprite.name == "IndustrialNeon_Spatial_00").Select(e => e.renderer).ToArray();
            if (targets.Length == 0) return new { applied = false, changed = 0 };
            Sprite source = targets[0].sprite;
            Rect rect = source.rect;
            if (rect != new Rect(20, 143, 280, 260)) throw new InvalidOperationException("원본 분할 영역이 바뀌어 가장자리를 다시 확인해야 합니다.");
            string folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(source)).Replace('\\', '/');
            string path = folder + "/IndustrialNeon_Spatial_00_CleanEdge.asset";
            Sprite clean = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (!clean)
            {
                // x=299 is only the first column of the next chimney. Its body
                // belongs to the adjacent slice; this tank ends before x=298.
                rect.width = 278f;
                clean = Sprite.Create(source.texture, rect, new Vector2(.5f, 0), source.pixelsPerUnit, 0, SpriteMeshType.FullRect);
                clean.name = "IndustrialNeon_Spatial_00_CleanEdge";
                AssetDatabase.CreateAsset(clean, path);
            }
            Undo.RecordObjects(targets.Cast<Object>().ToArray(), "잘린 이웃 굴뚝 한 줄 제외");
            foreach (var renderer in targets) { renderer.sprite = clean; EditorUtility.SetDirty(renderer); }
            layout.Refresh();
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            return new { applied = true, changed = targets.Length, sprite = path, sourcePngModified = false, saved = false };
        }

        [CliCommand("foundry_bind_backdrop_alpha_bounds", "Read the three existing PNG alpha bounds and save only their transparent-bottom padding on the scene parallax component. Does not edit PNGs, importers, materials, scroll factors or the fixed stage origin.")]
        public static object BindAlphaBounds()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var backdrop = stage ? stage.GetComponentInChildren<FoundryBackdropLayers>() : null;
            if (!backdrop) throw new InvalidOperationException("기존 패럴랙스가 필요합니다.");
            var serialized = new SerializedObject(backdrop);
            var tiles = serialized.FindProperty("authoredTiles");
            Vector3 padding = Vector3.zero;
            var facts = new List<object>();
            for (int layer = 0; layer < 3; layer++)
            {
                var renderer = tiles.GetArrayElementAtIndex(layer * FoundryBackdropLayers.TilesPerLayer).objectReferenceValue as SpriteRenderer;
                if (!renderer || !renderer.sprite) throw new InvalidOperationException("원본 배경 스프라이트 누락");
                var sprite = renderer.sprite;
                string path = AssetDatabase.GetAssetPath(sprite.texture);
                if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("PNG 원본이 필요합니다.");
                var copy = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                try
                {
                    if (!ImageConversion.LoadImage(copy, File.ReadAllBytes(path))) throw new IOException("원본 PNG 읽기 실패");
                    var pixels = copy.GetPixels32();
                    RectInt rect = new RectInt(Mathf.RoundToInt(sprite.rect.x), Mathf.RoundToInt(sprite.rect.y),
                        Mathf.RoundToInt(sprite.rect.width), Mathf.RoundToInt(sprite.rect.height));
                    int first = -1;
                    for (int y = 0; y < rect.height && first < 0; y++)
                        for (int x = 0; x < rect.width; x++)
                            if (pixels[(rect.y + y) * copy.width + rect.x + x].a >= 128) { first = y; break; }
                    if (first < 0 || first / (float)rect.height > .8f) throw new InvalidOperationException("배경의 불투명 바닥 영역을 확인하세요.");
                    padding[layer] = first == 0 ? 0 : (first + 2f) / rect.height;
                    facts.Add(new { layer, source = path, firstOpaquePixelRow = first, height = rect.height, padding = padding[layer] });
                }
                finally { Object.DestroyImmediate(copy); }
            }
            Undo.RecordObject(backdrop, "배경 실제 바닥 경계 저장");
            Undo.RecordObjects(backdrop.GetComponentsInChildren<SpriteRenderer>().Select(r => (Object)r.transform).ToArray(), "수직 배경 잘림 방지");
            backdrop.SetArtworkBottomPadding(padding);
            EditorUtility.SetDirty(backdrop);
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            return new { applied = true, saved = false, sources = facts.ToArray() };
        }
        private static bool Solid(Tilemap[] maps, Vector2 point) => maps.Any(m => m.HasTile(m.WorldToCell(point)));

        // Half-metre grid, sampled twice per cell plus both footprint edges.
        // Reject wall interiors, roof gaps and thin tops that cannot conceal the beam.
        private static bool ContinuousSupport(Tilemap[] maps, float left, float right, float y)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt((right - left) / .125f));
            for (int i = 0; i <= steps; i++)
            {
                float x = Mathf.Lerp(left + .002f, right - .002f, i / (float)steps);
                if (!Solid(maps, new Vector2(x, y - .10f)) || !Solid(maps, new Vector2(x, y - Inset - .10f)) ||
                    Solid(maps, new Vector2(x, y + .10f))) return false;
            }
            return true;
        }

        private static List<Roof> ReadRoofs(FoundryStageController stage, Tilemap[] maps) =>
            ReadRoofSpans(maps).Where(r => r.right - r.left >= 6f).ToList();

        /// <summary>Read the union of live half-metre tiles. No decorative rim references.</summary>
        public static List<Roof> ReadRoofSpans(Tilemap[] maps)
        {
            if (maps == null || maps.Length == 0) throw new InvalidOperationException("지붕을 읽을 타일맵이 없습니다.");
            var occupied = new HashSet<Vector2Int>();
            foreach (var map in maps)
            {
                if (!map) throw new InvalidOperationException("타일맵 참조가 빠졌습니다.");
                Vector3 origin = map.CellToWorld(Vector3Int.zero);
                Vector3 dx = map.CellToWorld(Vector3Int.right) - origin;
                Vector3 dy = map.CellToWorld(Vector3Int.up) - origin;
                if ((dx - Vector3.right * .5f).sqrMagnitude > .000001f || (dy - Vector3.up * .5f).sqrMagnitude > .000001f ||
                    Mathf.Abs(origin.x * 2f - Mathf.Round(origin.x * 2f)) > .001f || Mathf.Abs(origin.y * 2f - Mathf.Round(origin.y * 2f)) > .001f)
                    throw new InvalidOperationException("현재 지붕 연결은 회전 없는 0.5m 타일맵을 지원합니다. 지형은 변경하지 않았습니다.");
                var bounds = map.cellBounds;
                for (int z = bounds.zMin; z < bounds.zMax; z++)
                for (int y = bounds.yMin; y < bounds.yMax; y += 64)
                for (int x = bounds.xMin; x < bounds.xMax; x += 64)
                {
                    int width = Mathf.Min(64, bounds.xMax - x), height = Mathf.Min(64, bounds.yMax - y);
                    var tiles = map.GetTilesBlock(new BoundsInt(x, y, z, width, height, 1));
                    for (int i = 0; i < tiles.Length; i++) if (tiles[i])
                        occupied.Add(new Vector2Int(Mathf.RoundToInt(origin.x * 2f) + x + i % width,
                            Mathf.RoundToInt(origin.y * 2f) + y + i / width));
                }
            }
            var result = new List<Roof>();
            foreach (var row in occupied.Where(p => !occupied.Contains(p + Vector2Int.up)).GroupBy(p => p.y + 1))
            {
                Roof current = null;
                foreach (var cell in row.OrderBy(p => p.x))
                {
                    float left = cell.x * .5f;
                    if (current != null && left <= current.right + .001f) current.right = left + .5f;
                    else { current = new Roof { left = left, right = left + .5f, y = row.Key * .5f }; result.Add(current); }
                }
            }
            return result;
        }

        /// <summary>Explicit editor action; may be used in an isolated preview scene for tests.</summary>
        public static ReconnectResult ReconnectLayout(FoundryBackdropDepthLayout layout, Tilemap[] maps)
        {
            if (!layout) throw new ArgumentNullException(nameof(layout));
            if (layout.GetComponentsInChildren<Collider2D>(true).Length != 0) throw new InvalidOperationException("배경에 충돌체가 있어 재연결을 중단했습니다.");
            var roofs = ReadRoofSpans(maps);
            layout.CommitManualEdits();
            var warnings = new List<string>(); int mounted = 0, retained = 0;
            var registration = layout.InspectRegistration(); warnings.AddRange(registration.warnings);
            foreach (var entry in layout.Entries)
            {
                var renderer = entry.renderer;
                if (!renderer || !renderer.sprite || !renderer.gameObject.activeInHierarchy || !entry.scaleSilhouette) continue;
                var current = renderer.bounds; var t = renderer.transform;
                if (Quaternion.Angle(t.rotation, Quaternion.identity) > .01f || t.lossyScale.x <= 0f || t.lossyScale.y <= 0f)
                { layout.PreserveManualPlacement(renderer); warnings.Add("회전·반전 배경은 수동 배치를 보존: " + renderer.name); retained++; continue; }
                // Repeat reconnection is local: do not jump to a different floor/room.
                float bottomX = current.center.x, bottomY = current.min.y;
                float best = float.PositiveInfinity; Roof chosen = null; float chosenX = bottomX;
                foreach (var roof in roofs)
                {
                    if (Mathf.Abs(roof.y - Inset - bottomY) > 4f || roof.right - roof.left + FootprintTolerance < current.size.x + 2f * Margin) continue;
                    float minimumX = roof.left + Margin + current.extents.x;
                    float maximumX = roof.right - Margin - current.extents.x;
                    if (minimumX - maximumX > FootprintTolerance) continue;
                    // Mathf.Clamp assumes an ordered interval. An exact fit can
                    // produce a tiny inverted interval: use its shared midpoint.
                    float x = minimumX > maximumX ? (minimumX + maximumX) * .5f : Mathf.Clamp(bottomX, minimumX, maximumX);
                    if (Mathf.Abs(x - bottomX) > 4f || !ContinuousSupport(maps, x - current.extents.x, x + current.extents.x, roof.y)) continue;
                    float score = Mathf.Abs(roof.y - Inset - bottomY) + Mathf.Abs(x - bottomX);
                    if (score >= best) continue;
                    best = score; chosen = roof; chosenX = x;
                }
                if (chosen == null)
                {
                    // Keep the actual pose and active state, not a stale anchor which
                    // could silently move it again after the next profile change.
                    layout.PreserveManualPlacement(renderer);
                    warnings.Add("4m 이내에 전체 폭을 지지하는 지붕 없음 · 수동 배치 보존: " + renderer.name);
                    retained++; continue;
                }
                layout.SetRoofAttachment(renderer, new Vector2(chosenX, chosen.y - Inset), chosen.left, chosen.right, chosen.y);
                mounted++;
            }
            layout.Refresh();
            return new ReconnectResult { roofSpans = roofs.Count, mounted = mounted, retainedManual = retained, warnings = warnings.ToArray() };
        }

        [CliCommand("foundry_backdrop_roof_checks", "Read all authored skyline footprints against live collision tiles: full-width roof continuity, bottom concealment, preserved support inactivity and all sixteen districts. Never changes the scene.")]
        public static object Check()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var layout = stage ? stage.GetComponentInChildren<FoundryBackdropDepthLayout>() : null;
            if (!layout) return new { applied = false };
            var maps = Maps(stage);
            var failures = new List<string>();
            var registration = layout.InspectRegistration();
            if (!registration.Valid) failures.Add("배경 등록 검사 실패: 누락 " + registration.missingReferences + ", 미등록 " + registration.unregisteredActive + ", 충돌체 " + registration.backgroundColliders);
            failures.AddRange(registration.warnings);
            if (layout.HasPendingManualEdits) failures.Add("씬 직접 편집을 먼저 확정하세요. 현재 배치는 보존 중입니다.");
            int mounted = 0;
            float maximumAnchorError = 0f;
            foreach (var entry in layout.Entries.Where(e => e.scaleSilhouette && e.renderer && e.renderer.sprite && e.renderer.gameObject.activeInHierarchy))
            {
                if (!entry.roofMounted) { failures.Add("접지되지 않은 활성 도시: " + entry.renderer.name); continue; }
                mounted++;
                var bounds = entry.renderer.bounds;
                if (!ContinuousSupport(maps, bounds.min.x, bounds.max.x, entry.roofY))
                    failures.Add("하단 전체 지붕 연결 실패: " + entry.renderer.name);
                if (bounds.min.x < entry.roofLeft + Margin - .01f || bounds.max.x > entry.roofRight - Margin + .01f)
                    failures.Add("이미지 바닥 돌출: " + entry.renderer.name);
                float error = Mathf.Abs(bounds.min.y - (entry.roofY - Inset));
                maximumAnchorError = Mathf.Max(maximumAnchorError, error);
                if (error > .01f) failures.Add("지붕 내부 삽입 깊이 오류: " + entry.renderer.name);
            }
            int activeSupports = layout.Entries.Count(e => e.renderer && e.renderer.name.Contains(" · 하부 연결동 ") && e.renderer.gameObject.activeInHierarchy);
            if (activeSupports > 0) failures.Add("이전 반복 기둥이 활성 상태입니다.");
            var districts = layout.transform.Cast<Transform>().Where(t => t.gameObject.activeInHierarchy).Select(d => new
            {
                name = d.name,
                mounted = layout.Entries.Count(e => e.roofMounted && e.renderer && e.renderer.gameObject.activeInHierarchy && e.renderer.transform.IsChildOf(d))
            }).ToArray();
            if (districts.Length != 16 || districts.Any(d => d.mounted == 0)) failures.Add("배경 접지가 누락된 구역이 있습니다.");
            return new { applied = mounted > 0, passed = failures.Count == 0, mounted, districts,
                activeRepeatedSupports = activeSupports, maximumAnchorError,
                backgroundColliders = layout.GetComponentsInChildren<Collider2D>(true).Length,
                failures = failures.ToArray(), sceneDirty = stage.gameObject.scene.isDirty };
        }
    }
}
