using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed class FoundryRobotTelegraph : MonoBehaviour
    {
        private static Material lineMaterial;
        private LineRenderer line;
        private LineRenderer outline;
        private LineRenderer glow;
        private float h;
        public static LineRenderer MakeLine(Transform parent,float width)
        {
            if(!lineMaterial) lineMaterial=new Material(Shader.Find("Sprites/Default"));
            var go=new GameObject("Attack warning"); go.transform.SetParent(parent,false);
            var lr=go.AddComponent<LineRenderer>(); lr.sharedMaterial=lineMaterial;
            lr.useWorldSpace=true; lr.startWidth=width; lr.endWidth=width;
            lr.startColor=lr.endColor=new Color(1,.48f,.12f,.85f); lr.sortingOrder=25;
            return lr;
        }
        public void Initialize(float height)
        {
            h=height;
            glow=MakeLine(transform,.24f*h);
            glow.name="Attack warning glow"; glow.sortingOrder=29997;
            outline=MakeLine(transform,.14f*h);
            outline.name="Attack warning outline"; outline.sortingOrder=29998;
            outline.startColor=outline.endColor=new Color(.025f,.012f,.018f,.96f);
            line=MakeLine(transform,.07f*h);
            line.name="Attack warning core"; line.sortingOrder=29999;
            Hide();
        }
        public void Hide()
        {
            if(line) line.enabled=false;
            if(outline) outline.enabled=false;
            if(glow) glow.enabled=false;
        }
        public void Show(FoundryRobotEnemy robot,Vector2 target)
        {
            line.enabled=true;
            float urgency=robot.AttackWindupProgress;
            float imminent=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.7f,1f,urgency));
            float pulse=.5f+.5f*Mathf.Sin(Time.time*Mathf.Lerp(7f,18f,imminent));
            // Only the halo accelerates in the final windup; the core never
            // blinks or breathes in width, keeping the attack shape legible.
            float widthScale=1f+.16f*imminent;
            line.startWidth=line.endWidth=.07f*h*widthScale;
            outline.startWidth=outline.endWidth=.14f*h*widthScale;
            glow.startWidth=glow.endWidth=.24f*h*widthScale;
            // The core stays opaque from the first warning frame. The dark rim
            // separates it from bright scenery; only the surrounding glow pulses.
            line.startColor=line.endColor=Color.Lerp(new Color(1f,.78f,.2f,1f),new Color(1f,1f,.85f,1f),imminent);
            glow.startColor=glow.endColor=new Color(1f,.32f,.04f,.22f+.14f*imminent+(.06f+.12f*imminent)*pulse);
            if(robot.Kind==FoundryRobotKind.Reactor) Circle(line,robot.Center,robot.Profile.reachH*h);
            else if(robot.Kind==FoundryRobotKind.Leaper) Circle(line,target+Vector2.up*.08f,robot.Profile.reachH*h);
            else if(robot.Kind==FoundryRobotKind.Shield)
            {
                var b=robot.DamageBounds(); line.loop=true; line.positionCount=4;
                line.SetPosition(0,new Vector3(b.min.x,b.min.y)); line.SetPosition(1,new Vector3(b.max.x,b.min.y));
                line.SetPosition(2,new Vector3(b.max.x,b.max.y)); line.SetPosition(3,new Vector3(b.min.x,b.max.y));
            }
            else
            {
                var delta=(target-robot.Center).normalized;
                float length=robot.Profile.reachH*h;
                if(FoundryRobotPhysics.WorldRay(robot.Center,delta,length,out var hit)) length=hit.distance;
                line.loop=false; line.positionCount=2; line.SetPosition(0,robot.Center); line.SetPosition(1,robot.Center+delta*length);
            }
            CopyWarningShape(outline);
            CopyWarningShape(glow);
        }
        private void CopyWarningShape(LineRenderer destination)
        {
            destination.enabled=true;
            destination.loop=line.loop;
            destination.positionCount=line.positionCount;
            for(int i=0;i<line.positionCount;i++) destination.SetPosition(i,line.GetPosition(i));
        }
        private void OnDisable() => Hide();
        private static void Circle(LineRenderer lr,Vector2 center,float radius)
        {
            lr.loop=true; lr.positionCount=40;
            for(int i=0;i<40;i++) { float a=i*Mathf.PI*2/40; lr.SetPosition(i,center+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*radius); }
        }
        public static void Burst(Vector2 center,float radius)
        {
            var go=new GameObject("Robot reactor explosion");
            var art=new GameObject("Pixel explosion"); art.transform.SetParent(go.transform,false);
            art.transform.position=center;
            var renderer=art.AddComponent<SpriteRenderer>(); renderer.sortingOrder=24;
            renderer.sprite=FoundryRobotVisual.Load(FoundryRobotKind.Reactor,"attack",49f/(radius/1.8f))[2];
            var lr=MakeLine(go.transform,.12f);
            Circle(lr,center,radius);
            Destroy(go,.18f);
        }
    }
}
