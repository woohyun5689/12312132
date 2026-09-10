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
    // Short, live-physics checks. Only placement/idle-input preconditions are
    // supplied: flight, anchoring, approach, arrival and cancellation are production code.
    public static class FoundryActionAssistChecks
    {
        private const string Report = "output/IronFoundry/action-assist-checks.txt";
        private static readonly List<string> Results = new(), Failures = new();
        private static bool running;
        private static string phase = "not run";
        private static int completed;
        private static double startedAt, finishedAt;

        [CliCommand("foundry_action_assist_check_status", "Read action-distance assistance test readiness and results without changing runtime state.")]
        public static object Status()
        {
            var reasons = Readiness();
            return new { ready = !running && reasons.Count == 0, running, phase, completed,
                failed = Failures.Count, failures = Failures.ToArray(), reasons,
                seconds = startedAt > 0 ? (running ? EditorApplication.timeSinceStartup : finishedAt) - startedAt : 0,
                report = Report };
        }

        [CliCommand("foundry_action_assist_checks", "Test real assisted throws, unrestrained arrival follow-ups, cancellations, raw throw compatibility, actual magnetic strikes and body-blocked gaps; restore runtime state, never modify the map.")]
        public static object Run()
        {
            if (running) return new { started = false, running, report = Report };
            var reasons = Readiness();
            if (reasons.Count > 0) throw new InvalidOperationException(string.Join("; ", reasons));
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var route = Object.FindFirstObjectByType<FoundryCampaignRoute>();
            var snapshot = new Snapshot(stage, route);
            Results.Clear(); Failures.Clear(); completed = 0;
            startedAt = EditorApplication.timeSinceStartup; finishedAt = 0; phase = "starting"; running = true;
            Directory.CreateDirectory("output/IronFoundry");
            try { stage.StartCoroutine(Check(stage, route, snapshot)); }
            catch { running = false; snapshot.Restore(); throw; }
            return new { started = true, report = Report };
        }

        private static List<string> Readiness()
        {
            var reasons = new List<string>();
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var route = Object.FindFirstObjectByType<FoundryCampaignRoute>();
            var manager = MagneticGameManager.Instance;
            var player = manager ? manager.Player : null;
            if (!EditorApplication.isPlaying || EditorApplication.isPaused) reasons.Add("Use live, editor-unpaused Play mode.");
            if (!stage || !stage.isActiveAndEnabled || !stage.stageCamera) reasons.Add("Active Foundry stage/camera required.");
            if (!route || route.sections == null || route.sections.Length != 16) reasons.Add("The authored 16-room route is required.");
            if (!player || !player.Spear || !player.Traversal) reasons.Add("Initialized player, spear and traversal required.");
            if (!running)
            {
                if (stage && (stage.IsPaused || stage.IsCleared)) reasons.Add("Use an unpaused, uncleared session.");
                if (manager && (manager.IsRespawning || manager.TitleScreenActive || manager.Completed ||
                    Get<Coroutine>(manager, "hitStopRoutine") != null || Get<Coroutine>(manager, "inputEnableRoutine") != null))
                    reasons.Add("Wait for recovery/input/hit-stop transitions to finish.");
                if (player && (player.Spear.State != SpearState.Held || !player.IsGrounded || player.Health != player.MaxHealth ||
                    !Get<bool>(player, "inputEnabled") || player.HasBufferedThrow || !player.GetComponent<Rigidbody2D>().simulated))
                    reasons.Add("Use an idle, grounded, full-health player holding the spear, with live physics/input.");
                if (stage && stage.stageCamera && stage.stageCamera.GetComponent<PrototypeCamera2D>() is { } camera &&
                    Get<Coroutine>(camera, "shakeRoutine") != null) reasons.Add("Wait for camera shake to finish.");
            }
            return reasons;
        }

        private static IEnumerator Check(FoundryStageController stage, FoundryCampaignRoute route, Snapshot snapshot)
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
                        Require(EditorApplication.timeSinceStartup - startedAt < 35.0, "35-second check budget exceeded in " + phase);
                        next = sequence.MoveNext();
                    }
                    catch (Exception error) { Fail(error.GetType().Name + ": " + error.Message); next = false; }
                    if (!next) { finished = Failures.Count == 0; break; }
                    yield return sequence.Current;
                }
            }
            finally
            {
                (sequence as IDisposable)?.Dispose();
                try { snapshot.Restore(); }
                catch (Exception error) { Fail("Runtime restoration failed: " + error.Message); finished = false; }
                running = false; finishedAt = EditorApplication.timeSinceStartup;
                if (!finished && Failures.Count == 0) Fail("Interrupted before completion.");
                phase = finished && Failures.Count == 0 ? "all pass" : "failed or interrupted";
                Results.Add(phase == "all pass"
                    ? "ALL PASS: three clear authored launches with visible spear clearance and continuous upward exits, free control during arrival grace, dash/rethrow, three production cancellation paths, raw/manual compatibility, actual immediate and post-catch magnetic strikes, a buried damageable anchor and a body-blocked gap. This is not a full campaign clear, moving-enemy test or every-wall guarantee."
                    : "FINISHED WITH FAILURES: " + Failures.Count);
                WriteReport(); Debug.Log("[FOUNDRY ACTION ASSIST CHECKS] " + phase + "; " + Report);
            }
        }

        private static IEnumerator Sequence(FoundryStageController stage, FoundryCampaignRoute route, Snapshot snapshot)
        {
            var player = MagneticGameManager.Instance.Player;
            var body = player.GetComponent<Rigidbody2D>();
            var spear = player.Spear;
            var traversal = player.Traversal;
            var settings = MagneticActionAssistProfile.Current;
            Require(settings.Enabled && settings.AutoApproach, "Production action assistance/automatic approach must be enabled.");
            snapshot.AssertMapUnchanged(); snapshot.IsolateMarkers();
            Results.Add($"Profile: stop={settings.ArrivalDistance:F2}m; speed={settings.ApproachSpeed:F2}m/s; acceleration={settings.ApproachAcceleration:F2}m/s².");

            foreach (var sample in new[] { (room: 1, landing: 0), (room: 12, landing: 0), (room: 16, landing: 4) })
            {
                var room = route.sections.Single(s => s.roomNumber == sample.room);
                phase = $"room {sample.room} landing {sample.landing} assisted arrival";
                var settle = PlaceAndSettle(player, room.safeLandings[sample.landing]);
                while (settle.MoveNext()) yield return settle.Current;
                var requested = SelectClearAim(player, room, out var selected);
                var start = body.position;
                Require(spear.Throw(requested, true) && spear.LastThrowAssisted, "Actual assisted Throw did not start/mark assistance.");
                double deadline = EditorApplication.timeSinceStartup + 1.2;
                while (spear.State == SpearState.Flying && EditorApplication.timeSinceStartup < deadline) yield return null;
                Require(spear.State == SpearState.Anchored && traversal.IsAutoApproaching,
                    "Real collision did not start automatic approach without Q; state=" + spear.State);
                Require(stage.FeedbackSpearStatus.Contains("자동 접근"), "HUD did not show automatic approach for actual live movement.");
                float approachStarted = Time.time;
                var arrivalAnchor = spear.AnchorPosition;
                var tailOffset = spear.VisualTailPosition - arrivalAnchor;
                float tailRadius = spear.VisualTailRadius;
                while (traversal.IsAutoApproaching && Time.time - approachStarted < 1.9f)
                {
                    // Arrival immediately recalls the spear. Keep the last real
                    // contact and tail geometry, never measure against its return path.
                    arrivalAnchor = spear.AnchorPosition;
                    tailOffset = spear.VisualTailPosition - arrivalAnchor;
                    Require(!Get<bool>(player, "debugPull"), "Q/pull was supplied by the test or user.");
                    Require(player.Health == player.MaxHealth && !MagneticGameManager.Instance.IsRespawning, "Live hazard interrupted clear-path test.");
                    AssertNoPenetration(player);
                    yield return new WaitForFixedUpdate();
                }
                float distance = Vector2.Distance(player.CorePosition, arrivalAnchor);
                float stop = traversal.ActionStopDistance;
                float rise = body.position.y - start.y;
                float exitVerticalSpeed = body.linearVelocity.y;
                float exitHeight = body.position.y;
                var anchoredTail = arrivalAnchor + tailOffset;
                float tailClearance = Vector2.Distance(anchoredTail,
                    player.GetComponent<CapsuleCollider2D>().ClosestPoint(anchoredTail)) - tailRadius;
                Require(!traversal.IsAutoApproaching && traversal.IsActionReady &&
                    spear.State is SpearState.Returning or SpearState.Held,
                    "Automatic approach did not immediately recall into a usable exit; distance=" + distance.ToString("F2"));
                Require(!traversal.HasRope && !body.GetComponent<DistanceJoint2D>().enabled && !traversal.IsSwinging,
                    "Assisted arrival still constrains the player to a physical rope.");
                Require(stage.FeedbackSpearStatus.Contains("다음 액션"), "HUD did not show the actual arrival/follow-up action state.");
                Require(Time.time - approachStarted <= 1.85f && rise > 2f, "No timely real upward approach; rise=" + rise);
                Require(distance >= stop - .4f && distance <= stop + .5f &&
                    exitVerticalSpeed > 7f && exitVerticalSpeed <= 10.5f &&
                    Mathf.Approximately(body.gravityScale, player.MovementSettings.GravityScale),
                    $"Arrival did not flow upward under normal gravity: distance={distance:F2}, stop={stop:F2}, vy={exitVerticalSpeed:F2}.");
                Require(tailClearance > .01f,
                    $"The player still meets the anchored spear's visible rear cap at release: gap={tailClearance:F3}m.");
                AssertNoPenetration(player);
                Require(player.AirJumpAvailable && player.AirDashAvailable, "Arrival did not restore follow-up aerial actions.");
                Pass($"Room {sample.room} landing {sample.landing}: real assisted throw at {selected}, rise={rise:F2}m, release={distance:F2}/{stop:F2}m, vy={exitVerticalSpeed:F2}m/s, visible tail gap={tailClearance:F3}m, approach={Time.time - approachStarted:F2}s, immediate recall, no Q or penetration.");

                phase = sample.room == 1 ? "arrival grace expires during free flight" :
                    sample.room == 12 ? "movement controls arrival flight" : "jump interrupts arrival";
                if (sample.room == 1)
                {
                    float releaseDeadline = Time.time + settings.ArrivalPauseDuration + .12f;
                    while (traversal.IsActionReady && Time.time < releaseDeadline)
                    {
                        Require(!traversal.HasRope && Mathf.Approximately(body.gravityScale, player.MovementSettings.GravityScale),
                            "Arrival grace suspended the player or restored the physical tether.");
                        AssertNoPenetration(player);
                        yield return new WaitForFixedUpdate();
                    }
                    yield return new WaitForFixedUpdate();
                    Require(!traversal.IsActionReady && !traversal.HasRope &&
                        spear.State is SpearState.Returning or SpearState.Held &&
                        Mathf.Approximately(body.gravityScale, player.MovementSettings.GravityScale) &&
                        body.position.y > exitHeight + .2f && body.linearVelocity.y < exitVerticalSpeed - 1f,
                        "No-input arrival failed to continue a natural rising arc as its action grace expired.");
                }
                else if (sample.room == 12)
                {
                    float beforeHorizontal = body.linearVelocity.x;
                    float steerDirection = beforeHorizontal > 0f ? -1f : 1f;
                    player.DebugSetMove(Vector2.right * steerDirection, true);
                    yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate();
                    Require(!traversal.HasRope && !traversal.PreserveMomentum &&
                        (body.linearVelocity.x - beforeHorizontal) * steerDirection > .2f &&
                        Mathf.Approximately(body.gravityScale, player.MovementSettings.GravityScale),
                        "Directional movement did not immediately steer arrival flight with normal air control.");
                    player.DebugSetMove(Vector2.zero, true);
                }
                else
                {
                    player.DebugQueueJump();
                    yield return new WaitForFixedUpdate();
                    Require(!traversal.IsActionReady && !traversal.HasRope && body.linearVelocity.y > 5f &&
                        spear.State is SpearState.Returning or SpearState.Held,
                        "Space did not immediately jump and recall from the detached arrival state.");
                }
                Pass(phase + ": no physical rope or lingering swing; next action used production control.");
            }

            var entry = route.sections.Single(s => s.roomNumber == 1);
            foreach (string followUp in new[] { "dash", "rethrow" })
            {
                phase = "arrival " + followUp;
                var settle = PlaceAndSettle(player, entry.safeLandings[0]);
                while (settle.MoveNext()) yield return settle.Current;
                Require(spear.Throw(SelectClearAim(player, entry, out _), true), "Follow-up assisted throw did not start.");
                double deadline = EditorApplication.timeSinceStartup + 3.1;
                while ((spear.State == SpearState.Flying || traversal.IsAutoApproaching) &&
                       EditorApplication.timeSinceStartup < deadline) yield return new WaitForFixedUpdate();
                Require(traversal.IsActionReady && !traversal.HasRope, "Follow-up did not reach detached arrival.");
                if (followUp == "dash")
                {
                    player.DebugStartDash();
                    Require(!traversal.IsActionReady && !traversal.HasRope && !player.AirDashAvailable &&
                        Mathf.Abs(body.linearVelocity.x) > 5f && body.gravityScale == 0f,
                        "Shift did not immediately start an air dash and recall from arrival.");
                }
                else
                {
                    // The same queue used by right click must survive the real return.
                    // Count a production Flying transition, not a synthetic Held state.
                    int nextFlights = 0;
                    Action<SpearState> observe = state => { if (state == SpearState.Flying) nextFlights++; };
                    spear.StateChanged += observe;
                    try
                    {
                        Call(player, "QueueThrow");
                        Require(!traversal.IsActionReady && !traversal.HasRope && player.HasBufferedThrow,
                            "Right click did not immediately recall and queue the next throw.");
                        deadline = EditorApplication.timeSinceStartup + .8;
                        while (nextFlights == 0 && EditorApplication.timeSinceStartup < deadline) yield return null;
                        Require(nextFlights == 1 && !player.HasBufferedThrow && spear.LastThrowAssisted,
                            "One right click did not produce one assisted throw after the actual catch.");
                    }
                    finally { spear.StateChanged -= observe; }
                }
                Pass("Arrival " + followUp + " starts immediately without a separate recall input.");
            }

            foreach (string cancel in new[] { "jump", "dash", "recall" })
            {
                phase = "production " + cancel + " cancels approach";
                var settle = PlaceAndSettle(player, entry.safeLandings[0]);
                while (settle.MoveNext()) yield return settle.Current;
                var requested = SelectClearAim(player, entry, out _);
                Require(spear.Throw(requested, true), "Assisted cancellation throw did not start.");
                float flightStarted = Time.fixedTime;
                double flightWallStarted = EditorApplication.timeSinceStartup;
                // Observe each physics tick so a slow editor frame cannot hide
                // the short approach window; Check retains its wall-clock watchdog.
                while (!traversal.IsAutoApproaching && spear.State == SpearState.Flying &&
                       Time.fixedTime - flightStarted < 1.2f) yield return new WaitForFixedUpdate();
                Require(traversal.IsAutoApproaching,
                    $"No live automatic approach to cancel ({cancel}): state={spear.State}, assisted={spear.LastThrowAssisted}, " +
                    $"actionReady={traversal.IsActionReady}, simulation={Time.fixedTime - flightStarted:F3}s, " +
                    $"wall={EditorApplication.timeSinceStartup - flightWallStarted:F3}s.");
                yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate();
                Require(traversal.IsAutoApproaching, "Cancellation must occur mid-approach, not after arrival.");
                if (cancel == "jump") player.DebugQueueJump(); // Supplies the normal jump buffer; FixedUpdate consumes production traversal jump.
                else if (cancel == "dash") player.DebugStartDash(); // Calls the same production dash method as Shift.
                else spear.BeginReturn(); // The production R/recall operation.
                yield return new WaitForFixedUpdate(); yield return null;
                Require(!traversal.IsAutoApproaching && !traversal.HasRope && !traversal.IsActionReady,
                    cancel + " did not immediately relinquish automatic movement.");
                float observationEnd = Time.time + .22f;
                while (Time.time < observationEnd)
                {
                    Require(!traversal.IsAutoApproaching && !traversal.HasRope, cancel + " unexpectedly re-armed the same attachment.");
                    yield return new WaitForFixedUpdate();
                }
                Pass("Production " + cancel + " canceled a live approach and did not re-arm while no new throw was made.");
            }

            phase = "raw throw remains manual";
            var rawSettle = PlaceAndSettle(player, entry.safeLandings[0]);
            while (rawSettle.MoveNext()) yield return rawSettle.Current;
            SelectClearAim(player, entry, out _, out var rawDirection);
            var rawStart = body.position;
            Require(spear.Throw(rawDirection, false) && !spear.LastThrowAssisted, "Raw Throw(false) unexpectedly enabled assistance.");
            double rawDeadline = EditorApplication.timeSinceStartup + 1.2;
            while (spear.State == SpearState.Flying && EditorApplication.timeSinceStartup < rawDeadline) yield return null;
            Require(spear.State == SpearState.Anchored, "Raw reference throw did not physically anchor.");
            float rawEnd = Time.time + .25f;
            while (Time.time < rawEnd)
            {
                Require(!traversal.IsAutoApproaching && !player.IsPulling && !Get<bool>(player, "debugPull"), "Raw/manual throw was auto-pulled without Q.");
                yield return new WaitForFixedUpdate();
            }
            Require(Mathf.Abs(body.position.y - rawStart.y) < .3f, "Raw throw moved grounded body vertically without input.");
            snapshot.AssertMapUnchanged();
            Pass("Raw Throw(false) remained a manual tether without Q; 77 landing coordinates and 22 save markers unchanged.");

            // Isolated, temporary runtime geometry. The existing route is never
            // moved, disabled or saved, and disposal also runs if a check fails.
            var fixtureOrigin = new Vector2(Mathf.Clamp(entry.safeLandings[0].x,
                stage.horizontalLimits.x + 18f, stage.horizontalLimits.y - 18f), 1000f);
            using (var fixture = new EdgeFixture(player, fixtureOrigin))
            {
                foreach (var direction in new[] { Vector2.right, Vector2.up })
                {
                    phase = direction == Vector2.right ? "horizontal damageable anchor reach" : "upward damageable anchor reach";
                    var settle = PlaceAndSettle(player, fixtureOrigin);
                    while (settle.MoveNext()) yield return settle.Current;
                    fixture.PlaceTarget(player.CatchPoint + direction * 10f);
                    Require(spear.Throw(direction, true) && spear.LastThrowAssisted, "Damageable-target assisted throw did not start.");
                    double deadline = EditorApplication.timeSinceStartup + 1.2;
                    while (spear.State == SpearState.Flying && EditorApplication.timeSinceStartup < deadline) yield return null;
                    Require(spear.State == SpearState.Anchored && spear.IsDamageableAnchor && traversal.IsAutoApproaching &&
                        fixture.Target.AnchoredCount > 0 && fixture.Target.ThrowHitCount > 0,
                        "Real damageable collision did not anchor, receive throw damage and start approach.");
                    float approachStarted = Time.time;
                    var damageableAnchor = spear.AnchorPosition;
                    while (traversal.IsAutoApproaching && Time.time - approachStarted < 1.9f)
                    {
                        damageableAnchor = spear.AnchorPosition;
                        Require(!Get<bool>(player, "debugPull"), "Damageable-target test must not supply Q.");
                        AssertNoPenetration(player);
                        yield return new WaitForFixedUpdate();
                    }
                    Require(traversal.IsActionReady && !traversal.HasRope &&
                        spear.State is SpearState.Returning or SpearState.Held && Mathf.Abs(body.linearVelocity.y) < 2f,
                        "Damageable-target approach failed to arrive and recall without an upward launch.");
                    var radial = (damageableAnchor - player.CorePosition).normalized;
                    var attackCenter = player.AttackCenterFor(radial);
                    float strikeRadius = player.CombatSettings.MagneticRadius;
                    float anchorFromAttackCenter = Vector2.Distance(attackCenter, damageableAnchor);
                    Require(Physics2D.OverlapCircleAll(attackCenter, strikeRadius).Any(c =>
                            PrototypeComponentLookup.FindInterfaceInParents<IPrototypeDamageable>(c) == fixture.Target) &&
                        anchorFromAttackCenter <= strikeRadius + .03f,
                        $"Arrival lies outside the production magnetic strike: anchor-to-center={anchorFromAttackCenter:F2}, radius={strikeRadius:F2}.");
                    Require(traversal.ActionStopDistance < settings.ArrivalDistance &&
                        Mathf.Abs(Vector2.Distance(player.CorePosition, damageableAnchor) - traversal.ActionStopDistance) < .4f,
                        "Damageable target did not use a shorter, attack-aware stop distance.");
                    AssertNoPenetration(player);
                    Pass($"{phase}: real throw hit and anchored; stop={traversal.ActionStopDistance:F2}m; anchor-to-attack-center={anchorFromAttackCenter:F2}/{strikeRadius:F2}m; actual OverlapCircle hits the target, no penetration.");

                    bool afterCatch = direction == Vector2.up;
                    phase = afterCatch ? "magnetic strike after automatic catch" : "magnetic strike interrupts arrival";
                    if (afterCatch)
                    {
                        deadline = EditorApplication.timeSinceStartup + settings.ArrivalPauseDuration + .5;
                        while (spear.State != SpearState.Held && EditorApplication.timeSinceStartup < deadline)
                            yield return new WaitForFixedUpdate();
                        Require(spear.State == SpearState.Held && !player.IsGrounded && !traversal.HasRope,
                            "Stationary upward arrival did not automatically return the spear while airborne.");
                    }
                    // Supply only the click's aim and buttons; use actual player
                    // attack selection, overlap, damage dispatch and release behavior.
                    Set(player, "aimDirection", ((Vector2)fixture.Target.transform.position - player.CorePosition).normalized);
                    Call(player, "ProcessAttackInput", true, false, true);
                    Require(fixture.Target.MagneticHitCount == 1 &&
                        Mathf.Approximately(fixture.Target.MagneticDamage, player.CombatSettings.MagneticDamage),
                        "Follow-up click failed to deal exactly one production magnetic strike; hits=" + fixture.Target.MagneticHitCount);
                    Require(!traversal.IsActionReady && !traversal.HasRope && spear.State != SpearState.Anchored,
                        "Magnetic follow-up left the player in the arrival hold.");
                    Pass(phase + $": actual target received {fixture.Target.MagneticDamage:F2} magnetic damage, no remaining tether.");
                }

                phase = "downward approach to buried damageable anchor";
                var downSettle = PlaceAndSettle(player, fixtureOrigin);
                while (downSettle.MoveNext()) yield return downSettle.Current;
                fixture.PlaceBuriedTargetBelow(player.CatchPoint);
                Require(spear.Throw(Vector2.down, true) && spear.LastThrowAssisted, "Buried-target assisted downward throw did not start.");
                double downDeadline = EditorApplication.timeSinceStartup + 1.2;
                while (spear.State == SpearState.Flying && EditorApplication.timeSinceStartup < downDeadline) yield return null;
                Require(spear.State == SpearState.Anchored && spear.IsDamageableAnchor && traversal.IsAutoApproaching &&
                    fixture.Target.ThrowHitCount > 0 &&
                    fixture.Target.LastAnchorContact.y - spear.AnchorPosition.y >= .9f,
                    "Downward throw did not physically hit the surface and attach to the real buried target point.");
                float buriedApproachStarted = Time.time;
                float initialBuriedStop = traversal.ActionStopDistance;
                var buriedAnchor = spear.AnchorPosition;
                while (traversal.IsAutoApproaching && Time.time - buriedApproachStarted < 1.95f)
                {
                    buriedAnchor = spear.AnchorPosition;
                    AssertNoPenetration(player);
                    yield return new WaitForFixedUpdate();
                }
                Require(traversal.IsActionReady && !traversal.HasRope &&
                    spear.State is SpearState.Returning or SpearState.Held,
                    "A reachable buried damageable anchor timed out instead of arriving safely outside its body.");
                var buriedRadial = (buriedAnchor - player.CorePosition).normalized;
                var buriedStrikeCenter = player.AttackCenterFor(buriedRadial);
                Require(Physics2D.OverlapCircleAll(buriedStrikeCenter, player.CombatSettings.MagneticRadius).Any(c =>
                        PrototypeComponentLookup.FindInterfaceInParents<IPrototypeDamageable>(c) == fixture.Target),
                    "Buried-anchor body-side arrival is outside the actual magnetic strike overlap.");
                Require(traversal.ActionStopDistance > initialBuriedStop + .1f,
                    "Buried-anchor check did not exercise collision-side stopping before the internal anchor point.");
                AssertNoPenetration(player);
                Pass($"Buried damageable anchor: real downward flight hit a 3.70m box, anchor is 0.95m below its top; safe stop={traversal.ActionStopDistance:F2}m (initial={initialBuriedStop:F2}m), actual magnetic OverlapCircle reaches its body, no penetration.");

                phase = "spear-width gap blocks body and cancels approach";
                fixture.PlaceTarget(fixtureOrigin + Vector2.up * 12f);
                var gapSettle = PlaceAndSettle(player, fixtureOrigin);
                while (gapSettle.MoveNext()) yield return gapSettle.Current;
                fixture.PlaceTarget(player.CatchPoint + Vector2.up * 10f);
                float gateBottom = fixture.AddBodyBlockingGap(player.CatchPoint);
                Require(spear.Throw(Vector2.up, true) && spear.LastThrowAssisted, "Gap test assisted throw did not start.");
                double gapDeadline = EditorApplication.timeSinceStartup + 1.2;
                while (spear.State == SpearState.Flying && EditorApplication.timeSinceStartup < gapDeadline) yield return null;
                Require(spear.State == SpearState.Anchored && traversal.IsAutoApproaching && fixture.Target.AnchoredCount > 0,
                    "Spear did not physically pass through its clear gap and anchor beyond it.");
                float gapApproachStarted = Time.time;
                float highestHead = player.GetComponent<CapsuleCollider2D>().bounds.max.y;
                while (traversal.IsAutoApproaching && Time.time - gapApproachStarted < 1.95f)
                {
                    AssertNoPenetration(player);
                    highestHead = Mathf.Max(highestHead, player.GetComponent<CapsuleCollider2D>().bounds.max.y);
                    yield return new WaitForFixedUpdate();
                }
                Require(!traversal.IsAutoApproaching && !traversal.HasRope && !traversal.IsActionReady &&
                    spear.State is SpearState.Returning or SpearState.Held,
                    "Body-blocked approach did not release/recall instead of reporting arrival.");
                // The rounded capsule nose may enter the opening up to its
                // radius; the full-width body must remain on the near side.
                Require(Time.time - gapApproachStarted <= 1.9f &&
                    highestHead <= gateBottom + player.GetComponent<CapsuleCollider2D>().size.x * .5f + .08f &&
                    player.CorePosition.y < gateBottom - .2f,
                    $"Body passed through the narrow gate or failed to cancel promptly: head={highestHead:F2}, underside={gateBottom:F2}.");
                AssertNoPenetration(player);
                Pass($"Spear passed a {fixture.GapWidth:F2}m gap, but the {player.GetComponent<CapsuleCollider2D>().size.x:F2}m capsule stopped below it; approach canceled in {Time.time - gapApproachStarted:F2}s, no penetration or false arrival.");
            }
            snapshot.AssertMapUnchanged();
        }

        private sealed class EdgeFixture : IDisposable
        {
            private readonly MagneticSpearPlayer player;
            private readonly GameObject root;
            private readonly BoxCollider2D floor, buriedBody;
            private readonly CircleCollider2D surfaceBody;
            public FoundryActionAssistTestTarget Target { get; }
            public float GapWidth { get; private set; }

            public EdgeFixture(MagneticSpearPlayer player, Vector2 origin)
            {
                this.player = player;
                Require(Physics2D.OverlapBoxAll(origin + Vector2.up * 8f, new Vector2(34f, 20f), 0f).Length == 0,
                    "Temporary edge-test region is not empty; refusing to interfere with authored geometry.");
                root = new GameObject("TEMP - action assist physics checks") { hideFlags = HideFlags.DontSave };
                floor = Box("Temporary floor", origin + Vector2.down * .5f, new Vector2(32f, 1f));
                floor.gameObject.AddComponent<GroundSurface2D>();
                var targetObject = new GameObject("Temporary stationary damageable magnetic target") { hideFlags = HideFlags.DontSave };
                targetObject.transform.SetParent(root.transform);
                targetObject.transform.position = origin + Vector2.up * 12f;
                surfaceBody = targetObject.AddComponent<CircleCollider2D>(); surfaceBody.radius = .5f;
                buriedBody = targetObject.AddComponent<BoxCollider2D>(); buriedBody.size = new Vector2(4f, 3.7f); buriedBody.enabled = false;
                Target = targetObject.AddComponent<FoundryActionAssistTestTarget>();
                Physics2D.SyncTransforms();
            }

            public void PlaceTarget(Vector2 position)
            {
                Target.transform.position = position;
                Target.AnchoredCount = Target.ThrowHitCount = Target.MagneticHitCount = 0;
                Target.MagneticDamage = 0f;
                Target.UseInternalAnchor = false;
                floor.enabled = surfaceBody.enabled = true; buriedBody.enabled = false;
                Physics2D.SyncTransforms();
            }

            public void PlaceBuriedTargetBelow(Vector2 hand)
            {
                PlaceTarget(hand + Vector2.down * 10f);
                // Remove only the fixture's launch floor. Falling/flight remain
                // production physics; no teleport or synthetic anchor is supplied.
                floor.enabled = surfaceBody.enabled = false; buriedBody.enabled = true;
                Target.UseInternalAnchor = true;
                Target.InternalAnchorOffset = Vector2.up * (.5f * buriedBody.size.y - .95f);
                Physics2D.SyncTransforms();
            }

            public float AddBodyBlockingGap(Vector2 hand)
            {
                float spearDiameter = player.CombatSettings.AnchorAssistRadius * 2f;
                float bodyWidth = player.GetComponent<CapsuleCollider2D>().bounds.size.x;
                Require(bodyWidth > spearDiameter + .08f, "Current capsule and spear widths cannot form the required test gap.");
                GapWidth = (spearDiameter + bodyWidth) * .5f;
                var center = hand + Vector2.up * 4.5f;
                Box("Gap left solid", center + Vector2.left * (2.5f + GapWidth * .5f), new Vector2(5f, .6f));
                Box("Gap right solid", center + Vector2.right * (2.5f + GapWidth * .5f), new Vector2(5f, .6f));
                Physics2D.SyncTransforms();
                return center.y - .3f;
            }

            private BoxCollider2D Box(string name, Vector2 position, Vector2 size)
            {
                var gameObject = new GameObject(name) { hideFlags = HideFlags.DontSave };
                gameObject.transform.SetParent(root.transform); gameObject.transform.position = position;
                var collider = gameObject.AddComponent<BoxCollider2D>(); collider.size = size;
                return collider;
            }

            public void Dispose()
            {
                // Release while its target still exists; then remove only this
                // newly created runtime subtree. Snapshot restores the live player.
                if (player && player.Spear) player.Spear.ForceHeld();
                if (root) Object.DestroyImmediate(root);
                Physics2D.SyncTransforms();
            }
        }

        private static IEnumerator PlaceAndSettle(MagneticSpearPlayer player, Vector2 position)
        {
            player.DebugSetPull(false); player.RecoverAt(position); player.DebugSetMove(Vector2.zero, true);
            Physics2D.SyncTransforms(); PrototypeCamera2D.Instance?.SnapToPlayer();
            yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate();
            double deadline = EditorApplication.timeSinceStartup + .5;
            while (!player.IsGrounded && EditorApplication.timeSinceStartup < deadline) yield return new WaitForFixedUpdate();
            Require(player.IsGrounded && player.Spear.State == SpearState.Held, "Authored landing did not settle with a held spear.");
        }

        private static Vector2 SelectClearAim(MagneticSpearPlayer player, FoundryRouteSection room, out Vector2 selected) =>
            SelectClearAim(player, room, out selected, out _);

        private static Vector2 SelectClearAim(MagneticSpearPlayer player, FoundryRouteSection room,
            out Vector2 selected, out Vector2 corrected)
        {
            var origin = player.CatchPoint;
            foreach (var anchor in room.anchors.Where(p => p.y > origin.y + 5f &&
                Vector2.Distance(origin, p) <= player.CombatSettings.MaximumRange)
                .OrderBy(p => Mathf.Abs(p.x - origin.x)))
            {
                var requested = (anchor - origin).normalized;
                // A small imprecision exercises production direction selection.
                requested = new Vector2(requested.x * .99756f - requested.y * .06976f,
                    requested.x * .06976f + requested.y * .99756f);
                if (!player.Spear.TryGetActionAim(requested, out corrected, out selected) || selected.y < origin.y + 5f) continue;
                if (!ClearBodyPath(player, selected)) continue;
                Require(Vector2.Distance(origin, selected) <= player.CombatSettings.MaximumRange + .001f,
                    "Selector returned a point outside the unchanged spear range.");
                AssertFirstFlightHit(player, corrected, selected);
                return requested;
            }
            selected = corrected = Vector2.zero;
            throw new InvalidOperationException("No clear overhead assisted candidate in room " + room.roomNumber);
        }

        private static void AssertFirstFlightHit(MagneticSpearPlayer player, Vector2 direction, Vector2 selected)
        {
            foreach (var hit in Physics2D.CircleCastAll(player.CatchPoint, player.CombatSettings.AnchorAssistRadius,
                         direction, player.CombatSettings.MaximumRange).OrderBy(h => h.distance))
            {
                if (!hit.collider || hit.collider.transform.IsChildOf(player.transform)) continue;
                var target = PrototypeComponentLookup.FindInterfaceInParents<IPrototypeMagneticTarget>(hit.collider);
                if (hit.collider.isTrigger && target == null) continue;
                Require(target != null && target.CanAnchor(direction, hit.point) && Vector2.Distance(hit.point, selected) < .15f,
                    "Selected anchor is not the first valid collision along the actual spear-width flight.");
                return;
            }
            throw new InvalidOperationException("Selected aim ray has no physical first collision.");
        }

        private static bool ClearBodyPath(MagneticSpearPlayer player, Vector2 point)
        {
            var offset = point - player.CorePosition;
            float travel = offset.magnitude - MagneticActionAssistProfile.Current.ArrivalDistance;
            var capsule = player.GetComponent<CapsuleCollider2D>();
            var hits = new RaycastHit2D[32];
            var filter = new ContactFilter2D { useTriggers = false };
            filter.SetLayerMask(Physics2D.GetLayerCollisionMask(player.gameObject.layer));
            int count = capsule.Cast(offset.normalized, filter, hits, Mathf.Max(0f, travel));
            for (int i = 0; i < count; i++)
                if (hits[i].collider && !hits[i].collider.isTrigger && hits[i].collider.attachedRigidbody != capsule.attachedRigidbody &&
                    Vector2.Dot(hits[i].normal, offset.normalized) < -.05f && hits[i].distance < travel - .05f) return false;
            return travel > 3f;
        }

        private static void AssertNoPenetration(MagneticSpearPlayer player)
        {
            var capsule = player.GetComponent<CapsuleCollider2D>();
            foreach (var collider in Physics2D.OverlapBoxAll(capsule.bounds.center, capsule.bounds.size, 0f))
            {
                if (!collider || collider.isTrigger || collider.attachedRigidbody == capsule.attachedRigidbody ||
                    Physics2D.GetIgnoreLayerCollision(player.gameObject.layer, collider.gameObject.layer)) continue;
                var distance = capsule.Distance(collider);
                Require(!distance.isValid || !distance.isOverlapped || distance.distance >= -.08f,
                    $"Player capsule penetrated {collider.name} by {-distance.distance:F3}m.");
            }
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        private static void Pass(string message) { completed++; Results.Add("PASS: " + message); WriteReport(); }
        private static void Fail(string message) { Failures.Add(message); Results.Add("FAIL: " + message); }
        private static void WriteReport()
        {
            var lines = new List<string> { "FOUNDRY ACTION ASSIST CHECKS: " + phase,
                "Completed checks=" + completed + "; failures=" + Failures.Count,
                "Actual Throw(dir,true), collisions and body physics; no Q or synthetic anchor/arrival state. Runtime restored in finally; no scene/asset/map writes." };
            lines.AddRange(Results); File.WriteAllLines(Report, lines);
        }
        private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(target);
        private static void Set(object target, string field, object value) => target.GetType().GetField(field,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(target, value);
        private static void Call(object target, string method, params object[] args) => target.GetType().GetMethod(method,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Invoke(target, args);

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
            public void Restore() { foreach (var entry in values) entry.Key.SetValue(target, entry.Value); }
        }

        private sealed class Snapshot
        {
            private readonly FoundryStageController stage;
            private readonly FoundryCampaignRoute route;
            private readonly MagneticGameManager manager;
            private readonly MagneticSpearPlayer player;
            private readonly Rigidbody2D body;
            private readonly PrototypeCamera2D camera;
            private readonly Values[] values;
            private readonly FoundryStageMarker[] markers;
            private readonly bool[] activated, markerActive;
            private readonly Color[] lamps;
            private readonly Collider2D[] triggers;
            private readonly bool[] enabled;
            private readonly Vector2[][] landings;
            private readonly string[] hints;
            private readonly Vector3 position, cameraPosition, spearPosition;
            private readonly Quaternion rotation, cameraRotation, spearRotation;
            private readonly Vector2 bodyPosition, velocity;
            private readonly float bodyRotation, angularVelocity, gravity, timeScale, cameraSize;
            private readonly RigidbodyConstraints2D constraints;
            private readonly Transform spearParent;

            public Snapshot(FoundryStageController stage, FoundryCampaignRoute route)
            {
                this.stage = stage; this.route = route; manager = MagneticGameManager.Instance; player = manager.Player;
                body = player.GetComponent<Rigidbody2D>(); camera = stage.stageCamera.GetComponent<PrototypeCamera2D>();
                var targets = new List<object> { player, player.Traversal, player.Spear, manager, stage };
                if (camera) targets.Add(camera);
                values = targets.Select(t => new Values(t)).ToArray();
                markers = stage.GetComponentsInChildren<FoundryStageMarker>(true);
                activated = markers.Select(m => Get<bool>(m, "activated")).ToArray();
                markerActive = markers.Select(m => m.gameObject.activeSelf).ToArray();
                lamps = markers.Select(m => m.lamp ? m.lamp.color : Color.clear).ToArray();
                triggers = markers.SelectMany(m => m.GetComponentsInChildren<Collider2D>(true)).Distinct().ToArray();
                enabled = triggers.Select(c => c.enabled).ToArray();
                Require(triggers.All(c => c.isTrigger), "Unsafe marker subtree contains a physical collider.");
                landings = route.sections.Select(s => s.safeLandings.ToArray()).ToArray();
                hints = Get<HashSet<string>>(stage, "shownRouteHints").ToArray();
                position = player.transform.position; rotation = player.transform.rotation;
                bodyPosition = body.position; bodyRotation = body.rotation; velocity = body.linearVelocity;
                angularVelocity = body.angularVelocity; gravity = body.gravityScale; constraints = body.constraints; timeScale = Time.timeScale;
                cameraPosition = stage.stageCamera.transform.position; cameraRotation = stage.stageCamera.transform.rotation;
                cameraSize = stage.stageCamera.orthographicSize;
                spearParent = player.Spear.transform.parent; spearPosition = player.Spear.transform.position; spearRotation = player.Spear.transform.rotation;
            }

            public void IsolateMarkers() { foreach (var trigger in triggers) trigger.enabled = false; }
            public void AssertMapUnchanged()
            {
                Require(route.sections.Sum(s => s.safeLandings.Length) == 77 &&
                    route.sections.Select((s, i) => s.safeLandings.SequenceEqual(landings[i])).All(v => v), "The 77 authored safe landings changed.");
                Require(markers.Count(m => !m.exit && m.gameObject.activeInHierarchy) == 22 &&
                    markers.Select((m, i) => m.gameObject.activeSelf == markerActive[i]).All(v => v), "The 22-save layout changed.");
                Require(!stage.IsCleared && !manager.Completed, "Test unexpectedly completed the stage.");
            }
            public void Restore()
            {
                foreach (string name in new[] { "respawnRoutine", "hitStopRoutine", "inputEnableRoutine" })
                {
                    var coroutine = Get<Coroutine>(manager, name);
                    if (coroutine != null) manager.StopCoroutine(coroutine);
                    Set(manager, name, null);
                }
                if (camera)
                {
                    var shake = Get<Coroutine>(camera, "shakeRoutine");
                    if (shake != null) camera.StopCoroutine(shake);
                    Set(camera, "shakeRoutine", null);
                }
                Time.timeScale = 1f; player.DebugSetPull(false); player.RecoverAt(position);
                player.transform.SetPositionAndRotation(position, rotation);
                body.position = bodyPosition; body.rotation = bodyRotation; body.linearVelocity = velocity;
                body.angularVelocity = angularVelocity; body.gravityScale = gravity; body.constraints = constraints;
                foreach (var value in values) value.Restore();
                player.Spear.transform.SetParent(spearParent, true);
                player.Spear.transform.SetPositionAndRotation(spearPosition, spearRotation);
                var shown = Get<HashSet<string>>(stage, "shownRouteHints"); shown.Clear();
                foreach (string hint in hints) shown.Add(hint);
                for (int i = 0; i < markers.Length; i++)
                {
                    if (!markers[i]) continue;
                    Set(markers[i], "activated", activated[i]);
                    if (markers[i].lamp) markers[i].lamp.color = lamps[i];
                }
                for (int i = 0; i < triggers.Length; i++) if (triggers[i]) triggers[i].enabled = enabled[i];
                stage.stageCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
                stage.stageCamera.orthographicSize = cameraSize;
                stage.GetComponentInChildren<FoundryBackdropLayers>()?.RefreshPositions();
                Time.timeScale = timeScale; Physics2D.SyncTransforms();
            }
        }
    }

    // Editor-only, stationary test double: it has no AI, damage side effects or
    // synthetic spear state. The production weapon discovers these interfaces
    // through the collider exactly as it discovers a magnetic enemy.
    public sealed class FoundryActionAssistTestTarget : MonoBehaviour, IPrototypeDamageable, IPrototypeMagneticTarget
    {
        public int AnchoredCount, ThrowHitCount, MagneticHitCount;
        public float MagneticDamage;
        public bool UseInternalAnchor;
        public Vector2 InternalAnchorOffset, LastAnchorContact;
        public bool IsAlive => true;
        public Transform AnchorTransform => transform;
        public bool CanAnchor(Vector2 travelDirection, Vector2 hitPoint) => true;
        public Vector2 GetAnchorPosition(Vector2 originalHitPoint)
        {
            LastAnchorContact = originalHitPoint;
            return UseInternalAnchor ? (Vector2)transform.position + InternalAnchorOffset : originalHitPoint;
        }
        public void OnSpearAnchored(MagneticSpearWeapon spear) => AnchoredCount++;
        public void OnSpearReleased(MagneticSpearWeapon spear) { }
        public bool ApplyDamage(float amount, DamageKind kind, Vector2 hitPoint, Vector2 direction)
        {
            if (kind == DamageKind.SpearThrow) ThrowHitCount++;
            if (kind == DamageKind.MagneticStrike) { MagneticHitCount++; MagneticDamage += amount; }
            return true;
        }
    }
}
