using UnityEngine;

namespace MagneticSpearPrototype
{
    public enum SpearState
    {
        Held,
        Flying,
        Anchored,
        Returning
    }

    public enum DamageKind
    {
        Melee,
        ChargedMelee,
        SpearThrow,
        SpearRecall,
        MagneticStrike,
        CatchStrike
    }

    public enum PrototypeSound
    {
        Jump,
        Dash,
        Throw,
        Anchor,
        Pull,
        Recall,
        Hit,
        Hurt,
        Checkpoint,
        Victory
    }

    public interface IPrototypeDamageable
    {
        bool IsAlive { get; }
        bool ApplyDamage(float amount, DamageKind kind, Vector2 hitPoint, Vector2 direction);
    }

    // Area attacks can extend beyond a target's centre. Keep their source
    // separate from the overlap centre when deciding directional protection.
    public interface IPrototypeDirectionalDamageable : IPrototypeDamageable
    {
        bool ApplyDamageFrom(float amount, DamageKind kind, Vector2 hitPoint, Vector2 direction, Vector2 sourcePosition);
    }

    public interface IPrototypeMagneticTarget
    {
        bool CanAnchor(Vector2 travelDirection, Vector2 hitPoint);
        Vector2 GetAnchorPosition(Vector2 originalHitPoint);
        Transform AnchorTransform { get; }
        void OnSpearAnchored(MagneticSpearWeapon spear);
        void OnSpearReleased(MagneticSpearWeapon spear);
    }

    public static class PrototypeComponentLookup
    {
        public static T FindInterfaceInParents<T>(Collider2D collider) where T : class
        {
            if (collider == null)
            {
                return null;
            }

            var current = collider.transform;
            while (current != null)
            {
                var behaviours = current.GetComponents<MonoBehaviour>();
                foreach (var behaviour in behaviours)
                {
                    if (behaviour is T match)
                    {
                        return match;
                    }
                }

                current = current.parent;
            }

            return null;
        }
    }
}
