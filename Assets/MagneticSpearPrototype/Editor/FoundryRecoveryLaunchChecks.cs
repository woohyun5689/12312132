using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    // Checks the exit from each recovery roof using the shipping player, spear,
    // joint and terrain colliders. This deliberately does not claim full traversal.
    public static class FoundryRecoveryLaunchChecks
    {
        private const string FullReport = "output/IronFoundry/recovery-launch-checks.txt";
        private const string SelectedReport = "output/IronFoundry/recovery-launch-selected-checks.txt";
        private const int ExpectedLandings = 77;
        private const float ReelSeconds = 1.8f;
        private const float TotalBudgetSeconds = 300f;
        private static readonly List<string> Results = new();
        private static readonly List<string> Failures = new();
        private static bool running;
        private static int completed, passed, currentRoom, currentLanding, selectedTotal;
        private static int currentGlobalIndex = -1;
        private static int[] selectedIndices = Array.Empty<int>();
        private static string reportPath = FullReport;
        private static string phase = "not run";
        private static double startedAt, finishedAt;

        [CliCommand("foundry_recovery_launch_status", "Read recovery-launch readiness, all-landing progress and failure summaries without changing the scene.")]
        public static object Status()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var route = Object.FindFirstObjectByType<FoundryCampaignRoute>();
            var reasons = Readiness(stage, route);
            return new
            {
                ready = !running && reasons.Count == 0,
                running,
                phase,
                room = currentRoom,
                landing = currentLanding,
                globalIndex = currentGlobalIndex,
                expectedLandings = ExpectedLandings,
                allLandings = LandingCount(route),
                selectedTotal,
                selectedIndices,
                completed,
                passed,
                failed = Failures.Count,
                remaining = Mathf.Max(0, selectedTotal - completed),
                seconds = startedAt > 0 ? (running ? EditorApplication.timeSinceStartup : finishedAt) - startedAt : 0,
                reasons,
                failures = Failures.ToArray(),
                report = reportPath
            };
        }

        [CliCommand("foundry_recovery_launch_checks", "Check all 77 authored recovery landings or selected global indices: RecoverAt, grounded throw, physical tether and at least 2m upward exit within 1.8 seconds of reeling. Restores runtime test state.")]
        public static object Run([CliArg("indices", "Optional comma-separated zero-based global landing indices; empty checks all 77.")] string indices = "")
        {
            if (running) return new { started = false, running = true, report = reportPath };
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var route = Object.FindFirstObjectByType<FoundryCampaignRoute>();
            var reasons = Readiness(stage, route);
            if (reasons.Count != 0) throw new InvalidOperationException(string.Join("; ", reasons));
            var selection = ParseSelection(indices, LandingCount(route));

            // Capture before any mutations. An active spear is a readiness error:
            // restoring a live attachment after moving it through 77 rooms would
            // otherwise require inventing/restoring a transient collision state.
            var snapshot = new RuntimeSnapshot(stage, MagneticGameManager.Instance);
            Directory.CreateDirectory("output/IronFoundry");
            Results.Clear();
            Failures.Clear();
            completed = passed = currentRoom = currentLanding = 0;
            currentGlobalIndex = -1;
            selectedIndices = selection;
            selectedTotal = selection.Length;
            reportPath = string.IsNullOrWhiteSpace(indices) ? FullReport : SelectedReport;
            startedAt = EditorApplication.timeSinceStartup;
            finishedAt = 0;
            phase = "starting";
            running = true;
            try { stage.StartCoroutine(Check(stage, route, snapshot, new HashSet<int>(selection))); }
            catch { running = false; throw; }
            return new { started = true, allLandings = LandingCount(route), selectedTotal, selectedIndices, reelSeconds = ReelSeconds, totalBudgetSeconds = TotalBudgetSeconds, report = reportPath };
        }

        private static int[] ParseSelection(string indices, int total)
        {
            if (string.IsNullOrWhiteSpace(indices)) return Enumerable.Range(0, total).ToArray();
            var selected = new SortedSet<int>();
            foreach (string part in indices.Split(','))
            {
                if (!int.TryParse(part.Trim(), out int index) || index < 0 || index >= total)
                    throw new ArgumentException("Each selected index must be an integer from 0 to " + (total - 1) + "; invalid entry: '" + part + "'.", nameof(indices));
                selected.Add(index);
            }
            return selected.ToArray();
        }

        private static int LandingCount(FoundryCampaignRoute route) =>
            route && route.sections != null ? route.sections.Sum(s => s?.safeLandings?.Length ?? 0) : 0;

        private static List<string> Readiness(FoundryStageController stage, FoundryCampaignRoute route)
        {
            var reasons = new List<string>();
            if (!EditorApplication.isPlaying || EditorApplication.isPaused)
                reasons.Add("Run in Play mode with the Unity editor unpaused.");
            if (!stage || !stage.isActiveAndEnabled || !stage.stageCamera) reasons.Add("An active Foundry stage and camera are required.");
            if (!route || route.sections == null || route.sections.Any(s => s == null || s.safeLandings == null || s.anchors == null))
                reasons.Add("Complete authored route arrays are required.");
            if (LandingCount(route) != ExpectedLandings) reasons.Add("Expected exactly 77 authored safe landings; found " + LandingCount(route) + ".");
            if (stage)
            {
                var maps = stage.GetComponentsInChildren<Tilemap>();
                foreach (string name in new[] { "01_Steel_NoStick", "02_Cyan_Stickable" })
                    if (maps.Count(m => m.name == name) != 1) reasons.Add("Expected one terrain tilemap named " + name + ".");
            }
            var manager = MagneticGameManager.Instance;
            var player = manager ? manager.Player : null;
            if (!player || !player.Spear || !player.Traversal || !player.isActiveAndEnabled)
                reasons.Add("The runtime player, spear and traversal must be initialized.");
            else
            {
                if (!running && player.Spear.State != SpearState.Held) reasons.Add("Recall the spear before starting the checks.");
                if (!player.GetComponent<Rigidbody2D>().simulated) reasons.Add("Player physics simulation must be enabled.");
                if (!player.MovementSettings.Enabled || !player.CombatSettings.Enabled) reasons.Add("Existing player movement and combat settings must be enabled.");
            }
            if (manager && GetPrivate<bool>(manager, "respawning")) reasons.Add("Wait for the existing checkpoint respawn to finish.");
            if (manager && GetPrivate<Coroutine>(manager, "hitStopRoutine") != null) reasons.Add("Wait for the existing hit-stop to finish.");
            return reasons;
        }

        private static IEnumerator Check(FoundryStageController stage, FoundryCampaignRoute route, RuntimeSnapshot snapshot, HashSet<int> selection)
        {
            bool finished = false;
            try
            {
                snapshot.Prepare();
                var player = MagneticGameManager.Instance.Player;
                var maps = stage.GetComponentsInChildren<Tilemap>();
                var solid = maps.Single(m => m.name == "01_Steel_NoStick");
                var magnet = maps.Single(m => m.name == "02_Cyan_Stickable");
                WriteReport();
                int globalIndex = -1;
                foreach (var section in route.sections)
                {
                    int roomChecked = 0;
                    for (int i = 0; i < section.safeLandings.Length; i++)
                    {
                        globalIndex++;
                        if (!selection.Contains(globalIndex)) continue;
                        currentGlobalIndex = globalIndex;
                        currentRoom = section.roomNumber;
                        currentLanding = i;
                        var result = new LandingResult { label = "Case " + currentGlobalIndex + " / Room " + currentRoom + " landing " + i + " " + section.safeLandings[i] };
                        var check = CheckLanding(stage, player, section, i, solid, magnet, result);
                        // Drive the child explicitly so unexpected exceptions are
                        // recorded before the outer finally restores the scene.
                        try
                        {
                            while (true)
                            {
                                bool next;
                                try { next = check.MoveNext(); }
                                catch (Exception exception)
                                {
                                    result.failure = exception.GetType().Name + ": " + exception.Message;
                                    next = false;
                                }
                                if (!next) break;
                                yield return check.Current;
                            }
                        }
                        finally { (check as IDisposable)?.Dispose(); }
                        player.DebugSetPull(false);
                        snapshot.CancelTestRecovery();
                        completed++;
                        roomChecked++;
                        if (result.failure == null)
                        {
                            passed++;
                            Results.Add("PASS: " + result.label + " " + result.detail);
                        }
                        else
                        {
                            string failure = result.label + ": " + result.failure + " " + result.detail;
                            Failures.Add(failure);
                            Results.Add("FAIL: " + failure);
                        }
                        WriteReport();
                        if (EditorApplication.timeSinceStartup - startedAt >= TotalBudgetSeconds)
                            throw new InvalidOperationException("Recovery-launch checks exceeded the 300-second total time budget.");
                    }
                    if (roomChecked > 0)
                    {
                        Results.Add("ROOM COMPLETE: " + currentRoom + ", checked " + roomChecked + " selected landings of " + section.safeLandings.Length + " authored landings.");
                        WriteReport();
                    }
                }
                finished = true;
            }
            finally
            {
                try { snapshot.Restore(); }
                catch (Exception exception)
                {
                    finished = false;
                    string failure = "Runtime state restoration failed: " + exception.Message;
                    Failures.Add(failure);
                    Results.Add("FAIL: " + failure);
                    Debug.LogException(exception);
                }
                finally
                {
                    running = false;
                    finishedAt = EditorApplication.timeSinceStartup;
                    phase = !finished ? "interrupted" : Failures.Count == 0 ? "all pass" : "failed";
                    if (!finished)
                    {
                        string failure = "Run interrupted at global index " + currentGlobalIndex + ", room " + currentRoom + " landing " + currentLanding + "; inspect Console for the exception or cancellation.";
                        Failures.Add(failure);
                        Results.Add("FAIL: " + failure);
                    }
                    Results.Add((phase == "all pass" ? "ALL SELECTED PASS: " : "FINISHED: ") + passed + "/" + selectedTotal +
                        " selected recovery launches passed (" + ExpectedLandings + " authored landings). Full arrival, full traversal and timed-obstacle completion were not required.");
                    WriteReport();
                    Debug.Log("[FOUNDRY RECOVERY LAUNCH CHECKS] " + phase + ": " + passed + "/" + selectedTotal + " selected; " + reportPath);
                }
            }
        }

        private static IEnumerator CheckLanding(FoundryStageController stage, MagneticSpearPlayer player,
            FoundryRouteSection section, int index, Tilemap solid, Tilemap magnet, LandingResult result)
        {
            phase = "recovering";
            var body = player.GetComponent<Rigidbody2D>();
            player.DebugSetPull(false);
            player.RecoverAt(section.safeLandings[index]);
            player.SetInputEnabled(false);
            player.DebugSetMove(Vector2.zero, true);
            body.constraints = RigidbodyConstraints2D.FreezeRotation;
            Physics2D.SyncTransforms();
            PrototypeCamera2D.Instance?.SnapToPlayer();
            float settleUntil = Time.fixedTime + 0.18f;
            double deadline = EditorApplication.timeSinceStartup + 0.8;
            while (Time.fixedTime < settleUntil && EditorApplication.timeSinceStartup < deadline) yield return null;
            if (!player.IsGrounded || Vector2.Distance(body.position, section.safeLandings[index]) > 0.4f)
            { result.failure = "RecoverAt did not settle grounded at the authored landing; position=" + body.position; yield break; }

            // Prefer the nearest reachable ceiling, then the nearest reachable
            // wall at least 3m above the hand, so a same-height wall cannot be
            // selected for an upward roof-exit check. Tile membership excludes
            // moving magnetic actors from candidate selection. Sampling
            // the exposed face matches FoundryCampaignChecks' authored check.
            int targetIndex = Enumerable.Range(0, section.anchors.Length)
                .Where(i => section.anchors[i].y >= player.CatchPoint.y + 3f)
                .Where(i => IsVisibleSurface(section, i, solid, magnet, player.CatchPoint, player.CombatSettings.MaximumRange))
                .OrderBy(i => AnchorNormal(section, i).y < -0.9f ? 0 : 1)
                .ThenBy(i => Vector2.Distance(player.CatchPoint, section.anchors[i]))
                .DefaultIfEmpty(-1).First();
            if (targetIndex < 0)
            { result.failure = "No visible stationary magnetic surface at least 3m above the grounded hand within MaximumRange."; yield break; }
            Vector2 target = section.anchors[targetIndex];
            Vector2 throwHand = player.CatchPoint;
            result.detail = "target=" + target + " normal=" + AnchorNormal(section, targetIndex);
            phase = "grounded throw";
            if (!player.IsGrounded || !player.Spear.DebugThrowAt(target))
            { result.failure = "The grounded throw was rejected."; yield break; }
            deadline = EditorApplication.timeSinceStartup + 1.25;
            while (player.Spear.State != SpearState.Anchored && EditorApplication.timeSinceStartup < deadline)
            {
                if (GetPrivate<bool>(MagneticGameManager.Instance, "respawning")) break;
                yield return null;
            }
            if (player.Spear.State != SpearState.Anchored || !player.Traversal.HasRope)
            { result.failure = "The real spear did not attach to the selected stationary target; state=" + player.Spear.State; yield break; }
            var actualTransform = GetPrivate<Transform>(player.Spear, "anchorTransform");
            var interceptedMotion = actualTransform ? actualTransform.GetComponentInParent<FoundryStageMotion2D>() : null;
            bool acceptedMovingInterception = false;
            if (interceptedMotion || Vector2.Distance(player.Spear.AnchorPosition, target) > 1.25f)
            {
                if (!IsValidMovingInterception(player.Spear, actualTransform, interceptedMotion) ||
                    player.Spear.AnchorPosition.y < throwHand.y + 3f)
                { result.failure = "Attachment missed the selected surface and was not a verified live non-pulse magnetic moving actor at least 3m above the throw hand."; yield break; }
                acceptedMovingInterception = true;
                result.detail += " moving-interception=" + actualTransform.name + " actual-anchor=" + player.Spear.AnchorPosition;
            }

            phase = "reeling";
            Vector2 start = player.CorePosition;
            float initialDistance = Vector2.Distance(start, player.Spear.AnchorPosition);
            float initialRope = player.Traversal.RopeLength;
            float maximumRise = 0, closestDistance = initialDistance, shortestRope = initialRope;
            bool pulled = false, leftGround = false;
            int initialHealth = player.Health;
            float startedPullAt = Time.fixedTime;
            deadline = EditorApplication.timeSinceStartup + ReelSeconds + 0.3;
            player.SetInputEnabled(true);
            player.DebugSetMove(Vector2.zero, true);
            player.DebugSetPull(true);
            while (Time.fixedTime - startedPullAt < ReelSeconds && EditorApplication.timeSinceStartup < deadline)
            {
                yield return null;
                maximumRise = Mathf.Max(maximumRise, player.CorePosition.y - start.y);
                closestDistance = Mathf.Min(closestDistance, Vector2.Distance(player.CorePosition, player.Spear.AnchorPosition));
                shortestRope = Mathf.Min(shortestRope, player.Traversal.RopeLength);
                pulled |= player.IsPulling;
                leftGround |= !player.IsGrounded;
                if (player.Health < initialHealth || GetPrivate<bool>(MagneticGameManager.Instance, "respawning"))
                { result.failure = "A live hazard damaged or respawned the player during launch."; break; }
                if (!player.Traversal.HasRope)
                { result.failure = "The physical tether was lost during launch."; break; }
                if (acceptedMovingInterception && !IsValidMovingInterception(player.Spear, actualTransform, interceptedMotion))
                { result.failure = "The intercepted moving magnetic actor became invalid during launch."; break; }
            }
            player.DebugSetPull(false);
            result.detail += " rise=" + maximumRise.ToString("F2") + "m approach=" + (initialDistance - closestDistance).ToString("F2") +
                "m reeled=" + (initialRope - shortestRope).ToString("F2") + "m physics=" + (Time.fixedTime - startedPullAt).ToString("F2") + "s";
            if (result.failure == null && (!pulled || !leftGround || maximumRise < 2f ||
                initialDistance - closestDistance < 1f || initialRope - shortestRope < 0.5f))
                result.failure = "Roof exit blocked or insufficient: need actual pull, airborne exit, >=2m rise, >=1m approach and >=0.5m rope shortening.";
        }

        private static Vector2 AnchorNormal(FoundryRouteSection section, int index) =>
            section.anchorNormals != null && index < section.anchorNormals.Length ? section.anchorNormals[index].normalized : Vector2.zero;

        private static bool IsValidMovingInterception(MagneticSpearWeapon spear, Transform anchor, FoundryStageMotion2D motion)
        {
            if (!anchor || !motion || !motion.isActiveAndEnabled || motion.pulseHazard ||
                GetPrivate<Transform>(spear, "anchorTransform") != anchor) return false;
            var surface = anchor.GetComponent<MagneticSurface2D>();
            var movingBody = motion.GetComponent<Rigidbody2D>();
            return surface && surface.isActiveAndEnabled && surface.AnchorTransform == anchor &&
                ReferenceEquals(GetPrivate<IPrototypeMagneticTarget>(spear, "magneticTarget"), surface) &&
                movingBody && movingBody.simulated &&
                surface.GetComponentsInChildren<Collider2D>().Any(c => c.enabled && c.gameObject.activeInHierarchy && c.attachedRigidbody == movingBody);
        }

        private static bool IsVisibleSurface(FoundryRouteSection section, int index, Tilemap solid, Tilemap magnet, Vector2 from, float range)
        {
            Vector2 anchor = section.anchors[index], normal = AnchorNormal(section, index);
            if (normal.sqrMagnitude < 0.5f || !magnet.HasTile(magnet.WorldToCell(anchor)) ||
                Vector2.Distance(from, anchor) > range || SolidAt(solid, magnet, anchor + normal * 0.65f)) return false;
            Vector2 exposed = anchor + normal * 0.35f;
            int samples = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(from, exposed) / 0.2f));
            for (int i = 1; i < samples; i++)
                if (SolidAt(solid, magnet, Vector2.Lerp(from, exposed, (float)i / samples))) return false;
            return true;
        }

        private static bool SolidAt(Tilemap solid, Tilemap magnet, Vector2 point) =>
            solid.HasTile(solid.WorldToCell(point)) || magnet.HasTile(magnet.WorldToCell(point));

        private static void WriteReport()
        {
            var lines = new List<string>
            {
                "FOUNDRY RECOVERY LAUNCH CHECKS: " + phase,
                "Progress: " + completed + "/" + selectedTotal + " selected; allLandings=" + ExpectedLandings + "; passed=" + passed + "; failed=" + Failures.Count + "; globalIndex=" + currentGlobalIndex + "; room=" + currentRoom + "; landing=" + currentLanding,
                "Selected global indices: " + string.Join(",", selectedIndices),
                "Shipping settings, live hazards, actual RecoverAt/grounded throw/tether physics; ceiling-first nearest visible stationary magnetic target >=3m above hand; verified live non-pulse moving magnetic interceptions allowed; 1.8s reel window."
            };
            lines.AddRange(Results);
            File.WriteAllLines(reportPath, lines);
        }

        private sealed class LandingResult
        {
            public string label, failure, detail;
        }

        private static T GetPrivate<T>(object instance, string name) => (T)instance.GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(instance);

        private static void SetPrivate(object instance, string name, object value) => instance.GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(instance, value);

        // Preserve all runtime scalar/vector fields, including auto-property
        // health, debug flags, ability buffers and timers. Serialized tuning is
        // deliberately excluded, and is never modified by the checks.
        private sealed class ValueSnapshot
        {
            private readonly object instance;
            private readonly Dictionary<FieldInfo, object> values;
            public ValueSnapshot(object target)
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
            private readonly MagneticGameManager manager;
            private readonly MagneticSpearPlayer player;
            private readonly Rigidbody2D body;
            private readonly PrototypeCamera2D follow;
            private readonly ValueSnapshot playerValues, traversalValues, weaponValues, managerValues, stageValues, cameraValues;
            private readonly Collider2D[] markers;
            private readonly bool[] markerEnabled;
            private readonly Vector3 position, cameraPosition;
            private readonly Quaternion rotation, cameraRotation, spearRotation;
            private readonly Vector2 velocity, rigidbodyPosition;
            private readonly float angularVelocity, gravityScale, timeScale, cameraSize, bodyRotation;
            private readonly RigidbodyConstraints2D constraints;
            private readonly Transform spearParent;
            private readonly Vector3 spearPosition;

            public RuntimeSnapshot(FoundryStageController stage, MagneticGameManager manager)
            {
                this.stage = stage;
                this.manager = manager;
                player = manager.Player;
                body = player.GetComponent<Rigidbody2D>();
                follow = stage.stageCamera.GetComponent<PrototypeCamera2D>();
                playerValues = new ValueSnapshot(player);
                traversalValues = new ValueSnapshot(player.Traversal);
                weaponValues = new ValueSnapshot(player.Spear);
                managerValues = new ValueSnapshot(manager);
                stageValues = new ValueSnapshot(stage);
                if (follow) cameraValues = new ValueSnapshot(follow);
                markers = stage.GetComponentsInChildren<FoundryStageMarker>(true)
                    .SelectMany(m => m.GetComponents<Collider2D>())
                    .Concat(stage.GetComponentsInChildren<PrototypeCheckpoint>(true).SelectMany(m => m.GetComponents<Collider2D>()))
                    .Distinct().ToArray();
                markerEnabled = markers.Select(c => c.enabled).ToArray();
                position = player.transform.position;
                rotation = player.transform.rotation;
                rigidbodyPosition = body.position;
                bodyRotation = body.rotation;
                velocity = body.linearVelocity;
                angularVelocity = body.angularVelocity;
                gravityScale = body.gravityScale;
                constraints = body.constraints;
                timeScale = Time.timeScale;
                cameraPosition = stage.stageCamera.transform.position;
                cameraRotation = stage.stageCamera.transform.rotation;
                cameraSize = stage.stageCamera.orthographicSize;
                spearParent = player.Spear.transform.parent;
                spearPosition = player.Spear.transform.position;
                spearRotation = player.Spear.transform.rotation;
            }

            public void Prepare()
            {
                foreach (var marker in markers) marker.enabled = false;
                SetPrivate(stage, "paused", false);
                SetPrivate(manager, "paused", false);
                Time.timeScale = 1f;
            }

            public void CancelTestRecovery()
            {
                // Only these QA-created transient coroutines can be running:
                // readiness excludes a pre-existing respawn or hit-stop.
                if (manager)
                {
                    foreach (string name in new[] { "respawnRoutine", "hitStopRoutine" })
                    {
                        var routine = GetPrivate<Coroutine>(manager, name);
                        if (routine != null) manager.StopCoroutine(routine);
                        SetPrivate(manager, name, null);
                    }
                    SetPrivate(manager, "respawning", false);
                }
                Time.timeScale = 1f;
            }

            public void Restore()
            {
                CancelTestRecovery();
                if (player)
                {
                    player.DebugSetPull(false);
                    player.RecoverAt(position);
                    player.transform.SetPositionAndRotation(position, rotation);
                    body.position = rigidbodyPosition;
                    body.rotation = bodyRotation;
                    body.constraints = constraints;
                    body.linearVelocity = velocity;
                    body.angularVelocity = angularVelocity;
                    body.gravityScale = gravityScale;
                    playerValues.Restore();
                    traversalValues.Restore();
                    weaponValues.Restore();
                    player.Spear.transform.SetParent(spearParent, true);
                    player.Spear.transform.SetPositionAndRotation(spearPosition, spearRotation);
                }
                if (manager) managerValues.Restore();
                if (stage) stageValues.Restore();
                for (int i = 0; i < markers.Length; i++) if (markers[i]) markers[i].enabled = markerEnabled[i];
                if (follow) cameraValues.Restore();
                if (stage && stage.stageCamera)
                {
                    stage.stageCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
                    stage.stageCamera.orthographicSize = cameraSize;
                    stage.GetComponentInChildren<FoundryBackdropLayers>()?.RefreshPositions();
                }
                Time.timeScale = timeScale;
                Physics2D.SyncTransforms();
            }
        }
    }
}
