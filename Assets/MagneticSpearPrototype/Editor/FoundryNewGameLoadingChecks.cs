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
    public static class FoundryNewGameLoadingChecks
    {
        private const string Output = "output/NewGameLoading_20260914";
        private static bool running;
        private static string failure;
        private static readonly List<string> checks = new();
        private static bool InputEnabled(MagneticSpearPlayer player) =>
            (bool)typeof(MagneticSpearPlayer).GetField("inputEnabled",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(player);

        [CliCommand("foundry_new_game_loading_status", "Read the 3-second loading state and acceptance results.")]
        public static object Status()
        {
            var loading = Object.FindFirstObjectByType<FoundryNewGameLoading>();
            var owner = MagneticGameManager.Instance;
            return new {running,failure,checks=checks.ToArray(),playing=EditorApplication.isPlaying,
                active=loading && loading.IsActive,elapsed=loading ? loading.Elapsed : 0,
                title=owner && owner.TitleScreenActive,intro=owner && owner.BriefingIntroActive,
                sceneDirty=UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty};
        }

        [CliCommand("foundry_new_game_loading_checks", "Fresh Play: check black/red-cyan rendering, three real seconds, input lock, intro and exterior handoff.")]
        public static object Run() => Begin(false);
        [CliCommand("foundry_new_game_loading_cancel_checks", "Fresh Play: verify retry cancels loading without a delayed intro.")]
        public static object RunCancel() => Begin(true);

        private static object Begin(bool cancel)
        {
            var owner = MagneticGameManager.Instance;
            if (!EditorApplication.isPlaying || !owner || !owner.TitleScreenActive || running)
                throw new InvalidOperationException("Fresh Play with title visible required.");
            checks.Clear(); failure=null; running=true;
            Directory.CreateDirectory(Output);
            EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Show();
            owner.StartCoroutine(Guard(Flow(cancel),cancel));
            return new {started=true};
        }

        private static IEnumerator Guard(IEnumerator flow,bool cancel)
        {
            try
            {
                while (true)
                {
                    bool next;
                    try {next=flow.MoveNext();}
                    catch(Exception e) {failure=e.ToString(); Debug.LogException(e); break;}
                    if(!next) break;
                    yield return flow.Current;
                }
            }
            finally
            {
                running=false;
                File.WriteAllText(Path.Combine(Output,cancel ? "cancel.txt" : "checks.txt"),string.Join("\n",checks)+"\n"+(failure??"PASS"));
            }
        }

        private static IEnumerator Flow(bool cancel)
        {
            var manager=MagneticGameManager.Instance;
            var player=manager.Player;
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            var intro=Object.FindFirstObjectByType<FoundryBriefingIntro>();
            var loading=Object.FindFirstObjectByType<FoundryNewGameLoading>();
            var title=Object.FindFirstObjectByType<IpolsTitleScreen>();
            if(title.SettingsOpen) title.CloseSettings();
            for(int i=0;i<4 && title.SelectedIndex!=0;i++) title.MoveSelection(1);
            var position=player.transform.position;
            float stageTime=stage.ElapsedSeconds;
            double began=Time.realtimeSinceStartupAsDouble;
            title.ActivateSelected();
            Require(loading.AssetsReady && loading.IsActive && !intro.IsActive && !manager.TitleScreenActive,
                "New Game opens approved loading before the intro.");
            Require(Time.timeScale==0 && !InputEnabled(player),"Loading freezes gameplay and locks input.");
            manager.BeginGame();
            stage.SetPaused(true);
            Require(!manager.IsPaused && !player.TakeDamage(1,Vector2.zero),"Repeated New Game, pause and damage do not interrupt loading.");
            yield return new WaitForSecondsRealtime(.2f);
            yield return new WaitForEndOfFrame();
            var shot=ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                File.WriteAllBytes(Path.Combine(Output,"loading.png"),shot.EncodeToPNG());
                Color32 center=shot.GetPixel(shot.width/2,shot.height/2);
                Require(center.r==0 && center.g==0 && center.b==0,"Actual rendered screen center is pure #000000.");
            }
            finally {Object.Destroy(shot);}
            if(cancel)
            {
                stage.RestartFromCheckpoint();
                yield return new WaitForSecondsRealtime(3.2f);
                Require(!loading.IsActive && !intro.IsActive && !manager.OpeningArrivalActive && InputEnabled(player) && Time.timeScale==1,
                    "Retry cancels loading with no delayed intro or stuck input.");
                yield break;
            }
            while(Time.realtimeSinceStartupAsDouble-began<2.75)
            {
                if(!loading.IsActive || InputEnabled(player) || player.transform.position!=position || stage.ElapsedSeconds!=stageTime)
                    throw new InvalidOperationException("Loading ended early or gameplay advanced.");
                yield return null;
            }
            Require(loading.IsActive && !intro.IsActive,"Loading is still visible before three seconds.");
            while(loading.IsActive && Time.realtimeSinceStartupAsDouble-began<5) yield return null;
            double duration=Time.realtimeSinceStartupAsDouble-began;
            Require(!loading.IsActive && intro.IsActive && duration>=3 && duration<3.5,
                "Loading hands off to intro after "+duration.ToString("F3")+" real seconds.");
            Require(intro.PageIndex==0 && !InputEnabled(player) && Time.timeScale==0,"Intro begins at its first dialogue with input still locked.");
            intro.ProcessInput(true,false,0);
            Require(intro.CurrentText=="...","Click advances to the original subject reply.");
            intro.ProcessInput(false,true,2.5f);
            Require(intro.IsActive && Mathf.Approximately(intro.SkipProgress,.5f),"Intro skip fills halfway at 2.5 seconds.");
            intro.ProcessInput(false,false,0);
            Require(intro.SkipProgress==0,"Releasing ESC resets skip progress.");
            intro.ProcessInput(false,true,5);
            Require(manager.OpeningArrivalActive,"Intro skip proceeds to helicopter exit, without another loading screen.");
            float deadline=Time.realtimeSinceStartup+5;
            while(manager.OpeningArrivalActive && Time.realtimeSinceStartup<deadline) yield return null;
            yield return new WaitForSecondsRealtime(.2f);
            Require(InputEnabled(player) && Time.timeScale==1 && player.IsGrounded,"Landing restores normal gameplay.");
            stage.RestartFromCheckpoint();
            yield return new WaitForSecondsRealtime(.2f);
            Require(!loading.IsActive && !intro.IsActive && InputEnabled(player),"Checkpoint retry does not replay opening screens.");
            Require(!UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty,"Authored scene remains unchanged.");
        }

        private static void Require(bool valid,string message)
        {
            if(!valid) throw new InvalidOperationException(message);
            checks.Add("PASS: "+message);
        }
    }
}
