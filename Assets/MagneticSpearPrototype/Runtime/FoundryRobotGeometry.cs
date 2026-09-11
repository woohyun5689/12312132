using UnityEngine;

namespace MagneticSpearPrototype
{
    // One definition for the live collider and its scene authoring overlay.
    public static class FoundryRobotGeometry
    {
        public const float DiveHalfWidthH = .39f;
        public static Vector2 BodySize(FoundryRobotKind kind,float h) => kind==FoundryRobotKind.Flyer ?
            new Vector2(.55f,.55f)*h : kind==FoundryRobotKind.Reactor ?
            new Vector2(.5f,.72f)*h : new Vector2(.4f,.96f)*h;

        public static Vector2 HurtboxSize(FoundryRobotKind kind,float h) =>
            Vector2.Scale(BodySize(kind,h),kind==FoundryRobotKind.Shield ? new Vector2(1.6f,1.2f) : Vector2.one);

        public static Bounds MeleeBounds(Vector2 foot,Vector2 center,float facing,float reach,float h,bool landing)
        {
            return landing ? new Bounds(foot+Vector2.up*.45f*h,new Vector3(2*reach,.9f*h,2)) :
                new Bounds(center+Vector2.right*facing*reach*.5f,new Vector3(reach,h,2));
        }
    }
}
