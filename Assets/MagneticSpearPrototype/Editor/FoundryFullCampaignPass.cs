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
        private const string FullPassName = "산업 지구 · 중후반 재설계 · 셰이더";
        private const string FullPassPending = FullPassName + " · 적용 중";
        private const string AtmosphereAssets = AssetFolder + "/Atmosphere";
        // Room entry/exit coordinates deliberately match the existing campaign.
        // Every intermediate path below is authored separately, not a repeated stair template.
        private static readonly Vector2[][] RevisedPaths =
        {
            new[] { CP(8,12),CP(38,30),CP(62,58),CP(36,76),CP(84,86),CP(120,62),CP(156,84),CP(202,62),CP(252,44) },
            new[] { CP(8,12),CP(38,12),CP(38,54),CP(18,78),CP(42,106),CP(78,106),CP(78,48),CP(110,48),CP(110,102),CP(130,142),CP(154,142) },
            new[] { CP(8,12),CP(42,12),CP(62,40),CP(112,40),CP(92,66),CP(140,66),CP(170,36),CP(196,12),CP(224,12) },
            new[] { CP(8,12),CP(36,32),CP(36,94),CP(74,122),CP(142,122),CP(142,82),CP(84,82),CP(84,44),CP(182,44),CP(212,12),CP(232,12) },
            new[] { CP(8,12),CP(42,12),CP(42,-38),CP(18,-62),CP(64,-84),CP(64,-132),CP(38,-150),CP(90,-174),CP(90,-208),CP(130,-208) },
            new[] { CP(8,12),CP(44,26),CP(72,56),CP(48,78),CP(100,92),CP(138,66),CP(174,88),CP(202,58),CP(240,38) },
            new[] { CP(8,12),CP(52,12),CP(76,40),CP(76,80),CP(132,80),CP(112,48),CP(174,48),CP(206,12),CP(244,12) },
            new[] { CP(8,12),CP(40,34),CP(40,74),CP(18,96),CP(74,118),CP(114,92),CP(114,132),CP(158,166),CP(184,146),CP(212,146) },
            new[] { CP(8,12),CP(46,40),CP(94,66),CP(64,92),CP(126,104),CP(174,72),CP(202,32),CP(248,32),CP(288,54) },
            new[] { CP(8,12),CP(40,12),CP(40,56),CP(18,80),CP(76,108),CP(112,108),CP(112,64),CP(148,64),CP(148,120),CP(174,88),CP(196,46) },
            new[] { CP(8,12),CP(52,12),CP(82,-22),CP(126,-22),CP(126,24),CP(102,48),CP(164,48),CP(208,20),CP(244,-18),CP(286,-18) },
            new[] { CP(8,12),CP(46,42),CP(94,42),CP(126,80),CP(98,106),CP(158,126),CP(210,98),CP(252,132),CP(298,106),CP(342,74) },
            new[] { CP(8,12),CP(62,12),CP(62,60),CP(32,84),CP(116,84),CP(116,40),CP(176,40),CP(176,104),CP(230,104),CP(230,64),CP(286,42) },
            new[] { CP(8,12),CP(56,12),CP(56,62),CP(30,88),CP(104,88),CP(104,22),CP(148,22),CP(148,100),CP(124,128),CP(204,152),CP(242,112),CP(286,112) },
            new[] { CP(8,12),CP(52,42),CP(104,42),CP(104,94),CP(76,122),CP(150,148),CP(196,116),CP(196,66),CP(244,66),CP(244,14),CP(304,14),CP(340,50),CP(388,50) }
        };
        private static readonly string[] RevisedNames =
        {
            "부두 · 크레인 지붕", "부두 · 교차 승강 갱도", "부두 · 압착기 우회로",
            "용광로 · 왕복 상승 탑", "용광로 · 단계식 낙하로", "용광로 · 이동 크레인",
            "용광로 · 이층 펄스 회랑", "철탑 · 외벽 역방향 등반", "철탑 · 감시 설비 우회",
            "철탑 · 벽면 순환로", "철탑 · 압착기 상부 교량", "옥상 · 장거리 공중 연결",
            "옥상 · 천장 왕복 회랑", "옥상 · 상승과 낙하의 미로", "옥상 · 최종 상승과 귀환"
        };
        private static readonly string[] RevisedHints =
        {
            "크레인 끝에서 위쪽 지붕으로 올라간 뒤, 왼쪽 고정점을 거쳐 진행하세요.",
            "두 갱도를 오르내립니다. 꺾이는 지점의 옆 발판에서 다음 경로를 보세요.",
            "압착기 앞에서 멈추고, 상층 발판으로 우회한 뒤 아래로 내려오세요.",
            "정상에서 왼쪽으로 돌아 내려옵니다. 노란 안내 표시를 확인하세요.",
            "하강 도중 고정점으로 속도를 줄이세요. 옆 발판은 안전한 재출발 장소입니다.",
            "고정된 연결점이 기본 길입니다. 이동 크레인은 더 빠른 선택 경로입니다.",
            "호박색은 예고, 빨강은 위험입니다. 안전 발판에서 타이밍을 기다리세요.",
            "벽을 타고 오른 뒤 잠시 왼쪽으로 돌아갑니다. 상층 고정점을 먼저 확인하세요.",
            "감시 장치의 왕복 범위를 피하며 높은 경로와 낮은 경로를 오가세요.",
            "공중 고정점과 청록 벽면을 이어 쓰세요. 중간 지붕에서 방향을 바꿉니다.",
            "압착기 위 교량으로 올라가 반대편 착지대로 내려오세요.",
            "연결을 풀 때의 속도로 넓은 틈을 건너세요. 옥상에서 잠시 쉬어 갈 수 있습니다.",
            "천장 가까이에서는 줄을 짧게 당기세요. 내려오는 길은 오른쪽입니다.",
            "중간 낙하 구간 뒤 다시 크게 상승합니다. 모퉁이의 안내와 쉼터를 활용하세요.",
            "최상층 연결, 제어 낙하, 마지막 옥상 점프로 출구까지 이어 갑니다."
        };

        [MenuItem("Tools/자기창/실제 맵/중후반 15구역·셰이더 적용")]
        [CliCommand("foundry_apply_full_campaign", "Back up the scene, preserve the rooftop entrance, reauthor rooms 02–16 and apply authored pixel atmosphere materials.")]
        public static object ApplyFullCampaign()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) throw new InvalidOperationException("IronFoundry 씬을 여세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || !stage.transform.Find(ScreenPassName)) throw new InvalidOperationException("옥상 진입 구성이 먼저 필요합니다.");
            if (stage.transform.Find(FullPassPending)) throw new InvalidOperationException("적용이 중단된 씬입니다. Backups의 BeforeFullCampaignAtmosphere 백업을 확인하세요. 자동 복구는 하지 않습니다.");
            if (stage.transform.Find(FullPassName)) return new { applied = false, message = "이미 적용됐습니다. 현재 씬을 직접 편집하세요." };
            if (stage.routeRoomStartXs.Length != 16 || stage.routeRoomBaseHeights.Length != 16)
                throw new InvalidOperationException("16구역 캠페인의 원래 시작점이 필요합니다.");
            ValidateAtmosphereShaders();
            var props = AssetDatabase.LoadAllAssetsAtPath(IndustrialArt + "MapObjects/Themes/IndustrialNeon/IndustrialNeon_Props.png").OfType<Sprite>().OrderBy(s=>s.name).ToArray();
            if (props.Length != 12) throw new InvalidOperationException("산업 소품 원본 12개가 필요합니다.");
            string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeFullCampaignAtmosphere.unity");
            if (!EditorSceneManager.SaveScene(scene, backup, true)) throw new IOException("백업 실패");
            BindFlowAssets(stage);
            var root = Child(stage.transform, FullPassPending);
            var route = root.AddComponent<FoundryCampaignRoute>();
            route.sceneBackup = backup;
            var maps = new[] { steel, magnetic, hooks, hazards, back, girders, windows, trim };
            // Preserve every existing tile left of x196, not only a hand-picked screenshot area.
            foreach (var map in maps)
            {
                var bounds = map.cellBounds;
                var keep = new BoundsInt(bounds.xMin,bounds.yMin,0,Mathf.Max(0,Mathf.Min(392,bounds.xMax)-bounds.xMin),bounds.size.y,1);
                var snapshot = keep.size.x > 0 && keep.size.y > 0 ? map.GetTilesBlock(keep) : null;
                map.ClearAllTiles();
                if (snapshot != null) map.SetTilesBlock(keep,snapshot);
            }
            foreach (Transform sign in signs) if (sign.position.x >= 196) sign.gameObject.SetActive(false);
            foreach (Transform station in checkpoints) if (station.position.x >= 196) station.gameObject.SetActive(false);
            var oldMotion = stage.transform.Find("MOVING SET PIECES - Challenge Campaign");
            if (oldMotion) oldMotion.gameObject.SetActive(false);
            var oldProps = stage.transform.Find(ScreenPassName + "/건축 소품 · 충돌 없음");
            if (oldProps) foreach (Transform prop in oldProps) if (prop.position.x >= 196) prop.gameObject.SetActive(false);
            challengeMotion = Child(root.transform,"이동 장치 · 위험 설비").transform;
            var sections = new List<FoundryRouteSection>();
            for (int i=0; i<RevisedPaths.Length; i++)
            {
                Vector2 origin = new Vector2(stage.routeRoomStartXs[i+1],stage.routeRoomBaseHeights[i+1]);
                sections.Add(new FoundryRouteSection { roomNumber=i+2,title=RevisedNames[i],hint=RevisedHints[i],centerline=RevisedPaths[i].Select(p=>p+origin).ToArray() });
                stage.routeRoomNames[i+1]=RevisedNames[i]; stage.routeRoomHints[i+1]=RevisedHints[i];
            }
            var open = new HashSet<Vector3Int>();
            Vector2 previous = new Vector2(196,14);
            for (int i=0; i<sections.Count; i++)
            {
                var points = sections[i].centerline;
                CarveChallengeSegment(open,previous,points[0],10);
                for (int s=1; s<points.Length; s++)
                {
                    float radius = (i==0 || i==7 || i==11) ? 14 : i==4 ? 9 : 11;
                    // Corners have more viewing/turning space than transfer corridors.
                    CarveChallengeSegment(open,points[s-1],points[s],radius);
                    CarveChallengeSegment(open,points[s],points[s],radius+2);
                }
                previous=points[points.Length-1];
            }
            var terminal = previous + Vector2.right * 28;
            CarveChallengeSegment(open,previous,terminal + Vector2.right*8,12);
            open.RemoveWhere(c=>c.x<392);
            BuildLaterShell(open);
            var materials = CreateAtmosphereMaterials();
            for (int i=0; i<sections.Count; i++) BuildLaterRoom(sections[i],i,root.transform,props,materials);
            // Keep every inter-room transfer shorter than the unchanged spear reach.
            previous = new Vector2(193,17);
            foreach (var section in sections)
            {
                LaterLinkLine(previous,section.centerline[0]+Vector2.up*3,null);
                previous=section.anchors[section.anchors.Length-1];
            }
            LaterLinkLine(previous,terminal+Vector2.up*3,null);
            Deck(terminal.x-16,terminal.y-3,27,3);
            FlowCheckpoint(terminal.x-9,terminal.y-3,"최종 옥상 · 마지막 쉼터");
            Checkpoint(terminal.x,terminal.y-3,"산업 지구 탈출",true);
            var exit = checkpoints.GetChild(checkpoints.childCount-1).GetComponent<BoxCollider2D>();
            exit.size=new Vector2(6,16); exit.offset=new Vector2(0,8);
            route.sections=sections.ToArray();
            RepairLaterLinks(route);
            var sourceRule=AssetDatabase.LoadAssetAtPath<RuleOverrideTile>("Assets/MagneticSpearPrototype/Data/Tiles/CompactRoad/Themes/IndustrialNeon_CompactRoad_RuleOverrideTile.asset");
            steel.SwapTile(steelTile,FoundryScaleRule(sourceRule));
            ApplyAtmosphere(stage,materials);
            DressArchitecturalDepth(stage,route,materials);
            stage.cameraMinimum.y=Mathf.Min(stage.cameraMinimum.y,open.Min(c=>c.y)*0.5f+9);
            stage.cameraMaximum.y=Mathf.Max(stage.cameraMaximum.y,open.Max(c=>c.y)*0.5f-9);
            stage.fallRespawnY=Mathf.Min(stage.fallRespawnY,open.Min(c=>c.y)*0.5f-18);
            foreach(var map in maps)
            {
                map.CompressBounds(); map.RefreshAllTiles();
                var collider=map.GetComponent<TilemapCollider2D>(); if(collider) collider.ProcessTilemapChanges();
            }
            Physics2D.SyncTransforms();
            stage.GetComponent<PrototypeWorldAuthoring>().RefreshChildren();
            EditorUtility.SetDirty(stage); AssetDatabase.SaveAssets();
            root.name=FullPassName;
            EditorSceneManager.MarkSceneDirty(scene);
            try { if(!EditorSceneManager.SaveScene(scene)) throw new IOException("씬 저장 실패: "+backup); }
            catch { root.name=FullPassPending; throw; }
            Debug.Log("[FOUNDRY FULL PASS] Saved all 15 later rooms and pixel atmosphere. Backup: "+backup);
            return new { applied=true,rebuiltRooms=15,backup,anchors=sections.Sum(s=>s.anchors.Length),safeLandings=sections.Sum(s=>s.safeLandings.Length) };
        }

        private static void BuildLaterShell(HashSet<Vector3Int> open)
        {
            var shell=new HashSet<Vector3Int>();
            foreach(var cell in open) foreach(var d in ChallengeNeighbors)
                if(cell.x+d.x>=392 && !open.Contains(cell+d)) shell.Add(cell+d);
            for(int thickness=0;thickness<4;thickness++)
                foreach(var cell in shell.ToArray()) foreach(var d in ChallengeNeighbors)
                    if(cell.x+d.x>=392 && !open.Contains(cell+d)) shell.Add(cell+d);
            var positions=shell.ToArray(); var tiles=new TileBase[positions.Length]; Array.Fill(tiles,steelTile);
            steel.SetTiles(positions,tiles);
        }

        private static void BuildLaterRoom(FoundryRouteSection section,int index,Transform parent,Sprite[] props,Material[] mats)
        {
            var roomRoot=Child(parent,section.roomNumber.ToString("00")+" · "+section.title).transform;
            var line=section.centerline;
            var links=new List<Vector2>();
            for(int s=1;s<line.Length;s++) LaterLinkLine(line[s-1]+Vector2.up*3,line[s]+Vector2.up*3,links);
            links.Add(line[line.Length-1]+Vector2.up*3);
            Hook(links[links.Count-1].x,links[links.Count-1].y);
            section.anchors=links.ToArray();
            var landings=new List<Vector2>();
            for(int n=0;n<line.Length;n++)
            {
                // Wider roofs punctuate a route. Vertical shafts retain a clear central flight lane.
                if(n!=0 && n!=line.Length-1 && n%2!=0) continue;
                Vector2 point=line[n];
                Vector2 before=n>0 ? (line[n]-line[n-1]).normalized : Vector2.right;
                Vector2 after=n+1<line.Length ? (line[n+1]-line[n]).normalized : Vector2.right;
                bool shaft=Mathf.Abs(before.y)>0.7f || Mathf.Abs(after.y)>0.7f;
                point.x+=shaft ? ((n%4==0) ? -7 : 7) : 0;
                float top=point.y-3;
                float width=n==0 || n==line.Length-1 ? 10 : 8;
                Deck(point.x-width*0.5f,top,width,shaft ? 2 : 5);
                landings.Add(new Vector2(point.x,top+0.05f));
                FlowCheckpoint(point.x,top,section.roomNumber.ToString("00")+" · 쉼터 "+landings.Count);
                var marker=checkpoints.GetChild(checkpoints.childCount-1).GetComponent<FoundryStageMarker>();
                marker.hint=section.hint;
                // Tight checkpoint trigger avoids activating the return leg on an earlier crossing.
                var box=marker.GetComponent<BoxCollider2D>(); box.size=new Vector2(8,6); box.offset=new Vector2(0,3);
                PutProp(roomRoot,props[(index+n)%3],new Vector2(point.x-width*0.5f+1.2f,top),2.9f,Color.white);
                PutProp(roomRoot,props[9],new Vector2(point.x,top-4.2f),5.7f,new Color(0.7f,0.68f,0.76f));
                // Layered architecture behind the playable lip; no additional hidden collision.
                for(int floor=0;floor<3;floor++)
                {
                    PutProp(roomRoot,props[11],new Vector2(point.x,top-5-floor*4),width+2,new Color(0.35f,0.31f,0.48f));
                    roomRoot.GetChild(roomRoot.childCount-1).GetComponent<SpriteRenderer>().sortingOrder=-20;
                }
                AddShaft(roomRoot,new Vector2(point.x+3,top+12),mats[6],index%3==1);
            }
            section.safeLandings=landings.ToArray();
            for(int s=1;s<line.Length;s++)
            {
                Vector2 tangent=(line[s]-line[s-1]).normalized;
                FlowArrow(line[s-1]+Vector2.down*0.5f,tangent);
                if(s%2==0)
                {
                    var p=(line[s-1]+line[s])*0.5f;
                    PutProp(roomRoot,props[8],p+Vector2.up*6,8,new Color(0.55f,0.5f,0.68f));
                    roomRoot.GetChild(roomRoot.childCount-1).GetComponent<SpriteRenderer>().sortingOrder=-18;
                }
            }
            for(int n=0;n<links.Count;n+=3)
            {
                PutProp(roomRoot,props[11],links[n]+Vector2.up*0.8f,2.8f,new Color(0.55f,0.62f,0.73f));
                // Light source is authored beside a structural mount, not screen-space decoration.
                RectSprite(roomRoot,"고정점 광원",links[n]+Vector2.up*1.5f,new Vector2(0.75f,0.12f),Cyan,6).sharedMaterial=mats[4];
            }
            // Existing movement behaviours, now placed against the new paths.
            int segment=Mathf.Min(2,line.Length-2);
            var mid=(line[segment]+line[segment+1])*0.5f;
            if(index==0 || index==5 || index==11 || index==13)
                CreateChallengeMover("선택 경로 · 이동 크레인",mid+CP(-3,6),mid+CP(3,6),CP(1.5f,0.8f),true,3.2f,index*0.4f);
            if(index==2 || index==7 || index==9 || index==14)
                CreateChallengeMover("측면 왕복 압착기",mid+CP(0,-6),mid+CP(0,1),CP(2.5f,4),false,2.8f,index*0.3f);
            if(index==3 || index==6 || index==12 || index==13 || index==14)
            {
                var p=(line[line.Length-3]+line[line.Length-2])*0.5f;
                CreateChallengePulse(p,CP(0.65f,13),index*0.35f);
            }
            // Wall targets supplement air links without deleting the safe basic route.
            for(int n=1;n<line.Length-1;n++)
                if(Mathf.Abs((line[n+1]-line[n]).normalized.y)>0.8f)
                {
                    float r=index==4 ? 9 : index==0 || index==7 || index==11 ? 14 : 11;
                    PaintChallengeWallPatch((line[n]+line[n+1])*0.5f+Vector2.left*(r+0.5f));
                }
        }

        private static void LaterLinkLine(Vector2 from,Vector2 to,List<Vector2> record)
        {
            int count=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(from,to)/11.5f));
            for(int n=0;n<count;n++)
            {
                var p=Vector2.Lerp(from,to,(float)n/count);
                if(p.x<196) continue;
                p=new Vector2(Mathf.Round(p.x*2)*0.5f,Mathf.Round(p.y*2)*0.5f);
                Hook(p.x,p.y); if(record!=null && (record.Count==0 || Vector2.Distance(record[record.Count-1],p)>0.2f)) record.Add(p);
            }
        }

        private static void ValidateAtmosphereShaders()
        {
            foreach(string name in new[] { "MagneticSpear/Foundry Sprite Tone","Hidden/MagneticSpear/Foundry Pixel Grade","MagneticSpear/Foundry Light Shaft" })
            {
                var shader=Shader.Find(name);
                if(!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("셰이더 컴파일을 확인하세요: "+name);
            }
        }

        private static Material[] CreateAtmosphereMaterials()
        {
            Directory.CreateDirectory(AtmosphereAssets); AssetDatabase.Refresh();
            var result=new List<Material>();
            foreach(string label in new[] {"전경 철제","원경 대기","중경 대기","근경 대기","발광 표면","도트 후처리","국소 조명"})
            {
                string shaderName=label=="도트 후처리" ? "Hidden/MagneticSpear/Foundry Pixel Grade" : label=="국소 조명" ? "MagneticSpear/Foundry Light Shaft" : "MagneticSpear/Foundry Sprite Tone";
                string path=AtmosphereAssets+"/"+label+".mat";
                var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
                if(!mat) { mat=new Material(Shader.Find(shaderName)) { name=label }; AssetDatabase.CreateAsset(mat,path); }
                result.Add(mat);
            }
            result[0].SetFloat("_Exposure",1.45f); result[0].SetFloat("_Lift",0.14f);
            result[0].SetFloat("_Saturation",0.72f);
            for(int i=1;i<=3;i++)
            {
                result[i].SetFloat("_Fog",i==1 ? 0.40f : i==2 ? 0.23f : 0.10f);
                result[i].SetColor("_FogColor",new Color(0.115f,0.085f,0.21f));
                result[i].SetFloat("_Exposure",i==1 ? 0.85f : 1.05f);
                result[i].SetFloat("_Lift",0.04f); result[i].SetFloat("_Saturation",0.62f);
            }
            result[4].SetFloat("_Exposure",1.05f); result[4].SetFloat("_Emission",0.55f); result[4].SetFloat("_Lift",0);
            result[6].SetColor("_Color",new Color(1,0.6f,0.26f,0.18f));
            foreach(var mat in result) EditorUtility.SetDirty(mat);
            return result.ToArray();
        }

        private static void ApplyAtmosphere(FoundryStageController stage,Material[] mats)
        {
            steel.GetComponent<TilemapRenderer>().sharedMaterial=mats[0];
            magnetic.GetComponent<TilemapRenderer>().sharedMaterial=mats[4];
            hooks.GetComponent<TilemapRenderer>().sharedMaterial=mats[4];
            hazards.GetComponent<TilemapRenderer>().sharedMaterial=mats[4];
            var backdrop=stage.GetComponentInChildren<FoundryBackdropLayers>();
            backdrop.UseSingleSkylineBand(true);
            foreach(var renderer in backdrop.GetComponentsInChildren<SpriteRenderer>())
                renderer.sharedMaterial=mats[1+Mathf.Clamp((renderer.sortingOrder+120)/10,0,2)];
            foreach(var renderer in stage.GetComponentsInChildren<SpriteRenderer>())
            {
                if(renderer.transform.IsChildOf(backdrop.transform) || renderer.sharedMaterial==mats[6]) continue;
                if(renderer.sortingOrder>=20) continue; // Leave the own player preview legible and unchanged.
                renderer.sharedMaterial=renderer.GetComponentInParent<FoundryStageMotion2D>() ? mats[4] : mats[0];
            }
            var effect=stage.stageCamera.GetComponent<FoundryPixelAtmosphere>();
            if(!effect) effect=stage.stageCamera.gameObject.AddComponent<FoundryPixelAtmosphere>();
            effect.gradeMaterial=mats[5];
            EditorUtility.SetDirty(effect);
        }

        private static void AddShaft(Transform parent,Vector2 top,Material material,bool cool)
        {
            var obj=GameObject.CreatePrimitive(PrimitiveType.Quad);
            obj.name="국소 조명 · 충돌 없음"; obj.transform.SetParent(parent);
            Object.DestroyImmediate(obj.GetComponent<Collider>());
            obj.transform.position=top+Vector2.down*7;
            obj.transform.localScale=new Vector3(10,14,1);
            var renderer=obj.GetComponent<MeshRenderer>(); renderer.sharedMaterial=material; renderer.sortingOrder=-8;
            // Per-renderer tint is encoded in the mesh's vertex colors; no per-frame material allocation.
            if(cool)
            {
                var filter=obj.GetComponent<MeshFilter>();
                var mesh=Object.Instantiate(filter.sharedMesh); mesh.name="차가운 작업등";
                mesh.colors=Enumerable.Repeat(new Color(0.4f,0.8f,1),mesh.vertexCount).ToArray();
                string path=AssetDatabase.GenerateUniqueAssetPath(AtmosphereAssets+"/CoolLightMesh.asset");
                AssetDatabase.CreateAsset(mesh,path); filter.sharedMesh=mesh;
            }
            RectSprite(parent,"천장 작업등",top,new Vector2(1.2f,0.2f),Amber,8);
        }

        [CliCommand("foundry_repair_late_links","Resolve solid-platform occlusion between authored air hooks without removing any landing terrain; save the corrected scene.")]
        public static object RepairLateLinks()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            var route=Object.FindFirstObjectByType<FoundryCampaignRoute>();
            if(!stage || !route || stage.gameObject.scene.path!=ScenePath) throw new InvalidOperationException("재설계 씬이 필요합니다.");
            if(route.sections.Any(s=>s.anchorNormals!=null && s.anchorNormals.Length>0))
                throw new InvalidOperationException("현재는 벽·천장 연결 맵입니다. 공중 고정점 보정 대신 표면 고정점 보정을 사용하세요.");
            BindFlowAssets(stage);
            int changed=RepairLaterLinks(route);
            foreach(var map in new[]{hooks,girders,trim})
            {
                map.RefreshAllTiles(); var collider=map.GetComponent<TilemapCollider2D>(); if(collider) collider.ProcessTilemapChanges();
            }
            EditorUtility.SetDirty(route); EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            if(!EditorSceneManager.SaveScene(stage.gameObject.scene)) throw new IOException("보정 씬 저장 실패");
            return new { changed,saved=true };
        }

        private static int RepairLaterLinks(FoundryCampaignRoute route)
        {
            int changed=0;
            foreach(var section in route.sections)
            {
                var anchors=section.anchors;
                for(int iteration=0;iteration<6;iteration++)
                {
                    bool improved=false;
                    for(int i=1;i<anchors.Length-1;i++)
                    {
                        Vector2 original=anchors[i];
                        int before=LinkPenalty(anchors[i-1],original,anchors[i+1]);
                        if(before==0) continue;
                        var best=original; float bestScore=before;
                        for(int dy=-10;dy<=12;dy++) for(int dx=-10;dx<=10;dx++)
                        {
                            var candidate=original+new Vector2(dx,dy);
                            int penalty=LinkPenalty(anchors[i-1],candidate,anchors[i+1]);
                            float score=penalty+Vector2.Distance(original,candidate)*0.01f;
                            if(score>=bestScore) continue;
                            bestScore=score; best=candidate;
                        }
                        if(best==original) continue;
                        Fill(hooks,null,original.x-0.5f,original.y-0.5f,1.5f,1);
                        Fill(girders,null,original.x,original.y+0.5f,0.5f,4);
                        Fill(trim,null,original.x-0.5f,original.y+0.5f,1.5f,0.5f);
                        anchors[i]=best; Hook(best.x,best.y); changed++; improved=true;
                        // Move the structural mount along with the corrected hook when one exists.
                        var room=route.transform.Cast<Transform>().FirstOrDefault(t=>t.name.StartsWith(section.roomNumber.ToString("00")+" · "));
                        if(room) foreach(Transform child in room)
                            if(child.name.StartsWith("IndustrialNeon_Props_12") && Vector2.Distance(child.position,original+Vector2.up*1.4f)<2)
                                child.position+=(Vector3)(best-original);
                    }
                    if(!improved) break;
                }
                for(int i=1;i<anchors.Length;i++)
                    if(!ClearLink(anchors[i-1],anchors[i]))
                        throw new InvalidOperationException(section.roomNumber+"구역 고정점 "+(i-1)+" → "+i+" 경로에 직접 조정이 필요합니다.");
            }
            return changed;
        }

        private static int LinkPenalty(Vector2 previous,Vector2 candidate,Vector2 next)
        {
            int penalty=0;
            if(Vector2.Distance(previous,candidate)>16.5f || Vector2.Distance(candidate,next)>16.5f) penalty+=100;
            if(SolidAt(candidate)) penalty+=100;
            if(!ClearLink(previous,candidate)) penalty+=10;
            if(!ClearLink(candidate,next)) penalty+=10;
            return penalty;
        }
        private static bool SolidAt(Vector2 position)
        {
            var cell=steel.WorldToCell(position); return steel.HasTile(cell) || magnetic.HasTile(cell);
        }
        private static bool ClearLink(Vector2 a,Vector2 b)
        {
            int steps=Mathf.CeilToInt(Vector2.Distance(a,b)/0.25f);
            for(int s=3;s<steps-2;s++) if(SolidAt(Vector2.Lerp(a,b,(float)s/steps))) return false;
            return true;
        }

        [CliCommand("foundry_finish_architectural_depth","Add dark non-colliding facade depth and supports behind the new roofs, preserving all route geometry.")]
        public static object FinishArchitecturalDepth()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            var route=Object.FindFirstObjectByType<FoundryCampaignRoute>();
            if(!stage || !route || stage.gameObject.scene.path!=ScenePath) throw new InvalidOperationException("재설계 씬을 여세요.");
            BindFlowAssets(stage);
            var mats=CreateAtmosphereMaterials();
            DressArchitecturalDepth(stage,route,mats);
            AssetDatabase.SaveAssets(); EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            return new { saved=EditorSceneManager.SaveScene(stage.gameObject.scene) };
        }

        private static void DressArchitecturalDepth(FoundryStageController stage,FoundryCampaignRoute route,Material[] mats)
        {
            var grid=stage.transform.Find("GRID - 0.5m Tiles");
            if(grid.Find("09_Architecture_Depth_NoCollision")) return;
            var obj=Child(grid,"09_Architecture_Depth_NoCollision");
            var facade=obj.AddComponent<Tilemap>();
            var renderer=obj.AddComponent<TilemapRenderer>();
            renderer.sortingOrder=-42; renderer.sharedMaterial=mats[2];
            facade.color=new Color(0.23f,0.20f,0.32f);
            var rule=AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(AssetFolder+"/IndustrialNeon_HalfMetre_RuleTile.asset");
            var supports=Child(route.transform,"건축 지지대 · 어두운 비충돌 배경").transform;
            foreach(var section in route.sections)
            {
                foreach(var landing in section.safeLandings)
                {
                    Fill(facade,rule,landing.x-7,landing.y-23,14,19);
                    for(int row=0;row<4;row++)
                    {
                        var beam=RectSprite(supports,"후면 수평 보",landing+new Vector2(0,-7-row*4),new Vector2(14,0.16f),new Color(0.26f,0.24f,0.37f),-38);
                        beam.sharedMaterial=mats[2];
                        for(int column=-1;column<=1;column++)
                            RectSprite(supports,"후면 작은 창",landing+new Vector2(column*4,-9-row*4),new Vector2(0.3f,1),new Color(0.30f,0.20f,0.18f),-37).sharedMaterial=mats[2];
                    }
                }
            }
            // Hang work lights from the authored ceiling, rather than leaving them as floating cones.
            foreach(var light in route.GetComponentsInChildren<SpriteRenderer>().Where(r=>r.name=="천장 작업등").ToArray())
            {
                Vector2 top=light.transform.position;
                float ceiling=top.y+24;
                for(float y=top.y+1;y<top.y+65;y+=0.5f)
                    if(SolidAt(new Vector2(top.x,y))) { ceiling=y; break; }
                var cable=RectSprite(supports,"작업등 지지 케이블",new Vector2(top.x,(top.y+ceiling)*0.5f),new Vector2(0.12f,ceiling-top.y),new Color(0.34f,0.31f,0.40f),-12);
                cable.sharedMaterial=mats[0];
            }
            facade.CompressBounds(); facade.RefreshAllTiles();
        }
    }
}
