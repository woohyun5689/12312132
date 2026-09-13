// One-time editor cleanup; never enters Play mode or runs a test.
if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode || UnityEditor.EditorApplication.isCompiling)
    throw new System.InvalidOperationException("Finish the current editor transition before archiving.");
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if (scene.path != "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity" || scene.isDirty)
    throw new System.InvalidOperationException("The saved, unmodified IronFoundry scene is required.");
var stage = UnityEngine.Object.FindFirstObjectByType<MagneticSpearPrototype.FoundryStageController>();
var legacy = stage.transform.Find("영상 분석 적용 · 16구역 건축 지형");
var obsolete = legacy ? legacy.Find("월드 고정 중경 건축 · 충돌 없음") : null;
if (!obsolete || legacy.gameObject.activeSelf || obsolete.gameObject.activeInHierarchy)
    throw new System.InvalidOperationException("The expected inactive legacy backdrop was not found.");
if (obsolete.GetComponentsInChildren<UnityEngine.MonoBehaviour>(true).Length != 0 ||
    obsolete.GetComponentsInChildren<UnityEngine.Collider2D>(true).Length != 0 ||
    obsolete.GetComponentsInChildren<UnityEngine.Collider>(true).Length != 0)
    throw new System.InvalidOperationException("The archive target contains gameplay components.");
foreach (var root in scene.GetRootGameObjects())
foreach (var component in root.GetComponentsInChildren<UnityEngine.MonoBehaviour>(true))
{
    if (!component || component.transform.IsChildOf(obsolete)) continue;
    using (var serialized = new UnityEditor.SerializedObject(component))
    {
        var property = serialized.GetIterator();
        while (property.Next(true))
        {
            if (property.propertyType != UnityEditor.SerializedPropertyType.ObjectReference) continue;
            var value = property.objectReferenceValue;
            var referencedObject = value as UnityEngine.GameObject;
            if (value is UnityEngine.Component referencedComponent) referencedObject = referencedComponent.gameObject;
            if (referencedObject && referencedObject.transform.IsChildOf(obsolete))
                throw new System.InvalidOperationException("External reference: " + component.name + "/" + property.propertyPath);
        }
    }
}
string directory = System.IO.Path.GetFullPath("output/PlayEntryOptimization/" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss"));
System.IO.Directory.CreateDirectory(directory);
string backup = System.IO.Path.Combine(directory, "IronFoundry.before-backdrop-archive.unity");
System.IO.File.Copy(scene.path, backup, false);
long beforeBytes = new System.IO.FileInfo(scene.path).Length;
if (new System.IO.FileInfo(backup).Length != beforeBytes)
    throw new System.IO.IOException("The full scene backup did not complete.");
int beforeObjects = scene.GetRootGameObjects().Sum(r => r.GetComponentsInChildren<UnityEngine.Transform>(true).Length);
int archivedObjects = obsolete.GetComponentsInChildren<UnityEngine.Transform>(true).Length;
string archivedHierarchy = stage.name + "/" + legacy.name + "/" + obsolete.name;
UnityEditor.Undo.IncrementCurrentGroup();
int undoGroup = UnityEditor.Undo.GetCurrentGroup();
UnityEditor.Undo.SetCurrentGroupName("Archive inactive legacy backdrop to reduce Play entry loading");
UnityEditor.Undo.DestroyObjectImmediate(obsolete.gameObject);
UnityEditor.Undo.CollapseUndoOperations(undoGroup);
UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
if (!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene))
    throw new System.IO.IOException("Scene save failed; the full original remains in " + backup);
var result = new {
    scene = scene.path, backup, archivedHierarchy, beforeObjects, archivedObjects,
    afterObjects = scene.GetRootGameObjects().Sum(r => r.GetComponentsInChildren<UnityEngine.Transform>(true).Length),
    beforeBytes, afterBytes = new System.IO.FileInfo(scene.path).Length,
    testsRun = false, playModeStarted = false
};
System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "archive-report.json"),
    Newtonsoft.Json.JsonConvert.SerializeObject(result, Newtonsoft.Json.Formatting.Indented));
System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "RESTORE.txt"),
    "Full original scene backup: " + backup + "\n" +
    "Archived inactive hierarchy: " + archivedHierarchy + "\n" +
    "Unity may be unable to keep Undo history for this large hierarchy. Restore from the full scene backup.\n" +
    "With Unity closed copy the backup over " + scene.path + ". Keep the existing scene .meta file.\n");
return result;
