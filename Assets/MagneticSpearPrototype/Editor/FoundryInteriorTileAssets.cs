using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    [InitializeOnLoad]
    public static class FoundryInteriorTileAssets
    {
        public const string TexturePath = "Assets/MagneticSpearPrototype/Art/FoundryInterior/FoundrySteelInterior.png";
        private const int AtlasSize = 256, CellPixels = 16, Columns = AtlasSize / CellPixels, Chunk = 32;
        private static Tilemap refreshing;
        private static readonly List<BoundsInt> chunks = new();
        private static readonly TileBase[] cells = new TileBase[Chunk * Chunk];
        private static int next, refreshedCells;
        private static string error;

        static FoundryInteriorTileAssets() => EditorApplication.update += Tick;

        [MenuItem("Tools/자기창/화면/중앙 철판 타일 적용")]
        [CliCommand("foundry_apply_interior_tiles", "Import the generated center steel atlas, configure only the foundry RuleOverrideTile instance, and refresh the existing visual Tilemap in bounded chunks. No source tile or collision edits; does not save the scene.")]
        public static object Apply()
        {
            RequireEditMode();
            var terrain = Terrain();
            if (!terrain.IsReady || terrain.BuildPending) throw new InvalidOperationException("기존 룰타일 표시 갱신을 먼저 완료하세요.");
            AssetDatabase.ImportAsset(TexturePath, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(TexturePath) as TextureImporter;
            if (!importer) throw new InvalidOperationException("새 중앙 철판 PNG가 필요합니다.");
            importer.textureType = TextureImporterType.Default;
            importer.maxTextureSize = AtlasSize;
            importer.npotScale = TextureImporterNPOTScale.ToNearest;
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
            if (!texture || texture.width != AtlasSize || texture.height != AtlasSize)
                throw new InvalidOperationException("중앙 아틀라스는 임포트 후 256×256이어야 합니다.");
            if (texture.GetPixels32().Any(p => p.a != 255)) throw new InvalidOperationException("중앙 타일에는 투명한 구멍이 없어야 합니다.");
            var rule = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(FoundryRuleTileTerrainPass.RulePath);
            if (rule != terrain.Rule || rule.m_InstanceTile is not CompactRoadConnectedRuleTile instance)
                throw new InvalidOperationException("현재 씬의 반미터 룰타일 연결을 확인하세요.");
            var existing = AssetDatabase.LoadAllAssetsAtPath(FoundryRuleTileTerrainPass.RulePath)
                .OfType<Sprite>().ToDictionary(s => s.name, s => s);
            var sprites = new Sprite[Columns * Columns];
            for (int y = 0; y < Columns; y++) for (int x = 0; x < Columns; x++)
            {
                string name = $"FoundryInterior_{x:00}_{y:00}";
                if (!existing.TryGetValue(name, out var sprite))
                {
                    sprite = Sprite.Create(texture, new Rect(x * CellPixels, y * CellPixels, CellPixels, CellPixels),
                        new Vector2(.5f, .5f), 32f, 0, SpriteMeshType.FullRect);
                    sprite.name = name;
                    AssetDatabase.AddObjectToAsset(sprite, rule);
                }
                if (sprite.texture != texture || sprite.rect != new Rect(x * CellPixels, y * CellPixels, CellPixels, CellPixels) ||
                    !Mathf.Approximately(sprite.pixelsPerUnit, 32f)) throw new InvalidOperationException("기존 중앙 스프라이트 설정이 다릅니다: " + name);
                sprites[x + y * Columns] = sprite;
            }
            Undo.RecordObject(instance, "중앙 철판 아틀라스 연결");
            instance.ConfigureInteriorAtlas(sprites, Columns);
            // RuleOverrideTile retains custom instance fields during Override.
            // The shared master and every other theme remain unconfigured.
            rule.Override();
            if (!instance.HasInteriorAtlas) throw new InvalidOperationException("중앙 아틀라스 연결이 보존되지 않았습니다.");
            EditorUtility.SetDirty(instance);
            EditorUtility.SetDirty(rule);
            AssetDatabase.SaveAssetIfDirty(rule);
            BeginRefresh(terrain.VisualMap);
            return Status();
        }

        public static void BeginRefresh(Tilemap map)
        {
            refreshing = map; chunks.Clear(); next = refreshedCells = 0; error = null;
            var bounds = map.cellBounds;
            for (int y = Mathf.FloorToInt(bounds.yMin / (float)Chunk) * Chunk; y < bounds.yMax; y += Chunk)
                for (int x = Mathf.FloorToInt(bounds.xMin / (float)Chunk) * Chunk; x < bounds.xMax; x += Chunk)
                    chunks.Add(new BoundsInt(x, y, 0, Chunk, Chunk, 1));
        }

        private static void Tick()
        {
            if (!refreshing || error != null || EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
            Advance(60, 24);
        }

        [CliCommand("foundry_interior_tiles_step", "Refresh a bounded portion of the current visual terrain using the saved center atlas. No gameplay tile edits.")]
        public static object Step()
        {
            RequireEditMode();
            if (refreshing && error == null) Advance(300, 48);
            return Status();
        }

        private static void Advance(int milliseconds, int maxChunks)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int processed = 0;
            try
            {
                while (next < chunks.Count && processed < maxChunks && (processed == 0 || watch.ElapsedMilliseconds < milliseconds))
                {
                    var bounds = chunks[next++];
                    Array.Clear(cells, 0, cells.Length);
                    refreshing.GetTilesBlockNonAlloc(bounds, cells);
                    for (int i = 0; i < cells.Length; i++) if (cells[i])
                    {
                        refreshing.RefreshTile(new Vector3Int(bounds.xMin + i % Chunk, bounds.yMin + i / Chunk, 0));
                        refreshedCells++;
                    }
                    processed++;
                }
                if (next == chunks.Count)
                {
                    EditorUtility.SetDirty(refreshing);
                    EditorSceneManager.MarkSceneDirty(refreshing.gameObject.scene);
                    refreshing = null;
                    SceneView.RepaintAll();
                }
            }
            catch (Exception exception) { error = exception.Message; Debug.LogException(exception); }
        }

        [CliCommand("foundry_interior_tiles_status", "Read center atlas and bounded visual refresh status.")]
        public static object Status()
        {
            var rule = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(FoundryRuleTileTerrainPass.RulePath);
            var instance = rule ? rule.m_InstanceTile as CompactRoadConnectedRuleTile : null;
            return new { configured = instance && instance.HasInteriorAtlas, texture = TexturePath,
                spriteCount = instance?.InteriorAtlasSprites.Count ?? 0, atlasColumns = instance?.InteriorAtlasColumns ?? 0,
                pending = refreshing != null, completedChunks = next, totalChunks = chunks.Count, refreshedCells, error };
        }

        private static FoundryRuleTileTerrain Terrain()
        {
            var terrain = Object.FindFirstObjectByType<FoundryRuleTileTerrain>();
            if (!terrain || terrain.gameObject.scene.path != "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity")
                throw new InvalidOperationException("IronFoundry 씬의 룰타일 표시가 필요합니다.");
            return terrain;
        }

        private static void RequireEditMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("씬 타일 편집은 Edit 모드에서 실행하세요.");
        }
    }
}
