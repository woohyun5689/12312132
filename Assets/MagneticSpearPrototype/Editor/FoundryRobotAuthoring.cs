using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object=UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryRobotAuthoring
    {
        public const string Root="Assets/MagneticSpearPrototype/Resources/FoundryRobots";
        public const string CampaignPath=Root+"/Campaign.asset";
        private static readonly int[] Counts={3,3,4,4,4,5,5,5,5,6,6,6,6,7,7,7};
        public const float DoorClearanceH=3f;
        public const float SpawnSeparationH=2f;
        private sealed class Candidate { public Vector2 p,patrol; public float progress; }

        [CliCommand("foundry_robot_prepare","Import reviewed robot atlases and save 3-7 door-safe enemy placements per stage, preserving existing combat profiles. Does not save the scene.")]
        public static object Prepare() => PrepareEncounters(true);

        [CliCommand("foundry_robot_relayout","Save 83 geometry-checked enemies including 19 flyers, keeping door artwork and both approaches clear. Preserves combat settings and backs up the campaign; does not save the scene.")]
        public static object Relayout() => PrepareEncounters(false);

        public static object RestorePreviousLayout(string backupPath)
        {
            var previous=new Dictionary<string,Vector2>();
            var pattern=@"(?m)^  - id: ([^\r\n]+)\r?\n    stage: \d+\r?\n    kind: \d+\r?\n    position: \{x: ([^,]+), y: ([^}]+)\}";
            foreach(Match match in Regex.Matches(File.ReadAllText(backupPath),pattern))
                previous.Add(match.Groups[1].Value,new Vector2(float.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture),
                    float.Parse(match.Groups[3].Value,CultureInfo.InvariantCulture)));
            if(previous.Count!=Counts.Sum()) throw new InvalidOperationException("The position backup must contain the original 83 robots.");
            return PrepareEncounters(false,previous);
        }

        private static object PrepareEncounters(bool importAtlases,Dictionary<string,Vector2> previous=null)
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play before preparing robot encounters.");
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            if(!stage) throw new InvalidOperationException("Open IronFoundry first.");
            var route=stage.GetComponentsInChildren<FoundryCampaignRoute>(true).Single(r=>r.isActiveAndEnabled);
            var maps=stage.GetComponentsInChildren<Tilemap>().Where(m=>m.name=="01_Steel_NoStick" || m.name=="02_Cyan_Stickable").ToArray();
            if(maps.Length!=2) throw new InvalidOperationException("Both physical terrain tilemaps are required.");
            Physics2D.SyncTransforms();
            if(importAtlases)
            foreach(var kind in Enum.GetValues(typeof(FoundryRobotKind)).Cast<FoundryRobotKind>())
            foreach(string motion in new[]{"walk","attack"})
            {
                string path=Root+"/"+kind+"_"+motion+".png";
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                var importer=(TextureImporter)AssetImporter.GetAtPath(path);
                if(!importer) throw new InvalidOperationException("Missing sprite atlas: "+path);
                importer.textureType=TextureImporterType.Default; importer.alphaIsTransparency=true;
                importer.filterMode=FilterMode.Point; importer.mipmapEnabled=false;
                importer.npotScale=TextureImporterNPOTScale.None; importer.maxTextureSize=2048;
                importer.textureCompression=TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            var campaign=AssetDatabase.LoadAssetAtPath<FoundryRobotCampaign>(CampaignPath);
            bool created=!campaign;
            if(created) campaign=ScriptableObject.CreateInstance<FoundryRobotCampaign>();
            float h=created?1.75f:campaign.playerHeight;
            var markers=stage.GetComponentsInChildren<FoundryStageMarker>().Where(m=>!m.exit).Select(m=>m.respawnPosition).ToArray();
            var gates=stage.GetComponentsInChildren<FoundryStageGate2D>().Where(g=>g.isActiveAndEnabled).ToArray();
            if(gates.Length==0) throw new InvalidOperationException("Stage doors are required to validate encounter placement.");
            var groundSize=new Vector2(1.2f,2.1f)*(h/1.75f);
            var airSize=new Vector2(.6f,.8f)*h;
            var planned=new List<FoundryRobotSpawn>();
            var rooms=route.sections.OrderBy(s=>s.roomNumber).ToArray();
            foreach(var room in rooms)
            {
                float minX=stage.routeRoomStartXs[room.roomNumber-1]+1;
                float maxX=room.roomNumber<rooms.Length?stage.routeRoomStartXs[room.roomNumber]-1:room.centerline.Max(p=>p.x)-1;
                var samples=Sample(room.centerline);
                var ground=new List<Candidate>(); var air=new List<Candidate>();
                for(int i=0;i<samples.Count;i++)
                {
                    var sample=samples[i];
                    if(sample.x<minX || sample.x>maxX) continue;
                    var flying=sample+Vector2.up*.7f*h;
                    var airFoot=flying-Vector2.up*.12f*h;
                    if(Clear(maps,airFoot,airSize) && FoundryRobotPhysics.BodyFits(airFoot,airSize) &&
                        Safe(flying,markers,stage.playerStart.position,h) && DoorSafe(airFoot,airSize,room.roomNumber,gates,h))
                        air.Add(new Candidate{p=flying,patrol=Patrol(flying,airSize,false,3*h),progress=i/(float)samples.Count});
                    if(!Floor(maps,sample+Vector2.up*.5f*h,6*h,out var foot)) continue;
                    if(!Clear(maps,foot,groundSize) || !Safe(foot,markers,stage.playerStart.position,h) ||
                        !DoorSafe(foot,groundSize,room.roomNumber,gates,h)) continue;
                    if(!Supported(maps,foot, .65f)) continue;
                    if(!FoundryRobotPhysics.BodyFits(foot,groundSize)) continue;
                    if(ground.Any(c=>Vector2.Distance(c.p,foot)<.6f)) continue;
                    ground.Add(new Candidate{p=foot,patrol=Patrol(foot,groundSize,true,8f),progress=i/(float)samples.Count});
                }
                Vector2 Patrol(Vector2 origin,Vector2 size,bool grounded,float distance)
                {
                    float left=origin.x,right=origin.x;
                    for(int side=-1;side<=1;side+=2)
                    for(float offset=.25f;offset<=distance;offset+=.25f)
                    {
                        var p=origin+Vector2.right*(side*offset);
                        var testFoot=grounded?p:p-Vector2.up*.12f*h;
                        if(p.x<minX || p.x>maxX || (grounded && !Supported(maps,p,.65f)) ||
                            !Clear(maps,testFoot,size) || !FoundryRobotPhysics.BodyFits(testFoot,size) ||
                            !DoorSafe(testFoot,size,room.roomNumber,gates,h)) break;
                        if(side<0) left=p.x; else right=p.x;
                    }
                    return new Vector2(left,right);
                }
                var kinds=Composition(room.roomNumber,Counts[room.roomNumber-1]);
                // Reserve the limited supported platforms before placing flyers.
                foreach(int i in Enumerable.Range(0,kinds.Length).OrderBy(i=>kinds[i]==FoundryRobotKind.Flyer?1:0))
                {
                    var kind=kinds[i];
                    string id=$"Stage{room.roomNumber:00}_Robot{i+1:00}_{kind}";
                    var pool=kind==FoundryRobotKind.Flyer?air:ground;
                    float wanted=(i+1f)/(kinds.Length+1);
                    Vector2 preferred=default;
                    bool restore=previous!=null && previous.TryGetValue(id,out preferred);
                    if(previous!=null && !restore) throw new InvalidOperationException("Missing original robot: "+id);
                    if(restore)
                    {
                        bool flying=kind==FoundryRobotKind.Flyer;
                        var size=flying?airSize:groundSize;
                        var foot=flying?preferred-Vector2.up*.12f*h:preferred;
                        if(preferred.x>=minX && preferred.x<=maxX && Clear(maps,foot,size) &&
                            FoundryRobotPhysics.BodyFits(foot,size) && (flying || Supported(maps,foot,.65f)) &&
                            DoorSafe(foot,size,room.roomNumber,gates,h))
                            pool.Add(new Candidate{p=preferred,patrol=Patrol(preferred,size,!flying,flying?3*h:8f),progress=wanted});
                    }
                    // Restoring an old layout should not impose the later crowd-spacing preference.
                    // Keep enough room to avoid overlapping bodies; still enforce all door boundaries.
                    float separation=(restore?.8f:SpawnSeparationH)*h;
                    var eligible=pool.Where(c=>planned.All(p=>Vector2.Distance(p.position,c.p)>separation));
                    var chosen=restore?eligible.OrderBy(c=>(c.p-preferred).sqrMagnitude).FirstOrDefault():
                        eligible.OrderBy(c=>Mathf.Abs(c.progress-wanted)).FirstOrDefault();
                    if(chosen==null) throw new InvalidOperationException("Stage "+room.roomNumber+" lacks a safe "+kind+" position. No campaign changes were saved.");
                    planned.Add(new FoundryRobotSpawn{id=id,stage=room.roomNumber,
                        kind=kind,position=chosen.p,patrolX=chosen.patrol});
                }
            }
            if(planned.Any(s=>!DoorSafe(s,s.position,s.patrolX,gates,h)))
                throw new InvalidOperationException("A planned body or patrol violates door clearance. No campaign changes were saved.");
            if(!created)
            {
                Directory.CreateDirectory("output/RobotEncounters");
                File.Copy(CampaignPath,"output/RobotEncounters/Campaign.before-relayout_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".asset",false);
                Undo.RecordObject(campaign,"Place door-safe robot encounters");
            }
            campaign.playerHeight=h;
            if(created) campaign.profiles=Enum.GetValues(typeof(FoundryRobotKind)).Cast<FoundryRobotKind>().Select(FoundryRobotProfile.Default).ToArray();
            campaign.spawns=planned.OrderBy(s=>s.stage).ThenBy(s=>s.id).ToArray();
            if(created) AssetDatabase.CreateAsset(campaign,CampaignPath);
            EditorUtility.SetDirty(campaign); AssetDatabase.SaveAssetIfDirty(campaign);
            Directory.CreateDirectory("output/RobotEncounters");
            File.WriteAllLines("output/RobotEncounters/placements.csv",new[]{"stage,id,type,x,y,patrolMin,patrolMax"}.Concat(planned.Select(p=>
                FormattableString.Invariant($"{p.stage},{p.id},{p.kind},{p.position.x:F2},{p.position.y:F2},{p.patrolX.x:F2},{p.patrolX.y:F2}"))));
            if(previous!=null)
            {
                int exact=planned.Count(p=>(p.position-previous[p.id]).sqrMagnitude<.000001f);
                File.WriteAllLines("output/RobotEncounters/position-restore.txt",new[]{
                    "Saved: "+planned.Count,"Original positions kept: "+exact,"Adjusted for current placement constraints: "+(planned.Count-exact),
                    "Door and patrol boundaries enforced during placement; no tests run."}.Concat(planned.Where(p=>(p.position-previous[p.id]).sqrMagnitude>=.000001f)
                    .Select(p=>FormattableString.Invariant($"{p.id}: {previous[p.id]} -> {p.position}"))));
            }
            return Status();
        }

        private static FoundryRobotKind[] Composition(int stage,int count)
        {
            var order=new[]{FoundryRobotKind.Gunner,FoundryRobotKind.Flyer,FoundryRobotKind.Shield,
                FoundryRobotKind.Leaper,FoundryRobotKind.Reactor,FoundryRobotKind.Gunner,FoundryRobotKind.Flyer};
            var original=stage==1?new[]{FoundryRobotKind.Gunner,FoundryRobotKind.Flyer,FoundryRobotKind.Reactor}:
                stage==2?new[]{FoundryRobotKind.Gunner,FoundryRobotKind.Shield,FoundryRobotKind.Flyer}:order.Take(count).ToArray();
            return original;
        }

        // Check the full body against artwork, not just the narrower blocker.
        // Three player heights on either side also covers left-facing doors.
        public static bool DoorSafe(Vector2 foot,Vector2 size,int robotStage,FoundryStageGate2D[] gates,float h)
        {
            foreach(var gate in gates)
            {
                var bounds=gate.closedRenderer?gate.closedRenderer.bounds:gate.GetComponent<BoxCollider2D>().bounds;
                float left=foot.x-size.x*.5f,right=foot.x+size.x*.5f;
                if(right>=bounds.min.x-DoorClearanceH*h && left<=bounds.max.x+DoorClearanceH*h &&
                    foot.y+size.y>=bounds.min.y-.5f*h && foot.y<=bounds.max.y+.5f*h) return false;
                // A robot required to open a door must stay on the checkpoint side.
                if(gate.requiredRobotStage!=robotStage || !gate.requiredCheckpoint) continue;
                bool exitsRight=gate.transform.position.x>=gate.requiredCheckpoint.respawnPosition.x;
                if(exitsRight?right>=bounds.min.x-DoorClearanceH*h:left<=bounds.max.x+DoorClearanceH*h) return false;
            }
            return true;
        }

        public static bool DoorSafe(FoundryRobotSpawn spawn,Vector2 position,Vector2 patrol,FoundryStageGate2D[] gates,float h)
        {
            var size=FoundryRobotGeometry.HurtboxSize(spawn.kind,h);
            // Include the flyer's idle bob below and above its base position.
            if(spawn.kind==FoundryRobotKind.Flyer) { position.y-=.12f*h;size.y+=.24f*h; }
            var sweepSize=new Vector2(patrol.y-patrol.x+size.x,size.y);
            return DoorSafe(new Vector2((patrol.x+patrol.y)*.5f,position.y),sweepSize,spawn.stage,gates,h);
        }
        private static bool Safe(Vector2 p,Vector2[] checkpoints,Vector2 start,float h) =>
            Vector2.Distance(p,start)>6*h && checkpoints.All(c=>Vector2.Distance(c,p)>3*h);

        private static List<Vector2> Sample(Vector2[] line)
        {
            var points=new List<Vector2>();
            for(int i=1;i<line.Length;i++)
            { int n=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(line[i-1],line[i]))); for(int j=0;j<n;j++) points.Add(Vector2.Lerp(line[i-1],line[i],j/(float)n)); }
            return points;
        }
        private static bool Solid(Tilemap[] maps,Vector2 p) => maps.Any(m=>m.HasTile(m.WorldToCell(p)));
        private static bool Supported(Tilemap[] maps,Vector2 p,float half) =>
            Solid(maps,p+new Vector2(-half,-.08f)) && Solid(maps,p+new Vector2(half,-.08f));
        private static bool Clear(Tilemap[] maps,Vector2 foot,Vector2 size)
        {
            var min=foot+new Vector2(-size.x*.5f,.03f); var max=foot+new Vector2(size.x*.5f,size.y);
            foreach(var map in maps)
            {
                var lo=map.WorldToCell(min); var hi=map.WorldToCell(max);
                for(int x=lo.x;x<=hi.x;x++) for(int y=lo.y;y<=hi.y;y++) if(map.HasTile(new Vector3Int(x,y,0))) return false;
            }
            return true;
        }
        private static bool Floor(Tilemap[] maps,Vector2 origin,float depth,out Vector2 foot)
        {
            for(float drop=0;drop<=depth;drop+=.25f)
            {
                var p=origin+Vector2.down*drop;
                foreach(var map in maps)
                {
                    var cell=map.WorldToCell(p);
                    if(!map.HasTile(cell) || map.HasTile(cell+Vector3Int.up)) continue;
                    foot=new Vector2(p.x,map.CellToWorld(cell+Vector3Int.up).y+.04f); return true;
                }
            }
            foot=default; return false;
        }

        [CliCommand("foundry_robot_placement_checks","Validate saved encounter counts, door clearance, full patrol corridors, supporting floors and spawn separation without entering Play or changing the scene.")]
        public static object CheckPlacements()
        {
            var campaign=AssetDatabase.LoadAssetAtPath<FoundryRobotCampaign>(CampaignPath);
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            if(!campaign || !stage) throw new InvalidOperationException("Open the authored foundry scene first.");
            var gates=stage.GetComponentsInChildren<FoundryStageGate2D>().Where(g=>g.isActiveAndEnabled).ToArray();
            float h=campaign.playerHeight;
            var failures=new List<string>();
            if(gates.Length==0) failures.Add("No active doors were found.");
            if(campaign.spawns.Length!=Counts.Sum()) failures.Add("Unexpected total encounter count.");
            if(campaign.spawns.Count(s=>s.kind==FoundryRobotKind.Flyer)!=19) failures.Add("Expected 19 flyers.");
            if(campaign.spawns.Select(s=>s.id).Distinct().Count()!=campaign.spawns.Length) failures.Add("Duplicate spawn IDs.");
            for(int i=0;i<Counts.Length;i++)
                if(campaign.spawns.Count(s=>s.stage==i+1)!=Counts[i]) failures.Add("Unexpected count for stage "+(i+1));
            Physics2D.SyncTransforms();
            foreach(var spawn in campaign.spawns)
            {
                if(spawn.patrolX.x>spawn.position.x || spawn.patrolX.y<spawn.position.x)
                    failures.Add(spawn.id+": spawn is outside its patrol.");
                if(!DoorSafe(spawn,spawn.position,spawn.patrolX,gates,h)) failures.Add(spawn.id+": door clearance.");
                var size=FoundryRobotGeometry.HurtboxSize(spawn.kind,h);
                bool flyer=spawn.kind==FoundryRobotKind.Flyer;
                if(flyer) size.y+=.24f*h;
                int steps=Mathf.Max(1,Mathf.CeilToInt((spawn.patrolX.y-spawn.patrolX.x)/.25f));
                for(int step=0;step<=steps;step++)
                {
                    var foot=new Vector2(Mathf.Lerp(spawn.patrolX.x,spawn.patrolX.y,step/(float)steps),spawn.position.y);
                    if(flyer) foot.y-=.12f*h;
                    if(!FoundryRobotPhysics.BodyFits(foot,size))
                    { failures.Add(spawn.id+": patrol intersects world geometry.");break; }
                    if(!flyer && (!FoundryRobotPhysics.WorldRay(foot+Vector2.up*.15f,Vector2.down,.5f,out var hit) || hit.normal.y<.6f))
                    { failures.Add(spawn.id+": patrol has no supporting floor.");break; }
                }
            }
            for(int i=0;i<campaign.spawns.Length;i++)
            for(int j=i+1;j<campaign.spawns.Length;j++)
                if(Vector2.Distance(campaign.spawns[i].position,campaign.spawns[j].position)<=SpawnSeparationH*h)
                    failures.Add(campaign.spawns[i].id+" / "+campaign.spawns[j].id+": spawn spacing.");
            Directory.CreateDirectory("output/RobotEncounters");
            File.WriteAllLines("output/RobotEncounters/placement-checks.txt",new[]{failures.Count==0?"PASS":"FAIL",
                "Spawns: "+campaign.spawns.Length,"Flyers: "+campaign.spawns.Count(s=>s.kind==FoundryRobotKind.Flyer),
                "Doors: "+gates.Length,"Door clearance: "+DoorClearanceH*h+" world units on both sides"}.Concat(failures));
            return new {passed=failures.Count==0,total=campaign.spawns.Length,flyers=campaign.spawns.Count(s=>s.kind==FoundryRobotKind.Flyer),doors=gates.Length,failures};
        }

        [CliCommand("foundry_robot_status","Report saved robot counts and all five combat profiles, plus runtime instances.")]
        public static object Status()
        {
            var data=AssetDatabase.LoadAssetAtPath<FoundryRobotCampaign>(CampaignPath);
            return new {asset=CampaignPath,exists=(bool)data,total=data?data.spawns.Length:0,
                stages=data?data.spawns.GroupBy(s=>s.stage).Select(g=>new{stage=g.Key,count=g.Count(),types=g.Select(s=>s.kind.ToString()).ToArray()}).ToArray():null,
                runtime=Object.FindObjectsByType<FoundryRobotEnemy>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length};
        }
    }
}
