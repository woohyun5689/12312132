var campaign = UnityEditor.AssetDatabase.LoadAssetAtPath<MagneticSpearPrototype.FoundryRobotCampaign>(
    "Assets/MagneticSpearPrototype/Resources/FoundryRobots/Campaign.asset");
if (!campaign) throw new System.InvalidOperationException("Missing robot campaign.");
UnityEditor.Undo.RecordObject(campaign, "Set flyer movement and speed cap to four");
campaign.Profile(MagneticSpearPrototype.FoundryRobotKind.Flyer).moveSpeedH = 4f;
UnityEditor.EditorUtility.SetDirty(campaign);
UnityEditor.AssetDatabase.SaveAssetIfDirty(campaign);
return "Saved Flyer movement=4, world movement speed cap=4 units/second.";
