// Edit-mode authoring of the final exit marker only. No Play mode or tests.
if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode || UnityEditor.EditorApplication.isCompiling)
    throw new System.InvalidOperationException("Use Edit mode after script import finishes.");
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if (scene.path != "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity")
    throw new System.InvalidOperationException("Open IronFoundry before placement.");
var marker = UnityEngine.Object.FindObjectsByType<MagneticSpearPrototype.FoundryStageMarker>(UnityEngine.FindObjectsSortMode.None)
    .Single(m => m.gameObject.scene == scene && m.isActiveAndEnabled && m.exit && m.stationName == "산업 지구 탈출");
if (marker.GetComponentInChildren<MagneticSpearPrototype.FoundryHackingTerminalVisual>(true))
    throw new System.InvalidOperationException("The final terminal is already placed.");
const string imagePath = "Assets/MagneticSpearPrototype/Art/CheckpointTerminal/Stage16HackingTerminal.png";
const string shaderPath = "Assets/MagneticSpearPrototype/Shaders/Stage16HackingTerminal.shader";
const string materialPath = "Assets/MagneticSpearPrototype/Materials/CheckpointTerminal/Stage16HackingTerminal.mat";
var importer = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(imagePath);
importer.textureType = UnityEditor.TextureImporterType.Sprite;
importer.spriteImportMode = UnityEditor.SpriteImportMode.Single;
importer.npotScale = UnityEditor.TextureImporterNPOTScale.None;
importer.filterMode = UnityEngine.FilterMode.Point;
importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
importer.mipmapEnabled = false;
importer.alphaIsTransparency = true;
importer.maxTextureSize = 256;
importer.textureCompression = UnityEditor.TextureImporterCompression.Uncompressed;
var settings = new UnityEditor.TextureImporterSettings();
importer.ReadTextureSettings(settings);
importer.GetSourceTextureWidthAndHeight(out int width, out int height);
settings.spritePixelsPerUnit = height / (256f / 96f);
settings.spriteAlignment = (int)UnityEngine.SpriteAlignment.Custom;
settings.spritePivot = new UnityEngine.Vector2(.5f, .105f);
settings.spriteMeshType = UnityEngine.SpriteMeshType.FullRect;
importer.SetTextureSettings(settings);
importer.SaveAndReimport();
var sprite = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Sprite>(imagePath);
var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(shaderPath);
if (!sprite || !shader) throw new System.InvalidOperationException("Missing terminal assets.");
var material = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Material>(materialPath);
if (!material)
{
    material = new UnityEngine.Material(shader) { name = "Stage16HackingTerminal" };
    material.mainTexture = sprite.texture;
    UnityEditor.AssetDatabase.CreateAsset(material, materialPath);
}
UnityEditor.AssetDatabase.SaveAssetIfDirty(material);
string backupDirectory = System.IO.Path.GetFullPath("output/HackingTerminal_20260914/stage16-placement");
System.IO.Directory.CreateDirectory(backupDirectory);
// Save a copy including pre-existing unsaved editor changes before our edit.
string backup = System.IO.Path.Combine(backupDirectory, "IronFoundry.before-stage16-" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".unity");
if (!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, backup, true))
    throw new System.IO.IOException("Could not preserve the current scene before placement.");
UnityEditor.Undo.IncrementCurrentGroup();
int undoGroup = UnityEditor.Undo.GetCurrentGroup();
UnityEditor.Undo.SetCurrentGroupName("Apply hacking terminal to stage 16 exit only");
var host = new UnityEngine.GameObject("Stage 16 Final Hacking Terminal");
UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(host, scene);
UnityEditor.Undo.RegisterCreatedObjectUndo(host, "Create final hacking terminal");
UnityEditor.Undo.SetTransformParent(host.transform, marker.transform, "Attach final terminal");
host.transform.localPosition = UnityEngine.Vector3.zero;
host.transform.rotation = UnityEngine.Quaternion.identity;
var parentScale = marker.transform.lossyScale;
host.transform.localScale = new UnityEngine.Vector3(1f / parentScale.x, 1f / parentScale.y, 1f / parentScale.z);
var renderer = UnityEditor.Undo.AddComponent<UnityEngine.SpriteRenderer>(host);
renderer.sprite = sprite;
renderer.sharedMaterial = material;
renderer.sortingOrder = 18;
var visual = UnityEditor.Undo.AddComponent<MagneticSpearPrototype.FoundryHackingTerminalVisual>(host);
visual.checkpoint = marker;
foreach (var childName in new[] { "Checkpoint Beacon", "Beacon Base" })
{
    var oldDisplay = marker.transform.Find(childName);
    if (!oldDisplay) continue;
    foreach (var oldRenderer in oldDisplay.GetComponentsInChildren<UnityEngine.SpriteRenderer>(true))
    {
        UnityEditor.Undo.RecordObject(oldRenderer, "Hide replaced final beacon display");
        oldRenderer.enabled = false;
    }
}
UnityEditor.Undo.CollapseUndoOperations(undoGroup);
UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
if (!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene))
    throw new System.IO.IOException("Could not save the final terminal placement.");
var report = new { marker.stationName, position = host.transform.position.ToString(),
    scene = scene.path, saved = !scene.isDirty, backup,
    normalTerminals = UnityEngine.Object.FindObjectsByType<MagneticSpearPrototype.FoundryCheckpointTerminalVisual>(UnityEngine.FindObjectsSortMode.None).Count(t => t.gameObject.scene == scene),
    hackingTerminals = UnityEngine.Object.FindObjectsByType<MagneticSpearPrototype.FoundryHackingTerminalVisual>(UnityEngine.FindObjectsSortMode.None).Count(t => t.gameObject.scene == scene),
    testsRun = false, playModeStarted = false };
System.IO.File.WriteAllText(System.IO.Path.Combine(backupDirectory, "placement-report.json"), Newtonsoft.Json.JsonConvert.SerializeObject(report, Newtonsoft.Json.Formatting.Indented));
return report;
