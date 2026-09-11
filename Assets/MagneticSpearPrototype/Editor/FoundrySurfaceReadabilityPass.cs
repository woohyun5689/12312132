using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    [InitializeOnLoad]
    public static class FoundrySurfaceReadabilityPass
    {
        private const string RootName = "표면 읽기 규칙 · 실제 지형 안쪽";
        private const string LegacyRoot = "지형 표면 디테일 · 충돌 없음";
        private const string Folder = "Assets/MagneticSpearPrototype/Data/IronFoundry/SurfaceReadability";
        private const string ShaderName = "MagneticSpear/Foundry Surface Readability";
        private const float Depth = .375f, Inset = .015f;
        internal sealed class Slice
        {
            public Vector2 a, b, inward;
            public bool magnetic;
            public int room;
            public FaceKey key;
        }
        public readonly struct FaceKey : IEquatable<FaceKey>
        {
            public readonly int x, y, side;
            public FaceKey(int x, int y, int side) { this.x = x; this.y = y; this.side = side; }
            public bool Equals(FaceKey other) => x == other.x && y == other.y && side == other.side;
            public override bool Equals(object other) => other is FaceKey key && Equals(key);
            public override int GetHashCode() => unchecked((x * 397 ^ y) * 397 ^ side);
        }
        public sealed class Geometry
        {
            internal readonly List<Slice> slices = new();
            internal readonly HashSet<Vector2Int> occupied = new();
            public int occupiedCells, rooms;
            public string topologyHash;
            public int FaceCount => slices.Count;
            public int MagneticFaces => slices.Count(s => s.magnetic);
            public int NeutralFaces => slices.Count(s => !s.magnetic);
        }
        public sealed class Coverage
        {
            public int expectedFaces, actualFaces, missingFaces, obsoleteFaces, wrongKinds, duplicateFaces, malformedFaces;
            public bool passed => missingFaces == 0 && obsoleteFaces == 0 && wrongKinds == 0 && duplicateFaces == 0 && malformedFaces == 0;
        }
        private sealed class Pending { public FoundryStageController stage; public double due; public bool tileEvent, verifyAfterLoad; }
        // These inputs are cheap to read even on a large map. Tile notifications
        // drive normal editing; the dirty version also catches a write followed
        // immediately by Save/Play before Unity delivers its tile callback.
        internal sealed class SourceSnapshot
        {
            internal readonly Tilemap[] maps;
            internal readonly float[] roomStarts;
            internal readonly Transform[] surfaceTransforms;
            private readonly int[] versions;
            private readonly BoundsInt[] bounds;
            private readonly Matrix4x4[] transforms;
            private readonly Matrix4x4[] surfaceFrames;
            private readonly Vector3[] cellFrames;

            internal SourceSnapshot(Tilemap[] sourceMaps, float[] starts, Transform[] presentations = null)
            {
                maps = (Tilemap[])sourceMaps.Clone();
                roomStarts = starts == null ? null : (float[])starts.Clone();
                surfaceTransforms = presentations == null ? Array.Empty<Transform>() : (Transform[])presentations.Clone();
                surfaceFrames = surfaceTransforms.Select(t => t.localToWorldMatrix).ToArray();
                versions = maps.Select(EditorUtility.GetDirtyCount).ToArray();
                bounds = maps.Select(m => m.cellBounds).ToArray();
                transforms = maps.Select(m => m.transform.localToWorldMatrix).ToArray();
                cellFrames = maps.SelectMany(m => new[] { m.CellToWorld(Vector3Int.zero),
                    m.CellToWorld(Vector3Int.right), m.CellToWorld(Vector3Int.up) }).ToArray();
            }

            internal bool Matches(SourceSnapshot other) => other != null &&
                maps.SequenceEqual(other.maps) && versions.SequenceEqual(other.versions) && bounds.SequenceEqual(other.bounds) &&
                transforms.SequenceEqual(other.transforms) && cellFrames.SequenceEqual(other.cellFrames) &&
                (roomStarts == null ? other.roomStarts == null : other.roomStarts != null && roomStarts.SequenceEqual(other.roomStarts)) && SameSurfacePlacement(other);

            // Deliberately excludes Mesh contents and Mesh dirty versions: Undo
            // of a manual regeneration must remain available to the author.
            internal bool SameSurfacePlacement(SourceSnapshot other) => other != null &&
                surfaceTransforms.SequenceEqual(other.surfaceTransforms) && surfaceFrames.SequenceEqual(other.surfaceFrames);
        }
        private static readonly Dictionary<int, Pending> pending = new();
        private static readonly Dictionary<int, string> observedTileHashes = new();
        private static readonly Dictionary<int, SourceSnapshot> observedSources = new();
        private static readonly HashSet<int> invalidatedSources = new();
        private static int automaticGeometryReads, unchangedBoundarySkips;
        private static bool rebuilding;

        static FoundrySurfaceReadabilityPass()
        {
            Tilemap.tilemapTileChanged += OnTilesChanged;
            Undo.undoRedoPerformed += OnUndoRedo;
            Undo.postprocessModifications += OnSourceModified;
            EditorApplication.update += Tick;
            EditorSceneManager.sceneSaving += BeforeSceneSave;
            EditorSceneManager.sceneOpened += (scene, mode) => QueueLoadedScenes();
            EditorApplication.playModeStateChanged += BeforePlay;
            EditorApplication.delayCall += QueueLoadedScenes;
        }

        [MenuItem("Tools/자기창/화면/실제 지형 표면 구분 적용")]
        [MenuItem("Tools/자기창/화면/현재 타일 기준 표면 표시 다시 생성")]
        private static void MenuApply() => Apply();

        [CliCommand("foundry_apply_surface_readability", "Regenerate surface meshes from ALL current exposed collision tiles. Existing mesh/material GUIDs and authored transforms stay unchanged; records Undo, never saves the scene.")]
        public static object Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || !stage.gameObject.scene.path.EndsWith("/IronFoundry.unity"))
                throw new InvalidOperationException("기존 IronFoundry 씬이 필요합니다.");
            return RebuildStage(stage, true, null);
        }

        [CliCommand("foundry_rebuild_surface_readability", "Alias for repeatable, Undo-safe current-tile surface regeneration. No tiles, collision, camera or scene save.")]
        public static object Rebuild() => Apply();

        private static object RebuildStage(FoundryStageController stage, bool recordUndo, Geometry ready)
        {
            if (rebuilding) throw new InvalidOperationException("표면 표시를 갱신 중입니다.");
            var maps = ReadMaps(stage);
            var geometry = ready ?? ReadCurrentGeometry(maps, stage.routeRoomStartXs);
            var shader = Shader.Find(ShaderName);
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("표면 구분 셰이더 컴파일이 필요합니다.");
            var root = stage.transform.Find(RootName);
            if (root && root.GetComponentsInChildren<Collider2D>(true).Length != 0)
                throw new InvalidOperationException("표면 표시 루트에 충돌체가 있어 중단했습니다. 지형은 변경하지 않았습니다.");
            var settings = root ? root.GetComponent<FoundrySurfaceReadability>() : null;
            var current = root ? root.GetComponentsInChildren<MeshFilter>(true) : Array.Empty<MeshFilter>();
            var filters = new MeshFilter[geometry.rooms];
            var assigned = new HashSet<MeshFilter>();
            for (int room = 0; room < filters.Length; room++)
            {
                var bound = settings && room < settings.SurfaceRenderers.Count ? settings.SurfaceRenderers[room] : null;
                filters[room] = bound ? bound.GetComponent<MeshFilter>() : current.FirstOrDefault(f => f.name.StartsWith((room + 1).ToString("00") + "구역"));
                if (filters[room] && (!filters[room].transform.IsChildOf(root) || !assigned.Add(filters[room])))
                    throw new InvalidOperationException("표면 메시 구역 참조가 중복되거나 루트 밖으로 옮겨졌습니다.");
            }
            // Unknown user-created children are not deleted as a side effect.
            if (current.Any(f => !assigned.Contains(f)))
                throw new InvalidOperationException("등록되지 않은 표면 메시 자식이 있습니다. 중복 오브젝트를 확인한 뒤 다시 생성하세요.");
            var existingMeshes = filters.Where(f => f && f.sharedMesh).Select(f => f.sharedMesh).ToArray();
            if (existingMeshes.Distinct().Count() != existingMeshes.Length)
                throw new InvalidOperationException("여러 구역이 같은 메시를 공유하고 있습니다. 원본 참조를 확인하세요.");
            var material = filters.Where(f => f).Select(f => f.GetComponent<MeshRenderer>())
                .Where(r => r && r.sharedMaterial).Select(r => r.sharedMaterial).FirstOrDefault();
            if (filters.Where(f => f).Select(f => f.GetComponent<MeshRenderer>()).Any(r => r && r.sharedMaterial && r.sharedMaterial.shader != shader))
                throw new InvalidOperationException("표면 메시 재질을 사용자가 바꿨습니다. 현재 재질을 덮어쓰지 않고 중단했습니다.");

            rebuilding = true;
            int undoGroup = -1;
            var temporary = new List<Mesh>();
            bool createdRoot = !root;
            try
            {
                EnsureFolder(Folder);
                if (!material) material = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/SurfaceReadability.mat");
                if (material && material.shader != shader) throw new InvalidOperationException("저장된 표면 재질의 셰이더를 확인하세요.");
                if (!material)
                {
                    material = new Material(shader) { name = "실제 지형 · 중성 마감과 청록 인레이" };
                    AssetDatabase.CreateAsset(material, Folder + "/SurfaceReadability.mat");
                }
                if (recordUndo)
                {
                    Undo.IncrementCurrentGroup(); undoGroup = Undo.GetCurrentGroup();
                    Undo.SetCurrentGroupName("현재 타일 기준 표면 표시 재생성");
                }
                if (!root) { root = new GameObject(RootName).transform; root.SetParent(stage.transform, false); }
                if (!settings) settings = recordUndo && !createdRoot
                    ? Undo.AddComponent<FoundrySurfaceReadability>(root.gameObject) : root.gameObject.AddComponent<FoundrySurfaceReadability>();
                var legacy = stage.transform.Find(LegacyRoot);
                var previous = legacy ? legacy.GetComponentsInChildren<MeshRenderer>(true) : Array.Empty<MeshRenderer>();
                if (recordUndo)
                {
                    Undo.RecordObject(settings, "표면 메시 등록 정보");
                    Undo.RecordObjects(previous.Cast<Object>().ToArray(), "기존 표시 상태 보존");
                }
                var renderers = new MeshRenderer[geometry.rooms];
                int reused = 0;
                for (int room = 0; room < geometry.rooms; room++)
                {
                    bool createdChunk = !filters[room];
                    if (createdChunk)
                    {
                        var chunk = new GameObject((room + 1).ToString("00") + "구역 · 일반 회색 / 부착 청록");
                        chunk.transform.SetParent(root, false);
                        filters[room] = chunk.AddComponent<MeshFilter>();
                        chunk.AddComponent<MeshRenderer>();
                    }
                    var filter = filters[room];
                    var renderer = filter.GetComponent<MeshRenderer>();
                    if (!renderer) renderer = recordUndo ? Undo.AddComponent<MeshRenderer>(filter.gameObject) : filter.gameObject.AddComponent<MeshRenderer>();
                    var fresh = CreateMeshForRoom(geometry, room, filter.transform);
                    temporary.Add(fresh);
                    string meshName = "Room" + (room + 1).ToString("00") + "_SurfaceReadability";
                    fresh.name = meshName;
                    var destination = filter.sharedMesh;
                    if (!destination) destination = AssetDatabase.LoadAssetAtPath<Mesh>(Folder + "/" + meshName + ".asset");
                    if (!destination)
                    {
                        destination = new Mesh { name = meshName };
                        AssetDatabase.CreateAsset(destination, Folder + "/" + meshName + ".asset");
                    }
                    else reused++;
                    UpdateMeshContents(destination, fresh, recordUndo);
                    if (recordUndo) Undo.RecordObjects(new Object[] { filter, renderer }, "현재 표면 메시 연결");
                    filter.sharedMesh = destination;
                    if (!renderer.sharedMaterial) renderer.sharedMaterial = material;
                    renderer.sortingOrder = 6;
                    renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
                    renderer.lightProbeUsage = LightProbeUsage.Off; renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    renderers[room] = renderer;
                    EditorUtility.SetDirty(filter); EditorUtility.SetDirty(renderer);
                    if (recordUndo && createdChunk && !createdRoot) Undo.RegisterCreatedObjectUndo(filter.gameObject, "누락된 표면 구역 표시 복구");
                }
                settings.Configure(renderers, previous);
                settings.RecordEditorBuild(geometry.topologyHash, geometry.FaceCount);
                var placedFrames = stage.GetComponentInChildren<FoundryPlacedFrameLayout>(true);
                if (placedFrames && placedFrames.AutoSyncInEditor)
                    FoundryPlacedFrameAssets.Rebuild(stage, geometry);
                observedTileHashes[stage.GetInstanceID()] = geometry.topologyHash;
                observedSources[stage.GetInstanceID()] = new SourceSnapshot(maps, stage.routeRoomStartXs, filters.Select(f => f.transform).ToArray());
                invalidatedSources.Remove(stage.GetInstanceID());
                pending.Remove(stage.GetInstanceID());
                if (recordUndo && createdRoot) Undo.RegisterCreatedObjectUndo(root.gameObject, "표면 구분 표시 추가");
                EditorUtility.SetDirty(settings);
                EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
                if (recordUndo) Undo.CollapseUndoOperations(undoGroup);
                SceneView.RepaintAll();
                return new { applied = true, updated = !createdRoot, automatic = !recordUndo, rooms = geometry.rooms,
                    slices = geometry.FaceCount, magneticSlices = geometry.MagneticFaces, neutralSlices = geometry.NeutralFaces,
                    occupiedCells = geometry.occupiedCells, reusedMeshReferences = reused, material = AssetDatabase.GetAssetPath(material),
                    savedScene = false, savedAssets = false, status = CheckStage(stage, geometry) };
            }
            finally { foreach (var mesh in temporary) if (mesh) Object.DestroyImmediate(mesh); rebuilding = false; }
        }

        /// <summary>Copy native mesh data in place, preserving object identity and asset GUID.</summary>
        public static void UpdateMeshContents(Mesh destination, Mesh prepared, bool recordUndo)
        {
            if (!destination || !prepared) throw new ArgumentNullException("표면 메시");
            if (recordUndo) Undo.RegisterCompleteObjectUndo(destination, "표면 메시 내용 갱신");
            string originalName = destination.name;
            EditorUtility.CopySerialized(prepared, destination);
            destination.name = originalName;
            EditorUtility.SetDirty(destination);
        }

        [MenuItem("Tools/자기창/화면/지형 표면 구분 설정")]
        private static void SelectSettings()
        {
            var settings = Object.FindFirstObjectByType<FoundrySurfaceReadability>();
            if (!settings) throw new InvalidOperationException("실제 지형 표면 구분을 먼저 적용하세요.");
            Selection.activeObject = settings; EditorGUIUtility.PingObject(settings);
        }

        private static Tilemap[] ReadMaps(FoundryStageController stage)
        {
            var all = stage.GetComponentsInChildren<Tilemap>();
            var normal = all.SingleOrDefault(m => m.name == "01_Steel_NoStick");
            var magnetic = all.SingleOrDefault(m => m.name == "02_Cyan_Stickable");
            if (!normal || !magnetic || normal.GetComponent<MagneticSurface2D>() || !magnetic.GetComponent<MagneticSurface2D>() ||
                !normal.GetComponent<TilemapCollider2D>() || !magnetic.GetComponent<TilemapCollider2D>() ||
                normal.GetComponent<TilemapCollider2D>().isTrigger || magnetic.GetComponent<TilemapCollider2D>().isTrigger)
                throw new InvalidOperationException("일반/자기 부착 Tilemap의 실제 충돌 및 MagneticSurface2D 분류를 확인하세요.");
            return new[] { normal, magnetic };
        }

        /// <summary>Read ALL occupied grid cells in bounded blocks; no legacy art or meshes consulted.</summary>
        public static Geometry ReadCurrentGeometry(Tilemap[] maps, float[] roomStarts)
        {
            if (maps == null || maps.Length != 2 || maps.Any(m => !m)) throw new InvalidOperationException("일반/자기 타일맵 두 개가 필요합니다.");
            if (roomStarts == null || roomStarts.Length == 0) throw new InvalidOperationException("구역 시작점이 필요합니다.");
            for (int i = 1; i < roomStarts.Length; i++) if (roomStarts[i] <= roomStarts[i - 1]) throw new InvalidOperationException("구역 시작점 순서를 확인하세요.");
            var cells = new Dictionary<Vector2Int, byte>();
            var buffer = new TileBase[64 * 64];
            // Magnetic first, normal last: overlapping tiles conservatively remain non-magnetic.
            for (int kind = 2; kind >= 1; kind--)
            {
                var map = maps[kind - 1]; Vector3 origin = map.CellToWorld(Vector3Int.zero);
                Vector3 dx = map.CellToWorld(Vector3Int.right) - origin, dy = map.CellToWorld(Vector3Int.up) - origin;
                if ((dx - Vector3.right * .5f).sqrMagnitude > .000001f || (dy - Vector3.up * .5f).sqrMagnitude > .000001f ||
                    Mathf.Abs(origin.x * 2f - Mathf.Round(origin.x * 2f)) > .001f || Mathf.Abs(origin.y * 2f - Mathf.Round(origin.y * 2f)) > .001f)
                    throw new InvalidOperationException("회전 없는 0.5m 격자만 지원합니다. 타일맵은 변경하지 않았습니다.");
                var bounds = map.cellBounds;
                if (bounds.size.z > 1 || (bounds.size.z == 1 && bounds.zMin != 0)) throw new InvalidOperationException("2D 지형 타일의 Z는 0이어야 합니다.");
                int ox = Mathf.RoundToInt(origin.x * 2f), oy = Mathf.RoundToInt(origin.y * 2f);
                for (int y = bounds.yMin; y < bounds.yMax; y += 64)
                for (int x = bounds.xMin; x < bounds.xMax; x += 64)
                {
                    int width = Mathf.Min(64, bounds.xMax - x), height = Mathf.Min(64, bounds.yMax - y);
                    int count = map.GetTilesBlockNonAlloc(new BoundsInt(x, y, 0, width, height, 1), buffer);
                    for (int i = 0; i < count; i++) if (buffer[i])
                        cells[new Vector2Int(ox + x + i % width, oy + y + i / width)] = (byte)kind;
                }
            }
            var data = new Geometry { occupiedCells = cells.Count, rooms = roomStarts.Length };
            data.occupied.UnionWith(cells.Keys);
            ulong sum = 0, xor = 0;
            foreach (var cell in cells.OrderBy(p => p.Key.y).ThenBy(p => p.Key.x))
            {
                ulong hash = Mix((((ulong)(uint)cell.Key.x << 32) | (uint)cell.Key.y) ^ unchecked(cell.Value * 0x9e3779b97f4a7c15UL));
                unchecked { sum += hash; xor ^= hash; }
                int room = 0; float centerX = cell.Key.x * .5f + .25f;
                for (int r = 1; r < roomStarts.Length; r++) if (centerX >= roomStarts[r]) room = r;
                Vector2 min = (Vector2)cell.Key * .5f;
                for (int side = 0; side < 4; side++)
                {
                    var outwardCell = side == 0 ? Vector2Int.down : side == 1 ? Vector2Int.up : side == 2 ? Vector2Int.left : Vector2Int.right;
                    if (cells.ContainsKey(cell.Key + outwardCell)) continue;
                    Vector2 inward = -(Vector2)outwardCell;
                    Vector2 a = side == 1 ? min + Vector2.up * .5f : side == 3 ? min + Vector2.right * .5f : min;
                    Vector2 b = a + (side < 2 ? Vector2.right : Vector2.up) * .5f;
                    data.slices.Add(new Slice { a = a + inward * Inset, b = b + inward * Inset, inward = inward,
                        magnetic = cell.Value == 2, room = room, key = new FaceKey(cell.Key.x, cell.Key.y, side) });
                }
            }
            data.topologyHash = cells.Count + ":" + sum.ToString("x16") + ":" + xor.ToString("x16") + ":" +
                string.Join(",", roomStarts.Select(x => x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
            return data;
        }
        private static ulong Mix(ulong value)
        {
            unchecked { value ^= value >> 30; value *= 0xbf58476d1ce4e5b9UL; value ^= value >> 27; value *= 0x94d049bb133111ebUL; return value ^ (value >> 31); }
        }

        public static Mesh CreateMeshForRoom(Geometry geometry, int room, Transform coordinates)
        {
            if (geometry == null || !coordinates || room < 0 || room >= geometry.rooms) throw new ArgumentException("표면 구역 생성 인자를 확인하세요.");
            var vertices = new List<Vector3>(); var uv = new List<Vector2>(); var flags = new List<Vector2>(); var triangles = new List<int>();
            foreach (var s in geometry.slices.Where(s => s.room == room))
            {
                int index = vertices.Count;
                foreach (Vector2 p in new[] { s.a, s.b, s.b + s.inward * Depth, s.a + s.inward * Depth })
                    vertices.Add(coordinates.InverseTransformPoint(new Vector3(p.x, p.y, 0f)));
                bool horizontal = Mathf.Abs(s.inward.y) > .5f;
                float alongA = horizontal ? s.a.x : s.a.y, alongB = horizontal ? s.b.x : s.b.y;
                uv.Add(new Vector2(alongA, 0f)); uv.Add(new Vector2(alongB, 0f)); uv.Add(new Vector2(alongB, Depth)); uv.Add(new Vector2(alongA, Depth));
                for (int i = 0; i < 4; i++) flags.Add(new Vector2(s.magnetic ? 1f : 0f, s.inward.y < -.5f ? 1f : 0f));
                triangles.AddRange(new[] { index, index + 1, index + 2, index, index + 2, index + 3 });
            }
            var mesh = new Mesh { indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(vertices); mesh.SetUVs(0, uv); mesh.SetUVs(1, flags); mesh.SetTriangles(triangles, 0); mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Bidirectional comparison catches both stale markings and newly added, unmarked platforms.</summary>
        public static Coverage CompareGeometry(Geometry expected, MeshFilter[] filters)
        {
            var faces = expected.slices.ToDictionary(s => s.key);
            var seen = new HashSet<FaceKey>();
            var report = new Coverage { expectedFaces = faces.Count };
            foreach (var filter in filters)
            {
                if (!filter || !filter.sharedMesh) { report.malformedFaces++; continue; }
                var vertices = filter.sharedMesh.vertices; var flags = filter.sharedMesh.uv2;
                if (vertices.Length % 4 != 0 || flags.Length != vertices.Length) { report.malformedFaces++; continue; }
                for (int i = 0; i < vertices.Length; i += 4)
                {
                    report.actualFaces++;
                    Vector2 a = filter.transform.TransformPoint(vertices[i]), b = filter.transform.TransformPoint(vertices[i + 1]);
                    Vector2 c = filter.transform.TransformPoint(vertices[i + 3]);
                    Vector2 inward = (c - a).normalized;
                    int side = Mathf.Abs(inward.y) > .5f ? (inward.y > 0f ? 0 : 1) : (inward.x > 0f ? 2 : 3);
                    Vector2 center = (a + b) * .5f + inward * (.25f - Inset);
                    var key = new FaceKey(Mathf.FloorToInt(center.x * 2f), Mathf.FloorToInt(center.y * 2f), side);
                    if (!seen.Add(key)) report.duplicateFaces++;
                    if (!faces.TryGetValue(key, out var wanted)) { report.obsoleteFaces++; continue; }
                    if ((flags[i].x > .5f) != wanted.magnetic) report.wrongKinds++;
                    if (Vector2.Distance(a, wanted.a) > .003f || Vector2.Distance(b, wanted.b) > .003f ||
                        Vector2.Distance(c, wanted.a + wanted.inward * Depth) > .003f ||
                        Vector2.Distance(filter.transform.TransformPoint(vertices[i + 2]), wanted.b + wanted.inward * Depth) > .003f)
                        report.malformedFaces++;
                }
            }
            report.missingFaces = faces.Keys.Count(key => !seen.Contains(key));
            return report;
        }

        [CliCommand("foundry_surface_readability_checks", "Read-only bidirectional coverage: ALL live exposed collision faces versus stored meshes. Detects added/missing platforms, stale/deleted faces, changed magnetic kinds and malformed geometry.")]
        public static object Check()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            return CheckStage(stage, null);
        }
        private static object CheckStage(FoundryStageController stage, Geometry ready)
        {
            var root = stage ? stage.transform.Find(RootName) : null;
            if (!root) return new { applied = false, passed = false, allPass = false };
            var geometry = ready ?? ReadCurrentGeometry(ReadMaps(stage), stage.routeRoomStartXs);
            var filters = root.GetComponentsInChildren<MeshFilter>(true);
            var coverage = CompareGeometry(geometry, filters);
            var shader = Shader.Find(ShaderName);
            var errors = shader ? ShaderUtil.GetShaderMessages(shader).Where(m => m.severity.ToString() == "Error").Select(m => m.message).ToArray() : new[] { "Missing surface shader" };
            var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            int colliders = root.GetComponentsInChildren<Collider2D>(true).Length;
            bool persistent = filters.All(f => f.sharedMesh && AssetDatabase.Contains(f.sharedMesh)) && renderers.All(r => r.sharedMaterial && AssetDatabase.Contains(r.sharedMaterial));
            bool foregroundOnly = renderers.All(r => r.sortingOrder == 6 && r.transform.IsChildOf(root) && r.sharedMaterial && r.sharedMaterial.shader == shader);
            var settings = root.GetComponent<FoundrySurfaceReadability>();
            bool passed = filters.Length == geometry.rooms && renderers.Length == geometry.rooms && coverage.passed &&
                colliders == 0 && persistent && foregroundOnly && errors.Length == 0;
            return new { applied = true, passed, allPass = passed, rooms = filters.Length, coverage,
                magneticFaces = geometry.MagneticFaces, normalFaces = geometry.NeutralFaces, occupiedCells = geometry.occupiedCells,
                interiorSamples = coverage.actualFaces * 4, outsideSamples = coverage.obsoleteFaces + coverage.malformedFaces,
                falseMagneticSamples = coverage.wrongKinds, falseNeutralSamples = coverage.wrongKinds,
                addedColliders = colliders, persistent, foregroundOnly, replacedRenderers = settings ? settings.ReplacedRendererCount : 0,
                automatic = settings && settings.AutoRebuildInEditor && settings.EditorRebuildBound,
                updatePending = pending.ContainsKey(stage.GetInstanceID()), shaderErrors = errors, sceneDirty = stage.gameObject.scene.isDirty };
        }

        private static void OnTilesChanged(Tilemap map, Tilemap.SyncTile[] changes)
        {
            // Keep the last edit notification even if Play was already clicked;
            // the ExitingEditMode boundary still has to flush that edit.
            if (rebuilding || EditorApplication.isPlaying || !map ||
                (map.name != "01_Steel_NoStick" && map.name != "02_Cyan_Stickable") || EditorSceneManager.IsPreviewScene(map.gameObject.scene)) return;
            var stage = map.GetComponentInParent<FoundryStageController>();
            Queue(stage, true);
        }
        private static void OnUndoRedo()
        {
            if (rebuilding || EditorApplication.isPlayingOrWillChangePlaymode) return;
            foreach (var settings in Object.FindObjectsByType<FoundrySurfaceReadability>(FindObjectsSortMode.None))
                if (!EditorSceneManager.IsPreviewScene(settings.gameObject.scene)) Queue(settings.GetComponentInParent<FoundryStageController>(), false);
        }
        private static UndoPropertyModification[] OnSourceModified(UndoPropertyModification[] modifications)
        {
            if (rebuilding || EditorApplication.isPlayingOrWillChangePlaymode) return modifications;
            foreach (var modification in modifications)
            {
                var value = modification.currentValue;
                if (value == null || !value.target) continue;
                if (value.target is FoundryStageController stage && value.propertyPath.StartsWith("routeRoomStartXs", StringComparison.Ordinal))
                    Queue(stage, false);
                else if (value.target is FoundrySurfaceReadability settings && value.propertyPath == nameof(FoundrySurfaceReadability.AutoRebuildInEditor))
                    Queue(settings.GetComponentInParent<FoundryStageController>(), false, settings.AutoRebuildInEditor);
                else if (value.target is Transform || value.target is Grid || value.target is Tilemap)
                {
                    var component = (Component)value.target;
                    foreach (var observed in observedSources.Values)
                        if (observed.maps.Any(map => map && (map.transform == component.transform || map.transform.IsChildOf(component.transform))) ||
                            observed.surfaceTransforms.Any(t => t && (t == component.transform || t.IsChildOf(component.transform))))
                        {
                            var map = observed.maps.FirstOrDefault(m => m);
                            if (map) Queue(map.GetComponentInParent<FoundryStageController>(), false);
                        }
                }
            }
            return modifications;
        }
        private static void Queue(FoundryStageController stage, bool tileEvent, bool verifyAfterLoad = false)
        {
            if (!stage || !stage.gameObject.scene.path.EndsWith("/IronFoundry.unity")) return;
            var root = stage.transform.Find(RootName); var settings = root ? root.GetComponent<FoundrySurfaceReadability>() : null;
            // Existing scenes opt in only after the explicit first migration/rebuild.
            if (!settings || !settings.EditorRebuildBound) return;
            int id = stage.GetInstanceID();
            // Remember edits while automatic rebuilding is disabled. Re-enabling
            // must not reuse a clean cache just because the tile bounds match.
            invalidatedSources.Add(id);
            if (!settings.AutoRebuildInEditor) return;
            if (!pending.TryGetValue(id, out var item)) pending[id] = item = new Pending { stage = stage };
            item.due = EditorApplication.timeSinceStartup + .7; item.tileEvent |= tileEvent; item.verifyAfterLoad |= verifyAfterLoad;
        }
        private static void Tick()
        {
            if (rebuilding || pending.Count == 0 || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            var item = pending.Values.FirstOrDefault(p => EditorApplication.timeSinceStartup >= p.due);
            if (item == null) return;
            if (!item.stage) { foreach (int dead in pending.Where(p => !p.Value.stage).Select(p => p.Key).ToArray()) pending.Remove(dead); return; }
            ProcessPending(item);
        }
        // Shared by the delayed callback and synchronous save/play boundaries.
        private static void ProcessPending(Pending item, bool boundary = false)
        {
            int id = item.stage.GetInstanceID(); bool hadPending = pending.Remove(id) || invalidatedSources.Contains(id);
            var root = item.stage.transform.Find(RootName); var settings = root ? root.GetComponent<FoundrySurfaceReadability>() : null;
            if (!settings || !settings.AutoRebuildInEditor || !settings.EditorRebuildBound) return;
            try
            {
                var filters = root.GetComponentsInChildren<MeshFilter>(true);
                var source = new SourceSnapshot(ReadMaps(item.stage), item.stage.routeRoomStartXs, filters.Select(f => f.transform).ToArray());
                observedSources.TryGetValue(id, out var observed);
                if (boundary && !RequiresTopologyRead(observed, source, hadPending))
                {
                    unchangedBoundarySkips++;
                    return;
                }
                // Missing snapshots require verification, including Play pressed
                // before the initial delayed scene-load callback has run.
                item.verifyAfterLoad |= observed == null;
                automaticGeometryReads++;
                var geometry = ReadCurrentGeometry(source.maps, source.roomStarts);
                // Undo of the manual regenerate command must remain an Undo: only
                // rederive after an actual topology change, without touching Redo.
                observedTileHashes.TryGetValue(id, out string previous);
                if (!ShouldProcessTopology(previous, geometry.topologyHash, item.tileEvent, item.verifyAfterLoad,
                    observed != null && !observed.SameSurfacePlacement(source)))
                {
                    observedSources[id] = source;
                    invalidatedSources.Remove(id);
                    return;
                }
                if (geometry.topologyHash == settings.BuiltTopologyHash && CompareGeometry(geometry, filters).passed)
                {
                    observedTileHashes[id] = geometry.topologyHash;
                    observedSources[id] = source;
                    invalidatedSources.Remove(id);
                    return;
                }
                RebuildStage(item.stage, false, geometry);
            }
            catch (Exception exception)
            {
                // A failed validation/rebuild must be retried at the next
                // boundary, even when a tile callback is no longer pending.
                observedSources.Remove(id);
                Debug.LogWarning("표면 자동 갱신을 중단했습니다. 현재 타일은 보존됩니다. 수동 다시 생성으로 확인하세요.\n" + exception.Message, settings);
            }
        }
        internal static bool RequiresTopologyRead(SourceSnapshot observed, SourceSnapshot current, bool hasPending) =>
            hasPending || observed == null || !observed.Matches(current);
        /// <summary>Pure guard: a Mesh-only Undo never masquerades as a new tile edit.</summary>
        public static bool ShouldProcessTopology(string previouslyObserved, string current, bool tileEvent, bool verifyAfterLoad, bool placementChanged = false) =>
            verifyAfterLoad || placementChanged || (!string.IsNullOrEmpty(previouslyObserved) ? previouslyObserved != current : tileEvent);

        [CliCommand("foundry_surface_startup_cache_status", "Read-only surface startup cache counters. Does not read tile contents or change scenes/assets.")]
        public static object StartupCacheStatus() => new { automaticGeometryReads, unchangedBoundarySkips,
            verifiedStages = observedSources.Count, pendingStages = pending.Count, invalidatedStages = invalidatedSources.Count };

        private static void FlushAtBoundary(FoundryStageController stage)
        {
            int id = stage.GetInstanceID();
            // Preserve the queued reason and flush it even before its debounce
            // time. Clean stages need only a source snapshot comparison.
            if (!pending.TryGetValue(id, out var item)) item = new Pending { stage = stage, tileEvent = true };
            ProcessPending(item, true);
        }

        private static FoundrySurfaceReadability[] BoundSettings() => Object.FindObjectsByType<FoundrySurfaceReadability>(FindObjectsSortMode.None)
            .Where(s => s.EditorRebuildBound && !EditorUtility.IsPersistent(s) && !EditorSceneManager.IsPreviewScene(s.gameObject.scene) &&
                s.gameObject.scene.path.EndsWith("/IronFoundry.unity")).ToArray();
        private static void QueueLoadedScenes()
        {
            if (rebuilding || EditorApplication.isPlayingOrWillChangePlaymode) return;
            var settingsInScenes = BoundSettings();
            var liveIds = new HashSet<int>(settingsInScenes.Select(s => s.GetComponentInParent<FoundryStageController>()).Where(s => s).Select(s => s.GetInstanceID()));
            foreach (int id in observedSources.Keys.Where(id => !liveIds.Contains(id)).ToArray())
            {
                observedSources.Remove(id);
                observedTileHashes.Remove(id);
            }
            foreach (int id in pending.Keys.Where(id => !liveIds.Contains(id)).ToArray()) pending.Remove(id);
            invalidatedSources.RemoveWhere(id => !liveIds.Contains(id));
            foreach (var settings in settingsInScenes) Queue(settings.GetComponentInParent<FoundryStageController>(), false, true);
        }
        private static void BeforeSceneSave(UnityEngine.SceneManagement.Scene scene, string path)
        {
            if (rebuilding || EditorApplication.isPlayingOrWillChangePlaymode || EditorSceneManager.IsPreviewScene(scene)) return;
            foreach (var settings in BoundSettings().Where(s => s.gameObject.scene == scene))
            {
                var stage = settings.GetComponentInParent<FoundryStageController>();
                if (!stage) continue;
                if (settings.AutoRebuildInEditor) FlushAtBoundary(stage);
                // Save only owned derived mesh assets, not unrelated dirty assets.
                // Automatic regeneration being off does not prevent an explicit
                // manual regeneration from being saved by the user's Ctrl+S.
                foreach (var renderer in settings.SurfaceRenderers)
                {
                    var mesh = renderer ? renderer.GetComponent<MeshFilter>()?.sharedMesh : null;
                    if (mesh && AssetDatabase.Contains(mesh)) AssetDatabase.SaveAssetIfDirty(mesh);
                }
            }
        }
        private static void BeforePlay(PlayModeStateChange state)
        {
            // Scene reload can replace native objects without resetting statics
            // when domain reload is disabled. Warm the new edit scene once.
            if (state == PlayModeStateChange.EnteredEditMode) { QueueLoadedScenes(); return; }
            if (state != PlayModeStateChange.ExitingEditMode || rebuilding) return;
            foreach (var settings in BoundSettings())
            {
                if (!settings.AutoRebuildInEditor) continue;
                var stage = settings.GetComponentInParent<FoundryStageController>();
                if (stage) FlushAtBoundary(stage);
            }
        }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = path.Substring(0, path.LastIndexOf('/')); EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(path.LastIndexOf('/') + 1));
        }
    }

    [CustomEditor(typeof(FoundrySurfaceReadability))]
    internal sealed class FoundrySurfaceReadabilityInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var settings = (FoundrySurfaceReadability)target;
            EditorGUILayout.HelpBox(settings.EditorRebuildBound
                ? "타일 편집 후 0.7초 동안 멈추면 표시를 갱신합니다. 기다리지 않고 저장·Play해도 진입 전에 갱신합니다. 자동 갱신은 파생 표시만 바꾸며 타일 Undo/Redo와 메시 에셋 GUID를 유지합니다."
                : "아래 버튼으로 한 번 다시 생성하면 현재 타일 기반 자동 갱신이 연결됩니다.", MessageType.Info);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button("현재 타일 기준 표면 표시 다시 생성")) FoundrySurfaceReadabilityPass.Apply();
            if (GUILayout.Button("표면 누락·잘못된 부착 표시 검사"))
            {
                var result = FoundrySurfaceReadabilityPass.Check();
                Debug.Log(result);
            }
            EditorGUILayout.HelpBox("씬과 변경된 메시 에셋은 확인 후 저장하세요. 이 버튼은 씬을 자동 저장하지 않습니다.", MessageType.None);
        }
    }
}
