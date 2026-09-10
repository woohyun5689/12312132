using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static partial class FoundryMapBuilder
    {
        private const float DecorMutualGap = .20f, DecorGateGap = .30f;
        private const float DecorRepairStep = .25f, DecorRepairMaxTravel = 12f;
        private sealed class DecorGateEnvelope
        {
            public FoundryStageGate2D gate;
            public string path;
            public Bounds bounds;
        }
        private sealed class DecorObstacleEnvelope
        {
            public Component owner;
            public string path, kind;
            public Bounds bounds;
            public Tilemap map;
            public readonly Dictionary<Vector3Int, bool> occupiedCells = new Dictionary<Vector3Int, bool>();
        }
        private sealed class DecorRepairEntry
        {
            public SpriteRenderer renderer;
            public DecorItem original, proposed;
            public string path, originalRendererJson, reason;
            public Vector3 originalPosition, originalScale;
            public Quaternion originalRotation;
            public bool visible, activeSelf, retain;
            public int initialConflicts;
        }
        private sealed class DecorRepairPlan
        {
            public DecorContext context;
            public GameObject root;
            public List<DecorRepairEntry> entries;
            public List<string> beforeIssues;
            public string token, sourceStamp;
        }
        private static DecorRepairPlan cachedDecorRepair;

        [CliCommand("foundry_decor_clearance_preflight", "Read actual existing video-decor instances and all 22 opaque gate envelopes. Plan deterministic supported horizontal moves, or reversible deactivation when no free slot exists. No scene, asset or selection changes.")]
        public static object DecorClearancePreflight()
        {
            var plan = ReadDecorRepairPlan();
            plan.beforeIssues = DecorRepairIssues(plan, false);
            var accepted = new List<DecorItem>();
            // Preserve already-clear arrangements first. Within conflicting clusters,
            // retain the main equipment before sacrificing secondary pipes/vents.
            foreach (var entry in plan.entries.Where(e => e.visible)
                .OrderBy(e => e.initialConflicts == 0 ? 0 : 1)
                .ThenBy(e => e.original.mount == "wall" ? 0 : 1)
                .ThenBy(e => DecorRepairPriority(e.original.prop))
                .ThenBy(e => e.path, StringComparer.Ordinal))
            {
                var item = CopyDecorItem(entry.original, entry.original.position.x);
                if (TryDecorClearance(plan.context, item, accepted))
                {
                    entry.proposed = item;
                    entry.retain = true;
                    entry.reason = Mathf.Abs(item.position.x - entry.original.position.x) < .001f
                        ? "Existing supported position is clear"
                        : "Nearest free position on the same uninterrupted mount; gate, landing and decoration gaps preserved";
                    accepted.Add(item);
                }
                else
                {
                    entry.retain = false;
                    entry.reason = !DecorSupported(plan.context, entry.original)
                        ? "Existing mount is unsupported and no clear supported slot is available on the same surface"
                        : "No free supported slot within 12m on the same surface; preserve the instance inactive";
                }
            }
            var finalIssues = DecorRepairIssues(plan, true);
            if (finalIssues.Count != 0) throw new InvalidOperationException(string.Join("; ", finalIssues));
            plan.sourceStamp = DecorRepairSourceStamp(plan.context);
            plan.token = DecorRepairFingerprint(plan);
            cachedDecorRepair = plan;
            return DecorRepairReport(plan, false, null);
        }

        [CliCommand("foundry_decor_clearance_apply", "Apply only the reviewed cached clearance plan by its token. Preserve all existing instance identities, prefab links, scales, colors and sorting. Backed up and undoable; no automatic source-scene save.")]
        public static object ApplyDecorClearance([CliArg("plan", "Exact token from foundry_decor_clearance_preflight")] string plan)
        {
            var repair = cachedDecorRepair;
            if (EditorApplication.isPlayingOrWillChangePlaymode || repair == null || string.IsNullOrEmpty(plan) ||
                plan != repair.token || SceneManager.GetActiveScene() != repair.context.scene ||
                !repair.root || DecorRepairFingerprint(repair) != repair.token)
                throw new InvalidOperationException("현재 씬에서 clearance preflight를 다시 실행하고 반환된 plan 토큰을 사용하세요.");
            // Recheck actual support and gate art immediately before any scene write.
            var recheck = DecorRepairIssues(repair, true);
            if (recheck.Count != 0) throw new InvalidOperationException(string.Join("; ", recheck));
            var changed = repair.entries.Where(DecorRepairChanges).ToArray();
            if (changed.Length == 0) return DecorRepairReport(repair, true, null);
            string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeDecorClearance_" +
                DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".unity");
            if (!EditorSceneManager.SaveScene(repair.context.scene, backup, true)) throw new IOException("소품 간격 수리 전 백업 실패");
            Undo.IncrementCurrentGroup();
            int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("소품과 체크포인트 문 사이 여백 확보");
            try
            {
                foreach (var entry in changed)
                {
                    if (!entry.retain)
                    {
                        Undo.RecordObject(entry.renderer.gameObject, "빈 장착 공간이 없는 소품 보존");
                        entry.renderer.gameObject.SetActive(false);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(entry.renderer.gameObject);
                    }
                    else
                    {
                        Undo.RecordObject(entry.renderer.transform, "같은 장착면의 가까운 빈자리로 이동");
                        entry.renderer.transform.position = new Vector3(entry.proposed.position.x, entry.originalPosition.y, entry.originalPosition.z);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(entry.renderer.transform);
                    }
                }
                foreach (var entry in repair.entries)
                {
                    if (!entry.renderer || EditorJsonUtility.ToJson(entry.renderer) != entry.originalRendererJson ||
                        entry.renderer.transform.localScale != entry.originalScale || entry.renderer.transform.localRotation != entry.originalRotation)
                        throw new InvalidOperationException("소품 모양/색/표시 설정이 변경되었습니다: " + entry.path);
                    bool expectedActive = entry.visible && !entry.retain ? false : entry.activeSelf;
                    Vector3 expectedPosition = entry.visible && entry.retain
                        ? new Vector3(entry.proposed.position.x, entry.originalPosition.y, entry.originalPosition.z) : entry.originalPosition;
                    if (entry.renderer.gameObject.activeSelf != expectedActive ||
                        Vector3.Distance(entry.renderer.transform.position, expectedPosition) > .001f)
                        throw new InvalidOperationException("계획과 다른 인스턴스 상태입니다: " + entry.path);
                }
                if (DecorRepairSourceStamp(repair.context) != repair.sourceStamp)
                    throw new InvalidOperationException("수리 중 원본 지형/경로/문 상태가 변경되었습니다.");
                var actual = ReadDecorRepairPlan();
                var issues = DecorRepairIssues(actual, false);
                if (actual.entries.Count != repair.entries.Count || issues.Count != 0)
                    throw new InvalidOperationException("실제 소품 간격 검증 실패: " + string.Join("; ", issues));
                EditorSceneManager.MarkSceneDirty(repair.context.scene);
                Undo.CollapseUndoOperations(undo);
                SceneView.RepaintAll();
                cachedDecorRepair = null;
                return DecorRepairReport(repair, true, backup);
            }
            catch { Undo.RevertAllDownToGroup(undo); throw; }
        }

        [CliCommand("foundry_decor_clearance_checks", "Audit actual active video-decor opaque bounds against each other, gate art, terrain mounts and safe landings. Ignores old generated placement counts and never edits the scene.")]
        public static object DecorClearanceChecks()
        {
            var plan = ReadDecorRepairPlan();
            var issues = DecorRepairIssues(plan, false);
            return new { passed = issues.Count == 0, total = plan.entries.Count, active = plan.entries.Count(e => e.visible),
                inactive = plan.entries.Count(e => !e.visible), gates = plan.context.gates.Count,
                decorGap = DecorMutualGap, gateGap = DecorGateGap, issues };
        }

        private static DecorRepairPlan ReadDecorRepairPlan()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("컴파일이 완료된 Edit 모드에서 실행하세요.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) throw new InvalidOperationException("IronFoundry 씬에서 실행하세요.");
            var roots = scene.GetRootGameObjects();
            var stage = roots.SelectMany(r => r.GetComponentsInChildren<FoundryStageController>()).Single();
            var root = roots.Single(r => r.name == VideoDecorName);
            if (!root.activeInHierarchy || root.GetComponentsInChildren<Component>(true)
                .Any(c => !c || !(c is Transform) && !(c is SpriteRenderer)))
                throw new InvalidOperationException("영상 소품 루트는 활성 장식 전용 구조여야 합니다.");
            var route = stage.GetComponentsInChildren<FoundryCampaignRoute>().Single(r => r.sections != null && r.sections.Length == 16);
            var context = new DecorContext { scene = scene, stage = stage, route = route,
                terrain = stage.GetComponentsInChildren<Tilemap>().Where(t => t.name == "01_Steel_NoStick" || t.name == "02_Cyan_Stickable").ToArray(),
                prefabs = new Dictionary<string, GameObject>(), bounds = new Dictionary<string, Bounds>() };
            if (context.terrain.Length != 2 || stage.routeRoomStartXs.Length != 16 || stage.routeRoomBaseHeights.Length != 16)
                throw new InvalidOperationException("16구역 원본 지형과 경로를 확인하세요.");
            foreach (string prop in FoundryDecorPropAssets.PropNames)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FoundryDecorPropAssets.PrefabPath(prop));
                if (!prefab) throw new InvalidOperationException("소품 원본 누락: " + prop);
                context.prefabs.Add(prop, prefab);
                context.bounds.Add(prop, FoundryDecorPropAssets.GetOpaqueLocalBounds(prop));
            }
            context.gates = ReadDecorGateEnvelopes(context);
            context.obstacles = ReadDecorObstacleEnvelopes(context);
            var supports = stage.GetComponentsInChildren<SpriteRenderer>().Where(r => r.sprite && r.drawMode == SpriteDrawMode.Simple &&
                (r.name.StartsWith("가까운 설비 ") || r.name.StartsWith("엇갈린 중경 "))).ToArray();
            var entries = new List<DecorRepairEntry>();
            foreach (var renderer in root.GetComponentsInChildren<SpriteRenderer>(true).OrderBy(r => DecorHierarchyPath(r.transform), StringComparer.Ordinal))
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(renderer.gameObject);
                var names = context.prefabs.Where(pair => pair.Value == source).Select(pair => pair.Key).ToArray();
                if (names.Length != 1 || !renderer.sprite || renderer.sprite != context.prefabs[names[0]].GetComponent<SpriteRenderer>().sprite ||
                    renderer.flipX || renderer.flipY || renderer.drawMode != SpriteDrawMode.Simple ||
                    Quaternion.Angle(renderer.transform.rotation, Quaternion.identity) > .01f)
                    throw new InvalidOperationException("기존 단일 스프라이트 프리팹 구성을 확인하세요: " + DecorHierarchyPath(renderer.transform));
                var scale = renderer.transform.lossyScale;
                if (scale.x <= 0f || Mathf.Abs(scale.x - scale.y) > .001f)
                    throw new InvalidOperationException("소품 비율이 달라 자동 이동하지 않았습니다: " + renderer.name);
                var group = renderer.transform.parent;
                var roomRoot = group ? group.parent : null;
                if (!roomRoot || roomRoot.parent != root.transform || !roomRoot.name.StartsWith("Stage") ||
                    !int.TryParse(roomRoot.name.Substring(5), out int room) || room < 1 || room > 16)
                    throw new InvalidOperationException("Stage/group/prop 계층을 확인하세요: " + renderer.name);
                string mount = group.name.StartsWith("Roof") ? "roof" : group.name.StartsWith("Ceiling") ? "ceiling" :
                    group.name.StartsWith("Wall") ? "wall" : null;
                if (mount == null || (mount == "ceiling") != (names[0] == "HangingCables"))
                    throw new InvalidOperationException("소품 장착 유형을 확인하세요: " + renderer.name);
                Vector2 position = renderer.transform.position;
                var local = context.bounds[names[0]];
                var item = new DecorItem { room = room, prop = names[0], group = group.name, mount = mount, position = position,
                    scale = scale.x, color = renderer.color, order = renderer.sortingOrder,
                    bounds = new Bounds((Vector3)position + local.center * scale.x, local.size * scale.x) };
                if (mount == "wall")
                {
                    foreach (var backing in supports.Where(s => s.bounds.min.x <= item.bounds.center.x && s.bounds.max.x >= item.bounds.center.x &&
                            s.bounds.min.y <= item.bounds.center.y && s.bounds.max.y >= item.bounds.center.y)
                        .OrderBy(s => s.sharedMaterial == renderer.sharedMaterial ? 0 : 1).ThenByDescending(s => s.sortingOrder))
                    { item.backing = backing; if (DecorWallBacked(context, item)) break; item.backing = null; }
                }
                entries.Add(new DecorRepairEntry { renderer = renderer, original = item, proposed = CopyDecorItem(item, position.x),
                    path = DecorHierarchyPath(renderer.transform), originalRendererJson = EditorJsonUtility.ToJson(renderer),
                    originalPosition = renderer.transform.position, originalScale = renderer.transform.localScale,
                    originalRotation = renderer.transform.localRotation, activeSelf = renderer.gameObject.activeSelf,
                    visible = renderer.gameObject.activeInHierarchy && renderer.enabled && renderer.color.a > .001f,
                    reason = "Existing inactive instance is preserved", retain = true });
                context.items.Add(item);
            }
            foreach (var entry in entries.Where(e => e.visible))
                entry.initialConflicts = entries.Count(other => other != entry && other.visible &&
                    DecorBoundsConflict(entry.original.bounds, other.original.bounds, DecorMutualGap)) +
                    context.gates.Count(gate => DecorBoundsConflict(entry.original.bounds, gate.bounds, DecorGateGap)) +
                    context.obstacles.Count(obstacle => DecorObstacleConflict(entry.original.bounds, obstacle)) +
                    (DecorSupported(context, entry.original) ? 0 : 1);
            return new DecorRepairPlan { context = context, root = root, entries = entries };
        }

        // Shared by repair and future placement. Try the original position, then
        // the nearest horizontal slots; never cross a break in the mounting surface.
        private static bool TryDecorClearance(DecorContext context, DecorItem item, IList<DecorItem> accepted)
        {
            if (context.gates == null) context.gates = ReadDecorGateEnvelopes(context);
            if (context.obstacles == null) context.obstacles = ReadDecorObstacleEnvelopes(context);
            float originalX = item.position.x;
            if (DecorClearAt(context, item, accepted)) return true;
            if (item.mount == "wall") return false; // Preserve the actual selected facade.
            var range = DecorContinuousMountRange(context, item);
            float roomCenter = context.Origin(item.room).x + (item.room < 16
                ? (context.Origin(item.room + 1).x - context.Origin(item.room).x) * .5f : 100f);
            int preferred = originalX < roomCenter ? 1 : -1;
            for (int step = 1; step <= Mathf.RoundToInt(DecorRepairMaxTravel / DecorRepairStep); step++)
            foreach (int direction in new[] { preferred, -preferred })
            {
                float x = originalX + direction * step * DecorRepairStep;
                if (x < range.x - .001f || x > range.y + .001f) continue;
                var candidate = CopyDecorItem(item, x);
                if (!DecorClearAt(context, candidate, accepted)) continue;
                item.position = candidate.position;
                item.bounds = candidate.bounds;
                return true;
            }
            return false;
        }

        private static Vector2 DecorContinuousMountRange(DecorContext context, DecorItem item)
        {
            float x = item.position.x;
            float surface = item.mount == "ceiling"
                ? item.bounds.max.y - item.bounds.size.y * CablePlateInsetFraction - .03f : item.bounds.min.y;
            bool SupportedCenter(float px) => item.mount == "ceiling"
                ? context.Solid(new Vector2(px, surface + .06f)) && !context.Solid(new Vector2(px, surface - .06f))
                : context.Solid(new Vector2(px, surface - .06f)) && !context.Solid(new Vector2(px, surface + .06f));
            if (!SupportedCenter(x)) return new Vector2(x, x);
            float left = x, right = x;
            float roomLeft = context.Origin(item.room).x;
            float roomRight = item.room < 16 ? context.Origin(item.room + 1).x : float.PositiveInfinity;
            for (int step = 1; step <= Mathf.RoundToInt(DecorRepairMaxTravel / DecorRepairStep); step++)
            { float candidate = x - step * DecorRepairStep; if (candidate < roomLeft || !SupportedCenter(candidate)) break; left = candidate; }
            for (int step = 1; step <= Mathf.RoundToInt(DecorRepairMaxTravel / DecorRepairStep); step++)
            { float candidate = x + step * DecorRepairStep; if (candidate > roomRight || !SupportedCenter(candidate)) break; right = candidate; }
            return new Vector2(left, right);
        }

        private static bool DecorClearAt(DecorContext context, DecorItem item, IList<DecorItem> accepted) =>
            !context.gates.Any(gate => DecorBoundsConflict(item.bounds, gate.bounds, DecorGateGap)) &&
            !context.obstacles.Any(obstacle => DecorObstacleConflict(item.bounds, obstacle)) &&
            !accepted.Any(other => DecorBoundsConflict(item.bounds, other.bounds, DecorMutualGap)) && DecorSupported(context, item);

        private static bool DecorBoundsConflict(Bounds a, Bounds b, float gap) =>
            a.min.x < b.max.x + gap - .0001f && a.max.x > b.min.x - gap + .0001f &&
            a.min.y < b.max.y + gap - .0001f && a.max.y > b.min.y - gap + .0001f;

        private static bool DecorObstacleConflict(Bounds item, DecorObstacleEnvelope obstacle)
        {
            if (!DecorBoundsConflict(item, obstacle.bounds, DecorMutualGap)) return false;
            if (!obstacle.map) return true;
            // A campaign-wide hazard map is sparse. Its AABB is only a broad phase;
            // occupied authored cells near this one prop determine the exclusion.
            var expanded = item;
            expanded.Expand(new Vector3(DecorMutualGap * 2f, DecorMutualGap * 2f, 0f));
            int left = int.MaxValue, bottom = int.MaxValue, right = int.MinValue, top = int.MinValue;
            for (int corner = 0; corner < 4; corner++)
            {
                var cell = obstacle.map.WorldToCell(new Vector3((corner & 1) == 0 ? expanded.min.x : expanded.max.x,
                    (corner & 2) == 0 ? expanded.min.y : expanded.max.y, obstacle.map.transform.position.z));
                left = Math.Min(left, cell.x); right = Math.Max(right, cell.x);
                bottom = Math.Min(bottom, cell.y); top = Math.Max(top, cell.y);
            }
            var range = obstacle.map.cellBounds;
            left = Math.Max(left, range.xMin); right = Math.Min(right, range.xMax - 1);
            bottom = Math.Max(bottom, range.yMin); top = Math.Min(top, range.yMax - 1);
            if (right < left || top < bottom) return false;
            if ((long)(right - left + 1) * (top - bottom + 1) > 4096)
                throw new InvalidOperationException("소품 주변 위험 타일 조회 범위가 비정상적으로 큽니다: " + obstacle.path);
            for (int y = bottom; y <= top; y++) for (int x = left; x <= right; x++)
            {
                var cell = new Vector3Int(x, y, 0);
                if (!obstacle.occupiedCells.TryGetValue(cell, out bool occupied))
                { occupied = obstacle.map.HasTile(cell); obstacle.occupiedCells.Add(cell, occupied); }
                if (occupied && DecorBoundsConflict(item, DecorTileCellEnvelope(obstacle.map, x, y, x + 1, y + 1), DecorMutualGap)) return true;
            }
            return false;
        }

        private static Bounds DecorTileCellEnvelope(Tilemap map, int minX, int minY, int maxX, int maxY)
        {
            var bounds = new Bounds(map.CellToWorld(new Vector3Int(minX, minY, 0)), Vector3.zero);
            bounds.Encapsulate(map.CellToWorld(new Vector3Int(maxX, minY, 0)));
            bounds.Encapsulate(map.CellToWorld(new Vector3Int(minX, maxY, 0)));
            bounds.Encapsulate(map.CellToWorld(new Vector3Int(maxX, maxY, 0)));
            return bounds;
        }

        private static DecorItem CopyDecorItem(DecorItem source, float x)
        {
            var bounds = source.bounds;
            bounds.center += new Vector3(x - source.position.x, 0f, 0f);
            return new DecorItem { room = source.room, prop = source.prop, group = source.group, mount = source.mount,
                position = new Vector2(x, source.position.y), scale = source.scale, color = source.color,
                order = source.order, bounds = bounds, backing = source.backing };
        }

        private static int DecorRepairPriority(string prop) => prop switch
        { "UtilityCabinet" => 0, "CargoStack" => 1, "WorkLamp" => 2, "HangingCables" => 3, "RooftopVent" => 4, _ => 5 };

        private static List<DecorGateEnvelope> ReadDecorGateEnvelopes(DecorContext context)
        {
            var gates = context.stage.GetComponentsInChildren<FoundryStageGate2D>(true)
                .Where(g => g.gameObject.activeInHierarchy).OrderBy(g => DecorHierarchyPath(g.transform), StringComparer.Ordinal).ToArray();
            if (gates.Length != 22) throw new InvalidOperationException("현재 22개 체크포인트 문을 확인하세요. 찾은 문: " + gates.Length);
            var opaque = new Dictionary<Sprite, Bounds>();
            var result = new List<DecorGateEnvelope>();
            foreach (var gate in gates)
            {
                bool initialized = false;
                Bounds envelope = default;
                foreach (var renderer in new[] { gate.closedRenderer, gate.openRenderer })
                {
                    if (!renderer || !renderer.sprite || renderer.drawMode != SpriteDrawMode.Simple)
                        throw new InvalidOperationException("문 닫힘/열림 아트를 확인하세요: " + gate.name);
                    if (!opaque.TryGetValue(renderer.sprite, out var local))
                    { local = DecorOpaqueSpriteBounds(context, renderer.sprite); opaque.Add(renderer.sprite, local); }
                    for (int corner = 0; corner < 4; corner++)
                    {
                        Vector3 point = new Vector3((corner & 1) == 0 ? local.min.x : local.max.x,
                            (corner & 2) == 0 ? local.min.y : local.max.y, 0f);
                        if (renderer.flipX) point.x = -point.x;
                        if (renderer.flipY) point.y = -point.y;
                        point = renderer.transform.TransformPoint(point);
                        if (!initialized) { envelope = new Bounds(point, Vector3.zero); initialized = true; }
                        else envelope.Encapsulate(point);
                    }
                }
                result.Add(new DecorGateEnvelope { gate = gate, path = DecorHierarchyPath(gate.transform), bounds = envelope });
            }
            return result;
        }

        private static Bounds DecorOpaqueSpriteBounds(DecorContext context, Sprite sprite)
        {
            var texture = sprite.texture;
            if (!context.pixels.TryGetValue(texture, out var pixels))
            {
                string path = AssetDatabase.GetAssetPath(texture);
                var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                try
                {
                    if (!File.Exists(path) || !ImageConversion.LoadImage(decoded, File.ReadAllBytes(path)))
                        throw new InvalidOperationException("문 알파 원본을 읽을 수 없습니다: " + path);
                    pixels = new DecorPixels { data = decoded.GetPixels32(), width = decoded.width, height = decoded.height };
                    context.pixels.Add(texture, pixels);
                }
                finally { Object.DestroyImmediate(decoded); }
            }
            var rect = sprite.rect;
            float scaleX = pixels.width / (float)texture.width, scaleY = pixels.height / (float)texture.height;
            int left = pixels.width, bottom = pixels.height, right = -1, top = -1;
            for (int y = Mathf.Max(0, Mathf.CeilToInt(rect.yMin * scaleY)); y < Mathf.Min(pixels.height, Mathf.FloorToInt(rect.yMax * scaleY)); y++)
            for (int x = Mathf.Max(0, Mathf.CeilToInt(rect.xMin * scaleX)); x < Mathf.Min(pixels.width, Mathf.FloorToInt(rect.xMax * scaleX)); x++)
            {
                if (pixels.data[y * pixels.width + x].a < 200) continue;
                left = Math.Min(left, x); right = Math.Max(right, x);
                bottom = Math.Min(bottom, y); top = Math.Max(top, y);
            }
            if (right < left || top < bottom) throw new InvalidOperationException("문 아트에 불투명 영역이 없습니다: " + sprite.name);
            Vector3 min = new Vector3((left / scaleX - rect.x - sprite.pivot.x) / sprite.pixelsPerUnit,
                (bottom / scaleY - rect.y - sprite.pivot.y) / sprite.pixelsPerUnit, 0f);
            Vector3 max = new Vector3(((right + 1) / scaleX - rect.x - sprite.pivot.x) / sprite.pixelsPerUnit,
                ((top + 1) / scaleY - rect.y - sprite.pivot.y) / sprite.pixelsPerUnit, 0f);
            return new Bounds((min + max) * .5f, max - min);
        }

        private static List<DecorObstacleEnvelope> ReadDecorObstacleEnvelopes(DecorContext context)
        {
            var result = new List<DecorObstacleEnvelope>();
            var moving = context.stage.GetComponentsInChildren<FoundryStageMotion2D>(true)
                .Where(m => m.gameObject.activeInHierarchy).OrderBy(m => DecorHierarchyPath(m.transform), StringComparer.Ordinal).ToArray();
            var swept = new HashSet<Collider2D>();
            var staticMaps = new HashSet<Tilemap>();
            foreach (var motion in moving)
            {
                foreach (var collider in motion.GetComponentsInChildren<Collider2D>(true).Where(c => c.gameObject.activeInHierarchy))
                {
                    var current = DecorColliderEnvelope(collider);
                    Vector3 startOffset = (Vector3)motion.motionStart - motion.transform.position;
                    Vector3 endOffset = (Vector3)motion.motionEnd - motion.transform.position;
                    var start = new Bounds(current.center + startOffset, current.size);
                    start.Encapsulate(new Bounds(current.center + endOffset, current.size));
                    result.Add(new DecorObstacleEnvelope { owner = motion, path = DecorHierarchyPath(collider.transform), kind = "motion sweep", bounds = start });
                    swept.Add(collider);
                }
            }
            foreach (var hazard in context.stage.GetComponentsInChildren<PrototypeHazard>(true)
                .Where(h => h.gameObject.activeInHierarchy).OrderBy(h => DecorHierarchyPath(h.transform), StringComparer.Ordinal))
            foreach (var collider in hazard.GetComponentsInChildren<Collider2D>(true).Where(c => c.gameObject.activeInHierarchy))
            {
                if (swept.Contains(collider)) continue;
                var map = collider.GetComponent<Tilemap>();
                if (map && (collider is TilemapCollider2D || collider is CompositeCollider2D))
                {
                    // TilemapCollider2D and its CompositeCollider2D describe the
                    // same cells: register exactly one sparse obstacle per map.
                    if (staticMaps.Add(map))
                    {
                        var cells = map.cellBounds;
                        result.Add(new DecorObstacleEnvelope { owner = hazard, map = map,
                            path = DecorHierarchyPath(map.transform), kind = "hazard tile cells",
                            bounds = DecorTileCellEnvelope(map, cells.xMin, cells.yMin, cells.xMax, cells.yMax) });
                    }
                    swept.Add(collider);
                    continue;
                }
                result.Add(new DecorObstacleEnvelope { owner = hazard, path = DecorHierarchyPath(collider.transform), kind = "hazard", bounds = DecorColliderEnvelope(collider) });
                swept.Add(collider);
            }
            return result;
        }

        private static Bounds DecorColliderEnvelope(Collider2D collider)
        {
            // Compute authored geometry even for a currently disabled pulse collider.
            Vector2 center = collider.offset, size;
            if (collider is BoxCollider2D box) size = box.size + Vector2.one * (box.edgeRadius * 2f);
            else if (collider is CapsuleCollider2D capsule) size = capsule.size;
            else if (collider is CircleCollider2D circle) size = Vector2.one * (circle.radius * 2f);
            else if (collider is PolygonCollider2D polygon)
            {
                var points = new List<Vector2>();
                for (int path = 0; path < polygon.pathCount; path++) points.AddRange(polygon.GetPath(path));
                if (points.Count == 0) throw new InvalidOperationException("위험물 다각형이 비어 있습니다: " + collider.name);
                Bounds bounds = new Bounds(collider.transform.TransformPoint(points[0] + center), Vector3.zero);
                foreach (var point in points) bounds.Encapsulate(collider.transform.TransformPoint(point + center));
                return bounds;
            }
            else if (collider is EdgeCollider2D edge)
            {
                var points = edge.points;
                if (points.Length == 0) throw new InvalidOperationException("위험물 경계가 비어 있습니다: " + collider.name);
                Bounds bounds = new Bounds(collider.transform.TransformPoint(points[0] + center), Vector3.zero);
                foreach (var point in points) bounds.Encapsulate(collider.transform.TransformPoint(point + center));
                bounds.Expand(Vector3.Scale(Vector3.one * edge.edgeRadius * 2f, DecorAbs(collider.transform.lossyScale)));
                return bounds;
            }
            else throw new InvalidOperationException("자동 소품 배치에서 지원하지 않는 위험물 충돌 형태: " + collider.GetType().Name + "/" + collider.name);
            Bounds envelope = new Bounds(collider.transform.TransformPoint(center - size * .5f), Vector3.zero);
            for (int corner = 0; corner < 4; corner++) envelope.Encapsulate(collider.transform.TransformPoint(center + new Vector2(
                ((corner & 1) == 0 ? -.5f : .5f) * size.x, ((corner & 2) == 0 ? -.5f : .5f) * size.y)));
            return envelope;
        }

        private static Vector3 DecorAbs(Vector3 value) => new(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));

        private static List<string> DecorRepairIssues(DecorRepairPlan plan, bool proposed)
        {
            var issues = new List<string>();
            var active = plan.entries.Where(e => e.visible && (!proposed || e.retain)).ToArray();
            for (int index = 0; index < active.Length; index++)
            {
                var entry = active[index];
                var item = proposed ? entry.proposed : entry.original;
                if (!DecorSupported(plan.context, item)) issues.Add("mount: " + entry.path);
                foreach (var gate in plan.context.gates)
                    if (DecorBoundsConflict(item.bounds, gate.bounds, DecorGateGap)) issues.Add("gate: " + entry.path + " / " + gate.path);
                foreach (var obstacle in plan.context.obstacles)
                    if (DecorObstacleConflict(item.bounds, obstacle)) issues.Add(obstacle.kind + ": " + entry.path + " / " + obstacle.path);
                for (int other = index + 1; other < active.Length; other++)
                    if (DecorBoundsConflict(item.bounds, (proposed ? active[other].proposed : active[other].original).bounds, DecorMutualGap))
                        issues.Add("decor: " + entry.path + " / " + active[other].path);
            }
            return issues;
        }

        private static bool DecorRepairChanges(DecorRepairEntry entry) => entry.visible &&
            (!entry.retain || Mathf.Abs(entry.proposed.position.x - entry.original.position.x) > .001f);

        private static object DecorRepairReport(DecorRepairPlan plan, bool applied, string backup) => new
        {
            applied, saved = false, backup, plan = plan.token, totalInstances = plan.entries.Count,
            beforeActive = plan.entries.Count(e => e.visible), afterActive = plan.entries.Count(e => e.visible && e.retain),
            moved = plan.entries.Count(e => e.visible && e.retain && DecorRepairChanges(e)),
            deactivated = plan.entries.Count(e => e.visible && !e.retain),
            retainedInactive = plan.entries.Count(e => !e.visible), beforeIssues = plan.beforeIssues,
            afterIssues = DecorRepairIssues(plan, true), decorGap = DecorMutualGap, gateGap = DecorGateGap,
            searchStep = DecorRepairStep, maximumHorizontalTravel = DecorRepairMaxTravel,
            gateEnvelopes = plan.context.gates.Select(g => new { g.path, bounds = DecorBoundsReport(g.bounds) }).ToArray(),
            machineryEnvelopes = plan.context.obstacles.Select(o => new { o.path, o.kind,
                sparseCellQueries = o.map != null, bounds = DecorBoundsReport(o.bounds) }).ToArray(),
            changes = plan.entries.Where(DecorRepairChanges).Select(e => new { e.path, instanceId = e.renderer.GetInstanceID(),
                e.original.room, e.original.group, e.original.prop, e.original.mount, action = e.retain ? "move" : "deactivate",
                before = new { x = e.original.position.x, y = e.original.position.y },
                after = new { x = e.retain ? e.proposed.position.x : e.original.position.x, y = e.original.position.y },
                beforeBounds = DecorBoundsReport(e.original.bounds), afterBounds = DecorBoundsReport(e.retain ? e.proposed.bounds : e.original.bounds),
                e.reason }).ToArray()
        };

        private static object DecorBoundsReport(Bounds bounds) => new
        { minX = bounds.min.x, minY = bounds.min.y, maxX = bounds.max.x, maxY = bounds.max.y };

        private static string DecorRepairFingerprint(DecorRepairPlan plan)
        {
            var text = new StringBuilder(DecorRepairSourceStamp(plan.context));
            if (!plan.root || plan.root.GetComponentsInChildren<SpriteRenderer>(true).Length != plan.entries.Count) return "changed";
            foreach (var entry in plan.entries)
            {
                if (!entry.renderer) return "changed";
                text.Append(entry.renderer.GetInstanceID()).Append(':').Append(DecorHierarchyPath(entry.renderer.transform))
                    .Append(':').Append(EditorJsonUtility.ToJson(entry.renderer.transform))
                    .Append(':').Append(EditorJsonUtility.ToJson(entry.renderer))
                    .Append(':').Append(entry.renderer.gameObject.activeInHierarchy).Append(':').Append(entry.renderer.gameObject.activeSelf);
                var matrix = entry.renderer.transform.localToWorldMatrix;
                for (int i = 0; i < 16; i++) text.Append(':').Append(matrix[i].ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            }
            using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()))).Replace("-", "").ToLowerInvariant();
        }

        private static string DecorRepairSourceStamp(DecorContext context)
        {
            var text = new StringBuilder(context.scene.path).Append(':').Append(EditorJsonUtility.ToJson(context.route));
            if (context.stage.playerStart)
                text.Append(':').Append(EditorJsonUtility.ToJson(context.stage.playerStart));
            foreach (var map in context.terrain)
            {
                text.Append(':').Append(map.GetInstanceID()).Append(':').Append(EditorUtility.GetDirtyCount(map))
                    .Append(':').Append(map.cellBounds).Append(':').Append(EditorJsonUtility.ToJson(map.transform));
                foreach (var component in map.GetComponents<Component>())
                    if (component is Collider2D || component is Rigidbody2D || component is MonoBehaviour)
                        text.Append(':').Append(EditorJsonUtility.ToJson(component));
            }
            foreach (var gate in context.gates)
            {
                if (!gate.gate) return "gate missing";
                text.Append(':').Append(EditorJsonUtility.ToJson(gate.gate)).Append(':').Append(EditorJsonUtility.ToJson(gate.gate.transform));
                foreach (var renderer in new[] { gate.gate.closedRenderer, gate.gate.openRenderer })
                    text.Append(':').Append(EditorJsonUtility.ToJson(renderer)).Append(':').Append(EditorJsonUtility.ToJson(renderer.transform))
                        .Append(':').Append(renderer.transform.localToWorldMatrix.ToString());
            }
            foreach (var obstacle in context.obstacles)
            {
                if (!obstacle.owner) return "machinery missing";
                text.Append(':').Append(EditorJsonUtility.ToJson(obstacle.owner)).Append(':').Append(EditorJsonUtility.ToJson(obstacle.owner.transform));
                if (obstacle.map)
                    text.Append(':').Append(obstacle.map.GetInstanceID()).Append(':').Append(EditorUtility.GetDirtyCount(obstacle.map))
                        .Append(':').Append(obstacle.map.cellBounds).Append(':').Append(EditorJsonUtility.ToJson(obstacle.map.transform))
                        .Append(':').Append(obstacle.map.transform.localToWorldMatrix.ToString());
                foreach (var collider in obstacle.owner.GetComponentsInChildren<Collider2D>(true))
                    text.Append(':').Append(EditorJsonUtility.ToJson(collider)).Append(':').Append(collider.transform.localToWorldMatrix.ToString());
            }
            foreach (var backing in context.items.Where(i => i.backing).Select(i => i.backing).Distinct())
                text.Append(':').Append(EditorJsonUtility.ToJson(backing)).Append(':').Append(backing.transform.localToWorldMatrix.ToString());
            foreach (string path in FoundryDecorPropAssets.PropNames.Select(FoundryDecorPropAssets.SpritePath)
                .Concat(context.gates.SelectMany(g => new[] { g.gate.closedRenderer.sprite, g.gate.openRenderer.sprite })
                    .Select(s => AssetDatabase.GetAssetPath(s.texture)))
                .Concat(context.items.Where(i => i.backing).Select(i => AssetDatabase.GetAssetPath(i.backing.sprite.texture))).Distinct())
                text.Append(':').Append(path).Append(':').Append(File.GetLastWriteTimeUtc(path).Ticks).Append(':').Append(new FileInfo(path).Length);
            return text.ToString();
        }

        private static string DecorHierarchyPath(Transform transform)
        {
            string path = transform.name;
            while (transform.parent) { transform = transform.parent; path = transform.name + "/" + path; }
            return path;
        }
    }
}
