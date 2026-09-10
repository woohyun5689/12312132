using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed class MagneticSurface2D : MonoBehaviour, IPrototypeMagneticTarget
    {
        public Transform AnchorTransform => transform;

        public bool CanAnchor(Vector2 travelDirection, Vector2 hitPoint) => true;

        public Vector2 GetAnchorPosition(Vector2 originalHitPoint) => originalHitPoint;

        public void OnSpearAnchored(MagneticSpearWeapon spear)
        {
        }

        public void OnSpearReleased(MagneticSpearWeapon spear)
        {
        }
    }
}
