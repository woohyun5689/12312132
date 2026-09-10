using System.Collections;
using UnityEngine;

namespace MagneticSpearPrototype
{
    [RequireComponent(typeof(Rigidbody2D), typeof(BoxCollider2D))]
    public sealed class MagneticBoss : MonoBehaviour, IPrototypeDamageable, IPrototypeMagneticTarget
    {
        private MagneticSpearPlayer player;
        private PrototypeEnemyStatDefinition stats;
        private Rigidbody2D body;
        private BoxCollider2D bodyCollider;
        private MeshRenderer bodyRenderer;
        private MeshRenderer coreRenderer;
        private Vector2 spawnPosition;
        private float health;
        private float attackTimer;
        private float transitionInvulnerability;
        private int phase;
        private bool activeFight;
        private bool attacking;
        private bool coreOpen;
        private MagneticSpearWeapon attachedSpear;

        public bool IsAlive => health > 0f;
        public float HealthNormalized => Mathf.Clamp01(health / Mathf.Max(0.0001f, Stats.MaxHealth));
        public int Phase => phase;
        public bool FightActive => activeFight && IsAlive;
        public Transform AnchorTransform => transform;
        public Vector2 CorePosition => (Vector2)transform.position + CoreOffset();
        public PrototypeEnemyStatDefinition Stats => stats ??=
            PrototypeEnemyStatDefinition.CreateDefault(PrototypeGameDatabase.EnemyIronVeinGatekeeperId);

        // Encounter geometry travels with the authored feet position. These
        // offsets preserve the original arena at (108, -1.45), while supporting
        // levels laid out to the left, above or below the prototype's old route.
        public static Rect EncounterBoundsAt(Vector2 origin) =>
            new(origin.x - 8f, origin.y - 3.55f, 17f, 8f);

        public static bool NeedsArenaRecovery(Vector2 position, Vector2 origin) =>
            position.y < origin.y - 3.55f || position.x < origin.x - 11f || position.x > origin.x + 9f;

        public static Vector2 ArenaRecoveryPosition(Vector2 position, Vector2 origin) =>
            new(Mathf.Clamp(position.x, origin.x - 9f, origin.x + 6f), origin.y);

        public void Initialize(MagneticSpearPlayer targetPlayer, Vector2 start)
        {
            player = targetPlayer;
            spawnPosition = start;
            body = GetComponent<Rigidbody2D>();
            bodyCollider = GetComponent<BoxCollider2D>();
            stats = PrototypeGameplaySettings.GetEnemyStat(PrototypeGameDatabase.EnemyIronVeinGatekeeperId);
            BuildVisuals();
            ResetBoss();
        }

        private void Update()
        {
            if (!IsAlive || player == null)
            {
                return;
            }

            if (!activeFight && EncounterBoundsAt(spawnPosition).Contains(player.transform.position))
            {
                activeFight = true;
                attackTimer = Stats.InitialCooldown;
                MagneticGameManager.Instance?.ShowDialogue("BOSS_INTRO",
                    "BOSS: use THROW + PULL + RECALL on the exposed CORE", 5f);
            }

            if (!activeFight)
            {
                return;
            }

            transitionInvulnerability = Mathf.Max(0f, transitionInvulnerability - Time.deltaTime);
            attackTimer -= Time.deltaTime;
            if (!attacking && attackTimer <= 0f)
            {
                StartCoroutine(AttackRoutine());
            }

            if (NeedsArenaRecovery(body.position, spawnPosition))
            {
                body.position = ArenaRecoveryPosition(body.position, spawnPosition);
                body.linearVelocity = Vector2.zero;
            }

            UpdateCoreVisual();
        }

        public bool ApplyDamage(float amount, DamageKind kind, Vector2 hitPoint, Vector2 direction)
        {
            if (!IsAlive || !activeFight || transitionInvulnerability > 0f || !coreOpen)
            {
                return false;
            }

            var accepted = phase switch
            {
                1 => kind is DamageKind.SpearThrow or DamageKind.MagneticStrike or DamageKind.CatchStrike,
                2 => kind is DamageKind.MagneticStrike or DamageKind.CatchStrike,
                3 => kind is DamageKind.SpearRecall or DamageKind.CatchStrike,
                _ => false
            };
            if (!accepted || Vector2.Distance(hitPoint, CorePosition) > Stats.CoreHitRadius)
            {
                return false;
            }

            health -= Mathf.Max(0f, amount);
            PrototypeAudio2D.Play(PrototypeSound.Hit, CorePosition);
            MagneticGameManager.Instance?.RequestHitStop(0.12f);
            StartCoroutine(CoreFlash());
            if (health <= 0f)
            {
                Defeat();
                return true;
            }

            var nextPhase = health <= Stats.MaxHealth * Stats.Phase3HealthRatio
                ? 3
                : health <= Stats.MaxHealth * Stats.Phase2HealthRatio
                    ? 2
                    : 1;
            if (nextPhase != phase)
            {
                StartCoroutine(TransitionPhase(nextPhase));
            }

            return true;
        }

        public bool CanAnchor(Vector2 travelDirection, Vector2 hitPoint)
        {
            return IsAlive && Stats.CanAnchor && activeFight && coreOpen && transitionInvulnerability <= 0f &&
                   Vector2.Distance(hitPoint, CorePosition) <= Stats.AnchorRadius;
        }

        public Vector2 GetAnchorPosition(Vector2 originalHitPoint) => CorePosition;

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

        public void ResetBoss()
        {
            StopAllCoroutines();
            foreach (var wave in FindObjectsByType<BossShockwave>(FindObjectsSortMode.None))
            {
                Destroy(wave.gameObject);
            }

            foreach (var shard in FindObjectsByType<BossShard>(FindObjectsSortMode.None))
            {
                Destroy(shard.gameObject);
            }

            if (!Stats.Enabled)
            {
                health = 0f;
                activeFight = false;
                body.simulated = false;
                bodyCollider.enabled = false;
                gameObject.SetActive(false);
                return;
            }

            gameObject.SetActive(true);
            health = Stats.MaxHealth;
            phase = 1;
            activeFight = false;
            attacking = false;
            coreOpen = false;
            attackTimer = Stats.InitialCooldown;
            transitionInvulnerability = 0f;
            transform.position = spawnPosition;
            body.position = spawnPosition;
            body.linearVelocity = Vector2.zero;
            body.simulated = true;
            bodyCollider.enabled = true;
            PrototypeShapeFactory.SetColor(bodyRenderer, new Color(0.08f, 0.1f, 0.13f));
            PrototypeShapeFactory.SetColor(coreRenderer, new Color(0.28f, 0.19f, 0.17f));
            if (coreRenderer != null)
            {
                coreRenderer.transform.position = CorePosition;
            }
        }

        private IEnumerator AttackRoutine()
        {
            attacking = true;
            coreOpen = true;
            body.linearVelocity = Vector2.zero;
            PrototypeShapeFactory.SetColor(bodyRenderer, new Color(0.38f, 0.2f, 0.16f));
            yield return new WaitForSeconds(Stats.AttackWindup);

            if (!IsAlive || player == null)
            {
                attacking = false;
                yield break;
            }

            if (phase == 1)
            {
                var direction = Mathf.Sign(player.transform.position.x - transform.position.x);
                body.linearVelocity = new Vector2(direction * Stats.LungeSpeed, 0f);
                yield return new WaitForSeconds(0.28f);
                if (Vector2.Distance(player.transform.position, transform.position + Vector3.up) < Stats.AttackRange)
                {
                    player.TakeDamage(Stats.AttackDamage, transform.position);
                }
            }
            else if (phase == 2)
            {
                SpawnShockwave(-1f);
                SpawnShockwave(1f);
                body.linearVelocity = new Vector2(0f, Stats.LungeVerticalSpeed);
                yield return new WaitForSeconds(0.5f);
            }
            else
            {
                for (var index = -1; index <= 1; index++)
                {
                    SpawnShard(index * 0.22f);
                }
                yield return new WaitForSeconds(0.55f);
            }

            body.linearVelocity = Vector2.zero;
            var recovery = phase == 3 ? Stats.AttackRecovery * (0.95f / 0.6f) : Stats.AttackRecovery;
            yield return new WaitForSeconds(recovery);
            coreOpen = false;
            PrototypeShapeFactory.SetColor(bodyRenderer, new Color(0.08f, 0.1f, 0.13f));
            attackTimer = phase switch
            {
                1 => Stats.AttackCooldownPhase1,
                2 => Stats.AttackCooldownPhase2,
                _ => Stats.AttackCooldownPhase3
            };
            attacking = false;
        }

        private IEnumerator TransitionPhase(int nextPhase)
        {
            phase = nextPhase;
            transitionInvulnerability = 0.9f;
            coreOpen = false;
            attachedSpear?.BeginReturn();
            attachedSpear = null;
            PrototypeShapeFactory.SetColor(coreRenderer, Color.white);
            MagneticGameManager.Instance?.ShowDialogue(
                phase == 2 ? "BOSS_PHASE_2" : "BOSS_PHASE_3",
                phase == 2
                    ? "PHASE 2: hold Q, steer in air, strike while moving"
                    : "PHASE 3: place spear behind CORE, press R to cut through",
                4f);
            yield return new WaitForSeconds(0.9f);
            attackTimer = 0.35f;
        }

        private IEnumerator CoreFlash()
        {
            PrototypeShapeFactory.SetColor(coreRenderer, Color.white);
            yield return new WaitForSeconds(0.09f);
            UpdateCoreVisual();
        }

        private void Defeat()
        {
            health = 0f;
            StopAllCoroutines();
            attachedSpear?.BeginReturn();
            attachedSpear = null;
            coreOpen = false;
            body.linearVelocity = Vector2.zero;
            body.simulated = false;
            bodyCollider.enabled = false;
            PrototypeShapeFactory.SetColor(bodyRenderer, new Color(0.12f, 0.13f, 0.14f));
            PrototypeShapeFactory.SetColor(coreRenderer, new Color(0.29f, 0.87f, 0.5f));
            MagneticGameManager.Instance?.NotifyBossDefeated();
        }

        private void SpawnShockwave(float direction)
        {
            var wave = PrototypeShapeFactory.Box(transform.parent, "Boss Ground Shockwave",
                (Vector2)transform.position + new Vector2(direction * 1.5f, 0.05f),
                new Vector2(0.65f, 0.8f), new Color(1f, 0.35f, 0.24f, 0.88f), 19, true, true);
            wave.AddComponent<BossShockwave>().Initialize(direction, player, Stats.ProjectileSpeed + 1f,
                Stats.AttackDamage);
        }

        private void SpawnShard(float verticalBias)
        {
            var start = CorePosition + new Vector2(0f, verticalBias * 3f);
            var shard = PrototypeShapeFactory.Triangle(transform.parent, "Boss Recalled Iron Shard", start,
                new Vector2(0.58f, 0.38f), new Color(0.78f, 0.82f, 0.84f), 20);
            var collider = shard.AddComponent<PolygonCollider2D>();
            collider.isTrigger = true;
            shard.AddComponent<BossShard>().Initialize(player, verticalBias, Stats.ProjectileSpeed,
                Stats.AttackDamage);
        }

        private Vector2 CoreOffset()
        {
            return phase switch
            {
                1 => new Vector2(0.78f, 2.2f),
                2 => new Vector2(-0.72f, 2.75f),
                3 => new Vector2(0f, 1.55f),
                _ => new Vector2(0f, 2f)
            };
        }

        private void UpdateCoreVisual()
        {
            if (coreRenderer == null)
            {
                return;
            }

            coreRenderer.transform.position = CorePosition;
            PrototypeShapeFactory.SetColor(coreRenderer,
                coreOpen ? new Color(1f, 0.35f, 0.24f) : new Color(0.28f, 0.19f, 0.17f));
        }

        private void BuildVisuals()
        {
            var visuals = new GameObject("Procedural Iron-vein Gatekeeper").transform;
            visuals.SetParent(transform, false);
            var bodyObject = PrototypeShapeFactory.Box(visuals, "Boss Iron Frame", Vector2.zero,
                new Vector2(2.25f, 3.7f), new Color(0.08f, 0.1f, 0.13f), 13);
            bodyObject.transform.localPosition = new Vector3(0f, 1.85f, 0f);
            bodyRenderer = bodyObject.GetComponent<MeshRenderer>();
            var leftShoulder = PrototypeShapeFactory.Box(visuals, "Left Shoulder", Vector2.zero,
                new Vector2(0.85f, 0.72f), new Color(0.18f, 0.21f, 0.24f), 14);
            leftShoulder.transform.localPosition = new Vector3(-1.25f, 2.7f, 0f);
            var rightShoulder = PrototypeShapeFactory.Box(visuals, "Right Shoulder", Vector2.zero,
                new Vector2(0.85f, 0.72f), new Color(0.18f, 0.21f, 0.24f), 14);
            rightShoulder.transform.localPosition = new Vector3(1.25f, 2.7f, 0f);
            var core = PrototypeShapeFactory.Circle(transform.parent, "Moving Boss Core", CorePosition,
                new Vector2(0.62f, 0.62f), new Color(0.28f, 0.19f, 0.17f), 18, 24);
            coreRenderer = core.GetComponent<MeshRenderer>();
        }
    }

    public sealed class BossShockwave : MonoBehaviour
    {
        private MagneticSpearPlayer player;
        private float direction;
        private float speed = 8f;
        private int damage = 1;
        private float lifetime = 2.2f;

        public void Initialize(float travelDirection, MagneticSpearPlayer target, float travelSpeed, int hitDamage)
        {
            direction = travelDirection;
            player = target;
            speed = Mathf.Max(0f, travelSpeed);
            damage = Mathf.Max(0, hitDamage);
        }

        private void Update()
        {
            transform.position += Vector3.right * (direction * speed * Time.deltaTime);
            lifetime -= Time.deltaTime;
            if (lifetime <= 0f)
            {
                Destroy(gameObject);
            }
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (other.GetComponentInParent<MagneticSpearPlayer>() == player)
            {
                player.TakeDamage(damage, transform.position);
                Destroy(gameObject);
            }
        }
    }

    public sealed class BossShard : MonoBehaviour
    {
        private MagneticSpearPlayer player;
        private Vector2 velocity;
        private int damage = 1;
        private float lifetime = 3f;

        public void Initialize(MagneticSpearPlayer target, float verticalBias, float speed, int hitDamage)
        {
            player = target;
            damage = Mathf.Max(0, hitDamage);
            var direction = ((Vector2)target.transform.position + Vector2.up - (Vector2)transform.position).normalized;
            velocity = (direction + Vector2.up * verticalBias).normalized * Mathf.Max(0f, speed);
        }

        private void Update()
        {
            transform.position += (Vector3)(velocity * Time.deltaTime);
            transform.right = velocity;
            lifetime -= Time.deltaTime;
            if (lifetime <= 0f)
            {
                Destroy(gameObject);
            }
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (other.GetComponentInParent<MagneticSpearPlayer>() == player)
            {
                player.TakeDamage(damage, transform.position);
                Destroy(gameObject);
            }
        }
    }
}
