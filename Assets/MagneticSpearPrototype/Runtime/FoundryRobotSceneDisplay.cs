using UnityEngine;

namespace MagneticSpearPrototype
{
    [DefaultExecutionOrder(-700)]
    public sealed class FoundryRobotSceneDisplay : MonoBehaviour
    {
        public FoundryRobotCampaign campaign;
        [Header("Scene 표시")]
        public bool showHitboxes=true;
        public bool showTriggerRanges=true;
        public bool showAttackRanges=true;
        public bool showLabels=true;
        private void Awake()
        {
            // EditorOnly objects are stripped from builds. During editor Play,
            // hide the markers before the stage creates its real robot actors.
            if(Application.isPlaying) gameObject.SetActive(false);
        }
    }
}
