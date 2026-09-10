using System;
using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    [CreateAssetMenu(fileName = "PrototypeBackgroundCatalog", menuName = "Magnetic Spear/Background Catalog")]
    public sealed class PrototypeBackgroundCatalog : ScriptableObject
    {
        public Sprite undergroundMarketFar;
        public Sprite undergroundMarketMid;
        public Sprite undergroundMarketNear;

        [Header("Optional weather variant (not used by the default route)")]
        public Sprite seoulRainFar;
        public Sprite seoulRainMid;
        public Sprite seoulRainNear;

        [Header("Industrial port route")]
        public Sprite powerFacilityFar;
        public Sprite powerFacilityMid;
        public Sprite powerFacilityNear;

        [Header("Busan harbor route")]
        public Sprite busanHarborFar;
        public Sprite busanHarborMid;
        public Sprite busanHarborNear;

        public bool IsComplete =>
            undergroundMarketFar != null && undergroundMarketMid != null && undergroundMarketNear != null &&
            powerFacilityFar != null && powerFacilityMid != null && powerFacilityNear != null &&
            busanHarborFar != null && busanHarborMid != null && busanHarborNear != null;

        public bool HasOptionalSeoulRain =>
            seoulRainFar != null && seoulRainMid != null && seoulRainNear != null;
    }

    public static class PrototypeStageBackgroundState
    {
        public static PrototypeBackgroundTheme CurrentTheme { get; private set; } =
            PrototypeBackgroundTheme.UndergroundMarket;
        public static bool CurrentStageCleared { get; private set; }

        public static event Action<PrototypeBackgroundTheme> StageBegan;
        public static event Action<PrototypeBackgroundTheme> StageCleared;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            CurrentTheme = PrototypeBackgroundTheme.UndergroundMarket;
            CurrentStageCleared = false;
            StageBegan = null;
            StageCleared = null;
        }

        internal static void BeginAuthoredStage(PrototypeBackgroundTheme theme)
        {
            CurrentTheme = NormalizePlayableTheme(theme);
            CurrentStageCleared = false;
            StageBegan?.Invoke(CurrentTheme);
        }

        public static void MarkCurrentStageCleared()
        {
            if (CurrentStageCleared)
            {
                return;
            }

            CurrentStageCleared = true;
            StageCleared?.Invoke(CurrentTheme);
        }

        public static bool TryBeginNextStage(PrototypeBackgroundTheme nextTheme)
        {
            if (!CurrentStageCleared)
            {
                Debug.LogWarning(
                    "[MAGNETIC SPEAR STAGE] Background change rejected: clear the current stage before starting the next one.");
                return false;
            }

            BeginAuthoredStage(nextTheme);
            return true;
        }

        private static PrototypeBackgroundTheme NormalizePlayableTheme(PrototypeBackgroundTheme theme)
        {
            var playableTheme = theme switch
            {
                PrototypeBackgroundTheme.IndustrialPort => PrototypeBackgroundTheme.IndustrialPort,
                PrototypeBackgroundTheme.BusanHarbor => PrototypeBackgroundTheme.BusanHarbor,
                _ => PrototypeBackgroundTheme.UndergroundMarket
            };
            return PrototypeStageBackgroundResolver.ResolveEnabledTheme(playableTheme);
        }
    }

    /// <summary>
    /// Resolves the one background record that owns both the stage theme and the
    /// parallax settings. The imported game database is authoritative when it has
    /// a record for the current stage; the Scene authoring theme remains the safe
    /// fallback while a workbook has not been imported yet.
    /// </summary>
    public static class PrototypeStageBackgroundResolver
    {
        private static readonly HashSet<PrototypeBackgroundTheme> DisabledThemeWarnings = new();

        public static PrototypeStageBackgroundDefinition Resolve(PrototypeWorldAuthoring authoring)
        {
            var stageId = authoring != null
                ? authoring.StageId
                : PrototypeGameDatabase.DefaultStageId;
            var database = Resources.Load<PrototypeGameDatabase>(PrototypeGameDatabase.ResourceName);
            if (database != null && database.TryGetBackground(stageId, out var configured) &&
                configured != null && IsSupportedTheme(configured.Theme))
            {
                var enabledTheme = ResolveEnabledTheme(configured.Theme);
                if (enabledTheme == configured.Theme)
                {
                    return configured;
                }

                return CopyWithTheme(configured, enabledTheme);
            }

            var authoredTheme = authoring != null && IsSupportedTheme(authoring.StageBackgroundTheme)
                ? authoring.StageBackgroundTheme
                : PrototypeBackgroundTheme.UndergroundMarket;
            authoredTheme = ResolveEnabledTheme(authoredTheme);
            var fallback = PrototypeStageBackgroundDefinition.CreateDefault(stageId);
            fallback.Configure(
                stageId,
                authoredTheme,
                fallback.AnchorOffset,
                fallback.FarScroll,
                fallback.FarAlpha,
                fallback.MidScroll,
                fallback.MidAlpha,
                fallback.NearScroll,
                fallback.NearAlpha,
                DefaultTint(authoredTheme),
                fallback.Notes);
            return fallback;
        }

        /// <summary>
        /// Keeps the fixed three-theme runtime hierarchy safe when a designer has
        /// disabled one of its catalog rows. A missing theme table retains legacy
        /// behavior so older database assets continue to load.
        /// </summary>
        internal static PrototypeBackgroundTheme ResolveEnabledTheme(PrototypeBackgroundTheme requested)
        {
            if (IsSupportedTheme(requested) && IsThemeEnabled(requested))
            {
                return requested;
            }

            var fallbackOrder = new[]
            {
                PrototypeBackgroundTheme.UndergroundMarket,
                PrototypeBackgroundTheme.IndustrialPort,
                PrototypeBackgroundTheme.BusanHarbor
            };
            foreach (var candidate in fallbackOrder)
            {
                if (IsThemeEnabled(candidate))
                {
                    WarnDisabledTheme(requested, candidate);
                    return candidate;
                }
            }

            // A fully-disabled catalog is invalid, but retaining the historical
            // default is safer than producing a missing background at runtime.
            WarnDisabledTheme(requested, PrototypeBackgroundTheme.UndergroundMarket);
            return PrototypeBackgroundTheme.UndergroundMarket;
        }

        public static bool IsSupportedTheme(PrototypeBackgroundTheme theme)
        {
            return theme is PrototypeBackgroundTheme.UndergroundMarket or
                PrototypeBackgroundTheme.IndustrialPort or
                PrototypeBackgroundTheme.BusanHarbor;
        }

        private static bool IsThemeEnabled(PrototypeBackgroundTheme theme)
        {
            var database = Resources.Load<PrototypeGameDatabase>(PrototypeGameDatabase.ResourceName);
            if (database == null || database.BackgroundThemes.Count == 0)
            {
                return true;
            }

            return database.TryGetBackgroundTheme(theme, out var definition) &&
                   definition != null && definition.Enabled;
        }

        private static PrototypeStageBackgroundDefinition CopyWithTheme(
            PrototypeStageBackgroundDefinition source,
            PrototypeBackgroundTheme theme)
        {
            var result = new PrototypeStageBackgroundDefinition();
            result.Configure(
                source.StageId,
                theme,
                source.AnchorOffset,
                source.FarScroll,
                source.FarAlpha,
                source.MidScroll,
                source.MidAlpha,
                source.NearScroll,
                source.NearAlpha,
                source.Tint,
                source.Notes);
            return result;
        }

        private static void WarnDisabledTheme(
            PrototypeBackgroundTheme requested,
            PrototypeBackgroundTheme fallback)
        {
            if (!DisabledThemeWarnings.Add(requested))
            {
                return;
            }

            Debug.LogWarning(
                $"[MAGNETIC SPEAR BACKGROUND] Theme '{requested}' is disabled or unavailable in the game DB; " +
                $"using '{fallback}' instead.");
        }

        private static Color DefaultTint(PrototypeBackgroundTheme theme)
        {
            return theme switch
            {
                PrototypeBackgroundTheme.IndustrialPort => new Color(0.98f, 0.99f, 1f, 1f),
                PrototypeBackgroundTheme.BusanHarbor => Color.white,
                _ => new Color(0.97f, 0.99f, 1f, 1f)
            };
        }
    }

    public static class PrototypeBackgroundZones
    {
        // Bounds remain Scene-view composition guides only. Theme selection is
        // deliberately stage-driven; camera position never changes the background.
        // Every theme shares the authored CameraStart as its composition origin so
        // Far/Mid/Near artwork is registered exactly at the opening frame.
        private static readonly Vector2 DefaultStageAnchor = new(-5.5f, 4f);
        private static Vector2 stageAnchor = DefaultStageAnchor;

        public static void Configure(PrototypeWorldAuthoring authoring)
        {
            stageAnchor = DefaultStageAnchor;
            var resolvedBackground = PrototypeStageBackgroundResolver.Resolve(authoring);
            PrototypeStageBackgroundState.BeginAuthoredStage(resolvedBackground.Theme);
            if (authoring == null)
            {
                return;
            }

            var cameraStart = authoring.FindSpawn(PrototypeSpawnKind.CameraStart);
            if (cameraStart != null)
            {
                stageAnchor = cameraStart.transform.position;
            }
        }

        public static Vector2 GetAnchor(PrototypeBackgroundTheme theme, Vector2 fallback)
        {
            return theme switch
            {
                PrototypeBackgroundTheme.UndergroundMarket => stageAnchor,
                PrototypeBackgroundTheme.IndustrialPort => stageAnchor,
                PrototypeBackgroundTheme.BusanHarbor => stageAnchor,
                _ => fallback
            };
        }

        public static void GetStageWeights(out float underground, out float industrial, out float busan)
        {
            underground = 0f;
            industrial = 0f;
            busan = 0f;
            switch (PrototypeStageBackgroundState.CurrentTheme)
            {
                case PrototypeBackgroundTheme.IndustrialPort:
                    industrial = 1f;
                    break;
                case PrototypeBackgroundTheme.BusanHarbor:
                    busan = 1f;
                    break;
                default:
                    underground = 1f;
                    break;
            }
        }

        // Compatibility overloads deliberately ignore position. Optional effects
        // and older diagnostics must obey the same stage gate as the main parallax.
        public static void GetWeights(Vector2 ignoredCameraPosition, out float underground, out float industrial,
            out float busan)
        {
            GetStageWeights(out underground, out industrial, out busan);
        }

        public static void GetWeights(float cameraX, out float underground, out float seoul, out float industrial)
        {
            GetStageWeights(out underground, out industrial, out var busan);
            seoul = 0f;
            industrial += busan;
        }
    }

    [DefaultExecutionOrder(500)]
    public sealed class PrototypeParallaxBackground : MonoBehaviour
    {
        public const int ThemeCount = 3;
        public const int LayersPerTheme = 3;
        public const int TilesPerLayer = 3;
        public const int ExpectedSpriteRendererCount = ThemeCount * LayersPerTheme * TilesPerLayer;
        public const float PresentationPixelsPerWorldUnit = 7.2f;
        public const float TargetLayerWidth = 1672f / (4f * PresentationPixelsPerWorldUnit);

        public const string UndergroundThemeRootName = "Theme 01 - Underground Market";
        public const string IndustrialThemeRootName = "Theme 02 - Industrial Port";
        public const string BusanThemeRootName = "Theme 03 - Busan Harbor";
        public const string FarLayerName = "Layer 01 - Far";
        public const string MidLayerName = "Layer 02 - Mid";
        public const string NearLayerName = "Layer 03 - Near";
        public const string LeftRepeatTileName = "Repeat Tile -1";
        public const string RightRepeatTileName = "Repeat Tile +1";
        public const string LegacyLeftRepeatTileName = "Repeat Tile -1 (Mirrored)";
        public const string LegacyRightRepeatTileName = "Repeat Tile +1 (Mirrored)";
        public const string ForegroundOverlayName = "Layer 04 - Restrained Foreground Overlay";

        public const float FarScrollX = 0.18f;
        public const float FarScrollY = 0.04f;
        public const float MidScrollX = 0.30f;
        public const float MidScrollY = 0.09f;
        public const float NearScrollX = 0.42f;
        public const float NearScrollY = 0.16f;

        private const string CatalogResourceName = "PrototypeBackgroundCatalog";
        // The 1672px source canvas is sampled at an exact 4:1 ratio into the 7.2
        // presentation grid. Three normally oriented copies form a continuous stage strip,
        // so every layer can keep scrolling without snapping back onto the camera.
        private const float ReferenceCameraY = 4f;

        private readonly List<ThemeRuntime> themes = new();
        private PrototypeStageBackgroundDefinition activeSettings;
        private Camera targetCamera;
        private Transform foregroundOverlay;
        private Vector3 foregroundOrigin;
        private Vector2 foregroundCameraOrigin;
        private Vector3 currentWeights;
        private Vector3 weightVelocity;
        private bool weightsInitialized;
        private bool foregroundReferenceCaptured;

        private void Start()
        {
            // The hierarchy may already have been authored and saved by the editor
            // pipeline. Rebuild only the non-serialized runtime cache here.
            themes.Clear();
            targetCamera = Camera.main;
            ApplyGameDatabaseSettings();
            var catalog = Resources.Load<PrototypeBackgroundCatalog>(CatalogResourceName);
            if (catalog == null || !catalog.IsComplete)
            {
                Debug.LogWarning(
                    "[MAGNETIC SPEAR BACKGROUND] Imported background catalog is missing or incomplete; " +
                    "keeping the serialized Scene background unchanged.");
                enabled = false;
                return;
            }

            PopulateThemeCache(catalog);

            UpdateLayers(true);
            Debug.Log(
                $"[MAGNETIC SPEAR BACKGROUND] Three-layer parallax ready. Stage background locked to " +
                $"{PrototypeStageBackgroundState.CurrentTheme}; camera position and checkpoints cannot change it.");
        }

        /// <summary>
        /// Ensures the three theme roots and their nine sprite layers exist using
        /// the same exact-name and rendering rules as the runtime bootstrap.
        /// Editor tooling can call this before saving the scene.
        /// </summary>
        public bool EnsureSceneLayerHierarchy(PrototypeBackgroundCatalog catalog)
        {
            themes.Clear();
            if (catalog == null || !catalog.IsComplete)
            {
                return false;
            }

            ApplyGameDatabaseSettings();
            PopulateThemeCache(catalog);
            return themes.Count == 3;
        }

        public PrototypeStageBackgroundDefinition ActiveSettings => activeSettings ??
            PrototypeStageBackgroundDefinition.CreateDefault(PrototypeGameDatabase.DefaultStageId);

        public void ApplyGameDatabaseSettings(PrototypeWorldAuthoring authoring = null)
        {
            authoring ??= PrototypeWorldAuthoring.FindInLoadedScene();
            activeSettings = PrototypeStageBackgroundResolver.Resolve(authoring);
        }

        private void PopulateThemeCache(PrototypeBackgroundCatalog catalog)
        {
            var settings = ActiveSettings;
            var database = Resources.Load<PrototypeGameDatabase>(PrototypeGameDatabase.ResourceName);
            themes.Add(EnsureTheme(
                UndergroundThemeRootName,
                catalog.undergroundMarketFar,
                catalog.undergroundMarketMid,
                catalog.undergroundMarketNear,
                PrototypeBackgroundZones.GetAnchor(
                    PrototypeBackgroundTheme.UndergroundMarket,
                    new Vector2(10f, ReferenceCameraY)),
                settings.AnchorOffset,
                settings.Tint,
                settings,
                GetThemeDefinition(database, PrototypeBackgroundTheme.UndergroundMarket)));
            themes.Add(EnsureTheme(
                IndustrialThemeRootName,
                catalog.powerFacilityFar,
                catalog.powerFacilityMid,
                catalog.powerFacilityNear,
                PrototypeBackgroundZones.GetAnchor(
                    PrototypeBackgroundTheme.IndustrialPort,
                    new Vector2(53f, 7f)),
                settings.AnchorOffset,
                settings.Tint,
                settings,
                GetThemeDefinition(database, PrototypeBackgroundTheme.IndustrialPort)));
            themes.Add(EnsureTheme(
                BusanThemeRootName,
                catalog.busanHarborFar,
                catalog.busanHarborMid,
                catalog.busanHarborNear,
                PrototypeBackgroundZones.GetAnchor(
                    PrototypeBackgroundTheme.BusanHarbor,
                    new Vector2(100f, ReferenceCameraY)),
                settings.AnchorOffset,
                settings.Tint,
                settings,
                GetThemeDefinition(database, PrototypeBackgroundTheme.BusanHarbor)));

            foregroundOverlay = FindDirectChild(transform, ForegroundOverlayName);
            if (foregroundOverlay != null)
            {
                foregroundOrigin = foregroundOverlay.position;
            }

            weightsInitialized = false;
            foregroundReferenceCaptured = false;
            currentWeights = Vector3.zero;
            weightVelocity = Vector3.zero;
        }

        private void LateUpdate()
        {
            if (targetCamera == null)
            {
                targetCamera = Camera.main;
                if (targetCamera == null)
                {
                    return;
                }
            }

            UpdateLayers(false);
        }

        private ThemeRuntime EnsureTheme(
            string name,
            Sprite far,
            Sprite mid,
            Sprite near,
            Vector2 zoneAnchor,
            Vector2 positionOffset,
            Color tint,
            PrototypeStageBackgroundDefinition settings,
            PrototypeBackgroundThemeDefinition themeDefinition)
        {
            var themeRoot = EnsureDirectChild(transform, name);
            themeRoot.gameObject.SetActive(true);
            themeRoot.localPosition = Vector3.zero;
            themeRoot.localRotation = Quaternion.identity;
            themeRoot.localScale = Vector3.one;
            var targetWidth = themeDefinition != null
                ? themeDefinition.TargetWidth
                : TargetLayerWidth;
            var farSortingOrder = themeDefinition != null
                ? themeDefinition.FarSortingOrder
                : -110;
            var midSortingOrder = themeDefinition != null
                ? themeDefinition.MidSortingOrder
                : -90;
            var nearSortingOrder = themeDefinition != null
                ? themeDefinition.NearSortingOrder
                : -70;
            return new ThemeRuntime
            {
                zoneAnchor = zoneAnchor,
                positionOffset = positionOffset,
                far = EnsureLayer(themeRoot, FarLayerName, far, targetWidth,
                    settings.FarScroll.x, settings.FarScroll.y,
                    settings.FarAlpha, farSortingOrder, tint),
                mid = EnsureLayer(themeRoot, MidLayerName, mid, targetWidth,
                    settings.MidScroll.x, settings.MidScroll.y,
                    settings.MidAlpha, midSortingOrder, Color.Lerp(tint, Color.black, 0.06f)),
                near = EnsureLayer(themeRoot, NearLayerName, near, targetWidth,
                    settings.NearScroll.x, settings.NearScroll.y,
                    settings.NearAlpha, nearSortingOrder, Color.Lerp(tint, Color.black, 0.12f))
            };
        }

        private static PrototypeBackgroundThemeDefinition GetThemeDefinition(
            PrototypeGameDatabase database,
            PrototypeBackgroundTheme theme)
        {
            return database != null && database.TryGetBackgroundTheme(theme, out var definition)
                ? definition
                : null;
        }

        private static LayerRuntime EnsureLayer(
            Transform parent,
            string name,
            Sprite sprite,
            float targetWidth,
            float parallaxX,
            float parallaxY,
            float alpha,
            int sortingOrder,
            Color tint)
        {
            var layerTransform = EnsureDirectChild(parent, name);
            layerTransform.gameObject.SetActive(true);
            layerTransform.localPosition = Vector3.zero;
            layerTransform.localRotation = Quaternion.identity;

            // Tight sprite meshes report content bounds, which are narrower for
            // sparse Mid/Near art. Scale from the authored canvas instead so all
            // three layers retain exactly the same composite registration.
            var authoredWidth = sprite.rect.width / Mathf.Max(1f, sprite.pixelsPerUnit);
            var scale = targetWidth / Mathf.Max(0.01f, authoredWidth);
            layerTransform.localScale = new Vector3(scale, scale, 1f);
            var renderers = EnsureLayerTiles(layerTransform, sprite, authoredWidth, sortingOrder, tint);
            return new LayerRuntime
            {
                transform = layerTransform,
                renderers = renderers,
                parallaxX = parallaxX,
                parallaxY = parallaxY,
                baseAlpha = alpha,
                tint = tint
            };
        }

        private static SpriteRenderer[] EnsureLayerTiles(
            Transform layerTransform,
            Sprite sprite,
            float authoredWidth,
            int sortingOrder,
            Color tint)
        {
            var center = EnsureRenderer(layerTransform, sprite, sortingOrder, tint, false);
            var leftTransform = EnsureRepeatChild(
                layerTransform, LeftRepeatTileName, LegacyLeftRepeatTileName);
            var rightTransform = EnsureRepeatChild(
                layerTransform, RightRepeatTileName, LegacyRightRepeatTileName);
            ConfigureRepeatTransform(leftTransform, -authoredWidth);
            ConfigureRepeatTransform(rightTransform, authoredWidth);
            var left = EnsureRenderer(leftTransform, sprite, sortingOrder, tint, false);
            var right = EnsureRenderer(rightTransform, sprite, sortingOrder, tint, false);
            return new[] { left, center, right };
        }

        private static Transform EnsureRepeatChild(Transform parent, string exactName, string legacyName)
        {
            var existing = FindDirectChild(parent, exactName);
            if (existing != null)
            {
                return existing;
            }

            var legacy = FindDirectChild(parent, legacyName);
            if (legacy != null)
            {
                legacy.name = exactName;
                return legacy;
            }

            return EnsureDirectChild(parent, exactName);
        }

        private static void ConfigureRepeatTransform(Transform repeatTransform, float localX)
        {
            repeatTransform.gameObject.SetActive(true);
            repeatTransform.localPosition = new Vector3(localX, 0f, 0f);
            repeatTransform.localRotation = Quaternion.identity;
            repeatTransform.localScale = Vector3.one;
        }

        private static SpriteRenderer EnsureRenderer(
            Transform rendererTransform,
            Sprite sprite,
            int sortingOrder,
            Color tint,
            bool mirrored)
        {
            var renderer = rendererTransform.GetComponent<SpriteRenderer>();
            if (renderer == null)
            {
                renderer = rendererTransform.gameObject.AddComponent<SpriteRenderer>();
            }

            renderer.sprite = sprite;
            renderer.drawMode = SpriteDrawMode.Simple;
            renderer.sortingOrder = sortingOrder;
            renderer.flipX = mirrored;
            renderer.flipY = false;
            renderer.color = new Color(tint.r, tint.g, tint.b, 0f);
            renderer.enabled = true;
            return renderer;
        }

        private static Transform EnsureDirectChild(Transform parent, string exactName)
        {
            var existing = FindDirectChild(parent, exactName);
            if (existing != null)
            {
                return existing;
            }

            var child = new GameObject(exactName).transform;
            child.SetParent(parent, false);
            return child;
        }

        private static Transform FindDirectChild(Transform parent, string exactName)
        {
            for (var index = 0; index < parent.childCount; index++)
            {
                var child = parent.GetChild(index);
                if (child.name == exactName)
                {
                    return child;
                }
            }

            return null;
        }

        private void UpdateLayers(bool immediate)
        {
            if (targetCamera == null || themes.Count != 3)
            {
                return;
            }

            var cameraPosition = targetCamera.transform.position;
            PrototypeBackgroundZones.GetStageWeights(out var underground, out var industrial, out var busan);
            var targetWeights = new Vector3(underground, industrial, busan);
            if (immediate || !weightsInitialized)
            {
                currentWeights = targetWeights;
                weightVelocity = Vector3.zero;
                weightsInitialized = true;
            }
            else
            {
                currentWeights = Vector3.SmoothDamp(currentWeights, targetWeights, ref weightVelocity,
                    0.32f, Mathf.Infinity, Mathf.Max(0.0001f, Time.unscaledDeltaTime));
                var weightSum = currentWeights.x + currentWeights.y + currentWeights.z;
                if (weightSum > 0.0001f)
                {
                    currentWeights /= weightSum;
                }
            }

            UpdateTheme(themes[0], currentWeights.x, cameraPosition);
            UpdateTheme(themes[1], currentWeights.y, cameraPosition);
            UpdateTheme(themes[2], currentWeights.z, cameraPosition);
            UpdateForegroundOverlay(cameraPosition);
        }

        private static void UpdateTheme(ThemeRuntime theme, float weight, Vector3 cameraPosition)
        {
            UpdateLayer(theme.far, theme.zoneAnchor, theme.positionOffset, weight, cameraPosition);
            UpdateLayer(theme.mid, theme.zoneAnchor, theme.positionOffset, weight, cameraPosition);
            UpdateLayer(theme.near, theme.zoneAnchor, theme.positionOffset, weight, cameraPosition);
        }

        private static void UpdateLayer(
            LayerRuntime layer,
            Vector2 zoneAnchor,
            Vector2 positionOffset,
            float weight,
            Vector3 cameraPosition)
        {
            var position = CalculateAnchoredLayerCenter(
                               cameraPosition, zoneAnchor, layer.parallaxX, layer.parallaxY) +
                           positionOffset;
            position = SnapToPresentationGrid(position);
            layer.transform.position = new Vector3(position.x, position.y, 0f);
            foreach (var renderer in layer.renderers)
            {
                renderer.enabled = weight > 0.002f;
                renderer.color = new Color(layer.tint.r, layer.tint.g, layer.tint.b, layer.baseAlpha * weight);
            }
        }

        public static Vector2 CalculateAnchoredLayerCenter(
            Vector2 cameraPosition,
            Vector2 stageAnchor,
            float horizontalScroll,
            float verticalScroll)
        {
            // horizontalScroll/verticalScroll describe how fast the artwork moves
            // across the screen. The transform follows only the complementary amount,
            // keeping Far/Mid/Near motion distinct for the whole stage.
            var cameraDelta = cameraPosition - stageAnchor;
            return new Vector2(
                stageAnchor.x + cameraDelta.x * (1f - Mathf.Clamp01(horizontalScroll)),
                stageAnchor.y + cameraDelta.y * (1f - Mathf.Clamp01(verticalScroll)));
        }

        public static Vector2 SnapToPresentationGrid(Vector2 position)
        {
            position.x = Mathf.Round(position.x * PresentationPixelsPerWorldUnit) /
                         PresentationPixelsPerWorldUnit;
            position.y = Mathf.Round(position.y * PresentationPixelsPerWorldUnit) /
                         PresentationPixelsPerWorldUnit;
            return position;
        }

        private void UpdateForegroundOverlay(Vector3 cameraPosition)
        {
            if (foregroundOverlay == null)
            {
                return;
            }

            if (!foregroundReferenceCaptured)
            {
                foregroundCameraOrigin = cameraPosition;
                foregroundReferenceCaptured = true;
            }

            const float horizontalParallax = 0.72f;
            const float verticalParallax = 0.18f;
            var cameraDelta = (Vector2)cameraPosition - foregroundCameraOrigin;
            var x = foregroundOrigin.x + cameraDelta.x * (1f - horizontalParallax);
            var y = foregroundOrigin.y + cameraDelta.y * (1f - verticalParallax);
            x = Mathf.Round(x * PresentationPixelsPerWorldUnit) / PresentationPixelsPerWorldUnit;
            y = Mathf.Round(y * PresentationPixelsPerWorldUnit) / PresentationPixelsPerWorldUnit;
            foregroundOverlay.position = new Vector3(x, y, foregroundOrigin.z);
        }

        private sealed class ThemeRuntime
        {
            public Vector2 zoneAnchor;
            public Vector2 positionOffset;
            public LayerRuntime far;
            public LayerRuntime mid;
            public LayerRuntime near;
        }

        private sealed class LayerRuntime
        {
            public Transform transform;
            public SpriteRenderer[] renderers;
            public float parallaxX;
            public float parallaxY;
            public float baseAlpha;
            public Color tint;
        }
    }

    [DefaultExecutionOrder(510)]
    public sealed class PrototypeRainField : MonoBehaviour
    {
        private const float HalfWidth = 25f;
        private const float HalfHeight = 14f;
        private readonly List<RainDrop> drops = new();
        private Camera targetCamera;
        private float previousIntensity = -1f;

        private void Start()
        {
            targetCamera = Camera.main;
            var random = new System.Random(19790607);
            for (var index = 0; index < 150; index++)
            {
                var foreground = index % 5 == 0;
                var dropObject = PrototypeShapeFactory.Box(
                    transform,
                    $"Rain Streak {index + 1:00}",
                    Vector2.zero,
                    foreground
                        ? new Vector2(0.11f + (float)random.NextDouble() * 0.05f,
                            0.72f + (float)random.NextDouble() * 0.72f)
                        : new Vector2(0.07f + (float)random.NextDouble() * 0.035f,
                            0.34f + (float)random.NextDouble() * 0.56f),
                    new Color(0.46f, 0.72f, 0.88f, foreground ? 0.055f : 0.1f),
                    foreground ? 34 : index % 4 == 0 ? -4 : -8);
                dropObject.transform.localPosition = new Vector3(
                    Mathf.Lerp(-HalfWidth, HalfWidth, (float)random.NextDouble()),
                    Mathf.Lerp(-HalfHeight, HalfHeight, (float)random.NextDouble()),
                    0f);
                dropObject.transform.localRotation = Quaternion.Euler(0f, 0f, 11f);
                var renderer = dropObject.GetComponent<MeshRenderer>();
                drops.Add(new RainDrop
                {
                    transform = dropObject.transform,
                    renderer = renderer,
                    speed = foreground
                        ? 15f + (float)random.NextDouble() * 6f
                        : 8f + (float)random.NextDouble() * 5f,
                    baseAlpha = foreground
                        ? 0.035f + (float)random.NextDouble() * 0.04f
                        : 0.07f + (float)random.NextDouble() * 0.08f,
                    colorBlock = new MaterialPropertyBlock()
                });
            }

            UpdateRain(true);
        }

        private void LateUpdate()
        {
            if (targetCamera == null)
            {
                targetCamera = Camera.main;
                if (targetCamera == null)
                {
                    return;
                }
            }

            transform.position = new Vector3(targetCamera.transform.position.x, targetCamera.transform.position.y, 0f);
            var deltaTime = Mathf.Min(0.05f, Time.unscaledDeltaTime);
            foreach (var drop in drops)
            {
                var position = drop.transform.localPosition;
                position.x -= drop.speed * 0.21f * deltaTime;
                position.y -= drop.speed * deltaTime;
                if (position.y < -HalfHeight)
                {
                    position.y += HalfHeight * 2f;
                    position.x += 1.3f;
                }

                if (position.x < -HalfWidth)
                {
                    position.x += HalfWidth * 2f;
                }

                if (position.x > HalfWidth)
                {
                    position.x -= HalfWidth * 2f;
                }

                drop.transform.localPosition = position;
            }

            UpdateRain(false);
        }

        private void UpdateRain(bool force)
        {
            if (targetCamera == null)
            {
                return;
            }

            PrototypeBackgroundZones.GetWeights(targetCamera.transform.position.x, out var underground, out var seoul,
                out var industrial);
            var intensity = underground * 0.12f + seoul + industrial * 0.55f;
            if (!force && Mathf.Abs(previousIntensity - intensity) < 0.012f)
            {
                return;
            }

            previousIntensity = intensity;
            foreach (var drop in drops)
            {
                drop.renderer.GetPropertyBlock(drop.colorBlock);
                drop.colorBlock.SetColor("_Color",
                    new Color(0.46f, 0.72f, 0.88f, drop.baseAlpha * intensity));
                drop.renderer.SetPropertyBlock(drop.colorBlock);
            }
        }

        private sealed class RainDrop
        {
            public Transform transform;
            public MeshRenderer renderer;
            public MaterialPropertyBlock colorBlock;
            public float speed;
            public float baseAlpha;
        }
    }
}
