using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MagneticSpearPrototype;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using Unity.Pipeline.Commands;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

namespace MagneticSpearPrototypeEditor
{
    public static class PrototypeBuildPipeline
    {
        public const string ScenePath = "Assets/MagneticSpearPrototype/Scenes/MagneticSpearPrototype.unity";
        public const string RoadAuthoringGridName = "RoadAuthoringGrid";
        public const string RoadVisualTilemapName = "RoadVisualTilemap";
        public const string RoadCollisionNormalName = "Collision_Road_Normal";
        public const string RoadCollisionMagneticName = "Collision_Road_Magnetic";
        public const string WallCollisionNormalName = "Collision_Wall_Normal";
        public const string WallCollisionMagneticName = "Collision_Wall_Magnetic";
        public const string MagneticTriggerTilemapName = "Trigger_Magnetic";
        public const string HazardTriggerTilemapName = "Trigger_Hazard";
        public const float RoadCellSize = 0.5f;
        public const int RoadVisualSortingOrder = 4;
        public const string SceneAuthoringRootName = "SCENE AUTHORING - EDIT THIS LAYOUT";
        public const string SceneCameraName = "Main Camera - EDITABLE 320x180 START FRAME";
        public const string ScenePlayerName = "Player - EDITABLE SCENE CHARACTER";
        public const string StageBackgroundAuthoringGroupName =
            "04 PARALLAX STAGE BACKGROUNDS - ANCHORS ONLY";
        private const string LegacyParallaxZoneGroupName = "04 PARALLAX ZONES - MOVE AND SCALE";
        private const string WindowsBuildPath = "Builds/MagneticSpearPrototype/MagneticSpearPrototype.exe";
        private const string RuntimeWorldMarkerName =
            "Runtime world is generated from code - five layer imported parallax";
        private const string LegacyRuntimeWorldMarkerName =
            "Runtime world is generated from code - procedural background";
        private const string RuntimeBackgroundRootName =
            "Five Layer Hybrid Parallax Background";
        private const string PlayerEditPreviewRootName = "EDIT PREVIEW - PLAYER";
        private const int PlayerEditPreviewPartCount = 7;
        private const float ParallaxTargetLayerWidth = PrototypeParallaxBackground.TargetLayerWidth;
        private const float ParallaxReferenceCameraY = 4f;
        private const string BackgroundCatalogPath =
            "Assets/MagneticSpearPrototype/Resources/PrototypeBackgroundCatalog.asset";
        private const string ImportedParallaxRoot =
            "Assets/MagneticSpearPrototype/Art/ImportedBackgrounds/Parallax/Catalog";

        [CliCommand("prototype_status", "Report this prototype's editor, scene, display, and imported-background status.",
            Tags = new[] { "observability" })]
        public static object GetPrototypeStatus()
        {
            var importedBackgroundRoot = Path.GetFullPath(
                "Assets/MagneticSpearPrototype/Art/ImportedBackgrounds");
            var imageExtensions = new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tga", ".psd", ".webp" };
            var importedBackgroundCount = Directory.Exists(importedBackgroundRoot)
                ? Directory.EnumerateFiles(importedBackgroundRoot, "*", SearchOption.AllDirectories)
                    .Count(path => imageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                : 0;
            var backgroundCatalog = AssetDatabase.LoadAssetAtPath<PrototypeBackgroundCatalog>(BackgroundCatalogPath);
            var sceneAuthoring = PrototypeWorldAuthoring.FindInLoadedScene();
            var sceneCamera = sceneAuthoring?.FindSpawn(PrototypeSpawnKind.CameraStart)?.GetComponent<Camera>();
            var scenePlayer = sceneAuthoring?.FindSpawn(PrototypeSpawnKind.Player);
            var activeScene = EditorSceneManager.GetActiveScene();
            var sceneBackground = FindSceneBackgroundRoot(activeScene);
            var sceneBackgroundLayers = sceneBackground != null
                ? sceneBackground.GetComponentsInChildren<SpriteRenderer>(true).Length
                : 0;
            var sceneBackgroundReady = IsSceneBackgroundReady(activeScene, sceneBackground);
            var scenePlayerReady = IsScenePlayerReady(scenePlayer);
            var configuredStage = GetConfiguredStage(sceneAuthoring);
            var outputWidth = configuredStage != null ? configuredStage.OutputWidth : 1920;
            var outputHeight = configuredStage != null ? configuredStage.OutputHeight : 1080;
            var internalWidth = configuredStage != null ? configuredStage.InternalWidth : PrototypeCamera2D.InternalWidth;
            var internalHeight = configuredStage != null ? configuredStage.InternalHeight : PrototypeCamera2D.InternalHeight;

            return new
            {
                projectPath = Directory.GetParent(Application.dataPath)?.FullName,
                editorVersion = Application.unityVersion,
                activeScene = EditorSceneManager.GetActiveScene().path,
                display = $"{outputWidth}x{outputHeight}",
                internalResolution = $"{internalWidth}x{internalHeight}",
                importedBackgrounds = importedBackgroundCount,
                backgroundCatalogReady = backgroundCatalog != null && backgroundCatalog.IsComplete &&
                    backgroundCatalog.HasOptionalSeoulRain,
                activeBackgroundRouteReady = backgroundCatalog != null && backgroundCatalog.IsComplete,
                optionalSeoulRainStored = backgroundCatalog != null && backgroundCatalog.HasOptionalSeoulRain,
                backgroundMode =
                    "Stage-anchored three-layer parallax (normally repeated Far/Mid/Near strips)",
                sceneAuthoringReady = sceneAuthoring != null,
                sceneAuthoringPieces = sceneAuthoring != null ? sceneAuthoring.Pieces.Length : 0,
                sceneAuthoringSpawns = sceneAuthoring != null ? sceneAuthoring.Spawns.Length : 0,
                sceneAuthoringZones = sceneAuthoring != null ? sceneAuthoring.Zones.Length : 0,
                stageBackground = PrototypeStageBackgroundResolver.Resolve(sceneAuthoring).Theme.ToString(),
                spatialBackgroundSwitching = false,
                sceneBackgroundReady,
                sceneBackgroundLayers,
                playReusesSceneBackground = sceneBackgroundReady,
                scenePlayerReady,
                sceneCameraReady = sceneCamera != null &&
                    sceneCamera.GetComponent<PrototypeCamera2D>() != null,
                sceneCamera = sceneCamera != null ? sceneCamera.gameObject.name : string.Empty,
                playUsesSceneLayout = sceneAuthoring != null,
                isCompiling = EditorApplication.isCompiling,
                isPlaying = EditorApplication.isPlaying
            };
        }

        [CliCommand("prototype_validate", "Validate project settings, assets, scene registration, and gameplay-world invariants.",
            Tags = new[] { "tests" })]
        public static object ValidatePrototypeFromCli()
        {
            ValidateProject();
            return new { validated = true, status = GetPrototypeStatus() };
        }

        [CliCommand("prototype_build_windows",
            "Create and validate the prototype scene, then overwrite the Windows build. Requires confirm=true.",
            Tags = new[] { "build" })]
        public static object BuildWindowsPrototypeFromCli(
            [CliArg("confirm", "Confirm overwriting the existing Windows build.")] bool confirm = false)
        {
            if (!confirm)
            {
                throw new InvalidOperationException("Set confirm=true to overwrite the Windows prototype build.");
            }

            BuildWindowsPrototype();
            var buildPath = Path.GetFullPath(WindowsBuildPath);
            return new
            {
                built = File.Exists(buildPath),
                path = buildPath,
                bytes = File.Exists(buildPath) ? new FileInfo(buildPath).Length : 0L
            };
        }

        [MenuItem("Tools/Magnetic Spear/Open Prototype Scene")]
        public static void OpenPrototypeScene()
        {
            if (!File.Exists(Path.GetFullPath(ScenePath)))
            {
                CreatePrototypeScene();
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        [MenuItem("Tools/Magnetic Spear/Create Prototype Scene")]
        public static void CreatePrototypeScene()
        {
            EnsureFolder("Assets", "MagneticSpearPrototype");
            EnsureFolder("Assets/MagneticSpearPrototype", "Scenes");
            EnsureBackgroundCatalog();

            var sceneAlreadyExists = File.Exists(Path.GetFullPath(ScenePath));
            Scene scene;
            if (sceneAlreadyExists)
            {
                scene = SceneManager.GetSceneByPath(ScenePath);
                if (!scene.IsValid() || !scene.isLoaded)
                {
                    scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                }
            }
            else
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            var sceneAuthoring = EnsureSceneAuthoring(scene);
            RemoveLegacyRuntimeWorldMarkers(scene);
            RemoveAccidentalEmptyDefaultTilemapSurface(scene);
            EnsureRoadAuthoringSurface(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

            EditorSettings.defaultBehaviorMode = EditorBehaviorMode.Mode2D;
            PlayerSettings.companyName = "Prototype Lab";
            PlayerSettings.productName = "Magnetic Spear Prototype";
            var configuredStage = GetConfiguredStage(sceneAuthoring);
            PlayerSettings.defaultScreenWidth = configuredStage != null ? configuredStage.OutputWidth : 1920;
            PlayerSettings.defaultScreenHeight = configuredStage != null ? configuredStage.OutputHeight : 1080;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            PlayerSettings.colorSpace = ColorSpace.Gamma;
            AssetDatabase.SaveAssets();
            Debug.Log(
                $"[MAGNETIC SPEAR BUILD] Scene {(sceneAlreadyExists ? "prepared and preserved" : "created")}: " +
                $"{ScenePath} / {RoadAuthoringGridName}/{RoadVisualTilemapName}");
        }

        [MenuItem("Tools/Magnetic Spear/Tiles/Prepare Road Authoring Surface")]
        public static void PrepareRoadAuthoringSurfaceFromMenu()
        {
            var result = PrepareRoadAuthoringSurfaceFromCli();
            Debug.Log($"[MAGNETIC SPEAR TILES] Road authoring surface ready: {JsonUtility.ToJson(result)}");
        }

        [CliCommand("prototype_prepare_road_authoring",
            "Create or preserve the editable road Tilemap plus generated collision and trigger Tilemaps.",
            Tags = new[] { "assets", "tiles" })]
        public static object PrepareRoadAuthoringSurfaceFromCli()
        {
            CreatePrototypeScene();
            var scene = SceneManager.GetSceneByPath(ScenePath);
            var tilemap = FindRoadVisualTilemap(scene);
            if (tilemap == null)
            {
                throw new InvalidOperationException(
                    $"Road authoring Tilemap was not created: {RoadAuthoringGridName}/{RoadVisualTilemapName}");
            }

            Selection.activeGameObject = tilemap.gameObject;
            return new
            {
                prepared = true,
                scene = ScenePath,
                grid = RoadAuthoringGridName,
                tilemap = RoadVisualTilemapName,
                tiles = tilemap.GetUsedTilesCount(),
                visualOnly = true,
                tilemapCollider = false,
                derivedTilemaps = 6,
                cellSize = RoadCellSize,
                sortingOrder = RoadVisualSortingOrder
            };
        }

        [MenuItem("Tools/Magnetic Spear/Scene/Prepare Editable World Layout")]
        public static void PrepareSceneAuthoringFromMenu()
        {
            var result = PrepareSceneAuthoringFromCli();
            Debug.Log($"[MAGNETIC SPEAR AUTHORING] Editable Scene layout ready: {JsonUtility.ToJson(result)}");
        }

        [CliCommand("prototype_prepare_scene_authoring",
            "Create or preserve the editable Scene-view world layout and select its root.",
            Tags = new[] { "assets", "scene" })]
        public static object PrepareSceneAuthoringFromCli()
        {
            CreatePrototypeScene();
            var authoring = PrototypeWorldAuthoring.FindInLoadedScene();
            if (authoring == null)
            {
                throw new InvalidOperationException("Editable Scene authoring root was not created.");
            }

            authoring.RefreshChildren();
            EnsureEditableScenePlayer(authoring);
            var sceneBackground = EnsurePersistentSceneBackground(authoring.gameObject.scene, authoring);
            EditorSceneManager.SaveScene(authoring.gameObject.scene, ScenePath);
            Selection.activeGameObject = authoring.gameObject;
            if (SceneView.lastActiveSceneView != null)
            {
                SceneView.lastActiveSceneView.Focus();
                SceneView.lastActiveSceneView.FrameSelected();
            }
            return new
            {
                prepared = true,
                scene = ScenePath,
                root = authoring.gameObject.name,
                pieces = authoring.Pieces.Length,
                spawns = authoring.Spawns.Length,
                backgroundZones = authoring.Zones.Length,
                sceneBackgroundLayers = sceneBackground.GetComponentsInChildren<SpriteRenderer>(true).Length,
                scenePlayerReady = IsScenePlayerReady(authoring.FindSpawn(PrototypeSpawnKind.Player)),
                stageBackground = PrototypeStageBackgroundResolver.Resolve(authoring).Theme.ToString(),
                spatialBackgroundSwitching = false,
                sceneViewEditable = true,
                playUsesSceneLayout = true,
                playReusesSceneBackground = true
            };
        }

        [MenuItem("Tools/Magnetic Spear/Scene/Sync Stage Parallax Background")]
        public static void SyncStageParallaxBackgroundFromMenu()
        {
            var result = SyncStageParallaxBackgroundFromCli();
            Debug.Log($"[MAGNETIC SPEAR BACKGROUND] Stage parallax synchronized: {JsonUtility.ToJson(result)}");
        }

        [CliCommand("prototype_sync_stage_parallax",
            "Synchronize and save only the editable stage-parallax hierarchy in the currently open prototype scene.",
            Tags = new[] { "assets", "scene", "background" })]
        public static object SyncStageParallaxBackgroundFromCli()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded || scene.path != ScenePath)
            {
                throw new InvalidOperationException(
                    $"Open the prototype scene before synchronizing its parallax background: {ScenePath}");
            }

            var authoring = PrototypeWorldAuthoring.FindInLoadedScene();
            if (authoring == null || authoring.gameObject.scene != scene)
            {
                throw new InvalidOperationException("The editable Scene authoring root is missing.");
            }

            var camera = EnsureAuthoredSceneCamera(authoring);
            if (camera == null)
            {
                throw new InvalidOperationException("The editable Scene Main Camera is missing.");
            }

            var sceneBackground = EnsurePersistentSceneBackground(scene, authoring);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                throw new InvalidOperationException($"Could not save synchronized stage parallax: {ScenePath}");
            }

            Selection.activeGameObject = sceneBackground;
            EditorGUIUtility.PingObject(sceneBackground);
            return new
            {
                synchronized = true,
                scene = ScenePath,
                background = sceneBackground.name,
                themes = PrototypeParallaxBackground.ThemeCount,
                layersPerTheme = PrototypeParallaxBackground.LayersPerTheme,
                tilesPerLayer = PrototypeParallaxBackground.TilesPerLayer,
                spriteRenderers = sceneBackground.GetComponentsInChildren<SpriteRenderer>(true).Length,
                cameraOrthographicSize = camera.orthographicSize,
                continuousScroll = true,
                stageLocked = true
            };
        }

        [CliCommand("prototype_probe_stage_parallax",
            "In Play Mode, move the player to a probe point and report active parallax-strip camera coverage.",
            Tags = new[] { "tests", "background" })]
        public static object ProbeStageParallaxFromCli(
            [CliArg("x", "Probe player world X.")] float x = 107.5f,
            [CliArg("y", "Probe player world Y.")] float y = -1.4f)
        {
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("Stage parallax probing requires Play Mode.");
            }

            var player = UnityEngine.Object.FindFirstObjectByType<MagneticSpearPlayer>();
            var camera = Camera.main;
            var background = FindSceneBackgroundRoot(EditorSceneManager.GetActiveScene());
            if (player == null || camera == null || background == null)
            {
                throw new InvalidOperationException("Play Mode parallax probe could not find player, camera, or background.");
            }

            player.RecoverAt(new Vector2(x, y));
            Physics2D.SyncTransforms();
            var activeThemeName = PrototypeStageBackgroundState.CurrentTheme switch
            {
                PrototypeBackgroundTheme.IndustrialPort => PrototypeParallaxBackground.IndustrialThemeRootName,
                PrototypeBackgroundTheme.BusanHarbor => PrototypeParallaxBackground.BusanThemeRootName,
                _ => PrototypeParallaxBackground.UndergroundThemeRootName
            };
            var activeTheme = background.transform.Find(activeThemeName);
            if (activeTheme == null)
            {
                throw new InvalidOperationException($"Active parallax theme is missing: {activeThemeName}");
            }

            var viewHalfHeight = camera.orthographicSize;
            var viewHalfWidth = viewHalfHeight * camera.aspect;
            var viewBounds = new Rect(
                camera.transform.position.x - viewHalfWidth,
                camera.transform.position.y - viewHalfHeight,
                viewHalfWidth * 2f,
                viewHalfHeight * 2f);
            var probes = new[]
            {
                MeasureParallaxLayerCoverage(activeTheme, PrototypeParallaxBackground.FarLayerName, viewBounds),
                MeasureParallaxLayerCoverage(activeTheme, PrototypeParallaxBackground.MidLayerName, viewBounds),
                MeasureParallaxLayerCoverage(activeTheme, PrototypeParallaxBackground.NearLayerName, viewBounds)
            };

            return new
            {
                playerPosition = new
                {
                    x = player.transform.position.x,
                    y = player.transform.position.y,
                    z = player.transform.position.z
                },
                cameraPosition = new
                {
                    x = camera.transform.position.x,
                    y = camera.transform.position.y,
                    z = camera.transform.position.z
                },
                cameraView = new
                {
                    xMin = viewBounds.xMin,
                    xMax = viewBounds.xMax,
                    yMin = viewBounds.yMin,
                    yMax = viewBounds.yMax
                },
                activeTheme = PrototypeStageBackgroundState.CurrentTheme.ToString(),
                allLayersCoverCamera = probes.All(probe => probe.coversCamera),
                layers = probes
            };
        }

        private static ParallaxLayerProbe MeasureParallaxLayerCoverage(
            Transform theme,
            string layerName,
            Rect cameraView)
        {
            var layer = theme.Find(layerName);
            var renderers = layer != null
                ? layer.GetComponentsInChildren<SpriteRenderer>(true)
                : Array.Empty<SpriteRenderer>();
            if (renderers.Length == 0)
            {
                return new ParallaxLayerProbe { name = layerName, coversCamera = false };
            }

            var bounds = renderers[0].bounds;
            for (var index = 1; index < renderers.Length; index++)
            {
                bounds.Encapsulate(renderers[index].bounds);
            }

            return new ParallaxLayerProbe
            {
                name = layerName,
                centerX = layer.position.x,
                minX = bounds.min.x,
                maxX = bounds.max.x,
                minY = bounds.min.y,
                maxY = bounds.max.y,
                coversCamera = bounds.min.x <= cameraView.xMin + 0.01f &&
                               bounds.max.x >= cameraView.xMax - 0.01f &&
                               bounds.min.y <= cameraView.yMin + 0.01f &&
                               bounds.max.y >= cameraView.yMax - 0.01f
            };
        }

        [Serializable]
        private sealed class ParallaxLayerProbe
        {
            public string name;
            public float centerX;
            public float minX;
            public float maxX;
            public float minY;
            public float maxY;
            public bool coversCamera;
        }

        [MenuItem("Tools/Magnetic Spear/Scene/Focus Editable Main Camera")]
        public static void FocusEditableMainCameraFromMenu()
        {
            var result = FocusEditableMainCameraFromCli();
            Debug.Log($"[MAGNETIC SPEAR CAMERA] Editable Main Camera selected: {JsonUtility.ToJson(result)}");
        }

        [CliCommand("prototype_focus_scene_camera",
            "Select and frame the real Scene-authored Main Camera used by Play mode.",
            Tags = new[] { "scene", "camera" })]
        public static object FocusEditableMainCameraFromCli()
        {
            CreatePrototypeScene();
            var authoring = PrototypeWorldAuthoring.FindInLoadedScene();
            var camera = EnsureAuthoredSceneCamera(authoring);
            if (camera == null)
            {
                throw new InvalidOperationException("The editable Scene Main Camera could not be prepared.");
            }

            Selection.activeGameObject = camera.gameObject;
            EditorGUIUtility.PingObject(camera.gameObject);
            var sceneView = SceneView.lastActiveSceneView ?? EditorWindow.GetWindow<SceneView>();
            if (sceneView != null)
            {
                sceneView.in2DMode = true;
                sceneView.orthographic = true;
                sceneView.pivot = new Vector3(camera.transform.position.x, camera.transform.position.y, 0f);
                sceneView.size = camera.orthographicSize;
                sceneView.Focus();
                sceneView.Repaint();
            }

            return new
            {
                selected = true,
                scene = ScenePath,
                camera = camera.gameObject.name,
                position = new
                {
                    x = camera.transform.position.x,
                    y = camera.transform.position.y,
                    z = camera.transform.position.z
                },
                orthographicSize = camera.orthographicSize,
                sceneStored = true,
                playReusesSceneCamera = true
            };
        }

        [MenuItem("Tools/Magnetic Spear/Scene/Reveal Player in Scene View")]
        public static void RevealPlayerInSceneViewFromMenu()
        {
            var result = RevealPlayerInSceneViewFromCli();
            Debug.Log($"[MAGNETIC SPEAR AUTHORING] Scene Player revealed: {JsonUtility.ToJson(result)}");
        }

        [CliCommand("prototype_reveal_scene_player",
            "Reveal, select, and frame the editable Player and current background in a clean 2D Scene View.",
            Tags = new[] { "scene", "player", "authoring" })]
        public static object RevealPlayerInSceneViewFromCli()
        {
            if (EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("Stop Play Mode before revealing the editable Scene Player.");
            }

            var scene = EditorSceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded || scene.path != ScenePath)
            {
                throw new InvalidOperationException($"Open the prototype Scene first: {ScenePath}");
            }

            var authoring = PrototypeWorldAuthoring.FindInLoadedScene();
            if (authoring == null || authoring.gameObject.scene != scene)
            {
                throw new InvalidOperationException("The editable Scene authoring root is missing.");
            }

            authoring.RefreshChildren();
            var player = EnsureEditableScenePlayer(authoring);
            EnsureAuthoringPreviewRenderers(authoring);
            var background = FindSceneBackgroundRoot(scene) ?? EnsurePersistentSceneBackground(scene, authoring);
            var previewRoot = player.transform.Find(PlayerEditPreviewRootName);
            var previewRenderers = previewRoot != null
                ? previewRoot.GetComponentsInChildren<SpriteRenderer>(true)
                : Array.Empty<SpriteRenderer>();
            foreach (var renderer in previewRenderers)
            {
                renderer.enabled = true;
                renderer.forceRenderingOff = false;
                EditorUtility.SetDirty(renderer);
            }

            SceneVisibilityManager.instance.ShowAll();
            SceneVisibilityManager.instance.EnableAllPicking();
            Tools.visibleLayers = -1;

            Selection.activeGameObject = player.gameObject;
            EditorGUIUtility.PingObject(player.gameObject);
            var sceneView = SceneView.lastActiveSceneView ?? EditorWindow.GetWindow<SceneView>();
            if (sceneView != null)
            {
                sceneView.in2DMode = true;
                sceneView.orthographic = true;
                sceneView.sceneLighting = false;
                // Start from a clean artwork view. The user can toggle Gizmos back
                // on when editing trigger bounds or authoring guides.
                sceneView.drawGizmos = false;
                sceneView.pivot = player.transform.position + Vector3.up;
                sceneView.size = 5.5f;
                sceneView.Show();
                sceneView.Focus();
                sceneView.Repaint();
            }

            EditorUtility.SetDirty(player.gameObject);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                throw new InvalidOperationException($"Could not save the visible Scene Player: {ScenePath}");
            }

            SceneView.RepaintAll();
            return new
            {
                revealed = true,
                scene = ScenePath,
                player = player.gameObject.name,
                previewParts = previewRenderers.Length,
                background = background != null ? background.name : string.Empty,
                sceneView2D = sceneView != null && sceneView.in2DMode,
                sceneViewSize = sceneView != null ? sceneView.size : 0f,
                cleanArtworkView = sceneView != null && !sceneView.drawGizmos,
                gizmosUseSelectionOnlyFill = true,
                playMode = false
            };
        }

        [MenuItem("Tools/Magnetic Spear/Validate Prototype")]
        public static void ValidateProject()
        {
            if (!File.Exists(Path.GetFullPath(ScenePath)))
            {
                throw new InvalidOperationException($"Prototype scene is missing: {ScenePath}");
            }

            var forbiddenExtensions = new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tga", ".psd", ".webp" };
            var imageAssets = Directory.EnumerateFiles(Application.dataPath, "*", SearchOption.AllDirectories)
                .Where(path => forbiddenExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                .ToArray();
            var importedBackgroundRoot = Path.GetFullPath(
                "Assets/MagneticSpearPrototype/Art/ImportedBackgrounds") + Path.DirectorySeparatorChar;
            var unexpectedImages = imageAssets
                .Where(path => !Path.GetFullPath(path).StartsWith(importedBackgroundRoot, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (unexpectedImages.Length > 0)
            {
                throw new InvalidOperationException(
                    "Image assets are only allowed in ImportedBackgrounds:\n" + string.Join("\n", unexpectedImages));
            }

            var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).ToArray();
            if (scenes.Length != 1 || scenes[0].path != ScenePath)
            {
                throw new InvalidOperationException("Build Settings must contain exactly the prototype scene as scene 0.");
            }

            var sceneAuthoring = PrototypeWorldAuthoring.FindInLoadedScene();
            var configuredStage = GetConfiguredStage(sceneAuthoring);
            var expectedOutputWidth = configuredStage != null ? configuredStage.OutputWidth : 1920;
            var expectedOutputHeight = configuredStage != null ? configuredStage.OutputHeight : 1080;
            if (PlayerSettings.defaultScreenWidth != expectedOutputWidth ||
                PlayerSettings.defaultScreenHeight != expectedOutputHeight)
            {
                throw new InvalidOperationException(
                    $"The prototype display must match Excel Stages output resolution " +
                    $"{expectedOutputWidth}x{expectedOutputHeight}; actual=" +
                    $"{PlayerSettings.defaultScreenWidth}x{PlayerSettings.defaultScreenHeight}.");
            }

            ValidateRoadAuthoringSurface();

            var backgroundCatalog = AssetDatabase.LoadAssetAtPath<PrototypeBackgroundCatalog>(BackgroundCatalogPath);
            if (backgroundCatalog == null || !backgroundCatalog.IsComplete || !backgroundCatalog.HasOptionalSeoulRain)
            {
                throw new InvalidOperationException(
                    $"Imported background catalog is missing or incomplete: {BackgroundCatalogPath}");
            }

            var catalogImages = AssetDatabase.GetDependencies(BackgroundCatalogPath, true)
                .Where(path => Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (catalogImages.Length != 12)
            {
                throw new InvalidOperationException(
                    $"Background catalog must reference exactly twelve selected parallax images " +
                    $"(nine active defaults plus three optional SeoulRain layers); found {catalogImages.Length}.");
            }

            foreach (var path in catalogImages)
            {
                if (AssetImporter.GetAtPath(path) is not TextureImporter importer ||
                    importer.textureType != TextureImporterType.Sprite ||
                    importer.spriteImportMode != SpriteImportMode.Single ||
                    importer.filterMode != FilterMode.Point || importer.mipmapEnabled ||
                    importer.wrapMode != TextureWrapMode.Clamp ||
                    Mathf.Abs(importer.spritePixelsPerUnit - 100f) > 0.01f)
                {
                    throw new InvalidOperationException($"Background import settings are invalid: {path}");
                }
            }

            var persistentBackground = FindSceneBackgroundRoot(sceneAuthoring != null
                ? sceneAuthoring.gameObject.scene
                : EditorSceneManager.GetActiveScene());
            var gameDatabase = AssetDatabase.LoadAssetAtPath<PrototypeGameDatabase>(
                PrototypeGameDbPipeline.DatabaseAssetPath);
            var databaseDrivenSpawns = gameDatabase != null && gameDatabase.SchemaVersion >= 2 &&
                                       sceneAuthoring != null && gameDatabase.Spawns.Any(item => item != null &&
                                           string.Equals(item.StageId, sceneAuthoring.StageId,
                                               StringComparison.OrdinalIgnoreCase));
            var expectedEnemyDefinitions = databaseDrivenSpawns
                ? gameDatabase.Spawns.Where(item => item != null && item.Enabled &&
                    item.Kind == PrototypeSpawnKind.Enemy &&
                    string.Equals(item.StageId, sceneAuthoring.StageId,
                        StringComparison.OrdinalIgnoreCase)).ToArray()
                : Array.Empty<PrototypeSpawnDefinition>();
            var expectedEnemyCount = databaseDrivenSpawns ? expectedEnemyDefinitions.Length : 5;
            var expectedCheckpointCount = databaseDrivenSpawns
                ? gameDatabase.Spawns.Count(item => item != null && item.Enabled &&
                    item.Kind == PrototypeSpawnKind.Checkpoint &&
                    string.Equals(item.StageId, sceneAuthoring.StageId,
                        StringComparison.OrdinalIgnoreCase))
                : 5;
            var expectedSpearCount = 1;
            if (gameDatabase != null && gameDatabase.SchemaVersion >= 3 &&
                gameDatabase.TryGetItem(PrototypeGameDatabase.ItemMagneticSpearId, out var spearItem))
            {
                expectedSpearCount = spearItem.Enabled && spearItem.AutoGrant ? 1 : 0;
            }
            var expectedBossCount = 1;
            if (gameDatabase != null && gameDatabase.SchemaVersion >= 3 &&
                gameDatabase.TryGetEnemyStat(PrototypeGameDatabase.EnemyIronVeinGatekeeperId,
                    out var bossStats))
            {
                expectedBossCount = bossStats.Enabled ? 1 : 0;
            }
            var scenePlayerSpawn = sceneAuthoring?.FindSpawn(PrototypeSpawnKind.Player);
            ValidatePersistentSceneBackgroundAndPlayer(sceneAuthoring, persistentBackground, scenePlayerSpawn,
                backgroundCatalog);
            var scenePlayerObject = scenePlayerSpawn != null ? scenePlayerSpawn.gameObject : null;
            var originalPlayerParent = scenePlayerObject != null ? scenePlayerObject.transform.parent : null;
            var originalBackgroundParent = persistentBackground != null ? persistentBackground.transform.parent : null;

            var root = PrototypeWorldBootstrap.BuildWorld();
            try
            {
                var playerCount = UnityEngine.Object.FindObjectsByType<MagneticSpearPlayer>(FindObjectsSortMode.None).Length;
                var spearCount = UnityEngine.Object.FindObjectsByType<MagneticSpearWeapon>(FindObjectsSortMode.None).Length;
                var enemies = UnityEngine.Object.FindObjectsByType<MagneticEnemy>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                var bossCount = UnityEngine.Object.FindObjectsByType<MagneticBoss>(FindObjectsSortMode.None).Length;
                var checkpointCount = UnityEngine.Object.FindObjectsByType<PrototypeCheckpoint>(FindObjectsSortMode.None).Length;
                var managerCount = UnityEngine.Object.FindObjectsByType<MagneticGameManager>(FindObjectsSortMode.None).Length;
                var parallaxBackgrounds = UnityEngine.Object.FindObjectsByType<PrototypeParallaxBackground>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);
                var rainCount = UnityEngine.Object.FindObjectsByType<PrototypeRainField>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
                var hybridBackground = persistentBackground != null ? persistentBackground.transform : null;
                var duplicateRuntimeBackground = root.transform.Find(RuntimeBackgroundRootName);
                var parallaxAttachedToBackground = parallaxBackgrounds.Length == 1 &&
                    hybridBackground != null &&
                    parallaxBackgrounds[0].transform == hybridBackground;
                if (playerCount != 1 || spearCount != expectedSpearCount || enemies.Length != expectedEnemyCount ||
                    bossCount != expectedBossCount || checkpointCount != expectedCheckpointCount ||
                    managerCount != 1 || hybridBackground == null || duplicateRuntimeBackground != null ||
                    hybridBackground.GetComponentsInChildren<SpriteRenderer>(true).Length !=
                    PrototypeParallaxBackground.ExpectedSpriteRendererCount ||
                    !parallaxAttachedToBackground || rainCount != 0 ||
                    root.GetComponentsInChildren<MagneticSpearPlayer>(true).Length != 0 ||
                    scenePlayerObject == null || scenePlayerObject.transform.IsChildOf(root.transform))
                {
                    throw new InvalidOperationException(
                        $"World invariant failed: player={playerCount}, spear={spearCount}/{expectedSpearCount}, " +
                        $"enemies={enemies.Length}/{expectedEnemyCount}, boss={bossCount}/{expectedBossCount}, " +
                        $"checkpoints={checkpointCount}/{expectedCheckpointCount}, manager={managerCount}, " +
                        $"sceneBackground={hybridBackground != null}, runtimeBackgroundDuplicate={duplicateRuntimeBackground != null}, " +
                        $"sceneLayers={(hybridBackground != null ? hybridBackground.GetComponentsInChildren<SpriteRenderer>(true).Length : 0)}, " +
                        $"parallax={parallaxBackgrounds.Length}, parallaxAttached={parallaxAttachedToBackground}, " +
                        $"runtimePlayers={root.GetComponentsInChildren<MagneticSpearPlayer>(true).Length}, rain={rainCount}");
                }

                if (hybridBackground.GetComponentsInChildren<Collider2D>(true).Length != 0)
                {
                    throw new InvalidOperationException(
                        "Hybrid parallax background hierarchy must remain decoration-only with no Collider2D.");
                }

                var expectedArchetypeCounts = databaseDrivenSpawns
                    ? expectedEnemyDefinitions.GroupBy(item => item.EnemyType)
                        .ToDictionary(group => group.Key, group => group.Count())
                    : new Dictionary<EnemyArchetype, int>
                    {
                        { EnemyArchetype.IronShardSwarm, 2 },
                        { EnemyArchetype.MagnetizedGuard, 2 },
                        { EnemyArchetype.ArmoredCrusher, 1 }
                    };
                var mismatchedArchetype = expectedArchetypeCounts.FirstOrDefault(expected =>
                    enemies.Count(enemy => enemy.Archetype == expected.Key) != expected.Value);
                if (!mismatchedArchetype.Equals(default(KeyValuePair<EnemyArchetype, int>)))
                {
                    throw new InvalidOperationException(
                        $"Enemy archetype count does not match Excel: {mismatchedArchetype.Key} " +
                        $"actual={enemies.Count(enemy => enemy.Archetype == mismatchedArchetype.Key)}, " +
                        $"expected={mismatchedArchetype.Value}.");
                }

                ValidateSceneAuthoringConsumption(root, sceneAuthoring);
                ValidateStageLockedBackground(sceneAuthoring);
                ValidateContinuousParallaxMath();

            }
            finally
            {
                if (scenePlayerObject != null && scenePlayerObject.transform.IsChildOf(root.transform))
                {
                    scenePlayerObject.transform.SetParent(originalPlayerParent, true);
                }

                if (persistentBackground != null && persistentBackground.transform.IsChildOf(root.transform))
                {
                    persistentBackground.transform.SetParent(originalBackgroundParent, true);
                }

                UnityEngine.Object.DestroyImmediate(root);
            }

            Debug.Log(
                $"[MAGNETIC SPEAR VALIDATION] PASS Unity 6000.3.15f1 / 2D / " +
                $"{expectedOutputWidth}x{expectedOutputHeight} / one scene / " +
                $"visual road Tilemap / imported backgrounds={imageAssets.Length} / three-layer hybrid parallax / " +
                $"stage-locked background / no rain / world invariants");
        }

        [MenuItem("Tools/Magnetic Spear/Build Windows Prototype")]
        public static void BuildWindowsPrototype()
        {
            CreatePrototypeScene();
            ValidateProject();
            var absoluteBuildPath = Path.GetFullPath(WindowsBuildPath);
            Directory.CreateDirectory(Path.GetDirectoryName(absoluteBuildPath) ?? throw new InvalidOperationException("Build directory is invalid."));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = absoluteBuildPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Windows build failed: {report.summary.result}, errors={report.summary.totalErrors}");
            }

            Debug.Log($"[MAGNETIC SPEAR BUILD] PASS {absoluteBuildPath} ({report.summary.totalSize} bytes)");
        }

        public static void CreateValidateAndBuildFromCommandLine()
        {
            BuildWindowsPrototype();
        }

        public static void ValidateFromCommandLine()
        {
            ValidateProject();
        }

        [MenuItem("Tools/Magnetic Spear/Rebuild Imported Background Catalog")]
        public static void RebuildImportedBackgroundCatalog()
        {
            RebuildImportedBackgroundCatalogFromCli();
            Debug.Log($"[MAGNETIC SPEAR BACKGROUND] Catalog rebuilt: {BackgroundCatalogPath} / 12 sprites / rain disabled");
        }

        [CliCommand("prototype_rebuild_background_catalog",
            "Rebuild the twelve-sprite imported parallax catalog used by the runtime background.",
            Tags = new[] { "assets", "background" })]
        public static object RebuildImportedBackgroundCatalogFromCli()
        {
            EnsureBackgroundCatalog();
            AssetDatabase.SaveAssets();
            var catalog = AssetDatabase.LoadAssetAtPath<PrototypeBackgroundCatalog>(BackgroundCatalogPath);
            var imageCount = AssetDatabase.GetDependencies(BackgroundCatalogPath, true)
                .Count(path => Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase));
            return new
            {
                rebuilt = catalog != null,
                path = BackgroundCatalogPath,
                activeDefaultsReady = catalog != null && catalog.IsComplete,
                optionalSeoulRainStored = catalog != null && catalog.HasOptionalSeoulRain,
                images = imageCount,
                rainEnabled = false
            };
        }

        private static void EnsureBackgroundCatalog()
        {
            EnsureFolder("Assets/MagneticSpearPrototype", "Resources");
            var gameDatabase = AssetDatabase.LoadAssetAtPath<PrototypeGameDatabase>(
                PrototypeGameDbPipeline.DatabaseAssetPath);
            if (PrototypeGameDbPipeline.ApplyBackgroundCatalog(gameDatabase))
            {
                return;
            }

            var catalog = AssetDatabase.LoadAssetAtPath<PrototypeBackgroundCatalog>(BackgroundCatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<PrototypeBackgroundCatalog>();
                AssetDatabase.CreateAsset(catalog, BackgroundCatalogPath);
            }

            catalog.undergroundMarketFar = LoadBackgroundSprite("UndergroundMarket/UndergroundMarket_Far.png");
            catalog.undergroundMarketMid = LoadBackgroundSprite("UndergroundMarket/UndergroundMarket_Mid.png");
            catalog.undergroundMarketNear = LoadBackgroundSprite("UndergroundMarket/UndergroundMarket_Near.png");
            catalog.seoulRainFar = LoadBackgroundSprite("SeoulRain/SeoulRain_Far.png");
            catalog.seoulRainMid = LoadBackgroundSprite("SeoulRain/SeoulRain_Mid.png");
            catalog.seoulRainNear = LoadBackgroundSprite("SeoulRain/SeoulRain_Near.png");
            catalog.powerFacilityFar = LoadBackgroundSprite("IncheonPortFog/IncheonPortFog_Far.png");
            catalog.powerFacilityMid = LoadBackgroundSprite("IndustrialNeon/IndustrialNeon_Mid.png");
            catalog.powerFacilityNear = LoadBackgroundSprite("IndustrialNeon/IndustrialNeon_Near.png");
            catalog.busanHarborFar = LoadBackgroundSprite("BusanHarbor/BusanHarbor_Far.png");
            catalog.busanHarborMid = LoadBackgroundSprite("BusanHarbor/BusanHarbor_Mid.png");
            catalog.busanHarborNear = LoadBackgroundSprite("BusanHarbor/BusanHarbor_Near.png");
            EditorUtility.SetDirty(catalog);
        }

        private static void ValidatePersistentSceneBackgroundAndPlayer(
            PrototypeWorldAuthoring authoring,
            GameObject backgroundRoot,
            PrototypeSpawnAuthoring playerSpawn,
            PrototypeBackgroundCatalog catalog)
        {
            if (authoring == null)
            {
                throw new InvalidOperationException("Persistent Scene objects require an editable authoring root.");
            }

            var scene = authoring.gameObject.scene;
            var matchingBackgroundRoots = scene.GetRootGameObjects()
                .Where(rootObject => rootObject.name == RuntimeBackgroundRootName)
                .ToArray();
            if (matchingBackgroundRoots.Length != 1 || backgroundRoot != matchingBackgroundRoots[0] ||
                backgroundRoot.transform.parent != null || !backgroundRoot.activeSelf ||
                backgroundRoot.GetComponents<PrototypeParallaxBackground>().Length != 1 ||
                backgroundRoot.GetComponentsInChildren<SpriteRenderer>(true).Length !=
                PrototypeParallaxBackground.ExpectedSpriteRendererCount ||
                backgroundRoot.GetComponentsInChildren<Collider2D>(true).Length != 0)
            {
                throw new InvalidOperationException(
                    $"Scene background must be one root with one controller, " +
                    $"{PrototypeParallaxBackground.ExpectedSpriteRendererCount} SpriteRenderers, and no colliders; " +
                    $"roots={matchingBackgroundRoots.Length}, controllers=" +
                    $"{(backgroundRoot != null ? backgroundRoot.GetComponents<PrototypeParallaxBackground>().Length : 0)}, " +
                    $"layers={(backgroundRoot != null ? backgroundRoot.GetComponentsInChildren<SpriteRenderer>(true).Length : 0)}.");
            }

            var activeTheme = PrototypeStageBackgroundResolver.Resolve(authoring).Theme;
            var parallax = backgroundRoot.GetComponent<PrototypeParallaxBackground>();
            parallax.ApplyGameDatabaseSettings(authoring);
            var settings = parallax.ActiveSettings;
            ValidatePersistentTheme(
                backgroundRoot.transform, "Theme 01 - Underground Market",
                PrototypeBackgroundTheme.UndergroundMarket,
                catalog.undergroundMarketFar, catalog.undergroundMarketMid, catalog.undergroundMarketNear,
                activeTheme == PrototypeBackgroundTheme.UndergroundMarket, settings);
            ValidatePersistentTheme(
                backgroundRoot.transform, "Theme 02 - Industrial Port",
                PrototypeBackgroundTheme.IndustrialPort,
                catalog.powerFacilityFar, catalog.powerFacilityMid, catalog.powerFacilityNear,
                activeTheme == PrototypeBackgroundTheme.IndustrialPort, settings);
            ValidatePersistentTheme(
                backgroundRoot.transform, "Theme 03 - Busan Harbor",
                PrototypeBackgroundTheme.BusanHarbor,
                catalog.busanHarborFar, catalog.busanHarborMid, catalog.busanHarborNear,
                activeTheme == PrototypeBackgroundTheme.BusanHarbor, settings);

            var cameraSpawn = authoring.FindSpawn(PrototypeSpawnKind.CameraStart);
            var sceneCamera = cameraSpawn != null ? cameraSpawn.GetComponent<Camera>() : null;
            var configuredStage = GetConfiguredStage(authoring);
            var expectedOrthographicSize = configuredStage != null
                ? configuredStage.CameraOrthographicSize
                : PrototypeCamera2D.DefaultCompositionOrthographicSize;
            if (sceneCamera == null || !sceneCamera.orthographic ||
                Mathf.Abs(sceneCamera.orthographicSize - expectedOrthographicSize) >
                0.001f)
            {
                throw new InvalidOperationException(
                    $"The editable Scene camera must use the Excel stage composition size " +
                    $"{expectedOrthographicSize:0.###}; actual=" +
                    $"{(sceneCamera != null ? sceneCamera.orthographicSize : 0f):0.###}.");
            }

            if (!IsScenePlayerReady(playerSpawn) || playerSpawn.gameObject.scene != scene ||
                Vector2.Distance(playerSpawn.transform.position, playerSpawn.Position) > 0.001f)
            {
                throw new InvalidOperationException(
                    "The Player authoring object must be the reusable Scene character with Rigidbody2D, " +
                    "CapsuleCollider2D, MagneticSpearPlayer, and its editor-visible character preview.");
            }
        }

        private static void ValidatePersistentTheme(
            Transform backgroundRoot,
            string themeName,
            PrototypeBackgroundTheme theme,
            Sprite far,
            Sprite mid,
            Sprite near,
            bool previewVisible,
            PrototypeStageBackgroundDefinition settings)
        {
            var themeRoot = backgroundRoot.Find(themeName);
            if (themeRoot == null || themeRoot.GetComponentsInChildren<SpriteRenderer>(true).Length !=
                PrototypeParallaxBackground.LayersPerTheme * PrototypeParallaxBackground.TilesPerLayer)
            {
                throw new InvalidOperationException($"Persistent background theme is incomplete: {themeName}.");
            }

            var definition = GetConfiguredBackgroundTheme(theme);
            var targetWidth = definition != null
                ? definition.TargetWidth
                : ParallaxTargetLayerWidth;
            ValidatePersistentLayer(themeRoot, "Layer 01 - Far", far, targetWidth,
                definition != null ? definition.FarSortingOrder : -110,
                settings.FarAlpha, previewVisible);
            ValidatePersistentLayer(themeRoot, "Layer 02 - Mid", mid, targetWidth,
                definition != null ? definition.MidSortingOrder : -90,
                settings.MidAlpha, previewVisible);
            ValidatePersistentLayer(themeRoot, "Layer 03 - Near", near, targetWidth,
                definition != null ? definition.NearSortingOrder : -70,
                settings.NearAlpha, previewVisible);
        }

        private static void ValidatePersistentLayer(
            Transform themeRoot,
            string layerName,
            Sprite expectedSprite,
            float targetWidth,
            int expectedSortingOrder,
            float expectedAlpha,
            bool previewVisible)
        {
            var layer = themeRoot.Find(layerName);
            var renderers = layer != null
                ? layer.GetComponentsInChildren<SpriteRenderer>(true)
                : Array.Empty<SpriteRenderer>();
            var renderer = layer != null ? layer.GetComponent<SpriteRenderer>() : null;
            var authoredWidth = expectedSprite.rect.width / Mathf.Max(1f, expectedSprite.pixelsPerUnit);
            var expectedScale = targetWidth / Mathf.Max(0.01f, authoredWidth);
            if (renderer == null || renderer.sprite != expectedSprite || !renderer.enabled ||
                renderers.Length != PrototypeParallaxBackground.TilesPerLayer || renderer.flipX || renderer.flipY ||
                renderer.sortingOrder != expectedSortingOrder ||
                Mathf.Abs(Mathf.Abs(layer.lossyScale.x) - expectedScale) > 0.001f ||
                Mathf.Abs(Mathf.Abs(layer.lossyScale.y) - expectedScale) > 0.001f ||
                Mathf.Abs(renderer.color.a - (previewVisible ? expectedAlpha : 0f)) > 0.001f)
            {
                throw new InvalidOperationException(
                    $"Persistent background layer is invalid: {themeRoot.name}/{layerName}.");
            }

            ValidatePersistentRepeatTile(layer, PrototypeParallaxBackground.LeftRepeatTileName,
                expectedSprite, expectedSortingOrder, expectedAlpha, previewVisible, -authoredWidth);
            ValidatePersistentRepeatTile(layer, PrototypeParallaxBackground.RightRepeatTileName,
                expectedSprite, expectedSortingOrder, expectedAlpha, previewVisible, authoredWidth);
        }

        private static void ValidatePersistentRepeatTile(
            Transform layer,
            string tileName,
            Sprite expectedSprite,
            int expectedSortingOrder,
            float expectedAlpha,
            bool previewVisible,
            float expectedLocalX)
        {
            var tile = FindDirectChild(layer, tileName);
            var renderer = tile != null ? tile.GetComponent<SpriteRenderer>() : null;
            if (renderer == null || renderer.sprite != expectedSprite || !renderer.enabled ||
                renderer.flipX || renderer.flipY || renderer.sortingOrder != expectedSortingOrder ||
                Vector3.Distance(tile.localPosition, new Vector3(expectedLocalX, 0f, 0f)) > 0.001f ||
                Quaternion.Angle(tile.localRotation, Quaternion.identity) > 0.001f ||
                Vector3.Distance(tile.localScale, Vector3.one) > 0.001f ||
                Mathf.Abs(renderer.color.a - (previewVisible ? expectedAlpha : 0f)) > 0.001f)
            {
                throw new InvalidOperationException(
                    $"Persistent background repeat tile is invalid: {layer.parent.name}/{layer.name}/{tileName}.");
            }
        }

        private static void ValidateSceneAuthoringConsumption(
            GameObject runtimeRoot,
            PrototypeWorldAuthoring authoring)
        {
            if (authoring == null)
            {
                throw new InvalidOperationException("Runtime world could not find the Scene authoring root.");
            }

            authoring.RefreshChildren();
            var runtimeLevel = runtimeRoot.transform.Find("Dynamic Gameplay Objects - Scene Authored Layout");
            if (runtimeLevel == null)
            {
                throw new InvalidOperationException(
                    "Runtime world did not use the editable Scene layout; dynamic gameplay root is missing.");
            }

            var surfaceSet = UnityEngine.Object.FindObjectsByType<PrototypeTilemapSurfaceSet>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(candidate => candidate != null && candidate.MatchesCurrentStage(authoring));
            var tilemapOwnsStaticGeometry = surfaceSet != null && surfaceSet.RuntimeAuthoritative;

            foreach (var piece in authoring.Pieces.Where(piece => piece != null && piece.gameObject.activeInHierarchy))
            {
                if (piece.Kind == PrototypeLevelPieceKind.SupportBeam ||
                    piece.Kind == PrototypeLevelPieceKind.DecorationCable ||
                    (tilemapOwnsStaticGeometry &&
                     (piece.Kind == PrototypeLevelPieceKind.Ground ||
                      piece.Kind == PrototypeLevelPieceKind.MagneticAnchor ||
                      piece.Kind == PrototypeLevelPieceKind.Hazard)))
                {
                    continue;
                }

                var runtimePiece = runtimeLevel.Find(piece.gameObject.name);
                if (runtimePiece == null ||
                    Vector2.Distance(runtimePiece.position, piece.WorldPosition) > 0.001f ||
                    Quaternion.Angle(runtimePiece.rotation, piece.WorldRotation) > 0.05f)
                {
                    throw new InvalidOperationException(
                        $"Runtime geometry does not match Scene authoring: {piece.gameObject.name}.");
                }

                Vector2 runtimeSize;
                if (piece.Kind == PrototypeLevelPieceKind.Hazard)
                {
                    var collider = runtimePiece.GetComponent<BoxCollider2D>();
                    runtimeSize = collider != null
                        ? Vector2.Scale(collider.size,
                            new Vector2(Mathf.Abs(runtimePiece.lossyScale.x), Mathf.Abs(runtimePiece.lossyScale.y)))
                        : Vector2.zero;
                }
                else
                {
                    runtimeSize = new Vector2(
                        Mathf.Abs(runtimePiece.lossyScale.x),
                        Mathf.Abs(runtimePiece.lossyScale.y));
                }

                if (Vector2.Distance(runtimeSize, piece.WorldSize) > 0.001f)
                {
                    throw new InvalidOperationException(
                        $"Runtime geometry size does not match Scene authoring: {piece.gameObject.name} / " +
                        $"runtime={runtimeSize}, authored={piece.WorldSize}.");
                }
            }

            var playerSpawn = authoring.FindSpawn(PrototypeSpawnKind.Player);
            var scenePlayer = playerSpawn != null ? playerSpawn.GetComponent<MagneticSpearPlayer>() : null;
            if (!IsScenePlayerReady(playerSpawn) || scenePlayer == null ||
                scenePlayer.transform.IsChildOf(runtimeRoot.transform) ||
                runtimeRoot.GetComponentsInChildren<MagneticSpearPlayer>(true).Length != 0)
            {
                throw new InvalidOperationException(
                    "Play must reuse the editable Scene Player without creating or reparenting a runtime duplicate.");
            }

            ValidateRuntimePosition(scenePlayer.transform, playerSpawn, "Scene player");
            ValidateRuntimePosition(runtimeRoot.transform.Find("BOSS - Iron-vein Gatekeeper"),
                authoring.FindSpawn(PrototypeSpawnKind.Boss), "boss");
            ValidateRuntimePosition(runtimeRoot.transform.Find("Record Core - Press E"),
                authoring.FindSpawn(PrototypeSpawnKind.RecordCore), "record core");

            var cameraSpawn = authoring.FindSpawn(PrototypeSpawnKind.CameraStart);
            var sceneCamera = cameraSpawn != null ? cameraSpawn.GetComponent<Camera>() : null;
            var sceneCameraController = cameraSpawn != null ? cameraSpawn.GetComponent<PrototypeCamera2D>() : null;
            if (sceneCamera == null || sceneCameraController == null ||
                !sceneCamera.CompareTag("MainCamera") || !sceneCamera.orthographic ||
                sceneCamera.transform.IsChildOf(runtimeRoot.transform))
            {
                throw new InvalidOperationException(
                    "The editable Scene Main Camera is missing or was replaced by a runtime-only camera.");
            }

            var runtimeOnlyCameras = runtimeRoot.GetComponentsInChildren<Camera>(true);
            if (runtimeOnlyCameras.Length != 0)
            {
                throw new InvalidOperationException(
                    $"Play must reuse the Scene Main Camera; found {runtimeOnlyCameras.Length} runtime camera(s).");
            }

            var allSceneCameras = authoring.gameObject.scene.GetRootGameObjects()
                .SelectMany(rootObject => rootObject.GetComponentsInChildren<Camera>(true))
                .ToArray();
            if (allSceneCameras.Length != 1 || allSceneCameras[0] != sceneCamera)
            {
                throw new InvalidOperationException(
                    $"The prototype must contain exactly one Scene Main Camera; found {allSceneCameras.Length}.");
            }

            foreach (var spawn in authoring.Spawns.Where(spawn => spawn != null && spawn.gameObject.activeInHierarchy))
            {
                switch (spawn.Kind)
                {
                    case PrototypeSpawnKind.Enemy:
                        ValidateRuntimePosition(runtimeRoot.transform.Find(spawn.gameObject.name), spawn,
                            $"enemy '{spawn.gameObject.name}'");
                        break;
                    case PrototypeSpawnKind.Checkpoint:
                        ValidateRuntimePosition(FindDirectChild(
                                runtimeRoot.transform.Find("Tutorial and Checkpoint Triggers"),
                                $"Checkpoint - {spawn.Text}"),
                            spawn, $"checkpoint '{spawn.Text}'");
                        break;
                    case PrototypeSpawnKind.Tutorial:
                        ValidateRuntimePosition(FindDirectChild(
                                runtimeRoot.transform.Find("Tutorial and Checkpoint Triggers"),
                                $"Tutorial - {spawn.Text}"),
                            spawn, $"tutorial '{spawn.gameObject.name}'");
                        break;
                }
            }
        }

        private static void ValidateStageLockedBackground(PrototypeWorldAuthoring authoring)
        {
            if (authoring == null)
            {
                throw new InvalidOperationException("Stage background validation requires Scene authoring.");
            }

            PrototypeBackgroundZones.GetWeights(new Vector2(-500f, 500f),
                out var leftUnderground, out var leftIndustrial, out var leftBusan);
            PrototypeBackgroundZones.GetWeights(new Vector2(500f, -500f),
                out var rightUnderground, out var rightIndustrial, out var rightBusan);
            var leftWeights = new Vector3(leftUnderground, leftIndustrial, leftBusan);
            var rightWeights = new Vector3(rightUnderground, rightIndustrial, rightBusan);
            var expectedWeights = PrototypeStageBackgroundResolver.Resolve(authoring).Theme switch
            {
                PrototypeBackgroundTheme.IndustrialPort => Vector3.up,
                PrototypeBackgroundTheme.BusanHarbor => Vector3.forward,
                _ => Vector3.right
            };

            if (Vector3.Distance(leftWeights, rightWeights) > 0.0001f ||
                Vector3.Distance(leftWeights, expectedWeights) > 0.0001f ||
                PrototypeStageBackgroundState.CurrentStageCleared)
            {
                throw new InvalidOperationException(
                    $"Background theme must stay locked for the whole uncleared stage: " +
                    $"left={leftWeights}, right={rightWeights}, expected={expectedWeights}, " +
                    $"cleared={PrototypeStageBackgroundState.CurrentStageCleared}.");
            }
        }

        private static void ValidateContinuousParallaxMath()
        {
            var anchor = new Vector2(10f, 4f);
            var cameraStart = anchor;
            var cameraEnd = anchor + new Vector2(10f, 6f);
            var farStart = PrototypeParallaxBackground.CalculateAnchoredLayerCenter(
                cameraStart, anchor, PrototypeParallaxBackground.FarScrollX,
                PrototypeParallaxBackground.FarScrollY);
            var farEnd = PrototypeParallaxBackground.CalculateAnchoredLayerCenter(
                cameraEnd, anchor, PrototypeParallaxBackground.FarScrollX,
                PrototypeParallaxBackground.FarScrollY);
            var midEnd = PrototypeParallaxBackground.CalculateAnchoredLayerCenter(
                cameraEnd, anchor, PrototypeParallaxBackground.MidScrollX,
                PrototypeParallaxBackground.MidScrollY);
            var nearEnd = PrototypeParallaxBackground.CalculateAnchoredLayerCenter(
                cameraEnd, anchor, PrototypeParallaxBackground.NearScrollX,
                PrototypeParallaxBackground.NearScrollY);
            var farDelta = farEnd - farStart;
            var farScreenScroll = cameraEnd.x - farEnd.x;
            var midScreenScroll = cameraEnd.x - midEnd.x;
            var nearScreenScroll = cameraEnd.x - nearEnd.x;

            if (Mathf.Abs(farDelta.x - 8.2f) > 0.001f || Mathf.Abs(farDelta.y - 5.76f) > 0.001f ||
                Mathf.Abs(farScreenScroll - 1.8f) > 0.001f ||
                Mathf.Abs(midScreenScroll - 3f) > 0.001f ||
                Mathf.Abs(nearScreenScroll - 4.2f) > 0.001f ||
                !(farScreenScroll < midScreenScroll && midScreenScroll < nearScreenScroll))
            {
                throw new InvalidOperationException(
                    $"Continuous parallax math is invalid: farDelta={farDelta}, " +
                    $"screenScroll=({farScreenScroll:0.###}, {midScreenScroll:0.###}, {nearScreenScroll:0.###}).");
            }
        }

        private static Transform FindDirectChild(Transform parent, string childName)
        {
            if (parent == null)
            {
                return null;
            }

            for (var index = 0; index < parent.childCount; index++)
            {
                var child = parent.GetChild(index);
                if (child.name == childName)
                {
                    return child;
                }
            }

            return null;
        }

        private static void ValidateRuntimePosition(
            Transform runtimeTransform,
            PrototypeSpawnAuthoring authoredSpawn,
            string label,
            bool ignoreZ = false)
        {
            if (runtimeTransform == null || authoredSpawn == null)
            {
                throw new InvalidOperationException($"Scene-authored {label} is missing from the runtime world.");
            }

            var runtimePosition = ignoreZ
                ? (Vector2)runtimeTransform.position
                : new Vector2(runtimeTransform.position.x, runtimeTransform.position.y);
            if (Vector2.Distance(runtimePosition, authoredSpawn.Position) > 0.001f)
            {
                throw new InvalidOperationException(
                    $"Runtime {label} position does not match Scene authoring: " +
                    $"runtime={runtimePosition}, authored={authoredSpawn.Position}.");
            }
        }

        private static PrototypeWorldAuthoring EnsureSceneAuthoring(Scene scene)
        {
            var existing = scene.GetRootGameObjects()
                .Select(root => root.GetComponent<PrototypeWorldAuthoring>())
                .FirstOrDefault(authoring => authoring != null);
            if (existing != null)
            {
                existing.RefreshChildren();
                EnsureStageBackgroundAuthoringGroupName(existing);
                EnsureAuthoredSceneCamera(existing);
                EnsureEditableScenePlayer(existing);
                EnsureAuthoringPreviewRenderers(existing);
                EnsurePersistentSceneBackground(scene, existing);
                EditorSceneManager.MarkSceneDirty(scene);
                return existing;
            }

            // One-time recovery for an obsolete authoring root whose script
            // references can no longer deserialize. Only the exact generated root
            // name is replaced; a healthy authoring component is always preserved.
            var obsoleteGeneratedRoot = scene.GetRootGameObjects()
                .FirstOrDefault(root => root.name == SceneAuthoringRootName);
            if (obsoleteGeneratedRoot != null)
            {
                UnityEngine.Object.DestroyImmediate(obsoleteGeneratedRoot);
            }

            var rootObject = new GameObject(SceneAuthoringRootName);
            SceneManager.MoveGameObjectToScene(rootObject, scene);
            var authoring = rootObject.AddComponent<PrototypeWorldAuthoring>();

            var geometry = CreateAuthoringGroup(rootObject.transform, "01 GEOMETRY - MOVE AND SCALE");
            var grounds = CreateAuthoringGroup(geometry, "Grounds");
            var anchors = CreateAuthoringGroup(geometry, "Magnetic Anchors");
            var hazards = CreateAuthoringGroup(geometry, "Hazards - Trigger Volumes");
            var structure = CreateAuthoringGroup(geometry, "Structure and Devices");

            var concrete = new Color(0.08f, 0.11f, 0.13f);
            var construction = new Color(0.12f, 0.11f, 0.09f);
            var facility = new Color(0.07f, 0.11f, 0.13f);
            var anchorColor = new Color(0.18f, 0.25f, 0.29f);
            var hazardColor = new Color(0.94f, 0.18f, 0.16f);

            AddPiece(grounds, "Entrance Floor", PrototypeLevelPieceKind.Ground,
                new Vector2(0f, -2f), new Vector2(24f, 1f), concrete);
            AddPiece(grounds, "Boss Arena Floor", PrototypeLevelPieceKind.Ground,
                new Vector2(107.5f, -2f), new Vector2(29f, 1f), new Color(0.06f, 0.08f, 0.11f));
            AddPiece(grounds, "Subway Shaft Intake", PrototypeLevelPieceKind.Ground,
                new Vector2(18f, -2f), new Vector2(8f, 1f), concrete);
            AddPiece(grounds, "Subway Right Landing", PrototypeLevelPieceKind.Ground,
                new Vector2(29f, 4.2f), new Vector2(10f, 0.5f), concrete);
            AddPiece(grounds, "Subway High Return", PrototypeLevelPieceKind.Ground,
                new Vector2(20.5f, 8.2f), new Vector2(7f, 0.5f), concrete);
            AddPiece(grounds, "Redevelopment Entry Deck", PrototypeLevelPieceKind.Ground,
                new Vector2(36.5f, 1f), new Vector2(7f, 0.5f), construction);
            AddPiece(grounds, "Construction Combat Balcony", PrototypeLevelPieceKind.Ground,
                new Vector2(46.5f, 4f), new Vector2(9f, 0.5f), construction);
            AddPiece(grounds, "Construction High Return", PrototypeLevelPieceKind.Ground,
                new Vector2(39.5f, 8.2f), new Vector2(7f, 0.5f), construction);
            AddPiece(grounds, "Crane High Catwalk", PrototypeLevelPieceKind.Ground,
                new Vector2(54f, 10.5f), new Vector2(7f, 0.5f), construction);
            AddPiece(grounds, "Power Facility Landing", PrototypeLevelPieceKind.Ground,
                new Vector2(75f, 0.9f), new Vector2(7f, 0.5f), facility);
            AddPiece(grounds, "Transformer Combat Balcony", PrototypeLevelPieceKind.Ground,
                new Vector2(85f, 5.2f), new Vector2(9f, 0.5f), facility);
            AddPiece(grounds, "Transformer High Return", PrototypeLevelPieceKind.Ground,
                new Vector2(79.5f, 10.5f), new Vector2(8f, 0.5f), facility);
            AddPiece(grounds, "Gatekeeper Antechamber Ledge", PrototypeLevelPieceKind.Ground,
                new Vector2(95f, 2f), new Vector2(6f, 0.5f), facility);

            AddPiece(anchors, "Subway Magnetic Lift Wall", PrototypeLevelPieceKind.MagneticAnchor,
                new Vector2(23f, 2f), new Vector2(0.7f, 8f), anchorColor);
            AddPiece(anchors, "Subway Return Ceiling", PrototypeLevelPieceKind.MagneticAnchor,
                new Vector2(25.8f, 11f), new Vector2(3.6f, 0.5f), anchorColor);
            AddPiece(anchors, "Subway Exit Hook", PrototypeLevelPieceKind.MagneticAnchor,
                new Vector2(35f, 5.3f), new Vector2(0.55f, 0.55f), anchorColor, true);
            AddPiece(anchors, "Construction Magnetic Lift Wall", PrototypeLevelPieceKind.MagneticAnchor,
                new Vector2(41f, 4.2f), new Vector2(0.7f, 7.2f), anchorColor);
            AddPiece(anchors, "Construction Counterweight", PrototypeLevelPieceKind.MagneticAnchor,
                new Vector2(39.5f, 12.3f), new Vector2(0.55f, 2f), anchorColor);
            AddPiece(anchors, "Crane Beam Anchor", PrototypeLevelPieceKind.MagneticAnchor,
                new Vector2(54f, 14f), new Vector2(4f, 0.5f), anchorColor);
            AddPiece(anchors, "Mandatory Crane Hook", PrototypeLevelPieceKind.MagneticAnchor,
                new Vector2(70.5f, 7.4f), new Vector2(0.55f, 0.55f), anchorColor, true);
            AddPiece(anchors, "Facility Magnetic Climb Rail", PrototypeLevelPieceKind.MagneticAnchor,
                new Vector2(80f, 4.8f), new Vector2(0.65f, 7.4f), anchorColor);
            AddPiece(anchors, "Transformer Crown Anchor", PrototypeLevelPieceKind.MagneticAnchor,
                new Vector2(86.5f, 14f), new Vector2(2f, 0.5f), anchorColor);
            AddPiece(anchors, "Power Exit Hook", PrototypeLevelPieceKind.MagneticAnchor,
                new Vector2(92f, 7.6f), new Vector2(0.55f, 0.55f), anchorColor, true);
            AddPiece(anchors, "Boss Left Rail", PrototypeLevelPieceKind.MagneticAnchor,
                new Vector2(101f, 4.2f), new Vector2(0.55f, 3.4f), anchorColor);
            AddPiece(anchors, "Boss Right Rail", PrototypeLevelPieceKind.MagneticAnchor,
                new Vector2(116f, 4.5f), new Vector2(0.55f, 3.8f), anchorColor);

            AddPiece(hazards, "Entrance Gap", PrototypeLevelPieceKind.Hazard,
                new Vector2(13f, -5.5f), new Vector2(2f, 7f), hazardColor);
            AddPiece(hazards, "Subway Switchback Void", PrototypeLevelPieceKind.Hazard,
                new Vector2(25.5f, -6f), new Vector2(25f, 7f), hazardColor);
            AddPiece(hazards, "Redevelopment Shaft Void", PrototypeLevelPieceKind.Hazard,
                new Vector2(48f, -6f), new Vector2(20f, 7f), hazardColor);
            AddPiece(hazards, "Mandatory Magnetic Gap", PrototypeLevelPieceKind.Hazard,
                new Vector2(64.5f, -6f), new Vector2(15f, 7f), hazardColor);
            AddPiece(hazards, "Power Zigzag Void", PrototypeLevelPieceKind.Hazard,
                new Vector2(86.25f, -6f), new Vector2(15.5f, 7f), hazardColor);
            AddPiece(hazards, "Global Fall Recovery", PrototypeLevelPieceKind.Hazard,
                new Vector2(55f, -13f), new Vector2(160f, 4f), hazardColor);

            AddBeam(structure, "Subway Diagonal Brace", new Vector2(23f, -1.8f), new Vector2(29f, 4f),
                Color.Lerp(concrete, Color.black, 0.28f));
            AddBeam(structure, "Construction Left Brace", new Vector2(41f, 1f), new Vector2(39.5f, 8f),
                Color.Lerp(construction, Color.black, 0.28f));
            AddBeam(structure, "Crane Catwalk Brace", new Vector2(50.5f, 4.5f), new Vector2(54f, 10.3f),
                Color.Lerp(construction, Color.black, 0.28f));
            AddBeam(structure, "Transformer Return Brace", new Vector2(85f, 5f), new Vector2(79.5f, 10.3f),
                Color.Lerp(facility, Color.black, 0.28f));
            AddPiece(structure, "Crane Hook Cable", PrototypeLevelPieceKind.DecorationCable,
                new Vector2(70.5f, 12f), new Vector2(0.14f, 8.8f), new Color(0.12f, 0.18f, 0.2f));

            var movingPlatform = AddPiece(structure, "Moving Magnetic Plate", PrototypeLevelPieceKind.MovingPlatform,
                new Vector2(75.8f, 4.5f), new Vector2(3.2f, 0.42f), new Color(0.18f, 0.29f, 0.32f));
            var movingTarget = new GameObject("Moving Magnetic Plate - End Handle");
            movingTarget.transform.SetParent(structure, false);
            movingTarget.transform.position = new Vector3(75.8f, 9.8f, 0f);
            movingPlatform.SetTarget(movingTarget.transform);

            var door = AddPiece(structure, "Locked Metal Door", PrototypeLevelPieceKind.LockedDoor,
                new Vector2(9f, 2.5f), new Vector2(0.65f, 9f), new Color(0.24f, 0.28f, 0.31f));
            var doorSwitch = AddPiece(structure, "Door Magnetic Switch", PrototypeLevelPieceKind.DoorSwitch,
                new Vector2(6.5f, 2.45f), new Vector2(0.8f, 0.8f), new Color(1f, 0.35f, 0.24f));
            doorSwitch.SetLinkedPiece(door);

            var spawns = CreateAuthoringGroup(rootObject.transform, "02 ACTORS AND CAMERA - MOVE THESE");
            AddSpawn(spawns, "Player Spawn", PrototypeSpawnKind.Player,
                new Vector2(-9f, -1.45f), new Vector2(0.72f, 1.75f));
            AddSpawn(spawns, "Iron Shard Swarm A", PrototypeSpawnKind.Enemy,
                new Vector2(29f, 4.45f), new Vector2(0.9f, 0.7f), EnemyArchetype.IronShardSwarm);
            AddSpawn(spawns, "Iron Shard Swarm B", PrototypeSpawnKind.Enemy,
                new Vector2(46.5f, 4.25f), new Vector2(0.9f, 0.7f), EnemyArchetype.IronShardSwarm);
            AddSpawn(spawns, "Magnetized Guard A", PrototypeSpawnKind.Enemy,
                new Vector2(39.5f, 8.45f), new Vector2(1.05f, 1.55f), EnemyArchetype.MagnetizedGuard);
            AddSpawn(spawns, "Magnetized Guard B", PrototypeSpawnKind.Enemy,
                new Vector2(75f, 1.15f), new Vector2(1.05f, 1.55f), EnemyArchetype.MagnetizedGuard);
            AddSpawn(spawns, "Armored Crusher", PrototypeSpawnKind.Enemy,
                new Vector2(85f, 5.45f), new Vector2(1.35f, 2f), EnemyArchetype.ArmoredCrusher);
            AddSpawn(spawns, "Boss - Iron-vein Gatekeeper", PrototypeSpawnKind.Boss,
                new Vector2(108f, -1.45f), new Vector2(2.25f, 3.7f));
            AddSpawn(spawns, "Record Core", PrototypeSpawnKind.RecordCore,
                new Vector2(118f, -0.65f), new Vector2(1.05f, 1.05f));
            AddSpawn(spawns, "Camera Start - 320x180 Reference", PrototypeSpawnKind.CameraStart,
                new Vector2(-5.5f, 4f), new Vector2(17.8f, 10f));

            var triggers = CreateAuthoringGroup(rootObject.transform, "03 CHECKPOINTS AND TUTORIALS");
            AddSpawn(triggers, "Checkpoint - BLOCKADE ENTRANCE", PrototypeSpawnKind.Checkpoint,
                new Vector2(-9f, -1.45f), new Vector2(1.35f, 3.2f), text: "BLOCKADE ENTRANCE");
            AddSpawn(triggers, "Checkpoint - SUBWAY MAINTENANCE", PrototypeSpawnKind.Checkpoint,
                new Vector2(15f, -1.45f), new Vector2(1.35f, 3.2f), text: "SUBWAY MAINTENANCE");
            AddSpawn(triggers, "Checkpoint - REDEVELOPMENT ZONE", PrototypeSpawnKind.Checkpoint,
                new Vector2(35.5f, 1.25f), new Vector2(1.35f, 3.2f), text: "REDEVELOPMENT ZONE");
            AddSpawn(triggers, "Checkpoint - POWER FACILITY", PrototypeSpawnKind.Checkpoint,
                new Vector2(73f, 1.15f), new Vector2(1.35f, 3.2f), text: "POWER FACILITY");
            AddSpawn(triggers, "Checkpoint - GATEKEEPER ANTECHAMBER", PrototypeSpawnKind.Checkpoint,
                new Vector2(95f, 2.25f), new Vector2(1.35f, 3.2f), text: "GATEKEEPER ANTECHAMBER");

            AddSpawn(triggers, "Tutorial 01 - Movement", PrototypeSpawnKind.Tutorial,
                new Vector2(-8f, -1.45f), new Vector2(1.4f, 3.2f),
                text: "A / D MOVE    SPACE JUMP / DOUBLE JUMP    SHIFT DASH");
            AddSpawn(triggers, "Tutorial 02 - Aim and Throw", PrototypeSpawnKind.Tutorial,
                new Vector2(2.5f, -1.45f), new Vector2(1.4f, 3.2f),
                text: "AIM WITH MOUSE - RIGHT CLICK the RED metal switch");
            AddSpawn(triggers, "Tutorial 03 - Recall", PrototypeSpawnKind.Tutorial,
                new Vector2(10.5f, -1.45f), new Vector2(1.4f, 3.2f),
                text: "R recalls the spear from every non-held state");
            AddSpawn(triggers, "Tutorial 04 - Magnetic Climb", PrototypeSpawnKind.Tutorial,
                new Vector2(16f, -1.45f), new Vector2(1.5f, 3.4f),
                text: "Aim high on BLUE metal, throw, then hold Q to climb");
            AddSpawn(triggers, "Tutorial 05 - Fold Left", PrototypeSpawnKind.Tutorial,
                new Vector2(29f, 4.45f), new Vector2(2.2f, 3.4f),
                text: "The route folds LEFT above you - chain the next anchor");
            AddSpawn(triggers, "Tutorial 06 - Preserve Momentum", PrototypeSpawnKind.Tutorial,
                new Vector2(36.5f, 1.25f), new Vector2(2f, 3.4f),
                text: "Keep release momentum: RIGHT climb, LEFT return, RIGHT exit");
            AddSpawn(triggers, "Tutorial 07 - Crane Drop", PrototypeSpawnKind.Tutorial,
                new Vector2(54f, 10.75f), new Vector2(2.2f, 3.4f),
                text: "Long drop: anchor the crane hook, pull, then steer onto the low deck");
            AddSpawn(triggers, "Tutorial 08 - Magnetic Strike", PrototypeSpawnKind.Tutorial,
                new Vector2(75f, 1.15f), new Vector2(2.2f, 3.4f),
                text: "LEFT CLICK while pulling = magnetic strike without losing speed");
            AddSpawn(triggers, "Tutorial 09 - Final Hook", PrototypeSpawnKind.Tutorial,
                new Vector2(85f, 5.45f), new Vector2(2.2f, 3.4f),
                text: "Climb back LEFT, then use the final hook to descend into the arena");

            var backgroundZones = CreateAuthoringGroup(rootObject.transform, StageBackgroundAuthoringGroupName);
            AddZone(backgroundZones, "Underground Market Zone", PrototypeBackgroundTheme.UndergroundMarket,
                new Rect(-20f, -10f, 54f, 36f), new Vector2(10f, 4f));
            AddZone(backgroundZones, "Industrial Port Zone", PrototypeBackgroundTheme.IndustrialPort,
                new Rect(34f, -10f, 40f, 38f), new Vector2(53f, 7f));
            AddZone(backgroundZones, "Busan Harbor Zone", PrototypeBackgroundTheme.BusanHarbor,
                new Rect(74f, -10f, 56f, 36f), new Vector2(100f, 4f));

            authoring.RefreshChildren();
            EnsureAuthoredSceneCamera(authoring);
            EnsureEditableScenePlayer(authoring);
            EnsureAuthoringPreviewRenderers(authoring);
            EnsurePersistentSceneBackground(scene, authoring);
            EditorUtility.SetDirty(authoring);
            EditorSceneManager.MarkSceneDirty(scene);
            return authoring;
        }

        private static void EnsureStageBackgroundAuthoringGroupName(PrototypeWorldAuthoring authoring)
        {
            if (authoring == null)
            {
                return;
            }

            var legacyGroup = authoring.transform.Find(LegacyParallaxZoneGroupName);
            if (legacyGroup == null)
            {
                return;
            }

            legacyGroup.name = StageBackgroundAuthoringGroupName;
            EditorUtility.SetDirty(legacyGroup.gameObject);
            EditorSceneManager.MarkSceneDirty(authoring.gameObject.scene);
        }

        private static Transform CreateAuthoringGroup(Transform parent, string name)
        {
            var group = new GameObject(name).transform;
            group.SetParent(parent, false);
            return group;
        }

        private static PrototypeLevelPieceAuthoring AddPiece(
            Transform parent,
            string name,
            PrototypeLevelPieceKind kind,
            Vector2 position,
            Vector2 size,
            Color color,
            bool passThrough = false,
            float rotation = 0f)
        {
            var pieceObject = new GameObject(name);
            pieceObject.transform.SetParent(parent, false);
            var piece = pieceObject.AddComponent<PrototypeLevelPieceAuthoring>();
            piece.Configure(kind, position, size, color, passThrough, worldRotation: rotation);
            return piece;
        }

        private static PrototypeLevelPieceAuthoring AddBeam(
            Transform parent,
            string name,
            Vector2 first,
            Vector2 second,
            Color color)
        {
            var delta = second - first;
            var rotation = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            return AddPiece(parent, name, PrototypeLevelPieceKind.SupportBeam,
                (first + second) * 0.5f, new Vector2(delta.magnitude, 0.16f), color, rotation: rotation);
        }

        private static PrototypeSpawnAuthoring AddSpawn(
            Transform parent,
            string name,
            PrototypeSpawnKind kind,
            Vector2 position,
            Vector2 areaSize,
            EnemyArchetype enemyType = EnemyArchetype.IronShardSwarm,
            string text = "")
        {
            var spawnObject = new GameObject(name);
            spawnObject.transform.SetParent(parent, false);
            var spawn = spawnObject.AddComponent<PrototypeSpawnAuthoring>();
            spawn.Configure(kind, position, areaSize, enemyType, text);
            return spawn;
        }

        private static PrototypeStageDefinition GetConfiguredStage(PrototypeWorldAuthoring authoring)
        {
            var database = AssetDatabase.LoadAssetAtPath<PrototypeGameDatabase>(
                PrototypeGameDbPipeline.DatabaseAssetPath);
            return database != null && authoring != null &&
                   database.TryGetStage(authoring.StageId, out var stage) && stage != null && stage.Enabled
                ? stage
                : null;
        }

        private static PrototypeBackgroundThemeDefinition GetConfiguredBackgroundTheme(
            PrototypeBackgroundTheme theme)
        {
            var database = AssetDatabase.LoadAssetAtPath<PrototypeGameDatabase>(
                PrototypeGameDbPipeline.DatabaseAssetPath);
            return database != null && database.TryGetBackgroundTheme(theme, out var definition)
                ? definition
                : null;
        }

        private static Camera EnsureAuthoredSceneCamera(PrototypeWorldAuthoring authoring)
        {
            if (authoring == null)
            {
                return null;
            }

            authoring.RefreshChildren();
            var cameraSpawn = authoring.FindSpawn(PrototypeSpawnKind.CameraStart);
            if (cameraSpawn == null)
            {
                return null;
            }

            var cameraObject = cameraSpawn.gameObject;
            var camera = cameraObject.GetComponent<Camera>();
            var configuredStage = GetConfiguredStage(authoring);
            var orthographicSize = configuredStage != null
                ? configuredStage.CameraOrthographicSize
                : PrototypeCamera2D.DefaultCompositionOrthographicSize;
            var outputAspect = configuredStage != null
                ? configuredStage.OutputWidth / (float)Mathf.Max(1, configuredStage.OutputHeight)
                : PrototypeCamera2D.TargetAspect;
            var created = camera == null;
            if (created)
            {
                cameraObject.name = SceneCameraName;
                cameraSpawn.Configure(
                    PrototypeSpawnKind.CameraStart,
                    cameraSpawn.Position,
                    new Vector2(
                        orthographicSize * 2f * outputAspect,
                        orthographicSize * 2f));
                cameraObject.transform.position = new Vector3(
                    cameraObject.transform.position.x,
                    cameraObject.transform.position.y,
                    -10f);
                camera = cameraObject.AddComponent<Camera>();
                camera.orthographicSize = orthographicSize;
                camera.backgroundColor = new Color(0.018f, 0.035f, 0.052f);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 100f;
            }

            cameraObject.tag = "MainCamera";
            camera.orthographic = true;
            camera.orthographicSize = orthographicSize;
            camera.enabled = true;
            var controller = cameraObject.GetComponent<PrototypeCamera2D>() ??
                cameraObject.AddComponent<PrototypeCamera2D>();
            if (configuredStage != null)
            {
                controller.ApplyStageDefinition(configuredStage);
            }

            EditorUtility.SetDirty(cameraObject);
            EditorUtility.SetDirty(cameraSpawn);
            EditorUtility.SetDirty(camera);
            EditorUtility.SetDirty(controller);
            EditorSceneManager.MarkSceneDirty(cameraObject.scene);
            return camera;
        }

        private static PrototypeBackgroundZoneAuthoring AddZone(
            Transform parent,
            string name,
            PrototypeBackgroundTheme theme,
            Rect bounds,
            Vector2 anchorPosition)
        {
            var anchorObject = new GameObject($"{name} - Parallax Anchor");
            anchorObject.transform.SetParent(parent, false);
            anchorObject.transform.position = anchorPosition;

            var zoneObject = new GameObject(name);
            zoneObject.transform.SetParent(parent, false);
            var zone = zoneObject.AddComponent<PrototypeBackgroundZoneAuthoring>();
            zone.Configure(theme, bounds, 4f, anchorObject.transform);
            return zone;
        }

        private static MagneticSpearPlayer EnsureEditableScenePlayer(PrototypeWorldAuthoring authoring)
        {
            var playerSpawn = authoring?.FindSpawn(PrototypeSpawnKind.Player);
            if (playerSpawn == null)
            {
                throw new InvalidOperationException("The editable Player spawn is missing from Scene authoring.");
            }

            var playerObject = playerSpawn.gameObject;

            var body = playerObject.GetComponent<Rigidbody2D>();
            if (body == null)
            {
                body = playerObject.AddComponent<Rigidbody2D>();
                body.gravityScale = 4f;
                body.freezeRotation = true;
                body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
                body.interpolation = RigidbodyInterpolation2D.Interpolate;
            }

            var capsule = playerObject.GetComponent<CapsuleCollider2D>();
            if (capsule == null)
            {
                capsule = playerObject.AddComponent<CapsuleCollider2D>();
                capsule.size = new Vector2(0.72f, 1.75f);
                capsule.offset = new Vector2(0f, 0.875f);
            }

            var player = playerObject.GetComponent<MagneticSpearPlayer>();
            if (player == null)
            {
                player = playerObject.AddComponent<MagneticSpearPlayer>();
            }

            EditorUtility.SetDirty(playerObject);
            EditorUtility.SetDirty(body);
            EditorUtility.SetDirty(capsule);
            EditorUtility.SetDirty(player);
            EditorSceneManager.MarkSceneDirty(playerObject.scene);
            return player;
        }

        private static GameObject EnsurePersistentSceneBackground(
            Scene scene,
            PrototypeWorldAuthoring authoring)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<PrototypeBackgroundCatalog>(BackgroundCatalogPath);
            if (catalog == null || !catalog.IsComplete)
            {
                throw new InvalidOperationException(
                    $"Persistent Scene background requires a complete catalog: {BackgroundCatalogPath}");
            }

            var backgroundRoot = FindSceneBackgroundRoot(scene);
            if (backgroundRoot == null)
            {
                backgroundRoot = new GameObject(RuntimeBackgroundRootName);
                SceneManager.MoveGameObjectToScene(backgroundRoot, scene);
                backgroundRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                backgroundRoot.transform.localScale = Vector3.one;
            }

            backgroundRoot.SetActive(true);
            var parallax = backgroundRoot.GetComponent<PrototypeParallaxBackground>();
            if (parallax == null)
            {
                parallax = backgroundRoot.AddComponent<PrototypeParallaxBackground>();
            }
            parallax.ApplyGameDatabaseSettings(authoring);
            var settings = parallax.ActiveSettings;

            var cameraSpawn = authoring?.FindSpawn(PrototypeSpawnKind.CameraStart);
            var cameraPosition = cameraSpawn != null
                ? (Vector2)cameraSpawn.transform.position
                : new Vector2(-5.5f, ParallaxReferenceCameraY);
            var activeTheme = PrototypeStageBackgroundResolver.Resolve(authoring).Theme;

            EnsurePersistentTheme(
                backgroundRoot.transform,
                authoring,
                "Theme 01 - Underground Market",
                PrototypeBackgroundTheme.UndergroundMarket,
                catalog.undergroundMarketFar,
                catalog.undergroundMarketMid,
                catalog.undergroundMarketNear,
                new Color(0.97f, 0.99f, 1f),
                cameraPosition,
                activeTheme == PrototypeBackgroundTheme.UndergroundMarket,
                settings);
            EnsurePersistentTheme(
                backgroundRoot.transform,
                authoring,
                "Theme 02 - Industrial Port",
                PrototypeBackgroundTheme.IndustrialPort,
                catalog.powerFacilityFar,
                catalog.powerFacilityMid,
                catalog.powerFacilityNear,
                new Color(0.98f, 0.99f, 1f),
                cameraPosition,
                activeTheme == PrototypeBackgroundTheme.IndustrialPort,
                settings);
            EnsurePersistentTheme(
                backgroundRoot.transform,
                authoring,
                "Theme 03 - Busan Harbor",
                PrototypeBackgroundTheme.BusanHarbor,
                catalog.busanHarborFar,
                catalog.busanHarborMid,
                catalog.busanHarborNear,
                Color.white,
                cameraPosition,
                activeTheme == PrototypeBackgroundTheme.BusanHarbor,
                settings);

            EditorUtility.SetDirty(backgroundRoot);
            EditorSceneManager.MarkSceneDirty(scene);
            return backgroundRoot;
        }

        private static void EnsurePersistentTheme(
            Transform backgroundRoot,
            PrototypeWorldAuthoring authoring,
            string themeName,
            PrototypeBackgroundTheme theme,
            Sprite far,
            Sprite mid,
            Sprite near,
            Color tint,
            Vector2 cameraPosition,
            bool previewVisible,
            PrototypeStageBackgroundDefinition settings)
        {
            var themeRoot = backgroundRoot.Find(themeName);
            if (themeRoot == null)
            {
                themeRoot = new GameObject(themeName).transform;
                themeRoot.SetParent(backgroundRoot, false);
            }

            themeRoot.gameObject.SetActive(true);
            // The source layers are one registered composition. Start every theme
            // from the same editable CameraStart frame; zone anchors are only map
            // composition guides and must not pull the layers apart.
            var anchor = cameraPosition;
            tint = settings.Tint;
            var definition = GetConfiguredBackgroundTheme(theme);
            var targetWidth = definition != null
                ? definition.TargetWidth
                : ParallaxTargetLayerWidth;

            EnsurePersistentLayer(themeRoot, PrototypeParallaxBackground.FarLayerName, far, targetWidth, tint,
                settings.FarAlpha, definition != null ? definition.FarSortingOrder : -110,
                settings.FarScroll.x, settings.FarScroll.y,
                cameraPosition, anchor, settings.AnchorOffset, previewVisible);
            EnsurePersistentLayer(themeRoot, "Layer 02 - Mid", mid, targetWidth,
                Color.Lerp(tint, Color.black, 0.06f),
                settings.MidAlpha, definition != null ? definition.MidSortingOrder : -90,
                settings.MidScroll.x, settings.MidScroll.y,
                cameraPosition, anchor, settings.AnchorOffset, previewVisible);
            EnsurePersistentLayer(themeRoot, "Layer 03 - Near", near, targetWidth,
                Color.Lerp(tint, Color.black, 0.12f),
                settings.NearAlpha, definition != null ? definition.NearSortingOrder : -70,
                settings.NearScroll.x, settings.NearScroll.y,
                cameraPosition, anchor, settings.AnchorOffset, previewVisible);
            EditorUtility.SetDirty(themeRoot.gameObject);
        }

        private static void EnsurePersistentLayer(
            Transform themeRoot,
            string layerName,
            Sprite sprite,
            float targetWidth,
            Color tint,
            float baseAlpha,
            int sortingOrder,
            float parallaxX,
            float parallaxY,
            Vector2 cameraPosition,
            Vector2 anchor,
            Vector2 positionOffset,
            bool previewVisible)
        {
            var layer = themeRoot.Find(layerName);
            if (layer == null)
            {
                layer = new GameObject(layerName).transform;
                layer.SetParent(themeRoot, false);
            }

            var renderer = layer.GetComponent<SpriteRenderer>();
            if (renderer == null)
            {
                renderer = layer.gameObject.AddComponent<SpriteRenderer>();
            }

            renderer.sprite = sprite;
            renderer.drawMode = SpriteDrawMode.Simple;
            renderer.sortingOrder = sortingOrder;
            renderer.flipX = false;
            renderer.flipY = false;
            renderer.enabled = true;
            renderer.color = new Color(tint.r, tint.g, tint.b, previewVisible ? baseAlpha : 0f);

            var authoredWidth = sprite.rect.width / Mathf.Max(1f, sprite.pixelsPerUnit);
            var worldScale = targetWidth / Mathf.Max(0.01f, authoredWidth);
            var parentScale = layer.parent != null ? layer.parent.lossyScale : Vector3.one;
            layer.localScale = new Vector3(
                worldScale / Mathf.Max(0.0001f, Mathf.Abs(parentScale.x)),
                worldScale / Mathf.Max(0.0001f, Mathf.Abs(parentScale.y)),
                1f);

            var position = PrototypeParallaxBackground.CalculateAnchoredLayerCenter(
                               cameraPosition, anchor, parallaxX, parallaxY) +
                           positionOffset;
            position = PrototypeParallaxBackground.SnapToPresentationGrid(position);
            layer.position = new Vector3(position.x, position.y, 0f);

            EnsurePersistentRepeatTile(layer, PrototypeParallaxBackground.LeftRepeatTileName,
                sprite, tint, baseAlpha, sortingOrder, -authoredWidth, previewVisible);
            EnsurePersistentRepeatTile(layer, PrototypeParallaxBackground.RightRepeatTileName,
                sprite, tint, baseAlpha, sortingOrder, authoredWidth, previewVisible);

            EditorUtility.SetDirty(layer.gameObject);
            EditorUtility.SetDirty(renderer);
        }

        private static void EnsurePersistentRepeatTile(
            Transform layer,
            string tileName,
            Sprite sprite,
            Color tint,
            float baseAlpha,
            int sortingOrder,
            float localX,
            bool previewVisible)
        {
            var tile = FindDirectChild(layer, tileName);
            var legacyName = tileName == PrototypeParallaxBackground.LeftRepeatTileName
                ? PrototypeParallaxBackground.LegacyLeftRepeatTileName
                : PrototypeParallaxBackground.LegacyRightRepeatTileName;
            var legacyTile = FindDirectChild(layer, legacyName);
            if (tile == null && legacyTile != null)
            {
                tile = legacyTile;
                tile.name = tileName;
            }
            else if (tile != null && legacyTile != null)
            {
                UnityEngine.Object.DestroyImmediate(legacyTile.gameObject);
            }

            if (tile == null)
            {
                tile = new GameObject(tileName).transform;
                tile.SetParent(layer, false);
            }

            tile.gameObject.SetActive(true);
            tile.localPosition = new Vector3(localX, 0f, 0f);
            tile.localRotation = Quaternion.identity;
            tile.localScale = Vector3.one;
            var renderer = tile.GetComponent<SpriteRenderer>();
            if (renderer == null)
            {
                renderer = tile.gameObject.AddComponent<SpriteRenderer>();
            }
            renderer.sprite = sprite;
            renderer.drawMode = SpriteDrawMode.Simple;
            renderer.sortingOrder = sortingOrder;
            renderer.flipX = false;
            renderer.flipY = false;
            renderer.enabled = true;
            renderer.color = new Color(tint.r, tint.g, tint.b, previewVisible ? baseAlpha : 0f);
            EditorUtility.SetDirty(tile.gameObject);
            EditorUtility.SetDirty(renderer);
        }

        private static PrototypeBackgroundTheme NormalizeSceneBackgroundTheme(PrototypeBackgroundTheme theme)
        {
            return theme switch
            {
                PrototypeBackgroundTheme.IndustrialPort => PrototypeBackgroundTheme.IndustrialPort,
                PrototypeBackgroundTheme.BusanHarbor => PrototypeBackgroundTheme.BusanHarbor,
                _ => PrototypeBackgroundTheme.UndergroundMarket
            };
        }

        private static GameObject FindSceneBackgroundRoot(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return null;
            }

            return scene.GetRootGameObjects()
                .FirstOrDefault(root => root.name == RuntimeBackgroundRootName);
        }

        private static bool IsSceneBackgroundReady(Scene scene, GameObject backgroundRoot)
        {
            if (backgroundRoot == null || backgroundRoot.transform.parent != null ||
                backgroundRoot.scene != scene || !backgroundRoot.activeSelf)
            {
                return false;
            }

            return backgroundRoot.GetComponentsInChildren<PrototypeParallaxBackground>(true).Length == 1 &&
                backgroundRoot.GetComponentsInChildren<SpriteRenderer>(true).Length ==
                PrototypeParallaxBackground.ExpectedSpriteRendererCount &&
                backgroundRoot.GetComponentsInChildren<Collider2D>(true).Length == 0;
        }

        private static bool IsScenePlayerReady(PrototypeSpawnAuthoring playerSpawn)
        {
            if (playerSpawn == null || playerSpawn.Kind != PrototypeSpawnKind.Player)
            {
                return false;
            }

            var previewRoot = playerSpawn.transform.Find(PlayerEditPreviewRootName);
            return playerSpawn.GetComponent<MagneticSpearPlayer>() != null &&
                playerSpawn.GetComponent<Rigidbody2D>() != null &&
                playerSpawn.GetComponent<CapsuleCollider2D>() != null &&
                previewRoot != null &&
                previewRoot.GetComponentsInChildren<SpriteRenderer>(true).Length == PlayerEditPreviewPartCount;
        }

        private static void RemoveLegacyRuntimeWorldMarkers(Scene scene)
        {
            foreach (var marker in scene.GetRootGameObjects()
                         .Where(root => root.name == RuntimeWorldMarkerName ||
                             root.name == LegacyRuntimeWorldMarkerName)
                         .ToArray())
            {
                UnityEngine.Object.DestroyImmediate(marker);
            }
        }

        private static void EnsurePlayerEditPreview(PrototypeSpawnAuthoring playerSpawn, Sprite previewSprite)
        {
            var previewRoot = playerSpawn.transform.Find(PlayerEditPreviewRootName);
            if (previewRoot == null)
            {
                previewRoot = new GameObject(PlayerEditPreviewRootName).transform;
                previewRoot.SetParent(playerSpawn.transform, false);
            }

            previewRoot.localPosition = Vector3.zero;
            previewRoot.localRotation = Quaternion.identity;
            previewRoot.localScale = Vector3.one;
            previewRoot.gameObject.SetActive(true);

            // Match the recognizable runtime silhouette instead of showing a tiny
            // green placeholder. These remain editor-only SpriteRenderers and are
            // disabled while the procedural Play-mode mesh is active.
            var legacyBody = previewRoot.Find("Body");
            var jacket = previewRoot.Find("Light Gray Short Jacket");
            if (jacket == null && legacyBody != null)
            {
                legacyBody.name = "Light Gray Short Jacket";
            }
            else if (jacket != null && legacyBody != null)
            {
                UnityEngine.Object.DestroyImmediate(legacyBody.gameObject);
            }

            EnsurePlayerPreviewPart(previewRoot, "Black Utility Legs", previewSprite,
                new Vector2(0f, 0.4f), new Vector2(0.6f, 0.78f), 0f,
                new Color(0.035f, 0.055f, 0.1f, 1f), 120);
            EnsurePlayerPreviewPart(previewRoot, "Light Gray Short Jacket", previewSprite,
                new Vector2(0f, 1.08f), new Vector2(0.76f, 0.76f), 0f,
                new Color(0.88f, 0.92f, 0.96f, 1f), 122);
            EnsurePlayerPreviewPart(previewRoot, "Head", previewSprite,
                new Vector2(0f, 1.68f), new Vector2(0.52f, 0.52f), 0f,
                new Color(0.84f, 0.66f, 0.53f, 1f), 123);
            EnsurePlayerPreviewPart(previewRoot, "High Black Ponytail", previewSprite,
                new Vector2(-0.27f, 1.86f), new Vector2(0.63f, 0.38f), 0f,
                new Color(0.02f, 0.035f, 0.06f, 1f), 124);
            EnsurePlayerPreviewPart(previewRoot, "Blue Core Belt", previewSprite,
                new Vector2(0f, 0.88f), new Vector2(0.28f, 0.28f), 0f,
                new Color(0.24f, 0.77f, 1f, 1f), 125);
            EnsurePlayerPreviewPart(previewRoot, "Left Wrist Device", previewSprite,
                new Vector2(-0.44f, 1.09f), new Vector2(0.14f, 0.14f), 0f,
                new Color(0.25f, 1f, 0.88f, 1f), 125);
            EnsurePlayerPreviewPart(previewRoot, "Magnetic Spear", previewSprite,
                new Vector2(0.62f, 1.05f), new Vector2(0.14f, 1.65f), -18f,
                new Color(0.65f, 0.9f, 1f, 1f), 121);
            EditorUtility.SetDirty(previewRoot.gameObject);
        }

        private static void EnsurePlayerPreviewPart(
            Transform previewRoot,
            string name,
            Sprite sprite,
            Vector2 localPosition,
            Vector2 size,
            float rotation,
            Color color,
            int sortingOrder)
        {
            var part = previewRoot.Find(name);
            if (part == null)
            {
                part = new GameObject(name).transform;
                part.SetParent(previewRoot, false);
            }

            part.localPosition = new Vector3(localPosition.x, localPosition.y, 0f);
            part.localRotation = Quaternion.Euler(0f, 0f, rotation);
            part.localScale = Vector3.one;
            part.gameObject.SetActive(true);
            var renderer = part.GetComponent<SpriteRenderer>();
            if (renderer == null)
            {
                renderer = part.gameObject.AddComponent<SpriteRenderer>();
            }

            renderer.sprite = sprite;
            renderer.drawMode = SpriteDrawMode.Sliced;
            renderer.size = size;
            renderer.sortingOrder = sortingOrder;
            renderer.color = color;
            renderer.enabled = true;
            renderer.forceRenderingOff = false;
            EditorUtility.SetDirty(part.gameObject);
            EditorUtility.SetDirty(renderer);
        }

        private static void EnsureAuthoringPreviewRenderers(PrototypeWorldAuthoring authoring)
        {
            var previewSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd") ??
                AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Background.psd");

            foreach (var piece in authoring.Pieces)
            {
                if (piece == null)
                {
                    continue;
                }

                var obsoletePreview = piece.GetComponent<SpriteRenderer>();
                if (IsLegacyBuiltInPreview(obsoletePreview))
                {
                    UnityEngine.Object.DestroyImmediate(obsoletePreview);
                }
            }

            foreach (var spawn in authoring.Spawns)
            {
                if (spawn == null)
                {
                    continue;
                }

                var obsoletePreview = spawn.GetComponent<SpriteRenderer>();
                if (IsLegacyBuiltInPreview(obsoletePreview))
                {
                    UnityEngine.Object.DestroyImmediate(obsoletePreview);
                }

                if (spawn.Kind == PrototypeSpawnKind.Player)
                {
                    // Keep the dedicated seven-part Scene character. It is not a
                    // map placeholder and prevents the editable Player from
                    // disappearing when Scene gizmos are hidden.
                    if (previewSprite != null)
                    {
                        EnsurePlayerEditPreview(spawn, previewSprite);
                    }
                    else
                    {
                        Debug.LogWarning(
                            "[MAGNETIC SPEAR AUTHORING] Unity's built-in Player preview sprite was unavailable.");
                    }
                }
            }

            EditorUtility.SetDirty(authoring);
        }

        private static bool IsLegacyBuiltInPreview(SpriteRenderer renderer)
        {
            if (renderer == null || renderer.sprite == null)
            {
                return false;
            }

            var path = AssetDatabase.GetAssetPath(renderer.sprite).Replace('\\', '/');
            return string.Equals(path, "Resources/unity_builtin_extra", StringComparison.OrdinalIgnoreCase) &&
                   (renderer.sprite.name.IndexOf("UISprite", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    renderer.sprite.name.IndexOf("Background", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static Color PreviewColor(PrototypeLevelPieceAuthoring piece)
        {
            return piece.Kind switch
            {
                PrototypeLevelPieceKind.Ground =>
                    new Color(0.32f, 0.42f, 0.48f, 0.72f),
                PrototypeLevelPieceKind.MagneticAnchor =>
                    new Color(0.12f, 0.76f, 0.94f, 0.78f),
                PrototypeLevelPieceKind.Hazard =>
                    new Color(1f, 0.16f, 0.12f, 0.24f),
                PrototypeLevelPieceKind.SupportBeam =>
                    new Color(0.22f, 0.28f, 0.32f, 0.62f),
                PrototypeLevelPieceKind.DecorationCable =>
                    new Color(0.38f, 0.58f, 0.65f, 0.68f),
                PrototypeLevelPieceKind.MovingPlatform =>
                    new Color(0.22f, 0.92f, 1f, 0.82f),
                PrototypeLevelPieceKind.LockedDoor =>
                    new Color(0.92f, 0.42f, 0.18f, 0.74f),
                PrototypeLevelPieceKind.DoorSwitch =>
                    new Color(1f, 0.75f, 0.16f, 0.88f),
                _ => new Color(piece.Color.r, piece.Color.g, piece.Color.b, 0.62f)
            };
        }

        private static Color PreviewColor(PrototypeSpawnKind kind)
        {
            return kind switch
            {
                PrototypeSpawnKind.Player => new Color(0.25f, 1f, 0.55f, 0.72f),
                PrototypeSpawnKind.Enemy => new Color(1f, 0.28f, 0.25f, 0.58f),
                PrototypeSpawnKind.Boss => new Color(0.95f, 0.15f, 0.7f, 0.68f),
                PrototypeSpawnKind.RecordCore => new Color(0.35f, 1f, 0.7f, 0.66f),
                PrototypeSpawnKind.Checkpoint => new Color(1f, 0.78f, 0.25f, 0.32f),
                PrototypeSpawnKind.Tutorial => new Color(0.43f, 0.78f, 1f, 0.20f),
                PrototypeSpawnKind.CameraStart => new Color(0.8f, 0.8f, 1f, 0.12f),
                _ => new Color(1f, 1f, 1f, 0.35f)
            };
        }

        private static Tilemap EnsureRoadAuthoringSurface(Scene scene)
        {
            var sceneAuthoring = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<PrototypeWorldAuthoring>(true))
                .FirstOrDefault(item => item.gameObject.scene == scene);
            var configuredStage = GetConfiguredStage(sceneAuthoring);
            var configuredCellSize = configuredStage != null ? configuredStage.CellSize : RoadCellSize;
            var gridObject = scene.GetRootGameObjects()
                .FirstOrDefault(root => root.name == RoadAuthoringGridName);
            if (gridObject == null)
            {
                gridObject = new GameObject(RoadAuthoringGridName);
                SceneManager.MoveGameObjectToScene(gridObject, scene);
            }

            gridObject.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            gridObject.transform.localScale = Vector3.one;
            var grid = gridObject.GetComponent<Grid>();
            if (grid == null)
            {
                grid = gridObject.AddComponent<Grid>();
            }

            grid.cellSize = new Vector3(configuredCellSize, configuredCellSize, 1f);
            grid.cellGap = Vector3.zero;
            grid.cellLayout = GridLayout.CellLayout.Rectangle;
            grid.cellSwizzle = GridLayout.CellSwizzle.XYZ;

            var surfaceSet = gridObject.GetComponent<PrototypeTilemapSurfaceSet>();
            if (surfaceSet == null)
            {
                surfaceSet = gridObject.AddComponent<PrototypeTilemapSurfaceSet>();
                surfaceSet.Configure(
                    PrototypeGameDatabase.DefaultStageId,
                    "ROAD_NORMAL",
                    configuredCellSize,
                    false,
                    string.Empty,
                    string.Empty,
                    0,
                    0);
            }

            var visual = EnsureTilemapChild(gridObject.transform, RoadVisualTilemapName, true, false,
                false, false, false);
            EnsureTilemapChild(gridObject.transform, RoadCollisionNormalName, false, false,
                true, false, false);
            EnsureTilemapChild(gridObject.transform, RoadCollisionMagneticName, false, false,
                true, true, false);
            EnsureTilemapChild(gridObject.transform, WallCollisionNormalName, false, false,
                false, false, false);
            EnsureTilemapChild(gridObject.transform, WallCollisionMagneticName, false, false,
                false, true, false);
            EnsureTilemapChild(gridObject.transform, MagneticTriggerTilemapName, false, true,
                false, true, false);
            EnsureTilemapChild(gridObject.transform, HazardTriggerTilemapName, false, true,
                false, false, true);
            EditorUtility.SetDirty(gridObject);
            EditorUtility.SetDirty(surfaceSet);
            return visual;
        }

        private static Tilemap EnsureTilemapChild(
            Transform parent,
            string name,
            bool visual,
            bool trigger,
            bool grounded,
            bool magnetic,
            bool hazard)
        {
            var child = parent.Find(name);
            GameObject tilemapObject;
            if (child == null)
            {
                tilemapObject = new GameObject(name, typeof(Tilemap), typeof(TilemapRenderer));
                tilemapObject.transform.SetParent(parent, false);
            }
            else
            {
                tilemapObject = child.gameObject;
            }

            tilemapObject.transform.localPosition = Vector3.zero;
            tilemapObject.transform.localRotation = Quaternion.identity;
            tilemapObject.transform.localScale = Vector3.one;
            tilemapObject.SetActive(false);

            var tilemap = EnsureSingleComponent<Tilemap>(tilemapObject);
            tilemap.tileAnchor = new Vector3(0.5f, 0.5f, 0f);
            tilemap.orientation = Tilemap.Orientation.XY;
            tilemap.color = Color.white;
            var renderer = EnsureSingleComponent<TilemapRenderer>(tilemapObject);
            renderer.mode = TilemapRenderer.Mode.Chunk;
            renderer.sortingOrder = visual ? RoadVisualSortingOrder : -200;
            renderer.enabled = visual;

            if (visual)
            {
                foreach (var collider in tilemapObject.GetComponents<Collider2D>())
                {
                    UnityEngine.Object.DestroyImmediate(collider);
                }

                var body = tilemapObject.GetComponent<Rigidbody2D>();
                if (body != null)
                {
                    UnityEngine.Object.DestroyImmediate(body);
                }

                RemoveComponent<GroundSurface2D>(tilemapObject);
                RemoveComponent<MagneticSurface2D>(tilemapObject);
                RemoveComponent<PrototypeHazard>(tilemapObject);
                tilemapObject.SetActive(true);
                return tilemap;
            }

            foreach (var unexpectedCollider in tilemapObject.GetComponents<Collider2D>()
                         .Where(item => item is not TilemapCollider2D && item is not CompositeCollider2D)
                         .ToArray())
            {
                UnityEngine.Object.DestroyImmediate(unexpectedCollider);
            }

            // CompositeCollider2D evaluates its Rigidbody dependency immediately
            // in Unity 6, so create/configure the body first.
            var rigidbody = EnsureSingleComponent<Rigidbody2D>(tilemapObject);
            rigidbody.bodyType = RigidbodyType2D.Static;
            rigidbody.simulated = true;
            var tilemapCollider = EnsureSingleComponent<TilemapCollider2D>(tilemapObject);
            var composite = EnsureSingleComponent<CompositeCollider2D>(tilemapObject);
            tilemapCollider.compositeOperation = Collider2D.CompositeOperation.Merge;
            tilemapCollider.isTrigger = trigger;
            composite.isTrigger = trigger;
            composite.geometryType = CompositeCollider2D.GeometryType.Polygons;
            composite.generationType = CompositeCollider2D.GenerationType.Synchronous;

            EnsureOptionalComponent<GroundSurface2D>(tilemapObject, grounded);
            EnsureOptionalComponent<MagneticSurface2D>(tilemapObject, magnetic);
            EnsureOptionalComponent<PrototypeHazard>(tilemapObject, hazard);
            tilemapObject.SetActive(true);
            EditorUtility.SetDirty(tilemapObject);
            EditorUtility.SetDirty(tilemap);
            EditorUtility.SetDirty(renderer);
            EditorUtility.SetDirty(tilemapCollider);
            EditorUtility.SetDirty(composite);
            EditorUtility.SetDirty(rigidbody);
            return tilemap;
        }

        private static T EnsureSingleComponent<T>(GameObject target) where T : Component
        {
            var components = target.GetComponents<T>();
            var component = components.Length > 0 ? components[0] : target.AddComponent<T>();
            for (var index = 1; index < components.Length; index++)
            {
                UnityEngine.Object.DestroyImmediate(components[index]);
            }

            return component;
        }

        private static void EnsureOptionalComponent<T>(GameObject target, bool required) where T : Component
        {
            var component = target.GetComponent<T>();
            if (required && component == null)
            {
                target.AddComponent<T>();
            }
            else if (!required && component != null)
            {
                UnityEngine.Object.DestroyImmediate(component);
            }
        }

        private static void RemoveComponent<T>(GameObject target) where T : Component
        {
            var component = target.GetComponent<T>();
            if (component != null)
            {
                UnityEngine.Object.DestroyImmediate(component);
            }
        }

        private static void RemoveAccidentalEmptyDefaultTilemapSurface(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects().Where(root => root.name == "Grid").ToArray())
            {
                var grid = root.GetComponent<Grid>();
                if (grid == null || root.transform.childCount != 1)
                {
                    continue;
                }

                var child = root.transform.GetChild(0);
                var tilemap = child.name == "Tilemap" ? child.GetComponent<Tilemap>() : null;
                var renderer = child.GetComponent<TilemapRenderer>();
                var rootContainsOnlyDefaultComponents = root.GetComponents<Component>()
                    .All(component => component is Transform or Grid);
                var childContainsOnlyDefaultComponents = child.GetComponents<Component>()
                    .All(component => component is Transform or Tilemap or TilemapRenderer);
                if (tilemap == null || renderer == null || tilemap.GetUsedTilesCount() != 0 ||
                    !rootContainsOnlyDefaultComponents || !childContainsOnlyDefaultComponents)
                {
                    continue;
                }

                UnityEngine.Object.DestroyImmediate(root);
                Debug.Log(
                    "[MAGNETIC SPEAR TILES] Removed the accidental empty default Grid/Tilemap scaffold; " +
                    $"the preserved authoring surface is {RoadAuthoringGridName}/{RoadVisualTilemapName}.");
            }
        }

        private static Tilemap FindRoadVisualTilemap(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return null;
            }

            var gridObjects = scene.GetRootGameObjects()
                .Where(root => root.name == RoadAuthoringGridName)
                .ToArray();
            if (gridObjects.Length != 1)
            {
                return null;
            }

            var tilemapTransform = gridObjects[0].transform.Find(RoadVisualTilemapName);
            return tilemapTransform != null ? tilemapTransform.GetComponent<Tilemap>() : null;
        }

        private static void ValidateRoadAuthoringSurface()
        {
            var scene = SceneManager.GetSceneByPath(ScenePath);
            var closeWhenFinished = false;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
                closeWhenFinished = true;
            }

            try
            {
                var missingScriptObjects = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Where(item => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(item.gameObject) > 0)
                    .Select(item => item.gameObject.name)
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray();
                if (missingScriptObjects.Length > 0)
                {
                    throw new InvalidOperationException(
                        "Prototype scene contains missing MonoBehaviour scripts:\n" +
                        string.Join("\n", missingScriptObjects));
                }

                var authoringRoots = scene.GetRootGameObjects()
                    .Select(root => root.GetComponent<PrototypeWorldAuthoring>())
                    .Where(authoring => authoring != null)
                    .ToArray();
                if (authoringRoots.Length != 1 || !authoringRoots[0].gameObject.activeSelf)
                {
                    throw new InvalidOperationException(
                        $"Prototype scene must contain one active {nameof(PrototypeWorldAuthoring)} root; " +
                        $"found {authoringRoots.Length}.");
                }

                var authoring = authoringRoots[0];
                authoring.RefreshChildren();
                var gameDatabase = AssetDatabase.LoadAssetAtPath<PrototypeGameDatabase>(
                    PrototypeGameDbPipeline.DatabaseAssetPath);
                var activeGround = authoring.Pieces.Count(piece => piece != null &&
                    piece.gameObject.activeInHierarchy && piece.Kind == PrototypeLevelPieceKind.Ground);
                var activeAnchors = authoring.Pieces.Count(piece => piece != null &&
                    piece.gameObject.activeInHierarchy && piece.Kind == PrototypeLevelPieceKind.MagneticAnchor);
                var activeHazards = authoring.Pieces.Count(piece => piece != null &&
                    piece.gameObject.activeInHierarchy && piece.Kind == PrototypeLevelPieceKind.Hazard);
                if (authoring.Zones.Length != 3 || activeGround != 13 || activeAnchors != 12 ||
                    activeHazards != 6 ||
                    authoring.FindZone(PrototypeBackgroundTheme.UndergroundMarket) == null ||
                    authoring.FindZone(PrototypeBackgroundTheme.IndustrialPort) == null ||
                    authoring.FindZone(PrototypeBackgroundTheme.BusanHarbor) == null)
                {
                    throw new InvalidOperationException(
                        "Editable Scene layout is incomplete. Expected 3 parallax zones and the preserved static " +
                        "layout (13 ground, 12 anchors, 6 hazards). Excel owns spawn and dynamic-object counts.");
                }

                var databaseSpawns = gameDatabase?.Spawns.Where(item => item != null &&
                    string.Equals(item.StageId, authoring.StageId,
                        StringComparison.OrdinalIgnoreCase)).ToArray();
                if (gameDatabase != null && gameDatabase.SchemaVersion >= 2 &&
                    databaseSpawns is { Length: > 0 })
                {
                    ValidateDatabaseDrivenSceneRecords(authoring, gameDatabase, databaseSpawns);
                }
                else if (authoring.Pieces.Length != 39 || authoring.Spawns.Length != 23 ||
                         authoring.Spawns.Count(spawn => spawn.Kind == PrototypeSpawnKind.Enemy) != 5 ||
                         authoring.Spawns.Count(spawn => spawn.Kind == PrototypeSpawnKind.Checkpoint) != 5 ||
                         authoring.Spawns.Count(spawn => spawn.Kind == PrototypeSpawnKind.Tutorial) != 9)
                {
                    throw new InvalidOperationException(
                        "Legacy Scene authoring is incomplete. Import the Excel game DB to make spawn and " +
                        "dynamic-object counts database-driven.");
                }

                var scenePlayerSpawn = authoring.FindSpawn(PrototypeSpawnKind.Player);
                var scenePlayerCollider = scenePlayerSpawn != null
                    ? scenePlayerSpawn.GetComponent<CapsuleCollider2D>()
                    : null;
                var unexpectedAuthoringColliders = authoring.GetComponentsInChildren<Collider2D>(true)
                    .Where(collider => collider != scenePlayerCollider)
                    .ToArray();
                if (scenePlayerCollider == null || unexpectedAuthoringColliders.Length != 0)
                {
                    throw new InvalidOperationException(
                        "Only the reusable Scene Player may have a Collider2D under Scene authoring; " +
                        $"unexpected colliders={unexpectedAuthoringColliders.Length}.");
                }

                var legacyMarkers = scene.GetRootGameObjects()
                    .Where(root => root.name == RuntimeWorldMarkerName || root.name == LegacyRuntimeWorldMarkerName)
                    .ToArray();
                if (legacyMarkers.Length != 0)
                {
                    throw new InvalidOperationException(
                        "Legacy runtime-only scene markers must be removed after migrating to Scene authoring.");
                }

                var matchingGridObjects = scene.GetRootGameObjects()
                    .Where(root => root.name == RoadAuthoringGridName)
                    .ToArray();
                if (matchingGridObjects.Length != 1)
                {
                    throw new InvalidOperationException(
                        $"Prototype scene must contain exactly one root named {RoadAuthoringGridName}; " +
                        $"found {matchingGridObjects.Length}.");
                }

                var gridObject = matchingGridObjects[0];
                var grid = gridObject.GetComponent<Grid>();
                var configuredStage = GetConfiguredStage(authoring);
                var expectedCellSize = configuredStage != null ? configuredStage.CellSize : RoadCellSize;
                var surfaceSet = gridObject.GetComponent<PrototypeTilemapSurfaceSet>();
                var tilemapTransform = gridObject.transform.Find(RoadVisualTilemapName);
                var tilemap = tilemapTransform != null ? tilemapTransform.GetComponent<Tilemap>() : null;
                var renderer = tilemapTransform != null ? tilemapTransform.GetComponent<TilemapRenderer>() : null;
                var expectedTilemapNames = new[]
                {
                    RoadVisualTilemapName,
                    RoadCollisionNormalName,
                    RoadCollisionMagneticName,
                    WallCollisionNormalName,
                    WallCollisionMagneticName,
                    MagneticTriggerTilemapName,
                    HazardTriggerTilemapName
                };
                var directTilemaps = gridObject.GetComponentsInChildren<Tilemap>(true)
                    .Where(item => item.transform.parent == gridObject.transform)
                    .ToArray();
                var directNamesAreExact = directTilemaps.Length == expectedTilemapNames.Length &&
                                          expectedTilemapNames.All(expectedName =>
                                              directTilemaps.Count(item => item.name == expectedName) == 1);
                if (!gridObject.activeSelf || grid == null ||
                    grid.cellSize != new Vector3(expectedCellSize, expectedCellSize, 1f) ||
                    grid.cellGap != Vector3.zero ||
                    grid.cellLayout != GridLayout.CellLayout.Rectangle ||
                    grid.cellSwizzle != GridLayout.CellSwizzle.XYZ ||
                    tilemap == null || renderer == null || !renderer.enabled ||
                    renderer.mode != TilemapRenderer.Mode.Chunk ||
                    renderer.sortingOrder != RoadVisualSortingOrder ||
                    surfaceSet == null ||
                    !directNamesAreExact)
                {
                    throw new InvalidOperationException(
                        $"Road authoring surface is incomplete, duplicated, or misconfigured: " +
                        $"{RoadAuthoringGridName}/{RoadVisualTilemapName}; " +
                        $"rootActive={gridObject.activeSelf}, grid={(grid != null)}, " +
                        $"cellSize={(grid != null ? grid.cellSize.ToString() : "missing")}, " +
                        $"cellGap={(grid != null ? grid.cellGap.ToString() : "missing")}, " +
                        $"layout={(grid != null ? grid.cellLayout.ToString() : "missing")}, " +
                        $"swizzle={(grid != null ? grid.cellSwizzle.ToString() : "missing")}, " +
                        $"visual={(tilemap != null)}, renderer={(renderer != null)}, " +
                        $"rendererEnabled={(renderer != null && renderer.enabled)}, " +
                        $"rendererMode={(renderer != null ? renderer.mode.ToString() : "missing")}, " +
                        $"sortingOrder={(renderer != null ? renderer.sortingOrder : int.MinValue)}, " +
                        $"surfaceSet={(surfaceSet != null)}, directTilemaps={directTilemaps.Length}, " +
                        $"namedLayout={directNamesAreExact}");
                }

                if (tilemapTransform.GetComponents<Collider2D>().Length != 0 ||
                    tilemapTransform.GetComponent<Rigidbody2D>() != null)
                {
                    throw new InvalidOperationException(
                        "RoadVisualTilemap must remain visual-only; generated Tilemaps own gameplay collision.");
                }

                ValidateDerivedTilemap(gridObject.transform, RoadCollisionNormalName, false, true, false, false);
                ValidateDerivedTilemap(gridObject.transform, RoadCollisionMagneticName, false, true, true, false);
                ValidateDerivedTilemap(gridObject.transform, WallCollisionNormalName, false, false, false, false);
                ValidateDerivedTilemap(gridObject.transform, WallCollisionMagneticName, false, false, true, false);
                ValidateDerivedTilemap(gridObject.transform, MagneticTriggerTilemapName, true, false, true, false);
                ValidateDerivedTilemap(gridObject.transform, HazardTriggerTilemapName, true, false, false, true);

                var databaseOwnsStageTiles = gameDatabase != null && gameDatabase.SchemaVersion >= 2 &&
                                             gameDatabase.TilePlacements.Any(item => item != null && item.Enabled &&
                                                 string.Equals(item.StageId, authoring.StageId,
                                                     StringComparison.OrdinalIgnoreCase));
                if (databaseOwnsStageTiles && !surfaceSet.RuntimeAuthoritative)
                {
                    throw new InvalidOperationException(
                        "Excel Tilemap authority is stale. Import the workbook again before Play/Build. " +
                        $"databaseRevision={gameDatabase.Revision}, surfaceRevision={surfaceSet.Revision}, " +
                        $"sourceHash={surfaceSet.SourceHash}, bakedHash={surfaceSet.BakedHash}.");
                }

                if (surfaceSet.RuntimeAuthoritative &&
                    (tilemap.GetUsedTilesCount() == 0 || surfaceSet.BakedCellCount == 0))
                {
                    throw new InvalidOperationException(
                        "An authoritative Excel Tilemap bake must contain visual and baked gameplay cells.");
                }
            }
            finally
            {
                if (closeWhenFinished)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        private static void ValidateDerivedTilemap(
            Transform gridRoot,
            string name,
            bool trigger,
            bool grounded,
            bool magnetic,
            bool hazard)
        {
            var child = gridRoot.Find(name);
            var tilemap = child != null ? child.GetComponent<Tilemap>() : null;
            var renderer = child != null ? child.GetComponent<TilemapRenderer>() : null;
            var tilemapCollider = child != null ? child.GetComponent<TilemapCollider2D>() : null;
            var composite = child != null ? child.GetComponent<CompositeCollider2D>() : null;
            var body = child != null ? child.GetComponent<Rigidbody2D>() : null;
            var valid = child != null && tilemap != null && renderer != null && !renderer.enabled &&
                        tilemapCollider != null && composite != null && body != null &&
                        body.bodyType == RigidbodyType2D.Static &&
                        tilemapCollider.compositeOperation == Collider2D.CompositeOperation.Merge &&
                        tilemapCollider.isTrigger == trigger && composite.isTrigger == trigger &&
                        (child.GetComponent<GroundSurface2D>() != null) == grounded &&
                        (child.GetComponent<MagneticSurface2D>() != null) == magnetic &&
                        (child.GetComponent<PrototypeHazard>() != null) == hazard;
            if (!valid)
            {
                throw new InvalidOperationException($"Generated Tilemap is missing or invalid: {name}.");
            }
        }

        private static void ValidateDatabaseDrivenSceneRecords(
            PrototypeWorldAuthoring authoring,
            PrototypeGameDatabase database,
            IReadOnlyList<PrototypeSpawnDefinition> expectedSpawns)
        {
            var actualSpawns = authoring.Spawns.Where(item => item != null).ToArray();
            if (actualSpawns.Length != expectedSpawns.Count)
            {
                throw new InvalidOperationException(
                    $"Scene StageSpawns count does not match Excel: scene={actualSpawns.Length}, " +
                    $"database={expectedSpawns.Count}.");
            }

            var duplicateSpawnId = actualSpawns
                .Where(item => !string.IsNullOrWhiteSpace(item.SpawnId))
                .GroupBy(item => item.SpawnId, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicateSpawnId != null)
            {
                throw new InvalidOperationException(
                    $"Scene contains duplicate spawn_id '{duplicateSpawnId.Key}'.");
            }

            foreach (var expected in expectedSpawns)
            {
                var matches = actualSpawns.Where(item => string.Equals(
                    item.SpawnId, expected.SpawnId, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length != 1)
                {
                    throw new InvalidOperationException(
                        $"Excel spawn '{expected.StableKey}' must map to exactly one Scene marker; " +
                        $"found {matches.Length}.");
                }

                var actual = matches[0];
                if (actual.Kind != expected.Kind || actual.gameObject.activeSelf != expected.Enabled ||
                    !string.Equals(actual.gameObject.name, expected.DisplayName, StringComparison.Ordinal) ||
                    Vector2.Distance(actual.Position, expected.Position) > 0.001f ||
                    Vector2.Distance(actual.AreaSize, expected.AreaSize) > 0.001f ||
                    actual.EnemyType != expected.EnemyType ||
                    !string.Equals(actual.Text, expected.Text, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Scene spawn '{expected.SpawnId}' is not synchronized with its Excel row.");
                }
            }

            var enabledPlayer = actualSpawns.Where(item => item.gameObject.activeInHierarchy &&
                item.Kind == PrototypeSpawnKind.Player).ToArray();
            var enabledCamera = actualSpawns.Where(item => item.gameObject.activeInHierarchy &&
                item.Kind == PrototypeSpawnKind.CameraStart).ToArray();
            if (enabledPlayer.Length != 1 || enabledPlayer[0].GetComponent<MagneticSpearPlayer>() == null ||
                enabledCamera.Length != 1 || enabledCamera[0].GetComponent<Camera>() == null)
            {
                throw new InvalidOperationException(
                    "Excel StageSpawns must resolve to one enabled reusable Scene Player and Camera.");
            }

            var dynamicKinds = new HashSet<PrototypeLevelPieceKind>
            {
                PrototypeLevelPieceKind.MovingPlatform,
                PrototypeLevelPieceKind.LockedDoor,
                PrototypeLevelPieceKind.DoorSwitch
            };
            var expectedObjects = database.StageObjects.Where(item => item != null &&
                string.Equals(item.StageId, authoring.StageId,
                    StringComparison.OrdinalIgnoreCase)).ToArray();
            var actualObjects = authoring.Pieces.Where(item => item != null &&
                dynamicKinds.Contains(item.Kind)).ToArray();
            if (actualObjects.Length != expectedObjects.Length)
            {
                throw new InvalidOperationException(
                    $"Scene StageObjects count does not match Excel: scene={actualObjects.Length}, " +
                    $"database={expectedObjects.Length}.");
            }

            var duplicateObjectId = actualObjects
                .Where(item => !string.IsNullOrWhiteSpace(item.ObjectId))
                .GroupBy(item => item.ObjectId, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicateObjectId != null)
            {
                throw new InvalidOperationException(
                    $"Scene contains duplicate object_id '{duplicateObjectId.Key}'.");
            }

            foreach (var expected in expectedObjects)
            {
                var matches = actualObjects.Where(item => string.Equals(
                    item.ObjectId, expected.ObjectId, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length != 1)
                {
                    throw new InvalidOperationException(
                        $"Excel object '{expected.StableKey}' must map to exactly one Scene object; " +
                        $"found {matches.Length}.");
                }

                var actual = matches[0];
                var linkMatches = expected.Kind != PrototypeLevelPieceKind.DoorSwitch ||
                                  (actual.LinkedPiece != null && string.Equals(
                                      actual.LinkedPiece.ObjectId, expected.LinkedObjectId,
                                      StringComparison.OrdinalIgnoreCase));
                var targetMatches = expected.Kind != PrototypeLevelPieceKind.MovingPlatform ||
                                    (actual.Target != null && Vector2.Distance(
                                        actual.Target.position, expected.TargetPosition) <= 0.001f);
                if (actual.Kind != expected.Kind || actual.gameObject.activeSelf != expected.Enabled ||
                    !string.Equals(actual.gameObject.name, expected.DisplayName, StringComparison.Ordinal) ||
                    Vector2.Distance(actual.WorldPosition, expected.Position) > 0.001f ||
                    Vector2.Distance(actual.WorldSize, expected.Size) > 0.001f ||
                    Mathf.Abs(Mathf.DeltaAngle(actual.WorldRotation.eulerAngles.z, expected.Rotation)) > 0.001f ||
                    Mathf.Abs(actual.MoveSpeed - expected.MoveSpeed) > 0.001f ||
                    actual.PassThroughPlayer != expected.PassThroughPlayer || !linkMatches || !targetMatches)
                {
                    throw new InvalidOperationException(
                        $"Scene object '{expected.ObjectId}' is not synchronized with its Excel row.");
                }
            }
        }

        private static Sprite LoadBackgroundSprite(string relativePath)
        {
            var path = $"{ImportedParallaxRoot}/{relativePath}";
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
            {
                throw new InvalidOperationException($"Imported background sprite is missing: {path}");
            }

            return sprite;
        }

        private static void EnsureFolder(string parent, string child)
        {
            var combined = $"{parent}/{child}";
            if (!AssetDatabase.IsValidFolder(combined))
            {
                AssetDatabase.CreateFolder(parent, child);
            }
        }
    }
}
