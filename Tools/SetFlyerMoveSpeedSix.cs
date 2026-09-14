var campaign = UnityEditor.AssetDatabase.LoadAssetAtPath<MagneticSpearPrototype.FoundryRobotCampaign>(
    "Assets/MagneticSpearPrototype/Resources/FoundryRobots/Campaign.asset");
if (!campaign) throw new System.InvalidOperationException("Missing robot campaign.");
UnityEditor.Undo.RecordObject(campaign, "Set flyer movement speed to six");
campaign.Profile(MagneticSpearPrototype.FoundryRobotKind.Flyer).moveSpeedH = 6f;
UnityEditor.EditorUtility.SetDirty(campaign);
UnityEditor.AssetDatabase.SaveAssetIfDirty(campaign);
return "Saved Flyer moveSpeedH=" + campaign.Profile(MagneticSpearPrototype.FoundryRobotKind.Flyer).moveSpeedH;
