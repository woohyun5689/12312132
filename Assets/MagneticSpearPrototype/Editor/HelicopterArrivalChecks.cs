using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class HelicopterArrivalChecks
    {
        private const string Output = "output/HelicopterArrival_20260914";
        private static readonly List<string> checks = new();
        private static bool running;
        private static string failure;
        private static bool InputEnabled(MagneticSpearPlayer player) =>
            (bool)typeof(MagneticSpearPlayer).GetField("inputEnabled", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(player);

        [CliCommand("helicopter_arrival_status", "Read the exterior arrival and its live acceptance checks.")]
        public static object Status()
        {
            var arrival = Object.FindFirstObjectByType<FoundryHelicopterArrival>();
            var manager = MagneticGameManager.Instance;
            return new { running, failure, checks = checks.ToArray(), phase = arrival ? arrival.Phase : "absent",
                arrivalTime = arrival ? arrival.Elapsed : 0, playing = EditorApplication.isPlaying,
                title = manager && manager.TitleScreenActive,
                playerPosition = manager && manager.Player ? manager.Player.transform.position.ToString() : null,
                sceneDirty = UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty };
        }

        [CliCommand("helicopter_arrival_checks", "Fresh Play: exercise real New Game, pause, original sprites, safe landing, controls and checkpoint retry. Captures actual camera frames; no scene saves.")]
        public static object Run()
        {
            var arrival = Object.FindFirstObjectByType<FoundryHelicopterArrival>();
            if (!EditorApplication.isPlaying || !arrival || !MagneticGameManager.Instance.TitleScreenActive)
                throw new InvalidOperationException("Start fresh Play with the title visible.");
            if (running) throw new InvalidOperationException("Checks already running.");
            Directory.CreateDirectory(Output);
            checks.Clear(); failure = null; running = true;
            arrival.StartCoroutine(Guard(Flow(arrival)));
            return new { started = true, output = Path.GetFullPath(Output) };
        }

        private static IEnumerator Guard(IEnumerator flow)
        {
            try
            {
                while (true)
                {
                    bool next;
                    try { next = flow.MoveNext(); }
                    catch (Exception ex) { failure = ex.ToString(); Debug.LogException(ex); break; }
                    if (!next) break;
                    yield return flow.Current;
                }
            }
            finally
            {
                (flow as IDisposable)?.Dispose();
                running = false;
                File.WriteAllText(Path.Combine(Output, "checks.txt"), string.Join("\n", checks) + "\n" + (failure ?? "PASS"));
            }
        }

        [CliCommand("helicopter_arrival_cancel_checks", "Fresh Play: interrupt exterior entry using checkpoint retry and verify physics, camera and input are restored without replay.")]
        public static object RunCancellation()
        {
            var arrival = Object.FindFirstObjectByType<FoundryHelicopterArrival>();
            if (!EditorApplication.isPlaying || !arrival || !MagneticGameManager.Instance.TitleScreenActive || running)
                throw new InvalidOperationException("Fresh Play with the title is required.");
            Directory.CreateDirectory(Output);
            checks.Clear(); failure = null; running = true;
            arrival.StartCoroutine(Guard(CancellationFlow(arrival)));
            return new { started = true };
        }

        private static IEnumerator CancellationFlow(FoundryHelicopterArrival arrival)
        {
            var manager = MagneticGameManager.Instance;
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var player = manager.Player;
            manager.BeginGame();
            float loadingDeadline=Time.realtimeSinceStartup+5;
            while(manager.NewGameLoadingActive && Time.realtimeSinceStartup<loadingDeadline) yield return null;
            var intro = Object.FindFirstObjectByType<FoundryBriefingIntro>();
            if (intro && intro.IsActive) intro.ProcessInput(false,true,FoundryBriefingIntro.SkipHoldDuration);
            yield return new WaitForSecondsRealtime(.1f);
            Require(arrival.IsActive && player.ExteriorArrivalActive, "Interruption test starts during entry.");
            Require(!PlayerRenderer(player).enabled, "Interrupted player was still hidden inside the cabin.");
            var checkpoint = manager.CurrentCheckpointPosition;
            stage.SetPaused(true);
            stage.RestartFromCheckpoint();
            yield return new WaitForSecondsRealtime(.2f);
            Require(!arrival.IsActive && !player.ExteriorArrivalActive && InputEnabled(player) &&
                player.GetComponent<Rigidbody2D>().simulated && player.Spear.gameObject.activeSelf,
                "Retry during paused entry restores player physics, spear and controls.");
            Require(PlayerRenderer(player).enabled && PlayerRenderer(player).sortingOrder == 24,
                "Retry restores visibility and original sorting after the hidden cabin phase.");
            Require(!manager.IsPaused && !stage.IsPaused && Time.timeScale == 1f,
                "Interrupted entry cannot leave the session paused.");
            Require(Vector2.Distance(player.transform.position, checkpoint) < .16f,
                "Interrupted entry recovers at the existing checkpoint.");
            Require(!arrival.TryBegin(), "An interrupted arrival does not replay in the same session.");
            File.WriteAllText(Path.Combine(Output, "cancellation-checks.txt"), string.Join("\n", checks) + "\nPASS");
        }

        private static IEnumerator Flow(FoundryHelicopterArrival arrival)
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var manager = MagneticGameManager.Instance;
            var player = manager.Player;
            var body = player.GetComponent<Rigidbody2D>();
            Require(!arrival.HasPlayed && !InputEnabled(player), "Title preserves the original start and locks input.");
            var title = Object.FindFirstObjectByType<IpolsTitleScreen>();
            if (title.SettingsOpen) title.CloseSettings();
            for (int i = 0; i < 4 && title.SelectedIndex != 0; i++) title.MoveSelection(1);
            title.ActivateSelected();
            float loadingDeadline=Time.realtimeSinceStartup+5;
            while(manager.NewGameLoadingActive && Time.realtimeSinceStartup<loadingDeadline) yield return null;
            var intro = Object.FindFirstObjectByType<FoundryBriefingIntro>();
            if (intro && intro.IsActive) intro.ProcessInput(false,true,FoundryBriefingIntro.SkipHoldDuration);
            Require(arrival.IsActive && !InputEnabled(player) && !body.simulated, "New Game starts exterior arrival and disables input/physics.");
            Require(player.transform.localScale == Vector3.one, "The real player keeps scale one; no cutscene replacement character.");
            Require(!player.Spear.gameObject.activeSelf, "Spear is hidden only during the unarmed drop.");
            Require(!player.TakeDamage(1, Vector2.zero), "Scripted airborne entry cannot take damage.");
            yield return new WaitForSecondsRealtime(.18f);
            Require(!player.ExteriorArrivalVisible && !PlayerRenderer(player).enabled,
                "Player is completely hidden inside the helicopter before takeoff.");
            Capture(stage, "01-ready");
            Vector3 beforePause = player.transform.position;
            float timeBeforePause = arrival.Elapsed;
            stage.SetPaused(true);
            yield return new WaitForSecondsRealtime(.22f);
            Require(Vector3.Distance(player.transform.position, beforePause) < .001f &&
                Mathf.Abs(arrival.Elapsed - timeBeforePause) < .001f, "Pause freezes the entry pose and timer.");
            stage.ResumePlay();
            yield return new WaitForSecondsRealtime(.12f);
            Require(arrival.IsActive && !InputEnabled(player), "Resume cannot unlock gameplay before landing.");
            float deadline = Time.realtimeSinceStartup + 8;
            while (arrival.Elapsed < FoundryHelicopterArrival.ReadyDuration + .18f && Time.realtimeSinceStartup < deadline) yield return null;
            Require(player.ExteriorArrivalVisible && PlayerRenderer(player).enabled && PlayerRenderer(player).sortingOrder < 20,
                "Jump emerges from behind the cabin instead of waiting outside the door.");
            Capture(stage, "01b-emerging");
            while (arrival.Elapsed < 1.12f && Time.realtimeSinceStartup < deadline) yield return null;
            Require(arrival.Phase == "jump", "A real airborne interval precedes landing.");
            Require(player.ReviewedSpriteFrame.StartsWith("unarmed_jump_"), "Flight uses the supplied unarmed jump sprite.");
            Require(player.transform.position.x > arrival.ExitPosition.x && player.transform.position.x < arrival.LandingPosition.x,
                "Player travels right from helicopter toward the actual start ledge.");
            Capture(stage, "02-jump");
            while (arrival.IsActive && Time.realtimeSinceStartup < deadline) yield return null;
            yield return new WaitForSecondsRealtime(.2f);
            Require(!arrival.IsActive && !player.ExteriorArrivalActive && body.simulated && InputEnabled(player),
                "Landing restores physics and input.");
            Require(PlayerRenderer(player).enabled && PlayerRenderer(player).sortingOrder == 24,
                "Landing restores original character visibility and sorting.");
            Require(Vector2.Distance(player.transform.position, arrival.LandingPosition) < .16f && player.IsGrounded,
                "Player lands on the authored physical start platform.");
            Require(player.AirJumpAvailable && player.AirDashAvailable && player.Spear.gameObject.activeSelf,
                "Spear, air jump and dash are ready after arrival.");
            Capture(stage, "03-landed");
            float x = player.transform.position.x;
            player.DebugSetMove(Vector2.right, true);
            yield return new WaitForSecondsRealtime(.12f);
            player.DebugSetMove(Vector2.zero, false);
            Require(player.transform.position.x > x + .05f, "Production movement works after handoff.");
            Vector2 checkpoint = manager.CurrentCheckpointPosition;
            stage.RestartFromCheckpoint();
            yield return new WaitForSecondsRealtime(.2f);
            Require(!arrival.IsActive && arrival.HasPlayed && InputEnabled(player) && body.simulated,
                "Checkpoint retry does not replay the helicopter and leaves input/physics enabled.");
            Require(Vector2.Distance(player.transform.position, checkpoint) < .16f,
                "Retry uses the existing activated checkpoint, including a terminal touched after landing.");
            Require(!UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty, "Checks did not edit/save the authored map.");
        }

        private static SpriteRenderer PlayerRenderer(MagneticSpearPlayer player) =>
            (SpriteRenderer)typeof(MagneticSpearPlayer).GetField("reviewedRenderer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(player);

        private static void Capture(FoundryStageController stage, string name)
        {
            var camera = stage.stageCamera;
            camera.Render();
            var target = camera.targetTexture;
            if (!target) throw new InvalidOperationException("The game camera has no render target.");
            var previous = RenderTexture.active;
            var texture = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                texture.Apply();
                File.WriteAllBytes(Path.Combine(Output, name + ".png"), texture.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; Object.Destroy(texture); }
        }

        private static void Require(bool valid, string description)
        {
            if (!valid) throw new InvalidOperationException(description);
            checks.Add("PASS: " + description);
        }
    }
}
