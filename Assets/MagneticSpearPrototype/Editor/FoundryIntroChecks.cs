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
    public static class FoundryIntroChecks
    {
        private const string Output = "output/BriefingIntro_20260914";
        private static readonly List<string> checks = new();
        private static bool running;
        private static string failure;
        private static bool InputEnabled(MagneticSpearPlayer p) =>
            (bool)typeof(MagneticSpearPlayer).GetField("inputEnabled",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(p);

        [CliCommand("foundry_intro_status", "Inspect the interactive briefing and latest acceptance checks.")]
        public static object Status()
        {
            var intro = Object.FindFirstObjectByType<FoundryBriefingIntro>();
            var manager = MagneticGameManager.Instance;
            return new { running,failure,checks=checks.ToArray(),playing=EditorApplication.isPlaying,
                title=manager && manager.TitleScreenActive, active=intro && intro.IsActive, assets=intro && intro.AssetsReady,
                page=intro ? intro.PageIndex : -1, text=intro ? intro.CurrentText : null,
                controls=intro && intro.ShowingControls, skip=intro ? intro.SkipProgress : 0,
                reason=intro ? intro.CompletionReason : null, timeScale=Time.timeScale,
                arrival=manager && manager.OpeningArrivalActive,
                sceneDirty=UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty };
        }

        [CliCommand("foundry_intro_click_checks", "Fresh Play: check click-through briefing, stable controls page, player silence and arrival handoff.")]
        public static object ClickChecks() => Run("click",false,false);
        [CliCommand("foundry_intro_skip_checks", "Fresh Play: verify continuous ESC hold, release/reset, glyph-fill captures and real five-second skip.")]
        public static object SkipChecks() => Run("skip",true,false);
        [CliCommand("foundry_intro_cancel_checks", "Fresh Play: verify retry during briefing restores simulation and input without replay.")]
        public static object CancelChecks() => Run("cancel",false,true);

        private static object Run(string name,bool skip,bool cancel)
        {
            var intro=Object.FindFirstObjectByType<FoundryBriefingIntro>();
            if (!EditorApplication.isPlaying || !intro || !MagneticGameManager.Instance.TitleScreenActive || running)
                throw new InvalidOperationException("Fresh Play with title visible required.");
            checks.Clear(); failure=null; running=true;
            Directory.CreateDirectory(Output);
            EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Show();
            intro.StartCoroutine(Guard(Flow(intro,skip,cancel),name,intro));
            return new {started=true};
        }

        private static IEnumerator Guard(IEnumerator flow,string name,FoundryBriefingIntro intro)
        {
            try
            {
                while (true)
                {
                    bool next;
                    try { next=flow.MoveNext(); }
                    catch(Exception e) { failure=e.ToString(); Debug.LogException(e); break; }
                    if (!next) break;
                    yield return flow.Current;
                }
            }
            finally
            {
                intro.EditorEscapeHeld=null;
                running=false;
                File.WriteAllText(Path.Combine(Output,name+"-checks.txt"),string.Join("\n",checks)+"\n"+(failure??"PASS"));
            }
        }

        private static IEnumerator Flow(FoundryBriefingIntro intro,bool skip,bool cancel)
        {
            var manager=MagneticGameManager.Instance;
            var player=manager.Player;
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            var arrival=Object.FindFirstObjectByType<FoundryHelicopterArrival>();
            intro.EditorEscapeHeld=false;
            var title=Object.FindFirstObjectByType<IpolsTitleScreen>();
            if (title.SettingsOpen) title.CloseSettings();
            for(int i=0;i<4 && title.SelectedIndex!=0;i++) title.MoveSelection(1);
            title.ActivateSelected();
            float loadingDeadline=Time.realtimeSinceStartup+5;
            while(manager.NewGameLoadingActive && Time.realtimeSinceStartup<loadingDeadline) yield return null;
            Require(intro.AssetsReady && intro.IsActive && !manager.TitleScreenActive,"New Game loads the live intro and approved assets.");
            Require(intro.PageIndex==0 && !InputEnabled(player) && Time.timeScale==0 && !arrival.HasPlayed,
                "Title click does not advance the first line; gameplay and exterior entry wait.");
            Require(intro.CurrentText.Contains("실험체 E-0623"),"Robot uses the exact subject identifier.");
            Vector3 position=player.transform.position;
            float stageTime=stage.ElapsedSeconds;
            yield return new WaitForSecondsRealtime(.85f);
            Require(intro.PageIndex==0 && Vector3.Distance(position,player.transform.position)<.001f &&
                Mathf.Abs(stage.ElapsedSeconds-stageTime)<.001f,"Dialogue waits for clicks; gameplay position and timer stay frozen.");
            Require(!player.TakeDamage(1,Vector2.zero),"Briefing prevents gameplay damage.");
            stage.SetPaused(true);
            Require(!stage.IsPaused && !manager.IsPaused && intro.IsActive,"Intro does not open the gameplay pause menu.");
            yield return new WaitForEndOfFrame(); Capture("01-dialogue");

            if(cancel)
            {
                stage.RestartFromCheckpoint();
                yield return new WaitForSecondsRealtime(.2f);
                Require(!intro.IsActive && Time.timeScale==1 && InputEnabled(player) && player.GetComponent<Rigidbody2D>().simulated,
                    "Retry cancels briefing and restores playable physics/input.");
                Require(!intro.TryBegin(),"Cancelled briefing cannot replay in the same session.");
                yield break;
            }
            intro.ProcessInput(true,false,0);
            Require(intro.PageIndex==1 && intro.CurrentPage.speaker=="player" && intro.CurrentText=="...",
                "One click advances to the subject's ellipsis-only response.");
            yield return new WaitForEndOfFrame(); Capture("02-subject");
            intro.ProcessInput(true,false,0);
            intro.ProcessInput(true,false,0);
            Require(intro.PageIndex==3 && intro.ShowingControls,"Click progression reaches the controls card including wall actions.");
            yield return new WaitForSecondsRealtime(.5f);
            Require(intro.PageIndex==3,"Controls remain visible until clicked.");
            yield return new WaitForEndOfFrame(); Capture("03-controls");
            if(skip)
            {
                double heldAt=Time.realtimeSinceStartupAsDouble;
                intro.EditorEscapeHeld=true;
                yield return new WaitForSecondsRealtime(2.5f);
                Require(intro.IsActive && intro.SkipProgress>.45f && intro.SkipProgress<.65f,
                    "ESC fills the SKIP glyphs halfway while game time is frozen. Progress="+intro.SkipProgress);
                yield return new WaitForEndOfFrame(); Capture("04-skip-half");
                intro.EditorEscapeHeld=false;
                yield return null; yield return null;
                Require(intro.IsActive && intro.SkipProgress==0,"Releasing ESC resets the hold; separate presses cannot accumulate.");
                heldAt=Time.realtimeSinceStartupAsDouble;
                intro.EditorEscapeHeld=true;
                yield return new WaitForSecondsRealtime(4.5f);
                Require(intro.IsActive && intro.SkipProgress>=.85f,"A hold shorter than five seconds cannot skip.");
                yield return new WaitForEndOfFrame(); Capture("05-skip-nearly-full");
                while(intro.IsActive && Time.realtimeSinceStartupAsDouble-heldAt<6) yield return null;
                double duration=Time.realtimeSinceStartupAsDouble-heldAt;
                Require(!intro.IsActive && intro.CompletionReason=="skipped" && duration>=4.9 && duration<5.6,
                    "Continuous ESC skips after five real seconds.");
                intro.EditorEscapeHeld=false;
            }
            else
            {
                intro.ProcessInput(true,false,0);
                Require(intro.PageIndex==4 && intro.ShowingSurfaces,"Clicking controls opens the surface guide image.");
                while(intro.PageIndex < intro.PageCount-2) intro.ProcessInput(true,false,0);
                intro.ProcessInput(true,false,0);
                Require(intro.CurrentText=="...","Final player response remains ellipsis only.");
                intro.ProcessInput(true,false,0);
                Require(!intro.IsActive && intro.CompletionReason=="completed","Last click finishes the intro without a timed transition.");
            }
            Require(arrival.IsActive && Time.timeScale==1 && !InputEnabled(player),
                "Completing or skipping the intro starts exterior helicopter exit with input locked.");
            yield return new WaitForEndOfFrame(); Capture("06-exterior-handoff");
            float deadline=Time.realtimeSinceStartup+5;
            while(arrival.IsActive && Time.realtimeSinceStartup<deadline) yield return null;
            yield return new WaitForSecondsRealtime(.2f);
            Require(!arrival.IsActive && InputEnabled(player) && player.IsGrounded,"Landing hands off to normal gameplay.");
            stage.SetPaused(true);
            Require(stage.IsPaused && Time.timeScale==0,"Ordinary gameplay pause still works after the intro.");
            stage.ResumePlay();
            yield return null; yield return null;
            stage.RestartFromCheckpoint();
            yield return new WaitForSecondsRealtime(.2f);
            Require(!intro.IsActive && !arrival.IsActive && !intro.TryBegin() && InputEnabled(player),
                "Checkpoint retry leaves gameplay enabled without replaying either opening.");
            Require(!UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty,"Authored map was not modified by checks.");
        }

        private static void Capture(string name)
        {
            var frame=ScreenCapture.CaptureScreenshotAsTexture();
            try { File.WriteAllBytes(Path.Combine(Output,name+".png"),frame.EncodeToPNG()); }
            finally { Object.Destroy(frame); }
        }
        private static void Require(bool valid,string message)
        {
            if(!valid) throw new InvalidOperationException(message);
            checks.Add("PASS: "+message);
        }
    }
}
