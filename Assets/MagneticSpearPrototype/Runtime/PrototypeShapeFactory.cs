using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public static class PrototypeShapeFactory
    {
        private static readonly Dictionary<int, Mesh> CircleMeshes = new();
        private static Mesh quadMesh;
        private static Mesh triangleMesh;
        private static Material sharedMaterial;

        public static GameObject Box(
            Transform parent,
            string name,
            Vector2 position,
            Vector2 size,
            Color color,
            int sortingOrder = 0,
            bool collider = false,
            bool trigger = false)
        {
            var result = Shape(parent, name, QuadMesh, position, size, color, sortingOrder);
            if (collider)
            {
                var box = result.AddComponent<BoxCollider2D>();
                box.isTrigger = trigger;
            }

            return result;
        }

        public static GameObject Circle(
            Transform parent,
            string name,
            Vector2 position,
            Vector2 size,
            Color color,
            int sortingOrder = 0,
            int segments = 24)
        {
            return Shape(parent, name, CircleMesh(Mathf.Clamp(segments, 8, 64)), position, size, color, sortingOrder);
        }

        public static GameObject Triangle(
            Transform parent,
            string name,
            Vector2 position,
            Vector2 size,
            Color color,
            int sortingOrder = 0)
        {
            return Shape(parent, name, TriangleMesh, position, size, color, sortingOrder);
        }

        public static LineRenderer Line(
            GameObject host,
            string name,
            Color start,
            Color end,
            float startWidth,
            float endWidth,
            int sortingOrder)
        {
            var lineObject = new GameObject(name);
            lineObject.transform.SetParent(host.transform, false);
            var line = lineObject.AddComponent<LineRenderer>();
            line.sharedMaterial = SharedMaterial;
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.startColor = start;
            line.endColor = end;
            line.startWidth = startWidth;
            line.endWidth = endWidth;
            line.numCapVertices = 3;
            line.sortingOrder = sortingOrder;
            return line;
        }

        public static TrailRenderer Trail(
            GameObject host,
            string name,
            Color start,
            Color end,
            float time,
            float startWidth,
            int sortingOrder)
        {
            var trailObject = new GameObject(name);
            trailObject.transform.SetParent(host.transform, false);
            var trail = trailObject.AddComponent<TrailRenderer>();
            trail.sharedMaterial = SharedMaterial;
            trail.time = time;
            trail.startWidth = startWidth;
            trail.endWidth = 0f;
            trail.startColor = start;
            trail.endColor = end;
            trail.numCapVertices = 3;
            trail.minVertexDistance = 0.06f;
            trail.sortingOrder = sortingOrder;
            return trail;
        }

        public static void SetColor(Renderer renderer, Color color)
        {
            if (renderer == null)
            {
                return;
            }

            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            block.SetColor("_Color", color);
            renderer.SetPropertyBlock(block);
        }

        private static GameObject Shape(
            Transform parent,
            string name,
            Mesh mesh,
            Vector2 position,
            Vector2 size,
            Color color,
            int sortingOrder)
        {
            var result = new GameObject(name);
            result.transform.SetParent(parent, false);
            result.transform.position = new Vector3(position.x, position.y, 0f);
            result.transform.localScale = new Vector3(size.x, size.y, 1f);

            var filter = result.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = result.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = SharedMaterial;
            renderer.sortingOrder = sortingOrder;
            SetColor(renderer, color);
            return result;
        }

        private static Material SharedMaterial
        {
            get
            {
                if (sharedMaterial != null)
                {
                    return sharedMaterial;
                }

                var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                sharedMaterial = new Material(shader)
                {
                    name = "Runtime Solid Color - No Image Asset",
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (sharedMaterial.HasProperty("_MainTex"))
                {
                    sharedMaterial.mainTexture = Texture2D.whiteTexture;
                }

                return sharedMaterial;
            }
        }

        private static Mesh QuadMesh
        {
            get
            {
                if (quadMesh != null)
                {
                    return quadMesh;
                }

                quadMesh = new Mesh { name = "Runtime Unit Quad" };
                quadMesh.vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f),
                    new Vector3(0.5f, 0.5f), new Vector3(-0.5f, 0.5f)
                };
                quadMesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
                quadMesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
                quadMesh.RecalculateBounds();
                quadMesh.hideFlags = HideFlags.HideAndDontSave;
                return quadMesh;
            }
        }

        private static Mesh TriangleMesh
        {
            get
            {
                if (triangleMesh != null)
                {
                    return triangleMesh;
                }

                triangleMesh = new Mesh { name = "Runtime Unit Triangle" };
                triangleMesh.vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0f)
                };
                triangleMesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.right };
                triangleMesh.triangles = new[] { 0, 1, 2 };
                triangleMesh.RecalculateBounds();
                triangleMesh.hideFlags = HideFlags.HideAndDontSave;
                return triangleMesh;
            }
        }

        private static Mesh CircleMesh(int segments)
        {
            if (CircleMeshes.TryGetValue(segments, out var cached) && cached)
            {
                return cached;
            }

            var mesh = new Mesh { name = $"Runtime Circle {segments}" };
            var vertices = new Vector3[segments + 1];
            var uv = new Vector2[segments + 1];
            var triangles = new int[segments * 3];
            vertices[0] = Vector3.zero;
            uv[0] = new Vector2(0.5f, 0.5f);
            for (var index = 0; index < segments; index++)
            {
                var angle = index * Mathf.PI * 2f / segments;
                var point = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 0.5f;
                vertices[index + 1] = point;
                uv[index + 1] = point + Vector2.one * 0.5f;
                var triangle = index * 3;
                triangles[triangle] = 0;
                triangles[triangle + 1] = index + 1;
                triangles[triangle + 2] = (index + 1) % segments + 1;
            }

            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            mesh.hideFlags = HideFlags.HideAndDontSave;
            CircleMeshes[segments] = mesh;
            return mesh;
        }
    }
}
