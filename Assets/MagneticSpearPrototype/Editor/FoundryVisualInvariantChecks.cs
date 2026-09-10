using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryVisualInvariantChecks
    {
        [CliCommand("foundry_visual_invariants", "Read a deterministic SHA256 of authored tile content, collision transforms/settings, route arrays, checkpoints and camera framing. No scene mutation.")]
        public static object Read()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("편집 모드에서 비교하세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage) throw new InvalidOperationException("Foundry 씬이 필요합니다.");
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            var tileNames = new Dictionary<TileBase, string>();
            var mapCounts = new List<object>();
            foreach (var map in stage.GetComponentsInChildren<Tilemap>().OrderBy(m => m.name))
            {
                writer.Write(map.name); WriteTransform(writer, map.transform);
                BoundsInt bounds = map.cellBounds;
                int count = 0;
                // Small, bounded buffers: no whole-scene YAML serialization.
                for (int y = bounds.yMin; y < bounds.yMax; y += 32)
                for (int x = bounds.xMin; x < bounds.xMax; x += 32)
                {
                    int width = Mathf.Min(32, bounds.xMax - x), height = Mathf.Min(32, bounds.yMax - y);
                    var tiles = map.GetTilesBlock(new BoundsInt(x, y, bounds.zMin, width, height, 1));
                    for (int index = 0; index < tiles.Length; index++)
                    {
                        var tile = tiles[index]; if (!tile) continue;
                        if (!tileNames.TryGetValue(tile, out string path))
                        { path = AssetDatabase.GetAssetPath(tile) + ":" + tile.name; tileNames.Add(tile, path); }
                        writer.Write(x + index % width); writer.Write(y + index / width); writer.Write(path); count++;
                    }
                }
                writer.Write(count); mapCounts.Add(new { name = map.name, count });
            }
            foreach (var collider in stage.GetComponentsInChildren<Collider2D>(true).OrderBy(c => Hierarchy(c.transform)))
            {
                writer.Write(Hierarchy(collider.transform)); WriteTransform(writer, collider.transform);
                writer.Write(EditorJsonUtility.ToJson(collider));
                if (collider is CompositeCollider2D composite)
                {
                    writer.Write(composite.pathCount);
                    for (int i = 0; i < composite.pathCount; i++)
                    {
                        var points = new Vector2[composite.GetPathPointCount(i)]; composite.GetPath(i, points);
                        foreach (var p in points) { writer.Write(p.x); writer.Write(p.y); }
                    }
                }
            }
            var route = stage.GetComponentsInChildren<FoundryCampaignRoute>().Single();
            foreach (var section in route.sections) writer.Write(JsonUtility.ToJson(section));
            var checkpoints = stage.GetComponentsInChildren<FoundryStageMarker>(true);
            foreach (var marker in checkpoints.OrderBy(m => Hierarchy(m.transform)))
            {
                writer.Write(Hierarchy(marker.transform)); WriteTransform(writer, marker.transform);
                writer.Write(marker.gameObject.activeSelf); writer.Write(marker.enabled);
                writer.Write(marker.stationName); writer.Write(marker.respawnPosition.x); writer.Write(marker.respawnPosition.y);
                writer.Write(marker.exit);
            }
            writer.Write(stage.cameraOrthographicSize);
            WriteTransform(writer, stage.stageCamera.transform);
            writer.Write(stage.stageCamera.orthographic); writer.Write(stage.stageCamera.orthographicSize);
            foreach (var v in new[] { stage.cameraMinimum, stage.cameraMaximum, stage.horizontalLimits })
            { writer.Write(v.x); writer.Write(v.y); }
            writer.Write(stage.fallRespawnY); writer.Flush();
            using var hash = SHA256.Create();
            return new { sha256 = BitConverter.ToString(hash.ComputeHash(bytes.ToArray())).Replace("-", ""),
                tilemaps = mapCounts, rooms = route.sections.Length,
                landings = route.sections.Sum(s => s.safeLandings.Length),
                activeSaves = checkpoints.Count(m => m.isActiveAndEnabled && !m.exit),
                sceneDirty = stage.gameObject.scene.isDirty };
        }

        private static void WriteTransform(BinaryWriter w, Transform t)
        {
            var m = t.localToWorldMatrix;
            for (int i = 0; i < 16; i++) w.Write(m[i]);
        }
        private static string Hierarchy(Transform t) => t.parent ? Hierarchy(t.parent) + "/" + t.name : t.name;
    }
}
