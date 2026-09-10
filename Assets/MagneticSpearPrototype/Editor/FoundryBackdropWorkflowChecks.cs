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
    public static class FoundryBackdropWorkflowChecks
    {
        [CliCommand("foundry_background_workflow_checks", "Exercise manual placement, registration, tile-roof reconnection and parallax seam edits only in an isolated preview scene. No user scene, asset or camera changes.")]
        public static object Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play for isolated editor checks.");
            var originalScene = SceneManager.GetActiveScene(); bool originalDirty = originalScene.isDirty;
            int originalRoots = originalScene.rootCount;
            var preview = EditorSceneManager.NewPreviewScene();
            var results = new List<object>(); var failures = new List<string>();
            var sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 2, 2), Vector2.one * .5f, 1f);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            var tile = ScriptableObject.CreateInstance<Tile>(); tile.hideFlags = HideFlags.HideAndDontSave; tile.sprite = sprite;
            void Check(string name, bool passed)
            { results.Add(new { name, passed }); if (!passed) failures.Add(name); }
            try
            {
                var root = Node(preview, FoundryBackdropDepthLayout.RootName);
                var district = Node(preview, "격리 검사 구역", root.transform);
                var layer = Node(preview, "01 · 뒤쪽 도시", district.transform);
                var renderer = Picture(preview, "Original", layer.transform, sprite);
                renderer.transform.position = new Vector3(5f, 2f, 0);
                var layout = root.AddComponent<FoundryBackdropDepthLayout>(); layout.Configure();
                var entry = layout.Entries.Single(); var authoredPosition = entry.authoredLocalPosition; var authoredScale = entry.authoredLocalScale;
                layout.BeginManualEdit(); renderer.transform.position += new Vector3(.5f, .25f, 0); renderer.transform.localScale *= 1.15f;
                Vector3 manualPosition = renderer.transform.position, manualScale = renderer.transform.localScale;
                layout.Refresh();
                Check("직접 이동·크기를 명시적 Refresh도 원복하지 않음", Near(renderer.transform.position, manualPosition) && Near(renderer.transform.localScale, manualScale));
                layout.CommitManualEdits(); layout.Refresh();
                Check("확정 후 시각적 크기 유지 및 원본 authored 보존", Near(renderer.transform.position, manualPosition) && Near(renderer.transform.localScale, manualScale) &&
                    entry.authoredLocalPosition == authoredPosition && entry.authoredLocalScale == authoredScale && !layout.HasPendingManualEdits);
                renderer.gameObject.SetActive(false); var inactivePosition = renderer.transform.position;
                layout.CommitManualEdits(); layout.Refresh();
                Check("기존 비활성 원본 배치 유지", renderer.transform.position == inactivePosition && layout.Entries.Contains(entry));
                renderer.gameObject.SetActive(true);
                var added = Picture(preview, "새 배경 · 복제 (1)", layer.transform, sprite);
                Check("등록되지 않은 새 배경 검사에 포함", layout.InspectRegistration().unregisteredActive == 1);
                var registration = layout.RebuildRegistration();
                Check("구분점이 있는 복제 이름도 접지 대상 등록", registration.added == 1 && layout.Entries.Single(e => e.renderer == added).scaleSilhouette);
                Object.DestroyImmediate(added.gameObject);
                Check("삭제된 참조를 검사에서 누락하지 않음", layout.InspectRegistration().missingReferences == 1);
                Check("재등록으로 삭제된 참조 정리", layout.RebuildRegistration().removed == 1 && layout.InspectRegistration().Valid);
                var finish = Node(preview, "연결교 마감 · 기존 철골", renderer.transform);
                Picture(preview, "마감 끝", finish.transform, sprite);
                var saved = Picture(preview, "보관중인 신규 원본", layer.transform, sprite); saved.gameObject.SetActive(false);
                Check("마감 자식과 비활성 신규 보관물 제외", layout.RebuildRegistration().added == 0 && layout.InspectRegistration().Valid);

                var grid = Node(preview, "격리 타일 격자").AddComponent<Grid>(); grid.cellSize = new Vector3(.5f, .5f, 1);
                var map = Node(preview, "격리 타일맵", grid.transform).AddComponent<Tilemap>();
                for (int x = 0; x < 24; x++) map.SetTile(new Vector3Int(x, 0, 0), tile);
                var maps = new[] { map };
                var roofs = FoundryBackdropRoofPass.ReadRoofSpans(maps);
                Check("장식 테두리 없이 실제 타일에서 연속 지붕 추출", roofs.Count == 1 && Mathf.Abs(roofs[0].left) < .001f && Mathf.Abs(roofs[0].right - 12f) < .001f && Mathf.Abs(roofs[0].y - .5f) < .001f);
                layout.BeginManualEdit(); renderer.transform.position = new Vector3(5f, 1.18f, 0); renderer.transform.localScale = Vector3.one;
                layout.CommitManualEdits();
                var connected = FoundryBackdropRoofPass.ReconnectLayout(layout, maps);
                Check("현재 지붕에 재연결", connected.mounted == 1 && entry.roofMounted && Mathf.Abs(renderer.bounds.min.y - .18f) < .002f);
                map.ClearAllTiles(); for (int x = 0; x < 24; x++) map.SetTile(new Vector3Int(x, 2, 0), tile);
                var moved = FoundryBackdropRoofPass.ReconnectLayout(layout, maps);
                Check("타일 수정 뒤 지붕 높이 갱신", moved.mounted == 1 && Mathf.Abs(entry.roofY - 1.5f) < .001f && Mathf.Abs(renderer.bounds.min.y - 1.18f) < .002f);
                var repeatPosition = renderer.transform.position; var repeatScale = renderer.transform.localScale;
                FoundryBackdropRoofPass.ReconnectLayout(layout, maps);
                Check("지붕 재연결 반복 실행 비누적", Near(renderer.transform.position, repeatPosition) && Near(renderer.transform.localScale, repeatScale));
                map.ClearAllTiles(); var noRoofPosition = renderer.transform.position; var noRoofScale = renderer.transform.localScale;
                var missingRoof = FoundryBackdropRoofPass.ReconnectLayout(layout, maps); layout.Refresh();
                Check("지붕 없음은 경고하고 수동 위치·활성 보존", missingRoof.retainedManual == 1 && missingRoof.warnings.Length == 1 && renderer.gameObject.activeSelf &&
                    Near(renderer.transform.position, noRoofPosition) && Near(renderer.transform.localScale, noRoofScale) && !entry.roofMounted);

                // Real scene regression: 15.3 + .35 + .35 can exceed 16 by
                // float rounding, although both rendered boundaries are correct.
                bool exactFits = true;
                foreach (float roofWidth in new[] { 16f, 24f })
                {
                    map.ClearAllTiles();
                    for (int x = 0; x < Mathf.RoundToInt(roofWidth * 2f); x++) map.SetTile(new Vector3Int(x, 0, 0), tile);
                    layout.BeginManualEdit();
                    renderer.transform.position = new Vector3(roofWidth * .5f, 1.18f, 0);
                    renderer.transform.localScale = new Vector3((roofWidth - .7f) * .5f, 1f, 1f);
                    layout.CommitManualEdits();
                    var fit = FoundryBackdropRoofPass.ReconnectLayout(layout, maps);
                    exactFits &= fit.mounted == 1 && fit.warnings.Length == 0 && entry.roofMounted &&
                        Mathf.Abs(renderer.bounds.min.x - .35f) < .002f && Mathf.Abs(renderer.bounds.max.x - (roofWidth - .35f)) < .002f;
                }
                Check("15.3m·23.3m 이미지의 정확한 지붕 폭 float 경계 허용", exactFits);
                layout.BeginManualEdit(); renderer.transform.localScale += new Vector3(.01f, 0, 0);
                layout.CommitManualEdits(); var tooWidePosition = renderer.transform.position; var tooWideScale = renderer.transform.localScale;
                var tooWide = FoundryBackdropRoofPass.ReconnectLayout(layout, maps);
                Check("허용오차를 넘어선 실제 폭 초과는 거부·보존", tooWide.mounted == 0 && tooWide.retainedManual == 1 && tooWide.warnings.Length == 1 &&
                    Near(renderer.transform.position, tooWidePosition) && Near(renderer.transform.localScale, tooWideScale));

                var camera = Node(preview, "격리 카메라").AddComponent<Camera>(); camera.orthographic = true; camera.orthographicSize = 5; camera.aspect = 16f / 9f; camera.enabled = false;
                var cameraPosition = camera.transform.position; float cameraSize = camera.orthographicSize;
                var parallaxRoot = Node(preview, "격리 원경"); var backdrop = parallaxRoot.AddComponent<FoundryBackdropLayers>();
                var pictures = Enumerable.Range(0, 27).Select(i => Picture(preview, "원경 " + i, parallaxRoot.transform, sprite)).ToArray();
                backdrop.Configure(camera, pictures, new[] { sprite, sprite, sprite }, Vector2.zero, 30f);
                backdrop.UseSingleSkylineBand(true);
                backdrop.BeginManualEdit(); pictures[4].transform.position += Vector3.right * 2f; pictures[4].transform.localScale *= 1.2f;
                var editedParallax = pictures[4].transform.position; backdrop.RefreshPositions();
                Check("원경 한 장 직접 편집 보존", Near(pictures[4].transform.position, editedParallax));
                backdrop.CommitManualEdits();
                Check("원경 편집은 9장 공통 배율로 확정", Mathf.Abs(backdrop.GetManualLayerScale(0) - 1.2f) < .001f && !backdrop.HasPendingManualEdits &&
                    pictures.Take(9).All(p => Near(p.transform.localScale, pictures[0].transform.localScale)));
                bool seams = true;
                for (int i = 0; i < 27; i++) if (i % 3 != 2) seams &= Mathf.Abs(pictures[i].bounds.max.x - pictures[i + 1].bounds.min.x) < .01f;
                for (int i = 0; i < 27; i++) if (i % 9 < 6) seams &= Mathf.Abs(pictures[i].bounds.max.y - pictures[i + 3].bounds.min.y) < .01f;
                Check("27장 수평·수직 연결선 틈 없음", seams);
                backdrop.BeginManualEdit(); pictures[0].transform.position += Vector3.right; pictures[1].transform.position += Vector3.left;
                var conflict0 = pictures[0].transform.position; var conflict1 = pictures[1].transform.position; var common = backdrop.GetManualLayerOffset(0);
                bool rejected = false; try { backdrop.CommitManualEdits(); } catch (InvalidOperationException) { rejected = true; }
                Check("충돌하는 여러 원경 편집은 부분 확정 없이 보존", rejected && pictures[0].transform.position == conflict0 && pictures[1].transform.position == conflict1 && common == backdrop.GetManualLayerOffset(0));
                Check("격리 카메라·원본 이미지 불변", camera.transform.position == cameraPosition && camera.orthographicSize == cameraSize && pictures.All(p => p.sprite == sprite));
            }
            catch (Exception e) { failures.Add(e.ToString()); }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview); Object.DestroyImmediate(tile); Object.DestroyImmediate(sprite);
            }
            Check("사용자 씬 활성·루트 수·dirty 불변", SceneManager.GetActiveScene() == originalScene && originalScene.rootCount == originalRoots && originalScene.isDirty == originalDirty);
            return new { passed = failures.Count == 0, tests = results.Count, results = results.ToArray(), failures = failures.ToArray(),
                scope = "Hidden disposable preview-scene objects only; no assets, user tiles, colliders or cameras modified." };
        }
        private static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < .000004f;
        private static GameObject Node(Scene scene, string name, Transform parent = null)
        {
            var node = EditorUtility.CreateGameObjectWithHideFlags(name, HideFlags.HideAndDontSave);
            SceneManager.MoveGameObjectToScene(node, scene);
            if (parent) node.transform.SetParent(parent, false);
            return node;
        }
        private static SpriteRenderer Picture(Scene scene, string name, Transform parent, Sprite sprite)
        {
            var renderer = Node(scene, name, parent).AddComponent<SpriteRenderer>(); renderer.sprite = sprite; return renderer;
        }
    }
}
