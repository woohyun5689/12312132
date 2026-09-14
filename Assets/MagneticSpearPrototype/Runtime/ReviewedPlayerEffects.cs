using UnityEngine;

namespace MagneticSpearPrototype
{
    // Sprite surface feedback plus one reusable shader quad for airborne strikes.
    [DisallowMultipleComponent, DefaultExecutionOrder(1000)]
    public sealed class ReviewedPlayerEffects : MonoBehaviour
    {
        public const int Capacity = 2;
        // Presentation scale for the air slash and double-jump burst.
        public const float VisualScale = 1.5f;
        private MagneticSpearPlayer owner;
        private SpriteRenderer target;
        private Material material, originalMaterial;
        private MaterialPropertyBlock block, originalBlock;
        private Sprite lastSprite;
        private float age, duration, strength, mode;
        private int priority;
        private bool attackPulse;
        private ReviewedAirAttackEffect airAttack;
        private Color accent;
        private readonly int[] emissions = new int[10];
        public int ActiveCount => (duration > age || TraversalGlowActive || (owner && owner.EffectCharge > 0f) ? 1 : 0) +
            (airAttack != null && airAttack.Active ? 1 : 0);
        public int CreatedSlots => airAttack != null ? 1 : 0;
        public PlayerEffectKind LastAttackEffect { get; private set; }
        public int Emissions(PlayerEffectKind kind) => emissions[(int)kind];
        public bool Ready => material && target;
        public bool TraversalGlowActive { get; private set; }
        public int TetherArrivalCount { get; private set; }
        private static readonly Color Warm = new(.95f, .57f, .28f, 1f);
        private static readonly Color Cool = new(.40f, .75f, .82f, 1f);
        private static readonly int PulseId = Shader.PropertyToID("_Pulse");
        private static readonly int AccentId = Shader.PropertyToID("_Accent");
        private static readonly int RectId = Shader.PropertyToID("_UVRect");
        private static readonly int BoundsId = Shader.PropertyToID("_LocalBounds");

        private void Awake() => owner = GetComponent<MagneticSpearPlayer>();
        public void Bind(SpriteRenderer renderer)
        {
            if (target == renderer && material)
            {
                if (target.sharedMaterial != material) target.sharedMaterial = material;
                return;
            }
            Restore();
            if (!renderer) return;
            var source = Resources.Load<Material>("PlayerActionSurface");
            if (!source || !source.shader || !source.shader.isSupported)
            {
                Debug.LogError("캐릭터 액션 셰이더 재질을 불러오지 못했습니다: Resources/PlayerActionSurface", this);
                return;
            }
            material = new Material(source) { name = "PlayerActionSurface (Runtime)", hideFlags = HideFlags.DontSave };
            target = renderer;
            originalMaterial = target.sharedMaterial;
            originalBlock = new MaterialPropertyBlock();
            target.GetPropertyBlock(originalBlock);
            block = new MaterialPropertyBlock();
            target.sharedMaterial = material;
            lastSprite = null;
        }

        public static PlayerEffectKind AttackKind(bool grounded, DamageKind kind, Vector2 direction) =>
            !grounded ? PlayerEffectKind.Spin :
            kind is DamageKind.ChargedMelee or DamageKind.MagneticStrike ? PlayerEffectKind.Diagonal :
            Mathf.Abs(direction.y) > .55f ? PlayerEffectKind.Vertical : PlayerEffectKind.Horizontal;

        public void Attack(DamageKind kind, Vector2 direction, bool grounded)
        {
            StopAttack();
            // Give every accepted strike a surface sweep, including ground melee.
            LastAttackEffect = AttackKind(grounded, kind, direction);
            if (Pulse(Warm, .22f, .62f, 1f, 2, true)) emissions[(int)LastAttackEffect]++;
            if (!grounded && isActiveAndEnabled && owner && owner.isActiveAndEnabled && owner.Health > 0)
            {
                if (airAttack == null)
                {
                    var shader = Resources.Load<Shader>("Shaders/PlayerAirAttack");
                    if (shader && shader.isSupported) airAttack = new ReviewedAirAttackEffect(transform, shader);
                }
                airAttack?.Play(owner.CorePosition, direction, owner.EffectRenderer,
                    kind is DamageKind.ChargedMelee or DamageKind.MagneticStrike);
            }
        }
        public void Dash(float direction, bool grounded)
        {
            StopAttack();
            if (Pulse(Cool, .24f, .58f, 0f, 2)) emissions[(int)PlayerEffectKind.Dash]++;
        }
        public void Landing(float speed, bool afterAttack)
        {
            if (speed >= 9f) Pulse(Warm, .16f, .46f, 3f, 1);
        }
        public void AirJump() => Pulse(Cool, .22f, .58f, 1f, 2);
        public void Hurt()
        {
            airAttack?.Clear();
            Pulse(new Color(.95f, .35f, .28f), .20f, .60f, 2f, 4);
        }
        public void SpearState(SpearState state)
        {
            // Contact is confirmed at the actual anchor by the camera. Acceleration
            // is read below from traversal; Flying/Returning alone never glow.
        }
        public void TetherArrival()
        {
            // One upward surface sweep confirms restored aerial actions.
            // Existing attacks and damage take priority over this quiet signal.
            if (Pulse(new Color(.60f, .95f, .85f), .14f, .44f, 1f, 1)) TetherArrivalCount++;
        }
        public void Impact(Vector2 point, float scale = .7f)
        {
            float weight = Mathf.InverseLerp(.5f, 1f, Mathf.Clamp(scale, .5f, 1f));
            if (Pulse(Color.Lerp(Warm, new Color(1f, .82f, .56f), weight * .45f),
                Mathf.Lerp(.10f, .16f, weight), Mathf.Lerp(.38f, .62f, weight), 1f, 3))
                emissions[(int)PlayerEffectKind.Hit]++;
        }
        private bool Pulse(Color color, float seconds, float amount, float style, int importance, bool attack = false)
        {
            if (!isActiveAndEnabled || !owner || !owner.isActiveAndEnabled || owner.Health <= 0) return false;
            if (age < duration && priority > importance) return false;
            accent = color; duration = seconds; age = 0f; strength = amount;
            mode = style; priority = importance; attackPulse = attack;
            return true;
        }
        public void StopAttack() { airAttack?.Clear(); if (attackPulse) Clear(); }
        public void Clear()
        {
            airAttack?.Clear();
            TraversalGlowActive = false;
            age = duration = strength = 0f; priority = 0; attackPulse = false;
            if (!target || block == null) return;
            target.GetPropertyBlock(block);
            block.SetVector(PulseId, Vector4.zero);
            target.SetPropertyBlock(block);
        }
        private void LateUpdate() => Advance(Time.deltaTime);
        private void Advance(float delta)
        {
            if (!owner || !owner.isActiveAndEnabled || owner.Health <= 0) { Clear(); return; }
            if (owner.EffectAirAttack) airAttack?.Tick(delta, owner.CorePosition);
            else airAttack?.Clear();
            Bind(owner.EffectRenderer);
            if (!Ready || !target.sprite) return;
            age += delta;
            float progress = duration > 0f ? Mathf.Clamp01(age / duration) : 1f;
            float amount = strength * (1f - Mathf.SmoothStep(0f, 1f, progress));
            float style = mode;
            var color = accent;
            TraversalGlowActive = false;
            if (age >= duration && owner.EffectCharge > 0f)
            {
                // Steady charge intensity without a flashing aura.
                amount = Mathf.Lerp(.20f, .58f, owner.EffectCharge);
                style = 0f; color = Warm;
            }
            else if (age >= duration && owner.HasTraversalTether &&
                (owner.IsPulling || (owner.Traversal && owner.Traversal.IsAutoApproaching)))
            {
                // A steady inner rim keeps the body readable among the red
                // world-space afterimages, without adding geometry or a halo.
                amount = .24f; style = 4f; color = Cool;
                TraversalGlowActive = true;
            }
            target.GetPropertyBlock(block);
            if (lastSprite != target.sprite)
            {
                lastSprite = target.sprite;
                var min = Vector2.one; var max = Vector2.zero;
                foreach (var uv in lastSprite.uv) { min = Vector2.Min(min, uv); max = Vector2.Max(max, uv); }
                block.SetVector(RectId, new Vector4(min.x, min.y, max.x, max.y));
                var bounds = lastSprite.bounds;
                block.SetVector(BoundsId, new Vector4(bounds.min.x, bounds.min.y, bounds.size.x, bounds.size.y));
            }
            block.SetColor(AccentId, color);
            block.SetVector(PulseId, new Vector4(amount, style, progress, owner.EffectInvulnerable ? .12f : 0f));
            target.SetPropertyBlock(block);
        }
        private void OnDisable() { Clear(); Restore(); }
        private void OnDestroy() { airAttack?.Dispose(); airAttack = null; Restore(); }
        private void Restore()
        {
            if (target && target.sharedMaterial == material)
            {
                target.sharedMaterial = originalMaterial;
                target.SetPropertyBlock(originalBlock);
            }
            if (material) Destroy(material);
            target = null; material = null; lastSprite = null;
        }
    }
}
