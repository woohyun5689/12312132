var lines = new System.Collections.Generic.List<string>();
foreach (MagneticSpearPrototype.FoundryRobotKind kind in System.Enum.GetValues(typeof(MagneticSpearPrototype.FoundryRobotKind)))
{
    var path = "Assets/MagneticSpearPrototype/Resources/FoundryRobots/" + kind + "_death.png";
    var texture = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Texture2D>(path);
    var importer = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(path);
    lines.Add(kind + ": " + texture.width + "x" + texture.height + ", filter=" + importer.filterMode + ", compression=" + importer.textureCompression + ", mipmaps=" + importer.mipmapEnabled);
}
var shader = UnityEngine.Resources.Load<UnityEngine.Shader>("Shaders/RobotDeath");
lines.Add("Shader=" + (shader ? shader.name : "MISSING"));
if (shader)
    foreach (var message in UnityEditor.ShaderUtil.GetShaderMessages(shader))
        lines.Add(message.severity + ": " + message.message);
lines.Add("Play mode=" + UnityEditor.EditorApplication.isPlaying);
return string.Join("; ", lines);
