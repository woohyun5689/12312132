using System;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryRobotSceneTools
    {
        private const string PreviewAsset="Assets/MagneticSpearPrototype/Art/RobotScenePreviews.asset";
        private static readonly Color Hurt=new(.1f,.95f,1f,.95f);
        private static readonly Color Trigger=new(1f,.83f,.12f,.65f);
        private static readonly Color Attack=new(1f,.22f,.2f,.85f);

        [MenuItem("Tools/Iron Foundry/Robots/Show Robots and Ranges in Scene")]
        public static void MenuShow() => Show();

        [CliCommand("foundry_robot_show_in_scene","Synchronize selectable EditorOnly robot markers and combat overlays with the saved campaign, then save the scene. No Play mode or tests.")]
        public static object Show()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Use Edit mode to place scene markers.");
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            var campaign=AssetDatabase.LoadAssetAtPath<FoundryRobotCampaign>(FoundryRobotAuthoring.CampaignPath);
            if(!stage || !campaign) throw new InvalidOperationException("The foundry scene and saved campaign are required.");
            var library=AssetDatabase.LoadAssetAtPath<ReviewedCharacterLibrary>(PreviewAsset);
            if(!library)
            {
                library=ScriptableObject.CreateInstance<ReviewedCharacterLibrary>();
                AssetDatabase.CreateAsset(library,PreviewAsset);
            }
            var sprites=library.sprites?.Where(s=>s).ToList() ?? new System.Collections.Generic.List<Sprite>();
            foreach(var kind in Enum.GetValues(typeof(FoundryRobotKind)).Cast<FoundryRobotKind>())
            {
                string name=kind+"_scene_preview";
                if(sprites.Any(s=>s.name==name)) continue;
                var texture=Resources.Load<Texture2D>("FoundryRobots/"+kind+"_walk");
                if(!texture)throw new InvalidOperationException("Missing walking atlas for "+kind);
                var sprite=Sprite.Create(texture,new Rect(0,0,64,64),new Vector2(28f/64,3f/64),49f/1.75f);
                sprite.name=name;AssetDatabase.AddObjectToAsset(sprite,library);sprites.Add(sprite);
            }
            library.sprites=sprites.ToArray();EditorUtility.SetDirty(library);AssetDatabase.SaveAssetIfDirty(library);

            string backup="output/RobotEncounters/BeforeSceneMarkers_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity";
            Directory.CreateDirectory("output/RobotEncounters");
            File.Copy(stage.gameObject.scene.path,backup,false);
            Undo.IncrementCurrentGroup();int undo=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Show robot placements and combat ranges");
            var display=stage.GetComponentInChildren<FoundryRobotSceneDisplay>(true);
            if(!display)
            {
                var root=new GameObject("MONSTERS - 씬 배치 · 히트박스 · 공격 범위");
                Undo.RegisterCreatedObjectUndo(root,"Create robot scene display");root.transform.SetParent(stage.transform,false);
                display=Undo.AddComponent<FoundryRobotSceneDisplay>(root);
            }
            Undo.RecordObject(display,"Configure robot scene display");
            display.gameObject.tag="EditorOnly";display.campaign=campaign;
            display.showHitboxes=display.showTriggerRanges=display.showAttackRanges=display.showLabels=true;
            var existing=display.GetComponentsInChildren<FoundryRobotSceneMarker>(true).ToDictionary(m=>m.spawnId);
            foreach(var group in campaign.spawns.GroupBy(s=>s.stage))
            {
                string folderName=$"Stage {group.Key:00} · {group.Count()}마리";
                var folder=display.transform.Cast<Transform>().FirstOrDefault(t=>t.name.StartsWith($"Stage {group.Key:00} · "));
                if(folder && folder.name!=folderName)
                { Undo.RecordObject(folder.gameObject,"Update stage robot count");folder.name=folderName; }
                if(!folder)
                {
                    var go=new GameObject(folderName);Undo.RegisterCreatedObjectUndo(go,"Create stage robot folder");
                    go.transform.SetParent(display.transform,false);go.tag="EditorOnly";folder=go.transform;
                }
                foreach(var spawn in group)
                {
                    if(!existing.TryGetValue(spawn.id,out var marker))
                    {
                        var go=new GameObject(spawn.id+" · "+Name(spawn.kind));
                        Undo.RegisterCreatedObjectUndo(go,"Create robot marker");go.transform.SetParent(folder,false);go.tag="EditorOnly";
                        marker=Undo.AddComponent<FoundryRobotSceneMarker>(go);
                        marker.preview=Undo.AddComponent<SpriteRenderer>(go);
                        var hurtbox=new GameObject("Hurtbox - 피격 영역");
                        Undo.RegisterCreatedObjectUndo(hurtbox,"Create visible hurtbox");hurtbox.transform.SetParent(go.transform,false);hurtbox.tag="EditorOnly";
                        marker.hurtboxPreview=Undo.AddComponent<BoxCollider2D>(hurtbox);
                    }
                    Undo.RecordObject(marker,"Link robot marker");marker.display=display;marker.spawnId=spawn.id;
                    marker.preview.sprite=sprites.Single(s=>s.name==spawn.kind+"_scene_preview");marker.preview.sortingOrder=16;
                    marker.RefreshFromCampaign();EditorUtility.SetDirty(marker);
                }
            }
            Undo.CollapseUndoOperations(undo);
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            EditorSceneManager.SaveScene(stage.gameObject.scene);
            var first=display.GetComponentsInChildren<FoundryRobotSceneMarker>().First();
            Selection.activeGameObject=first.gameObject;
            var view=SceneView.lastActiveSceneView ?? EditorWindow.GetWindow<SceneView>();
            view.in2DMode=true;view.drawGizmos=true;
            view.Frame(new Bounds(first.transform.position+Vector3.up*1.2f,new Vector3(23,15,1)),false);
            SceneView.RepaintAll();
            return new{scene=stage.gameObject.scene.path,markers=campaign.spawns.Length,stages=campaign.spawns.GroupBy(s=>s.stage).Count(),
                root=display.name,backup,legend="Cyan: hurtbox / Yellow: attack trigger / Red: damage range",testsRun=false};
        }

        public static string Name(FoundryRobotKind kind)=>kind switch
        {
            FoundryRobotKind.Flyer=>"비행 돌진형",FoundryRobotKind.Gunner=>"사격형",
            FoundryRobotKind.Shield=>"방패형",FoundryRobotKind.Leaper=>"도약 베기형",_=>"자폭형"
        };

        [DrawGizmo(GizmoType.Selected|GizmoType.NonSelected)]
        private static void DrawMarker(FoundryRobotSceneMarker marker,GizmoType flags)
        {
            if(Application.isPlaying || !marker.display || !marker.display.gameObject.activeInHierarchy) return;
            var def=marker.Definition;if(def==null)return;
            float h=marker.display.campaign.playerHeight;
            var p=marker.display.campaign.Profile(def.kind);
            Draw(def.kind,p,marker.transform.position,-1,h,marker.display,
                (flags&GizmoType.Selected)!=0,$"{def.stage:00} · {Name(def.kind)}");
        }

        [DrawGizmo(GizmoType.Selected|GizmoType.NonSelected)]
        private static void DrawLive(FoundryRobotEnemy enemy,GizmoType flags)
        {
            if(!Application.isPlaying || !enemy.IsAlive || enemy.Profile==null)return;
            Draw(enemy.Kind,enemy.Profile,enemy.transform.position,enemy.Facing,enemy.HeightUnit,null,
                (flags&GizmoType.Selected)!=0,$"{enemy.StageNumber:00} · {Name(enemy.Kind)}",enemy);
        }

        private static void Draw(FoundryRobotKind kind,FoundryRobotProfile profile,Vector2 foot,float facing,float h,
            FoundryRobotSceneDisplay display,bool selected,string label,FoundryRobotEnemy live=null)
        {
            var oldColor=Handles.color;var oldDepth=Handles.zTest;Handles.zTest=CompareFunction.Always;
            var size=FoundryRobotGeometry.BodySize(kind,h);var center=foot+Vector2.up*size.y*.5f;
            bool hurt=!display||display.showHitboxes, trigger=!display||display.showTriggerRanges,
                attack=!display||display.showAttackRanges,labels=!display||display.showLabels;
            var hurtSize=live && live.HurtboxCollider ? live.HurtboxCollider.size : FoundryRobotGeometry.HurtboxSize(kind,h);
            var hurtCenter=live && live.HurtboxCollider ? (Vector2)live.HurtboxCollider.bounds.center : foot+Vector2.up*hurtSize.y*.5f;
            if(hurt) Box(new Bounds(hurtCenter,new Vector3(hurtSize.x,hurtSize.y,0)),Hurt,selected ? .08f : .025f);
            if(trigger)
            {
                Handles.color=Trigger;
                if(kind==FoundryRobotKind.Shield)
                    Box(new Bounds(center+Vector2.right*facing*profile.triggerH*h*.5f,new Vector3(profile.triggerH*h,1.6f*h,0)),Trigger,0);
                else if(kind==FoundryRobotKind.Leaper)
                {
                    for(int side=-1;side<=1;side+=2)
                        Box(new Bounds(center+Vector2.right*side*(1.5f+profile.triggerH)*.5f*h,
                            new Vector3(Mathf.Max(0,profile.triggerH-1.5f)*h,3*h,0)),Trigger,0);
                }
                else if(kind==FoundryRobotKind.Gunner) ClippedDisc(center,profile.triggerH*h,2*h);
                else if(kind==FoundryRobotKind.Flyer) ClippedDisc(center,profile.triggerH*h,.9f*h);
                else Handles.DrawWireDisc(center,Vector3.forward,profile.triggerH*h);
            }
            if(attack)
            {
                Handles.color=Attack;
                var direction=Vector2.right*facing;
                if(kind==FoundryRobotKind.Shield)
                    Box(FoundryRobotGeometry.MeleeBounds(foot,center,facing,profile.reachH*h,h,false),Attack,selected ? .07f : .015f);
                else if(kind==FoundryRobotKind.Reactor)
                    Handles.DrawWireDisc(center,Vector3.forward,profile.reachH*h);
                else if(kind==FoundryRobotKind.Gunner)
                {
                    var end=center+direction*profile.reachH*h;
                    Handles.DrawAAPolyLine(selected?3:2,center,end);Arrow(end,direction,.16f*h);
                    if(selected)Handles.Label(end+Vector2.up*.15f,$"탄환 최대 {profile.reachH*h:0.##}m · 방향 예시",LabelStyle(Attack));
                }
                else if(kind==FoundryRobotKind.Flyer)
                {
                    var end=live && live.State==FoundryRobotState.Active ? live.LockedTarget : center+direction*profile.reachH*h;
                    var d=(end-center).normalized;var normal=new Vector2(-d.y,d.x)*FoundryRobotGeometry.DiveHalfWidthH*h;
                    Handles.DrawAAPolyLine(2,center+normal,end+normal);Handles.DrawAAPolyLine(2,center-normal,end-normal);
                    Handles.DrawWireDisc(center,Vector3.forward,FoundryRobotGeometry.DiveHalfWidthH*h);
                    Handles.DrawWireDisc(end,Vector3.forward,FoundryRobotGeometry.DiveHalfWidthH*h);Arrow(end,d,.16f*h);
                }
                else
                {
                    var landing=live && (live.State==FoundryRobotState.Active||live.State==FoundryRobotState.Windup)?
                        live.LockedTarget : foot+direction*profile.triggerH*h;
                    var b=FoundryRobotGeometry.MeleeBounds(landing,landing,facing,profile.reachH*h,h,true);
                    Box(b,Attack,selected ? .07f : .015f);
                    var previous=foot;
                    for(int i=1;i<=16;i++)
                    {float t=i/16f;var point=Vector2.Lerp(foot,landing,t)+Vector2.up*Mathf.Sin(t*Mathf.PI)*1.4f*h;Handles.DrawDottedLine(previous,point,4);previous=point;}
                    if(selected)Handles.Label(landing+Vector2.up*1.1f*h,"착지 피해 범위 · 위치 예시",LabelStyle(Attack));
                }
            }
            if(labels)
            {
                string detail=selected?$"\n피격 {size.x:0.##}×{size.y:0.##}m · 개시 {profile.triggerH*h:0.##}m · 예고 {profile.windup:0.##}초":"";
                Handles.Label(foot+Vector2.up*(size.y+.3f),label+detail,LabelStyle(Color.white));
            }
            Handles.color=oldColor;Handles.zTest=oldDepth;
        }
        private static GUIStyle LabelStyle(Color color)
        {var style=new GUIStyle(EditorStyles.boldLabel);style.normal.textColor=color;style.fontSize=11;return style;}
        private static void Arrow(Vector2 end,Vector2 d,float size)
        {var n=new Vector2(-d.y,d.x);Handles.DrawAAPolyLine(2,end-d*size+n*size*.6f,end,end-d*size-n*size*.6f);}
        private static void Box(Bounds bounds,Color color,float alpha)
        {
            var p=new[]{new Vector3(bounds.min.x,bounds.min.y),new Vector3(bounds.max.x,bounds.min.y),
                new Vector3(bounds.max.x,bounds.max.y),new Vector3(bounds.min.x,bounds.max.y)};
            var fill=color;fill.a=alpha;Handles.DrawSolidRectangleWithOutline(p,fill,color);
        }
        private static void ClippedDisc(Vector2 center,float radius,float halfHeight)
        {
            var points=new Vector3[65];
            for(int i=0;i<=64;i++)
            {float a=i*Mathf.PI*2/64;points[i]=center+new Vector2(Mathf.Cos(a)*radius,Mathf.Clamp(Mathf.Sin(a)*radius,-halfHeight,halfHeight));}
            Handles.DrawAAPolyLine(1.5f,points);
        }
    }

    [CustomEditor(typeof(FoundryRobotSceneDisplay))]
    public sealed class FoundryRobotSceneDisplayInspector:UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            EditorGUILayout.HelpBox("청록: 피격 히트박스\n노랑: 공격 시작 조건\n빨강: 실제 피해 모양 / 방향·착지 예시\nScene의 Gizmos를 켜면 선택하지 않은 몬스터도 표시됩니다.",MessageType.Info);
            DrawDefaultInspector();
            if(GUI.changed)SceneView.RepaintAll();
        }
    }

    [CustomEditor(typeof(FoundryRobotSceneMarker))]
    public sealed class FoundryRobotSceneMarkerInspector:UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var marker=(FoundryRobotSceneMarker)target;var def=marker.Definition;
            if(def==null){EditorGUILayout.HelpBox("배치 데이터를 찾을 수 없습니다.",MessageType.Warning);return;}
            EditorGUILayout.LabelField($"Stage {def.stage:00} · {FoundryRobotSceneTools.Name(def.kind)}",EditorStyles.boldLabel);
            EditorGUILayout.LabelField("배치 ID",def.id);
            EditorGUILayout.HelpBox("청록은 몸체 피격 영역, 노랑은 공격 개시 범위, 빨강은 피해 범위입니다. 사격·돌진은 방향 예시, 도약은 착지 예시를 표시합니다.\n피격 Collider는 플레이에서 활성화되며, 이 씬 미리보기는 게임 화면에 중복 생성되지 않습니다.",MessageType.Info);
            EditorGUI.BeginChangeCheck();var position=EditorGUILayout.Vector2Field("배치 위치",def.position);
            if(EditorGUI.EndChangeCheck())ApplyPosition(marker,position);
            if(GUILayout.Button("현재 Transform 위치를 실제 배치에 반영"))ApplyPosition(marker,marker.transform.position);
            if(GUILayout.Button("배치 데이터 위치로 되돌리기"))marker.RefreshFromCampaign();
            if(GUILayout.Button("공격 수치와 전체 배치 설정 열기"))Selection.activeObject=marker.display.campaign;
        }
        private void OnSceneGUI()
        {
            var marker=(FoundryRobotSceneMarker)target;if(marker.Definition==null)return;
            EditorGUI.BeginChangeCheck();var p=Handles.PositionHandle(marker.transform.position,Quaternion.identity);
            if(EditorGUI.EndChangeCheck())ApplyPosition(marker,p);
        }
        private static void ApplyPosition(FoundryRobotSceneMarker marker,Vector2 position)
        {
            var def=marker.Definition;var campaign=marker.display.campaign;
            float dx=position.x-def.position.x;
            var patrol=def.patrolX+Vector2.one*dx;
            var gates=marker.GetComponentInParent<FoundryStageController>().GetComponentsInChildren<FoundryStageGate2D>()
                .Where(g=>g.isActiveAndEnabled).ToArray();
            if(!FoundryRobotAuthoring.DoorSafe(def,position,patrol,gates,campaign.playerHeight))
            {
                Debug.LogWarning("문 주변 3H와 문 뒤에는 몬스터 또는 순찰 경로를 배치할 수 없습니다. 문을 여는 데 필요한 몬스터는 문 앞에 있어야 합니다.",marker);
                marker.RefreshFromCampaign();return;
            }
            Undo.RecordObject(campaign,"Move robot spawn");Undo.RecordObject(marker.transform,"Move robot marker");
            def.position=position;def.patrolX=patrol;
            marker.RefreshFromCampaign();EditorUtility.SetDirty(campaign);AssetDatabase.SaveAssetIfDirty(campaign);
            EditorSceneManager.MarkSceneDirty(marker.gameObject.scene);SceneView.RepaintAll();
        }
    }
}
