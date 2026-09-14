// Edit-mode asset authoring only. Does not enter Play mode or run tests.
if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode || UnityEditor.EditorApplication.isCompiling)
    throw new System.InvalidOperationException("Use Edit mode after script import finishes.");
const string imagePath = "Assets/MagneticSpearPrototype/Art/CheckpointTerminal/Stage16HackingTerminal.png";
var importer = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(imagePath);
var settings = new UnityEditor.TextureImporterSettings();
importer.ReadTextureSettings(settings);
importer.GetSourceTextureWidthAndHeight(out int width, out int height);
// Keep the established world canvas height, align the new footplate to ground.
settings.spritePixelsPerUnit = height / (256f / 96f);
settings.spriteAlignment = (int)UnityEngine.SpriteAlignment.Custom;
settings.spritePivot = new UnityEngine.Vector2(.5f, .105f);
settings.spriteMeshType = UnityEngine.SpriteMeshType.FullRect;
importer.SetTextureSettings(settings);
importer.SaveAndReimport();
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
var terminals = UnityEngine.Object.FindObjectsByType<MagneticSpearPrototype.FoundryHackingTerminalVisual>(UnityEngine.FindObjectsSortMode.None)
    .Where(t => t.gameObject.scene == scene).ToArray();
return new {
    asset = imagePath, width, height,
    scene = scene.path,
    placedTerminals = terminals.Length,
    linkedTerminals = terminals.Count(t => t.checkpoint || t.GetComponentInParent<MagneticSpearPrototype.FoundryStageMarker>()),
    testsRun = false, playModeStarted = false
};
