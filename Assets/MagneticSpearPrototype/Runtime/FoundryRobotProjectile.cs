using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed class FoundryRobotProjectile : MonoBehaviour
    {
        private static readonly List<FoundryRobotProjectile> Live=new();
        private FoundryRobotEnemy owner;
        private MagneticSpearPlayer player;
        private Vector2 direction;
        private float remaining,speed;
        private int damage;
        public static int Count => Live.Count;
        public static void Fire(FoundryRobotEnemy owner,MagneticSpearPlayer player,Vector2 position,
            Vector2 direction,float range,float speed,int damage)
        {
            var go=new GameObject("Robot bullet"); go.transform.position=position;
            go.transform.SetParent(owner.transform.parent,true);
            var projectile=go.AddComponent<FoundryRobotProjectile>();
            projectile.owner=owner; projectile.player=player; projectile.direction=direction.normalized;
            projectile.remaining=range; projectile.speed=speed; projectile.damage=damage;
            var line=FoundryRobotTelegraph.MakeLine(go.transform,.055f);
            line.positionCount=2; line.useWorldSpace=false;
            line.SetPosition(0,Vector3.zero); line.SetPosition(1,-(Vector3)direction*.23f);
            Live.Add(projectile);
        }
        private void FixedUpdate()
        {
            var manager=MagneticGameManager.Instance;
            if (!player || player.Health<=0 || (manager && (manager.IsRespawning || manager.Completed ||
                (manager.Player==player && manager.RobotGraceActive))))
            { Destroy(gameObject); return; }
            float distance=Mathf.Min(remaining,speed*Time.fixedDeltaTime);
            var origin=(Vector2)transform.position;
            var hits=Physics2D.RaycastAll(origin,direction,distance);
            System.Array.Sort(hits,(a,b)=>a.distance.CompareTo(b.distance));
            foreach(var hit in hits)
            {
                if (hit.collider.isTrigger) continue;
                if(hit.collider.GetComponentInParent<MagneticSpearPlayer>()==player)
                { player.TakeDamage(damage,origin); Destroy(gameObject); return; }
                if(FoundryRobotPhysics.IsWorld(hit.collider)) { Destroy(gameObject); return; }
            }
            transform.position=origin+direction*distance;
            remaining-=distance;
            if(remaining<=0) Destroy(gameObject);
        }
        private void OnDestroy() => Live.Remove(this);
        public static void ClearFor(FoundryRobotEnemy owner)
        {
            foreach(var bullet in Live.ToArray())
                if(bullet && bullet.owner==owner) { Live.Remove(bullet); Destroy(bullet.gameObject); }
        }
    }
}
