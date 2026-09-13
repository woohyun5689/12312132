// Asset authoring only: the preview scene is closed after saving the prefab.
// No checkpoint is inserted into a gameplay scene and no Play mode is entered.
if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode || UnityEditor.EditorApplication.isCompiling)
    throw new System.InvalidOperationException("Finish Play mode or script import before creating terminal assets.");
const string imagePath = "Assets/MagneticSpearPrototype/Art/CheckpointTerminal/CheckpointTerminal.png";
const string shaderPath = "Assets/MagneticSpearPrototype/Shaders/CheckpointTerminal.shader";
const string materialFolder = "Assets/MagneticSpearPrototype/Materials/CheckpointTerminal";
const string prefabFolder = "Assets/MagneticSpearPrototype/Prefabs/CheckpointTerminal";
const string idlePath = materialFolder + "/CheckpointTerminalIdle.mat";
const string savedPath = materialFolder + "/CheckpointTerminalSavedPreview.mat";
const string prefabPath = prefabFolder + "/CheckpointTerminalVisual.prefab";
if (UnityEditor.AssetDatabase.LoadMainAssetAtPath(prefabPath))
    throw new System.InvalidOperationException("The terminal prefab already exists; edit it instead of overwriting it.");
void EnsureFolder(string path)
{
    if (UnityEditor.AssetDatabase.IsValidFolder(path)) return;
    string parent = path.Substring(0, path.LastIndexOf('/'));
    EnsureFolder(parent);
    UnityEditor.AssetDatabase.CreateFolder(parent, path.Substring(path.LastIndexOf('/') + 1));
}
EnsureFolder(materialFolder);
EnsureFolder(prefabFolder);
UnityEditor.AssetDatabase.ImportAsset(imagePath);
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
var textureSettings = new UnityEditor.TextureImporterSettings();
importer.ReadTextureSettings(textureSettings);
// Unity preserves source-space sprite dimensions when reducing the texture.
// Set source PPU so the imported 256px canvas is 2.667 world units tall.
importer.GetSourceTextureWidthAndHeight(out int sourceWidth, out int sourceHeight);
textureSettings.spritePixelsPerUnit = sourceHeight / (256f / 96f);
textureSettings.spriteAlignment = (int)UnityEngine.SpriteAlignment.Custom;
textureSettings.spritePivot = new UnityEngine.Vector2(.5f, .08f);
textureSettings.spriteMeshType = UnityEngine.SpriteMeshType.FullRect;
importer.SetTextureSettings(textureSettings);
importer.SaveAndReimport();
var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(shaderPath);
var sprite = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Sprite>(imagePath);
if (!shader || !sprite) throw new System.InvalidOperationException("The terminal shader and sprite must be imported first.");
var idle = new UnityEngine.Material(shader) { name = "Checkpoint Terminal - Idle" };
idle.mainTexture = sprite.texture;
idle.SetFloat("_Saved", 0f);
idle.SetFloat("_SaveAge", 10f);
UnityEditor.AssetDatabase.CreateAsset(idle, idlePath);
var saved = new UnityEngine.Material(idle) { name = "Checkpoint Terminal - Saved Preview" };
saved.SetFloat("_Saved", 1f);
saved.SetFloat("_SaveAge", 1.4f);
UnityEditor.AssetDatabase.CreateAsset(saved, savedPath);
var gameplayScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
bool wasDirty = gameplayScene.isDirty;
var previewScene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
try
{
    var terminal = new UnityEngine.GameObject("Checkpoint Terminal Visual");
    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(terminal, previewScene);
    var renderer = terminal.AddComponent<UnityEngine.SpriteRenderer>();
    renderer.sprite = sprite;
    renderer.sharedMaterial = idle;
    renderer.sortingOrder = 18;
    terminal.AddComponent<MagneticSpearPrototype.FoundryCheckpointTerminalVisual>();
    if (!UnityEditor.PrefabUtility.SaveAsPrefabAsset(terminal, prefabPath))
        throw new System.IO.IOException("Could not save the terminal visual prefab.");
}
finally
{
    UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(previewScene);
}
UnityEditor.AssetDatabase.SaveAssetIfDirty(idle);
UnityEditor.AssetDatabase.SaveAssetIfDirty(saved);
return new {
    image = imagePath, shader = shaderPath, prefab = prefabPath,
    idleMaterial = idlePath, savedPreviewMaterial = savedPath,
    spriteSize = sprite.rect.ToString(),
    sceneDirtyBefore = wasDirty, sceneDirtyAfter = gameplayScene.isDirty,
    shaderMessages = UnityEditor.ShaderUtil.GetShaderMessages(shader).Select(m => new { m.message, severity = m.severity.ToString() }).ToArray(),
    placedInScene = false, testsRun = false, playModeStarted = false
};
