using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Runs the production gate against isolated progression and a local 2D physics scene.</summary>
    public static class FoundryStageGateChecks
    {
        private const string OutputDirectory = "output/StageGates";
        private const string ReportPath = OutputDirectory + "/stage-gate-checks.txt";
        private static readonly List<string> Results = new List<string>();
        private static readonly List<string> Failures = new List<string>();
        private static bool running;
        private static string phase = "not run";
        private static Scene fixtureScene;
        private static GameObject fixtureRoot;
        private static double startedAt;

        [CliCommand("foundry_stage_gate_check_status", "Read isolated gate behavior-check results and rendered closed/mid/open image paths.")]
        public static object Status() => new { running, phase, passed = phase == "all pass", results = Results.ToArray(),
            failures = Failures.ToArray(), report = ReportPath,
            closedPreview = OutputDirectory + "/Unity_Gate_Closed.png",
            openingPreview = OutputDirectory + "/Unity_Gate_Opening.png",
            openPreview = OutputDirectory + "/Unity_Gate_Open.png" };

        [CliCommand("foundry_stage_gate_checks", "Play mode: verify wrong-stage rejection, ordered clears, real opening timing, collision retention/release, repeats, reset and late binding in a temporary isolated physics scene; render three gate states and unload the fixture.")]
        public static object Run()
        {
            if (running) return Status();
            if (!EditorApplication.isPlaying || EditorApplication.isPaused || Time.timeScale <= 0f)
                throw new InvalidOperationException("Use an unpaused Play session with timeScale greater than zero.");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FoundryStageGateAssets.PrefabPath);
            if (!prefab || !prefab.GetComponent<FoundryStageGate2D>())
                throw new InvalidOperationException("Prepare the gate prefab before running its behavior checks.");
            Results.Clear(); Failures.Clear();
            Directory.CreateDirectory(OutputDirectory);
            startedAt = EditorApplication.timeSinceStartup;
            fixtureScene = SceneManager.CreateScene("Temporary Gate Verification " + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics2D));
            fixtureRoot = new GameObject("Gate verification · temporary, never saved");
            fixtureRoot.SetActive(false);
            SceneManager.MoveGameObjectToScene(fixtureRoot, fixtureScene);
            fixtureRoot.transform.position = new Vector3(10000f, 10000f, 0f);
            var progress = fixtureRoot.AddComponent<FoundryStageProgress2D>();
            progress.orderedStageIds = new[] { "STAGE_01", "STAGE_02", "STAGE_03" };
            var gate = Object.Instantiate(prefab, fixtureRoot.transform, false).GetComponent<FoundryStageGate2D>();
            gate.progress = progress;
            gate.requiredPreviousStageId = "STAGE_01";
            SetLayer(gate.transform, 31);
            fixtureRoot.SetActive(true);
            running = true; phase = "initial blocking";
            EditorApplication.playModeStateChanged += OnPlayStateChanged;
            gate.StartCoroutine(Check(gate, progress));
            return new { started = true, isolatedScene = fixtureScene.name, report = ReportPath };
        }

        private static IEnumerator Check(FoundryStageGate2D gate, FoundryStageProgress2D progress)
        {
            var sequence = Sequence(gate, progress);
            try
            {
                while (true)
                {
                    bool next;
                    try { next = sequence.MoveNext(); }
                    catch (Exception exception)
                    {
                        Failures.Add(exception.GetType().Name + ": " + exception.Message);
                        break;
                    }
                    if (!next) break;
                    yield return sequence.Current;
                }
            }
            finally
            {
                (sequence as IDisposable)?.Dispose();
                Finish();
            }
        }

        private static IEnumerator Sequence(FoundryStageGate2D gate, FoundryStageProgress2D progress)
        {
            yield return null; // Let real Awake/OnEnable/Start complete before sending game events.
            int openedEvents = 0, clearEvents = 0;
            gate.onOpened.AddListener(() => openedEvents++);
            progress.StageCleared += _ => clearEvents++;
            var blocker = gate.blocker;
            Physics2D.SyncTransforms();
            var bounds = blocker.bounds;
            var origin = (Vector2)bounds.center + Vector2.left * (bounds.extents.x + 1f);
            float castDistance = bounds.size.x + 2f;
            var physics = fixtureScene.GetPhysicsScene2D();
            Func<bool> passageBlocked = () =>
            {
                Physics2D.SyncTransforms();
                return physics.Raycast(origin, Vector2.right, castDistance, 1 << 31).collider == blocker;
            };
            Require(progress.HasValidConfiguration && progress.NextStageId == "STAGE_01", "Ordered progression begins at the first configured stage.");
            Require(!gate.IsUnlocked && blocker.enabled && passageBlocked(), "Uncleared gate physically blocks its passage.");
            Require(!gate.TryOpenForStage("OTHER_STAGE") && !gate.TryOpenForStage("stage_01") && !gate.TryOpenForStage(null),
                "Unrelated, differently cased and null clear IDs cannot unlock the gate.");
            Require(!progress.TryClearStage("STAGE_02") && !progress.TryClearStage("UNKNOWN") && clearEvents == 0,
                "Out-of-order and unknown stages do not advance progress or send clear events.");
            Capture(gate, "Unity_Gate_Closed.png");

            phase = "opening and collision timing";
            Require(progress.TryClearStage("STAGE_01"), "The matching previous-stage clear is accepted.");
            Require(gate.IsOpening && !gate.IsOpen && gate.OpeningProgress == 0f && blocker.enabled && passageBlocked(),
                "The real clear event begins opening while retaining physical blocking.");
            Require(gate.TryOpenForStage("STAGE_01") && !progress.TryClearStage("STAGE_01") && clearEvents == 1,
                "Repeated notifications are idempotent and cannot advance ordered progress twice.");
            float start = Time.realtimeSinceStartup;
            while (gate.IsOpening && gate.OpeningProgress < 0.45f)
            {
                RequireDuringOpening(gate, passageBlocked);
                if (Time.realtimeSinceStartup - start > 10f) throw new TimeoutException("Opening did not reach its middle state.");
                yield return null;
            }
            Require(gate.IsOpening && gate.OpeningProgress > 0f && gate.OpeningProgress < 1f &&
                gate.closedRenderer.enabled && gate.openRenderer.enabled &&
                gate.closedRenderer.maskInteraction == SpriteMaskInteraction.VisibleInsideMask,
                "The opening midpoint uses the production sprite-mask reveal with both aligned art states.");
            Capture(gate, "Unity_Gate_Opening.png");
            while (!gate.IsOpen)
            {
                RequireDuringOpening(gate, passageBlocked);
                if (Time.realtimeSinceStartup - start > 10f) throw new TimeoutException("Opening did not finish.");
                yield return null;
            }
            Require(gate.OpeningProgress == 1f && !blocker.enabled && !passageBlocked() &&
                !gate.closedRenderer.enabled && gate.openRenderer.enabled && openedEvents == 1,
                "Collision releases only with the fully open visual, and completion is emitted once.");
            Capture(gate, "Unity_Gate_Open.png");
            Require(gate.TryOpenForStage("STAGE_01") && openedEvents == 1 && !blocker.enabled,
                "A repeated clear after opening does not replay animation or completion.");

            phase = "ordered progression and reset";
            Require(!progress.TryClearStage("STAGE_03") && progress.TryClearStage("STAGE_02") &&
                progress.TryClearStage("STAGE_03") && progress.CompletedStageCount == 3 && progress.NextStageId == null && clearEvents == 3,
                "Later stages also require their immediate predecessor; the completed sequence has no next stage.");
            progress.ResetProgress();
            Require(progress.CompletedStageCount == 0 && progress.NextStageId == "STAGE_01" && !progress.IsStageCleared("STAGE_01") &&
                !gate.IsUnlocked && blocker.enabled && passageBlocked() && gate.closedRenderer.enabled && !gate.openRenderer.enabled,
                "Reset clears session progress and restores the closed, physically blocking gate.");
            Require(progress.TryClearStage("STAGE_01"), "A fresh run can begin another opening.");
            yield return null;
            progress.ResetProgress();
            yield return null;
            Require(!gate.IsOpening && !gate.IsUnlocked && blocker.enabled && passageBlocked() && openedEvents == 1,
                "Reset during animation cancels opening without releasing collision or emitting completion.");

            phase = "late binding";
            gate.enabled = false;
            Require(progress.TryClearStage("STAGE_01"), "Progress can complete while a gate is disabled.");
            gate.enabled = true;
            Require(gate.IsOpen && !blocker.enabled && openedEvents == 2,
                "A newly enabled gate synchronizes to an already cleared requirement.");
            gate.enabled = false;
            progress.ResetProgress();
            gate.enabled = true;
            Require(!gate.IsUnlocked && blocker.enabled && passageBlocked(),
                "A gate re-enabled after a reset synchronizes back to its locked state.");
            progress.orderedStageIds = new[] { "STAGE_01", "STAGE_01" };
            Require(!progress.HasValidConfiguration && !progress.TryClearStage("STAGE_01"),
                "Duplicate stage IDs fail closed instead of accepting ambiguous progression.");
        }

        private static void RequireDuringOpening(FoundryStageGate2D gate, Func<bool> passageBlocked)
        {
            if (!gate.IsOpening || !gate.blocker.enabled || !passageBlocked())
                throw new InvalidOperationException("The passage became traversable before the opening completed.");
        }

        private static void Require(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException(description);
            Results.Add("PASS: " + description);
        }

        private static void Capture(FoundryStageGate2D gate, string filename)
        {
            SetLayer(gate.transform, 31); // Include the mask created during opening.
            var cameraObject = new GameObject("Temporary gate preview camera");
            cameraObject.transform.SetParent(fixtureRoot.transform, false);
            var camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.055f, 0.085f, 0.13f, 1f);
            camera.cullingMask = 1 << 31;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 50f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            var bounds = gate.closedRenderer.bounds;
            camera.transform.position = new Vector3(bounds.center.x, bounds.center.y, -10f);
            camera.orthographicSize = bounds.extents.y * 1.07f;
            const int width = 640, height = 960;
            camera.aspect = width / (float)height;
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var readback = new Texture2D(width, height, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            try
            {
                camera.targetTexture = renderTexture;
                camera.Render();
                RenderTexture.active = renderTexture;
                readback.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                readback.Apply();
                File.WriteAllBytes(Path.Combine(OutputDirectory, filename), readback.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                renderTexture.Release();
                Object.Destroy(renderTexture);
                Object.Destroy(readback);
                Object.Destroy(cameraObject);
            }
        }

        private static void SetLayer(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            foreach (Transform child in root) SetLayer(child, layer);
        }

        private static void OnPlayStateChanged(PlayModeStateChange state)
        {
            if (!running || state != PlayModeStateChange.ExitingPlayMode) return;
            Failures.Add("Checks were interrupted by leaving Play mode.");
            Finish();
        }

        private static void Finish()
        {
            if (!running) return;
            running = false;
            phase = Failures.Count == 0 ? "all pass" : "failed or interrupted";
            EditorApplication.playModeStateChanged -= OnPlayStateChanged;
            var lines = new List<string>(Results);
            lines.AddRange(Failures.ConvertAll(failure => "FAIL: " + failure));
            lines.Add(phase.ToUpperInvariant() + "; elapsed " + (EditorApplication.timeSinceStartup - startedAt).ToString("F2") + " seconds.");
            lines.Add("Scope: generated-art prefab, ordered session progress, real opening animation, isolated 2D collision queries, repeated events, reset and late binding. No campaign placement or end-to-end player traversal is claimed.");
            File.WriteAllLines(ReportPath, lines);
            if (fixtureScene.IsValid() && fixtureScene.isLoaded && EditorApplication.isPlaying)
                SceneManager.UnloadSceneAsync(fixtureScene);
            fixtureRoot = null;
            Debug.Log("[STAGE GATE CHECKS] " + phase + "; " + ReportPath);
        }
    }
}
