using UnityEngine;

namespace MagneticSpearPrototype
{
    [CreateAssetMenu(menuName = "자기창/배경 깊이 설정", fileName = "FoundryBackdropDepthProfile")]
    public sealed class FoundryBackdropDepthProfile : ScriptableObject
    {
        private static FoundryBackdropDepthProfile current;
        public static FoundryBackdropDepthProfile Current => current ? current :
            current = Resources.Load<FoundryBackdropDepthProfile>("FoundryBackdropDepthProfile");

        [InspectorName("레이어 깊이 구분 사용")] public bool Enabled = true;
        [Header("벡터 X=원경 / Y=중경 / Z=근경 · 이미지 교체 없음")]
        [Tooltip("원본 가로 폭의 배수입니다. 수직 반복선을 가리는 최소 크기는 별도로 유지합니다.")]
        [InspectorName("패럴랙스 이미지 크기")] public Vector3 ParallaxScale = new(.88f, 1.06f, 1.30f);
        [Tooltip("이미지 폭에 대한 고정 수평 위치 차이입니다. 이동 속도나 기준점은 바꾸지 않습니다.")]
        [InspectorName("패럴랙스 수평 엇갈림")] public Vector3 HorizontalPhase = new(0f, -.13f, .17f);
        [Tooltip("실제 도시 묶음의 바닥 중앙은 고정합니다. 하부 연결 기둥과 게임 지형은 확대하지 않습니다.")]
        [InspectorName("정적 도시 실루엣 크기")] public Vector3 SpatialScale = new(.88f, 1f, 1.22f);
        [Header("기존 재질에 곱하는 값 · 원래 색조 유지")]
        [InspectorName("패럴랙스 밝기 비율")] public Vector3 ParallaxExposure = new(1f, .94f, .82f);
        [InspectorName("패럴랙스 세부 대비 완화")] public Vector3 ParallaxDepth = new(.01f, .025f, .065f);
        [InspectorName("패럴랙스 밝은 세부 상한 비율")] public Vector3 ParallaxCeiling = new(1f, .95f, .86f);
        [InspectorName("정적 도시 밝기 비율")] public Vector3 SpatialExposure = new(1f, .97f, .90f);
        [InspectorName("정적 도시 세부 대비 완화")] public Vector3 SpatialDepth = new(.02f, .025f, .055f);
        [InspectorName("정적 도시 밝은 세부 상한 비율")] public Vector3 SpatialCeiling = new(1f, .97f, .90f);
        [Header("배경 전용 가독성 · 길/창 부착면/캐릭터에는 적용하지 않음")]
        [Tooltip("기존 배경의 색조는 유지하고 색 대비만 줄입니다. 배경 설비가 플레이 가능한 면보다 눈에 띄지 않게 합니다.")]
        [InspectorName("정적 도시 채도 비율")] public Vector3 SpatialSaturation = new(.90f, .80f, .72f);
        [Tooltip("별도 블러나 픽셀 해상도 변경 없이 기존 밝고 어두운 배경 세부 차이만 완화합니다.")]
        [InspectorName("정적 도시 세부 대비 비율")] public Vector3 SpatialContrast = new(.88f, .80f, .72f);

        public float ImageScale(int layer) => Enabled ? Mathf.Clamp(ParallaxScale[layer], .8f, 1.5f) : 1f;
        public float ImagePhase(int layer) => Enabled ? Mathf.Clamp(HorizontalPhase[layer], -.35f, .35f) : 0f;
        public float CityScale(int layer) => Enabled ? Mathf.Clamp(SpatialScale[layer], .88f, 1.35f) : 1f;
    }

    /// <summary>Per-renderer overrides, never writes a shared material asset.</summary>
    internal sealed class FoundryBackdropDepthTone
    {
        private readonly SpriteRenderer renderer;
        private readonly MaterialPropertyBlock original = new();
        private readonly MaterialPropertyBlock working = new();
        private readonly int layer;
        private readonly bool spatial;
        private bool applied;
        private Material lastMaterial;
        private Vector3 lastValues;
        private Vector2 lastReadability;
        private static readonly int Exposure = Shader.PropertyToID("_Exposure");
        private static readonly int Fog = Shader.PropertyToID("_Fog");
        private static readonly int Ceiling = Shader.PropertyToID("_LuminanceCeiling");
        private static readonly int Saturation = Shader.PropertyToID("_Saturation");
        private static readonly int BackgroundContrast = Shader.PropertyToID("_BackgroundContrast");

        public FoundryBackdropDepthTone(SpriteRenderer target, int layerIndex, bool isSpatial)
        {
            renderer = target; layer = layerIndex; spatial = isSpatial;
            if (renderer) renderer.GetPropertyBlock(original);
        }

        public void Apply(FoundryBackdropDepthProfile profile)
        {
            if (!renderer) return;
            var material = renderer.sharedMaterial;
            if (!profile || !profile.Enabled || !material || !material.HasProperty(Exposure) ||
                !material.HasProperty(Fog) || !material.HasProperty(Ceiling)) { Restore(); return; }
            var exposure = spatial ? profile.SpatialExposure : profile.ParallaxExposure;
            var fog = spatial ? profile.SpatialDepth : profile.ParallaxDepth;
            var ceiling = spatial ? profile.SpatialCeiling : profile.ParallaxCeiling;
            var values = new Vector3(material.GetFloat(Exposure) * Mathf.Clamp(exposure[layer], .65f, 1.1f),
                Mathf.Clamp01(material.GetFloat(Fog) + Mathf.Clamp(fog[layer], 0f, .12f)),
                material.GetFloat(Ceiling) * Mathf.Clamp(ceiling[layer], .75f, 1.1f));
            var readability = new Vector2(material.HasProperty(Saturation) ? material.GetFloat(Saturation) *
                (spatial ? Mathf.Clamp(profile.SpatialSaturation[layer], .45f, 1f) : 1f) : 1f,
                spatial ? Mathf.Clamp(profile.SpatialContrast[layer], .55f, 1f) : 1f);
            if (applied && lastMaterial == material && lastValues == values && lastReadability == readability) return;
            renderer.GetPropertyBlock(working);
            working.SetFloat(Exposure, values.x);
            working.SetFloat(Fog, values.y);
            working.SetFloat(Ceiling, values.z);
            if (material.HasProperty(Saturation)) working.SetFloat(Saturation, readability.x);
            if (material.HasProperty(BackgroundContrast)) working.SetFloat(BackgroundContrast, readability.y);
            renderer.SetPropertyBlock(working);
            applied = true; lastMaterial = material; lastValues = values; lastReadability = readability;
        }

        public void Restore()
        {
            if (applied && renderer) renderer.SetPropertyBlock(original);
            applied = false; lastMaterial = null;
        }
    }
}
