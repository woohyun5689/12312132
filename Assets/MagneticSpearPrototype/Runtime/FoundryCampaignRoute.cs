using System;
using UnityEngine;

namespace MagneticSpearPrototype
{
    [Serializable]
    public sealed class FoundryRouteSection
    {
        public int roomNumber;
        public string title;
        [TextArea] public string hint;
        public Vector2[] centerline;
        public Vector2[] anchors;
        [Tooltip("고정점별 노출면의 바깥 방향입니다. 비어 있으면 기존 공중 고정점 경로이며, 0 벡터 항목은 공중 고정점입니다.")]
        public Vector2[] anchorNormals;
        public Vector2[] safeLandings;
    }

    public sealed class FoundryCampaignRoute : MonoBehaviour
    {
        [Tooltip("검수와 구역 이동용 설계 기록입니다. 실행 중 지형을 만들거나 덮어쓰지 않습니다. 실제 지형은 GRID의 타일맵을 편집하세요.")]
        public FoundryRouteSection[] sections;
        public string sceneBackup;
        private void OnDrawGizmosSelected()
        {
            if (sections == null) return;
            foreach (var section in sections)
            {
                Gizmos.color = new Color(1,0.7f,0.25f,0.75f);
                for (int i=1; i<section.centerline.Length; i++)
                    Gizmos.DrawLine(section.centerline[i-1],section.centerline[i]);
                Gizmos.color = Color.cyan;
                foreach (var anchor in section.anchors) Gizmos.DrawWireSphere(anchor,0.8f);
            }
        }
    }
}
