using UnityEngine;

namespace MagneticSpearPrototype
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody2D), typeof(CapsuleCollider2D))]
    public sealed class MagneticSpearTraversal2D : MonoBehaviour
    {
        [Header("Tether / release Q to swing, hold Q to reel")]
        [SerializeField, Min(0.1f)] private float minimumRopeLength = 0.65f;
        [SerializeField, Min(0f)] private float reelSpeed = 9f;
        [SerializeField, Min(0f)] private float swingAcceleration = 22f;
        [SerializeField, Min(1f)] private float maximumSwingSpeed = 28f;
        [SerializeField, Min(0f)] private float swingDrag = 0.045f;
        [SerializeField, Min(0f)] private float releaseMomentumTime = 0.45f;
        [SerializeField, Min(0f)] private float tetherJumpBoost = 14f;
        [Header("Walls / hold toward wall to cling")]
        [SerializeField, Min(0.01f)] private float wallProbeDistance = 0.16f;
        [SerializeField, Min(0f)] private float wallSlideSpeed = 2.5f;
        [SerializeField, Min(0f)] private float wallJumpHorizontalSpeed = 9f;
        [SerializeField, Min(0f)] private float wallReattachDelay = 0.24f;
        [SerializeField, Min(0f)] private float wallJumpControlLock = 0.18f;
        [SerializeField, Min(0f)] private float wallCoyoteTime = 0.12f;
        [Header("벽타기 / 벽 쪽 입력으로 붙은 뒤 W·S 또는 ↑·↓")]
        [SerializeField, Min(0f), InspectorName("벽 상승 속도 (m/s)")]
        private float wallClimbSpeed = 5.5f;
        [SerializeField, Min(0f), InspectorName("벽 하강 속도 (m/s)")]
        private float wallDescendSpeed = 4.5f;
        [SerializeField, Min(0.1f), InspectorName("벽타기 가속도 (m/s²)")]
        private float wallClimbAcceleration = 40f;

        private MagneticSpearPlayer owner;
        private MagneticSpearWeapon spear;
        private Rigidbody2D body;
        private CapsuleCollider2D capsule;
        private DistanceJoint2D rope;
        private readonly RaycastHit2D[] wallHits = new RaycastHit2D[12];
        private readonly RaycastHit2D[] approachHits = new RaycastHit2D[32];
        private Vector2 input;
        private bool grounded;
        private bool arrived;
        private bool reeling;
        private int wallSide;
        private int lastWallSide;
        private bool touchedNonClimbableWall;
        private float lastWallTime = -100f;
        private float reattachAt;
        private float horizontalControlAt;
        private float carryMomentumUntil;
        private bool assistedTether;
        private bool autoApproaching;
        private float actionStopDistance;
        private float approachElapsed;
        private float approachStallTime;
        private float approachBestDistance;
        private float actionReadyRemaining;
        private Vector2 previousAnchorPosition;
        private const float ActionArrivalTolerance = 0.08f;
        private const float ApproachCollisionSkin = 0.04f;
        private const float MaximumAutoApproachTime = 1.8f;
        private const float MaximumApproachStallTime = 0.45f;

        public bool HasRope => rope != null && rope.enabled && spear != null &&
                               spear.State == SpearState.Anchored;
        public bool IsSwinging => HasRope && !grounded && !reeling;
        public bool IsWallClinging { get; private set; }
        public bool IsWallSliding { get; private set; }
        public bool IsWallClimbing { get; private set; }
        public int WallSide => IsWallClinging || IsWallSliding ? wallSide : 0;
        public float WallClimbSpeed => wallClimbSpeed;
        public bool ArrivalGranted => arrived;
        public bool BlockHorizontalControl => Time.time < horizontalControlAt;
        public bool PreserveMomentum => Time.time < carryMomentumUntil;
        public float RopeLength => rope != null ? rope.distance : 0f;
        public bool IsAutoApproaching => HasRope && autoApproaching;
        public bool IsActionReady => assistedTether && arrived && !autoApproaching &&
                                     actionReadyRemaining > 0f;
        public float ActionStopDistance => assistedTether ? actionStopDistance : minimumRopeLength;

        public void Initialize(MagneticSpearPlayer player, MagneticSpearWeapon weapon)
        {
            if (spear != null) spear.StateChanged -= OnSpearStateChanged;
            owner = player;
            spear = weapon;
            body = GetComponent<Rigidbody2D>();
            capsule = GetComponent<CapsuleCollider2D>();
            rope = GetComponent<DistanceJoint2D>();
            if (rope == null) rope = gameObject.AddComponent<DistanceJoint2D>();
            rope.enabled = false;
            rope.autoConfigureConnectedAnchor = false;
            rope.autoConfigureDistance = false;
            rope.connectedBody = null;
            rope.anchor = new Vector2(0f, 0.88f);
            rope.maxDistanceOnly = true;
            rope.enableCollision = true;
            if (spear != null)
            {
                spear.StateChanged += OnSpearStateChanged;
                if (spear.State == SpearState.Anchored) OnSpearStateChanged(SpearState.Anchored);
            }
        }

        private void OnSpearStateChanged(SpearState state)
        {
            if (state == SpearState.Anchored && !isActiveAndEnabled) return;
            if (state == SpearState.Anchored)
            {
                ClearAssistedApproach();
                var assistance = MagneticActionAssistProfile.Current;
                assistedTether = spear.LastThrowAssisted && assistance.Enabled && assistance.AutoApproach;
                autoApproaching = assistedTether;
                actionStopDistance = Mathf.Max(minimumRopeLength, assistance.ArrivalDistance);
                if (assistedTether && spear.IsDamageableAnchor)
                    actionStopDistance = ComputeCombatStopDistance(actionStopDistance);
                rope.connectedAnchor = spear.AnchorPosition;
                rope.distance = Mathf.Max(minimumRopeLength,
                    Vector2.Distance(owner.CorePosition, spear.AnchorPosition));
                previousAnchorPosition = spear.AnchorPosition;
                approachBestDistance = Vector2.Distance(owner.CorePosition, spear.AnchorPosition);
                // A short throw must not push the body away to manufacture a run-up.
                if (assistedTether) rope.distance = Mathf.Max(actionStopDistance, rope.distance);
                rope.enabled = true;
                arrived = false;
                owner.RestoreAerialActions();
                ClearWallPose();
            }
            else
            {
                if (rope != null && rope.enabled) carryMomentumUntil = Time.time + releaseMomentumTime;
                if (rope != null) rope.enabled = false;
                reeling = false;
                // Automatic arrival recalls immediately. Its free-movement action
                // window survives both Returning and Held; a new throw replaces it.
                if (!IsActionReady || state == SpearState.Flying) ClearAssistedApproach();
            }
        }

        public void BeginPhysicsStep(Vector2 movementInput, bool isGrounded)
        {
            int previousSide = wallSide;
            input = movementInput;
            grounded = isGrounded;
            wallSide = 0;
            touchedNonClimbableWall = false;
            // Up + toward the wall can start a climb from the floor. Ordinary
            // grounded movement/jumps keep their original priority otherwise.
            if (!isActiveAndEnabled || (grounded && input.y <= 0.1f) || Time.time < reattachAt)
            {
                ClearWallPose();
                return;
            }
            var filter = new ContactFilter2D { useTriggers = false };
            filter.SetLayerMask(Physics2D.GetLayerCollisionMask(gameObject.layer));
            int requestedSide = Mathf.Abs(input.x) > 0.1f ? (input.x < 0f ? -1 : 1) :
                previousSide != 0 ? previousSide : 1;
            wallSide = ProbeWall(requestedSide, filter) ? requestedSide :
                ProbeWall(-requestedSide, filter) ? -requestedSide : 0;
            if (wallSide != 0)
            {
                lastWallSide = wallSide;
                lastWallTime = Time.time;
            }
            else
            {
                ClearWallPose();
                // Contact with a forbidden panel also cancels the grace window
                // inherited from the last climbable wall.
                if (touchedNonClimbableWall)
                {
                    lastWallSide = 0;
                    lastWallTime = -100f;
                }
            }
        }

        private bool ProbeWall(int side, ContactFilter2D filter)
        {
            int count = capsule.Cast(Vector2.right * side, filter, wallHits, wallProbeDistance);
            float climbableDistance = float.PositiveInfinity;
            float blockedDistance = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                var hit = wallHits[i];
                if (!hit.collider || hit.collider.isTrigger || hit.collider.attachedRigidbody == body) continue;
                if (hit.normal.x * side >= -0.65f) continue;
                var target = PrototypeComponentLookup.FindInterfaceInParents<IPrototypeMagneticTarget>(hit.collider);
                bool climbable = hit.collider.GetComponentInParent<GroundSurface2D>() != null &&
                    target != null && target.CanAnchor(Vector2.right * side, hit.point);
                if (climbable) climbableDistance = Mathf.Min(climbableDistance, hit.distance);
                else blockedDistance = Mathf.Min(blockedDistance, hit.distance);
            }
            // A nearby magnetic collider behind a non-stick panel cannot supply
            // a grip through it. At a shared seam, the blocking face wins ties.
            if (blockedDistance <= climbableDistance && !float.IsPositiveInfinity(blockedDistance))
            {
                touchedNonClimbableWall = true;
                return false;
            }
            return !float.IsPositiveInfinity(climbableDistance);
        }

        public bool TryTraversalJump()
        {
            // Space is an immediate opt-out even on the first grounded approach frame.
            // Raw/manual tethers keep their original grounded jump behaviour.
            if (grounded && !IsAutoApproaching && !IsActionReady) return false;
            if (HasRope || IsActionReady)
            {
                var velocity = body.linearVelocity;
                ReleaseTether();
                body.gravityScale = owner.MovementSettings.GravityScale;
                velocity.y = Mathf.Min(26f, Mathf.Max(0f, velocity.y) + tetherJumpBoost);
                velocity.x += input.x * 1.5f;
                body.linearVelocity = velocity;
                owner.NotifyReviewedRopeJump();
                reattachAt = Time.time + 0.12f;
                PrototypeAudio2D.Play(PrototypeSound.Jump, transform.position);
                return true;
            }
            if (Time.time < reattachAt || lastWallSide == 0 ||
                Time.time - lastWallTime > wallCoyoteTime) return false;
            body.gravityScale = owner.MovementSettings.GravityScale;
            body.linearVelocity = new Vector2(-lastWallSide * wallJumpHorizontalSpeed,
                owner.MovementSettings.JumpVelocity);
            owner.RestoreAerialActions();
            reattachAt = Time.time + wallReattachDelay;
            horizontalControlAt = Time.time + wallJumpControlLock;
            owner.NotifyReviewedWallKick(lastWallSide);
            lastWallSide = 0;
            lastWallTime = -100f;
            ClearWallPose();
            PrototypeAudio2D.Play(PrototypeSound.Jump, transform.position);
            return true;
        }

        public bool ApplyTether(bool pullRequested, out bool isPulling)
        {
            isPulling = false;
            reeling = false;
            if (!isActiveAndEnabled) return false;
            if (IsActionReady)
            {
                // This timer grants follow-up inputs, never suspension or a hold.
                actionReadyRemaining = Mathf.Max(0f, actionReadyRemaining - Time.fixedDeltaTime);
                if (actionReadyRemaining <= 0f) ClearAssistedApproach();
                return false;
            }
            if (!HasRope) return false;
            rope.connectedAnchor = spear.AnchorPosition;
            var offset = spear.AnchorPosition - owner.CorePosition;
            float distance = offset.magnitude;
            var assistance = MagneticActionAssistProfile.Current;
            if (assistedTether && (!assistance.Enabled || !assistance.AutoApproach))
            {
                ClearAssistedApproach();
            }
            if (assistedTether)
            {
                float step = Mathf.Max(0.0001f, Time.fixedDeltaTime);
                // Follow the live attachment point, including cranes, never a preview point.
                var anchorVelocity = Vector2.ClampMagnitude(
                    (spear.AnchorPosition - previousAnchorPosition) / step,
                    Mathf.Max(1f, assistance.ApproachSpeed));
                previousAnchorPosition = spear.AnchorPosition;
                if (autoApproaching)
                {
                    // A moving enemy can change the approach angle. Re-evaluate the
                    // same directional attack volume until arrival, not just on latch.
                    if (spear.IsDamageableAnchor)
                        actionStopDistance = ComputeCombatStopDistance(
                            Mathf.Max(minimumRopeLength, assistance.ArrivalDistance));
                    return ApplyAutomaticApproach(offset, distance, anchorVelocity, out isPulling);
                }
            }
            if (!assistedTether && !arrived &&
                distance <= Mathf.Max(owner.MovementSettings.ArrivalRadius, minimumRopeLength + 0.15f))
            {
                arrived = true;
                owner.NotifyTetherArrival();
                owner.Effects?.TetherArrival();
                pullRequested = false;
            }
            if (grounded && !pullRequested) return false;
            ClearWallPose();
            var settings = owner.MovementSettings;
            var radial = distance > 0.001f ? offset / distance : Vector2.up;
            var tangent = new Vector2(-radial.y, radial.x);
            var velocity = body.linearVelocity;
            velocity += tangent * (Vector2.Dot(Vector2.right * input.x, tangent) *
                                    swingAcceleration * Time.fixedDeltaTime);
            float reelLimit = assistedTether ? actionStopDistance : minimumRopeLength;
            // Manual tethers keep their explicit Q-to-reel behaviour.
            reeling = pullRequested && (!assistedTether || distance > reelLimit + ActionArrivalTolerance);
            if (reeling)
            {
                rope.distance = Mathf.MoveTowards(rope.distance, reelLimit,
                    reelSpeed * Time.fixedDeltaTime);
                velocity += radial * (settings.PullAcceleration * Time.fixedDeltaTime);
                float radialSpeed = Vector2.Dot(velocity, radial);
                float pullSpeed = assistedTether ? Mathf.Min(settings.PullSpeed,
                    Mathf.Sqrt(2f * Mathf.Max(1f, assistance.ApproachAcceleration) *
                               Mathf.Max(0f, distance - reelLimit))) : settings.PullSpeed;
                if (radialSpeed > pullSpeed) velocity -= radial * (radialSpeed - pullSpeed);
                body.gravityScale = settings.PullGravityScale;
            }
            else
            {
                body.gravityScale = settings.GravityScale;
                velocity *= Mathf.Exp(-swingDrag * Time.fixedDeltaTime);
            }
            body.linearVelocity = Vector2.ClampMagnitude(velocity, maximumSwingSpeed);
            isPulling = reeling;
            return true;
        }

        private float ComputeCombatStopDistance(float terrainStopDistance)
        {
            // A wall clearance is not a melee range. Use the very same offset
            // and radius as the next magnetic strike, aimed toward the enemy.
            var radial = (spear.AnchorPosition - owner.CorePosition).normalized;
            var attackOffset = owner.AttackCenterFor(radial) - owner.CorePosition;
            float along = Vector2.Dot(attackOffset, radial);
            float perpendicularSquared = Mathf.Max(0f, attackOffset.sqrMagnitude - along * along);
            float radius = owner.CombatSettings.MagneticRadius;
            float reachableDistance = along + Mathf.Sqrt(Mathf.Max(0f, radius * radius - perpendicularSquared));
            var extents = capsule.bounds.extents;
            float bodyClearance = Mathf.Abs(radial.x) * extents.x + Mathf.Abs(radial.y) * extents.y + .12f;
            // If the configured attack is too short for safe body clearance,
            // physical safety wins; do not overlap an enemy to manufacture a hit.
            return Mathf.Min(terrainStopDistance, Mathf.Max(minimumRopeLength, bodyClearance, reachableDistance - .18f));
        }

        private bool ApplyAutomaticApproach(Vector2 offset, float distance, Vector2 anchorVelocity,
            out bool isPulling)
        {
            isPulling = false;
            var assistance = MagneticActionAssistProfile.Current;
            float step = Mathf.Max(0.0001f, Time.fixedDeltaTime);
            var radial = distance > 0.001f ? offset / distance : Vector2.up;
            float remaining = Mathf.Max(0f, distance - actionStopDistance);
            if (remaining <= ActionArrivalTolerance)
            {
                FinishAutomaticApproach(anchorVelocity, distance);
                return true;
            }

            approachElapsed += step;
            if (distance < approachBestDistance - 0.04f)
            {
                approachBestDistance = distance;
                approachStallTime = 0f;
            }
            else approachStallTime += step;
            if (approachElapsed >= MaximumAutoApproachTime ||
                approachStallTime >= MaximumApproachStallTime)
            {
                // A spear-sized opening is not necessarily a capsule-sized route.
                // Release a blocked pull instead of shortening the joint through a wall.
                body.linearVelocity = Vector2.zero;
                ReleaseTether();
                body.gravityScale = owner.MovementSettings.GravityScale;
                return false;
            }

            float acceleration = Mathf.Max(1f, assistance.ApproachAcceleration);
            float maximumSpeed = Mathf.Max(1f, assistance.ApproachSpeed);
            float brakingSpeed = Mathf.Sqrt(2f * acceleration * remaining);
            float desiredSpeed = Mathf.Min(maximumSpeed, brakingSpeed, remaining / step);
            var relativeVelocity = Vector2.MoveTowards(body.linearVelocity - anchorVelocity,
                radial * desiredSpeed, acceleration * step);
            // Account for a discrete physics tick, not just a continuous braking curve.
            float inwardSpeed = Vector2.Dot(relativeVelocity, radial);
            float safeInwardSpeed = Mathf.Min(brakingSpeed, remaining / step);
            if (inwardSpeed > safeInwardSpeed)
                relativeVelocity -= radial * (inwardSpeed - safeInwardSpeed);
            var velocity = LimitApproachVelocity(relativeVelocity + anchorVelocity, step,
                out bool blocked, out var blocker);
            if (blocked && spear.IsDamageableAnchor && spear.IsAnchoredTo(blocker))
            {
                // Boss cores may sit inside a large body. Its exterior is a valid
                // arrival only when the actual next strike already reaches that body.
                // An unrelated wall or narrow opening never grants this shortcut.
                var attackCenter = owner.AttackCenterFor(radial);
                float attackRadius = owner.CombatSettings.MagneticRadius;
                if (Vector2.Distance(attackCenter, blocker.ClosestPoint(attackCenter)) <= attackRadius &&
                    spear.IsAnchorHitLocationInRange(attackCenter))
                {
                    actionStopDistance = distance;
                    FinishAutomaticApproach(anchorVelocity, distance);
                    return true;
                }
            }
            float radialTravel = Mathf.Max(0f, Vector2.Dot(velocity - anchorVelocity, radial)) * step;
            // The joint follows the permitted physical travel. It cannot yank farther
            // than the swept capsule can move, even if the spear has a clear thin ray.
            rope.distance = Mathf.Max(actionStopDistance, distance - (blocked ? 0f : radialTravel));
            body.gravityScale = 0f;
            body.linearVelocity = velocity;
            ClearWallPose();
            reeling = isPulling = true;
            return true;
        }

        private Vector2 LimitApproachVelocity(Vector2 velocity, float step, out bool blocked)
            => LimitApproachVelocity(velocity, step, out blocked, out _);

        private Vector2 LimitApproachVelocity(Vector2 velocity, float step, out bool blocked,
            out Collider2D blocker)
        {
            blocked = false;
            blocker = null;
            float speed = velocity.magnitude;
            if (speed < 0.001f || capsule == null || !capsule.enabled) return velocity;
            var direction = velocity / speed;
            var filter = new ContactFilter2D { useTriggers = false };
            filter.SetLayerMask(Physics2D.GetLayerCollisionMask(gameObject.layer));
            float travel = speed * step;
            int count = capsule.Cast(direction, filter, approachHits, travel + ApproachCollisionSkin);
            float permittedTravel = travel;
            for (int i = 0; i < count; i++)
            {
                var hit = approachHits[i];
                if (!hit.collider || hit.collider.isTrigger || hit.collider.attachedRigidbody == body ||
                    Vector2.Dot(hit.normal, direction) >= -0.05f) continue;
                float availableTravel = Mathf.Max(0f, hit.distance - ApproachCollisionSkin);
                if (availableTravel < permittedTravel)
                {
                    permittedTravel = availableTravel;
                    blocker = hit.collider;
                }
            }
            blocked = permittedTravel < travel - 0.0001f;
            return direction * (permittedTravel / step);
        }

        private void FinishAutomaticApproach(Vector2 anchorVelocity, float distance)
        {
            bool terrain = !spear.IsDamageableAnchor;
            var radial = (spear.AnchorPosition - owner.CorePosition).normalized;
            autoApproaching = false;
            reeling = false;
            // Finish before the long spear's tail reaches the body, then vault
            // into ordinary airborne movement instead of parking at the grip.
            // Enemy arrivals retain their real strike range without a launch away.
            var departure = anchorVelocity;
            if (terrain)
            {
                float horizontal = Mathf.Abs(input.x) > 0.1f ? input.x : radial.x;
                departure.x += horizontal * owner.MovementSettings.RunSpeed;
                if (radial.y > 0.1f || !grounded && radial.y >= -0.1f)
                    departure.y = Mathf.Max(departure.y, 10f);
            }
            body.linearVelocity = LimitApproachVelocity(departure, Time.fixedDeltaTime, out _);
            body.gravityScale = owner.MovementSettings.GravityScale;
            rope.distance = Mathf.Max(actionStopDistance, distance);
            rope.enabled = false;
            carryMomentumUntil = 0f;
            actionReadyRemaining = Mathf.Max(0f, MagneticActionAssistProfile.Current.ArrivalPauseDuration);
            if (!arrived)
            {
                arrived = true;
                owner.NotifyTetherArrival();
                owner.Effects?.TetherArrival();
            }
            spear.BeginReturn();
        }

        private void ClearAssistedApproach()
        {
            if (assistedTether && body != null && owner != null)
                body.gravityScale = owner.MovementSettings.GravityScale;
            assistedTether = autoApproaching = false;
            approachElapsed = approachStallTime = actionReadyRemaining = 0f;
            approachBestDistance = 0f;
        }

        public void ApplyWallHold()
        {
            bool wasClinging = IsWallClinging;
            ClearWallPose();
            if (!isActiveAndEnabled || HasRope || (grounded && input.y <= 0.1f) ||
                wallSide == 0 || Time.time < reattachAt) return;

            bool towardWall = input.x * wallSide > 0.1f;
            // After catching, W/S alone is sufficient; pressing away or letting
            // go of all movement keys explicitly releases the grip.
            bool retainGrip = wasClinging && Mathf.Abs(input.x) <= 0.1f && Mathf.Abs(input.y) > 0.1f;
            bool climbingInput = Mathf.Abs(input.y) > 0.1f;
            if ((towardWall || retainGrip) &&
                (wasClinging || body.linearVelocity.y <= 0.1f || input.y > 0.1f))
            {
                IsWallClinging = true;
                body.gravityScale = 0f;
                float targetSpeed = climbingInput ? Mathf.Clamp(input.y, -1f, 1f) *
                    (input.y > 0f ? wallClimbSpeed : wallDescendSpeed) : 0f;
                float verticalSpeed = climbingInput ? Mathf.MoveTowards(body.linearVelocity.y, targetSpeed,
                    wallClimbAcceleration * Time.fixedDeltaTime) : 0f;
                verticalSpeed = Mathf.Clamp(verticalSpeed, -wallDescendSpeed, wallClimbSpeed);
                // The same swept capsule used for automatic approach prevents
                // climbing through a ceiling or descending through a thin floor.
                body.linearVelocity = LimitApproachVelocity(Vector2.up * verticalSpeed,
                    Time.fixedDeltaTime, out _);
                IsWallClimbing = Mathf.Abs(body.linearVelocity.y) > 0.05f;
                if (!wasClinging) owner.RestoreAerialActions();
            }
            else
            {
                if (wasClinging && body.linearVelocity.y > 0f)
                    body.linearVelocity = new Vector2(body.linearVelocity.x, 0f);
                if (body.linearVelocity.y <= 0f)
                {
                    IsWallSliding = true;
                    body.linearVelocity = new Vector2(body.linearVelocity.x,
                        Mathf.Max(body.linearVelocity.y, -wallSlideSpeed));
                }
            }
        }

        private void ClearWallPose()
        {
            IsWallClinging = IsWallSliding = IsWallClimbing = false;
        }

        public void ReleaseWallHold()
        {
            if (IsWallClinging && body != null && owner != null)
                body.gravityScale = owner.MovementSettings.GravityScale;
            ClearWallPose();
            lastWallSide = 0;
            lastWallTime = -100f;
            reattachAt = Time.time + wallReattachDelay;
        }

        public void ReleaseTether()
        {
            bool leavingArrival = IsActionReady;
            ClearAssistedApproach();
            if (rope != null) rope.enabled = false;
            if (spear != null && spear.State == SpearState.Anchored) spear.BeginReturn();
            reeling = false;
            // Arrival has already braked. Give the next direction full air control;
            // an early jump/recall out of a moving pull still carries its momentum.
            carryMomentumUntil = leavingArrival ? 0f : Time.time + releaseMomentumTime;
        }

        public void ResetState()
        {
            ClearAssistedApproach();
            if (rope != null) rope.enabled = false;
            ReleaseWallHold();
            reeling = false;
            arrived = false;
            wallSide = lastWallSide = 0;
            lastWallTime = -100f;
            carryMomentumUntil = horizontalControlAt = 0f;
            reattachAt = Time.time + 0.12f;
        }

        private void OnDisable()
        {
            ClearAssistedApproach();
            ReleaseWallHold();
            if (rope != null) rope.enabled = false;
        }

        private void OnDestroy()
        {
            if (spear != null) spear.StateChanged -= OnSpearStateChanged;
        }
    }
}
