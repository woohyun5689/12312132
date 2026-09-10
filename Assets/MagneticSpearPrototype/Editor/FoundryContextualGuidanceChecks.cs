using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryContextualGuidanceChecks
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private const string Report = "output/IronFoundry/contextual-guidance-checks.txt";

        [CliCommand("foundry_context_guidance_status", "Read compact HUD / contextual arrow readiness without changing player, route or scene state.")]
        public static object Status()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage) return new { present = false };
            var arrows = stage.GetComponentsInChildren<SpriteRenderer>()
                .Where(renderer => FoundryStageController.IsContextualRouteArrow(renderer.name)).ToArray();
            int rooms = stage.routeRoomNames == null ? 0 : stage.routeRoomNames.Length;
            var perRoom = new int[rooms];
            foreach (var arrow in arrows)
            {
                int room = 0;
                for (int index = Mathf.Min(rooms, stage.routeRoomStartXs == null ? 0 : stage.routeRoomStartXs.Length) - 1; index >= 0; index--)
                    if (arrow.transform.position.x >= stage.routeRoomStartXs[index]) { room = index; break; }
                if (room < perRoom.Length) perRoom[room]++;
            }
            return new { present = true, play = EditorApplication.isPlaying, sceneDirty = stage.gameObject.scene.isDirty,
                rooms, arrowPiecesPerRoom = perRoom, cachedArrows = stage.ContextualArrowRendererCount,
                visibleArrowPieces = arrows.Count(renderer => renderer.color.a > .05f),
                selectedArrowPieces = arrows.Count(renderer => stage.ContextualArrowTargetAlpha(renderer) > .001f),
                immediateRouteHint = stage.ImmediateRouteHint, currentSegment = stage.CurrentGuidanceStep.SegmentIndex,
                target = new { x = stage.CurrentGuidanceStep.Target.x, y = stage.CurrentGuidanceStep.Target.y },
                direction = new { x = stage.CurrentGuidanceStep.Direction.x, y = stage.CurrentGuidanceStep.Direction.y },
                help = stage.ControlsVisible, expandedRoomHeader = stage.ExpandedRoomHeaderAmount,
                firstTimeOrNeededActionHint = stage.ContextActionHintVisible, quietAmount = stage.GuidanceQuietAmount,
                idleSeconds = stage.GuidanceIdleSeconds, health = stage.FeedbackHealthText, spear = stage.FeedbackSpearStatus };
        }

        [CliCommand("foundry_context_guidance_checks", "Check actual runtime HUD policy and arrow alpha-only behavior synchronously; restore all temporary presentation overrides. No physics/scene saves.")]
        public static object Run()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused)
                throw new InvalidOperationException("초기화된 Play 모드에서 실행하세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var manager = MagneticGameManager.Instance;
            var player = manager ? manager.Player : null;
            if (!stage || !player || stage.IsPaused || stage.IsCleared || manager.IsRespawning ||
                stage.ContextualArrowRendererCount == 0)
                throw new InvalidOperationException("일시정지·복귀 중이 아닌 Foundry 플레이와 초기화된 문맥 화살표가 필요합니다.");

            var records = ((IEnumerable)Get(stage, "guidanceArrows")).Cast<object>()
                .Select(record => new ArrowSnapshot((SpriteRenderer)Get(record, "Renderer"), (float)Get(record, "OriginalAlpha"))).ToArray();
            bool help = stage.ControlsVisible;
            float quiet = stage.GuidanceQuietAmount;
            float header = (float)Get(stage, "guidanceHeaderRemaining");
            float idle = stage.GuidanceIdleSeconds;
            Vector3 playerPosition = player.transform.position;
            Vector2 playerVelocity = player.Velocity;
            int health = player.Health;
            bool input = (bool)Get(player, "inputEnabled");
            Vector2 checkpoint = manager.CurrentCheckpointPosition;
            bool dirty = stage.gameObject.scene.isDirty;
            var checks = new List<string>();
            try
            {
                Require(FoundryStageController.EvaluateRouteArrowAlpha(8f, 0f, 0f, false) <= .25f,
                    "Nearby arrows remain restrained outside explicit guidance.", checks);
                Require(FoundryStageController.EvaluateRouteArrowAlpha(60f, 0f, 0f, false) == 0f,
                    "Distant route arrows are hidden during normal play.", checks);
                Require(FoundryStageController.EvaluateRouteArrowAlpha(8f, 22f, 0f, false) < .05f,
                    "High-speed movement suppresses nearby route arrows.", checks);
                Require(FoundryStageController.EvaluateRouteArrowAlpha(8f, 0f, 9f, false) >= .9f &&
                    FoundryStageController.EvaluateRouteArrowAlpha(22f, 0f, 9f, false) > 0f,
                    "Pausing navigation restores clear nearby directions with a wider radius.", checks);
                Require(FoundryStageController.EvaluateRouteArrowAlpha(1000f, 22f, 0f, true) == 1f,
                    "Explicit help overrides suppression without a distance or speed lockout.", checks);
                Require(!FoundryStageController.IsContextualRouteArrow("창 부착 가능 · 표면 각인") &&
                    !FoundryStageController.IsContextualRouteArrow("체크포인트 표시등") &&
                    FoundryStageController.IsContextualRouteArrow("Flow Arrow Head"),
                    "Only exact authored route-arrow names qualify; hook/checkpoint indicators do not.", checks);

                stage.SetControlsVisible(false);
                Set(stage, "guidanceHeaderRemaining", 0f);
                Set(stage, "guidanceQuietAmount", 1f);
                Require(stage.ExpandedRoomHeaderAmount == 0f && !stage.ContextActionHintVisible,
                    "Finished room intro and fast action use compact state without an explanatory panel.", checks);
                stage.SetControlsVisible(true);
                Require(stage.ExpandedRoomHeaderAmount == 1f && !stage.ContextActionHintVisible,
                    "H/F1 expanded help restores room information and avoids duplicate action tips.", checks);
                typeof(FoundryStageController).GetMethod("RefreshContextualGuidanceArrows", Fields)
                    .Invoke(stage, new object[] { 1f });
                Require(records.All(record => Mathf.Abs(record.Renderer.color.a - stage.ContextualArrowTargetAlpha(record.Renderer)) < .001f),
                    "Actual help highlights only current-leg arrows; other floors/opposite directions are hidden.", checks);
                Require(records.All(record => record.NonAlphaUnchanged()),
                    "Arrow RGB, material, sprite, enabled state and transforms remain unchanged.", checks);
                Require(player.transform.position == playerPosition && player.Velocity == playerVelocity &&
                    player.Health == health && (bool)Get(player, "inputEnabled") == input &&
                    manager.CurrentCheckpointPosition == checkpoint && stage.gameObject.scene.isDirty == dirty,
                    "Player controls/physics/health, checkpoint and scene dirty state remain unchanged.", checks);
            }
            finally
            {
                stage.SetControlsVisible(help);
                Set(stage, "guidanceQuietAmount", quiet);
                Set(stage, "guidanceHeaderRemaining", header);
                Set(stage, "guidanceIdleSeconds", idle);
                foreach (var record in records) if (record.Renderer) record.Renderer.color = record.Color;
            }
            Directory.CreateDirectory("output/IronFoundry");
            File.WriteAllLines(Report, new[] { "Foundry contextual guidance checks: " + checks.Count + " PASS",
                "Synchronous runtime presentation checks; no player movement, physics tick, scene save or route mutation." }.Concat(checks));
            return new { passed = checks.Count, failures = 0, arrowPieces = records.Length, report = Report };
        }

        private static void Require(bool condition, string label, ICollection<string> checks)
        {
            if (!condition) throw new InvalidOperationException(label);
            checks.Add("PASS: " + label);
        }
        private static object Get(object target, string field) => target.GetType().GetField(field, Fields).GetValue(target);
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, Fields).SetValue(target, value);

        private sealed class ArrowSnapshot
        {
            public readonly SpriteRenderer Renderer;
            public readonly float OriginalAlpha;
            public readonly Color Color;
            private readonly Material material;
            private readonly Sprite sprite;
            private readonly bool enabled, active;
            private readonly Vector3 position, scale;
            private readonly Quaternion rotation;
            public ArrowSnapshot(SpriteRenderer renderer, float originalAlpha)
            {
                Renderer = renderer; OriginalAlpha = originalAlpha; Color = renderer.color;
                material = renderer.sharedMaterial; sprite = renderer.sprite;
                enabled = renderer.enabled; active = renderer.gameObject.activeSelf;
                position = renderer.transform.position; scale = renderer.transform.localScale; rotation = renderer.transform.rotation;
            }
            public bool NonAlphaUnchanged() => Renderer && Renderer.color.r == Color.r && Renderer.color.g == Color.g &&
                Renderer.color.b == Color.b && Renderer.sharedMaterial == material && Renderer.sprite == sprite &&
                Renderer.enabled == enabled && Renderer.gameObject.activeSelf == active && Renderer.transform.position == position &&
                Renderer.transform.localScale == scale && Renderer.transform.rotation == rotation;
        }
    }
}
