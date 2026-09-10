using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>
    /// Creates only the independent, paintable non-stick wall RuleTile asset.
    /// Existing CompactRoad bitmap pixels/import settings and the black wall rule
    /// remain untouched. The caller places this tile in the physical non-stick
    /// map and its derived visual map; artwork alone does not assign magnetism.
    /// No scene, prefab, collider, palette or unrelated asset is changed here.
    /// </summary>
    public static class FoundryWallPanelAssets
    {
        public const string RulePath = "Assets/MagneticSpearPrototype/Data/IronFoundry/NoStickWallPanel_RuleTile.asset";
        public const string SourceRulePath = "Assets/MagneticSpearPrototype/Data/IronFoundry/IndustrialNeon_HalfMetre_RuleTile.asset";
        public const string AtlasPath = "Assets/MagneticSpearPrototype/Art/ImportedBackgrounds/Tiles/CompactRoadTiles/Themes/IndustrialNeon/IndustrialNeon_CompactRoad_16.png";

        // Verified against the existing importer metadata and atlas preview:
        // 53: horizontal warning hatch; 64: vertical warning hatch;
        // 55: quieter ochre metal plate. Numbers are ONE-based. The otherwise
        // useful 54 metal frame was deliberately excluded: its black centre can
        // read as a magnetic patch inside a non-stick wall at gameplay distance.
        private static readonly int[] ArtworkIndices = { 53, 64, 55 };
        private static readonly Rect[] ArtworkRects =
        {
            new Rect(64, 16, 16, 16), new Rect(112, 0, 16, 16),
            new Rect(96, 16, 16, 16)
        };

        /// <summary>
        /// Call explicitly from an editor migration. Creates and saves this ONE
        /// new asset if absent; otherwise validates and returns it without writing
        /// over later user edits. The three 16px/32PPU Sprite subassets reference the
        /// existing texture; no bitmap is created, copied, cropped or reimported.
        /// </summary>
        public static TileBase Ensure()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("플레이를 멈춘 뒤 비부착 벽 패널을 준비하세요.");
            var original = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(SourceRulePath);
            var source = original ? original.m_InstanceTile as CompactRoadConnectedRuleTile : null;
            if (!source || !original.m_Tile || source.m_TilingRules == null || source.m_TilingRules.Count == 0 ||
                string.IsNullOrEmpty(source.ConnectionGroup))
                throw new InvalidOperationException("기존 반미터 검정 벽의 연결 룰이 필요합니다.");
            var existing = AssetDatabase.LoadMainAssetAtPath(RulePath);
            if (existing)
            {
                if (!(existing is CompactRoadConnectedRuleTile panel))
                    throw new InvalidOperationException("패널 경로에 다른 종류의 기존 에셋이 있어 덮어쓰지 않았습니다: " + RulePath);
                Validate(panel, original, source);
                return panel;
            }
            if (!AssetDatabase.IsValidFolder("Assets/MagneticSpearPrototype/Data/IronFoundry"))
                throw new InvalidOperationException("기존 IronFoundry 데이터 폴더가 필요합니다.");
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(AtlasPath);
            var originals = AssetDatabase.LoadAllAssetsAtPath(AtlasPath).OfType<Sprite>().ToArray();
            if (!texture || texture.width != 128 || texture.height != 128)
                throw new InvalidOperationException("기존 128x128 IndustrialNeon CompactRoad 아틀라스를 확인하세요.");
            for (int i = 0; i < ArtworkIndices.Length; i++)
            {
                string name = "IndustrialNeon_CompactRoad_16_" + ArtworkIndices[i].ToString("00");
                var sprite = originals.SingleOrDefault(s => s.name == name);
                if (!sprite || sprite.rect != ArtworkRects[i])
                    throw new InvalidOperationException("원본 패널 조각의 이름 또는 영역이 달라 생성하지 않았습니다: " + name);
            }
            foreach (var rule in source.m_TilingRules)
                if (rule.m_Neighbors == null || rule.m_NeighborPositions == null ||
                    rule.m_Neighbors.Count != rule.m_NeighborPositions.Count)
                    throw new InvalidOperationException("검정 벽의 이웃 조건 기록이 불완전합니다.");

            var tile = ScriptableObject.CreateInstance<CompactRoadConnectedRuleTile>();
            var sprites = new List<Sprite>();
            try
            {
                for (int i = 0; i < ArtworkIndices.Length; i++)
                {
                    var sprite = Sprite.Create(texture, ArtworkRects[i], new Vector2(.5f, .5f), 32f, 0, SpriteMeshType.FullRect);
                    sprite.name = "NoStickWallPanel_CompactRoad_" + ArtworkIndices[i].ToString("00") + "_HalfMetre";
                    sprites.Add(sprite);
                }
                var horizontal = sprites[0]; var vertical = sprites[1]; var plate = sprites[2];
                tile.name = "NoStickWallPanel_RuleTile";
                tile.ConnectionGroup = source.ConnectionGroup;
                tile.m_DefaultSprite = vertical;
                tile.m_DefaultGameObject = null;
                tile.m_DefaultColliderType = Tile.ColliderType.Grid;
                tile.m_TilingRules = new List<RuleTile.TilingRule>(source.m_TilingRules.Count);
                foreach (var rule in source.m_TilingRules)
                {
                    bool horizontalEdge = Exposed(rule, Vector3Int.up) || Exposed(rule, Vector3Int.down);
                    // Copy the proven topology, not its black interior/cap sprites.
                    // Non-stick art remains visible at both exposed and joined cells.
                    tile.m_TilingRules.Add(new RuleTile.TilingRule
                    {
                        m_Id = rule.m_Id,
                        m_Neighbors = new List<int>(rule.m_Neighbors),
                        m_NeighborPositions = new List<Vector3Int>(rule.m_NeighborPositions),
                        m_RuleTransform = rule.m_RuleTransform,
                        m_RandomTransform = RuleTile.TilingRuleOutput.Transform.Fixed,
                        m_Output = RuleTile.TilingRuleOutput.OutputSprite.Single,
                        m_Sprites = new[] { horizontalEdge ? horizontal : vertical },
                        m_GameObject = null,
                        m_ColliderType = Tile.ColliderType.Grid
                    });
                }
                // A stable 1m warning/ochre-plate cadence avoids random per-cell
                // sparkling and black-centred frame tiles. It keeps
                // solid interiors visibly distinct from the magnetic black wall.
                // This is sprite lookup only, never a new bitmap or tint overlay.
                tile.ConfigureInteriorAtlas(new[]
                {
                    vertical, plate, vertical, plate,
                    vertical, plate, vertical, plate,
                    vertical, plate, vertical, plate,
                    vertical, plate, vertical, plate
                }, 4);
                tile.UpdateNeighborPositions();
                Validate(tile, original, source);
                AssetDatabase.CreateAsset(tile, RulePath);
                foreach (var sprite in sprites) AssetDatabase.AddObjectToAsset(sprite, tile);
                EditorUtility.SetDirty(tile);
                AssetDatabase.SaveAssetIfDirty(tile);
                return tile;
            }
            catch
            {
                // Never delete an existing/persisted asset on a partial failure.
                // Non-persistent objects are the only resources owned by this call.
                foreach (var sprite in sprites) if (sprite && !EditorUtility.IsPersistent(sprite)) Object.DestroyImmediate(sprite);
                if (tile && !EditorUtility.IsPersistent(tile)) Object.DestroyImmediate(tile);
                throw;
            }
        }

        private static bool Exposed(RuleTile.TilingRule rule, Vector3Int neighbor)
        {
            int index = rule.m_NeighborPositions.IndexOf(neighbor);
            return index >= 0 && rule.m_Neighbors[index] == RuleTile.TilingRuleOutput.Neighbor.NotThis;
        }

        private static void Validate(CompactRoadConnectedRuleTile tile, RuleOverrideTile original, CompactRoadConnectedRuleTile source)
        {
            if (tile.ConnectionGroup != source.ConnectionGroup ||
                !tile.RuleMatch(RuleTile.TilingRuleOutput.Neighbor.This, original) ||
                !source.RuleMatch(RuleTile.TilingRuleOutput.Neighbor.This, tile))
                throw new InvalidOperationException("노랑 패널과 기존 검정 벽의 연결 그룹이 다릅니다.");
            if (tile.m_TilingRules == null || tile.m_TilingRules.Count == 0 || !tile.HasInteriorAtlas ||
                tile.m_DefaultColliderType != Tile.ColliderType.Grid)
                throw new InvalidOperationException("노랑 패널의 실제 RuleTile/내부 패턴/격자 충돌 구성을 확인하세요.");
            var sprites = tile.m_TilingRules.SelectMany(r => r.m_Sprites ?? Array.Empty<Sprite>())
                .Concat(tile.InteriorAtlasSprites).Append(tile.m_DefaultSprite).Distinct().ToArray();
            if (sprites.Any(s => !s || AssetDatabase.GetAssetPath(s.texture) != AtlasPath ||
                s.rect.width != 16 || s.rect.height != 16 || Mathf.Abs(s.pixelsPerUnit - 32f) > .001f ||
                Mathf.Abs(s.bounds.size.x - .5f) > .001f || Mathf.Abs(s.bounds.size.y - .5f) > .001f))
                throw new InvalidOperationException("패널은 원본 CompactRoad의 16px/32PPU = 0.5m 조각만 사용해야 합니다.");
        }
    }
}
