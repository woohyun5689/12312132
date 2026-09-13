// Edit-mode asset tuning only. Does not enter Play mode or run tests.
if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode || UnityEditor.EditorApplication.isCompiling)
    throw new System.InvalidOperationException("Apply attack pacing in Edit mode after compilation finishes.");
const string path = "Assets/MagneticSpearPrototype/Resources/FoundryRobots/Campaign.asset";
var campaign = UnityEditor.AssetDatabase.LoadAssetAtPath<MagneticSpearPrototype.FoundryRobotCampaign>(path);
if (!campaign) throw new System.InvalidOperationException("Robot campaign asset is missing.");
UnityEditor.Undo.RecordObject(campaign, "Double robot attacks and quadruple flying attacks");
foreach (var profile in campaign.profiles)
{
    if (profile == null) continue;
    // Exact assignment avoids compounding the multiplier if this script is repeated.
    profile.attackSpeedMultiplier = profile.kind == MagneticSpearPrototype.FoundryRobotKind.Flyer ? 4f : 2f;
}
UnityEditor.EditorUtility.SetDirty(campaign);
UnityEditor.AssetDatabase.SaveAssetIfDirty(campaign);
return new {
    asset = path,
    profiles = campaign.profiles.Where(p => p != null).Select(p => new {
        kind = p.kind.ToString(), p.attackSpeedMultiplier, p.moveSpeedH,
        windupSeconds = p.windup / p.attackSpeedMultiplier,
        recoverySeconds = p.recovery / p.attackSpeedMultiplier,
        cooldownSeconds = p.cooldown / p.attackSpeedMultiplier,
        projectileSpeedH = p.projectileSpeedH * p.attackSpeedMultiplier
    }).ToArray(),
    spawnCount = campaign.spawns.Length,
    saved = !UnityEditor.EditorUtility.IsDirty(campaign), testsRun = false, playModeStarted = false
};
