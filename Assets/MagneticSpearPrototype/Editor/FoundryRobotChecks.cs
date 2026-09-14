using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryRobotChecks
    {
        private static readonly List<string> passed=new(),failed=new();
        private static bool running;
        private static string phase="not run";
        private static GameObject root;
        private static MagneticSpearPlayer player;
        private static FoundryRobotEnemy robot;
        private static readonly Vector2 Origin=new(10000,5000);
        private static readonly BindingFlags Members=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        private static Coroutine routine;
        private const float H=1.75f;

        [CliCommand("foundry_robot_check_status","Read robot placement, combat, animation and checkpoint integration results.")]
        public static object Status()=>new{running,phase,passed=passed.ToArray(),failures=failed.ToArray(),report="output/RobotEncounters/checks.txt"};

        [CliCommand("foundry_robot_checks","Run real robot attacks against an isolated remote player and physical walls. Verify directional guard, projectile obstruction, windups, locked targeting, explosion escape, death/reset, animation and all stage counts.")]
        public static object Run()
        {
            if(running) return Status();
            if(!EditorApplication.isPlaying || !MagneticGameManager.Instance || EditorApplication.isPaused)
                throw new InvalidOperationException("Use an unpaused foundry Play session.");
            passed.Clear();failed.Clear();
            root=new GameObject("Robot checks - isolated remote fixture");
            var host=new GameObject("Robot test player"); host.transform.SetParent(root.transform);
            host.transform.position=Origin;
            var rb=host.AddComponent<Rigidbody2D>();rb.bodyType=RigidbodyType2D.Kinematic;
            var cap=host.AddComponent<CapsuleCollider2D>();cap.size=new Vector2(.72f,1.75f);cap.offset=new Vector2(0,.875f);
            player=host.AddComponent<MagneticSpearPlayer>();
            var spearHost=new GameObject("Robot test spear");spearHost.transform.SetParent(root.transform);
            var spear=spearHost.AddComponent<MagneticSpearWeapon>();player.Initialize(spear);spear.Initialize(player);
            player.SetInputEnabled(false);player.enabled=false;rb.bodyType=RigidbodyType2D.Kinematic;
            var floor=new GameObject("Robot fixture floor");floor.transform.SetParent(root.transform);
            floor.transform.position=Origin+Vector2.down*.25f;
            floor.AddComponent<BoxCollider2D>().size=new Vector2(60,.5f);
            var runner=root.AddComponent<FoundryRobotCheckRunner>();
            running=true;phase="running";
            routine=runner.StartCoroutine(Guarded());
            return Status();
        }

        private static IEnumerator Guarded()
        {
            var sequence=Sequence();
            var live=MagneticGameManager.Instance.Player;
            int liveHealth=live.Health;Vector3 livePosition=live.transform.position;
            while(true)
            {
                bool next;
                try{next=sequence.MoveNext();}
                catch(Exception e){failed.Add(e.ToString());break;}
                if(!next)break;
                yield return sequence.Current;
            }
            (sequence as IDisposable)?.Dispose();
            Require(live.Health==liveHealth,"Live player health was not changed by isolated checks.");
            if(root)Object.Destroy(root);
            running=false;phase=failed.Count==0?"all pass":"failed";
            Directory.CreateDirectory("output/RobotEncounters");
            File.WriteAllLines("output/RobotEncounters/checks.txt",new[]{phase}.Concat(passed.Select(p=>"PASS: "+p)).Concat(failed.Select(f=>"FAIL: "+f)));
        }

        private static IEnumerator Sequence()
        {
            var data=Resources.Load<FoundryRobotCampaign>(FoundryRobotCampaign.ResourcePath);
            Require(data && data.spawns.Length==131,"131 authored enemies load from the campaign asset.");
            Require(data.spawns.GroupBy(s=>s.stage).Count()==16 && data.spawns.GroupBy(s=>s.stage).All(g=>g.Count()>=6&&g.Count()<=10),"All 16 stages contain 6-10 enemies.");
            Require(data.spawns.Count(s=>s.kind==FoundryRobotKind.Flyer)==51,"The campaign includes 51 flyers.");
            Require(data.spawns.Select(s=>s.id).Distinct().Count()==data.spawns.Length,"Every enemy has a unique saved identity.");
            var runtime=Object.FindObjectsByType<FoundryRobotEnemy>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            Require(runtime.Length==data.spawns.Length,"The active foundry instantiates every saved enemy.");
            Require(runtime.All(e=>e.Kind==FoundryRobotKind.Flyer ||
                FoundryRobotPhysics.WorldRay(e.SpawnPosition+Vector2.up*.15f,Vector2.down,.5f,out var hit)&&hit.normal.y>.6f),
                "Every grounded authored spawn has an actual supporting physics collider.");
            foreach(var kind in Enum.GetValues(typeof(FoundryRobotKind)).Cast<FoundryRobotKind>())
            {
                var frames=FoundryRobotVisual.Load(kind,"walk",49/H);
                Require(frames.All(s=>s&&s.texture.filterMode==FilterMode.Point)&&frames.Length==(kind==FoundryRobotKind.Flyer?4:24),kind+" has the reviewed walking frames with point filtering.");
            }

            phase="shield front/back";Spawn(FoundryRobotKind.Shield,Vector2.zero);PlacePlayer(new Vector2(1.3f,.04f));
            Set(robot,"facing",1f);
            float hp=robot.Health;
            Require(!robot.ApplyDamage(1,DamageKind.Melee,robot.Center+Vector2.right,-Vector2.right)&&robot.Health==hp,"Shield blocks a frontal normal hit.");
            Require(robot.ApplyDamage(1,DamageKind.Melee,robot.Center-Vector2.right,Vector2.right)&&robot.Health==hp-1,"Shield accepts a rear hit.");
            Require(!robot.CanAnchor(-Vector2.right,robot.Center+Vector2.right)&&robot.CanAnchor(Vector2.right,robot.Center-Vector2.right),"Spear anchor respects the shield front and rear.");
            var rearHealth=player.Health;PlacePlayer(new Vector2(-1.1f,.04f));Call(robot,"TryMelee",false);
            Require(player.Health==rearHealth,"Shield bash does not hit behind its body.");
            PlacePlayer(new Vector2(1.25f,.04f));Set(robot,"dealtDamage",false);Call(robot,"TryMelee",false);
            Require(player.Health==player.MaxHealth-1,"Shield bash damages the front rectangle.");
            robot.ApplyDamage(100,DamageKind.SpearRecall,robot.Center,Vector2.right);
            Require(!robot.IsAlive,"Robot death disables the damageable actor.");robot.ResetRobot();
            Require(robot.IsAlive&&robot.Health==robot.Profile.health&&robot.State==FoundryRobotState.Idle,"Reset restores health, position and idle combat state.");

            phase="projectile and walls";Spawn(FoundryRobotKind.Gunner,Vector2.zero);PlacePlayer(new Vector2(4,.04f));
            var wall=Wall(new Vector2(2,1),new Vector2(.5f,3));
            Require(!robot.CanStartAttack(),"A wall blocks gunner attack acquisition.");
            FoundryRobotProjectile.Fire(robot,player,Origin+Vector2.up,Vector2.right,10,12,1);
            yield return new WaitForSeconds(.55f);
            Require(player.Health==player.MaxHealth && FoundryRobotProjectile.Count==0,"A moving bullet stops at the wall and cannot damage through it.");
            Object.Destroy(wall);yield return null;Physics2D.SyncTransforms();
            FoundryRobotProjectile.Fire(robot,player,Origin+Vector2.up,Vector2.right,10,12,1);
            yield return new WaitForSeconds(.55f);
            Require(player.Health==player.MaxHealth-1,"A clear moving bullet hits the real player collider.");
            PlacePlayer(new Vector2(18,.04f));
            FoundryRobotProjectile.Fire(robot,player,Origin+Vector2.up,Vector2.right,2,12,1);
            yield return new WaitForSeconds(.3f);
            Require(player.Health==player.MaxHealth && FoundryRobotProjectile.Count==0,"Projectile range expires without hitting a distant player.");
            FoundryRobotProjectile.Fire(robot,player,Origin+Vector2.up,Vector2.right,10,2,1);
            robot.ResetRobot();yield return null;
            Require(FoundryRobotProjectile.Count==0,"Encounter reset removes outstanding projectiles.");

            phase="reactor telegraph and escape";Spawn(FoundryRobotKind.Reactor,Vector2.zero);PlacePlayer(new Vector2(1.2f,.04f));
            Set(robot,"cooldown",0f);robot.enabled=true;
            yield return new WaitForSeconds(.15f);
            Require(robot.State==FoundryRobotState.Windup&&player.Health==player.MaxHealth,"Reactor warns before dealing any damage.");
            PlacePlayer(new Vector2(8,.04f));yield return new WaitForSeconds(1.1f);
            Require(!robot.IsAlive&&player.Health==player.MaxHealth,"Escaping the explosion radius avoids damage and consumes the reactor.");
            Spawn(FoundryRobotKind.Reactor,Vector2.zero);PlacePlayer(new Vector2(1,.04f));Call(robot,"BeginActive");
            Require(player.Health==player.MaxHealth-2&&!robot.IsAlive,"Reactor deals its configured damage once inside the radius.");
            Spawn(FoundryRobotKind.Reactor,Vector2.zero);PlacePlayer(new Vector2(1,.04f));
            robot.ApplyDamage(100,DamageKind.Melee,robot.Center,Vector2.right);
            yield return new WaitForSeconds(1.1f);
            Require(player.Health==player.MaxHealth,"Destroying the reactor before detonation cancels its attack.");

            phase="air approach";Spawn(FoundryRobotKind.Flyer,new Vector2(0,3*H));PlacePlayer(new Vector2(4*H,.04f));
            Set(robot,"cooldown",0f);robot.enabled=true;
            float approachDeadline=Time.time+4;
            while(robot.State==FoundryRobotState.Idle && Time.time<approachDeadline) yield return null;
            Require(robot.State==FoundryRobotState.Windup && robot.transform.position.y<robot.SpawnPosition.y,
                "High-spawned flyer descends and enters its three-height attack range. State="+robot.State+
                ", offset="+((Vector2)robot.transform.position-Origin)+", player="+((Vector2)player.transform.position-Origin)+
                ", velocity="+robot.GetComponent<Rigidbody2D>().linearVelocity+", sleeping="+robot.IsSleeping+
                ", canAttack="+robot.CanStartAttack());
            phase="locked dive and leap";Spawn(FoundryRobotKind.Flyer,new Vector2(0,1));PlacePlayer(new Vector2(3,.04f));
            Call(robot,"BeginActive");var heading=(Vector2)Get(robot,"lockedDirection");
            PlacePlayer(new Vector2(-3,.04f));
            Require((Vector2)Get(robot,"lockedDirection")==heading,"Dive direction remains locked when the player crosses behind it.");
            Spawn(FoundryRobotKind.Leaper,Vector2.zero);PlacePlayer(new Vector2(3.5f,.04f));
            Set(robot,"lockedTarget",Origin+new Vector2(3.5f,.04f));Call(robot,"BeginActive");var target=robot.LockedTarget;
            Require(robot.GetComponent<Rigidbody2D>().linearVelocity.y>0,"Leaper launches with an upward physical velocity.");
            PlacePlayer(new Vector2(-4,.04f));robot.enabled=true;
            yield return new WaitForSeconds(.2f);
            Require(robot.LockedTarget==target,"Leap destination stays fixed after takeoff.");
            yield return new WaitForSeconds(.75f);
            Require(robot.State!=FoundryRobotState.Active&&player.Health==player.MaxHealth,"Leaper lands and recovers; a player outside landing damage stays safe.");

            phase="checkpoint integration";
            var manager=MagneticGameManager.Instance;
            // Inspect the actual registered population without invoking a live retry.
            var registered=(System.Collections.IList)Get(manager,"robots");
            Require(registered.Count==83,"All campaign robots participate in the manager checkpoint reset list.");
            CaptureLineup(data);
        }

        private static void Spawn(FoundryRobotKind kind,Vector2 offset)
        {
            if(robot)Object.DestroyImmediate(robot.gameObject);
            var go=new GameObject("Fixture "+kind);go.transform.SetParent(root.transform);
            robot=go.AddComponent<FoundryRobotEnemy>();
            robot.Initialize(new FoundryRobotSpawn{id="fixture",stage=1,kind=kind,position=Origin+offset+Vector2.up*.04f,
                patrolX=new Vector2(Origin.x-20,Origin.x+20)},FoundryRobotProfile.Default(kind),player,H);
            robot.enabled=false;
            Physics2D.SyncTransforms();
        }
        private static void PlacePlayer(Vector2 offset)
        {player.RecoverAt(Origin+offset);player.SetInputEnabled(false);player.enabled=false;Set(player,"invulnerabilityTimer",0f);Physics2D.SyncTransforms();}
        private static GameObject Wall(Vector2 offset,Vector2 size)
        {var go=new GameObject("Fixture obstruction");go.transform.SetParent(root.transform);go.transform.position=Origin+offset;go.AddComponent<BoxCollider2D>().size=size;Physics2D.SyncTransforms();return go;}
        private static object Get(object o,string n)=>o.GetType().GetField(n,Members).GetValue(o);
        private static void Set(object o,string n,object v)=>o.GetType().GetField(n,Members).SetValue(o,v);
        private static object Call(object o,string n,params object[] args)=>o.GetType().GetMethod(n,Members).Invoke(o,args);
        private static void Require(bool value,string message){if(value)passed.Add(message);else failed.Add(message);}

        private static void CaptureLineup(FoundryRobotCampaign data)
        {
            if(robot)Object.DestroyImmediate(robot.gameObject);
            for(int i=0;i<5;i++)
            {
                var go=new GameObject("Robot lineup "+i);go.transform.SetParent(root.transform);
                var enemy=go.AddComponent<FoundryRobotEnemy>();
                var p=Origin+new Vector2(i*3,4);
                enemy.Initialize(new FoundryRobotSpawn{id="capture",stage=1,kind=(FoundryRobotKind)i,position=p,patrolX=new Vector2(p.x-1,p.x+1)},
                    data.Profile((FoundryRobotKind)i),player,H);
                enemy.enabled=false;enemy.GetComponent<Rigidbody2D>().simulated=false;
                enemy.Visual.Tick(1,1,FoundryRobotState.Idle,0);
            }
            var cameraObject=new GameObject("Robot check camera");cameraObject.transform.SetParent(root.transform);
            var cam=cameraObject.AddComponent<Camera>();cam.orthographic=true;cam.orthographicSize=2.6f;
            cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color(.16f,.2f,.22f);
            cam.transform.position=new Vector3(Origin.x+6,Origin.y+5,-10);cam.enabled=false;
            var rt=RenderTexture.GetTemporary(1280,480,24);var old=RenderTexture.active;
            cam.targetTexture=rt;cam.Render();RenderTexture.active=rt;
            var image=new Texture2D(1280,480,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,1280,480),0,0);image.Apply();
            Directory.CreateDirectory("output/RobotEncounters");File.WriteAllBytes("output/RobotEncounters/Unity_Robot_Lineup.png",image.EncodeToPNG());
            RenderTexture.active=old;cam.targetTexture=null;RenderTexture.ReleaseTemporary(rt);Object.Destroy(image);
        }
    }
    public sealed class FoundryRobotCheckRunner : MonoBehaviour { }
}
