using UnityEngine;
using UnityEngine.Events;

namespace MagneticSpearPrototype
{
    /// <summary>
    /// Put this on the previous room's authored completion objective, before its gate.
    /// Only the player can request a clear; the progress component enforces room order.
    /// It does not call FoundryStageController.CompleteStage or activate a checkpoint.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(BoxCollider2D))]
    public sealed class FoundryStageClearTrigger2D : MonoBehaviour
    {
        public FoundryStageProgress2D progress;
        public string stageId = "STAGE_01";
        public UnityEvent onCleared = new UnityEvent();

        private FoundryStageProgress2D boundProgress;
        private bool activated;
        public bool IsActivated => activated;

        private void Reset() => GetComponent<BoxCollider2D>().isTrigger = true;
        private void Awake() => GetComponent<BoxCollider2D>().isTrigger = true;

        private void OnEnable()
        {
            boundProgress = progress ? progress : GetComponentInParent<FoundryStageProgress2D>();
            if (!boundProgress) return;
            boundProgress.ProgressReset += ResetActivation;
            activated = boundProgress.IsStageCleared(stageId);
        }

        private void OnDisable()
        {
            if (boundProgress) boundProgress.ProgressReset -= ResetActivation;
            boundProgress = null;
        }

        private void ResetActivation() => activated = false;
        private void OnTriggerEnter2D(Collider2D other) => TryActivate(other);
        private void OnTriggerStay2D(Collider2D other) => TryActivate(other);

        private void TryActivate(Collider2D other)
        {
            if (activated || !boundProgress || !other.GetComponentInParent<MagneticSpearPlayer>()) return;
            if (!boundProgress.TryClearStage(stageId)) return;
            activated = true;
            onCleared.Invoke();
        }
    }
}
