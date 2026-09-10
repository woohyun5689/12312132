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
    // Explicit one-time authoring transaction. Does not replay old map generators.
    [InitializeOnLoad]
    public static class FoundryCharacterScalePass
    {
        const string ScenePath = "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity";
        const string Backup = "output/CharacterScaleMap_20260909/IronFoundry_BeforeCharacterScale_1916.unity";
        const float Scale = .5f;
        sealed class Plan
        {
            public FoundryStageController stage;
            public Tilemap normal, magnetic;
            public Dictionary<Vector3Int, TileBase> normalCells = new(), magneticCells = new();
            public int original, mixed;
        }
        static Plan prepared;
        static FoundryCharacterScalePass()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode && Pending())
                {
                    EditorApplication.isPlaying = false;
                    Debug.LogWarning("[캐릭터 기준 맵] 지형·문·배경 재연결 완료 전에는 Play를 보류합니다.");
                }
            };
        }
        static FoundryStageController Stage()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Play를 멈추세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || stage.gameObject.scene.path != ScenePath) throw new InvalidOperationException("IronFoundry 씬이 필요합니다.");
            if (stage.transform.position != Vector3.zero || stage.transform.lossyScale != Vector3.one)
                throw new InvalidOperationException("Stage 원점과 캐릭터의 실제 크기를 유지해야 합니다.");
            return stage;
        }
        public static Vector3Int CompactCell(Vector3Int cell) =>
            new(Mathf.FloorToInt(cell.x * Scale), Mathf.FloorToInt(cell.y * Scale), cell.z);

        [CliCommand("foundry_character_scale_prepare", "Read original terrain and prepare a half-coordinate, fixed 0.5m-grid 2x2 union. No scene/asset writes.")]
        public static object Prepare()
        {
            var stage = Stage();
            if (stage.GetComponent<FoundryCharacterScaleRecord>()) throw new InvalidOperationException("이미 크기 조정 기록이 있습니다. 중복 축소하지 않았습니다.");
            if (stage.gameObject.scene.isDirty) throw new InvalidOperationException("변경 전 씬을 먼저 저장하고 백업하세요.");
            if (!File.Exists(Backup) || new FileInfo(Backup).Length != new FileInfo(ScenePath).Length)
                throw new InvalidOperationException("현재 씬의 적용 전 백업을 확인하세요.");
            var grid = stage.transform.Find("GRID - 0.5m Tiles");
            if (!grid || grid.lossyScale != Vector3.one || grid.position != Vector3.zero)
                throw new InvalidOperationException("원래 0.5m 격자를 유지해야 합니다.");
            var maps = grid.GetComponentsInChildren<Tilemap>(true);
            foreach (var map in maps)
            {
                if (!map.name.StartsWith("01_") && !map.name.StartsWith("02_") && !map.name.StartsWith("10_") && map.GetUsedTilesCount() != 0)
                    throw new InvalidOperationException("다른 맵에 새 사용자 타일이 있습니다: " + map.name);
            }
            var plan = new Plan { stage = stage, normal = maps.Single(m => m.name == "01_Steel_NoStick"),
                magnetic = maps.Single(m => m.name == "02_Cyan_Stickable") };
            Read(plan.normal, plan.normalCells, ref plan.original);
            Read(plan.magnetic, plan.magneticCells, ref plan.original);
            // Preserve narrow attachment surfaces. Report mixed blocks explicitly;
            // they become magnetic instead of creating overlapping colliders.
            foreach (var cell in plan.magneticCells.Keys)
                if (plan.normalCells.Remove(cell)) plan.mixed++;
            prepared = plan;
            return new { prepared = true, factor = Scale, originalCells = plan.original,
                normalCells = plan.normalCells.Count, magneticCells = plan.magneticCells.Count,
                unionCells = plan.normalCells.Count + plan.magneticCells.Count, mixedBlocks = plan.mixed,
                worldCellSize = .5f, characterHeight = 2f, cameraUnchanged = stage.cameraOrthographicSize };
        }
        static void Read(Tilemap map, Dictionary<Vector3Int, TileBase> destination, ref int original)
        {
            var b = map.cellBounds; var buffer = new TileBase[4096];
            if (b.zMin != 0 || b.size.z != 1) throw new InvalidOperationException("Z=0 지형만 지원합니다.");
            for (int y = Mathf.FloorToInt(b.yMin / 64f) * 64; y < b.yMax; y += 64)
                for (int x = Mathf.FloorToInt(b.xMin / 64f) * 64; x < b.xMax; x += 64)
                {
                    Array.Clear(buffer, 0, buffer.Length);
                    map.GetTilesBlockNonAlloc(new BoundsInt(x,y,0,64,64,1), buffer);
                    for (int i = 0; i < buffer.Length; i++) if (buffer[i])
                    {
                        original++;
                        destination.TryAdd(CompactCell(new Vector3Int(x+i%64,y+i/64,0)), buffer[i]);
                    }
                }
        }

        [CliCommand("foundry_character_scale_tiles", "Commit the prepared compact terrain once. Keeps tile assets/grid/body scale, suspends derived displays; does not save.")]
        public static object ApplyTiles()
        {
            var stage = Stage(); var p = prepared;
            if (p == null || p.stage != stage || stage.GetComponent<FoundryCharacterScaleRecord>())
                throw new InvalidOperationException("신규 준비가 필요하거나 이미 지형 조정을 시작했습니다.");
            var record = stage.gameObject.AddComponent<FoundryCharacterScaleRecord>();
            record.phase = 1; record.backup = Backup; record.originalCells = p.original;
            record.compactCells = p.normalCells.Count + p.magneticCells.Count; record.mixedMaterialCells = p.mixed;
            var rule = stage.GetComponentInChildren<FoundryRuleTileTerrain>(true);
            var surface = stage.GetComponentInChildren<FoundrySurfaceReadability>(true);
            record.previousRuleAuto = rule.AutoSyncInEditor; record.previousSurfaceAuto = surface.AutoRebuildInEditor;
            rule.AutoSyncInEditor = false; surface.AutoRebuildInEditor = false;
            rule.BeginEditorBuild();
            Write(p.normal,p.normalCells); Write(p.magnetic,p.magneticCells);
            Physics2D.SyncTransforms();
            foreach (var map in new[] { p.normal,p.magnetic })
            {
                var collider = map.GetComponent<TilemapCollider2D>();
                if (collider && collider.hasTilemapChanges) collider.ProcessTilemapChanges();
            }
            record.phase = 2;
            EditorUtility.SetDirty(record); EditorUtility.SetDirty(rule); EditorUtility.SetDirty(surface);
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            prepared = null;
            return Status();
        }
        static void Write(Tilemap map, Dictionary<Vector3Int,TileBase> cells)
        {
            var positions = cells.Keys.ToArray();
            var tiles = positions.Select(p => cells[p]).ToArray();
            map.ClearAllTiles(); map.SetTiles(positions,tiles); map.CompressBounds();
            EditorUtility.SetDirty(map);
        }
        static Vector3 ScaledPosition(Vector3 p) => new(p.x*Scale,p.y*Scale,p.z);
        static void ScaleRoot(Transform t)
        {
            t.position = ScaledPosition(t.position);
            t.localScale = new Vector3(t.localScale.x*Scale,t.localScale.y*Scale,t.localScale.z);
            EditorUtility.SetDirty(t);
            PrefabUtility.RecordPrefabInstancePropertyModifications(t);
        }

        [CliCommand("foundry_character_scale_world", "Remap world-space stage/route/motion records and disjoint static roots once. Preserves character, camera zoom and prefab identities; does not save.")]
        public static object ApplyWorld()
        {
            var stage = Stage(); var record = stage.GetComponent<FoundryCharacterScaleRecord>();
            if (!record || record.phase != 2) throw new InvalidOperationException("지형 기록 단계 2에서만 한 번 적용합니다.");
            var grid = stage.transform.Find("GRID - 0.5m Tiles");
            var surface = stage.GetComponentInChildren<FoundrySurfaceReadability>(true);
            var excluded = new HashSet<Transform> { grid,stage.playerStart,stage.stageCamera.transform,surface.transform };
            var roots = stage.transform.Cast<Transform>().Where(t => !excluded.Contains(t)).ToList();
            foreach (var r in stage.gameObject.scene.GetRootGameObjects())
                if (r != stage.gameObject)
                {
                    if (r.name != "FoundryDecorProps" && r.name != "FoundryVideoDecor")
                        throw new InvalidOperationException("알 수 없는 루트는 축소하지 않았습니다: " + r.name);
                    roots.Add(r.transform);
                }
            record.phase = 3; // A failed transaction cannot silently rescale twice.
            record.scaledRoots = roots.Select(t=>t.name).ToArray();
            foreach (var t in roots) ScaleRoot(t);
            stage.playerStart.position = ScaledPosition(stage.playerStart.position);
            stage.stageCamera.transform.position = ScaledPosition(stage.stageCamera.transform.position);
            stage.cameraMinimum *= Scale; stage.cameraMaximum *= Scale;
            stage.horizontalLimits *= Scale; stage.fallRespawnY *= Scale; stage.routeRoomPitch *= Scale;
            for (int i=0;i<stage.routeRoomStartXs.Length;i++) stage.routeRoomStartXs[i] *= Scale;
            for (int i=0;i<stage.routeRoomBaseHeights.Length;i++) stage.routeRoomBaseHeights[i] *= Scale;
            foreach (var route in stage.GetComponentsInChildren<FoundryCampaignRoute>(true))
            {
                foreach (var section in route.sections ?? Array.Empty<FoundryRouteSection>())
                {
                    ScalePoints(section.centerline); ScalePoints(section.anchors); ScalePoints(section.safeLandings);
                    // Normals are directions, not coordinates.
                }
                EditorUtility.SetDirty(route);
            }
            foreach (var mover in stage.GetComponentsInChildren<FoundryStageMotion2D>(true))
            {
                mover.motionStart *= Scale; mover.motionEnd *= Scale;
                EditorUtility.SetDirty(mover);
            }
            foreach (var marker in stage.GetComponentsInChildren<FoundryStageMarker>(true))
            { marker.respawnPosition *= Scale; EditorUtility.SetDirty(marker); }
            foreach (var spawn in stage.GetComponentsInChildren<PrototypeSpawnAuthoring>(true))
            {
                if (spawn.Kind is PrototypeSpawnKind.Player or PrototypeSpawnKind.CameraStart) continue;
                spawn.Configure(spawn.Kind,spawn.Position,spawn.AreaSize*Scale,spawn.EnemyType,spawn.Text,spawn.SpawnId);
                EditorUtility.SetDirty(spawn);
            }
            EditorUtility.SetDirty(stage); EditorUtility.SetDirty(stage.playerStart); EditorUtility.SetDirty(stage.stageCamera.transform);
            record.phase = 4; EditorUtility.SetDirty(record);
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene); Physics2D.SyncTransforms();
            // Do this in the same editor call: ExecuteAlways parallax must not
            // see a scaled camera with an unscaled stored reference origin.
            var environment = FoundryCharacterScaleEnvironment.Repair(Scale);
            record.environmentRepaired = true;
            EditorUtility.SetDirty(record);
            var warnings = (string[])environment.GetType().GetProperty("warnings").GetValue(environment);
            foreach (var warning in warnings) Debug.LogWarning("[캐릭터 기준 맵] " + warning);
            return Status();
        }
        static void ScalePoints(Vector2[] values)
        { if (values != null) for (int i=0;i<values.Length;i++) values[i] *= Scale; }

        [CliCommand("foundry_character_scale_finish", "Finish only after source/visual terrain, landings, gates and environment have been repaired and checked; restores editor autosync. Does not save.")]
        public static object Finish()
        {
            var stage = Stage(); var record = stage.GetComponent<FoundryCharacterScaleRecord>();
            if (!record || record.phase != 4) throw new InvalidOperationException("월드 재배치 단계 4가 필요합니다.");
            if (!record.environmentRepaired) throw new InvalidOperationException("배경 월드 기록을 먼저 재연결하세요.");
            var rule = stage.GetComponentInChildren<FoundryRuleTileTerrain>(true);
            if (!rule.IsReady || rule.BuildPending) throw new InvalidOperationException("룰타일 갱신을 먼저 완료하세요.");
            var surface = stage.GetComponentInChildren<FoundrySurfaceReadability>(true);
            rule.AutoSyncInEditor = record.previousRuleAuto; surface.AutoRebuildInEditor = record.previousSurfaceAuto;
            record.phase = 5;
            EditorUtility.SetDirty(rule); EditorUtility.SetDirty(surface); EditorUtility.SetDirty(record);
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            return Status();
        }
        [CliCommand("foundry_character_scale_status", "Read character-scale authoring receipt without changes.")]
        public static object Status()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var r = stage ? stage.GetComponent<FoundryCharacterScaleRecord>() : null;
            return new { installed=r!=null,phase=r?r.phase:0,scale=r?r.terrainScale:1f,
                original=r?r.originalCells:0,compact=r?r.compactCells:0,mixed=r?r.mixedMaterialCells:0,
                backup=r?r.backup:null,dirty=stage&&stage.gameObject.scene.isDirty };
        }
        internal static bool Pending() => Object.FindObjectsByType<FoundryCharacterScaleRecord>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .Any(r=>r.gameObject.scene.path==ScenePath && r.phase<5);
    }
    internal sealed class FoundryCharacterScaleSaveGuard : AssetModificationProcessor
    {
        static string[] OnWillSaveAssets(string[] paths)
        {
            if (!FoundryCharacterScalePass.Pending()) return paths;
            return paths.Where(p=>p!="Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity").ToArray();
        }
    }
}
