using UnityEngine;

namespace MagneticSpearPrototype
{
    // Presentation only. A bounded pool per player; no collision, damage or movement writes.
    [DisallowMultipleComponent, DefaultExecutionOrder(1000)]
    public sealed class ReviewedPlayerEffects : MonoBehaviour
    {
        public const int Capacity = 16;
        // Shared presentation scale for sprite effects and the double-jump burst.
        public const float VisualScale = 1.5f;
        private enum Follow { World, Core, Spear }
        private sealed class Slot
        {
            public SpriteRenderer renderer;
            public ReviewedPlayerEffectLibrary.Clip clip;
            public Follow follow;
            public Vector2 origin, offset;
            public float age, duration;
        }
        private MagneticSpearPlayer owner;
        private ReviewedPlayerEffectLibrary library;
        private readonly Slot[] slots = new Slot[Capacity];
        private readonly int[] emissions = new int[10];
        public int ActiveCount { get { int n = 0; foreach (var slot in slots) if (slot?.clip != null) n++; return n; } }
        public int CreatedSlots { get; private set; }
        public PlayerEffectKind LastAttackEffect { get; private set; }
        public int Emissions(PlayerEffectKind kind) => emissions[(int)kind];
        public bool Ready => library;

        private void Awake()
        {
            owner = GetComponent<MagneticSpearPlayer>();
            library = Resources.Load<ReviewedPlayerEffectLibrary>("ReviewedPlayerEffects/Library");
        }

        public static PlayerEffectKind AttackKind(bool grounded, DamageKind kind, Vector2 direction) =>
            !grounded ? PlayerEffectKind.Spin :
            kind is DamageKind.ChargedMelee or DamageKind.MagneticStrike ? PlayerEffectKind.Diagonal :
            Mathf.Abs(direction.y) > .55f ? PlayerEffectKind.Vertical : PlayerEffectKind.Horizontal;

        public void Attack(DamageKind kind, Vector2 direction, bool grounded)
        {
            StopAttack();
            // Normal ground strikes keep their original animation and painted
            // slash. Air attacks still receive the requested rotation effect.
            if (grounded && (kind is DamageKind.Melee or DamageKind.CatchStrike)) return;
            LastAttackEffect = AttackKind(grounded, kind, direction);
            bool left = direction.x < 0f;
            float rotation = 0f;
            if (LastAttackEffect == PlayerEffectKind.Diagonal)
                rotation = Mathf.Atan2(direction.y, Mathf.Abs(direction.x)) * Mathf.Rad2Deg + 40f;
            if (LastAttackEffect == PlayerEffectKind.Vertical && direction.y < 0f) rotation = 180f;
            float scale = LastAttackEffect == PlayerEffectKind.Diagonal ? 1.85f :
                LastAttackEffect == PlayerEffectKind.Spin ? 1.2f : 1f;
            Spawn(LastAttackEffect, owner.CorePosition, .24f, scale, left, left ? -rotation : rotation,
                Follow.Core, new Vector2(left ? -.24f : .24f, .04f));
            if (grounded && kind == DamageKind.ChargedMelee)
                Spawn(PlayerEffectKind.GroundWave, owner.transform.position, .28f, .85f);
        }

        public void Dash(float direction, bool grounded)
        {
            StopAttack();
            StopKind(PlayerEffectKind.Dash);
            // The source's leading-edge pivot belongs behind the torso. Keep
            // the streak clear of the dash pose and visible through its ghosts.
            Spawn(PlayerEffectKind.Dash, owner.CorePosition, .28f, 1.85f, direction < 0f,
                follow: Follow.Core, offset: new Vector2(-Mathf.Sign(direction) * .6f, -.05f));
            if (grounded) Spawn(PlayerEffectKind.Dust, owner.transform.position, .30f, .55f, direction < 0f);
        }

        public void Landing(float speed, bool afterAttack)
        {
            if (speed < 2f) return;
            Spawn(PlayerEffectKind.Dust, owner.transform.position, .34f, speed >= 12f ? .85f : .55f);
            if (speed >= 12f || (afterAttack && speed >= 4f))
                Spawn(PlayerEffectKind.GroundWave, owner.transform.position, .28f, speed >= 12f ? 1f : .8f);
        }

        public void SpearState(SpearState state)
        {
            StopKind(PlayerEffectKind.Launch); StopKind(PlayerEffectKind.Recall);
            if (!owner.Spear) return;
            if (state == MagneticSpearPrototype.SpearState.Anchored)
            {
                Impact(owner.Spear.AnchorPosition, .5f);
                return;
            }
            if (state != MagneticSpearPrototype.SpearState.Flying && state != MagneticSpearPrototype.SpearState.Returning) return;
            bool returning = state == MagneticSpearPrototype.SpearState.Returning;
            Vector2 direction = returning ? owner.CatchPoint - owner.Spear.Position : owner.Spear.transform.right;
            if (direction.sqrMagnitude < .001f) direction = Vector2.right;
            Spawn(returning ? PlayerEffectKind.Recall : PlayerEffectKind.Launch, owner.Spear.VisualTipPosition,
                returning ? .22f : .18f, .65f, returning, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg, Follow.Spear);
        }

        public void Impact(Vector2 point, float scale = .7f) => Spawn(PlayerEffectKind.Hit, point, .22f, scale);

        public void StopAttack()
        {
            StopKind(PlayerEffectKind.Vertical); StopKind(PlayerEffectKind.Horizontal);
            StopKind(PlayerEffectKind.Spin); StopKind(PlayerEffectKind.Diagonal);
        }

        public void Clear()
        {
            foreach (var slot in slots) if (slot != null) { slot.clip = null; slot.renderer.enabled = false; }
        }
        private void OnDisable() => Clear();
        private void StopKind(PlayerEffectKind kind)
        {
            foreach (var slot in slots) if (slot?.clip != null && slot.clip.kind == kind)
            { slot.clip = null; slot.renderer.enabled = false; }
        }

        private void Spawn(PlayerEffectKind kind, Vector2 position, float duration, float scale,
            bool flip = false, float rotation = 0f, Follow follow = Follow.World, Vector2 offset = default)
        {
            if (!isActiveAndEnabled || !owner || !owner.isActiveAndEnabled || !library || !Application.isPlaying) return;
            var clip = library.Find(kind);
            if (clip?.frames == null || clip.frames.Length == 0) return;
            int selected = 0; float oldest = -1f;
            for (int i = 0; i < Capacity; i++)
            {
                if (slots[i]?.clip == null) { selected = i; break; }
                float age = slots[i].age / slots[i].duration;
                if (age > oldest) { oldest = age; selected = i; }
            }
            var slot = slots[selected];
            if (slot == null)
            {
                var host = new GameObject("Player effect " + selected);
                host.layer = gameObject.layer;
                host.transform.SetParent(transform, false);
                var renderer = host.AddComponent<SpriteRenderer>();
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                slots[selected] = slot = new Slot { renderer = renderer };
                CreatedSlots++;
            }
            slot.clip = clip; slot.age = 0f; slot.duration = duration;
            slot.follow = follow; slot.origin = position; slot.offset = offset;
            slot.renderer.sortingOrder = kind == PlayerEffectKind.Dash ? 25 :
                kind is PlayerEffectKind.Dust or PlayerEffectKind.GroundWave ? 19 : 31;
            slot.renderer.flipX = flip;
            slot.renderer.transform.rotation = Quaternion.Euler(0f, 0f, rotation);
            slot.renderer.transform.localScale = Vector3.one * (scale * VisualScale);
            slot.renderer.color = Color.white;
            slot.renderer.sprite = clip.frames[0];
            slot.renderer.enabled = true;
            Place(slot);
            emissions[(int)kind]++;
        }

        private void Place(Slot slot)
        {
            Vector2 position = slot.origin;
            if (slot.follow == Follow.Core) position = owner.CorePosition;
            else if (slot.follow == Follow.Spear && owner.Spear)
            {
                position = owner.Spear.VisualTipPosition;
                Vector2 direction = slot.clip.kind == PlayerEffectKind.Recall
                    ? owner.CatchPoint - owner.Spear.Position : owner.Spear.transform.right;
                if (direction.sqrMagnitude > .001f)
                    slot.renderer.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
            }
            slot.renderer.transform.position = new Vector3(position.x + slot.offset.x, position.y + slot.offset.y, 0f);
        }

        private void LateUpdate() => Advance(Time.deltaTime);

        private void Advance(float delta)
        {
            if (!owner || !owner.isActiveAndEnabled) { Clear(); return; }
            foreach (var slot in slots)
            {
                if (slot?.clip == null) continue;
                slot.age += delta;
                if (slot.age >= slot.duration) { slot.clip = null; slot.renderer.enabled = false; continue; }
                float t = slot.age / slot.duration;
                slot.renderer.sprite = slot.clip.At(t);
                slot.renderer.color = new Color(1f, 1f, 1f, 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.70f, 1f, t)));
                Place(slot);
            }
        }
    }
}
