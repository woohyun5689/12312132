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
    public static class IpolsTitleChecks
    {
        private const string Output = "output/TitleScreen_20260914";
        private static readonly List<string> Checks = new();
        private static string failure;
        private static bool running;

        [CliCommand("ipols_title_prepare", "Reimport only the approved title assets and inspect the current scene without saving it.")]
        public static object Prepare()
        {
            foreach (var name in new[] { "Background", "Logo", "Menu" })
                AssetDatabase.ImportAsset("Assets/MagneticSpearPrototype/Resources/IpolsTitle/" + name + ".png",
                    ImportAssetOptions.ForceUpdate);
            return Status();
        }

        [CliCommand("ipols_title_status", "Inspect title state and acceptance-check results.")]
        public static object Status()
        {
            var title = Object.FindFirstObjectByType<IpolsTitleScreen>();
            var manager = MagneticGameManager.Instance;
            return new { running, failure, checks = Checks.ToArray(), playing = EditorApplication.isPlaying,
                title = title && title.IsVisible, assets = title && title.AssetsReady,
                settings = title && title.SettingsOpen, selection = title ? title.SelectedIndex : -1,
                timeScale = Time.timeScale, health = manager && manager.Player ? manager.Player.Health : -1 };
        }

        [CliCommand("ipols_title_checks", "In fresh Play, verify the actual title, input lock, settings and gameplay transition, capturing full Game View frames. Does not save or modify the scene.")]
        public static object Run()
        {
            if (!EditorApplication.isPlaying || running) throw new InvalidOperationException("Fresh Play is required.");
            var title = Object.FindFirstObjectByType<IpolsTitleScreen>();
            if (!title || !title.IsVisible) throw new InvalidOperationException("Start from the title screen.");
            Checks.Clear(); failure = null; running = true;
            Directory.CreateDirectory(Output);
            var gameView = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            EditorWindow.GetWindow(gameView).Show();
            title.StartCoroutine(Guard(CheckFlow(title)));
            return new { started = true, output = Path.GetFullPath(Output) };
        }

        [CliCommand("ipols_title_quit_check", "In fresh Play, choose the production Quit button and exit Play using the actual title action.")]
        public static object QuitCheck()
        {
            var title = Object.FindFirstObjectByType<IpolsTitleScreen>();
            if (!title || !title.IsVisible) throw new InvalidOperationException("Title must be visible.");
            title.MoveSelection(-1);
            if (title.SelectedIndex != 3) throw new InvalidOperationException("Quit must be selected.");
            title.ActivateSelected();
            return new { quitRequested = true };
        }

        private static IEnumerator Guard(IEnumerator flow)
        {
            try
            {
                while (true)
                {
                    bool next;
                    try { next = flow.MoveNext(); }
                    catch (Exception exception) { failure = exception.ToString(); Debug.LogException(exception); break; }
                    if (!next) break;
                    yield return flow.Current;
                }
            }
            finally
            {
                (flow as IDisposable)?.Dispose();
                running = false;
                File.WriteAllText(Path.Combine(Output, "checks.txt"),
                    string.Join(Environment.NewLine, Checks) + Environment.NewLine + (failure ?? "PASS"));
            }
        }

        private static IEnumerator CheckFlow(IpolsTitleScreen title)
        {
            var manager = MagneticGameManager.Instance;
            var player = manager.Player;
            bool hadVolume = PlayerPrefs.HasKey(IpolsTitleScreen.VolumePreference);
            float savedVolume = PlayerPrefs.GetFloat(IpolsTitleScreen.VolumePreference, 1);
            float listenerVolume = AudioListener.volume;
            try
            {
                Require(title.AssetsReady, "approved background, transparent logo/menu and shader loaded");
                Require(title.IsVisible && Time.timeScale == 0f, "fresh Play opens the title and pauses simulation");
                var input = typeof(MagneticSpearPlayer).GetField("inputEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
                Require(input != null && !(bool)input.GetValue(player), "player input is disabled on the title");
                var origin = player.transform.position;
                int health = player.Health;
                yield return new WaitForSecondsRealtime(.4f);
                Require(Vector3.Distance(origin, player.transform.position) < .001f && player.Health == health,
                    "player position and health remain stable while the title is open");
                yield return new WaitForEndOfFrame(); Capture("01-title");
                title.MoveSelection(1);
                Require(title.SelectedIndex == 2 && !title.CanContinue, "navigation skips unavailable Continue");
                yield return new WaitForEndOfFrame(); Capture("02-settings-selected");
                title.ActivateSelected();
                Require(title.SettingsOpen && title.IsVisible && Time.timeScale == 0, "Settings does not start gameplay");
                title.SetVolume(.35f);
                Require(Mathf.Approximately(AudioListener.volume, .35f) &&
                    Mathf.Approximately(PlayerPrefs.GetFloat(IpolsTitleScreen.VolumePreference), .35f), "volume changes and persists");
                yield return new WaitForEndOfFrame(); Capture("03-settings");
                title.CloseSettings();
                Require(!title.SettingsOpen && title.IsVisible, "closing Settings returns to the same title");
                title.MoveSelection(-1);
                Require(title.SelectedIndex == 0, "reverse navigation returns to New Game");
                title.ActivateSelected();
                Require(!title.IsVisible && !manager.TitleScreenActive, "New Game closes the title");
                float loadingDeadline=Time.realtimeSinceStartup+5;
                while(manager.NewGameLoadingActive && Time.realtimeSinceStartup<loadingDeadline) yield return null;
                var intro = Object.FindFirstObjectByType<FoundryBriefingIntro>();
                if (intro && intro.IsActive) intro.ProcessInput(false,true,FoundryBriefingIntro.SkipHoldDuration);
                float arrivalDeadline = Time.realtimeSinceStartup + 8f;
                while (manager.OpeningArrivalActive && Time.realtimeSinceStartup < arrivalDeadline) yield return null;
                Require(!manager.OpeningArrivalActive, "exterior arrival hands off to gameplay within its bounded duration");
                yield return null; yield return null;
                var field = typeof(MagneticSpearPlayer).GetField("inputEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
                Require(field != null && (bool)field.GetValue(player), "player input is enabled after the transition frame");
                var stage = Object.FindFirstObjectByType<FoundryStageController>();
                stage.SetPaused(true);
                Require(stage.IsPaused && manager.IsPaused && Time.timeScale == 0, "gameplay pause still works");
                stage.ResumePlay();
                Require(!stage.IsPaused && !manager.IsPaused && Time.timeScale == 1, "gameplay resume still works");
                yield return new WaitForSecondsRealtime(.1f);
                yield return new WaitForEndOfFrame(); Capture("04-gameplay");
            }
            finally
            {
                if (hadVolume) PlayerPrefs.SetFloat(IpolsTitleScreen.VolumePreference, savedVolume);
                else PlayerPrefs.DeleteKey(IpolsTitleScreen.VolumePreference);
                PlayerPrefs.Save(); AudioListener.volume = listenerVolume;
            }
        }

        private static void Capture(string name)
        {
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            try { File.WriteAllBytes(Path.Combine(Output, name + ".png"), texture.EncodeToPNG()); }
            finally { Object.Destroy(texture); }
        }

        private static void Require(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
            Checks.Add("PASS " + message);
        }
    }
}
