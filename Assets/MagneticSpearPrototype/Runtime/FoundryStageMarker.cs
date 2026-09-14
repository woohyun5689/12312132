using System.Collections.Generic;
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
        [Tooltip("연결된 문의 전투 조건을 충족해야 저장과 문 열기를 진행합니다.")]
        public FoundryStageGate2D checkpointGate;
        private bool activated;
        private readonly HashSet<Collider2D> touchingPlayers = new HashSet<Collider2D>();

        public bool IsActivated => activated;
        public bool IsPlayerTouching
        {
            get
            {
                if (!isActiveAndEnabled) return false;
                touchingPlayers.RemoveWhere(IsInvalidContact);
                var manager = MagneticGameManager.Instance;
                return touchingPlayers.Count > 0 && (!manager || !manager.IsRespawning);
            }
        }

        private void OnTriggerEnter2D(Collider2D other) => HandlePlayerContact(other);

        // Keep checking while inside: the last kill can enable saving without
        // requiring another entry. Successful saves still activate only once.
        private void OnTriggerStay2D(Collider2D other) => HandlePlayerContact(other);

        private void OnTriggerExit2D(Collider2D other) => touchingPlayers.Remove(other);

        private void OnDisable() => touchingPlayers.Clear();

        private static bool IsInvalidContact(Collider2D other)
        {
            if (!other || !other.enabled || !other.gameObject.activeInHierarchy) return true;
            var player = other.GetComponentInParent<MagneticSpearPlayer>();
            return !player || !player.isActiveAndEnabled || player.Health <= 0;
        }

        private void HandlePlayerContact(Collider2D other)
        {
            // Contact feedback remains available before combat unlocks saving,
            // and after a checkpoint has already been activated.
            if (!IsInvalidContact(other)) touchingPlayers.Add(other);
            ActivateForPlayer(other);
        }

        private void ActivateForPlayer(Collider2D other)
        {
            if (activated) return;
            var player = other.GetComponentInParent<MagneticSpearPlayer>();
            if (!player || player.Health <= 0) return;
            var manager = MagneticGameManager.Instance;
            if (!exit)
            {
                if (!manager || manager.IsRespawning) return;
                // Do not change the saved position, heal, or show confirmation
                // until the same encounter requirement as the gate is satisfied.
                if (checkpointGate && checkpointGate.requiredRobotStage > 0 &&
                    !manager.AreStageRobotsDefeated(checkpointGate.requiredRobotStage)) return;
            }
            activated = true;
            if (lamp) lamp.color = new Color(0.45f, 1f, 0.66f);
            if (exit)
            {
                GetComponentInParent<FoundryStageController>()?.CompleteStage();
                return;
            }
            manager.ActivateCheckpoint(stationName, respawnPosition);
            // The checkpoint and its gate share the authored combat requirement.
            if (checkpointGate) checkpointGate.TryOpenForStage(checkpointGate.requiredPreviousStageId);
            if (!string.IsNullOrEmpty(hint))
            {
                GetComponentInParent<FoundryStageController>()?.ShowRouteHint(hint);
                manager.ShowTutorial(hint, 9f);
            }
        }
    }
}
