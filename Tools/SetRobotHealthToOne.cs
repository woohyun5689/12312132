var campaign = UnityEditor.AssetDatabase.LoadAssetAtPath<MagneticSpearPrototype.FoundryRobotCampaign>(
    "Assets/MagneticSpearPrototype/Resources/FoundryRobots/Campaign.asset");
if (!campaign) throw new System.InvalidOperationException("Robot campaign asset is missing.");
UnityEditor.Undo.RecordObject(campaign, "Set all robot health to one");
foreach (var profile in campaign.profiles)
    if (profile != null) profile.health = 1f;
UnityEditor.EditorUtility.SetDirty(campaign);
UnityEditor.AssetDatabase.SaveAssetIfDirty(campaign);
UnityEditor.SceneView.RepaintAll();
return string.Join("; ", campaign.profiles.Where(p => p != null).Select(p => p.kind + " HP=" + p.health));
