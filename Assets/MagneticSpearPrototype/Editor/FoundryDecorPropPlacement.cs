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

namespace MagneticSpearPrototype.Editor
{
    /// <summary>
    /// Optional, hand-curated scenery on three existing entry roofs. Explicit
    /// commands only: no scene-load callback, runtime component or terrain edits.
    /// </summary>
    public static class FoundryDecorPropPlacement
    {
        private const string ScenePath = "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity";
        private const string RootName = "FoundryDecorProps";
        private const string UndoName = "산업 지구 배경 소품 배치";
        private static readonly int[] Rooms = { 1, 8, 16 };

        private sealed class Placement
        {
            public int room;
            public string prop;
            public Vector2 local;
            public bool ceiling;
            public string Name => room.ToString("00") + "_" + prop;
        }

        // These offsets follow the saved spatial-layout entry masses, not old
        // inactive background transforms. Their roots are world-space room origins.
        // First roof: x=0..16, y=4. Later entry roofs: x=0..20, y=4.
        // Ceiling underside: y=20. Keep the landing at x=4 and the roof edge clear.
        private static readonly Placement[] Placements =
        {
            Floor(1, "WorkLamp", 1.6f), Floor(1, "UtilityCabinet", 8.5f),
            Floor(1, "RooftopVent", 13f), Ceiling(1, 9.5f),
            Floor(8, "WorkLamp", 1.6f), Floor(8, "ValvePipes", 9f),
            Floor(8, "CargoStack", 13f), Floor(8, "RooftopVent", 17f), Ceiling(8, 12f),
            Floor(16, "WorkLamp", 1.6f), Floor(16, "UtilityCabinet", 9f),
            Floor(16, "ValvePipes", 13f), Floor(16, "CargoStack", 17f), Ceiling(16, 12f)
        };

        private static Placement Floor(int room, string name, float x) =>
            new Placement { room = room, prop = name, local = new Vector2(x, 4f) };
        private static Placement Ceiling(int room, float x) =>
            new Placement { room = room, prop = "HangingCables", local = new Vector2(x, 20f), ceiling = true };

        private sealed class Context
        {
            public Scene scene;
            public FoundryStageController stage;
            public FoundryCampaignRoute route;
            public Tilemap[] terrain;
            public Dictionary<string, GameObject> prefabs;
            public Dictionary<string, Bounds> bounds;
            public Vector2 Origin(int room) => new Vector2(stage.routeRoomStartXs[room - 1], stage.routeRoomBaseHeights[room - 1]);
        }

        [MenuItem("Tools/자기창/배경 소품/01·08·16구역 배치 사전 확인")]
        private static void PreflightMenu() => Debug.Log(Preflight());

        [CliCommand("foundry_decor_props_preflight", "Read-only check of 14 curated prop positions on the existing room 01, 08 and 16 entry roofs, including full opaque-footprint support and prefab safety.")]
        public static object Preflight()
        {
            var context = ReadContext();
            var failures = ValidatePlan(context);
            return new { ready = failures.Count == 0, count = Placements.Length, sceneEdited = false,
                existingRoots = FindRoots(context.scene).Length,
                failures = failures.ToArray(), placements = DescribePlan(context) };
        }

        [MenuItem("Tools/자기창/배경 소품/01·08·16구역에 예시 배치")]
        private static void ApplyMenu() => Debug.Log(Apply());

        [CliCommand("foundry_apply_decor_props", "Back up the current IronFoundry scene and add 14 curated scenery-only prefab instances under a new FoundryDecorProps root. Undoable, idempotent, no source-scene save or unrelated asset save.")]
        public static object Apply()
        {
            var context = ReadContext();
            var existing = FindRoots(context.scene);
            if (existing.Length != 0)
                return new { applied = false, reason = "FoundryDecorProps가 이미 있습니다. 기존 오브젝트는 유지하며 중복 배치하지 않습니다.", status = Inspect(context) };
            var failures = ValidatePlan(context);
            if (failures.Count != 0)
                throw new InvalidOperationException("배치 사전 확인 실패: " + string.Join("; ", failures));

            string backup = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeDecorProps_" +
                DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".unity");
            if (!EditorSceneManager.SaveScene(context.scene, backup, true))
                throw new IOException("배경 소품 추가 전 씬 백업 실패: " + backup);

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            try
            {
                var root = new GameObject(RootName);
                SceneManager.MoveGameObjectToScene(root, context.scene);
                Undo.RegisterCreatedObjectUndo(root, UndoName);
                foreach (int room in Rooms)
                {
                    var roomRoot = new GameObject("Stage" + room.ToString("00") + "_EntryRoof");
                    SceneManager.MoveGameObjectToScene(roomRoot, context.scene);
                    Undo.RegisterCreatedObjectUndo(roomRoot, UndoName);
                    Undo.SetTransformParent(roomRoot.transform, root.transform, UndoName);
                    roomRoot.transform.position = context.Origin(room);
                    foreach (var placement in Placements.Where(item => item.room == room))
                    {
                        var instance = (GameObject)PrefabUtility.InstantiatePrefab(context.prefabs[placement.prop], roomRoot.transform);
                        if (!instance) throw new InvalidOperationException("프리팹 인스턴스 생성 실패: " + placement.prop);
                        Undo.RegisterCreatedObjectUndo(instance, UndoName);
                        instance.name = placement.Name;
                        instance.transform.localPosition = placement.local;
                        instance.transform.localRotation = Quaternion.identity;
                        instance.transform.localScale = Vector3.one;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(instance);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
                    }
                }
                var issues = AuditInstances(context);
                if (issues.Count != 0) throw new InvalidOperationException("배치 후 확인 실패: " + string.Join("; ", issues));
                EditorSceneManager.MarkSceneDirty(context.scene);
                Undo.CollapseUndoOperations(group);
                SceneView.RepaintAll();
                return new { applied = true, count = Placements.Length, rooms = Rooms,
                    root = RootName, backup, saved = false, undoable = true, collidersAdded = 0,
                    message = "예시 배치를 추가했습니다. 씬에서 확인한 뒤 저장하세요.", status = Inspect(context) };
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        [MenuItem("Tools/자기창/배경 소품/배치된 소품 검수")]
        private static void InspectMenu() => Debug.Log(Inspect());

        [CliCommand("foundry_decor_props_checks", "Read-only audit of the optional scene decoration root: exact instance count, positions, prefab links, ground and ceiling support, sprite sorting, and no colliders or behaviours.")]
        public static object Inspect() => Inspect(ReadContext());

        private static object Inspect(Context context)
        {
            var failures = ValidatePlan(context);
            failures.AddRange(AuditInstances(context));
            var roots = FindRoots(context.scene);
            return new { passed = failures.Count == 0, sceneEdited = false, roots = roots.Length,
                spriteCount = roots.Sum(root => root.GetComponentsInChildren<SpriteRenderer>(true).Length),
                colliderCount = roots.Sum(root => root.GetComponentsInChildren<Collider2D>(true).Length + root.GetComponentsInChildren<Collider>(true).Length),
                failures = failures.ToArray(), placements = DescribePlan(context) };
        }

        private static Context ReadContext()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("플레이를 멈춘 뒤 배경 소품 명령을 실행하세요.");
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded || scene.path != ScenePath)
                throw new InvalidOperationException("현재 IronFoundry 씬에서 실행하세요.");
            var stages = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<FoundryStageController>()).ToArray();
            if (stages.Length != 1) throw new InvalidOperationException("활성 Foundry 스테이지 하나가 필요합니다.");
            var stage = stages[0];
            var routes = stage.GetComponentsInChildren<FoundryCampaignRoute>()
                .Where(route => route.sections != null && route.sections.Length == 16).ToArray();
            if (routes.Length != 1 || stage.routeRoomStartXs.Length != 16 || stage.routeRoomBaseHeights.Length != 16)
                throw new InvalidOperationException("현재 공간 재설계의 16구역 경로와 구역 원점이 필요합니다.");
            var terrain = stage.GetComponentsInChildren<Tilemap>()
                .Where(map => map.name == "01_Steel_NoStick" || map.name == "02_Cyan_Stickable").ToArray();
            if (terrain.Length != 2) throw new InvalidOperationException("현재 충돌 지형 타일맵 두 개가 필요합니다.");
            var prefabs = new Dictionary<string, GameObject>();
            var bounds = new Dictionary<string, Bounds>();
            foreach (string name in FoundryDecorPropAssets.PropNames)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FoundryDecorPropAssets.PrefabPath(name));
                if (!prefab) throw new InvalidOperationException("소품 프리팹을 먼저 준비하세요: " + name);
                prefabs.Add(name, prefab);
                bounds.Add(name, FoundryDecorPropAssets.GetOpaqueLocalBounds(name));
            }
            return new Context { scene = scene, stage = stage, route = routes[0], terrain = terrain, prefabs = prefabs, bounds = bounds };
        }

        private static List<string> ValidatePlan(Context context)
        {
            var failures = new List<string>();
            foreach (var prefab in context.prefabs)
                ValidateSpriteOnly(prefab.Value, prefab.Key, failures);
            foreach (int room in Rooms)
            {
                var section = context.route.sections.SingleOrDefault(item => item.roomNumber == room);
                Vector2 expectedLanding = context.Origin(room) + new Vector2(4f, 4.05f);
                if (section?.safeLandings == null || section.safeLandings.Length == 0 ||
                    Vector2.Distance(section.safeLandings[0], expectedLanding) > .1f)
                    failures.Add(room + ": 현재 시작 지붕이 검토한 공간 배치와 다릅니다.");
            }
            foreach (var placement in Placements)
            {
                Vector2 position = context.Origin(placement.room) + placement.local;
                Bounds local = context.bounds[placement.prop];
                Bounds world = new Bounds((Vector3)position + local.center, local.size);
                float supportY = placement.ceiling ? world.max.y : world.min.y;
                float inward = placement.ceiling ? .12f : -.12f;
                float left = world.min.x + .04f, right = world.max.x - .04f;
                int samples = Mathf.Max(2, Mathf.CeilToInt((right - left) / .25f));
                for (int sample = 0; sample <= samples; sample++)
                {
                    float x = Mathf.Lerp(left, right, sample / (float)samples);
                    if (!SolidAt(context.terrain, new Vector2(x, supportY + inward)) ||
                        SolidAt(context.terrain, new Vector2(x, supportY - inward)))
                    {
                        failures.Add(placement.Name + ": 실루엣 전체 너비를 받치는 " + (placement.ceiling ? "천장" : "지붕") + "이 없습니다.");
                        break;
                    }
                }
                // Reserve two metres around the start/respawn feet and keep
                // scenery within the reviewed entry mass, clear of its jump edge.
                float originX = context.Origin(placement.room).x;
                if (world.min.x < originX + .15f || world.max.x > originX + (placement.room == 1 ? 15.75f : 19.75f))
                    failures.Add(placement.Name + ": 검토한 지붕 가장자리 여백을 벗어납니다.");
                if (!placement.ceiling && world.min.x < originX + 5.5f && world.max.x > originX + 2.5f)
                    failures.Add(placement.Name + ": 시작/회복 위치의 여백과 겹칩니다.");
            }
            return failures;
        }

        private static List<string> AuditInstances(Context context)
        {
            var failures = new List<string>();
            var roots = FindRoots(context.scene);
            if (roots.Length != 1) { failures.Add("FoundryDecorProps 루트 하나가 필요합니다. 현재 " + roots.Length); return failures; }
            var root = roots[0];
            if (root.transform.parent || root.transform.position != Vector3.zero || root.transform.localScale != Vector3.one || root.transform.rotation != Quaternion.identity)
                failures.Add("배치 루트의 위치/회전/크기가 원점 기준에서 변경됐습니다.");
            if (!root.activeInHierarchy) failures.Add("배치 루트가 비활성 상태입니다.");
            if (root.transform.childCount != Rooms.Length) failures.Add("세 개의 구역 그룹이 필요합니다.");
            var transforms = root.GetComponentsInChildren<Transform>(true);
            if (transforms.Length != 1 + Rooms.Length + Placements.Length) failures.Add("배치 그룹의 오브젝트 수가 다릅니다.");
            foreach (var placement in Placements)
            {
                var group = root.transform.Find("Stage" + placement.room.ToString("00") + "_EntryRoof");
                var instance = group ? group.Find(placement.Name) : null;
                if (!instance) { failures.Add("누락된 소품: " + placement.Name); continue; }
                Vector3 expected = context.Origin(placement.room) + placement.local;
                if (Vector3.Distance(instance.position, expected) > .01f || instance.lossyScale != Vector3.one || instance.rotation != Quaternion.identity)
                    failures.Add("이동/회전/크기가 변경된 소품: " + placement.Name);
                if (!instance.gameObject.activeInHierarchy) failures.Add("비활성 소품: " + placement.Name);
                if (PrefabUtility.GetCorrespondingObjectFromSource(instance.gameObject) != context.prefabs[placement.prop])
                    failures.Add("프리팹 연결이 다른 소품: " + placement.Name);
                ValidateSpriteOnly(instance.gameObject, placement.Name, failures);
            }
            if (root.GetComponentsInChildren<Component>(true).Any(component => !component || !(component is Transform) && !(component is SpriteRenderer)))
                failures.Add("배치 루트에는 Transform과 SpriteRenderer만 있어야 합니다.");
            return failures;
        }

        private static void ValidateSpriteOnly(GameObject target, string label, List<string> failures)
        {
            var renderers = target.GetComponentsInChildren<SpriteRenderer>(true);
            if (renderers.Length != 1 || !renderers[0].sprite || !renderers[0].enabled ||
                renderers[0].sortingOrder != FoundryDecorPropAssets.SortingOrder || renderers[0].sortingLayerID != 0)
                failures.Add(label + ": 스프라이트/배경 정렬 설정이 다릅니다.");
            if (target.GetComponentsInChildren<Component>(true).Any(component => !component || !(component is Transform) && !(component is SpriteRenderer)))
                failures.Add(label + ": 장식 소품에는 충돌체나 동작 컴포넌트를 넣을 수 없습니다.");
        }

        private static bool SolidAt(Tilemap[] maps, Vector2 point) => maps.Any(map => map.HasTile(map.WorldToCell(point)));
        private static GameObject[] FindRoots(Scene scene) => scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
            .Where(transform => transform.name == RootName).Select(transform => transform.gameObject).ToArray();

        private static object[] DescribePlan(Context context) => Placements.Select(placement =>
        {
            Vector2 point = context.Origin(placement.room) + placement.local;
            Bounds bounds = context.bounds[placement.prop];
            return (object)new { room = placement.room, name = placement.Name,
                prefab = FoundryDecorPropAssets.PrefabPath(placement.prop), x = point.x, y = point.y,
                width = bounds.size.x, height = bounds.size.y,
                anchor = placement.ceiling ? "ceiling" : "roof", sortingOrder = FoundryDecorPropAssets.SortingOrder };
        }).ToArray();
    }
}
