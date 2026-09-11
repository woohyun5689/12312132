using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed class FoundryRobotSceneMarker : MonoBehaviour
    {
        public FoundryRobotSceneDisplay display;
        public string spawnId;
        public SpriteRenderer preview;
        public BoxCollider2D hurtboxPreview;
        public FoundryRobotSpawn Definition
        {
            get
            {
                if(!display || !display.campaign || display.campaign.spawns==null) return null;
                foreach(var spawn in display.campaign.spawns) if(spawn.id==spawnId) return spawn;
                return null;
            }
        }
        public void RefreshFromCampaign()
        {
            var definition=Definition;
            if(definition==null) return;
            transform.position=definition.position;
            float h=display.campaign.playerHeight;
            if(preview) { preview.flipX=true; preview.transform.localScale=Vector3.one*(h/1.75f); }
            if(hurtboxPreview)
            {
                hurtboxPreview.size=FoundryRobotGeometry.HurtboxSize(definition.kind,h);
                hurtboxPreview.offset=Vector2.up*hurtboxPreview.size.y*.5f;
                hurtboxPreview.isTrigger=true;
                // Scene-only collider: it must never enter live physics queries.
                hurtboxPreview.enabled=false;
            }
        }
    }
}
