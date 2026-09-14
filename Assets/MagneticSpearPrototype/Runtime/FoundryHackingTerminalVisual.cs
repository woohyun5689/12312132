using UnityEngine;

namespace MagneticSpearPrototype
{
    // Visual asset only: never creates a trigger, changes the respawn position,
    // registers a checkpoint, or places objects in a scene.
    [DisallowMultipleComponent, RequireComponent(typeof(SpriteRenderer))]
    public sealed class FoundryHackingTerminalVisual : MonoBehaviour
    {
        [Header("배치할 때 기존 저장 포인트와 연결")]
        [Tooltip("직접 연결하거나 기존 FoundryStageMarker의 자식으로 넣으세요. 저장 기능은 기존 포인트가 담당합니다.")]
        public FoundryStageMarker checkpoint;
        [Min(.1f)] public float saveAnimationDuration = 1.4f;

        private static readonly int SavedId = Shader.PropertyToID("_Saved");
        private static readonly int AgeId = Shader.PropertyToID("_SaveAge");
        private static readonly int DurationId = Shader.PropertyToID("_SaveDuration");
        private static readonly int ClockId = Shader.PropertyToID("_Clock");
        private static readonly int ContactId = Shader.PropertyToID("_Contact");
        private SpriteRenderer terminalRenderer;
        private MaterialPropertyBlock properties;
        private MaterialPropertyBlock originalProperties;
        private bool saved;
        private float saveAge = 10f;
        private float animationClock;
        private float contactBlend;

        private void OnEnable()
        {
            terminalRenderer = GetComponent<SpriteRenderer>();
            properties ??= new MaterialPropertyBlock();
            originalProperties ??= new MaterialPropertyBlock();
            terminalRenderer.GetPropertyBlock(originalProperties);
            if (!checkpoint) checkpoint = GetComponentInParent<FoundryStageMarker>();
            contactBlend = checkpoint && checkpoint.IsPlayerTouching ? 1f : 0f;
            if (checkpoint && !checkpoint.exit)
            {
                // Enabling a terminal at an already activated checkpoint shows
                // its settled state instead of replaying a false new save.
                saved = checkpoint.IsActivated;
                saveAge = saveAnimationDuration;
            }
            ApplyProperties();
        }

        private void LateUpdate()
        {
            float delta = Time.deltaTime;
            animationClock += delta;
            float contactTarget = checkpoint && checkpoint.IsPlayerTouching ? 1f : 0f;
            contactBlend = Mathf.MoveTowards(contactBlend, contactTarget, delta / .12f);
            saveAge = Mathf.Min(saveAge + delta, Mathf.Max(.1f, saveAnimationDuration));
            if (checkpoint && !checkpoint.exit)
            {
                if (checkpoint.IsActivated && !saved) PlaySaved();
                else if (!checkpoint.IsActivated && saved) ResetVisual();
            }
            ApplyProperties();
        }

        // UnityEvent-compatible hook for a future save system. Call only after
        // that system confirms a successful save; this method is presentation.
        public void PlaySaved()
        {
            saved = true;
            saveAge = 0f;
            ApplyProperties();
        }

        public void ResetVisual()
        {
            saved = false;
            saveAge = saveAnimationDuration;
            ApplyProperties();
        }

        private void ApplyProperties()
        {
            if (!terminalRenderer || properties == null) return;
            terminalRenderer.GetPropertyBlock(properties);
            properties.SetFloat(SavedId, saved ? 1f : 0f);
            properties.SetFloat(AgeId, saveAge);
            properties.SetFloat(DurationId, Mathf.Max(.1f, saveAnimationDuration));
            properties.SetFloat(ClockId, animationClock);
            properties.SetFloat(ContactId, contactBlend);
            terminalRenderer.SetPropertyBlock(properties);
        }

        private void OnDisable()
        {
            if (terminalRenderer && originalProperties != null)
                terminalRenderer.SetPropertyBlock(originalProperties);
        }
    }
}
