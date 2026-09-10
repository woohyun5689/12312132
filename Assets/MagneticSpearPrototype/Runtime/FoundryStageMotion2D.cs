using UnityEngine;

namespace MagneticSpearPrototype
{
    [RequireComponent(typeof(Rigidbody2D), typeof(BoxCollider2D))]
    public sealed class FoundryStageMotion2D : MonoBehaviour
    {
        public Vector2 motionStart;
        public Vector2 motionEnd;
        [Min(0.1f)] public float travelSeconds = 2.2f;
        public float phaseOffset;
        public bool pulseHazard;
        [Min(0.1f)] public float warningSeconds = 0.8f;
        [Min(0.1f)] public float activeSeconds = 1.1f;
        [Min(0.1f)] public float restSeconds = 1.8f;

        private Rigidbody2D body;
        private BoxCollider2D danger;
        private SpriteRenderer[] lights;

        private void Awake()
        {
            body = GetComponent<Rigidbody2D>();
            danger = GetComponent<BoxCollider2D>();
            lights = GetComponentsInChildren<SpriteRenderer>();
            body.bodyType = RigidbodyType2D.Kinematic;
            body.gravityScale = 0f;
            body.freezeRotation = true;
            body.position = EvaluatePosition(Time.time);
            if (pulseHazard) UpdatePulse();
        }

        private void FixedUpdate()
        {
            body.MovePosition(EvaluatePosition(Time.time));
        }

        private void Update()
        {
            if (pulseHazard) UpdatePulse();
        }

        private Vector2 EvaluatePosition(float time)
        {
            float t = Mathf.PingPong((time + phaseOffset) / Mathf.Max(0.1f, travelSeconds), 1f);
            return Vector2.Lerp(motionStart, motionEnd, Mathf.SmoothStep(0f, 1f, t));
        }

        private void UpdatePulse()
        {
            float warning = Mathf.Max(0.1f, warningSeconds);
            float active = Mathf.Max(0.1f, activeSeconds);
            float cycle = warning + active + Mathf.Max(0.1f, restSeconds);
            float t = Mathf.Repeat(Time.time + phaseOffset, cycle);
            bool armed = t >= warning && t < warning + active;
            danger.enabled = armed;
            Color color;
            if (t < warning)
                color = Color.Lerp(new Color(1f, 0.65f, 0.14f, 0.55f), new Color(1f, 0.92f, 0.6f, 1f),
                    0.5f + 0.5f * Mathf.Sin(t * 24f));
            else if (armed)
                color = new Color(1f, 0.2f, 0.12f, 1f);
            else
                color = new Color(0.4f, 0.13f, 0.12f, 0.16f);
            foreach (var lamp in lights) lamp.color = color;
        }
    }
}
