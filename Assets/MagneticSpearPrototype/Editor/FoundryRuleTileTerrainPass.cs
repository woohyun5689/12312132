using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    [InitializeOnLoad]
    public static class FoundryRuleTileTerrainPass
    {
        public const string VisualName = "10_RuleTile_Terrain_Visual_NoCollision";
        public const string RulePath = "Assets/MagneticSpearPrototype/Data/IronFoundry/IndustrialNeon_HalfMetre_RuleTile.asset";
        private const string ScenePath = "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity";
        private const string MaterialFolder = "Assets/MagneticSpearPrototype/Data/IronFoundry/RuleTileTerrain";
        private const int Side = 64, Cells = Side * Side;
        private sealed class Job
        {
            public FoundryRuleTileTerrain owner;
            public List<BoundsInt> chunks;
            public int next, occupied, changedChunks, changedCells;
            public double due;
            public bool restart = true;
            public string error;
            public readonly TileBase[] normal = new TileBase[Cells];
            public readonly TileBase[] magnetic = new TileBase[Cells];
            public readonly TileBase[] existing = new TileBase[Cells];
            public readonly TileBase[] desired = new TileBase[Cells];
        }
        private static readonly Dictionary<int, Job> jobs = new();
        private static readonly Dictionary<int, Vector2Int> observedSourceChanges = new();
        private static bool writing;

        static FoundryRuleTileTerrainPass()
        {
            Tilemap.tilemapTileChanged += SourceChanged;
            EditorApplication.update += Tick;
            EditorApplication.delayCall += ResumePending;
            EditorSceneManager.sceneOpened += (scene, mode) => ResumePending();
            // Resume only a pending generated object restored by Redo. An Undo
            // affecting a completed visual never schedules a full terrain scan.
            Undo.undoRedoPerformed += AfterUndoRedo;
            EditorApplication.playModeStateChanged += BeforePlay;
        }

        [MenuItem("Tools/자기창/화면/기존 룰타일로 길·벽 표시 갱신")]
        private static void MenuStart() => Start();

        [CliCommand("foundry_rule_terrain_start", "Begin/resume bounded visual-only RuleTile union generation. Original terrain, collision, route and background are preserved; does not save the scene.")]
        public static object Start()
        {
            RequireEditMode();
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) throw new InvalidOperationException("현재 IronFoundry 씬을 여세요.");
            var stage = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<FoundryStageController>(true)).Single();
            var grid = stage.transform.Find("GRID - 0.5m Tiles");
            if (!grid) throw new InvalidOperationException("기존 0.5m 격자가 없습니다.");
            var normal = grid.Find("01_Steel_NoStick")?.GetComponent<Tilemap>();
            var magnetic = grid.Find("02_Cyan_Stickable")?.GetComponent<Tilemap>();
            var rule = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(RulePath);
            if (!normal || !magnetic || !rule || !rule.m_Tile) throw new InvalidOperationException("기존 지형 타일맵과 반미터 룰타일을 확인하세요.");
            ValidateSources(normal, magnetic);
            var child = grid.Find(VisualName);
            var settings = child ? child.GetComponent<FoundryRuleTileTerrain>() : null;
            if (child && !settings) throw new InvalidOperationException("같은 이름의 사용자 오브젝트가 있습니다. 덮어쓰지 않았습니다.");
            if (!settings)
            {
                var material = CreateMaterial();
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("기존 룰타일 길·벽 표시 추가");
                var obj = new GameObject(VisualName);
                obj.transform.SetParent(grid, false);
                obj.transform.localPosition = normal.transform.localPosition;
                obj.transform.localRotation = normal.transform.localRotation;
                obj.transform.localScale = normal.transform.localScale;
                var visual = obj.AddComponent<Tilemap>();
                visual.tileAnchor = normal.tileAnchor;
                visual.orientation = normal.orientation;
                visual.orientationMatrix = normal.orientationMatrix;
                visual.color = Color.white;
                var renderer = obj.AddComponent<TilemapRenderer>();
                renderer.mode = TilemapRenderer.Mode.Chunk;
                renderer.sortingLayerID = normal.GetComponent<TilemapRenderer>().sortingLayerID;
                renderer.sortingOrder = Math.Max(normal.GetComponent<TilemapRenderer>().sortingOrder, magnetic.GetComponent<TilemapRenderer>().sortingOrder);
                renderer.sharedMaterial = material;
                renderer.enabled = false;
                settings = obj.AddComponent<FoundryRuleTileTerrain>();
                settings.Configure(normal, magnetic, visual, rule, stage.GetComponentInChildren<FoundrySurfaceReadability>(true));
                settings.BeginEditorBuild();
                Undo.RegisterCreatedObjectUndo(obj, "룰타일 표시 추가");
                Undo.CollapseUndoOperations(group);
            }
            ValidateOwner(settings);
            if (!settings.isActiveAndEnabled) throw new InvalidOperationException("룰타일 표시 컴포넌트를 켠 뒤 갱신하세요.");
            Request(settings, 0);
            return Status();
        }

        [CliCommand("foundry_rule_terrain_step", "Advance at most 16 chunks and a bounded time slice of a pending RuleTile terrain build. No scene save.")]
        public static object Step([CliArg("milliseconds", "Work budget, clamped to 50–750 ms")] int milliseconds = 500)
        {
            RequireEditMode();
            foreach (var job in jobs.Values.ToArray())
                if (job.owner && job.owner.gameObject.scene == SceneManager.GetActiveScene())
                { Advance(job, Mathf.Clamp(milliseconds, 50, 750), 16); break; }
            return Status();
        }

        [MenuItem("Tools/자기창/화면/룰타일 표시 갱신 중단·기존 표시 복원")]
        [CliCommand("foundry_rule_terrain_cancel", "Cancel pending terrain generation and restore original renderer presentation. Keep the partial derived map hidden for retry; no deletion or scene save.")]
        public static object Cancel()
        {
            RequireEditMode();
            foreach (var owner in BoundOwners().Where(s => s.gameObject.scene == SceneManager.GetActiveScene()))
            {
                jobs.Remove(owner.GetInstanceID());
                owner.CancelEditorBuild();
                EditorUtility.SetDirty(owner);
                EditorSceneManager.MarkSceneDirty(owner.gameObject.scene);
            }
            return Status();
        }

        [CliCommand("foundry_rule_terrain_status", "Read bounded RuleTile terrain progress and saved presentation state without reading terrain cells or changing the scene.")]
        public static object Status()
        {
            var owner = BoundOwners().FirstOrDefault(s => s.gameObject.scene == SceneManager.GetActiveScene());
            if (!owner) return new { installed = false, pending = false };
            jobs.TryGetValue(owner.GetInstanceID(), out var job);
            return new { installed = true, ready = owner.IsReady, pending = owner.BuildPending,
                automatic = owner.AutoSyncInEditor, active = owner.isActiveAndEnabled,
                completedChunks = job?.next ?? 0, totalChunks = job?.chunks?.Count ?? 0,
                occupiedCells = job?.occupied ?? owner.BuiltCellCount,
                changedChunks = job?.changedChunks ?? 0, changedCells = job?.changedCells ?? 0,
                error = job?.error, visual = VisualName, rule = AssetDatabase.GetAssetPath(owner.Rule),
                wallPanel = owner.WallPanel ? AssetDatabase.GetAssetPath(owner.WallPanel) : null,
                visualEnabled = owner.VisualMap && owner.VisualMap.GetComponent<TilemapRenderer>().enabled,
                sourceRenderersEnabled = new[] { owner.NormalSource.GetComponent<TilemapRenderer>().enabled, owner.MagneticSource.GetComponent<TilemapRenderer>().enabled },
                sceneDirty = owner.gameObject.scene.isDirty };
        }

        private static void Request(FoundryRuleTileTerrain owner, double delay)
        {
            if (!owner || !owner.isActiveAndEnabled || owner.gameObject.scene.path != ScenePath || EditorSceneManager.IsPreviewScene(owner.gameObject.scene)) return;
            int id = owner.GetInstanceID();
            if (!jobs.TryGetValue(id, out var job)) jobs[id] = job = new Job { owner = owner };
            job.restart = true; job.error = null; job.due = EditorApplication.timeSinceStartup + delay;
            owner.BeginEditorBuild();
            RememberSources(owner);
            EditorUtility.SetDirty(owner);
            EditorSceneManager.MarkSceneDirty(owner.gameObject.scene);
        }

        private static void SourceChanged(Tilemap map, Tilemap.SyncTile[] changes)
        {
            if (writing || EditorApplication.isPlayingOrWillChangePlaymode || !map ||
                (map.name != "01_Steel_NoStick" && map.name != "02_Cyan_Stickable") || map.gameObject.scene.path != ScenePath ||
                EditorSceneManager.IsPreviewScene(map.gameObject.scene)) return;
            var stage = map.GetComponentInParent<FoundryStageController>();
            if (!stage) return;
            var owner = stage.GetComponentInChildren<FoundryRuleTileTerrain>();
            if (owner && owner.AutoSyncInEditor && (owner.NormalSource == map || owner.MagneticSource == map)) Request(owner, .7);
        }

        private static void Tick()
        {
            if (writing || EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
            foreach (var job in jobs.Values.ToArray())
            {
                if (!job.owner) { jobs.Remove(jobs.First(p => p.Value == job).Key); continue; }
                if (!job.owner.isActiveAndEnabled || job.error != null || EditorApplication.timeSinceStartup < job.due) continue;
                Advance(job, 80, 8);
                break;
            }
        }

        private static void Advance(Job job, int milliseconds, int maxChunks)
        {
            if (writing || job.error != null || !job.owner || !job.owner.isActiveAndEnabled) return;
            writing = true;
            try
            {
                ValidateOwner(job.owner);
                if (job.restart)
                {
                    job.chunks = PlanChunks(job.owner.NormalSource.cellBounds, job.owner.MagneticSource.cellBounds, job.owner.VisualMap.cellBounds);
                    job.next = job.occupied = job.changedCells = job.changedChunks = 0;
                    job.restart = false;
                }
                var clock = Stopwatch.StartNew(); int processed = 0;
                while (job.next < job.chunks.Count && processed < maxChunks && (processed == 0 || clock.ElapsedMilliseconds < milliseconds))
                {
                    var bounds = job.chunks[job.next];
                    Array.Clear(job.normal, 0, Cells); Array.Clear(job.magnetic, 0, Cells); Array.Clear(job.existing, 0, Cells);
                    job.owner.NormalSource.GetTilesBlockNonAlloc(bounds, job.normal);
                    job.owner.MagneticSource.GetTilesBlockNonAlloc(bounds, job.magnetic);
                    job.owner.VisualMap.GetTilesBlockNonAlloc(bounds, job.existing);
                    int changed = FillUnion(job.normal, job.magnetic, job.existing, job.owner.Rule, job.owner.WallPanel, job.desired, out int occupied);
                    if (changed > 0)
                    {
                        job.owner.VisualMap.SetTilesBlock(bounds, job.desired);
                        job.changedChunks++; job.changedCells += changed;
                    }
                    job.occupied += occupied; job.next++; processed++;
                }
                if (job.next == job.chunks.Count)
                {
                    job.owner.CompleteEditorBuild(job.occupied);
                    RememberSources(job.owner);
                    EditorUtility.SetDirty(job.owner); EditorUtility.SetDirty(job.owner.VisualMap);
                    EditorUtility.SetDirty(job.owner.NormalSource.GetComponent<TilemapRenderer>());
                    EditorUtility.SetDirty(job.owner.MagneticSource.GetComponent<TilemapRenderer>());
                    EditorUtility.SetDirty(job.owner.VisualMap.GetComponent<TilemapRenderer>());
                    EditorSceneManager.MarkSceneDirty(job.owner.gameObject.scene);
                    jobs.Remove(job.owner.GetInstanceID());
                    SceneView.RepaintAll();
                    Debug.Log($"[FOUNDRY RULE TERRAIN] {job.occupied}칸의 기존 룰타일 표시 완료. 원본 지형과 충돌은 보존했습니다. 씬은 아직 저장하지 않았습니다.");
                }
            }
            catch (Exception exception)
            {
                job.error = exception.Message;
                Debug.LogError("[FOUNDRY RULE TERRAIN] 표시 갱신을 중단했습니다. 원본 지형은 보존되며 완료 전에는 저장·Play를 보류합니다. " + exception.Message, job.owner);
            }
            finally { writing = false; }
        }

        // One small pure union operation is shared with isolated editor checks.
        public static int FillUnion(TileBase[] normal, TileBase[] magnetic, TileBase[] existing, TileBase rule, TileBase[] desired, out int occupied)
            => FillUnion(normal, magnetic, existing, rule, null, desired, out occupied);

        public static int FillUnion(TileBase[] normal, TileBase[] magnetic, TileBase[] existing, TileBase rule, TileBase wallPanel, TileBase[] desired, out int occupied)
        {
            if (!rule || normal == null || magnetic == null || existing == null || desired == null ||
                normal.Length != magnetic.Length || normal.Length != existing.Length || normal.Length != desired.Length)
                throw new ArgumentException("룰타일 청크 배열을 확인하세요.");
            occupied = 0; int changed = 0;
            for (int i = 0; i < normal.Length; i++)
            {
                if (existing[i] && existing[i] != rule && existing[i] != wallPanel)
                    throw new InvalidOperationException("파생 표시 타일맵에 다른 타일이 있습니다. 사용자 타일을 덮어쓰지 않았습니다. 일반/자기 원본 타일맵을 편집하세요.");
                // Only the explicitly painted normal-wall panel keeps its own
                // art. Other normal floors and every magnetic cell retain the
                // original rule. Normal still wins a conservative overlap.
                desired[i] = normal[i] ? (wallPanel && normal[i] == wallPanel ? wallPanel : rule) : magnetic[i] ? rule : null;
                if (desired[i]) occupied++;
                if (existing[i] != desired[i]) changed++;
            }
            return changed;
        }

        private static List<BoundsInt> PlanChunks(params BoundsInt[] bounds)
        {
            var keys = new HashSet<Vector2Int>();
            foreach (var b in bounds)
            {
                if (b.size.x <= 0 || b.size.y <= 0 || b.size.z <= 0) continue;
                if (b.zMin != 0 || b.size.z != 1) throw new InvalidOperationException("Z=0인 2D 타일만 지원합니다.");
                int xmin = Mathf.FloorToInt(b.xMin / (float)Side), xmax = Mathf.FloorToInt((b.xMax - 1) / (float)Side);
                int ymin = Mathf.FloorToInt(b.yMin / (float)Side), ymax = Mathf.FloorToInt((b.yMax - 1) / (float)Side);
                long count = (long)(xmax - xmin + 1) * (ymax - ymin + 1);
                if (count > 100000) throw new InvalidOperationException("타일 경계가 비정상적으로 넓습니다. 원본을 확인하세요.");
                for (int y = ymin; y <= ymax; y++) for (int x = xmin; x <= xmax; x++) keys.Add(new Vector2Int(x, y));
            }
            return keys.OrderBy(p => p.y).ThenBy(p => p.x).Select(p => new BoundsInt(p.x * Side, p.y * Side, 0, Side, Side, 1)).ToList();
        }

        private static void ValidateSources(Tilemap normal, Tilemap magnetic)
        {
            if (!normal || !magnetic || !normal.GetComponent<TilemapRenderer>() || !magnetic.GetComponent<TilemapRenderer>())
                throw new InvalidOperationException("두 원본 타일맵 표시 연결이 필요합니다.");
            if (normal.transform.parent != magnetic.transform.parent || !SameMatrix(normal.transform.localToWorldMatrix, magnetic.transform.localToWorldMatrix))
                throw new InvalidOperationException("두 원본 타일맵의 격자 좌표가 다릅니다. 사용자 Transform은 변경하지 않았습니다.");
            if ((normal.tileAnchor - magnetic.tileAnchor).sqrMagnitude > .000001f || normal.orientation != magnetic.orientation ||
                !SameMatrix(normal.orientationMatrix, magnetic.orientationMatrix))
                throw new InvalidOperationException("두 원본 타일맵의 타일 기준점·방향이 다릅니다. 원본 설정을 변경하지 않았습니다.");
            foreach (var map in new[] { normal, magnetic })
                if (map.cellBounds.size.z > 0 && (map.cellBounds.zMin != 0 || map.cellBounds.size.z != 1))
                    throw new InvalidOperationException("Z=0인 2D 원본 타일맵만 지원합니다.");
            var origin = normal.CellToWorld(Vector3Int.zero);
            if ((normal.CellToWorld(Vector3Int.right) - origin - Vector3.right * .5f).sqrMagnitude > .000001f ||
                (normal.CellToWorld(Vector3Int.up) - origin - Vector3.up * .5f).sqrMagnitude > .000001f)
                throw new InvalidOperationException("기존 룰타일은 회전 없는 0.5m 격자에 맞춰져 있습니다.");
        }

        private static void ValidateOwner(FoundryRuleTileTerrain owner)
        {
            if (!owner || !owner.VisualMap || !owner.Rule || owner.gameObject.scene.path != ScenePath || EditorSceneManager.IsPreviewScene(owner.gameObject.scene))
                throw new InvalidOperationException("IronFoundry 룰타일 표시 연결을 확인하세요.");
            ValidateSources(owner.NormalSource, owner.MagneticSource);
            var stage = owner.GetComponentInParent<FoundryStageController>();
            var grid = stage ? stage.transform.Find("GRID - 0.5m Tiles") : null;
            if (!grid || owner.transform.parent != grid || grid.Find("01_Steel_NoStick") != owner.NormalSource.transform ||
                grid.Find("02_Cyan_Stickable") != owner.MagneticSource.transform)
                throw new InvalidOperationException("원래 스테이지의 두 지형 타일맵에 연결된 표시만 갱신합니다.");
            if (owner.VisualMap.gameObject != owner.gameObject || owner.VisualMap == owner.NormalSource || owner.VisualMap == owner.MagneticSource ||
                owner.GetComponentsInChildren<Collider2D>(true).Length != 0 || owner.GetComponentsInChildren<Rigidbody2D>(true).Length != 0 ||
                !SameMatrix(owner.VisualMap.transform.localToWorldMatrix, owner.NormalSource.transform.localToWorldMatrix) ||
                (owner.VisualMap.tileAnchor - owner.NormalSource.tileAnchor).sqrMagnitude > .000001f ||
                owner.VisualMap.orientation != owner.NormalSource.orientation || !SameMatrix(owner.VisualMap.orientationMatrix, owner.NormalSource.orientationMatrix))
                throw new InvalidOperationException("표시 전용 타일맵의 충돌·좌표·연결을 확인하세요. 사용자 설정은 덮어쓰지 않았습니다.");
            if (AssetDatabase.GetAssetPath(owner.Rule) != RulePath) throw new InvalidOperationException("기존 반미터 룰타일 연결을 확인하세요.");
            if (owner.WallPanel)
            {
                var original = owner.Rule is RuleOverrideTile originalOverride ? originalOverride.m_Tile as CompactRoadConnectedRuleTile : owner.Rule as CompactRoadConnectedRuleTile;
                var panel = owner.WallPanel is RuleOverrideTile panelOverride ? panelOverride.m_Tile as CompactRoadConnectedRuleTile : owner.WallPanel as CompactRoadConnectedRuleTile;
                if (owner.WallPanel == owner.Rule || !AssetDatabase.Contains(owner.WallPanel) || !original || !panel ||
                    string.IsNullOrEmpty(original.ConnectionGroup) || original.ConnectionGroup != panel.ConnectionGroup)
                    throw new InvalidOperationException("등록된 비부착 벽 룰타일 자산과 기존 지형의 연결 그룹을 확인하세요.");
                var physicalRule = owner.WallPanel is RuleOverrideTile physicalOverride ? physicalOverride.m_InstanceTile : panel;
                if (!physicalRule || physicalRule.m_DefaultColliderType != Tile.ColliderType.Grid ||
                    physicalRule.m_TilingRules.Any(r => r.m_ColliderType != Tile.ColliderType.Grid))
                    throw new InvalidOperationException("01 원본에 칠하는 비부착 벽 룰타일은 모든 규칙에 Grid 충돌을 유지해야 합니다.");
            }
        }

        private static bool SameMatrix(Matrix4x4 a, Matrix4x4 b)
        {
            for (int i = 0; i < 16; i++) if (Mathf.Abs(a[i] - b[i]) > .00001f) return false;
            return true;
        }

        private static Material CreateMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialFolder + "/RuleTileTerrain.mat");
            if (material) return material;
            var shader = Shader.Find("MagneticSpear/Foundry Sprite Tone");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("기존 지형 톤 셰이더를 확인하세요.");
            if (!AssetDatabase.IsValidFolder(MaterialFolder)) AssetDatabase.CreateFolder("Assets/MagneticSpearPrototype/Data/IronFoundry", "RuleTileTerrain");
            material = new Material(shader) { name = "기존 룰타일 · 길과 벽" };
            material.SetColor("_Color", Color.white);
            material.SetFloat("_Exposure", .65f); material.SetFloat("_Saturation", .75f);
            material.SetFloat("_Brightness", 0f); material.SetFloat("_LuminanceCeiling", .30f);
            material.SetFloat("_Fog", 0f); material.SetFloat("_Lift", 0f);
            material.SetFloat("_ShadowStrength", .2f); material.SetFloat("_Emission", 0f);
            material.SetFloat("_SurfaceDetail", 0f);
            material.SetFloat("_FoundryContinuousNoStickPanels", 1f);
            AssetDatabase.CreateAsset(material, MaterialFolder + "/RuleTileTerrain.mat");
            AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }

        private static FoundryRuleTileTerrain[] BoundOwners() => Object.FindObjectsByType<FoundryRuleTileTerrain>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(s => !EditorUtility.IsPersistent(s) && s.gameObject.scene.path == ScenePath && !EditorSceneManager.IsPreviewScene(s.gameObject.scene)).ToArray();

        private static void ResumePending()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            foreach (var owner in BoundOwners())
            {
                if (owner.BuildPending) Request(owner, 0);
                else RememberSources(owner);
            }
        }

        private static void RememberSources(FoundryRuleTileTerrain owner)
        {
            if (owner.NormalSource && owner.MagneticSource)
                observedSourceChanges[owner.GetInstanceID()] = new Vector2Int(EditorUtility.GetDirtyCount(owner.NormalSource), EditorUtility.GetDirtyCount(owner.MagneticSource));
        }

        private static void AfterUndoRedo()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            foreach (var owner in BoundOwners())
            {
                if (!owner.NormalSource || !owner.MagneticSource) continue;
                var current = new Vector2Int(EditorUtility.GetDirtyCount(owner.NormalSource), EditorUtility.GetDirtyCount(owner.MagneticSource));
                bool sourcesChanged = observedSourceChanges.TryGetValue(owner.GetInstanceID(), out var previous) && previous != current;
                if (owner.BuildPending || (owner.IsReady && owner.AutoSyncInEditor && sourcesChanged)) Request(owner, .7);
                else RememberSources(owner);
            }
        }

        internal static bool IsScenePending(string path) => path == ScenePath && BoundOwners().Any(s => s.gameObject.scene.path == path && s.BuildPending);

        private static void BeforePlay(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.ExitingEditMode || !BoundOwners().Any(s => s.BuildPending)) return;
            EditorApplication.isPlaying = false;
            Debug.LogWarning("[FOUNDRY RULE TERRAIN] 길·벽 룰타일 표시 갱신 중이므로 Play 진입을 보류했습니다. 상태에서 완료를 확인한 뒤 다시 실행하세요.");
        }

        private static void RequireEditMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈춘 뒤 룰타일 표시를 갱신하세요.");
        }
    }

    [CustomEditor(typeof(FoundryRuleTileTerrain))]
    internal sealed class FoundryRuleTileTerrainInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            EditorGUILayout.HelpBox("01_Steel_NoStick(일반) / 02_Cyan_Stickable(자기) 타일맵을 편집하세요. 이 10번 타일맵은 두 원본에서 만든 표시 전용입니다. 여기만 칠해도 충돌이나 창 부착 속성은 바뀌지 않습니다.", MessageType.Info);
            DrawDefaultInspector();
            var settings = (FoundryRuleTileTerrain)target;
            EditorGUILayout.LabelField("표시 상태", settings.BuildPending ? "갱신 중 · 완료 전 저장/Play 보류" : settings.IsReady ? settings.BuiltCellCount + "칸 완료" : "미생성");
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("현재 원본 타일 기준 표시 갱신")) FoundryRuleTileTerrainPass.Start();
                if (settings.BuildPending && GUILayout.Button("갱신 중단 · 기존 표시 복원")) FoundryRuleTileTerrainPass.Cancel();
            }
        }
    }

    internal sealed class FoundryRuleTileTerrainSaveGuard : AssetModificationProcessor
    {
        private static string[] OnWillSaveAssets(string[] paths)
        {
            var blocked = paths.Where(FoundryRuleTileTerrainPass.IsScenePending).ToArray();
            if (blocked.Length == 0) return paths;
            Debug.LogWarning("[FOUNDRY RULE TERRAIN] 갱신 중인 씬 저장을 보류했습니다. 부분 표시를 저장하지 않으며 갱신 완료 후 다시 저장할 수 있습니다.");
            return paths.Except(blocked).ToArray();
        }
    }
}
