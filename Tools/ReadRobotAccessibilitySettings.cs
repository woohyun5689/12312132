var markers = UnityEngine.Object.FindObjectsByType<MagneticSpearPrototype.FoundryRobotSceneMarker>(UnityEngine.FindObjectsInactive.Include, UnityEngine.FindObjectsSortMode.None);
var shields = markers.Where(m => m.Definition != null && m.Definition.kind == MagneticSpearPrototype.FoundryRobotKind.Shield).ToArray();
return "Editor scene settings: " + string.Join("; ", shields.Select(m => m.spawnId + " size=" + m.hurtboxPreview.size + " sceneDirty=" + m.gameObject.scene.isDirty)) + "; playMode=" + UnityEditor.EditorApplication.isPlaying;
