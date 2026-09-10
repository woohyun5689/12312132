using UnityEngine;

namespace MagneticSpearPrototype
{
    // The reviewed art supplies presentation only. Physics and damage never wait
    // for a frame or for the end of a clip.
    public sealed partial class MagneticSpearPlayer
    {
        private ReviewedCharacterLibrary reviewedLibrary;
        private SpriteRenderer reviewedRenderer;
        private Renderer[] proceduralBodyRenderers;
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
            if (!reviewedLibrary) return;
            var child = new GameObject("Reviewed Character Sprites");
            child.transform.SetParent(transform, false);
            reviewedRenderer = child.AddComponent<SpriteRenderer>();
            reviewedRenderer.sortingOrder = 24;
            reviewedRenderer.sprite = reviewedLibrary.FindSprite("idle_00");
            proceduralBodyRenderers = visualRoot.GetComponentsInChildren<Renderer>(true);
            UpdateReviewedSprites(0f);
        }

        private void LateUpdate()
        {
            if (reviewedRenderer) UpdateReviewedSprites(Time.deltaTime);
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
            var pose = SelectVisualPose();
            bool holdingSpear = spear == null || spear.State == SpearState.Held;
            // Every ordinary mouse press enters charge preparation, even a short
            // click. Keep that entire attack path in the same sprite renderer.
            bool heldAttack = holdingSpear && (chargingAttack || attackBuffered || visualAttackTimer > 0f);
            bool motionSupported = TrySelectReviewedMotion(out var motionId, out var motionAge);
            // The new action set extends the original library; unrelated basic
            // weaponless locomotion still uses its existing articulated body.
            bool supported = motionSupported || dead || heldAttack || (holdingSpear &&
                (pose is FoundryPlayerVisualPose.Idle or FoundryPlayerVisualPose.Run or
                 FoundryPlayerVisualPose.Rise or FoundryPlayerVisualPose.Fall or
                 FoundryPlayerVisualPose.Land or FoundryPlayerVisualPose.Attack));
            reviewedRenderer.enabled = supported;
            if (proceduralBodyRenderers != null)
                foreach (var part in proceduralBodyRenderers)
                    if (part) part.enabled = !supported;
            if (movementTrail)
            {
                movementTrail.enabled = !supported;
                if (supported)
                {
                    movementTrail.emitting = false;
                    movementTrail.Clear();
                }
            }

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
            else if (visualAttackTimer > 0f)
            { clipId = "attack"; explicitAge = VisualAttackDuration - visualAttackTimer; }
            else if ((chargingAttack || attackBuffered) && holdingSpear)
                clipId = "attack_windup";
            else if (!grounded)
                clipId = Mathf.Abs(Velocity.y) <= 1f ? "jump_apex" : Velocity.y > 0f ? "jump_rise" : "jump_fall";
            else if (visualLandTimer > 0f)
            { clipId = "jump_land"; explicitAge = .16f - visualLandTimer; }
            else clipId = Mathf.Abs(Velocity.x) > .6f ? "run" : "idle";

            if (reviewedClipId != clipId)
            {
                reviewedClipId = clipId;
                reviewedClip = motionSupported ? reviewedMotionLibrary.FindClip(clipId) : reviewedLibrary.FindClip(clipId);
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
            float facing = visualAttackTimer > 0f ? visualActionDirection.x : aimDirection.x;
            if (motionSupported)
            {
                if (clipId == "wall_kick") facing = reviewedWallKickFacing;
                else if (clipId.StartsWith("wall_", System.StringComparison.Ordinal) && traversal.WallSide != 0)
                    facing = traversal.WallSide;
                else if (clipId.StartsWith("dash_", System.StringComparison.Ordinal)) facing = reviewedDashFacing;
                // This landing row is authored facing left; the others face right.
                if (clipId == "land_wall") facing = -facing;
            }
            if (Mathf.Abs(facing) > .02f && !dead) reviewedRenderer.flipX = facing < 0f;
            // No procedural lean, squash, bob or interpolation on the pixel art.
            reviewedRenderer.transform.localPosition = motionSupported ? ReviewedMotionOffset() : Vector3.zero;
            reviewedRenderer.transform.localRotation = Quaternion.identity;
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
