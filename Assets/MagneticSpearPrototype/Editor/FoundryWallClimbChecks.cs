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
    // Placement and input are supplied; wall detection, movement, jumps, dash,
    // spear flight and pose selection all run through the live production loop.
    public static class FoundryWallClimbChecks
    {
        private const string Report = "output/IronFoundry/wall-climb-checks.txt";
        private static readonly List<string> Results = new(), Failures = new();
        private static bool running;
        private static string phase = "not run";
        private static int completed;
        private static double startedAt, finishedAt;

        [CliCommand("foundry_wall_climb_check_status", "Read wall-climb physics check readiness and results without changing runtime state.")]
        public static object Status()
        {
            var reasons = Readiness();
            return new { ready = !running && reasons.Count == 0, running, phase, completed,
                failed = Failures.Count, failures = Failures.ToArray(), reasons,
                seconds = startedAt > 0 ? (running ? EditorApplication.timeSinceStartup : finishedAt) - startedAt : 0,
                report = Report };
        }

        [MenuItem("Tools/Iron Foundry/Run Wall Climb Physics Checks")]
        public static void RunFromMenu() => Run();

        [CliCommand("foundry_wall_climb_checks", "Run bounded real-physics wall climb, slide, wall jump, blockers, dash, reset, rope priority and live pose checks, restoring the session in finally.")]
        public static object Run()
        {
            if (running) return new { started = false, running, report = Report };
            var reasons = Readiness();
            if (reasons.Count > 0) throw new InvalidOperationException(string.Join("; ", reasons));
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var snapshot = new Snapshot(stage);
            Results.Clear(); Failures.Clear(); completed = 0;
            startedAt = EditorApplication.timeSinceStartup; finishedAt = 0; phase = "starting"; running = true;
            Directory.CreateDirectory("output/IronFoundry"); WriteReport();
            try { stage.StartCoroutine(Check(stage, snapshot)); }
            catch { running = false; snapshot.Restore(); throw; }
            return new { started = true, report = Report };
        }

        private static List<string> Readiness()
        {
            var reasons = new List<string>();
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var manager = MagneticGameManager.Instance;
            var player = manager ? manager.Player : null;
            if (!EditorApplication.isPlaying || EditorApplication.isPaused || Time.timeScale <= 0f)
                reasons.Add("Use live, editor-unpaused Play mode.");
            if (!stage || !stage.isActiveAndEnabled || !stage.stageCamera)
                reasons.Add("Active Foundry stage and camera required.");
            if (!player || !player.Spear || !player.Traversal)
                reasons.Add("Initialized player, spear and traversal required.");
            if (!running)
            {
                if (stage && (stage.IsPaused || stage.IsCleared)) reasons.Add("Use an unpaused, uncleared session.");
                if (manager && (manager.IsRespawning || manager.TitleScreenActive || manager.Completed ||
                    Get<Coroutine>(manager, "hitStopRoutine") != null || Get<Coroutine>(manager, "inputEnableRoutine") != null))
                    reasons.Add("Wait for recovery, hit-stop and input transitions to finish.");
                if (player && (player.Spear.State != SpearState.Held || !player.IsGrounded || player.Health != player.MaxHealth ||
                    !Get<bool>(player, "inputEnabled") || player.HasBufferedThrow || !player.GetComponent<Rigidbody2D>().simulated))
                    reasons.Add("Use an idle, grounded, full-health player holding the spear, with live physics and input.");
                if (stage && stage.stageCamera && stage.stageCamera.GetComponent<PrototypeCamera2D>() is { } camera &&
                    Get<Coroutine>(camera, "shakeRoutine") != null) reasons.Add("Wait for camera shake to finish.");
            }
            return reasons;
        }

        private static IEnumerator Check(FoundryStageController stage, Snapshot snapshot)
        {
            bool finished = false;
            var sequence = new Stack<IEnumerator>();
            sequence.Push(Sequence(stage, snapshot));
            try
            {
                // Flatten child enumerators so exceptions in every helper still
                // pass through this restoration/reporting boundary.
                while (sequence.Count > 0)
                {
                    object current = null;
                    bool failed = false;
                    try
                    {
                        Require(EditorApplication.timeSinceStartup - startedAt < 25, "25-second check budget exceeded in " + phase);
                        var step = sequence.Peek();
                        if (!step.MoveNext()) { (sequence.Pop() as IDisposable)?.Dispose(); continue; }
                        current = step.Current;
                        if (current is IEnumerator child) { sequence.Push(child); continue; }
                    }
                    catch (Exception error) { Fail(error.GetType().Name + ": " + error.Message); failed = true; }
                    if (failed) break;
                    yield return current;
                }
                finished = sequence.Count == 0 && Failures.Count == 0;
            }
            finally
            {
                while (sequence.Count > 0) (sequence.Pop() as IDisposable)?.Dispose();
                try { snapshot.Restore(); }
                catch (Exception error) { Fail("Runtime restoration failed: " + error.Message); finished = false; }
                running = false; finishedAt = EditorApplication.timeSinceStartup;
                if (!finished && Failures.Count == 0) Fail("Interrupted before completion.");
                phase = finished && Failures.Count == 0 ? "all pass" : "failed or interrupted";
                Results.Add(phase == "all pass"
                    ? "ALL PASS: temporary real-physics fixtures; both wall sides, sustained ascent, vertical grip, hold/descent/slide, wall kick, wall eligibility, blockers, dash/reset, physical rope handoff and live poses. This is not a full campaign clear or an exhaustive moving-wall test."
                    : "FINISHED WITH FAILURES: " + Failures.Count);
                WriteReport(); Debug.Log("[FOUNDRY WALL CLIMB CHECKS] " + phase + "; " + Report);
            }
        }

        private static IEnumerator Sequence(FoundryStageController stage, Snapshot snapshot)
        {
            var player = MagneticGameManager.Instance.Player;
            var body = player.GetComponent<Rigidbody2D>();
            var capsule = player.GetComponent<CapsuleCollider2D>();
            var traversal = player.Traversal;
            var origin = new Vector2((stage.horizontalLimits.x + stage.horizontalLimits.y) * .5f,
                Mathf.Max(1000f, stage.cameraMaximum.y + 100f));
            Require(stage.horizontalLimits.y - stage.horizontalLimits.x > 40f, "Insufficient safe horizontal space for temporary fixtures.");
            snapshot.Fixtures = new Fixtures(player, origin);
            var fixture = snapshot.Fixtures;
            Require(traversal.WallClimbSpeed > .1f, "A positive climb speed must be configured.");
            Results.Add($"Live fixed step={Time.fixedDeltaTime:F3}s; climb speed={traversal.WallClimbSpeed:F2}m/s; capsule={capsule.size}.");

            foreach (int side in new[] { 1, -1 })
            {
                phase = (side > 0 ? "right" : "left") + " wall ascent and controls";
                yield return Catch(player, fixture, side);
                player.DebugSetMove(new Vector2(side, 1f), true);
                yield return Ticks(3);
                float startY = body.position.y;
                for (int i = 0; i < 18; i++)
                {
                    yield return new WaitForFixedUpdate();
                    Require(traversal.IsWallClinging && traversal.IsWallClimbing && traversal.WallSide == side &&
                        body.linearVelocity.y > .1f, "Ascent lost grip after a positive-velocity physics tick. " + State(player));
                    AssertNoPenetration(player);
                }
                Require(body.position.y > startY + .35f, "Wall ascent did not move the actual body upward.");
                yield return null; yield return null;
                Require(player.CurrentVisualPose.ToString() == "WallClimb", "Actual upward wall movement did not select WallClimb pose.");
                Pass($"{phase}: sustained {body.position.y - startY:F2}m ascent over 18 fixed ticks, positive velocity throughout, correct side and live WallClimb pose.");

                phase = (side > 0 ? "right" : "left") + " wall W/S-only retained grip";
                player.DebugSetMove(Vector2.up, true); startY = body.position.y;
                yield return Ticks(9);
                Require(traversal.IsWallClimbing && traversal.IsWallClinging && body.position.y > startY + .2f,
                    "W-only did not retain an already caught wall. " + State(player));
                player.DebugSetMove(Vector2.down, true); yield return Ticks(14); startY = body.position.y;
                yield return Ticks(9);
                Require(traversal.IsWallClimbing && traversal.IsWallClinging && body.position.y < startY - .2f && body.linearVelocity.y < -.1f,
                    "S-only did not descend with retained grip. " + State(player));
                AssertNoPenetration(player); Pass(phase + ": W-only ascends and S-only descends after catch.");

                phase = (side > 0 ? "right" : "left") + " wall stationary hold and release";
                player.DebugSetMove(new Vector2(side, 0f), true); yield return Ticks(3);
                startY = body.position.y; yield return Ticks(8); yield return null; yield return null;
                Require(traversal.IsWallClinging && !traversal.IsWallClimbing && Mathf.Abs(body.linearVelocity.y) < .08f &&
                    Mathf.Abs(body.position.y - startY) < .08f && player.CurrentVisualPose.ToString() == "WallHold",
                    "Toward-wall input without vertical input did not stop into WallHold. " + State(player));
                player.DebugSetMove(Vector2.zero, true); startY = body.position.y; yield return Ticks(9); yield return null; yield return null;
                Require(!traversal.IsWallClinging && !traversal.IsWallClimbing && traversal.IsWallSliding &&
                    body.position.y < startY - .05f && body.linearVelocity.y < -.1f && player.CurrentVisualPose.ToString() == "WallSlide",
                    "Releasing movement did not resume the existing wall slide. " + State(player));
                Pass(phase + ": held neutral vertical input stops with WallHold; all input released falls with WallSlide.");

                phase = (side > 0 ? "right" : "left") + " wall kick";
                yield return Catch(player, fixture, side);
                player.DebugSetMove(new Vector2(side, 1f), true); yield return Ticks(3);
                player.DebugQueueJump(); yield return Ticks(2);
                Require(body.linearVelocity.x * side < -1f && body.linearVelocity.y > .1f &&
                    !traversal.IsWallClinging && !traversal.IsWallClimbing, "Space did not detach upward and away from the climbing wall. " + State(player));
                yield return Ticks(4);
                Require(!traversal.IsWallClinging && body.linearVelocity.x * side < -1f,
                    "Held direction recaught the wall during the wall-kick control lock.");
                Pass(phase + ": real jump launches upward/away and does not immediately reattach.");
            }

            phase = "vertical input cannot create an uncaught grip";
            Place(player, fixture.WallPosition(1)); player.DebugSetMove(Vector2.up, true);
            yield return Ticks(11);
            Require(!traversal.IsWallClinging && !traversal.IsWallClimbing && body.linearVelocity.y < -.1f,
                "W alone created a new wall grip before a toward-wall catch.");
            Pass("Fresh W-only input beside a wall does not manufacture a grip.");

            phase = "open air and trigger-only wall eligibility";
            Place(player, origin); player.DebugSetMove(new Vector2(1, 1), true); yield return Ticks(9);
            Require(!traversal.IsWallClinging && !traversal.IsWallClimbing && !traversal.IsWallSliding && traversal.WallSide == 0,
                "Open air produced a wall state.");
            fixture.Right.isTrigger = true;
            Place(player, fixture.WallPosition(1)); player.DebugSetMove(new Vector2(1, 1), true); yield return Ticks(10);
            Require(!traversal.IsWallClinging && !traversal.IsWallClimbing && traversal.WallSide == 0,
                "A trigger-only GroundSurface produced a climbable wall.");
            fixture.Right.isTrigger = false;
            Object.DestroyImmediate(fixture.Right.GetComponent<GroundSurface2D>());
            Place(player, fixture.WallPosition(1)); player.DebugSetMove(new Vector2(1, 1), true); yield return Ticks(10);
            Require(!traversal.IsWallClinging && !traversal.IsWallClimbing && traversal.WallSide == 0,
                "An arbitrary solid collider without GroundSurface incorrectly allowed wall climbing.");
            fixture.Right.gameObject.AddComponent<GroundSurface2D>();
            Pass("Open air, a GroundSurface trigger and an unmarked solid collider never start wall climbing.");

            phase = "start climbing from a grounded wall contact";
            fixture.Shelf.enabled = true; Physics2D.SyncTransforms();
            var groundedStart = fixture.WallPosition(1); groundedStart.y = fixture.Shelf.bounds.max.y + .01f;
            Place(player, groundedStart); player.DebugSetMove(new Vector2(1, 1), true);
            yield return Ticks(24);
            Require(traversal.IsWallClinging && traversal.IsWallClimbing && !player.IsGrounded &&
                body.position.y > groundedStart.y + .4f, "Toward-wall plus up did not begin ascending from the floor. " + State(player));
            AssertNoPenetration(player); fixture.Shelf.enabled = false;
            Pass("Toward-wall plus up starts a real climb from the fixture floor without requiring an initial jump.");

            phase = "ceiling-only contact is not a wall";
            fixture.Ceiling.enabled = true;
            Place(player, origin + new Vector2(0f, fixture.Ceiling.bounds.min.y - origin.y - capsule.size.y - .01f));
            player.DebugSetMove(new Vector2(1, 1), true); body.linearVelocity = Vector2.up * 4f;
            yield return Ticks(5);
            Require(!traversal.IsWallClinging && !traversal.IsWallClimbing && traversal.WallSide == 0,
                "A ceiling surface normal incorrectly created a wall grip.");
            AssertNoPenetration(player); Pass("A real upward ceiling collision does not classify as a wall.");
            fixture.Ceiling.enabled = false;

            phase = "thin overhead blocker and downward shelf";
            yield return Catch(player, fixture, 1);
            fixture.Ceiling.enabled = true; player.DebugSetMove(new Vector2(1, 1), true);
            for (int i = 0; i < 35; i++)
            {
                yield return new WaitForFixedUpdate(); AssertNoPenetration(player);
                Require(capsule.bounds.max.y <= fixture.Ceiling.bounds.min.y + .06f,
                    "Ascending capsule tunneled through the thin ceiling.");
            }
            Require(traversal.IsWallClinging && !traversal.IsWallClimbing && Mathf.Abs(body.linearVelocity.y) < .08f,
                "Blocked climbing should retain stationary grip without a false moving state. " + State(player));
            fixture.Shelf.enabled = true; player.DebugSetMove(Vector2.down, true);
            for (int i = 0; i < 28; i++)
            {
                yield return new WaitForFixedUpdate(); AssertNoPenetration(player);
                Require(capsule.bounds.min.y >= fixture.Shelf.bounds.max.y - .06f,
                    "Descending capsule tunneled through the thin shelf.");
            }
            Require(capsule.bounds.min.y < fixture.Shelf.bounds.max.y + .15f && Mathf.Abs(body.linearVelocity.y) < .1f,
                "Downward blocker check did not actually reach and stop on the shelf.");
            Pass("Ascent stops at a 0.12m ceiling and descent stops at a 0.12m shelf; actual capsule never crosses or penetrates either.");
            fixture.Ceiling.enabled = fixture.Shelf.enabled = false;

            phase = "dash and reset clear climb state";
            yield return Catch(player, fixture, 1);
            player.DebugSetMove(new Vector2(1, 1), true); yield return Ticks(3);
            player.DebugSetMove(Vector2.left, true); player.DebugStartDash(); yield return Ticks(2);
            Require(body.linearVelocity.x < -1f && !traversal.IsWallClinging && !traversal.IsWallClimbing,
                "Dash did not detach from climbing or retained a stale climb flag. " + State(player));
            yield return Catch(player, fixture, 1);
            player.DebugSetMove(new Vector2(1, 1), true); yield return Ticks(3);
            traversal.ResetState();
            Require(!traversal.IsWallClinging && !traversal.IsWallClimbing && !traversal.IsWallSliding && traversal.WallSide == 0,
                "ResetState retained wall state.");
            yield return Catch(player, fixture, 1);
            player.DebugSetMove(new Vector2(1, 1), true); yield return Ticks(3);
            player.SetInputEnabled(false);
            Require(!traversal.IsWallClinging && !traversal.IsWallClimbing && !traversal.IsWallSliding,
                "Disabling player input retained an active wall mode.");
            Place(player, origin); yield return Ticks(2);
            Require(!traversal.IsWallClinging && !traversal.IsWallClimbing, "Recovery into air retained a climb state.");
            Pass("Production dash detaches; ResetState, input disabling and recovery clear wall modes.");

            phase = "physical rope handoff takes priority over climbing";
            yield return Catch(player, fixture, 1);
            player.DebugSetMove(new Vector2(1, 1), true); yield return Ticks(3);
            // Supply the outward aim input before launch so the hand starts on
            // the free side of the capsule, independently of the editor mouse.
            Set(player, "aimDirection", new Vector2(-1f, 1f).normalized);
            fixture.Anchor.transform.position = player.CatchPoint + new Vector2(-5f, 5f);
            Physics2D.SyncTransforms();
            Require(player.Spear.DebugThrowAt(fixture.Anchor.transform.position), "Actual throw from climbing did not start.");
            double deadline = EditorApplication.timeSinceStartup + 1.5;
            while (player.Spear.State != SpearState.Anchored && EditorApplication.timeSinceStartup < deadline)
                yield return new WaitForFixedUpdate();
            Require(player.Spear.State == SpearState.Anchored && traversal.HasRope, "Spear flight did not physically anchor during wall handoff.");
            player.DebugSetPull(true); yield return Ticks(3);
            Require(traversal.HasRope && !traversal.IsWallClinging && !traversal.IsWallClimbing && !traversal.IsWallSliding &&
                player.IsPulling, "Live tether/pull failed to take priority over climbing. " + State(player));
            Pass("A real throw from climbing hits a magnetic fixture; tether/pull owns movement and clears every wall mode.");
            snapshot.AssertPreserved();
        }

        private static IEnumerator Catch(MagneticSpearPlayer player, Fixtures fixture, int side)
        {
            Place(player, fixture.WallPosition(side)); player.DebugSetMove(new Vector2(side, 0), true);
            yield return Ticks(11);
            Require(player.Traversal.IsWallClinging && !player.Traversal.IsWallClimbing && player.Traversal.WallSide == side,
                "Toward-wall input did not catch the physical fixture. " + State(player));
        }

        private static void Place(MagneticSpearPlayer player, Vector2 position)
        {
            player.DebugSetPull(false); player.RecoverAt(position); player.DebugSetMove(Vector2.zero, true);
            player.GetComponent<Rigidbody2D>().constraints = RigidbodyConstraints2D.FreezeRotation;
            Physics2D.SyncTransforms();
        }

        private static IEnumerator Ticks(int count)
        {
            for (int i = 0; i < count; i++) yield return new WaitForFixedUpdate();
        }

        private static string State(MagneticSpearPlayer player) =>
            $"position={player.transform.position}, v={player.Velocity}, grounded={player.IsGrounded}, cling={player.Traversal.IsWallClinging}, climb={player.Traversal.IsWallClimbing}, slide={player.Traversal.IsWallSliding}, side={player.Traversal.WallSide}.";

        private static void AssertNoPenetration(MagneticSpearPlayer player)
        {
            var capsule = player.GetComponent<CapsuleCollider2D>();
            foreach (var collider in Physics2D.OverlapBoxAll(capsule.bounds.center, capsule.bounds.size, 0f))
            {
                if (!collider || collider.isTrigger || collider.attachedRigidbody == capsule.attachedRigidbody ||
                    Physics2D.GetIgnoreLayerCollision(player.gameObject.layer, collider.gameObject.layer)) continue;
                var distance = capsule.Distance(collider);
                Require(!distance.isValid || !distance.isOverlapped || distance.distance >= -.06f,
                    $"Player capsule penetrated {collider.name} by {-distance.distance:F3}m.");
            }
        }

        private sealed class Fixtures : IDisposable
        {
            private readonly MagneticSpearPlayer player;
            private readonly GameObject root;
            private readonly Vector2 origin;
            public BoxCollider2D Right { get; }
            public BoxCollider2D Ceiling { get; }
            public BoxCollider2D Shelf { get; }
            public BoxCollider2D Anchor { get; }

            public Fixtures(MagneticSpearPlayer player, Vector2 origin)
            {
                this.player = player; this.origin = origin;
                Require(Physics2D.OverlapBoxAll(origin + Vector2.up * 15f, new Vector2(36f, 80f), 0f).Length == 0,
                    "Temporary test region is occupied; refusing to interfere with authored geometry.");
                root = new GameObject("TEMP - wall climb physics checks") { hideFlags = HideFlags.DontSave };
                Right = Box("Right steel wall", origin + new Vector2(4, 15), new Vector2(1, 60));
                Box("Left steel wall", origin + new Vector2(-4, 15), new Vector2(1, 60));
                Ceiling = Box("Thin ceiling", origin + new Vector2(0, 3), new Vector2(7, .12f));
                Shelf = Box("Thin shelf", origin + new Vector2(2, -1), new Vector2(3, .12f));
                Ceiling.enabled = Shelf.enabled = false;
                Anchor = Box("Magnetic handoff anchor", origin + new Vector2(0, 20), Vector2.one);
                Anchor.isTrigger = true; Anchor.gameObject.AddComponent<MagneticSurface2D>();
                Physics2D.SyncTransforms();
            }

            public Vector2 WallPosition(int side) => origin + new Vector2(side *
                (3.5f - player.GetComponent<CapsuleCollider2D>().bounds.extents.x - .025f), 0);

            private BoxCollider2D Box(string name, Vector2 position, Vector2 size)
            {
                var obj = new GameObject(name) { hideFlags = HideFlags.DontSave };
                obj.transform.SetParent(root.transform); obj.transform.position = position;
                var collider = obj.AddComponent<BoxCollider2D>(); collider.size = size;
                obj.AddComponent<GroundSurface2D>();
                return collider;
            }

            public void Dispose()
            {
                if (player && player.Spear) player.Spear.ForceHeld();
                if (root) Object.DestroyImmediate(root);
                Physics2D.SyncTransforms();
            }
        }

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

        private sealed class Snapshot
        {
            private readonly FoundryStageController stage;
            private readonly FoundryCampaignRoute route;
            private readonly MagneticGameManager manager;
            private readonly MagneticSpearPlayer player;
            private readonly Rigidbody2D body;
            private readonly PrototypeCamera2D camera;
            private readonly Values[] values;
            private readonly Vector3 position, cameraPosition, spearPosition;
            private readonly Quaternion rotation, cameraRotation, spearRotation;
            private readonly Vector2 bodyPosition, velocity;
            private readonly float bodyRotation, angularVelocity, gravity, timeScale, cameraSize;
            private readonly RigidbodyConstraints2D constraints;
            private readonly Transform spearParent;
            private readonly string[] hints;
            private readonly string movementJson, combatJson, assistJson, routeJson;
            private readonly int health;
            private readonly bool inputEnabled, debugMoveOverride;
            private readonly Vector2 debugMove;
            private readonly Transform[] visualTransforms;
            private readonly Vector3[] localPositions, localScales;
            private readonly Quaternion[] localRotations;
            public Fixtures Fixtures;

            public Snapshot(FoundryStageController stage)
            {
                this.stage = stage; route = Object.FindFirstObjectByType<FoundryCampaignRoute>();
                manager = MagneticGameManager.Instance; player = manager.Player;
                body = player.GetComponent<Rigidbody2D>(); camera = stage.stageCamera.GetComponent<PrototypeCamera2D>();
                var targets = new List<object> { player, player.Traversal, player.Spear, manager, stage };
                if (camera) targets.Add(camera);
                values = targets.Select(t => new Values(t)).ToArray();
                position = player.transform.position; rotation = player.transform.rotation;
                bodyPosition = body.position; bodyRotation = body.rotation; velocity = body.linearVelocity;
                angularVelocity = body.angularVelocity; gravity = body.gravityScale; constraints = body.constraints; timeScale = Time.timeScale;
                cameraPosition = stage.stageCamera.transform.position; cameraRotation = stage.stageCamera.transform.rotation;
                cameraSize = stage.stageCamera.orthographicSize;
                spearParent = player.Spear.transform.parent; spearPosition = player.Spear.transform.position; spearRotation = player.Spear.transform.rotation;
                hints = Get<HashSet<string>>(stage, "shownRouteHints").ToArray();
                movementJson = JsonUtility.ToJson(player.MovementSettings); combatJson = JsonUtility.ToJson(player.CombatSettings);
                assistJson = JsonUtility.ToJson(MagneticActionAssistProfile.Current); routeJson = route ? JsonUtility.ToJson(route) : null;
                health = player.Health; inputEnabled = Get<bool>(player, "inputEnabled");
                debugMoveOverride = Get<bool>(player, "debugMoveOverride"); debugMove = Get<Vector2>(player, "debugMoveInput");
                visualTransforms = player.GetComponentsInChildren<Transform>(true).Where(t => t != player.transform).ToArray();
                localPositions = visualTransforms.Select(t => t.localPosition).ToArray();
                localRotations = visualTransforms.Select(t => t.localRotation).ToArray(); localScales = visualTransforms.Select(t => t.localScale).ToArray();
            }

            public void AssertPreserved()
            {
                Require(JsonUtility.ToJson(player.MovementSettings) == movementJson && JsonUtility.ToJson(player.CombatSettings) == combatJson &&
                    JsonUtility.ToJson(MagneticActionAssistProfile.Current) == assistJson, "Movement, combat or assistance settings changed.");
                Require(!route || JsonUtility.ToJson(route) == routeJson, "Authored route data changed.");
                Require(!stage.IsCleared && !manager.Completed && !manager.IsRespawning && player.Health == health,
                    "Checks altered health or stage completion/recovery state.");
            }

            public void Restore()
            {
                Fixtures?.Dispose(); Fixtures = null;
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
                for (int i = 0; i < visualTransforms.Length; i++)
                {
                    if (!visualTransforms[i]) continue;
                    visualTransforms[i].SetLocalPositionAndRotation(localPositions[i], localRotations[i]); visualTransforms[i].localScale = localScales[i];
                }
                var shown = Get<HashSet<string>>(stage, "shownRouteHints"); shown.Clear();
                foreach (string hint in hints) shown.Add(hint);
                stage.stageCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
                stage.stageCamera.orthographicSize = cameraSize;
                stage.GetComponentInChildren<FoundryBackdropLayers>()?.RefreshPositions();
                Time.timeScale = timeScale; Physics2D.SyncTransforms();
                AssertPreserved();
                Require(player.Health == health && Get<bool>(player, "inputEnabled") == inputEnabled &&
                    Get<bool>(player, "debugMoveOverride") == debugMoveOverride && Get<Vector2>(player, "debugMoveInput") == debugMove &&
                    Vector2.Distance(body.position, bodyPosition) < .001f && body.constraints == constraints &&
                    Vector3.Distance(stage.stageCamera.transform.position, cameraPosition) < .001f,
                    "Player input override, health, body or camera was not restored.");
                Results.Add("RESTORED: original player position/velocity/health/input flags, spear, visual transforms, stage state, camera and time scale; temporary fixtures removed; settings and authored route unchanged.");
            }
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        private static void Pass(string message) { completed++; Results.Add("PASS: " + message); WriteReport(); }
        private static void Fail(string message) { Failures.Add(message); Results.Add("FAIL: " + message); }
        private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(target);
        private static void Set(object target, string field, object value) => target.GetType().GetField(field,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(target, value);
        private static void WriteReport()
        {
            var lines = new List<string> { "FOUNDRY WALL CLIMB CHECKS: " + phase,
                "Completed checks=" + completed + "; failures=" + Failures.Count,
                "Live fixed physics and actual visual poses. 25-second budget. Runtime restored in finally; no scene, asset or map saves." };
            lines.AddRange(Results); File.WriteAllLines(Report, lines);
        }
    }
}
