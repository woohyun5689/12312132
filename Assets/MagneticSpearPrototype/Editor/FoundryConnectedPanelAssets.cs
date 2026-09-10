using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Native pixel caps over the material's continuous panel surface.</summary>
    public static class FoundryConnectedPanelAssets
    {
        public const string TexturePath = "Assets/MagneticSpearPrototype/Art/FoundryInterior/FoundryConnectedRims.png";
        public const int AtlasSize = 128, CellPixels = 16, LogicalPixels = 8, Columns = 8;
        private const int SpriteCount = 64, RuleCount = 47;
        private const string MaterialPath = "Assets/MagneticSpearPrototype/Data/IronFoundry/RuleTileTerrain/RuleTileTerrain.mat";
        private const string ScenePath = "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity";
        private const string SpritePrefix = "FoundryConnectedRim_";
        private const int N = 1, NE = 2, E = 4, SE = 8, S = 16, SW = 32, W = 64, NW = 128;
        private static readonly Vector3Int[] Neighbors =
        {
            new(-1, 1, 0), new(0, 1, 0), new(1, 1, 0), new(-1, 0, 0),
            new(1, 0, 0), new(-1, -1, 0), new(0, -1, 0), new(1, -1, 0)
        };
        private static readonly int[] NeighborBits = { NW, N, NE, W, E, SW, S, SE };

        [MenuItem("Tools/자기창/화면/연결 철판과 금속 테두리 적용")]
        [CliCommand("foundry_apply_connected_panels", "Build native 2x2-pixel exposed-edge caps and configure only the foundry override/material. Retain the current interior atlas, source tilemaps and physics. Saves assets and schedules bounded visual refresh; never saves the scene.")]
        public static object Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("컴파일이 완료된 Edit 모드에서 적용하세요.");
            var scene = SceneManager.GetActiveScene();
            var terrain = Object.FindFirstObjectByType<FoundryRuleTileTerrain>();
            if (scene.path != ScenePath || !terrain || terrain.gameObject.scene != scene ||
                !terrain.isActiveAndEnabled || !terrain.IsReady || terrain.BuildPending || !terrain.VisualMap)
                throw new InvalidOperationException("IronFoundry의 기존 룰타일 표시 갱신을 먼저 완료하세요.");
            var rule = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(FoundryRuleTileTerrainPass.RulePath);
            if (!rule || terrain.Rule != rule || rule.m_InstanceTile is not CompactRoadConnectedRuleTile instance ||
                !instance.HasInteriorAtlas || instance.InteriorAtlasColumns != 16 || instance.InteriorAtlasSprites.Count != 256)
                throw new InvalidOperationException("현재 반미터 룰타일과 256개 중앙 스프라이트 연결이 필요합니다.");
            var renderer = terrain.VisualMap.GetComponent<TilemapRenderer>();
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (!material || !renderer || renderer.sharedMaterial != material ||
                !material.HasProperty("_FoundryContinuousPanels") || !material.HasProperty("_FoundryPanelTex"))
                throw new InvalidOperationException("기존 지형 전용 머티리얼의 연결 철판 셰이더를 먼저 준비하세요.");
            var panel = AssetDatabase.LoadAssetAtPath<Texture2D>(FoundryInteriorTileAssets.TexturePath);
            if (!panel || panel.width != 256 || panel.height != 256 ||
                instance.InteriorAtlasSprites.Any(sprite => sprite.texture != panel))
                throw new InvalidOperationException("현재 중앙 철판 텍스처 연결이 다릅니다.");

            int[] masks = CanonicalMasks();
            ValidateOriginalMapping(rule, masks);
            var interiors = instance.InteriorAtlasSprites.ToArray();
            string sharedRuleBefore = EditorJsonUtility.ToJson(rule.m_Tile);
            var pixels = BuildAtlasPixels();
            var texture = WriteAndImport(pixels);
            var existing = AssetDatabase.LoadAllAssetsAtPath(FoundryRuleTileTerrainPass.RulePath)
                .OfType<Sprite>().ToDictionary(sprite => sprite.name, sprite => sprite);
            // Validate every reused sprite before remapping the live override.
            for (int index = 0; index < SpriteCount; index++)
                if (existing.TryGetValue(SpriteName(index), out var sprite)) ValidateSprite(sprite, texture, index);

            Undo.RecordObjects(new Object[] { rule, instance, material }, "연결 철판 테두리 적용");
            var caps = new Sprite[SpriteCount];
            int created = 0;
            for (int index = 0; index < SpriteCount; index++)
            {
                if (!existing.TryGetValue(SpriteName(index), out var sprite))
                {
                    sprite = Sprite.Create(texture, SpriteRect(index), new Vector2(.5f, .5f), 32f, 0, SpriteMeshType.FullRect);
                    sprite.name = SpriteName(index);
                    AssetDatabase.AddObjectToAsset(sprite, rule);
                    created++;
                }
                caps[index] = sprite;
            }
            // Originals are stable source keys. Current overrides may already be caps.
            foreach (var pair in rule.m_Sprites)
                pair.m_OverrideSprite = caps[OriginalIndex(pair.m_OriginalSprite)];
            rule.Override();
            if (rule.m_InstanceTile != instance || !instance.HasInteriorAtlas || instance.InteriorAtlasColumns != 16 ||
                !instance.InteriorAtlasSprites.SequenceEqual(interiors))
                throw new InvalidOperationException("중앙 아틀라스 연결이 보존되지 않았습니다.");
            if (EditorJsonUtility.ToJson(rule.m_Tile) != sharedRuleBefore)
                throw new InvalidOperationException("공유 원본 룰타일이 변경되었습니다.");
            material.SetFloat("_FoundryContinuousPanels", 1f);
            material.SetTexture("_FoundryPanelTex", panel);
            EditorUtility.SetDirty(instance);
            EditorUtility.SetDirty(rule);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(rule);
            AssetDatabase.SaveAssetIfDirty(material);
            FoundryInteriorTileAssets.BeginRefresh(terrain.VisualMap);
            return new { createdSprites = created, reusedSprites = SpriteCount - created,
                sharedRulesUnchanged = true, interiorAtlasPreserved = true, status = Status(),
                refresh = FoundryInteriorTileAssets.Status() };
        }

        [CliCommand("foundry_connected_panels_status", "Read the foundry connected-cap mappings and exact canonical neighbor-mask metadata without modifying assets or the scene.")]
        public static object Status()
        {
            var rule = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(FoundryRuleTileTerrainPass.RulePath);
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
            var masks = CanonicalMasks();
            var instance = rule ? rule.m_InstanceTile as CompactRoadConnectedRuleTile : null;
            int mapped = rule ? rule.m_Sprites.Count(pair => pair.m_OverrideSprite &&
                pair.m_OverrideSprite.texture == texture &&
                pair.m_OverrideSprite.rect == pair.m_OriginalSprite.rect) : 0;
            return new { texture = TexturePath, atlasSize = AtlasSize, logicalPixelSize = 2,
                sprites = SpriteCount, canonicalMasks = masks.Length, mappedOriginalSprites = mapped,
                materialEnabled = material && material.HasProperty("_FoundryContinuousPanels") &&
                    material.GetFloat("_FoundryContinuousPanels") > .5f,
                interiorSprites = instance?.InteriorAtlasSprites.Count ?? 0,
                ordering = "Original atlas: columns left-to-right, rows top-to-bottom; Rect.y uses Unity bottom-left origin",
                bitOrder = "N=1, NE=2, E=4, SE=8, S=16, SW=32, W=64, NW=128",
                metadata = Enumerable.Range(0, SpriteCount).Select(index => MaskMetadata(index, masks)).ToArray() };
        }

        // Exact normalization and ascending order used by CompactRoadTilePipeline.
        public static int[] CanonicalMasks()
        {
            var values = new SortedSet<int>();
            for (int raw = 0; raw < 256; raw++)
            {
                int mask = raw & (N | E | S | W);
                if (Has(raw, N | NE | E)) mask |= NE;
                if (Has(raw, E | SE | S)) mask |= SE;
                if (Has(raw, S | SW | W)) mask |= SW;
                if (Has(raw, W | NW | N)) mask |= NW;
                values.Add(mask);
            }
            return values.ToArray();
        }

        public static Rect SpriteRect(int index)
        {
            if (index < 0 || index >= SpriteCount) throw new ArgumentOutOfRangeException(nameof(index));
            return new Rect(index % Columns * CellPixels, (Columns - 1 - index / Columns) * CellPixels, CellPixels, CellPixels);
        }

        public static Color32[] BuildAtlasPixels()
        {
            var pixels = new Color32[AtlasSize * AtlasSize];
            var masks = CanonicalMasks();
            if (masks.Length != RuleCount) throw new InvalidOperationException("47개 원본 룰 마스크가 필요합니다.");
            for (int index = 0; index < SpriteCount; index++)
            {
                int mask = index < masks.Length ? masks[index] : 255;
                var rect = SpriteRect(index);
                for (int y = 0; y < LogicalPixels; y++) for (int x = 0; x < LogicalPixels; x++)
                {
                    int distance = CapDistance(mask, x, y, out int direction);
                    Color32 color = distance < 2 ? CapColor(direction, distance) : new Color32(0, 0, 0, 0);
                    for (int dy = 0; dy < 2; dy++) for (int dx = 0; dx < 2; dx++)
                        pixels[(int)rect.x + x * 2 + dx + ((int)rect.y + y * 2 + dy) * AtlasSize] = color;
                }
            }
            return pixels;
        }

        public static int CapDistance(int mask, int logicalX, int logicalY) =>
            CapDistance(mask, logicalX, logicalY, out _);

        private static int CapDistance(int mask, int x, int y, out int direction)
        {
            if (mask < 0 || mask > 255 || x < 0 || x >= LogicalPixels || y < 0 || y >= LogicalPixels)
                throw new ArgumentOutOfRangeException("Mask and logical pixel must be in the atlas domain.");
            int best = int.MaxValue, chosen = N;
            // Priority at exact corner ties: top, right, left, bottom. No new colors or dithering.
            void Consider(int candidate, int side)
            { if (candidate < best) { best = candidate; chosen = side; } }
            if (!Has(mask, N)) Consider(7 - y, N);
            if (!Has(mask, E)) Consider(7 - x, E);
            if (!Has(mask, W)) Consider(x, W);
            if (!Has(mask, S)) Consider(y, S);
            // A missing diagonal rounds the inside corner only within its two-pixel cap.
            // Its dominant distance selects the side bevel that continues into the adjoining cell.
            if (!Has(mask, NE)) Consider(Math.Max(7 - x, 7 - y), 7 - x > 7 - y ? E : N);
            if (!Has(mask, NW)) Consider(Math.Max(x, 7 - y), x > 7 - y ? W : N);
            if (!Has(mask, SE)) Consider(Math.Max(7 - x, y), 7 - x >= y ? E : S);
            if (!Has(mask, SW)) Consider(Math.Max(x, y), x >= y ? W : S);
            direction = chosen;
            return best;
        }

        private static Color32 CapColor(int side, int depth)
        {
            int rgb = side switch
            {
                N => depth == 0 ? 0x5C7884 : 0x2B333C,
                E => depth == 0 ? 0x2B333C : 0x193041,
                W => depth == 0 ? 0x051018 : 0x0F2332,
                _ => depth == 0 ? 0x04090F : 0x0F2332
            };
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }

        private static Texture2D WriteAndImport(Color32[] pixels)
        {
            if (!AssetDatabase.IsValidFolder(Path.GetDirectoryName(TexturePath)?.Replace('\\', '/')))
                throw new InvalidOperationException("기존 FoundryInterior 아트 폴더가 없습니다.");
            var native = new Texture2D(AtlasSize, AtlasSize, TextureFormat.RGBA32, false, false);
            try { native.SetPixels32(pixels); native.Apply(false, false); File.WriteAllBytes(TexturePath, native.EncodeToPNG()); }
            finally { Object.DestroyImmediate(native); }
            AssetDatabase.ImportAsset(TexturePath, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(TexturePath) as TextureImporter;
            if (!importer) throw new InvalidOperationException("생성된 테두리 PNG 임포터가 없습니다.");
            importer.textureType = TextureImporterType.Default;
            importer.maxTextureSize = AtlasSize;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.crunchedCompression = false;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = false;
            importer.isReadable = true;
            importer.SaveAndReimport();
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
            if (!texture || texture.width != AtlasSize || texture.height != AtlasSize ||
                !texture.isReadable || !texture.GetPixels32().SequenceEqual(pixels))
                throw new InvalidOperationException("테두리 PNG 임포트가 원본 128×128 픽셀/알파와 다릅니다.");
            return texture;
        }

        private static void ValidateSprite(Sprite sprite, Texture2D texture, int index)
        {
            if (sprite.texture != texture || sprite.rect != SpriteRect(index) ||
                !Mathf.Approximately(sprite.pixelsPerUnit, 32f) || sprite.pivot != Vector2.one * 8f ||
                sprite.vertices.Length != 4 || sprite.triangles.Length != 6)
                throw new InvalidOperationException("기존 테두리 스프라이트 설정이 다릅니다: " + sprite.name);
        }

        private static int OriginalIndex(Sprite sprite)
        {
            if (!sprite || !sprite.texture || sprite.texture.width != AtlasSize || sprite.texture.height != AtlasSize)
                throw new InvalidOperationException("원본 룰 스프라이트의 128×128 아틀라스를 확인하세요.");
            var rect = sprite.rect;
            int column = Mathf.RoundToInt(rect.x / CellPixels), row = Mathf.RoundToInt(rect.y / CellPixels);
            int index = (Columns - 1 - row) * Columns + column;
            if (column < 0 || column >= Columns || row < 0 || row >= Columns || rect != SpriteRect(index))
                throw new InvalidOperationException("원본 룰 스프라이트의 16px rect가 다릅니다: " + sprite.name);
            return index;
        }

        private static void ValidateOriginalMapping(RuleOverrideTile rule, int[] masks)
        {
            if (!rule.m_Tile || masks.Length != RuleCount || rule.m_Tile.m_TilingRules.Count != RuleCount ||
                rule.m_Sprites.Count != SpriteCount || rule.m_Sprites.Any(pair => !pair.m_OriginalSprite) ||
                rule.m_Sprites.Select(pair => OriginalIndex(pair.m_OriginalSprite)).Distinct().Count() != SpriteCount ||
                rule.m_Sprites.Select(pair => pair.m_OriginalSprite).Distinct().Count() != SpriteCount)
                throw new InvalidOperationException("원본 47개 룰과 64개 스프라이트 매핑을 확인하세요.");
            if (OriginalIndex(rule.m_Tile.m_DefaultSprite) != Array.IndexOf(masks, 255))
                throw new InvalidOperationException("원본 기본 스프라이트가 내부 타일이 아닙니다.");
            for (int index = 0; index < RuleCount; index++)
            {
                var entry = rule.m_Tile.m_TilingRules[index];
                if (entry.m_Sprites == null || entry.m_Sprites.Length == 0 || OriginalIndex(entry.m_Sprites[0]) != index ||
                    entry.m_RuleTransform != RuleTile.TilingRuleOutput.Transform.Fixed || entry.m_Neighbors.Count != 8 ||
                    entry.m_NeighborPositions.Count != 8)
                    throw new InvalidOperationException("원본 룰 번호/방향이 변경되었습니다: " + index);
                for (int neighbor = 0; neighbor < Neighbors.Length; neighbor++)
                {
                    int position = entry.m_NeighborPositions.IndexOf(Neighbors[neighbor]);
                    int bit = NeighborBits[neighbor], mask = masks[index];
                    bool irrelevant = bit == NE && !Has(mask, N | E) || bit == SE && !Has(mask, S | E) ||
                        bit == SW && !Has(mask, S | W) || bit == NW && !Has(mask, N | W);
                    int expected = irrelevant ? 0 : Has(mask, bit) ? 1 : 2;
                    if (position < 0 || entry.m_Neighbors[position] != expected)
                        throw new InvalidOperationException("원본 마스크 조건이 다릅니다: " + index);
                }
            }
        }

        private static object MaskMetadata(int index, int[] masks)
        {
            int mask = index < masks.Length ? masks[index] : 255;
            var rect = SpriteRect(index);
            int opaque = 0;
            for (int y = 0; y < LogicalPixels; y++) for (int x = 0; x < LogicalPixels; x++)
                if (CapDistance(mask, x, y) < 2) opaque++;
            string[] names = { "N", "E", "S", "W" };
            int[] sides = { N, E, S, W };
            string[] corners = { "NE", "SE", "SW", "NW" };
            int[] diagonals = { NE, SE, SW, NW }, adjacent = { N | E, E | S, S | W, W | N };
            return new { index, sprite = SpriteName(index), mask, canonicalRule = index < masks.Length,
                rect = new { x = rect.x, y = rect.y, width = rect.width, height = rect.height },
                exposedEdges = Enumerable.Range(0, 4).Where(i => !Has(mask, sides[i])).Select(i => names[i]).ToArray(),
                concaveCorners = Enumerable.Range(0, 4).Where(i => Has(mask, adjacent[i]) && !Has(mask, diagonals[i]))
                    .Select(i => corners[i]).ToArray(), opaqueLogicalPixels = opaque, transparentLogicalPixels = 64 - opaque };
        }

        private static bool Has(int value, int flags) => (value & flags) == flags;
        private static string SpriteName(int index) => SpritePrefix + index.ToString("00");
    }
}
