using UnityEngine;

namespace MagneticSpearPrototype
{
    // The reviewed art supplies presentation only. Physics and damage never wait
    // for a frame or for the end of a clip.
    public sealed partial class MagneticSpearPlayer
    {
        private ReviewedCharacterLibrary reviewedLibrary;
        private SpriteRenderer reviewedRenderer;
        private ReviewedCharacterLibrary.Clip reviewedClip;
        private float reviewedClipTime;
        private float reviewedAirJumpAge = -1f;
        private float reviewedTakeoffAge = -1f;
        private float reviewedDeathAge;
        private bool reviewedDeathStarted;
        private string reviewedClipId;

        public bool UsesReviewedSprite => reviewedRenderer != null && reviewedRenderer.enabled;
        public string ReviewedSpriteFrame => UsesReviewedSprite && reviewedRenderer.sprite
            ? reviewedRenderer.sprite.name : null;
        public string ReviewedAnimation => UsesReviewedSprite ? reviewedClipId : "procedural_fallback";
        public bool HasReviewedSpriteLibrary => reviewedLibrary != null;
        public int ReviewedAirJumpEffectCount { get; private set; }

        private void BuildReviewedSprites()
        {
            reviewedLibrary = Resources.Load<ReviewedCharacterLibrary>(ReviewedCharacterLibrary.ResourcePath);
            reviewedMotionLibrary = Resources.Load<ReviewedCharacterLibrary>("ReviewedCharacterV14/CharacterLibrary");
            BuildReviewedDashPoses();
            BuildReviewedTraversalClips();
            BuildReviewedThrowClips();
            BuildReviewedUnarmedClips();
            if (!reviewedLibrary) return;
            var child = new GameObject("Reviewed Character Sprites");
            child.transform.SetParent(transform, false);
            reviewedRenderer = child.AddComponent<SpriteRenderer>();
            reviewedRenderer.sortingOrder = 24;
            reviewedRenderer.sprite = reviewedLibrary.FindSprite("idle_00");
            // Once sprite art is available, no action transition may reveal the
            // obsolete geometric body. Tether and effects live outside this root.
            visualRoot.gameObject.SetActive(false);
            BuildDashAfterimages();
            UpdateReviewedSprites(0f);
        }

        private void LateUpdate()
        {
            if (reviewedRenderer) UpdateReviewedSprites(Time.deltaTime);
            // Capture after selection, mirroring and rotation of the actual frame.
            UpdateDashAfterimages(Time.deltaTime);
        }

        private void NotifyReviewedJump(bool airJump)
        {
            InterruptReviewedRecovery();
            if (!airJump) reviewedPendingLanding = null;
            // A newer jump replaces the previous strike pose; the strike's
            // damage and cooldown have already been resolved independently.
            visualAttackTimer = 0f;
            reviewedTakeoffAge = airJump ? -1f : 0f;
            reviewedAirJumpAge = airJump ? 0f : -1f;
            if (airJump)
            {
                ReviewedDoubleJumpImpact.Spawn(transform.position, aimDirection.x < 0f);
                ReviewedAirJumpEffectCount++;
            }
            // Render the first pose on the impulse frame, including a short frame
            // whose entire duration could otherwise elapse before LateUpdate.
            if (reviewedRenderer) UpdateReviewedSprites(0f);
        }

        private void NotifyReviewedDamage()
        {
            InterruptReviewedRecovery();
            visualAttackTimer = 0f;
            reviewedDamageAge = 0f;
            reviewedDamageGrounded = grounded;
            reviewedPendingLanding = "knockback_land";
            reviewedAirJumpAge = reviewedTakeoffAge = -1f;
            if (Health <= 0)
            {
                reviewedDeathStarted = true;
                reviewedDeathAge = 0f;
            }
            if (reviewedRenderer) UpdateReviewedSprites(0f);
        }

        private void ResetReviewedSprites()
        {
            dashAfterimages?.Clear();
            ResetReviewedMotions();
            reviewedAirJumpAge = reviewedTakeoffAge = -1f;
            reviewedDeathAge = reviewedClipTime = 0f;
            reviewedDeathStarted = false;
            reviewedClipId = null;
            reviewedClip = null;
            if (reviewedRenderer) reviewedRenderer.color = Color.white;
        }

        private void UpdateReviewedSprites(float delta)
        {
            if (!reviewedLibrary || !reviewedRenderer) return;
            ObserveReviewedMotions();
            bool dead = Health <= 0;
            if (dead && !reviewedDeathStarted)
            {
                reviewedDeathStarted = true;
                reviewedDeathAge = 0f;
            }
            bool holdingSpear = spear == null || spear.State == SpearState.Held;
            bool motionSupported = TrySelectReviewedMotion(out var motionId, out var motionAge);
            string clipId;
            float explicitAge = -1f;
            if (dead) { clipId = "death"; explicitAge = reviewedDeathAge; }
            else if (MagneticGameManager.Instance && MagneticGameManager.Instance.TitleScreenActive)
                clipId = "idle";
            else if (motionSupported) { clipId = motionId; explicitAge = motionAge; }
            else if (!grounded && reviewedAirJumpAge >= 0f && reviewedAirJumpAge < .18f)
            { clipId = "double_jump"; explicitAge = reviewedAirJumpAge; }
            else if (!grounded && reviewedTakeoffAge >= 0f && reviewedTakeoffAge < .06f)
            { clipId = "jump_start"; explicitAge = reviewedTakeoffAge; }
            else if (visualAttackTimer > 0f && holdingSpear)
            { clipId = "attack"; explicitAge = VisualAttackDuration - visualAttackTimer; }
            else if ((chargingAttack || attackBuffered) && holdingSpear)
                clipId = "attack_windup";
            else if (!grounded)
                clipId = Mathf.Abs(Velocity.y) <= 1f ? "jump_apex" : Velocity.y > 0f ? "jump_rise" : "jump_fall";
            else if (visualLandTimer > 0f)
            { clipId = "jump_land"; explicitAge = .16f - visualLandTimer; }
            else clipId = Mathf.Abs(Velocity.x) > .6f ? "run" : "idle";

            var selectedClip = motionSupported ? FindReviewedMotionClip(clipId) : reviewedLibrary.FindClip(clipId);
            // Brake/approach/recovery states without dedicated art still use
            // locomotion selected from the actual grounded state and velocity.
            var unarmedClip = !holdingSpear && !dead && !motionSupported
                ? FindReviewedUnarmedClip(clipId) : null;
            bool unarmedLocomotion = unarmedClip != null;
            if (unarmedLocomotion) selectedClip = unarmedClip;
            if (selectedClip == null && clipId != "attack_windup")
            {
                motionSupported = false;
                explicitAge = -1f;
                clipId = grounded ? "idle" : "jump_fall";
                unarmedClip = !holdingSpear ? FindReviewedUnarmedClip(clipId) : null;
                unarmedLocomotion = unarmedClip != null;
                selectedClip = unarmedClip ?? reviewedLibrary.FindClip(clipId);
            }
            reviewedRenderer.enabled = true;
            if (movementTrail)
            {
                movementTrail.enabled = false;
                movementTrail.emitting = false;
                movementTrail.Clear();
            }
            if (reviewedClipId != clipId || reviewedClip != selectedClip)
            {
                reviewedClipId = clipId;
                reviewedClip = selectedClip;
                reviewedClipTime = 0f;
            }
            if (clipId == "attack_windup")
            {
                // The original first attack frame is a ready pose. Hold it until
                // the real release; no invented anticipation delay or new pixels.
                reviewedRenderer.sprite = reviewedLibrary.FindSprite("attack_00");
            }
            else if (reviewedClip != null)
            {
                var frame = SampleReviewedClip(reviewedClip, explicitAge >= 0f ? explicitAge : reviewedClipTime);
                if (frame) reviewedRenderer.sprite = frame;
            }
            bool suppliedHang = reviewedRenderer.sprite && reviewedRenderer.sprite.name.StartsWith("wall_hang_", System.StringComparison.Ordinal);
            bool unarmedMovement = unarmedLocomotion || clipId == "magnetic_travel" || IsReviewedThrowClip(clipId) || (!holdingSpear && motionSupported &&
                (clipId == "wall_climb_up" || clipId == "wall_climb_down" || clipId == "wall_slide" ||
                 clipId == "dash_ground" || clipId == "dash_air" || clipId == "land_dash"));
            if (unarmedMovement && ReviewedTraversalSpriteGeometry.Supports(reviewedRenderer.sprite))
                reviewedRenderer.sprite = ReviewedTraversalSpriteGeometry.WithoutSpear(reviewedRenderer.sprite);
            reviewedBodyContainsSpear = !suppliedHang && !unarmedMovement;
            float facing = visualAttackTimer > 0f ? visualActionDirection.x : aimDirection.x;
            if (motionSupported)
            {
                if (IsReviewedThrowClip(clipId))
                    facing = reviewedThrowDirection.x;
                else if (clipId == "magnetic_travel" && spear != null)
                    facing = ReviewedTravelDirection().x;
                else if (clipId == "wall_kick") facing = reviewedWallKickFacing;
                else if (clipId.StartsWith("wall_", System.StringComparison.Ordinal) && traversal.WallSide != 0)
                    facing = traversal.WallSide;
                else if (clipId.StartsWith("dash_", System.StringComparison.Ordinal)) facing = reviewedDashFacing;
                // This landing row is authored facing left; the others face right.
                if (clipId == "land_wall") facing = -facing;
            }
            if (Mathf.Abs(facing) > .02f && !dead) reviewedRenderer.flipX = facing < 0f;
            // Rotate only the supplied travel drawing around its pelvis pivot.
            // Other clips reset to their authored rotation; physics stays upright.
            reviewedRenderer.transform.localPosition = motionSupported ? ReviewedMotionOffset() : Vector3.zero;
            reviewedRenderer.transform.localRotation = clipId == "magnetic_travel"
                ? ReviewedTravelRotation() : Quaternion.identity;
            reviewedRenderer.transform.localScale = Vector3.one;
            spear?.SetReviewedBodyVisible(ReviewedSpriteContainsSpear);
            reviewedRenderer.color = !dead && invulnerabilityTimer > 0f &&
                Mathf.FloorToInt(invulnerabilityTimer / .08f) % 2 == 0
                ? new Color(1f, .55f, .45f, 1f) : Color.white;

            float runRate = clipId == "run" ? Mathf.Clamp(Mathf.Abs(Velocity.x) /
                Mathf.Max(.01f, MovementSettings.RunSpeed), .25f, 1.6f) : 1f;
            reviewedClipTime += delta * runRate;
            AdvanceReviewedMotions(delta);
            if (reviewedAirJumpAge >= 0f) reviewedAirJumpAge += delta;
            if (reviewedTakeoffAge >= 0f) reviewedTakeoffAge += delta;
            // Respawn uses a 550ms real-time delay. Match it through hit-stop,
            // while the actual pause menu still freezes the corpse animation.
            if (dead && delta > 0f && (!MagneticGameManager.Instance || !MagneticGameManager.Instance.IsPaused))
                reviewedDeathAge += Time.unscaledDeltaTime;
            if (grounded) reviewedAirJumpAge = reviewedTakeoffAge = -1f;
        }

        public static Sprite SampleReviewedClip(ReviewedCharacterLibrary.Clip clip, float age)
        {
            if (clip == null || clip.frames == null || clip.frames.Length == 0) return null;
            float duration = 0f;
            foreach (var frame in clip.frames) duration += frame.durationSeconds;
            float time = Mathf.Max(0f, age);
            if (clip.loop && duration > 0f) time %= duration;
            foreach (var frame in clip.frames)
            {
                if (time < frame.durationSeconds) return frame.sprite;
                time -= frame.durationSeconds;
            }
            return clip.frames[clip.frames.Length - 1].sprite;
        }
    }
}
