using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed partial class MagneticSpearPlayer
    {
        // The early and middle parts of the 0.24-second swing can deal damage.
        private const float AttackContactDuration = .16f;
        private readonly HashSet<int> attackContactTargets = new();
        private readonly List<Collider2D> attackOverlaps = new(32);
        private readonly List<RaycastHit2D> attackSweepHits = new(32);
        private float attackContactRemaining, contactDamage, contactRadius, contactHitStop;
        private DamageKind contactKind;
        private Vector2 contactDirection, previousAttackCenter, previousAttackSource;

        private void BeginActiveAttack(float damage, DamageKind kind, float radius, float hitStop)
        {
            CancelActiveAttack();
            contactDamage = damage;
            contactKind = kind;
            contactRadius = radius;
            contactHitStop = hitStop;
            contactDirection = aimDirection;
            previousAttackCenter = AttackCenterFor(contactDirection);
            previousAttackSource = body.position + capsule.offset;
            attackContactRemaining = AttackContactDuration;
            ResolveAttackContacts();
        }

        private void CancelActiveAttack()
        {
            attackContactRemaining = 0f;
            attackContactTargets.Clear();
        }

        private void TickActiveAttack(float delta)
        {
            if (attackContactRemaining <= 0f) return;
            if (!inputEnabled || Health <= 0 || spear == null || spear.State != SpearState.Held)
            {
                CancelActiveAttack();
                return;
            }
            ResolveAttackContacts();
            attackContactRemaining = Mathf.Max(0f, attackContactRemaining - delta);
        }

        private void ResolveAttackContacts()
        {
            var center = AttackCenterFor(contactDirection);
            var source = body.position + capsule.offset;
            // Include the explicit robot hurtbox regardless of the global trigger query setting.
            var filter = new ContactFilter2D { useTriggers = true };
            bool hitAnything = false;
            var travel = center - previousAttackCenter;
            if (travel.sqrMagnitude > .000001f)
            {
                float distance = travel.magnitude;
                Physics2D.CircleCast(previousAttackCenter, contactRadius, travel / distance,
                    filter, attackSweepHits, distance);
                foreach (var hit in attackSweepHits)
                {
                    float fraction = Mathf.Clamp01(hit.distance / distance);
                    hitAnything |= ApplyAttackContact(hit.collider,
                        Vector2.Lerp(previousAttackCenter, center, fraction),
                        Vector2.Lerp(previousAttackSource, source, fraction));
                }
            }
            Physics2D.OverlapCircle(center, contactRadius, filter, attackOverlaps);
            foreach (var collider in attackOverlaps)
                hitAnything |= ApplyAttackContact(collider, center, source);
            previousAttackCenter = center;
            previousAttackSource = source;
            if (hitAnything)
            {
                PrototypeAudio2D.Play(PrototypeSound.Hit, center);
                MagneticGameManager.Instance?.RequestHitStop(contactHitStop);
            }
        }

        private bool ApplyAttackContact(Collider2D collider, Vector2 center, Vector2 source)
        {
            var target = PrototypeComponentLookup.FindInterfaceInParents<IPrototypeDamageable>(collider);
            if (target == null || !target.IsAlive || target is not MonoBehaviour behaviour ||
                behaviour == this || attackContactTargets.Contains(behaviour.GetInstanceID())) return false;
            var point = collider.ClosestPoint(center);
            var sight = point - source;
            foreach (var obstruction in Physics2D.RaycastAll(source, sight.normalized, sight.magnitude))
            {
                if (FoundryRobotPhysics.IsWorld(obstruction.collider) &&
                    PrototypeComponentLookup.FindInterfaceInParents<IPrototypeDamageable>(obstruction.collider) != target)
                    return false;
            }
            // A body collider and its child hurtbox count as one contact, including a shield block.
            attackContactTargets.Add(behaviour.GetInstanceID());
            bool damaged = target is IPrototypeDirectionalDamageable directional
                ? directional.ApplyDamageFrom(contactDamage, contactKind, point, contactDirection, source)
                : target.ApplyDamage(contactDamage, contactKind, point, contactDirection);
            if (damaged) Effects?.Impact(point,
                contactKind is DamageKind.ChargedMelee or DamageKind.MagneticStrike ? 1f : .7f);
            return damaged;
        }
    }
}
