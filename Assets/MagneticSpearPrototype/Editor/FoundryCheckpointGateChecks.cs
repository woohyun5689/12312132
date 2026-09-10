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
    // Tests the authored campaign links and actual player physics callbacks.
    // Never calls the checkpoint activation callback or stage-clear API.
    public static class FoundryCheckpointGateChecks
    {
        private const string Report = "output/StageGates/checkpoint-gate-checks.txt";
        private static readonly List<string> Results = new();
        private static readonly List<string> Failures = new();
        private static readonly Dictionary<int, int> Midpoints = new()
            { { 5, 2 }, { 10, 2 }, { 11, 3 }, { 13, 2 }, { 15, 2 }, { 16, 2 } };
        private static bool running;
        private static string phase = "not run";
        private static double startedAt, finishedAt;

        [CliCommand("foundry_checkpoint_gate_check_status", "Read campaign checkpoint/gate layout validity and live test readiness without changing scene state.")]
        public static object Status()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var route = Object.FindFirstObjectByType<FoundryCampaignRoute>();
            var reasons = Readiness(stage, route);
            string layoutFailure = null;
            if (!running)
            {
                try { InspectLayout(stage, route); }
                catch (Exception exception) { layoutFailure = exception.Message; }
            }
            return new
            {
                ready = !running && reasons.Count == 0 && layoutFailure == null,
                running, phase, passed = Results.Count, failed = Failures.Count,
                failures = Failures.ToArray(), reasons, layoutFailure,
                seconds = startedAt > 0 ? (running ? EditorApplication.timeSinceStartup : finishedAt) - startedAt : 0,
                report = Report
            };
        }

        [CliCommand("foundry_checkpoint_gate_checks", "Validate all 22 placed checkpoint gates; use three actual player triggers, opening collision, one walking passage, RetryCheckpoint and QueueRespawn. Restores runtime snapshots.")]
        public static object Run()
        {
            if (running) return new { started = false, running, report = Report };
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var route = Object.FindFirstObjectByType<FoundryCampaignRoute>();
            var reasons = Readiness(stage, route);
            Require(reasons.Count == 0, string.Join("; ", reasons));
            var snapshot = new RuntimeSnapshot(stage, route, MagneticGameManager.Instance);
            Results.Clear(); Failures.Clear();
            startedAt = EditorApplication.timeSinceStartup; finishedAt = 0;
            phase = "starting"; running = true;
            Directory.CreateDirectory("output/StageGates");
            try { stage.StartCoroutine(Check(stage, route, snapshot)); }
            catch { running = false; throw; }
            return new { started = true, report = Report };
        }

        private static List<string> Readiness(FoundryStageController stage, FoundryCampaignRoute route)
        {
            var reasons = new List<string>();
            if (!EditorApplication.isPlaying || EditorApplication.isPaused) reasons.Add("Use an unpaused Play-mode session.");
            if (!stage || !stage.isActiveAndEnabled || !stage.stageCamera) reasons.Add("An active Foundry stage and camera are required.");
            if (!route || route.sections == null || route.sections.Length != 16) reasons.Add("All 16 authored route sections are required.");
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
            if (manager && !running && Get<Coroutine>(manager, "inputEnableRoutine") != null) reasons.Add("Wait for the current input transition to finish.");
            if (manager && (Get<bool>(manager, "completed") || Get<bool>(manager, "titleScreenActive")))
                reasons.Add("Start an active, unfinished game before testing recovery.");
            if (stage && Get<bool>(stage, "cleared")) reasons.Add("Start an uncleared Play-mode session.");
            if (!running && stage && stage.GetComponentsInChildren<FoundryStageGate2D>().Any(g => g.IsOpening))
                reasons.Add("Wait for current gate animations to finish.");
            return reasons;
        }

        private static List<Landing> InspectLayout(FoundryStageController stage, FoundryCampaignRoute route)
        {
            Require(stage && route && route.sections != null && route.sections.Length == 16,
                "Expected the authored 16-room Foundry campaign.");
            Require(route.sections.Sum(s => s.safeLandings?.Length ?? 0) == 77,
                "All 77 original rest landings must remain in the route.");
            var markers = stage.GetComponentsInChildren<FoundryStageMarker>(true);
            // The authoring root also retains inactive markers from earlier map
            // versions. Resolve this route's exact 77 station identities first.
            var authored = route.sections.SelectMany(s => s.safeLandings.Select((p, i) =>
            {
                string station = s.roomNumber.ToString("00") + " · 회복 지붕 " + (i + 1);
                var matches = markers.Where(m => !m.exit && m.stationName == station).ToArray();
                Require(matches.Length == 1, "Expected one current-route marker for " + station + "; found " + matches.Length + ".");
                return matches[0];
            })).ToArray();
            var kept = authored.Where(m => m.isActiveAndEnabled).ToArray();
            var disabled = authored.Where(m => !m.gameObject.activeInHierarchy).ToArray();
            Require(kept.Length == 22 && disabled.Length == 55 && markers.Count(m => !m.exit && m.isActiveAndEnabled) == 22,
                "Expected the same 22 active saves and 55 inactive current-route rest-roof markers; actual=" + kept.Length + "/" + disabled.Length + ".");
            Require(markers.Where(m => !m.exit).Except(authored).All(m => !m.gameObject.activeInHierarchy),
                "A legacy checkpoint from an earlier map version became active.");
            Require(markers.Count(m => m.exit && m.isActiveAndEnabled) == 1,
                "The original single active final-exit trigger must remain.");
            Require(disabled.All(m => !m.GetComponentsInChildren<Collider2D>(true).Any(c => c.enabled && c.gameObject.activeInHierarchy)),
                "An inactive rest-roof marker has a live collider.");
            var result = new List<Landing>();
            foreach (var room in route.sections.OrderBy(s => s.roomNumber))
            {
                var indices = Midpoints.TryGetValue(room.roomNumber, out int middle) ? new[] { 0, middle } : new[] { 0 };
                foreach (int index in indices)
                {
                    string station = room.roomNumber.ToString("00") + " · 회복 지붕 " + (index + 1);
                    var matches = kept.Where(m => m.stationName == station).ToArray();
                    Require(matches.Length == 1, "An original retained checkpoint was removed or replaced: " + station);
                    var marker = matches[0];
                    Require(Vector2.Distance(marker.respawnPosition, room.safeLandings[index]) < .01f,
                        station + ": saved position disagrees with the updated route landing.");
                    var trigger = marker.GetComponent<BoxCollider2D>();
                    var gate = marker.checkpointGate;
                    Require(trigger && trigger.enabled && trigger.isTrigger, station + ": missing active checkpoint trigger.");
                    Require(gate && gate.isActiveAndEnabled && gate.blocker && !gate.blocker.isTrigger,
                        station + ": missing linked, active gate and solid blocker.");
                    Require(gate.progress == null && gate.GetComponentInParent<FoundryStageProgress2D>() == null,
                        station + ": checkpoint gate must not additionally wait on global stage completion.");
                    Require(gate.requiredPreviousStageId == "CHECKPOINT_" + room.roomNumber.ToString("00") + "_" + (index + 1).ToString("00"),
                        station + ": the gate's checkpoint identity is incorrect.");
                    Require(Mathf.Abs(gate.openingDuration - .8f) < .001f && gate.closedRenderer && gate.openRenderer,
                        station + ": expected the generated two-state art and 0.8-second opening.");
                    Require(trigger.bounds.min.y >= marker.respawnPosition.y - .11f,
                        station + ": checkpoint trigger extends underneath its floor.");
                    int forward = room.roomNumber == 5 && index > 0 ? -1 : 1;
                    var gateBounds = GateBounds(gate);
                    float nearEdge = forward > 0 ? gateBounds.min.x : gateBounds.max.x;
                    float triggerEdge = forward > 0 ? trigger.bounds.max.x : trigger.bounds.min.x;
                    Require((nearEdge - marker.respawnPosition.x) * forward >= 1f &&
                            (nearEdge - triggerEdge) * forward >= .12f,
                        station + ": wall overlaps the safe save area or is on the wrong travel side.");
                    Require(gateBounds.min.y <= marker.respawnPosition.y + .1f && gateBounds.max.y >= marker.respawnPosition.y + 2f,
                        station + ": closed wall does not cover the player-height passage.");
                    CheckSafeFloor(marker.respawnPosition, station);
                    result.Add(new Landing { marker = marker, room = room.roomNumber, index = index, forward = forward });
                }
            }
            Require(result.Select(l => l.marker.checkpointGate).Distinct().Count() == 22 &&
                    stage.GetComponentsInChildren<FoundryStageGate2D>().Length == 22,
                "Every checkpoint must have its own distinct gate, with no extra campaign gates.");
            return result;
        }

        private static Bounds GateBounds(FoundryStageGate2D gate)
        {
            // Disabled Collider2D.bounds is empty after opening. Compute the authored
            // box independently so Status remains meaningful in an ongoing session.
            return new Bounds(gate.blocker.transform.TransformPoint(gate.blocker.offset),
                Vector3.Scale(gate.blocker.size, Abs(gate.blocker.transform.lossyScale)));
        }

        private static Vector3 Abs(Vector3 value) => new(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));

        private static bool IsSolid(Collider2D collider) => collider && collider.enabled && collider.gameObject.activeInHierarchy &&
            !collider.isTrigger && !collider.GetComponentInParent<MagneticSpearPlayer>() && !collider.GetComponentInParent<MagneticSpearWeapon>();

        private static void CheckSafeFloor(Vector2 foot, string label)
        {
            // Production player capsule: .72 x 1.75, foot pivot. Shrink only by a
            // contact margin so a tangent floor is not reported as penetration.
            var overlaps = Physics2D.OverlapCapsuleAll(foot + Vector2.up * .9f, new Vector2(.68f, 1.7f), CapsuleDirection2D.Vertical, 0f);
            Require(!overlaps.Any(IsSolid), label + ": respawn capsule intersects a wall or ceiling: " +
                string.Join(", ", overlaps.Where(IsSolid).Select(c => c.name)));
            foreach (float dx in new[] { -.28f, 0f, .28f })
            {
                var hits = Physics2D.RaycastAll(foot + new Vector2(dx, .12f), Vector2.down, .6f);
                Require(hits.Any(h => IsSolid(h.collider) && !h.collider.GetComponentInParent<FoundryStageGate2D>() && h.normal.y > .75f),
                    label + ": no supporting solid floor beneath the full respawn capsule.");
            }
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
                if (!finished && Failures.Count == 0) Fail("The test was interrupted before completion.");
                WriteReport();
                Debug.Log("[FOUNDRY CHECKPOINT GATE CHECKS] " + phase + "; " + Report);
            }
        }

        private static IEnumerator Sequence(FoundryStageController stage, FoundryCampaignRoute route, RuntimeSnapshot snapshot)
        {
            phase = "all 22 authored placements";
            Physics2D.SyncTransforms();
            var landings = InspectLayout(stage, route);
            Pass("All 22 original save identities retained across 16 rooms; 55 rest-only markers and the final exit retained.");
            Pass("All 22 distinct gates linked directly to their own save; correct forward side, trigger separation, 0.8-second art transition and no global-stage dependency.");
            Pass("All 22 respawn capsules have solid floor support across their width and no wall/ceiling overlap; triggers stay above the floor.");
            var samples = new[] { landings.Single(l => l.room == 1), landings.Single(l => l.room == 5 && l.index > 0), landings.Single(l => l.room == 16 && l.index > 0) };
            foreach (var sample in samples)
            {
                var check = CheckTrigger(stage, sample, sample.room == 5);
                try { while (check.MoveNext()) yield return check.Current; }
                finally { (check as IDisposable)?.Dispose(); }
            }
            snapshot.AssertRouteUnchanged();
            Require(!Get<bool>(stage, "cleared"), "Checkpoint checks accidentally cleared the stage.");
            Pass("Route landing coordinates unchanged by checks; final exit untriggered and campaign not completed. Runtime state restored after the test.");
        }

        private static IEnumerator CheckTrigger(FoundryStageController stage, Landing landing, bool exerciseRecovery)
        {
            var manager = MagneticGameManager.Instance;
            var player = manager.Player;
            var body = player.GetComponent<Rigidbody2D>();
            var marker = landing.marker;
            var gate = marker.checkpointGate;
            var foot = marker.respawnPosition;
            string label = marker.stationName;
            phase = label + " / real player trigger";
            var trigger = marker.GetComponent<BoxCollider2D>();
            float triggerBack = landing.forward > 0 ? trigger.bounds.min.x : trigger.bounds.max.x;
            Place(player, new Vector2(triggerBack - landing.forward * 1.2f, foot.y));
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Set(marker, "activated", false);
            // This resets only the test precondition; opening must still originate
            // from Unity's real player trigger callback, not a test notification.
            typeof(FoundryStageGate2D).GetMethod("Relock", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(gate, null);
            Require(!gate.IsUnlocked && gate.blocker.enabled && !gate.blocker.isTrigger,
                label + ": closed precondition is not physically blocking.");
            var closedBounds = GateBounds(gate);
            var rayStart = new Vector2(closedBounds.min.x - .3f, foot.y + .9f);
            var rayEnd = new Vector2(closedBounds.max.x + .3f, foot.y + .9f);
            Require(Physics2D.LinecastAll(rayStart, rayEnd).Any(hit => hit.collider == gate.blocker) &&
                    !Physics2D.GetIgnoreLayerCollision(gate.blocker.gameObject.layer, player.gameObject.layer) &&
                    !Physics2D.GetIgnoreCollision(gate.blocker, player.GetComponent<CapsuleCollider2D>()),
                label + ": the closed collider does not physically cover the player passage.");
            var otherGates = stage.GetComponentsInChildren<FoundryStageGate2D>().Where(g => g != gate).ToArray();
            var otherUnlocked = otherGates.Select(g => g.IsUnlocked).ToArray();
            // Final midpoint samples an airborne crossing of the tall save sensor.
            // Production activation must still save and recover onto its safe floor.
            bool airborne = landing.room == 16;
            Place(player, foot + (airborne ? Vector2.up * 5f : Vector2.zero));
            double deadline = EditorApplication.timeSinceStartup + 1.1;
            while (!marker.IsActivated && EditorApplication.timeSinceStartup < deadline) yield return null;
            AssertSaved(manager, marker, label);
            Require(gate.IsOpening && gate.blocker.enabled, label + ": checkpoint trigger did not begin a blocked opening.");
            float previousAmount = gate.OpeningProgress;
            bool sawMiddle = false;
            deadline = EditorApplication.timeSinceStartup + 1.5;
            while (!gate.IsOpen && EditorApplication.timeSinceStartup < deadline)
            {
                Require(gate.IsOpening && gate.blocker.enabled && gate.OpeningProgress >= previousAmount,
                    label + ": collision released early or opening ran backward.");
                sawMiddle |= gate.OpeningProgress > .25f && gate.OpeningProgress < .8f;
                previousAmount = gate.OpeningProgress;
                yield return null;
            }
            Require(sawMiddle && gate.IsOpen && !gate.blocker.enabled && !gate.closedRenderer.enabled && gate.openRenderer.enabled,
                label + ": opening failed to finish with the passage collision released.");
            Require(!Physics2D.LinecastAll(rayStart, rayEnd).Any(hit => hit.collider == gate.blocker) &&
                    otherGates.Select((g, i) => g.IsUnlocked == otherUnlocked[i]).All(equal => equal),
                label + ": opened wall still blocks physics or a different checkpoint gate was unlocked.");
            Pass(label + ": real player trigger saved first, animated through an observed middle state, then released wall collision.");
            if (airborne) Pass(label + ": airborne sensor entry activated the checkpoint and linked gate.");
            if (!exerciseRecovery) yield break;

            phase = label + " / actual walking passage";
            var bounds = GateBounds(gate);
            float near = landing.forward > 0 ? bounds.min.x : bounds.max.x;
            float far = landing.forward > 0 ? bounds.max.x : bounds.min.x;
            Place(player, new Vector2(near - landing.forward * .55f, foot.y));
            player.SetInputEnabled(true);
            player.DebugSetMove(Vector2.right * landing.forward, true);
            float walkingBudget = (bounds.size.x + 1f) / Mathf.Max(.1f, player.MovementSettings.RunSpeed) +
                                  player.MovementSettings.GroundAccelerationTime + .5f;
            deadline = EditorApplication.timeSinceStartup + Mathf.Max(1.5f, walkingBudget);
            while ((body.position.x - far) * landing.forward < .45f && EditorApplication.timeSinceStartup < deadline) yield return null;
            player.DebugSetMove(Vector2.zero, true);
            Require((body.position.x - far) * landing.forward >= .45f,
                label + ": actual player could not walk through the opened gate. x=" + body.position.x + ", far=" + far);
            Pass(label + ": actual player walked completely through the opened gate in the leftward route direction.");

            phase = label + " / production retry and delayed respawn";
            manager.RetryCheckpoint();
            player.SetInputEnabled(false); player.DebugSetMove(Vector2.zero, true);
            yield return new WaitForSecondsRealtime(.12f);
            AssertSaved(manager, marker, label + " retry");
            Require(Vector2.Distance(body.position, foot) < .4f && gate.IsOpen && !gate.blocker.enabled,
                label + ": manual retry lost the checkpoint or relocked the gate.");
            Place(player, foot + Vector2.up * 4f);
            manager.QueueRespawn();
            Require(Get<bool>(manager, "respawning"), label + ": production respawn did not start.");
            yield return new WaitForSecondsRealtime(.65f);
            deadline = EditorApplication.timeSinceStartup + .5;
            while (Get<bool>(manager, "respawning") && EditorApplication.timeSinceStartup < deadline) yield return null;
            player.SetInputEnabled(false); player.DebugSetMove(Vector2.zero, true);
            AssertSaved(manager, marker, label + " respawn");
            Require(!Get<bool>(manager, "respawning") && Vector2.Distance(body.position, foot) < .4f && gate.IsOpen && !gate.blocker.enabled,
                label + ": delayed death recovery lost the checkpoint or relocked the gate.");
            Pass(label + ": production RetryCheckpoint and delayed QueueRespawn returned to the adjusted save; gate stayed open in both cases.");
        }

        private static void AssertSaved(MagneticGameManager manager, FoundryStageMarker marker, string label) =>
            Require(marker.IsActivated && Vector2.Distance(Get<Vector2>(manager, "checkpointPosition"), marker.respawnPosition) < .01f &&
                Get<string>(manager, "checkpointName") == marker.stationName, label + ": saved flag, position or name mismatch.");

        private static void Place(MagneticSpearPlayer player, Vector2 position)
        {
            player.DebugSetPull(false); player.RecoverAt(position);
            player.SetInputEnabled(false); player.DebugSetMove(Vector2.zero, true);
            player.GetComponent<Rigidbody2D>().constraints = RigidbodyConstraints2D.FreezeRotation;
            Physics2D.SyncTransforms(); PrototypeCamera2D.Instance?.SnapToPlayer();
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        private static void Pass(string message) { Results.Add("PASS: " + message); WriteReport(); }
        private static void Fail(string message) { Failures.Add(message); }
        private static void WriteReport()
        {
            var lines = new List<string> { "FOUNDRY CHECKPOINT GATE CHECKS: " + phase,
                "Passed groups=" + Results.Count + "; failures=" + Failures.Count,
                "Scope: all 22 placements, three real player triggers, one complete walking passage, production retry/death recovery. No full-route traversal claim." };
            lines.AddRange(Results); lines.AddRange(Failures.Select(f => "FAIL: " + f));
            File.WriteAllLines(Report, lines);
        }

        private sealed class Landing { public FoundryStageMarker marker; public int room, index, forward; }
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

        private sealed class GateSnapshot
        {
            private readonly FoundryStageGate2D gate;
            private readonly Values values;
            private readonly bool blocked, closedEnabled, openEnabled, maskEnabled;
            private readonly SpriteMaskInteraction maskInteraction;
            private readonly SpriteMask mask;
            private readonly Sprite sprite;
            private readonly Vector3 maskPosition, maskScale;
            public GateSnapshot(FoundryStageGate2D gate)
            {
                this.gate = gate; values = new Values(gate);
                blocked = gate.blocker.enabled; closedEnabled = gate.closedRenderer.enabled; openEnabled = gate.openRenderer.enabled;
                maskInteraction = gate.closedRenderer.maskInteraction;
                mask = Get<SpriteMask>(gate, "retractMask"); sprite = Get<Sprite>(gate, "maskSprite");
                if (mask) { maskEnabled = mask.enabled; maskPosition = mask.transform.localPosition; maskScale = mask.transform.localScale; }
            }
            public void Restore()
            {
                var currentMask = Get<SpriteMask>(gate, "retractMask");
                var currentSprite = Get<Sprite>(gate, "maskSprite");
                if (currentMask && currentMask != mask) Object.Destroy(currentMask.gameObject);
                if (currentSprite && currentSprite != sprite) Object.Destroy(currentSprite);
                Set(gate, "retractMask", mask); Set(gate, "maskSprite", sprite); values.Restore();
                gate.blocker.enabled = blocked; gate.closedRenderer.enabled = closedEnabled; gate.openRenderer.enabled = openEnabled;
                gate.closedRenderer.maskInteraction = maskInteraction;
                if (mask) { mask.enabled = maskEnabled; mask.transform.localPosition = maskPosition; mask.transform.localScale = maskScale; }
            }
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
            private readonly GateSnapshot[] gates;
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
                markerActivated = markers.Select(m => m.IsActivated).ToArray();
                lampColors = markers.Select(m => m.lamp ? m.lamp.color : Color.clear).ToArray();
                gates = stage.GetComponentsInChildren<FoundryStageGate2D>(true).Select(g => new GateSnapshot(g)).ToArray();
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
                    s.safeLandings.SequenceEqual(safeLandings[i])).All(equal => equal), "Authored landing coordinates changed during the test.");
                Require(markers.Where(m => m.exit).All(m => m.IsActivated == markerActivated[Array.IndexOf(markers, m)]),
                    "A final exit was activated by the checkpoint-only checks.");
            }

            public void Restore()
            {
                foreach (string name in new[] { "respawnRoutine", "hitStopRoutine", "inputEnableRoutine" })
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
                foreach (var gate in gates) gate.Restore();
                if (follow) cameraValues.Restore();
                stage.stageCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
                stage.stageCamera.orthographicSize = cameraSize;
                stage.GetComponentInChildren<FoundryBackdropLayers>()?.RefreshPositions();
                Time.timeScale = timeScale; Physics2D.SyncTransforms();
            }
        }
    }
}
