using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed partial class MagneticSpearPlayer
    {
        [Header("대시 · 창 이동 · 공중 공격 잔상")]
        // Bright red sampled from the original attack slash (#FF2727).
        [SerializeField] private Color dashAfterimageColor = new(1f, 39f / 255f, 39f / 255f, .48f);
        [SerializeField, Range(.05f, .6f)] private float dashAfterimageLifetime = .28f;
        [SerializeField, Range(.15f, 1.2f)] private float dashAfterimageSpacing = 1.1f;
        [SerializeField, HideInInspector] private int dashAfterimageStyleVersion;
        private ReviewedDashAfterimages dashAfterimages;

        private void OnValidate()
        {
            UpgradeDashAfterimageStyle();
        }

        private void UpgradeDashAfterimageStyle()
        {
            if (dashAfterimageStyleVersion >= 1) return;
            // Upgrade already loaded/serialized defaults once, without resetting
            // subsequent Inspector adjustments on every initialization.
            if (Mathf.Approximately(dashAfterimageSpacing, .38f)) dashAfterimageSpacing = 1.1f;
            if (Mathf.Approximately(dashAfterimageColor.r, .12f) &&
                Mathf.Approximately(dashAfterimageColor.g, .95f) &&
                Mathf.Approximately(dashAfterimageColor.b, .9f))
                dashAfterimageColor = new Color(1f, 39f / 255f, 39f / 255f, dashAfterimageColor.a);
            dashAfterimageStyleVersion = 1;
        }

        private void BuildDashAfterimages()
        {
            if (dashAfterimages != null) return;
            UpgradeDashAfterimageStyle();
            // Loading from Resources keeps the shader available in player builds.
            var shader = Resources.Load<Shader>("Shaders/DashAfterimage");
            if (shader) dashAfterimages = new ReviewedDashAfterimages(shader);
        }

        private void UpdateDashAfterimages(float delta)
        {
            if (Health <= 0)
            {
                dashAfterimages?.Clear();
                return;
            }
            bool dashing = dashTimer > 0f &&
                (reviewedClipId == "dash_ground" || reviewedClipId == "dash_air");
            // Follow actual movement toward an anchored spear, not the throw
            // itself. The captured travel sprite retains its current angle.
            bool approachingSpear = reviewedClipId == "magnetic_travel" && IsMovingTowardReviewedAnchor();
            bool airAttack = EffectAirAttack;
            dashAfterimages?.Tick(reviewedRenderer, transform.position, dashing || approachingSpear || airAttack,
                delta, airAttack ? .18f : dashAfterimageLifetime, dashAfterimageSpacing, dashAfterimageColor,
                airAttack ? .045f : 0f);
        }

        private void OnDestroy()
        {
            dashAfterimages?.Dispose();
            dashAfterimages = null;
        }
    }
}
