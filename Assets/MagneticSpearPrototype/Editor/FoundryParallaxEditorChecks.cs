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
    public static class FoundryParallaxEditorChecks
    {
        [CliCommand("foundry_parallax_editor_checks", "Isolated preview-scene fixture: delete first/another copy, clear Sprite, disable/inactivate copies, explicitly repair and Undo/Redo; verify pending edit/pose/origin preservation and same-session JSON roundtrip. Real scene and camera are not edited or saved. Also builds the actual Scene-preview commands without rendering.")]
        public static object Checks()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play for the isolated editor checks.");
            var source = FoundryParallaxMaintenance.Find();
            if (!source.InspectParallaxIntegrity().Valid) throw new InvalidOperationException("실제 원경을 먼저 검사/복구한 뒤 격리 검사를 실행하세요.");
            FoundryParallaxScenePreview.Cleanup();
            var failures = new List<string>(); var actualScene = source.gameObject.scene;
            bool wasDirty = actualScene.isDirty;
            string sourceBefore = Snapshot(source);
            var camera = source.TargetCamera;
            string cameraBefore = camera ? EditorJsonUtility.ToJson(camera.transform) + EditorJsonUtility.ToJson(camera) : "";
            var previewScene = EditorSceneManager.NewPreviewScene();
            GameObject fixtureRoot = null;
            int undoFloor = -1, previewDraws = 0;
            bool firstDeletedPlane = false, repaired = false, undoPassed = false, redoPassed = false, serializedPassed = false;
            object serializationDetail = null;
            try
            {
                fixtureRoot = Object.Instantiate(source.gameObject);
                fixtureRoot.name = "격리 원경 검사 · 저장 안 함";
                fixtureRoot.hideFlags = HideFlags.HideAndDontSave;
                SceneManager.MoveGameObjectToScene(fixtureRoot, previewScene);
                var fixture = fixtureRoot.GetComponent<FoundryBackdropLayers>();
                // Inspector fields/asset references are cloned, not shared with
                // source. The external target camera is only read by these checks.
                foreach (var r in fixture.GetComponentsInChildren<SpriteRenderer>(true)) r.gameObject.hideFlags = HideFlags.HideAndDontSave;
                Object.DestroyImmediate(fixture.AuthoredTiles[0].gameObject);
                Object.DestroyImmediate(fixture.AuthoredTiles[10].gameObject);
                fixture.AuthoredTiles[6].enabled = false;
                fixture.AuthoredTiles[12].gameObject.SetActive(false);
                fixture.AuthoredTiles[17].sprite = null;
                var edited = fixture.AuthoredTiles[20]; edited.transform.position += Vector3.right * 1.25f;
                var editedPosition = edited.transform.position; var originalOrigin = fixture.ReferenceOrigin;
                var savedPoses = fixture.AuthoredTiles.Where(r => r).ToDictionary(r => r, r => (r.transform.position, r.transform.localScale));
                var broken = fixture.InspectParallaxIntegrity();
                if (broken.missingRenderers != 2 || broken.missingSprites != 1 || broken.inactive != 1 || broken.disabled != 1)
                    failures.Add("The 27-reference checker missed one of the four damage types.");
                firstDeletedPlane = fixture.TryGetPlane(0, new Vector2(1048, 118.05f), 17, 30.23f, out _, out _, out _);
                if (!firstDeletedPlane) failures.Add("First-copy deletion prevented geometry inspection despite surviving layer copies.");
                Undo.IncrementCurrentGroup(); undoFloor = Undo.GetCurrentGroup();
                FoundryParallaxMaintenance.Repair(fixture);
                repaired = fixture.InspectParallaxIntegrity().Valid;
                if (!repaired) failures.Add("Explicit partial repair did not restore 27 valid actual references.");
                if (!fixture.HasPendingManualEdits || edited.transform.position != editedPosition || fixture.ReferenceOrigin != originalOrigin)
                    failures.Add("Repair swallowed an unrelated pending edit or changed its pose/reference origin.");
                foreach (var pair in savedPoses)
                    if (pair.Key && (pair.Key.transform.position != pair.Value.Item1 || pair.Key.transform.localScale != pair.Value.Item2))
                        failures.Add("A surviving renderer moved during repair.");
                Undo.FlushUndoRecordObjects(); Undo.PerformUndo();
                var undone = fixture.InspectParallaxIntegrity();
                undoPassed = undone.missingRenderers == 2 && undone.missingSprites == 1 && undone.inactive == 1 && undone.disabled == 1;
                if (!undoPassed) failures.Add("Undo did not restore the pre-repair missing/disabled state.");
                Undo.PerformRedo(); redoPassed = fixture.InspectParallaxIntegrity().Valid;
                if (!redoPassed) failures.Add("Redo did not restore repaired references.");
                bool pendingBeforeSerialization = fixture.HasPendingManualEdits;
                var editBeforeSerialization = edited.transform.position;
                var originBeforeSerialization = fixture.ReferenceOrigin;
                // EditorJsonUtility intentionally drops ALL scene-object refs,
                // even same-scene refs (Unity ToJson docs). This MonoBehaviour
                // fixture uses JsonUtility's same-session InstanceID references;
                // it is not a substitute for a real .unity save/reopen check.
                string persisted = JsonUtility.ToJson(fixture);
                JsonUtility.FromJsonOverwrite(persisted, fixture);
                var serializedIntegrity = fixture.InspectParallaxIntegrity();
                bool pendingAfterSerialization = fixture.HasPendingManualEdits;
                serializedPassed = serializedIntegrity.Valid && pendingAfterSerialization &&
                    edited.transform.position == editedPosition && fixture.ReferenceOrigin == originalOrigin;
                serializationDetail = new { validReferences = serializedIntegrity.Valid,
                    pendingBeforeSerialization, pendingAfterSerialization,
                    editBeforeX = editBeforeSerialization.x, editBeforeY = editBeforeSerialization.y,
                    editAfterX = edited.transform.position.x, editAfterY = edited.transform.position.y,
                    editExpectedX = editedPosition.x, editExpectedY = editedPosition.y,
                    originBeforeX = originBeforeSerialization.x, originBeforeY = originBeforeSerialization.y,
                    originAfterX = fixture.ReferenceOrigin.x, originAfterY = fixture.ReferenceOrigin.y,
                    originExpectedX = originalOrigin.x, originExpectedY = originalOrigin.y,
                    failures = serializedIntegrity.failures };
                if (!serializedPassed) failures.Add("Serialized authoring references/edits did not survive roundtrip.");

                var viewCamera = SceneView.lastActiveSceneView ? SceneView.lastActiveSceneView.camera : camera;
                if (viewCamera)
                {
                    previewDraws = FoundryParallaxScenePreview.ValidatePreviewCommands(source, viewCamera);
                    if (previewDraws != 27) failures.Add("Scene-view command builder did not reference all 27 valid originals.");
                }
                // The same cleanup method is registered on Play entry/exit,
                // assembly reload and editor shutdown. Idempotence is important.
                FoundryParallaxScenePreview.Cleanup(); FoundryParallaxScenePreview.Cleanup();
                if (FoundryParallaxScenePreview.PendingCameraFrames != 0 || FoundryParallaxScenePreview.TemporarilySuppressedRenderers != 0)
                    failures.Add("Preview lifecycle cleanup retained camera commands or suppression state.");
            }
            finally
            {
                try
                {
                    FoundryParallaxScenePreview.Cleanup();
                    if (undoFloor >= 0) Undo.RevertAllDownToGroup(undoFloor);
                    if (fixtureRoot)
                    {
                        foreach (var item in fixtureRoot.GetComponentsInChildren<Component>(true)) if (item) Undo.ClearUndo(item);
                        foreach (var item in fixtureRoot.GetComponentsInChildren<Transform>(true)) if (item) Undo.ClearUndo(item.gameObject);
                        Object.DestroyImmediate(fixtureRoot);
                    }
                }
                finally { EditorSceneManager.ClosePreviewScene(previewScene); }
            }
            if (Snapshot(source) != sourceBefore) failures.Add("Real authored renderer/component state changed during isolated checks.");
            if (camera && EditorJsonUtility.ToJson(camera.transform) + EditorJsonUtility.ToJson(camera) != cameraBefore)
                failures.Add("Real game camera state changed during isolated checks.");
            if (actualScene.isDirty != wasDirty) failures.Add("Real scene dirty flag changed during isolated checks.");
            return new { passed = failures.Count == 0, firstDeletedPlane, repaired, undoPassed, redoPassed,
                serializedRoundtrip = serializedPassed, serializationDetail, previewDraws, originalSceneDirtyUnchanged = actualScene.isDirty == wasDirty,
                failures = failures.ToArray(), saved = false,
                scope = "Isolated preview-scene Undo/Redo, same-session JsonUtility InstanceID roundtrip and cleanup callbacks. Actual disk-save/reopen and entering/exiting Play still require integration verification." };
        }

        private static string Snapshot(FoundryBackdropLayers backdrop) => JsonUtility.ToJson(backdrop) + string.Join("\n",
            backdrop.AuthoredTiles.Select(r => !r ? "missing" : EditorJsonUtility.ToJson(r) + EditorJsonUtility.ToJson(r.transform) +
                "active=" + r.gameObject.activeSelf + ";forceOff=" + r.forceRenderingOff));
    }
}
