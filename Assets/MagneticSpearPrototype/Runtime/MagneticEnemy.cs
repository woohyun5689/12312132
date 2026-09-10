using System.Collections;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public enum EnemyArchetype
    {
        IronShardSwarm,
        MagnetizedGuard,
        ArmoredCrusher
    }

    [RequireComponent(typeof(Rigidbody2D), typeof(BoxCollider2D))]
    public sealed class MagneticEnemy : MonoBehaviour, IPrototypeDamageable, IPrototypeMagneticTarget
    {
        private MagneticSpearPlayer player;
        private EnemyArchetype archetype;
        private Rigidbody2D body;
        private MeshRenderer bodyRenderer;
        private Transform visualRoot;
        private Vector2 spawnPosition;
        private PrototypeEnemyStatDefinition stats;
        private float health;
        private float attackCooldown;
        private float facing = -1f;
        private bool attacking;
        private MagneticSpearWeapon attachedSpear;

        public bool IsAlive => health > 0f && gameObject.activeInHierarchy;
        public Transform AnchorTransform => transform;
        public EnemyArchetype Archetype => archetype;
        public PrototypeEnemyStatDefinition Stats => stats ??=
            PrototypeEnemyStatDefinition.CreateDefault(PrototypeGameplaySettings.EnemyIdFor(archetype));

        public void Initialize(EnemyArchetype type, MagneticSpearPlayer targetPlayer, Vector2 start)
        {
            archetype = type;
            player = targetPlayer;
            spawnPosition = start;
            body = GetComponent<Rigidbody2D>();
            stats = PrototypeGameplaySettings.GetEnemyStat(PrototypeGameplaySettings.EnemyIdFor(type));
            BuildVisuals();
            ResetEnemy();
        }

        private void Update()
        {
            attackCooldown = Mathf.Max(0f, attackCooldown - Time.deltaTime);
            if (!IsAlive || player == null)
            {
                return;
            }

            if (transform.position.y < -6f)
            {
                ResetEnemy();
                return;
            }

            var distance = (Vector2)player.transform.position - body.position;
            if (Mathf.Abs(distance.x) > Stats.DetectionRangeX ||
                Mathf.Abs(distance.y) > Stats.DetectionRangeY)
            {
                return;
            }

            facing = Mathf.Abs(distance.x) > 0.1f ? Mathf.Sign(distance.x) : facing;
            if (!attacking && distance.magnitude < AttackRange() && attackCooldown <= 0f)
            {
                StartCoroutine(AttackRoutine());
            }
        }

        private void FixedUpdate()
        {
            if (!IsAlive || player == null || attacking)
            {
                return;
            }

            var delta = (Vector2)player.transform.position - body.position;
            if (Mathf.Abs(delta.x) > Stats.DetectionRangeX || Mathf.Abs(delta.x) < AttackRange() * 0.72f)
            {
                body.linearVelocity = new Vector2(
                    Mathf.MoveTowards(body.linearVelocity.x, 0f, Stats.StopAcceleration * Time.fixedDeltaTime),
                    body.linearVelocity.y);
                return;
            }

            var patrolMin = spawnPosition.x - Stats.PatrolRadius;
            var patrolMax = spawnPosition.x + Stats.PatrolRadius;
            var desired = Mathf.Sign(delta.x) * Stats.MoveSpeed;
            if ((body.position.x <= patrolMin && desired < 0f) || (body.position.x >= patrolMax && desired > 0f))
            {
                desired = 0f;
            }

            body.linearVelocity = new Vector2(
                Mathf.MoveTowards(body.linearVelocity.x, desired, Stats.MoveAcceleration * Time.fixedDeltaTime),
                body.linearVelocity.y);
            visualRoot.localScale = new Vector3(facing, 1f, 1f);
        }

        public bool ApplyDamage(float amount, DamageKind kind, Vector2 hitPoint, Vector2 direction)
        {
            if (!IsAlive)
            {
                return false;
            }

            if (Stats.FrontGuard && IsFrontHit(hitPoint) &&
                kind is not DamageKind.SpearRecall and not DamageKind.MagneticStrike)
            {
                StartCoroutine(ArmorFlash());
                return false;
            }

            health -= Mathf.Max(0f, amount);
            StartCoroutine(HitFlash());
            if (health <= 0f)
            {
                Die();
            }

            return true;
        }

        public bool CanAnchor(Vector2 travelDirection, Vector2 hitPoint)
        {
            return IsAlive && Stats.CanAnchor && (!Stats.FrontGuard || !IsFrontHit(hitPoint));
        }

        public Vector2 GetAnchorPosition(Vector2 originalHitPoint)
        {
            var bounds = GetComponent<BoxCollider2D>().bounds;
            return bounds.ClosestPoint(originalHitPoint);
        }

        public void OnSpearAnchored(MagneticSpearWeapon spear)
        {
            attachedSpear = spear;
        }

        public void OnSpearReleased(MagneticSpearWeapon spear)
        {
            if (attachedSpear == spear)
            {
                attachedSpear = null;
            }
        }

        public void ResetEnemy()
        {
            if (!Stats.Enabled)
            {
                health = 0f;
                gameObject.SetActive(false);
                return;
            }

            gameObject.SetActive(true);
            StopAllCoroutines();
            health = Stats.MaxHealth;
            attacking = false;
            attackCooldown = Stats.InitialCooldown;
            transform.position = spawnPosition;
            if (body != null)
            {
                body.position = spawnPosition;
                body.linearVelocity = Vector2.zero;
            }

            if (bodyRenderer != null)
            {
                PrototypeShapeFactory.SetColor(bodyRenderer, BaseColor());
            }

        }

        private IEnumerator AttackRoutine()
        {
            attacking = true;
            body.linearVelocity = Vector2.zero;
            PrototypeShapeFactory.SetColor(bodyRenderer, new Color(1f, 0.35f, 0.24f));
            yield return new WaitForSeconds(Stats.AttackWindup);

            if (player != null && IsAlive)
            {
                var toPlayer = (Vector2)player.transform.position - body.position;
                if (archetype == EnemyArchetype.IronShardSwarm)
                {
                    body.linearVelocity = new Vector2(Mathf.Sign(toPlayer.x) * Stats.LungeSpeed,
                        Stats.LungeVerticalSpeed);
                }

                if (toPlayer.magnitude <= AttackRange() + 0.45f)
                {
                    player.TakeDamage(Stats.AttackDamage, body.position);
                }
            }

            yield return new WaitForSeconds(Stats.AttackRecovery);
            PrototypeShapeFactory.SetColor(bodyRenderer, BaseColor());
            attackCooldown = Stats.AttackCooldownPhase1;
            attacking = false;
        }

        private IEnumerator HitFlash()
        {
            PrototypeShapeFactory.SetColor(bodyRenderer, Color.white);
            yield return new WaitForSeconds(0.07f);
            if (bodyRenderer != null)
            {
                PrototypeShapeFactory.SetColor(bodyRenderer, BaseColor());
            }
        }

        private IEnumerator ArmorFlash()
        {
            PrototypeShapeFactory.SetColor(bodyRenderer, new Color(1f, 0.72f, 0.28f));
            yield return new WaitForSeconds(0.12f);
            PrototypeShapeFactory.SetColor(bodyRenderer, BaseColor());
        }

        private void Die()
        {
            health = 0f;
            attachedSpear?.BeginReturn();
            attachedSpear = null;
            MagneticGameManager.Instance?.NotifyEnemyDefeated(this);
            gameObject.SetActive(false);
        }

        private bool IsFrontHit(Vector2 hitPoint)
        {
            var side = Mathf.Sign(hitPoint.x - transform.position.x);
            if (Mathf.Approximately(side, 0f))
            {
                side = -Mathf.Sign(facing);
            }

            return side == Mathf.Sign(facing);
        }

        private float AttackRange()
        {
            return Stats.AttackRange;
        }

        private Color BaseColor()
        {
            return archetype switch
            {
                EnemyArchetype.IronShardSwarm => new Color(0.34f, 0.4f, 0.45f),
                EnemyArchetype.MagnetizedGuard => new Color(0.18f, 0.28f, 0.34f),
                EnemyArchetype.ArmoredCrusher => new Color(0.11f, 0.14f, 0.18f),
                _ => Color.gray
            };
        }

        private void BuildVisuals()
        {
            visualRoot = new GameObject("Procedural Enemy Visuals").transform;
            visualRoot.SetParent(transform, false);
            var size = archetype switch
            {
                EnemyArchetype.IronShardSwarm => new Vector2(0.9f, 0.7f),
                EnemyArchetype.MagnetizedGuard => new Vector2(1.05f, 1.55f),
                EnemyArchetype.ArmoredCrusher => new Vector2(1.35f, 2f),
                _ => Vector2.one
            };
            var bodyObject = PrototypeShapeFactory.Box(visualRoot, "Enemy Body", Vector2.zero, size, BaseColor(), 14);
            bodyObject.transform.localPosition = new Vector3(0f, size.y * 0.5f, 0f);
            bodyRenderer = bodyObject.GetComponent<MeshRenderer>();
            var eye = PrototypeShapeFactory.Circle(visualRoot, "Magnetic Eye", Vector2.zero,
                new Vector2(0.34f, 0.34f), new Color(1f, 0.48f, 0.2f), 16, 12);
            eye.transform.localPosition = new Vector3(0.22f, size.y * 0.68f, 0f);

            if (archetype == EnemyArchetype.IronShardSwarm)
            {
                var shard = PrototypeShapeFactory.Triangle(visualRoot, "Iron Shard", Vector2.zero,
                    new Vector2(0.65f, 0.52f), new Color(0.55f, 0.59f, 0.62f), 15);
                shard.transform.localPosition = new Vector3(-0.38f, 0.48f, 0f);
            }
            else if (archetype == EnemyArchetype.ArmoredCrusher)
            {
                var armor = PrototypeShapeFactory.Box(visualRoot, "Front Armor", Vector2.zero,
                    new Vector2(0.34f, 1.65f), new Color(0.34f, 0.38f, 0.42f), 17);
                armor.transform.localPosition = new Vector3(0.74f, 1.05f, 0f);
                var weak = PrototypeShapeFactory.Circle(visualRoot, "Rear Weak Point", Vector2.zero,
                    new Vector2(0.28f, 0.28f), new Color(1f, 0.35f, 0.24f), 17, 12);
                weak.transform.localPosition = new Vector3(-0.72f, 1.08f, 0f);
            }
        }
    }
}
