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
        private const string VideoPassName = "영상 분석 적용 · 16구역 건축 지형";
        private const string VideoPending = VideoPassName + " · 적용 중";
        private static readonly Vector2Int[] VideoDirections = { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left };

        [MenuItem("Tools/자기창/실제 맵/플레이 영상 기반 · 전체 건축 지형 적용")]
        [CliCommand("foundry_apply_video_architecture", "Back up the current authored scene, then recompose all 16 rooms as thick rectilinear architecture with wall and ceiling spear surfaces.")]
        public static object ApplyVideoArchitecture()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var scene = SceneManager.GetActiveScene();
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var previousRoute = Object.FindFirstObjectByType<FoundryCampaignRoute>();
            if (!stage || !previousRoute || scene.path != ScenePath) throw new InvalidOperationException("현재 IronFoundry 캠페인 씬이 필요합니다.");
            if (stage.transform.Find(VideoPending)) throw new InvalidOperationException("중단된 적용이 있습니다. 자동 재실행하지 말고 백업을 확인하세요.");
            if (stage.transform.Find(VideoPassName)) return new { applied = false, message = "이미 적용됐습니다. 씬의 타일맵을 직접 편집하세요." };
            if (previousRoute.sections.Length != 15) throw new InvalidOperationException("기존 02~16구역 설계 기록이 필요합니다.");
            string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeVideoArchitecture.unity");
            if (!EditorSceneManager.SaveScene(scene, backup, true)) throw new IOException("현재 씬 백업 실패");
            BindFlowAssets(stage);
            var root = Child(stage.transform, VideoPending);
            var route = root.AddComponent<FoundryCampaignRoute>(); route.sceneBackup = backup;
            var sections = new List<FoundryRouteSection>();
            sections.Add(new FoundryRouteSection {
                roomNumber = 1, title = "산업 지구 · 벽과 천장 진입", hint = "작은 청록 표시가 있는 벽과 천장에 창을 연결하세요. 붉은 바닥 위는 천장을 이용해 통과합니다.",
                centerline = new[] { CP(8,16), CP(36,16), CP(36,36), CP(72,36), CP(72,59), CP(108,59), CP(108,29), CP(150,29), CP(150,16), CP(193,16) }
            });
            // Keep the user's currently authored room destinations and vertical progression.
            // Diagonal pipe outlines become orthogonal building voids with ceiling overhangs.
            foreach (var old in previousRoute.sections.OrderBy(s => s.roomNumber))
            {
                var points = new List<Vector2> { sections.Last().centerline.Last() };
                foreach (var target in old.centerline)
                {
                    Vector2 from = points.Last();
                    Vector2 end = new Vector2(Mathf.Round(target.x), Mathf.Round(target.y));
                    if (Mathf.Abs(from.x-end.x) > .1f && Mathf.Abs(from.y-end.y) > .1f)
                    {
                        // Descents enter from above; ascents arrive below a projecting roof.
                        bool horizontalFirst = end.y >= from.y;
                        points.Add(horizontalFirst ? new Vector2(end.x,from.y) : new Vector2(from.x,end.y));
                    }
                    if (Vector2.Distance(points.Last(),end) > .1f) points.Add(end);
                }
                sections.Add(new FoundryRouteSection { roomNumber=old.roomNumber, title=old.title.Replace("공중 연결","건물 사이 연결"),
                    hint="청록 표식의 벽·천장을 이어 쓰세요. 노란 화살표는 다음 꺾이는 방향이며, 붉은 격자는 위험 구역입니다.", centerline=points.ToArray() });
            }
            route.sections = sections.ToArray();
            // Preserve old authoring objects in the backup, and disable their scene copies.
            previousRoute.gameObject.SetActive(false);
            foreach (Transform t in signs) t.gameObject.SetActive(false);
            foreach (Transform t in checkpoints) t.gameObject.SetActive(false);
            foreach (string name in new[] { "MOVING SET PIECES - Challenge Campaign", "Atmosphere - Steel Blue Sky" })
            { var old = stage.transform.Find(name); if (old) old.gameObject.SetActive(false); }
            var screenProps=stage.transform.Find(ScreenPassName+"/건축 소품 · 충돌 없음"); if(screenProps) screenProps.gameObject.SetActive(false);
            foreach (var map in stage.GetComponentsInChildren<Tilemap>()) map.ClearAllTiles();
            var open = new HashSet<Vector2Int>(); var candidates = new HashSet<Vector2Int>();
            foreach (var room in sections)
                for (int i=1;i<room.centerline.Length;i++)
                {
                    Vector2 a=room.centerline[i-1], b=room.centerline[i];
                    bool horizontal=Mathf.Abs(a.y-b.y)<.1f;
                    // Different room proportions: narrow service shafts, wider loading halls.
                    int half=horizontal ? (room.roomNumber%4==0 ? 8 : 7) : (room.roomNumber%3==0 ? 7 : 6);
                    AddVideoRect(open,a,b,half);
                    AddVideoRect(candidates,a,b,half+14);
                }
            candidates.ExceptWith(open);
            PaintVideoMasses(candidates,open);
            var rims=Child(root.transform,"충돌 지형 테두리 · 표면 읽기").transform;
            DrawVideoRims(rims,candidates,open);
            foreach(var room in sections) RecordVideoRoom(room,root.transform,open);
            // No map-changing timer or camera-position theme transition is introduced.
            var hazardMaterial=ApplyVideoPresentation(stage,root.transform,sections.ToArray());
            AddVideoHazards(sections,root.transform,hazardMaterial);
            var first=sections[0].safeLandings.OrderBy(p=>Vector2.Distance(p,new Vector2(8,9))).First();
            stage.playerStart.position=first; if(stage.editorPlayerPreview) stage.editorPlayerPreview.transform.position=first;
            stage.cameraOrthographicSize=12.5f; stage.ApplyAuthoredCameraSettings();
            stage.stageCamera.transform.position=new Vector3(first.x+6,first.y+7,-10);
            stage.cameraMinimum=new Vector2(0,candidates.Min(p=>p.y)+10);
            stage.cameraMaximum=new Vector2(candidates.Max(p=>p.x)-8,candidates.Max(p=>p.y)-8);
            stage.fallRespawnY=candidates.Min(p=>p.y)-20;
            for(int i=0;i<sections.Count;i++) { stage.routeRoomNames[i]=sections[i].title; stage.routeRoomHints[i]=sections[i].hint; }
            var final=sections.Last().safeLandings.Last();
            Checkpoint(final.x,final.y-.05f,"산업 지구 탈출",true);
            foreach(var map in stage.GetComponentsInChildren<Tilemap>())
            {
                map.CompressBounds(); map.RefreshAllTiles();
                var collider=map.GetComponent<TilemapCollider2D>(); if(collider) collider.ProcessTilemapChanges();
            }
            Physics2D.SyncTransforms();
            stage.GetComponentInChildren<FoundryBackdropLayers>()?.RefreshPositions();
            stage.GetComponent<PrototypeWorldAuthoring>().RefreshChildren();
            root.name=VideoPassName; EditorUtility.SetDirty(stage); EditorUtility.SetDirty(route);
            AssetDatabase.SaveAssets(); EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene)) { root.name=VideoPending; throw new IOException("완성 씬 저장 실패; 백업: "+backup); }
            return new { applied=true,rooms=16,solidMetreCells=candidates.Count,anchors=sections.Sum(s=>s.anchors.Length),landings=sections.Sum(s=>s.safeLandings.Length),backup };
        }

        private static void AddVideoRect(HashSet<Vector2Int> cells,Vector2 a,Vector2 b,int margin)
        {
            for(int y=Mathf.RoundToInt(Mathf.Min(a.y,b.y))-margin;y<Mathf.RoundToInt(Mathf.Max(a.y,b.y))+margin;y++)
                for(int x=Mathf.RoundToInt(Mathf.Min(a.x,b.x))-margin;x<Mathf.RoundToInt(Mathf.Max(a.x,b.x))+margin;x++) cells.Add(new Vector2Int(x,y));
        }

        private static void PaintVideoMasses(HashSet<Vector2Int> mass,HashSet<Vector2Int> open)
        {
            const string fillPath=AssetFolder+"/Video_SolidInterior.asset";
            var interior=AssetDatabase.LoadAssetAtPath<Tile>(fillPath);
            if(!interior) { interior=ScriptableObject.CreateInstance<Tile>(); interior.sprite=whiteSprite; interior.color=new Color(.34f,.43f,.41f); interior.colliderType=Tile.ColliderType.Grid; AssetDatabase.CreateAsset(interior,fillPath); }
            var rule=FoundryScaleRule(AssetDatabase.LoadAssetAtPath<RuleOverrideTile>("Assets/MagneticSpearPrototype/Data/Tiles/CompactRoad/Themes/IndustrialNeon_CompactRoad_RuleOverrideTile.asset"));
            var solidPositions=new List<Vector3Int>(); var solidTiles=new List<TileBase>(); var magnetPositions=new List<Vector3Int>();
            foreach(var c in mass)
            {
                bool top=open.Contains(c+Vector2Int.up), bottom=open.Contains(c+Vector2Int.down), left=open.Contains(c+Vector2Int.left), right=open.Contains(c+Vector2Int.right);
                for(int y=0;y<2;y++) for(int x=0;x<2;x++)
                {
                    var cell=new Vector3Int(c.x*2+x,c.y*2+y,0);
                    // Physical classification remains in editable Tilemaps: floor is non-stick,
                    // exposed ceiling/wall skin is magnetic, thick interior stays solid.
                    bool attach=bottom&&y==0 || left&&x==0 || right&&x==1;
                    if(attach) magnetPositions.Add(cell);
                    else { solidPositions.Add(cell); solidTiles.Add(top&&y==1 || bottom&&y==0 || left&&x==0 || right&&x==1 ? rule : interior); }
                }
            }
            steel.SetTiles(solidPositions.ToArray(),solidTiles.ToArray());
            magnetic.SetTiles(magnetPositions.ToArray(),Enumerable.Repeat<TileBase>(interior,magnetPositions.Count).ToArray());
            // Skin shares the dark terrain material: eligibility is signalled by small inlaid marks,
            // not by turning entire buildings into bright cyan checkerboards.
            steel.color=Color.white; magnetic.color=Color.white;
        }

        private static void DrawVideoRims(Transform parent,HashSet<Vector2Int> mass,HashSet<Vector2Int> open)
        {
            foreach(var normal in VideoDirections)
            {
                bool horizontal=normal.y!=0;
                var edge=mass.Where(c=>open.Contains(c+normal)).GroupBy(c=>horizontal ? c.y : c.x);
                foreach(var group in edge)
                {
                    var cells=group.Select(c=>horizontal ? c.x : c.y).OrderBy(n=>n).ToArray();
                    int start=cells[0],end=start;
                    Action flush=()=> {
                        float fixedAxis=group.Key+(normal.x>0||normal.y>0 ? 1 : 0);
                        Vector2 center=horizontal ? new Vector2((start+end+1)*.5f,fixedAxis) : new Vector2(fixedAxis,(start+end+1)*.5f);
                        var tint=normal==Vector2Int.up ? new Color(.27f,.34f,.33f) : new Color(.12f,.19f,.19f);
                        RectSprite(parent,normal==Vector2Int.up ? "착지면 · 창 부착 불가" : "벽·천장 부착면 테두리",center,horizontal ? new Vector2(end-start+1,.09f) : new Vector2(.09f,end-start+1),tint,3);
                    };
                    for(int i=1;i<cells.Length;i++) { if(cells[i]>end+1) { flush(); start=cells[i]; } end=cells[i]; }
                    flush();
                }
            }
        }

        private static void RecordVideoRoom(FoundryRouteSection room,Transform parent,HashSet<Vector2Int> open)
        {
            var roomRoot=Child(parent,room.roomNumber.ToString("00")+" · "+room.title).transform;
            var anchors=new List<Vector2>(); var normals=new List<Vector2>(); var landings=new List<Vector2>();
            var samples=new List<Vector2>();
            for(int i=1;i<room.centerline.Length;i++)
            {
                Vector2 a=room.centerline[i-1],b=room.centerline[i]; int count=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(a,b)/7f));
                for(int s=0;s<=count;s++) samples.Add(Vector2.Lerp(a,b,(float)s/count));
                if(Vector2.Distance(a,b)>10) FlowArrow(a+(b-a).normalized*5,(b-a).normalized);
            }
            foreach(var sample in samples)
            {
                foreach(var dir in new[] {Vector2.up,Vector2.left,Vector2.right})
                {
                    Vector2 p=sample+Vector2.one*.25f;
                    for(float d=.5f;d<=16;d+=.5f)
                    {
                        var cell=steel.WorldToCell(p+dir*d);
                        if(!steel.HasTile(cell) && !magnetic.HasTile(cell)) continue;
                        if(magnetic.HasTile(cell))
                        {
                            Vector2 anchor=magnetic.GetCellCenterWorld(cell); Vector2 normal=-dir;
                            // Avoid corner targets whose nominal normal points into an adjacent slab.
                            bool clear=true;
                            for(float offset=.5f;offset<=5.5f;offset+=.5f) if(SolidAt(anchor+normal*offset)) {clear=false;break;}
                            clear &= VideoBodyClear(anchor+normal*(normal.y!=0 ? 1.3f : .65f));
                            if(clear && !anchors.Any(a=>Vector2.Distance(a,anchor)<2))
                            {
                                anchors.Add(anchor); normals.Add(normal);
                                Vector2 edge=anchor+normal*.27f;
                                RectSprite(roomRoot,"창 부착 가능 · 작은 청록 각인",edge,normal.x==0 ? new Vector2(.4f,.10f) : new Vector2(.10f,.4f),new Color(.23f,.65f,.60f),5);
                            }
                        }
                        break;
                    }
                }
            }
            var landingCandidates=new List<Vector2>(room.centerline);
            for(int i=1;i<room.centerline.Length;i++) if(Mathf.Abs(room.centerline[i].y-room.centerline[i-1].y)<.1f)
                landingCandidates.Add((room.centerline[i]+room.centerline[i-1])*.5f);
            foreach(var point in landingCandidates)
            {
                for(float d=1;d<=10;d+=.5f)
                {
                    Vector2 p=point+Vector2.down*d;
                    if(!SolidAt(p)) continue;
                    Vector2 landing=new Vector2(point.x,Mathf.Floor(p.y*2)*.5f+.55f);
                    bool clear=true;
                    for(float x=-1;x<=1;x+=.5f) for(float y=.1f;y<=2.5f;y+=.5f) if(SolidAt(landing+new Vector2(x,y))) clear=false;
                    if(clear && !landings.Any(v=>Vector2.Distance(v,landing)<10)) landings.Add(landing);
                    break;
                }
            }
            if(landings.Count==0 || anchors.Count==0) throw new InvalidOperationException(room.roomNumber+"구역의 안전 발판/표면 연결점이 없습니다.");
            // Sort by route progress, not x: return corridors must not scramble checkpoint order.
            landings=landings.OrderBy(p=>VideoProgress(room.centerline,p)).ToList();
            room.anchors=anchors.ToArray(); room.anchorNormals=normals.ToArray(); room.safeLandings=landings.ToArray();
            foreach(var landing in landings)
            {
                Checkpoint(landing.x,landing.y-.05f,room.roomNumber.ToString("00")+" · 안전 지붕 "+(landings.IndexOf(landing)+1));
                var marker=checkpoints.GetChild(checkpoints.childCount-1).GetComponent<FoundryStageMarker>(); marker.hint=room.hint;
                marker.GetComponent<BoxCollider2D>().size=new Vector2(3,3);
            }
        }

        private static float VideoProgress(Vector2[] path,Vector2 p)
        {
            float best=float.MaxValue,progress=0,walk=0;
            for(int i=1;i<path.Length;i++) { Vector2 d=path[i]-path[i-1]; float length=d.magnitude; float t=Mathf.Clamp01(Vector2.Dot(p-path[i-1],d)/Mathf.Max(.01f,d.sqrMagnitude)); float distance=Vector2.Distance(p,path[i-1]+d*t); if(distance<best) {best=distance;progress=walk+length*t;} walk+=length; }
            return progress;
        }

        private static bool VideoBodyClear(Vector2 center)
        {
            // Conservative body rectangle at the grip position also excludes corner marks
            // where a point ray is clear but the player's shoulders would touch the roof.
            for(float x=-.35f;x<=.351f;x+=.175f)
                for(float y=-.875f;y<=.876f;y+=.175f)
                    if(SolidAt(center+new Vector2(x,y))) return false;
            return true;
        }

        private static void AddVideoHazards(List<FoundryRouteSection> rooms,Transform parent,Material material)
        {
            if(!material) throw new InvalidOperationException("영상 위험 격자 머티리얼이 필요합니다.");
            var root=Child(parent,"붉은 격자 · 충돌 위험 구역").transform;
            foreach(var room in rooms)
            {
                int placed=0;
                for(int i=1;i<room.centerline.Length && placed<3;i++)
                {
                    var a=room.centerline[i-1]; var b=room.centerline[i];
                    if(Mathf.Abs(a.y-b.y)>.1f || Vector2.Distance(a,b)<24) continue;
                    Vector2 center=Vector2.Lerp(a,b,.25f)+Vector2.down*5;
                    var size=new Vector2(room.roomNumber==1 ? 5 : 8,2.5f);
                    if(room.safeLandings.Any(l=>Mathf.Abs(l.x-center.x)<size.x*.5f+3 && Mathf.Abs(l.y-center.y)<4)) continue;
                    // Keep both head room and a broad safe ceiling route; hazards never fill the lane.
                    if(SolidAt(center)) continue;
                    var go=Child(root,room.roomNumber.ToString("00")+" · "+(room.roomNumber%3==0 ? "점멸 전력 구역" : "과열 바닥 · 천장으로 우회"));
                    go.transform.position=center;
                    var collider=go.AddComponent<BoxCollider2D>(); collider.size=size; collider.isTrigger=true;
                    go.AddComponent<PrototypeHazard>();
                    var renderer=RectSprite(go.transform,"위험 표시 · 반투명 격자",center,size,Color.white,7); renderer.sharedMaterial=material;
                    if(room.roomNumber%3==0)
                    {
                        var body=go.AddComponent<Rigidbody2D>(); body.bodyType=RigidbodyType2D.Kinematic;
                        var motion=go.AddComponent<FoundryStageMotion2D>(); motion.motionStart=center; motion.motionEnd=center;
                        motion.pulseHazard=true; motion.warningSeconds=1.1f; motion.activeSeconds=1.3f; motion.restSeconds=2.2f; motion.phaseOffset=placed*.7f;
                    }
                    placed++;
                }
            }
        }
    }
}
