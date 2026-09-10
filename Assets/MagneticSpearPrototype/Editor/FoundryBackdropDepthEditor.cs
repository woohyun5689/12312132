using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryBackdropDepthEditor
    {
        [MenuItem("Tools/자기창/화면/배경 레이어 깊이 설정")]
        public static void SelectProfile()
        {
            Selection.activeObject = FoundryBackdropDepthProfile.Current;
            EditorGUIUtility.PingObject(Selection.activeObject);
        }

        [CliCommand("foundry_apply_backdrop_depth", "Bind non-cumulative, bottom-anchored scale and per-renderer depth only to the active authored 16-room city backdrop. Never saves the scene.")]
        public static object Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play before binding scene background presentation.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage) throw new InvalidOperationException("Active Foundry stage required.");
            var route = stage.GetComponentsInChildren<FoundryCampaignRoute>()
                .FirstOrDefault(candidate => candidate.sections?.Length == 16 &&
                    candidate.transform.Find(FoundryBackdropDepthLayout.RootName));
            if (!route) throw new InvalidOperationException("The active authored 16-room spatial city background was not found.");
            var root = route.transform.Find(FoundryBackdropDepthLayout.RootName);
            if (!root.gameObject.activeInHierarchy || root.GetComponentsInChildren<Collider2D>(true).Length != 0)
                throw new InvalidOperationException("Only an active, entirely collider-free city backdrop can be bound.");
            var layout = root.GetComponent<FoundryBackdropDepthLayout>();
            bool added = !layout;
            if (!layout) layout = Undo.AddComponent<FoundryBackdropDepthLayout>(root.gameObject);
            Undo.RecordObject(layout, "배경 깊이 기준 저장");
            Undo.RecordObjects(root.GetComponentsInChildren<SpriteRenderer>(true)
                .Select(renderer => (Object)renderer.transform).ToArray(), "배경 실루엣 크기 구분");
            layout.Configure();
            EditorUtility.SetDirty(layout);
            stage.GetComponentInChildren<FoundryBackdropLayers>(true)?.RefreshPositions();
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            SceneView.RepaintAll();
            return new { applied = true, added, saved = false, status = BuildStatus(stage, layout) };
        }

        [CliCommand("foundry_backdrop_depth_status", "Inspect persistent depth settings and original-bottom-center/foundation invariants without moving the camera or saving anything.")]
        public static object Status()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var layout = stage ? stage.GetComponentInChildren<FoundryBackdropDepthLayout>() : null;
            return BuildStatus(stage, layout);
        }

        private static object BuildStatus(FoundryStageController stage, FoundryBackdropDepthLayout layout)
        {
            var profile = FoundryBackdropDepthProfile.Current;
            var entries = layout ? layout.Entries.ToArray() : Array.Empty<FoundryBackdropDepthLayout.Entry>();
            float bottomError = 0f, foundationError = 0f;
            foreach (var entry in entries)
            {
                if (!entry.renderer || !entry.renderer.sprite || !entry.renderer.gameObject.activeInHierarchy) continue;
                var transform = entry.renderer.transform;
                var bounds = entry.renderer.sprite.bounds;
                if (entry.scaleSilhouette)
                {
                    var originalBottom = entry.BasePosition + new Vector3(
                        bounds.center.x * entry.BaseScale.x, bounds.min.y * entry.BaseScale.y, 0);
                    if (entry.roofMounted) originalBottom = entry.roofLocalBottom;
                    var actualBottom = transform.localPosition + new Vector3(
                        bounds.center.x * transform.localScale.x, bounds.min.y * transform.localScale.y, 0);
                    bottomError = Mathf.Max(bottomError, Vector3.Distance(originalBottom, actualBottom));
                }
                else foundationError = Mathf.Max(foundationError,
                    Vector3.Distance(entry.BasePosition, transform.localPosition),
                    Vector3.Distance(entry.BaseScale, transform.localScale));
            }
            var backdrop = stage ? stage.GetComponentInChildren<FoundryBackdropLayers>() : null;
            var renderers = backdrop ? backdrop.GetComponentsInChildren<SpriteRenderer>() : Array.Empty<SpriteRenderer>();
            return new
            {
                profileAsset = AssetDatabase.GetAssetPath(profile), enabled = profile && profile.Enabled,
                spatialBound = layout != null, entries = entries.Length,
                registration = layout ? layout.InspectRegistration() : null,
                pendingCityEdits = layout && layout.HasPendingManualEdits,
                pendingParallaxEdits = backdrop && backdrop.HasPendingManualEdits,
                parallaxIntegrity = backdrop ? backdrop.InspectParallaxIntegrity() : null,
                silhouettes = entries.Count(entry => entry.scaleSilhouette),
                byLayer = Enumerable.Range(0, 3).Select(layer => new
                {
                    layer, silhouettes = entries.Count(entry => entry.layer == layer && entry.scaleSilhouette),
                    scale = profile ? profile.CityScale(layer) : 1f,
                    parallaxWidth = renderers.Where(renderer => renderer.sortingOrder == -120 + layer * 10)
                        .Select(renderer => renderer.bounds.size.x).FirstOrDefault()
                }).ToArray(),
                maximumBottomCenterError = bottomError, maximumFoundationTransformError = foundationError,
                referenceOriginX = backdrop ? backdrop.ReferenceOrigin.x : 0f,
                referenceOriginY = backdrop ? backdrop.ReferenceOrigin.y : 0f,
                sceneDirty = SceneManager.GetActiveScene().isDirty
            };
        }

        [CliCommand("foundry_backdrop_depth_checks", "Non-mutating geometry checks of all 16 rooms plus long travel: three-tile coverage, no visible vertical repeat edge, unchanged horizontal speed and bottom-anchored city placement.")]
        public static object Checks()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var backdrop = stage ? stage.GetComponentInChildren<FoundryBackdropLayers>() : null;
            var layout = stage ? stage.GetComponentInChildren<FoundryBackdropDepthLayout>() : null;
            var route = stage ? stage.GetComponentsInChildren<FoundryCampaignRoute>()
                .FirstOrDefault(candidate => candidate.sections?.Length == 16 &&
                    candidate.transform.Find(FoundryBackdropDepthLayout.RootName)) : null;
            if (!stage || !stage.stageCamera || !backdrop || !layout || !route)
                throw new InvalidOperationException("Bound 16-room backdrop and stage camera required.");
            var points = route.sections.SelectMany(section => section.safeLandings ?? Array.Empty<Vector2>())
                .Concat(new[] { new Vector2(-10000, -10000), new Vector2(10000, 10000),
                    new Vector2(-10000, 10000), new Vector2(10000, -10000) }).ToArray();
            float halfHeight = stage.stageCamera.orthographicSize;
            float halfWidth = halfHeight * stage.stageCamera.aspect;
            var failures = new List<string>();
            var parallaxIntegrity = backdrop.InspectParallaxIntegrity();
            failures.AddRange(parallaxIntegrity.failures);
            var registration = layout.InspectRegistration();
            if (!registration.Valid) failures.Add("Background registration is incomplete or contains colliders.");
            failures.AddRange(registration.warnings);
            if (layout.HasPendingManualEdits || backdrop.HasPendingManualEdits) failures.Add("Pending Scene edits: commit current placement before geometry validation.");
            int checkedPlanes = 0;
            float[] expected = { 8.8f, 7f, 5f };
            foreach (var point in points)
                for (int layer = 0; layer < 3; layer++)
                {
                    checkedPlanes++;
                    if (!backdrop.TryGetPlane(layer, point, halfHeight, halfWidth, out var span, out var origin, out var center))
                    { failures.Add("Missing plane " + layer); continue; }
                    Vector2 minimum = origin + Vector2.Scale((Vector2)center - Vector2.one * 1.5f, span);
                    Vector2 maximum = origin + Vector2.Scale((Vector2)center + Vector2.one * 1.5f, span);
                    if (minimum.x > point.x - halfWidth || maximum.x < point.x + halfWidth ||
                        minimum.y > point.y - halfHeight || maximum.y < point.y + halfHeight)
                        failures.Add("Coverage gap at " + point + " layer " + layer);
                    if (backdrop.SingleSkylineBand && (origin.y - span.y * .5f > point.y - halfHeight - .49f ||
                        origin.y + span.y * .5f < point.y + halfHeight + .49f))
                        failures.Add("Vertical artwork repeat edge at " + point + " layer " + layer);
                    if (backdrop.SingleSkylineBand && origin.y + span.y * (backdrop.ArtworkBottomPadding(layer) - .5f) >
                        point.y - halfHeight - .49f)
                        failures.Add("Actual opaque city bottom visible at " + point + " layer " + layer);
                    backdrop.TryGetPlane(layer, point + Vector2.right * 10f, halfHeight, halfWidth,
                        out _, out var movedOrigin, out _);
                    if (Mathf.Abs((movedOrigin.x - origin.x) - expected[layer]) > .005f)
                        failures.Add("Changed horizontal parallax speed at " + point + " layer " + layer);
                }
            foreach (var entry in layout.Entries)
            {
                if (!entry.renderer || !entry.renderer.sprite) { failures.Add("Missing authored city reference"); continue; }
                if (!entry.renderer.gameObject.activeInHierarchy) continue;
                var transform = entry.renderer.transform;
                if (!entry.scaleSilhouette)
                {
                    if (transform.localPosition != entry.BasePosition || transform.localScale != entry.BaseScale)
                        failures.Add("Foundation/prop transform changed: " + entry.renderer.name);
                    continue;
                }
                var bounds = entry.renderer.sprite.bounds;
                Vector3 before = entry.BasePosition + new Vector3(bounds.center.x * entry.BaseScale.x,
                    bounds.min.y * entry.BaseScale.y, 0);
                if (entry.roofMounted) before = entry.roofLocalBottom;
                Vector3 after = transform.localPosition + new Vector3(bounds.center.x * transform.localScale.x,
                    bounds.min.y * transform.localScale.y, 0);
                if (Vector3.Distance(before, after) > .002f) failures.Add("Bottom anchor moved: " + entry.renderer.name);
            }
            return new { passed = failures.Count == 0, routeRooms = route.sections.Length, sampledPositions = points.Length,
                checkedPlanes, checkedCityEntries = layout.Entries.Count, parallaxIntegrity, failures = failures.ToArray(),
                scope = "Shared live plane geometry and authored transform invariants; camera/scene/profile not modified." };
        }
    }
}
