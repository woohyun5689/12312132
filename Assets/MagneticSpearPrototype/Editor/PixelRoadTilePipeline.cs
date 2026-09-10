using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace MagneticSpearPrototypeEditor
{
    /// <summary>
    /// Builds deterministic, low-resolution platform tiles from the imported 4x4 theme sheets.
    /// The source art is never modified. Each source sprite is alpha-trimmed, box-filtered to
    /// 64x64, reduced to a shared 64-colour theme palette, and repacked into an exact 256x256 sheet.
    /// </summary>
    public static class PixelRoadTilePipeline
    {
        private const string SourceRoot =
            "Assets/MagneticSpearPrototype/Art/ImportedBackgrounds/Tiles/Themes";
        private const string OutputRoot =
            "Assets/MagneticSpearPrototype/Art/ImportedBackgrounds/Tiles/PixelRoadTiles";
        private const string MasterTheme = "SpringVillage";
        private const int TileSize = 64;
        private const int TilesPerAxis = 4;
        private const int SpriteCount = TilesPerAxis * TilesPerAxis;
        private const int PaletteSize = 64;
        private const int MinimumSeamRowCoverage = 20;
        private const int MaximumCapGap = 12;
        private const int BottomGapScanHeight = 24;
        private const byte AlphaTrimThreshold = 8;
        private const byte AlphaOutputThreshold = 32;

        private static readonly string[] Themes =
        {
            "BusanHarbor",
            "HanRiverSunset",
            "IncheonPortFog",
            "IndustrialNeon",
            "JeonjuHanok",
            "MountainTempleDawn",
            "SeoulNight",
            "SeoulRain",
            "SnowyHillside",
            "SpringVillage",
            "UndergroundMarket"
        };

        private static readonly HashSet<string> SwappedCapThemes = new(StringComparer.Ordinal)
        {
            "BusanHarbor",
            "SeoulRain",
            "SnowyHillside"
        };

        private static readonly HashSet<string> SwappedSlopeThemes = new(StringComparer.Ordinal)
        {
            "JeonjuHanok",
            "SnowyHillside",
            "UndergroundMarket"
        };

        private static readonly (int SpriteNumber, string Name)[] ManualTileDefinitions =
        {
            (2, "CrackedSurface"),
            (3, "AlternateSurface"),
            (4, "HazardSurface"),
            (6, "AlternateFillA"),
            (7, "AlternateFillB"),
            (8, "ReinforcedFill"),
            (13, "SlopeAscendingRight"),
            (14, "SlopeAscendingLeft"),
            (15, "GateOrRailing"),
            (16, "DrainOrExit")
        };

        [MenuItem("Tools/Magnetic Spear/Tiles/Build Pixel Road Rule Tiles")]
        public static void BuildFromMenu()
        {
            BuildPixelRoadTiles(true);
        }

        [MenuItem("Tools/Magnetic Spear/Tiles/Validate Pixel Road Rule Tiles")]
        public static void ValidateFromMenu()
        {
            var result = ValidateGeneratedAssets();
            Debug.Log($"[MAGNETIC SPEAR TILES] Pixel road tiles valid: {JsonUtility.ToJson(result)}");
        }

        [CliCommand("prototype_build_road_tiles",
            "Build 64x64 pixel road sheets, a master RuleTile, theme overrides, and manual special tiles. Requires confirm=true.",
            Tags = new[] { "assets", "tiles" })]
        public static object BuildPixelRoadTiles(
            [CliArg("confirm", "Confirm overwriting derived pixel-road assets. Source sheets are never modified.")]
            bool confirm = false)
        {
            if (!confirm)
            {
                throw new InvalidOperationException(
                    "Set confirm=true to rebuild derived pixel road assets. Imported source sheets are never overwritten.");
            }

            EnsureFolderTree(OutputRoot);
            EnsureFolderTree($"{OutputRoot}/Themes");
            EnsureFolderTree($"{OutputRoot}/RuleTiles");
            EnsureFolderTree($"{OutputRoot}/ManualTiles");

            var generatedSprites = new Dictionary<string, Sprite[]>(StringComparer.Ordinal);
            foreach (var theme in Themes)
            {
                generatedSprites.Add(theme, BuildThemeSheet(theme));
            }

            var masterSprites = generatedSprites[MasterTheme];
            var masterRuleTile = CreateOrUpdateMasterRuleTile(masterSprites);

            var overrideCount = 0;
            var manualTileCount = 0;
            foreach (var theme in Themes)
            {
                var themeSprites = generatedSprites[theme];
                if (!string.Equals(theme, MasterTheme, StringComparison.Ordinal))
                {
                    CreateOrUpdateRuleOverride(theme, masterRuleTile, masterSprites, themeSprites);
                    overrideCount++;
                }

                manualTileCount += CreateOrUpdateManualTiles(theme, themeSprites);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var validation = ValidateGeneratedAssets();
            Debug.Log(
                $"[MAGNETIC SPEAR TILES] Built {Themes.Length} pixel sheets, {SpriteCount * Themes.Length} sprites, " +
                $"1 master RuleTile, {overrideCount} overrides, and {manualTileCount} manual tiles.");

            return new
            {
                built = true,
                sourceSheetsPreserved = Themes.Length,
                pixelSheets = Themes.Length,
                sprites = SpriteCount * Themes.Length,
                masterRuleTiles = 1,
                ruleOverrides = overrideCount,
                manualTiles = manualTileCount,
                outputRoot = OutputRoot,
                validation
            };
        }

        [CliCommand("prototype_validate_road_tiles",
            "Validate pixel-road sheets, sprites, RuleTile assets, overrides, and manual special tiles.",
            Tags = new[] { "tests", "tiles" })]
        public static object ValidatePixelRoadTilesFromCli()
        {
            return ValidateGeneratedAssets();
        }

        private static Sprite[] BuildThemeSheet(string theme)
        {
            var sourcePath = $"{SourceRoot}/{theme}/{theme}_Blocks.png";
            if (!File.Exists(Path.GetFullPath(sourcePath)))
            {
                throw new FileNotFoundException($"Tile source sheet is missing: {sourcePath}");
            }

            var sourceSprites = LoadSprites(sourcePath);
            if (sourceSprites.Length != SpriteCount)
            {
                throw new InvalidOperationException(
                    $"Expected {SpriteCount} source sprites for {theme}, found {sourceSprites.Length}.");
            }

            var sourceTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(sourceTexture, File.ReadAllBytes(Path.GetFullPath(sourcePath)), false))
                {
                    throw new InvalidOperationException($"Could not decode source tile sheet: {sourcePath}");
                }

                var sourcePixels = sourceTexture.GetPixels32();
                if (string.Equals(theme, MasterTheme, StringComparison.Ordinal))
                {
                    RemoveConnectedMagentaFringe(
                        sourcePixels,
                        sourceTexture.width,
                        sourceTexture.height,
                        sourceSprites);
                }

                var cells = new Color32[SpriteCount][];
                for (var i = 0; i < SpriteCount; i++)
                {
                    cells[i] = DownsampleTrimmedSprite(
                        sourcePixels,
                        sourceTexture.width,
                        sourceTexture.height,
                        sourceSprites[i].rect);
                }

                // SpringVillage's source contains two right-ascending slopes. Keep the #14 sprite
                // identity stable while deriving the missing left-ascending counterpart.
                if (string.Equals(theme, MasterTheme, StringComparison.Ordinal))
                {
                    cells[13] = MirrorHorizontal(cells[12]);
                }

                NormalizeAutomaticRuleCells(cells, theme);

                var palette = BuildPalette(cells, PaletteSize);
                var outputPixels = new Color32[TileSize * TilesPerAxis * TileSize * TilesPerAxis];
                var outputWidth = TileSize * TilesPerAxis;

                for (var i = 0; i < SpriteCount; i++)
                {
                    var rowFromTop = i / TilesPerAxis;
                    var column = i % TilesPerAxis;
                    var destinationX = column * TileSize;
                    var destinationY = (TilesPerAxis - 1 - rowFromTop) * TileSize;
                    var cell = cells[i];

                    for (var y = 0; y < TileSize; y++)
                    {
                        for (var x = 0; x < TileSize; x++)
                        {
                            var color = cell[y * TileSize + x];
                            if (color.a >= AlphaOutputThreshold)
                            {
                                color = FindNearestPaletteColor(color, palette);
                                color.a = byte.MaxValue;
                            }
                            else
                            {
                                color = new Color32(0, 0, 0, 0);
                            }

                            outputPixels[(destinationY + y) * outputWidth + destinationX + x] = color;
                        }
                    }
                }

                var outputTexture = new Texture2D(outputWidth, outputWidth, TextureFormat.RGBA32, false);
                try
                {
                    outputTexture.SetPixels32(outputPixels);
                    outputTexture.Apply(false, false);

                    var themeFolder = $"{OutputRoot}/Themes/{theme}";
                    EnsureFolderTree(themeFolder);
                    var outputPath = $"{themeFolder}/{theme}_RoadTiles_64.png";
                    File.WriteAllBytes(Path.GetFullPath(outputPath), outputTexture.EncodeToPNG());
                    AssetDatabase.ImportAsset(
                        outputPath,
                        ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                    ConfigurePixelSheetImporter(outputPath, theme);

                    var generated = LoadSprites(outputPath);
                    if (generated.Length != SpriteCount)
                    {
                        throw new InvalidOperationException(
                            $"Generated pixel sheet for {theme} contains {generated.Length} sprites, expected {SpriteCount}.");
                    }

                    return generated;
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(outputTexture);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sourceTexture);
            }
        }

        private static Color32[] DownsampleTrimmedSprite(
            Color32[] sourcePixels,
            int sourceWidth,
            int sourceHeight,
            Rect spriteRect)
        {
            var rectX = Mathf.Clamp(Mathf.RoundToInt(spriteRect.x), 0, sourceWidth - 1);
            var rectY = Mathf.Clamp(Mathf.RoundToInt(spriteRect.y), 0, sourceHeight - 1);
            var rectWidth = Mathf.Clamp(Mathf.RoundToInt(spriteRect.width), 1, sourceWidth - rectX);
            var rectHeight = Mathf.Clamp(Mathf.RoundToInt(spriteRect.height), 1, sourceHeight - rectY);

            var minX = rectX + rectWidth;
            var minY = rectY + rectHeight;
            var maxX = rectX - 1;
            var maxY = rectY - 1;

            for (var y = rectY; y < rectY + rectHeight; y++)
            {
                for (var x = rectX; x < rectX + rectWidth; x++)
                {
                    if (sourcePixels[y * sourceWidth + x].a <= AlphaTrimThreshold)
                    {
                        continue;
                    }

                    minX = Math.Min(minX, x);
                    minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x);
                    maxY = Math.Max(maxY, y);
                }
            }

            if (maxX < minX || maxY < minY)
            {
                minX = rectX;
                minY = rectY;
                maxX = rectX + rectWidth - 1;
                maxY = rectY + rectHeight - 1;
            }

            var trimmedWidth = maxX - minX + 1;
            var trimmedHeight = maxY - minY + 1;
            var output = new Color32[TileSize * TileSize];

            for (var targetY = 0; targetY < TileSize; targetY++)
            {
                var sourceY0 = minY + Mathf.FloorToInt(targetY * trimmedHeight / (float)TileSize);
                var sourceY1 = minY + Mathf.CeilToInt((targetY + 1) * trimmedHeight / (float)TileSize);
                sourceY1 = Math.Max(sourceY0 + 1, Math.Min(sourceY1, maxY + 1));

                for (var targetX = 0; targetX < TileSize; targetX++)
                {
                    var sourceX0 = minX + Mathf.FloorToInt(targetX * trimmedWidth / (float)TileSize);
                    var sourceX1 = minX + Mathf.CeilToInt((targetX + 1) * trimmedWidth / (float)TileSize);
                    sourceX1 = Math.Max(sourceX0 + 1, Math.Min(sourceX1, maxX + 1));

                    long alphaSum = 0;
                    long redPremultiplied = 0;
                    long greenPremultiplied = 0;
                    long bluePremultiplied = 0;
                    var sampleCount = 0;

                    for (var sourceY = sourceY0; sourceY < sourceY1; sourceY++)
                    {
                        for (var sourceX = sourceX0; sourceX < sourceX1; sourceX++)
                        {
                            var color = sourcePixels[sourceY * sourceWidth + sourceX];
                            alphaSum += color.a;
                            redPremultiplied += color.r * color.a;
                            greenPremultiplied += color.g * color.a;
                            bluePremultiplied += color.b * color.a;
                            sampleCount++;
                        }
                    }

                    var averageAlpha = sampleCount > 0 ? alphaSum / sampleCount : 0;
                    if (averageAlpha < AlphaOutputThreshold || alphaSum == 0)
                    {
                        output[targetY * TileSize + targetX] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    output[targetY * TileSize + targetX] = new Color32(
                        (byte)Mathf.Clamp((int)(redPremultiplied / alphaSum), 0, 255),
                        (byte)Mathf.Clamp((int)(greenPremultiplied / alphaSum), 0, 255),
                        (byte)Mathf.Clamp((int)(bluePremultiplied / alphaSum), 0, 255),
                        byte.MaxValue);
                }
            }

            return output;
        }

        private static void RemoveConnectedMagentaFringe(
            Color32[] pixels,
            int width,
            int height,
            IReadOnlyList<Sprite> sprites)
        {
            foreach (var sprite in sprites)
            {
                var rectX = Mathf.Clamp(Mathf.RoundToInt(sprite.rect.x), 0, width - 1);
                var rectY = Mathf.Clamp(Mathf.RoundToInt(sprite.rect.y), 0, height - 1);
                var rectWidth = Mathf.Clamp(Mathf.RoundToInt(sprite.rect.width), 1, width - rectX);
                var rectHeight = Mathf.Clamp(Mathf.RoundToInt(sprite.rect.height), 1, height - rectY);
                var candidates = new bool[rectWidth * rectHeight];
                var fringe = new bool[candidates.Length];
                var queue = new Queue<int>();

                for (var localY = 0; localY < rectHeight; localY++)
                {
                    for (var localX = 0; localX < rectWidth; localX++)
                    {
                        var localIndex = localY * rectWidth + localX;
                        var color = pixels[(rectY + localY) * width + rectX + localX];
                        candidates[localIndex] = IsMagentaFringeCandidate(color);
                    }
                }

                for (var localY = 0; localY < rectHeight; localY++)
                {
                    for (var localX = 0; localX < rectWidth; localX++)
                    {
                        var localIndex = localY * rectWidth + localX;
                        if (!candidates[localIndex] ||
                            !TouchesTransparency(
                                pixels,
                                width,
                                rectX,
                                rectY,
                                rectWidth,
                                rectHeight,
                                localX,
                                localY))
                        {
                            continue;
                        }

                        fringe[localIndex] = true;
                        queue.Enqueue(localIndex);
                    }
                }

                while (queue.Count > 0)
                {
                    var localIndex = queue.Dequeue();
                    var localX = localIndex % rectWidth;
                    var localY = localIndex / rectWidth;
                    for (var offsetY = -1; offsetY <= 1; offsetY++)
                    {
                        for (var offsetX = -1; offsetX <= 1; offsetX++)
                        {
                            if (offsetX == 0 && offsetY == 0)
                            {
                                continue;
                            }

                            var nextX = localX + offsetX;
                            var nextY = localY + offsetY;
                            if (nextX < 0 || nextX >= rectWidth || nextY < 0 || nextY >= rectHeight)
                            {
                                continue;
                            }

                            var nextIndex = nextY * rectWidth + nextX;
                            if (!candidates[nextIndex] || fringe[nextIndex])
                            {
                                continue;
                            }

                            fringe[nextIndex] = true;
                            queue.Enqueue(nextIndex);
                        }
                    }
                }

                for (var localIndex = 0; localIndex < fringe.Length; localIndex++)
                {
                    if (!fringe[localIndex])
                    {
                        continue;
                    }

                    var localX = localIndex % rectWidth;
                    var localY = localIndex / rectWidth;
                    pixels[(rectY + localY) * width + rectX + localX] = new Color32(0, 0, 0, 0);
                }
            }
        }

        private static bool IsMagentaFringeCandidate(Color32 color)
        {
            if (color.a <= AlphaTrimThreshold || color.r < 70 || color.b < 70)
            {
                return false;
            }

            var redOverGreen = color.r - color.g;
            var blueOverGreen = color.b - color.g;
            return redOverGreen >= 30 && blueOverGreen >= 25 && Math.Abs(color.r - color.b) <= 110;
        }

        private static bool TouchesTransparency(
            Color32[] pixels,
            int width,
            int rectX,
            int rectY,
            int rectWidth,
            int rectHeight,
            int localX,
            int localY)
        {
            for (var offsetY = -1; offsetY <= 1; offsetY++)
            {
                for (var offsetX = -1; offsetX <= 1; offsetX++)
                {
                    if (offsetX == 0 && offsetY == 0)
                    {
                        continue;
                    }

                    var nextX = localX + offsetX;
                    var nextY = localY + offsetY;
                    if (nextX < 0 || nextX >= rectWidth || nextY < 0 || nextY >= rectHeight)
                    {
                        return true;
                    }

                    if (pixels[(rectY + nextY) * width + rectX + nextX].a <= AlphaTrimThreshold)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static Color32[] MirrorHorizontal(IReadOnlyList<Color32> source)
        {
            var mirrored = new Color32[TileSize * TileSize];
            for (var y = 0; y < TileSize; y++)
            {
                for (var x = 0; x < TileSize; x++)
                {
                    mirrored[y * TileSize + x] = source[y * TileSize + TileSize - 1 - x];
                }
            }

            return mirrored;
        }

        private static void NormalizeAutomaticRuleCells(Color32[][] cells, string theme)
        {
            NormalizeSurfaceCell(cells[0]);
            NormalizeSurfaceCell(cells[1]);
            NormalizeBodyCell(cells[4]);

            var leftCapIndex = SwappedCapThemes.Contains(theme) ? 9 : 8;
            var rightCapIndex = SwappedCapThemes.Contains(theme) ? 8 : 9;
            NormalizeCapCell(cells[leftCapIndex], false, true);
            NormalizeCapCell(cells[rightCapIndex], true, false);

            // #11 is the visual left end and joins on its east edge. #12 is the visual right end.
            ExtendRowsToConnectionEdge(cells[10], false, true);
            ExtendRowsToConnectionEdge(cells[11], true, false);

            HarmonizeRoadSeamEdges(cells, leftCapIndex, rightCapIndex);
        }

        private static void HarmonizeRoadSeamEdges(
            IReadOnlyList<Color32[]> cells,
            int leftCapIndex,
            int rightCapIndex)
        {
            var incomingEdges = new[]
            {
                (Pixels: cells[0], X: 0),
                (Pixels: cells[1], X: 0),
                (Pixels: cells[rightCapIndex], X: 0),
                (Pixels: cells[11], X: 0)
            };
            var outgoingEdges = new[]
            {
                (Pixels: cells[0], X: TileSize - 1),
                (Pixels: cells[1], X: TileSize - 1),
                (Pixels: cells[leftCapIndex], X: TileSize - 1),
                (Pixels: cells[10], X: TileSize - 1)
            };

            for (var y = 0; y < TileSize; y++)
            {
                var hasSeam = incomingEdges.Concat(outgoingEdges)
                    .Any(edge => edge.Pixels[y * TileSize + edge.X].a >= AlphaOutputThreshold);
                if (!hasSeam)
                {
                    continue;
                }

                var hasOutgoing = TryFindOpaqueInRow(
                    cells[0], y, TileSize - 2, -1, out var outgoing);
                var hasIncoming = TryFindOpaqueInRow(cells[0], y, 1, 1, out var incoming);
                if (!hasOutgoing)
                {
                    outgoing = outgoingEdges
                        .Select(edge => edge.Pixels[y * TileSize + edge.X])
                        .FirstOrDefault(color => color.a >= AlphaOutputThreshold);
                    hasOutgoing = outgoing.a >= AlphaOutputThreshold;
                }

                if (!hasIncoming)
                {
                    incoming = incomingEdges
                        .Select(edge => edge.Pixels[y * TileSize + edge.X])
                        .FirstOrDefault(color => color.a >= AlphaOutputThreshold);
                    hasIncoming = incoming.a >= AlphaOutputThreshold;
                }

                if (!hasOutgoing)
                {
                    outgoing = incoming;
                }

                if (!hasIncoming)
                {
                    incoming = outgoing;
                }

                outgoing.a = byte.MaxValue;
                incoming.a = byte.MaxValue;
                foreach (var edge in outgoingEdges)
                {
                    edge.Pixels[y * TileSize + edge.X] = outgoing;
                }

                foreach (var edge in incomingEdges)
                {
                    edge.Pixels[y * TileSize + edge.X] = incoming;
                }
            }
        }

        private static bool TryFindOpaqueInRow(
            IReadOnlyList<Color32> pixels,
            int y,
            int startX,
            int step,
            out Color32 color)
        {
            for (var x = startX; x >= 0 && x < TileSize; x += step)
            {
                color = pixels[y * TileSize + x];
                if (color.a >= AlphaOutputThreshold)
                {
                    return true;
                }
            }

            color = new Color32(0, 0, 0, 0);
            return false;
        }

        private static void NormalizeSurfaceCell(Color32[] pixels)
        {
            ExtendRowsToConnectionEdge(pixels, true, true);
            ExtendColumnsToConnectionEdge(pixels, false, true);
        }

        private static void NormalizeBodyCell(Color32[] pixels)
        {
            ExtendRowsToConnectionEdge(pixels, true, true);
            ExtendColumnsToConnectionEdge(pixels, true, true);
            FillTransparentPixelsFromNearestOpaque(pixels);
            BlendSeamlessBodyEdges(pixels);
        }

        private static void BlendSeamlessBodyEdges(Color32[] pixels)
        {
            for (var y = 0; y < TileSize; y++)
            {
                var outgoingInterior = pixels[y * TileSize + TileSize - 2];
                var incomingInterior = pixels[y * TileSize + 1];
                pixels[y * TileSize + TileSize - 1] =
                    BlendOpaque(outgoingInterior, incomingInterior, 1, 3);
                pixels[y * TileSize] = BlendOpaque(outgoingInterior, incomingInterior, 2, 3);
            }

            for (var x = 0; x < TileSize; x++)
            {
                var outgoingInterior = pixels[(TileSize - 2) * TileSize + x];
                var incomingInterior = pixels[TileSize + x];
                pixels[(TileSize - 1) * TileSize + x] =
                    BlendOpaque(outgoingInterior, incomingInterior, 1, 3);
                pixels[x] = BlendOpaque(outgoingInterior, incomingInterior, 2, 3);
            }
        }

        private static Color32 BlendOpaque(Color32 from, Color32 to, int numerator, int denominator)
        {
            var inverse = denominator - numerator;
            return new Color32(
                (byte)((from.r * inverse + to.r * numerator + denominator / 2) / denominator),
                (byte)((from.g * inverse + to.g * numerator + denominator / 2) / denominator),
                (byte)((from.b * inverse + to.b * numerator + denominator / 2) / denominator),
                byte.MaxValue);
        }

        private static void NormalizeCapCell(Color32[] pixels, bool extendLeft, bool extendRight)
        {
            ExtendRowsToConnectionEdge(pixels, extendLeft, extendRight);
            FillShortVerticalGapsNearBottom(pixels);
            ExtendColumnsToConnectionEdge(pixels, false, true);
        }

        private static void ExtendRowsToConnectionEdge(Color32[] pixels, bool extendLeft, bool extendRight)
        {
            for (var y = 0; y < TileSize; y++)
            {
                var first = TileSize;
                var last = -1;
                var coverage = 0;
                for (var x = 0; x < TileSize; x++)
                {
                    if (pixels[y * TileSize + x].a < AlphaOutputThreshold)
                    {
                        continue;
                    }

                    first = Math.Min(first, x);
                    last = Math.Max(last, x);
                    coverage++;
                }

                if (coverage < MinimumSeamRowCoverage)
                {
                    continue;
                }

                if (extendLeft)
                {
                    var edgeColor = pixels[y * TileSize + first];
                    for (var x = 0; x < first; x++)
                    {
                        pixels[y * TileSize + x] = edgeColor;
                    }
                }

                if (extendRight)
                {
                    var edgeColor = pixels[y * TileSize + last];
                    for (var x = last + 1; x < TileSize; x++)
                    {
                        pixels[y * TileSize + x] = edgeColor;
                    }
                }
            }
        }

        private static void ExtendColumnsToConnectionEdge(Color32[] pixels, bool extendTop, bool extendBottom)
        {
            for (var x = 0; x < TileSize; x++)
            {
                var first = TileSize;
                var last = -1;
                var coverage = 0;
                for (var y = 0; y < TileSize; y++)
                {
                    if (pixels[y * TileSize + x].a < AlphaOutputThreshold)
                    {
                        continue;
                    }

                    first = Math.Min(first, y);
                    last = Math.Max(last, y);
                    coverage++;
                }

                if (coverage < 4)
                {
                    continue;
                }

                if (extendBottom)
                {
                    var edgeColor = pixels[first * TileSize + x];
                    for (var y = 0; y < first; y++)
                    {
                        pixels[y * TileSize + x] = edgeColor;
                    }
                }

                if (extendTop)
                {
                    var edgeColor = pixels[last * TileSize + x];
                    for (var y = last + 1; y < TileSize; y++)
                    {
                        pixels[y * TileSize + x] = edgeColor;
                    }
                }
            }
        }

        private static void FillShortVerticalGapsNearBottom(Color32[] pixels)
        {
            var scanLimit = Math.Min(TileSize, BottomGapScanHeight);
            for (var x = 0; x < TileSize; x++)
            {
                var y = 1;
                while (y < scanLimit)
                {
                    if (pixels[y * TileSize + x].a >= AlphaOutputThreshold)
                    {
                        y++;
                        continue;
                    }

                    var start = y;
                    while (y < TileSize && pixels[y * TileSize + x].a < AlphaOutputThreshold)
                    {
                        y++;
                    }

                    var length = y - start;
                    if (start > 0 && y < TileSize && length <= MaximumCapGap && start < scanLimit)
                    {
                        var lower = pixels[(start - 1) * TileSize + x];
                        var upper = pixels[y * TileSize + x];
                        for (var fillY = start; fillY < y; fillY++)
                        {
                            pixels[fillY * TileSize + x] =
                                fillY - start < y - fillY ? lower : upper;
                        }
                    }
                }
            }
        }

        private static void FillTransparentPixelsFromNearestOpaque(Color32[] pixels)
        {
            var visited = new bool[pixels.Length];
            var queue = new Queue<int>();
            for (var index = 0; index < pixels.Length; index++)
            {
                if (pixels[index].a < AlphaOutputThreshold)
                {
                    continue;
                }

                visited[index] = true;
                queue.Enqueue(index);
            }

            while (queue.Count > 0)
            {
                var index = queue.Dequeue();
                var x = index % TileSize;
                var y = index / TileSize;
                TryFillNeighbor(x - 1, y, index);
                TryFillNeighbor(x + 1, y, index);
                TryFillNeighbor(x, y - 1, index);
                TryFillNeighbor(x, y + 1, index);
            }

            void TryFillNeighbor(int nextX, int nextY, int sourceIndex)
            {
                if (nextX < 0 || nextX >= TileSize || nextY < 0 || nextY >= TileSize)
                {
                    return;
                }

                var nextIndex = nextY * TileSize + nextX;
                if (visited[nextIndex])
                {
                    return;
                }

                visited[nextIndex] = true;
                pixels[nextIndex] = pixels[sourceIndex];
                pixels[nextIndex].a = byte.MaxValue;
                queue.Enqueue(nextIndex);
            }
        }

        private static List<Color32> BuildPalette(Color32[][] cells, int maximumColors)
        {
            var histogram = new Dictionary<int, HistogramAccumulator>();
            foreach (var cell in cells)
            {
                foreach (var color in cell)
                {
                    if (color.a < AlphaOutputThreshold)
                    {
                        continue;
                    }

                    var key = ((color.r >> 3) << 10) | ((color.g >> 3) << 5) | (color.b >> 3);
                    histogram.TryGetValue(key, out var accumulator);
                    accumulator.Red += color.r;
                    accumulator.Green += color.g;
                    accumulator.Blue += color.b;
                    accumulator.Count++;
                    histogram[key] = accumulator;
                }
            }

            var weightedColors = histogram.Values
                .Where(value => value.Count > 0)
                .Select(value => new WeightedColor(
                    (byte)(value.Red / value.Count),
                    (byte)(value.Green / value.Count),
                    (byte)(value.Blue / value.Count),
                    value.Count))
                .ToList();

            if (weightedColors.Count == 0)
            {
                return new List<Color32> { new(255, 255, 255, 255) };
            }

            var boxes = new List<PaletteBox> { new(weightedColors) };
            while (boxes.Count < maximumColors)
            {
                var splitIndex = -1;
                long bestScore = -1;
                for (var i = 0; i < boxes.Count; i++)
                {
                    if (boxes[i].Colors.Count < 2)
                    {
                        continue;
                    }

                    var score = (long)(boxes[i].LargestRange + 1) * boxes[i].Population;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        splitIndex = i;
                    }
                }

                if (splitIndex < 0 || !boxes[splitIndex].TrySplit(out var first, out var second))
                {
                    break;
                }

                boxes.RemoveAt(splitIndex);
                boxes.Add(first);
                boxes.Add(second);
            }

            return boxes.Select(box => box.GetAverageColor()).ToList();
        }

        private static Color32 FindNearestPaletteColor(Color32 source, IReadOnlyList<Color32> palette)
        {
            var best = palette[0];
            var bestDistance = long.MaxValue;
            foreach (var candidate in palette)
            {
                var red = source.r - candidate.r;
                var green = source.g - candidate.g;
                var blue = source.b - candidate.b;
                var distance = 3L * red * red + 4L * green * green + 2L * blue * blue;
                if (distance >= bestDistance)
                {
                    continue;
                }

                bestDistance = distance;
                best = candidate;
            }

            return best;
        }

        private static void ConfigurePixelSheetImporter(string assetPath, string theme)
        {
            if (AssetImporter.GetAtPath(assetPath) is not TextureImporter importer)
            {
                throw new InvalidOperationException($"Generated sheet has no TextureImporter: {assetPath}");
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit = TileSize;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = false;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.crunchedCompression = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = TileSize * TilesPerAxis;

            var currentSheet = importer.spritesheet;
            if (!SpriteLayoutMatches(currentSheet, theme))
            {
                var metadata = new SpriteMetaData[SpriteCount];
                for (var i = 0; i < SpriteCount; i++)
                {
                    var rowFromTop = i / TilesPerAxis;
                    var column = i % TilesPerAxis;
                    metadata[i] = new SpriteMetaData
                    {
                        name = $"{theme}_RoadTile_{i + 1:00}",
                        rect = new Rect(
                            column * TileSize,
                            (TilesPerAxis - 1 - rowFromTop) * TileSize,
                            TileSize,
                            TileSize),
                        alignment = (int)SpriteAlignment.Center,
                        pivot = new Vector2(0.5f, 0.5f),
                        border = Vector4.zero
                    };
                }

                importer.spritesheet = metadata;
            }

            importer.SaveAndReimport();
        }

        private static bool SpriteLayoutMatches(SpriteMetaData[] metadata, string theme)
        {
            if (metadata == null || metadata.Length != SpriteCount)
            {
                return false;
            }

            for (var i = 0; i < SpriteCount; i++)
            {
                var rowFromTop = i / TilesPerAxis;
                var column = i % TilesPerAxis;
                var expectedRect = new Rect(
                    column * TileSize,
                    (TilesPerAxis - 1 - rowFromTop) * TileSize,
                    TileSize,
                    TileSize);
                if (!string.Equals(metadata[i].name, $"{theme}_RoadTile_{i + 1:00}", StringComparison.Ordinal) ||
                    metadata[i].rect != expectedRect ||
                    metadata[i].alignment != (int)SpriteAlignment.Center ||
                    metadata[i].pivot != new Vector2(0.5f, 0.5f) ||
                    metadata[i].border != Vector4.zero)
                {
                    return false;
                }
            }

            return true;
        }

        private static RuleTile CreateOrUpdateMasterRuleTile(Sprite[] sprites)
        {
            var assetPath = $"{OutputRoot}/RuleTiles/{MasterTheme}_RoadRuleTile.asset";
            var tile = AssetDatabase.LoadAssetAtPath<RuleTile>(assetPath);
            if (tile == null)
            {
                tile = ScriptableObject.CreateInstance<RuleTile>();
                AssetDatabase.CreateAsset(tile, assetPath);
            }

            tile.name = $"{MasterTheme}_RoadRuleTile";
            tile.m_DefaultSprite = sprites[4];
            tile.m_DefaultGameObject = null;
            tile.m_DefaultColliderType = Tile.ColliderType.None;
            tile.m_TilingRules.Clear();

            // Thin overhang ends. These are intentionally more specific than the top-run rules.
            tile.m_TilingRules.Add(CreateRule(
                new[] { sprites[11] },
                false,
                Condition.NNot, Condition.WThis, Condition.ENot, Condition.SNot));
            tile.m_TilingRules.Add(CreateRule(
                new[] { sprites[10] },
                false,
                Condition.NNot, Condition.WNot, Condition.EThis, Condition.SNot));

            // Thick platform caps.
            tile.m_TilingRules.Add(CreateRule(
                new[] { sprites[8] },
                false,
                Condition.NNot, Condition.WNot, Condition.EThis, Condition.SThis));
            tile.m_TilingRules.Add(CreateRule(
                new[] { sprites[9] },
                false,
                Condition.NNot, Condition.WThis, Condition.ENot, Condition.SThis));

            // A subtle cracked variation is deliberately rare; all directional transforms stay fixed.
            tile.m_TilingRules.Add(CreateRule(
                new[] { sprites[0], sprites[0], sprites[0], sprites[0], sprites[1] },
                true,
                Condition.NNot, Condition.WThis, Condition.EThis));

            // An isolated top block.
            tile.m_TilingRules.Add(CreateRule(
                new[] { sprites[0] },
                false,
                Condition.NNot, Condition.WNot, Condition.ENot));

            // Any tile with terrain directly above is body/fill. The fallback is also body/fill.
            tile.m_TilingRules.Add(CreateRule(new[] { sprites[4] }, false, Condition.NThis));

            // Stable, unique IDs keep RuleOverrideTile/inspector references deterministic across rebuilds.
            for (var i = 0; i < tile.m_TilingRules.Count; i++)
            {
                tile.m_TilingRules[i].m_Id = i + 1;
            }

            tile.UpdateNeighborPositions();

            // Write nested rule IDs through SerializedObject as well. Unity can otherwise leave
            // newly-created managed rule entries at their serialized default until the inspector opens.
            var serializedTile = new SerializedObject(tile);
            serializedTile.Update();
            var serializedRules = serializedTile.FindProperty("m_TilingRules");
            for (var i = 0; i < serializedRules.arraySize; i++)
            {
                serializedRules.GetArrayElementAtIndex(i)
                    .FindPropertyRelative("m_Id").intValue = i + 1;
            }

            serializedTile.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(tile);
            AssetDatabase.SaveAssetIfDirty(tile);
            return tile;
        }

        private static RuleTile.TilingRule CreateRule(
            Sprite[] sprites,
            bool random,
            params Condition[] conditions)
        {
            var rule = new RuleTile.TilingRule
            {
                m_Sprites = sprites,
                m_Output = random
                    ? RuleTile.TilingRuleOutput.OutputSprite.Random
                    : RuleTile.TilingRuleOutput.OutputSprite.Single,
                m_PerlinScale = 0.22f,
                m_RandomTransform = RuleTile.TilingRuleOutput.Transform.Fixed,
                m_RuleTransform = RuleTile.TilingRuleOutput.Transform.Fixed,
                m_ColliderType = Tile.ColliderType.None,
                m_NeighborPositions = conditions.Select(condition => condition.Position).ToList(),
                m_Neighbors = conditions.Select(condition => condition.Value).ToList()
            };
            return rule;
        }

        private static void CreateOrUpdateRuleOverride(
            string theme,
            RuleTile master,
            Sprite[] masterSprites,
            Sprite[] themeSprites)
        {
            var assetPath = $"{OutputRoot}/RuleTiles/{theme}_RoadRuleOverrideTile.asset";
            var tile = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(assetPath);
            if (tile == null)
            {
                tile = ScriptableObject.CreateInstance<RuleOverrideTile>();
                AssetDatabase.CreateAsset(tile, assetPath);
            }

            tile.name = $"{theme}_RoadRuleOverrideTile";
            tile.m_Tile = master;
            tile.m_Sprites.Clear();

            var overrides = new List<KeyValuePair<Sprite, Sprite>>(SpriteCount);
            for (var i = 0; i < SpriteCount; i++)
            {
                var targetIndex = RemapDirectionalIndex(theme, i);
                overrides.Add(new KeyValuePair<Sprite, Sprite>(masterSprites[i], themeSprites[targetIndex]));
            }

            tile.ApplyOverrides(overrides);
            tile.Override();
            EditorUtility.SetDirty(tile);
        }

        private static int CreateOrUpdateManualTiles(string theme, Sprite[] sprites)
        {
            var folder = $"{OutputRoot}/ManualTiles/{theme}";
            EnsureFolderTree(folder);
            var count = 0;

            foreach (var definition in ManualTileDefinitions)
            {
                var sourceIndex = ResolveManualSourceIndex(theme, definition);

                var assetPath = $"{folder}/{theme}_{definition.Name}.asset";
                var tile = AssetDatabase.LoadAssetAtPath<Tile>(assetPath);
                if (tile == null)
                {
                    tile = ScriptableObject.CreateInstance<Tile>();
                    AssetDatabase.CreateAsset(tile, assetPath);
                }

                tile.name = $"{theme}_{definition.Name}";
                tile.sprite = sprites[sourceIndex];
                tile.color = Color.white;
                tile.transform = Matrix4x4.identity;
                tile.gameObject = null;
                tile.flags = TileFlags.LockColor | TileFlags.LockTransform;
                tile.colliderType = Tile.ColliderType.None;
                EditorUtility.SetDirty(tile);
                count++;
            }

            return count;
        }

        private static int ResolveManualSourceIndex(
            string theme,
            (int SpriteNumber, string Name) definition)
        {
            if (definition.SpriteNumber != 13 && definition.SpriteNumber != 14)
            {
                return definition.SpriteNumber - 1;
            }

            var shouldUseThirteen = definition.Name == "SlopeAscendingRight";
            if (SwappedSlopeThemes.Contains(theme))
            {
                shouldUseThirteen = !shouldUseThirteen;
            }

            return shouldUseThirteen ? 12 : 13;
        }

        private static int RemapDirectionalIndex(string theme, int zeroBasedIndex)
        {
            if (!SwappedCapThemes.Contains(theme))
            {
                return zeroBasedIndex;
            }

            return zeroBasedIndex switch
            {
                8 => 9,
                9 => 8,
                _ => zeroBasedIndex
            };
        }

        private static PixelRoadValidationResult ValidateGeneratedAssets()
        {
            var spriteTotal = 0;
            var pixelSheetCount = 0;
            var overrideCount = 0;
            var manualCount = 0;
            var masterPath = $"{OutputRoot}/RuleTiles/{MasterTheme}_RoadRuleTile.asset";
            var master = AssetDatabase.LoadAssetAtPath<RuleTile>(masterPath);
            var masterSprites = LoadSprites(
                $"{OutputRoot}/Themes/{MasterTheme}/{MasterTheme}_RoadTiles_64.png");
            if (master == null || masterSprites.Length != SpriteCount)
            {
                throw new InvalidOperationException($"Master RuleTile or sprite sheet is missing: {masterPath}");
            }

            foreach (var theme in Themes)
            {
                var path = $"{OutputRoot}/Themes/{theme}/{theme}_RoadTiles_64.png";
                if (!File.Exists(Path.GetFullPath(path)))
                {
                    throw new InvalidOperationException($"Pixel road sheet is missing: {path}");
                }

                if (AssetImporter.GetAtPath(path) is not TextureImporter importer ||
                    importer.textureType != TextureImporterType.Sprite ||
                    importer.spriteImportMode != SpriteImportMode.Multiple ||
                    importer.filterMode != FilterMode.Point ||
                    importer.mipmapEnabled ||
                    importer.wrapMode != TextureWrapMode.Clamp ||
                    importer.alphaSource != TextureImporterAlphaSource.FromInput ||
                    !importer.alphaIsTransparency ||
                    importer.textureCompression != TextureImporterCompression.Uncompressed ||
                    Mathf.Abs(importer.spritePixelsPerUnit - TileSize) > 0.01f ||
                    !SpriteLayoutMatches(importer.spritesheet, theme))
                {
                    throw new InvalidOperationException($"Pixel road import settings are invalid: {path}");
                }

                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (texture == null || texture.width != TileSize * TilesPerAxis ||
                    texture.height != TileSize * TilesPerAxis)
                {
                    throw new InvalidOperationException($"Pixel road sheet must be 256x256: {path}");
                }

                var sprites = LoadSprites(path);
                if (sprites.Length != SpriteCount || sprites.Any(sprite =>
                        Mathf.Abs(sprite.rect.width - TileSize) > 0.01f ||
                        Mathf.Abs(sprite.rect.height - TileSize) > 0.01f))
                {
                    throw new InvalidOperationException($"Pixel road slicing is invalid: {path}");
                }

                ValidateAutomaticSeamPixels(path, theme);

                pixelSheetCount++;
                spriteTotal += sprites.Length;

                if (!string.Equals(theme, MasterTheme, StringComparison.Ordinal))
                {
                    var overridePath = $"{OutputRoot}/RuleTiles/{theme}_RoadRuleOverrideTile.asset";
                    var overrideTile = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(overridePath);
                    if (overrideTile == null || overrideTile.name != $"{theme}_RoadRuleOverrideTile" ||
                        overrideTile.m_Tile != master ||
                        overrideTile.m_Sprites.Count != SpriteCount ||
                        overrideTile.m_InstanceTile == null ||
                        overrideTile.m_InstanceTile.m_DefaultSprite != sprites[4] ||
                        overrideTile.m_InstanceTile.m_DefaultGameObject != null ||
                        overrideTile.m_InstanceTile.m_DefaultColliderType != Tile.ColliderType.None ||
                        overrideTile.m_InstanceTile.m_TilingRules.Count != 7)
                    {
                        throw new InvalidOperationException($"Rule override is missing or invalid: {overridePath}");
                    }

                    for (var i = 0; i < SpriteCount; i++)
                    {
                        var expected = sprites[RemapDirectionalIndex(theme, i)];
                        if (overrideTile[masterSprites[i]] != expected)
                        {
                            throw new InvalidOperationException(
                                $"Rule override sprite mapping is invalid: {overridePath}, sprite #{i + 1:00}");
                        }
                    }

                    for (var ruleIndex = 0; ruleIndex < master.m_TilingRules.Count; ruleIndex++)
                    {
                        var masterRule = master.m_TilingRules[ruleIndex];
                        var instanceRule = overrideTile.m_InstanceTile.m_TilingRules[ruleIndex];
                        if (masterRule.m_Sprites.Length != instanceRule.m_Sprites.Length ||
                            !RuleStructureMatches(masterRule, instanceRule))
                        {
                            throw new InvalidOperationException(
                                $"Rule override instance is incomplete: {overridePath}, rule {ruleIndex + 1}");
                        }

                        for (var spriteIndex = 0; spriteIndex < masterRule.m_Sprites.Length; spriteIndex++)
                        {
                            var sourceIndex = Array.IndexOf(masterSprites, masterRule.m_Sprites[spriteIndex]);
                            var expected = sourceIndex >= 0
                                ? sprites[RemapDirectionalIndex(theme, sourceIndex)]
                                : null;
                            if (expected == null || instanceRule.m_Sprites[spriteIndex] != expected)
                            {
                                throw new InvalidOperationException(
                                    $"Rule override instance mapping is invalid: {overridePath}, " +
                                    $"rule {ruleIndex + 1}, output {spriteIndex + 1}");
                            }
                        }
                    }

                    overrideCount++;
                }

                foreach (var definition in ManualTileDefinitions)
                {
                    var manualPath = $"{OutputRoot}/ManualTiles/{theme}/{theme}_{definition.Name}.asset";
                    var manual = AssetDatabase.LoadAssetAtPath<Tile>(manualPath);
                    var expectedSprite = sprites[ResolveManualSourceIndex(theme, definition)];
                    if (manual == null || manual.name != $"{theme}_{definition.Name}" ||
                        manual.sprite != expectedSprite ||
                        manual.colliderType != Tile.ColliderType.None || manual.gameObject != null)
                    {
                        throw new InvalidOperationException($"Manual road tile is missing or invalid: {manualPath}");
                    }

                    manualCount++;
                }
            }

            ValidateMasterRuleTile(master, masterSprites, masterPath);

            return new PixelRoadValidationResult
            {
                Valid = true,
                PixelSheets = pixelSheetCount,
                Sprites = spriteTotal,
                MasterRuleTiles = 1,
                RuleOverrides = overrideCount,
                ManualTiles = manualCount,
                TileSize = TileSize,
                PaletteColorsPerTheme = PaletteSize
            };
        }

        private static void ValidateMasterRuleTile(
            RuleTile master,
            IReadOnlyList<Sprite> sprites,
            string assetPath)
        {
            if (master == null || master.name != $"{MasterTheme}_RoadRuleTile" ||
                master.m_DefaultSprite != sprites[4] || master.m_DefaultGameObject != null ||
                master.m_DefaultColliderType != Tile.ColliderType.None ||
                master.m_TilingRules.Count != 7)
            {
                throw new InvalidOperationException($"Master RuleTile is missing or incomplete: {assetPath}");
            }

            ValidateExpectedRule(
                master.m_TilingRules[0], 1, new[] { sprites[11] },
                RuleTile.TilingRuleOutput.OutputSprite.Single, assetPath,
                Condition.NNot, Condition.WThis, Condition.ENot, Condition.SNot);
            ValidateExpectedRule(
                master.m_TilingRules[1], 2, new[] { sprites[10] },
                RuleTile.TilingRuleOutput.OutputSprite.Single, assetPath,
                Condition.NNot, Condition.WNot, Condition.EThis, Condition.SNot);
            ValidateExpectedRule(
                master.m_TilingRules[2], 3, new[] { sprites[8] },
                RuleTile.TilingRuleOutput.OutputSprite.Single, assetPath,
                Condition.NNot, Condition.WNot, Condition.EThis, Condition.SThis);
            ValidateExpectedRule(
                master.m_TilingRules[3], 4, new[] { sprites[9] },
                RuleTile.TilingRuleOutput.OutputSprite.Single, assetPath,
                Condition.NNot, Condition.WThis, Condition.ENot, Condition.SThis);
            ValidateExpectedRule(
                master.m_TilingRules[4], 5,
                new[] { sprites[0], sprites[0], sprites[0], sprites[0], sprites[1] },
                RuleTile.TilingRuleOutput.OutputSprite.Random, assetPath,
                Condition.NNot, Condition.WThis, Condition.EThis);
            ValidateExpectedRule(
                master.m_TilingRules[5], 6, new[] { sprites[0] },
                RuleTile.TilingRuleOutput.OutputSprite.Single, assetPath,
                Condition.NNot, Condition.WNot, Condition.ENot);
            ValidateExpectedRule(
                master.m_TilingRules[6], 7, new[] { sprites[4] },
                RuleTile.TilingRuleOutput.OutputSprite.Single, assetPath,
                Condition.NThis);
        }

        private static void ValidateExpectedRule(
            RuleTile.TilingRule rule,
            int expectedId,
            IReadOnlyList<Sprite> expectedSprites,
            RuleTile.TilingRuleOutput.OutputSprite expectedOutput,
            string assetPath,
            params Condition[] expectedConditions)
        {
            var valid = rule.m_Id == expectedId &&
                        rule.m_Output == expectedOutput &&
                        rule.m_ColliderType == Tile.ColliderType.None &&
                        rule.m_GameObject == null &&
                        rule.m_RandomTransform == RuleTile.TilingRuleOutput.Transform.Fixed &&
                        rule.m_RuleTransform == RuleTile.TilingRuleOutput.Transform.Fixed &&
                        Mathf.Abs(rule.m_PerlinScale - 0.22f) < 0.0001f &&
                        rule.m_Sprites.SequenceEqual(expectedSprites) &&
                        rule.m_NeighborPositions.SequenceEqual(
                            expectedConditions.Select(condition => condition.Position)) &&
                        rule.m_Neighbors.SequenceEqual(
                            expectedConditions.Select(condition => condition.Value));
            if (!valid)
            {
                throw new InvalidOperationException(
                    $"Master RuleTile rule {expectedId} is invalid: {assetPath}");
            }
        }

        private static bool RuleStructureMatches(
            RuleTile.TilingRule master,
            RuleTile.TilingRule instance)
        {
            return master.m_Id == instance.m_Id &&
                   master.m_Output == instance.m_Output &&
                   master.m_ColliderType == instance.m_ColliderType &&
                   master.m_GameObject == instance.m_GameObject &&
                   master.m_RandomTransform == instance.m_RandomTransform &&
                   master.m_RuleTransform == instance.m_RuleTransform &&
                   Mathf.Abs(master.m_PerlinScale - instance.m_PerlinScale) < 0.0001f &&
                   master.m_NeighborPositions.SequenceEqual(instance.m_NeighborPositions) &&
                   master.m_Neighbors.SequenceEqual(instance.m_Neighbors);
        }

        private static void ValidateAutomaticSeamPixels(string assetPath, string theme)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(Path.GetFullPath(assetPath)), false) ||
                    texture.width != TileSize * TilesPerAxis || texture.height != TileSize * TilesPerAxis)
                {
                    throw new InvalidOperationException($"Could not decode generated road sheet: {assetPath}");
                }

                var pixels = texture.GetPixels32();
                RequireEdgeCoverage(pixels, theme, 0, CellEdge.Left, 50);
                RequireEdgeCoverage(pixels, theme, 0, CellEdge.Right, 50);
                RequireEdgeCoverage(pixels, theme, 0, CellEdge.Bottom, 60);
                RequireEdgeCoverage(pixels, theme, 1, CellEdge.Left, 50);
                RequireEdgeCoverage(pixels, theme, 1, CellEdge.Right, 50);
                RequireEdgeCoverage(pixels, theme, 1, CellEdge.Bottom, 60);

                foreach (var edge in new[] { CellEdge.Left, CellEdge.Right, CellEdge.Top, CellEdge.Bottom })
                {
                    RequireEdgeCoverage(pixels, theme, 4, edge, TileSize);
                }

                var leftCapIndex = SwappedCapThemes.Contains(theme) ? 9 : 8;
                var rightCapIndex = SwappedCapThemes.Contains(theme) ? 8 : 9;
                RequireEdgeCoverage(pixels, theme, leftCapIndex, CellEdge.Right, 48);
                RequireEdgeCoverage(pixels, theme, leftCapIndex, CellEdge.Bottom, 60);
                RequireEdgeCoverage(pixels, theme, rightCapIndex, CellEdge.Left, 48);
                RequireEdgeCoverage(pixels, theme, rightCapIndex, CellEdge.Bottom, 60);

                RequireEdgeCoverage(pixels, theme, 10, CellEdge.Right, 48);
                RequireEdgeCoverage(pixels, theme, 11, CellEdge.Left, 48);
                RequireEdgeMatch(pixels, theme, 0, CellEdge.Left, 0, CellEdge.Right);
                RequireEdgeMatch(pixels, theme, 0, CellEdge.Right, 1, CellEdge.Left);
                RequireEdgeMatch(pixels, theme, leftCapIndex, CellEdge.Right, 0, CellEdge.Left);
                RequireEdgeMatch(pixels, theme, 0, CellEdge.Right, rightCapIndex, CellEdge.Left);
                RequireEdgeMatch(pixels, theme, 10, CellEdge.Right, 11, CellEdge.Left);

                var ascendingRightIndex = SwappedSlopeThemes.Contains(theme) ? 13 : 12;
                var ascendingLeftIndex = SwappedSlopeThemes.Contains(theme) ? 12 : 13;
                ValidateSlopeDirection(pixels, theme, ascendingRightIndex, true);
                ValidateSlopeDirection(pixels, theme, ascendingLeftIndex, false);

                if (string.Equals(theme, MasterTheme, StringComparison.Ordinal) &&
                    pixels.Any(IsMagentaFringeCandidate))
                {
                    throw new InvalidOperationException(
                        $"SpringVillage generated sheet still contains connected magenta fringe colors: {assetPath}");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static void RequireEdgeMatch(
            IReadOnlyList<Color32> pixels,
            string theme,
            int firstSpriteIndex,
            CellEdge firstEdge,
            int secondSpriteIndex,
            CellEdge secondEdge)
        {
            for (var offset = 0; offset < TileSize; offset++)
            {
                var first = GetCellEdgePixel(pixels, firstSpriteIndex, firstEdge, offset);
                var second = GetCellEdgePixel(pixels, secondSpriteIndex, secondEdge, offset);
                var firstOpaque = first.a >= AlphaOutputThreshold;
                var secondOpaque = second.a >= AlphaOutputThreshold;
                if (firstOpaque == secondOpaque)
                {
                    continue;
                }

                throw new InvalidOperationException(
                    $"{theme} seam alpha mismatch: sprite #{firstSpriteIndex + 1:00} {firstEdge} and " +
                    $"sprite #{secondSpriteIndex + 1:00} {secondEdge} differ at offset {offset}.");
            }
        }

        private static void RequireEdgeCoverage(
            Color32[] pixels,
            string theme,
            int zeroBasedSpriteIndex,
            CellEdge edge,
            int minimum)
        {
            var coverage = CountOpaqueEdgePixels(pixels, zeroBasedSpriteIndex, edge);
            if (coverage < minimum)
            {
                throw new InvalidOperationException(
                    $"{theme} sprite #{zeroBasedSpriteIndex + 1:00} {edge} seam coverage is " +
                    $"{coverage}/{TileSize}; expected at least {minimum}/{TileSize}.");
            }
        }

        private static int CountOpaqueEdgePixels(
            IReadOnlyList<Color32> pixels,
            int zeroBasedSpriteIndex,
            CellEdge edge)
        {
            var count = 0;
            for (var offset = 0; offset < TileSize; offset++)
            {
                if (GetCellEdgePixel(pixels, zeroBasedSpriteIndex, edge, offset).a >= AlphaOutputThreshold)
                {
                    count++;
                }
            }

            return count;
        }

        private static Color32 GetCellEdgePixel(
            IReadOnlyList<Color32> pixels,
            int zeroBasedSpriteIndex,
            CellEdge edge,
            int offset)
        {
            var rowFromTop = zeroBasedSpriteIndex / TilesPerAxis;
            var column = zeroBasedSpriteIndex % TilesPerAxis;
            var originX = column * TileSize;
            var originY = (TilesPerAxis - 1 - rowFromTop) * TileSize;
            var x = edge switch
            {
                CellEdge.Left => originX,
                CellEdge.Right => originX + TileSize - 1,
                _ => originX + offset
            };
            var y = edge switch
            {
                CellEdge.Bottom => originY,
                CellEdge.Top => originY + TileSize - 1,
                _ => originY + offset
            };
            return pixels[y * TileSize * TilesPerAxis + x];
        }

        private static void ValidateSlopeDirection(
            IReadOnlyList<Color32> pixels,
            string theme,
            int zeroBasedSpriteIndex,
            bool shouldAscendRight)
        {
            var leftHeight = AverageHighestOpaquePixel(pixels, zeroBasedSpriteIndex, 4, 20);
            var rightHeight = AverageHighestOpaquePixel(pixels, zeroBasedSpriteIndex, 44, 60);
            var heightDelta = rightHeight - leftHeight;
            if ((shouldAscendRight && heightDelta <= 4f) || (!shouldAscendRight && heightDelta >= -4f))
            {
                var expected = shouldAscendRight ? "ascending right" : "ascending left";
                throw new InvalidOperationException(
                    $"{theme} sprite #{zeroBasedSpriteIndex + 1:00} is not {expected}; " +
                    $"edge-height delta was {heightDelta:0.0} pixels.");
            }
        }

        private static float AverageHighestOpaquePixel(
            IReadOnlyList<Color32> pixels,
            int zeroBasedSpriteIndex,
            int startX,
            int endX)
        {
            var rowFromTop = zeroBasedSpriteIndex / TilesPerAxis;
            var column = zeroBasedSpriteIndex % TilesPerAxis;
            var originX = column * TileSize;
            var originY = (TilesPerAxis - 1 - rowFromTop) * TileSize;
            var total = 0f;
            var samples = 0;
            for (var localX = startX; localX < endX; localX++)
            {
                var highest = -1;
                for (var localY = 0; localY < TileSize; localY++)
                {
                    var pixel = pixels[(originY + localY) * TileSize * TilesPerAxis + originX + localX];
                    if (pixel.a >= AlphaOutputThreshold)
                    {
                        highest = localY;
                    }
                }

                if (highest < 0)
                {
                    continue;
                }

                total += highest;
                samples++;
            }

            return samples > 0 ? total / samples : -1f;
        }

        private static Sprite[] LoadSprites(string assetPath)
        {
            return AssetDatabase.LoadAllAssetsAtPath(assetPath)
                .OfType<Sprite>()
                .OrderBy(sprite => ParseSpriteNumber(sprite.name))
                .ToArray();
        }

        private static int ParseSpriteNumber(string name)
        {
            var separator = name.LastIndexOf('_');
            return separator >= 0 && int.TryParse(name[(separator + 1)..], out var number)
                ? number
                : int.MaxValue;
        }

        private static void EnsureFolderTree(string assetPath)
        {
            var parts = assetPath.Split('/');
            var current = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }

        private struct HistogramAccumulator
        {
            public long Red;
            public long Green;
            public long Blue;
            public int Count;
        }

        private readonly struct WeightedColor
        {
            public WeightedColor(byte red, byte green, byte blue, int count)
            {
                Red = red;
                Green = green;
                Blue = blue;
                Count = count;
            }

            public byte Red { get; }
            public byte Green { get; }
            public byte Blue { get; }
            public int Count { get; }
        }

        private sealed class PaletteBox
        {
            public PaletteBox(List<WeightedColor> colors)
            {
                Colors = colors;
                Recalculate();
            }

            public List<WeightedColor> Colors { get; }
            public int Population { get; private set; }
            public int LargestRange { get; private set; }
            private int SplitChannel { get; set; }

            public bool TrySplit(out PaletteBox first, out PaletteBox second)
            {
                first = null;
                second = null;
                if (Colors.Count < 2)
                {
                    return false;
                }

                Colors.Sort((left, right) => GetChannel(left, SplitChannel).CompareTo(GetChannel(right, SplitChannel)));
                var halfway = Population / 2;
                var running = 0;
                var split = 0;
                for (; split < Colors.Count - 1; split++)
                {
                    running += Colors[split].Count;
                    if (running >= halfway)
                    {
                        split++;
                        break;
                    }
                }

                split = Mathf.Clamp(split, 1, Colors.Count - 1);
                first = new PaletteBox(Colors.Take(split).ToList());
                second = new PaletteBox(Colors.Skip(split).ToList());
                return true;
            }

            public Color32 GetAverageColor()
            {
                long red = 0;
                long green = 0;
                long blue = 0;
                long count = 0;
                foreach (var color in Colors)
                {
                    red += color.Red * (long)color.Count;
                    green += color.Green * (long)color.Count;
                    blue += color.Blue * (long)color.Count;
                    count += color.Count;
                }

                return count > 0
                    ? new Color32((byte)(red / count), (byte)(green / count), (byte)(blue / count), byte.MaxValue)
                    : new Color32(255, 255, 255, 255);
            }

            private void Recalculate()
            {
                var minRed = 255;
                var minGreen = 255;
                var minBlue = 255;
                var maxRed = 0;
                var maxGreen = 0;
                var maxBlue = 0;
                Population = 0;

                foreach (var color in Colors)
                {
                    minRed = Math.Min(minRed, color.Red);
                    minGreen = Math.Min(minGreen, color.Green);
                    minBlue = Math.Min(minBlue, color.Blue);
                    maxRed = Math.Max(maxRed, color.Red);
                    maxGreen = Math.Max(maxGreen, color.Green);
                    maxBlue = Math.Max(maxBlue, color.Blue);
                    Population += color.Count;
                }

                var redRange = maxRed - minRed;
                var greenRange = maxGreen - minGreen;
                var blueRange = maxBlue - minBlue;
                LargestRange = Math.Max(redRange, Math.Max(greenRange, blueRange));
                SplitChannel = redRange >= greenRange && redRange >= blueRange
                    ? 0
                    : greenRange >= blueRange
                        ? 1
                        : 2;
            }

            private static int GetChannel(WeightedColor color, int channel)
            {
                return channel switch
                {
                    0 => color.Red,
                    1 => color.Green,
                    _ => color.Blue
                };
            }
        }

        private enum CellEdge
        {
            Left,
            Right,
            Top,
            Bottom
        }

        private readonly struct Condition
        {
            private Condition(Vector3Int position, int value)
            {
                Position = position;
                Value = value;
            }

            public Vector3Int Position { get; }
            public int Value { get; }

            public static readonly Condition NThis = new(
                new Vector3Int(0, 1, 0),
                RuleTile.TilingRuleOutput.Neighbor.This);
            public static readonly Condition NNot = new(
                new Vector3Int(0, 1, 0),
                RuleTile.TilingRuleOutput.Neighbor.NotThis);
            public static readonly Condition SThis = new(
                new Vector3Int(0, -1, 0),
                RuleTile.TilingRuleOutput.Neighbor.This);
            public static readonly Condition SNot = new(
                new Vector3Int(0, -1, 0),
                RuleTile.TilingRuleOutput.Neighbor.NotThis);
            public static readonly Condition WThis = new(
                new Vector3Int(-1, 0, 0),
                RuleTile.TilingRuleOutput.Neighbor.This);
            public static readonly Condition WNot = new(
                new Vector3Int(-1, 0, 0),
                RuleTile.TilingRuleOutput.Neighbor.NotThis);
            public static readonly Condition EThis = new(
                new Vector3Int(1, 0, 0),
                RuleTile.TilingRuleOutput.Neighbor.This);
            public static readonly Condition ENot = new(
                new Vector3Int(1, 0, 0),
                RuleTile.TilingRuleOutput.Neighbor.NotThis);
        }

        [Serializable]
        private sealed class PixelRoadValidationResult
        {
            public bool Valid;
            public int PixelSheets;
            public int Sprites;
            public int MasterRuleTiles;
            public int RuleOverrides;
            public int ManualTiles;
            public int TileSize;
            public int PaletteColorsPerTheme;
        }
    }
}
