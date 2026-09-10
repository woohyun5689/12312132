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
    // A presentation check around real gameplay, not a forced pose gallery.
    // Reuses the existing action-physics suite's isolated launch and complete
    // runtime snapshot through reflection; never touches authored map assets.
    public static class FoundryActionVisualChecks
    {
        private const BindingFlags HiddenStatic = BindingFlags.Static | BindingFlags.NonPublic;
        private const string Report = "output/IronFoundry/action-visual-checks.txt";
        private static readonly List<string> Results = new(), Failures = new(), Captures = new(), CaptureFacts = new();
        private static bool running;
        private static string phase = "not run";
        private static double startedAt;

        [CliCommand("foundry_action_visual_status", "Read articulated action-pose, spear-tip alignment and visual-check status without changing runtime state.")]
        public static object Status()
        {
            var player = MagneticGameManager.Instance ? MagneticGameManager.Instance.Player : null;
            return new { running, phase, checks = Results.Count, failures = Failures.ToArray(),
                pose = player ? player.CurrentVisualPose.ToString() : null,
                limbSegments = player ? player.VisualLimbSegmentCount : 0,
                tipAlignmentError = player && player.Spear ? player.Spear.VisualTipAlignmentError : 0f,
                aimGuideVisible = player && player.VisualAimGuideVisible,
                tetherWidth = player ? player.VisualTetherWidth : 0f,
                captures = Captures.ToArray(), captureFacts = CaptureFacts.ToArray(), report = Report };
        }

        [CliCommand("foundry_action_visual_checks", "In fresh live Play, capture a real throw, automatic approach, free arrival vault and production attack. Restore runtime state; never save the map.")]
        public static object Run()
        {
            if (running) throw new InvalidOperationException("Action visual checks are already running.");
            var helpers = typeof(FoundryActionAssistChecks);
            if ((bool)helpers.GetField("running", HiddenStatic).GetValue(null))
                throw new InvalidOperationException("Wait for the action-assist physics checks to finish first.");
            var reasons = (List<string>)helpers.GetMethod("Readiness", HiddenStatic).Invoke(null, null);
            if (reasons.Count > 0) throw new InvalidOperationException(string.Join("; ", reasons));
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var route = Object.FindFirstObjectByType<FoundryCampaignRoute>();
            var snapshotType = helpers.GetNestedType("Snapshot", BindingFlags.NonPublic);
            var snapshot = Activator.CreateInstance(snapshotType,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new object[] { stage, route }, null);
            Results.Clear(); Failures.Clear(); Captures.Clear(); CaptureFacts.Clear();
            Directory.CreateDirectory("output/IronFoundry");
            Directory.CreateDirectory("output/screenshots");
            running = true; phase = "starting"; startedAt = EditorApplication.timeSinceStartup;
            try { stage.StartCoroutine(Check(stage, route, snapshot)); }
            catch { running = false; SnapshotCall(snapshot, "Restore"); throw; }
            return new { started = true, report = Report, screenshotFolder = "output/screenshots" };
        }

        private static IEnumerator Check(FoundryStageController stage, FoundryCampaignRoute route, object snapshot)
        {
            var sequence = Sequence(stage, route, snapshot);
            try
            {
                while (true)
                {
                    bool next;
                    try
                    {
                        Require(EditorApplication.timeSinceStartup - startedAt < 12.0,
                            "Visual check exceeded its 12-second limit in " + phase);
                        next = sequence.MoveNext();
                    }
                    catch (Exception error)
                    {
                        Failures.Add(error.GetBaseException().Message);
                        next = false;
                    }
                    if (!next) break;
                    yield return sequence.Current;
                }
            }
            finally
            {
                (sequence as IDisposable)?.Dispose();
                try { SnapshotCall(snapshot, "Restore"); }
                catch (Exception error) { Failures.Add("Restore: " + error.GetBaseException().Message); }
                running = false;
                phase = Failures.Count == 0 ? "all pass" : "failed";
                WriteReport();
                Debug.Log("[FOUNDRY ACTION VISUAL CHECKS] " + phase + "; " + Report);
            }
        }

        private static IEnumerator Sequence(FoundryStageController stage, FoundryCampaignRoute route, object snapshot)
        {
            var player = MagneticGameManager.Instance.Player;
            var spear = player.Spear;
            var traversal = player.Traversal;
            var capsule = player.GetComponent<CapsuleCollider2D>();
            var originalCapsuleSize = capsule.size;
            var originalCapsuleOffset = capsule.offset;
            var helpers = typeof(FoundryActionAssistChecks);
            SnapshotCall(snapshot, "AssertMapUnchanged");
            SnapshotCall(snapshot, "IsolateMarkers");
            phase = "settling real launch";
            var room = route.sections.Single(s => s.roomNumber == 1);
            var settle = (IEnumerator)helpers.GetMethod("PlaceAndSettle", HiddenStatic)
                .Invoke(null, new object[] { player, room.safeLandings[0] });
            while (settle.MoveNext()) yield return settle.Current;
            yield return new WaitForSeconds(0.2f);
            Require(player.VisualLimbSegmentCount == 8, "Expected two segments for each of two arms and two legs.");
            Require(player.CurrentVisualPose == FoundryPlayerVisualPose.Idle, "Settled pose should be idle.");
            Pass("Eight articulated limb segments; settled idle pose.");
            var capture = CapturePose(player, "idle", FoundryPlayerVisualPose.Idle, 0.06f);
            while (capture.MoveNext()) yield return capture.Current;

            var select = helpers.GetMethods(HiddenStatic).Single(m => m.Name == "SelectClearAim" && m.GetParameters().Length == 3);
            var arguments = new object[] { player, room, Vector2.zero };
            var direction = (Vector2)select.Invoke(null, arguments);
            phase = "actual throw";
            Require(spear.Throw(direction, true), "Actual production Throw did not start.");
            yield return null;
            Require(player.CurrentVisualPose == FoundryPlayerVisualPose.Throw, "Actual throw did not display its release pose.");
            Require(!spear.VisualAimGuideVisible, "Held-weapon preview must disappear on release.");
            Pass("Actual release pose; no duplicate held preview after throwing.");
            capture = CapturePose(player, "throw", FoundryPlayerVisualPose.Throw, 0f);
            while (capture.MoveNext()) yield return capture.Current;

            double deadline = EditorApplication.timeSinceStartup + 1.5;
            while (spear.State == SpearState.Flying && EditorApplication.timeSinceStartup < deadline) yield return null;
            Require(spear.State == SpearState.Anchored && traversal.IsAutoApproaching, "Real flight failed to start automatic approach.");
            var attachedPoint = spear.AnchorPosition;
            while (player.CurrentVisualPose != FoundryPlayerVisualPose.Approach &&
                   traversal.IsAutoApproaching && EditorApplication.timeSinceStartup < deadline) yield return null;
            Require(player.CurrentVisualPose == FoundryPlayerVisualPose.Approach, "Actual automatic movement did not show its approach pose.");
            Require(spear.UsesSuppliedSpearSprite, "Projectile must use the supplied spear image.");
            Require(spear.VisualTipAlignmentError < 0.015f, "Visible spear tip is not at the real contact point.");
            Require(!player.VisualAimGuideVisible && player.VisualTetherWidth > 0f && player.VisualTetherWidth <= 0.07f,
                "Live tether should be visible and thin, with no held preview.");
            Pass("Actual approach pose; live thin tether; anchored tip error=" + spear.VisualTipAlignmentError.ToString("F5") + "m.");
            capture = CapturePose(player, "approach", FoundryPlayerVisualPose.Approach, 0f);
            while (capture.MoveNext()) yield return capture.Current;
            // Sprite selection happens in LateUpdate. Check the rendered frame,
            // after CapturePose's end-of-frame yield, rather than the earlier
            // Update in which physics first switched the logical approach pose.
            Require(player.UsesReviewedSprite && player.ReviewedAnimation == "magnetic_travel" &&
                !player.ReviewedSpriteContainsSpear, "Automatic movement must use existing airborne sprite art without a duplicate spear.");

            phase = "physical arrival vault";
            deadline = EditorApplication.timeSinceStartup + 2.0;
            while (traversal.IsAutoApproaching && EditorApplication.timeSinceStartup < deadline)
                yield return new WaitForFixedUpdate();
            Require(!traversal.HasRope && spear.State != SpearState.Anchored && player.Velocity.y > 5f,
                "Arrival stopped at the spear instead of recalling into an upward vault.");
            float arrivalGap = Vector2.Distance(player.CorePosition, attachedPoint);
            Require(arrivalGap > 3.4f, "The spear tail can still overlap the body on arrival.");
            yield return null;
            Require(player.CurrentVisualPose == FoundryPlayerVisualPose.Rise && player.VisualTetherWidth == 0f,
                "Arrival retained a hanging/ready pose or visible tether.");
            Pass($"Arrival at {arrivalGap:F2}m recalls immediately and rises with no hanging pose or tether line.");
            capture = CapturePose(player, "arrival-vault", FoundryPlayerVisualPose.Rise, 0f);
            while (capture.MoveNext()) yield return capture.Current;
            Require(player.UsesReviewedSprite, "Arrival recall must retain character sprite art through the upward exit.");

            phase = "production attack";
            var settings = player.CombatSettings;
            typeof(MagneticSpearPlayer).GetMethod("PerformAttack", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(player, new object[] { settings.MagneticDamage, DamageKind.MagneticStrike,
                    settings.MagneticRadius, settings.MagneticHitStop });
            yield return null;
            Require(player.CurrentVisualPose == FoundryPlayerVisualPose.Attack, "Production attack did not drive an attack pose.");
            Pass("Production attack method drives a strike pose; no forced visual-state injection.");
            capture = CapturePose(player, "attack", FoundryPlayerVisualPose.Attack, 0f);
            while (capture.MoveNext()) yield return capture.Current;
            yield return null;
            Require(capsule.size == originalCapsuleSize && capsule.offset == originalCapsuleOffset,
                "Visual changes modified the real collision capsule.");
            SnapshotCall(snapshot, "AssertMapUnchanged");
            Pass("Collision capsule and all 77 safe landings / 22 saves unchanged.");
        }

        private static IEnumerator CapturePose(MagneticSpearPlayer player, string name,
            FoundryPlayerVisualPose expected, float settleSeconds)
        {
            // Let the actual 24/s transform blend develop, without injecting
            // poses or freezing physics. Then read this rendered frame before
            // the sequence may start another action. CaptureScreenshot(path)
            // only schedules a later read and therefore captured the NEXT pose.
            float until = Time.time + settleSeconds;
            while (Time.time < until && player.CurrentVisualPose == expected) yield return null;
            Require(player.CurrentVisualPose == expected, "Pose changed before capture: " + name);
            yield return new WaitForEndOfFrame();
            Require(player.CurrentVisualPose == expected, "Rendered pose differs from capture label: " + name);
            string path = Path.GetFullPath("output/screenshots/action-visual-" + name + ".png");
            Texture2D frame = null;
            try
            {
                frame = ScreenCapture.CaptureScreenshotAsTexture();
                Require(frame != null && frame.width > 0 && frame.height > 0, "Game View frame capture failed: " + name);
                File.WriteAllBytes(path, frame.EncodeToPNG());
                Require(File.Exists(path) && new FileInfo(path).Length > 0, "PNG write failed: " + name);
                Captures.Add(path);
                CaptureFacts.Add($"{name}: actualPose={player.CurrentVisualPose}; sprite={player.ReviewedSpriteFrame}; clip={player.ReviewedAnimation}; suppliedSpear={player.Spear.UsesSuppliedSpearSprite}; frame={Time.frameCount}; size={frame.width}x{frame.height}; complete={path}");
                WriteReport();
            }
            finally
            {
                if (frame != null) Object.DestroyImmediate(frame);
            }
        }

        private static void SnapshotCall(object snapshot, string method) =>
            snapshot.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public).Invoke(snapshot, null);
        private static void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); }
        private static void Pass(string message) { Results.Add("PASS: " + message); WriteReport(); }
        private static void WriteReport()
        {
            var lines = new List<string> { "FOUNDRY ACTION VISUAL CHECKS: " + phase,
                "Real authored launch, production Throw and PerformAttack; no pose or anchor injection.",
                "Read-only map checks and runtime snapshot restore; no scene/profile writes.",
                "Scope: one clear launch; pose-state assertions are not a substitute for screenshot review." };
            lines.AddRange(Results);
            lines.AddRange(Failures.Select(f => "FAIL: " + f));
            lines.AddRange(CaptureFacts.Select(c => "CAPTURE COMPLETE: " + c));
            File.WriteAllLines(Report, lines);
        }
    }
}
