// Edit-mode scene authoring only. Does not start Play mode or run tests.
if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode || UnityEditor.EditorApplication.isCompiling)
    throw new System.InvalidOperationException("Use Edit mode after compilation finishes.");
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if (scene.path != "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity" || scene.isDirty)
    throw new System.InvalidOperationException("The saved IronFoundry scene is required before configuring gates.");
var markers = UnityEngine.Object.FindObjectsByType<MagneticSpearPrototype.FoundryStageMarker>(UnityEngine.FindObjectsSortMode.None)
    .Where(m => m.gameObject.scene == scene && m.isActiveAndEnabled && !m.exit).OrderBy(m => m.stationName).ToArray();
var campaign = UnityEditor.AssetDatabase.LoadAssetAtPath<MagneticSpearPrototype.FoundryRobotCampaign>(
    "Assets/MagneticSpearPrototype/Resources/FoundryRobots/Campaign.asset");
if (!campaign || markers.Length != 22 || markers.Any(m => !m.checkpointGate) ||
    markers.Select(m => m.checkpointGate).Distinct().Count() != markers.Length)
    throw new System.InvalidOperationException("Expected the existing 22 checkpoint/gate pairs and robot campaign.");
var plans = markers.Select(marker => {
    var id = marker.checkpointGate.requiredPreviousStageId;
    var parts = id.Split('_');
    if (parts.Length != 3 || parts[0] != "CHECKPOINT" ||
        !int.TryParse(parts[1], out int room) || room < 1 || room > 16 ||
        !int.TryParse(parts[2], out int landing) || landing < 1)
        throw new System.InvalidOperationException("Unexpected checkpoint gate ID: " + id);
    // Entrance doors block access to this room's monsters. They require the
    // preceding room instead. Midpoint doors must allow access to the rest of it.
    int requiredRobotStage = landing == 1 ? room - 1 : 0;
    int enemyCount = campaign.spawns.Count(s => s.stage == requiredRobotStage);
    if (requiredRobotStage > 0 && enemyCount == 0)
        throw new System.InvalidOperationException("No authored encounters for gate " + id);
    return new { marker, id, room, landing, requiredRobotStage, enemyCount };
}).ToArray();
if (plans.Count(p => p.requiredRobotStage > 0) != 15 ||
    plans.Count(p => p.landing > 1) != 6 ||
    plans.Where(p => p.landing == 1).Select(p => p.room).Distinct().Count() != 16)
    throw new System.InvalidOperationException("The entrance/midpoint gate layout has changed.");
string directory = System.IO.Path.GetFullPath("output/CheckpointCombat/" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss"));
System.IO.Directory.CreateDirectory(directory);
string backup = System.IO.Path.Combine(directory, "IronFoundry.before-combat-gates.unity");
System.IO.File.Copy(scene.path, backup, false);
UnityEditor.Undo.IncrementCurrentGroup();
int undoGroup = UnityEditor.Undo.GetCurrentGroup();
UnityEditor.Undo.SetCurrentGroupName("Require saved checkpoints and cleared encounters at stage entrances");
foreach (var plan in plans)
{
    var gate = plan.marker.checkpointGate;
    UnityEditor.Undo.RecordObject(gate, "Configure checkpoint combat requirements");
    gate.requiredCheckpoint = plan.marker;
    gate.requiredRobotStage = plan.requiredRobotStage;
    UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(gate);
    UnityEditor.EditorUtility.SetDirty(gate);
}
UnityEditor.Undo.CollapseUndoOperations(undoGroup);
UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
if (!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene))
    throw new System.IO.IOException("Could not save the scene; backup: " + backup);
var report = new {
    scene = scene.path, backup,
    configured = plans.Length, combatGates = plans.Count(p => p.requiredRobotStage > 0),
    gates = plans.Select(p => new { p.id, p.requiredRobotStage, p.enemyCount,
        checkpoint = p.marker.stationName }).ToArray(),
    saved = !scene.isDirty, testsRun = false, playModeStarted = false
};
System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "gate-requirements.json"),
    Newtonsoft.Json.JsonConvert.SerializeObject(report, Newtonsoft.Json.Formatting.Indented));
return report;
