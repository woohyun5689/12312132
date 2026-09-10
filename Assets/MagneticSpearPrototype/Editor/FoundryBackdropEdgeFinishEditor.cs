using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>
    /// Find a genuine severed member by checking alpha on BOTH sides of a source
    /// crop boundary. Close only those ends with an existing textured steel post;
    /// never hide a seam with blur, another floating facade or new collision.
    /// </summary>
    public static class FoundryBackdropEdgeFinishEditor
    {
        private const string Folder = "Assets/MagneticSpearPrototype/Data/IronFoundry/SpatialBackdropSprites";
        private const string MidPath = "Assets/MagneticSpearPrototype/Art/ImportedBackgrounds/Parallax/Catalog/IndustrialNeon/IndustrialNeon_Mid.png";
        private sealed class Pixels { public int width, height; public Color32[] rgba; }
        private sealed class Cut { public SpriteRenderer source; public bool right; public int highest; }

        private static Pixels ReadPixels(Texture2D texture, Dictionary<Texture2D, Pixels> cache)
        {
            if (cache.TryGetValue(texture, out var result)) return result;
            var copy = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                if (!ImageConversion.LoadImage(copy, File.ReadAllBytes(AssetDatabase.GetAssetPath(texture))))
                    throw new IOException("기존 배경 PNG 읽기 실패");
                result = new Pixels { width = copy.width, height = copy.height, rgba = copy.GetPixels32() };
                cache.Add(texture, result); return result;
            }
            finally { Object.DestroyImmediate(copy); }
        }

        private static List<Cut> FindCuts(FoundryBackdropDepthLayout layout)
        {
            var cache = new Dictionary<Texture2D, Pixels>();
            var result = new List<Cut>();
            foreach (var entry in layout.Entries.Where(e => e.roofMounted && e.renderer && e.renderer.enabled && e.renderer.gameObject.activeInHierarchy))
            {
                var renderer = entry.renderer;
                var sprite = renderer.sprite;
                if (!sprite || Mathf.Abs(sprite.pixelsPerUnit - 32f) > .001f) continue;
                string sourcePath = AssetDatabase.GetAssetPath(sprite.texture);
                if (sourcePath != MidPath && sourcePath != MidPath.Replace("_Mid.png", "_Near.png")) continue;
                var pixels = ReadPixels(sprite.texture, cache);
                Rect rect = sprite.rect;
                int x0 = Mathf.RoundToInt(rect.x), y0 = Mathf.RoundToInt(rect.y);
                int width = Mathf.RoundToInt(rect.width), height = Mathf.RoundToInt(rect.height);
                foreach (bool right in new[] { false, true })
                {
                    int inside = right ? x0 + width - 1 : x0;
                    int outside = inside + (right ? 1 : -1);
                    if (outside < 0 || outside >= pixels.width) continue;
                    int highest = -1, run = 0;
                    for (int y = 0; y < height; y++)
                    {
                        bool crosses = pixels.rgba[(y0 + y) * pixels.width + inside].a >= 128 &&
                            pixels.rgba[(y0 + y) * pixels.width + outside].a >= 128;
                        run = crosses ? run + 1 : 0;
                        // Isolated antialias pixels and the already buried base
                        // are not an overhead bridge/pipe requiring a support.
                        if (run >= 3 && y >= 24) highest = y;
                    }
                    if (highest >= 24) result.Add(new Cut { source = renderer, right = right, highest = highest });
                }
            }
            return result;
        }

        private static Sprite Slice(string name, Rect rect, Vector2 pivot)
        {
            string path = Folder + "/" + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (existing) return existing;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(MidPath);
            var sprite = Sprite.Create(texture, rect, pivot, 32, 0, SpriteMeshType.FullRect);
            sprite.name = name; AssetDatabase.CreateAsset(sprite, path); return sprite;
        }

        [MenuItem("Tools/자기창/화면/배경 연결교 잘린 옆끝 마감")]
        private static void MenuApply() => Apply();

        [CliCommand("foundry_finish_backdrop_cut_edges", "Back up and finish genuinely severed city-slice side edges with native Sprite slices of an existing steel post and flange. All pieces remain inside the mounted footprint; original PNGs, map, camera and gameplay are unchanged. Does not save the edited scene.")]
        public static object Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var layout = stage ? stage.GetComponentInChildren<FoundryBackdropDepthLayout>() : null;
            if (!layout || !stage.gameObject.scene.path.EndsWith("/IronFoundry.unity")) throw new InvalidOperationException("IronFoundry의 연결된 도시 배경이 필요합니다.");
            if (layout.GetComponentsInChildren<Collider2D>(true).Length != 0) throw new InvalidOperationException("충돌 없는 배경만 수정합니다.");
            var cuts = FindCuts(layout);
            var existing = layout.GetComponent<FoundryBackdropEdgeFinish>();
            var previous = existing ? existing.Joints : Array.Empty<FoundryBackdropEdgeFinish.Joint>();
            var changed = cuts.Where(c => NeedsUpdate(c, previous.FirstOrDefault(j => j.source == c.source && j.sourceRight == c.right))).ToArray();
            var obsolete = previous.Where(j => j.assembly && j.assembly.gameObject.activeSelf &&
                !cuts.Any(c => c.source == j.source && c.right == j.sourceRight)).ToArray();
            var known = new HashSet<Transform>(previous.Where(j => j.assembly).Select(j => j.assembly));
            var orphaned = layout.GetComponentsInChildren<Transform>(true).Where(t => IsAssembly(t) && t.gameObject.activeSelf && !known.Contains(t)).ToArray();
            if (changed.Length == 0 && obsolete.Length == 0 && orphaned.Length == 0) return new { applied = false, reason = "현재 잘린 끝의 위치와 크기까지 모두 마감됨", status = Check() };
            string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeBridgeEndFinish.unity");
            if (!EditorSceneManager.SaveScene(stage.gameObject.scene, backup, true)) throw new IOException("옆끝 수정 전 백업 실패");
            // Only the plain, window-free middle of the existing post repeats.
            // The top bearing stays at native size and is never stretched.
            var columnSprite = Slice("IndustrialNeon_EdgePostBody", new Rect(866, 220, 18, 60), new Vector2(.5f, 0));
            var flangeSprite = Slice("IndustrialNeon_EdgePostFlange", new Rect(862, 304, 26, 5), new Vector2(.5f, 1));
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("배경 연결교 끝을 기존 철골로 마감");
            if (!existing) existing = Undo.AddComponent<FoundryBackdropEdgeFinish>(layout.gameObject);
            Undo.RecordObject(existing, "배경 끝마감 등록");
            var joints = existing.Joints.ToList();
            var createdAssemblies = new List<GameObject>();
            int added = 0, updated = 0;
            foreach (var joint in obsolete)
            {
                Undo.RecordObject(joint.assembly.gameObject, "불필요한 기존 마감 보존");
                joint.assembly.gameObject.SetActive(false);
            }
            foreach (var orphan in orphaned)
            {
                Undo.RecordObject(orphan.gameObject, "복제된 미등록 마감 비활성 보존");
                orphan.gameObject.SetActive(false);
            }
            foreach (var cut in changed)
            {
                float ppu = cut.source.sprite.pixelsPerUnit;
                var bounds = cut.source.sprite.bounds;
                float halfFlange = flangeSprite.bounds.extents.x;
                float x = cut.right ? bounds.max.x - halfFlange : bounds.min.x + halfFlange;
                float height = Mathf.Min(cut.source.sprite.rect.height, cut.highest + 4f) / ppu;
                var joint = joints.FirstOrDefault(j => j.source == cut.source && j.sourceRight == cut.right && j.assembly && j.column && j.flange);
                bool isNew = joint == null;
                if (isNew)
                    foreach (var incomplete in joints.Where(j => j.source == cut.source && j.sourceRight == cut.right && j.assembly))
                    {
                        Undo.RecordObject(incomplete.assembly.gameObject, "불완전한 기존 마감 비활성 보존");
                        incomplete.assembly.gameObject.SetActive(false);
                    }
                var assembly = isNew ? new GameObject((cut.right ? "오른쪽" : "왼쪽") + " 연결교 마감 · 기존 철골 · 충돌 없음") : joint.assembly.gameObject;
                if (isNew) { createdAssemblies.Add(assembly); added++; }
                else { Undo.RegisterFullObjectHierarchyUndo(assembly, "변경된 배경 옆끝 재연결"); updated++; }
                assembly.SetActive(true);
                if (isNew) assembly.transform.SetParent(cut.source.transform, false);
                else if (assembly.transform.parent != cut.source.transform) Undo.SetTransformParent(assembly.transform, cut.source.transform, "옆끝 마감 부모 복원");
                assembly.transform.localRotation = Quaternion.identity;
                assembly.transform.localScale = Vector3.one;
                var basePosition = new Vector3(x, bounds.min.y, 0);
                assembly.transform.localPosition = basePosition;
                var column = isNew ? Part(assembly.transform, "기존 철골 몸통 · 지붕까지 연결", columnSprite) : joint.column;
                column.sprite = columnSprite;
                column.gameObject.SetActive(true);
                column.transform.localPosition = Vector3.zero;
                column.transform.localRotation = Quaternion.identity;
                column.transform.localScale = Vector3.one;
                column.drawMode = SpriteDrawMode.Tiled; column.tileMode = SpriteTileMode.Continuous;
                column.size = new Vector2(columnSprite.bounds.size.x, Mathf.Max(.10f, height - 2f / ppu));
                var flange = isNew ? Part(assembly.transform, "늘리지 않은 기존 상단 접합판", flangeSprite) : joint.flange;
                flange.sprite = flangeSprite;
                flange.gameObject.SetActive(true);
                flange.drawMode = SpriteDrawMode.Simple;
                flange.transform.localRotation = Quaternion.identity;
                flange.transform.localScale = Vector3.one;
                flange.transform.localPosition = Vector3.up * height;
                if (isNew)
                {
                    joint = new FoundryBackdropEdgeFinish.Joint { source = cut.source, assembly = assembly.transform,
                        column = column, flange = flange, sourceRight = cut.right };
                    joints.RemoveAll(j => j.source == cut.source && j.sourceRight == cut.right);
                    joints.Add(joint);
                }
                joint.highestCrossingPixel = cut.highest;
                joint.unflippedLocalPosition = basePosition;
            }
            existing.Configure(joints.ToArray());
            // Register the completed hierarchy, including native SpriteRenderer
            // children and their final inherited material/placement, for Redo.
            foreach (var assembly in createdAssemblies) Undo.RegisterCreatedObjectUndo(assembly, "기존 철골 배치");
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            Undo.CollapseUndoOperations(group);
            SceneView.RepaintAll();
            return new { applied = true, saved = false, backup, addedJoints = added, updatedJoints = updated, preservedInactiveJoints = obsolete.Length, preservedUnregisteredJoints = orphaned.Length, status = Check() };
        }

        private static bool IsAssembly(Transform value) => value.name.Contains("연결교 마감 · 기존 철골");

        private static bool NeedsUpdate(Cut cut, FoundryBackdropEdgeFinish.Joint joint)
        {
            if (joint == null || !joint.assembly || !joint.column || !joint.flange || !joint.assembly.gameObject.activeSelf) return true;
            var sprite = cut.source.sprite;
            float height = Mathf.Min(sprite.rect.height, cut.highest + 4f) / sprite.pixelsPerUnit;
            var bounds = sprite.bounds;
            var expected = new Vector3(cut.right ? bounds.max.x - 13f / 32f : bounds.min.x + 13f / 32f, bounds.min.y, 0);
            return joint.highestCrossingPixel != cut.highest || (joint.unflippedLocalPosition - expected).sqrMagnitude > .000001f ||
                AssetDatabase.GetAssetPath(joint.column.sprite) != Folder + "/IndustrialNeon_EdgePostBody.asset" ||
                AssetDatabase.GetAssetPath(joint.flange.sprite) != Folder + "/IndustrialNeon_EdgePostFlange.asset" ||
                joint.assembly.parent != cut.source.transform || joint.assembly.localScale != Vector3.one ||
                Quaternion.Angle(joint.assembly.localRotation, Quaternion.identity) > .01f ||
                (joint.column.size - new Vector2(18f / 32f, Mathf.Max(.1f, height - 2f / sprite.pixelsPerUnit))).sqrMagnitude > .000001f ||
                joint.column.drawMode != SpriteDrawMode.Tiled || joint.flange.drawMode != SpriteDrawMode.Simple ||
                joint.column.transform.localPosition.sqrMagnitude > .000001f ||
                (joint.flange.transform.localPosition - Vector3.up * height).sqrMagnitude > .000001f ||
                joint.column.transform.localScale != Vector3.one || joint.flange.transform.localScale != Vector3.one ||
                Quaternion.Angle(joint.column.transform.localRotation, Quaternion.identity) > .01f ||
                Quaternion.Angle(joint.flange.transform.localRotation, Quaternion.identity) > .01f ||
                !joint.column.gameObject.activeSelf || !joint.flange.gameObject.activeSelf;
        }

        private static SpriteRenderer Part(Transform parent, string name, Sprite sprite)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var renderer = go.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite; return renderer;
        }

        [CliCommand("foundry_backdrop_edge_finish_checks", "Read original PNG boundary alpha and ensure every severed mounted side is closed by a scene-persistent native-scale post, inside the original footprint and down to its buried base. No scene mutation.")]
        public static object Check()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var layout = stage ? stage.GetComponentInChildren<FoundryBackdropDepthLayout>() : null;
            if (!layout) return new { applied = false };
            var finish = layout.GetComponent<FoundryBackdropEdgeFinish>();
            var joints = finish ? finish.Joints : Array.Empty<FoundryBackdropEdgeFinish.Joint>();
            var failures = new List<string>();
            var cuts = FindCuts(layout);
            foreach (var cut in cuts)
            {
                var joint = joints.FirstOrDefault(j => j.source == cut.source && j.sourceRight == cut.right);
                if (joint == null || !joint.assembly || !joint.column || !joint.flange) { failures.Add("미마감: " + cut.source.name + (cut.right ? " 우측" : " 좌측")); continue; }
                if (NeedsUpdate(cut, joint)) failures.Add("배경 변경 후 마감 재계산 필요: " + cut.source.name);
                var original = cut.source.bounds;
                foreach (var part in new[] { joint.column, joint.flange })
                {
                    var b = part.bounds;
                    if (b.min.x < original.min.x - .002f || b.max.x > original.max.x + .002f || b.max.y > original.max.y + .002f)
                        failures.Add("원래 배경 범위 밖 마감: " + part.name);
                    if (!part.gameObject.activeInHierarchy || !part.enabled || part.sharedMaterial != cut.source.sharedMaterial ||
                        part.sortingOrder != cut.source.sortingOrder + 1 || !AssetDatabase.Contains(part.sprite))
                        failures.Add("마감 표시/원본 재질/영구 Sprite 참조 오류: " + part.name);
                }
                if (Mathf.Abs(joint.column.bounds.min.y - original.min.y) > .002f)
                    failures.Add("철골 기초 단절: " + cut.source.name);
                float crossingY = cut.source.transform.TransformPoint(new Vector3(0,
                    cut.source.sprite.bounds.min.y + (cut.highest + 1f) / cut.source.sprite.pixelsPerUnit, 0)).y;
                if (joint.column.bounds.max.y < joint.flange.bounds.min.y - .002f || joint.flange.bounds.max.y < crossingY)
                    failures.Add("상단 접합 단절: " + cut.source.name);
            }
            foreach (var joint in joints.Where(j => j.assembly && j.assembly.gameObject.activeInHierarchy))
                if (!cuts.Any(c => c.source == joint.source && c.right == joint.sourceRight)) failures.Add("불필요한 마감이 활성 상태: " + joint.assembly.name);
            var registered = new HashSet<Transform>(joints.Where(j => j.assembly).Select(j => j.assembly));
            foreach (var child in layout.GetComponentsInChildren<Transform>(true))
                if (IsAssembly(child) && child.gameObject.activeInHierarchy && !registered.Contains(child)) failures.Add("미등록 마감 중복: " + child.name);
            return new { applied = finish != null, passed = failures.Count == 0, detectedCutSides = cuts.Count,
                authoredJoints = joints.Length, activeJoints = joints.Count(j => j.assembly && j.assembly.gameObject.activeInHierarchy), affectedCities = cuts.Select(c => c.source).Distinct().Count(),
                backgroundColliders = layout.GetComponentsInChildren<Collider2D>(true).Length,
                failures = failures.ToArray(), sceneDirty = stage.gameObject.scene.isDirty };
        }
    }
}
