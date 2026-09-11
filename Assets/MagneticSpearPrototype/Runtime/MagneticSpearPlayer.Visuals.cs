using UnityEngine;

namespace MagneticSpearPrototype
{
    public enum FoundryPlayerVisualPose
    {
        Idle, Run, Rise, Fall, Throw, Approach, Brake, Ready, Swing, Attack, Windup, Land, Dash,
        WallHold, WallClimb, WallSlide
    }

    // Only runtime mesh transforms live here. Never writes the Rigidbody2D,
    // collision capsule, gameplay aim, attack timing or traversal state.
    public sealed partial class MagneticSpearPlayer
    {
        private const float VisualAttackDuration = 0.24f;
        private const float VisualThrowDuration = 0.18f;
        private readonly Transform[] visualLimbSegments = new Transform[8];
        private Transform visualWrist;
        private Transform visualFrontBoot;
        private Transform visualBackBoot;
        private float visualThrowTimer;
        private float visualAttackTimer;
        private float visualBrakeTimer;
        private float visualLandTimer;
        private float visualWallClimbPhase;
        private Vector2 visualActionDirection = Vector2.right;
        private bool visualPoseInitialized;

        public FoundryPlayerVisualPose CurrentVisualPose { get; private set; }
        public int VisualLimbSegmentCount => visualLimbSegments[0] != null ? visualLimbSegments.Length : 0;
        public bool VisualAimGuideVisible => spear != null && spear.VisualAimGuideVisible;
        public float VisualTetherWidth => magneticLine != null && magneticLine.enabled ? magneticLine.startWidth : 0f;
        internal float VisualAttackStrength => visualAttackTimer > 0f
            ? Mathf.Sin((1f - visualAttackTimer / VisualAttackDuration) * Mathf.PI) : 0f;

        internal void NotifySpearVisualThrow(Vector2 direction)
        {
            if (playerEffects) playerEffects.StopAttack();
            CancelActiveAttack();
            visualThrowTimer = VisualThrowDuration;
            visualActionDirection = direction.sqrMagnitude > 0.001f ? direction.normalized : aimDirection;
            SelectReviewedThrow(visualActionDirection);
        }

        private void ResetActionVisuals()
        {
            ResetReviewedSprites();
            visualThrowTimer = visualAttackTimer = visualBrakeTimer = visualLandTimer = 0f;
            visualWallClimbPhase = 0f;
            visualActionDirection = aimDirection;
            CurrentVisualPose = FoundryPlayerVisualPose.Idle;
            visualPoseInitialized = false;
            if (visualRoot != null)
            {
                visualRoot.localPosition = Vector3.zero;
                visualRoot.localRotation = Quaternion.identity;
                visualRoot.localScale = new Vector3(aimDirection.x < 0f ? -1f : 1f, 1f, 1f);
            }
            if (magneticLine != null) magneticLine.enabled = false;
        }

        private void OnDisable()
        {
            if (playerEffects) playerEffects.Clear();
            CancelActiveAttack();
            ResetActionVisuals();
            if (movementTrail != null)
            {
                movementTrail.emitting = false;
                movementTrail.Clear();
            }
        }

        private void BuildArticulatedLimbs()
        {
            var darkLeg = new Color(0.065f, 0.09f, 0.14f);
            var rearLeg = new Color(0.10f, 0.14f, 0.20f);
            var jacket = new Color(0.85f, 0.87f, 0.91f);
            var rearSleeve = new Color(0.48f, 0.56f, 0.64f);
            visualLimbSegments[0] = MakeLimb("Rear Thigh", rearLeg, 19);
            visualLimbSegments[1] = MakeLimb("Rear Shin", rearLeg, 19);
            visualLimbSegments[2] = MakeLimb("Front Thigh", darkLeg, 21);
            visualLimbSegments[3] = MakeLimb("Front Shin", darkLeg, 21);
            visualLimbSegments[4] = MakeLimb("Rear Upper Sleeve", rearSleeve, 21);
            visualLimbSegments[5] = MakeLimb("Rear Forearm", rearSleeve, 21);
            visualLimbSegments[6] = MakeLimb("Front Upper Sleeve", jacket, 24);
            visualLimbSegments[7] = MakeLimb("Front Forearm", jacket, 24);
            visualBackBoot = PrototypeShapeFactory.Box(visualRoot, "Rear Utility Boot", Vector2.zero,
                new Vector2(0.29f, 0.15f), rearLeg, 20).transform;
            visualFrontBoot = PrototypeShapeFactory.Box(visualRoot, "Front Utility Boot", Vector2.zero,
                new Vector2(0.31f, 0.16f), darkLeg, 22).transform;
            visualRoot.gameObject.AddComponent<FoundryPlayerReadability>();
            ResetActionVisuals();
        }

        private Transform MakeLimb(string name, Color color, int order)
        {
            var limb = PrototypeShapeFactory.Box(visualRoot, name, Vector2.zero,
                new Vector2(0.2f, 0.4f), color, order).transform;
            limb.localPosition = Vector3.zero;
            return limb;
        }

        private FoundryPlayerVisualPose SelectVisualPose()
        {
            if (dashTimer > 0f) return FoundryPlayerVisualPose.Dash;
            if (visualAttackTimer > 0f) return FoundryPlayerVisualPose.Attack;
            if (visualThrowTimer > 0f) return FoundryPlayerVisualPose.Throw;
            if (traversal != null && traversal.IsAutoApproaching) return FoundryPlayerVisualPose.Approach;
            if (visualBrakeTimer > 0f && HasTraversalTether && Velocity.magnitude < 5f)
                return FoundryPlayerVisualPose.Brake;
            if (chargingAttack) return FoundryPlayerVisualPose.Windup;
            if (traversal != null && traversal.IsWallClinging)
                return traversal.IsWallClimbing && Mathf.Abs(Velocity.y) > 0.08f
                    ? FoundryPlayerVisualPose.WallClimb : FoundryPlayerVisualPose.WallHold;
            if (traversal != null && traversal.IsWallSliding) return FoundryPlayerVisualPose.WallSlide;
            if (grounded && visualLandTimer > 0f) return FoundryPlayerVisualPose.Land;
            if (HasTraversalTether && !grounded) return FoundryPlayerVisualPose.Swing;
            if (!grounded) return Velocity.y > 1f ? FoundryPlayerVisualPose.Rise : FoundryPlayerVisualPose.Fall;
            return Mathf.Abs(Velocity.x) > 0.6f ? FoundryPlayerVisualPose.Run : FoundryPlayerVisualPose.Idle;
        }

        private void AnimateActionPoseVisuals()
        {
            if (visualRoot == null || body == null || visualLimbSegments[0] == null) return;
            var delta = Time.deltaTime;
            visualThrowTimer = Mathf.Max(0f, visualThrowTimer - delta);
            visualAttackTimer = Mathf.Max(0f, visualAttackTimer - delta);
            visualBrakeTimer = Mathf.Max(0f, visualBrakeTimer - delta);
            visualLandTimer = Mathf.Max(0f, visualLandTimer - delta);
            CurrentVisualPose = SelectVisualPose();

            var pose = CurrentVisualPose;
            var wallPose = pose is FoundryPlayerVisualPose.WallHold or FoundryPlayerVisualPose.WallClimb or
                FoundryPlayerVisualPose.WallSlide;
            var action = pose is FoundryPlayerVisualPose.Throw or FoundryPlayerVisualPose.Attack;
            var direction = action ? visualActionDirection : aimDirection;
            if ((pose is FoundryPlayerVisualPose.Approach or FoundryPlayerVisualPose.Swing) && spear != null)
                direction = (spear.AnchorPosition - CorePosition).normalized;
            var facing = direction.x < -0.02f ? -1f : direction.x > 0.02f ? 1f : Mathf.Sign(visualRoot.localScale.x);
            // Turn the mesh toward its actual support; aim and the spear catch
            // point keep their gameplay direction, including when aiming away.
            if (wallPose && traversal != null && traversal.WallSide != 0) facing = traversal.WallSide;
            var localAim = new Vector2(direction.x * facing, direction.y).normalized;
            var speed = Mathf.Clamp01(Mathf.Abs(Velocity.x) / Mathf.Max(0.001f, MovementSettings.RunSpeed));
            var beat = Mathf.Floor(Time.time * 12f) / 12f * 20f;
            var stride = Mathf.Sin(beat) * 0.31f * speed;
            var blend = visualPoseInitialized ? 1f - Mathf.Exp(-24f * delta) : 1f;

            var frontKnee = new Vector2(0.18f, 0.43f);
            var backKnee = new Vector2(-0.16f, 0.43f);
            var frontFoot = new Vector2(0.22f, 0.09f);
            var backFoot = new Vector2(-0.22f, 0.09f);
            var frontHand = new Vector2(0.48f, 1.08f);
            var backHand = new Vector2(-0.30f, 0.98f);
            var frontElbow = new Vector2(0.40f, 1.12f);
            var backElbow = new Vector2(-0.39f, 1.15f);
            var lean = -Velocity.x * facing * 0.3f;
            var squash = 1f;
            var bob = 0f;

            switch (pose)
            {
                case FoundryPlayerVisualPose.Run:
                    frontKnee.x += stride * 0.65f;
                    backKnee.x -= stride * 0.65f;
                    frontFoot = new Vector2(0.10f + stride, 0.09f + Mathf.Max(0f, -Mathf.Cos(beat)) * 0.16f * speed);
                    backFoot = new Vector2(-0.10f - stride, 0.09f + Mathf.Max(0f, Mathf.Cos(beat)) * 0.16f * speed);
                    backHand += new Vector2(-stride * 0.65f, Mathf.Abs(stride) * 0.28f);
                    bob = Mathf.Abs(Mathf.Cos(beat)) * 0.03f * speed;
                    break;
                case FoundryPlayerVisualPose.Rise:
                    frontKnee = new Vector2(0.34f, 0.68f);
                    frontFoot = new Vector2(0.03f, 0.42f);
                    backKnee = new Vector2(-0.24f, 0.43f);
                    backFoot = new Vector2(-0.39f, 0.16f);
                    backHand = new Vector2(-0.43f, 1.37f);
                    squash = 1.04f;
                    break;
                case FoundryPlayerVisualPose.Fall:
                    frontKnee = new Vector2(0.27f, 0.49f);
                    frontFoot = new Vector2(0.36f, 0.15f);
                    backFoot = new Vector2(-0.36f, 0.26f);
                    backHand = new Vector2(-0.55f, 1.37f);
                    break;
                case FoundryPlayerVisualPose.Throw:
                    frontHand = new Vector2(0.22f, 1.25f) + localAim * 0.78f;
                    frontElbow = new Vector2(0.24f, 1.25f) + localAim * 0.37f;
                    backHand = new Vector2(-0.46f, 1.15f) - localAim * 0.08f;
                    lean = -localAim.x * 11f;
                    break;
                case FoundryPlayerVisualPose.Approach:
                case FoundryPlayerVisualPose.Swing:
                    frontHand = new Vector2(0.18f, 1.20f) + localAim * 0.57f;
                    frontElbow = new Vector2(0.20f, 1.20f) + localAim * 0.29f;
                    backHand = new Vector2(-0.27f, 1.06f) - localAim * 0.23f;
                    frontKnee = new Vector2(0.27f - localAim.x * 0.18f, 0.58f);
                    frontFoot = new Vector2(-0.12f - localAim.x * 0.36f, 0.32f);
                    backKnee = new Vector2(-0.25f - localAim.x * 0.1f, 0.52f);
                    backFoot = new Vector2(-0.45f - localAim.x * 0.27f, 0.18f);
                    lean = -localAim.x * 21f;
                    break;
                case FoundryPlayerVisualPose.Brake:
                case FoundryPlayerVisualPose.Ready:
                    frontKnee = new Vector2(0.42f, 0.64f);
                    frontFoot = new Vector2(0.28f, 0.30f);
                    backKnee = new Vector2(-0.28f, 0.51f);
                    backFoot = new Vector2(-0.37f, 0.22f);
                    frontHand = new Vector2(0.52f, 1.34f);
                    backHand = new Vector2(-0.33f, 1.29f);
                    lean = pose == FoundryPlayerVisualPose.Brake ? 10f : 3f;
                    squash = pose == FoundryPlayerVisualPose.Brake ? 0.94f : 0.98f;
                    break;
                case FoundryPlayerVisualPose.Attack:
                    var strike = VisualAttackStrength;
                    frontHand = new Vector2(0.22f, 1.20f) + localAim * (0.48f + strike * 0.43f);
                    frontElbow = new Vector2(0.23f, 1.19f) + localAim * (0.22f + strike * 0.22f);
                    backHand = new Vector2(-0.38f, 1.12f) - localAim * 0.15f;
                    frontKnee.x = 0.33f;
                    frontFoot.x = 0.43f;
                    backFoot.x = -0.37f;
                    lean = -15f * strike;
                    squash = 1f - strike * 0.04f;
                    break;
                case FoundryPlayerVisualPose.Windup:
                    frontHand = new Vector2(0.26f, 1.34f);
                    backHand = new Vector2(-0.30f, 1.32f);
                    lean = 7f;
                    squash = 0.96f;
                    break;
                case FoundryPlayerVisualPose.Land:
                    frontKnee = new Vector2(0.34f, 0.43f);
                    backKnee = new Vector2(-0.29f, 0.41f);
                    frontFoot.x = 0.38f;
                    backFoot.x = -0.36f;
                    backHand = new Vector2(-0.53f, 1.07f);
                    squash = 0.91f;
                    lean = -5f;
                    break;
                case FoundryPlayerVisualPose.Dash:
                    frontKnee = new Vector2(0.28f, 0.62f);
                    frontFoot = new Vector2(-0.22f, 0.42f);
                    backKnee = new Vector2(-0.38f, 0.43f);
                    backFoot = new Vector2(-0.68f, 0.24f);
                    backHand = new Vector2(-0.67f, 1.09f);
                    lean = -23f;
                    squash = 0.94f;
                    break;
                case FoundryPlayerVisualPose.WallHold:
                case FoundryPlayerVisualPose.WallClimb:
                case FoundryPlayerVisualPose.WallSlide:
                    // Signed physical travel reverses the limb cycle on descent
                    // and stops it when a ceiling blocks upward movement.
                    if (pose == FoundryPlayerVisualPose.WallClimb)
                        visualWallClimbPhase = Mathf.Repeat(visualWallClimbPhase + Velocity.y * delta * 5.5f,
                            Mathf.PI * 2f);
                    var wallStep = pose == FoundryPlayerVisualPose.WallClimb
                        ? Mathf.Sin(visualWallClimbPhase) : 0f;
                    var sliding = pose == FoundryPlayerVisualPose.WallSlide;
                    frontKnee = new Vector2(0.27f, 0.72f + wallStep * 0.10f);
                    frontFoot = new Vector2(0.20f, 0.40f + wallStep * 0.15f);
                    backKnee = new Vector2(-0.06f, 0.59f - wallStep * 0.10f);
                    backFoot = new Vector2(0.18f, 0.20f - wallStep * 0.14f);
                    backElbow = new Vector2(0.03f, 1.49f + wallStep * 0.08f);
                    backHand = new Vector2(0.35f, 1.69f + wallStep * 0.12f);
                    frontElbow = new Vector2(0.08f, 1.16f);
                    frontHand = new Vector2(0.35f, 1.38f);
                    lean = sliding ? 5f : -4f;
                    if (sliding)
                    {
                        frontKnee.y = 0.59f;
                        frontFoot.y = 0.27f;
                        backKnee = new Vector2(-0.16f, 0.38f);
                        backFoot = new Vector2(0.15f, 0.08f);
                        backElbow.y = 1.52f;
                        backHand.y = 1.78f;
                    }
                    break;
            }

            var scale = visualRoot.localScale;
            visualRoot.localScale = new Vector3(facing * Mathf.Lerp(Mathf.Abs(scale.x), 1f, blend),
                Mathf.Lerp(scale.y, squash, blend), 1f);
            visualRoot.localPosition = Vector3.Lerp(visualRoot.localPosition, new Vector3(0f, bob, 0f), blend);
            torso.localRotation = Quaternion.Slerp(torso.localRotation, Quaternion.Euler(0f, 0f, lean), blend);
            ponytail.localRotation = Quaternion.Slerp(ponytail.localRotation, Quaternion.Euler(0f, 0f,
                Mathf.Clamp(Velocity.x * facing * 2.2f - Velocity.y * 0.7f, -32f, 32f)), blend);

            // Keep the gripping hand attached to the unchanged gameplay catch
            // point when carrying the spear; the other arm supplies anticipation.
            if (spear != null && spear.State == SpearState.Held &&
                pose is not FoundryPlayerVisualPose.Attack and not FoundryPlayerVisualPose.Windup)
                frontHand = visualRoot.InverseTransformPoint(CatchPoint);

            SetVisualSegment(0, new Vector2(-0.13f, 0.81f), backKnee, 0.21f, blend);
            SetVisualSegment(1, backKnee, backFoot, 0.18f, blend);
            SetVisualSegment(2, new Vector2(0.13f, 0.81f), frontKnee, 0.23f, blend);
            SetVisualSegment(3, frontKnee, frontFoot, 0.19f, blend);
            SetVisualSegment(4, new Vector2(-0.27f, 1.29f), backElbow, 0.20f, blend);
            SetVisualSegment(5, backElbow, backHand, 0.17f, blend);
            SetVisualSegment(6, new Vector2(0.25f, 1.29f), frontElbow, 0.21f, blend);
            SetVisualSegment(7, frontElbow, frontHand, 0.17f, blend);
            visualWrist.localPosition = Vector3.Lerp(visualWrist.localPosition, frontHand, blend);
            visualFrontBoot.localPosition = Vector3.Lerp(visualFrontBoot.localPosition, frontFoot + Vector2.right * 0.05f, blend);
            visualBackBoot.localPosition = Vector3.Lerp(visualBackBoot.localPosition, backFoot + Vector2.right * 0.05f, blend);
            var accelerated = IsPulling || (traversal != null && traversal.IsAutoApproaching);
            movementTrail.emitting = accelerated || dashTimer > 0f || Velocity.magnitude > 11f;
            PrototypeShapeFactory.SetColor(coreRenderer, accelerated
                ? new Color(0.25f, 1f, 0.88f) : new Color(0.24f, 0.77f, 1f));
            visualPoseInitialized = true;
        }

        private void SetVisualSegment(int index, Vector2 from, Vector2 to, float width, float blend)
        {
            var limb = visualLimbSegments[index];
            var offset = to - from;
            limb.localPosition = Vector3.Lerp(limb.localPosition, (from + to) * 0.5f, blend);
            limb.localRotation = Quaternion.Slerp(limb.localRotation,
                Quaternion.Euler(0f, 0f, Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg - 90f), blend);
            limb.localScale = Vector3.Lerp(limb.localScale,
                new Vector3(width, Mathf.Max(0.08f, offset.magnitude + width * 0.15f), 1f), blend);
        }
    }
}
