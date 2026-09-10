using System;
using UnityEngine;

namespace MagneticSpearPrototype
{
    /// <summary>Authoring receipt only; never rebuilds, follows or moves the scene.</summary>
    [DisallowMultipleComponent]
    public sealed class FoundryBackdropDistrictState : MonoBehaviour
    {
        [Serializable]
        public sealed class Group
        {
            public int roomNumber, landingIndex;
            public string identity;
            public float roofLeft, roofRight, roofY;
            public SpriteRenderer[] created = Array.Empty<SpriteRenderer>();
            public SpriteRenderer[] preservedInactive = Array.Empty<SpriteRenderer>();
        }
        [InspectorName("적용 버전")] public int version;
        [InspectorName("구역별 수동 배치 기록")] public Group[] groups = Array.Empty<Group>();
        [InspectorName("적용 전 복구용 씬")] public string sceneBackup;
    }
}
