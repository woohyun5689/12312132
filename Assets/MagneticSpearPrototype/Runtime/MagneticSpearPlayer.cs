using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    [RequireComponent(typeof(Rigidbody2D), typeof(CapsuleCollider2D))]
    public sealed partial class MagneticSpearPlayer : MonoBehaviour
    {
        [Header("Airborne Throw Assistance")]
        [SerializeField, Min(0f)] private float airborneThrowGraceDuration = 0.24f;
        [SerializeField, Range(0f, 1f)] private float airborneThrowGravityMultiplier = 0.2f;
        [SerializeField, Min(0f)] private float airborneThrowFallSpeed = 3f;

        private bool throwBuffered;
        private float throwBufferTimer;
        private float airborneThrowGraceTimer;
        private bool airborneThrowGraceAvailable = true;
        private Rigidbody2D body;
        private CapsuleCollider2D capsule;
        private MagneticSpearWeapon spear;
        private MagneticSpearTraversal2D traversal;
        private PrototypePlayerMovementDefinition movement;
        private PrototypePlayerCombatDefinition combat;
        private Transform visualRoot;
        private Transform torso;
        private Transform ponytail;
        private MeshRenderer torsoRenderer;
        private MeshRenderer coreRenderer;
        private LineRenderer magneticLine;
        private TrailRenderer movementTrail;
        private Vector2 moveInput;
        private float facingDirection = 1f;
        private Vector2 aimDirection = Vector2.right;
        private float coyoteTimer;
        private float jumpBufferTimer;
        private float attackBufferTimer;
        private float dashTimer;
        private float dashCooldown;
        private float invulnerabilityTimer;
        private float attackCooldown;
        private float chargeTimer;
        private float arrivalTimer;
        private bool grounded;
        private bool doubleJumpAvailable;
        private bool airDashAvailable = true;
        private bool chargingAttack;
        private bool attackBuffered;
        private bool bufferedAttackReleased;
        private float bufferedAttackHoldTime;
        private bool queuedCatchAttack;
        private bool pullLockedUntilRelease;
        private bool inputEnabled = true;
        private bool debugPull;
        private bool debugMoveOverride;
        private Vector2 debugMoveInput;

        public int MaxHealth => CombatSettings.MaxHealth;
        public int Health { get; private set; } = 3;
        public bool IsPulling { get; private set; }
        public bool IsGrounded => grounded;
        public bool HasMagneticMomentum => IsPulling || arrivalTimer > 0f ||
                                           (traversal != null && (traversal.IsSwinging || traversal.PreserveMomentum));
        public bool HasTraversalTether => traversal != null && traversal.HasRope;
        public bool AirJumpAvailable => doubleJumpAvailable;
        public bool AirDashAvailable => airDashAvailable;
        public MagneticSpearTraversal2D Traversal => traversal;
        public bool HasBufferedThrow => throwBuffered;
        public bool CanShowThrowAim => inputEnabled && isActiveAndEnabled &&
                                       Time.timeScale > 0f && Application.isFocused;
        public Vector2 AimDirection => aimDirection;
        public float FacingDirection => facingDirection;
        public Vector2 CatchPoint
        {
            get
            {
                // Climbing faces the wall, so the ordinary hand offset can put
                // the spear inside it. Use the free side for launch, aim and
                // return alike; flight still collides normally with every wall.
                int wallSide = traversal != null ? traversal.WallSide : 0;
                float handSide = wallSide != 0 ? -wallSide : facingDirection;
                return (Vector2)transform.position + new Vector2(handSide * 0.48f, 1.08f);
            }
        }
        public Vector2 CorePosition => (Vector2)transform.position + new Vector2(0f, 0.88f);
        public Vector2 AttackCenterFor(Vector2 direction) => (body != null ? body.position : (Vector2)transform.position) + new Vector2(
            direction.x * CombatSettings.AttackCenterX,
            CombatSettings.AttackCenterY + direction.y * CombatSettings.AttackAimYInfluence);
        public Vector2 Velocity => body != null ? body.linearVelocity : Vector2.zero;
        public MagneticSpearWeapon Spear => spear;
        public PrototypePlayerMovementDefinition MovementSettings
        {
            get
            {
                EnsureSettings();
                return movement;
            }
        }
        public PrototypePlayerCombatDefinition CombatSettings
        {
            get
            {
                EnsureSettings();
                return combat;
            }
        }

        public void Initialize(MagneticSpearWeapon weapon)
        {
            body = GetComponent<Rigidbody2D>();
            capsule = GetComponent<CapsuleCollider2D>();
            ReloadSettings();
            spear = weapon;
            traversal = GetComponent<MagneticSpearTraversal2D>() ?? gameObject.AddComponent<MagneticSpearTraversal2D>();
            traversal.Initialize(this, spear);
            Health = MaxHealth;
            // The player itself is stored in the Scene so it can be moved and
            // inspected in Edit mode. ShapeFactory meshes/materials are runtime
            // resources, therefore they must never be baked into that Scene object
            // by editor validation.
            if (Application.isPlaying && visualRoot == null)
            {
                BuildVisuals();
            }
        }

        private void Awake()
        {
            body = GetComponent<Rigidbody2D>();
            capsule = GetComponent<CapsuleCollider2D>();
            ReloadSettings();
        }

        private void Update()
        {
            if (exteriorArrivalActive) return;
            var delta = Time.deltaTime;
            coyoteTimer = Mathf.Max(0f, coyoteTimer - delta);
            jumpBufferTimer = Mathf.Max(0f, jumpBufferTimer - delta);
            if (attackBuffered)
            {
                attackBufferTimer -= delta;
            }
            invulnerabilityTimer = Mathf.Max(0f, invulnerabilityTimer - delta);
            attackCooldown = Mathf.Max(0f, attackCooldown - delta);
            dashCooldown = Mathf.Max(0f, dashCooldown - delta);
            arrivalTimer = Mathf.Max(0f, arrivalTimer - delta);
            airborneThrowGraceTimer = Mathf.Max(0f, airborneThrowGraceTimer - delta);
            if (throwBuffered)
            {
                throwBufferTimer -= delta;
                if (throwBufferTimer <= 0f) ClearBufferedThrow();
            }

            // Read movement before aim/presentation so A/D turns the body this
            // frame. Releasing movement retains the last facing, independently of aim.
            moveInput = inputEnabled && Time.timeScale > 0f
                ? debugMoveOverride ? debugMoveInput
                    : new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"))
                : Vector2.zero;
            if (Health > 0 && Mathf.Abs(moveInput.x) > 0.1f)
                facingDirection = Mathf.Sign(moveInput.x);

            UpdateAim();
            UpdateTether();
            AnimateProceduralVisuals();

            if (!PullHeld())
            {
                pullLockedUntilRelease = false;
            }

            if (!inputEnabled || Time.timeScale <= 0f)
            {
                moveInput = Vector2.zero;
                ClearBufferedThrow();
                airborneThrowGraceTimer = 0f;
                return;
            }

            if (JumpPressed())
            {
                jumpBufferTimer = MovementSettings.JumpBufferTime;
            }

            if (JumpReleased() && body.linearVelocity.y > 0f && dashTimer <= 0f && !IsPulling && !HasTraversalTether)
            {
                body.linearVelocity = new Vector2(body.linearVelocity.x,
                    body.linearVelocity.y * MovementSettings.JumpReleaseMultiplier);
            }

            if (DashPressed())
            {
                TryStartDash();
            }

            if (RecallPressed())
            {
                CancelCharge();
                ClearBufferedThrow();
                IsPulling = false;
                pullLockedUntilRelease = true;
                if (traversal != null && traversal.IsActionReady) traversal.ReleaseTether();
                spear?.BeginReturn();
            }
            else if (ThrowPressed() && spear != null)
            {
                QueueThrow();
            }

            TryConsumeBufferedThrow();
            HandleAttackInput();
        }

        private void FixedUpdate()
        {
            if (exteriorArrivalActive) return;
            RefreshGrounded();
            TickActiveAttack(Time.fixedDeltaTime);
            traversal?.BeginPhysicsStep(moveInput, grounded);
            if (!inputEnabled)
            {
                return;
            }

            if (jumpBufferTimer > 0f && traversal != null && traversal.TryTraversalJump())
            {
                jumpBufferTimer = 0f;
                dashTimer = 0f;
                IsPulling = false;
                pullLockedUntilRelease = true;
                return;
            }

            if (dashTimer > 0f)
            {
                dashTimer -= Time.fixedDeltaTime;
                if (dashTimer <= 0f)
                {
                    body.gravityScale = MovementSettings.GravityScale;
                }

                return;
            }

            if (TryApplyMagneticPull())
            {
                return;
            }

            body.gravityScale = MovementSettings.GravityScale;
            if (!grounded && airborneThrowGraceTimer > 0f)
            {
                body.gravityScale *= airborneThrowGravityMultiplier;
                var velocity = body.linearVelocity;
                velocity.y = Mathf.Max(velocity.y, -airborneThrowFallSpeed);
                body.linearVelocity = velocity;
            }
            IsPulling = false;
            ApplyHorizontalMovement();
            traversal?.ApplyWallHold();
            TryConsumeJumpBuffer();
        }

        public bool TakeDamage(int amount, Vector2 sourcePosition)
        {
            if (exteriorArrivalActive || (MagneticGameManager.Instance && MagneticGameManager.Instance.OpeningOverlayActive) || invulnerabilityTimer > 0f || Health <= 0)
            {
                return false;
            }

            if (playerEffects) playerEffects.StopAttack();
            CancelActiveAttack();
            traversal?.ResetState();
            ClearBufferedThrow();
            airborneThrowGraceTimer = 0f;
            airborneThrowGraceAvailable = false;
            Health = Mathf.Max(0, Health - Mathf.Max(1, amount));
            invulnerabilityTimer = CombatSettings.InvulnerabilityTime;
            IsPulling = false;
            pullLockedUntilRelease = true;
            debugPull = false;
            debugMoveOverride = false;
            debugMoveInput = Vector2.zero;
            spear?.BeginReturn();
            var away = ((Vector2)transform.position - sourcePosition).normalized;
            if (away.sqrMagnitude < 0.01f)
            {
                away = Vector2.up;
            }

            body.linearVelocity = new Vector2(away.x * CombatSettings.HurtKnockbackX,
                Mathf.Max(CombatSettings.HurtKnockbackYMin, away.y * CombatSettings.HurtKnockbackX));
            PrototypeAudio2D.Play(PrototypeSound.Hurt, transform.position);
            Effects?.Hurt();
            NotifyReviewedDamage();
            if (Health <= 0)
            {
                MagneticGameManager.Instance?.QueueRespawn();
            }

            return true;
        }

        public void RestoreHealthAtCheckpoint()
        {
            // Checkpoint activation is not a respawn. Keep position, velocity,
            // attacks, dash state and spear/tether connections intact.
            if (Health <= 0) return;
            Health = MaxHealth;
        }

        public void RecoverAt(Vector2 position)
        {
            dashAfterimages?.Clear();
            if (playerEffects) playerEffects.Clear();
            CancelActiveAttack();
            StopAllCoroutines();
            traversal?.ResetState();
            transform.position = position;
            body.position = position;
            // A checkpoint teleport is not high-speed movement. Clear the old
            // world-space trail so it cannot draw across unrelated map rooms.
            if (movementTrail != null)
            {
                movementTrail.emitting = false;
                movementTrail.Clear();
            }
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            body.gravityScale = MovementSettings.GravityScale;
            Health = MaxHealth;
            invulnerabilityTimer = CombatSettings.RespawnInvulnerabilityTime;
            grounded = false;
            coyoteTimer = 0f;
            jumpBufferTimer = 0f;
            dashTimer = 0f;
            // A fresh checkpoint attempt must not inherit the previous attempt's
            // action lockouts or tether-arrival attack window.
            dashCooldown = 0f;
            attackCooldown = 0f;
            arrivalTimer = 0f;
            ClearBufferedThrow();
            airborneThrowGraceTimer = 0f;
            airborneThrowGraceAvailable = true;
            chargeTimer = 0f;
            chargingAttack = false;
            ClearBufferedAttack();
            queuedCatchAttack = false;
            doubleJumpAvailable = true;
            airDashAvailable = true;
            IsPulling = false;
            debugPull = false;
            pullLockedUntilRelease = false;
            inputEnabled = true;
            spear?.ForceHeld();
            ResetActionVisuals();
            if (torsoRenderer != null)
            {
                PrototypeShapeFactory.SetColor(torsoRenderer, new Color(0.85f, 0.87f, 0.91f));
            }
        }

        public void SetInputEnabled(bool enabled)
        {
            inputEnabled = enabled && !exteriorArrivalActive &&
                !(MagneticGameManager.Instance && MagneticGameManager.Instance.OpeningOverlayActive) &&
                MovementSettings.Enabled && CombatSettings.Enabled;
            if (!inputEnabled)
            {
                CancelActiveAttack();
                traversal?.ReleaseWallHold();
                moveInput = Vector2.zero;
                debugPull = false;
                chargingAttack = false;
                chargeTimer = 0f;
                ClearBufferedAttack();
                ClearBufferedThrow();
                airborneThrowGraceTimer = 0f;
            }
        }

        public void RestoreAerialActions()
        {
            doubleJumpAvailable = true;
            airDashAvailable = true;
            dashCooldown = 0f;
            airborneThrowGraceAvailable = true;
            airborneThrowGraceTimer = 0f;
        }

        public void NotifyTetherArrival()
        {
            RestoreAerialActions();
            arrivalTimer = MovementSettings.ArrivalChoiceWindow +
                (traversal != null && traversal.IsActionReady
                    ? Mathf.Max(0f, MagneticActionAssistProfile.Current.ArrivalPauseDuration) : 0f);
            pullLockedUntilRelease = true;
            IsPulling = false;
            visualBrakeTimer = traversal != null && traversal.IsActionReady ? 0f : 0.24f;
        }

        public void DebugQueueJump() => jumpBufferTimer = MovementSettings.JumpBufferTime;
        public void DebugStartDash() => TryStartDash();

        public void DebugSetPull(bool enabled)
        {
            debugPull = enabled;
            if (!enabled)
            {
                IsPulling = false;
            }
        }

        public void DebugSetMove(Vector2 input, bool enabled)
        {
            debugMoveOverride = enabled;
            debugMoveInput = Vector2.ClampMagnitude(input, 1f);
            if (enabled)
            {
                moveInput = debugMoveInput;
            }
        }

        public void NotifySpearCaught()
        {
            if (!queuedCatchAttack)
            {
                return;
            }

            queuedCatchAttack = false;
            PerformAttack(CombatSettings.CatchDamage, DamageKind.CatchStrike, CombatSettings.CatchRadius,
                CombatSettings.CatchHitStop);
        }

        public void NotifySpearRecoveryWithoutCatch()
        {
            queuedCatchAttack = false;
        }

        private void ApplyHorizontalMovement()
        {
            if (traversal != null && traversal.BlockHorizontalControl) return;
            var settings = MovementSettings;
            var targetSpeed = Mathf.Clamp(moveInput.x, -1f, 1f) * settings.RunSpeed;
            var groundAcceleration = settings.RunSpeed / Mathf.Max(0.0001f, settings.GroundAccelerationTime);
            var acceleration = grounded ? groundAcceleration : settings.AirAcceleration;
            if (!grounded && traversal != null && traversal.PreserveMomentum) acceleration *= 0.25f;
            body.linearVelocity = new Vector2(
                Mathf.MoveTowards(body.linearVelocity.x, targetSpeed, acceleration * Time.fixedDeltaTime),
                body.linearVelocity.y);
        }

        private void TryConsumeJumpBuffer()
        {
            if (jumpBufferTimer <= 0f)
            {
                return;
            }

            if (grounded || coyoteTimer > 0f)
            {
                if (traversal != null && traversal.IsWallClinging) traversal.ReleaseWallHold();
                body.linearVelocity = new Vector2(body.linearVelocity.x, MovementSettings.JumpVelocity);
                grounded = false;
                coyoteTimer = 0f;
                jumpBufferTimer = 0f;
                PrototypeAudio2D.Play(PrototypeSound.Jump, transform.position);
                NotifyReviewedJump(false);
            }
            else if (doubleJumpAvailable)
            {
                if (traversal != null && traversal.IsWallClinging) traversal.ReleaseWallHold();
                body.linearVelocity = new Vector2(body.linearVelocity.x, MovementSettings.DoubleJumpVelocity);
                doubleJumpAvailable = false;
                jumpBufferTimer = 0f;
                PrototypeAudio2D.Play(PrototypeSound.Jump, transform.position);
                NotifyReviewedJump(true);
            }
        }

        private void TryStartDash()
        {
            if (dashCooldown > 0f || (!grounded && !airDashAvailable))
            {
                return;
            }

            var direction = Mathf.Abs(moveInput.x) > 0.1f ? Mathf.Sign(moveInput.x) : facingDirection;

            var settings = MovementSettings;
            if (traversal != null && (traversal.HasRope || traversal.IsActionReady)) traversal.ReleaseTether();
            traversal?.ReleaseWallHold();
            dashTimer = settings.DashDuration;
            dashCooldown = settings.DashCooldown;
            airborneThrowGraceTimer = 0f;
            if (!grounded)
            {
                airDashAvailable = false;
            }

            IsPulling = false;
            pullLockedUntilRelease = true;
            body.gravityScale = 0f;
            var dashSpeed = settings.DashDistance / Mathf.Max(0.0001f, settings.DashDuration);
            body.linearVelocity = new Vector2(direction * dashSpeed, 0f);
            NotifyReviewedDash();
            Effects?.Dash(direction, grounded);
            PrototypeAudio2D.Play(PrototypeSound.Dash, transform.position);
        }

        private bool TryApplyMagneticPull()
        {
            if (traversal == null) return false;
            bool active = traversal.ApplyTether(PullHeld() && !pullLockedUntilRelease, out bool pulling);
            IsPulling = pulling;
            return active;
        }

        private void QueueThrow()
        {
            if (traversal != null && traversal.IsActionReady) traversal.ReleaseTether();
            NotifyReviewedChargeCancel();
            chargingAttack = false;
            chargeTimer = 0f;
            ClearBufferedAttack();
            queuedCatchAttack = false;
            throwBuffered = true;
            // Keep one request through the entire recall, not just a single frame.
            throwBufferTimer = Mathf.Max(0.2f, CombatSettings.ReturnTimeout + 0.15f);
            IsPulling = false;
            // Holding Q can reel the next anchor without a release/re-press.
            pullLockedUntilRelease = false;
            if (spear.State != SpearState.Held)
            {
                spear.BeginReturn();
            }
        }

        private void TryConsumeBufferedThrow()
        {
            if (!throwBuffered || spear == null || spear.State != SpearState.Held)
            {
                return;
            }

            ClearBufferedThrow();
            // Resolve the current mouse aim when the spear reaches the hand.
            if (!spear.Throw(aimDirection, true))
            {
                return;
            }

            if (!grounded && dashTimer <= 0f && airborneThrowGraceAvailable &&
                airborneThrowGraceDuration > 0f)
            {
                airborneThrowGraceAvailable = false;
                airborneThrowGraceTimer = airborneThrowGraceDuration;
                var velocity = body.linearVelocity;
                velocity.y = Mathf.Max(velocity.y, -airborneThrowFallSpeed);
                body.linearVelocity = velocity;
            }
        }

        private void ClearBufferedThrow()
        {
            throwBuffered = false;
            throwBufferTimer = 0f;
        }

        private void HandleAttackInput()
        {
            ProcessAttackInput(AttackPressed(), AttackHeld(), AttackReleased());
        }

        private void CancelCharge()
        {
            if (!chargingAttack) return;
            NotifyReviewedChargeCancel();
            chargingAttack = false;
            chargeTimer = 0f;
            ClearBufferedAttack();
        }

        private void ProcessAttackInput(bool attackDown, bool attackHeld, bool attackUp)
        {
            // Inputs made while the spear is away cannot start a strike or
            // remain queued for the moment it returns to the hand.
            if (spear == null || spear.State != SpearState.Held)
            {
                CancelActiveAttack();
                chargingAttack = false;
                chargeTimer = 0f;
                ClearBufferedAttack();
                queuedCatchAttack = false;
                visualAttackTimer = 0f;
                return;
            }

            if (chargingAttack && attackHeld)
            {
                chargeTimer += Time.deltaTime;
            }

            if (chargingAttack && attackUp)
            {
                var settings = CombatSettings;
                var charged = chargeTimer >= settings.ChargeTime;
                PerformAttack(charged ? settings.ChargedDamage : settings.NormalDamage,
                    charged ? DamageKind.ChargedMelee : DamageKind.Melee,
                    charged ? settings.ChargedRadius : settings.NormalRadius,
                    charged ? settings.ChargedHitStop : settings.NormalHitStop);
                if (charged)
                {
                    body.linearVelocity = new Vector2(
                        aimDirection.x * Mathf.Max(Mathf.Abs(body.linearVelocity.x), settings.ChargedMinForwardSpeed),
                        body.linearVelocity.y);
                }

                attackCooldown = charged ? settings.ChargedCooldown : settings.NormalCooldown;
                attackBufferTimer = 0f;
                chargingAttack = false;
                chargeTimer = 0f;
            }

            if (attackDown && !chargingAttack)
            {
                attackBuffered = true;
                attackBufferTimer = CombatSettings.AttackBufferTime;
                bufferedAttackReleased = false;
                bufferedAttackHoldTime = 0f;
            }

            if (attackBuffered)
            {
                if (attackHeld)
                {
                    bufferedAttackHoldTime += Time.deltaTime;
                }

                if (attackUp)
                {
                    bufferedAttackReleased = true;
                }

                TryConsumeAttackBuffer();
                if (attackBuffered && attackBufferTimer <= 0f)
                {
                    ClearBufferedAttack();
                }
            }

        }

        private void TryConsumeAttackBuffer()
        {
            if (!attackBuffered)
            {
                return;
            }
            if (spear == null || spear.State != SpearState.Held)
            {
                ClearBufferedAttack();
                queuedCatchAttack = false;
                return;
            }

            // A nearby spear can finish its automatic return before the next click.
            // Preserve the arrival strike through that catch so its reach does not shrink.
            bool arrivalStrike = (traversal != null && traversal.IsActionReady) ||
                                 (!grounded && arrivalTimer > 0f);
            if (arrivalStrike)
            {
                if (attackCooldown > 0f) return;
                PerformAttack(CombatSettings.MagneticDamage, DamageKind.MagneticStrike,
                    CombatSettings.MagneticRadius, CombatSettings.MagneticHitStop);
                if (traversal != null && traversal.IsActionReady) traversal.ReleaseTether();
                arrivalTimer = 0f;
                attackCooldown = CombatSettings.MagneticCooldown;
                ClearBufferedAttack();
                return;
            }

            if (spear.State == SpearState.Held)
            {
                if (attackCooldown > 0f)
                {
                    return;
                }

                var releaseImmediately = bufferedAttackReleased;
                var bufferedHoldTime = bufferedAttackHoldTime;
                ClearBufferedAttack();
                if (releaseImmediately)
                {
                    var settings = CombatSettings;
                    PerformAttack(settings.NormalDamage, DamageKind.Melee, settings.NormalRadius,
                        settings.NormalHitStop);
                    attackCooldown = settings.NormalCooldown;
                    return;
                }

                CancelActiveAttack();
                InterruptReviewedRecovery();
                chargingAttack = true;
                chargeTimer = bufferedHoldTime;
                return;
            }

        }

        private void ClearBufferedAttack()
        {
            attackBuffered = false;
            attackBufferTimer = 0f;
            bufferedAttackReleased = false;
            bufferedAttackHoldTime = 0f;
        }

        private void PerformAttack(float damage, DamageKind kind, float radius, float hitStop)
        {
            // Guard the actual damage/animation/jump reset as well as input.
            if (spear == null || spear.State != SpearState.Held) return;
            if (attackCooldown > 0f && kind is DamageKind.Melee or DamageKind.ChargedMelee)
            {
                return;
            }

            // Keep the strike direction fixed while its damage window follows movement.
            visualAttackTimer = VisualAttackDuration;
            visualActionDirection = aimDirection;
            reviewedAirJumpAge = reviewedTakeoffAge = -1f;
            NotifyReviewedAttack(kind);
            Effects?.Attack(kind, visualActionDirection, grounded);

            // An airborne attack restores one air jump, even when it misses.
            // The boolean slot does not stack jumps or restore the air dash.
            if (!grounded)
            {
                doubleJumpAvailable = true;
            }

            BeginActiveAttack(damage, kind, radius, hitStop);
        }

        private void RefreshGrounded()
        {
            var settings = MovementSettings;
            var probe = (Vector2)transform.position + new Vector2(0f, settings.GroundProbeOffsetY);
            var wasGrounded = grounded;
            grounded = false;
            foreach (var hit in Physics2D.OverlapCircleAll(probe, settings.GroundProbeRadius))
            {
                if (hit == capsule || hit.isTrigger)
                {
                    continue;
                }

                if (hit.GetComponentInParent<GroundSurface2D>() != null)
                {
                    grounded = true;
                    break;
                }
            }

            if (grounded)
            {
                if (!wasGrounded && body.linearVelocity.y < 1f)
                {
                    visualLandTimer = 0.16f;
                    NotifyReviewedLanding(-body.linearVelocity.y);
                }
                coyoteTimer = settings.CoyoteTime;
                doubleJumpAvailable = true;
                airDashAvailable = true;
                airborneThrowGraceAvailable = true;
                airborneThrowGraceTimer = 0f;
            }
            else if (wasGrounded)
            {
                coyoteTimer = settings.CoyoteTime;
            }
        }

        private void UpdateAim()
        {
            var hasMouseAim = false;
            var activeCamera = Camera.main;
            if (activeCamera != null && Application.isFocused)
            {
                var mousePosition = Input.mousePosition;
                if (activeCamera.targetTexture != null && Screen.width > 0 && Screen.height > 0)
                {
                    var viewport = PrototypeCamera2D.GetPresentationRect();
                    mousePosition.x = Mathf.Clamp(mousePosition.x - viewport.x, 0f, viewport.width) *
                                      activeCamera.targetTexture.width / viewport.width;
                    mousePosition.y = Mathf.Clamp(mousePosition.y - viewport.y, 0f, viewport.height) *
                                      activeCamera.targetTexture.height / viewport.height;
                }

                var worldMouse = activeCamera.ScreenToWorldPoint(mousePosition);
                var mouseDirection = (Vector2)worldMouse - CorePosition;
                if (mouseDirection.sqrMagnitude > 0.04f)
                {
                    aimDirection = mouseDirection.normalized;
                    var fromHand = (Vector2)worldMouse - CatchPoint;
                    if (fromHand.sqrMagnitude > 0.04f && fromHand.x * aimDirection.x >= 0f)
                    {
                        aimDirection = fromHand.normalized;
                    }
                    hasMouseAim = true;
                }
            }

            if (!hasMouseAim && Mathf.Abs(moveInput.x) > 0.1f &&
                !Input.GetMouseButton(0) && !Input.GetMouseButton(1))
            {
                aimDirection.x = Mathf.Sign(moveInput.x) * Mathf.Max(0.35f, Mathf.Abs(aimDirection.x));
                aimDirection.Normalize();
            }
        }

        private void UpdateTether()
        {
            if (magneticLine == null || spear == null)
            {
                return;
            }

            magneticLine.enabled = HasTraversalTether;
            if (!magneticLine.enabled)
            {
                return;
            }

            magneticLine.SetPosition(0, CorePosition);
            magneticLine.SetPosition(1, spear.AnchorPosition);
            var activePull = IsPulling || (traversal != null && traversal.IsAutoApproaching);
            var ready = traversal != null && traversal.IsActionReady;
            // Live attachment and held-weapon preview have different weights.
            magneticLine.startWidth = activePull ? 0.065f : 0.045f;
            magneticLine.endWidth = activePull ? 0.045f : 0.03f;
            var color = activePull ? new Color(0.38f, 1f, 0.91f, 0.9f) :
                ready ? new Color(0.42f, 0.86f, 1f, 0.74f) : new Color(0.24f, 0.77f, 1f, 0.62f);
            magneticLine.startColor = color;
            color.a = activePull ? 0.7f : 0.48f;
            magneticLine.endColor = color;
        }

        private void BuildVisuals()
        {
            visualRoot = new GameObject("Procedural Player Visuals").transform;
            visualRoot.SetParent(transform, false);

            var legs = PrototypeShapeFactory.Box(visualRoot, "Black Utility Hip Belt", Vector2.zero,
                new Vector2(0.46f, 0.22f), new Color(0.06f, 0.09f, 0.16f), 20);
            legs.transform.localPosition = new Vector3(0f, 0.8f, 0f);
            var torsoObject = PrototypeShapeFactory.Box(visualRoot, "Light Gray Short Jacket", Vector2.zero,
                new Vector2(0.76f, 0.76f), new Color(0.85f, 0.87f, 0.91f), 22);
            torsoObject.transform.localPosition = new Vector3(0f, 1.08f, 0f);
            torso = torsoObject.transform;
            torsoRenderer = torsoObject.GetComponent<MeshRenderer>();
            var head = PrototypeShapeFactory.Circle(visualRoot, "Head", Vector2.zero,
                new Vector2(0.52f, 0.52f), new Color(0.84f, 0.66f, 0.53f), 23, 20);
            head.transform.localPosition = new Vector3(0f, 1.68f, 0f);
            var hair = PrototypeShapeFactory.Circle(visualRoot, "High Black Ponytail", Vector2.zero,
                new Vector2(0.63f, 0.38f), new Color(0.02f, 0.035f, 0.06f), 24, 16);
            hair.transform.localPosition = new Vector3(-0.27f, 1.86f, 0f);
            ponytail = hair.transform;
            var core = PrototypeShapeFactory.Circle(visualRoot, "Blue Core Belt", Vector2.zero,
                new Vector2(0.28f, 0.28f), new Color(0.24f, 0.77f, 1f), 25, 16);
            core.transform.localPosition = new Vector3(0f, 0.88f, 0f);
            coreRenderer = core.GetComponent<MeshRenderer>();
            var wrist = PrototypeShapeFactory.Circle(visualRoot, "Left Wrist Device", Vector2.zero,
                new Vector2(0.14f, 0.14f), new Color(0.24f, 0.77f, 1f), 25, 12);
            wrist.transform.localPosition = new Vector3(-0.44f, 1.09f, 0f);
            visualWrist = wrist.transform;
            BuildArticulatedLimbs();

            magneticLine = PrototypeShapeFactory.Line(gameObject, "Core To Spear Magnetic Line",
                new Color(0.24f, 0.77f, 1f, 0.62f), new Color(0.24f, 0.77f, 1f, 0.38f), 0.045f, 0.03f, 16);
            magneticLine.enabled = false;
            BuildReviewedSprites();
        }

        private void AnimateProceduralVisuals()
        {
            AnimateActionPoseVisuals();
        }

        private void ReloadSettings()
        {
            movement = PrototypeGameplaySettings.GetPlayerMovement();
            combat = PrototypeGameplaySettings.GetPlayerCombat();
            if (!movement.Enabled || !combat.Enabled)
            {
                inputEnabled = false;
            }
        }

        private void EnsureSettings()
        {
            movement ??= PrototypePlayerMovementDefinition.CreateDefault(
                PrototypeGameplaySettings.ResolveActiveStageId());
            combat ??= PrototypePlayerCombatDefinition.CreateDefault(
                PrototypeGameplaySettings.ResolveActiveStageId());
        }

        private bool PullHeld() => debugPull || Input.GetKey(KeyCode.Q) || Input.GetKey(KeyCode.JoystickButton6);
        private static bool JumpPressed() => Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.JoystickButton0);
        private static bool JumpReleased() => Input.GetKeyUp(KeyCode.Space) || Input.GetKeyUp(KeyCode.JoystickButton0);
        private static bool DashPressed() => Input.GetKeyDown(KeyCode.LeftShift) || Input.GetKeyDown(KeyCode.JoystickButton5);
        private static bool ThrowPressed() => Input.GetMouseButtonDown(1);
        private static bool RecallPressed() => Input.GetKeyDown(KeyCode.R) || Input.GetKeyDown(KeyCode.JoystickButton3);
        private static bool AttackPressed() => Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.JoystickButton2);
        private static bool AttackHeld() => Input.GetMouseButton(0) || Input.GetKey(KeyCode.JoystickButton2);
        private static bool AttackReleased() => Input.GetMouseButtonUp(0) || Input.GetKeyUp(KeyCode.JoystickButton2);
    }
}
