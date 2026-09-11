using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace MagneticSpearPrototype.Editor
{
    // This remains a distinct non-stick brush in the normal physics tilemap,
    // while sharing all actual sprite assets with the existing steel wall.
    public static class FoundryWallPanelAssets
    {
        public const string RulePath = "Assets/MagneticSpearPrototype/Data/IronFoundry/NoStickWallPanel_RuleTile.asset";
        public const string SourceRulePath = "Assets/MagneticSpearPrototype/Data/IronFoundry/IndustrialNeon_HalfMetre_RuleTile.asset";
        public const string AtlasPath = "Assets/MagneticSpearPrototype/Art/ImportedBackgrounds/Tiles/CompactRoadTiles/Themes/IndustrialNeon/IndustrialNeon_CompactRoad_16.png";

        public static TileBase Ensure()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("플레이를 멈춘 뒤 비부착 벽 타일을 준비하세요.");
            var original = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(SourceRulePath);
            var source = original ? original.m_InstanceTile as CompactRoadConnectedRuleTile : null;
            if (!source || source.m_TilingRules == null || source.m_TilingRules.Count == 0 ||
                string.IsNullOrEmpty(source.ConnectionGroup))
                throw new InvalidOperationException("기존 철 벽의 연결 룰이 필요합니다.");

            var existing = AssetDatabase.LoadMainAssetAtPath(RulePath);
            if (existing)
            {
                if (existing is not CompactRoadConnectedRuleTile panel)
                    throw new InvalidOperationException("비부착 타일 경로에 다른 종류의 자산이 있습니다.");
                Validate(panel, original, source);
                return panel;
            }

            var tile = ScriptableObject.CreateInstance<CompactRoadConnectedRuleTile>();
            try
            {
                // Copy the resolved override rules: border, corner and all 256
                // interior slices keep references to the original steel assets.
                EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(source), tile);
                tile.name = "NoStickWallPanel_RuleTile";
                tile.hideFlags = HideFlags.None;
                tile.ConfigureContinuousNoStickPanel();
                tile.UpdateNeighborPositions();
                Validate(tile, original, source);
                AssetDatabase.CreateAsset(tile, RulePath);
                AssetDatabase.SaveAssetIfDirty(tile);
                return tile;
            }
            catch
            {
                if (tile && !EditorUtility.IsPersistent(tile)) UnityEngine.Object.DestroyImmediate(tile);
                throw;
            }
        }

        private static void Validate(CompactRoadConnectedRuleTile tile, RuleOverrideTile original,
            CompactRoadConnectedRuleTile source)
        {
            if (tile.ConnectionGroup != source.ConnectionGroup ||
                !tile.RuleMatch(RuleTile.TilingRuleOutput.Neighbor.This, original) ||
                !source.RuleMatch(RuleTile.TilingRuleOutput.Neighbor.This, tile))
                throw new InvalidOperationException("비부착 벽과 기존 철 벽의 연결 그룹이 다릅니다.");
            if (tile.m_TilingRules == null || tile.m_TilingRules.Count == 0 ||
                !tile.m_DefaultSprite || !tile.HasInteriorAtlas ||
                tile.m_DefaultColliderType != Tile.ColliderType.Grid)
                throw new InvalidOperationException("비부착 철 벽의 스프라이트와 격자 충돌 구성이 필요합니다.");
        }
    }

    // Reimporting sprite references does not re-enable the terrain component.
    // Refresh the affected display cells once the assets are available, so an
    // already open scene cannot keep a missing or outdated cached sprite.
    public sealed class FoundryWallPanelSpriteRefresh : AssetPostprocessor
    {
        [InitializeOnLoadMethod]
        private static void AfterScriptReload()
        {
            EditorApplication.delayCall -= Refresh;
            EditorApplication.delayCall += Refresh;
        }

        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets,
            string[] movedAssets, string[] movedFromAssetPaths)
        {
            foreach (var path in importedAssets)
            {
                if (path != FoundryWallPanelAssets.RulePath && path != FoundryWallPanelAssets.SourceRulePath &&
                    path != "Assets/MagneticSpearPrototype/Data/IronFoundry/RuleTileTerrain/RuleTileTerrain.mat" &&
                    path != "Assets/MagneticSpearPrototype/Shaders/FoundrySpriteTone.shader")
                    continue;
                EditorApplication.delayCall -= Refresh;
                EditorApplication.delayCall += Refresh;
                break;
            }
        }

        private static void Refresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += Refresh;
                return;
            }
            foreach (var owner in UnityEngine.Object.FindObjectsByType<FoundryRuleTileTerrain>(FindObjectsSortMode.None))
            {
                if (!owner.isActiveAndEnabled || !owner.AutoSyncInEditor ||
                    !owner.gameObject.scene.IsValid() || !owner.gameObject.scene.isLoaded ||
                    UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(owner.gameObject.scene)) continue;
                owner.RefreshWallPanelSprites();
            }
        }
    }
}
