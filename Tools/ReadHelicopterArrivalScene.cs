var stage = UnityEngine.Object.FindFirstObjectByType<MagneticSpearPrototype.FoundryStageController>();
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
return new { scene = scene.path, dirty = scene.isDirty, playing = UnityEditor.EditorApplication.isPlaying,
    playerStart = stage.playerStart.position, camera = stage.stageCamera.transform.position,
    cameraSize = stage.cameraOrthographicSize, min = stage.cameraMinimum, max = stage.cameraMaximum,
    playerScale = stage.playerStart.lossyScale,
    cameraEnabled = stage.stageCamera.enabled };
