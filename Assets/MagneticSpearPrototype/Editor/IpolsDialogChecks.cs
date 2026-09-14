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
    public static class IpolsDialogChecks
    {
        private const string Output = "output/DialogIntegration_20260914";
        private static readonly List<string> checks = new();
        private static bool running;
        private static string failure;

        [CliCommand("ipols_dialog_prepare", "Import the five approved dialog textures without saving the scene.")]
        public static object Prepare()
        {
            foreach (string name in new[] { "Panel", "ResultsPanel", "SettingsUI", "PauseUI", "ResultsUI" })
                AssetDatabase.ImportAsset("Assets/MagneticSpearPrototype/Resources/IpolsDialogs/" + name + ".png", ImportAssetOptions.ForceUpdate);
            return Status();
        }

        [CliCommand("ipols_dialog_status", "Read live dialog state and acceptance checks.")]
        public static object Status()
        {
            var title = Object.FindFirstObjectByType<IpolsTitleScreen>();
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            return new { running, failure, checks = checks.ToArray(), playing = EditorApplication.isPlaying,
                settings = title && title.SettingsOpen, title = title && title.IsVisible,
                paused = stage && stage.IsPaused, cleared = stage && stage.IsCleared,
                elapsed = stage ? stage.ElapsedText : null,
                volume = title ? title.MasterVolume : -1,
                checkpoint = stage ? stage.FeedbackCheckpointText : null,
                width = Screen.width, height = Screen.height };
        }

        [CliCommand("ipols_dialog_checks", "Fresh Play: verify live settings, pause/retry, elapsed time and two result records, capture actual UI, then verify replay resets the clock. No scene saves.")]
        public static object Run()
        {
            var title = Object.FindFirstObjectByType<IpolsTitleScreen>();
            if (running || !EditorApplication.isPlaying || !title || !title.IsVisible)
                throw new InvalidOperationException("Start in fresh Play on the title screen.");
            running = true; failure = null; checks.Clear();
            Directory.CreateDirectory(Output);
            var runner = new GameObject("Dialog acceptance checks").AddComponent<IpolsDialogCheckRunner>();
            Object.DontDestroyOnLoad(runner.gameObject);
            EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Show();
            runner.StartCoroutine(Guard(runner, Flow()));
            return new { started = true, output = Path.GetFullPath(Output) };
        }

        private static IEnumerator Guard(IpolsDialogCheckRunner runner, IEnumerator flow)
        {
            bool hadVolume = PlayerPrefs.HasKey(IpolsTitleScreen.VolumePreference);
            float savedVolume = PlayerPrefs.GetFloat(IpolsTitleScreen.VolumePreference, 1);
            float listener = AudioListener.volume;
            try
            {
                while (true)
                {
                    object next;
                    try { if (!flow.MoveNext()) break; next = flow.Current; }
                    catch (Exception error) { failure = error.ToString(); break; }
                    yield return next;
                }
            }
            finally
            {
                (flow as IDisposable)?.Dispose();
                var title = Object.FindFirstObjectByType<IpolsTitleScreen>();
                if (title) title.SetVolume(savedVolume);
                if (hadVolume) PlayerPrefs.SetFloat(IpolsTitleScreen.VolumePreference, savedVolume);
                else PlayerPrefs.DeleteKey(IpolsTitleScreen.VolumePreference);
                PlayerPrefs.Save(); AudioListener.volume = listener;
                running = false;
                File.WriteAllLines(Path.Combine(Output, "checks.txt"), checks);
                if (failure != null) File.AppendAllText(Path.Combine(Output, "checks.txt"), "\nFAIL " + failure);
                else File.AppendAllText(Path.Combine(Output, "checks.txt"), "\nPASS ALL DIALOG CHECKS");
                Object.Destroy(runner.gameObject);
            }
        }

        private static IEnumerator Flow()
        {
            var title = Object.FindFirstObjectByType<IpolsTitleScreen>();
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var manager = MagneticGameManager.Instance;
            Require(title.DialogAssetsReady, "all five approved textures loaded");
            float idleTime = stage.ElapsedSeconds;
            yield return new WaitForSecondsRealtime(.25f);
            Require(stage.ElapsedSeconds == idleTime, "title time is excluded from the record");
            title.MoveSelection(1); title.ActivateSelected();
            Require(title.SettingsOpen && Time.timeScale == 0, "settings open without starting gameplay");
            title.SetVolume(.35f);
            Require(Mathf.Approximately(AudioListener.volume, .35f) &&
                Mathf.Approximately(PlayerPrefs.GetFloat(IpolsTitleScreen.VolumePreference), .35f), "settings update real audio and persisted volume");
            yield return new WaitForEndOfFrame(); Capture("01-settings-35-percent");
            title.SetVolume(.8f);
            Require(Mathf.Approximately(title.MasterVolume, .8f), "settings display source changes from 35% to 80%");
            yield return new WaitForEndOfFrame(); Capture("02-settings-80-percent");
            title.CloseSettings(); title.MoveSelection(-1); title.ActivateSelected();
            yield return null; yield return null;
            Require(!title.IsVisible && InputEnabled(manager.Player), "new game enables player after the transition");
            float start = stage.ElapsedSeconds;
            yield return new WaitForSecondsRealtime(.3f);
            Require(stage.ElapsedSeconds > start + .2f, "record advances during gameplay");
            manager.RequestHitStop(.2f);
            start = stage.ElapsedSeconds;
            yield return new WaitForSecondsRealtime(.25f);
            Require(stage.ElapsedSeconds > start + .18f, "real playing time includes hit-stop rather than slowing the record");
            manager.ActivateCheckpoint("검증 저장 지점", manager.Player.transform.position);
            string savedName = manager.CurrentCheckpointName;
            Vector2 savedPosition = manager.CurrentCheckpointPosition;
            stage.SetPaused(true);
            float pausedAt = stage.ElapsedSeconds;
            Vector3 frozenPosition = manager.Player.transform.position;
            yield return new WaitForSecondsRealtime(.3f);
            Require(stage.DialogAssetsReady && stage.IsPaused && Time.timeScale == 0 && !InputEnabled(manager.Player), "pause window uses approved art and freezes input/simulation");
            Require(stage.ElapsedSeconds == pausedAt && Vector3.Distance(frozenPosition, manager.Player.transform.position) < .001f,
                "pause excludes elapsed time and freezes the player");
            Require(stage.FeedbackCheckpointText == savedName, "pause window reads the current checkpoint instead of baked starting-point text");
            yield return new WaitForEndOfFrame(); Capture("03-pause-checkpoint");
            stage.ResumePlay();
            yield return null; yield return null;
            Require(!stage.IsPaused && InputEnabled(manager.Player), "resume restores gameplay input");
            stage.SetPaused(true); stage.RestartFromCheckpoint();
            yield return null; yield return null;
            Require(!stage.IsPaused && InputEnabled(manager.Player) && manager.CurrentCheckpointName == savedName &&
                Vector2.Distance(manager.Player.transform.position, savedPosition) < .5f, "checkpoint retry resumes at the same saved position");
            Require(stage.ElapsedSeconds >= pausedAt, "checkpoint retry keeps the run timer");

            SetElapsed(stage, 205.8f); stage.CompleteStage();
            Require(stage.ElapsedText == "03:25" && stage.IsCleared && manager.Completed && !InputEnabled(manager.Player),
                "first clear renders supplied run duration as 03:25 and disables player input");
            float finished = stage.ElapsedSeconds;
            yield return new WaitForSecondsRealtime(.3f);
            stage.CompleteStage();
            Require(stage.ElapsedSeconds == finished, "results and repeated clear calls preserve the finished record");
            yield return new WaitForEndOfFrame(); Capture("04-results-03m25s");
            int previousId = stage.GetInstanceID();
            stage.RestartStage();
            yield return null; yield return null;
            stage = Object.FindFirstObjectByType<FoundryStageController>(); manager = MagneticGameManager.Instance;
            Require(stage && stage.GetInstanceID() != previousId && !stage.IsCleared && !manager.TitleScreenActive && stage.ElapsedSeconds < 1,
                "results replay reloads a fresh playable stage and resets the clock; observed " + (stage ? stage.ElapsedSeconds.ToString("F3") : "no stage"));
            yield return null; yield return null;
            Require(InputEnabled(manager.Player), "replay enables controls after the transition frame");
            SetElapsed(stage, 468.4f); stage.CompleteStage();
            Require(stage.ElapsedText == "07:48", "a different clear duration renders 07:48, not the image placeholder or previous record");
            yield return new WaitForEndOfFrame(); Capture("05-results-07m48s");
        }

        private static bool InputEnabled(MagneticSpearPlayer player) => (bool)typeof(MagneticSpearPlayer)
            .GetField("inputEnabled", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(player);
        private static void SetElapsed(FoundryStageController stage, float seconds) => typeof(FoundryStageController)
            .GetField("elapsed", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(stage, seconds);
        private static void Capture(string name)
        {
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            try { File.WriteAllBytes(Path.Combine(Output, name + ".png"), texture.EncodeToPNG()); }
            finally { Object.Destroy(texture); }
        }
        private static void Require(bool pass, string message)
        {
            if (!pass) throw new InvalidOperationException(message);
            checks.Add("PASS " + message);
        }
    }

    public sealed class IpolsDialogCheckRunner : MonoBehaviour { }
}
