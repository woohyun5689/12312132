using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        private const string VideoDecorName = "FoundryVideoDecor";
        // The source plate spans rows186..399. Seat row380 at the ceiling,
        // plus a small world-space overlap, so both bolt rows219/362 are solid.
        private const float CablePlateInsetFraction = 194f / 393f;
        private const int CableMountedOrder = 2;
        private sealed class DecorItem
        {
            public int room, order;
            public string prop, group, mount;
            public Vector2 position;
            public float scale;
            public Color color;
            public Bounds bounds;
            public SpriteRenderer backing;
        }
        private sealed class DecorContext
        {
            public Scene scene;
            public FoundryStageController stage;
            public FoundryCampaignRoute route;
            public Tilemap[] terrain;
            public Dictionary<string, GameObject> prefabs;
            public Dictionary<string, Bounds> bounds;
            public List<DecorGateEnvelope> gates;
            public List<DecorObstacleEnvelope> obstacles;
            public List<DecorItem> items = new List<DecorItem>();
            public Dictionary<Texture2D, DecorPixels> pixels = new Dictionary<Texture2D, DecorPixels>();
            public Vector2 Origin(int room) => new Vector2(stage.routeRoomStartXs[room - 1], stage.routeRoomBaseHeights[room - 1]);
            public bool Solid(Vector2 point) => terrain.Any(map => map.HasTile(map.WorldToCell(point)));
        }
        private sealed class DecorPixels { public Color32[] data; public int width, height; }

        [CliCommand("foundry_video_decor_preflight", "Plan reference-video-inspired clusters across sixteen rooms; check real roof, ceiling and backdrop mounting before scene edits.")]
        public static object VideoDecorPreflight()
        {
            var context = ReadVideoDecor();
            return DecorReport(context, false);
        }

        [MenuItem("Tools/자기창/배경 소품/영상처럼 16구역에 배치")]
        private static void VideoDecorMenu() => Debug.Log(ApplyVideoDecor());

        [CliCommand("foundry_apply_video_decor", "Back up and replace only the video-decoration root, preserving the previous sample inactive. Group machinery, cargo, wall fittings and corner cables along all sixteen rooms. No terrain or gameplay edits; no automatic source-scene save.")]
        public static object ApplyVideoDecor()
        {
            var context = ReadVideoDecor();
            var failures = DecorPlanIssues(context);
            if (failures.Count > 0) throw new InvalidOperationException(string.Join("; ", failures));
            var roots = context.scene.GetRootGameObjects();
            var previous = roots.SingleOrDefault(root => root.name == VideoDecorName);
            var sample = roots.SingleOrDefault(root => root.name == "FoundryDecorProps");
            string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeVideoDecor_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".unity");
            if (!EditorSceneManager.SaveScene(context.scene, backup, true)) throw new IOException("소품 배치 전 백업 실패");
            Undo.IncrementCurrentGroup();
            int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("영상 참고 · 산업 설비 묶음 배치");
            try
            {
                if (previous) Undo.DestroyObjectImmediate(previous);
                if (sample) { Undo.RecordObject(sample, "이전 예시 배치 보존"); sample.SetActive(false); }
                var root = new GameObject(VideoDecorName);
                SceneManager.MoveGameObjectToScene(root, context.scene);
                Undo.RegisterCreatedObjectUndo(root, "영상 소품 배치");
                foreach (var room in context.items.GroupBy(item => item.room))
                {
                    var roomRoot = DecorGroup(root.transform, "Stage" + room.Key.ToString("00"));
                    foreach (var cluster in room.GroupBy(item => item.group))
                    {
                        var group = DecorGroup(roomRoot, cluster.Key);
                        int index = 0;
                        foreach (var item in cluster)
                        {
                            var instance = (GameObject)PrefabUtility.InstantiatePrefab(context.prefabs[item.prop], group);
                            Undo.RegisterCreatedObjectUndo(instance, "설비 배치");
                            instance.name = (++index).ToString("00") + "_" + item.prop;
                            instance.transform.position = item.position;
                            instance.transform.localScale = Vector3.one * item.scale;
                            var renderer = instance.GetComponent<SpriteRenderer>();
                            renderer.sortingOrder = item.order;
                            renderer.color = item.color;
                            if (item.backing) renderer.sharedMaterial = item.backing.sharedMaterial;
                            PrefabUtility.RecordPrefabInstancePropertyModifications(instance);
                            PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
                            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                        }
                    }
                }
                var audit = DecorInstanceIssues(context);
                if (audit.Count != 0) throw new InvalidOperationException(string.Join("; ", audit));
                EditorSceneManager.MarkSceneDirty(context.scene);
                Undo.CollapseUndoOperations(undo);
                Selection.activeGameObject = root;
                SceneView.RepaintAll();
                return new { applied = true, count = context.items.Count, rooms = 16, backup, saved = false, status = DecorReport(context, true) };
            }
            catch { Undo.RevertAllDownToGroup(undo); throw; }
        }

        [CliCommand("foundry_video_decor_checks", "Audit actual preserved video-decor instances for prefab identity, support, absence of gameplay components and clearance from other props, gate art and machinery.")]
        public static object VideoDecorChecks() => DecorClearanceChecks();

        [CliCommand("foundry_fix_cable_mounts", "Seat only existing hanging-cable plates into their ceilings and draw bolts above the steel skin; preserves all other decoration and gameplay objects. Backed up and undoable, no source-scene save.")]
        public static object FixCableMounts()
        {
            var context = ReadVideoDecor();
            var root = context.scene.GetRootGameObjects().Single(r => r.name == VideoDecorName);
            var planned = context.items.Where(i => i.mount == "ceiling").ToArray();
            var sprite = context.prefabs["HangingCables"].GetComponent<SpriteRenderer>().sprite;
            var actual = root.GetComponentsInChildren<SpriteRenderer>(true).Where(r => r.sprite == sprite).ToArray();
            if (actual.Length != planned.Length) throw new InvalidOperationException("기존 전선 수와 배치 계획이 다릅니다. 다른 소품은 수정하지 않았습니다.");
            var pairs = new List<(SpriteRenderer renderer, DecorItem item)>();
            foreach (var renderer in actual)
            {
                var matches = planned.Where(i => renderer.transform.parent.name == i.group &&
                    renderer.transform.parent.parent.name == "Stage" + i.room.ToString("00") &&
                    Mathf.Abs(renderer.transform.position.x - i.position.x) < .01f).ToArray();
                if (matches.Length != 1 || !DecorSupported(context, matches[0]))
                    throw new InvalidOperationException("전선 양쪽 고정 위치를 확인하세요: " + renderer.name);
                pairs.Add((renderer, matches[0]));
            }
            string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeCableMountFix_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".unity");
            if (!EditorSceneManager.SaveScene(context.scene, backup, true)) throw new IOException("전선 고정 전 백업 실패");
            Undo.IncrementCurrentGroup(); int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("전선 양쪽 고정판을 천장에 체결");
            try
            {
                foreach (var pair in pairs)
                {
                    Undo.RecordObject(pair.renderer.transform, "전선 고정판 위치");
                    Undo.RecordObject(pair.renderer, "전선 고정판 표시 순서");
                    var position = pair.renderer.transform.position;
                    position.y = pair.item.position.y;
                    pair.renderer.transform.position = position;
                    pair.renderer.sortingOrder = CableMountedOrder;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(pair.renderer.transform);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(pair.renderer);
                }
                var issues = DecorInstanceIssues(context);
                if (issues.Count > 0) throw new InvalidOperationException(string.Join("; ", issues));
                Undo.CollapseUndoOperations(undo);
                EditorSceneManager.MarkSceneDirty(context.scene);
                SceneView.RepaintAll();
                return new { fixedCables = pairs.Count, verifiedBolts = pairs.Count * 4, backup, saved = false, issues };
            }
            catch { Undo.RevertAllDownToGroup(undo); throw; }
        }

        private static Transform DecorGroup(Transform parent, string name)
        {
            var group = new GameObject(name);
            SceneManager.MoveGameObjectToScene(group, parent.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(group, "소품 묶음");
            Undo.SetTransformParent(group.transform, parent, "소품 묶음");
            return group.transform;
        }

        private static DecorContext ReadVideoDecor()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈춘 뒤 실행하세요.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) throw new InvalidOperationException("IronFoundry 씬에서 실행하세요.");
            var stage = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<FoundryStageController>()).Single();
            var route = stage.GetComponentsInChildren<FoundryCampaignRoute>().Single(r => r.sections != null && r.sections.Length == 16);
            var context = new DecorContext { scene = scene, stage = stage, route = route,
                terrain = stage.GetComponentsInChildren<Tilemap>().Where(t => t.name == "01_Steel_NoStick" || t.name == "02_Cyan_Stickable").ToArray(),
                prefabs = new Dictionary<string, GameObject>(), bounds = new Dictionary<string, Bounds>() };
            if (context.terrain.Length != 2 || stage.routeRoomStartXs.Length != 16) throw new InvalidOperationException("현재 16구역 지형을 확인하세요.");
            foreach (string name in FoundryDecorPropAssets.PropNames)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FoundryDecorPropAssets.PrefabPath(name));
                if (!prefab) throw new InvalidOperationException("누락된 프리팹: " + name);
                context.prefabs.Add(name, prefab);
                context.bounds.Add(name, FoundryDecorPropAssets.GetOpaqueLocalBounds(name));
            }
            context.gates = ReadDecorGateEnvelopes(context);
            context.obstacles = ReadDecorObstacleEnvelopes(context);
            var definitions = CreateEarlySpatialRooms().Concat(CreateLateSpatialRooms()).ToArray();
            for (int i = 0; i < definitions.Length; i++) PlanDecorRoom(context, definitions[i], i + 1);
            PlanBackdropFittings(context);
            return context;
        }

        private static void PlanDecorRoom(DecorContext context, SpatialRoom definition, int room)
        {
            var origin = context.Origin(room);
            var section = context.route.sections.Single(s => s.roomNumber == room);
            // Use current saved landings, then probe painted tiles to find the
            // actual uninterrupted roof. Adjacent same-height masses merge here.
            var roofs = new List<Rect>();
            foreach (var landing in section.safeLandings)
            {
                float y = Mathf.Round(landing.y - .05f);
                if (!context.Solid(new Vector2(landing.x, y - .15f))) continue;
                float left = Mathf.Floor(landing.x), right = left + 1;
                while (left > origin.x && context.Solid(new Vector2(left - .15f, y - .15f)) && !context.Solid(new Vector2(left - .15f, y + .15f))) left--;
                while (right < origin.x + definition.width && context.Solid(new Vector2(right + .15f, y - .15f)) && !context.Solid(new Vector2(right + .15f, y + .15f))) right++;
                if (!roofs.Any(r => Mathf.Abs(r.y - y) < .1f && Mathf.Abs(r.x - left) < .1f)) roofs.Add(new Rect(left, y, right - left, 0));
            }
            int roofIndex = 0;
            foreach (var roof in roofs)
            {
                int variant = (room + roofIndex * 2) % 4;
                string group = "Roof" + (++roofIndex).ToString("00") + (variant % 2 == 0 ? "_Maintenance" : "_Cargo");
                var intervals = new List<Vector2> { new Vector2(roof.xMin + .85f, roof.xMax - .85f) };
                foreach (var landing in section.safeLandings.Where(p => Mathf.Abs(p.y - roof.y - .05f) < .2f))
                {
                    var trimmed = new List<Vector2>();
                    foreach (var span in intervals)
                    {
                        if (landing.x + 2.1f <= span.x || landing.x - 2.1f >= span.y) trimmed.Add(span);
                        else
                        {
                            if (landing.x - 2.1f > span.x) trimmed.Add(new Vector2(span.x, landing.x - 2.1f));
                            if (landing.x + 2.1f < span.y) trimmed.Add(new Vector2(landing.x + 2.1f, span.y));
                        }
                    }
                    intervals = trimmed;
                }
                var usable = intervals.OrderByDescending(p => p.y - p.x).ToArray();
                if (usable.Length == 0 || usable[0].y - usable[0].x < 1.6f) continue;
                Vector2 space = usable[0];
                float width = Mathf.Min(5.7f, space.y - space.x);
                // Author a small cluster on one side. The shared clearance pass
                // separates supported pieces and omits those without a free slot.
                float x = (variant < 2 ? space.y - width : space.x) + width * .5f;
                float scale = Mathf.Min(1f, width / 5.7f);
                string large = variant % 2 == 0 ? "UtilityCabinet" : "CargoStack";
                AddDecor(context, room, group, "roof", large, new Vector2(x + .5f * scale, roof.y), scale, -44, .80f);
                if (variant % 2 == 0 && width > 4.4f)
                    AddDecor(context, room, group, "roof", "ValvePipes", new Vector2(x + .7f * scale, roof.y), 1.05f * scale, -46, .69f);
                if (width > 3f)
                    AddDecor(context, room, group, "roof", variant == 3 ? "CargoStack" : "RooftopVent", new Vector2(x - 1.15f * scale, roof.y), .90f * scale, -42, .86f);
                if (width > 4.4f && (room + roofIndex) % 3 != 0)
                    AddDecor(context, room, group, "roof", "WorkLamp", new Vector2(x + 1.85f * scale, roof.y), .94f * scale, -46, .88f);
                if (roof.width > 15f && usable.Length > 1 && usable[1].y - usable[1].x > 1.65f)
                {
                    var other = usable[1];
                    if (Mathf.Abs((other.x + other.y) * .5f - x) > 7f)
                        AddDecor(context, room, "Roof" + roofIndex.ToString("00") + "_SmallCargo", "roof", "CargoStack", new Vector2((other.x + other.y) * .5f, roof.y), .62f, -43, .72f);
                }
            }
            // Cable loops occupy selected ceiling ends. Unequal short spans and
            // long bare gaps follow 01:04 / 03:25 in the reference recording.
            int ceilingIndex = 0;
            foreach (var mass in definition.masses.Where(m => m.yMin >= 18 || room == 6 && m.yMin == -24))
            {
                if (ceilingIndex >= 4 || mass.width < 12f) continue;
                Vector2 world = mass.position + origin;
                float scale = .62f + ((room + ceilingIndex) % 3) * .13f;
                float w = context.bounds["HangingCables"].size.x * scale;
                float x = ((room + ceilingIndex) % 2 == 0) ? world.x + w * .5f + .8f : world.x + mass.width - w * .5f - .8f;
                if (TryDecor(context, room, "Ceiling" + (++ceilingIndex).ToString("00") + "_CableLoops", "ceiling", "HangingCables", new Vector2(x, world.y), scale, -47, .67f)
                    && mass.width > 24f && ceilingIndex % 2 == 1)
                {
                    float secondX = x + (x < world.x + mass.width * .5f ? 1 : -1) * (w * .5f + 2.1f);
                    TryDecor(context, room, "Ceiling" + ceilingIndex.ToString("00") + "_CableLoops", "ceiling", "HangingCables", new Vector2(secondX, world.y), .44f, -48, .59f);
                }
            }
        }

        private static void PlanBackdropFittings(DecorContext context)
        {
            // Fit opaque regions of the actual stationary city artwork. Read
            // original alpha to avoid mounting a vent across a skyline's gap.
            var supports = context.stage.GetComponentsInChildren<SpriteRenderer>()
                .Where(r => (r.name.StartsWith("가까운 설비 ") || r.name.StartsWith("엇갈린 중경 ")) && r.sprite && r.drawMode == SpriteDrawMode.Simple)
                .OrderBy(r => r.bounds.center.x).ThenBy(r => r.bounds.min.y).ToArray();
            foreach (var section in context.route.sections)
            {
                var centers = new List<Vector2>();
                foreach (var landing in section.safeLandings)
                {
                    bool mounted = false;
                    foreach (var support in supports.Where(s => Mathf.Abs(s.bounds.center.x - landing.x) < 20f && s.bounds.max.y > landing.y + 7f)
                        .OrderByDescending(s => s.sortingOrder))
                    {
                        var candidates = new List<Vector2>();
                        for (float x = support.bounds.min.x + 1.2f; x < support.bounds.max.x - 1.2f; x += 1.2f)
                        for (float y = Mathf.Max(support.bounds.min.y + .3f, landing.y + 3.2f); y < Mathf.Min(support.bounds.max.y - 4f, landing.y + 12f); y += 1.6f)
                            candidates.Add(new Vector2(x, y));
                        foreach (var point in candidates.OrderBy(p => Mathf.Abs(Mathf.Abs(p.x - landing.x) - 7f) + Mathf.Abs(p.y - landing.y - 4.8f)))
                        {
                            if (centers.Any(p => Vector2.Distance(p, point) < 13f)) continue;
                            string group = "Wall" + (centers.Count + 1).ToString("00") + "_Ventilation";
                            if (!TryDecor(context, section.roomNumber, group, "wall", "RooftopVent", point, .62f, support.sortingOrder + 1, .64f, support)) continue;
                            centers.Add(point); mounted = true; break;
                        }
                        if (mounted) break;
                    }
                    if (centers.Count >= 3) break;
                }
            }
        }

        private static void AddDecor(DecorContext context, int room, string group, string mount, string prop, Vector2 position, float scale, int order, float tint)
        {
            TryDecor(context, room, group, mount, prop, position, scale, order, tint);
        }

        private static bool TryDecor(DecorContext context, int room, string group, string mount, string prop, Vector2 position, float scale, int order, float tint, SpriteRenderer backing = null)
        {
            var local = context.bounds[prop];
            if (mount == "ceiling")
            {
                position.y += local.size.y * scale * CablePlateInsetFraction + .03f;
                order = CableMountedOrder;
            }
            var item = new DecorItem { room = room, group = group, mount = mount, prop = prop, position = position, scale = scale, order = order, backing = backing,
                color = new Color(tint * .94f, tint * .98f, tint, 1),
                bounds = new Bounds((Vector3)position + local.center * scale, local.size * scale) };
            if (!DecorSupported(context, item)) return false;
            if (!TryDecorClearance(context, item, context.items)) return false;
            context.items.Add(item);
            return true;
        }

        private static bool DecorSupported(DecorContext context, DecorItem item)
        {
            var b = item.bounds;
            if (item.mount == "ceiling") return CableBoltsSupported(context, item);
            // Verify no opaque equipment occupies terrain. A thin contact strip
            // is ignored because the mount intentionally meets the rim.
            for (float x = b.min.x + .08f; x < b.max.x; x += .35f)
            for (float y = b.min.y + .12f; y < b.max.y - .12f; y += .4f)
                if (context.Solid(new Vector2(x, y))) return false;
            if (item.mount == "wall") return DecorWallBacked(context, item);
            float supportY = item.mount == "ceiling" ? b.max.y + .12f : b.min.y - .12f;
            for (float x = b.min.x + .06f; x < b.max.x; x += .25f)
                if (!context.Solid(new Vector2(x, supportY))) return false;
            if (item.mount == "roof")
            {
                var section = context.route.sections.Single(s => s.roomNumber == item.room);
                if (section.safeLandings.Any(p => Mathf.Abs(p.y - b.min.y - .05f) < .2f && p.x + 1.9f > b.min.x && p.x - 1.9f < b.max.x)) return false;
                // The first player spawn precedes the relocated checkpoint and
                // is no longer a safeLandings entry. Keep its standing space clear.
                if (context.stage.playerStart)
                {
                    var spawn = context.stage.playerStart.position;
                    if (Mathf.Abs(spawn.y - b.min.y - .05f) < .2f &&
                        spawn.x + 1.2f > b.min.x && spawn.x - 1.2f < b.max.x) return false;
                }
            }
            return true;
        }

        private static bool CableBoltsSupported(DecorContext context, DecorItem item)
        {
            var b = item.bounds;
            float ceilingY = b.max.y - b.size.y * CablePlateInsetFraction - .03f;
            // Independently test actual bolt locations, not the sprite's top.
            // Pixel coordinates come from the current 2048x768 source artwork.
            foreach (float xFraction in new[] { 36f / 1942f, 1906f / 1942f })
            foreach (float rowFraction in new[] { 33f / 393f, 176f / 393f })
            {
                float x = b.min.x + b.size.x * xFraction;
                float y = b.max.y - b.size.y * rowFraction;
                foreach (float dx in new[] { -.025f, 0f, .025f })
                foreach (float dy in new[] { -.025f, 0f, .025f })
                    if (!context.Solid(new Vector2(x + dx, y + dy))) return false;
                if (!context.Solid(new Vector2(x, ceilingY + .06f)) || context.Solid(new Vector2(x, ceilingY - .06f))) return false;
            }
            // The mounting plates overlap steel intentionally; the hanging
            // portion must remain in open air below that same ceiling.
            for (float x = b.min.x + .08f; x < b.max.x; x += .3f)
            for (float y = b.min.y + .05f; y < ceilingY - .06f; y += .2f)
                if (context.Solid(new Vector2(x, y))) return false;
            return true;
        }

        private static bool DecorWallBacked(DecorContext context, DecorItem item)
        {
            var renderer = item.backing;
            if (!renderer || !renderer.sprite) return false;
            var b = item.bounds; var wall = renderer.bounds;
            if (b.min.x < wall.min.x + .1f || b.max.x > wall.max.x - .1f || b.min.y < wall.min.y + .1f || b.max.y > wall.max.y - .1f) return false;
            var sprite = renderer.sprite; var texture = sprite.texture;
            if (!context.pixels.TryGetValue(texture, out var pixels))
            {
                string path = AssetDatabase.GetAssetPath(texture);
                var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                try
                {
                    if (!File.Exists(path) || !ImageConversion.LoadImage(decoded, File.ReadAllBytes(path))) return false;
                    pixels = new DecorPixels { data = decoded.GetPixels32(), width = decoded.width, height = decoded.height };
                    context.pixels.Add(texture, pixels);
                }
                finally { Object.DestroyImmediate(decoded); }
            }
            int covered = 0, count = 0;
            for (int x = 0; x <= 5; x++) for (int y = 0; y <= 8; y++)
            {
                var world = new Vector3(Mathf.Lerp(b.min.x, b.max.x, x / 5f), Mathf.Lerp(b.min.y, b.max.y, y / 8f), renderer.transform.position.z);
                var local = renderer.transform.InverseTransformPoint(world);
                if (renderer.flipX) local.x = -local.x;
                if (renderer.flipY) local.y = -local.y;
                int px = Mathf.FloorToInt((sprite.rect.x + sprite.pivot.x + local.x * sprite.pixelsPerUnit) / texture.width * pixels.width);
                int py = Mathf.FloorToInt((sprite.rect.y + sprite.pivot.y + local.y * sprite.pixelsPerUnit) / texture.height * pixels.height);
                count++;
                if (px >= 0 && py >= 0 && px < pixels.width && py < pixels.height && pixels.data[py * pixels.width + px].a >= 200) covered++;
            }
            return covered >= count * .92f;
        }

        private static List<string> DecorPlanIssues(DecorContext context)
        {
            var issues = new List<string>();
            for (int room = 1; room <= 16; room++)
                if (context.items.Count(i => i.room == room && i.mount == "roof") < 2) issues.Add(room + ": 지붕 배치 부족");
            foreach (var item in context.items)
                if (!DecorSupported(context, item)) issues.Add(item.room + "/" + item.group + ": 장착면 확인 필요");
            foreach (var prefab in context.prefabs.Values)
                if (prefab.GetComponentsInChildren<Component>(true).Any(c => !c || !(c is Transform) && !(c is SpriteRenderer))) issues.Add("장식 전용 프리팹 필요: " + prefab.name);
            return issues;
        }

        private static List<string> DecorInstanceIssues(DecorContext context)
        {
            var issues = new List<string>();
            var root = context.scene.GetRootGameObjects().SingleOrDefault(r => r.name == VideoDecorName);
            if (!root || !root.activeSelf) { issues.Add("영상 소품 루트 누락"); return issues; }
            var renderers = root.GetComponentsInChildren<SpriteRenderer>(true);
            if (renderers.Length != context.items.Count) issues.Add("소품 수 불일치");
            if (root.GetComponentsInChildren<Component>(true).Any(c => !c || !(c is Transform) && !(c is SpriteRenderer))) issues.Add("소품 루트에는 장식 컴포넌트만 허용됩니다.");
            foreach (var item in context.items)
            {
                var candidates = renderers.Where(r => r.transform.parent.name == item.group && r.transform.parent.parent.name == "Stage" + item.room.ToString("00") &&
                    Vector2.Distance(r.transform.position, item.position) < .01f && PrefabUtility.GetCorrespondingObjectFromSource(r.gameObject) == context.prefabs[item.prop]).ToArray();
                if (candidates.Length != 1 || candidates[0].sortingOrder != item.order || candidates[0].color != item.color ||
                    Vector3.Distance(candidates[0].transform.lossyScale, Vector3.one * item.scale) > .001f)
                    issues.Add(item.room + "/" + item.group + "/" + item.prop + ": 인스턴스 불일치");
            }
            return issues;
        }

        private static object DecorReport(DecorContext context, bool inspect)
        {
            var issues = DecorPlanIssues(context);
            if (inspect) issues.AddRange(DecorInstanceIssues(context));
            return new { passed = issues.Count == 0, count = context.items.Count, issues,
                rooms = context.items.GroupBy(i => i.room).Select(g => new { room = g.Key, total = g.Count(), roof = g.Count(i => i.mount == "roof"), wall = g.Count(i => i.mount == "wall"), cables = g.Count(i => i.mount == "ceiling") }).ToArray(),
                placements = context.items.Select(i => new { i.room, i.group, i.prop, i.mount, x = i.position.x, y = i.position.y, i.scale, i.order }).ToArray() };
        }
    }
}
