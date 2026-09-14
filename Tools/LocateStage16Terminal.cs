// Read-only scene inventory; no Play mode or tests.
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
return new {
    scene = scene.path, scene.isDirty,
    markers = UnityEngine.Object.FindObjectsByType<MagneticSpearPrototype.FoundryStageMarker>(UnityEngine.FindObjectsSortMode.None)
        .Where(m => m.gameObject.scene == scene && m.isActiveAndEnabled)
        .Select(m => new { id = m.GetInstanceID(), m.stationName, m.exit,
            position = m.transform.position.ToString(), parent = m.transform.parent.name,
            gate = m.checkpointGate ? m.checkpointGate.name : null,
            terminal = m.GetComponentInChildren<MagneticSpearPrototype.FoundryCheckpointTerminalVisual>() != null,
            children = Enumerable.Range(0,m.transform.childCount).Select(i => m.transform.GetChild(i).name).ToArray()
        }).ToArray()
};
