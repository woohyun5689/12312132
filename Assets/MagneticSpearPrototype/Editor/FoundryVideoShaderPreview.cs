using System;
using System.Collections;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryVideoShaderPreview
    {
        [CliCommand("foundry_video_shader_preview_attachment", "In fresh live Play, throw at a real overhead surface and pause on the actual attachment flash for visual review. No scene/profile save; stop Play to discard the preview.")]
        public static object Preview()
        {
            var manager = MagneticGameManager.Instance;
            var player = manager ? manager.Player : null;
            var stage = UnityEngine.Object.FindFirstObjectByType<FoundryStageController>();
            var effect = stage && stage.stageCamera ? stage.stageCamera.GetComponent<FoundryPixelAtmosphere>() : null;
            if (!EditorApplication.isPlaying || EditorApplication.isPaused || !stage || stage.IsPaused ||
                !player || !player.IsGrounded || player.Spear.State != SpearState.Held ||
                !effect || !effect.VideoEffectsReady || effect.VideoEffectsBypassed)
                throw new InvalidOperationException("효과가 켜진 Play 모드의 안전한 바닥에서 창을 든 상태로 실행하세요.");
            if (!player.Spear.TryGetActionAim(Vector2.up, out var aim, out var anchor))
                throw new InvalidOperationException("현재 위치 위쪽에 실제 부착면이 없습니다.");
            int before = effect.AttachmentFlashCount;
            if (!player.Spear.Throw(aim, true)) throw new InvalidOperationException("실제 투척 시작 실패");
            stage.StartCoroutine(PauseAtAttachment(player, effect, before));
            return new { started = true, targetX = anchor.x, targetY = anchor.y, previousFlashCount = before };
        }

        private static IEnumerator PauseAtAttachment(MagneticSpearPlayer player, FoundryPixelAtmosphere effect, int before)
        {
            float until = Time.realtimeSinceStartup + 1.5f;
            while (player && player.Spear.State == SpearState.Flying && Time.realtimeSinceStartup < until)
                yield return null;
            if (!player || !effect || player.Spear.State != SpearState.Anchored || effect.AttachmentFlashCount <= before)
            {
                Debug.LogWarning("[VIDEO SHADER PREVIEW] 실제 부착 섬광이 없어 일시정지하지 않았습니다.");
                yield break;
            }
            // Let the camera render the real first contact frame before freezing.
            yield return null;
            EditorApplication.isPaused = true;
            Debug.Log("[VIDEO SHADER PREVIEW] 실제 창 부착 섬광에서 편집기 일시정지. Play 종료 시 원래 씬으로 돌아갑니다.");
        }
    }
}
