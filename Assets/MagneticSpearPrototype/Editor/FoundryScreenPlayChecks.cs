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
    /// <summary>Bounded checks of the authored entrance, not a full-route reachability test.</summary>
    public static class FoundryScreenPlayChecks
    {
        private const string ReportPath = "output/IronFoundry/screen-play-checks.txt";
        private static bool running;

        [CliCommand("foundry_screen_play_checks",
            "In Play mode, check the actual rooftop landing, first spear anchor, camera framing and three parallax layers. Restores the player to the start; writes a bounded smoke-test report.",
            Tags = new[] { "tests" })]
        public static object Run()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused)
                throw new InvalidOperationException("Enter unpaused Play mode before running screen checks.");
            if (running) return new { started = false, running = true, report = ReportPath };
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || !stage.playerStart || !stage.stageCamera || !MagneticGameManager.Instance ||
                !MagneticGameManager.Instance.Player)
                throw new InvalidOperationException("The playable Foundry scene is not ready.");
            running = true;
            stage.StartCoroutine(Check(stage));
            return new { started = true, running = true, report = ReportPath };
        }

        private static IEnumerator Check(FoundryStageController stage)
        {
            Directory.CreateDirectory("output/IronFoundry");
            var results = new List<string> { "RUNNING: authored rooftop entrance / first anchor / framing / parallax" };
            File.WriteAllLines(ReportPath, results);
            var player = MagneticGameManager.Instance.Player;
            var body = player.GetComponent<Rigidbody2D>();
            var camera = stage.stageCamera;
            var constraints = body.constraints;
            float timeScale = Time.timeScale;
            bool inputEnabled = ReadPlayerField<bool>(player, "inputEnabled");
            bool debugMove = ReadPlayerField<bool>(player, "debugMoveOverride");
            bool debugPull = ReadPlayerField<bool>(player, "debugPull");
            Vector2 debugInput = ReadPlayerField<Vector2>(player, "debugMoveInput");
            bool completed = false;
            try
            {
                Time.timeScale = 1f;
                Require(Vector2.Distance(stage.playerStart.position, new Vector2(8f, 9.05f)) < 0.1f,
                    "Authored rooftop start is (8, 9.05)", results);
                player.RecoverAt(stage.playerStart.position);
                player.SetInputEnabled(false);
                player.DebugSetMove(Vector2.zero, true);
                player.DebugSetPull(false);
                body.constraints = RigidbodyConstraints2D.FreezeRotation;
                Physics2D.SyncTransforms();
                float deadline = Time.realtimeSinceStartup + 0.9f;
                while (Time.realtimeSinceStartup < deadline) yield return null;
                Require(player.IsGrounded && Mathf.Abs(player.transform.position.y - 9f) < 0.2f,
                    "Player settles on the actual rooftop collider; position=" + player.transform.position, results);
                Require(Mathf.Abs(player.CombatSettings.MaximumRange - 18f) < 0.01f,
                    "Existing spear range remains 18 world units", results);

                body.constraints = RigidbodyConstraints2D.FreezeAll;
                Vector2 firstAnchor = new Vector2(18f, 20f);
                Require(player.Spear.DebugThrowAt(firstAnchor), "First-anchor throw request is accepted", results);
                deadline = Time.realtimeSinceStartup + 1.5f;
                while (player.Spear.State != SpearState.Anchored && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Require(player.Spear.State == SpearState.Anchored && player.Traversal.HasRope &&
                        Vector2.Distance(player.Spear.AnchorPosition, firstAnchor) < 1.5f,
                    "Spear physically attaches to the authored first anchor within 1.5 s; state=" +
                    player.Spear.State + ", anchor=" + player.Spear.AnchorPosition, results);

                deadline = Time.realtimeSinceStartup + 0.6f;
                while (Time.realtimeSinceStartup < deadline) yield return null;
                var foot = camera.WorldToViewportPoint(player.transform.position);
                var head = camera.WorldToViewportPoint(player.transform.position + Vector3.up * 2.05f);
                var anchor = camera.WorldToViewportPoint(player.Spear.AnchorPosition);
                Require(Inside(foot) && Inside(head) && Inside(anchor),
                    "Player silhouette and first anchor are inside the settled viewport; foot=" + foot +
                    ", head=" + head + ", anchor=" + anchor, results);
                Require(head.y - foot.y >= 0.07f && head.y - foot.y <= 0.09f,
                    "Player screen-height ratio is 7–9%; measured=" + (head.y - foot.y).ToString("F4"), results);
                CheckParallax(stage, results);
                results.Add("ALL PASS: bounded entrance smoke check only; full route was not simulated.");
                completed = true;
            }
            finally
            {
                player.DebugSetPull(false);
                player.DebugSetMove(Vector2.zero, false);
                player.RecoverAt(stage.playerStart.position);
                body.constraints = constraints;
                player.SetInputEnabled(inputEnabled);
                player.DebugSetMove(debugInput, debugMove);
                player.DebugSetPull(debugPull);
                Physics2D.SyncTransforms();
                Time.timeScale = timeScale;
                running = false;
                if (!completed && !results.Any(line => line.StartsWith("FAIL:")))
                    results.Add("FAIL: smoke check interrupted before completion; inspect the Unity Console.");
                File.WriteAllLines(ReportPath, results);
                if (completed) Debug.Log("[FOUNDRY SCREEN CHECKS] ALL PASS — " + ReportPath);
            }
        }

        private static void CheckParallax(FoundryStageController stage, List<string> results)
        {
            var backdrop = stage.GetComponentInChildren<FoundryBackdropLayers>(true);
            Require(backdrop, "Authored three-layer backdrop exists", results);
            var renderers = backdrop.GetComponentsInChildren<SpriteRenderer>(true)
                .OrderBy(renderer => renderer.sortingOrder).ToArray();
            Require(renderers.Length == 27 && renderers.All(renderer => renderer.sprite && renderer.enabled),
                "All 27 authored background renderers remain enabled with sprites", results);
            var layerOrders = renderers.Select(renderer => renderer.sortingOrder).Distinct().ToArray();
            Require(layerOrders.Length == 3 && layerOrders.All(order =>
                    renderers.Count(renderer => renderer.sortingOrder == order) == 9),
                "Backdrop has exactly three layers of nine authored renderers", results);
            var camera = stage.stageCamera;
            Vector3 cameraPosition = camera.transform.position;
            Vector2 origin = backdrop.ReferenceOrigin;
            backdrop.RefreshPositions();
            var positions = renderers.Select(renderer => renderer.transform.position).ToArray();
            var sprites = renderers.Select(renderer => renderer.sprite).ToArray();
            try
            {
                camera.transform.position = cameraPosition + Vector3.right * 10f;
                backdrop.RefreshPositions();
                float[] expected = { 8.8f, 7f, 5f };
                for (int layer = 0; layer < 3; layer++)
                {
                    for (int tile = 0; tile < 9; tile++)
                    {
                        int index = layer * 9 + tile;
                        float delta = renderers[index].transform.position.x - positions[index].x;
                        float span = renderers[index].bounds.size.x;
                        // Recycled image copies may wrap by a whole image width.
                        float unwrapped = delta - Mathf.Round((delta - expected[layer]) / span) * span;
                        Require(Mathf.Abs(unwrapped - expected[layer]) < 0.02f &&
                                Mathf.Abs(renderers[index].transform.position.y - positions[index].y) < 0.02f,
                            "Layer " + layer + " tile " + tile + " responds to 10-unit camera travel: " +
                            unwrapped.ToString("F3") + " (expected " + expected[layer] + ")", results);
                    }
                }
                Require(backdrop.ReferenceOrigin == origin && renderers.Select(renderer => renderer.sprite).SequenceEqual(sprites),
                    "Camera travel preserves the stage background sprites and fixed origin", results);
            }
            finally
            {
                camera.transform.position = cameraPosition;
                backdrop.RefreshPositions();
            }
        }

        private static bool Inside(Vector3 viewport) => viewport.z > 0f && viewport.x > 0.025f &&
            viewport.x < 0.975f && viewport.y > 0.025f && viewport.y < 0.975f;

        private static T ReadPlayerField<T>(MagneticSpearPlayer player, string name) =>
            (T)typeof(MagneticSpearPlayer).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(player);

        private static void Require(bool condition, string description, List<string> results)
        {
            results.Add((condition ? "PASS: " : "FAIL: ") + description);
            if (condition) return;
            File.WriteAllLines(ReportPath, results);
            throw new InvalidOperationException("[FOUNDRY SCREEN CHECKS] " + description);
        }
    }
}
