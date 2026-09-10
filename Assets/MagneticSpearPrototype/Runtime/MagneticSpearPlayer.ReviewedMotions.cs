using UnityEngine;

namespace MagneticSpearPrototype
{
    // The v14 library is additive: the original idle/run/jump/death art remains
    // in its own library. These timers select artwork; they never gate gameplay.
    public sealed partial class MagneticSpearPlayer
    {
        private ReviewedCharacterLibrary reviewedMotionLibrary;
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
        public bool ReviewedSpriteContainsSpear => UsesReviewedSprite;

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
            InterruptReviewedRecovery();
            visualAttackTimer = 0f;
            reviewedAirJumpAge = reviewedTakeoffAge = -1f;
            reviewedDashGrounded = grounded;
            reviewedDashFacing = Velocity.x < 0f ? -1f : 1f;
            reviewedPendingLanding = "land_dash";
        }

        internal void NotifyReviewedWallKick(int wallSide)
        {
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
            var clip = reviewedMotionLibrary ? reviewedMotionLibrary.FindClip(id) : null;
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
            // The active action drawings contain a spear. Keep the unarmed
            // body while the real spear is away, including magnetic travel.
            return id != null && holdingSpear && reviewedMotionLibrary.FindClip(id) != null;
        }

        private Vector3 ReviewedMotionOffset()
        {
            if (reviewedClip.alignmentMode == "foot") return Vector3.zero;
            if (reviewedClip.alignmentMode == "hand")
                return new Vector3(reviewedRenderer.flipX ? -.35f : .35f, 1.65f, 0f);
            return new Vector3(0f, .85f, 0f);
        }

    }
}
