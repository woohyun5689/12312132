UnityEditor.AssetDatabase.Refresh();
foreach (var name in new[] { "Body", "Rotor" })
    UnityEditor.AssetDatabase.ImportAsset("Assets/MagneticSpearPrototype/Resources/HelicopterArrival/" + name + ".png", UnityEditor.ImportAssetOptions.ForceUpdate);
return new { imported = true, sceneDirty = UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty };
