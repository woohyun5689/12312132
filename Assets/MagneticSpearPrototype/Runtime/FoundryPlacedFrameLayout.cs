using UnityEngine;

namespace MagneticSpearPrototype
{
    [DisallowMultipleComponent]
    public sealed class FoundryPlacedFrameLayout : MonoBehaviour
    {
        public Sprite[] SourceSprites;
        public MeshRenderer[] RoomRenderers;
        public bool AutoSyncInEditor = true;
    }
}
