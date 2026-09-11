using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        private sealed class Candidate { public Vector2 p,patrol; public float progress; }

        [CliCommand("foundry_robot_prepare","Import reviewed robot animation atlases and save 3-7 geometry-checked enemy placements for each of the 16 existing stages. Does not change terrain or save the scene.")]
        public static object Prepare()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play before preparing robot encounters.");
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            if(!stage) throw new InvalidOperationException("Open IronFoundry first.");
            var route=stage.GetComponentsInChildren<FoundryCampaignRoute>(true).Single(r=>r.isActiveAndEnabled);
            var maps=stage.GetComponentsInChildren<Tilemap>().Where(m=>m.name=="01_Steel_NoStick" || m.name=="02_Cyan_Stickable").ToArray();
            if(maps.Length!=2) throw new InvalidOperationException("Both physical terrain tilemaps are required.");
            Physics2D.SyncTransforms();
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
            else Undo.RecordObject(campaign,"Place cyber robot encounters");
            float h=1.75f;
            var markers=stage.GetComponentsInChildren<FoundryStageMarker>().Where(m=>!m.exit).Select(m=>m.respawnPosition).ToArray();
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
                    if(Clear(maps,flying,new Vector2(.6f,.7f)*h) && Safe(flying,markers,stage.playerStart.position,h))
                        air.Add(new Candidate{p=flying,patrol=new Vector2(Mathf.Max(minX,flying.x-3*h),Mathf.Min(maxX,flying.x+3*h)),progress=i/(float)samples.Count});
                    if(!Floor(maps,sample+Vector2.up*.5f*h,6*h,out var foot)) continue;
                    if(!Clear(maps,foot,new Vector2(.8f,1.9f)) || !Safe(foot,markers,stage.playerStart.position,h)) continue;
                    if(!Supported(maps,foot, .65f)) continue;
                    if(!FoundryRobotPhysics.BodyFits(foot,new Vector2(.7f,1.7f))) continue;
                    if(ground.Any(c=>Vector2.Distance(c.p,foot)<.6f)) continue;
                    float left=foot.x,right=foot.x;
                    for(int step=1;step<=16;step++)
                    { var p=foot+Vector2.left*(step*.5f); if(p.x<minX || !Supported(maps,p,.45f) || !Clear(maps,p,new Vector2(.8f,1.9f))) break; left=p.x; }
                    for(int step=1;step<=16;step++)
                    { var p=foot+Vector2.right*(step*.5f); if(p.x>maxX || !Supported(maps,p,.45f) || !Clear(maps,p,new Vector2(.8f,1.9f))) break; right=p.x; }
                    ground.Add(new Candidate{p=foot,patrol=new Vector2(left,right),progress=i/(float)samples.Count});
                }
                var kinds=Composition(room.roomNumber,Counts[room.roomNumber-1]);
                for(int i=0;i<kinds.Length;i++)
                {
                    var kind=kinds[i];
                    var pool=kind==FoundryRobotKind.Flyer?air:ground;
                    float wanted=(i+1f)/(kinds.Length+1);
                    var chosen=pool.Where(c=>planned.All(p=>Vector2.Distance(p.position,c.p)>2.3f*h))
                        .OrderBy(c=>Mathf.Abs(c.progress-wanted)).FirstOrDefault();
                    if(chosen==null) throw new InvalidOperationException("Stage "+room.roomNumber+" lacks a safe "+kind+" position. No campaign changes were saved.");
                    planned.Add(new FoundryRobotSpawn{id=$"Stage{room.roomNumber:00}_Robot{i+1:00}_{kind}",stage=room.roomNumber,
                        kind=kind,position=chosen.p,patrolX=chosen.patrol});
                }
            }
            campaign.playerHeight=h;
            campaign.profiles=Enum.GetValues(typeof(FoundryRobotKind)).Cast<FoundryRobotKind>().Select(FoundryRobotProfile.Default).ToArray();
            campaign.spawns=planned.ToArray();
            if(created) AssetDatabase.CreateAsset(campaign,CampaignPath);
            EditorUtility.SetDirty(campaign); AssetDatabase.SaveAssetIfDirty(campaign);
            Directory.CreateDirectory("output/RobotEncounters");
            File.WriteAllLines("output/RobotEncounters/placements.csv",new[]{"stage,id,type,x,y,patrolMin,patrolMax"}.Concat(planned.Select(p=>
                FormattableString.Invariant($"{p.stage},{p.id},{p.kind},{p.position.x:F2},{p.position.y:F2},{p.patrolX.x:F2},{p.patrolX.y:F2}"))));
            return Status();
        }

        private static FoundryRobotKind[] Composition(int stage,int count)
        {
            if(stage==1) return new[]{FoundryRobotKind.Gunner,FoundryRobotKind.Flyer,FoundryRobotKind.Reactor};
            if(stage==2) return new[]{FoundryRobotKind.Gunner,FoundryRobotKind.Shield,FoundryRobotKind.Flyer};
            var order=new[]{FoundryRobotKind.Gunner,FoundryRobotKind.Flyer,FoundryRobotKind.Shield,
                FoundryRobotKind.Leaper,FoundryRobotKind.Reactor,FoundryRobotKind.Gunner,FoundryRobotKind.Flyer};
            return order.Take(count).ToArray();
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
