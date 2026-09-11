using UnityEngine;

namespace MagneticSpearPrototype
{
    // The v14 library is additive: the original idle/run/jump/death art remains
    // in its own library. These timers select artwork; they never gate gameplay.
    public sealed partial class MagneticSpearPlayer
    {
        private ReviewedCharacterLibrary reviewedMotionLibrary;
        private ReviewedCharacterLibrary reviewedTraversalLibrary;
        private ReviewedCharacterLibrary.Clip reviewedTravelClip;
        private ReviewedCharacterLibrary.Clip reviewedGroundDashPose;
        private ReviewedCharacterLibrary.Clip reviewedAirDashPose;
        private Sprite suppliedTravelSprite;
        private bool reviewedBodyContainsSpear;
        private bool reviewedDashGrounded;
        private float reviewedDashFacing = 1f;
        private float reviewedDamageAge = -1f;
        private bool reviewedDamageGrounded;
        private float reviewedWallKickAge = -1f;
        private float reviewedWallKickFacing = 1f;
        private float reviewedWallAge = -1f;
        private int reviewedWallSide;
        private float reviewedCancelAge = -1f;
        private float reviewedLandingAge = -1f;
        private float reviewedMaximumFallSpeed;
        private string reviewedLandingClip;
        private string reviewedPendingLanding;
        private string reviewedAttackMotion;

        public bool HasReviewedMotionLibrary => reviewedMotionLibrary != null;
        public bool ReviewedSpriteContainsSpear => UsesReviewedSprite && reviewedBodyContainsSpear;

        private void BuildReviewedDashPoses()
        {
            reviewedGroundDashPose = MakeReviewedDashPose("dash_ground");
            reviewedAirDashPose = MakeReviewedDashPose("dash_air");
        }

        private ReviewedCharacterLibrary.Clip MakeReviewedDashPose(string id)
        {
            var source = reviewedMotionLibrary ? reviewedMotionLibrary.FindClip(id) : null;
            if (source?.frames == null || source.frames.Length < 3 || !source.frames[2].sprite) return null;
            float duration = 0f;
            foreach (var frame in source.frames) duration += frame.durationSeconds;
            // Hold the extended movement pose throughout the physical dash.
            // Its timer still ends normally, immediately rejoining locomotion or
            // the existing landing clip. Preserve source art and alignment.
            return new ReviewedCharacterLibrary.Clip
            {
                id = id, alignmentMode = source.alignmentMode, loop = false,
                frames = new[] { new ReviewedCharacterLibrary.Frame
                    { sprite = source.frames[2].sprite, durationSeconds = duration } }
            };
        }

        private void BuildReviewedTraversalClips()
        {
            reviewedTraversalLibrary = Resources.Load<ReviewedCharacterLibrary>("ReviewedTraversal/CharacterLibrary");
            suppliedTravelSprite = Resources.Load<Sprite>("ReviewedTraversal/MagneticApproach");
            if (suppliedTravelSprite)
            {
                reviewedTravelClip = new ReviewedCharacterLibrary.Clip
                {
                    id = "magnetic_travel", alignmentMode = "pelvis", loop = true,
                    frames = new[] { new ReviewedCharacterLibrary.Frame
                        { sprite = suppliedTravelSprite, durationSeconds = .12f } }
                };
                return;
            }
            var dash = reviewedMotionLibrary ? reviewedMotionLibrary.FindClip("dash_air") : null;
            if (dash?.frames == null || dash.frames.Length < 4) return;
            // Reuse the airborne movement drawings and their authored timing.
            // A separate clip clock keeps them moving throughout magnetic travel.
            reviewedTravelClip = new ReviewedCharacterLibrary.Clip
            {
                id = "magnetic_travel", alignmentMode = "pelvis", loop = true,
                frames = new[] { dash.frames[1], dash.frames[2], dash.frames[3] }
            };
        }

        private ReviewedCharacterLibrary.Clip FindReviewedMotionClip(string id) =>
            id == "magnetic_travel" ? reviewedTravelClip :
            id == "dash_ground" && reviewedGroundDashPose != null ? reviewedGroundDashPose :
            id == "dash_air" && reviewedAirDashPose != null ? reviewedAirDashPose :
            FindReviewedThrowClip(id) ??
            (reviewedTraversalLibrary ? reviewedTraversalLibrary.FindClip(id) : null) ??
            (reviewedMotionLibrary ? reviewedMotionLibrary.FindClip(id) : null);

        private void ResetReviewedMotions()
        {
            reviewedDamageAge = reviewedWallKickAge = reviewedWallAge = -1f;
            reviewedCancelAge = reviewedLandingAge = -1f;
            reviewedMaximumFallSpeed = 0f;
            reviewedWallSide = 0;
            reviewedDashGrounded = false;
            reviewedLandingClip = reviewedPendingLanding = reviewedAttackMotion = null;
        }

        private void InterruptReviewedRecovery()
        {
            reviewedDamageAge = reviewedWallKickAge = reviewedCancelAge = reviewedLandingAge = -1f;
            if (reviewedPendingLanding == "knockback_land") reviewedPendingLanding = null;
        }

        private void NotifyReviewedDash()
        {
            CancelActiveAttack();
            InterruptReviewedRecovery();
            visualAttackTimer = 0f;
            reviewedAirJumpAge = reviewedTakeoffAge = -1f;
            reviewedDashGrounded = grounded;
            reviewedDashFacing = Velocity.x < 0f ? -1f : 1f;
            reviewedPendingLanding = "land_dash";
        }

        internal void NotifyReviewedWallKick(int wallSide)
        {
            CancelActiveAttack();
            InterruptReviewedRecovery();
            visualAttackTimer = 0f;
            reviewedAirJumpAge = reviewedTakeoffAge = -1f;
            reviewedWallKickAge = 0f;
            // The source animation starts against a right wall and turns left
            // during takeoff. Mirror the entire turn only for a left wall.
            reviewedWallKickFacing = wallSide;
            reviewedPendingLanding = "land_wall";
        }

        internal void NotifyReviewedRopeJump()
        {
            NotifyReviewedJump(false);
        }

        private void NotifyReviewedAttack(DamageKind kind)
        {
            InterruptReviewedRecovery();
            reviewedAttackMotion = kind == DamageKind.ChargedMelee
                ? grounded ? "heavy_ground" : "heavy_air"
                : !grounded ? aimDirection.y > .5f ? "air_attack_up"
                    : aimDirection.y < -.5f ? "air_attack_down" : "air_attack_side"
                : null;
            if (!grounded) reviewedPendingLanding = "land_attack";
        }

        private void NotifyReviewedChargeCancel()
        {
            if (chargingAttack && Health > 0) reviewedCancelAge = 0f;
        }

        private void NotifyReviewedLanding(float fallSpeed)
        {
            var speed = Mathf.Max(reviewedMaximumFallSpeed, Mathf.Max(0f, fallSpeed));
            Effects?.Landing(speed, reviewedPendingLanding == "land_attack");
            reviewedLandingClip = reviewedPendingLanding ?? (speed >= 12f ? "land_hard" : "land_soft");
            reviewedLandingAge = 0f;
            reviewedPendingLanding = null;
            reviewedMaximumFallSpeed = 0f;
            reviewedDamageAge = reviewedWallKickAge = -1f;
        }

        private void ObserveReviewedMotions()
        {
            if (!grounded) reviewedMaximumFallSpeed = Mathf.Max(reviewedMaximumFallSpeed, -Velocity.y);
            int side = traversal != null && traversal.IsWallClinging ? traversal.WallSide : 0;
            if (side != 0 && (reviewedWallAge < 0f || reviewedWallSide != side)) reviewedWallAge = 0f;
            else if (side == 0) reviewedWallAge = -1f;
            reviewedWallSide = side;
        }

        private void AdvanceReviewedMotions(float delta)
        {
            if (reviewedDamageAge >= 0f) reviewedDamageAge += delta;
            if (reviewedWallKickAge >= 0f) reviewedWallKickAge += delta;
            if (reviewedWallAge >= 0f) reviewedWallAge += delta;
            if (reviewedCancelAge >= 0f) reviewedCancelAge += delta;
            if (reviewedLandingAge >= 0f) reviewedLandingAge += delta;
        }

        private float ReviewedMotionDuration(string id)
        {
            var clip = FindReviewedMotionClip(id);
            float seconds = 0f;
            if (clip?.frames != null) foreach (var frame in clip.frames) seconds += frame.durationSeconds;
            return seconds;
        }

        private bool TrySelectReviewedMotion(out string id, out float age)
        {
            id = null; age = -1f;
            if (!reviewedMotionLibrary || Health <= 0 ||
                (MagneticGameManager.Instance && MagneticGameManager.Instance.TitleScreenActive)) return false;
            bool holdingSpear = spear == null || spear.State == SpearState.Held;
            // A new attack interrupts recovery, and dash remains visible while it
            // moves the body even if an older jump/landing timer is still alive.
            if (visualAttackTimer > 0f && reviewedAttackMotion != null)
            {
                id = reviewedAttackMotion;
                age = (1f - visualAttackTimer / VisualAttackDuration) * ReviewedMotionDuration(id);
            }
            else if (visualAttackTimer > 0f && holdingSpear) return false;
            else if (reviewedDamageAge >= 0f && reviewedDamageAge < .78f)
            {
                id = reviewedDamageAge < .36f
                    ? reviewedDamageGrounded ? "hurt_ground" : "hurt_air"
                    : reviewedDamageGrounded ? "knockback_ground" : "knockback_air";
                age = reviewedDamageAge < .36f ? reviewedDamageAge : reviewedDamageAge - .36f;
            }
            else if (dashTimer > 0f)
            {
                id = reviewedDashGrounded ? "dash_ground" : "dash_air";
                age = (1f - dashTimer / Mathf.Max(.001f, MovementSettings.DashDuration)) * ReviewedMotionDuration(id);
            }
            // The release keeps its throw pose. A flying spear alone never
            // changes the airborne player into the magnetic approach drawing.
            else if (visualThrowTimer > 0f)
            {
                id = reviewedThrowClipId;
                age = VisualThrowDuration - visualThrowTimer;
                if (FindReviewedThrowClip(id) == null) return false;
            }
            else if (reviewedTravelClip != null && IsMovingTowardReviewedAnchor())
                id = "magnetic_travel";
            else if (reviewedWallKickAge >= 0f && reviewedWallKickAge < ReviewedMotionDuration("wall_kick") && !grounded)
            { id = "wall_kick"; age = reviewedWallKickAge; }
            else if ((chargingAttack || attackBuffered) && holdingSpear)
            {
                id = grounded ? "charge_ground" : "charge_air";
                age = Mathf.Clamp01(chargeTimer / Mathf.Max(.001f, CombatSettings.ChargeTime)) * ReviewedMotionDuration(id);
            }
            else if (reviewedCancelAge >= 0f && reviewedCancelAge < ReviewedMotionDuration("charge_cancel"))
            { id = "charge_cancel"; age = reviewedCancelAge; }
            else if (traversal != null && traversal.IsWallClinging)
            {
                if (reviewedWallAge < ReviewedMotionDuration("wall_grab"))
                { id = "wall_grab"; age = reviewedWallAge; }
                else id = traversal.IsWallClimbing && Mathf.Abs(Velocity.y) > .08f
                    ? Velocity.y > 0f ? "wall_climb_up" : "wall_climb_down" : "wall_hold";
            }
            else if (traversal != null && traversal.IsWallSliding) id = "wall_slide";
            if (id == null && grounded && reviewedLandingAge >= 0f && reviewedLandingClip != null &&
                reviewedLandingAge < ReviewedMotionDuration(reviewedLandingClip))
            { id = reviewedLandingClip; age = reviewedLandingAge; }
            bool suppliedHang = (id == "wall_grab" || id == "wall_hold") && reviewedTraversalLibrary;
            bool clippedWallMotion = id == "wall_climb_up" || id == "wall_climb_down" || id == "wall_slide";
            bool unarmedDash = id == "dash_ground" || id == "dash_air" || id == "land_dash";
            return id != null && (holdingSpear || suppliedHang || clippedWallMotion || unarmedDash ||
                id == "magnetic_travel" || IsReviewedThrowClip(id)) &&
                FindReviewedMotionClip(id) != null;
        }

        private Vector3 ReviewedMotionOffset()
        {
            if (reviewedClip == null) return Vector3.zero;
            if (reviewedClip.alignmentMode == "foot") return Vector3.zero;
            if (reviewedClip.alignmentMode == "hand")
                return new Vector3(reviewedRenderer.flipX ? -.35f : .35f, 1.65f, 0f);
            return new Vector3(0f, .85f, 0f);
        }

        private bool IsMovingTowardReviewedAnchor()
        {
            if (spear == null || spear.State != SpearState.Anchored || traversal == null ||
                !traversal.HasRope || (!traversal.IsAutoApproaching && !IsPulling)) return false;
            var towardAnchor = spear.AnchorPosition - CorePosition;
            return towardAnchor.sqrMagnitude > .0001f &&
                   Vector2.Dot(Velocity, towardAnchor.normalized) > .1f;
        }

        private Vector2 ReviewedTravelDirection()
        {
            if (traversal != null && traversal.HasRope && spear != null)
                return spear.AnchorPosition - CorePosition;
            return Velocity.sqrMagnitude > .01f ? Velocity : aimDirection;
        }

        private Quaternion ReviewedTravelRotation()
        {
            if (!suppliedTravelSprite || reviewedRenderer.sprite != suppliedTravelSprite)
                return Quaternion.identity;
            var direction = ReviewedTravelDirection();
            if (direction.sqrMagnitude < .0001f) direction = aimDirection;
            // The supplied drawing already faces about 20 degrees upward.
            // Reflect that authored direction before rotating for a leftward throw,
            // so the character stays upright on either side, including vertical aim.
            float authoredAngle = reviewedRenderer.flipX ? 160f : 20f;
            float heading = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            return Quaternion.Euler(0f, 0f, Mathf.DeltaAngle(authoredAngle, heading));
        }

    }
}
