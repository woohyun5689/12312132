using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MagneticSpearPrototype
{
    public enum PrototypeEnemyKind
    {
        Standard,
        Boss
    }

    public enum PrototypeItemKind
    {
        Weapon,
        KeyItem
    }

    public enum PrototypeDialogueCategory
    {
        Tutorial,
        Checkpoint,
        System,
        Hud
    }

    public enum PrototypeSoundSourceType
    {
        SynthTone,
        AssetClip
    }

    [Serializable]
    public sealed class PrototypePlayerMovementDefinition
    {
        [SerializeField] private string stageId = PrototypeGameDatabase.DefaultStageId;
        [SerializeField] private string profileId = PrototypeGameDatabase.DefaultPlayerProfileId;
        [SerializeField] private string displayName;
        [SerializeField] private float runSpeed = 5.5f;
        [SerializeField] private float groundAccelerationTime = 0.12f;
        [SerializeField] private float airAcceleration = 27f;
        [SerializeField] private float jumpVelocity = 16f;
        [SerializeField] private float doubleJumpVelocity = 13.3f;
        [SerializeField] private float jumpReleaseMultiplier = 0.5f;
        [SerializeField] private float coyoteTime = 0.10f;
        [SerializeField] private float jumpBufferTime = 0.12f;
        [SerializeField] private float dashDistance = 3.5f;
        [SerializeField] private float dashDuration = 0.18f;
        [SerializeField] private float dashCooldown = 0.26f;
        [SerializeField] private float gravityScale = 4f;
        [SerializeField] private float pullGravityScale = 0.3f;
        [SerializeField] private float pullSpeed = 12f;
        [SerializeField] private float pullAcceleration = 42f;
        [SerializeField] private float pullTurnDegrees = 120f;
        [SerializeField] private float pullInputInfluence = 0.34f;
        [SerializeField] private float arrivalRadius = 0.75f;
        [SerializeField] private float arrivalChoiceWindow = 0.12f;
        [SerializeField] private float groundProbeOffsetY = -0.08f;
        [SerializeField] private float groundProbeRadius = 0.19f;
        [SerializeField] private bool enabled = true;
        [SerializeField] private string notes;

        public string StageId => stageId;
        public string ProfileId => profileId;
        public string DisplayName => displayName;
        public float RunSpeed => runSpeed;
        public float GroundAccelerationTime => groundAccelerationTime;
        public float AirAcceleration => airAcceleration;
        public float JumpVelocity => jumpVelocity;
        public float DoubleJumpVelocity => doubleJumpVelocity;
        public float JumpReleaseMultiplier => jumpReleaseMultiplier;
        public float CoyoteTime => coyoteTime;
        public float JumpBufferTime => jumpBufferTime;
        public float DashDistance => dashDistance;
        public float DashDuration => dashDuration;
        public float DashCooldown => dashCooldown;
        public float GravityScale => gravityScale;
        public float PullGravityScale => pullGravityScale;
        public float PullSpeed => pullSpeed;
        public float PullAcceleration => pullAcceleration;
        public float PullTurnDegrees => pullTurnDegrees;
        public float PullInputInfluence => pullInputInfluence;
        public float ArrivalRadius => arrivalRadius;
        public float ArrivalChoiceWindow => arrivalChoiceWindow;
        public float GroundProbeOffsetY => groundProbeOffsetY;
        public float GroundProbeRadius => groundProbeRadius;
        public bool Enabled => enabled;
        public string Notes => notes;
        public string StableKey => $"{stageId}|{profileId}";

        public void Configure(
            string targetStageId,
            string targetProfileId,
            string targetDisplayName,
            float targetRunSpeed,
            float targetGroundAccelerationTime,
            float targetAirAcceleration,
            float targetJumpVelocity,
            float targetDoubleJumpVelocity,
            float targetJumpReleaseMultiplier,
            float targetCoyoteTime,
            float targetJumpBufferTime,
            float targetDashDistance,
            float targetDashDuration,
            float targetDashCooldown,
            float targetGravityScale,
            float targetPullGravityScale,
            float targetPullSpeed,
            float targetPullAcceleration,
            float targetPullTurnDegrees,
            float targetPullInputInfluence,
            float targetArrivalRadius,
            float targetArrivalChoiceWindow,
            float targetGroundProbeOffsetY,
            float targetGroundProbeRadius,
            bool isEnabled,
            string description)
        {
            stageId = PrototypeDefinitionSanitizer.Key(targetStageId, PrototypeGameDatabase.DefaultStageId);
            profileId = PrototypeDefinitionSanitizer.Key(targetProfileId, PrototypeGameDatabase.DefaultPlayerProfileId);
            displayName = PrototypeDefinitionSanitizer.Text(targetDisplayName);
            runSpeed = PrototypeDefinitionSanitizer.NonNegative(targetRunSpeed, 5.5f);
            groundAccelerationTime = PrototypeDefinitionSanitizer.Positive(targetGroundAccelerationTime, 0.12f);
            airAcceleration = PrototypeDefinitionSanitizer.NonNegative(targetAirAcceleration, 27f);
            jumpVelocity = PrototypeDefinitionSanitizer.Finite(targetJumpVelocity, 16f);
            doubleJumpVelocity = PrototypeDefinitionSanitizer.Finite(targetDoubleJumpVelocity, 13.3f);
            jumpReleaseMultiplier = PrototypeDefinitionSanitizer.ClampUnit(targetJumpReleaseMultiplier, 0.5f);
            coyoteTime = PrototypeDefinitionSanitizer.NonNegative(targetCoyoteTime, 0.10f);
            jumpBufferTime = PrototypeDefinitionSanitizer.NonNegative(targetJumpBufferTime, 0.12f);
            dashDistance = PrototypeDefinitionSanitizer.NonNegative(targetDashDistance, 3.5f);
            dashDuration = PrototypeDefinitionSanitizer.Positive(targetDashDuration, 0.18f);
            dashCooldown = PrototypeDefinitionSanitizer.NonNegative(targetDashCooldown, 0.26f);
            gravityScale = PrototypeDefinitionSanitizer.NonNegative(targetGravityScale, 4f);
            pullGravityScale = PrototypeDefinitionSanitizer.NonNegative(targetPullGravityScale, 0.3f);
            pullSpeed = PrototypeDefinitionSanitizer.NonNegative(targetPullSpeed, 12f);
            pullAcceleration = PrototypeDefinitionSanitizer.NonNegative(targetPullAcceleration, 42f);
            pullTurnDegrees = PrototypeDefinitionSanitizer.NonNegative(targetPullTurnDegrees, 120f);
            pullInputInfluence = PrototypeDefinitionSanitizer.NonNegative(targetPullInputInfluence, 0.34f);
            arrivalRadius = PrototypeDefinitionSanitizer.NonNegative(targetArrivalRadius, 0.75f);
            arrivalChoiceWindow = PrototypeDefinitionSanitizer.NonNegative(targetArrivalChoiceWindow, 0.12f);
            groundProbeOffsetY = PrototypeDefinitionSanitizer.Finite(targetGroundProbeOffsetY, -0.08f);
            groundProbeRadius = PrototypeDefinitionSanitizer.Positive(targetGroundProbeRadius, 0.19f);
            enabled = isEnabled;
            notes = description ?? string.Empty;
        }

        public static PrototypePlayerMovementDefinition CreateDefault(
            string targetStageId = PrototypeGameDatabase.DefaultStageId,
            string targetProfileId = PrototypeGameDatabase.DefaultPlayerProfileId)
        {
            var definition = new PrototypePlayerMovementDefinition();
            definition.Configure(targetStageId, targetProfileId, "Default Player Movement", 5.5f, 0.12f, 27f,
                16f, 13.3f, 0.5f, 0.10f, 0.12f, 3.5f, 0.18f, 0.26f, 4f, 0.3f, 12f, 42f,
                120f, 0.34f, 0.75f, 0.12f, -0.08f, 0.19f, true, string.Empty);
            return definition;
        }
    }

    [Serializable]
    public sealed class PrototypePlayerCombatDefinition
    {
        [SerializeField] private string stageId = PrototypeGameDatabase.DefaultStageId;
        [SerializeField] private string profileId = PrototypeGameDatabase.DefaultPlayerProfileId;
        [SerializeField] private string displayName;
        [SerializeField] private int maxHealth = 3;
        [SerializeField] private float invulnerabilityTime = 0.8f;
        [SerializeField] private float respawnInvulnerabilityTime = 0.25f;
        [SerializeField] private float hurtKnockbackX = 6f;
        [SerializeField] private float hurtKnockbackYMin = 5f;
        [SerializeField] private float attackBufferTime = 0.10f;
        [SerializeField] private float normalDamage = 1f;
        [SerializeField] private float normalRadius = 1.25f;
        [SerializeField] private float normalHitStop = 0.05f;
        [SerializeField] private float normalCooldown = 0.12f;
        [SerializeField] private float chargeTime = 0.6f;
        [SerializeField] private float chargedDamage = 2.2f;
        [SerializeField] private float chargedRadius = 1.65f;
        [SerializeField] private float chargedHitStop = 0.08f;
        [SerializeField] private float chargedCooldown = 0.24f;
        [SerializeField] private float chargedMinForwardSpeed = 10f;
        [SerializeField] private float magneticDamage = 1.4f;
        [SerializeField] private float magneticRadius = 1.35f;
        [SerializeField] private float magneticHitStop = 0.05f;
        [SerializeField] private float magneticCooldown = 0.16f;
        [SerializeField] private float catchDamage = 1.6f;
        [SerializeField] private float catchRadius = 1.45f;
        [SerializeField] private float catchHitStop = 0.08f;
        [SerializeField] private float attackCenterX = 0.95f;
        [SerializeField] private float attackCenterY = 1f;
        [SerializeField] private float attackAimYInfluence = 0.45f;
        [SerializeField] private float throwSpeed = 14f;
        [SerializeField] private float maximumRange = 18f;
        [SerializeField] private float throwDamage = 0.8f;
        [SerializeField] private float returnSpeed = 22f;
        [SerializeField] private float returnDamage = 0.56f;
        [SerializeField] private float returnTimeout = 0.8f;
        [SerializeField] private float offscreenTimeout = 1.5f;
        [SerializeField] private float anchorAssistRadius = 0.25f;
        [SerializeField] private float returnHitRadius = 0.35f;
        [SerializeField] private float spearCatchRadius = 0.48f;
        [SerializeField] private float collisionPadding = 0.05f;
        [SerializeField] private float anchorShakeDuration = 0.09f;
        [SerializeField] private float anchorShakeMagnitude = 0.1f;
        [SerializeField] private bool enabled = true;
        [SerializeField] private string notes;

        public string StageId => stageId;
        public string ProfileId => profileId;
        public string DisplayName => displayName;
        public int MaxHealth => maxHealth;
        public float InvulnerabilityTime => invulnerabilityTime;
        public float RespawnInvulnerabilityTime => respawnInvulnerabilityTime;
        public float HurtKnockbackX => hurtKnockbackX;
        public float HurtKnockbackYMin => hurtKnockbackYMin;
        public float AttackBufferTime => attackBufferTime;
        public float NormalDamage => normalDamage;
        public float NormalRadius => normalRadius;
        public float NormalHitStop => normalHitStop;
        public float NormalCooldown => normalCooldown;
        public float ChargeTime => chargeTime;
        public float ChargedDamage => chargedDamage;
        public float ChargedRadius => chargedRadius;
        public float ChargedHitStop => chargedHitStop;
        public float ChargedCooldown => chargedCooldown;
        public float ChargedMinForwardSpeed => chargedMinForwardSpeed;
        public float MagneticDamage => magneticDamage;
        public float MagneticRadius => magneticRadius;
        public float MagneticHitStop => magneticHitStop;
        public float MagneticCooldown => magneticCooldown;
        public float CatchDamage => catchDamage;
        public float CatchRadius => catchRadius;
        public float CatchHitStop => catchHitStop;
        public float AttackCenterX => attackCenterX;
        public float AttackCenterY => attackCenterY;
        public float AttackAimYInfluence => attackAimYInfluence;
        public float ThrowSpeed => throwSpeed;
        public float MaximumRange => maximumRange;
        public float ThrowDamage => throwDamage;
        public float ReturnSpeed => returnSpeed;
        public float ReturnDamage => returnDamage;
        public float ReturnTimeout => returnTimeout;
        public float OffscreenTimeout => offscreenTimeout;
        public float AnchorAssistRadius => anchorAssistRadius;
        public float ReturnHitRadius => returnHitRadius;
        public float SpearCatchRadius => spearCatchRadius;
        public float CatchRadiusDistance => spearCatchRadius;
        public float CollisionPadding => collisionPadding;
        public float AnchorShakeDuration => anchorShakeDuration;
        public float AnchorShakeMagnitude => anchorShakeMagnitude;
        public bool Enabled => enabled;
        public string Notes => notes;
        public string StableKey => $"{stageId}|{profileId}";

        public void Configure(
            string targetStageId,
            string targetProfileId,
            string targetDisplayName,
            int targetMaxHealth,
            float targetInvulnerabilityTime,
            float targetRespawnInvulnerabilityTime,
            float targetHurtKnockbackX,
            float targetHurtKnockbackYMin,
            float targetAttackBufferTime,
            float targetNormalDamage,
            float targetNormalRadius,
            float targetNormalHitStop,
            float targetNormalCooldown,
            float targetChargeTime,
            float targetChargedDamage,
            float targetChargedRadius,
            float targetChargedHitStop,
            float targetChargedCooldown,
            float targetChargedMinForwardSpeed,
            float targetMagneticDamage,
            float targetMagneticRadius,
            float targetMagneticHitStop,
            float targetMagneticCooldown,
            float targetCatchDamage,
            float targetCatchRadius,
            float targetCatchHitStop,
            float targetAttackCenterX,
            float targetAttackCenterY,
            float targetAttackAimYInfluence,
            float targetThrowSpeed,
            float targetMaximumRange,
            float targetThrowDamage,
            float targetReturnSpeed,
            float targetReturnDamage,
            float targetReturnTimeout,
            float targetOffscreenTimeout,
            float targetAnchorAssistRadius,
            float targetReturnHitRadius,
            float targetSpearCatchRadius,
            float targetCollisionPadding,
            float targetAnchorShakeDuration,
            float targetAnchorShakeMagnitude,
            bool isEnabled,
            string description)
        {
            stageId = PrototypeDefinitionSanitizer.Key(targetStageId, PrototypeGameDatabase.DefaultStageId);
            profileId = PrototypeDefinitionSanitizer.Key(targetProfileId, PrototypeGameDatabase.DefaultPlayerProfileId);
            displayName = PrototypeDefinitionSanitizer.Text(targetDisplayName);
            maxHealth = Mathf.Max(1, targetMaxHealth);
            invulnerabilityTime = PrototypeDefinitionSanitizer.NonNegative(targetInvulnerabilityTime, 0.8f);
            respawnInvulnerabilityTime = PrototypeDefinitionSanitizer.NonNegative(targetRespawnInvulnerabilityTime, 0.25f);
            hurtKnockbackX = PrototypeDefinitionSanitizer.NonNegative(targetHurtKnockbackX, 6f);
            hurtKnockbackYMin = PrototypeDefinitionSanitizer.NonNegative(targetHurtKnockbackYMin, 5f);
            attackBufferTime = PrototypeDefinitionSanitizer.NonNegative(targetAttackBufferTime, 0.10f);
            normalDamage = PrototypeDefinitionSanitizer.NonNegative(targetNormalDamage, 1f);
            normalRadius = PrototypeDefinitionSanitizer.NonNegative(targetNormalRadius, 1.25f);
            normalHitStop = PrototypeDefinitionSanitizer.NonNegative(targetNormalHitStop, 0.05f);
            normalCooldown = PrototypeDefinitionSanitizer.NonNegative(targetNormalCooldown, 0.12f);
            chargeTime = PrototypeDefinitionSanitizer.NonNegative(targetChargeTime, 0.6f);
            chargedDamage = PrototypeDefinitionSanitizer.NonNegative(targetChargedDamage, 2.2f);
            chargedRadius = PrototypeDefinitionSanitizer.NonNegative(targetChargedRadius, 1.65f);
            chargedHitStop = PrototypeDefinitionSanitizer.NonNegative(targetChargedHitStop, 0.08f);
            chargedCooldown = PrototypeDefinitionSanitizer.NonNegative(targetChargedCooldown, 0.24f);
            chargedMinForwardSpeed = PrototypeDefinitionSanitizer.NonNegative(targetChargedMinForwardSpeed, 10f);
            magneticDamage = PrototypeDefinitionSanitizer.NonNegative(targetMagneticDamage, 1.4f);
            magneticRadius = PrototypeDefinitionSanitizer.NonNegative(targetMagneticRadius, 1.35f);
            magneticHitStop = PrototypeDefinitionSanitizer.NonNegative(targetMagneticHitStop, 0.05f);
            magneticCooldown = PrototypeDefinitionSanitizer.NonNegative(targetMagneticCooldown, 0.16f);
            catchDamage = PrototypeDefinitionSanitizer.NonNegative(targetCatchDamage, 1.6f);
            catchRadius = PrototypeDefinitionSanitizer.NonNegative(targetCatchRadius, 1.45f);
            catchHitStop = PrototypeDefinitionSanitizer.NonNegative(targetCatchHitStop, 0.08f);
            attackCenterX = PrototypeDefinitionSanitizer.Finite(targetAttackCenterX, 0.95f);
            attackCenterY = PrototypeDefinitionSanitizer.Finite(targetAttackCenterY, 1f);
            attackAimYInfluence = PrototypeDefinitionSanitizer.Finite(targetAttackAimYInfluence, 0.45f);
            throwSpeed = PrototypeDefinitionSanitizer.NonNegative(targetThrowSpeed, 14f);
            maximumRange = PrototypeDefinitionSanitizer.NonNegative(targetMaximumRange, 18f);
            throwDamage = PrototypeDefinitionSanitizer.NonNegative(targetThrowDamage, 0.8f);
            returnSpeed = PrototypeDefinitionSanitizer.NonNegative(targetReturnSpeed, 22f);
            returnDamage = PrototypeDefinitionSanitizer.NonNegative(targetReturnDamage, 0.56f);
            returnTimeout = PrototypeDefinitionSanitizer.NonNegative(targetReturnTimeout, 0.8f);
            offscreenTimeout = PrototypeDefinitionSanitizer.NonNegative(targetOffscreenTimeout, 1.5f);
            anchorAssistRadius = PrototypeDefinitionSanitizer.NonNegative(targetAnchorAssistRadius, 0.25f);
            returnHitRadius = PrototypeDefinitionSanitizer.NonNegative(targetReturnHitRadius, 0.35f);
            spearCatchRadius = PrototypeDefinitionSanitizer.NonNegative(targetSpearCatchRadius, 0.48f);
            collisionPadding = PrototypeDefinitionSanitizer.NonNegative(targetCollisionPadding, 0.05f);
            anchorShakeDuration = PrototypeDefinitionSanitizer.NonNegative(targetAnchorShakeDuration, 0.09f);
            anchorShakeMagnitude = PrototypeDefinitionSanitizer.NonNegative(targetAnchorShakeMagnitude, 0.1f);
            enabled = isEnabled;
            notes = description ?? string.Empty;
        }

        public static PrototypePlayerCombatDefinition CreateDefault(
            string targetStageId = PrototypeGameDatabase.DefaultStageId,
            string targetProfileId = PrototypeGameDatabase.DefaultPlayerProfileId)
        {
            var definition = new PrototypePlayerCombatDefinition();
            definition.Configure(targetStageId, targetProfileId, "Default Player Combat", 3, 0.8f, 0.25f,
                6f, 5f, 0.10f, 1f, 1.25f, 0.05f, 0.12f, 0.6f, 2.2f, 1.65f, 0.08f, 0.24f,
                10f, 1.4f, 1.35f, 0.05f, 0.16f, 1.6f, 1.45f, 0.08f, 0.95f, 1f, 0.45f, 14f,
                18f, 0.8f, 22f, 0.56f, 0.8f, 1.5f, 0.25f, 0.35f, 0.48f, 0.05f, 0.09f, 0.1f,
                true, string.Empty);
            return definition;
        }
    }

    [Serializable]
    public sealed class PrototypeEnemyStatDefinition
    {
        [SerializeField] private string enemyId;
        [SerializeField] private string displayName;
        [SerializeField] private PrototypeEnemyKind kind;
        [SerializeField] private float maxHealth = 1f;
        [SerializeField] private float moveSpeed = 1.5f;
        [SerializeField] private float detectionRangeX = 11f;
        [SerializeField] private float detectionRangeY = 5f;
        [SerializeField] private float patrolRadius = 3f;
        [SerializeField] private float attackRange = 1.5f;
        [SerializeField] private float attackWindup = 0.38f;
        [SerializeField] private float attackRecovery = 0.38f;
        [SerializeField] private float initialCooldown = 0.6f;
        [SerializeField] private float attackCooldownPhase1 = 1.5f;
        [SerializeField] private float attackCooldownPhase2 = 1.5f;
        [SerializeField] private float attackCooldownPhase3 = 1.5f;
        [SerializeField] private int attackDamage = 1;
        [SerializeField] private float lungeSpeed;
        [SerializeField] private float lungeVerticalSpeed;
        [SerializeField] private float moveAcceleration = 12f;
        [SerializeField] private float stopAcceleration = 8f;
        [SerializeField] private bool frontGuard;
        [SerializeField] private bool canAnchor = true;
        [SerializeField] private float phase2HealthRatio = 0.70f;
        [SerializeField] private float phase3HealthRatio = 0.35f;
        [SerializeField] private float coreHitRadius = 1.65f;
        [SerializeField] private float anchorRadius = 1.45f;
        [SerializeField] private float projectileSpeed = 7f;
        [SerializeField] private bool enabled = true;
        [SerializeField] private string notes;

        public string EnemyId => enemyId;
        public string DisplayName => displayName;
        public PrototypeEnemyKind Kind => kind;
        public float MaxHealth => maxHealth;
        public float MoveSpeed => moveSpeed;
        public float DetectionRangeX => detectionRangeX;
        public float DetectionRangeY => detectionRangeY;
        public float PatrolRadius => patrolRadius;
        public float AttackRange => attackRange;
        public float AttackWindup => attackWindup;
        public float AttackRecovery => attackRecovery;
        public float InitialCooldown => initialCooldown;
        public float AttackCooldownPhase1 => attackCooldownPhase1;
        public float AttackCooldownPhase2 => attackCooldownPhase2;
        public float AttackCooldownPhase3 => attackCooldownPhase3;
        public int AttackDamage => attackDamage;
        public float LungeSpeed => lungeSpeed;
        public float LungeVerticalSpeed => lungeVerticalSpeed;
        public float MoveAcceleration => moveAcceleration;
        public float StopAcceleration => stopAcceleration;
        public bool FrontGuard => frontGuard;
        public bool CanAnchor => canAnchor;
        public float Phase2HealthRatio => phase2HealthRatio;
        public float Phase3HealthRatio => phase3HealthRatio;
        public float CoreHitRadius => coreHitRadius;
        public float AnchorRadius => anchorRadius;
        public float ProjectileSpeed => projectileSpeed;
        public bool Enabled => enabled;
        public string Notes => notes;
        public string StableKey => enemyId;

        public void Configure(
            string targetEnemyId,
            string targetDisplayName,
            PrototypeEnemyKind targetKind,
            float targetMaxHealth,
            float targetMoveSpeed,
            float targetDetectionRangeX,
            float targetDetectionRangeY,
            float targetPatrolRadius,
            float targetAttackRange,
            float targetAttackWindup,
            float targetAttackRecovery,
            float targetInitialCooldown,
            float targetAttackCooldownPhase1,
            float targetAttackCooldownPhase2,
            float targetAttackCooldownPhase3,
            int targetAttackDamage,
            float targetLungeSpeed,
            float targetLungeVerticalSpeed,
            float targetMoveAcceleration,
            float targetStopAcceleration,
            bool hasFrontGuard,
            bool acceptsAnchor,
            float targetPhase2HealthRatio,
            float targetPhase3HealthRatio,
            float targetCoreHitRadius,
            float targetAnchorRadius,
            float targetProjectileSpeed,
            bool isEnabled,
            string description)
        {
            enemyId = PrototypeDefinitionSanitizer.Key(targetEnemyId, string.Empty);
            displayName = PrototypeDefinitionSanitizer.Text(targetDisplayName);
            kind = targetKind;
            maxHealth = PrototypeDefinitionSanitizer.Positive(targetMaxHealth, 1f);
            moveSpeed = PrototypeDefinitionSanitizer.NonNegative(targetMoveSpeed, 1.5f);
            detectionRangeX = PrototypeDefinitionSanitizer.NonNegative(targetDetectionRangeX, 11f);
            detectionRangeY = PrototypeDefinitionSanitizer.NonNegative(targetDetectionRangeY, 5f);
            patrolRadius = PrototypeDefinitionSanitizer.NonNegative(targetPatrolRadius, 3f);
            attackRange = PrototypeDefinitionSanitizer.NonNegative(targetAttackRange, 1.5f);
            attackWindup = PrototypeDefinitionSanitizer.NonNegative(targetAttackWindup, 0.38f);
            attackRecovery = PrototypeDefinitionSanitizer.NonNegative(targetAttackRecovery, 0.38f);
            initialCooldown = PrototypeDefinitionSanitizer.NonNegative(targetInitialCooldown, 0.6f);
            attackCooldownPhase1 = PrototypeDefinitionSanitizer.NonNegative(targetAttackCooldownPhase1, 1.5f);
            attackCooldownPhase2 = PrototypeDefinitionSanitizer.NonNegative(targetAttackCooldownPhase2, 1.5f);
            attackCooldownPhase3 = PrototypeDefinitionSanitizer.NonNegative(targetAttackCooldownPhase3, 1.5f);
            attackDamage = Mathf.Max(0, targetAttackDamage);
            lungeSpeed = PrototypeDefinitionSanitizer.NonNegative(targetLungeSpeed, 0f);
            lungeVerticalSpeed = PrototypeDefinitionSanitizer.Finite(targetLungeVerticalSpeed, 0f);
            moveAcceleration = PrototypeDefinitionSanitizer.NonNegative(targetMoveAcceleration, 12f);
            stopAcceleration = PrototypeDefinitionSanitizer.NonNegative(targetStopAcceleration, 8f);
            frontGuard = hasFrontGuard;
            canAnchor = acceptsAnchor;
            phase2HealthRatio = PrototypeDefinitionSanitizer.ClampUnit(targetPhase2HealthRatio, 0.70f);
            phase3HealthRatio = Mathf.Min(PrototypeDefinitionSanitizer.ClampUnit(targetPhase3HealthRatio, 0.35f),
                phase2HealthRatio);
            coreHitRadius = PrototypeDefinitionSanitizer.NonNegative(targetCoreHitRadius, 1.65f);
            anchorRadius = PrototypeDefinitionSanitizer.NonNegative(targetAnchorRadius, 1.45f);
            projectileSpeed = PrototypeDefinitionSanitizer.NonNegative(targetProjectileSpeed, 7f);
            enabled = isEnabled;
            notes = description ?? string.Empty;
        }

        public static PrototypeEnemyStatDefinition CreateDefault(string targetEnemyId)
        {
            var id = PrototypeDefinitionSanitizer.Key(targetEnemyId, PrototypeGameDatabase.EnemyIronShardSwarmId);
            var definition = new PrototypeEnemyStatDefinition();
            switch (id.ToUpperInvariant())
            {
                case PrototypeGameDatabase.EnemyMagnetizedGuardId:
                    definition.Configure(id, "Magnetized Guard", PrototypeEnemyKind.Standard, 3f, 1.65f, 11f,
                        5f, 3f, 1.65f, 0.38f, 0.38f, 0.6f, 1.6f, 1.6f, 1.6f, 1, 0f, 0f,
                        12f, 8f, false, true, 0.70f, 0.35f, 1.65f, 1.45f, 7f, true, string.Empty);
                    break;
                case PrototypeGameDatabase.EnemyArmoredCrusherId:
                    definition.Configure(id, "Armored Crusher", PrototypeEnemyKind.Standard, 6f, 1.05f, 11f,
                        5f, 3f, 2.05f, 0.38f, 0.65f, 0.6f, 2.1f, 2.1f, 2.1f, 1, 0f, 0f,
                        12f, 8f, true, true, 0.70f, 0.35f, 1.65f, 1.45f, 7f, true, string.Empty);
                    break;
                case PrototypeGameDatabase.EnemyIronVeinGatekeeperId:
                    definition.Configure(id, "Iron-vein Gatekeeper", PrototypeEnemyKind.Boss, 18f, 0f, 0f,
                        0f, 0f, 2.6f, 0.45f, 0.6f, 1.1f, 1.7f, 1.45f, 1.25f, 1, 6.5f, 7f,
                        0f, 0f, false, true, 0.70f, 0.35f, 1.65f, 1.45f, 7f, true, string.Empty);
                    break;
                default:
                    definition.Configure(id, "Iron Shard Swarm", PrototypeEnemyKind.Standard, 1f, 2.8f, 11f,
                        5f, 4f, 1.3f, 0.38f, 0.38f, 0.6f, 1.1f, 1.1f, 1.1f, 1, 7f, 1.5f,
                        12f, 8f, false, true, 0.70f, 0.35f, 1.65f, 1.45f, 7f, true, string.Empty);
                    break;
            }

            return definition;
        }
    }

    [Serializable]
    public sealed class PrototypeItemDefinition
    {
        [SerializeField] private string itemId;
        [SerializeField] private string displayName;
        [SerializeField] private PrototypeItemKind kind;
        [SerializeField] private int maxStack = 1;
        [SerializeField] private float interactionDistance;
        [SerializeField] private KeyCode interactionKey = KeyCode.None;
        [SerializeField] private bool autoGrant;
        [SerializeField] private bool enabled = true;
        [SerializeField] private string notes;

        public string ItemId => itemId;
        public string DisplayName => displayName;
        public PrototypeItemKind Kind => kind;
        public int MaxStack => maxStack;
        public float InteractionDistance => interactionDistance;
        public KeyCode InteractionKey => interactionKey;
        public bool AutoGrant => autoGrant;
        public bool Enabled => enabled;
        public string Notes => notes;
        public string StableKey => itemId;

        public void Configure(
            string targetItemId,
            string targetDisplayName,
            PrototypeItemKind targetKind,
            int targetMaxStack,
            float targetInteractionDistance,
            KeyCode targetInteractionKey,
            bool isAutoGranted,
            bool isEnabled,
            string description)
        {
            itemId = PrototypeDefinitionSanitizer.Key(targetItemId, string.Empty);
            displayName = PrototypeDefinitionSanitizer.Text(targetDisplayName);
            kind = targetKind;
            maxStack = Mathf.Max(1, targetMaxStack);
            interactionDistance = PrototypeDefinitionSanitizer.NonNegative(targetInteractionDistance, 0f);
            interactionKey = targetInteractionKey;
            autoGrant = isAutoGranted;
            enabled = isEnabled;
            notes = description ?? string.Empty;
        }

        public static PrototypeItemDefinition CreateDefault(string targetItemId)
        {
            var id = PrototypeDefinitionSanitizer.Key(targetItemId, PrototypeGameDatabase.ItemMagneticSpearId);
            var definition = new PrototypeItemDefinition();
            if (string.Equals(id, PrototypeGameDatabase.ItemRecordCoreId, StringComparison.OrdinalIgnoreCase))
            {
                definition.Configure(id, "Record Core", PrototypeItemKind.KeyItem, 1, 2.2f, KeyCode.E, false,
                    true, string.Empty);
            }
            else
            {
                definition.Configure(id, "Magnetic Spear", PrototypeItemKind.Weapon, 1, 0f, KeyCode.None, true,
                    true, string.Empty);
            }

            return definition;
        }
    }

    [Serializable]
    public sealed class PrototypeDialogueDefinition
    {
        [SerializeField] private string dialogueId;
        [SerializeField] private string stageId;
        [SerializeField] private string displayName;
        [SerializeField] private PrototypeDialogueCategory category;
        [SerializeField, TextArea] private string text;
        [SerializeField] private float duration = 6f;
        [SerializeField] private bool enabled = true;
        [SerializeField] private string notes;

        public string DialogueId => dialogueId;
        public string StageId => stageId;
        public string DisplayName => displayName;
        public PrototypeDialogueCategory Category => category;
        public string Text => text;
        public float Duration => duration;
        public bool Enabled => enabled;
        public string Notes => notes;
        public string StableKey => $"{stageId}|{dialogueId}";

        public void Configure(
            string targetDialogueId,
            string targetStageId,
            string targetDisplayName,
            PrototypeDialogueCategory targetCategory,
            string targetText,
            float targetDuration,
            bool isEnabled,
            string description)
        {
            dialogueId = PrototypeDefinitionSanitizer.Key(targetDialogueId, string.Empty);
            stageId = PrototypeDefinitionSanitizer.Text(targetStageId);
            displayName = PrototypeDefinitionSanitizer.Text(targetDisplayName);
            category = targetCategory;
            text = targetText ?? string.Empty;
            duration = PrototypeDefinitionSanitizer.NonNegative(targetDuration, 6f);
            enabled = isEnabled;
            notes = description ?? string.Empty;
        }
    }

    [Serializable]
    public sealed class PrototypeSoundDefinition
    {
        [SerializeField] private PrototypeSound sound;
        [SerializeField] private string soundId;
        [SerializeField] private string displayName;
        [SerializeField] private PrototypeSoundSourceType sourceType;
        [SerializeField, HideInInspector] private string assetPath;
        [SerializeField] private AudioClip clip;
        [SerializeField] private float volume = 0.16f;
        [SerializeField] private float pitch = 1f;
        [SerializeField] private float spatialBlend;
        [SerializeField] private float toneFrequencyHz = 440f;
        [SerializeField] private float toneSweep;
        [SerializeField] private float toneDurationSeconds = 0.09f;
        [SerializeField] private float toneAmplitude = 0.45f;
        [SerializeField] private float toneEnvelopePower = 2f;
        [SerializeField] private int toneSampleRate = 22050;
        [SerializeField] private bool enabled = true;
        [SerializeField] private string notes;

        public PrototypeSound Sound => sound;
        public string SoundId => soundId;
        public string DisplayName => displayName;
        public PrototypeSoundSourceType SourceType => sourceType;
        public string AssetPath => assetPath;
        public AudioClip Clip => clip;
        public float Volume => volume;
        public float Pitch => pitch;
        public float SpatialBlend => spatialBlend;
        public float ToneFrequencyHz => toneFrequencyHz;
        public float ToneSweep => toneSweep;
        public float ToneDurationSeconds => toneDurationSeconds;
        public float ToneAmplitude => toneAmplitude;
        public float ToneEnvelopePower => toneEnvelopePower;
        public int ToneSampleRate => toneSampleRate;
        public bool Enabled => enabled;
        public string Notes => notes;
        public string StableKey => string.IsNullOrWhiteSpace(soundId) ? sound.ToString() : soundId;

        public void Configure(
            PrototypeSound targetSound,
            string targetSoundId,
            string targetDisplayName,
            PrototypeSoundSourceType targetSourceType,
            string targetAssetPath,
            AudioClip targetClip,
            float targetVolume,
            float targetPitch,
            float targetSpatialBlend,
            float targetToneFrequencyHz,
            float targetToneSweep,
            float targetToneDurationSeconds,
            float targetToneAmplitude,
            float targetToneEnvelopePower,
            int targetToneSampleRate,
            bool isEnabled,
            string description)
        {
            sound = targetSound;
            soundId = PrototypeDefinitionSanitizer.Key(targetSoundId, targetSound.ToString().ToUpperInvariant());
            displayName = PrototypeDefinitionSanitizer.Text(targetDisplayName);
            sourceType = targetSourceType;
            assetPath = PrototypeDefinitionSanitizer.Path(targetAssetPath);
            clip = targetClip;
            volume = PrototypeDefinitionSanitizer.ClampUnit(targetVolume, 0.16f);
            pitch = Mathf.Clamp(PrototypeDefinitionSanitizer.Finite(targetPitch, 1f), -3f, 3f);
            spatialBlend = PrototypeDefinitionSanitizer.ClampUnit(targetSpatialBlend, 0f);
            toneFrequencyHz = PrototypeDefinitionSanitizer.Positive(targetToneFrequencyHz, 440f);
            toneSweep = PrototypeDefinitionSanitizer.Finite(targetToneSweep, 0f);
            toneDurationSeconds = PrototypeDefinitionSanitizer.Positive(targetToneDurationSeconds, 0.09f);
            toneAmplitude = PrototypeDefinitionSanitizer.ClampUnit(targetToneAmplitude, 0.45f);
            toneEnvelopePower = PrototypeDefinitionSanitizer.Positive(targetToneEnvelopePower, 2f);
            toneSampleRate = Mathf.Clamp(targetToneSampleRate, 8000, 192000);
            enabled = isEnabled;
            notes = description ?? string.Empty;
        }

        public static PrototypeSoundDefinition CreateDefault(PrototypeSound targetSound)
        {
            var definition = new PrototypeSoundDefinition();
            var frequency = targetSound switch
            {
                PrototypeSound.Jump => 520f,
                PrototypeSound.Dash => 170f,
                PrototypeSound.Throw => 260f,
                PrototypeSound.Anchor => 740f,
                PrototypeSound.Pull => 410f,
                PrototypeSound.Recall => 620f,
                PrototypeSound.Hit => 130f,
                PrototypeSound.Hurt => 95f,
                PrototypeSound.Checkpoint => 880f,
                PrototypeSound.Victory => 660f,
                _ => 440f
            };
            var duration = targetSound == PrototypeSound.Victory ? 0.32f : 0.09f;
            var sweep = targetSound == PrototypeSound.Recall ? 0.8f : 0f;
            var envelope = targetSound == PrototypeSound.Victory ? 0.7f : 2f;
            definition.Configure(targetSound, targetSound.ToString().ToUpperInvariant(), targetSound.ToString(),
                PrototypeSoundSourceType.SynthTone, string.Empty, null, 0.16f, 1f, 0f, frequency, sweep,
                duration, 0.45f, envelope, 22050, true, string.Empty);
            return definition;
        }
    }

    internal static class PrototypeGameplaySettings
    {
        public static PrototypeGameDatabase LoadDatabase()
        {
            return Resources.Load<PrototypeGameDatabase>(PrototypeGameDatabase.ResourceName);
        }

        public static string ResolveActiveStageId(PrototypeGameDatabase database = null)
        {
            var authoring = PrototypeWorldAuthoring.FindInLoadedScene();
            if (authoring != null)
            {
                return authoring.StageId;
            }

            database ??= LoadDatabase();
            if (database != null)
            {
                var scenePath = (SceneManager.GetActiveScene().path ?? string.Empty).Replace('\\', '/');
                foreach (var stage in database.Stages)
                {
                    if (stage != null && stage.Enabled &&
                        string.Equals((stage.ScenePath ?? string.Empty).Replace('\\', '/'), scenePath,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return stage.StageId;
                    }
                }
            }

            return PrototypeGameDatabase.DefaultStageId;
        }

        public static PrototypePlayerMovementDefinition GetPlayerMovement()
        {
            var database = LoadDatabase();
            var stageId = ResolveActiveStageId(database);
            if (database != null &&
                (database.TryGetPlayerMovement(stageId, PrototypeGameDatabase.DefaultPlayerProfileId,
                     out var definition) ||
                 database.TryGetPlayerMovement(PrototypeGameDatabase.DefaultStageId,
                     PrototypeGameDatabase.DefaultPlayerProfileId, out definition)))
            {
                return definition;
            }

            return PrototypePlayerMovementDefinition.CreateDefault(stageId);
        }

        public static PrototypePlayerCombatDefinition GetPlayerCombat()
        {
            var database = LoadDatabase();
            var stageId = ResolveActiveStageId(database);
            if (database != null &&
                (database.TryGetPlayerCombat(stageId, PrototypeGameDatabase.DefaultPlayerProfileId,
                     out var definition) ||
                 database.TryGetPlayerCombat(PrototypeGameDatabase.DefaultStageId,
                     PrototypeGameDatabase.DefaultPlayerProfileId, out definition)))
            {
                return definition;
            }

            return PrototypePlayerCombatDefinition.CreateDefault(stageId);
        }

        public static PrototypeEnemyStatDefinition GetEnemyStat(string enemyId)
        {
            var database = LoadDatabase();
            return database != null && database.TryGetEnemyStat(enemyId, out var definition)
                ? definition
                : PrototypeEnemyStatDefinition.CreateDefault(enemyId);
        }

        public static PrototypeItemDefinition GetItem(string itemId)
        {
            var database = LoadDatabase();
            return database != null && database.TryGetItem(itemId, out var definition)
                ? definition
                : PrototypeItemDefinition.CreateDefault(itemId);
        }

        public static string EnemyIdFor(EnemyArchetype archetype)
        {
            return archetype switch
            {
                EnemyArchetype.IronShardSwarm => PrototypeGameDatabase.EnemyIronShardSwarmId,
                EnemyArchetype.MagnetizedGuard => PrototypeGameDatabase.EnemyMagnetizedGuardId,
                EnemyArchetype.ArmoredCrusher => PrototypeGameDatabase.EnemyArmoredCrusherId,
                _ => PrototypeGameDatabase.EnemyIronShardSwarmId
            };
        }
    }

    internal static class PrototypeDefinitionSanitizer
    {
        public static string Key(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }

        public static string Text(string value)
        {
            return value?.Trim() ?? string.Empty;
        }

        public static string Path(string value)
        {
            return Text(value).Replace('\\', '/');
        }

        public static float Finite(float value, float fallback)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;
        }

        public static float NonNegative(float value, float fallback)
        {
            return Mathf.Max(0f, Finite(value, fallback));
        }

        public static float Positive(float value, float fallback)
        {
            return Mathf.Max(0.0001f, Mathf.Abs(Finite(value, fallback)));
        }

        public static float ClampUnit(float value, float fallback)
        {
            return Mathf.Clamp01(Finite(value, fallback));
        }
    }
}
