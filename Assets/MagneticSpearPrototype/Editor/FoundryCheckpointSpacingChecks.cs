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
    // Exercises the real trigger and production retry/respawn paths. It never
    // invokes OnTriggerEnter2D, ActivateCheckpoint or CompleteStage directly.
    public static class FoundryCheckpointSpacingChecks
    {
        private const string Report = "output/IronFoundry/checkpoint-spacing-checks.txt";
        private static readonly List<string> Results = new();
        private static readonly List<string> Failures = new();
        private static bool running;
        private static string phase = "not run";
        private static int completed;
        private static double startedAt, finishedAt;

        [CliCommand("foundry_checkpoint_spacing_check_status", "Read checkpoint spacing smoke-test readiness, progress and results without changing the scene.")]
        public static object Status()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var route = Object.FindFirstObjectByType<FoundryCampaignRoute>();
            var reasons = Readiness(stage, route);
            return new
            {
                ready = !running && reasons.Count == 0, running, phase, completed,
                failed = Failures.Count, failures = Failures.ToArray(), reasons,
                seconds = startedAt > 0 ? (running ? EditorApplication.timeSinceStartup : finishedAt) - startedAt : 0,
                report = Report
            };
        }

        [CliCommand("foundry_checkpoint_spacing_checks", "Use real physics triggers at retained checkpoints, verify disabled rest-roof markers cannot save, and exercise manual retry plus delayed production respawn. Restores runtime state.")]
        public static object Run()
        {
            if (running) return new { started = false, running, report = Report };
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var route = Object.FindFirstObjectByType<FoundryCampaignRoute>();
            var reasons = Readiness(stage, route);
            if (reasons.Count > 0) throw new InvalidOperationException(string.Join("; ", reasons));
            var snapshot = new RuntimeSnapshot(stage, route, MagneticGameManager.Instance);
            Results.Clear(); Failures.Clear(); completed = 0;
            startedAt = EditorApplication.timeSinceStartup; finishedAt = 0;
            phase = "starting"; running = true;
            Directory.CreateDirectory("output/IronFoundry");
            try { stage.StartCoroutine(Check(stage, route, snapshot)); }
            catch { running = false; throw; }
            return new { started = true, report = Report };
        }

        private static List<string> Readiness(FoundryStageController stage, FoundryCampaignRoute route)
        {
            var reasons = new List<string>();
            if (!EditorApplication.isPlaying || EditorApplication.isPaused) reasons.Add("Use an unpaused Play-mode session.");
            if (!stage || !stage.isActiveAndEnabled || !stage.stageCamera) reasons.Add("An active Foundry stage and camera are required.");
            if (!route || route.sections == null || route.sections.Length != 16 || route.sections.Any(s => s?.safeLandings == null))
                reasons.Add("All 16 authored route sections are required.");
            var manager = MagneticGameManager.Instance;
            var player = manager ? manager.Player : null;
            if (!player || !player.Spear || !player.Traversal) reasons.Add("Player, spear and traversal must be initialized.");
            else
            {
                if (!running && player.Spear.State != SpearState.Held) reasons.Add("Recall the spear before starting the test.");
                if (!player.GetComponent<Rigidbody2D>().simulated) reasons.Add("Player physics must be enabled.");
            }
            if (manager && Get<bool>(manager, "respawning")) reasons.Add("Wait for the current respawn to finish.");
            if (manager && Get<Coroutine>(manager, "hitStopRoutine") != null) reasons.Add("Wait for the current hit-stop to finish.");
            if (stage && Get<bool>(stage, "cleared")) reasons.Add("Start an uncleared Play-mode session.");
            return reasons;
        }

        private static IEnumerator Check(FoundryStageController stage, FoundryCampaignRoute route, RuntimeSnapshot snapshot)
        {
            bool finished = false;
            var sequence = Sequence(stage, route, snapshot);
            try
            {
                snapshot.Prepare();
                while (true)
                {
                    bool next;
                    try { next = sequence.MoveNext(); }
                    catch (Exception exception)
                    {
                        Fail(exception.GetType().Name + ": " + exception.Message);
                        next = false;
                    }
                    if (!next) { finished = Failures.Count == 0; break; }
                    yield return sequence.Current;
                }
            }
            finally
            {
                (sequence as IDisposable)?.Dispose();
                try { snapshot.Restore(); }
                catch (Exception exception) { Fail("Runtime restoration failed: " + exception.Message); finished = false; }
                running = false;
                finishedAt = EditorApplication.timeSinceStartup;
                phase = finished && Failures.Count == 0 ? "all pass" : "failed or interrupted";
                if (!finished && Failures.Count == 0) Fail("The test was interrupted before completion.");
                Results.Add(phase == "all pass"
                    ? "ALL PASS: thinned checkpoint structure; two retained trigger activations; disabled-marker persistence; manual retries and delayed respawns. No full-route traversal claim."
                    : "FINISHED WITH FAILURES: " + Failures.Count);
                WriteReport();
                Debug.Log("[FOUNDRY CHECKPOINT SPACING CHECKS] " + phase + "; " + Report);
            }
        }

        private static IEnumerator Sequence(FoundryStageController stage, FoundryCampaignRoute route, RuntimeSnapshot snapshot)
        {
            phase = "structure";
            var markers = stage.GetComponentsInChildren<FoundryStageMarker>(true);
            var authored = route.sections.SelectMany(section => section.safeLandings.Select((position, index) =>
                new Landing { section = section, index = index, position = position, marker = ResolveMarker(markers, section, index) })).ToArray();
            Require(authored.Length == 77, "Expected all 77 physical rest-roof safeLandings; found " + authored.Length + ".");
            Require(authored.All(l => l.marker), "Every authored rest roof must retain its original marker object for reversible editing.");
            Require(authored.Where(l => l.index == 0).Count(l => l.marker.isActiveAndEnabled) == 16,
                "All 16 room-entry checkpoints must remain active.");
            var removed = authored.Where(l => !l.marker.gameObject.activeInHierarchy).ToArray();
            Require(removed.Length > 0, "No checkpoint thinning was applied.");
            foreach (var landing in removed) RequireDisabled(landing.marker);
            var exits = markers.Where(m => m.exit && m.gameObject.activeInHierarchy).ToArray();
            Require(exits.Length > 0 && exits.All(m => m.isActiveAndEnabled && m.GetComponent<Collider2D>().enabled),
                "At least one live, enabled final-exit trigger must remain.");
            foreach (var landing in authored.Where(l => l.marker.isActiveAndEnabled))
                Require(landing.marker.GetComponent<Collider2D>().enabled && landing.marker.GetComponent<Collider2D>().isTrigger,
                    "Retained marker has no live trigger: " + landing.marker.name);
            Pass("Structure: 77 safe landings preserved; all 16 entry checkpoints active; " +
                authored.Count(l => l.marker.isActiveAndEnabled) + " retained checkpoints; " + removed.Length +
                " inactive rest-roof markers and their renderers/colliders; " + exits.Length + " live exits.");

            var entry = authored.Single(l => l.section.roomNumber == 12 && l.index == 0);
            var ordinary = authored.Single(l => l.section.roomNumber == 12 && l.index == 1);
            Require(!ordinary.marker.gameObject.activeInHierarchy, "Room 12 landing 1 must be an ordinary rest roof in this spacing pass.");
            var midpoint = authored.Where(l => l.section.roomNumber == 16 && l.index > 0 && l.marker.isActiveAndEnabled)
                .OrderBy(l => l.index).FirstOrDefault();
            Require(midpoint != null, "Room 16 needs a retained non-entry midpoint for the long final challenge.");
            var finalOrdinary = removed.Where(l => l.section.roomNumber == 16)
                .OrderBy(l => l.index > midpoint.index ? 0 : 1).ThenBy(l => Mathf.Abs(l.index - midpoint.index)).FirstOrDefault();
            Require(finalOrdinary != null, "Room 16 needs an inactive ordinary rest-roof marker for the final-room test.");
            foreach (var pair in new[] { new[] { entry, ordinary }, new[] { midpoint, finalOrdinary } })
            {
                var subcheck = CheckPair(stage, pair[0], pair[1], exits);
                try
                {
                    while (subcheck.MoveNext()) yield return subcheck.Current;
                }
                finally { (subcheck as IDisposable)?.Dispose(); }
            }
            snapshot.AssertRouteUnchanged();
            Require(exits.All(e => e.isActiveAndEnabled && !Get<bool>(e, "activated")), "A final exit changed or was triggered during the test.");
            Require(!Get<bool>(stage, "cleared"), "Stage completion was invoked during a checkpoint-only test.");
            Pass("All safeLanding coordinates unchanged; exit remained active and untriggered; stage remained uncleared.");
        }

        private static IEnumerator CheckPair(FoundryStageController stage, Landing kept, Landing ordinary, FoundryStageMarker[] exits)
        {
            var manager = MagneticGameManager.Instance;
            var player = manager.Player;
            var body = player.GetComponent<Rigidbody2D>();
            string label = "Room " + kept.section.roomNumber + " kept landing " + kept.index + " / ordinary landing " + ordinary.index;
            Require(exits.All(e => Vector2.Distance(e.transform.position, kept.position) > 8f &&
                                   Vector2.Distance(e.transform.position, ordinary.position) > 8f),
                label + ": selected checkpoint test positions are too close to the final exit.");
            phase = label + " / entering retained trigger";
            // Move above and outside the 3m trigger first. Clearing its one-shot
            // flag only resets test preconditions; the trigger callback itself
            // must subsequently be delivered by live Unity physics.
            Place(player, kept.position + Vector2.up * 6f);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Set(kept.marker, "activated", false);
            var previousCheckpoint = Get<Vector2>(manager, "checkpointPosition");
            if (Vector2.Distance(previousCheckpoint, kept.position) < 0.2f)
                Set(manager, "checkpointPosition", kept.position + Vector2.right * 3f);
            Place(player, kept.position);
            double deadline = EditorApplication.timeSinceStartup + 1.2;
            while (!Get<bool>(kept.marker, "activated") && EditorApplication.timeSinceStartup < deadline) yield return null;
            AssertSaved(manager, kept, label + " retained physical trigger");
            Require(player.IsGrounded || Vector2.Distance(body.position, kept.position) < 0.2f,
                label + ": saved entry did not remain at its authored floor.");
            Pass(label + ": real OnTriggerEnter2D activated checkpoint " + kept.marker.stationName + " at " + kept.position + ".");

            phase = label + " / passing ordinary roof";
            Place(player, ordinary.position);
            yield return new WaitForSecondsRealtime(0.22f);
            RequireDisabled(ordinary.marker);
            AssertSaved(manager, kept, label + " ordinary roof must not save");
            Require(Vector2.Distance(body.position, ordinary.position) < 0.4f,
                label + ": player did not remain on the ordinary physical roof.");
            Pass(label + ": ordinary roof remains usable and cannot overwrite checkpoint.");

            phase = label + " / manual retry";
            manager.RetryCheckpoint();
            player.SetInputEnabled(false); player.DebugSetMove(Vector2.zero, true);
            yield return new WaitForSecondsRealtime(0.18f);
            Require(Vector2.Distance(body.position, kept.position) < 0.4f, label + ": RetryCheckpoint did not return to retained checkpoint; actual=" + body.position);
            AssertSaved(manager, kept, label + " manual retry");
            Pass(label + ": production RetryCheckpoint returned to " + kept.position + ".");

            phase = label + " / delayed death respawn";
            Place(player, ordinary.position);
            yield return new WaitForFixedUpdate();
            AssertSaved(manager, kept, label + " pre-respawn persistence");
            double queuedAt = EditorApplication.timeSinceStartup;
            manager.QueueRespawn();
            Require(Get<bool>(manager, "respawning"), label + ": QueueRespawn did not start the production respawn routine.");
            // This covers the actual death-recovery coroutine, including its
            // production 0.55-second real-time delay, without adding a hazard.
            yield return new WaitForSecondsRealtime(0.65f);
            deadline = EditorApplication.timeSinceStartup + 1.5;
            while (Get<bool>(manager, "respawning") && EditorApplication.timeSinceStartup < deadline) yield return null;
            player.SetInputEnabled(false); player.DebugSetMove(Vector2.zero, true);
            Require(!Get<bool>(manager, "respawning") && EditorApplication.timeSinceStartup - queuedAt >= 0.55,
                label + ": delayed respawn did not finish.");
            Require(Vector2.Distance(body.position, kept.position) < 0.4f,
                label + ": delayed respawn did not return to retained checkpoint; actual=" + body.position);
            AssertSaved(manager, kept, label + " delayed respawn");
            Require(!Get<bool>(stage, "cleared"), label + ": unexpected stage completion.");
            Pass(label + ": production QueueRespawn returned to " + kept.position + " after the real-time delay.");
        }

        private static FoundryStageMarker ResolveMarker(FoundryStageMarker[] markers, FoundryRouteSection section, int index)
        {
            string station = section.roomNumber.ToString("00") + " · 회복 지붕 " + (index + 1);
            var matches = markers.Where(m => !m.exit && m.stationName == station &&
                Vector2.Distance(m.respawnPosition, section.safeLandings[index]) < 0.1f).ToArray();
            Require(matches.Length == 1, "Expected one original rest-roof marker for " + station + "; found " + matches.Length + ".");
            return matches[0];
        }

        private static void RequireDisabled(FoundryStageMarker marker)
        {
            Require(!marker.gameObject.activeInHierarchy, "Removed marker is still active: " + marker.name);
            Require(!marker.GetComponentsInChildren<Renderer>(true).Any(r => r.enabled && r.gameObject.activeInHierarchy),
                "Removed marker still has a visible renderer: " + marker.name);
            Require(!marker.GetComponentsInChildren<Collider2D>(true).Any(c => c.enabled && c.gameObject.activeInHierarchy),
                "Removed marker still has an active collider: " + marker.name);
        }

        private static void AssertSaved(MagneticGameManager manager, Landing kept, string label)
        {
            Require(Get<bool>(kept.marker, "activated") &&
                Vector2.Distance(Get<Vector2>(manager, "checkpointPosition"), kept.marker.respawnPosition) < 0.01f &&
                Get<string>(manager, "checkpointName") == kept.marker.stationName,
                label + ": saved marker flag/name/position mismatch; actual=" + Get<Vector2>(manager, "checkpointPosition"));
        }

        private static void Place(MagneticSpearPlayer player, Vector2 position)
        {
            player.DebugSetPull(false); player.RecoverAt(position);
            player.SetInputEnabled(false); player.DebugSetMove(Vector2.zero, true);
            player.GetComponent<Rigidbody2D>().constraints = RigidbodyConstraints2D.FreezeRotation;
            Physics2D.SyncTransforms();
            PrototypeCamera2D.Instance?.SnapToPlayer();
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        private static void Pass(string message) { completed++; Results.Add("PASS: " + message); WriteReport(); }
        private static void Fail(string message) { Failures.Add(message); Results.Add("FAIL: " + message); }
        private static void WriteReport()
        {
            var lines = new List<string> { "FOUNDRY CHECKPOINT SPACING CHECKS: " + phase,
                "Completed assertions=" + completed + "; failures=" + Failures.Count,
                "Actual physics trigger callbacks, production RetryCheckpoint and QueueRespawn; no direct checkpoint activation or completion callback invocation." };
            lines.AddRange(Results); File.WriteAllLines(Report, lines);
        }

        private sealed class Landing { public FoundryRouteSection section; public int index; public Vector2 position; public FoundryStageMarker marker; }
        private static T Get<T>(object instance, string field) => (T)instance.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(instance);
        private static void Set(object instance, string field, object value) => instance.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(instance, value);

        private sealed class Values
        {
            private readonly object instance;
            private readonly Dictionary<FieldInfo, object> values;
            public Values(object target)
            {
                instance = target;
                values = target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Where(f => !f.IsInitOnly && !f.IsDefined(typeof(SerializeField), false) &&
                        (f.FieldType.IsPrimitive || f.FieldType.IsEnum || f.FieldType == typeof(string) ||
                         f.FieldType == typeof(Vector2) || f.FieldType == typeof(Vector3)))
                    .ToDictionary(f => f, f => f.GetValue(target));
            }
            public void Restore() { foreach (var entry in values) entry.Key.SetValue(instance, entry.Value); }
        }

        private sealed class RuntimeSnapshot
        {
            private readonly FoundryStageController stage;
            private readonly FoundryCampaignRoute route;
            private readonly MagneticGameManager manager;
            private readonly MagneticSpearPlayer player;
            private readonly Rigidbody2D body;
            private readonly PrototypeCamera2D follow;
            private readonly Values playerValues, traversalValues, spearValues, managerValues, stageValues, cameraValues;
            private readonly FoundryStageMarker[] markers;
            private readonly bool[] markerActivated;
            private readonly Color[] lampColors;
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
                follow = stage.stageCamera.GetComponent<PrototypeCamera2D>();
                playerValues = new Values(player); traversalValues = new Values(player.Traversal);
                spearValues = new Values(player.Spear); managerValues = new Values(manager); stageValues = new Values(stage);
                if (follow) cameraValues = new Values(follow);
                markers = stage.GetComponentsInChildren<FoundryStageMarker>(true);
                markerActivated = markers.Select(m => Get<bool>(m, "activated")).ToArray();
                lampColors = markers.Select(m => m.lamp ? m.lamp.color : Color.clear).ToArray();
                safeLandings = route.sections.Select(s => s.safeLandings.ToArray()).ToArray();
                shownHints = Get<HashSet<string>>(stage, "shownRouteHints").ToArray();
                position = player.transform.position; rotation = player.transform.rotation;
                bodyPosition = body.position; bodyRotation = body.rotation; velocity = body.linearVelocity;
                angularVelocity = body.angularVelocity; gravityScale = body.gravityScale; constraints = body.constraints;
                timeScale = Time.timeScale; cameraPosition = stage.stageCamera.transform.position;
                cameraRotation = stage.stageCamera.transform.rotation; cameraSize = stage.stageCamera.orthographicSize;
                spearParent = player.Spear.transform.parent; spearPosition = player.Spear.transform.position; spearRotation = player.Spear.transform.rotation;
            }

            public void Prepare()
            {
                Set(stage, "paused", false); Set(manager, "paused", false); Time.timeScale = 1f;
                player.SetInputEnabled(false); player.DebugSetMove(Vector2.zero, true);
            }

            public void AssertRouteUnchanged()
            {
                Require(route.sections.Length == safeLandings.Length && route.sections.Select((s, i) =>
                    s.safeLandings.SequenceEqual(safeLandings[i])).All(equal => equal), "Authored safeLanding coordinates changed during the test.");
            }

            public void Restore()
            {
                // Readiness excludes pre-existing recovery/hit-stop coroutines;
                // cancel only transients created by this QA run.
                foreach (string name in new[] { "respawnRoutine", "hitStopRoutine" })
                {
                    var routine = Get<Coroutine>(manager, name);
                    if (routine != null) manager.StopCoroutine(routine);
                    Set(manager, name, null);
                }
                Set(manager, "respawning", false); Time.timeScale = 1f;
                if (player)
                {
                    player.DebugSetPull(false); player.RecoverAt(position);
                    player.transform.SetPositionAndRotation(position, rotation);
                    body.position = bodyPosition; body.rotation = bodyRotation; body.constraints = constraints;
                    body.linearVelocity = velocity; body.angularVelocity = angularVelocity; body.gravityScale = gravityScale;
                    playerValues.Restore(); traversalValues.Restore(); spearValues.Restore();
                    player.Spear.transform.SetParent(spearParent, true); player.Spear.transform.SetPositionAndRotation(spearPosition, spearRotation);
                }
                managerValues.Restore(); stageValues.Restore();
                var hints = Get<HashSet<string>>(stage, "shownRouteHints"); hints.Clear();
                foreach (string hint in shownHints) hints.Add(hint);
                for (int i = 0; i < markers.Length; i++)
                {
                    if (!markers[i]) continue;
                    Set(markers[i], "activated", markerActivated[i]);
                    if (markers[i].lamp) markers[i].lamp.color = lampColors[i];
                }
                if (follow) cameraValues.Restore();
                stage.stageCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
                stage.stageCamera.orthographicSize = cameraSize;
                stage.GetComponentInChildren<FoundryBackdropLayers>()?.RefreshPositions();
                Time.timeScale = timeScale; Physics2D.SyncTransforms();
            }
        }
    }
}
