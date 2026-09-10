using UnityEngine;

namespace MagneticSpearPrototype
{
    [CreateAssetMenu(menuName = "자기창/액션 거리 보정 설정", fileName = "MagneticActionAssistProfile")]
    public sealed class MagneticActionAssistProfile : ScriptableObject
    {
        private static MagneticActionAssistProfile current;
        public static MagneticActionAssistProfile Current
        {
            get
            {
                if (current) return current;
                current = Resources.Load<MagneticActionAssistProfile>("MagneticActionAssistProfile");
                if (!current)
                {
                    current = CreateInstance<MagneticActionAssistProfile>();
                    current.hideFlags = HideFlags.HideAndDontSave;
                }
                return current;
            }
        }

        [Header("투척 · 조준 방향 안에서 액션 거리 선택")]
        [InspectorName("액션 거리 보정 사용")] public bool Enabled = true;
        [Range(0f, 30f), InspectorName("좌우 조준 보정 각도")]
        [Tooltip("플레이어가 가리킨 방향에서 이 각도 안에 보이는 부착면만 후보로 사용합니다.")]
        public float AimConeDegrees = 24f;
        [Min(1f), InspectorName("선호 투척 거리 (m)")]
        [Tooltip("조준 방향이 비슷한 후보 중 이 거리 근처를 선호합니다. 기존 창 최대 사거리를 늘리지는 않습니다.")]
        public float PreferredThrowDistance = 11f;
        [Min(.1f), InspectorName("선호 거리 여유 (m)")] public float ComfortableDistanceBand = 4f;
        [Min(0f), InspectorName("너무 가까운 목표 기준 (m)")]
        public float MinimumTargetDistance = 3f;
        [Range(0f, .49f), InspectorName("거리 보정 영향")]
        public float DistancePreferenceWeight = .35f;

        [Header("부착 이후 · 자동 접근과 다음 액션")]
        [InspectorName("창 부착 시 자동 접근")] public bool AutoApproach = true;
        [Range(1.4f, 5f), InspectorName("도착 시 남길 간격 (m)")]
        [Tooltip("벽·천장 부착점과 캐릭터 중심 사이에 남기는 거리입니다. 적은 실제 공격 범위에 맞춰 간격을 줄이며, 큰 적의 몸체에 닿으면 안전한 표면에서 멈춥니다.")]
        public float ArrivalDistance = 3.8f;
        [Range(5f, 28f), InspectorName("자동 접근 최고 속도 (m/s)")]
        public float ApproachSpeed = 22f;
        [Range(10f, 160f), InspectorName("접근 가속·제동 강도")]
        public float ApproachAcceleration = 95f;
        [Range(0f, .5f), InspectorName("도착 후 연계 입력 여유 (초)")]
        [Tooltip("도착 즉시 창을 회수하고 이동을 이어갑니다. 이 시간 동안 점프·대시·공격을 연계할 수 있으며, 캐릭터를 공중에 정지시키지 않습니다.")]
        public float ArrivalPauseDuration = .24f;
    }
}
