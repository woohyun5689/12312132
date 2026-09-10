using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryCampaignChecks
    {
        private const string Report="output/IronFoundry/full-campaign-play-checks.txt";
        private static bool running;

        [MenuItem("Tools/자기창/실제 맵/구역 보기/08 이층 펄스 회랑")]
        private static void ViewMiddle() => Preview(8,2);
        [MenuItem("Tools/자기창/실제 맵/구역 보기/13 장거리 공중 연결")]
        private static void ViewSky() => Preview(13,2);
        [MenuItem("Tools/자기창/실제 맵/구역 보기/16 최종 상승과 귀환")]
        private static void ViewFinal() => Preview(16,3);

        [CliCommand("foundry_capture_room_overview","Render the actual authored room geometry and shaders to a map overview; restore the live camera and backdrop immediately.")]
        public static object CaptureOverview([CliArg("room","Room number 01–16")] int room=16)
        {
            var route=Object.FindFirstObjectByType<FoundryCampaignRoute>();
            if(!route || route.sections==null) throw new InvalidOperationException("검수할 경로가 없습니다.");
            var section=route.sections.Single(s=>s.roomNumber==room);
            if(section.centerline==null || section.centerline.Length==0) throw new InvalidOperationException("구역 경로점이 없습니다.");
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            var camera=stage.stageCamera;
            var backdrop=stage.GetComponentInChildren<FoundryBackdropLayers>();
            var oldPosition=camera.transform.position; float oldSize=camera.orthographicSize;
            float oldAspect=camera.aspect; var oldTarget=camera.targetTexture; var oldActive=RenderTexture.active;
            var target=RenderTexture.GetTemporary(1920,1080,24); Texture2D texture=null;
            string path="output/IronFoundry/room-"+room+"-map-overview.png";
            try
            {
                float minX=section.centerline.Min(p=>p.x)-16,maxX=section.centerline.Max(p=>p.x)+16;
                float minY=section.centerline.Min(p=>p.y)-25,maxY=section.centerline.Max(p=>p.y)+18;
                camera.transform.position=new Vector3((minX+maxX)*0.5f,(minY+maxY)*0.5f,-10);
                camera.aspect=16f/9f;
                camera.orthographicSize=Mathf.Max((maxY-minY)*0.5f,(maxX-minX)*0.5f/camera.aspect);
                camera.targetTexture=target; if(backdrop) backdrop.RefreshPositions(); camera.Render();
                RenderTexture.active=target;
                texture=new Texture2D(1920,1080,TextureFormat.RGB24,false);
                texture.ReadPixels(new Rect(0,0,1920,1080),0,0); texture.Apply();
                Directory.CreateDirectory("output/IronFoundry"); File.WriteAllBytes(path,texture.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture=oldTarget; camera.orthographicSize=oldSize; camera.aspect=oldAspect;
                camera.transform.position=oldPosition; if(backdrop) backdrop.RefreshPositions(); RenderTexture.active=oldActive;
                RenderTexture.ReleaseTemporary(target); if(texture) Object.DestroyImmediate(texture);
            }
            return new { room,path };
        }

        [CliCommand("foundry_full_campaign_status","Inspect authored rooms, landing support, surface access, path clearance and shader errors without mutating the scene.")]
        public static object Status()
        {
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            var route=Object.FindFirstObjectByType<FoundryCampaignRoute>();
            if(!stage || !route || route.sections==null) return new { applied=false };
            var maps=stage.GetComponentsInChildren<Tilemap>();
            var solid=maps.Single(m=>m.name=="01_Steel_NoStick");
            var magnet=maps.Single(m=>m.name=="02_Cyan_Stickable");
            var air=maps.Single(m=>m.name=="03_Cyan_AirHooks_PassThrough");
            var issues=new List<string>();
            var standingLaunchNotes=new List<string>();
            var rooms=new List<object>();
            foreach(var room in route.sections)
            {
                int reversals=0;
                float maxGap=0;
                bool surfaces=UsesSurfaceAnchors(room);
                int surfaceCount=0;
                if(room.centerline==null || room.safeLandings==null || room.anchors==null)
                { issues.Add(room.roomNumber+": incomplete route arrays"); continue; }
                if(surfaces && room.anchorNormals.Length!=room.anchors.Length)
                    issues.Add(room.roomNumber+": anchor/normal count mismatch");
                for(int i=1;i<room.centerline.Length;i++) if(room.centerline[i].x<room.centerline[i-1].x-1) reversals++;
                foreach(var landing in room.safeLandings)
                {
                    var below=solid.WorldToCell(landing+Vector2.down*0.2f);
                    if(!solid.HasTile(below) && !magnet.HasTile(below)) issues.Add(room.roomNumber+": unsupported landing "+landing);
                    var head=solid.WorldToCell(landing+Vector2.up);
                    if(solid.HasTile(head) || magnet.HasTile(head)) issues.Add(room.roomNumber+": blocked spawn "+landing);
                    if(surfaces && !CapsuleClear(solid,magnet,landing+Vector2.up*0.875f,new Vector2(0.5f,1.8f)))
                        issues.Add(room.roomNumber+": landing body clearance blocked "+landing);
                    // A valid floor alone is not a usable recovery point. Check
                    // a visible surface from the standing body centre, without
                    // assuming that a jump will bring a high ceiling into range.
                    if(surfaces && !HasReachableSurface(room,solid,magnet,landing+Vector2.up*0.875f,18f))
                        // Rest roofs may require walking to their edge or jumping.
                        // This is a launch-position note, not proof of a blocked route.
                        standingLaunchNotes.Add(room.roomNumber+": move/jump needed before attaching from standing landing "+landing);
                }
                for(int i=0;i<room.anchors.Length;i++)
                {
                    var a=room.anchors[i];
                    var normal=AnchorNormal(room,i);
                    if(surfaces)
                    {
                        bool magnetic=magnet.HasTile(magnet.WorldToCell(a));
                        bool airborne=air.HasTile(air.WorldToCell(a));
                        if(!magnetic && !airborne) issues.Add(room.roomNumber+": missing magnetic target "+a);
                        if(normal.sqrMagnitude>0.5f)
                        {
                            surfaceCount++;
                            if(!magnetic) issues.Add(room.roomNumber+": surface target is not on magnetic terrain "+a);
                            if(SolidAt(solid,magnet,a+normal*0.65f))
                                issues.Add(room.roomNumber+": surface normal does not face open space "+a);
                            // A vertical capsule needs more room below a ceiling than
                            // beside a wall. The .65m probe itself must always be empty.
                            float clearance=Mathf.Abs(normal.y)>0.5f ? 1.3f : 0.65f;
                            if(!CapsuleClear(solid,magnet,a+normal*clearance,new Vector2(0.5f,1.8f)))
                                issues.Add(room.roomNumber+": surface body clearance blocked "+a);
                        }
                        continue;
                    }
                    if(!air.HasTile(air.WorldToCell(a))) issues.Add(room.roomNumber+": missing hook "+a);
                    if(i==0) continue;
                    var b=room.anchors[i-1]; float distance=Vector2.Distance(a,b); maxGap=Mathf.Max(maxGap,distance);
                    int steps=Mathf.CeilToInt(distance/0.25f);
                    for(int j=4;j<steps-3;j++)
                    {
                        var cell=solid.WorldToCell(Vector2.Lerp(b,a,(float)j/steps));
                        if(!solid.HasTile(cell) && !magnet.HasTile(cell)) continue;
                        issues.Add(room.roomNumber+": blocked link "+(i-1)+"→"+i+" at "+cell); break;
                    }
                }
                if(surfaces)
                {
                    for(int i=0;i<room.centerline.Length;i++)
                    {
                        Vector2 point=room.centerline[i];
                        if(!HasReachableSurface(room,solid,magnet,point,18f))
                            issues.Add(room.roomNumber+": no exposed magnetic surface within 18m of path point "+i+" "+point);
                        Vector2 before=i>0 ? room.centerline[i-1] : point;
                        // Nodes alone can hide an unreachable stretch in the
                        // middle of a long ceiling crossing. Include interior
                        // samples no farther than 2m apart; endpoints above are
                        // still checked independently, including a one-node route.
                        int reachSamples=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(before,point)/2f));
                        for(int sample=1;sample<reachSamples;sample++)
                        {
                            var center=Vector2.Lerp(before,point,(float)sample/reachSamples);
                            if(HasReachableSurface(room,solid,magnet,center,18f)) continue;
                            issues.Add(room.roomNumber+": no exposed magnetic surface within 18m along path before point "+i+" at "+center);
                            break;
                        }
                        int samples=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(before,point)/0.5f));
                        for(int sample=0;sample<=samples;sample++)
                        {
                            var center=Vector2.Lerp(before,point,(float)sample/samples);
                            if(CapsuleClear(solid,magnet,center,new Vector2(0.5f,1.8f))) continue;
                            issues.Add(room.roomNumber+": path capsule blocked before point "+i+" at "+center); break;
                        }
                    }
                }
                else if(maxGap>18) issues.Add(room.roomNumber+": spear range exceeded");
                rooms.Add(new { room=room.roomNumber,title=room.title,anchors=room.anchors.Length,surfaceAnchors=surfaceCount,
                    landings=room.safeLandings.Length,surfaceRoute=surfaces,maxAnchorGap=surfaces ? (float?)null : maxGap,leftTurns=reversals });
            }
            // Individual rooms may be clear while their exit/entry seam is
            // obstructed. Inspect the authored connection without refreshing
            // colliders, changing metadata or touching any scene objects.
            for(int i=1;i<route.sections.Length;i++)
            {
                var previous=route.sections[i-1];
                var next=route.sections[i];
                if(previous?.centerline==null || previous.centerline.Length==0 ||
                   next?.centerline==null || next.centerline.Length==0) continue;
                Vector2 from=previous.centerline[previous.centerline.Length-1];
                Vector2 to=next.centerline[0];
                int samples=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(from,to)/0.5f));
                for(int sample=0;sample<=samples;sample++)
                {
                    var center=Vector2.Lerp(from,to,(float)sample/samples);
                    if(CapsuleClear(solid,magnet,center,new Vector2(0.5f,1.8f))) continue;
                    issues.Add("Room connection "+previous.roomNumber+"→"+next.roomNumber+": path capsule blocked at "+center);
                    break;
                }
            }
            var shaders=new List<string> {"MagneticSpear/Foundry Sprite Tone","Hidden/MagneticSpear/Foundry Pixel Grade","MagneticSpear/Foundry Light Shaft"};
            if(route.sections.Any(UsesSurfaceAnchors)) shaders.Add("MagneticSpear/Foundry Hazard Grid");
            foreach(string name in shaders) { var shader=Shader.Find(name); if(!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader)) issues.Add("Shader: "+name); }
            var effect=stage.stageCamera.GetComponent<FoundryPixelAtmosphere>();
            if(!effect || !effect.Ready) issues.Add("Camera effect missing/unsupported");
            return new { applied=true,scene=stage.gameObject.scene.path,sceneDirty=stage.gameObject.scene.isDirty,rebuiltRooms=route.sections.Length,rooms,issues,standingLaunchNotes,shaderCount=shaders.Count,backup=route.sceneBackup };
        }

        [CliCommand("foundry_preview_room","In Play mode, move to an authored room landing for visual review. In Edit mode, frame that area in Scene view only.")]
        public static object Preview([CliArg("room","Room number, 01–16")] int room=13,
            [CliArg("landing","Zero-based landing index")] int landing=2)
        {
            var route=Object.FindFirstObjectByType<FoundryCampaignRoute>();
            if(!route) throw new InvalidOperationException("재설계한 구역이 없습니다.");
            var section=route.sections.Single(s=>s.roomNumber==room);
            if(section.safeLandings==null || section.safeLandings.Length==0) throw new InvalidOperationException("해당 구역의 착지 지점이 없습니다.");
            var point=section.safeLandings[Mathf.Clamp(landing,0,section.safeLandings.Length-1)];
            if(EditorApplication.isPlaying)
            {
                var player=MagneticGameManager.Instance.Player;
                player.DebugSetMove(Vector2.zero,false); player.DebugSetPull(false);
                player.RecoverAt(point); player.SetInputEnabled(true);
                Physics2D.SyncTransforms(); PrototypeCamera2D.Instance.SnapToPlayer();
            }
            else
            {
                var view=SceneView.lastActiveSceneView ?? EditorWindow.GetWindow<SceneView>();
                view.in2DMode=true; view.orthographic=true; view.drawGizmos=false;
                view.LookAtDirect(point+Vector2.up*5,Quaternion.identity,18); view.Focus();
            }
            return new { room,title=section.title,x=point.x,y=point.y,play=EditorApplication.isPlaying };
        }

        private static bool UsesSurfaceAnchors(FoundryRouteSection section) =>
            section!=null && section.anchorNormals!=null && section.anchorNormals.Length>0;

        private static Vector2 AnchorNormal(FoundryRouteSection section,int index) =>
            UsesSurfaceAnchors(section) && index<section.anchorNormals.Length
                ? section.anchorNormals[index].normalized : Vector2.zero;

        private static bool SolidAt(Tilemap solid,Tilemap magnet,Vector2 point) =>
            solid.HasTile(solid.WorldToCell(point)) || magnet.HasTile(magnet.WorldToCell(point));

        private static bool ClearShot(Tilemap solid,Tilemap magnet,Vector2 from,Vector2 to)
        {
            int samples=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(from,to)/0.2f));
            for(int i=1;i<samples;i++)
                if(SolidAt(solid,magnet,Vector2.Lerp(from,to,(float)i/samples))) return false;
            return true;
        }

        private static bool HasReachableSurface(FoundryRouteSection section,Tilemap solid,Tilemap magnet,Vector2 point,float reach)
        {
            for(int i=0;i<section.anchors.Length;i++)
            {
                var normal=AnchorNormal(section,i);
                if(normal.sqrMagnitude<0.5f) continue;
                var anchor=section.anchors[i];
                if(!magnet.HasTile(magnet.WorldToCell(anchor)) || SolidAt(solid,magnet,anchor+normal*0.65f)) continue;
                var exposed=anchor+normal*0.35f;
                if(Vector2.Distance(point,anchor)>reach || !ClearShot(solid,magnet,point,exposed)) continue;
                return true;
            }
            return false;
        }

        // Axis-aligned authored cells versus a vertical capsule: inspect the actual
        // tile occupancy without refreshing colliders or modifying the scene.
        private static bool CapsuleClear(Tilemap solid,Tilemap magnet,Vector2 center,Vector2 size)
        {
            float radius=size.x*0.5f;
            float stem=Mathf.Max(0,size.y*0.5f-radius);
            var minimum=solid.WorldToCell(center-size*0.5f);
            var maximum=solid.WorldToCell(center+size*0.5f);
            for(int y=minimum.y;y<=maximum.y;y++) for(int x=minimum.x;x<=maximum.x;x++)
            {
                var cell=new Vector3Int(x,y,0);
                if(!solid.HasTile(cell) && !magnet.HasTile(cell)) continue;
                Vector2 a=solid.CellToWorld(cell), b=solid.CellToWorld(cell+Vector3Int.right+Vector3Int.up);
                float dx=Mathf.Max(Mathf.Min(a.x,b.x)-center.x,0,center.x-Mathf.Max(a.x,b.x));
                float dy=Mathf.Max(Mathf.Min(a.y,b.y)-(center.y+stem),0,(center.y-stem)-Mathf.Max(a.y,b.y));
                if(dx*dx+dy*dy<radius*radius-0.00001f) return false;
            }
            return true;
        }

        [CliCommand("foundry_full_campaign_play_checks","Play-mode smoke checks of every landing, a checkpoint throw, and ceiling/wall attachment per surface room. Does not simulate a full clear.")]
        public static object Run()
        {
            if(!EditorApplication.isPlaying || EditorApplication.isPaused) throw new InvalidOperationException("Play에서 실행하세요.");
            if(running) return new { started=false,running=true };
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            var route=Object.FindFirstObjectByType<FoundryCampaignRoute>();
            if(!stage || !route) throw new InvalidOperationException("Foundry 재설계 씬이 필요합니다.");
            if(GetPrivate<bool>(MagneticGameManager.Instance,"respawning")) throw new InvalidOperationException("체크포인트 복귀가 끝난 뒤 검수하세요.");
            running=true; stage.StartCoroutine(Check(stage,route));
            return new { started=true,report=Report };
        }

        private static IEnumerator Check(FoundryStageController stage,FoundryCampaignRoute route)
        {
            Directory.CreateDirectory("output/IronFoundry");
            var results=new List<string> { "RUNNING: all authored landings, checkpoint throws, and surface-room ceiling/wall attachment" };
            File.WriteAllLines(Report,results);
            var manager=MagneticGameManager.Instance;
            var player=manager.Player; var body=player.GetComponent<Rigidbody2D>();
            var maps=stage.GetComponentsInChildren<Tilemap>();
            var solid=maps.Single(m=>m.name=="01_Steel_NoStick");
            var magnet=maps.Single(m=>m.name=="02_Cyan_Stickable");
            var constraints=body.constraints; float scale=Time.timeScale;
            Vector2 originalPosition=player.transform.position, originalVelocity=body.linearVelocity;
            Vector2 checkpoint=GetPrivate<Vector2>(manager,"checkpointPosition");
            string checkpointName=GetPrivate<string>(manager,"checkpointName");
            float elapsed=GetPrivate<float>(stage,"elapsed");
            var markerColliders=stage.GetComponentsInChildren<FoundryStageMarker>()
                .Select(m=>m.GetComponent<BoxCollider2D>()).Where(c=>c).ToArray();
            var markerEnabled=markerColliders.Select(c=>c.enabled).ToArray();
            bool input=GetPrivate<bool>(player,"inputEnabled");
            bool move=GetPrivate<bool>(player,"debugMoveOverride");
            Vector2 moveInput=GetPrivate<Vector2>(player,"debugMoveInput");
            bool pull=GetPrivate<bool>(player,"debugPull"); bool complete=false;
            try
            {
                Time.timeScale=1;
                // Visiting a checkpoint otherwise calls RecoverAt from OnTriggerEnter,
                // teleporting the test player while a surface throw is in flight.
                foreach(var marker in markerColliders) marker.enabled=false;
                player.SetInputEnabled(false); player.DebugSetMove(Vector2.zero,true); player.DebugSetPull(false);
                foreach(var section in route.sections)
                {
                    Require(section.safeLandings!=null && section.safeLandings.Length>0,"Room "+section.roomNumber+" has landing records",results);
                    Require(section.anchors!=null && section.anchors.Length>0,"Room "+section.roomNumber+" has target records",results);
                    foreach(var landing in section.safeLandings)
                    {
                        Require(CapsuleClear(solid,magnet,landing+Vector2.up*0.875f,new Vector2(0.72f,1.75f)),
                            "Room "+section.roomNumber+" landing body space "+landing,results);
                        player.RecoverAt(landing); player.SetInputEnabled(false);
                        body.constraints=RigidbodyConstraints2D.FreezeRotation;
                        Physics2D.SyncTransforms();
                        for(int n=0;n<10;n++) yield return new WaitForFixedUpdate();
                        Require(player.IsGrounded && Vector2.Distance(player.transform.position,landing)<0.4f,
                            "Room "+section.roomNumber+" landing "+landing+" supported, player="+player.transform.position,results);
                    }
                    var start=section.safeLandings[0];
                    player.RecoverAt(start); player.SetInputEnabled(false);
                    body.constraints=RigidbodyConstraints2D.FreezeAll; Physics2D.SyncTransforms();
                    var candidates=Enumerable.Range(0,section.anchors.Length).OrderBy(i=>Vector2.Distance(section.anchors[i],player.CorePosition));
                    int first=candidates.Where(i=>
                        Vector2.Distance(section.anchors[i],player.CatchPoint)<=player.CombatSettings.MaximumRange &&
                        ClearShot(solid,magnet,player.CatchPoint,section.anchors[i]+AnchorNormal(section,i)*0.35f))
                        .DefaultIfEmpty(-1).First();
                    Require(first>=0,"Room "+section.roomNumber+" checkpoint has a reachable visible target",results);
                    var attachment=CheckThrow(player,section.anchors[first],"Room "+section.roomNumber+" checkpoint",results);
                    while(attachment.MoveNext()) yield return attachment.Current;
                    PrototypeCamera2D.Instance.SnapToPlayer();
                    var viewport=stage.stageCamera.WorldToViewportPoint(player.CorePosition);
                    Require(viewport.x>0 && viewport.x<1 && viewport.y>0 && viewport.y<1,"Room "+section.roomNumber+" player visible",results);
                    if(UsesSurfaceAnchors(section))
                    {
                        foreach(bool ceiling in new[]{true,false})
                        {
                            int surface=-1;
                            for(int i=0;i<section.anchors.Length;i++)
                            {
                                var normal=AnchorNormal(section,i);
                                if(ceiling ? normal.y>-0.9f : Mathf.Abs(normal.x)<0.9f) continue;
                                var center=section.anchors[i]+normal*5f;
                                if(!CapsuleClear(solid,magnet,center,new Vector2(0.72f,1.75f))) continue;
                                if(!ClearShot(solid,magnet,center,section.anchors[i]+normal*0.35f)) continue;
                                surface=i; break;
                            }
                            string label="Room "+section.roomNumber+(ceiling ? " ceiling" : " wall");
                            Require(surface>=0,label+" has a clear 5m throw position",results);
                            var selectedNormal=AnchorNormal(section,surface);
                            var point=section.anchors[surface]+selectedNormal*5f-Vector2.up*0.875f;
                            player.RecoverAt(point); player.SetInputEnabled(false);
                            body.constraints=RigidbodyConstraints2D.FreezeAll; Physics2D.SyncTransforms();
                            attachment=CheckThrow(player,section.anchors[surface],label,results);
                            while(attachment.MoveNext()) yield return attachment.Current;
                        }
                    }
                    File.WriteAllLines(Report,results);
                }
                Require(stage.stageCamera.GetComponent<FoundryPixelAtmosphere>().Ready,"Shader effect supported",results);
                results.Add("ALL PASS: every safe landing, checkpoint throw, and ceiling/wall attachment in each surface room. Full traversal/timed obstacles were not simulated."); complete=true;
            }
            finally
            {
                player.DebugSetMove(Vector2.zero,false); player.DebugSetPull(false); player.RecoverAt(originalPosition);
                body.constraints=constraints; body.linearVelocity=originalVelocity; player.SetInputEnabled(input);
                player.DebugSetMove(moveInput,move); player.DebugSetPull(pull); Time.timeScale=scale;
                SetPrivate(manager,"checkpointPosition",checkpoint); SetPrivate(manager,"checkpointName",checkpointName);
                SetPrivate(stage,"elapsed",elapsed);
                for(int i=0;i<markerColliders.Length;i++) if(markerColliders[i]) markerColliders[i].enabled=markerEnabled[i];
                Physics2D.SyncTransforms(); PrototypeCamera2D.Instance.SnapToPlayer(); running=false;
                if(!complete && !results.Any(r=>r.StartsWith("FAIL"))) results.Add("FAIL: interrupted; inspect Console.");
                File.WriteAllLines(Report,results);
                if(complete) Debug.Log("[FOUNDRY FULL CHECKS] ALL PASS: "+Report);
            }
        }

        private static IEnumerator CheckThrow(MagneticSpearPlayer player,Vector2 target,string label,List<string> results)
        {
            Require(player.Spear.DebugThrowAt(target),label+" throw accepted",results);
            float deadline=Time.realtimeSinceStartup+1.7f;
            while(player.Spear.State!=SpearState.Anchored && Time.realtimeSinceStartup<deadline) yield return null;
            Require(player.Spear.State==SpearState.Anchored && player.Traversal.HasRope &&
                Vector2.Distance(player.Spear.AnchorPosition,target)<1.25f,label+" physical target attached",results);
        }

        private static T GetPrivate<T>(object obj,string field)=>(T)obj.GetType().GetField(field,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(obj);
        private static void SetPrivate(object obj,string field,object value)=>
            obj.GetType().GetField(field,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(obj,value);
        private static void Require(bool condition,string message,List<string> results)
        {
            results.Add((condition?"PASS: ":"FAIL: ")+message);
            if(!condition) throw new InvalidOperationException("[FOUNDRY FULL CHECKS] "+message);
        }
    }
}
