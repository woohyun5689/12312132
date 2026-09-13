// Edit-mode asset tuning only. Does not enter Play mode or run tests.
if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode || UnityEditor.EditorApplication.isCompiling)
    throw new System.InvalidOperationException("Set flying speed in Edit mode after compilation finishes.");
const string path = "Assets/MagneticSpearPrototype/Resources/FoundryRobots/Campaign.asset";
var campaign = UnityEditor.AssetDatabase.LoadAssetAtPath<MagneticSpearPrototype.FoundryRobotCampaign>(path);
if (!campaign) throw new System.InvalidOperationException("Robot campaign asset is missing.");
var flyer = campaign.profiles.Single(p => p != null && p.kind == MagneticSpearPrototype.FoundryRobotKind.Flyer);
float previousMoveSpeedH = flyer.moveSpeedH;
UnityEditor.Undo.RecordObject(campaign, "Set flyer movement to ten times its previous speed");
flyer.moveSpeedH = 16.5f;
UnityEditor.EditorUtility.SetDirty(campaign);
UnityEditor.AssetDatabase.SaveAssetIfDirty(campaign);
return new {
    previousMoveSpeedH, flyer.moveSpeedH, flyer.attackSpeedMultiplier,
    saved = !UnityEditor.EditorUtility.IsDirty(campaign), testsRun = false, playModeStarted = false
};
