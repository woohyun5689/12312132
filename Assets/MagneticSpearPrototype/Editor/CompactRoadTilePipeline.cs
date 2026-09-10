using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Tilemaps;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using MagneticSpearPrototype;

namespace MagneticSpearPrototypeEditor
{
    /// <summary>
    /// Builds the small, pixel-aligned terrain set used by the editable path Tilemap.
    /// The generated PNG is intentionally deterministic: the supplied source sheets provide
    /// the material direction, while this pipeline owns every cell boundary and RuleTile rule.
    /// </summary>
    public static class CompactRoadTilePipeline
    {
        private const string AtlasFolder = "Assets/MagneticSpearPrototype/Art/ImportedBackgrounds/Tiles/CompactRoadTiles";
        private const string PreviewFolder = AtlasFolder + "/Preview";
        private const string AtlasPath = AtlasFolder + "/KoreanCompactRoad_16.png";
        private const string AtlasPreviewPath =
            PreviewFolder + "/KoreanCompactRoad_AtlasPreview4x.png";
        private const string UsagePreviewPath =
            PreviewFolder + "/KoreanCompactRoad_UsagePreview4x.png";
        private const string AllMasksPreviewPath =
            PreviewFolder + "/KoreanCompactRoad_AllMasksPreview2x.png";
        private const string ThemeCatalogPath =
            PreviewFolder + "/KoreanCompactRoad_ThemeCatalog2x.png";
        private const string ThemeFolder = AtlasFolder + "/Themes";
        private const string DataFolder = "Assets/MagneticSpearPrototype/Data/Tiles/CompactRoad";
        private const string RuleTilePath = DataFolder + "/KoreanCompactRoad_RuleTile.asset";
        private const string ThemeDataFolder = DataFolder + "/Themes";
        private const string FeatureDataFolder = DataFolder + "/ManualFeatures";
        private const string PaletteFolder = DataFolder + "/Palettes";
        private const string PaletteName = "KoreanCompactRoad_Palette";
        private const string PalettePath = PaletteFolder + "/" + PaletteName + ".prefab";
        private const string TargetTilemapName = "RoadVisualTilemap";
        private const string ConnectionGroup = "MagneticSpearCompactRoad";
        private const string SourceThemeRoot =
            "Assets/MagneticSpearPrototype/Art/ImportedBackgrounds/Tiles/Themes";

        private const int CellSize = 16;
        private const int LogicalCellSize = 8;
        private const int AtlasColumns = 8;
        private const int AtlasRows = 8;
        private const int RuleSpriteCount = 47;
        private const int AtlasSpriteCount = AtlasColumns * AtlasRows;
        private const int PreviewScale = 4;

        private static readonly int[] FeatureSpriteIndices = { 59, 60, 61, 62 };

        private const int North = 1 << 0;
        private const int NorthEast = 1 << 1;
        private const int East = 1 << 2;
        private const int SouthEast = 1 << 3;
        private const int South = 1 << 4;
        private const int SouthWest = 1 << 5;
        private const int West = 1 << 6;
        private const int NorthWest = 1 << 7;

        private static readonly Vector3Int[] NeighborPositions =
        {
            new Vector3Int(-1, 1, 0),
            new Vector3Int(0, 1, 0),
            new Vector3Int(1, 1, 0),
            new Vector3Int(-1, 0, 0),
            new Vector3Int(1, 0, 0),
            new Vector3Int(-1, -1, 0),
            new Vector3Int(0, -1, 0),
            new Vector3Int(1, -1, 0)
        };

        private static readonly int[] NeighborBits =
        {
            NorthWest,
            North,
            NorthEast,
            West,
            East,
            SouthWest,
            South,
            SouthEast
        };

        private static readonly Color32 Transparent = new Color32(0, 0, 0, 0);
        private static readonly Color32 Outline = Hex(0x0E1421);
        private static readonly Color32 AsphaltDark = Hex(0x1B2434);
        private static readonly Color32 Asphalt = Hex(0x242F42);
        private static readonly Color32 AsphaltLight = Hex(0x2A3446);
        private static readonly Color32 SteelDark = Hex(0x364B5B);
        private static readonly Color32 Steel = Hex(0x5D6168);
        private static readonly Color32 SteelLight = Hex(0x9EA09C);
        private static readonly Color32 CyanDark = Hex(0x1A5F7D);
        private static readonly Color32 Cyan = Hex(0x3DB9CA);
        private static readonly Color32 CyanLight = Hex(0x89FFFF);
        private static readonly Color32 OrangeDark = Hex(0x956930);
        private static readonly Color32 Orange = Hex(0xEDAB41);
        private static readonly Color32 OrangeLight = Hex(0xFFC256);
        private static readonly Color32 Brick = Hex(0x633A3A);
        private static readonly Color32 Concrete = Hex(0x6F7278);

        private static readonly Color32[] BasePalette =
        {
            Outline,
            AsphaltDark,
            Asphalt,
            AsphaltLight,
            SteelDark,
            Steel,
            SteelLight,
            CyanDark,
            Cyan,
            CyanLight,
            OrangeDark,
            Orange,
            OrangeLight,
            Brick,
            Concrete
        };

        private static readonly ThemeDefinition[] Themes =
        {
            Theme("BusanHarbor",
                0x080E18, 0x0F202C, 0x243641, 0x2D3B45, 0x413A37,
                0x615850, 0xA49A90, 0x1A5F7D, 0x3DB9CA, 0x89FFFF,
                0x6E4A2B, 0xC88935, 0xF3B45B, 0x51382E, 0x827A71),
            Theme("HanRiverSunset",
                0x0F0D0E, 0x1B1D21, 0x2D2725, 0x3B383A, 0x51413B,
                0x8B6E5E, 0xD8A373, 0x366D70, 0x76BDC0, 0xB8EEEE,
                0x774834, 0xB17656, 0xF3B270, 0x633527, 0xB5856A),
            Theme("IncheonPortFog",
                0x040B1B, 0x071A2C, 0x12293A, 0x243F50, 0x1F3443,
                0x6C8282, 0xA2B1AD, 0x1A5F7D, 0x5BC6D8, 0xA5F6FF,
                0x7B5A2E, 0xE5A23B, 0xFFD06B, 0x273A45, 0x71858C),
            Theme("IndustrialNeon",
                0x04090F, 0x051018, 0x0F2332, 0x193041, 0x2B333C,
                0x5C7884, 0xA4B6BC, 0x075A75, 0x28DDED, 0x8AFFFF,
                0x70451D, 0xF0A13A, 0xFFD066, 0x3E2C29, 0x667C86),
            Theme("JeonjuHanok",
                0x0B0C10, 0x12171C, 0x242C37, 0x2F3944, 0x322D28,
                0x585655, 0x9A8D7E, 0x2C6170, 0x6FA7B5, 0xA8DDE8,
                0x7A4527, 0xE09B3E, 0xFFD074, 0x4B2B26, 0x78726C),
            Theme("MountainTempleDawn",
                0x050C1A, 0x091A2A, 0x21303D, 0x38444C, 0x393A41,
                0x53585A, 0x858586, 0x2D5C54, 0x5E9780, 0xA9D6B4,
                0x785B32, 0xCC9B52, 0xF2D28A, 0x453A31, 0x6E7474),
            Theme("SeoulNight",
                0x050912, 0x091521, 0x111B25, 0x1F303F, 0x292629,
                0x484F56, 0x86837E, 0x164F69, 0x4AB8D8, 0x91ECFF,
                0x704A27, 0xE8A03B, 0xFFD06A, 0x3B2529, 0x686B70),
            Theme("SeoulRain",
                0x040A13, 0x081523, 0x152536, 0x2C425C, 0x2D303A,
                0x5D6571, 0x9AA1AA, 0x174E70, 0x5EC8E6, 0xA5F0FF,
                0x79561F, 0xE0A42E, 0xFFD469, 0x4A2D2D, 0x7C8490),
            Theme("SnowyHillside",
                0x121A31, 0x1D2C54, 0x2E467D, 0x4267AD, 0x304B85,
                0x6C8DCC, 0xD7E7F9, 0x477BC4, 0x89C9F4, 0xE6F8FF,
                0x9A5A3A, 0xF0A060, 0xFFD29B, 0x3D4266, 0xBBD0EF),
            Theme("SpringVillage",
                0x0F1928, 0x17293B, 0x334962, 0x445567, 0x2B3D53,
                0x4E6270, 0x778786, 0x2D6D67, 0x79C7AA, 0xC0E8CC,
                0x6E3D63, 0xC879C1, 0xF0B0DF, 0x5C2E60, 0x60746F),
            Theme("UndergroundMarket",
                0x010A16, 0x020D1A, 0x041C2F, 0x0E2A40, 0x0D2233,
                0x295067, 0x66879A, 0x00526C, 0x20B8D8, 0x86F2FF,
                0x65421F, 0xD89436, 0xFFD06B, 0x352A2B, 0x496574)
        };

        private static readonly string[] UsagePattern =
        {
            "....................",
            "..####........####..",
            "..####........####..",
            "..################..",
            ".....####..####.....",
            ".....####..####.....",
            "..################..",
            "..###..........###..",
            "..################..",
            "..################..",
            "...................."
        };

        [MenuItem("Tools/Magnetic Spear/Tiles/Compact Road/Build RuleTile Assets")]
        private static void BuildFromMenu()
        {
            Debug.Log(BuildAssets());
        }

        [MenuItem("Tools/Magnetic Spear/Tiles/Compact Road/Open Ready-to-Paint Palette")]
        private static void OpenFromMenu()
        {
            Debug.Log(OpenPalette());
        }

        [MenuItem("Tools/Magnetic Spear/Tiles/Compact Road/Validate Assets")]
        private static void ValidateFromMenu()
        {
            Debug.Log(ValidateAssets());
        }

        [CliCommand(
            "prototype_build_compact_road_tiles",
            "Build the 16px/8px-logical compact road atlases, 47-rule RuleTile, source features, previews, and Tile Palette",
            Tags = new[] { "assets", "tiles" })]
        public static string BuildFromCommandLine()
        {
            return BuildAssets();
        }

        [CliCommand(
            "prototype_validate_compact_road_tiles",
            "Validate source provenance, compact-road atlases, rules, Palette, and all live neighbor selections",
            Tags = new[] { "tests", "tiles" })]
        public static string ValidateFromCommandLine()
        {
            return ValidateAssets();
        }

        [CliCommand(
            "prototype_open_compact_road_palette",
            "Open the compact road Palette and target RoadVisualTilemap",
            Tags = new[] { "editor", "tiles" })]
        public static string OpenFromCommandLine()
        {
            return OpenPalette();
        }

        internal static string OpenReadyPalette()
        {
            return OpenPalette();
        }

        private static string BuildAssets()
        {
            EnsureAssetFolder(AtlasFolder);
            EnsureAssetFolder(PreviewFolder);
            EnsureAssetFolder(ThemeFolder);
            EnsureAssetFolder(DataFolder);
            EnsureAssetFolder(ThemeDataFolder);
            EnsureAssetFolder(FeatureDataFolder);
            EnsureAssetFolder(PaletteFolder);

            List<int> canonicalMasks = BuildCanonicalMasks();
            if (canonicalMasks.Count != RuleSpriteCount)
            {
                throw new InvalidOperationException(
                    $"Expected {RuleSpriteCount} normalized terrain masks, got {canonicalMasks.Count}.");
            }

            Color32[] atlasPixels = BuildAtlasPixels(canonicalMasks);
            WritePng(AtlasPath, AtlasColumns * CellSize, AtlasRows * CellSize, atlasPixels);
            WriteNearestPreview(
                AtlasPreviewPath,
                AtlasColumns * CellSize,
                AtlasRows * CellSize,
                atlasPixels,
                PreviewScale);
            WriteUsagePreview(UsagePreviewPath, canonicalMasks, atlasPixels);
            WriteAllMasksPreview(AllMasksPreviewPath, canonicalMasks, atlasPixels);

            var themedPixels = new Dictionary<string, Color32[]>(StringComparer.Ordinal);
            foreach (ThemeDefinition theme in Themes)
            {
                EnsureAssetFolder(ThemeArtFolder(theme));
                Color32[] remapped = BuildThemeAtlas(atlasPixels, theme, canonicalMasks);
                themedPixels.Add(theme.Name, remapped);
                WritePng(
                    ThemeAtlasPath(theme),
                    AtlasColumns * CellSize,
                    AtlasRows * CellSize,
                    remapped);
                WriteNearestPreview(
                    ThemeAtlasPreviewPath(theme),
                    AtlasColumns * CellSize,
                    AtlasRows * CellSize,
                    remapped,
                    PreviewScale);
                WriteUsagePreview(
                    ThemeUsagePreviewPath(theme),
                    canonicalMasks,
                    remapped);
            }
            WriteThemeCatalog(ThemeCatalogPath, themedPixels);

            AssetDatabase.Refresh(
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(
                AtlasPath,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            ConfigureAtlasImporter(AtlasPath);
            foreach (ThemeDefinition theme in Themes)
            {
                AssetDatabase.ImportAsset(
                    ThemeAtlasPath(theme),
                    ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                ConfigureAtlasImporter(ThemeAtlasPath(theme));
            }

            List<Sprite> sprites = LoadOrderedSprites(AtlasPath);
            CompactRoadConnectedRuleTile ruleTile = CreateOrUpdateRuleTile(canonicalMasks, sprites);
            var overrideTiles = new List<RuleOverrideTile>(Themes.Length);
            var featureRows = new List<List<Tile>>(Themes.Length + 1)
            {
                CreateOrUpdateManualFeatures("Default", sprites)
            };
            foreach (ThemeDefinition theme in Themes)
            {
                List<Sprite> themeSprites = LoadOrderedSprites(ThemeAtlasPath(theme));
                overrideTiles.Add(CreateOrUpdateThemeOverride(theme, ruleTile, sprites, themeSprites));
                featureRows.Add(CreateOrUpdateManualFeatures(theme.Name, themeSprites));
            }
            CreateOrUpdatePalette(ruleTile, overrideTiles, featureRows);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

            string validation = ValidateAssets();
            Selection.activeObject = ruleTile;
            EditorGUIUtility.PingObject(ruleTile);
            return $"Compact road Tilemap assets built | 16x16 px | " +
                   $"8x8 logical pixels | 47 terrain rules | 4 random fill variants | " +
                   $"{Themes.Length} source themes | {(Themes.Length + 1) * FeatureSpriteIndices.Length} manual features | {validation}";
        }

        private static string ValidateAssets()
        {
            Require(Themes.Length == 11, $"Expected 11 source themes, got {Themes.Length}.");
            Require(
                Themes.Select(theme => theme.SourceAtlasPath)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count() == Themes.Length,
                "Source theme paths are not unique.");
            foreach (ThemeDefinition theme in Themes)
            {
                Require(
                    File.Exists(ProjectAbsolutePath(theme.SourceAtlasPath)),
                    $"Source block sheet is missing: {theme.SourceAtlasPath}");
            }

            Require(File.Exists(ProjectAbsolutePath(AtlasPath)), $"Atlas is missing: {AtlasPath}");
            Require(
                File.Exists(ProjectAbsolutePath(AtlasPreviewPath)),
                $"Atlas preview is missing: {AtlasPreviewPath}");
            Require(
                File.Exists(ProjectAbsolutePath(UsagePreviewPath)),
                $"Usage preview is missing: {UsagePreviewPath}");
            Require(
                File.Exists(ProjectAbsolutePath(AllMasksPreviewPath)),
                $"All-mask preview is missing: {AllMasksPreviewPath}");
            Require(
                File.Exists(ProjectAbsolutePath(ThemeCatalogPath)),
                $"Theme catalog is missing: {ThemeCatalogPath}");

            List<int> masks = BuildCanonicalMasks();
            Require(masks.Count == RuleSpriteCount, "The normalized mask set is not 47 entries.");
            Color32[] basePixels = ReadPngPixels(AtlasPath);
            Require(
                BuildAtlasPixels(masks).SequenceEqual(basePixels),
                "Base atlas pixels do not match the deterministic generator.");
            ValidateLogicalPixelGrid(basePixels, AtlasPath);
            List<Sprite> sprites = ValidateAtlasAsset(AtlasPath);
            HashSet<Color32> colors = new HashSet<Color32>(basePixels);
            CompactRoadConnectedRuleTile ruleTile =
                AssetDatabase.LoadAssetAtPath<CompactRoadConnectedRuleTile>(RuleTilePath);
            Require(ruleTile != null, $"RuleTile is missing: {RuleTilePath}");
            Require(
                string.Equals(ruleTile.ConnectionGroup, ConnectionGroup, StringComparison.Ordinal),
                "RuleTile connection group changed.");
            Require(
                ruleTile.m_DefaultColliderType == Tile.ColliderType.Grid,
                "RuleTile default collider is not Grid.");
            int filledIndex = IndexOfMask(masks, 255);
            Require(filledIndex == RuleSpriteCount - 1, "The filled canonical mask index changed.");
            Require(
                ruleTile.m_DefaultSprite == sprites[filledIndex],
                "RuleTile default sprite is not the filled canonical tile.");
            Require(ruleTile.m_DefaultGameObject == null, "RuleTile default GameObject must be null.");
            Require(
                ruleTile.m_TilingRules.Count == RuleSpriteCount,
                $"RuleTile contains {ruleTile.m_TilingRules.Count} rules, expected 47.");

            for (int index = 0; index < RuleSpriteCount; index++)
            {
                RuleTile.TilingRule rule = ruleTile.m_TilingRules[index];
                Require(rule.m_Id == index + 1, $"Rule {index} has an unstable ID.");
                bool filledRule = masks[index] == 255;
                Require(
                    rule.m_Output == (filledRule
                        ? RuleTile.TilingRuleOutput.OutputSprite.Random
                        : RuleTile.TilingRuleOutput.OutputSprite.Single),
                    $"Rule {index} has the wrong output mode.");
                Require(rule.m_RuleTransform == RuleTile.TilingRuleOutput.Transform.Fixed, $"Rule {index} rotates while matching.");
                Require(rule.m_RandomTransform == RuleTile.TilingRuleOutput.Transform.Fixed, $"Rule {index} has a random transform.");
                Require(rule.m_ColliderType == Tile.ColliderType.Grid, $"Rule {index} collider is not Grid.");
                Require(rule.m_GameObject == null, $"Rule {index} has an unexpected GameObject.");
                Require(
                    Mathf.Approximately(rule.m_PerlinScale, filledRule ? 0.23f : 0.5f),
                    $"Rule {index} has an unstable Perlin scale.");
                int expectedSpriteCount = filledRule ? 4 : 1;
                Require(
                    rule.m_Sprites != null && rule.m_Sprites.Length == expectedSpriteCount,
                    $"Rule {index} has {rule.m_Sprites?.Length ?? 0} output sprites, expected {expectedSpriteCount}.");
                Require(rule.m_Sprites[0] == sprites[index], $"Rule {index} points to the wrong primary sprite.");
                if (filledRule)
                {
                    for (int variant = 1; variant < 4; variant++)
                    {
                        Require(
                            rule.m_Sprites[variant] == sprites[RuleSpriteCount + variant - 1],
                            $"Filled rule variant {variant} points to the wrong sprite.");
                    }
                    Require(
                        Mathf.Approximately(rule.m_PerlinScale, 0.23f),
                        "Filled rule random scale changed.");
                }
                Require(rule.m_NeighborPositions.Count == 8, $"Rule {index} does not check eight neighbors.");
                Require(rule.m_Neighbors.Count == 8, $"Rule {index} has an invalid neighbor condition count.");
                for (int neighborIndex = 0; neighborIndex < 8; neighborIndex++)
                {
                    Require(
                        rule.m_NeighborPositions[neighborIndex] == NeighborPositions[neighborIndex],
                        $"Rule {index} neighbor order changed at {neighborIndex}.");
                    int expected = GetRuleCondition(masks[index], NeighborBits[neighborIndex]);
                    Require(
                        rule.m_Neighbors[neighborIndex] == expected,
                        $"Rule {index} has an incorrect condition at {NeighborPositions[neighborIndex]}.");
                }
            }

            var themeBrushes = new List<RuleOverrideTile>(Themes.Length);
            var featureRows = new List<List<Tile>>(Themes.Length + 1)
            {
                ValidateManualFeatures("Default", sprites)
            };
            foreach (ThemeDefinition theme in Themes)
            {
                string atlasPath = ThemeAtlasPath(theme);
                Require(
                    File.Exists(ProjectAbsolutePath(ThemeAtlasPreviewPath(theme))),
                    $"Theme atlas preview is missing: {ThemeAtlasPreviewPath(theme)}");
                Require(
                    File.Exists(ProjectAbsolutePath(ThemeUsagePreviewPath(theme))),
                    $"Theme usage preview is missing: {ThemeUsagePreviewPath(theme)}");
                List<Sprite> themeSprites = ValidateAtlasAsset(atlasPath);
                Color32[] actualThemePixels = ReadPngPixels(atlasPath);
                Color32[] expectedThemePixels = BuildThemeAtlas(basePixels, theme, masks);
                Require(
                    actualThemePixels.SequenceEqual(expectedThemePixels),
                    $"{theme.Name} atlas is stale or no longer matches its source sheet.");
                ValidateLogicalPixelGrid(actualThemePixels, atlasPath);
                RuleOverrideTile themeBrush =
                    AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(ThemeRuleOverridePath(theme));
                ValidateThemeOverride(theme, themeBrush, ruleTile, sprites, themeSprites);
                themeBrushes.Add(themeBrush);
                featureRows.Add(ValidateManualFeatures(theme.Name, themeSprites));
                ValidateLiveRuleSelection(themeBrush, masks, themeSprites);
            }

            GameObject palette = AssetDatabase.LoadAssetAtPath<GameObject>(PalettePath);
            Require(palette != null, $"Tile Palette is missing: {PalettePath}");
            Require(palette.GetComponent<Grid>() != null, "Tile Palette has no Grid.");
            Tilemap paletteTilemap = palette.GetComponentInChildren<Tilemap>(true);
            Require(paletteTilemap != null, "Tile Palette has no Tilemap layer.");
            Require(
                CountTiles(paletteTilemap) ==
                (Themes.Length + 1) * (FeatureSpriteIndices.Length + 1),
                "Tile Palette must expose 12 rows of one automatic brush and four source features.");
            Require(
                paletteTilemap.GetTile(PaletteBrushPosition(0)) == ruleTile,
                "Tile Palette origin does not contain the compact-road RuleTile.");
            for (int featureIndex = 0; featureIndex < FeatureSpriteIndices.Length; featureIndex++)
            {
                Require(
                    paletteTilemap.GetTile(PaletteFeaturePosition(0, featureIndex)) ==
                    featureRows[0][featureIndex],
                    $"Default feature {featureIndex} is missing from the Tile Palette.");
            }
            for (int index = 0; index < themeBrushes.Count; index++)
            {
                int row = index + 1;
                Require(
                    paletteTilemap.GetTile(PaletteBrushPosition(row)) == themeBrushes[index],
                    $"Tile Palette brush {index + 1} does not contain {Themes[index].Name}.");
                for (int featureIndex = 0; featureIndex < FeatureSpriteIndices.Length; featureIndex++)
                {
                    Require(
                        paletteTilemap.GetTile(PaletteFeaturePosition(row, featureIndex)) ==
                        featureRows[row][featureIndex],
                        $"{Themes[index].Name} feature {featureIndex} is missing from the Tile Palette.");
                }
            }

            ValidateLiveRuleSelection(ruleTile, masks, sprites);
            ValidateMixedThemeConnections(ruleTile, themeBrushes, masks, sprites);
            return $"validation passed | sprites={sprites.Count} | colors={colors.Count} | " +
                   $"rules={ruleTile.m_TilingRules.Count} | themes={Themes.Length} | " +
                   $"paletteRows={Themes.Length + 1} | paletteTiles=" +
                   $"{(Themes.Length + 1) * (FeatureSpriteIndices.Length + 1)} | rawMasks=256";
        }

        private static string OpenPalette()
        {
            GameObject palette = AssetDatabase.LoadAssetAtPath<GameObject>(PalettePath);
            if (palette == null)
            {
                BuildAssets();
                palette = AssetDatabase.LoadAssetAtPath<GameObject>(PalettePath);
            }

            Require(palette != null, "The compact-road Palette could not be loaded.");
            GameObject paintTarget = FindLoadedTilemapTarget();
            if (paintTarget != null)
            {
                GridPaintingState.scenePaintTarget = paintTarget;
                Selection.activeGameObject = paintTarget;
            }

            GridPaintingState.palette = palette;
            EditorApplication.ExecuteMenuItem("Window/2D/Tile Palette");
            return paintTarget != null
                ? $"Compact road Palette opened | paint target={paintTarget.name}"
                : "Compact road Palette opened | load the prototype scene to auto-select RoadVisualTilemap";
        }

        private static Color32[] BuildAtlasPixels(IReadOnlyList<int> canonicalMasks)
        {
            int width = AtlasColumns * CellSize;
            int height = AtlasRows * CellSize;
            var pixels = Enumerable.Repeat(Transparent, width * height).ToArray();

            for (int index = 0; index < canonicalMasks.Count; index++)
            {
                BlitTile(
                    pixels,
                    width,
                    height,
                    index,
                    SnapToLogicalGrid(BuildTerrainTile(canonicalMasks[index])));
            }

            for (int index = RuleSpriteCount; index < AtlasSpriteCount; index++)
            {
                BlitTile(
                    pixels,
                    width,
                    height,
                    index,
                    SnapToLogicalGrid(BuildDetailTile(index - RuleSpriteCount)));
            }

            return pixels;
        }

        private static Color32[] BuildTerrainTile(int mask)
        {
            var tile = new Color32[CellSize * CellSize];
            for (int y = 0; y < CellSize; y++)
            {
                for (int x = 0; x < CellSize; x++)
                {
                    int hash = ((x * 37) ^ (y * 61) ^ (x * y * 17) ^ (mask * 13)) & 31;
                    Set(tile, x, y, hash == 0 ? AsphaltLight : hash < 4 ? AsphaltDark : Asphalt);
                }
            }

            bool north = Has(mask, North);
            bool east = Has(mask, East);
            bool south = Has(mask, South);
            bool west = Has(mask, West);

            if (!north)
            {
                DrawHorizontal(tile, 15, Outline);
                DrawHorizontal(tile, 14, SteelLight);
                DrawHorizontal(tile, 13, Steel);
                DrawTopLights(tile, mask);
            }

            if (!south)
            {
                DrawHorizontal(tile, 0, Outline);
                DrawHorizontal(tile, 1, SteelDark);
                DrawHorizontal(tile, 2, Steel);
            }

            if (!west)
            {
                DrawVertical(tile, 0, Outline);
                DrawVertical(tile, 1, SteelDark);
                DrawVertical(tile, 2, Steel);
            }

            if (!east)
            {
                DrawVertical(tile, 15, Outline);
                DrawVertical(tile, 14, SteelLight);
                DrawVertical(tile, 13, Steel);
            }

            if (north && west && !Has(mask, NorthWest))
            {
                DrawInnerCorner(tile, Corner.NorthWest);
            }
            if (north && east && !Has(mask, NorthEast))
            {
                DrawInnerCorner(tile, Corner.NorthEast);
            }
            if (south && west && !Has(mask, SouthWest))
            {
                DrawInnerCorner(tile, Corner.SouthWest);
            }
            if (south && east && !Has(mask, SouthEast))
            {
                DrawInnerCorner(tile, Corner.SouthEast);
            }

            FixOuterCorners(tile, north, east, south, west);
            DrawInteriorWear(tile, mask);
            return tile;
        }

        private static Color32[] BuildDetailTile(int detailIndex)
        {
            Color32[] tile = BuildTerrainTile(255);
            switch (detailIndex)
            {
                case 0:
                    Set(tile, 4, 5, AsphaltLight);
                    Set(tile, 11, 10, AsphaltDark);
                    Set(tile, 9, 3, SteelDark);
                    break;
                case 1:
                    DrawLine(tile, 4, 12, 7, 9, Outline);
                    DrawLine(tile, 7, 9, 6, 5, Outline);
                    DrawLine(tile, 7, 9, 11, 7, Outline);
                    break;
                case 2:
                    DrawFrame(tile, 5, 5, 10, 10, CyanDark, SteelDark);
                    Set(tile, 7, 7, Cyan);
                    Set(tile, 8, 7, CyanLight);
                    Set(tile, 7, 8, Orange);
                    Set(tile, 8, 8, OrangeLight);
                    break;
                case 3:
                    DrawFrame(tile, 3, 3, 12, 12, Steel, Outline);
                    for (int x = 5; x <= 10; x += 2)
                    {
                        for (int y = 5; y <= 10; y++) Set(tile, x, y, Outline);
                    }
                    break;
                case 4:
                    DrawFrame(tile, 2, 5, 13, 10, SteelLight, Outline);
                    for (int x = 4; x <= 11; x += 2) DrawLine(tile, x, 6, x, 9, SteelDark);
                    break;
                case 5:
                    DrawHazardStripes(tile, false);
                    break;
                case 6:
                    DrawFrame(tile, 1, 1, 14, 14, SteelLight, Outline);
                    Set(tile, 3, 3, CyanDark);
                    Set(tile, 12, 3, Cyan);
                    Set(tile, 3, 12, Cyan);
                    Set(tile, 12, 12, CyanLight);
                    break;
                case 7:
                    FillRect(tile, 2, 3, 13, 12, OrangeDark);
                    for (int y = 5; y <= 10; y += 3)
                    for (int x = 4; x <= 11; x += 3)
                        Set(tile, x, y, OrangeLight);
                    break;
                case 8:
                    for (int y = 3; y <= 12; y += 3)
                    {
                        DrawLine(tile, 3, y, 12, y, CyanDark);
                        DrawLine(tile, 5, y, 10, y, CyanLight);
                    }
                    break;
                case 9:
                    DrawFrame(tile, 1, 1, 14, 14, Steel, Outline);
                    for (int offset = -10; offset <= 10; offset += 4)
                    {
                        DrawLine(tile, 2, Mathf.Clamp(2 + offset, 2, 13), 13, Mathf.Clamp(13 + offset, 2, 13), SteelLight);
                        DrawLine(tile, 2, Mathf.Clamp(13 + offset, 2, 13), 13, Mathf.Clamp(2 + offset, 2, 13), SteelDark);
                    }
                    break;
                case 10:
                    DrawFrame(tile, 3, 3, 12, 12, SteelLight, Outline);
                    DrawFrame(tile, 5, 5, 10, 10, OrangeDark, AsphaltDark);
                    Set(tile, 8, 8, OrangeLight);
                    break;
                case 11:
                    FillRect(tile, 0, 0, 15, 15, AsphaltDark);
                    break;
                case 12:
                    FillRect(tile, 0, 0, 15, 15, Brick);
                    for (int y = 3; y < 16; y += 4) DrawHorizontal(tile, y, Outline);
                    for (int y = 0; y < 16; y += 4)
                    for (int x = ((y / 4) & 1) == 0 ? 4 : 8; x < 16; x += 8)
                        DrawLine(tile, x, y, x, Mathf.Min(y + 3, 15), Outline);
                    break;
                case 13:
                    FillRect(tile, 0, 0, 15, 15, Concrete);
                    for (int y = 0; y < 16; y++)
                    for (int x = 0; x < 16; x++)
                        if (((x * 11 + y * 7) & 31) == 0) Set(tile, x, y, SteelDark);
                    break;
                case 14:
                    DrawHorizontal(tile, 15, Outline);
                    DrawHorizontal(tile, 14, SteelLight);
                    DrawHorizontal(tile, 13, Steel);
                    DrawTopLights(tile, 12);
                    break;
                case 15:
                    DrawHorizontal(tile, 0, Outline);
                    DrawHorizontal(tile, 1, SteelDark);
                    DrawHorizontal(tile, 2, Steel);
                    break;
                default:
                    DrawHazardStripes(tile, true);
                    break;
            }

            return tile;
        }

        private static CompactRoadConnectedRuleTile CreateOrUpdateRuleTile(
            IReadOnlyList<int> masks,
            IReadOnlyList<Sprite> sprites)
        {
            CompactRoadConnectedRuleTile ruleTile =
                AssetDatabase.LoadAssetAtPath<CompactRoadConnectedRuleTile>(RuleTilePath);
            if (ruleTile == null)
            {
                UnityEngine.Object existing = AssetDatabase.LoadMainAssetAtPath(RuleTilePath);
                if (existing != null)
                {
                    Require(
                        AssetDatabase.DeleteAsset(RuleTilePath),
                        $"Could not replace the generated RuleTile at {RuleTilePath}.");
                }

                ruleTile = ScriptableObject.CreateInstance<CompactRoadConnectedRuleTile>();
                ruleTile.name = "KoreanCompactRoad_RuleTile";
                AssetDatabase.CreateAsset(ruleTile, RuleTilePath);
            }

            int filledIndex = IndexOfMask(masks, 255);
            Require(filledIndex >= 0, "The fully surrounded terrain mask is missing.");
            ruleTile.ConnectionGroup = ConnectionGroup;
            ruleTile.m_DefaultSprite = sprites[filledIndex];
            ruleTile.m_DefaultGameObject = null;
            ruleTile.m_DefaultColliderType = Tile.ColliderType.Grid;
            ruleTile.m_TilingRules = new List<RuleTile.TilingRule>(masks.Count);

            for (int index = 0; index < masks.Count; index++)
            {
                int mask = masks[index];
                bool filledRule = mask == 255;
                var rule = new RuleTile.TilingRule
                {
                    m_Id = index + 1,
                    m_Sprites = filledRule
                        ? new[]
                        {
                            sprites[index],
                            sprites[RuleSpriteCount],
                            sprites[RuleSpriteCount + 1],
                            sprites[RuleSpriteCount + 2]
                        }
                        : new[] { sprites[index] },
                    m_GameObject = null,
                    m_Output = filledRule
                        ? RuleTile.TilingRuleOutput.OutputSprite.Random
                        : RuleTile.TilingRuleOutput.OutputSprite.Single,
                    m_ColliderType = Tile.ColliderType.Grid,
                    m_RuleTransform = RuleTile.TilingRuleOutput.Transform.Fixed,
                    m_RandomTransform = RuleTile.TilingRuleOutput.Transform.Fixed,
                    m_PerlinScale = filledRule ? 0.23f : 0.5f,
                    m_NeighborPositions = new List<Vector3Int>(NeighborPositions),
                    m_Neighbors = new List<int>(8)
                };

                for (int neighborIndex = 0; neighborIndex < NeighborBits.Length; neighborIndex++)
                {
                    rule.m_Neighbors.Add(GetRuleCondition(mask, NeighborBits[neighborIndex]));
                }

                ruleTile.m_TilingRules.Add(rule);
            }

            ruleTile.UpdateNeighborPositions();
            EditorUtility.SetDirty(ruleTile);
            return ruleTile;
        }

        private static RuleOverrideTile CreateOrUpdateThemeOverride(
            ThemeDefinition theme,
            CompactRoadConnectedRuleTile ruleTile,
            IReadOnlyList<Sprite> baseSprites,
            IReadOnlyList<Sprite> themeSprites)
        {
            Require(baseSprites.Count == AtlasSpriteCount, "Base sprite count changed while building overrides.");
            Require(themeSprites.Count == AtlasSpriteCount, $"{theme.Name} sprite count is not 64.");
            string path = ThemeRuleOverridePath(theme);
            RuleOverrideTile overrideTile = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(path);
            if (overrideTile == null)
            {
                overrideTile = ScriptableObject.CreateInstance<RuleOverrideTile>();
                overrideTile.name = theme.Name + "_CompactRoad";
                AssetDatabase.CreateAsset(overrideTile, path);
            }

            overrideTile.m_Tile = ruleTile;
            overrideTile.m_Sprites.Clear();
            overrideTile.m_GameObjects.Clear();
            var mappings = new List<KeyValuePair<Sprite, Sprite>>(AtlasSpriteCount);
            for (int index = 0; index < AtlasSpriteCount; index++)
            {
                mappings.Add(new KeyValuePair<Sprite, Sprite>(baseSprites[index], themeSprites[index]));
            }
            overrideTile.ApplyOverrides(mappings);
            overrideTile.Override();
            EditorUtility.SetDirty(overrideTile);
            if (overrideTile.m_InstanceTile != null)
            {
                EditorUtility.SetDirty(overrideTile.m_InstanceTile);
            }
            return overrideTile;
        }

        private static List<Tile> CreateOrUpdateManualFeatures(
            string themeName,
            IReadOnlyList<Sprite> sprites)
        {
            var tiles = new List<Tile>(FeatureSpriteIndices.Length);
            for (int index = 0; index < FeatureSpriteIndices.Length; index++)
            {
                string path = FeatureTilePath(themeName, index);
                Tile tile = AssetDatabase.LoadAssetAtPath<Tile>(path);
                if (tile == null)
                {
                    UnityEngine.Object existing = AssetDatabase.LoadMainAssetAtPath(path);
                    Require(existing == null, $"A non-Tile asset blocks generated feature path: {path}");
                    tile = ScriptableObject.CreateInstance<Tile>();
                    tile.name = $"{themeName}_CompactRoad_Feature_{index + 1:00}";
                    AssetDatabase.CreateAsset(tile, path);
                }

                tile.sprite = sprites[FeatureSpriteIndices[index]];
                tile.color = Color.white;
                tile.transform = Matrix4x4.identity;
                tile.gameObject = null;
                tile.flags = TileFlags.LockAll;
                tile.colliderType = Tile.ColliderType.Sprite;
                EditorUtility.SetDirty(tile);
                tiles.Add(tile);
            }

            return tiles;
        }

        private static void CreateOrUpdatePalette(
            CompactRoadConnectedRuleTile ruleTile,
            IReadOnlyList<RuleOverrideTile> overrideTiles,
            IReadOnlyList<List<Tile>> featureRows)
        {
            Require(overrideTiles.Count == Themes.Length, "Palette theme brush count changed.");
            Require(featureRows.Count == Themes.Length + 1, "Palette feature row count changed.");
            Require(
                featureRows.All(row => row != null && row.Count == FeatureSpriteIndices.Length),
                "Every compact-road Palette row must contain four source features.");
            GameObject palette = AssetDatabase.LoadAssetAtPath<GameObject>(PalettePath);
            if (palette == null)
            {
                palette = GridPaletteUtility.CreateNewPalette(
                    PaletteFolder,
                    PaletteName,
                    GridLayout.CellLayout.Rectangle,
                    GridPalette.CellSizing.Manual,
                    Vector3.one,
                    GridLayout.CellSwizzle.XYZ);
            }

            Require(palette != null, "Could not create the compact-road Tile Palette.");
            Require(
                string.Equals(
                    AssetDatabase.GetAssetPath(palette),
                    PalettePath,
                    StringComparison.OrdinalIgnoreCase),
                $"Palette was created at an unexpected path: {AssetDatabase.GetAssetPath(palette)}");

            GameObject contents = PrefabUtility.LoadPrefabContents(PalettePath);
            try
            {
                Tilemap tilemap = contents.GetComponentInChildren<Tilemap>(true);
                Require(tilemap != null, "The compact-road Palette prefab has no Tilemap.");
                tilemap.ClearAllTiles();
                tilemap.SetTile(PaletteBrushPosition(0), ruleTile);
                for (int featureIndex = 0; featureIndex < FeatureSpriteIndices.Length; featureIndex++)
                {
                    tilemap.SetTile(
                        PaletteFeaturePosition(0, featureIndex),
                        featureRows[0][featureIndex]);
                }
                for (int index = 0; index < overrideTiles.Count; index++)
                {
                    int row = index + 1;
                    tilemap.SetTile(PaletteBrushPosition(row), overrideTiles[index]);
                    for (int featureIndex = 0; featureIndex < FeatureSpriteIndices.Length; featureIndex++)
                    {
                        tilemap.SetTile(
                            PaletteFeaturePosition(row, featureIndex),
                            featureRows[row][featureIndex]);
                    }
                }
                tilemap.CompressBounds();
                EditorUtility.SetDirty(tilemap);
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(contents, PalettePath);
                Require(saved != null, "Could not save the compact-road Palette prefab.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        private static void ValidateLiveRuleSelection(
            TileBase tileBrush,
            IReadOnlyList<int> canonicalMasks,
            IReadOnlyList<Sprite> sprites)
        {
            Scene previewScene = EditorSceneManager.NewPreviewScene();
            GameObject root = new GameObject("__CompactRoadRuleValidation")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            SceneManager.MoveGameObjectToScene(root, previewScene);
            GameObject mapObject = new GameObject("Tilemap");
            mapObject.hideFlags = HideFlags.HideAndDontSave;
            mapObject.transform.SetParent(root.transform, false);
            root.AddComponent<Grid>();
            Tilemap tilemap = mapObject.AddComponent<Tilemap>();
            mapObject.AddComponent<TilemapRenderer>();

            try
            {
                for (int rawMask = 0; rawMask < 256; rawMask++)
                {
                    tilemap.ClearAllTiles();
                    tilemap.SetTile(Vector3Int.zero, tileBrush);
                    for (int i = 0; i < NeighborBits.Length; i++)
                    {
                        if (Has(rawMask, NeighborBits[i]))
                        {
                            tilemap.SetTile(NeighborPositions[i], tileBrush);
                        }
                    }

                    tilemap.RefreshAllTiles();
                    int normalized = NormalizeMask(rawMask);
                    int expectedIndex = IndexOfMask(canonicalMasks, normalized);
                    Require(expectedIndex >= 0, $"Raw mask {rawMask} normalized to an unknown mask.");
                    Sprite actual = tilemap.GetSprite(Vector3Int.zero);
                    if (normalized == 255)
                    {
                        Require(
                            actual == sprites[expectedIndex] ||
                            actual == sprites[RuleSpriteCount] ||
                            actual == sprites[RuleSpriteCount + 1] ||
                            actual == sprites[RuleSpriteCount + 2],
                            $"Live RuleTile random fill selection failed for raw mask {rawMask}.");
                    }
                    else
                    {
                        Require(
                            actual == sprites[expectedIndex],
                            $"Live RuleTile selection failed for raw mask {rawMask}, normalized {normalized}.");
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                EditorSceneManager.ClosePreviewScene(previewScene);
            }
        }

        private static List<Sprite> ValidateAtlasAsset(string atlasPath)
        {
            Require(File.Exists(ProjectAbsolutePath(atlasPath)), $"Atlas is missing: {atlasPath}");
            Texture2D atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(atlasPath);
            Require(atlas != null, $"Atlas was not imported as a Texture2D: {atlasPath}");
            Require(
                atlas.width == AtlasColumns * CellSize && atlas.height == AtlasRows * CellSize,
                $"Atlas {atlasPath} is {atlas.width}x{atlas.height}, expected 128x128.");

            TextureImporter importer = AssetImporter.GetAtPath(atlasPath) as TextureImporter;
            Require(importer != null, $"TextureImporter is missing: {atlasPath}");
            Require(importer.textureType == TextureImporterType.Sprite, $"Atlas is not a Sprite texture: {atlasPath}");
            Require(importer.spriteImportMode == SpriteImportMode.Multiple, $"Atlas is not sliced as Multiple: {atlasPath}");
            Require(Mathf.Approximately(importer.spritePixelsPerUnit, CellSize), $"Atlas PPU is not 16: {atlasPath}");
            Require(importer.filterMode == FilterMode.Point, $"Atlas filter mode is not Point: {atlasPath}");
            Require(!importer.mipmapEnabled, $"Atlas mipmaps must be disabled: {atlasPath}");
            Require(
                importer.alphaSource == TextureImporterAlphaSource.FromInput,
                $"Atlas does not read alpha from its PNG: {atlasPath}");
            Require(importer.alphaIsTransparency, $"Atlas alpha-is-transparency is disabled: {atlasPath}");
            var textureSettings = new TextureImporterSettings();
            importer.ReadTextureSettings(textureSettings);
            Require(
                textureSettings.spriteGenerateFallbackPhysicsShape,
                $"Atlas fallback physics shapes are disabled: {atlasPath}");
            Require(
                importer.textureCompression == TextureImporterCompression.Uncompressed,
                $"Atlas compression must be disabled: {atlasPath}");
            Require(importer.wrapMode == TextureWrapMode.Clamp, $"Atlas wrap mode is not Clamp: {atlasPath}");
            string atlasName = Path.GetFileNameWithoutExtension(atlasPath);
            Require(
                AtlasSpriteLayoutMatches(importer.spritesheet, atlasName),
                $"Atlas sprite metadata is not the exact deterministic 8x8 grid: {atlasPath}");

            List<Sprite> sprites = LoadOrderedSprites(atlasPath);
            Require(sprites.Count == AtlasSpriteCount, $"Expected 64 sprites in {atlasPath}, got {sprites.Count}.");
            for (int index = 0; index < sprites.Count; index++)
            {
                Sprite sprite = sprites[index];
                string expectedName = $"{atlasName}_{index + 1:00}";
                int expectedX = index % AtlasColumns * CellSize;
                int rowFromTop = index / AtlasColumns;
                int expectedY = (AtlasRows - 1 - rowFromTop) * CellSize;
                Require(
                    string.Equals(sprite.name, expectedName, StringComparison.Ordinal),
                    $"Sprite {index} in {atlasPath} is named {sprite.name}, expected {expectedName}.");
                Require(
                    Mathf.Approximately(sprite.rect.x, expectedX) &&
                    Mathf.Approximately(sprite.rect.y, expectedY) &&
                    Mathf.Approximately(sprite.rect.width, CellSize) &&
                    Mathf.Approximately(sprite.rect.height, CellSize),
                    $"Sprite {sprite.name} has the wrong 16x16 grid rect.");
                Require(
                    Mathf.Approximately(sprite.pixelsPerUnit, CellSize),
                    $"Sprite {sprite.name} is not PPU 16.");
                Require(
                    Vector2.Distance(sprite.pivot, new Vector2(CellSize * 0.5f, CellSize * 0.5f)) < 0.01f,
                    $"Sprite {sprite.name} does not use a centered pivot.");
            }

            HashSet<Color32> colors = ReadPngColors(atlasPath);
            Require(colors.Count <= 16, $"Atlas {atlasPath} uses {colors.Count} colors; expected at most 16.");
            Require(
                colors.All(color => color.a == 0 || color.a == 255),
                $"Atlas contains antialiased or semitransparent pixels: {atlasPath}");
            return sprites;
        }

        private static List<Tile> ValidateManualFeatures(
            string themeName,
            IReadOnlyList<Sprite> sprites)
        {
            var tiles = new List<Tile>(FeatureSpriteIndices.Length);
            for (int index = 0; index < FeatureSpriteIndices.Length; index++)
            {
                string path = FeatureTilePath(themeName, index);
                Tile tile = AssetDatabase.LoadAssetAtPath<Tile>(path);
                Require(tile != null, $"Manual feature tile is missing: {path}");
                Require(
                    tile.sprite == sprites[FeatureSpriteIndices[index]],
                    $"{themeName} feature tile {index} uses the wrong sprite.");
                Require(
                    tile.colliderType == Tile.ColliderType.Sprite,
                    $"{themeName} feature tile {index} collider is not Sprite.");
                Require(
                    tile.sprite.GetPhysicsShapeCount() > 0,
                    $"{themeName} feature tile {index} has no generated physics shape.");
                Require(tile.gameObject == null, $"{themeName} feature tile {index} has a GameObject.");
                Require(tile.color == Color.white, $"{themeName} feature tile {index} tint changed.");
                Require(
                    tile.transform == Matrix4x4.identity,
                    $"{themeName} feature tile {index} transform changed.");
                Require(tile.flags == TileFlags.LockAll, $"{themeName} feature tile {index} flags changed.");
                tiles.Add(tile);
            }

            return tiles;
        }

        private static void ValidateThemeOverride(
            ThemeDefinition theme,
            RuleOverrideTile overrideTile,
            CompactRoadConnectedRuleTile master,
            IReadOnlyList<Sprite> baseSprites,
            IReadOnlyList<Sprite> themeSprites)
        {
            Require(overrideTile != null, $"Theme brush is missing: {ThemeRuleOverridePath(theme)}");
            Require(overrideTile.m_Tile == master, $"{theme.Name} does not override the compact-road master.");
            Require(overrideTile.m_InstanceTile != null, $"{theme.Name} has no generated instance tile.");
            CompactRoadConnectedRuleTile instance = overrideTile.m_InstanceTile as CompactRoadConnectedRuleTile;
            Require(instance != null, $"{theme.Name} instance is not a CompactRoadConnectedRuleTile.");
            Require(
                string.Equals(instance.ConnectionGroup, ConnectionGroup, StringComparison.Ordinal),
                $"{theme.Name} connection group changed.");
            Require(
                instance.m_DefaultColliderType == master.m_DefaultColliderType,
                $"{theme.Name} default collider diverged from the master.");
            Require(
                instance.m_DefaultGameObject == master.m_DefaultGameObject,
                $"{theme.Name} default GameObject diverged from the master.");
            int defaultIndex = IndexOfSprite(baseSprites, master.m_DefaultSprite);
            Require(defaultIndex >= 0, "Master default sprite is not in the base atlas.");
            Require(
                instance.m_DefaultSprite == themeSprites[defaultIndex],
                $"{theme.Name} default sprite override is incorrect.");
            Require(
                overrideTile.m_Sprites.Count == AtlasSpriteCount,
                $"{theme.Name} must keep 64 deterministic sprite mappings.");
            for (int index = 0; index < AtlasSpriteCount; index++)
            {
                Require(
                    overrideTile[baseSprites[index]] == themeSprites[index],
                    $"{theme.Name} sprite override {index} is incorrect.");
            }

            Require(instance.m_TilingRules.Count == RuleSpriteCount, $"{theme.Name} instance does not have 47 rules.");
            for (int index = 0; index < RuleSpriteCount; index++)
            {
                RuleTile.TilingRule rule = instance.m_TilingRules[index];
                RuleTile.TilingRule masterRule = master.m_TilingRules[index];
                Require(rule.m_Id == masterRule.m_Id, $"{theme.Name} rule {index} ID changed.");
                Require(rule.m_Output == masterRule.m_Output, $"{theme.Name} rule {index} output changed.");
                Require(
                    rule.m_ColliderType == masterRule.m_ColliderType,
                    $"{theme.Name} rule {index} collider changed.");
                Require(
                    rule.m_RuleTransform == masterRule.m_RuleTransform &&
                    rule.m_RandomTransform == masterRule.m_RandomTransform,
                    $"{theme.Name} rule {index} transform metadata changed.");
                Require(
                    Mathf.Approximately(rule.m_PerlinScale, masterRule.m_PerlinScale),
                    $"{theme.Name} rule {index} Perlin scale changed.");
                Require(rule.m_GameObject == masterRule.m_GameObject, $"{theme.Name} rule {index} GameObject changed.");
                Require(
                    rule.m_Neighbors.SequenceEqual(masterRule.m_Neighbors),
                    $"{theme.Name} rule {index} neighbor conditions changed.");
                Require(
                    rule.m_NeighborPositions.SequenceEqual(masterRule.m_NeighborPositions),
                    $"{theme.Name} rule {index} neighbor positions changed.");
                Require(rule.m_Sprites[0] == themeSprites[index], $"{theme.Name} rule {index} uses the wrong sprite.");
                if (index == RuleSpriteCount - 1)
                {
                    Require(rule.m_Sprites.Length == 4, $"{theme.Name} filled rule lost its variants.");
                    for (int variant = 1; variant < 4; variant++)
                    {
                        Require(
                            rule.m_Sprites[variant] == themeSprites[RuleSpriteCount + variant - 1],
                            $"{theme.Name} filled variant {variant} is incorrect.");
                    }
                }
            }
        }

        private static void ValidateMixedThemeConnections(
            CompactRoadConnectedRuleTile master,
            IReadOnlyList<RuleOverrideTile> overrideTiles,
            IReadOnlyList<int> canonicalMasks,
            IReadOnlyList<Sprite> baseSprites)
        {
            int filledIndex = IndexOfMask(canonicalMasks, 255);
            Require(filledIndex >= 0, "The fully surrounded terrain mask is missing.");
            var brushes = new List<TileBase>(overrideTiles.Count + 1) { master };
            brushes.AddRange(overrideTiles);

            Scene previewScene = EditorSceneManager.NewPreviewScene();
            GameObject root = new GameObject("__CompactRoadMixedThemeValidation")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            SceneManager.MoveGameObjectToScene(root, previewScene);
            GameObject mapObject = new GameObject("Tilemap")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            mapObject.transform.SetParent(root.transform, false);
            root.AddComponent<Grid>();
            Tilemap tilemap = mapObject.AddComponent<Tilemap>();
            mapObject.AddComponent<TilemapRenderer>();

            try
            {
                for (int centerIndex = 0; centerIndex < brushes.Count; centerIndex++)
                {
                    tilemap.ClearAllTiles();
                    tilemap.SetTile(Vector3Int.zero, brushes[centerIndex]);
                    for (int neighborIndex = 0; neighborIndex < NeighborPositions.Length; neighborIndex++)
                    {
                        int brushIndex = (centerIndex + neighborIndex + 1) % brushes.Count;
                        tilemap.SetTile(NeighborPositions[neighborIndex], brushes[brushIndex]);
                    }
                    tilemap.RefreshAllTiles();

                    IReadOnlyList<Sprite> expectedSprites = centerIndex == 0
                        ? baseSprites
                        : LoadOrderedSprites(ThemeAtlasPath(Themes[centerIndex - 1]));
                    Sprite actual = tilemap.GetSprite(Vector3Int.zero);
                    Require(
                        actual == expectedSprites[filledIndex] ||
                        actual == expectedSprites[RuleSpriteCount] ||
                        actual == expectedSprites[RuleSpriteCount + 1] ||
                        actual == expectedSprites[RuleSpriteCount + 2],
                        $"Mixed-theme connection failed for brush {centerIndex}.");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                EditorSceneManager.ClosePreviewScene(previewScene);
            }
        }

        private static List<Sprite> LoadOrderedSprites(string atlasPath)
        {
            var sprites = AssetDatabase.LoadAllAssetsAtPath(atlasPath)
                .OfType<Sprite>()
                .OrderBy(sprite => sprite.name, StringComparer.Ordinal)
                .ToList();
            return sprites;
        }

        private static List<int> BuildCanonicalMasks()
        {
            var masks = new SortedSet<int>();
            for (int rawMask = 0; rawMask < 256; rawMask++)
            {
                masks.Add(NormalizeMask(rawMask));
            }

            return masks.ToList();
        }

        private static int NormalizeMask(int rawMask)
        {
            int normalized = rawMask & (North | East | South | West);
            if (Has(rawMask, NorthEast) && Has(rawMask, North) && Has(rawMask, East))
            {
                normalized |= NorthEast;
            }
            if (Has(rawMask, SouthEast) && Has(rawMask, South) && Has(rawMask, East))
            {
                normalized |= SouthEast;
            }
            if (Has(rawMask, SouthWest) && Has(rawMask, South) && Has(rawMask, West))
            {
                normalized |= SouthWest;
            }
            if (Has(rawMask, NorthWest) && Has(rawMask, North) && Has(rawMask, West))
            {
                normalized |= NorthWest;
            }

            return normalized;
        }

        private static int GetRuleCondition(int mask, int bit)
        {
            if (bit == NorthEast && !(Has(mask, North) && Has(mask, East)) ||
                bit == SouthEast && !(Has(mask, South) && Has(mask, East)) ||
                bit == SouthWest && !(Has(mask, South) && Has(mask, West)) ||
                bit == NorthWest && !(Has(mask, North) && Has(mask, West)))
            {
                return 0;
            }

            return Has(mask, bit)
                ? RuleTile.TilingRuleOutput.Neighbor.This
                : RuleTile.TilingRuleOutput.Neighbor.NotThis;
        }

        private static void WriteUsagePreview(
            string assetPath,
            IReadOnlyList<int> canonicalMasks,
            Color32[] atlasPixels)
        {
            int mapWidth = UsagePattern[0].Length;
            int mapHeight = UsagePattern.Length;
            int nativeWidth = mapWidth * CellSize;
            int nativeHeight = mapHeight * CellSize;
            var native = Enumerable.Repeat(Transparent, nativeWidth * nativeHeight).ToArray();

            bool IsFilled(int x, int y)
            {
                if (x < 0 || x >= mapWidth || y < 0 || y >= mapHeight)
                {
                    return false;
                }

                int rowFromTop = mapHeight - 1 - y;
                return UsagePattern[rowFromTop][x] == '#';
            }

            for (int y = 0; y < mapHeight; y++)
            {
                for (int x = 0; x < mapWidth; x++)
                {
                    if (!IsFilled(x, y))
                    {
                        continue;
                    }

                    int rawMask = 0;
                    if (IsFilled(x, y + 1)) rawMask |= North;
                    if (IsFilled(x + 1, y + 1)) rawMask |= NorthEast;
                    if (IsFilled(x + 1, y)) rawMask |= East;
                    if (IsFilled(x + 1, y - 1)) rawMask |= SouthEast;
                    if (IsFilled(x, y - 1)) rawMask |= South;
                    if (IsFilled(x - 1, y - 1)) rawMask |= SouthWest;
                    if (IsFilled(x - 1, y)) rawMask |= West;
                    if (IsFilled(x - 1, y + 1)) rawMask |= NorthWest;

                    int normalized = NormalizeMask(rawMask);
                    int tileIndex = IndexOfMask(canonicalMasks, normalized);
                    if (normalized == 255)
                    {
                        int variant = (x * 7 + y * 11) & 3;
                        if (variant > 0)
                        {
                            tileIndex = RuleSpriteCount + variant - 1;
                        }
                    }
                    BlitAtlasCell(
                        atlasPixels,
                        AtlasColumns * CellSize,
                        native,
                        nativeWidth,
                        x,
                        y,
                        tileIndex);
                }
            }

            WriteNearestPreview(assetPath, nativeWidth, nativeHeight, native, PreviewScale);
        }

        private static void WriteAllMasksPreview(
            string assetPath,
            IReadOnlyList<int> canonicalMasks,
            Color32[] atlasPixels)
        {
            const int patchColumns = 8;
            const int patchRows = 6;
            const int patchCells = 4;
            int nativeWidth = patchColumns * patchCells * CellSize;
            int nativeHeight = patchRows * patchCells * CellSize;
            var native = Enumerable.Repeat(Transparent, nativeWidth * nativeHeight).ToArray();

            for (int patchIndex = 0; patchIndex < canonicalMasks.Count; patchIndex++)
            {
                int mask = canonicalMasks[patchIndex];
                int patchX = (patchIndex % patchColumns) * patchCells;
                int rowFromTop = patchIndex / patchColumns;
                int patchY = (patchRows - 1 - rowFromTop) * patchCells;

                bool IsOccupied(int x, int y)
                {
                    if (x == 0 && y == 0) return true;
                    for (int neighborIndex = 0; neighborIndex < NeighborPositions.Length; neighborIndex++)
                    {
                        Vector3Int position = NeighborPositions[neighborIndex];
                        if (position.x == x && position.y == y)
                        {
                            return Has(mask, NeighborBits[neighborIndex]);
                        }
                    }
                    return false;
                }

                for (int y = -1; y <= 1; y++)
                {
                    for (int x = -1; x <= 1; x++)
                    {
                        if (!IsOccupied(x, y))
                        {
                            continue;
                        }

                        int rawMask = 0;
                        for (int neighborIndex = 0; neighborIndex < NeighborPositions.Length; neighborIndex++)
                        {
                            Vector3Int offset = NeighborPositions[neighborIndex];
                            if (IsOccupied(x + offset.x, y + offset.y))
                            {
                                rawMask |= NeighborBits[neighborIndex];
                            }
                        }

                        int normalized = NormalizeMask(rawMask);
                        int tileIndex = IndexOfMask(canonicalMasks, normalized);
                        if (normalized == 255)
                        {
                            int variant = (patchIndex + x * 3 + y * 5) & 3;
                            if (variant > 0)
                            {
                                tileIndex = RuleSpriteCount + variant - 1;
                            }
                        }

                        BlitAtlasCell(
                            atlasPixels,
                            AtlasColumns * CellSize,
                            native,
                            nativeWidth,
                            patchX + x + 1,
                            patchY + y + 1,
                            tileIndex);
                    }
                }
            }

            WriteNearestPreview(assetPath, nativeWidth, nativeHeight, native, 2);
        }

        private static void WriteThemeCatalog(
            string assetPath,
            IReadOnlyDictionary<string, Color32[]> themePixels)
        {
            const int catalogColumns = 4;
            const int catalogRows = 3;
            int atlasWidth = AtlasColumns * CellSize;
            int atlasHeight = AtlasRows * CellSize;
            int nativeWidth = catalogColumns * atlasWidth;
            int nativeHeight = catalogRows * atlasHeight;
            var native = Enumerable.Repeat(Transparent, nativeWidth * nativeHeight).ToArray();

            for (int index = 0; index < Themes.Length; index++)
            {
                ThemeDefinition theme = Themes[index];
                Color32[] source = themePixels[theme.Name];
                int destinationX = (index % catalogColumns) * atlasWidth;
                int rowFromTop = index / catalogColumns;
                int destinationY = (catalogRows - 1 - rowFromTop) * atlasHeight;
                for (int y = 0; y < atlasHeight; y++)
                for (int x = 0; x < atlasWidth; x++)
                    native[(destinationY + y) * nativeWidth + destinationX + x] =
                        source[y * atlasWidth + x];
            }

            WriteNearestPreview(assetPath, nativeWidth, nativeHeight, native, 2);
        }

        private static Color32[] RemapAtlas(Color32[] source, ThemeDefinition theme)
        {
            Require(theme.Colors.Length == BasePalette.Length, $"{theme.Name} palette size changed.");
            var mapping = new Dictionary<Color32, Color32>();
            for (int index = 0; index < BasePalette.Length; index++)
            {
                mapping[BasePalette[index]] = theme.Colors[index];
            }

            var remapped = new Color32[source.Length];
            for (int index = 0; index < source.Length; index++)
            {
                Color32 color = source[index];
                remapped[index] = color.a == 0
                    ? Transparent
                    : mapping.TryGetValue(color, out Color32 replacement)
                        ? replacement
                        : color;
            }
            return remapped;
        }

        private static Color32[] BuildThemeAtlas(
            Color32[] source,
            ThemeDefinition theme,
            IReadOnlyList<int> canonicalMasks)
        {
            Require(
                File.Exists(ProjectAbsolutePath(theme.SourceAtlasPath)),
                $"Source block sheet is missing: {theme.SourceAtlasPath}");
            Color32[] remapped = RemapAtlas(source, theme);
            Color32[][] sourcePatterns = ReadSourceBlockPatterns(theme.SourceAtlasPath);

            for (int tileIndex = 0; tileIndex < AtlasSpriteCount; tileIndex++)
            {
                Color32[] tile = ExtractAtlasCell(remapped, tileIndex);
                int mask = tileIndex < canonicalMasks.Count ? canonicalMasks[tileIndex] : 255;
                int sourceCell;
                if (tileIndex >= RuleSpriteCount)
                {
                    sourceCell = (tileIndex - RuleSpriteCount) % 16;
                }
                else if (!Has(mask, North))
                {
                    sourceCell = tileIndex & 3;
                }
                else if (!Has(mask, West) || !Has(mask, East))
                {
                    sourceCell = 8 + (tileIndex & 3);
                }
                else
                {
                    sourceCell = 4 + (tileIndex & 3);
                }

                ApplySourceMaterial(tile, sourcePatterns[sourceCell], theme);
                if (FeatureSpriteIndices.Contains(tileIndex))
                {
                    ApplySourceFeature(tile, sourcePatterns[sourceCell], theme);
                }

                tile = SnapToLogicalGrid(tile);
                BlitTile(
                    remapped,
                    AtlasColumns * CellSize,
                    AtlasRows * CellSize,
                    tileIndex,
                    tile);
            }

            return remapped;
        }

        private static Color32[][] ReadSourceBlockPatterns(string assetPath)
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            Sprite[] sprites = assets
                .OfType<Sprite>()
                .OrderBy(sprite => ParseTrailingNumber(sprite.name))
                .ThenBy(sprite => sprite.name, StringComparer.Ordinal)
                .ToArray();
            Require(sprites.Length == 16, $"Source sheet must contain 16 sprites: {assetPath}");
            string sourceName = Path.GetFileNameWithoutExtension(assetPath);
            for (int index = 0; index < sprites.Length; index++)
            {
                Require(
                    string.Equals(
                        sprites[index].name,
                        $"{sourceName}_{index + 1:00}",
                        StringComparison.Ordinal),
                    $"Source sprite ordering/name changed at cell {index + 1}: {assetPath}");
            }

            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                Require(
                    ImageConversion.LoadImage(
                        texture,
                        File.ReadAllBytes(ProjectAbsolutePath(assetPath)),
                        false),
                    $"Could not decode source block sheet: {assetPath}");
                Color32[] sourcePixels = texture.GetPixels32();
                var patterns = new Color32[16][];
                for (int index = 0; index < patterns.Length; index++)
                {
                    patterns[index] = ResampleSourceSprite(
                        sourcePixels,
                        texture.width,
                        texture.height,
                        sprites[index].rect);
                }

                return patterns;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static Color32[] ResampleSourceSprite(
            Color32[] sourcePixels,
            int sourceWidth,
            int sourceHeight,
            Rect spriteRect)
        {
            int rectX = Mathf.Clamp(Mathf.RoundToInt(spriteRect.x), 0, sourceWidth - 1);
            int rectY = Mathf.Clamp(Mathf.RoundToInt(spriteRect.y), 0, sourceHeight - 1);
            int rectWidth = Mathf.Clamp(Mathf.RoundToInt(spriteRect.width), 1, sourceWidth - rectX);
            int rectHeight = Mathf.Clamp(Mathf.RoundToInt(spriteRect.height), 1, sourceHeight - rectY);
            int minX = rectX + rectWidth;
            int minY = rectY + rectHeight;
            int maxX = rectX - 1;
            int maxY = rectY - 1;
            for (int y = rectY; y < rectY + rectHeight; y++)
            for (int x = rectX; x < rectX + rectWidth; x++)
            {
                if (sourcePixels[y * sourceWidth + x].a <= 16)
                {
                    continue;
                }

                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }

            if (maxX < minX || maxY < minY)
            {
                minX = rectX;
                minY = rectY;
                maxX = rectX + rectWidth - 1;
                maxY = rectY + rectHeight - 1;
            }

            int trimmedWidth = maxX - minX + 1;
            int trimmedHeight = maxY - minY + 1;
            var logical = new Color32[LogicalCellSize * LogicalCellSize];
            for (int targetY = 0; targetY < LogicalCellSize; targetY++)
            {
                int sourceY0 = minY + Mathf.FloorToInt(targetY * trimmedHeight / (float)LogicalCellSize);
                int sourceY1 = minY + Mathf.CeilToInt((targetY + 1) * trimmedHeight / (float)LogicalCellSize);
                sourceY1 = Math.Max(sourceY0 + 1, Math.Min(sourceY1, maxY + 1));
                for (int targetX = 0; targetX < LogicalCellSize; targetX++)
                {
                    int sourceX0 = minX + Mathf.FloorToInt(targetX * trimmedWidth / (float)LogicalCellSize);
                    int sourceX1 = minX + Mathf.CeilToInt((targetX + 1) * trimmedWidth / (float)LogicalCellSize);
                    sourceX1 = Math.Max(sourceX0 + 1, Math.Min(sourceX1, maxX + 1));
                    long alpha = 0;
                    long red = 0;
                    long green = 0;
                    long blue = 0;
                    int samples = 0;
                    for (int y = sourceY0; y < sourceY1; y++)
                    for (int x = sourceX0; x < sourceX1; x++)
                    {
                        Color32 color = sourcePixels[y * sourceWidth + x];
                        alpha += color.a;
                        red += color.r * color.a;
                        green += color.g * color.a;
                        blue += color.b * color.a;
                        samples++;
                    }

                    long averageAlpha = samples > 0 ? alpha / samples : 0;
                    logical[targetY * LogicalCellSize + targetX] =
                        averageAlpha <= 16 || alpha == 0
                            ? Transparent
                            : new Color32(
                                (byte)Mathf.Clamp((int)(red / alpha), 0, 255),
                                (byte)Mathf.Clamp((int)(green / alpha), 0, 255),
                                (byte)Mathf.Clamp((int)(blue / alpha), 0, 255),
                                255);
                }
            }

            var output = new Color32[CellSize * CellSize];
            int scale = CellSize / LogicalCellSize;
            for (int y = 0; y < CellSize; y++)
            for (int x = 0; x < CellSize; x++)
                output[y * CellSize + x] =
                    logical[(y / scale) * LogicalCellSize + x / scale];
            return output;
        }

        private static Color32[] ExtractAtlasCell(Color32[] atlas, int tileIndex)
        {
            var tile = new Color32[CellSize * CellSize];
            int column = tileIndex % AtlasColumns;
            int rowFromTop = tileIndex / AtlasColumns;
            int sourceX = column * CellSize;
            int sourceY = (AtlasRows - 1 - rowFromTop) * CellSize;
            int atlasWidth = AtlasColumns * CellSize;
            for (int y = 0; y < CellSize; y++)
            for (int x = 0; x < CellSize; x++)
                tile[y * CellSize + x] = atlas[(sourceY + y) * atlasWidth + sourceX + x];
            return tile;
        }

        private static void ApplySourceMaterial(
            Color32[] tile,
            Color32[] sourcePattern,
            ThemeDefinition theme)
        {
            Color32 dark = theme.Colors[1];
            Color32 middle = theme.Colors[2];
            Color32 light = theme.Colors[3];
            for (int index = 0; index < tile.Length; index++)
            {
                Color32 current = tile[index];
                Color32 sample = sourcePattern[index];
                if (sample.a == 0 ||
                    !(current.Equals(dark) || current.Equals(middle) || current.Equals(light)))
                {
                    continue;
                }

                tile[index] = QuantizeThemeColor(sample, theme, false);
            }
        }

        private static void ApplySourceFeature(
            Color32[] tile,
            Color32[] sourcePattern,
            ThemeDefinition theme)
        {
            Array.Fill(tile, Transparent);
            for (int index = 0; index < tile.Length; index++)
            {
                Color32 sample = sourcePattern[index];
                if (sample.a > 16)
                {
                    tile[index] = QuantizeThemeColor(sample, theme, true);
                }
            }
        }

        private static Color32 QuantizeThemeColor(
            Color32 sample,
            ThemeDefinition theme,
            bool includeOutline)
        {
            int firstIndex = includeOutline ? 0 : 1;
            int nearestIndex = firstIndex;
            int nearestDistance = int.MaxValue;
            for (int index = firstIndex; index < theme.Colors.Length; index++)
            {
                Color32 candidate = theme.Colors[index];
                int red = sample.r - candidate.r;
                int green = sample.g - candidate.g;
                int blue = sample.b - candidate.b;
                int distance = red * red + green * green + blue * blue;
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearestIndex = index;
                }
            }

            return theme.Colors[nearestIndex];
        }

        private static Color32[] SnapToLogicalGrid(Color32[] tile)
        {
            Require(tile.Length == CellSize * CellSize, "Logical-grid source tile has the wrong size.");
            int scale = CellSize / LogicalCellSize;
            var output = new Color32[tile.Length];
            for (int logicalY = 0; logicalY < LogicalCellSize; logicalY++)
            for (int logicalX = 0; logicalX < LogicalCellSize; logicalX++)
            {
                Color32 sample = tile[
                    Math.Min(CellSize - 1, logicalY * scale + scale / 2) * CellSize +
                    Math.Min(CellSize - 1, logicalX * scale + scale / 2)];
                for (int offsetY = 0; offsetY < scale; offsetY++)
                for (int offsetX = 0; offsetX < scale; offsetX++)
                    output[(logicalY * scale + offsetY) * CellSize + logicalX * scale + offsetX] = sample;
            }

            return output;
        }

        private static void WriteNearestPreview(
            string assetPath,
            int width,
            int height,
            Color32[] source,
            int scale)
        {
            int outputWidth = width * scale;
            int outputHeight = height * scale;
            var output = new Color32[outputWidth * outputHeight];
            for (int y = 0; y < outputHeight; y++)
            {
                int sourceY = y / scale;
                for (int x = 0; x < outputWidth; x++)
                {
                    output[y * outputWidth + x] = source[sourceY * width + x / scale];
                }
            }

            WritePng(assetPath, outputWidth, outputHeight, output);
        }

        private static void WritePng(string assetPath, int width, int height, Color32[] pixels)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                byte[] encoded = texture.EncodeToPNG();
                string absolutePath = ProjectAbsolutePath(assetPath);
                if (!File.Exists(absolutePath) || !File.ReadAllBytes(absolutePath).SequenceEqual(encoded))
                {
                    File.WriteAllBytes(absolutePath, encoded);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static void ConfigureAtlasImporter(string assetPath)
        {
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            Require(importer != null, $"Generated atlas has no TextureImporter: {assetPath}");
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit = CellSize;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = false;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.crunchedCompression = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = AtlasColumns * CellSize;

            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteGenerateFallbackPhysicsShape = true;
            importer.SetTextureSettings(settings);

            string atlasName = Path.GetFileNameWithoutExtension(assetPath);
            SpriteMetaData[] current = importer.spritesheet;
            if (!AtlasSpriteLayoutMatches(current, atlasName))
            {
                var metadata = new SpriteMetaData[AtlasSpriteCount];
                for (int index = 0; index < AtlasSpriteCount; index++)
                {
                    int rowFromTop = index / AtlasColumns;
                    int column = index % AtlasColumns;
                    string spriteName = $"{atlasName}_{index + 1:00}";
                    Rect expectedRect = new Rect(
                        column * CellSize,
                        (AtlasRows - 1 - rowFromTop) * CellSize,
                        CellSize,
                        CellSize);
                    metadata[index] = new SpriteMetaData
                    {
                        name = spriteName,
                        rect = expectedRect,
                        alignment = (int)SpriteAlignment.Center,
                        pivot = new Vector2(0.5f, 0.5f),
                        border = Vector4.zero
                    };
                }

                importer.spritesheet = metadata;
            }

            importer.SaveAndReimport();
        }

        private static bool AtlasSpriteLayoutMatches(SpriteMetaData[] metadata, string atlasName)
        {
            if (metadata == null || metadata.Length != AtlasSpriteCount)
            {
                return false;
            }

            for (int index = 0; index < metadata.Length; index++)
            {
                int rowFromTop = index / AtlasColumns;
                int column = index % AtlasColumns;
                Rect expected = new Rect(
                    column * CellSize,
                    (AtlasRows - 1 - rowFromTop) * CellSize,
                    CellSize,
                    CellSize);
                if (!string.Equals(metadata[index].name, $"{atlasName}_{index + 1:00}", StringComparison.Ordinal) ||
                    metadata[index].rect != expected ||
                    metadata[index].alignment != (int)SpriteAlignment.Center ||
                    metadata[index].pivot != new Vector2(0.5f, 0.5f) ||
                    metadata[index].border != Vector4.zero)
                {
                    return false;
                }
            }

            return true;
        }

        private static HashSet<Color32> ReadPngColors(string assetPath)
        {
            return new HashSet<Color32>(ReadPngPixels(assetPath));
        }

        private static Color32[] ReadPngPixels(string assetPath)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                Require(
                    ImageConversion.LoadImage(
                        texture,
                        File.ReadAllBytes(ProjectAbsolutePath(assetPath)),
                        false),
                    $"Could not decode {assetPath} for validation.");
                Require(
                    texture.width == AtlasColumns * CellSize &&
                    texture.height == AtlasRows * CellSize,
                    $"PNG has unexpected dimensions: {assetPath}");
                return texture.GetPixels32();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static void ValidateLogicalPixelGrid(Color32[] atlas, string assetPath)
        {
            int atlasWidth = AtlasColumns * CellSize;
            int scale = CellSize / LogicalCellSize;
            for (int tileIndex = 0; tileIndex < AtlasSpriteCount; tileIndex++)
            {
                int column = tileIndex % AtlasColumns;
                int rowFromTop = tileIndex / AtlasColumns;
                int originX = column * CellSize;
                int originY = (AtlasRows - 1 - rowFromTop) * CellSize;
                for (int logicalY = 0; logicalY < LogicalCellSize; logicalY++)
                for (int logicalX = 0; logicalX < LogicalCellSize; logicalX++)
                {
                    Color32 expected = atlas[
                        (originY + logicalY * scale) * atlasWidth +
                        originX + logicalX * scale];
                    for (int offsetY = 0; offsetY < scale; offsetY++)
                    for (int offsetX = 0; offsetX < scale; offsetX++)
                    {
                        Color32 actual = atlas[
                            (originY + logicalY * scale + offsetY) * atlasWidth +
                            originX + logicalX * scale + offsetX];
                        Require(
                            actual.Equals(expected),
                            $"Atlas is not nearest-neighbor 8x8 logical art: {assetPath}, tile {tileIndex}.");
                    }
                }
            }
        }

        private static void BlitTile(
            Color32[] atlas,
            int atlasWidth,
            int atlasHeight,
            int tileIndex,
            Color32[] tile)
        {
            int column = tileIndex % AtlasColumns;
            int rowFromTop = tileIndex / AtlasColumns;
            int destinationX = column * CellSize;
            int destinationY = atlasHeight - (rowFromTop + 1) * CellSize;
            for (int y = 0; y < CellSize; y++)
            for (int x = 0; x < CellSize; x++)
                atlas[(destinationY + y) * atlasWidth + destinationX + x] =
                    tile[y * CellSize + x];
        }

        private static void BlitAtlasCell(
            Color32[] atlas,
            int atlasWidth,
            Color32[] destination,
            int destinationWidth,
            int destinationCellX,
            int destinationCellY,
            int tileIndex)
        {
            int column = tileIndex % AtlasColumns;
            int rowFromTop = tileIndex / AtlasColumns;
            int sourceX = column * CellSize;
            int sourceY = AtlasRows * CellSize - (rowFromTop + 1) * CellSize;
            int destinationX = destinationCellX * CellSize;
            int destinationY = destinationCellY * CellSize;
            for (int y = 0; y < CellSize; y++)
            for (int x = 0; x < CellSize; x++)
                destination[(destinationY + y) * destinationWidth + destinationX + x] =
                    atlas[(sourceY + y) * atlasWidth + sourceX + x];
        }

        private static void DrawTopLights(Color32[] tile, int seed)
        {
            int offset = 5 + (seed & 1);
            Set(tile, offset, 14, CyanDark);
            Set(tile, offset + 1, 14, CyanLight);
            Set(tile, offset + 2, 14, Cyan);
            Set(tile, offset + 3, 14, CyanDark);
        }

        private static void DrawInteriorWear(Color32[] tile, int seed)
        {
            if ((seed & 3) == 0)
            {
                SetIfAsphalt(tile, 7, 9, Outline);
                SetIfAsphalt(tile, 8, 8, Outline);
                SetIfAsphalt(tile, 8, 7, Outline);
                SetIfAsphalt(tile, 10, 6, AsphaltLight);
            }
            else if ((seed & 3) == 1)
            {
                SetIfAsphalt(tile, 4, 5, AsphaltLight);
                SetIfAsphalt(tile, 11, 10, AsphaltDark);
            }
        }

        private static void DrawInnerCorner(Color32[] tile, Corner corner)
        {
            bool right = corner == Corner.NorthEast || corner == Corner.SouthEast;
            bool top = corner == Corner.NorthWest || corner == Corner.NorthEast;
            int verticalX = right ? 11 : 4;
            int horizontalY = top ? 11 : 4;
            int edgeX = right ? 15 : 0;
            int edgeY = top ? 15 : 0;

            DrawLine(tile, verticalX, horizontalY, verticalX, edgeY, Outline);
            DrawLine(tile, edgeX, horizontalY, verticalX, horizontalY, Outline);
            int innerX = right ? verticalX + 1 : verticalX - 1;
            int innerY = top ? horizontalY + 1 : horizontalY - 1;
            DrawLine(tile, innerX, innerY, innerX, edgeY, SteelLight);
            DrawLine(tile, edgeX, innerY, innerX, innerY, Steel);
            Set(tile, verticalX, horizontalY, CyanDark);
        }

        private static void FixOuterCorners(
            Color32[] tile,
            bool north,
            bool east,
            bool south,
            bool west)
        {
            if (!north && !west) Set(tile, 0, 15, Outline);
            if (!north && !east) Set(tile, 15, 15, Outline);
            if (!south && !west) Set(tile, 0, 0, Outline);
            if (!south && !east) Set(tile, 15, 0, Outline);
        }

        private static void DrawHazardStripes(Color32[] tile, bool vertical)
        {
            FillRect(tile, 1, 1, 14, 14, AsphaltDark);
            if (vertical)
            {
                for (int y = -12; y < 24; y += 6)
                for (int offset = 0; offset < 3; offset++)
                    DrawLine(tile, 2, y + offset, 13, y + 8 + offset, Orange);
            }
            else
            {
                for (int x = -12; x < 24; x += 6)
                for (int offset = 0; offset < 3; offset++)
                    DrawLine(tile, x + offset, 2, x + 8 + offset, 13, Orange);
            }
            DrawFrame(tile, 0, 0, 15, 15, OrangeDark, Outline);
        }

        private static void DrawFrame(
            Color32[] tile,
            int minX,
            int minY,
            int maxX,
            int maxY,
            Color32 inner,
            Color32 outer)
        {
            DrawLine(tile, minX, minY, maxX, minY, outer);
            DrawLine(tile, minX, maxY, maxX, maxY, outer);
            DrawLine(tile, minX, minY, minX, maxY, outer);
            DrawLine(tile, maxX, minY, maxX, maxY, outer);
            if (maxX - minX > 2 && maxY - minY > 2)
            {
                DrawLine(tile, minX + 1, minY + 1, maxX - 1, minY + 1, inner);
                DrawLine(tile, minX + 1, maxY - 1, maxX - 1, maxY - 1, inner);
                DrawLine(tile, minX + 1, minY + 1, minX + 1, maxY - 1, inner);
                DrawLine(tile, maxX - 1, minY + 1, maxX - 1, maxY - 1, inner);
            }
        }

        private static void FillRect(
            Color32[] tile,
            int minX,
            int minY,
            int maxX,
            int maxY,
            Color32 color)
        {
            for (int y = Mathf.Max(0, minY); y <= Mathf.Min(CellSize - 1, maxY); y++)
            for (int x = Mathf.Max(0, minX); x <= Mathf.Min(CellSize - 1, maxX); x++)
                Set(tile, x, y, color);
        }

        private static void DrawHorizontal(Color32[] tile, int y, Color32 color)
        {
            DrawLine(tile, 0, y, CellSize - 1, y, color);
        }

        private static void DrawVertical(Color32[] tile, int x, Color32 color)
        {
            DrawLine(tile, x, 0, x, CellSize - 1, color);
        }

        private static void DrawLine(
            Color32[] tile,
            int x0,
            int y0,
            int x1,
            int y1,
            Color32 color)
        {
            int dx = Mathf.Abs(x1 - x0);
            int sx = x0 < x1 ? 1 : -1;
            int dy = -Mathf.Abs(y1 - y0);
            int sy = y0 < y1 ? 1 : -1;
            int error = dx + dy;
            while (true)
            {
                Set(tile, x0, y0, color);
                if (x0 == x1 && y0 == y1)
                {
                    break;
                }

                int doubled = 2 * error;
                if (doubled >= dy)
                {
                    error += dy;
                    x0 += sx;
                }
                if (doubled <= dx)
                {
                    error += dx;
                    y0 += sy;
                }
            }
        }

        private static void SetIfAsphalt(Color32[] tile, int x, int y, Color32 color)
        {
            Color32 current = tile[y * CellSize + x];
            if (current.Equals(Asphalt) || current.Equals(AsphaltDark) || current.Equals(AsphaltLight))
            {
                Set(tile, x, y, color);
            }
        }

        private static void Set(Color32[] tile, int x, int y, Color32 color)
        {
            if (x >= 0 && x < CellSize && y >= 0 && y < CellSize)
            {
                tile[y * CellSize + x] = color;
            }
        }

        private static GameObject FindLoadedTilemapTarget()
        {
            for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                Scene scene = SceneManager.GetSceneAt(sceneIndex);
                if (!scene.IsValid() || !scene.isLoaded)
                {
                    continue;
                }

                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (Tilemap tilemap in root.GetComponentsInChildren<Tilemap>(true))
                    {
                        if (string.Equals(tilemap.name, TargetTilemapName, StringComparison.Ordinal))
                        {
                            return tilemap.gameObject;
                        }
                    }
                }
            }

            return null;
        }

        private static int CountTiles(Tilemap tilemap)
        {
            return tilemap.GetTilesBlock(tilemap.cellBounds).Count(tile => tile != null);
        }

        private static Vector3Int PaletteBrushPosition(int row)
        {
            return new Vector3Int(0, -row, 0);
        }

        private static Vector3Int PaletteFeaturePosition(int row, int featureIndex)
        {
            return new Vector3Int(featureIndex + 1, -row, 0);
        }

        private static string ThemeArtFolder(ThemeDefinition theme)
        {
            return ThemeFolder + "/" + theme.Name;
        }

        private static string ThemeAtlasPath(ThemeDefinition theme)
        {
            return ThemeArtFolder(theme) + "/" + theme.Name + "_CompactRoad_16.png";
        }

        private static string ThemeAtlasPreviewPath(ThemeDefinition theme)
        {
            return ThemeArtFolder(theme) + "/" + theme.Name + "_CompactRoad_AtlasPreview4x.png";
        }

        private static string ThemeUsagePreviewPath(ThemeDefinition theme)
        {
            return ThemeArtFolder(theme) + "/" + theme.Name + "_CompactRoad_UsagePreview4x.png";
        }

        private static string ThemeRuleOverridePath(ThemeDefinition theme)
        {
            return ThemeDataFolder + "/" + theme.Name + "_CompactRoad_RuleOverrideTile.asset";
        }

        private static string FeatureTilePath(string themeName, int featureIndex)
        {
            return FeatureDataFolder + "/" + themeName +
                   $"_CompactRoad_Feature_{featureIndex + 1:00}.asset";
        }

        private static void EnsureAssetFolder(string folderPath)
        {
            string normalized = folderPath.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(normalized))
            {
                return;
            }

            string absolute = ProjectAbsolutePath(normalized);
            if (Directory.Exists(absolute))
            {
                AssetDatabase.Refresh(
                    ImportAssetOptions.ForceSynchronousImport |
                    ImportAssetOptions.ForceUpdate);
                if (AssetDatabase.IsValidFolder(normalized))
                {
                    return;
                }
            }

            int slash = normalized.LastIndexOf('/');
            Require(slash > 0, $"Invalid asset folder path: {folderPath}");
            string parent = normalized.Substring(0, slash);
            string name = normalized.Substring(slash + 1);
            EnsureAssetFolder(parent);
            string guid = AssetDatabase.CreateFolder(parent, name);
            if (!string.IsNullOrEmpty(guid) || Directory.Exists(absolute))
            {
                AssetDatabase.Refresh(
                    ImportAssetOptions.ForceSynchronousImport |
                    ImportAssetOptions.ForceUpdate);
            }

            Require(
                AssetDatabase.IsValidFolder(normalized) && Directory.Exists(absolute),
                $"Could not create/import asset folder: {folderPath}");
        }

        private static string ProjectAbsolutePath(string assetPath)
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            Require(!string.IsNullOrEmpty(projectRoot), "Could not resolve the Unity project root.");
            return Path.Combine(projectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static bool Has(int mask, int bit)
        {
            return (mask & bit) != 0;
        }

        private static int IndexOfMask(IReadOnlyList<int> masks, int target)
        {
            for (int index = 0; index < masks.Count; index++)
            {
                if (masks[index] == target)
                {
                    return index;
                }
            }

            return -1;
        }

        private static int IndexOfSprite(IReadOnlyList<Sprite> sprites, Sprite target)
        {
            for (int index = 0; index < sprites.Count; index++)
            {
                if (sprites[index] == target)
                {
                    return index;
                }
            }

            return -1;
        }

        private static int ParseTrailingNumber(string name)
        {
            int underscore = name.LastIndexOf('_');
            return underscore >= 0 &&
                   int.TryParse(name.Substring(underscore + 1), out int number)
                ? number
                : int.MaxValue;
        }

        private static Color32 Hex(uint rgb)
        {
            return new Color32(
                (byte)((rgb >> 16) & 0xFF),
                (byte)((rgb >> 8) & 0xFF),
                (byte)(rgb & 0xFF),
                255);
        }

        private static ThemeDefinition Theme(string name, params uint[] colors)
        {
            if (colors == null || colors.Length != BasePalette.Length)
            {
                throw new InvalidOperationException(
                    $"Compact road theme {name} must define exactly {BasePalette.Length} colors.");
            }

            return new ThemeDefinition(
                name,
                SourceThemeRoot + "/" + name + "/" + name + "_Blocks.png",
                colors.Select(Hex).ToArray());
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException("Compact road validation failed: " + message);
            }
        }

        private enum Corner
        {
            NorthWest,
            NorthEast,
            SouthWest,
            SouthEast
        }

        private sealed class ThemeDefinition
        {
            public ThemeDefinition(string name, string sourceAtlasPath, Color32[] colors)
            {
                Name = name;
                SourceAtlasPath = sourceAtlasPath;
                Colors = colors;
            }

            public string Name { get; }
            public string SourceAtlasPath { get; }
            public Color32[] Colors { get; }
        }
    }
}
