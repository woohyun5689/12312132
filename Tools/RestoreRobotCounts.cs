if(UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode)
    throw new System.InvalidOperationException("Restore counts in Edit mode only.");
const string assetPath="Assets/MagneticSpearPrototype/Resources/FoundryRobots/Campaign.asset";
var campaign=UnityEditor.AssetDatabase.LoadAssetAtPath<MagneticSpearPrototype.FoundryRobotCampaign>(assetPath);
if(!campaign) throw new System.InvalidOperationException("Missing campaign.");
int[] counts={3,3,4,4,4,5,5,5,5,6,6,6,6,7,7,7};
var keep=new System.Collections.Generic.List<MagneticSpearPrototype.FoundryRobotSpawn>();
for(int stage=1;stage<=16;stage++)
{
    var group=campaign.spawns.Where(s=>s.stage==stage).OrderBy(s=>s.id,System.StringComparer.Ordinal).ToArray();
    if(group.Length<counts[stage-1]) throw new System.InvalidOperationException("Missing original spawns in stage "+stage);
    keep.AddRange(group.Take(counts[stage-1]));
}
var ids=new System.Collections.Generic.HashSet<string>(keep.Select(s=>s.id));
string stamp=System.DateTime.Now.ToString("yyyyMMdd_HHmmss");
System.IO.Directory.CreateDirectory("output/RobotEncounters");
System.IO.File.Copy(assetPath,"output/RobotEncounters/Campaign.before-count-restore_"+stamp+".asset",false);
UnityEditor.Undo.RecordObject(campaign,"Restore 83 robot encounters");
int removed=campaign.spawns.Length-keep.Count;
campaign.spawns=keep.ToArray();
UnityEditor.EditorUtility.SetDirty(campaign);
UnityEditor.AssetDatabase.SaveAssetIfDirty(campaign);
System.IO.File.WriteAllLines("output/RobotEncounters/placements.csv",new[]{"stage,id,type,x,y,patrolMin,patrolMax"}.Concat(keep.Select(p=>
    System.FormattableString.Invariant($"{p.stage},{p.id},{p.kind},{p.position.x:F2},{p.position.y:F2},{p.patrolX.x:F2},{p.patrolX.y:F2}"))));
var scenes=new System.Collections.Generic.HashSet<UnityEngine.SceneManagement.Scene>();
foreach(var marker in UnityEngine.Object.FindObjectsByType<MagneticSpearPrototype.FoundryRobotSceneMarker>(UnityEngine.FindObjectsInactive.Include,UnityEngine.FindObjectsSortMode.None))
{
    if(!marker.display || marker.display.campaign!=campaign) continue;
    scenes.Add(marker.gameObject.scene);
    if(!ids.Contains(marker.spawnId)) UnityEditor.Undo.DestroyObjectImmediate(marker.gameObject);
    else if(marker.transform.parent && marker.transform.parent!=marker.display.transform)
    {
        var folder=marker.transform.parent.gameObject;
        UnityEditor.Undo.RecordObject(folder,"Restore stage encounter count label");
        int stage=marker.Definition.stage;
        folder.name=$"Stage {stage:00} · {counts[stage-1]}마리";
    }
}
foreach(var scene in scenes)
{
    System.IO.File.Copy(scene.path,"output/RobotEncounters/Scene.before-count-restore_"+stamp+"_"+scene.handle+".unity",false);
    UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
    if(!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene)) throw new System.InvalidOperationException("Scene save failed.");
}
UnityEditor.SceneView.RepaintAll();
return "Saved "+keep.Count+" robots; removed "+removed+" additions; flyers="+keep.Count(s=>s.kind==MagneticSpearPrototype.FoundryRobotKind.Flyer)+". Tests not run.";
