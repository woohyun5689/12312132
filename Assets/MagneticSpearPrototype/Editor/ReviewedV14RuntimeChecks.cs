using System;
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
    // Production input/event checks and explicitly controlled presentation-state
    // checks share a remote, non-simulated fixture. Never move the live player.
    public static class ReviewedV14RuntimeChecks
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private const string Output = "output/sprite_review_20260909/rope_removal/runtime_checks";
        private static readonly Vector3 Origin = new(12000f, 12000f, 0f);
        private static readonly List<string> Results = new();
        private static readonly List<string> Failures = new();
        private static readonly List<string> Captures = new();
        private static readonly HashSet<string> Covered = new(StringComparer.Ordinal);
        private static readonly string[] ClipIds =
        {
            "dash_ground", "dash_air", "wall_grab", "wall_hold", "wall_climb_up", "wall_climb_down", "wall_slide", "wall_kick",
            "hurt_ground", "hurt_air", "knockback_ground", "knockback_air", "knockback_land",
            "charge_ground", "charge_air", "charge_cancel", "heavy_ground", "heavy_air",
            "air_attack_side", "air_attack_up", "air_attack_down", "land_soft", "land_hard", "land_attack", "land_dash", "land_wall"
        };
        private static readonly string[] RemovedClipIds =
        { "rope_pull_start", "rope_pull", "rope_swing", "rope_hang", "rope_brake", "rope_arrival", "land_rope" };

        [CliCommand("reviewed_v14_runtime_status", "Read v14 isolated sprite mapping, production-input checks and rendered capture paths.")]
        public static object Status() => new
        {
            passed = Results.Count, failures = Failures.ToArray(),
            coveredClips = Covered.OrderBy(id => id).ToArray(), expectedClips = ClipIds.Length,
            report = Output + "/runtime-checks.txt", captures = Captures.ToArray()
        };

        [CliCommand("reviewed_v14_runtime_checks", "Bounded isolated integration: 26 existing motion selectors, supplied spear and wall-hanging art, reused magnetic movement sprites, production charge/attack/dash/damage events, retained magnetic pull/jump behavior and layer-31 captures. Never changes live state; destroys its own fixtures.")]
        public static object Run()
        {
            var manager = MagneticGameManager.Instance;
            if (!EditorApplication.isPlaying || EditorApplication.isPaused || !manager || !manager.Player ||
                manager.TitleScreenActive || manager.IsPaused)
                throw new InvalidOperationException("Begin the game in an unpaused Play session before running isolated v14 checks.");
            Results.Clear(); Failures.Clear(); Captures.Clear(); Covered.Clear();
            Directory.CreateDirectory(Output);
            var live = manager.Player;
            var snapshot = Snapshot(live, manager);
            var existingTones = new HashSet<int>(Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None).Select(s => s.GetInstanceID()));
            var existingEffects = new HashSet<int>(Object.FindObjectsByType<ReviewedDoubleJumpImpact>(FindObjectsInactive.Include, FindObjectsSortMode.None).Select(s => s.GetInstanceID()));
            GameObject host = null, spearHost = null;
            try
            {
                host = new GameObject("Reviewed v14 isolated fixture");
                host.transform.position = Origin;
                var body = host.AddComponent<Rigidbody2D>(); body.simulated = false;
                var capsule = host.AddComponent<CapsuleCollider2D>();
                capsule.size = new Vector2(.72f, 1.75f); capsule.offset = new Vector2(0f, .875f);
                var player = host.AddComponent<MagneticSpearPlayer>();
                spearHost = new GameObject("Reviewed v14 isolated spear"); spearHost.transform.position = Origin;
                var spear = spearHost.AddComponent<MagneticSpearWeapon>();
                player.Initialize(spear); spear.Initialize(player); Layer(host.transform); Layer(spearHost.transform);
                CheckLibraries(player);
                CheckSuppliedSpear(player);
                CheckProductionInputs(player);
                CheckControlledMappings(player);
                Require(ClipIds.All(Covered.Contains), "All 26 retained motion IDs are selected by the runtime under their stated production or controlled conditions.");
            }
            catch (Exception exception)
            {
                var cause = exception is TargetInvocationException && exception.InnerException != null ? exception.InnerException : exception;
                Failures.Add(cause.GetType().Name + ": " + cause.Message);
            }
            finally
            {
                foreach (var source in Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (!existingTones.Contains(source.GetInstanceID()) && source.name.StartsWith("Runtime Tone - ", StringComparison.Ordinal) &&
                        Vector3.Distance(source.transform.position, Origin) < 10f) Object.DestroyImmediate(source.gameObject);
                foreach (var effect in Object.FindObjectsByType<ReviewedDoubleJumpImpact>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (!existingEffects.Contains(effect.GetInstanceID()) && Vector3.Distance(effect.transform.position, Origin) < 10f)
                        Object.DestroyImmediate(effect.gameObject);
                if (host) Object.DestroyImmediate(host);
                if (spearHost) Object.DestroyImmediate(spearHost);
                if (snapshot != Snapshot(live, manager)) Failures.Add("Live player, input/settings, physics, checkpoint or time configuration changed.");
                else Results.Add("PASS: Live player, input/settings, physics, checkpoint and time configuration are unchanged.");
                File.WriteAllLines(Output + "/runtime-checks.txt", new[]
                {
                    "V14 and supplied traversal-art isolated runtime integration: " + Results.Count + " pass, " + Failures.Count + " failures; " + Covered.Count + "/26 motion IDs selected.",
                    "Production checks call the real attack input processor, dash, jump and nonlethal damage methods on a remote non-simulated fixture.",
                    "Controlled checks set traversal/contact/timing state for exhaustive presentation coverage. Retained magnetic motion calls the real ApplyTether and traversal-jump methods without simulating contacts; it does not prove physical campaign traversal or OS input.",
                    "Every rendered sample verifies unchanged fixture position, velocity, gravity, collision capsule and physics settings. Captures use a separate layer-31 camera."
                }.Concat(Results).Concat(Failures.Select(f => "FAIL: " + f)).Concat(Captures.Select(p => "CAPTURE: " + p)));
            }
            return Status();
        }

        private static void CheckLibraries(MagneticSpearPlayer player)
        {
            var legacy = (ReviewedCharacterLibrary)Get(player, "reviewedLibrary");
            var motion = (ReviewedCharacterLibrary)Get(player, "reviewedMotionLibrary");
            Require(legacy && motion && legacy != motion, "Existing sprites and v14 motion sprites load from separate libraries.");
            Require(motion == Resources.Load<ReviewedCharacterLibrary>("ReviewedCharacterV14/CharacterLibrary"), "New motion library uses the dedicated v14 Resources path.");
            Require(motion.clips != null && motion.clips.Length == 26 && RemovedClipIds.All(id => motion.FindClip(id) == null),
                "The active motion library contains exactly 26 clips and none of the seven removed rope/rope-landing clips.");
            foreach (var id in ClipIds)
            {
                var clip = motion.FindClip(id);
                Require(clip != null && clip.frames != null && clip.frames.Length == 6 &&
                    clip.frames.All(f => f.sprite && f.durationSeconds > 0f), id + " has six usable timed frames.");
                float cursor = 0f;
                for (int i = 0; i < clip.frames.Length; i++)
                {
                    var frame = clip.frames[i];
                    if (MagneticSpearPlayer.SampleReviewedClip(clip, cursor + frame.durationSeconds * .5f) != frame.sprite)
                        throw new InvalidOperationException(id + " midpoint sampling selected the wrong frame at " + i);
                    cursor += frame.durationSeconds;
                }
                if (!clip.loop && MagneticSpearPlayer.SampleReviewedClip(clip, cursor + 1f) != clip.frames.Last().sprite)
                    throw new InvalidOperationException(id + " does not retain its final frame.");
            }
            foreach (var id in new[] { "idle", "run", "jump_start", "jump_rise", "jump_fall", "double_jump", "death", "attack" })
                Require(legacy.FindClip(id) != null, "Existing " + id + " clip remains available in its original library.");

            var traversal = (ReviewedCharacterLibrary)Get(player, "reviewedTraversalLibrary");
            Require(traversal && traversal != legacy && traversal != motion &&
                traversal == Resources.Load<ReviewedCharacterLibrary>("ReviewedTraversal/CharacterLibrary"),
                "Supplied wall-hanging drawings load from their own traversal library.");
            Require(traversal.clips.Length == 2 && traversal.FindClip("wall_grab")?.frames.Length == 1 &&
                traversal.FindClip("wall_hold")?.frames.Length == 1 &&
                traversal.FindClip("wall_grab").frames[0].sprite.name == "wall_hang_00" &&
                traversal.FindClip("wall_hold").frames[0].sprite.name == "wall_hang_01",
                "The two supplied hanging poses map to first contact and settled wall hold.");
            var travel = (ReviewedCharacterLibrary.Clip)Get(player, "reviewedTravelClip");
            var dash = motion.FindClip("dash_air");
            Require(travel.id == "magnetic_travel" && travel.loop && travel.frames.Length == 3 &&
                travel.frames.Select((frame, index) => frame == dash.frames[index + 1]).All(match => match),
                "Magnetic travel reuses exactly the existing dash_air 01, 02 and 03 frames with their original timing.");
        }

        private static void CheckSuppliedSpear(MagneticSpearPlayer player)
        {
            ResetFixture(player, true);
            var sprite = Resources.Load<Sprite>("ReviewedTraversal/Spear");
            var renderer = (SpriteRenderer)Get(player.Spear, "spearSpriteRenderer");
            Require(sprite && player.Spear.UsesSuppliedSpearSprite && renderer.sprite == sprite &&
                sprite.texture.width == 60 && sprite.texture.height == 50 &&
                sprite.texture.filterMode == FilterMode.Point,
                "The live spear renders the supplied 60 by 50 pixel sprite with point filtering.");
            Require(player.Spear.Throw(new Vector2(3f, 2f)), "Production throw accepts the supplied spear visual.");
            Refresh(player);
            Require(renderer.gameObject.activeInHierarchy && renderer.sprite == sprite &&
                Vector2.Distance(player.Spear.VisualTipPosition, player.Spear.Position) < .015f,
                "Flying supplied spear keeps its measured artwork tip on the projectile point.");
            player.Spear.transform.position = Origin + new Vector3(2f, 2.6f, 0f);
            Set(player.Spear, "fixedAnchorPosition", (Vector2)player.Spear.transform.position);
            Call(player.Spear, "SetState", SpearState.Anchored);
            Refresh(player);
            Require(renderer.gameObject.activeInHierarchy && renderer.sprite == sprite &&
                player.Spear.VisualTipAlignmentError < .015f,
                "Anchored supplied spear keeps its artwork tip at the unchanged contact point.");
            Capture("08_Supplied_Spear_Anchor.png");
            player.Spear.BeginReturn(); Refresh(player);
            Require(player.Spear.State == SpearState.Returning && renderer.gameObject.activeInHierarchy &&
                renderer.sprite == sprite && Vector2.Distance(player.Spear.VisualTipPosition, player.Spear.Position) < .015f,
                "Returning spear retains the supplied sprite and tip alignment.");
            player.Spear.ForceHeld();
            ResetFixture(player, true);
        }

        private static void CheckProductionInputs(MagneticSpearPlayer player)
        {
            ResetFixture(player, true);
            AssertMotion(player, "idle", "Existing idle"); Capture("01_Existing_Idle.png");
            Input(player, true, true, false);
            Require((bool)Get(player, "chargingAttack"), "Production attack press begins charge preparation.");
            AssertMotion(player, "charge_ground", "Production grounded charge"); Capture("02_New_Standing_Charge.png");
            Set(player, "chargeTimer", 0f);
            var velocity = player.Velocity;
            Input(player, false, false, true);
            AssertMotion(player, "attack", "Production ordinary grounded release");
            Require(Near((float)Get(player, "attackCooldown"), player.CombatSettings.NormalCooldown) && player.Velocity == velocity,
                "Ordinary release preserves normal cooldown and does not add charged velocity.");

            ResetFixture(player, true); Input(player, true, true, false);
            Set(player, "chargeTimer", player.CombatSettings.ChargeTime);
            Input(player, false, false, true); AssertMotion(player, "heavy_ground", "Production grounded heavy release");
            Require(Near((float)Get(player, "attackCooldown"), player.CombatSettings.ChargedCooldown) &&
                Near(player.Velocity.x, player.CombatSettings.ChargedMinForwardSpeed), "Heavy release retains production cooldown and forward impulse.");
            Capture("03_Combat_Heavy.png");

            foreach (var direction in new[] { Vector2.right, Vector2.up, Vector2.down })
            {
                ResetFixture(player, false);
                Set(player, "aimDirection", direction);
                player.GetComponent<Rigidbody2D>().linearVelocity = new Vector2(2.75f, 4f);
                Set(player, "doubleJumpAvailable", false);
                Input(player, true, true, false); AssertMotion(player, "charge_air", "Production airborne charge");
                Set(player, "chargeTimer", 0f); velocity = player.Velocity;
                Input(player, false, false, true);
                string id = direction.y > .5f ? "air_attack_up" : direction.y < -.5f ? "air_attack_down" : "air_attack_side";
                AssertMotion(player, id, "Production directional airborne release");
                Require(player.AirJumpAvailable && player.Velocity == velocity, id + " retains air-slot restoration and velocity.");
            }
            ResetFixture(player, false); Input(player, true, true, false);
            Set(player, "chargeTimer", player.CombatSettings.ChargeTime);
            Input(player, false, false, true); AssertMotion(player, "heavy_air", "Production airborne heavy release");
            player.DebugQueueJump(); Call(player, "TryConsumeJumpBuffer");
            AssertMotion(player, "double_jump", "Production double jump interrupts heavy attack");
            Require(!player.AirJumpAvailable, "Attack-restored air jump is consumed by the actual jump method.");

            foreach (bool ground in new[] { true, false })
            {
                ResetFixture(player, ground); player.DebugStartDash();
                AssertMotion(player, ground ? "dash_ground" : "dash_air", "Production dash");
                Require(Near((float)Get(player, "dashTimer"), player.MovementSettings.DashDuration) &&
                    Near(Mathf.Abs(player.Velocity.x), player.MovementSettings.DashDistance / player.MovementSettings.DashDuration),
                    "Dash art preserves actual duration and speed.");
                if (!ground) Require(!player.AirDashAvailable, "Air dash consumes its production action slot.");
                if (ground) Capture("04_Dash.png");
            }
            foreach (bool ground in new[] { true, false })
            {
                ResetFixture(player, ground);
                int health = player.Health;
                Require(player.TakeDamage(1, Origin + Vector3.left) && player.Health == health - 1,
                    "Production " + (ground ? "ground" : "air") + " nonlethal damage applies once.");
                AssertMotion(player, ground ? "hurt_ground" : "hurt_air", "Production damage presentation");
                Require(Near(player.Velocity.x, player.CombatSettings.HurtKnockbackX) &&
                    Near(player.Velocity.y, player.CombatSettings.HurtKnockbackYMin), "Damage art preserves real knockback velocity.");
                if (ground) Capture("05_Hurt.png");
            }
        }

        private static void CheckControlledMappings(MagneticSpearPlayer player)
        {
            // Contact flags and elapsed ages are controlled; the runtime still
            // performs its own selection, library lookup, sampling and alignment.
            foreach (int side in new[] { -1, 1 })
            {
                ResetFixture(player, false);
                Set(player.Traversal, "wallSide", side);
                Set(player.Traversal, "<IsWallClinging>k__BackingField", true);
                Set(player, "aimDirection", new Vector2(-side, 0f));
                AssertMotion(player, "wall_grab", "Controlled new wall contact");
                AssertSuppliedHangFrame(player, "wall_hang_00", "New wall contact");
                Set(player, "reviewedWallAge", .36f);
                AssertMotion(player, "wall_hold", "Controlled settled wall contact");
                AssertSuppliedHangFrame(player, "wall_hang_01", "Settled wall hold");
                Require(((SpriteRenderer)Get(player, "reviewedRenderer")).flipX == (side < 0),
                    "Wall sprite faces its support while gameplay aim points away.");
                if (side == 1) Capture("06_Wall.png");
                Set(player.Traversal, "<IsWallClimbing>k__BackingField", true);
                player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.up * 3f;
                AssertMotion(player, "wall_climb_up", "Controlled upward wall velocity");
                AssertExistingWallFrame(player, "wall_climb_up", false);
                player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.down * 3f;
                AssertMotion(player, "wall_climb_down", "Controlled downward wall velocity");
                AssertExistingWallFrame(player, "wall_climb_down", false);
                Require(player.Spear.Throw(Vector2.right), "Production throw detaches the spear during controlled wall contact.");
                foreach (var id in new[] { "wall_climb_up", "wall_climb_down" })
                {
                    player.GetComponent<Rigidbody2D>().linearVelocity = (id == "wall_climb_up" ? Vector2.up : Vector2.down) * 3f;
                    AssertMotion(player, id, "Spear-away wall movement");
                    AssertExistingWallFrame(player, id, true);
                }
                player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
                Set(player.Traversal, "<IsWallClimbing>k__BackingField", false);
                AssertMotion(player, "wall_hold", "Spear-away settled wall contact");
                AssertSuppliedHangFrame(player, "wall_hang_01", "Spear-away wall hold");
                if (side == 1) Capture("09_Supplied_Wall_Hold.png");
                player.Spear.ForceHeld();
                Set(player.Traversal, "<IsWallClinging>k__BackingField", false);
                Set(player.Traversal, "<IsWallClimbing>k__BackingField", false);
                Set(player.Traversal, "<IsWallSliding>k__BackingField", true);
                AssertMotion(player, "wall_slide", "Controlled sliding contact");
                AssertExistingWallFrame(player, "wall_slide", false);
                Require(player.Spear.Throw(Vector2.right), "Production throw detaches the spear during controlled wall slide.");
                AssertMotion(player, "wall_slide", "Spear-away sliding contact");
                AssertExistingWallFrame(player, "wall_slide", true);
                ResetFixture(player, false);
                Set(player.Traversal, "grounded", false); Set(player.Traversal, "reattachAt", 0f);
                Set(player.Traversal, "lastWallSide", side); Set(player.Traversal, "lastWallTime", Time.time);
                Require(player.Traversal.TryTraversalJump(), "Production traversal jump consumes a controlled recent wall contact.");
                AssertMotion(player, "wall_kick", "Production wall-kick event after controlled contact");
                Require(player.Velocity.x * side < 0f && Near(player.Velocity.y, player.MovementSettings.JumpVelocity),
                    "Wall-kick sprite preserves production departure velocity.");
                Require(((SpriteRenderer)Get(player, "reviewedRenderer")).flipX == (side < 0),
                    "Wall kick mirrors its authored right-wall departure correctly for the contacted wall.");
                Set(player, "reviewedWallKickAge", .32f);
                AssertMotion(player, "jump_rise", "Completed wall kick rejoins existing rise");
                Set(player, "grounded", true); Call(player, "NotifyReviewedLanding", 8f);
                AssertMotion(player, "land_wall", "Controlled contact after wall-kick event");
                Require(((SpriteRenderer)Get(player, "reviewedRenderer")).flipX,
                    "Left-facing authored wall-landing drawing mirrors to the fixture's rightward aim.");
            }

            CheckPreservedMagneticMovement(player);

            foreach (bool ground in new[] { true, false })
            {
                ResetFixture(player, ground);
                Call(player, "NotifyReviewedDamage"); Set(player, "reviewedDamageAge", .37f);
                AssertMotion(player, ground ? "knockback_ground" : "knockback_air", "Controlled post-impact age");
                Set(player, "grounded", true); Call(player, "NotifyReviewedLanding", 9f);
                AssertMotion(player, "knockback_land", "Controlled landing after damage event");
                Set(player, "reviewedLandingAge", .28f); Set(player, "visualLandTimer", 0f);
                AssertMotion(player, "idle", "Completed knockback landing returns to existing idle");
            }

            ResetFixture(player, true); Input(player, true, true, false);
            Call(player, "CancelCharge");
            AssertMotion(player, "charge_cancel", "Production recall-key charge cancellation");
            Input(player, false, false, true);
            Require(!(bool)Get(player, "chargingAttack") && Near((float)Get(player, "attackCooldown"), 0f),
                "Releasing attack after cancellation does not fire an attack or consume cooldown.");
            Set(player, "reviewedCancelAge", .39f);
            AssertMotion(player, "idle", "Charge cancellation finishes and returns to existing idle");
            Call(player, "ClearBufferedThrow");

            foreach (var kind in new[] { "soft", "hard", "attack", "dash" })
            {
                ResetFixture(player, false);
                if (kind == "attack") Call(player, "NotifyReviewedAttack", DamageKind.Melee);
                if (kind == "dash") { player.DebugStartDash(); Set(player, "dashTimer", 0f); }
                Set(player, "grounded", true);
                Call(player, "NotifyReviewedLanding", kind == "hard" ? 18f : 6f);
                AssertMotion(player, "land_" + kind, "Controlled " + kind + " ground-contact condition");
                if (kind == "hard") Capture("07_Landing.png");
                Set(player, "reviewedLandingAge", .17f); Set(player, "visualLandTimer", 0f);
                player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
                AssertMotion(player, "idle", "Completed " + kind + " landing returns to idle");
            }

            ResetFixture(player, true); player.TakeDamage(1, Origin + Vector3.left);
            player.DebugStartDash(); AssertMotion(player, "dash_ground", "New production dash interrupts damage recovery");
            Require((float)Get(player, "reviewedDamageAge") < 0f, "Dash clears the preceding damage presentation latch.");
            ResetFixture(player, true); player.DebugStartDash();
            player.TakeDamage(1, Origin + Vector3.left);
            AssertMotion(player, "hurt_ground", "New production damage interrupts an older dash presentation");
            ResetFixture(player, false); Call(player, "NotifyReviewedWallKick", 1);
            Input(player, true, true, false); Set(player, "chargeTimer", 0f); Input(player, false, false, true);
            AssertMotion(player, "air_attack_side", "New production attack interrupts wall kick");
            Require((float)Get(player, "reviewedWallKickAge") < 0f, "Attack clears the preceding wall-kick presentation latch.");

            ResetFixture(player, true);
            Require(player.Spear.Throw(Vector2.right), "Production throw detaches the fixture spear.");
            player.DebugStartDash(); Refresh(player);
            var parts = (Renderer[])Get(player, "proceduralBodyRenderers");
            var spearVisual = (Transform)Get(player.Spear, "spearVisualRoot");
            Require(!player.UsesReviewedSprite && parts.All(p => !p || p.enabled) && spearVisual.gameObject.activeSelf,
                "A spear-away dash uses the existing weaponless body and separate projectile, preventing a baked second spear.");
            player.Spear.BeginReturn(); Refresh(player);
            Require(!player.UsesReviewedSprite && spearVisual.gameObject.activeSelf,
                "Returning spear remains separate during the weaponless dash fallback.");
            player.Spear.ForceHeld(); AssertMotion(player, "dash_ground", "Catching the spear restores the approved held-spear dash art");

            ResetFixture(player, true);
            Set(player, "<Health>k__BackingField", 0); Call(player, "NotifyReviewedDamage");
            AssertMotion(player, "death", "Controlled lethal state still uses existing death clip");
            Require(player.ReviewedSpriteFrame == "death_00", "Existing initial death drawing remains selected.");
            player.RecoverAt(Origin); Set(player, "grounded", true); Refresh(player);
            AssertMotion(player, "idle", "Production checkpoint recovery clears the new motion timers");
            Require((float)Get(player, "reviewedDamageAge") < 0f && (float)Get(player, "reviewedWallKickAge") < 0f &&
                (float)Get(player, "reviewedLandingAge") < 0f, "Checkpoint recovery clears damage, wall-kick and landing latches.");
        }

        private static void CheckPreservedMagneticMovement(MagneticSpearPlayer player)
        {
            SetupRope(player);
            var traversal = player.Traversal;
            var body = player.GetComponent<Rigidbody2D>();
            var radial = (player.Spear.AnchorPosition - player.CorePosition).normalized;
            Require(traversal.ApplyTether(true, out bool pulling) && pulling &&
                Vector2.Dot(player.Velocity, radial) > 0f && Near(body.gravityScale, player.MovementSettings.PullGravityScale),
                "Production manual magnetic pull still accelerates toward the anchored spear and applies its configured gravity.");
            Set(player, "<IsPulling>k__BackingField", pulling);
            AssertMagneticFallback(player, "Manual magnetic pull with reused movement art");
            CheckTravelFrameSequence(player);

            body.linearVelocity = new Vector2(4f, 0f);
            Require(traversal.ApplyTether(false, out pulling) && !pulling && traversal.HasRope && traversal.IsSwinging &&
                Near(body.gravityScale, player.MovementSettings.GravityScale),
                "Releasing pull retains the real traversal joint and original swing/gravity behavior.");
            Set(player, "<IsPulling>k__BackingField", pulling);
            AssertMagneticFallback(player, "Retained moving tether state");
            body.linearVelocity = Vector2.zero;
            AssertMagneticFallback(player, "Retained stationary tether state");

            var assistance = MagneticActionAssistProfile.Current;
            if (assistance.Enabled && assistance.AutoApproach)
            {
                Set(traversal, "assistedTether", true); Set(traversal, "autoApproaching", true);
                Require(traversal.ApplyTether(false, out pulling) && pulling && traversal.IsAutoApproaching &&
                    Vector2.Dot(player.Velocity, radial) > 0f && Near(body.gravityScale, 0f),
                    "Production automatic magnetic approach retains forward movement and swept-capsule velocity handling.");
                Set(player, "<IsPulling>k__BackingField", pulling);
                AssertMagneticFallback(player, "Retained automatic approach");
                Set(traversal, "autoApproaching", false);
            }
            else Results.Add("INFO: Automatic approach is disabled in the user's current profile; its setting was preserved.");

            player.NotifyTetherArrival();
            AssertMagneticFallback(player, "Retained production arrival notification");
            Require(player.AirDashAvailable && player.AirJumpAvailable,
                "Magnetic arrival still restores the existing aerial action slots.");
            Require(traversal.TryTraversalJump() && !player.HasTraversalTether && player.Velocity.y > 0f,
                "Production tether jump still releases the joint and applies its existing upward impulse.");
            player.Spear.ForceHeld(); Set(player, "grounded", true); Call(player, "NotifyReviewedLanding", 7f);
            AssertMotion(player, "land_soft", "Tether departure now rejoins ordinary landing art");
        }

        private static void AssertMagneticFallback(MagneticSpearPlayer player, string label)
        {
            AssertMotion(player, "magnetic_travel", label);
            var spearVisual = (Transform)Get(player.Spear, "spearVisualRoot");
            var clip = (ReviewedCharacterLibrary.Clip)Get(player, "reviewedTravelClip");
            var source = clip.frames.Select(frame => frame.sprite).FirstOrDefault(sprite =>
                player.ReviewedSpriteFrame == sprite.name + "_without_spear");
            Require(player.HasTraversalTether && !player.ReviewedSpriteContainsSpear &&
                player.Spear.UsesSuppliedSpearSprite && spearVisual.gameObject.activeSelf && source &&
                !RemovedClipIds.Contains((string)Get(player, "reviewedClipId")),
                label + " shows existing airborne movement art and the separate supplied spear without removed rope artwork.");
            AssertGeometryOnlyFrame(player, source, label);
        }

        private static void CheckTravelFrameSequence(MagneticSpearPlayer player)
        {
            var clip = (ReviewedCharacterLibrary.Clip)Get(player, "reviewedTravelClip");
            float cursor = 0f;
            for (int i = 0; i < clip.frames.Length; i++)
            {
                var frame = clip.frames[i];
                Set(player, "reviewedClipTime", cursor + frame.durationSeconds * .5f);
                AssertMagneticFallback(player, "Magnetic travel frame " + (i + 1));
                AssertGeometryOnlyFrame(player, frame.sprite, "Magnetic travel midpoint " + (i + 1));
                Require(frame.sprite.name == "dash_air_0" + (i + 1),
                    "Magnetic travel midpoint selects the requested original dash_air frame.");
                Capture("10_Magnetic_Travel_0" + (i + 1) + ".png");
                cursor += frame.durationSeconds;
            }
            Set(player, "reviewedClipTime", cursor + clip.frames[0].durationSeconds * .5f);
            AssertMagneticFallback(player, "Looped magnetic travel");
            AssertGeometryOnlyFrame(player, clip.frames[0].sprite, "Looped magnetic travel");
        }

        private static void AssertSuppliedHangFrame(MagneticSpearPlayer player, string expected, string label)
        {
            var library = (ReviewedCharacterLibrary)Get(player, "reviewedTraversalLibrary");
            var renderer = (SpriteRenderer)Get(player, "reviewedRenderer");
            var spearVisual = (Transform)Get(player.Spear, "spearVisualRoot");
            Require(renderer.sprite == library.FindSprite(expected) && player.ReviewedSpriteFrame == expected &&
                !player.ReviewedSpriteContainsSpear && player.Spear.UsesSuppliedSpearSprite && spearVisual.gameObject.activeSelf,
                label + " uses the supplied " + expected + " drawing and keeps the independent spear visible.");
            if (player.Spear.State == SpearState.Held)
            {
                var originalAim = player.AimDirection;
                var projectilePosition = player.Spear.Position;
                var projectileRotation = player.Spear.transform.rotation;
                var handPixel = new Vector2(expected == "wall_hang_00" ? 25.5f : 33.5f, 25.5f);
                var localHand = (handPixel - renderer.sprite.pivot) / renderer.sprite.pixelsPerUnit;
                if (renderer.flipX) localHand.x = -localHand.x;
                var hand = (Vector2)renderer.transform.TransformPoint(localHand);
                Require(Vector2.Distance(player.Spear.VisualGripPosition, hand) < .015f,
                    label + " aligns the visible held spear with the supplied frame's free hand.");
                Set(player, "aimDirection", new Vector2(-originalAim.x, originalAim.y));
                Refresh(player);
                Require(Vector2.Distance(player.Spear.VisualGripPosition, hand) < .015f &&
                    player.Spear.Position == projectilePosition && player.Spear.transform.rotation == projectileRotation,
                    label + " keeps the grip on the mirrored wall-facing hand when aim crosses the body without moving spear physics.");
                Set(player, "aimDirection", originalAim);
                Refresh(player);
            }
        }

        private static void AssertExistingWallFrame(MagneticSpearPlayer player, string id, bool withoutSpear)
        {
            var clip = ((ReviewedCharacterLibrary)Get(player, "reviewedMotionLibrary")).FindClip(id);
            var renderer = (SpriteRenderer)Get(player, "reviewedRenderer");
            var source = clip.frames.Select(frame => frame.sprite).FirstOrDefault(sprite =>
                renderer.sprite.name == sprite.name + (withoutSpear ? "_without_spear" : string.Empty));
            Require(source, id + " still selects a frame from the existing v14 wall-motion library.");
            if (withoutSpear)
            {
                AssertGeometryOnlyFrame(player, source, "Spear-away " + id);
                Require(!player.ReviewedSpriteContainsSpear &&
                    ((Transform)Get(player.Spear, "spearVisualRoot")).gameObject.activeSelf,
                    "Spear-away " + id + " keeps its separate projectile visible without a drawn duplicate.");
            }
            else Require(renderer.sprite == source && player.ReviewedSpriteContainsSpear,
                "Held-spear " + id + " preserves the original, unclipped movement drawing.");
        }

        private static void AssertGeometryOnlyFrame(MagneticSpearPlayer player, Sprite source, string label)
        {
            var rendered = ((SpriteRenderer)Get(player, "reviewedRenderer")).sprite;
            Require(source && rendered && rendered != source &&
                rendered.name == source.name + "_without_spear" && rendered.texture == source.texture &&
                rendered.rect == source.rect && rendered.pivot == source.pivot &&
                Near(rendered.pixelsPerUnit, source.pixelsPerUnit) && rendered.border == source.border,
                label + " retains the exact source texture, rect, pivot and pixel scale while clipping its separate sprite mesh.");
            Require(rendered.vertices.Length > 4 && rendered.vertices.All(vertex =>
            {
                var pixel = vertex * rendered.pixelsPerUnit + rendered.pivot;
                return pixel.x >= -.001f && pixel.y >= -.001f &&
                    pixel.x <= source.rect.width + .001f && pixel.y <= source.rect.height + .001f;
            }), label + " clips drawing geometry within the original image without expanding the sprite.");
        }

        private static void SetupRope(MagneticSpearPlayer player)
        {
            ResetFixture(player, false);
            player.Spear.transform.position = Origin + new Vector3(4f, 5f, 0f);
            Set(player.Spear, "fixedAnchorPosition", (Vector2)player.Spear.transform.position);
            Call(player.Spear, "SetState", SpearState.Anchored);
            Set(player.Traversal, "grounded", false);
            Set(player.Traversal, "assistedTether", false); Set(player.Traversal, "autoApproaching", false);
            Set(player, "<IsPulling>k__BackingField", false);
            Refresh(player);
            Require(player.HasTraversalTether, "Controlled anchored spear establishes the real traversal joint state.");
        }

        private static void ResetFixture(MagneticSpearPlayer player, bool grounded)
        {
            player.Spear.ForceHeld(); player.Traversal.ResetState();
            foreach (var field in new[] { "attackCooldown", "chargeTimer", "dashTimer", "dashCooldown", "invulnerabilityTimer", "jumpBufferTimer", "coyoteTimer" }) Set(player, field, 0f);
            Set(player, "chargingAttack", false); Set(player, "airDashAvailable", true); Set(player, "doubleJumpAvailable", true);
            Set(player, "<IsPulling>k__BackingField", false); Set(player, "inputEnabled", true);
            Set(player, "<Health>k__BackingField", player.MaxHealth);
            Call(player, "ClearBufferedAttack"); Call(player, "ClearBufferedThrow"); Call(player, "ResetActionVisuals");
            Set(player, "grounded", grounded); Set(player, "aimDirection", Vector2.right); Set(player, "moveInput", Vector2.zero);
            player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
            player.GetComponent<Rigidbody2D>().gravityScale = player.MovementSettings.GravityScale;
            Refresh(player);
        }

        private static void Input(MagneticSpearPlayer player, bool down, bool held, bool up)
        { Call(player, "ProcessAttackInput", down, held, up); Refresh(player); }

        private static void AssertMotion(MagneticSpearPlayer player, string expected, string label)
        {
            Refresh(player);
            Require(player.UsesReviewedSprite && player.ReviewedAnimation == expected,
                label + " selects " + expected + " (actual " + player.ReviewedAnimation + ").");
            var parts = (Renderer[])Get(player, "proceduralBodyRenderers");
            Require(parts.Length > 0 && parts.All(p => !p || !p.enabled), label + " suppresses every procedural body part.");
            var movementTrail = (TrailRenderer)Get(player, "movementTrail");
            Require(!movementTrail.enabled && !movementTrail.emitting, label + " suppresses the old procedural movement trail.");
            var spearVisual = (Transform)Get(player.Spear, "spearVisualRoot");
            if (player.Spear.State == SpearState.Held)
                Require(spearVisual.gameObject.activeSelf != player.ReviewedSpriteContainsSpear,
                    label + (player.ReviewedSpriteContainsSpear
                        ? " hides the duplicate held spear."
                        : " keeps the separate held spear visible for weapon-free body art."));
            if (ClipIds.Contains(expected)) Covered.Add(expected);
        }

        private static void Refresh(MagneticSpearPlayer player)
        {
            var body = player.GetComponent<Rigidbody2D>(); var capsule = player.GetComponent<CapsuleCollider2D>();
            var position = player.transform.position; var rotation = player.transform.rotation; var scale = player.transform.localScale;
            var velocity = body.linearVelocity; var gravity = body.gravityScale; var simulated = body.simulated;
            var size = capsule.size; var offset = capsule.offset; var constraints = body.constraints;
            Call(player, "UpdateReviewedSprites", 0f);
            if (player.transform.position != position || player.transform.rotation != rotation || player.transform.localScale != scale ||
                body.linearVelocity != velocity || body.gravityScale != gravity || body.simulated != simulated || body.constraints != constraints ||
                capsule.size != size || capsule.offset != offset)
                throw new InvalidOperationException("Sprite rendering changed fixture position, velocity, gravity, simulation or collider.");
        }

        private static string Snapshot(MagneticSpearPlayer live, MagneticGameManager manager)
        {
            var values = new List<string>
            {
                live.transform.position.ToString("R"), live.transform.rotation.ToString("R"), live.transform.localScale.ToString("R"),
                live.Velocity.ToString("R"), live.Health.ToString(), live.enabled.ToString(), live.Spear.State.ToString(),
                manager.CurrentCheckpointPosition.ToString("R"), manager.IsPaused.ToString(), manager.TitleScreenActive.ToString(),
                Time.timeScale.ToString("R"), Time.fixedDeltaTime.ToString("R"), Time.maximumDeltaTime.ToString("R"),
                Physics2D.gravity.ToString("R"), Physics2D.simulationMode.ToString(), Physics2D.autoSyncTransforms.ToString(),
                Physics2D.queriesHitTriggers.ToString(), JsonUtility.ToJson(live.MovementSettings), JsonUtility.ToJson(live.CombatSettings),
                File.ReadAllText("ProjectSettings/InputManager.asset"), File.ReadAllText("ProjectSettings/ProjectSettings.asset")
            };
            foreach (var field in new[] { "inputEnabled", "debugMoveOverride", "debugMoveInput", "debugPull", "chargingAttack", "attackBuffered", "chargeTimer", "attackCooldown" })
                values.Add(field + "=" + Get(live, field));
            var body = live.GetComponent<Rigidbody2D>(); values.Add(body.simulated + ":" + body.gravityScale.ToString("R") + ":" + body.constraints);
            return string.Join("\n", values);
        }

        private static void Capture(string file)
        {
            var cameraHost = new GameObject("Reviewed v14 isolated capture camera");
            var target = new RenderTexture(640, 512, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null; var previous = RenderTexture.active;
            try
            {
                var camera = cameraHost.AddComponent<Camera>(); camera.enabled = false; camera.orthographic = true;
                camera.orthographicSize = 512f / 96f * .5f; camera.transform.position = Origin + new Vector3(0f, 1.35f, -10f);
                camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.055f, .065f, .085f, 1f);
                camera.cullingMask = 1 << 31; camera.allowHDR = false; camera.allowMSAA = false; camera.targetTexture = target;
                camera.Render(); RenderTexture.active = target;
                image = new Texture2D(640, 512, TextureFormat.RGBA32, false); image.ReadPixels(new Rect(0, 0, 640, 512), 0, 0); image.Apply();
                var path = Path.Combine(Output, file); File.WriteAllBytes(path, image.EncodeToPNG()); Captures.Add(path);
            }
            finally
            {
                RenderTexture.active = previous; if (image) Object.DestroyImmediate(image);
                target.Release(); Object.DestroyImmediate(target); Object.DestroyImmediate(cameraHost);
            }
        }

        private static void Layer(Transform root) { root.gameObject.layer = 31; foreach (Transform child in root) Layer(child); }
        private static bool Near(float a, float b) => Mathf.Abs(a - b) < .0001f;
        private static void Require(bool condition, string label) { if (!condition) throw new InvalidOperationException(label); Results.Add("PASS: " + label); }
        private static object Get(object target, string field) => target.GetType().GetField(field, Members)?.GetValue(target) ?? throw new MissingFieldException(target.GetType().Name, field);
        private static void Set(object target, string field, object value)
        {
            var member = target.GetType().GetField(field, Members) ?? throw new MissingFieldException(target.GetType().Name, field); member.SetValue(target, value);
        }
        private static void Call(object target, string method, params object[] args)
        {
            var member = target.GetType().GetMethod(method, Members) ?? throw new MissingMethodException(target.GetType().Name, method); member.Invoke(target, args);
        }
    }
}
