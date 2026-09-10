using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>
    /// Scene-camera-only draw calls. No scene objects, saved transforms, camera
    /// targets or authoring offsets are moved to follow the editor viewport.
    /// </summary>
    [InitializeOnLoad]
    public static class FoundryParallaxScenePreview
    {
        private const string Preference = "Foundry.Parallax.ScenePreview";
        private const string Menu = "Tools/자기창/화면/씬 편집 구역 원경 미리보기";
        private sealed class Frame
        {
            public Camera camera;
            public CommandBuffer commands;
            public readonly List<SpriteRenderer> suppressed = new();
        }
        private sealed class Suppression { public bool original; public int count; }
        private static readonly Dictionary<Camera, Frame> frames = new();
        private static readonly Dictionary<SpriteRenderer, Suppression> suppressed = new();
        private static readonly Dictionary<Sprite, Mesh> meshes = new();
        private static bool warned;
        public static bool Enabled => SessionState.GetBool(Preference, true);
        public static int PendingCameraFrames => frames.Count;
        public static int TemporarilySuppressedRenderers => suppressed.Count;

        static FoundryParallaxScenePreview()
        {
            Camera.onPreCull += BeforeCamera;
            Camera.onPostRender += AfterCamera;
            SceneView.duringSceneGui += SceneGUI;
            AssemblyReloadEvents.beforeAssemblyReload += Cleanup;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.quitting += Cleanup;
            // A rendering exception must not leave a renderer suppressed until
            // a future Scene camera happens to render. Callbacks are synchronous.
            EditorApplication.update += ReleaseAbandonedFrames;
        }

        [MenuItem(Menu)] private static void Toggle() => SetEnabled(!Enabled);
        [MenuItem(Menu, true)] private static bool ValidateMenu() { UnityEditor.Menu.SetChecked(Menu, Enabled); return true; }
        public static void SetEnabled(bool value)
        { Cleanup(); SessionState.SetBool(Preference, value); warned = false; SceneView.RepaintAll(); }

        [CliCommand("foundry_parallax_scene_preview", "Enable/disable editor-camera-only parallax preview. No scene/camera/transform edits or save; the game camera is never used as the preview target.")]
        public static object SetPreview(bool enabled = true) { SetEnabled(enabled); return Status(); }

        [CliCommand("foundry_parallax_scene_preview_status", "Read actual stored parallax bounds and the independent current Scene-view preview location; no reposition or save.")]
        public static object Status()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var backdrop = stage ? stage.GetComponentInChildren<FoundryBackdropLayers>(true) : null;
            var view = SceneView.lastActiveSceneView;
            var renderers = backdrop?.AuthoredTiles?.Where(r => r).ToArray() ?? Array.Empty<SpriteRenderer>();
            return new { enabled = Enabled, editOnly = true, eligibleView = view && EligibleCamera(view.camera),
                playing = EditorApplication.isPlayingOrWillChangePlaymode,
                sceneCameraX = view && view.camera ? view.camera.transform.position.x : 0f,
                sceneCameraY = view && view.camera ? view.camera.transform.position.y : 0f,
                gameCameraX = backdrop && backdrop.TargetCamera ? backdrop.TargetCamera.transform.position.x : 0f,
                gameCameraY = backdrop && backdrop.TargetCamera ? backdrop.TargetCamera.transform.position.y : 0f,
                authoredMinimumX = renderers.Select(r => r.bounds.min.x).DefaultIfEmpty().Min(),
                authoredMaximumX = renderers.Select(r => r.bounds.max.x).DefaultIfEmpty().Max(),
                actualReferences = renderers.Length, suppressedRenderers = suppressed.Count, cameraFrames = frames.Count,
                pendingManualEdits = backdrop && backdrop.HasPendingManualEdits,
                pausedForDirectEditing = backdrop && PausedForDirectEditing(backdrop),
                sceneDirty = backdrop && backdrop.gameObject.scene.isDirty };
        }

        public static bool EligibleCamera(Camera camera) => camera && camera.cameraType == CameraType.SceneView &&
            camera.orthographic && Vector3.Dot(camera.transform.forward, Vector3.forward) > .999f &&
            !EditorApplication.isPlayingOrWillChangePlaymode && Enabled;

        private static void BeforeCamera(Camera camera)
        {
            Release(camera);
            if (!EligibleCamera(camera)) return;
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var backdrop = stage ? stage.GetComponentInChildren<FoundryBackdropLayers>() : null;
            if (!backdrop || !backdrop.isActiveAndEnabled || PausedForDirectEditing(backdrop)) return;
            var frame = new Frame { camera = camera, commands = new CommandBuffer { name = "자기창 · 씬 구역 원경 미리보기 (저장 배치 불변)" } };
            try
            {
                if (BuildCommands(backdrop, camera, frame.commands) == 0) { frame.commands.Dispose(); return; }
                frames.Add(camera, frame);
                // forceRenderingOff is temporary rendering state, not enabled,
                // activeSelf or Transform. Reference counts handle nested views.
                foreach (var renderer in backdrop.AuthoredTiles)
                {
                    if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    if (!suppressed.TryGetValue(renderer, out var state))
                    { state = new Suppression { original = renderer.forceRenderingOff }; suppressed.Add(renderer, state); }
                    state.count++; frame.suppressed.Add(renderer); renderer.forceRenderingOff = true;
                }
                camera.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, frame.commands);
            }
            catch (Exception exception)
            {
                if (frames.ContainsKey(camera)) Release(camera); else frame.commands?.Dispose();
                if (!warned) { warned = true; Debug.LogWarning("씬 원경 미리보기를 중단하고 원래 렌더 상태를 복원했습니다: " + exception.Message); }
            }
        }

        private static int BuildCommands(FoundryBackdropLayers backdrop, Camera camera, CommandBuffer commands)
        {
            int count = 0;
            var block = new MaterialPropertyBlock();
            float halfHeight = Mathf.Max(.01f, camera.orthographicSize), halfWidth = halfHeight * Mathf.Max(.01f, camera.aspect);
            for (int layer = 0; layer < FoundryBackdropLayers.LayerCount; layer++)
            {
                if (!backdrop.TryGetPlane(layer, camera.transform.position, halfHeight, halfWidth, out var span, out var origin, out var cell)) continue;
                for (int piece = 0; piece < FoundryBackdropLayers.TilesPerLayer; piece++)
                {
                    int index = layer * FoundryBackdropLayers.TilesPerLayer + piece;
                    if (backdrop.AuthoredTiles == null || index >= backdrop.AuthoredTiles.Count) continue;
                    var renderer = backdrop.AuthoredTiles[index];
                    if (!renderer || !renderer.sprite || !renderer.enabled || !renderer.gameObject.activeInHierarchy || !renderer.sharedMaterial) continue;
                    if (renderer.forceRenderingOff && (!suppressed.TryGetValue(renderer, out var prior) || prior.original)) continue;
                    var sprite = renderer.sprite; float scale = span.x / sprite.bounds.size.x;
                    var center = origin + Vector2.Scale(new Vector2(cell.x + piece % 3 - 1, cell.y + piece / 3 - 1), span);
                    var position = (Vector3)(center - (Vector2)sprite.bounds.center * scale);
                    renderer.GetPropertyBlock(block);
                    block.SetTexture("_MainTex", sprite.texture);
                    block.SetColor("_RendererColor", renderer.color);
                    block.SetVector("_Flip", new Vector4(renderer.flipX ? -1 : 1, renderer.flipY ? -1 : 1, 1, 1));
                    if (sprite.associatedAlphaSplitTexture)
                    { block.SetTexture("_AlphaTex", sprite.associatedAlphaSplitTexture); block.SetFloat("_EnableExternalAlpha", 1); }
                    else block.SetFloat("_EnableExternalAlpha", 0);
                    commands.DrawMesh(MeshFor(sprite), Matrix4x4.TRS(position, Quaternion.identity, new Vector3(scale, scale, 1)),
                        renderer.sharedMaterial, 0, 0, block);
                    count++;
                }
            }
            return count;
        }

        /// <summary>Build/dispose the real draw commands without rendering or suppressing scene objects.</summary>
        public static int ValidatePreviewCommands(FoundryBackdropLayers backdrop, Camera camera)
        {
            using (var commands = new CommandBuffer { name = "원경 미리보기 비파괴 검사" })
                return BuildCommands(backdrop, camera, commands);
        }

        private static Mesh MeshFor(Sprite sprite)
        {
            if (meshes.TryGetValue(sprite, out var mesh) && mesh) return mesh;
            mesh = new Mesh { name = "씬 원경 미리보기 · " + sprite.name, hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = sprite.vertices.Select(v => (Vector3)v).ToArray(); mesh.uv = sprite.uv;
            mesh.colors = Enumerable.Repeat(Color.white, mesh.vertexCount).ToArray();
            mesh.triangles = sprite.triangles.Select(i => (int)i).ToArray(); mesh.RecalculateBounds();
            meshes[sprite] = mesh; return mesh;
        }

        private static void AfterCamera(Camera camera) => Release(camera);
        public static bool PausedForDirectEditing(FoundryBackdropLayers backdrop)
        {
            if (!backdrop) return false;
            if (backdrop.HasPendingManualEdits) return true;
            // Do not hide the actual piece being selected/dragged in Scene view.
            // ManualEditing alone also covers static-city editing in the helper.
            var selected = Selection.activeGameObject ? Selection.activeGameObject.GetComponent<SpriteRenderer>() : null;
            return selected && backdrop.AuthoredTiles != null && backdrop.AuthoredTiles.Contains(selected);
        }
        private static void Release(Camera camera)
        {
            if (!camera || !frames.TryGetValue(camera, out var frame)) return;
            frames.Remove(camera);
            try { camera.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, frame.commands); }
            finally
            {
                frame.commands?.Dispose();
                foreach (var renderer in frame.suppressed)
                {
                    if (!suppressed.TryGetValue(renderer, out var state)) continue;
                    if (--state.count > 0) continue;
                    try { if (renderer) renderer.forceRenderingOff = state.original; }
                    finally { suppressed.Remove(renderer); }
                }
            }
        }
        private static void ReleaseAbandonedFrames() { if (frames.Count > 0) ReleaseAll(); }
        private static void ReleaseAll()
        {
            foreach (var pair in frames.ToArray())
            {
                if (pair.Key) Release(pair.Key);
                else { pair.Value.commands?.Dispose(); frames.Remove(pair.Key); }
            }
            foreach (var pair in suppressed.ToArray())
                try { if (pair.Key) pair.Key.forceRenderingOff = pair.Value.original; }
                finally { suppressed.Remove(pair.Key); }
        }
        private static void OnPlayModeChanged(PlayModeStateChange state) => Cleanup();
        public static void Cleanup()
        {
            try { ReleaseAll(); }
            finally { foreach (var mesh in meshes.Values) if (mesh) Object.DestroyImmediate(mesh); meshes.Clear(); }
        }
        private static void SceneGUI(SceneView view)
        {
            if (!view || !EligibleCamera(view.camera)) return;
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var backdrop = stage ? stage.GetComponentInChildren<FoundryBackdropLayers>() : null;
            if (!backdrop) return;
            bool paused = PausedForDirectEditing(backdrop);
            Handles.BeginGUI();
            GUI.Label(new Rect(12, 38, 600, 24), paused ?
                "원경 직접 편집 중: 실제 저장 위치 표시 · 확정하고 조각 선택을 해제하면 미리보기 재개" :
                "원경: 현재 씬 구역 미리보기 · 실제 배치/게임 카메라 변경 없음", EditorStyles.helpBox);
            Handles.EndGUI();
        }
    }
}
