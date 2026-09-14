using UnityEngine;

namespace MagneticSpearPrototype
{
    // A presentation-only extension of the existing camera component. It never
    // writes transforms, velocity, traversal state, map cells or sprite assignments.
    public sealed partial class FoundryPixelAtmosphere
    {
        private Material videoInstance, videoSource;
        private MagneticSpearWeapon videoSpear;
        private MagneticSpearPlayer videoPlayer;
        private Rigidbody2D videoBody;
        private Camera videoCamera;
        private Vector2 impactWorld;
        private float impactStartedAt = -100f;

        // Non-serialized preview override: toggling it cannot alter a saved Scene.
        public bool VideoEffectsBypassed { get; set; }
        public int VideoRenderCount { get; private set; }
        public int AttachmentFlashCount { get; private set; }
        public int ActiveTemporaryTextureCount { get; private set; }
        public Vector2Int VideoSourceSize { get; private set; }
        public bool VideoEffectsReady
        {
            get
            {
                var profile = FoundryVideoShaderProfile.Current;
                return profile && profile.Enabled && profile.LightMaterial &&
                    profile.LightMaterial.shader && profile.LightMaterial.shader.isSupported &&
                    profile.LightMaterial.passCount >= 3;
            }
        }
        public float AttachmentFlashAge => Time.time - impactStartedAt;
        public Vector2 AttachmentFlashWorldPosition => impactWorld;

        private void LateUpdate()
        {
            if (!Application.isPlaying) return;
            var manager = MagneticGameManager.Instance;
            var nextPlayer = manager ? manager.Player : null;
            var nextSpear = nextPlayer ? nextPlayer.Spear : null;
            if (nextSpear != videoSpear)
            {
                if (videoSpear) videoSpear.StateChanged -= OnVideoSpearState;
                videoSpear = nextSpear;
                videoPlayer = nextPlayer;
                videoBody = nextPlayer ? nextPlayer.GetComponent<Rigidbody2D>() : null;
                impactStartedAt = -100f;
                if (videoSpear) videoSpear.StateChanged += OnVideoSpearState;
            }
            // Returning from a checkpoint/title must not carry an old flash
            // across the map. Pausing simply freezes the already-rendered scene.
            if (!manager || manager.IsRespawning || manager.TitleScreenActive || manager.OpeningOverlayActive || manager.Completed ||
                !videoPlayer || !videoPlayer.isActiveAndEnabled || videoPlayer.Health <= 0 || VideoEffectsBypassed ||
                (videoPlayer && Vector2.Distance(videoPlayer.CorePosition, impactWorld) >
                    videoPlayer.CombatSettings.MaximumRange + 4f)) impactStartedAt = -100f;
        }

        private void OnVideoSpearState(SpearState state)
        {
            // Recovery and a new throw cannot replay an old success signal.
            if (state == SpearState.Held || state == SpearState.Flying)
            {
                impactStartedAt = -100f;
                return;
            }
            var profile = FoundryVideoShaderProfile.Current;
            var manager = MagneticGameManager.Instance;
            if (state != SpearState.Anchored || !profile || !profile.Enabled || !profile.AttachmentFlash ||
                !videoSpear || videoSpear.State != SpearState.Anchored || VideoEffectsBypassed ||
                !videoPlayer || !videoPlayer.isActiveAndEnabled || videoPlayer.Health <= 0 ||
                !manager || manager.IsRespawning || manager.TitleScreenActive || manager.OpeningOverlayActive ||
                manager.Completed) return;
            impactWorld = videoSpear.AnchorPosition;
            impactStartedAt = Time.time;
            AttachmentFlashCount++;
        }

        /// <summary>
        /// This exact GPU path is called after the existing grade, before the
        /// presentation/UI. Exposed for deterministic shader render checks.
        /// </summary>
        public void RenderVideoLighting(RenderTexture source, RenderTexture destination)
        {
            if (!source) return;
            if (!VideoEffectsReady || VideoEffectsBypassed)
            {
                Graphics.Blit(source, destination);
                return;
            }
            var profile = FoundryVideoShaderProfile.Current;
            if (!videoInstance || videoSource != profile.LightMaterial)
            {
                ReleaseVideoMaterial();
                videoSource = profile.LightMaterial;
                videoInstance = new Material(videoSource) { hideFlags = HideFlags.HideAndDontSave };
            }
            VideoSourceSize = new Vector2Int(source.width, source.height);
            videoInstance.SetVector("_SourceSize", new Vector4(source.width, source.height,
                1f / source.width, 1f / source.height));
            videoInstance.SetFloat("_Threshold", Mathf.Clamp01(profile.Threshold));
            videoInstance.SetFloat("_SoftKnee", Mathf.Max(.001f, profile.SoftKnee));
            videoInstance.SetFloat("_WhiteContribution", Mathf.Clamp01(profile.WhiteContribution));
            videoInstance.SetFloat("_BloomStrength", Mathf.Max(0f, profile.BloomStrength));
            videoInstance.SetFloat("_WideBloomStrength", Mathf.Max(0f, profile.WideBloomStrength));
            videoInstance.SetFloat("_BloomLimit", Mathf.Clamp(profile.BloomLimit, 0f, .35f));
            UpdateVideoActionUniforms(profile);

            RenderTexture near = null, nearWork = null, wide = null, wideWork = null;
            try
            {
                near = AcquireVideoTexture(source, 2);
                nearWork = AcquireVideoTexture(source, 2);
                wide = AcquireVideoTexture(source, 4);
                wideWork = AcquireVideoTexture(source, 4);
                Graphics.Blit(source, near, videoInstance, 0);
                BlurVideoTexture(near, nearWork, 1f);
                Graphics.Blit(near, wide);
                BlurVideoTexture(wide, wideWork, 1.8f);
                videoInstance.SetTexture("_BloomTex", near);
                videoInstance.SetTexture("_WideBloomTex", wide);
                Graphics.Blit(source, destination, videoInstance, 2);
                VideoRenderCount++;
            }
            finally
            {
                videoInstance.SetTexture("_BloomTex", null);
                videoInstance.SetTexture("_WideBloomTex", null);
                ReleaseVideoTexture(near); ReleaseVideoTexture(nearWork);
                ReleaseVideoTexture(wide); ReleaseVideoTexture(wideWork);
            }
        }

        private RenderTexture AcquireVideoTexture(RenderTexture source, int divisor)
        {
            var descriptor = source.descriptor;
            descriptor.width = Mathf.Max(1, source.width / divisor);
            descriptor.height = Mathf.Max(1, source.height / divisor);
            descriptor.depthBufferBits = 0;
            descriptor.msaaSamples = 1;
            descriptor.useMipMap = descriptor.autoGenerateMips = false;
            var texture = RenderTexture.GetTemporary(descriptor);
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;
            ActiveTemporaryTextureCount++;
            return texture;
        }

        private void BlurVideoTexture(RenderTexture texture, RenderTexture work, float radius)
        {
            videoInstance.SetVector("_BlurDirection", new Vector4(radius, 0f, 0f, 0f));
            Graphics.Blit(texture, work, videoInstance, 1);
            videoInstance.SetVector("_BlurDirection", new Vector4(0f, radius, 0f, 0f));
            Graphics.Blit(work, texture, videoInstance, 1);
        }

        private void ReleaseVideoTexture(RenderTexture texture)
        {
            if (!texture) return;
            RenderTexture.ReleaseTemporary(texture);
            ActiveTemporaryTextureCount--;
        }

        private void UpdateVideoActionUniforms(FoundryVideoShaderProfile profile)
        {
            videoCamera = videoCamera ? videoCamera : GetComponent<Camera>();
            videoInstance.SetVector("_Impact", Vector4.zero);
            videoInstance.SetFloat("_ImpactRadius", Mathf.Max(1f, profile.FlashRadius));
            videoInstance.SetColor("_ImpactColor", profile.FlashColor);
            videoInstance.SetFloat("_MotionStrength", 0f);
            videoInstance.SetFloat("_MotionRadius", Mathf.Max(1f, profile.MotionRadius));
            videoInstance.SetFloat("_MotionTime", Application.isPlaying ? Time.time : 0f);
            if (!Application.isPlaying || !videoCamera || !videoPlayer) return;
            var manager = MagneticGameManager.Instance;
            if (!manager || manager.IsRespawning || manager.TitleScreenActive || manager.OpeningOverlayActive ||
                manager.Completed || !videoPlayer.isActiveAndEnabled || videoPlayer.Health <= 0) return;
            float age = AttachmentFlashAge / Mathf.Max(.01f, profile.FlashDuration);
            if (profile.AttachmentFlash && age >= 0f && age < 1f)
            {
                var point = videoCamera.WorldToViewportPoint(impactWorld);
                if (InsideVideoFrame(point))
                    videoInstance.SetVector("_Impact", new Vector4(point.x, point.y, age, profile.FlashStrength));
            }
            if (!videoBody || manager.IsPaused) return;
            var velocity = videoBody.linearVelocity;
            float speed = velocity.magnitude;
            if (speed <= profile.MotionStartSpeed) return;
            var center = videoCamera.WorldToViewportPoint(videoPlayer.CorePosition);
            if (!InsideVideoFrame(center)) return;
            var ahead = videoCamera.WorldToViewportPoint(videoPlayer.CorePosition + velocity.normalized);
            var pixelDirection = new Vector2((ahead.x - center.x) * VideoSourceSize.x,
                (ahead.y - center.y) * VideoSourceSize.y).normalized;
            videoInstance.SetVector("_Motion", new Vector4(center.x, center.y, pixelDirection.x, pixelDirection.y));
            videoInstance.SetFloat("_MotionStrength", profile.MotionStrength *
                Mathf.InverseLerp(profile.MotionStartSpeed, 28f, speed));
        }

        private static bool InsideVideoFrame(Vector3 point) => point.z > 0f &&
            point.x >= 0f && point.x <= 1f && point.y >= 0f && point.y <= 1f;

        private void ReleaseVideoMaterial()
        {
            if (videoInstance)
            {
                if (Application.isPlaying) Destroy(videoInstance); else DestroyImmediate(videoInstance);
            }
            videoInstance = null; videoSource = null;
        }

        private void ReleaseVideoLighting()
        {
            if (videoSpear) videoSpear.StateChanged -= OnVideoSpearState;
            videoSpear = null; videoPlayer = null; videoBody = null;
            impactStartedAt = -100f;
            ReleaseVideoMaterial();
        }
    }
}
