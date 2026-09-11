using UnityEngine;

namespace MagneticSpearPrototype
{
    public static class FoundryRobotPhysics
    {
        public static bool IsWorld(Collider2D c)
        {
            return c && c.enabled && !c.isTrigger && !c.GetComponentInParent<FoundryRobotEnemy>() &&
                   !c.GetComponentInParent<MagneticSpearPlayer>() && !c.GetComponentInParent<MagneticEnemy>() &&
                   !c.GetComponentInParent<MagneticSpearWeapon>();
        }

        public static bool WorldRay(Vector2 origin, Vector2 direction, float distance, out RaycastHit2D closest)
        {
            closest = default;
            float nearest = float.PositiveInfinity;
            foreach (var hit in Physics2D.RaycastAll(origin, direction, distance))
                if (IsWorld(hit.collider) && hit.distance < nearest)
                { closest=hit; nearest=hit.distance; }
            return closest.collider;
        }

        public static bool ClearLine(Vector2 a, Vector2 b)
        {
            var delta = b-a;
            return delta.sqrMagnitude < .0001f || !WorldRay(a, delta.normalized, delta.magnitude, out _);
        }

        public static bool BodyFits(Vector2 foot, Vector2 size, Transform ignore = null)
        {
            foreach (var c in Physics2D.OverlapBoxAll(foot+Vector2.up*(size.y*.5f+.04f), size, 0))
                if (IsWorld(c) && (!ignore || !c.transform.IsChildOf(ignore))) return false;
            return true;
        }
    }
}
