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
        [CliCommand("foundry_refine_final_recovery_roof","Give the final short stepping roof an attached overhead exit while preserving its floor and jump path.")]
        public static object RefineFinalRecoveryRoof()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var stage=Object.FindFirstObjectByType<FoundryStageController>();
            if(!stage || stage.gameObject.scene.path!=ScenePath) throw new InvalidOperationException("IronFoundry 씬이 필요합니다.");
            BindFlowAssets(stage);
            var route=stage.GetComponentsInChildren<FoundryCampaignRoute>().Single(r=>r.name==SpatialPassName);
            var recovery=route.transform.Find(RecoveryFlowName);
            if(!recovery) throw new InvalidOperationException("회복 보강 이후에 적용하세요.");
            const string name="16 · 마지막 징검 지붕 · 천장 재출발 보강";
            if(recovery.Find(name)) return new {applied=false};
            var section=route.sections.Single(s=>s.roomNumber==16);var p=section.safeLandings[4];
            Rect rect=SR(p.x-4,Mathf.Round(p.y-.05f)+16,p.x+4,Mathf.Round(p.y-.05f)+24.5f);
            for(float x=rect.xMin+.25f;x<rect.xMax;x+=.5f)
                if(!SolidAt(new Vector2(x,rect.yMax-.25f))) throw new InvalidOperationException("기존 천장 연결부를 확인하세요.");
            // This is the same planned lintel, now selected by the upward-exit check.
            var issues=new List<string>();var planned=PlanRecoveryLintels(route,issues);
            if(issues.Count>0 || !planned.Any(l=>l.room==section && l.landingIndex==4))
                throw new InvalidOperationException("마지막 재출발 계획을 확인하세요: "+string.Join(" / ",issues));
            string backup=AssetDatabase.GenerateUniqueAssetPath("Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeFinalRecoveryRoof.unity");
            if(!EditorSceneManager.SaveScene(stage.gameObject.scene,backup,true)) throw new IOException("백업 실패");
            var tile=AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder+"/Video_SolidInterior.asset");
            var changed=new HashSet<Vector3Int>();
            for(int y=Mathf.RoundToInt(rect.yMin*2);y<rect.yMax*2;y++) for(int x=Mathf.RoundToInt(rect.xMin*2);x<rect.xMax*2;x++)
            {var c=new Vector3Int(x,y,0);steel.SetTile(c,tile);magnetic.SetTile(c,null);changed.Add(c);}
            foreach(var c in changed.ToArray()) foreach(var d in new[]{Vector3Int.left,Vector3Int.right,Vector3Int.up,Vector3Int.down})
                if(RecoverySolid(c+d)) changed.Add(c+d);
            foreach(var c in changed)
            {
                bool exposed=!RecoverySolid(c+Vector3Int.left)||!RecoverySolid(c+Vector3Int.right)||!RecoverySolid(c+Vector3Int.down);
                steel.SetTile(c,exposed?null:tile);magnetic.SetTile(c,exposed?tile:null);
            }
            var root=Child(recovery,name).transform;
            ClipRecoveryOutlines(route.transform.Find("건물 외곽 · 충돌면 표시"),root,new[]{rect});
            ClipRecoveryOutlines(recovery,root,new[]{rect});
            var points=new List<Vector2>();var normals=new List<Vector2>();
            for(int i=0;i<section.anchors.Length;i++)
            {
                var a=section.anchors[i];var n=section.anchorNormals[i];
                if(!magnetic.HasTile(magnetic.WorldToCell(a)) || SolidAt(a+n*.65f) || !VideoBodyClear(a+n*(Mathf.Abs(n.y)>.5f?1.3f:.65f))) continue;
                points.Add(a);normals.Add(n);
            }
            var oldMarks=route.transform.Find("16 · "+section.title);
            if(oldMarks) foreach(var mark in oldMarks.GetComponentsInChildren<SpriteRenderer>()) if(SolidAt(mark.bounds.center)) mark.gameObject.SetActive(false);
            foreach(float dx in new[]{-2f,0,2f})
            {
                Vector2 a=magnetic.GetCellCenterWorld(magnetic.WorldToCell(new Vector2(p.x+dx,rect.yMin+.1f)));
                points.Add(a);normals.Add(Vector2.down);
                RectSprite(root,"창 부착 가능 · 마지막 회복 지붕",a+Vector2.down*.27f,new Vector2(.4f,.1f),new Color(.23f,.65f,.60f),5);
            }
            RectSprite(root,"보 아랫면",new Vector2(rect.center.x,rect.yMin),new Vector2(rect.width,.09f),new Color(.12f,.19f,.19f),3);
            foreach(float x in new[]{rect.xMin,rect.xMax}) RectSprite(root,"보 옆면",new Vector2(x,rect.center.y),new Vector2(.09f,rect.height),new Color(.12f,.19f,.19f),3);
            section.anchors=points.ToArray();section.anchorNormals=normals.ToArray();
            foreach(var map in new[]{steel,magnetic})
            {map.RefreshAllTiles();var c=map.GetComponent<TilemapCollider2D>();if(c)c.ProcessTilemapChanges();}
            Physics2D.SyncTransforms();EditorUtility.SetDirty(route);EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            if(!EditorSceneManager.SaveScene(stage.gameObject.scene)) throw new IOException("최종 회복 지붕 저장 실패. 백업: "+backup);
            return new {applied=true,room=16,landing=5,backup};
        }
    }
}
