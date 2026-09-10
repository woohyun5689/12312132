using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static partial class FoundryMapBuilder
    {
        private const string RecoveryFlowName="회복 동선 보강 · 연결 보와 방향 안내";
        private sealed class RecoveryLintel
        {
            public FoundryRouteSection room;
            public int landingIndex;
            public Rect rect;
            public Vector2 landing;
        }

        [CliCommand("foundry_recovery_flow_preview","Read-only plan of attached ceiling lintels at recovery roofs without an exposed 18m standing launch.")]
        public static object PreviewRecoveryFlow()
        {
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            if(!stage) throw new InvalidOperationException("IronFoundry 씬이 필요합니다.");
            BindFlowAssets(stage);
            var route=stage.GetComponentsInChildren<FoundryCampaignRoute>().Single(r=>r.name==SpatialPassName);
            var issues=new List<string>(); var plans=PlanRecoveryLintels(route,issues);
            return new {play=EditorApplication.isPlaying,alreadyApplied=route.transform.Find(RecoveryFlowName)!=null,
                lintels=plans.Select(p=>new {room=p.room.roomNumber,landing=p.landingIndex+1,x=p.landing.x,y=p.landing.y,
                    width=p.rect.width,bottom=p.rect.yMin,top=p.rect.yMax}).ToArray(),issues};
        }

        [MenuItem("Tools/자기창/실제 맵/회복 지붕 · 재출발 동선 보강")]
        [CliCommand("foundry_apply_recovery_flow","Back up and add short building-connected lintels at difficult recovery roofs, refresh exposed target records and place route cues. No camera, shader, player tuning or floor changes.")]
        public static object ApplyRecoveryFlow()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            if(!stage || stage.gameObject.scene.path!=ScenePath) throw new InvalidOperationException("현재 IronFoundry 씬에서 실행하세요.");
            BindFlowAssets(stage);
            var route=stage.GetComponentsInChildren<FoundryCampaignRoute>().Single(r=>r.name==SpatialPassName);
            if(route.transform.Find(RecoveryFlowName+" · 적용 중")) throw new InvalidOperationException("중단된 보강 작업이 있습니다. 백업을 확인하세요.");
            if(route.transform.Find(RecoveryFlowName)) return new {applied=false,message="회복 동선 보강이 이미 적용됐습니다."};
            var issues=new List<string>();var plans=PlanRecoveryLintels(route,issues);
            if(issues.Count>0) throw new InvalidOperationException(string.Join("\n",issues));
            string backup=AssetDatabase.GenerateUniqueAssetPath("Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeRecoveryFlow.unity");
            if(!EditorSceneManager.SaveScene(stage.gameObject.scene,backup,true)) throw new IOException("현재 씬 백업 실패");
            var root=Child(route.transform,RecoveryFlowName+" · 적용 중");
            var tile=AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder+"/Video_SolidInterior.asset");
            if(!tile) throw new InvalidOperationException("기존 건축 지형 타일이 없습니다. 백업: "+backup);
            var touched=new HashSet<Vector3Int>();
            foreach(var plan in plans)
            {
                // An eight-metre local lintel, joined to the existing ceiling.
                // The room's floor, shaft widths and main route are preserved.
                for(int y=Mathf.RoundToInt(plan.rect.yMin*2);y<plan.rect.yMax*2;y++)
                    for(int x=Mathf.RoundToInt(plan.rect.xMin*2);x<plan.rect.xMax*2;x++)
                    {
                        var c=new Vector3Int(x,y,0);steel.SetTile(c,tile);magnetic.SetTile(c,null);touched.Add(c);
                    }
            }
            foreach(var c in touched.ToArray()) foreach(var dir in new[]{Vector3Int.left,Vector3Int.right,Vector3Int.up,Vector3Int.down})
                if(steel.HasTile(c+dir)||magnetic.HasTile(c+dir)) touched.Add(c+dir);
            foreach(var c in touched)
            {
                bool exposed=!RecoverySolid(c+Vector3Int.down)||!RecoverySolid(c+Vector3Int.left)||!RecoverySolid(c+Vector3Int.right);
                if(exposed) {steel.SetTile(c,null);magnetic.SetTile(c,tile);}
                else {magnetic.SetTile(c,null);steel.SetTile(c,tile);}
            }
            // Remove only hidden portions of old outline strokes. Otherwise an
            // old ceiling edge would still appear through its newly joined lintel.
            ClipRecoveryOutlines(route.transform.Find("건물 외곽 · 충돌면 표시"),root.transform,plans.Select(p=>p.rect).ToArray());
            int hiddenMarks=0,removedTargets=0;
            foreach(var section in route.sections)
            {
                var points=new List<Vector2>();var normals=new List<Vector2>();
                for(int i=0;i<section.anchors.Length;i++)
                {
                    var a=section.anchors[i];var normal=section.anchorNormals[i];
                    if(!magnetic.HasTile(magnetic.WorldToCell(a)) || SolidAt(a+normal*.65f) ||
                        !VideoBodyClear(a+normal*(Mathf.Abs(normal.y)>.5f?1.3f:.65f))) {removedTargets++;continue;}
                    points.Add(a);normals.Add(normal);
                }
                var oldMarks=route.transform.Find(section.roomNumber.ToString("00")+" · "+section.title);
                if(oldMarks) foreach(var mark in oldMarks.GetComponentsInChildren<SpriteRenderer>())
                    if(SolidAt(mark.bounds.center)) {mark.gameObject.SetActive(false);hiddenMarks++;}
                foreach(var plan in plans.Where(p=>p.room==section))
                {
                    var detail=Child(root.transform,section.roomNumber.ToString("00")+" · 회복 지붕 "+(plan.landingIndex+1)+" · 기존 천장 연결 보").transform;
                    // Side and underside trim only: the top is joined inside the
                    // existing structure, not a new floating anchor/platform.
                    RectSprite(detail,"아랫면 · 창 부착",new Vector2(plan.rect.center.x,plan.rect.yMin),new Vector2(plan.rect.width,.09f),new Color(.12f,.19f,.19f),3);
                    foreach(float x in new[]{plan.rect.xMin,plan.rect.xMax})
                        RectSprite(detail,"옆면 · 창 부착",new Vector2(x,plan.rect.center.y),new Vector2(.09f,plan.rect.height),new Color(.12f,.19f,.19f),3);
                    foreach(float offset in new[]{-2f,0f,2f})
                    {
                        Vector2 a=magnetic.GetCellCenterWorld(magnetic.WorldToCell(new Vector2(plan.landing.x+offset,plan.rect.yMin+.1f)));
                        if(!points.Any(p=>Vector2.Distance(p,a)<1)) {points.Add(a);normals.Add(Vector2.down);}
                        RectSprite(detail,"창 부착 가능 · 회복 지붕 위 각인",a+Vector2.down*.27f,new Vector2(.4f,.1f),new Color(.23f,.65f,.60f),5);
                    }
                }
                section.anchors=points.ToArray();section.anchorNormals=normals.ToArray();
            }
            AddRecoveryCourtyardAnchor(stage,route,root.transform);
            int cues=AddRecoveryRouteCues(stage,route,root.transform);
            foreach(var map in new[]{steel,magnetic})
            {map.CompressBounds();map.RefreshAllTiles();var collider=map.GetComponent<TilemapCollider2D>();if(collider) collider.ProcessTilemapChanges();}
            Physics2D.SyncTransforms();stage.GetComponent<PrototypeWorldAuthoring>()?.RefreshChildren();
            root.name=RecoveryFlowName;EditorUtility.SetDirty(route);EditorUtility.SetDirty(stage);
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            if(!EditorSceneManager.SaveScene(stage.gameObject.scene)) {root.name=RecoveryFlowName+" · 적용 중";throw new IOException("저장 실패. 백업: "+backup);}
            return new {applied=true,lintels=plans.Count,roomNumbers=plans.Select(p=>p.room.roomNumber).Distinct().ToArray(),cues,removedTargets,hiddenMarks,backup};
        }

        private static bool RecoverySolid(Vector3Int c)=>steel.HasTile(c)||magnetic.HasTile(c);

        [CliCommand("foundry_refine_courtyard_exit","Record the existing high wall face above room 12's low recovery pier and show its upward exit direction; no terrain or tuning changes.")]
        public static object RefineCourtyardExit()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var stage=Object.FindFirstObjectByType<FoundryStageController>();BindFlowAssets(stage);
            var route=stage.GetComponentsInChildren<FoundryCampaignRoute>().Single(r=>r.name==SpatialPassName);
            var root=route.transform.Find(RecoveryFlowName);
            if(!root) throw new InvalidOperationException("먼저 회복 동선 보강을 적용하세요.");
            bool added=AddRecoveryCourtyardAnchor(stage,route,root);
            EditorUtility.SetDirty(route);EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            if(!EditorSceneManager.SaveScene(stage.gameObject.scene)) throw new IOException("중정 안내 저장 실패");
            return new {added,room=12};
        }

        private static bool AddRecoveryCourtyardAnchor(FoundryStageController stage,FoundryCampaignRoute route,Transform parent)
        {
            const string name="12 · 낮은 중정 · 위쪽 벽으로 재출발";
            if(parent.Find(name)) return false;
            Vector2 origin=new Vector2(stage.routeRoomStartXs[11],stage.routeRoomBaseHeights[11]);
            var room=route.sections.Single(s=>s.roomNumber==12);
            Vector2 anchor=origin+new Vector2(84.25f,16.25f);
            if(!magnetic.HasTile(magnetic.WorldToCell(anchor)) || !VideoBodyClear(anchor+Vector2.left*5))
                throw new InvalidOperationException("중정의 기존 위쪽 벽 표면을 확인하세요.");
            if(!room.anchors.Any(p=>Vector2.Distance(p,anchor)<1))
            {
                room.anchors=room.anchors.Concat(new[]{anchor}).ToArray();
                room.anchorNormals=room.anchorNormals.Concat(new[]{Vector2.left}).ToArray();
            }
            var detail=Child(parent,name).transform;
            RectSprite(detail,"위쪽 벽 · 창 부착 각인",anchor+Vector2.left*.27f,new Vector2(.1f,.6f),new Color(.23f,.65f,.60f),5);
            Transform oldSigns=signs;
            try {signs=detail;FlowArrow(origin+CP(76,10),new Vector2(1,1).normalized);}
            finally {signs=oldSigns;}
            return true;
        }
        private static bool RecoveryClearShot(Vector2 from,Vector2 exposed)
        {
            int steps=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(from,exposed)/.2f));
            for(int s=1;s<steps;s++) if(SolidAt(Vector2.Lerp(from,exposed,(float)s/steps))) return false;
            return true;
        }
        private static bool RecoveryStandingShot(FoundryRouteSection room,Vector2 feet)
        {
            Vector2 center=feet+Vector2.up*.875f;
            for(int i=0;i<room.anchors.Length;i++)
            {
                var a=room.anchors[i];var n=room.anchorNormals[i];
                if(Vector2.Distance(center,a)<=18 && magnetic.HasTile(magnetic.WorldToCell(a)) &&
                    !SolidAt(a+n*.65f) && RecoveryClearShot(center,a+n*.35f)) return true;
            }
            return false;
        }
        private static List<RecoveryLintel> PlanRecoveryLintels(FoundryCampaignRoute route,List<string> issues)
        {
            var plans=new List<RecoveryLintel>();var movers=route.GetComponentsInChildren<FoundryStageMotion2D>();
            foreach(var room in route.sections) for(int index=0;index<room.safeLandings.Length;index++)
            {
                var p=room.safeLandings[index];
                // The last short stepping roof had only a low horizontal wall
                // target. Give it an overhead exit as well, not just a point ray.
                bool finalLowRoof=room.roomNumber==16 && index==4 && !room.anchors.Where((a,i)=>room.anchorNormals[i].y<-.9f)
                    .Any(a=>Vector2.Distance(p+Vector2.up*.875f,a)<=18 && RecoveryClearShot(p+Vector2.up*.875f,a+Vector2.down*.35f));
                if(RecoveryStandingShot(room,p) && !finalLowRoof) continue;
                float bottom=Mathf.Round(p.y-.05f)+16;
                float ceiling=float.NaN;
                for(float y=bottom;y<=bottom+20;y+=.5f)
                    if(SolidAt(new Vector2(p.x,y+.1f))) {ceiling=y;break;}
                if(float.IsNaN(ceiling) || ceiling<=bottom)
                {issues.Add(room.roomNumber+": existing ceiling not suitable at "+p);continue;}
                Rect rect=SR(p.x-4,bottom,p.x+4,ceiling+.5f);
                bool attached=true;
                for(float x=rect.xMin+.25f;x<rect.xMax;x+=.5f)
                    if(!SolidAt(new Vector2(x,ceiling+.25f))) attached=false;
                if(!attached) {issues.Add(room.roomNumber+": lintel would not join whole existing ceiling at "+p);continue;}
                foreach(var section in route.sections) for(int i=1;i<section.centerline.Length;i++)
                {
                    var a=section.centerline[i-1];var b=section.centerline[i];
                    if(Mathf.Max(a.x,b.x)+1<rect.xMin || Mathf.Min(a.x,b.x)-1>rect.xMax) continue;
                    int count=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(a,b)/.5f));
                    for(int s=0;s<=count;s++)
                    {
                        var c=Vector2.Lerp(a,b,(float)s/count);
                        if(!rect.Overlaps(new Rect(c-new Vector2(.46f,.975f),new Vector2(.92f,1.95f)))) continue;
                        issues.Add(room.roomNumber+": lintel touches route near "+c);break;
                    }
                }
                foreach(var mover in movers)
                {
                    var size=mover.GetComponent<BoxCollider2D>().size+new Vector2(.4f,.4f);
                    var a=mover.motionStart;var b=mover.motionEnd;
                    Rect sweep=SR(Mathf.Min(a.x,b.x)-size.x*.5f,Mathf.Min(a.y,b.y)-size.y*.5f,
                        Mathf.Max(a.x,b.x)+size.x*.5f,Mathf.Max(a.y,b.y)+size.y*.5f);
                    if(rect.Overlaps(sweep)) issues.Add(room.roomNumber+": lintel touches moving device "+mover.name);
                }
                plans.Add(new RecoveryLintel {room=room,landingIndex=index,landing=p,rect=rect});
            }
            return plans;
        }

        private static void ClipRecoveryOutlines(Transform oldRoot,Transform newRoot,Rect[] filled)
        {
            if(!oldRoot) return;
            foreach(var renderer in oldRoot.GetComponentsInChildren<SpriteRenderer>())
            {
                var bounds=renderer.bounds;bool horizontal=bounds.size.x>bounds.size.y;
                float fixedAxis=horizontal?bounds.center.y:bounds.center.x;
                var cuts=filled.Where(r=>horizontal?fixedAxis>=r.yMin-.01f&&fixedAxis<=r.yMax+.01f:fixedAxis>=r.xMin-.01f&&fixedAxis<=r.xMax+.01f).ToArray();
                var intervals=new List<Vector2>{horizontal?new Vector2(bounds.min.x,bounds.max.x):new Vector2(bounds.min.y,bounds.max.y)};
                bool changed=false;
                foreach(var r in cuts)
                {
                    float lo=horizontal?r.xMin:r.yMin,hi=horizontal?r.xMax:r.yMax;var next=new List<Vector2>();
                    foreach(var span in intervals)
                    {
                        if(hi<=span.x||lo>=span.y) {next.Add(span);continue;}
                        changed=true;if(lo>span.x) next.Add(new Vector2(span.x,lo));if(hi<span.y) next.Add(new Vector2(hi,span.y));
                    }
                    intervals=next;
                }
                if(!changed) continue;
                renderer.gameObject.SetActive(false);
                foreach(var span in intervals.Where(s=>s.y-s.x>.1f))
                {
                    Vector2 center=horizontal?new Vector2((span.x+span.y)*.5f,fixedAxis):new Vector2(fixedAxis,(span.x+span.y)*.5f);
                    var size=horizontal?new Vector2(span.y-span.x,bounds.size.y):new Vector2(bounds.size.x,span.y-span.x);
                    var copy=RectSprite(newRoot,"기존 건물 테두리 · 연결부 제외",center,size,renderer.color,renderer.sortingOrder);
                    copy.sharedMaterial=renderer.sharedMaterial;copy.sortingLayerID=renderer.sortingLayerID;
                }
            }
        }

        private static int AddRecoveryRouteCues(FoundryStageController stage,FoundryCampaignRoute route,Transform parent)
        {
            var cueRoot=Child(parent,"다음 이동 · 지붕과 방향 전환 안내").transform;
            Transform originalSigns=signs;signs=cueRoot;int count=0;
            try
            {
                Action<int,Vector2,Vector2> add=(number,local,direction)=>
                {
                    Vector2 p=local+new Vector2(stage.routeRoomStartXs[number-1],stage.routeRoomBaseHeights[number-1]);
                    if(!VideoBodyClear(p)) throw new InvalidOperationException(number+": 안내 위치가 지형 안입니다: "+p);
                    FlowArrow(p,direction);count++;
                };
                add(5,CP(52,72),Vector2.left);add(5,CP(60,106),Vector2.right);
                add(11,CP(72,66),Vector2.left);add(11,CP(56,106),Vector2.right);add(11,CP(112,106),Vector2.right);
                add(13,CP(68,22),Vector2.down);add(14,CP(108,38),Vector2.down);
                add(15,CP(72,52),Vector2.up);add(15,CP(72,72),Vector2.up);add(15,CP(120,68),Vector2.down);
                add(16,CP(120,36),Vector2.up);
                add(16,CP(140,54),Vector2.right);add(16,CP(164,55),Vector2.right);add(16,CP(182,51),Vector2.right);add(16,CP(212,54),Vector2.right);add(16,CP(232,53),Vector2.right);
            }
            finally {signs=originalSigns;}
            return count;
        }
    }
}
