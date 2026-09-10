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
using UnityEngine.Rendering;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    // Authors scene objects once. Play mode uses the saved marker/gate references.
    public static class FoundryCheckpointGateLayout
    {
        public const string GateRootName = "CHECKPOINT GATES - Saved Passage";
        public const string ManifestPath = "output/StageGates/checkpoint-gate-layout.json";
        private static readonly Dictionary<int, int> Midpoints = new()
            { { 5, 2 }, { 10, 2 }, { 11, 3 }, { 13, 2 }, { 15, 2 }, { 16, 2 } };

        [Serializable]
        public sealed class Placement
        {
            public int room, landingIndex, forward;
            public string station, id, reason;
            public Vector2 previousFoot, foot, gatePosition;
            public float uniformScale, passageHeight, triggerHeight;
            [NonSerialized] public FoundryStageMarker marker;
            [NonSerialized] public FoundryRouteSection section;
        }

        [Serializable]
        private sealed class Manifest
        {
            public string backup, terrainBefore, terrainAfter;
            public int checkpointCount, gateCount;
            public Vector2 playerStart;
            public Placement[] placements;
        }

        private sealed class Geometry
        {
            public FoundryStageController stage;
            public FoundryCampaignRoute route;
            public Tilemap[] solid;
            public Rect[] danger;
            public FoundryStageGate2D prefab;

            public bool Occupied(Vector2 p) => solid.Any(m => m.HasTile(m.WorldToCell(p)));
            public float Headroom(float x, float floor)
            {
                for (float h = .25f; h < 40f; h += .5f)
                    if (Occupied(new Vector2(x, floor + h))) return h - .25f;
                throw new InvalidOperationException("No ceiling within 40m at " + new Vector2(x, floor));
            }
            public bool Clear(Rect area)
            {
                for (float y = area.yMin; y <= area.yMax; y += .25f)
                    for (float x = area.xMin; x <= area.xMax; x += .25f)
                        if (Occupied(new Vector2(x, y))) return false;
                return !danger.Any(r => r.Overlaps(area));
            }
        }

        private static Geometry ReadGeometry()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || stage.gameObject.scene.path != "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity")
                throw new InvalidOperationException("Open the IronFoundry scene first.");
            var route = stage.GetComponentsInChildren<FoundryCampaignRoute>()
                .Single(r => r.sections != null && r.sections.Length == 16);
            var grid = stage.transform.Find("GRID - 0.5m Tiles");
            var solid = new[] { grid.Find("01_Steel_NoStick").GetComponent<Tilemap>(),
                grid.Find("02_Cyan_Stickable").GetComponent<Tilemap>() };
            var prefabObject = AssetDatabase.LoadAssetAtPath<GameObject>(FoundryStageGateAssets.PrefabPath);
            if (!prefabObject) throw new InvalidOperationException("Prepare the generated gate prefab first.");
            var danger = new List<Rect>();
            Physics2D.SyncTransforms();
            foreach (var hazard in stage.GetComponentsInChildren<PrototypeHazard>())
                foreach (var collider in hazard.GetComponents<Collider2D>())
                    if (collider.enabled) danger.Add(ToRect(collider.bounds));
            foreach (var mover in stage.GetComponentsInChildren<FoundryStageMotion2D>())
            {
                var box = mover.GetComponent<BoxCollider2D>();
                if (!box) continue;
                Vector2 half = Vector2.Scale(box.size, mover.transform.lossyScale) * .5f;
                Vector2 offset = Vector2.Scale(box.offset, mover.transform.lossyScale);
                var min = Vector2.Min(mover.motionStart, mover.motionEnd) + offset - half - Vector2.one * .5f;
                var max = Vector2.Max(mover.motionStart, mover.motionEnd) + offset + half + Vector2.one * .5f;
                danger.Add(Rect.MinMaxRect(min.x, min.y, max.x, max.y));
            }
            return new Geometry { stage = stage, route = route, solid = solid, danger = danger.ToArray(),
                prefab = prefabObject.GetComponent<FoundryStageGate2D>() };
        }

        private static Rect ToRect(Bounds bounds) => Rect.MinMaxRect(bounds.min.x, bounds.min.y, bounds.max.x, bounds.max.y);

        private static List<Placement> BuildPlan(Geometry geometry)
        {
            if (geometry.stage.transform.Find(GateRootName))
                throw new InvalidOperationException("Checkpoint gates are already authored. Inspect/edit the existing scene objects instead of duplicating this pass.");
            var markers = geometry.stage.GetComponentsInChildren<FoundryStageMarker>().Where(m => !m.exit).ToArray();
            if (markers.Length != 22) throw new InvalidOperationException("Expected the existing 22 active save points.");
            var plans = new List<Placement>();
            foreach (var section in geometry.route.sections.OrderBy(s => s.roomNumber))
            {
                int[] indices = Midpoints.TryGetValue(section.roomNumber, out int middle) ? new[] { 0, middle } : new[] { 0 };
                foreach (int index in indices)
                {
                    string station = section.roomNumber.ToString("00") + " · 회복 지붕 " + (index + 1);
                    var marker = markers.Single(m => m.stationName == station);
                    if (Vector2.Distance(marker.respawnPosition, section.safeLandings[index]) > .1f)
                        throw new InvalidOperationException(station + ": source landing has been edited; inspect before relocating.");
                    Vector2 before = marker.respawnPosition;
                    float floor = Mathf.Round((before.y - .05f) * 2f) / 2f;
                    int forward = section.roomNumber == 5 && index != 0 ? -1 : 1;
                    float checkpointX, gateX;
                    string reason;
                    if (index == 0)
                    {
                        float start = geometry.stage.routeRoomStartXs[section.roomNumber - 1];
                        bool shortEntry = !geometry.Occupied(new Vector2(start + 17f, floor - .25f));
                        checkpointX = start + (shortEntry ? 5f : 7f);
                        gateX = start + (shortEntry ? 12f : 14f);
                        reason = "구역 입구의 안전한 바닥에 저장 공간과 문 대기 공간 확보";
                        if (section.roomNumber == 1)
                        {
                            checkpointX = start + 7f;
                            reason = "출발 위치를 지난 뒤 첫 저장점과 문이 작동하도록 전방 배치";
                        }
                        if (section.roomNumber == 10)
                        {
                            checkpointX = start - 2f;
                            gateX = start + 4f;
                            reason = "입구 압착기 이동 범위보다 앞의 연결 바닥으로 이동";
                        }
                    }
                    else
                    {
                        checkpointX = before.x - forward * 6f;
                        gateX = before.x + forward;
                        reason = forward < 0 ? "왼쪽 진행에 맞춰 저장 공간 오른쪽·문 왼쪽 배치" :
                            "기존 회복 지붕과 보강 천장 아래에 안전한 저장 공간·문 배치";
                    }
                    float height = geometry.Headroom(gateX, floor);
                    float scale = height / geometry.prefab.blocker.size.y;
                    float bottomLocal = geometry.prefab.blocker.offset.y - geometry.prefab.blocker.size.y * .5f;
                    var plan = new Placement { room = section.roomNumber, landingIndex = index, forward = forward,
                        station = station, id = "CHECKPOINT_" + section.roomNumber.ToString("00") + "_" + (index + 1).ToString("00"),
                        reason = reason, previousFoot = before, foot = new Vector2(checkpointX, floor + .05f),
                        gatePosition = new Vector2(gateX, floor - bottomLocal * scale), uniformScale = scale,
                        passageHeight = height, triggerHeight = geometry.Headroom(checkpointX, floor) - .05f,
                        marker = marker, section = section };
                    ValidatePlan(geometry, plan, floor);
                    plans.Add(plan);
                }
            }
            return plans;
        }

        private static void ValidatePlan(Geometry geometry, Placement plan, float floor)
        {
            float halfArt = (494f / 128f) * plan.uniformScale * .5f;
            float halfBlocker = geometry.prefab.blocker.size.x * plan.uniformScale * .5f;
            float gap = (plan.gatePosition.x - plan.foot.x) * plan.forward - halfBlocker;
            if (gap < 1.7f) throw new InvalidOperationException(plan.station + ": gate overlaps save trigger or respawn capsule.");
            var body = new Rect(plan.foot.x - .7f, floor + .1f, 1.4f, 2.1f);
            var door = new Rect(plan.gatePosition.x - halfArt, floor + .1f, halfArt * 2f, plan.passageHeight - .2f);
            var sensor = new Rect(plan.foot.x - 1.5f, floor + .1f, 3f, plan.triggerHeight - .2f);
            if (!geometry.Clear(body) || !geometry.Clear(door) || !geometry.Clear(sensor))
                throw new InvalidOperationException(plan.station + ": new body, door or save sensor intersects terrain, hazard or mover sweep.");
            foreach (float x in new[] { plan.foot.x - .6f, plan.foot.x, plan.foot.x + .6f,
                plan.gatePosition.x - halfArt, plan.gatePosition.x, plan.gatePosition.x + halfArt })
                if (!geometry.Occupied(new Vector2(x, floor - .1f)))
                    throw new InvalidOperationException(plan.station + ": unsupported save or gate foot at x=" + x);
            for (float x = door.xMin; x <= door.xMax; x += .25f)
                if (!geometry.Occupied(new Vector2(x, floor + plan.passageHeight + .1f)))
                    throw new InvalidOperationException(plan.station + ": door would leave an overhead bypass at x=" + x);
        }

        [CliCommand("foundry_plan_checkpoint_gates", "Read current geometry and preview all 22 safe checkpoint relocations and floor-to-ceiling gate placements; never edits scene.")]
        public static object Plan()
        {
            var geometry = ReadGeometry();
            var placements = BuildPlan(geometry);
            return new { checkpoints = placements.Count, sceneDirty = geometry.stage.gameObject.scene.isDirty,
                placements = placements.Select(p => new { p.station, p.reason,
                    previousFoot = new { x = p.previousFoot.x, y = p.previousFoot.y },
                    foot = new { x = p.foot.x, y = p.foot.y },
                    gatePosition = new { x = p.gatePosition.x, y = p.gatePosition.y },
                    p.forward, p.passageHeight, p.uniformScale, p.triggerHeight }).ToArray() };
        }

        [MenuItem("Tools/자기창/스테이지 문/22개 저장 포인트 재배치 및 문 연결")]
        [CliCommand("foundry_apply_checkpoint_gates", "Back up and relocate the existing 22 checkpoints to safe floor positions; place one generated floor-to-ceiling gate after each, link real save activation, preserve all terrain and inactive rest points.")]
        public static object Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play before authoring checkpoints.");
            var geometry = ReadGeometry();
            var placements = BuildPlan(geometry);
            var scene = geometry.stage.gameObject.scene;
            string terrainBefore = FingerprintTerrain(geometry.stage);
            string backup = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeCheckpointGates.unity");
            if (!EditorSceneManager.SaveScene(scene, backup, true)) throw new IOException("Could not back up the current scene.");
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("22개 저장 포인트와 통과 문 배치");
            try
            {
                var root = new GameObject(GateRootName);
                root.transform.SetParent(geometry.stage.transform, false);
                Undo.RegisterCreatedObjectUndo(root, "저장 포인트 문 루트");
                Undo.RecordObject(geometry.route, "안전한 저장 위치 기록");
                foreach (var plan in placements)
                {
                    var marker = plan.marker;
                    var trigger = marker.GetComponent<BoxCollider2D>();
                    Undo.RecordObjects(new Object[] { marker, marker.transform, trigger }, "저장 위치와 감지 범위");
                    marker.transform.position = plan.foot - Vector2.up * .05f;
                    marker.respawnPosition = plan.foot;
                    trigger.size = new Vector2(3f, plan.triggerHeight);
                    trigger.offset = new Vector2(0f, plan.triggerHeight * .5f);
                    trigger.isTrigger = true;
                    var authoring = marker.GetComponent<PrototypeSpawnAuthoring>();
                    if (authoring)
                    {
                        Undo.RecordObject(authoring, "저장 포인트 편집 정보");
                        authoring.Configure(authoring.Kind, marker.transform.position, trigger.size,
                            authoring.EnemyType, authoring.Text, authoring.SpawnId);
                        EditorUtility.SetDirty(authoring);
                    }
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(geometry.prefab.gameObject, root.transform);
                    Undo.RegisterCreatedObjectUndo(instance, "저장 포인트 뒤 문");
                    instance.name = plan.id + " · " + (plan.forward > 0 ? "오른쪽 출발 문" : "왼쪽 출발 문");
                    instance.transform.position = plan.gatePosition;
                    instance.transform.localScale = new Vector3(plan.uniformScale, plan.uniformScale, 1f);
                    var gate = instance.GetComponent<FoundryStageGate2D>();
                    gate.progress = null;
                    gate.requiredPreviousStageId = plan.id;
                    gate.openingDuration = .8f;
                    instance.GetComponent<SortingGroup>().sortingOrder = 5;
                    marker.checkpointGate = gate;
                    plan.section.safeLandings[plan.landingIndex] = plan.foot;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(gate);
                    EditorUtility.SetDirty(marker);
                    EditorUtility.SetDirty(trigger);
                }
                var first = placements.Single(p => p.room == 1 && p.landingIndex == 0);
                Undo.RecordObject(geometry.stage.playerStart, "첫 저장 포인트 앞에서 시작");
                geometry.stage.playerStart.position = first.previousFoot;
                if (geometry.stage.editorPlayerPreview)
                {
                    Undo.RecordObject(geometry.stage.editorPlayerPreview.transform, "편집 캐릭터 위치");
                    geometry.stage.editorPlayerPreview.transform.position = first.previousFoot;
                }
                EditorUtility.SetDirty(geometry.route);
                string terrainAfter = FingerprintTerrain(geometry.stage);
                if (terrainBefore != terrainAfter) throw new InvalidOperationException("Terrain changed unexpectedly; undoing authoring pass.");
                var manifest = new Manifest { backup = backup, checkpointCount = placements.Count, gateCount = placements.Count,
                    terrainBefore = terrainBefore, terrainAfter = terrainAfter, playerStart = first.previousFoot,
                    placements = placements.ToArray() };
                Directory.CreateDirectory("output/StageGates");
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Saving checkpoint gates failed.");
                File.WriteAllText(ManifestPath, JsonUtility.ToJson(manifest, true));
                Undo.CollapseUndoOperations(undoGroup);
                return new { applied = true, checkpoints = 22, gates = 22, terrainUnchanged = true, backup, report = ManifestPath };
            }
            catch
            {
                Undo.RevertAllDownToGroup(undoGroup);
                throw;
            }
        }

        [CliCommand("foundry_align_checkpoint_start", "Keep the original starting foot before the first checkpoint so its gate waits for actual passage; updates the authored layout manifest and saves the scene.")]
        public static object AlignCheckpointStart()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play before changing the start.");
            var geometry = ReadGeometry();
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(ManifestPath));
            var first = manifest.placements.Single(p => p.room == 1 && p.landingIndex == 0);
            var marker = geometry.stage.GetComponentsInChildren<FoundryStageMarker>()
                .Single(m => m.checkpointGate && m.checkpointGate.requiredPreviousStageId == first.id);
            var trigger = marker.GetComponent<BoxCollider2D>();
            first.foot.x = geometry.stage.routeRoomStartXs[0] + 7f;
            first.reason = "출발 위치를 지난 뒤 첫 저장점과 문이 작동하도록 전방 배치";
            ValidatePlan(geometry, first, first.foot.y - .05f);
            Undo.RecordObjects(new Object[] { marker, marker.transform, geometry.route, geometry.stage.playerStart }, "첫 저장점 앞 출발 위치");
            marker.transform.position = first.foot - Vector2.up * .05f;
            marker.respawnPosition = first.foot;
            geometry.route.sections.Single(s => s.roomNumber == 1).safeLandings[0] = first.foot;
            var authoring = marker.GetComponent<PrototypeSpawnAuthoring>();
            if (authoring)
            {
                Undo.RecordObject(authoring, "첫 저장점 편집 위치");
                authoring.Configure(authoring.Kind, marker.transform.position, trigger.size,
                    authoring.EnemyType, authoring.Text, authoring.SpawnId);
                EditorUtility.SetDirty(authoring);
            }
            geometry.stage.playerStart.position = first.previousFoot;
            if (geometry.stage.editorPlayerPreview)
            {
                Undo.RecordObject(geometry.stage.editorPlayerPreview.transform, "편집 캐릭터 출발 위치");
                geometry.stage.editorPlayerPreview.transform.position = first.previousFoot;
            }
            EditorUtility.SetDirty(marker);
            EditorUtility.SetDirty(geometry.route);
            manifest.playerStart = first.previousFoot;
            EditorSceneManager.MarkSceneDirty(geometry.stage.gameObject.scene);
            if (!EditorSceneManager.SaveScene(geometry.stage.gameObject.scene)) throw new IOException("Saving start alignment failed.");
            File.WriteAllText(ManifestPath, JsonUtility.ToJson(manifest, true));
            return new { saved = true, checkpointX = first.foot.x, playerStartX = first.previousFoot.x, gateX = first.gatePosition.x };
        }

        public static string FingerprintTerrain(FoundryStageController stage)
        {
            string serialized = string.Join("\n", stage.GetComponentsInChildren<Tilemap>()
                .OrderBy(m => m.name).Select(m => m.name + "\n" + EditorJsonUtility.ToJson(m)));
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(serialized))).Replace("-", "");
        }
    }
}
