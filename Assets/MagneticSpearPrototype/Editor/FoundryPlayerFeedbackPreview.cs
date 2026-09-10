using System;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryPlayerFeedbackPreview
    {
        [CliCommand("foundry_feedback_preview", "In Play mode, display the real pause menu or resume for HUD screenshots. Does not edit the scene or map.")]
        public static object Preview([CliArg("mode", "pause or play")] string mode = "pause")
        {
            if (!EditorApplication.isPlaying) throw new InvalidOperationException("Play 모드에서 확인하세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || stage.IsCleared) throw new InvalidOperationException("진행 중인 Foundry 스테이지가 필요합니다.");
            if (mode == "pause") stage.SetPaused(true);
            else if (mode == "play") stage.ResumePlay();
            else throw new ArgumentException("mode는 pause 또는 play입니다.");
            return new { paused = stage.IsPaused, health = stage.FeedbackHealthText,
                spear = stage.FeedbackSpearStatus, checkpoint = stage.FeedbackCheckpointText,
                timeScale = Time.timeScale };
        }
    }
}
