using System.Collections;
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace MagneticSpearPrototype
{
    [RequireComponent(typeof(Camera))]
    public sealed class PrototypeCamera2D : MonoBehaviour
    {
        public const int InternalWidth = 320;
        public const int InternalHeight = 180;
        public const float TargetAspect = 16f / 9f;
        public const float DefaultCompositionOrthographicSize = 12.5f;
        private const int DefaultOutputWidth = 1920;
        private const int DefaultOutputHeight = 1080;
        private const float DefaultCameraMinX = -5.5f;
        private const float DefaultCameraMaxX = 114.5f;
        private const float DefaultCameraMinY = 1.5f;
        private const float DefaultCameraMaxY = 16.5f;
        private const float DirectionCommitTime = 0.28f;
        private const float HorizontalDeadZoneHalfWidth = 5.25f;
        private const float VerticalDeadZoneHalfHeight = 2.5f;

        private MagneticSpearPlayer player;
        private MagneticSpearWeapon spear;
        private Camera cameraComponent;
        [SerializeField, Min(1f)] private float compositionOrthographicSize = DefaultCompositionOrthographicSize;
        private int internalWidth = InternalWidth;
        private int internalHeight = InternalHeight;
        private int outputWidth = DefaultOutputWidth;
        private int outputHeight = DefaultOutputHeight;
        private float cameraMinX = DefaultCameraMinX;
        private float cameraMaxX = DefaultCameraMaxX;
        private float cameraMinY = DefaultCameraMinY;
        private float cameraMaxY = DefaultCameraMaxY;
        private Vector3 smoothVelocity;
        private Vector2 focusTarget;
        private Vector2 compositionLead;
        private Vector2 compositionLeadVelocity;
        private Vector2 shakeOffset;
        private Coroutine shakeRoutine;
        private RenderTexture internalTarget;
        private float committedDirection = 1f;
        private float candidateDirection = 1f;
        private float directionHoldTimer;
        private bool focusInitialized;
        private bool traversalFraming;
        private bool arrivalFrameHeld;
        private Vector2 arrivalFrame;

        public void HoldArrivalFrame(Vector2 position)
        {
            arrivalFrameHeld = true;
            arrivalFrame = position;
            smoothVelocity = Vector3.zero;
            transform.position = new Vector3(position.x, position.y, -10f);
        }

        public void ReleaseArrivalFrame()
        {
            arrivalFrameHeld = false;
            focusInitialized = false;
            smoothVelocity = Vector3.zero;
        }

        public static PrototypeCamera2D Instance { get; private set; }
        public static RenderTexture PresentationTexture { get; private set; }
        private static float activeOutputAspect = TargetAspect;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeStageSettings()
        {
            Instance = null;
            PresentationTexture = null;
            activeOutputAspect = TargetAspect;
        }

        public static Rect GetPresentationRect()
        {
            var screenWidth = Mathf.Max(1f, Screen.width);
            var screenHeight = Mathf.Max(1f, Screen.height);
            var screenAspect = screenWidth / screenHeight;
            var targetAspect = Mathf.Max(0.01f, activeOutputAspect);
            if (screenAspect > targetAspect)
            {
                var width = screenHeight * targetAspect;
                return new Rect((screenWidth - width) * 0.5f, 0f, width, screenHeight);
            }

            var height = screenWidth / targetAspect;
            return new Rect(0f, (screenHeight - height) * 0.5f, screenWidth, height);
        }

        public void Initialize(MagneticSpearPlayer targetPlayer, MagneticSpearWeapon targetSpear)
        {
            Instance = this;
            player = targetPlayer;
            spear = targetSpear;
            cameraComponent = GetComponent<Camera>();
            cameraComponent.orthographic = true;
            if (!ApplyConfiguredStageDefinition())
            {
                // Keep the authored Scene camera as a compatibility fallback until
                // a matching stage row has been imported into the Resources DB.
                compositionOrthographicSize = Mathf.Max(1f, cameraComponent.orthographicSize);
            }
            cameraComponent.orthographicSize = compositionOrthographicSize;
            cameraComponent.backgroundColor = new Color(0.018f, 0.035f, 0.052f);
            cameraComponent.clearFlags = CameraClearFlags.SolidColor;
            focusTarget = transform.position;
            committedDirection = targetPlayer != null && targetPlayer.AimDirection.x < 0f ? -1f : 1f;
            candidateDirection = committedDirection;
            focusInitialized = true;
            if (Application.isPlaying)
            {
                ConfigureInternalResolution();
            }
        }

        private void Awake()
        {
            cameraComponent = GetComponent<Camera>();
            Instance = this;
            ApplyConfiguredStageDefinition();
        }

        /// <summary>
        /// Enables the Foundry's wider route-reading composition without changing
        /// the authored framing of the original prototype stage.
        /// </summary>
        public void ConfigureTraversalFraming(bool enabled = true)
        {
            traversalFraming = enabled;
        }

        public void SnapToPlayer()
        {
            if (!player) return;
            float height = compositionOrthographicSize * 2f;
            compositionLead = new Vector2(committedDirection * height * activeOutputAspect * 0.07f, 0);
            compositionLeadVelocity = Vector2.zero;
            smoothVelocity = Vector3.zero;
            focusTarget = (Vector2)player.transform.position + Vector2.up * (height * 0.19f) + compositionLead;
            focusTarget.x = Mathf.Clamp(focusTarget.x, cameraMinX, cameraMaxX);
            focusTarget.y = Mathf.Clamp(focusTarget.y, cameraMinY, cameraMaxY);
            focusInitialized = true;
            transform.position = new Vector3(focusTarget.x, focusTarget.y, -10);
        }

        /// <summary>
        /// Applies designer-owned stage presentation values. Editor synchronization
        /// can call this before saving the Scene, while runtime initialization uses
        /// the same path to prevent the Scene camera and Excel DB from drifting.
        /// </summary>
        public void ApplyStageDefinition(PrototypeStageDefinition definition)
        {
            if (definition == null)
            {
                return;
            }

            var nextInternalWidth = Mathf.Max(1, definition.InternalWidth);
            var nextInternalHeight = Mathf.Max(1, definition.InternalHeight);
            var recreateInternalTarget = internalTarget != null &&
                                         (internalWidth != nextInternalWidth ||
                                          internalHeight != nextInternalHeight);

            internalWidth = nextInternalWidth;
            internalHeight = nextInternalHeight;
            outputWidth = Mathf.Max(1, definition.OutputWidth);
            outputHeight = Mathf.Max(1, definition.OutputHeight);
            activeOutputAspect = outputWidth / (float)outputHeight;
            compositionOrthographicSize = Mathf.Max(1f, definition.CameraOrthographicSize);
            cameraMinX = Mathf.Min(definition.CameraMinX, definition.CameraMaxX);
            cameraMaxX = Mathf.Max(definition.CameraMinX, definition.CameraMaxX);
            cameraMinY = Mathf.Min(definition.CameraMinY, definition.CameraMaxY);
            cameraMaxY = Mathf.Max(definition.CameraMinY, definition.CameraMaxY);

            cameraComponent ??= GetComponent<Camera>();
            if (cameraComponent != null)
            {
                cameraComponent.orthographic = true;
                cameraComponent.orthographicSize = compositionOrthographicSize;
            }

            if (recreateInternalTarget)
            {
                ReleaseInternalTarget();
                if (Application.isPlaying)
                {
                    ConfigureInternalResolution();
                }
            }
        }

        private bool ApplyConfiguredStageDefinition()
        {
            var database = Resources.Load<PrototypeGameDatabase>(PrototypeGameDatabase.ResourceName);
            if (database == null)
            {
                return false;
            }

            var activeScenePath = NormalizeScenePath(SceneManager.GetActiveScene().path);
            var definition = database.Stages.FirstOrDefault(stage =>
                stage != null && stage.Enabled &&
                string.Equals(NormalizeScenePath(stage.ScenePath), activeScenePath,
                    StringComparison.OrdinalIgnoreCase));
            if (definition == null &&
                database.TryGetStage(PrototypeGameDatabase.DefaultStageId, out var fallback) &&
                fallback != null && fallback.Enabled)
            {
                definition = fallback;
            }

            if (definition == null)
            {
                return false;
            }

            ApplyStageDefinition(definition);
            return true;
        }

        private static string NormalizeScenePath(string value)
        {
            return (value ?? string.Empty).Trim().Replace('\\', '/');
        }

        private void LateUpdate()
        {
            if (arrivalFrameHeld)
            {
                transform.position = new Vector3(arrivalFrame.x, arrivalFrame.y, -10f);
                return;
            }
            if (player == null)
            {
                return;
            }

            var deltaTime = Mathf.Max(0.0001f, Time.unscaledDeltaTime);
            var playerVelocity = player.Velocity;
            var horizontalIntent = Mathf.Abs(playerVelocity.x) > 0.7f
                ? Mathf.Sign(playerVelocity.x)
                : !traversalFraming && Mathf.Abs(player.AimDirection.x) > 0.35f
                    ? Mathf.Sign(player.AimDirection.x)
                    : committedDirection;
            UpdateCommittedDirection(horizontalIntent, deltaTime);

            // Preserve the wide route-reading frame while holding the player in the
            // rear 35-45% of the view. Fast reversals must be deliberate so the camera
            // does not whip across the screen with every small correction.
            var horizontalSpeed = Mathf.InverseLerp(0.6f, 8.5f, Mathf.Abs(playerVelocity.x));
            var viewHeight = compositionOrthographicSize * 2f;
            var viewWidth = viewHeight * activeOutputAspect;
            var horizontalLead = traversalFraming
                ? viewWidth * Mathf.Lerp(0.07f, 0.12f, horizontalSpeed)
                : Mathf.Lerp(2.8f, 5.4f, horizontalSpeed);
            var desiredLead = new Vector2(committedDirection * horizontalLead, 0f);
            desiredLead.y += Mathf.Clamp(player.AimDirection.y, -0.45f, 0.45f) * 0.65f;
            if (playerVelocity.y < -2f)
            {
                var downwardReveal = traversalFraming ? viewHeight * 0.30f : 2.5f;
                desiredLead.y -= Mathf.Lerp(0f, downwardReveal,
                    Mathf.InverseLerp(2f, 14f, -playerVelocity.y));
            }
            else if (playerVelocity.y > 3f)
            {
                desiredLead.y += Mathf.Lerp(0f, 0.9f, Mathf.InverseLerp(3f, 14f, playerVelocity.y));
            }

            if (spear != null && spear.State != SpearState.Held)
            {
                var spearPoint = spear.State == SpearState.Anchored ? spear.AnchorPosition : spear.Position;
                var spearDelta = spearPoint - player.CorePosition;
                desiredLead += Vector2.ClampMagnitude(spearDelta * 0.25f, 4.4f);
            }

            if (traversalFraming)
            {
                // Keep aiming at a distant anchor from pulling the player out of
                // the reading frame. Vertical look-ahead remains independent.
                desiredLead.x = Mathf.Clamp(desiredLead.x, -viewWidth * 0.145f, viewWidth * 0.145f);
                desiredLead.y = Mathf.Clamp(desiredLead.y, -viewHeight * 0.34f, viewHeight * 0.16f);
            }
            else
            {
                desiredLead = Vector2.ClampMagnitude(desiredLead, 6.2f);
            }
            var descending = traversalFraming && playerVelocity.y < -3f;
            compositionLead = Vector2.SmoothDamp(compositionLead, desiredLead, ref compositionLeadVelocity,
                descending ? 0.16f : 0.22f, Mathf.Infinity, deltaTime);

            // Keep the playable lane in the lower third. During a boss fight, frame the
            // encounter rather than following either combatant independently.
            var playerFrame = (Vector2)player.transform.position +
                              Vector2.up * (traversalFraming ? viewHeight * 0.19f : 5.5f);
            var target = playerFrame + compositionLead;
            var boss = MagneticGameManager.Instance != null ? MagneticGameManager.Instance.Boss : null;
            var lockedComposition = spear != null && spear.State != SpearState.Held;
            if (boss != null && boss.FightActive)
            {
                target = (player.CorePosition + boss.CorePosition) * 0.5f + Vector2.up * 3.9f;
                lockedComposition = true;
            }

            target.x = Mathf.Clamp(target.x, cameraMinX, cameraMaxX);
            target.y = Mathf.Clamp(target.y, cameraMinY, cameraMaxY);
            if (!focusInitialized)
            {
                focusTarget = target;
                focusInitialized = true;
            }

            var activelyTraversing = lockedComposition || Mathf.Abs(playerVelocity.x) > 0.8f ||
                                     Mathf.Abs(playerVelocity.y) > 1.5f;
            if (activelyTraversing)
            {
                focusTarget = target;
            }
            else
            {
                ApplyDeadZone(target);
            }

            var desired = new Vector3(focusTarget.x + shakeOffset.x, focusTarget.y + shakeOffset.y, -10f);
            var followTime = descending ? 0.09f : activelyTraversing ? 0.11f : 0.16f;
            var smoothed = Vector3.SmoothDamp(transform.position, desired, ref smoothVelocity, followTime,
                Mathf.Infinity, deltaTime);
            // The Foundry uses a different internal resolution than the original
            // stage. A fixed PPU would make its camera jump several pixels at once.
            var pixelsPerWorldUnit = internalHeight / Mathf.Max(0.01f, viewHeight);
            smoothed.x = Mathf.Round(smoothed.x * pixelsPerWorldUnit) / pixelsPerWorldUnit;
            smoothed.y = Mathf.Round(smoothed.y * pixelsPerWorldUnit) / pixelsPerWorldUnit;
            transform.position = smoothed;
            cameraComponent.orthographicSize = compositionOrthographicSize;
        }

        private void UpdateCommittedDirection(float requestedDirection, float deltaTime)
        {
            requestedDirection = requestedDirection < 0f ? -1f : 1f;
            if (Mathf.Approximately(requestedDirection, committedDirection))
            {
                candidateDirection = committedDirection;
                directionHoldTimer = 0f;
                return;
            }

            if (!Mathf.Approximately(requestedDirection, candidateDirection))
            {
                candidateDirection = requestedDirection;
                directionHoldTimer = 0f;
                return;
            }

            directionHoldTimer += deltaTime;
            if (directionHoldTimer < DirectionCommitTime)
            {
                return;
            }

            committedDirection = candidateDirection;
            directionHoldTimer = 0f;
        }

        private void ApplyDeadZone(Vector2 desiredTarget)
        {
            var delta = desiredTarget - focusTarget;
            // Full stationary dead zone: 25% of width and 20% of height.
            var halfWidth = traversalFraming
                ? compositionOrthographicSize * activeOutputAspect * 0.25f
                : HorizontalDeadZoneHalfWidth;
            var halfHeight = traversalFraming
                ? compositionOrthographicSize * 0.20f
                : VerticalDeadZoneHalfHeight;
            if (Mathf.Abs(delta.x) > halfWidth)
            {
                focusTarget.x = desiredTarget.x - Mathf.Sign(delta.x) * halfWidth;
            }

            if (Mathf.Abs(delta.y) > halfHeight)
            {
                focusTarget.y = desiredTarget.y - Mathf.Sign(delta.y) * halfHeight;
            }
        }

        public void Shake(float amplitude, float duration)
        {
            if (shakeRoutine != null)
            {
                StopCoroutine(shakeRoutine);
            }

            shakeRoutine = StartCoroutine(ShakeRoutine(amplitude, duration));
        }

        private IEnumerator ShakeRoutine(float amplitude, float duration)
        {
            var elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                var fade = 1f - elapsed / duration;
                shakeOffset = UnityEngine.Random.insideUnitCircle * (amplitude * fade);
                yield return null;
            }

            shakeOffset = Vector2.zero;
            shakeRoutine = null;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            ReleaseInternalTarget();
        }

        private void ConfigureInternalResolution()
        {
            if (!Application.isPlaying || internalTarget != null || Application.isBatchMode ||
                SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                return;
            }

            internalTarget = new RenderTexture(internalWidth, internalHeight, 16, RenderTextureFormat.ARGB32)
            {
                name = $"Runtime {internalWidth}x{internalHeight} Internal Frame Buffer",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false
            };
            internalTarget.Create();
            cameraComponent.targetTexture = internalTarget;
            PresentationTexture = internalTarget;
        }

        private void ReleaseInternalTarget()
        {
            if (internalTarget == null)
            {
                return;
            }

            if (PresentationTexture == internalTarget)
            {
                PresentationTexture = null;
            }

            cameraComponent ??= GetComponent<Camera>();
            if (cameraComponent != null && cameraComponent.targetTexture == internalTarget)
            {
                cameraComponent.targetTexture = null;
            }

            internalTarget.Release();
            Destroy(internalTarget);
            internalTarget = null;
        }
    }
}
