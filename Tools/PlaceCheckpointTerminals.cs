// One-time scene authoring. Keeps checkpoint logic, triggers, respawns and gates.
// Does not enter Play mode or run tests.
if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode || UnityEditor.EditorApplication.isCompiling)
    throw new System.InvalidOperationException("Use Edit mode after compilation finishes.");
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if (scene.path != "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity" || scene.isDirty)
    throw new System.InvalidOperationException("The saved IronFoundry scene is required before placement.");
const string prefabPath = "Assets/MagneticSpearPrototype/Prefabs/CheckpointTerminal/CheckpointTerminalVisual.prefab";
var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>(prefabPath);
if (!prefab || !prefab.GetComponent<MagneticSpearPrototype.FoundryCheckpointTerminalVisual>())
    throw new System.InvalidOperationException("The terminal visual prefab is missing.");
var markers = UnityEngine.Object.FindObjectsByType<MagneticSpearPrototype.FoundryStageMarker>(UnityEngine.FindObjectsSortMode.None)
    .Where(m => m.gameObject.scene == scene && m.isActiveAndEnabled && !m.exit).OrderBy(m => m.stationName).ToArray();
if (markers.Length == 0) throw new System.InvalidOperationException("No active save points found.");
// Preflight the exact display-only children so no collider or gameplay script
// can be removed along with an old beacon.
foreach (var marker in markers)
foreach (var name in new[] { "Checkpoint Beacon", "Beacon Base" })
{
    var shape = marker.transform.Find(name);
    if (!shape) continue;
    if (shape.GetComponentsInChildren<UnityEngine.Component>(true)
        .Any(c => !(c is UnityEngine.Transform) && !(c is UnityEngine.SpriteRenderer)))
        throw new System.InvalidOperationException(marker.stationName + ": the old display has additional components.");
}
string directory = System.IO.Path.GetFullPath("output/CheckpointTerminal/Placement_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss"));
System.IO.Directory.CreateDirectory(directory);
string backup = System.IO.Path.Combine(directory, "IronFoundry.before-checkpoint-terminals.unity");
System.IO.File.Copy(scene.path, backup, false);
if (new System.IO.FileInfo(scene.path).Length != new System.IO.FileInfo(backup).Length)
    throw new System.IO.IOException("The scene backup did not complete.");
UnityEditor.Undo.IncrementCurrentGroup();
int undoGroup = UnityEditor.Undo.GetCurrentGroup();
UnityEditor.Undo.SetCurrentGroupName("Replace checkpoint shapes with save terminals");
int placed = 0, removedShapes = 0;
var placements = new System.Collections.Generic.List<object>();
foreach (var marker in markers)
{
    var terminal = marker.GetComponentInChildren<MagneticSpearPrototype.FoundryCheckpointTerminalVisual>(true);
    if (!terminal)
    {
        var host = (UnityEngine.GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab, scene);
        UnityEditor.Undo.RegisterCreatedObjectUndo(host, "Place checkpoint terminal");
        UnityEditor.Undo.SetTransformParent(host.transform, marker.transform, "Attach terminal to checkpoint");
        terminal = host.GetComponent<MagneticSpearPrototype.FoundryCheckpointTerminalVisual>();
        placed++;
    }
    UnityEditor.Undo.RecordObject(terminal.transform, "Align terminal feet and preserve prefab world size");
    var parentScale = marker.transform.lossyScale;
    terminal.transform.localPosition = UnityEngine.Vector3.zero;
    terminal.transform.rotation = UnityEngine.Quaternion.identity;
    terminal.transform.localScale = new UnityEngine.Vector3(
        1f / UnityEngine.Mathf.Max(.001f, UnityEngine.Mathf.Abs(parentScale.x)),
        1f / UnityEngine.Mathf.Max(.001f, UnityEngine.Mathf.Abs(parentScale.y)),
        1f / UnityEngine.Mathf.Max(.001f, UnityEngine.Mathf.Abs(parentScale.z)));
    UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(terminal.transform);
    UnityEditor.Undo.RecordObject(terminal, "Connect save confirmation");
    terminal.checkpoint = marker;
    UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(terminal);
    UnityEditor.EditorUtility.SetDirty(terminal);
    // The shader controls the lamps. The previous whole-beacon color tint must
    // not be applied to the terminal's metal casing.
    UnityEditor.Undo.RecordObject(marker, "Remove obsolete checkpoint lamp reference");
    marker.lamp = null;
    UnityEditor.EditorUtility.SetDirty(marker);
    foreach (var name in new[] { "Checkpoint Beacon", "Beacon Base" })
    {
        var shape = marker.transform.Find(name);
        if (!shape) continue;
        UnityEditor.Undo.DestroyObjectImmediate(shape.gameObject);
        removedShapes++;
    }
    placements.Add(new {
        marker.stationName, position = terminal.transform.position.ToString(),
        worldScale = terminal.transform.lossyScale.ToString(),
        respawn = marker.respawnPosition.ToString(),
        gate = marker.checkpointGate ? marker.checkpointGate.name : null
    });
}
UnityEditor.Undo.CollapseUndoOperations(undoGroup);
UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
if (!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene))
    throw new System.IO.IOException("Could not save the scene; the original is backed up at " + backup);
var report = new { scene = scene.path, backup, activeSavePoints = markers.Length, placed, removedShapes,
    placements, testsRun = false, playModeStarted = false };
System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "placement-report.json"),
    Newtonsoft.Json.JsonConvert.SerializeObject(report, Newtonsoft.Json.Formatting.Indented));
return new { scene = scene.path, backup, activeSavePoints = markers.Length, placed, removedShapes,
    saved = !scene.isDirty, report = System.IO.Path.Combine(directory, "placement-report.json"),
    testsRun = false, playModeStarted = false };
