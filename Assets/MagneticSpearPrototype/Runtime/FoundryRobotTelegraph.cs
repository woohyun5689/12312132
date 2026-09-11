using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed class FoundryRobotTelegraph : MonoBehaviour
    {
        private static Material lineMaterial;
        private LineRenderer line;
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
        public void Initialize(float height) { h=height; line=MakeLine(transform,.025f*h); Hide(); }
        public void Hide() { if(line) line.enabled=false; }
        public void Show(FoundryRobotEnemy robot,Vector2 target)
        {
            line.enabled=true;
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
        }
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
