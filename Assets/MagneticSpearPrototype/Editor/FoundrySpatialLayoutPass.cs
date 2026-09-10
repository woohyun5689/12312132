using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static partial class FoundryMapBuilder
    {
        private const string SpatialPassName="공간 재설계 · 건물 사이 16구역";
        private sealed class SpatialRoom
        {
            public string title,hint;
            public float width,roofHeight,exitFloor;
            public Rect[] masses,hazards=Array.Empty<Rect>();
            public Vector2[] route,landings;
        }
        private static Rect SR(float xmin,float ymin,float xmax,float ymax) => Rect.MinMaxRect(xmin,ymin,xmax,ymax);

        [CliCommand("foundry_refine_spatial_roof_route","Keep room 05's upper crossing close enough to its ceiling; no terrain, shader, or checkpoint changes.")]
        public static object RefineSpatialRoofRoute()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var stage=Object.FindFirstObjectByType<FoundryStageController>();BindFlowAssets(stage);
            var route=stage.GetComponentsInChildren<FoundryCampaignRoute>().Single(r=>r.name==SpatialPassName);
            var section=route.sections.Single(r=>r.roomNumber==5);
            Vector2 origin=new Vector2(stage.routeRoomStartXs[4],stage.routeRoomBaseHeights[4]);
            section.centerline=CreateEarlySpatialRooms()[4].route.Select(p=>p+origin).ToArray();
            var anchors=section.anchors.ToList();var normals=section.anchorNormals.ToList();
            for(float x=36;x<=100;x+=4)
            {
                Vector2 a=magnetic.GetCellCenterWorld(magnetic.WorldToCell(origin+new Vector2(x,124.1f)));
                if(!magnetic.HasTile(magnetic.WorldToCell(a))) throw new InvalidOperationException("상부 천장이 없습니다.");
                if(anchors.Any(p=>Vector2.Distance(p,a)<2)) continue;
                anchors.Add(a);normals.Add(Vector2.down);
            }
            section.anchors=anchors.ToArray();section.anchorNormals=normals.ToArray();EditorUtility.SetDirty(route);
            // The ceiling-crossing room also has an exposed entry-platform side
            // reachable diagonally from its gap. Axial path probes miss this face.
            var crossing=route.sections.Single(r=>r.roomNumber==3);
            Vector2 side=new Vector2(stage.routeRoomStartXs[2]+19.75f,stage.routeRoomBaseHeights[2]+2.25f);
            if(!magnetic.HasTile(magnetic.WorldToCell(side)) || !VideoBodyClear(side+Vector2.right*5))
                throw new InvalidOperationException("횡단 구역의 기존 벽 표면을 확인하세요.");
            if(!crossing.anchors.Any(a=>Vector2.Distance(a,side)<1))
            {
                crossing.anchors=crossing.anchors.Concat(new[]{side}).ToArray();
                crossing.anchorNormals=crossing.anchorNormals.Concat(new[]{Vector2.right}).ToArray();
                RectSprite(route.transform.Find("03 · "+crossing.title),"기존 진입대 옆면 · 창 부착",side+Vector2.right*.27f,new Vector2(.1f,.4f),new Color(.23f,.65f,.60f),5);
            }
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);EditorSceneManager.SaveScene(stage.gameObject.scene);
            return new {refined=true,room=5};
        }

        [CliCommand("foundry_spatial_preflight","Check all hand-authored building masses and routes before modifying the scene.")]
        public static object SpatialPreflight()
        {
            var definitions=CreateEarlySpatialRooms().Concat(CreateLateSpatialRooms()).ToArray();
            var issues=new List<string>();
            for(int n=0;n<definitions.Length;n++)
            {
                var room=definitions[n];
                var rectangles=room.masses.Concat(new[]{SR(0,room.roofHeight,room.width,room.roofHeight+14)}).ToArray();
                Func<Vector2,bool> occupied=p=>rectangles.Any(r=>r.Contains(p));
                foreach(var p in room.landings)
                {
                    if(!occupied(p+Vector2.down*.2f)) issues.Add((n+1)+": unsupported landing "+p);
                    if(rectangles.Any(r=>r.Overlaps(new Rect(p.x-.36f,p.y,.72f,1.75f)))) issues.Add((n+1)+": blocked landing "+p);
                }
                for(int i=1;i<room.route.Length;i++)
                {
                    int steps=Mathf.CeilToInt(Vector2.Distance(room.route[i-1],room.route[i])/.5f);
                    for(int s=0;s<=steps;s++)
                    {
                        Vector2 p=Vector2.Lerp(room.route[i-1],room.route[i],(float)s/steps);
                        if(rectangles.Any(r=>r.Overlaps(new Rect(p-new Vector2(.36f,.875f),new Vector2(.72f,1.75f)))))
                        { issues.Add((n+1)+": route blocked "+p);break; }
                        if(room.hazards.Any(r=>r.Overlaps(new Rect(p-new Vector2(.36f,.875f),new Vector2(.72f,1.75f)))))
                        { issues.Add((n+1)+": route touches hazard "+p);break; }
                    }
                }
            }
            return new { rooms=definitions.Length,landings=definitions.Sum(r=>r.landings.Length),issues };
        }

        [MenuItem("Tools/자기창/실제 맵/공간 비율 · 전체 16구역 재배치")]
        [CliCommand("foundry_apply_spatial_layout","Back up and recompose all sixteen rooms from individually authored building masses, roof gaps and multi-level routes; retain shader values.")]
        public static object ApplySpatialLayout()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var scene=SceneManager.GetActiveScene();
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            var previous=Object.FindFirstObjectByType<FoundryCampaignRoute>();
            if(!stage || !previous || scene.path!=ScenePath) throw new InvalidOperationException("IronFoundry 캠페인 씬이 필요합니다.");
            if(stage.transform.Find(SpatialPassName+" · 적용 중")) throw new InvalidOperationException("이전 적용이 중단됐습니다. 백업과 현재 씬을 확인하세요.");
            if(stage.transform.Find(SpatialPassName)) return new {applied=false,message="공간 설계가 이미 적용됐습니다. 현재 씬을 직접 편집할 수 있습니다."};
            var definitions=CreateEarlySpatialRooms().Concat(CreateLateSpatialRooms()).ToArray();
            var hazardMaterial=previous.GetComponentsInChildren<SpriteRenderer>().Select(r=>r.sharedMaterial)
                .FirstOrDefault(m=>m && m.shader && m.shader.name=="MagneticSpear/Foundry Hazard Grid");
            if(!hazardMaterial) throw new InvalidOperationException("기존 위험 표시 재질을 찾을 수 없습니다.");
            string backup=AssetDatabase.GenerateUniqueAssetPath("Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeSpatialRecomposition.unity");
            if(!EditorSceneManager.SaveScene(scene,backup,true)) throw new IOException("변경 전 씬 백업 실패");
            BindFlowAssets(stage);
            var root=Child(stage.transform,SpatialPassName+" · 적용 중");
            var campaign=root.AddComponent<FoundryCampaignRoute>(); campaign.sceneBackup=backup;
            var sections=new List<FoundryRouteSection>(); var mass=new HashSet<Vector2Int>();
            var origins=new List<Vector2>(); Vector2 origin=Vector2.zero;
            foreach(var room in definitions)
            {
                origins.Add(origin);
                foreach(var r in room.masses.Concat(new[]{SR(0,room.roofHeight,room.width,room.roofHeight+14)}))
                    for(int y=Mathf.RoundToInt(r.yMin+origin.y);y<r.yMax+origin.y;y++)
                        for(int x=Mathf.RoundToInt(r.xMin+origin.x);x<r.xMax+origin.x;x++) mass.Add(new Vector2Int(x,y));
                Vector2 roomOrigin=origin;
                sections.Add(new FoundryRouteSection {roomNumber=sections.Count+1,title=room.title,hint=room.hint,
                    centerline=room.route.Select(p=>p+roomOrigin).ToArray(),safeLandings=room.landings.Select(p=>p+roomOrigin).ToArray()});
                origin+=new Vector2(room.width,room.exitFloor-4);
            }
            campaign.sections=sections.ToArray();
            previous.gameObject.SetActive(false);
            foreach(Transform t in signs) t.gameObject.SetActive(false);
            foreach(Transform t in checkpoints) t.gameObject.SetActive(false);
            foreach(var map in stage.GetComponentsInChildren<Tilemap>()) map.ClearAllTiles();
            var open=new HashSet<Vector2Int>();
            foreach(var cell in mass) foreach(var dir in VideoDirections) if(!mass.Contains(cell+dir)) open.Add(cell+dir);
            PaintVideoMasses(mass,open);
            DrawVideoRims(Child(root.transform,"건물 외곽 · 충돌면 표시").transform,mass,open);
            foreach(var section in sections) RecordSpatialRoom(section,root.transform);
            var hazardRoot=Child(root.transform,"위험 지대 · 낙하 복귀").transform;
            for(int i=0;i<definitions.Length;i++)
            {
                var room=definitions[i]; var o=origins[i];
                foreach(var r in room.hazards) AddSpatialHazard(hazardRoot,(i+1).ToString("00")+" · 하부 위험 구역",r.center+o,r.size,hazardMaterial,true);
                float bottom=room.masses.Min(r=>r.yMin)+o.y-3;
                // Recover beneath each local room; high rooms never allow a long
                // fall through unrelated lower districts before the global kill plane.
                AddSpatialHazard(hazardRoot,"낙하 복귀 · "+(i+1),new Vector2(o.x+room.width*.5f,bottom),new Vector2(room.width,2),hazardMaterial,false);
            }
            int backgrounds=BuildSpatialBackdrop(stage,root.transform,campaign.sections);
            stage.routeRoomStartXs=origins.Select(p=>p.x).ToArray();
            stage.routeRoomBaseHeights=origins.Select(p=>p.y).ToArray();
            stage.routeRoomNames=definitions.Select(r=>r.title).ToArray(); stage.routeRoomHints=definitions.Select(r=>r.hint).ToArray();
            stage.routeRoomTargetSeconds=definitions.Select(r=>Mathf.CeilToInt(r.route.Zip(r.route.Skip(1),(a,b)=>Vector2.Distance(a,b)).Sum()/3.5f+20)).ToArray();
            stage.layoutVersion=Mathf.Max(stage.layoutVersion,5);
            Vector2 first=sections[0].safeLandings[0]; stage.playerStart.position=first;
            if(stage.editorPlayerPreview) {stage.editorPlayerPreview.SetActive(true);stage.editorPlayerPreview.transform.position=first;}
            stage.cameraMinimum=new Vector2(0,mass.Min(p=>p.y)+8); stage.cameraMaximum=new Vector2(origin.x,mass.Max(p=>p.y)-8);
            stage.horizontalLimits=new Vector2(-2,origin.x+2); stage.fallRespawnY=mass.Min(p=>p.y)-8;
            stage.ApplyAuthoredCameraSettings(); stage.stageCamera.transform.position=new Vector3(first.x+6,first.y+7,-10);
            Vector2 end=sections.Last().safeLandings.Last(); Checkpoint(end.x,end.y-.05f,"산업 지구 탈출",true);
            foreach(var map in stage.GetComponentsInChildren<Tilemap>())
            { map.CompressBounds();map.RefreshAllTiles();var collider=map.GetComponent<TilemapCollider2D>();if(collider) collider.ProcessTilemapChanges(); }
            Physics2D.SyncTransforms(); stage.GetComponentInChildren<FoundryBackdropLayers>()?.RefreshPositions();
            stage.GetComponent<PrototypeWorldAuthoring>().RefreshChildren();
            root.name=SpatialPassName;EditorUtility.SetDirty(stage);EditorUtility.SetDirty(campaign);
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene)) {root.name=SpatialPassName+" · 적용 중";throw new IOException("씬 저장 실패. 백업: "+backup);}
            return new {applied=true,rooms=sections.Count,width=origin.x,solidMetreCells=mass.Count,landings=sections.Sum(r=>r.safeLandings.Length),anchors=sections.Sum(r=>r.anchors.Length),backgrounds,backup};
        }

        private static void RecordSpatialRoom(FoundryRouteSection room,Transform parent)
        {
            var root=Child(parent,room.roomNumber.ToString("00")+" · "+room.title).transform;
            var anchors=new List<Vector2>();var normals=new List<Vector2>();
            var samples=new List<Vector2>(room.safeLandings.Select(p=>p+Vector2.up));
            // Include the diagonal entry-side option below room 03's ceiling route.
            if(room.roomNumber==3) samples.Add(room.centerline[0]+new Vector2(20,-6));
            for(int i=1;i<room.centerline.Length;i++)
            {
                Vector2 a=room.centerline[i-1],b=room.centerline[i];int count=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(a,b)/4));
                for(int s=0;s<=count;s++) samples.Add(Vector2.Lerp(a,b,(float)s/count));
                // One marker after a genuine turn, not arrows on every sampled point.
                if(Vector2.Distance(a,b)>12) FlowArrow(a+(b-a).normalized*5,(b-a).normalized);
            }
            foreach(var sample in samples) foreach(var dir in new[]{Vector2.up,Vector2.left,Vector2.right})
            {
                Vector2 p=sample+Vector2.one*.25f;
                for(float d=.5f;d<=17.5f;d+=.5f)
                {
                    var cell=steel.WorldToCell(p+dir*d);
                    if(!steel.HasTile(cell) && !magnetic.HasTile(cell)) continue;
                    if(magnetic.HasTile(cell))
                    {
                        Vector2 anchor=magnetic.GetCellCenterWorld(cell),normal=-dir;bool clear=true;
                        for(float offset=.5f;offset<=5.5f;offset+=.5f) if(SolidAt(anchor+normal*offset)) {clear=false;break;}
                        clear &= VideoBodyClear(anchor+normal*(normal.y!=0 ? 1.3f:.65f));
                        if(clear && !anchors.Any(a=>Vector2.Distance(a,anchor)<2))
                        {
                            anchors.Add(anchor);normals.Add(normal);
                            RectSprite(root,"창 부착 가능 · 표면 각인",anchor+normal*.27f,normal.x==0?new Vector2(.4f,.1f):new Vector2(.1f,.4f),new Color(.23f,.65f,.60f),5);
                        }
                    }
                    break;
                }
            }
            if(anchors.Count==0) throw new InvalidOperationException(room.roomNumber+"구역의 부착 표면 누락");
            room.anchors=anchors.ToArray();room.anchorNormals=normals.ToArray();
            for(int i=0;i<room.safeLandings.Length;i++)
            {
                var p=room.safeLandings[i];Checkpoint(p.x,p.y-.05f,room.roomNumber.ToString("00")+" · 회복 지붕 "+(i+1));
                var marker=checkpoints.GetChild(checkpoints.childCount-1).GetComponent<FoundryStageMarker>();marker.hint=room.hint;
                marker.GetComponent<BoxCollider2D>().size=new Vector2(3,3);
            }
        }

        private static void AddSpatialHazard(Transform parent,string name,Vector2 center,Vector2 size,Material material,bool visible)
        {
            var go=Child(parent,name);go.transform.position=center;
            var box=go.AddComponent<BoxCollider2D>();box.size=size;box.isTrigger=true;go.AddComponent<PrototypeHazard>();
            if(visible) RectSprite(go.transform,"위험 격자",center,size,Color.white,7).sharedMaterial=material;
        }
    }
}
