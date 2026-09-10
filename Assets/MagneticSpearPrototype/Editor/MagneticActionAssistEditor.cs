using Unity.Pipeline.Commands;
using UnityEditor;

namespace MagneticSpearPrototype.Editor
{
    public static class MagneticActionAssistEditor
    {
        [MenuItem("Tools/자기창/플레이/액션 거리 보정 설정")]
        public static void SelectProfile()
        {
            Selection.activeObject = MagneticActionAssistProfile.Current;
            EditorGUIUtility.PingObject(Selection.activeObject);
        }

        [CliCommand("foundry_action_assist_status", "Read the persistent action-distance profile and current auto-approach state without editing the scene.")]
        public static object Status()
        {
            var profile = MagneticActionAssistProfile.Current;
            var manager = MagneticGameManager.Instance;
            var traversal = manager && manager.Player ? manager.Player.Traversal : null;
            return new
            {
                profile = AssetDatabase.GetAssetPath(profile),
                enabled = profile.Enabled,
                automaticApproach = profile.AutoApproach,
                aimConeDegrees = profile.AimConeDegrees,
                preferredThrowDistance = profile.PreferredThrowDistance,
                minimumTargetDistance = profile.MinimumTargetDistance,
                arrivalDistance = profile.ArrivalDistance,
                approachSpeed = profile.ApproachSpeed,
                approachAcceleration = profile.ApproachAcceleration,
                arrivalPauseSeconds = profile.ArrivalPauseDuration,
                approaching = traversal && traversal.IsAutoApproaching,
                actionReady = traversal && traversal.IsActionReady
            };
        }
    }
}
