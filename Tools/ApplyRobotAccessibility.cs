if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode)
    throw new System.InvalidOperationException("Use Edit mode only.");
var campaign = UnityEditor.AssetDatabase.LoadAssetAtPath<MagneticSpearPrototype.FoundryRobotCampaign>(
    "Assets/MagneticSpearPrototype/Resources/FoundryRobots/Campaign.asset");
if (!campaign) throw new System.InvalidOperationException("Robot campaign asset is missing.");
UnityEditor.Undo.RecordObject(campaign, "Give flying robots a counterattack recovery window");
campaign.Profile(MagneticSpearPrototype.FoundryRobotKind.Flyer).recovery = 1.2f;
UnityEditor.EditorUtility.SetDirty(campaign);
UnityEditor.AssetDatabase.SaveAssetIfDirty(campaign);
var markers = UnityEngine.Object.FindObjectsByType<MagneticSpearPrototype.FoundryRobotSceneMarker>(
    UnityEngine.FindObjectsInactive.Include, UnityEngine.FindObjectsSortMode.None);
var changedScenes = new System.Collections.Generic.HashSet<UnityEngine.SceneManagement.Scene>();
int updated = 0;
foreach (var marker in markers)
{
    if (marker.Definition == null || !marker.hurtboxPreview || marker.display.campaign != campaign) continue;
    if (marker.Definition.kind != MagneticSpearPrototype.FoundryRobotKind.Shield) continue;
    var collider = marker.hurtboxPreview;
    UnityEditor.Undo.RecordObject(collider, "Enlarge shield robot hurtbox preview");
    collider.size = MagneticSpearPrototype.FoundryRobotGeometry.HurtboxSize(marker.Definition.kind, campaign.playerHeight);
    collider.offset = UnityEngine.Vector2.up * collider.size.y * .5f;
    UnityEditor.EditorUtility.SetDirty(collider);
    changedScenes.Add(marker.gameObject.scene);
    updated++;
}
System.IO.Directory.CreateDirectory("output/RobotEncounters");
foreach (var scene in changedScenes)
{
    var backup = "output/RobotEncounters/BeforeShieldHurtbox_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + scene.handle + ".unity";
    System.IO.File.Copy(scene.path, backup, false);
    UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
    if (!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene))
        throw new System.InvalidOperationException("Could not save scene " + scene.path);
}
UnityEditor.SceneView.RepaintAll();
return "Saved flyer recovery=1.2 seconds and " + updated + " shield hurtbox previews. No tests or Play mode.";
