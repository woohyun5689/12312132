using System;
using System.Collections.Generic;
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
    public static class FoundrySurfaceEditingChecks
    {
        [CliCommand("foundry_surface_editing_checks", "Isolated preview-scene tests of current-tile surface generation: new/deleted platforms, normal/magnetic swaps, missing coverage, stable mesh identity, Undo/Redo and legacy renderer restoration. Does not change user scenes or assets.")]
        public static object Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play for isolated surface editing checks.");
            var userScene = SceneManager.GetActiveScene(); bool userDirty = userScene.isDirty; int userRoots = userScene.rootCount;
            var stateTrace = new List<object>(); string firstDirtyAt = userDirty ? "already dirty on entry" : null;
            void Trace(string phase)
            {
                var active = SceneManager.GetActiveScene();
                if (!userDirty && userScene.isDirty && firstDirtyAt == null) firstDirtyAt = phase;
                stateTrace.Add(new { phase, userDirty = userScene.isDirty, userRoots = userScene.rootCount,
                    activePath = active.path, activeName = active.name, activeHandle = active.handle });
            }
            Trace("entry");
            const string assetFolder = "Assets/MagneticSpearPrototype/Data/IronFoundry/SurfaceReadability";
            var assetGuidsBefore = AssetDatabase.IsValidFolder(assetFolder) ? AssetDatabase.FindAssets("t:Mesh", new[] { assetFolder }).OrderBy(x => x).ToArray() : Array.Empty<string>();
            var preview = EditorSceneManager.NewPreviewScene();
            Trace("after NewPreviewScene");
            // Dedicated active context while tracing native Mesh Undo bookkeeping;
            // all actual tile/mesh fixtures remain in the isolated preview scene.
            var undoScratch = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            Trace("after NewScene additive");
            SceneManager.SetActiveScene(undoScratch);
            Trace("after SetActiveScene scratch");
            var temporaryMeshes = new List<Mesh>(); var results = new List<object>(); var failures = new List<string>();
            var tile = ScriptableObject.CreateInstance<Tile>(); tile.hideFlags = HideFlags.HideAndDontSave;
            Mesh destination = null; int isolatedUndoGroup = -1;
            void Test(string name, bool passed)
            {
                Trace("test: " + name);
                var active = SceneManager.GetActiveScene();
                results.Add(new { name, passed, userSceneDirty = userScene.isDirty, activePath = active.path, activeName = active.name });
                if (!passed) failures.Add(name);
            }
            try
            {
                var grid = Node(preview, "격리 0.5m 격자").AddComponent<Grid>(); grid.cellSize = new Vector3(.5f, .5f, 1f);
                var normal = Node(preview, "01_Steel_NoStick", grid.transform).AddComponent<Tilemap>();
                var magnetic = Node(preview, "02_Cyan_Stickable", grid.transform).AddComponent<Tilemap>();
                var maps = new[] { normal, magnetic }; float[] starts = { 0f };
                var surface = Node(preview, "격리 표면"); surface.transform.position = new Vector3(3f, -4f, 0f);
                var filter = surface.AddComponent<MeshFilter>(); surface.AddComponent<MeshRenderer>();
                var filters = new[] { filter };
                destination = new Mesh { name = "격리 GUID 보존 대용 · 동일 Mesh 객체" }; filter.sharedMesh = destination;
                Trace("after fixture nodes and Mesh binding");
                int identity = destination.GetInstanceID();
                void Build(FoundrySurfaceReadabilityPass.Geometry data, bool undo = false)
                {
                    var prepared = FoundrySurfaceReadabilityPass.CreateMeshForRoom(data, 0, filter.transform); temporaryMeshes.Add(prepared);
                    FoundrySurfaceReadabilityPass.UpdateMeshContents(destination, prepared, undo);
                }
                normal.SetTile(new Vector3Int(0, 0, 0), tile); normal.SetTile(new Vector3Int(1, 0, 0), tile);
                Trace("after first preview tile writes");
                var first = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(maps, starts);
                Trace("after first topology read"); Build(first); Trace("after first Mesh copy");
                Test("이웃한 실제 타일에서 외부 6면만 생성 · 내부 경계 제외", first.occupiedCells == 2 && first.FaceCount == 6 && first.NeutralFaces == 6 && FoundrySurfaceReadabilityPass.CompareGeometry(first, filters).passed);
                var transformBefore = filter.transform.localToWorldMatrix;
                normal.SetTile(new Vector3Int(10, 4, 0), tile);
                var added = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(maps, starts);
                var missing = FoundrySurfaceReadabilityPass.CompareGeometry(added, filters);
                Test("떨어진 곳에 새 발판 추가 시 기존 표시 누락 검출", missing.missingFaces == 4 && !missing.passed);
                Build(added);
                Test("새 발판 재생성 후 전면 커버리지 · 메시 참조 보존", FoundrySurfaceReadabilityPass.CompareGeometry(added, filters).passed && filter.sharedMesh.GetInstanceID() == identity && filter.transform.localToWorldMatrix == transformBefore);
                normal.SetTile(new Vector3Int(0, 0, 0), null);
                var deleted = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(maps, starts);
                var stale = FoundrySurfaceReadabilityPass.CompareGeometry(deleted, filters);
                Test("타일 삭제 시 남은 가짜 표면과 새 노출면을 동시 검출", stale.obsoleteFaces == 3 && stale.missingFaces == 1 && !stale.passed);
                Build(deleted); Test("삭제된 표면을 같은 Mesh 안에서 제거", FoundrySurfaceReadabilityPass.CompareGeometry(deleted, filters).passed && destination.GetInstanceID() == identity);
                normal.SetTile(new Vector3Int(1, 0, 0), null); magnetic.SetTile(new Vector3Int(1, 0, 0), tile);
                var magnetized = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(maps, starts);
                var wrongKind = FoundrySurfaceReadabilityPass.CompareGeometry(magnetized, filters);
                Test("일반→자기 교체 시 잘못된 4면 분류 검출", wrongKind.wrongKinds == 4 && !wrongKind.passed && deleted.topologyHash != magnetized.topologyHash);
                Build(magnetized);
                Test("일반→자기 교체 반영 및 일반 발판은 중성 유지", magnetized.MagneticFaces == 4 && magnetized.NeutralFaces == 4 && FoundrySurfaceReadabilityPass.CompareGeometry(magnetized, filters).passed);
                normal.SetTile(new Vector3Int(1, 0, 0), tile);
                var overlap = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(maps, starts);
                Test("일반/자기 타일 중첩은 보수적으로 일반 분류", overlap.MagneticFaces == 0 && overlap.NeutralFaces == 8 && overlap.topologyHash != magnetized.topologyHash);
                Build(overlap);
                magnetic.SetTile(new Vector3Int(1, 0, 0), null);
                var demagnetized = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(maps, starts);
                Test("자기→일반 교체 후 실제 노출면과 일치", FoundrySurfaceReadabilityPass.CompareGeometry(demagnetized, filters).passed && demagnetized.topologyHash == overlap.topologyHash);

                // All geometry operations read source tiles; only this fixture paints.
                int normalCount = normal.GetUsedTilesCount(), magneticCount = magnetic.GetUsedTilesCount();
                var sourceOrigin = normal.transform.localToWorldMatrix; var sourceBounds = normal.cellBounds;
                var deterministic = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(maps, starts); Build(deterministic);
                Test("반복 실행 비누적·타일 참조/범위/Transform 불변", deterministic.topologyHash == demagnetized.topologyHash && normal.GetUsedTilesCount() == normalCount &&
                    magnetic.GetUsedTilesCount() == magneticCount && normal.cellBounds == sourceBounds && normal.transform.localToWorldMatrix == sourceOrigin && destination.GetInstanceID() == identity);

                Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup(); isolatedUndoGroup = group;
                Undo.SetCurrentGroupName("격리 표면 메시 Undo 검사");
                int beforeVertices = destination.vertexCount;
                normal.SetTile(new Vector3Int(30, 7, 0), tile);
                var undoGeometry = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(maps, starts); Build(undoGeometry, true);
                Undo.FlushUndoRecordObjects(); Undo.CollapseUndoOperations(group);
                int afterVertices = destination.vertexCount;
                var sourceBeforeMeshUndo = new FoundrySurfaceReadabilityPass.SourceSnapshot(maps, starts);
                Trace("before native Undo"); Undo.PerformUndo(); Trace("after native Undo");
                Test("메시 내용 Undo는 이전 형상과 객체 정체성 복구", destination.vertexCount == beforeVertices && destination.GetInstanceID() == identity);
                Test("메시 전용 Undo는 지형 소스 캐시를 변경하지 않음", !FoundrySurfaceReadabilityPass.RequiresTopologyRead(sourceBeforeMeshUndo,
                    new FoundrySurfaceReadabilityPass.SourceSnapshot(maps, starts), false) &&
                    !FoundrySurfaceReadabilityPass.ShouldProcessTopology(undoGeometry.topologyHash, undoGeometry.topologyHash, false, false));
                Undo.PerformRedo(); Trace("after native Redo");
                Test("메시 내용 Redo는 최신 형상과 객체 정체성 복구", destination.vertexCount == afterVertices && destination.GetInstanceID() == identity && FoundrySurfaceReadabilityPass.CompareGeometry(undoGeometry, filters).passed);
                // Restore the entire fixture transaction, including Unity's
                // native scene-dirty bookkeeping. Clearing its object record
                // alone leaves the Redo state marked dirty in loaded scenes.
                Undo.RevertAllDownToGroup(group); isolatedUndoGroup = -1;
                Trace("after revert isolated native Mesh Undo group");
                Undo.ClearUndo(destination);

                normal.ClearAllTiles(); magnetic.ClearAllTiles();
                var empty = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(maps, starts); Build(empty);
                Test("모든 타일 삭제 시 이전 메시를 비우고 참조 유지", empty.FaceCount == 0 && destination.vertexCount == 0 && FoundrySurfaceReadabilityPass.CompareGeometry(empty, filters).passed && destination.GetInstanceID() == identity);
                normal.SetTile(new Vector3Int(63, 0, 0), tile); normal.SetTile(new Vector3Int(64, 0, 0), tile); normal.SetTile(new Vector3Int(0, 64, 0), tile);
                var blocks = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(maps, starts); Build(blocks);
                Test("64칸 읽기 블록 경계에서도 내부면 제외·누락 없음", blocks.occupiedCells == 3 && blocks.FaceCount == 10 && FoundrySurfaceReadabilityPass.CompareGeometry(blocks, filters).passed);
                normal.ClearAllTiles();
                for (int room = 0; room < 16; room++) normal.SetTile(new Vector3Int(room * 20 + 1, 0, 0), tile);
                var roomStarts = Enumerable.Range(0, 16).Select(i => i * 10f).ToArray();
                var allRooms = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(maps, roomStarts); bool completeRooms = true;
                for (int room = 0; room < 16; room++)
                {
                    var mesh = FoundrySurfaceReadabilityPass.CreateMeshForRoom(allRooms, room, filter.transform); temporaryMeshes.Add(mesh);
                    completeRooms &= mesh.vertexCount == 16;
                }
                Test("이전 메시와 무관하게 16구역 신규 발판을 모두 분류", completeRooms && allRooms.rooms == 16 && allRooms.FaceCount == 64);

                var legacy = Node(preview, "격리 원본 표시").AddComponent<MeshRenderer>(); legacy.enabled = true;
                var settings = surface.AddComponent<FoundrySurfaceReadability>();
                var targetRenderer = surface.GetComponent<MeshRenderer>();
                settings.Configure(new[] { targetRenderer }, new[] { legacy });
                settings.Configure(new[] { targetRenderer }, new[] { legacy });
                settings.enabled = false;
                Test("재생성 반복 후 컴포넌트 해제 시 원본 표시 복구", legacy.enabled && !targetRenderer.enabled);
                Test("표면 생성은 Collider를 추가하지 않음", surface.GetComponentsInChildren<Collider2D>(true).Length == 0);
                Test("저장·Play 경계는 타일 변경을 타이머와 무관하게 처리", FoundrySurfaceReadabilityPass.ShouldProcessTopology("before", "after", true, false));
                Test("메시만 Undo한 경우 저장·Play가 다시 생성하지 않음", !FoundrySurfaceReadabilityPass.ShouldProcessTopology("same", "same", true, false));
                Test("리로드 첫 검사는 명시적으로 바인딩된 데이터 확인 가능", FoundrySurfaceReadabilityPass.ShouldProcessTopology(null, "loaded", false, true) &&
                    !FoundrySurfaceReadabilityPass.ShouldProcessTopology(null, "undo-only", false, false));
                Test("씬 리로드 검증은 이전 지형 해시가 같아도 생략하지 않음", FoundrySurfaceReadabilityPass.ShouldProcessTopology("same", "same", false, true));

                var placementGeometry = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(maps, starts);
                Build(placementGeometry);
                bool coverageBeforeMove = FoundrySurfaceReadabilityPass.CompareGeometry(placementGeometry, filters).passed;
                var placementBefore = new FoundrySurfaceReadabilityPass.SourceSnapshot(maps, starts, new[] { filter.transform });
                var originalPlacement = filter.transform.position;
                filter.transform.position += Vector3.right * .5f;
                var placementAfter = new FoundrySurfaceReadabilityPass.SourceSnapshot(maps, starts, new[] { filter.transform });
                Test("표면 Transform만 바뀌면 같은 타일 해시라도 어긋난 표시 검사", coverageBeforeMove && FoundrySurfaceReadabilityPass.RequiresTopologyRead(placementBefore, placementAfter, false) &&
                    !FoundrySurfaceReadabilityPass.CompareGeometry(placementGeometry, filters).passed &&
                    FoundrySurfaceReadabilityPass.ShouldProcessTopology(placementGeometry.topologyHash, placementGeometry.topologyHash, false, false, !placementBefore.SameSurfacePlacement(placementAfter)));
                filter.transform.position = originalPlacement;

                var cachedSource = new FoundrySurfaceReadabilityPass.SourceSnapshot(maps, starts);
                var unchangedSource = new FoundrySurfaceReadabilityPass.SourceSnapshot(maps, starts);
                Test("변경 없는 저장·Play는 전체 타일 읽기 생략", !FoundrySurfaceReadabilityPass.RequiresTopologyRead(cachedSource, unchangedSource, false));
                Test("아직 타이머가 안 지난 편집·Undo·로드는 경계에서 즉시 처리", FoundrySurfaceReadabilityPass.RequiresTopologyRead(cachedSource, unchangedSource, true));
                Test("캐시 없는 첫 저장·Play는 현재 지형 검증", FoundrySurfaceReadabilityPass.RequiresTopologyRead(null, unchangedSource, false));

                starts[0] = .5f;
                Test("구역 시작점 배열 제자리 편집도 캐시 무효화", FoundrySurfaceReadabilityPass.RequiresTopologyRead(cachedSource,
                    new FoundrySurfaceReadabilityPass.SourceSnapshot(maps, starts), false));
                starts[0] = 0f;
                grid.transform.position = new Vector3(.5f, 0f, 0f);
                Test("타일 부모 Transform 변경은 타일 이벤트 없이 감지", FoundrySurfaceReadabilityPass.RequiresTopologyRead(cachedSource,
                    new FoundrySurfaceReadabilityPass.SourceSnapshot(maps, starts), false));
                grid.transform.position = Vector3.zero;
                grid.cellSize = new Vector3(.75f, .5f, 1f);
                Test("Grid 격자 크기 변경도 전체 지형 검사 필요", FoundrySurfaceReadabilityPass.RequiresTopologyRead(cachedSource,
                    new FoundrySurfaceReadabilityPass.SourceSnapshot(maps, starts), false));
                grid.cellSize = new Vector3(.5f, .5f, 1f);

                cachedSource = new FoundrySurfaceReadabilityPass.SourceSnapshot(maps, starts);
                EditorUtility.SetDirty(normal);
                Test("콜백 전 직렬화된 Tilemap 변경은 dirty 버전으로 감지", FoundrySurfaceReadabilityPass.RequiresTopologyRead(cachedSource,
                    new FoundrySurfaceReadabilityPass.SourceSnapshot(maps, starts), false));
                cachedSource = new FoundrySurfaceReadabilityPass.SourceSnapshot(maps, starts);
                bool tileNotification = false;
                void OnFixtureTileChanged(Tilemap map, Tilemap.SyncTile[] changes) { if (map == normal) tileNotification = true; }
                Tilemap.tilemapTileChanged += OnFixtureTileChanged;
                try { normal.SetTile(new Vector3Int(1, 0, 0), null); }
                finally { Tilemap.tilemapTileChanged -= OnFixtureTileChanged; }
                Test("범위 안 타일 삭제 직후에도 이벤트 또는 소스 버전으로 갱신", FoundrySurfaceReadabilityPass.RequiresTopologyRead(cachedSource,
                    new FoundrySurfaceReadabilityPass.SourceSnapshot(maps, starts), tileNotification));
            }
            catch (Exception exception) { failures.Add(exception.ToString()); }
            finally
            {
                Trace("cleanup entry");
                if (isolatedUndoGroup >= 0) Undo.RevertAllDownToGroup(isolatedUndoGroup);
                if (destination) Undo.ClearUndo(destination);
                Trace("after ClearUndo mesh");
                EditorSceneManager.ClosePreviewScene(preview);
                Trace("after ClosePreviewScene");
                foreach (var mesh in temporaryMeshes) if (mesh) Object.DestroyImmediate(mesh);
                if (destination) Object.DestroyImmediate(destination);
                Object.DestroyImmediate(tile);
                Trace("after destroy transient meshes/tile");
                SceneManager.SetActiveScene(userScene);
                Trace("after restore active user scene");
                EditorSceneManager.CloseScene(undoScratch, true);
                Trace("after close scratch scene");
            }
            var assetGuidsAfter = AssetDatabase.IsValidFolder(assetFolder) ? AssetDatabase.FindAssets("t:Mesh", new[] { assetFolder }).OrderBy(x => x).ToArray() : Array.Empty<string>();
            Test("기존 표면 에셋 GUID 집합 불변 · 에셋 생성 없음", assetGuidsBefore.SequenceEqual(assetGuidsAfter));
            Test("사용자 씬 활성·루트 수·dirty 불변", SceneManager.GetActiveScene() == userScene && userScene.rootCount == userRoots && userScene.isDirty == userDirty);
            return new { passed = failures.Count == 0, tests = results.Count, results = results.ToArray(), failures = failures.ToArray(),
                firstDirtyAt, stateTrace = stateTrace.ToArray(),
                scenePreservation = new { beforeActive = userScene.path, afterActive = SceneManager.GetActiveScene().path,
                    beforeRoots = userRoots, afterRoots = userScene.rootCount, beforeDirty = userDirty, afterDirty = userScene.isDirty },
                scope = "Disposable preview-scene tiles/meshes; an empty temporary active scene isolates native Mesh Undo bookkeeping. Asset GUIDs read-only; no user map, collider, camera or asset edits." };
        }
        private static GameObject Node(Scene scene, string name, Transform parent = null)
        {
            var node = EditorUtility.CreateGameObjectWithHideFlags(name, HideFlags.HideAndDontSave);
            SceneManager.MoveGameObjectToScene(node, scene); if (parent) node.transform.SetParent(parent, false); return node;
        }
    }
}
