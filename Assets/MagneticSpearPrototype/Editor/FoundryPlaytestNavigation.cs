using UnityEditor;
using UnityEngine;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryPlaytestNavigation
    {
        [MenuItem("Tools/Iron Foundry/Playtest/Go to Expansion")]
        public static void Expansion() => GoTo(new Vector2(258, 96.05f));

        [MenuItem("Tools/Iron Foundry/Playtest/Go to Final Roof")]
        public static void FinalRoof() => GoTo(new Vector2(1084, 230.05f));

        [MenuItem("Tools/Iron Foundry/Playtest/Go to Expansion", true)]
        [MenuItem("Tools/Iron Foundry/Playtest/Go to Final Roof", true)]
        private static bool CanNavigate()
        {
            return EditorApplication.isPlaying && MagneticGameManager.Instance != null &&
                   MagneticGameManager.Instance.Player != null &&
                   Object.FindFirstObjectByType<FoundryStageController>() != null;
        }

        private static void GoTo(Vector2 position)
        {
            if (!CanNavigate()) return;
            var player = MagneticGameManager.Instance.Player;
            player.DebugSetMove(Vector2.zero, false);
            player.DebugSetPull(false);
            player.RecoverAt(position);
            Physics2D.SyncTransforms();
            if (Camera.main) Camera.main.transform.position = new Vector3(position.x + 3, position.y + 6, -10);
            Debug.Log("[FOUNDRY PLAYTEST] Moved player to " + position);
        }
    }
}
