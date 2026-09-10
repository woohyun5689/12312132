using UnityEngine;
using UnityEngine.Tilemaps;

namespace MagneticSpearPrototype
{
    [CreateAssetMenu(menuName = "Iron Foundry/Connected Terrain Tile")]
    public sealed class FoundryTerrainTile : TileBase
    {
        public Sprite[] edges = new Sprite[16];

        public override void GetTileData(Vector3Int position, ITilemap tilemap, ref TileData tileData)
        {
            int mask = 0;
            if (!tilemap.GetTile(position + Vector3Int.up)) mask |= 1;
            if (!tilemap.GetTile(position + Vector3Int.right)) mask |= 2;
            if (!tilemap.GetTile(position + Vector3Int.down)) mask |= 4;
            if (!tilemap.GetTile(position + Vector3Int.left)) mask |= 8;
            tileData.sprite = edges[mask];
            tileData.color = Color.white;
            tileData.transform = Matrix4x4.identity;
            tileData.flags = TileFlags.LockAll;
            tileData.colliderType = Tile.ColliderType.Grid;
        }

        public override void RefreshTile(Vector3Int position, ITilemap tilemap)
        {
            tilemap.RefreshTile(position);
            tilemap.RefreshTile(position + Vector3Int.up);
            tilemap.RefreshTile(position + Vector3Int.right);
            tilemap.RefreshTile(position + Vector3Int.down);
            tilemap.RefreshTile(position + Vector3Int.left);
        }
    }
}
