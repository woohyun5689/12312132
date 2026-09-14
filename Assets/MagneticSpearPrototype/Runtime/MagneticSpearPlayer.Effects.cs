using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed partial class MagneticSpearPlayer
    {
        private ReviewedPlayerEffects playerEffects;
        internal SpriteRenderer EffectRenderer => reviewedRenderer;
        internal float EffectCharge => chargingAttack ? Mathf.Clamp01(chargeTimer / Mathf.Max(.01f, CombatSettings.ChargeTime)) : 0f;
        internal bool EffectInvulnerable => invulnerabilityTimer > 0f;
        internal bool EffectAirAttack => !grounded && visualAttackTimer > 0f && reviewedAttackMotion != null &&
            spear && spear.State == SpearState.Held;
        internal ReviewedPlayerEffects Effects
        {
            get
            {
                if (!Application.isPlaying) return null;
                if (!playerEffects) playerEffects = GetComponent<ReviewedPlayerEffects>() ?? gameObject.AddComponent<ReviewedPlayerEffects>();
                return playerEffects;
            }
        }
        internal void NotifyEffectSpearState(SpearState state)
        {
            // RecoverAt/ForceHeld must never instantiate effects merely to clear them.
            if (state == SpearState.Held) { if (playerEffects) playerEffects.SpearState(state); }
            else Effects?.SpearState(state);
        }
    }
}
