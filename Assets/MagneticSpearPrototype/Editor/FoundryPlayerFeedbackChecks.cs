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
    // Runtime-only smoke checks. No scene saving, level rebuilding, material
    // edits, synthetic spear states, or direct checkpoint activation calls.
    public static class FoundryPlayerFeedbackChecks
    {
        private const string Report = "output/IronFoundry/player-feedback-checks.txt";
        private static readonly List<string> Results = new();
        private static readonly List<string> Failures = new();
        private static bool running;
        private static string phase = "not run";
        private static int completed;
        private static double startedAt, finishedAt;

        [CliCommand("foundry_player_feedback_check_status", "Read player feedback and pause/retry smoke-test readiness and results without changing state.")]
        public static object Status()
        {
            var reasons = Readiness(Object.FindFirstObjectByType<FoundryStageController>(),
                Object.FindFirstObjectByType<FoundryCampaignRoute>());
            return new { ready = !running && reasons.Count == 0, running, phase, completed,
                failed = Failures.Count, failures = Failures.ToArray(), reasons,
                seconds = startedAt > 0 ? (running ? EditorApplication.timeSinceStartup : finishedAt) - startedAt : 0,
                report = Report };
        }

        [CliCommand("foundry_player_feedback_checks", "Exercise actual checkpoint trigger, damage, spear physics, paused respawn, paused hit-stop and menu retry; restore runtime state afterwards.")]
        public static object Run()
        {
            if (running) return new { started = false, running, report = Report };
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var route = Object.FindFirstObjectByType<FoundryCampaignRoute>();
            var reasons = Readiness(stage, route);
            if (reasons.Count != 0) throw new InvalidOperationException(string.Join("; ", reasons));
            var snapshot = new RuntimeSnapshot(stage, route, MagneticGameManager.Instance);
            Results.Clear(); Failures.Clear(); completed = 0; phase = "starting";
            startedAt = EditorApplication.timeSinceStartup; finishedAt = 0; running = true;
            Directory.CreateDirectory("output/IronFoundry");
            try { stage.StartCoroutine(Check(stage, route, snapshot)); }
            catch { running = false; throw; }
            return new { started = true, report = Report };
        }

        private static List<string> Readiness(FoundryStageController stage, FoundryCampaignRoute route)
        {
            var reasons = new List<string>();
            if (!EditorApplication.isPlaying || EditorApplication.isPaused) reasons.Add("Use live, editor-unpaused Play mode.");
            if (!stage || !stage.isActiveAndEnabled || !stage.stageCamera) reasons.Add("Active Foundry stage/camera required.");
            if (!route || route.sections == null || route.sections.Length != 16) reasons.Add("The 16-room authored route is required.");
            var manager = MagneticGameManager.Instance;
            var player = manager ? manager.Player : null;
            if (!player || !player.Spear || !player.Traversal) reasons.Add("Initialized player, spear and traversal required.");
            if (!running)
            {
                if (stage && (stage.IsPaused || stage.IsCleared)) reasons.Add("Start in an unpaused, uncleared session.");
                if (manager && (manager.IsRespawning || manager.TitleScreenActive || manager.Completed)) reasons.Add("Wait for transitions to finish.");
                if (manager && (Get<Coroutine>(manager, "hitStopRoutine") != null ||
                                Get<Coroutine>(manager, "inputEnableRoutine") != null)) reasons.Add("Wait for hit-stop/input transition to finish.");
                if (player && (player.Spear.State != SpearState.Held || !player.IsGrounded || player.Health != player.MaxHealth))
                    reasons.Add("Use a full-health grounded player holding the spear.");
                if (player && player.MaxHealth < 2) reasons.Add("Nonlethal damage check requires at least two health points.");
                if (player && !player.GetComponent<Rigidbody2D>().simulated) reasons.Add("Live player physics required.");
                if (player && (!Get<bool>(player, "inputEnabled") || player.HasBufferedThrow)) reasons.Add("Player must be idle with input enabled and no buffered throw.");
                if (player && stage && stage.stageCamera.GetComponent<PrototypeCamera2D>() is { } camera &&
                    Get<Coroutine>(camera, "shakeRoutine") != null) reasons.Add("Wait for existing camera shake to finish.");
            }
            return reasons;
        }

        private static IEnumerator Check(FoundryStageController stage, FoundryCampaignRoute route, RuntimeSnapshot snapshot)
        {
            bool finished = false;
            var sequence = Sequence(stage, route, snapshot);
            try
            {
                while (true)
                {
                    bool next;
                    try
                    {
                        Require(EditorApplication.timeSinceStartup - startedAt < 8.0, "Eight-second smoke-test budget exceeded in " + phase);
                        next = sequence.MoveNext();
                    }
                    catch (Exception exception) { Fail(exception.GetType().Name + ": " + exception.Message); next = false; }
                    if (!next) { finished = Failures.Count == 0; break; }
                    yield return sequence.Current;
                }
            }
            finally
            {
                (sequence as IDisposable)?.Dispose();
                try { snapshot.Restore(); }
                catch (Exception exception) { Fail("Runtime restoration failed: " + exception.Message); finished = false; }
                running = false; finishedAt = EditorApplication.timeSinceStartup;
                phase = finished && Failures.Count == 0 ? "all pass" : "failed or interrupted";
                if (!finished && Failures.Count == 0) Fail("Test interrupted before completion.");
                Results.Add(phase == "all pass"
                    ? "ALL PASS: live HUD states, checkpoint notice, pause/respawn/hit-stop and public menu retry. No full-campaign clear or button-click simulation claim."
                    : "FINISHED WITH FAILURES: " + Failures.Count);
                WriteReport();
                Debug.Log("[FOUNDRY PLAYER FEEDBACK CHECKS] " + phase + "; " + Report);
            }
        }

        private static IEnumerator Sequence(FoundryStageController stage, FoundryCampaignRoute route, RuntimeSnapshot snapshot)
        {
            var manager = MagneticGameManager.Instance;
            var player = manager.Player;
            var body = player.GetComponent<Rigidbody2D>();
            var spear = player.Spear;
            var room = route.sections.Single(s => s.roomNumber == 12);
            var checkpoint = stage.GetComponentsInChildren<FoundryStageMarker>(true).Single(m =>
                !m.exit && m.gameObject.activeInHierarchy && Vector2.Distance(m.respawnPosition, room.safeLandings[0]) < .1f);
            Require(!Get<bool>(checkpoint, "activated"), "Use fresh Play: room 12 entry was already activated.");
            Require(Vector2.Distance(manager.CurrentCheckpointPosition, checkpoint.respawnPosition) > 1f,
                "Use fresh Play: room 12 must differ from the current save for notice verification.");
            Require(stage.GetComponentsInChildren<FoundryStageMarker>().Count(m => !m.exit) == 22,
                "Expected exactly 22 retained save markers.");

            phase = "live checkpoint notice";
            Place(player, checkpoint.respawnPosition + Vector2.up * 6f);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Place(player, checkpoint.respawnPosition);
            double deadline = EditorApplication.timeSinceStartup + .8;
            while (!Get<bool>(checkpoint, "activated") && EditorApplication.timeSinceStartup < deadline) yield return null;
            yield return null; // Foundry feedback observes the real callback in Update.
            Require(Get<bool>(checkpoint, "activated") && manager.CurrentCheckpointName == checkpoint.stationName,
                "The retained checkpoint's real trigger did not activate.");
            Require(stage.FeedbackCheckpointText.Contains("저장 지점") && stage.CheckpointNoticeVisible,
                "Changed checkpoint did not produce the Korean saved-location HUD and notice.");
            Pass("Actual room 12 checkpoint trigger updated the name/position and Korean save notice.");
            snapshot.IsolateMarkers(); // Only trigger colliders; all physical terrain/hazards stay live.
            string savedName = manager.CurrentCheckpointName;
            Vector2 savedPosition = manager.CurrentCheckpointPosition;

            phase = "nonlethal damage feedback";
            int before = player.Health;
            Set(player, "invulnerabilityTimer", 0f); // Clear only a precondition; damage itself is production behavior.
            Require(player.TakeDamage(1, player.CorePosition + Vector2.left), "Production TakeDamage rejected the test hit.");
            Require(player.Health == before - 1 && stage.FeedbackHealthText.Contains((before - 1) + " / " + player.MaxHealth),
                "Health HUD does not match actual nonlethal damage.");
            Pass("Production damage reduced one health point and the Korean HUD reflected the actual value.");
            stage.RestartFromCheckpoint();
            yield return null; yield return null; yield return null;
            Require(player.Health == player.MaxHealth && stage.FeedbackHealthText.Contains(player.MaxHealth + " / " + player.MaxHealth),
                "Checkpoint retry did not restore actual health/HUD.");
            Require(Get<float>(player, "dashCooldown") <= 0f && Get<float>(player, "attackCooldown") <= 0f &&
                    Get<float>(player, "arrivalTimer") <= 0f, "Retry retained old action cooldown/arrival state.");
            player.DebugSetMove(Vector2.zero, true);

            phase = "real spear flight and anchor feedback";
            Vector2 target = FindVisibleAnchor(player, room);
            Require(spear.DebugThrowAt(target), "Production spear throw did not start.");
            Require(spear.State == SpearState.Flying && stage.FeedbackSpearStatus.Contains("비행"), "Flying HUD state mismatch.");
            deadline = EditorApplication.timeSinceStartup + 1.2;
            while (spear.State == SpearState.Flying && EditorApplication.timeSinceStartup < deadline) yield return null;
            Require(spear.State == SpearState.Anchored && stage.FeedbackSpearStatus.Contains("부착"),
                "Real physics did not attach at the selected visible surface; state=" + spear.State + "; target=" + target);
            Pass("Real spear throw and collision produced flying and attached Korean HUD states.");
            player.DebugSetPull(true);
            yield return new WaitForSecondsRealtime(.12f);
            Require(player.IsPulling && stage.FeedbackSpearStatus.Contains("당기"), "Actual tether pull did not produce pulling HUD.");
            Pass("Production tether physics produced the pulling HUD state.");
            player.DebugSetPull(false);
            spear.BeginReturn();
            Require(spear.State == SpearState.Returning && stage.FeedbackSpearStatus.Contains("회수"), "Returning HUD state mismatch.");
            deadline = EditorApplication.timeSinceStartup + 1.2;
            while (spear.State != SpearState.Held && EditorApplication.timeSinceStartup < deadline) yield return null;
            Require(spear.State == SpearState.Held && stage.FeedbackSpearStatus.Contains("준비"), "Actual spear catch did not restore ready HUD.");
            Pass("Production recall/catch produced returning and ready Korean HUD states.");
            stage.RestartFromCheckpoint();
            yield return null; yield return null; yield return null;
            player.DebugSetMove(Vector2.zero, true);

            phase = "pause during delayed respawn";
            Set(player, "invulnerabilityTimer", 0f);
            Require(player.TakeDamage(player.Health, player.CorePosition - Vector2.right),
                "Actual lethal damage must start the reviewed death and production recovery.");
            Require(manager.IsRespawning && stage.FeedbackSpearStatus.Contains("복귀"), "Production respawn state/HUD did not start.");
            Require(player.ReviewedSpriteFrame == "death_00", "Lethal damage must render the first reviewed death pose immediately.");
            stage.SetPaused(true);
            Vector2 frozenPosition = body.position;
            float frozenElapsed = Get<float>(stage, "elapsed");
            yield return new WaitForSecondsRealtime(.7f);
            AssertPaused(stage, manager, player);
            Require(manager.IsRespawning && Vector2.Distance(body.position, frozenPosition) < .001f &&
                    Mathf.Abs(Get<float>(stage, "elapsed") - frozenElapsed) < .001f,
                "Paused delayed respawn teleported the player or advanced the stage clock.");
            Require(!stage.CheckpointNoticeVisible, "Save notice should be hidden behind the pause menu.");
            AssertSaved(manager, savedName, savedPosition);
            Pass("After >0.55s realtime, paused respawn kept input disabled, body/time frozen and save unchanged.");
            Require(player.ReviewedSpriteFrame == "death_00", "Pause must preserve the death pose as well as the body.");
            stage.ResumePlay();
            yield return null; yield return null; yield return null;
            yield return new WaitForSecondsRealtime(.12f);
            Require(manager.IsRespawning && player.Health == 0,
                "Paused real time must not consume the remaining death animation/recovery delay.");
            Pass("Resume preserves the unplayed portion of the 550ms death animation.");
            deadline = EditorApplication.timeSinceStartup + .8;
            while ((manager.IsRespawning || !Get<bool>(player, "inputEnabled")) && EditorApplication.timeSinceStartup < deadline) yield return null;
            Require(!manager.IsRespawning && !stage.IsPaused && !manager.IsPaused && Mathf.Approximately(Time.timeScale, 1f) &&
                    Get<bool>(player, "inputEnabled") && Vector2.Distance(body.position, savedPosition) < .4f,
                "Resume did not complete exactly one recovery and restore input after the transition frame.");
            Pass("Public ResumePlay completed waiting recovery and safely restored controls.");

            phase = "pause during hit-stop";
            manager.RequestHitStop(.2f);
            Require(Time.timeScale < .1f, "Production hit-stop did not start.");
            stage.SetPaused(true);
            yield return new WaitForSecondsRealtime(.3f);
            AssertPaused(stage, manager, player);
            Pass("Hit-stop completion cannot release the public pause state or enable player input.");
            stage.ResumePlay();
            yield return null; yield return null; yield return null;
            Require(!stage.IsPaused && !manager.IsPaused && Mathf.Approximately(Time.timeScale, 1f) && Get<bool>(player, "inputEnabled"),
                "Resume after hit-stop did not restore normal time/input.");

            phase = "paused menu retry cancels old respawn";
            manager.QueueRespawn();
            stage.SetPaused(true);
            stage.RestartFromCheckpoint();
            yield return null; yield return null; yield return null;
            Require(!manager.IsRespawning && !stage.IsPaused && !manager.IsPaused && Get<bool>(player, "inputEnabled"),
                "Public paused-menu retry did not cancel the old respawn and re-enable controls.");
            yield return new WaitForSecondsRealtime(.65f);
            Require(!manager.IsRespawning && Vector2.Distance(body.position, savedPosition) < .4f &&
                    player.Health == player.MaxHealth && spear.State == SpearState.Held,
                "Old recovery coroutine altered state after the menu retry.");
            AssertSaved(manager, savedName, savedPosition);
            snapshot.AssertMapUnchanged();
            Pass("Public paused-menu retry preserved the checkpoint, canceled stale recovery and kept 22 saves / 77 safe landings unchanged.");
        }

        private static Vector2 FindVisibleAnchor(MagneticSpearPlayer player, FoundryRouteSection room)
        {
            var origin = player.CatchPoint;
            var settings = player.CombatSettings;
            foreach (var point in room.anchors.Where(p => p.y > origin.y + 3f &&
                         Vector2.Distance(origin, p) < settings.MaximumRange - .1f).OrderBy(p => Vector2.Distance(origin, p)))
            {
                var direction = (point - origin).normalized;
                var hits = Physics2D.CircleCastAll(origin, settings.AnchorAssistRadius, direction,
                    Mathf.Min(settings.MaximumRange, Vector2.Distance(origin, point) + .3f)).OrderBy(h => h.distance);
                foreach (var hit in hits)
                {
                    if (!hit.collider || hit.collider.transform.IsChildOf(player.transform)) continue;
                    var target = PrototypeComponentLookup.FindInterfaceInParents<IPrototypeMagneticTarget>(hit.collider);
                    if (hit.collider.isTrigger && target == null) continue;
                    if (target != null && target.CanAnchor(direction, hit.point)) return point;
                    break;
                }
            }
            throw new InvalidOperationException("No overhead magnetic anchor was visible from the retained room 12 checkpoint.");
        }

        private static void Place(MagneticSpearPlayer player, Vector2 position)
        {
            player.DebugSetPull(false); player.RecoverAt(position);
            player.DebugSetMove(Vector2.zero, true);
            Physics2D.SyncTransforms(); PrototypeCamera2D.Instance?.SnapToPlayer();
        }

        private static void AssertPaused(FoundryStageController stage, MagneticGameManager manager, MagneticSpearPlayer player)
        {
            Require(stage.IsPaused && manager.IsPaused && Mathf.Approximately(Time.timeScale, 0f) && !Get<bool>(player, "inputEnabled"),
                "Paused stage/manager/time/input states diverged.");
        }

        private static void AssertSaved(MagneticGameManager manager, string name, Vector2 position) =>
            Require(manager.CurrentCheckpointName == name && Vector2.Distance(manager.CurrentCheckpointPosition, position) < .001f,
                "Retry/respawn changed the saved checkpoint.");

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        private static void Pass(string message) { completed++; Results.Add("PASS: " + message); WriteReport(); }
        private static void Fail(string message) { Failures.Add(message); Results.Add("FAIL: " + message); }
        private static void WriteReport()
        {
            var lines = new List<string> { "FOUNDRY PLAYER FEEDBACK CHECKS: " + phase,
                "Completed assertions=" + completed + "; failures=" + Failures.Count,
                "Live production methods and physics callbacks. No map/scene writes; runtime state restored in finally." };
            lines.AddRange(Results); File.WriteAllLines(Report, lines);
        }

        private static T Get<T>(object target, string field) => (T)target.GetType()
            .GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(target);
        private static void Set(object target, string field, object value) => target.GetType()
            .GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(target, value);

        private sealed class Values
        {
            private readonly object target;
            private readonly Dictionary<FieldInfo, object> values;
            public Values(object target)
            {
                this.target = target;
                values = target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Where(f => !f.IsInitOnly && !f.IsDefined(typeof(SerializeField), false) &&
                        (f.FieldType.IsPrimitive || f.FieldType.IsEnum || f.FieldType == typeof(string) ||
                         f.FieldType == typeof(Vector2) || f.FieldType == typeof(Vector3)))
                    .ToDictionary(f => f, f => f.GetValue(target));
            }
            public void Restore() { foreach (var value in values) value.Key.SetValue(target, value.Value); }
        }

        private sealed class RuntimeSnapshot
        {
            private readonly FoundryStageController stage;
            private readonly FoundryCampaignRoute route;
            private readonly MagneticGameManager manager;
            private readonly MagneticSpearPlayer player;
            private readonly Rigidbody2D body;
            private readonly PrototypeCamera2D camera;
            private readonly Values playerValues, traversalValues, spearValues, managerValues, stageValues, cameraValues;
            private readonly FoundryStageMarker[] markers;
            private readonly bool[] markerActivated, markerActive;
            private readonly Color[] lampColors;
            private readonly Collider2D[] markerColliders;
            private readonly bool[] colliderEnabled;
            private readonly Vector2[][] safeLandings;
            private readonly string[] shownHints;
            private readonly Vector3 position, cameraPosition, spearPosition;
            private readonly Quaternion rotation, cameraRotation, spearRotation;
            private readonly Vector2 bodyPosition, velocity;
            private readonly float bodyRotation, angularVelocity, gravityScale, timeScale, cameraSize;
            private readonly RigidbodyConstraints2D constraints;
            private readonly Transform spearParent;

            public RuntimeSnapshot(FoundryStageController stage, FoundryCampaignRoute route, MagneticGameManager manager)
            {
                this.stage = stage; this.route = route; this.manager = manager;
                player = manager.Player; body = player.GetComponent<Rigidbody2D>();
                camera = stage.stageCamera.GetComponent<PrototypeCamera2D>();
                playerValues = new Values(player); traversalValues = new Values(player.Traversal); spearValues = new Values(player.Spear);
                managerValues = new Values(manager); stageValues = new Values(stage); if (camera) cameraValues = new Values(camera);
                markers = stage.GetComponentsInChildren<FoundryStageMarker>(true);
                markerActivated = markers.Select(m => Get<bool>(m, "activated")).ToArray();
                markerActive = markers.Select(m => m.gameObject.activeSelf).ToArray();
                lampColors = markers.Select(m => m.lamp ? m.lamp.color : Color.clear).ToArray();
                markerColliders = markers.SelectMany(m => m.GetComponentsInChildren<Collider2D>(true)).Distinct().ToArray();
                colliderEnabled = markerColliders.Select(c => c.enabled).ToArray();
                Require(markerColliders.All(c => c.isTrigger), "Checkpoint subtree contains physical terrain; isolation would be unsafe.");
                safeLandings = route.sections.Select(s => s.safeLandings.ToArray()).ToArray();
                shownHints = Get<HashSet<string>>(stage, "shownRouteHints").ToArray();
                position = player.transform.position; rotation = player.transform.rotation;
                bodyPosition = body.position; bodyRotation = body.rotation; velocity = body.linearVelocity;
                angularVelocity = body.angularVelocity; gravityScale = body.gravityScale; constraints = body.constraints;
                timeScale = Time.timeScale; cameraPosition = stage.stageCamera.transform.position;
                cameraRotation = stage.stageCamera.transform.rotation; cameraSize = stage.stageCamera.orthographicSize;
                spearParent = player.Spear.transform.parent; spearPosition = player.Spear.transform.position; spearRotation = player.Spear.transform.rotation;
            }

            public void IsolateMarkers() { foreach (var collider in markerColliders) collider.enabled = false; }

            public void AssertMapUnchanged()
            {
                Require(route.sections.Length == safeLandings.Length && route.sections.Select((s, i) => s.safeLandings.SequenceEqual(safeLandings[i])).All(x => x),
                    "Safe-landing coordinates changed during a feedback-only test.");
                Require(markers.Select((m, i) => m.gameObject.activeSelf == markerActive[i]).All(x => x) &&
                        markers.Count(m => !m.exit && m.gameObject.activeInHierarchy) == 22,
                    "The 22-save spacing or marker activation layout changed.");
                Require(!stage.IsCleared && !manager.Completed, "Feedback check unexpectedly completed the stage.");
            }

            public void Restore()
            {
                // Readiness excluded existing recovery/input/shake coroutines.
                foreach (string name in new[] { "respawnRoutine", "hitStopRoutine", "inputEnableRoutine" })
                {
                    var routine = Get<Coroutine>(manager, name);
                    if (routine != null) manager.StopCoroutine(routine);
                    Set(manager, name, null);
                }
                if (camera)
                {
                    var shake = Get<Coroutine>(camera, "shakeRoutine");
                    if (shake != null) camera.StopCoroutine(shake);
                    Set(camera, "shakeRoutine", null);
                }
                Time.timeScale = 1f;
                player.DebugSetPull(false); player.RecoverAt(position);
                player.transform.SetPositionAndRotation(position, rotation);
                body.position = bodyPosition; body.rotation = bodyRotation; body.constraints = constraints;
                body.linearVelocity = velocity; body.angularVelocity = angularVelocity; body.gravityScale = gravityScale;
                playerValues.Restore(); traversalValues.Restore(); spearValues.Restore();
                player.Spear.transform.SetParent(spearParent, true);
                player.Spear.transform.SetPositionAndRotation(spearPosition, spearRotation);
                managerValues.Restore(); stageValues.Restore();
                var hints = Get<HashSet<string>>(stage, "shownRouteHints"); hints.Clear();
                foreach (string hint in shownHints) hints.Add(hint);
                for (int i = 0; i < markers.Length; i++)
                {
                    if (!markers[i]) continue;
                    Set(markers[i], "activated", markerActivated[i]);
                    if (markers[i].lamp) markers[i].lamp.color = lampColors[i];
                }
                for (int i = 0; i < markerColliders.Length; i++) if (markerColliders[i]) markerColliders[i].enabled = colliderEnabled[i];
                if (camera) cameraValues.Restore();
                stage.stageCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
                stage.stageCamera.orthographicSize = cameraSize;
                stage.GetComponentInChildren<FoundryBackdropLayers>()?.RefreshPositions();
                Time.timeScale = timeScale; Physics2D.SyncTransforms();
            }
        }
    }
}
