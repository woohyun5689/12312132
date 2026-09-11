using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace MagneticSpearPrototype
{
    /// <summary>
    /// A RuleTile whose visual overrides still count as the same connected terrain.
    /// This lets two regional road brushes meet without exposing an unwanted border.
    /// </summary>
    [CreateAssetMenu(
        fileName = "CompactRoadConnectedRuleTile",
        menuName = "Magnetic Spear/Tiles/Compact Road Connected Rule Tile")]
    public sealed class CompactRoadConnectedRuleTile : RuleTile, ISerializationCallbackReceiver
    {
        [SerializeField]
        private string connectionGroup = "MagneticSpearCompactRoad";

        // Keep these custom fields visible to RuleOverrideTile.GetCustomFields:
        // its override instance retains its own atlas when the shared rules refresh.
        // All unconfigured theme brushes continue to use the original RuleTile.
        [SerializeField]
        private Sprite[] interiorAtlasSprites = Array.Empty<Sprite>();
        [SerializeField]
        private int interiorAtlasColumns = 16;
        [SerializeField] private bool continuousNoStickPanel;
        public bool ContinuousNoStickPanel => continuousNoStickPanel;
        private static readonly int ContinuousPanelProperty = Shader.PropertyToID("_FoundryContinuousNoStickPanels");

        public void ConfigureContinuousNoStickPanel() => continuousNoStickPanel = true;

        [NonSerialized] private Sprite[] validatedInteriorSprites;
        [NonSerialized] private int validatedInteriorColumns;
        [NonSerialized] private int validatedInteriorRows;
        [NonSerialized] private bool interiorAtlasValid;

        // Tilemap reads cross into native code. Reuse a neighbour's connectivity
        // only while evaluating this cell; no rule data or rendered output persists.
        [NonSerialized] private NeighborhoodReadScope neighborhoodReads;

        private struct NeighborhoodReadScope
        {
            public ITilemap Tilemap;
            public Vector3Int Position;
            public int Known;
            public int Connected;
        }

        public string ConnectionGroup
        {
            get => connectionGroup;
            set => connectionGroup = value;
        }

        public bool HasInteriorAtlas => ValidateInteriorAtlas();
        public int InteriorAtlasColumns => interiorAtlasColumns;
        public IReadOnlyList<Sprite> InteriorAtlasSprites => interiorAtlasSprites ?? Array.Empty<Sprite>();

        /// <summary>
        /// Supply equally sized sprites in bottom-left row-major order. An empty
        /// array disables the interior override. Invalid input leaves the tile intact.
        /// </summary>
        public void ConfigureInteriorAtlas(Sprite[] sprites, int columns)
        {
            if (sprites == null) throw new ArgumentNullException(nameof(sprites));
            if (columns <= 0) throw new ArgumentOutOfRangeException(nameof(columns), "Atlas columns must be positive.");
            if (sprites.Length % columns != 0)
                throw new ArgumentException("The interior atlas must contain complete rows.", nameof(sprites));
            for (int index = 0; index < sprites.Length; index++)
                if (!sprites[index]) throw new ArgumentException("The interior atlas contains a missing sprite.", nameof(sprites));

            interiorAtlasSprites = sprites.Length == 0 ? Array.Empty<Sprite>() : (Sprite[])sprites.Clone();
            interiorAtlasColumns = columns;
            InvalidateInteriorCache();
        }

        /// <summary>Stable atlas lookup across positive and negative grid coordinates.</summary>
        public Sprite InteriorSpriteAt(Vector3Int position)
        {
            if (!ValidateInteriorAtlas()) return null;
            int column = PositiveModulo(position.x, interiorAtlasColumns);
            int row = PositiveModulo(position.y, validatedInteriorRows);
            var sprite = interiorAtlasSprites[row * interiorAtlasColumns + column];
            // A deleted Sprite may become a Unity null without replacing the array.
            // Return to the original rule art rather than emitting an empty cell.
            if (!sprite) { InvalidateInteriorCache(); return null; }
            return sprite;
        }

        /// <summary>All eight neighbors must belong to this connected terrain group.</summary>
        public bool IsInterior(Vector3Int position, ITilemap tilemap)
        {
            if (tilemap == null) return false;
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                if (x == 0 && y == 0) continue;
                if (!ReadNeighborConnection(position + new Vector3Int(x, y, 0), tilemap)) return false;
            }
            return true;
        }

        public override void GetTileData(Vector3Int position, ITilemap tilemap, ref TileData tileData)
        {
            var previousReads = neighborhoodReads;
            neighborhoodReads = new NeighborhoodReadScope { Tilemap = tilemap, Position = position };
            try
            {
                base.GetTileData(position, tilemap, ref tileData);
                if (continuousNoStickPanel) EncodeContinuousPanel(position, tilemap, ref tileData);
                if (!ValidateInteriorAtlas() || !IsInterior(position, tilemap)) return;
                var sprite = InteriorSpriteAt(position);
                if (!sprite) return;
                // Border/corner selection, collision, color, flags and GameObjects
                // retain the base rule's values. Only a surrounded cell changes art.
                tileData.sprite = sprite;
                tileData.transform = Matrix4x4.identity;
            }
            finally
            {
                // Nested callbacks and exceptions must not leak a cell's reads
                // into another evaluation or a later paint/erase operation.
                neighborhoodReads = previousReads;
            }
        }

        public override bool RuleMatches(TilingRule rule, Vector3Int position, ITilemap tilemap,
            ref Matrix4x4 transform)
        {
            if (!ReferenceEquals(neighborhoodReads.Tilemap, tilemap) || tilemap == null ||
                neighborhoodReads.Position != position ||
                rule.m_RuleTransform != TilingRuleOutput.Transform.Fixed)
                return base.RuleMatches(rule, position, tilemap, ref transform);

            // Read the live lists: Inspector edits, custom rules and override
            // refreshes take effect immediately without a compiled-rule cache.
            int count = Math.Min(rule.m_Neighbors.Count, rule.m_NeighborPositions.Count);
            for (int index = 0; index < count; index++)
            {
                int condition = rule.m_Neighbors[index];
                // This sealed tile's RuleMatch treats every other value as "any".
                if (condition != TilingRuleOutput.Neighbor.This &&
                    condition != TilingRuleOutput.Neighbor.NotThis) continue;

                var offset = rule.m_NeighborPositions[index];
                if (!IsLocalNeighbor(offset))
                    return base.RuleMatches(rule, position, tilemap, ref transform);
                bool connected = ReadNeighborConnection(position + offset, tilemap);
                if (connected != (condition == TilingRuleOutput.Neighbor.This)) return false;
            }

            transform = Matrix4x4.identity;
            return true;
        }

        private bool EncodeContinuousPanel(Vector3Int position, ITilemap tilemap, ref TileData tileData)
        {
            var renderer = tilemap.GetComponent<TilemapRenderer>();
            var material = renderer ? renderer.sharedMaterial : null;
            if (!material || !material.HasProperty(ContinuousPanelProperty) ||
                material.GetFloat(ContinuousPanelProperty) < .5f) return false;
            int mask = 0;
            void Neighbor(Vector3Int offset, int bit)
            {
                var other = tilemap.GetTile(position + offset);
                if (RuleMatch(TilingRuleOutput.Neighbor.This, other)) mask |= 1 << bit;
                var panel = other is RuleOverrideTile wrapper ? wrapper.m_Tile as CompactRoadConnectedRuleTile :
                    other as CompactRoadConnectedRuleTile;
                if (panel && panel.continuousNoStickPanel) mask |= 1 << (bit + 4);
            }
            Neighbor(Vector3Int.left, 0);
            Neighbor(Vector3Int.right, 1);
            Neighbor(Vector3Int.down, 2);
            Neighbor(Vector3Int.up, 3);
            // Keep the selected steel sprite and transform. The shader uses
            // this metadata only to overlay a connected yellow outer rim.
            tileData.color = new Color(.25f, mask / 255f, .75f, 1f);
            // RuleTile normally only locks transforms. Lock this generated
            // color too, otherwise saved per-cell white can hide the rim marker.
            tileData.flags |= TileFlags.LockColor;
            return true;
        }

        private bool ReadNeighborConnection(Vector3Int cell, ITilemap tilemap)
        {
            var offset = cell - neighborhoodReads.Position;
            if (!ReferenceEquals(neighborhoodReads.Tilemap, tilemap) || tilemap == null ||
                !IsLocalNeighbor(offset))
                return RuleMatch(TilingRuleOutput.Neighbor.This, tilemap.GetTile(cell));

            int bit = 1 << ((offset.y + 1) * 3 + offset.x + 1);
            if ((neighborhoodReads.Known & bit) == 0)
            {
                bool connected = RuleMatch(TilingRuleOutput.Neighbor.This, tilemap.GetTile(cell));
                neighborhoodReads.Known |= bit;
                if (connected) neighborhoodReads.Connected |= bit;
            }
            return (neighborhoodReads.Connected & bit) != 0;
        }

        private static bool IsLocalNeighbor(Vector3Int offset) =>
            offset.z == 0 && offset.x >= -1 && offset.x <= 1 && offset.y >= -1 && offset.y <= 1;

        private bool ValidateInteriorAtlas()
        {
            if (ReferenceEquals(validatedInteriorSprites, interiorAtlasSprites) &&
                validatedInteriorColumns == interiorAtlasColumns) return interiorAtlasValid;
            validatedInteriorSprites = interiorAtlasSprites;
            validatedInteriorColumns = interiorAtlasColumns;
            validatedInteriorRows = 0;
            interiorAtlasValid = false;
            if (interiorAtlasSprites == null || interiorAtlasSprites.Length == 0 ||
                interiorAtlasColumns <= 0 || interiorAtlasSprites.Length % interiorAtlasColumns != 0) return false;
            for (int index = 0; index < interiorAtlasSprites.Length; index++)
                if (!interiorAtlasSprites[index]) return false;
            validatedInteriorRows = interiorAtlasSprites.Length / interiorAtlasColumns;
            interiorAtlasValid = true;
            return true;
        }

        private static int PositiveModulo(int value, int modulus)
        {
            int result = value % modulus;
            return result < 0 ? result + modulus : result;
        }

        private void InvalidateInteriorCache()
        {
            validatedInteriorSprites = null;
            validatedInteriorColumns = 0;
            validatedInteriorRows = 0;
            interiorAtlasValid = false;
        }

        // These callbacks only clear managed cache state and are safe on Unity's
        // serialization thread. Do not shadow RuleTile's own OnValidate callback.
        void ISerializationCallbackReceiver.OnBeforeSerialize() => InvalidateInteriorCache();
        void ISerializationCallbackReceiver.OnAfterDeserialize() => InvalidateInteriorCache();

        public override bool RuleMatch(int neighbor, TileBase other)
        {
            CompactRoadConnectedRuleTile candidate = null;
            if (other is RuleOverrideTile overrideTile)
            {
                candidate = overrideTile.m_Tile as CompactRoadConnectedRuleTile;
            }
            else
            {
                candidate = other as CompactRoadConnectedRuleTile;
            }

            bool sameGroup = candidate != null &&
                             string.Equals(
                                 candidate.connectionGroup,
                                 connectionGroup,
                                 System.StringComparison.Ordinal);
            switch (neighbor)
            {
                case TilingRuleOutput.Neighbor.This:
                    return sameGroup;
                case TilingRuleOutput.Neighbor.NotThis:
                    return !sameGroup;
                default:
                    return true;
            }
        }
    }
}
