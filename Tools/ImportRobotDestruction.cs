if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode)
    throw new System.InvalidOperationException("Import destruction assets in Edit mode only.");
var summaries = new System.Collections.Generic.List<string>();
foreach (MagneticSpearPrototype.FoundryRobotKind kind in System.Enum.GetValues(typeof(MagneticSpearPrototype.FoundryRobotKind)))
{
    string path = "Assets/MagneticSpearPrototype/Resources/FoundryRobots/" + kind + "_death.png";
    UnityEditor.AssetDatabase.ImportAsset(path, UnityEditor.ImportAssetOptions.ForceSynchronousImport);
    var importer = UnityEditor.AssetImporter.GetAtPath(path) as UnityEditor.TextureImporter;
    if (!importer) throw new System.InvalidOperationException("Missing destruction sheet " + path);
    importer.textureType = UnityEditor.TextureImporterType.Default;
    importer.sRGBTexture = true;
    importer.filterMode = UnityEngine.FilterMode.Point;
    importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
    importer.mipmapEnabled = false;
    importer.npotScale = UnityEditor.TextureImporterNPOTScale.None;
    importer.maxTextureSize = 2048;
    importer.textureCompression = UnityEditor.TextureImporterCompression.Uncompressed;
    importer.isReadable = false;
    importer.SaveAndReimport();
    var texture = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Texture2D>(path);
    summaries.Add(kind + ": " + texture.width + "x" + texture.height + ", 8 frames");
}
UnityEditor.AssetDatabase.ImportAsset("Assets/MagneticSpearPrototype/Resources/Shaders/RobotDeath.shader", UnityEditor.ImportAssetOptions.ForceSynchronousImport);
var shader = UnityEngine.Resources.Load<UnityEngine.Shader>("Shaders/RobotDeath");
if (!shader) throw new System.InvalidOperationException("Missing destruction shader.");
foreach (var message in UnityEditor.ShaderUtil.GetShaderMessages(shader))
    summaries.Add("Shader: " + message.severity + " " + message.message);
UnityEditor.SceneView.RepaintAll();
return "Destruction imports saved. " + string.Join("; ", summaries) + ". No Play mode or tests.";
