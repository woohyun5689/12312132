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

        [NonSerialized] private Sprite[] validatedInteriorSprites;
        [NonSerialized] private int validatedInteriorColumns;
        [NonSerialized] private int validatedInteriorRows;
        [NonSerialized] private bool interiorAtlasValid;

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
                if (!RuleMatch(TilingRuleOutput.Neighbor.This,
                        tilemap.GetTile(position + new Vector3Int(x, y, 0)))) return false;
            }
            return true;
        }

        public override void GetTileData(Vector3Int position, ITilemap tilemap, ref TileData tileData)
        {
            base.GetTileData(position, tilemap, ref tileData);
            if (!ValidateInteriorAtlas() || !IsInterior(position, tilemap)) return;
            var sprite = InteriorSpriteAt(position);
            if (!sprite) return;
            // Border/corner selection, collision, color, flags and GameObjects
            // retain the base rule's values. Only a surrounded cell changes art.
            tileData.sprite = sprite;
            tileData.transform = Matrix4x4.identity;
        }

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
