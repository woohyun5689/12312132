using UnityEngine;

namespace MagneticSpearPrototype
{
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class PrototypeBackgroundZoneAuthoring : MonoBehaviour
    {
        [SerializeField] private PrototypeBackgroundTheme theme;
        [Header("Composition Guide Only - Not a Runtime Trigger")]
        [Min(0.01f)]
        [Tooltip("Scene-view guide padding only. Camera entry never switches or blends the stage background.")]
        [SerializeField] private float feather = 4f;

        [Tooltip("Registration anchor used by this stage background's parallax layers.")]
        [SerializeField] private Transform anchor;

        public PrototypeBackgroundTheme Theme => theme;
        public Rect Bounds
        {
            get
            {
                var size = new Vector2(
                    Mathf.Max(0.01f, Mathf.Abs(transform.lossyScale.x)),
                    Mathf.Max(0.01f, Mathf.Abs(transform.lossyScale.y)));
                // The zone transform owns the editable volume center. The optional
                // anchor is a separate parallax registration point and must not
                // shift the volume when artists tune layer alignment.
                var center = (Vector2)transform.position;
                return new Rect(center - size * 0.5f, size);
            }
        }

        public float Feather => Mathf.Max(0.01f, feather);
        public Transform Anchor => anchor != null ? anchor : transform;

        public void Configure(
            PrototypeBackgroundTheme backgroundTheme,
            Rect worldBounds,
            float transitionFeather,
            Transform centerAnchor = null)
        {
            theme = backgroundTheme;
            feather = Mathf.Max(0.01f, transitionFeather);
            anchor = centerAnchor;
            transform.position = new Vector3(worldBounds.center.x, worldBounds.center.y, transform.position.z);
            transform.localScale = WorldSizeToLocalScale(worldBounds.size);
        }

        private void OnValidate()
        {
            feather = Mathf.Max(0.01f, feather);
            var scale = transform.localScale;
            scale.x = Mathf.Max(0.01f, Mathf.Abs(scale.x));
            scale.y = Mathf.Max(0.01f, Mathf.Abs(scale.y));
            scale.z = 1f;
            transform.localScale = scale;
        }

        private void OnDrawGizmos()
        {
            DrawZoneGizmo(false);
        }

        private void OnDrawGizmosSelected()
        {
            DrawZoneGizmo(true);
        }

        private void DrawZoneGizmo(bool selected)
        {
            var zoneColor = ThemeColor(theme);
            var fill = zoneColor;
            fill.a = 0.1f;
            var outline = zoneColor;
            outline.a = selected ? 0.9f : 0.16f;
            var bounds = Bounds;
            var center = new Vector3(bounds.center.x, bounds.center.y, transform.position.z + 0.2f);
            var size = new Vector3(bounds.width, bounds.height, 0.04f);

            if (selected)
            {
                Gizmos.color = fill;
                Gizmos.DrawCube(center, size);
            }

            Gizmos.color = outline;
            Gizmos.DrawWireCube(center, size);

            var featherSize = new Vector3(bounds.width + Feather * 2f, bounds.height + Feather * 2f, 0.04f);
            outline.a = selected ? 0.54f : 0.1f;
            Gizmos.color = outline;
            Gizmos.DrawWireCube(center, featherSize);
        }

        private Vector3 WorldSizeToLocalScale(Vector2 requestedWorldSize)
        {
            var parentScale = transform.parent != null ? transform.parent.lossyScale : Vector3.one;
            return new Vector3(
                Mathf.Max(0.01f, Mathf.Abs(requestedWorldSize.x)) / Mathf.Max(0.0001f, Mathf.Abs(parentScale.x)),
                Mathf.Max(0.01f, Mathf.Abs(requestedWorldSize.y)) / Mathf.Max(0.0001f, Mathf.Abs(parentScale.y)),
                1f);
        }

        private static Color ThemeColor(PrototypeBackgroundTheme backgroundTheme)
        {
            return backgroundTheme switch
            {
                PrototypeBackgroundTheme.UndergroundMarket => new Color(0.16f, 0.66f, 0.95f, 1f),
                PrototypeBackgroundTheme.IndustrialPort => new Color(0.22f, 0.88f, 0.86f, 1f),
                PrototypeBackgroundTheme.BusanHarbor => new Color(1f, 0.56f, 0.16f, 1f),
                PrototypeBackgroundTheme.SeoulRain => new Color(0.38f, 0.5f, 1f, 1f),
                _ => new Color(0.6f, 0.65f, 0.72f, 1f)
            };
        }
    }
}
