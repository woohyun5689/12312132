using UnityEngine;

namespace MagneticSpearPrototype
{
    [CreateAssetMenu(menuName = "자기창/영상 참고 셰이더 설정", fileName = "FoundryVideoShaderProfile")]
    public sealed class FoundryVideoShaderProfile : ScriptableObject
    {
        private static FoundryVideoShaderProfile current;
        public static FoundryVideoShaderProfile Current => current ? current :
            current = Resources.Load<FoundryVideoShaderProfile>("FoundryVideoShaderProfile");

        [Header("기존 화면 위에 더하는 빛 · 색감과 맵은 유지")]
        [InspectorName("영상 참고 효과 사용")] public bool Enabled = true;
        [InspectorName("국소 발광·액션 셰이더 재질")] public Material LightMaterial;
        [Range(0.2f, .95f), InspectorName("발광 시작 밝기")] public float Threshold = .52f;
        [Range(.01f, .3f), InspectorName("발광 경계 부드러움")] public float SoftKnee = .12f;
        [Range(0f, .3f), InspectorName("흰색 상시 발광 비중")] public float WhiteContribution = .08f;
        [Range(0f, 1.5f), InspectorName("작은 빛 번짐 강도")] public float BloomStrength = .55f;
        [Range(0f, 1f), InspectorName("넓은 빛 번짐 강도")] public float WideBloomStrength = .24f;
        [Range(0f, .35f), InspectorName("빛 번짐 최대 밝기")] public float BloomLimit = .20f;

        [Header("실제 창 부착과 고속 이동에만 반응")]
        [InspectorName("창 부착 섬광 사용")] public bool AttachmentFlash = true;
        [Range(.08f, .3f), InspectorName("부착 섬광 지속 시간")] public float FlashDuration = .18f;
        [Range(0f, 1f), InspectorName("부착 섬광 강도")] public float FlashStrength = .85f;
        [Range(6f, 24f), InspectorName("섬광 반경 · 내부 화면 픽셀")] public float FlashRadius = 14f;
        [InspectorName("부착 섬광 색")] public Color FlashColor = new(.28f, 1f, .88f, 1f);
        [Range(0f, .3f), InspectorName("고속 이동 선 강도")] public float MotionStrength = .12f;
        [Range(12f, 40f), InspectorName("이동 선 반경 · 내부 화면 픽셀")] public float MotionRadius = 24f;
        [Tooltip("마우스 조준이나 위치를 바꾸지 않습니다. 실제 몸체 속도가 이 값보다 높을 때만 약한 이동 선을 표시합니다.")]
        [Range(5f, 24f), InspectorName("이동 선 시작 속도 (m/s)")] public float MotionStartSpeed = 12f;
    }
}
