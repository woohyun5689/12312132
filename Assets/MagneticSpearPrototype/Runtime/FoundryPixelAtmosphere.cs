using UnityEngine;

namespace MagneticSpearPrototype
{
    [ExecuteAlways, RequireComponent(typeof(Camera)), DisallowMultipleComponent]
    [ImageEffectAllowedInSceneView]
    public sealed partial class FoundryPixelAtmosphere : MonoBehaviour
    {
        [Header("도트 화면 · 셰이더")]
        [Tooltip("기존 픽셀 버퍼의 밝은 청록 장치 주변에만 작은 빛 번짐을 적용합니다. UI에는 적용하지 않습니다.")]
        public Material gradeMaterial;
        [Range(0,2)] public float neonGlow = 0.22f;
        [Range(0,1)] public float bloomThreshold = 0.76f;
        [Tooltip("게임 내부 해상도의 픽셀 기준입니다. 지형과 캐릭터 자체에는 블러를 적용하지 않습니다.")]
        [Range(0.5f,2)] public float bloomRadius = 1f;
        [Range(0,1)] public float cyanPreference = 0.9f;
        [Range(0,0.3f)] public float maximumBloom = 0.1f;
        [Range(0.5f,2)] public float contrast = 1.02f;
        [Range(0,0.5f)] public float edgeDarkening = 0f;
        private Material instance;
        private Material sourceMaterial;
        public bool Ready => gradeMaterial && gradeMaterial.shader && gradeMaterial.shader.isSupported;

        /// <summary>Use when migrating a scene that still stores the previous stronger grade values.</summary>
        public void ConfigureRestrainedCityGrade()
        {
            neonGlow = 0.22f;
            bloomThreshold = 0.76f;
            bloomRadius = 1f;
            cyanPreference = 0.9f;
            maximumBloom = 0.1f;
            contrast = 1.02f;
            edgeDarkening = 0f;
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (!Ready) { Graphics.Blit(source, destination); return; }
            if (!instance || sourceMaterial != gradeMaterial)
            {
                Release();
                sourceMaterial = gradeMaterial;
                instance = new Material(gradeMaterial) { hideFlags = HideFlags.HideAndDontSave };
            }
            instance.SetFloat("_Glow", neonGlow);
            instance.SetFloat("_Threshold", bloomThreshold);
            instance.SetFloat("_GlowRadius", bloomRadius);
            instance.SetFloat("_CyanPreference", cyanPreference);
            instance.SetFloat("_MaximumBloom", maximumBloom);
            instance.SetFloat("_Contrast", contrast);
            instance.SetFloat("_Vignette", edgeDarkening);
            if (!VideoEffectsReady || VideoEffectsBypassed)
            {
                Graphics.Blit(source, destination, instance);
                return;
            }
            var descriptor = source.descriptor;
            descriptor.depthBufferBits = 0;
            descriptor.msaaSamples = 1;
            descriptor.useMipMap = descriptor.autoGenerateMips = false;
            var graded = RenderTexture.GetTemporary(descriptor);
            graded.filterMode = FilterMode.Point;
            graded.wrapMode = TextureWrapMode.Clamp;
            try
            {
                Graphics.Blit(source, graded, instance);
                RenderVideoLighting(graded, destination);
            }
            finally { RenderTexture.ReleaseTemporary(graded); }
        }

        private void OnDisable()
        {
            Release();
            ReleaseVideoLighting();
        }
        private void Release()
        {
            if (instance) { if (Application.isPlaying) Destroy(instance); else DestroyImmediate(instance); }
            instance = null;
            sourceMaterial = null;
        }
    }
}
