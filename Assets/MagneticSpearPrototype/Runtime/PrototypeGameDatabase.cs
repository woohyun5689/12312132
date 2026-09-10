using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

namespace MagneticSpearPrototype
{
    public enum PrototypeTerrainRole
    {
        Road,
        Wall,
        Hook,
        Hazard,
        Decoration
    }

    [Serializable]
    public sealed class PrototypeStageDefinition
    {
        [SerializeField] private string stageId = PrototypeGameDatabase.DefaultStageId;
        [SerializeField] private string displayName;
        [SerializeField] private string scenePath;
        [SerializeField] private bool enabled = true;
        [SerializeField] private float cellSize = 0.5f;
        [SerializeField] private string defaultSurfaceId = "ROAD_NORMAL";
        [SerializeField] private string defaultLayerId = "TERRAIN";
        [SerializeField] private string tileThemeId;
        [SerializeField] private int internalWidth = 320;
        [SerializeField] private int internalHeight = 180;
        [SerializeField] private int outputWidth = 1920;
        [SerializeField] private int outputHeight = 1080;
        [SerializeField] private float cameraOrthographicSize = 12.5f;
        [SerializeField] private float cameraMinX = -100f;
        [SerializeField] private float cameraMaxX = 100f;
        [SerializeField] private float cameraMinY = -100f;
        [SerializeField] private float cameraMaxY = 100f;
        [SerializeField] private string notes;

        public string StageId => stageId;
        public string DisplayName => displayName;
        public string ScenePath => scenePath;
        public bool Enabled => enabled;
        public float CellSize => cellSize;
        public string DefaultSurfaceId => defaultSurfaceId;
        public string DefaultLayerId => defaultLayerId;
        public string TileThemeId => tileThemeId;
        public int InternalWidth => internalWidth;
        public int InternalHeight => internalHeight;
        public int OutputWidth => outputWidth;
        public int OutputHeight => outputHeight;
        public float CameraOrthographicSize => cameraOrthographicSize;
        public float CameraMinX => cameraMinX;
        public float CameraMaxX => cameraMaxX;
        public float CameraMinY => cameraMinY;
        public float CameraMaxY => cameraMaxY;
        public string Notes => notes;

        public void Configure(
            string targetStageId,
            string targetDisplayName,
            string targetScenePath,
            bool isEnabled,
            float targetCellSize,
            string targetDefaultSurfaceId,
            string targetDefaultLayerId,
            string targetTileThemeId,
            int targetInternalWidth,
            int targetInternalHeight,
            int targetOutputWidth,
            int targetOutputHeight,
            float targetCameraOrthographicSize,
            float targetCameraMinX,
            float targetCameraMaxX,
            float targetCameraMinY,
            float targetCameraMaxY,
            string description)
        {
            stageId = string.IsNullOrWhiteSpace(targetStageId)
                ? PrototypeGameDatabase.DefaultStageId
                : targetStageId.Trim();
            displayName = targetDisplayName?.Trim() ?? string.Empty;
            scenePath = NormalizePath(targetScenePath);
            enabled = isEnabled;
            cellSize = PositiveFiniteOr(targetCellSize, 0.5f);
            defaultSurfaceId = string.IsNullOrWhiteSpace(targetDefaultSurfaceId)
                ? "ROAD_NORMAL"
                : targetDefaultSurfaceId.Trim();
            defaultLayerId = string.IsNullOrWhiteSpace(targetDefaultLayerId)
                ? "TERRAIN"
                : targetDefaultLayerId.Trim();
            tileThemeId = targetTileThemeId?.Trim() ?? string.Empty;
            internalWidth = Mathf.Max(1, targetInternalWidth);
            internalHeight = Mathf.Max(1, targetInternalHeight);
            outputWidth = Mathf.Max(1, targetOutputWidth);
            outputHeight = Mathf.Max(1, targetOutputHeight);
            cameraOrthographicSize = PositiveFiniteOr(targetCameraOrthographicSize, 12.5f);

            var sanitizedMinX = FiniteOr(targetCameraMinX, -100f);
            var sanitizedMaxX = FiniteOr(targetCameraMaxX, 100f);
            var sanitizedMinY = FiniteOr(targetCameraMinY, -100f);
            var sanitizedMaxY = FiniteOr(targetCameraMaxY, 100f);
            cameraMinX = Mathf.Min(sanitizedMinX, sanitizedMaxX);
            cameraMaxX = Mathf.Max(sanitizedMinX, sanitizedMaxX);
            cameraMinY = Mathf.Min(sanitizedMinY, sanitizedMaxY);
            cameraMaxY = Mathf.Max(sanitizedMinY, sanitizedMaxY);
            notes = description ?? string.Empty;
        }

        private static string NormalizePath(string value)
        {
            return (value ?? string.Empty).Trim().Replace('\\', '/');
        }

        private static float PositiveFiniteOr(float value, float fallback)
        {
            return Mathf.Max(0.01f, Mathf.Abs(FiniteOr(value, fallback)));
        }

        private static float FiniteOr(float value, float fallback)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;
        }
    }

    [Serializable]
    public sealed class PrototypeTileAssetDefinition
    {
        [SerializeField] private string tileThemeId;
        [SerializeField] private string tileId;
        [SerializeField] private string displayName;
        [SerializeField] private string assetPath;
        [SerializeField] private bool enabled = true;
        [SerializeField] private string notes;

        public string TileThemeId => tileThemeId;
        public string TileId => tileId;
        public string DisplayName => displayName;
        public string AssetPath => assetPath;
        public bool Enabled => enabled;
        public string Notes => notes;
        public string StableKey => $"{tileThemeId}|{tileId}";

        public void Configure(
            string targetTileThemeId,
            string targetTileId,
            string targetDisplayName,
            string targetAssetPath,
            bool isEnabled,
            string description)
        {
            tileThemeId = targetTileThemeId?.Trim() ?? string.Empty;
            tileId = targetTileId?.Trim() ?? string.Empty;
            displayName = targetDisplayName?.Trim() ?? string.Empty;
            assetPath = (targetAssetPath ?? string.Empty).Trim().Replace('\\', '/');
            enabled = isEnabled;
            notes = description ?? string.Empty;
        }
    }

    [Serializable]
    public sealed class PrototypeBackgroundThemeDefinition
    {
        [SerializeField] private PrototypeBackgroundTheme theme;
        [SerializeField] private string themeId;
        [SerializeField] private string displayName;
        [SerializeField] private string farAssetPath;
        [SerializeField] private string midAssetPath;
        [SerializeField] private string nearAssetPath;
        [SerializeField] private float targetWidth = 232.2222f;
        [SerializeField] private int farSortingOrder = -110;
        [SerializeField] private int midSortingOrder = -90;
        [SerializeField] private int nearSortingOrder = -70;
        [SerializeField] private bool enabled = true;
        [SerializeField] private string notes;

        public PrototypeBackgroundTheme Theme => theme;
        public string ThemeId => themeId;
        public string DisplayName => displayName;
        public string FarAssetPath => farAssetPath;
        public string MidAssetPath => midAssetPath;
        public string NearAssetPath => nearAssetPath;
        public float TargetWidth => targetWidth;
        public int FarSortingOrder => farSortingOrder;
        public int MidSortingOrder => midSortingOrder;
        public int NearSortingOrder => nearSortingOrder;
        public bool Enabled => enabled;
        public string Notes => notes;

        public void Configure(
            PrototypeBackgroundTheme targetTheme,
            string targetThemeId,
            string targetDisplayName,
            string targetFarAssetPath,
            string targetMidAssetPath,
            string targetNearAssetPath,
            float authoredTargetWidth,
            int targetFarSortingOrder,
            int targetMidSortingOrder,
            int targetNearSortingOrder,
            bool isEnabled,
            string description)
        {
            theme = targetTheme;
            themeId = targetThemeId?.Trim() ?? string.Empty;
            displayName = targetDisplayName?.Trim() ?? string.Empty;
            farAssetPath = NormalizePath(targetFarAssetPath);
            midAssetPath = NormalizePath(targetMidAssetPath);
            nearAssetPath = NormalizePath(targetNearAssetPath);
            targetWidth = PositiveFiniteOr(authoredTargetWidth, 232.2222f);
            farSortingOrder = ClampSortingOrder(targetFarSortingOrder);
            midSortingOrder = ClampSortingOrder(targetMidSortingOrder);
            nearSortingOrder = ClampSortingOrder(targetNearSortingOrder);
            enabled = isEnabled;
            notes = description ?? string.Empty;
        }

        private static string NormalizePath(string value)
        {
            return (value ?? string.Empty).Trim().Replace('\\', '/');
        }

        private static int ClampSortingOrder(int value)
        {
            return Mathf.Clamp(value, short.MinValue, short.MaxValue);
        }

        private static float PositiveFiniteOr(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return fallback;
            }

            return Mathf.Max(0.01f, Mathf.Abs(value));
        }
    }

    [Serializable]
    public sealed class PrototypeSurfaceDefinition
    {
        [SerializeField] private string surfaceId;
        [SerializeField] private string displayName;
        [SerializeField] private PrototypeTerrainRole terrainRole;
        [SerializeField] private bool playerCollision;
        [SerializeField] private bool grounded;
        [SerializeField] private bool spearAnchor;
        [SerializeField] private bool isTrigger;
        [SerializeField] private bool hazard;
        [SerializeField] private string visualTileId;
        [SerializeField] private string notes;

        public string SurfaceId => surfaceId;
        public string DisplayName => displayName;
        public PrototypeTerrainRole TerrainRole => terrainRole;
        public bool PlayerCollision => playerCollision;
        public bool Grounded => grounded;
        public bool SpearAnchor => spearAnchor;
        public bool IsTrigger => isTrigger;
        public bool Hazard => hazard;
        public string VisualTileId => visualTileId;
        public string Notes => notes;

        public void Configure(
            string id,
            string label,
            PrototypeTerrainRole role,
            bool collidesWithPlayer,
            bool suppliesGrounding,
            bool acceptsSpear,
            bool trigger,
            bool isHazard,
            string tileId,
            string description)
        {
            surfaceId = id?.Trim() ?? string.Empty;
            displayName = label ?? string.Empty;
            terrainRole = role;
            playerCollision = collidesWithPlayer;
            grounded = suppliesGrounding;
            spearAnchor = acceptsSpear;
            isTrigger = trigger;
            hazard = isHazard;
            visualTileId = string.IsNullOrWhiteSpace(tileId) ? "AUTO" : tileId;
            notes = description ?? string.Empty;
        }
    }

    [Serializable]
    public sealed class PrototypeTilePlacementRecord
    {
        [SerializeField] private string stageId;
        [SerializeField] private string layerId;
        [SerializeField] private Vector3Int cell;
        [SerializeField] private string tileId;
        [SerializeField] private string surfaceId;
        [SerializeField] private int rotation;
        [SerializeField] private bool flipX;
        [SerializeField] private bool enabled = true;
        [SerializeField] private string sourceName;
        [SerializeField] private string notes;

        public string StageId => stageId;
        public string LayerId => layerId;
        public Vector3Int Cell => cell;
        public string TileId => tileId;
        public string SurfaceId => surfaceId;
        public int Rotation => rotation;
        public bool FlipX => flipX;
        public bool Enabled => enabled;
        public string SourceName => sourceName;
        public string Notes => notes;

        public string StableKey => $"{stageId}|{layerId}|{cell.x}|{cell.y}|{cell.z}";

        public void Configure(
            string targetStageId,
            string targetLayerId,
            Vector3Int targetCell,
            string targetTileId,
            string targetSurfaceId,
            int quarterTurnDegrees,
            bool mirrorX,
            bool isEnabled,
            string source,
            string description)
        {
            stageId = targetStageId?.Trim() ?? string.Empty;
            layerId = string.IsNullOrWhiteSpace(targetLayerId) ? "TERRAIN" : targetLayerId;
            cell = targetCell;
            tileId = string.IsNullOrWhiteSpace(targetTileId) ? "AUTO" : targetTileId;
            surfaceId = targetSurfaceId?.Trim() ?? string.Empty;
            rotation = NormalizeRotation(quarterTurnDegrees);
            flipX = mirrorX;
            enabled = isEnabled;
            sourceName = source ?? string.Empty;
            notes = description ?? string.Empty;
        }

        private static int NormalizeRotation(int value)
        {
            var normalized = value % 360;
            if (normalized < 0)
            {
                normalized += 360;
            }

            return normalized;
        }
    }

    [Serializable]
    public sealed class PrototypeStageBackgroundDefinition
    {
        [SerializeField] private string stageId = PrototypeGameDatabase.DefaultStageId;
        [SerializeField] private PrototypeBackgroundTheme theme = PrototypeBackgroundTheme.UndergroundMarket;
        [SerializeField] private Vector2 anchorOffset;
        [SerializeField] private Vector2 farScroll = new(0.18f, 0.04f);
        [SerializeField] private float farAlpha = 1f;
        [SerializeField] private Vector2 midScroll = new(0.30f, 0.09f);
        [SerializeField] private float midAlpha = 0.98f;
        [SerializeField] private Vector2 nearScroll = new(0.42f, 0.16f);
        [SerializeField] private float nearAlpha = 0.96f;
        [SerializeField] private Color tint = new(0.97f, 0.99f, 1f, 1f);
        [SerializeField] private string notes;

        public string StageId => stageId;
        public PrototypeBackgroundTheme Theme => theme;
        public Vector2 AnchorOffset => anchorOffset;
        public Vector2 FarScroll => farScroll;
        public float FarAlpha => farAlpha;
        public Vector2 MidScroll => midScroll;
        public float MidAlpha => midAlpha;
        public Vector2 NearScroll => nearScroll;
        public float NearAlpha => nearAlpha;
        public Color Tint => tint;
        public string Notes => notes;

        public void Configure(
            string targetStageId,
            PrototypeBackgroundTheme targetTheme,
            Vector2 targetAnchorOffset,
            Vector2 targetFarScroll,
            float targetFarAlpha,
            Vector2 targetMidScroll,
            float targetMidAlpha,
            Vector2 targetNearScroll,
            float targetNearAlpha,
            Color targetTint,
            string description)
        {
            stageId = string.IsNullOrWhiteSpace(targetStageId)
                ? PrototypeGameDatabase.DefaultStageId
                : targetStageId.Trim();
            theme = targetTheme;
            anchorOffset = new Vector2(FiniteOr(targetAnchorOffset.x, 0f), FiniteOr(targetAnchorOffset.y, 0f));
            farScroll = ClampScroll(targetFarScroll, new Vector2(0.18f, 0.04f));
            farAlpha = ClampUnit(targetFarAlpha, 1f);
            midScroll = ClampScroll(targetMidScroll, new Vector2(0.30f, 0.09f));
            midAlpha = ClampUnit(targetMidAlpha, 0.98f);
            nearScroll = ClampScroll(targetNearScroll, new Vector2(0.42f, 0.16f));
            nearAlpha = ClampUnit(targetNearAlpha, 0.96f);
            tint = new Color(
                ClampUnit(targetTint.r, 0.97f),
                ClampUnit(targetTint.g, 0.99f),
                ClampUnit(targetTint.b, 1f),
                1f);
            notes = description ?? string.Empty;
        }

        public static PrototypeStageBackgroundDefinition CreateDefault(string targetStageId)
        {
            var definition = new PrototypeStageBackgroundDefinition();
            definition.Configure(
                targetStageId,
                PrototypeBackgroundTheme.UndergroundMarket,
                Vector2.zero,
                new Vector2(0.18f, 0.04f),
                1f,
                new Vector2(0.30f, 0.09f),
                0.98f,
                new Vector2(0.42f, 0.16f),
                0.96f,
                new Color(0.97f, 0.99f, 1f, 1f),
                string.Empty);
            return definition;
        }

        private static Vector2 ClampScroll(Vector2 value, Vector2 fallback)
        {
            return new Vector2(ClampUnit(value.x, fallback.x), ClampUnit(value.y, fallback.y));
        }

        private static float ClampUnit(float value, float fallback)
        {
            return Mathf.Clamp01(FiniteOr(value, fallback));
        }

        private static float FiniteOr(float value, float fallback)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;
        }
    }

    [Serializable]
    public sealed class PrototypeSpawnDefinition
    {
        [SerializeField] private string stageId = PrototypeGameDatabase.DefaultStageId;
        [SerializeField] private string spawnId;
        [SerializeField] private string displayName;
        [SerializeField] private PrototypeSpawnKind kind;
        [SerializeField] private Vector2 position;
        [SerializeField] private Vector2 areaSize = Vector2.one;
        [SerializeField] private EnemyArchetype enemyType = EnemyArchetype.IronShardSwarm;
        [SerializeField] private string text;
        [SerializeField] private bool enabled = true;
        [SerializeField] private string notes;

        public string StageId => stageId;
        public string SpawnId => spawnId;
        public string DisplayName => displayName;
        public PrototypeSpawnKind Kind => kind;
        public Vector2 Position => position;
        public Vector2 AreaSize => areaSize;
        public EnemyArchetype EnemyType => enemyType;
        public string Text => text;
        public bool Enabled => enabled;
        public string Notes => notes;
        public string StableKey => $"{stageId}|{spawnId}";

        public void Configure(
            string targetStageId,
            string targetSpawnId,
            string targetDisplayName,
            PrototypeSpawnKind spawnKind,
            Vector2 worldPosition,
            Vector2 authoredAreaSize,
            EnemyArchetype authoredEnemyType,
            string authoredText,
            bool isEnabled,
            string description)
        {
            stageId = string.IsNullOrWhiteSpace(targetStageId)
                ? PrototypeGameDatabase.DefaultStageId
                : targetStageId.Trim();
            spawnId = targetSpawnId?.Trim() ?? string.Empty;
            displayName = targetDisplayName?.Trim() ?? string.Empty;
            kind = spawnKind;
            position = SanitizeVector(worldPosition, Vector2.zero);
            areaSize = new Vector2(
                PositiveFiniteOr(authoredAreaSize.x, 1f),
                PositiveFiniteOr(authoredAreaSize.y, 1f));
            enemyType = authoredEnemyType;
            text = authoredText ?? string.Empty;
            enabled = isEnabled;
            notes = description ?? string.Empty;
        }

        private static Vector2 SanitizeVector(Vector2 value, Vector2 fallback)
        {
            return new Vector2(FiniteOr(value.x, fallback.x), FiniteOr(value.y, fallback.y));
        }

        private static float PositiveFiniteOr(float value, float fallback)
        {
            return Mathf.Max(0.01f, Mathf.Abs(FiniteOr(value, fallback)));
        }

        private static float FiniteOr(float value, float fallback)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;
        }
    }

    [Serializable]
    public sealed class PrototypeStageObjectDefinition
    {
        [SerializeField] private string stageId = PrototypeGameDatabase.DefaultStageId;
        [SerializeField] private string objectId;
        [SerializeField] private string displayName;
        [SerializeField] private PrototypeLevelPieceKind kind;
        [SerializeField] private Vector2 position;
        [SerializeField] private Vector2 size = Vector2.one;
        [SerializeField] private float rotation;
        [SerializeField] private Color color = Color.white;
        [SerializeField] private Vector2 targetPosition;
        [SerializeField] private string linkedObjectId;
        [SerializeField] private float moveSpeed = 2.2f;
        [SerializeField] private bool passThroughPlayer;
        [SerializeField] private bool enabled = true;
        [SerializeField] private string notes;

        public string StageId => stageId;
        public string ObjectId => objectId;
        public string DisplayName => displayName;
        public PrototypeLevelPieceKind Kind => kind;
        public Vector2 Position => position;
        public Vector2 Size => size;
        public float Rotation => rotation;
        public Color Color => color;
        public Vector2 TargetPosition => targetPosition;
        public string LinkedObjectId => linkedObjectId;
        public float MoveSpeed => moveSpeed;
        public bool PassThroughPlayer => passThroughPlayer;
        public bool Enabled => enabled;
        public string Notes => notes;
        public string StableKey => $"{stageId}|{objectId}";

        public void Configure(
            string targetStageId,
            string targetObjectId,
            string targetDisplayName,
            PrototypeLevelPieceKind pieceKind,
            Vector2 worldPosition,
            Vector2 worldSize,
            float worldRotation,
            Color displayColor,
            Vector2 destinationPosition,
            string targetLinkedObjectId,
            float authoredMoveSpeed,
            bool isPassThroughPlayer,
            bool isEnabled,
            string description)
        {
            stageId = string.IsNullOrWhiteSpace(targetStageId)
                ? PrototypeGameDatabase.DefaultStageId
                : targetStageId.Trim();
            objectId = targetObjectId?.Trim() ?? string.Empty;
            displayName = targetDisplayName?.Trim() ?? string.Empty;
            kind = pieceKind;
            position = SanitizeVector(worldPosition, Vector2.zero);
            size = new Vector2(
                PositiveFiniteOr(worldSize.x, 1f),
                PositiveFiniteOr(worldSize.y, 1f));
            rotation = NormalizeRotation(worldRotation);
            color = new Color(
                ClampUnit(displayColor.r, 1f),
                ClampUnit(displayColor.g, 1f),
                ClampUnit(displayColor.b, 1f),
                ClampUnit(displayColor.a, 1f));
            targetPosition = SanitizeVector(destinationPosition, position);
            linkedObjectId = targetLinkedObjectId?.Trim() ?? string.Empty;
            moveSpeed = PositiveFiniteOr(authoredMoveSpeed, 2.2f);
            passThroughPlayer = isPassThroughPlayer;
            enabled = isEnabled;
            notes = description ?? string.Empty;
        }

        private static Vector2 SanitizeVector(Vector2 value, Vector2 fallback)
        {
            return new Vector2(FiniteOr(value.x, fallback.x), FiniteOr(value.y, fallback.y));
        }

        private static float NormalizeRotation(float value)
        {
            var normalized = FiniteOr(value, 0f) % 360f;
            return normalized < 0f ? normalized + 360f : normalized;
        }

        private static float PositiveFiniteOr(float value, float fallback)
        {
            return Mathf.Max(0.01f, Mathf.Abs(FiniteOr(value, fallback)));
        }

        private static float ClampUnit(float value, float fallback)
        {
            return Mathf.Clamp01(FiniteOr(value, fallback));
        }

        private static float FiniteOr(float value, float fallback)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;
        }
    }

    [CreateAssetMenu(fileName = "PrototypeGameDatabase", menuName = "Magnetic Spear/Game Database")]
    public sealed class PrototypeGameDatabase : ScriptableObject
    {
        public const string ResourceName = "PrototypeGameDatabase";
        public const string DefaultStageId = "MAGNETIC_SPEAR_PROTOTYPE";
        public const string DefaultPlayerProfileId = "PLAYER_DEFAULT";
        public const string EnemyIronShardSwarmId = "IRON_SHARD_SWARM";
        public const string EnemyMagnetizedGuardId = "MAGNETIZED_GUARD";
        public const string EnemyArmoredCrusherId = "ARMORED_CRUSHER";
        public const string EnemyIronVeinGatekeeperId = "IRON_VEIN_GATEKEEPER";
        public const string ItemMagneticSpearId = "MAGNETIC_SPEAR";
        public const string ItemRecordCoreId = "RECORD_CORE";
        public const int CurrentSchemaVersion = 3;

        [SerializeField] private int schemaVersion = CurrentSchemaVersion;
        [SerializeField] private int revision;
        [SerializeField] private string contentHash;
        [SerializeField] private List<PrototypeStageDefinition> stages = new();
        [SerializeField] private List<PrototypeTileAssetDefinition> tileAssets = new();
        [SerializeField] private List<PrototypeSurfaceDefinition> surfaces = new();
        [SerializeField] private List<PrototypeTilePlacementRecord> tilePlacements = new();
        [SerializeField] private List<PrototypeBackgroundThemeDefinition> backgroundThemes = new();
        [SerializeField] private List<PrototypeStageBackgroundDefinition> backgrounds = new();
        [SerializeField] private List<PrototypeSpawnDefinition> spawns = new();
        [SerializeField] private List<PrototypeStageObjectDefinition> stageObjects = new();
        [SerializeField] private List<PrototypePlayerMovementDefinition> playerMovements = new();
        [SerializeField] private List<PrototypePlayerCombatDefinition> playerCombats = new();
        [SerializeField] private List<PrototypeEnemyStatDefinition> enemyStats = new();
        [SerializeField] private List<PrototypeItemDefinition> items = new();
        [SerializeField] private List<PrototypeDialogueDefinition> dialogues = new();
        [SerializeField] private List<PrototypeSoundDefinition> sounds = new();

        public int SchemaVersion => schemaVersion;
        public int Revision => revision;
        public string ContentHash => contentHash;
        public IReadOnlyList<PrototypeStageDefinition> Stages => stages != null
            ? (IReadOnlyList<PrototypeStageDefinition>)stages
            : Array.Empty<PrototypeStageDefinition>();
        public IReadOnlyList<PrototypeTileAssetDefinition> TileAssets =>
            tileAssets != null
                ? (IReadOnlyList<PrototypeTileAssetDefinition>)tileAssets
                : Array.Empty<PrototypeTileAssetDefinition>();
        public IReadOnlyList<PrototypeSurfaceDefinition> Surfaces =>
            surfaces != null
                ? (IReadOnlyList<PrototypeSurfaceDefinition>)surfaces
                : Array.Empty<PrototypeSurfaceDefinition>();
        public IReadOnlyList<PrototypeTilePlacementRecord> TilePlacements =>
            tilePlacements != null
                ? (IReadOnlyList<PrototypeTilePlacementRecord>)tilePlacements
                : Array.Empty<PrototypeTilePlacementRecord>();
        public IReadOnlyList<PrototypeBackgroundThemeDefinition> BackgroundThemes =>
            backgroundThemes != null
                ? (IReadOnlyList<PrototypeBackgroundThemeDefinition>)backgroundThemes
                : Array.Empty<PrototypeBackgroundThemeDefinition>();
        public IReadOnlyList<PrototypeStageBackgroundDefinition> Backgrounds =>
            backgrounds != null
                ? (IReadOnlyList<PrototypeStageBackgroundDefinition>)backgrounds
                : Array.Empty<PrototypeStageBackgroundDefinition>();
        public IReadOnlyList<PrototypeSpawnDefinition> Spawns =>
            spawns != null
                ? (IReadOnlyList<PrototypeSpawnDefinition>)spawns
                : Array.Empty<PrototypeSpawnDefinition>();
        public IReadOnlyList<PrototypeStageObjectDefinition> StageObjects =>
            stageObjects != null
                ? (IReadOnlyList<PrototypeStageObjectDefinition>)stageObjects
                : Array.Empty<PrototypeStageObjectDefinition>();
        public IReadOnlyList<PrototypePlayerMovementDefinition> PlayerMovements =>
            playerMovements != null
                ? (IReadOnlyList<PrototypePlayerMovementDefinition>)playerMovements
                : Array.Empty<PrototypePlayerMovementDefinition>();
        public IReadOnlyList<PrototypePlayerCombatDefinition> PlayerCombats =>
            playerCombats != null
                ? (IReadOnlyList<PrototypePlayerCombatDefinition>)playerCombats
                : Array.Empty<PrototypePlayerCombatDefinition>();
        public IReadOnlyList<PrototypeEnemyStatDefinition> EnemyStats =>
            enemyStats != null
                ? (IReadOnlyList<PrototypeEnemyStatDefinition>)enemyStats
                : Array.Empty<PrototypeEnemyStatDefinition>();
        public IReadOnlyList<PrototypeItemDefinition> Items =>
            items != null
                ? (IReadOnlyList<PrototypeItemDefinition>)items
                : Array.Empty<PrototypeItemDefinition>();
        public IReadOnlyList<PrototypeDialogueDefinition> Dialogues =>
            dialogues != null
                ? (IReadOnlyList<PrototypeDialogueDefinition>)dialogues
                : Array.Empty<PrototypeDialogueDefinition>();
        public IReadOnlyList<PrototypeSoundDefinition> Sounds =>
            sounds != null
                ? (IReadOnlyList<PrototypeSoundDefinition>)sounds
                : Array.Empty<PrototypeSoundDefinition>();

        public void ReplaceData(
            IEnumerable<PrototypeStageDefinition> newStages,
            IEnumerable<PrototypeTileAssetDefinition> newTileAssets,
            IEnumerable<PrototypeSurfaceDefinition> newSurfaces,
            IEnumerable<PrototypeTilePlacementRecord> newPlacements,
            IEnumerable<PrototypeBackgroundThemeDefinition> newBackgroundThemes,
            IEnumerable<PrototypeStageBackgroundDefinition> newBackgrounds,
            IEnumerable<PrototypeSpawnDefinition> newSpawns,
            IEnumerable<PrototypeStageObjectDefinition> newStageObjects,
            IEnumerable<PrototypePlayerMovementDefinition> newPlayerMovements,
            IEnumerable<PrototypePlayerCombatDefinition> newPlayerCombats,
            IEnumerable<PrototypeEnemyStatDefinition> newEnemyStats,
            IEnumerable<PrototypeItemDefinition> newItems,
            IEnumerable<PrototypeDialogueDefinition> newDialogues,
            IEnumerable<PrototypeSoundDefinition> newSounds,
            string hash,
            int newRevision)
        {
            stages = newStages?.Where(item => item != null).ToList() ?? new List<PrototypeStageDefinition>();
            tileAssets = newTileAssets?.Where(item => item != null).ToList() ??
                         new List<PrototypeTileAssetDefinition>();
            surfaces = newSurfaces?.Where(item => item != null).ToList() ?? new List<PrototypeSurfaceDefinition>();
            tilePlacements = newPlacements?.Where(item => item != null).ToList() ?? new List<PrototypeTilePlacementRecord>();
            backgroundThemes = newBackgroundThemes?.Where(item => item != null).ToList() ??
                               new List<PrototypeBackgroundThemeDefinition>();
            backgrounds = newBackgrounds?.Where(item => item != null).ToList() ?? new List<PrototypeStageBackgroundDefinition>();
            spawns = newSpawns?.Where(item => item != null).ToList() ?? new List<PrototypeSpawnDefinition>();
            stageObjects = newStageObjects?.Where(item => item != null).ToList() ??
                           new List<PrototypeStageObjectDefinition>();
            playerMovements = newPlayerMovements?.Where(item => item != null).ToList() ??
                              new List<PrototypePlayerMovementDefinition>();
            playerCombats = newPlayerCombats?.Where(item => item != null).ToList() ??
                            new List<PrototypePlayerCombatDefinition>();
            enemyStats = newEnemyStats?.Where(item => item != null).ToList() ??
                         new List<PrototypeEnemyStatDefinition>();
            items = newItems?.Where(item => item != null).ToList() ?? new List<PrototypeItemDefinition>();
            dialogues = newDialogues?.Where(item => item != null).ToList() ??
                        new List<PrototypeDialogueDefinition>();
            sounds = newSounds?.Where(item => item != null).ToList() ?? new List<PrototypeSoundDefinition>();
            schemaVersion = CurrentSchemaVersion;
            contentHash = hash ?? string.Empty;
            revision = Mathf.Max(0, newRevision);
        }

        // Keeps older editor integrations source-compatible while they migrate to
        // schema 3. Runtime fallbacks preserve the prototype's existing behavior.
        public void ReplaceData(
            IEnumerable<PrototypeStageDefinition> newStages,
            IEnumerable<PrototypeTileAssetDefinition> newTileAssets,
            IEnumerable<PrototypeSurfaceDefinition> newSurfaces,
            IEnumerable<PrototypeTilePlacementRecord> newPlacements,
            IEnumerable<PrototypeBackgroundThemeDefinition> newBackgroundThemes,
            IEnumerable<PrototypeStageBackgroundDefinition> newBackgrounds,
            IEnumerable<PrototypeSpawnDefinition> newSpawns,
            IEnumerable<PrototypeStageObjectDefinition> newStageObjects,
            string hash,
            int newRevision)
        {
            ReplaceData(newStages, newTileAssets, newSurfaces, newPlacements, newBackgroundThemes,
                newBackgrounds, newSpawns, newStageObjects, null, null, null, null, null, null, hash,
                newRevision);
        }

        public bool TryGetStage(string stageId, out PrototypeStageDefinition definition)
        {
            definition = Stages.FirstOrDefault(item =>
                item != null && string.Equals(item.StageId, stageId, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }

        public bool TryGetTileAsset(
            string tileThemeId,
            string tileId,
            out PrototypeTileAssetDefinition definition)
        {
            definition = TileAssets.FirstOrDefault(item =>
                item != null &&
                string.Equals(item.TileThemeId, tileThemeId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.TileId, tileId, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }

        public bool TryGetSurface(string surfaceId, out PrototypeSurfaceDefinition definition)
        {
            definition = Surfaces.FirstOrDefault(item =>
                item != null && string.Equals(item.SurfaceId, surfaceId, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }

        public bool TryGetBackgroundTheme(
            PrototypeBackgroundTheme theme,
            out PrototypeBackgroundThemeDefinition definition)
        {
            definition = BackgroundThemes.FirstOrDefault(item => item != null && item.Theme == theme);
            return definition != null;
        }

        public bool TryGetBackground(string stageId, out PrototypeStageBackgroundDefinition definition)
        {
            definition = Backgrounds.FirstOrDefault(item =>
                item != null && string.Equals(item.StageId, stageId, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }

        public bool TryGetSpawn(
            string stageId,
            string spawnId,
            out PrototypeSpawnDefinition definition)
        {
            definition = Spawns.FirstOrDefault(item =>
                item != null &&
                string.Equals(item.StageId, stageId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.SpawnId, spawnId, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }

        public bool TryGetStageObject(
            string stageId,
            string objectId,
            out PrototypeStageObjectDefinition definition)
        {
            definition = StageObjects.FirstOrDefault(item =>
                item != null &&
                string.Equals(item.StageId, stageId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.ObjectId, objectId, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }

        public bool TryGetPlayerMovement(
            string stageId,
            string profileId,
            out PrototypePlayerMovementDefinition definition)
        {
            definition = PlayerMovements.FirstOrDefault(item =>
                item != null &&
                string.Equals(item.StageId, stageId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.ProfileId, profileId, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }

        public bool TryGetPlayerCombat(
            string stageId,
            string profileId,
            out PrototypePlayerCombatDefinition definition)
        {
            definition = PlayerCombats.FirstOrDefault(item =>
                item != null &&
                string.Equals(item.StageId, stageId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.ProfileId, profileId, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }

        public bool TryGetEnemyStat(string enemyId, out PrototypeEnemyStatDefinition definition)
        {
            definition = EnemyStats.FirstOrDefault(item =>
                item != null && string.Equals(item.EnemyId, enemyId, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }

        public bool TryGetItem(string itemId, out PrototypeItemDefinition definition)
        {
            definition = Items.FirstOrDefault(item =>
                item != null && string.Equals(item.ItemId, itemId, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }

        public bool TryGetDialogue(
            string dialogueId,
            string stageId,
            out PrototypeDialogueDefinition definition)
        {
            definition = Dialogues.FirstOrDefault(item =>
                item != null &&
                string.Equals(item.DialogueId, dialogueId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.StageId, stageId, StringComparison.OrdinalIgnoreCase));
            definition ??= Dialogues.FirstOrDefault(item =>
                item != null &&
                string.Equals(item.DialogueId, dialogueId, StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(item.StageId));
            return definition != null;
        }

        public bool TryGetDialogue(string dialogueId, out PrototypeDialogueDefinition definition)
        {
            return TryGetDialogue(dialogueId, string.Empty, out definition);
        }

        public bool TryGetSound(PrototypeSound sound, out PrototypeSoundDefinition definition)
        {
            definition = Sounds.FirstOrDefault(item => item != null && item.Sound == sound);
            return definition != null;
        }

        public bool TryGetSound(string soundId, out PrototypeSoundDefinition definition)
        {
            definition = Sounds.FirstOrDefault(item =>
                item != null && string.Equals(item.SoundId, soundId, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }
    }

}
