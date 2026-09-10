using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.U2D;

namespace MagneticSpearPrototype
{
    /// <summary>
    /// Reuses the approved texture pixels for weaponless traversal. Only the
    /// sprite's drawing mesh changes: the exposed weapon falls outside its
    /// silhouette. The source texture, sprite and gameplay colliders stay intact.
    /// Pixels where a closed hand overlaps the old grip remain in that hand.
    /// </summary>
    public static class ReviewedTraversalSpriteGeometry
    {
        private static readonly Dictionary<int, Sprite> Cache = new();

        public static bool Supports(Sprite source) => source &&
            source.rect.width == 256f && source.rect.height == 256f &&
            (IsSixFrameClip(source.name, "dash_air_") ||
             IsSixFrameClip(source.name, "dash_ground_") ||
             IsSixFrameClip(source.name, "land_dash_") ||
             IsSixFrameClip(source.name, "wall_climb_up_") ||
             IsSixFrameClip(source.name, "wall_climb_down_") ||
             IsSixFrameClip(source.name, "wall_slide_"));

        public static Sprite WithoutSpear(Sprite source)
        {
            if (!Supports(source)) return source;
            int key = source.GetInstanceID();
            if (Cache.TryGetValue(key, out var cached) && cached) return cached;
            var points = Outline(source.name);
            var rect = source.rect;
            var pivot = source.pivot;
            var sprite = Sprite.Create(source.texture, rect,
                new Vector2(pivot.x / rect.width, pivot.y / rect.height),
                source.pixelsPerUnit, 0, SpriteMeshType.Tight, source.border);
            sprite.name = source.name + "_without_spear";
            var vertices = new Vector2[points.Length];
            for (int i = 0; i < points.Length; i++)
                vertices[i] = new Vector2(points[i].x - pivot.x,
                    rect.height - points[i].y - pivot.y) / source.pixelsPerUnit;
            // OverrideGeometry is rejected by this Unity version when invoked
            // through editor-driven setup. The documented vertex-data API
            // installs the same drawing mesh in both Play and Edit contexts.
            sprite.SetVertexCount(vertices.Length);
            var positions = new NativeArray<Vector3>(vertices.Length, Allocator.Temp);
            var coordinates = new NativeArray<Vector2>(vertices.Length, Allocator.Temp);
            var indices = new NativeArray<ushort>(Triangulate(vertices), Allocator.Temp);
            try
            {
                for (int i = 0; i < vertices.Length; i++)
                {
                    positions[i] = vertices[i];
                    coordinates[i] = new Vector2((rect.x + points[i].x) / source.texture.width,
                        (rect.y + rect.height - points[i].y) / source.texture.height);
                }
                sprite.SetVertexAttribute(VertexAttribute.Position, positions);
                sprite.SetVertexAttribute(VertexAttribute.TexCoord0, coordinates);
                sprite.SetIndices(indices);
            }
            finally { positions.Dispose(); coordinates.Dispose(); indices.Dispose(); }
            sprite.hideFlags = HideFlags.HideAndDontSave;
            Cache[key] = sprite;
            return sprite;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ResetCache()
        {
            foreach (var sprite in Cache.Values)
            {
                if (!sprite) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(sprite);
                else UnityEngine.Object.DestroyImmediate(sprite);
            }
            Cache.Clear();
        }

        // Coordinates below use the source PNG's top-left pixel origin. The
        // concave notches follow free space beside the hand and legs, retaining
        // hair, scarf, fingers and feet while excluding the protruding shaft.
        private static Vector2[] Outline(string id)
        {
            switch (id)
            {
                case "dash_ground_00": return new[]
                {
                    P(0, 0), P(171, 0), P(171, 147), P(152, 147),
                    P(147, 153), P(155, 164), P(160, 167), P(160, 256),
                    P(0, 256), P(0, 145), P(106, 145), P(112, 137), P(0, 119)
                };
                case "dash_ground_01": return new[]
                {
                    P(0, 0), P(181, 0), P(181, 146), P(157, 146),
                    P(152, 152), P(149, 156), P(149, 256),
                    P(0, 256), P(0, 146), P(90, 146), P(97, 139), P(0, 128)
                };
                case "dash_ground_02": return new[]
                {
                    P(0, 0), P(190, 0), P(190, 145), P(153, 145),
                    P(146, 152), P(151, 159), P(151, 256),
                    P(0, 256), P(0, 147), P(119, 147), P(124, 141), P(0, 135)
                };
                case "dash_ground_03": return new[]
                {
                    P(0, 0), P(176, 0), P(176, 141), P(139, 141),
                    P(133, 148), P(141, 154), P(147, 157), P(147, 256),
                    P(0, 256), P(0, 152), P(105, 152), P(113, 144), P(0, 138)
                };
                case "dash_ground_04": return new[]
                {
                    P(0, 0), P(160, 0), P(160, 141), P(153, 141),
                    P(153, 151), P(165, 157), P(165, 256),
                    P(0, 256), P(0, 151), P(95, 151), P(98, 139), P(0, 137)
                };
                case "dash_ground_05": return new[]
                {
                    P(0, 0), P(164, 0), P(164, 145), P(145, 145),
                    P(143, 157), P(161, 169), P(166, 175), P(166, 256),
                    P(0, 256), P(0, 150), P(97, 150), P(102, 140), P(0, 133)
                };
                case "dash_air_00": return new[]
                {
                    P(0, 0), P(160, 0), P(160, 140), P(139, 140),
                    P(134, 150), P(144, 158), P(153, 165), P(153, 256),
                    P(0, 256), P(0, 149), P(99, 149), P(108, 139), P(0, 116)
                };
                case "dash_air_01": return new[]
                {
                    P(0, 0), P(171, 0), P(171, 116), P(150, 134),
                    P(139, 141), P(126, 151), P(157, 151), P(157, 256),
                    P(0, 256), P(0, 175), P(78, 175), P(90, 164),
                    P(103, 156), P(103, 147), P(0, 127)
                };
                case "dash_air_02": return new[]
                {
                    P(0, 0), P(193, 0), P(193, 137), P(189, 139),
                    P(183, 145), P(181, 149), P(181, 152), P(149, 156),
                    P(129, 157), P(119, 168), P(112, 183),
                    P(0, 183)
                };
                case "dash_air_03": return new[]
                {
                    P(0, 0), P(156, 0), P(156, 128), P(143, 139),
                    P(127, 144), P(137, 153), P(155, 166), P(155, 256),
                    P(0, 256), P(0, 180), P(80, 180), P(80, 157), P(85, 153),
                    P(84, 146), P(0, 137)
                };
                case "dash_air_04": return new[]
                {
                    P(0, 0), P(156, 0), P(156, 132), P(143, 141),
                    P(137, 145), P(136, 153), P(138, 156), P(256, 176), P(256, 256),
                    P(80, 256), P(93, 180), P(98, 158), P(87, 148), P(0, 131)
                };
                case "dash_air_05": return new[]
                {
                    P(0, 0), P(157, 0), P(157, 138), P(142, 144),
                    P(145, 151), P(145, 256), P(0, 256), P(0, 169),
                    P(98, 158), P(104, 151), P(98, 146), P(0, 146)
                };
                case "land_dash_00": return DashLandingOutline(163, 141, 160, 153, 151, 161);
                case "land_dash_01": return DashLandingOutline(178, 142, 147, 153, 150, 165);
                case "land_dash_02": return DashLandingOutline(160, 142, 154, 153, 158, 166);
                case "land_dash_03": return DashLandingOutline(161, 148, 154, 164, 163, 181);
                case "land_dash_04": return DashLandingOutline(157, 138, 155, 150, 164, 162);
                case "land_dash_05": return DashLandingOutline(152, 139, 149, 151, 165, 163);
            }

            if (IsSixFrameClip(id, "wall_climb_up_") ||
                IsSixFrameClip(id, "wall_climb_down_") ||
                IsSixFrameClip(id, "wall_slide_"))
            {
                // These rows hold their spear in the lowered left hand. All
                // reviewed poses keep the body and feet right of this notch.
                return new[]
                {
                    P(0, 0), P(256, 0), P(256, 256), P(99, 256),
                    P(99, 180), P(94, 172), P(94, 160), P(0, 160)
                };
            }
            return null;
        }

        private static bool IsSixFrameClip(string id, string prefix) =>
            id != null && id.Length == prefix.Length + 2 &&
            id.StartsWith(prefix, StringComparison.Ordinal) &&
            id[prefix.Length] == '0' && id[prefix.Length + 1] >= '0' && id[prefix.Length + 1] <= '5';

        private static Vector2 P(float x, float y) => new(x, y);

        // Follow the front hand before widening again for the knees and feet.
        // This removes the exposed shaft/head without shifting the landing pivot.
        private static Vector2[] DashLandingOutline(float headRight, float handTop,
            float handRight, float handBottom, float legsRight, float legsTop) => new[]
        {
            P(0, 0), P(headRight, 0), P(headRight, handTop),
            P(handRight, handTop), P(handRight, handBottom),
            P(legsRight, legsTop), P(legsRight, 256), P(0, 256)
        };

        private static ushort[] Triangulate(Vector2[] vertices)
        {
            var remaining = new List<int>(vertices.Length);
            float area = 0f;
            for (int i = 0; i < vertices.Length; i++)
                area += Cross(vertices[i], vertices[(i + 1) % vertices.Length]);
            for (int i = 0; i < vertices.Length; i++)
                remaining.Add(area > 0f ? i : vertices.Length - 1 - i);
            var triangles = new List<ushort>((vertices.Length - 2) * 3);
            while (remaining.Count > 3)
            {
                bool found = false;
                for (int i = 0; i < remaining.Count; i++)
                {
                    int a = remaining[(i + remaining.Count - 1) % remaining.Count];
                    int b = remaining[i];
                    int c = remaining[(i + 1) % remaining.Count];
                    if (Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]) <= 0f) continue;
                    bool containsVertex = false;
                    foreach (int index in remaining)
                    {
                        if (index == a || index == b || index == c) continue;
                        if (!Inside(vertices[index], vertices[a], vertices[b], vertices[c])) continue;
                        containsVertex = true;
                        break;
                    }
                    if (containsVertex) continue;
                    triangles.Add((ushort)a); triangles.Add((ushort)b); triangles.Add((ushort)c);
                    remaining.RemoveAt(i);
                    found = true;
                    break;
                }
                if (!found) throw new InvalidOperationException("Traversal sprite silhouette could not be triangulated.");
            }
            foreach (int index in remaining) triangles.Add((ushort)index);
            return triangles.ToArray();
        }

        private static bool Inside(Vector2 p, Vector2 a, Vector2 b, Vector2 c) =>
            Cross(b - a, p - a) >= 0f && Cross(c - b, p - b) >= 0f && Cross(a - c, p - c) >= 0f;

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    }
}
