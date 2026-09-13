using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed class MagneticSpearWeapon : MonoBehaviour
    {
        [Header("Throw Assistance")]
        [SerializeField, Range(0f, 30f)] private float aimAssistAngle = 12f;
        [SerializeField, Min(1f)] private float airborneThrowSpeedMultiplier = 1.65f;
        [SerializeField, Min(1f)] private float queuedReturnSpeedMultiplier = 2f;
        [SerializeField] private bool showAimGuide = true;

        private readonly List<RaycastHit2D> aimHits = new(32);
        private LineRenderer aimGuide;
        private LineRenderer aimReticle;
        private float nextAimPreviewTime;
        private bool previewHasAnchor;
        private Vector2 previewAnchor;
        private float previewAimDistance;
        private readonly HashSet<int> returnHitTargets = new();
        private MagneticSpearPlayer owner;
        private PrototypePlayerCombatDefinition combat;
        private Vector2 velocity;
        private Vector2 throwOrigin;
        private Vector2 fixedAnchorPosition;
        private Vector2 anchorLocalOffset;
        private Transform anchorTransform;
        private IPrototypeMagneticTarget magneticTarget;
        private Collider2D groundAnchorCollider;
        private bool damageableAnchor;
        private MeshRenderer shaftRenderer;
        private MeshRenderer stateRenderer;
        private Transform spearVisualRoot;
        private Transform spearTipVisual;
        private Transform spearTailVisual;
        private float spearTailRadius;
        private SpriteRenderer spearSpriteRenderer;
        private Vector3 spearVisualTipOffset;
        private const float SpearVisualLengthScale = 0.63f;
        private const float SpearVisualTipLocalX = 2.41f;
        private const string SuppliedSpearResourcePath = "ReviewedTraversal/Spear";
        // Source pixels use Unity's bottom-left origin. The original shaft runs
        // diagonally; rotate the sprite only, keeping physics along transform.right.
        private static readonly Vector2 SuppliedSpearGripPixel = new(24.5f, 25.5f);
        private static readonly Vector2 SuppliedSpearTipPixel = new(56.5f, 9.5f);
        private TrailRenderer trail;
        private float returnTimer;
        private float offscreenTimer;
        private float throwFlashTimer;

        public event Action<SpearState> StateChanged;

        public SpearState State { get; private set; } = SpearState.Held;
        public Vector2 Position => transform.position;
        public bool CanPull => State == SpearState.Anchored;
        public bool IsDamageableAnchor => State == SpearState.Anchored && damageableAnchor;
        public bool IsAnchoredTo(Collider2D collider) => State == SpearState.Anchored && collider &&
            (magneticTarget != null
                ? PrototypeComponentLookup.FindInterfaceInParents<IPrototypeMagneticTarget>(collider) == magneticTarget
                : groundAnchorCollider == collider);
        public bool IsAnchorHitLocationInRange(Vector2 attackCenter) => State == SpearState.Anchored &&
            (magneticTarget is not MagneticBoss boss ||
             Vector2.Distance(attackCenter, boss.CorePosition) <= boss.Stats.CoreHitRadius);
        public Vector2 AnchorPosition => State == SpearState.Anchored ? ResolveAnchorPosition() : transform.position;
        public bool LastThrowAssisted { get; private set; }
        public bool ActionAimAvailable => previewHasAnchor && State == SpearState.Held &&
                                          owner != null && owner.CanShowThrowAim;
        public float ActionAimDistance => ActionAimAvailable ? previewAimDistance : 0f;
        public bool VisualAimGuideVisible => aimGuide != null && aimGuide.enabled;
        public bool UsesSuppliedSpearSprite => spearSpriteRenderer != null && spearSpriteRenderer.sprite != null;
        public Vector2 VisualTipPosition => spearTipVisual != null
            ? (Vector2)spearTipVisual.position : Position;
        public float VisualTipAlignmentError => State == SpearState.Anchored
            ? Vector2.Distance(VisualTipPosition, AnchorPosition) : 0f;
        public Vector2 VisualTailPosition => spearTailVisual ? (Vector2)spearTailVisual.position : Position;
        public float VisualTailRadius => spearTailRadius;
        public Vector2 VisualGripPosition => spearVisualRoot != null
            ? (Vector2)spearVisualRoot.position : Position;
        private PrototypePlayerCombatDefinition CombatSettings =>
            combat ??= owner != null ? owner.CombatSettings : PrototypeGameplaySettings.GetPlayerCombat();

        public void Initialize(MagneticSpearPlayer targetOwner)
        {
            owner = targetOwner;
            combat = owner != null ? owner.CombatSettings : PrototypeGameplaySettings.GetPlayerCombat();
            BuildVisuals();
            ForceHeld();
        }

        private void Update()
        {
            throwFlashTimer = Mathf.Max(0f, throwFlashTimer - Time.deltaTime);
            if (State == SpearState.Held && owner != null)
            {
                transform.position = owner.CatchPoint;
                transform.right = owner.AimDirection;
            }
            else if (State == SpearState.Anchored)
            {
                if (AnchorWasDestroyed())
                {
                    BeginReturn();
                }
                else
                {
                    transform.position = ResolveAnchorPosition();
                }
            }

            TickOffscreenRecovery();
            ApplyVisualState();
            UpdateAimGuide();
        }

        private void FixedUpdate()
        {
            switch (State)
            {
                case SpearState.Flying:
                    TickFlying();
                    break;
                case SpearState.Returning:
                    TickReturning();
                    break;
            }
        }

        public bool Throw(Vector2 direction, bool assistAim = false)
        {
            if (owner == null || State != SpearState.Held || direction.sqrMagnitude < 0.01f)
            {
                return false;
            }

            // This marks the normal assisted input, not whether its direction changed.
            // A moving target can enter the flight path after an empty preview.
            LastThrowAssisted = assistAim && MagneticActionAssistProfile.Current.Enabled;
            // Re-evaluate from the current hand position. A preview from a previous frame
            // must never become an invisible lock on a moving platform or a covered wall.
            if (assistAim && TryGetActionAim(direction, out var assistedDirection, out _))
            {
                direction = assistedDirection;
            }

            ReleaseAnchor();
            transform.SetParent(null, true);
            transform.position = owner.CatchPoint;
            transform.right = direction.normalized;
            throwOrigin = transform.position;
            var speedMultiplier = owner.IsGrounded ? 1f : airborneThrowSpeedMultiplier;
            velocity = direction.normalized * CombatSettings.ThrowSpeed * speedMultiplier;
            throwFlashTimer = 0.1f;
            returnHitTargets.Clear();
            SetState(SpearState.Flying);
            owner.NotifySpearVisualThrow(direction);
            PrototypeAudio2D.Play(PrototypeSound.Throw, transform.position);
            return true;
        }

        public void BeginReturn()
        {
            if (State == SpearState.Held || State == SpearState.Returning)
            {
                return;
            }

            ReleaseAnchor();
            transform.SetParent(null, true);
            returnTimer = 0f;
            offscreenTimer = 0f;
            returnHitTargets.Clear();
            SetState(SpearState.Returning);
            PrototypeAudio2D.Play(PrototypeSound.Recall, transform.position);
        }

        public void ForceHeld()
        {
            ReleaseAnchor();
            LastThrowAssisted = false;
            returnTimer = 0f;
            offscreenTimer = 0f;
            velocity = Vector2.zero;
            returnHitTargets.Clear();
            if (owner != null)
            {
                owner.NotifySpearRecoveryWithoutCatch();
                transform.position = owner.CatchPoint;
                transform.right = owner.AimDirection;
            }

            SetState(SpearState.Held);
        }

        public bool DebugThrowAt(Vector2 worldPosition)
        {
            var origin = owner != null ? owner.CatchPoint : (Vector2)transform.position;
            return Throw(worldPosition - origin);
        }

        public bool TryGetActionAim(Vector2 requestedDirection, out Vector2 direction,
            out Vector2 anchorPoint)
        {
            var profile = MagneticActionAssistProfile.Current;
            if (!profile.Enabled)
            {
                return TryGetLegacyAssistedAim(requestedDirection, out direction, out anchorPoint);
            }

            direction = requestedDirection.normalized;
            anchorPoint = Vector2.zero;
            if (owner == null || requestedDirection.sqrMagnitude < 0.01f ||
                CombatSettings.MaximumRange <= 0f)
            {
                return false;
            }

            var origin = owner.CatchPoint;
            var hasDirect = TryFindAnchorOnRay(origin, direction, out var directPoint, out var directDamageable);
            // A deliberately aimed enemy takes precedence over traversal assistance,
            // including an enemy that is itself a valid magnetic anchor.
            if (directDamageable)
            {
                anchorPoint = directPoint;
                return hasDirect;
            }

            var requested = direction;
            var cone = Mathf.Clamp(profile.AimConeDegrees, 0f, 30f);
            var minimumDistance = Mathf.Clamp(profile.MinimumTargetDistance, 0f, CombatSettings.MaximumRange);
            var preferredDistance = Mathf.Clamp(profile.PreferredThrowDistance, minimumDistance,
                CombatSettings.MaximumRange);
            var comfortableBand = Mathf.Max(0.1f, profile.ComfortableDistanceBand);
            var distanceWeight = Mathf.Clamp(profile.DistancePreferenceWeight, 0f, 0.49f);
            var hasComfortableCandidate = false;
            var hasCloseCandidate = false;
            var bestScore = float.PositiveInfinity;
            var bestCloseScore = float.PositiveInfinity;
            var bestDirection = requested;
            var bestPoint = Vector2.zero;
            var closeDirection = requested;
            var closePoint = Vector2.zero;

            void ConsiderCandidate(Vector2 candidateDirection, Vector2 candidatePoint, float angularOffset)
            {
                var distance = Vector2.Distance(origin, candidatePoint);
                // Circle casts have a radius, but the selected surface itself must still
                // fit the actual spear range. This never extends or teleports a throw.
                if (distance > CombatSettings.MaximumRange + 0.001f)
                {
                    return;
                }

                var aimCost = cone > 0.001f ? Mathf.Abs(angularOffset) / cone : 0f;
                var distanceCost = Mathf.Clamp01(Mathf.Abs(distance - preferredDistance) / comfortableBand);
                var score = aimCost * (1f - distanceWeight) + distanceCost * distanceWeight;
                if (distance < minimumDistance)
                {
                    if (score < bestCloseScore)
                    {
                        bestCloseScore = score;
                        closeDirection = candidateDirection;
                        closePoint = candidatePoint;
                        hasCloseCandidate = true;
                    }
                    return;
                }

                if (score < bestScore)
                {
                    bestScore = score;
                    bestDirection = candidateDirection;
                    bestPoint = candidatePoint;
                    hasComfortableCandidate = true;
                }
            }

            if (hasDirect)
            {
                ConsiderCandidate(requested, directPoint, 0f);
            }

            // Sample the collider surface, never a Tilemap's transform or bounds center.
            // Every ray respects the same spear-width collision and first-hit occlusion
            // used in flight, so a wall cannot expose a magnetic target behind it.
            var steps = Mathf.CeilToInt(cone / 2f);
            for (var step = 1; step <= steps; step++)
            {
                var degrees = cone * step / steps;
                var angle = degrees * Mathf.Deg2Rad;
                var cosine = Mathf.Cos(angle);
                var sine = Mathf.Sin(angle);
                var left = new Vector2(requested.x * cosine - requested.y * sine,
                    requested.x * sine + requested.y * cosine);
                var right = new Vector2(requested.x * cosine + requested.y * sine,
                    -requested.x * sine + requested.y * cosine);
                if (TryFindAnchorOnRay(origin, left, out var leftPoint, out _))
                {
                    ConsiderCandidate(left, leftPoint, degrees);
                }
                if (TryFindAnchorOnRay(origin, right, out var rightPoint, out _))
                {
                    ConsiderCandidate(right, rightPoint, degrees);
                }
            }

            if (hasComfortableCandidate)
            {
                direction = bestDirection;
                anchorPoint = bestPoint;
                return true;
            }

            // A close wall remains usable when it is the only visible anchor. Do not
            // remove precision or strand the player just because the ideal band is empty.
            if (hasCloseCandidate)
            {
                direction = closeDirection;
                anchorPoint = closePoint;
                return true;
            }

            return false;
        }

        private bool TryGetLegacyAssistedAim(Vector2 requestedDirection, out Vector2 direction,
            out Vector2 anchorPoint)
        {
            direction = requestedDirection.normalized;
            anchorPoint = Vector2.zero;
            if (owner == null || requestedDirection.sqrMagnitude < 0.01f ||
                CombatSettings.MaximumRange <= 0f)
            {
                return false;
            }

            var origin = owner.CatchPoint;
            if (TryFindAnchorOnRay(origin, direction, out anchorPoint, out var directDamageable))
            {
                return true;
            }

            // Do not pull a deliberate shot away from an enemy on the aim ray.
            if (directDamageable || aimAssistAngle <= 0f)
            {
                return false;
            }

            // Sample narrow rays instead of aiming at a Tilemap's transform/bounds.
            // Every candidate must be the first real collision on its own path.
            const int steps = 6;
            for (var step = 1; step <= steps; step++)
            {
                var angle = aimAssistAngle * step / steps * Mathf.Deg2Rad;
                var cosine = Mathf.Cos(angle);
                var sine = Mathf.Sin(angle);
                var left = new Vector2(direction.x * cosine - direction.y * sine,
                    direction.x * sine + direction.y * cosine);
                var right = new Vector2(direction.x * cosine + direction.y * sine,
                    -direction.x * sine + direction.y * cosine);
                var hasLeft = TryFindAnchorOnRay(origin, left, out var leftPoint, out _);
                var hasRight = TryFindAnchorOnRay(origin, right, out var rightPoint, out _);
                if (!hasLeft && !hasRight)
                {
                    continue;
                }

                var useLeft = hasLeft && (!hasRight ||
                    (leftPoint - origin).sqrMagnitude <= (rightPoint - origin).sqrMagnitude);
                direction = useLeft ? left : right;
                anchorPoint = useLeft ? leftPoint : rightPoint;
                return true;
            }

            return false;
        }

        private bool TryFindAnchorOnRay(Vector2 origin, Vector2 direction,
            out Vector2 anchorPoint, out bool hitsDamageable)
        {
            anchorPoint = Vector2.zero;
            hitsDamageable = false;
            var filter = new ContactFilter2D { useTriggers = Physics2D.queriesHitTriggers };
            filter.SetLayerMask(Physics2D.DefaultRaycastLayers);
            Physics2D.CircleCast(origin, CombatSettings.AnchorAssistRadius, direction,
                filter, aimHits, CombatSettings.MaximumRange);

            var nearestDistance = float.PositiveInfinity;
            Collider2D nearestCollider = null;
            IPrototypeMagneticTarget nearestTarget = null;
            RaycastHit2D nearestHit = default;
            foreach (var hit in aimHits)
            {
                if (hit.collider == null || hit.collider.transform.IsChildOf(owner.transform))
                {
                    continue;
                }

                var target = PrototypeComponentLookup.FindInterfaceInParents<IPrototypeMagneticTarget>(hit.collider);
                if ((hit.collider.isTrigger && target == null) || hit.distance >= nearestDistance)
                {
                    continue;
                }

                nearestDistance = hit.distance;
                nearestCollider = hit.collider;
                nearestTarget = target;
                nearestHit = hit;
                anchorPoint = hit.point == Vector2.zero
                    ? hit.collider.ClosestPoint(origin + direction * Mathf.Min(
                        CombatSettings.ThrowSpeed * Time.fixedDeltaTime, CombatSettings.MaximumRange))
                    : hit.point;
            }

            if (nearestCollider == null)
            {
                return false;
            }

            hitsDamageable =
                PrototypeComponentLookup.FindInterfaceInParents<IPrototypeDamageable>(nearestCollider) != null;
            return nearestTarget != null
                ? nearestTarget.CanAnchor(direction, anchorPoint)
                : !hitsDamageable && CanAnchorToGround(nearestHit, direction);
        }

        private static bool CanAnchorToGround(RaycastHit2D hit, Vector2 direction)
        {
            // Ordinary terrain accepts a downward spear on its walkable top.
            // Keep side/underside material rules and trigger/hazard behavior intact.
            // Initial overlaps have a synthetic normal, so cannot identify a floor.
            return hit.collider && !hit.collider.isTrigger && hit.distance > 0f &&
                   direction.y < -.01f && hit.normal.y >= .5f &&
                   hit.collider.GetComponentInParent<GroundSurface2D>() != null &&
                   hit.collider.GetComponentInParent<PrototypeHazard>() == null;
        }

        private void UpdateAimGuide()
        {
            if (aimGuide == null || aimReticle == null)
            {
                return;
            }

            if (!showAimGuide || owner == null || !owner.CanShowThrowAim ||
                State != SpearState.Held)
            {
                aimGuide.enabled = false;
                aimReticle.enabled = false;
                previewHasAnchor = false;
                previewAimDistance = 0f;
                nextAimPreviewTime = 0f;
                return;
            }

            if (Time.time >= nextAimPreviewTime)
            {
                previewHasAnchor = TryGetActionAim(owner.AimDirection, out _, out previewAnchor);
                previewAimDistance = previewHasAnchor ? Vector2.Distance(owner.CatchPoint, previewAnchor) : 0f;
                nextAimPreviewTime = Time.time + 0.05f;
            }

            aimGuide.enabled = previewHasAnchor;
            aimReticle.enabled = previewHasAnchor;
            if (!previewHasAnchor)
            {
                return;
            }

            aimGuide.SetPosition(0, owner.CatchPoint);
            aimGuide.SetPosition(1, previewAnchor);
            const float radius = 0.36f;
            aimReticle.SetPosition(0, previewAnchor + Vector2.up * radius);
            aimReticle.SetPosition(1, previewAnchor + Vector2.right * radius);
            aimReticle.SetPosition(2, previewAnchor + Vector2.down * radius);
            aimReticle.SetPosition(3, previewAnchor + Vector2.left * radius);
        }

        private void TickFlying()
        {
            var start = (Vector2)transform.position;
            var remainingRange = CombatSettings.MaximumRange - Vector2.Distance(throwOrigin, start);
            if (remainingRange <= 0.001f)
            {
                BeginReturn();
                return;
            }

            var delta = velocity.normalized * Mathf.Min(velocity.magnitude * Time.fixedDeltaTime, remainingRange);
            if (TryResolveFlightHit(start, delta))
            {
                return;
            }

            transform.position = start + delta;
            transform.right = velocity.normalized;
            if (Vector2.Distance(throwOrigin, transform.position) >= CombatSettings.MaximumRange - 0.001f)
            {
                BeginReturn();
            }
        }

        private bool TryResolveFlightHit(Vector2 start, Vector2 delta)
        {
            if (delta.sqrMagnitude <= 0f)
            {
                return false;
            }

            var settings = CombatSettings;
            var hits = Physics2D.CircleCastAll(start, settings.AnchorAssistRadius, delta.normalized,
                    delta.magnitude + settings.CollisionPadding)
                .OrderBy(hit => hit.distance);
            foreach (var hit in hits)
            {
                if (hit.collider == null || owner == null ||
                    hit.collider.transform.IsChildOf(owner.transform))
                {
                    continue;
                }

                var point = hit.point == Vector2.zero ? hit.collider.ClosestPoint(start + delta) : hit.point;
                var target = PrototypeComponentLookup.FindInterfaceInParents<IPrototypeMagneticTarget>(hit.collider);
                if (hit.collider.isTrigger && target == null)
                {
                    continue;
                }

                var damageable = PrototypeComponentLookup.FindInterfaceInParents<IPrototypeDamageable>(hit.collider);
                if (target != null && target.CanAnchor(velocity.normalized, point))
                {
                    AnchorTo(target, point, damageable != null);
                    damageable?.ApplyDamage(settings.ThrowDamage, DamageKind.SpearThrow, point, velocity.normalized);
                    return true;
                }

                if (target == null && damageable == null && CanAnchorToGround(hit, velocity.normalized))
                {
                    AnchorTo(null, point, false, hit.collider);
                    return true;
                }

                transform.position = point - velocity.normalized * settings.CollisionPadding;
                if (damageable != null)
                {
                    if (damageable.ApplyDamage(settings.ThrowDamage, DamageKind.SpearThrow, point, velocity.normalized))
                        owner.Effects?.Impact(point);
                }

                BeginReturn();
                return true;
            }

            return false;
        }

        private void AnchorTo(IPrototypeMagneticTarget target, Vector2 hitPoint, bool isDamageable,
            Collider2D groundCollider = null)
        {
            ReleaseAnchor();
            magneticTarget = target;
            groundAnchorCollider = groundCollider;
            damageableAnchor = isDamageable;
            anchorTransform = target != null ? target.AnchorTransform : groundCollider.transform;
            fixedAnchorPosition = target != null ? target.GetAnchorPosition(hitPoint) : hitPoint;
            anchorLocalOffset = anchorTransform != null
                ? (Vector2)anchorTransform.InverseTransformPoint(fixedAnchorPosition)
                : Vector2.zero;
            transform.position = fixedAnchorPosition;
            velocity = Vector2.zero;
            magneticTarget?.OnSpearAnchored(this);
            SetState(SpearState.Anchored);
            PrototypeAudio2D.Play(PrototypeSound.Anchor, transform.position);
            PrototypeCamera2D.Instance?.Shake(CombatSettings.AnchorShakeDuration,
                CombatSettings.AnchorShakeMagnitude);
        }

        private void TickReturning()
        {
            if (owner == null)
            {
                return;
            }

            var start = (Vector2)transform.position;
            var toOwner = owner.CatchPoint - start;
            var settings = CombatSettings;
            if (toOwner.magnitude <= settings.SpearCatchRadius)
            {
                owner.NotifySpearCaught();
                ForceHeld();
                return;
            }

            var returnSpeed = settings.ReturnSpeed *
                              (owner.HasBufferedThrow ? queuedReturnSpeedMultiplier : 1f);
            var delta = toOwner.normalized * Mathf.Min(returnSpeed * Time.fixedDeltaTime, toOwner.magnitude);
            DamageAlongReturn(start, delta);
            transform.position = start + delta;
            transform.right = -toOwner.normalized;
            returnTimer += Time.fixedDeltaTime;
            if (Vector2.Distance(transform.position, owner.CatchPoint) <= settings.SpearCatchRadius)
            {
                owner.NotifySpearCaught();
                ForceHeld();
            }
            else if (returnTimer >= settings.ReturnTimeout)
            {
                ForceHeld();
            }
        }

        private void DamageAlongReturn(Vector2 start, Vector2 delta)
        {
            var settings = CombatSettings;
            foreach (var hit in Physics2D.CircleCastAll(start, settings.ReturnHitRadius, delta.normalized,
                         delta.magnitude + settings.CollisionPadding))
            {
                if (hit.collider == null || owner == null || hit.collider.transform.IsChildOf(owner.transform))
                {
                    continue;
                }

                var damageable = PrototypeComponentLookup.FindInterfaceInParents<IPrototypeDamageable>(hit.collider);
                if (damageable == null || damageable is not MonoBehaviour behaviour ||
                    !returnHitTargets.Add(behaviour.GetInstanceID()))
                {
                    continue;
                }

                if (damageable.ApplyDamage(settings.ReturnDamage, DamageKind.SpearRecall, hit.point, delta.normalized))
                    owner.Effects?.Impact(hit.point);
            }
        }

        private void TickOffscreenRecovery()
        {
            // A live physical tether must not disappear when its anchor leaves the camera.
            if (State == SpearState.Held ||
                (State == SpearState.Anchored && owner != null && owner.HasTraversalTether))
            {
                offscreenTimer = 0f;
                return;
            }

            var activeCamera = Camera.main;
            if (activeCamera == null)
            {
                return;
            }

            var viewport = activeCamera.WorldToViewportPoint(transform.position);
            var visible = viewport.z > 0f && viewport.x >= -0.04f && viewport.x <= 1.04f &&
                          viewport.y >= -0.04f && viewport.y <= 1.04f;
            offscreenTimer = visible ? 0f : offscreenTimer + Time.deltaTime;
            if (offscreenTimer < CombatSettings.OffscreenTimeout)
            {
                return;
            }

            offscreenTimer = 0f;
            if (State == SpearState.Returning)
            {
                ForceHeld();
            }
            else
            {
                BeginReturn();
            }
        }

        private Vector2 ResolveAnchorPosition()
        {
            return anchorTransform != null
                ? (Vector2)anchorTransform.TransformPoint(anchorLocalOffset)
                : fixedAnchorPosition;
        }

        private bool AnchorWasDestroyed()
        {
            if (magneticTarget == null)
                return !groundAnchorCollider || !groundAnchorCollider.enabled ||
                       !groundAnchorCollider.gameObject.activeInHierarchy;
            return magneticTarget is MonoBehaviour behaviour && behaviour == null;
        }

        private void ReleaseAnchor()
        {
            if (magneticTarget != null && !(magneticTarget is MonoBehaviour behaviour && behaviour == null))
            {
                magneticTarget.OnSpearReleased(this);
            }

            magneticTarget = null;
            groundAnchorCollider = null;
            anchorTransform = null;
            damageableAnchor = false;
        }

        private void SetState(SpearState next)
        {
            if (State == next)
            {
                ApplyVisualState();
                return;
            }

            State = next;
            if (trail != null)
            {
                trail.emitting = next != SpearState.Held;
                if (next == SpearState.Held)
                {
                    trail.Clear();
                }
            }

            ApplyVisualState();
            owner?.NotifyEffectSpearState(next);
            StateChanged?.Invoke(next);
        }

        private void BuildVisuals()
        {
            if (spearVisualRoot != null) return;
            // The parent remains the real projectile/anchor. Only this child is
            // resized and offset, so visual contact cannot change reach or hits.
            spearVisualRoot = new GameObject("Spear Visuals - Tip Aligned").transform;
            spearVisualRoot.SetParent(transform, false);
            if (!BuildSuppliedSpearVisual()) BuildFallbackSpearVisual();
            spearVisualTipOffset = transform.InverseTransformPoint(spearTipVisual.position);
            trail = PrototypeShapeFactory.Trail(gameObject, "Spear State Trail",
                new Color(0.24f, 0.77f, 1f, 0.9f), new Color(0.24f, 0.77f, 1f, 0f), 0.18f, 0.14f, 29);

            aimGuide = PrototypeShapeFactory.Line(gameObject, "Assisted Throw Path",
                new Color(0.57f, 0.79f, 0.85f, 0.08f), new Color(0.57f, 0.79f, 0.85f, 0.28f),
                0.025f, 0.025f, 33);
            aimGuide.useWorldSpace = true;
            aimGuide.positionCount = 2;
            aimGuide.enabled = false;
            aimReticle = PrototypeShapeFactory.Line(gameObject, "Magnetic Aim Reticle",
                new Color(0.25f, 1f, 0.88f, 0.95f), new Color(0.25f, 1f, 0.88f, 0.95f),
                0.045f, 0.045f, 34);
            aimReticle.useWorldSpace = true;
            aimReticle.positionCount = 4;
            aimReticle.loop = true;
            aimReticle.enabled = false;
        }

        private bool BuildSuppliedSpearVisual()
        {
            var sprite = Resources.Load<Sprite>(SuppliedSpearResourcePath);
            if (sprite == null) return false;

            var artwork = new GameObject("Supplied Spear Sprite").transform;
            artwork.SetParent(spearVisualRoot, false);
            spearSpriteRenderer = artwork.gameObject.AddComponent<SpriteRenderer>();
            spearSpriteRenderer.sprite = sprite;
            spearSpriteRenderer.sortingOrder = 31;
            spearSpriteRenderer.color = Color.white;

            var grip = (SuppliedSpearGripPixel - sprite.pivot) / sprite.pixelsPerUnit;
            var tip = (SuppliedSpearTipPixel - sprite.pivot) / sprite.pixelsPerUnit;
            var axis = tip - grip;
            var rotation = Quaternion.Euler(0f, 0f, -Mathf.Atan2(axis.y, axis.x) * Mathf.Rad2Deg);
            // Preserve the established hand-to-tip reach without distorting the
            // supplied pixel art or altering projectile range and collision casts.
            var scale = SpearVisualTipLocalX * SpearVisualLengthScale / axis.magnitude;
            artwork.localRotation = rotation;
            artwork.localScale = Vector3.one * scale;
            artwork.localPosition = -(rotation * ((Vector3)grip * scale));

            spearTipVisual = new GameObject("Spear Artwork Tip").transform;
            spearTipVisual.SetParent(artwork, false);
            spearTipVisual.localPosition = tip;
            spearTailVisual = new GameObject("Spear Artwork Tail").transform;
            spearTailVisual.SetParent(artwork, false);
            spearTailVisual.localPosition = (new Vector2(4.5f, 35.5f) - sprite.pivot) / sprite.pixelsPerUnit;
            spearTailRadius = 5f / sprite.pixelsPerUnit * scale;
            return true;
        }

        private void BuildFallbackSpearVisual()
        {
            spearVisualRoot.localScale = new Vector3(SpearVisualLengthScale, 0.74f, 1f);
            var shaft = PrototypeShapeFactory.Box(spearVisualRoot, "Spear Shaft", Vector2.zero, new Vector2(3.35f, 0.14f),
                new Color(0.18f, 0.22f, 0.28f), 30);
            shaft.transform.localPosition = new Vector3(0.2f, 0f, 0f);
            shaftRenderer = shaft.GetComponent<MeshRenderer>();

            var blade = PrototypeShapeFactory.Triangle(spearVisualRoot, "Double-edged Spear Tip", Vector2.zero,
                new Vector2(0.72f, 0.62f), new Color(0.85f, 0.89f, 0.93f), 31);
            blade.transform.localPosition = new Vector3(2.05f, 0f, 0f);
            spearTipVisual = new GameObject("Spear Fallback Tip").transform;
            spearTipVisual.SetParent(blade.transform, false);
            spearTipVisual.localPosition = new Vector3(0.5f, 0f, 0f);
            var cap = PrototypeShapeFactory.Box(spearVisualRoot, "Rear Cap", Vector2.zero, new Vector2(0.32f, 0.32f),
                new Color(0.25f, 0.31f, 0.38f), 31);
            cap.transform.localPosition = new Vector3(-1.58f, 0f, 0f);
            spearTailVisual = cap.transform;
            spearTailRadius = cap.GetComponent<MeshRenderer>().bounds.extents.magnitude;

            var state = PrototypeShapeFactory.Circle(spearVisualRoot, "State Ring", Vector2.zero, new Vector2(0.34f, 0.34f),
                new Color(1f, 0.35f, 0.24f), 32, 16);
            state.transform.localPosition = new Vector3(-1.18f, 0f, 0f);
            stateRenderer = state.GetComponent<MeshRenderer>();
        }

        internal void SetReviewedBodyVisible(bool visible)
        {
            // The reviewed body already contains its held spear. Keep the live
            // projectile, anchors and return path visible whenever it leaves hand.
            if (spearVisualRoot != null)
                spearVisualRoot.gameObject.SetActive(!(visible && State == SpearState.Held));
            if (trail != null)
            {
                bool hideHeldTrail = visible && State == SpearState.Held;
                trail.enabled = !hideHeldTrail;
                if (hideHeldTrail)
                {
                    trail.emitting = false;
                    trail.Clear();
                }
            }
            // The player calls this again after selecting and positioning its
            // LateUpdate sprite, keeping the visible grip on that frame's hand.
            UpdateVisualAlignment();
        }

        private void UpdateVisualAlignment()
        {
            if (spearVisualRoot == null) return;
            spearVisualRoot.localRotation = Quaternion.identity;
            if (State == SpearState.Held)
            {
                var gripOffset = Vector3.zero;
                if (owner != null && owner.TryGetReviewedTraversalGrip(out var worldGrip))
                    gripOffset = transform.InverseTransformPoint(worldGrip);
                var thrust = owner != null ? owner.VisualAttackStrength * .30f : 0f;
                spearVisualRoot.localPosition = gripOffset + new Vector3(thrust, 0f, 0f);
            }
            // Only artwork moves: the projectile, catch point, aim and anchor
            // retain their existing gameplay coordinates in every state.
            else spearVisualRoot.localPosition = -spearVisualTipOffset;
        }

        private void ApplyVisualState()
        {
            SetReviewedBodyVisible(owner != null && owner.ReviewedSpriteContainsSpear);
            if (State != SpearState.Held)
            {
                if (aimGuide != null) aimGuide.enabled = false;
                if (aimReticle != null) aimReticle.enabled = false;
                previewHasAnchor = false;
                previewAimDistance = 0f;
                nextAimPreviewTime = 0f;
            }
            var color = State switch
            {
                SpearState.Held => new Color(0.72f, 0.77f, 0.82f),
                SpearState.Flying => throwFlashTimer > 0f
                    ? new Color(1f, 0.35f, 0.24f)
                    : new Color(0.24f, 0.77f, 1f),
                SpearState.Anchored => new Color(0.24f, 0.77f, 1f),
                SpearState.Returning => new Color(0.29f, 0.87f, 0.5f),
                _ => Color.white
            };
            PrototypeShapeFactory.SetColor(stateRenderer, color);
            PrototypeShapeFactory.SetColor(shaftRenderer, Color.Lerp(new Color(0.18f, 0.22f, 0.28f), color, 0.2f));
            if (trail != null)
            {
                trail.startColor = color;
                var end = color;
                end.a = 0f;
                trail.endColor = end;
            }
        }
    }
}
