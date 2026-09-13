// Edit-mode asset tuning only. Does not enter Play mode or run tests.
if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode || UnityEditor.EditorApplication.isCompiling)
    throw new System.InvalidOperationException("Apply robot speed tuning in Edit mode after compilation finishes.");
const string path = "Assets/MagneticSpearPrototype/Resources/FoundryRobots/Campaign.asset";
var campaign = UnityEditor.AssetDatabase.LoadAssetAtPath<MagneticSpearPrototype.FoundryRobotCampaign>(path);
if (!campaign) throw new System.InvalidOperationException("Robot campaign asset is missing.");
var before = campaign.profiles.Where(p => p != null).Select(p => new {
    kind = p.kind.ToString(), p.moveSpeedH, p.projectileSpeedH, p.windup, p.cooldown
}).ToArray();
UnityEditor.Undo.RecordObject(campaign, "Increase robot movement and gunfire speed");
foreach (var profile in campaign.profiles)
{
    if (profile == null) continue;
    var defaults = MagneticSpearPrototype.FoundryRobotProfile.Default(profile.kind);
    // Assign exact values so repeating this authoring script cannot compound speed.
    profile.moveSpeedH = defaults.moveSpeedH;
    if (profile.kind == MagneticSpearPrototype.FoundryRobotKind.Gunner)
    {
        profile.projectileSpeedH = defaults.projectileSpeedH;
        profile.windup = defaults.windup;
        profile.cooldown = defaults.cooldown;
    }
}
UnityEditor.EditorUtility.SetDirty(campaign);
UnityEditor.AssetDatabase.SaveAssetIfDirty(campaign);
return new {
    asset = path, before,
    after = campaign.profiles.Where(p => p != null).Select(p => new {
        kind = p.kind.ToString(), p.moveSpeedH, p.projectileSpeedH, p.windup, p.cooldown
    }).ToArray(),
    spawnCount = campaign.spawns.Length,
    saved = !UnityEditor.EditorUtility.IsDirty(campaign), testsRun = false, playModeStarted = false
};
