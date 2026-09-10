using UnityEngine;

namespace MagneticSpearPrototype
{
    [RequireComponent(typeof(BoxCollider2D))]
    public sealed class FoundryStageMarker : MonoBehaviour
    {
        public string stationName;
        public string hint;
        public Vector2 respawnPosition;
        public bool exit;
        public SpriteRenderer lamp;
        [Tooltip("이 저장 포인트를 지나면 열리는 문입니다. 문 자체의 고유 통과 조건 ID를 사용합니다.")]
        public FoundryStageGate2D checkpointGate;
        private bool activated;

        public bool IsActivated => activated;

        private void OnTriggerEnter2D(Collider2D other) => ActivateForPlayer(other);

        // A player restored inside a checkpoint must also be able to activate it.
        // The activation guard keeps checkpoint audio, hints and gate events one-shot.
        private void OnTriggerStay2D(Collider2D other) => ActivateForPlayer(other);

        private void ActivateForPlayer(Collider2D other)
        {
            if (activated || !other.GetComponentInParent<MagneticSpearPlayer>()) return;
            activated = true;
            if (lamp) lamp.color = new Color(0.45f, 1f, 0.66f);
            if (exit)
            {
                GetComponentInParent<FoundryStageController>()?.CompleteStage();
                return;
            }
            MagneticGameManager.Instance?.ActivateCheckpoint(stationName, respawnPosition);
            // Checkpoint progression is local to this linked gate. It never clears
            // a campaign stage, and respawning in this scene keeps the gate open.
            if (checkpointGate) checkpointGate.TryOpenForStage(checkpointGate.requiredPreviousStageId);
            if (!string.IsNullOrEmpty(hint))
            {
                GetComponentInParent<FoundryStageController>()?.ShowRouteHint(hint);
                MagneticGameManager.Instance?.ShowTutorial(hint, 9f);
            }
        }
    }
}
