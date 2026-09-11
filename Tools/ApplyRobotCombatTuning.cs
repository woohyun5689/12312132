if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode)
    throw new System.InvalidOperationException("Apply robot tuning in Edit mode only.");
var campaign = UnityEditor.AssetDatabase.LoadAssetAtPath<MagneticSpearPrototype.FoundryRobotCampaign>(
    "Assets/MagneticSpearPrototype/Resources/FoundryRobots/Campaign.asset");
if (!campaign) throw new System.InvalidOperationException("Robot campaign asset is missing.");
UnityEditor.Undo.RecordObject(campaign, "Increase robot attack ranges and adjust shield turn delay");
foreach (var profile in campaign.profiles)
{
    if (profile == null) continue;
    var defaults = MagneticSpearPrototype.FoundryRobotProfile.Default(profile.kind);
    profile.triggerH = defaults.triggerH;
    profile.reachH = defaults.reachH;
    if (profile.kind == MagneticSpearPrototype.FoundryRobotKind.Shield)
        profile.shieldTurnDelay = .4f;
}
UnityEditor.EditorUtility.SetDirty(campaign);
UnityEditor.AssetDatabase.SaveAssetIfDirty(campaign);
UnityEditor.SceneView.RepaintAll();
return "Saved combat ranges; preserved " + campaign.spawns.Length + " placements. " +
    string.Join("; ", campaign.profiles.Where(p => p != null).Select(p =>
        p.kind + ": trigger=" + p.triggerH + "H, reach=" + p.reachH + "H"));
