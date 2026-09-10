using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEngine;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Checks the reusable drawing meshes independently of gameplay.</summary>
    public static class ReviewedTraversalGeometryChecks
    {
        [CliCommand("reviewed_traversal_geometry_checks", "Check the 22 reused traversal sprite meshes, source preservation, cache, triangulation, body retention and exclusion of exposed spear endpoints. No scene or texture edits.")]
        public static object Run()
        {
            var failures = new List<string>();
            var library = Resources.Load<ReviewedCharacterLibrary>("ReviewedCharacterV14/CharacterLibrary");
            if (!library) return new { passed = false, checkedSprites = 0, failures = new[] { "v14 sprite library missing." } };
            int checkedSprites = 0;
            foreach (var source in library.sprites.Where(ReviewedTraversalSpriteGeometry.Supports))
            {
                try
                {
                    var originalVertices = source.vertices;
                    var originalTriangles = source.triangles;
                    var clone = ReviewedTraversalSpriteGeometry.WithoutSpear(source);
                    Require(clone && clone != source && clone.texture == source.texture &&
                        clone.rect == source.rect && clone.pivot == source.pivot &&
                        clone.pixelsPerUnit == source.pixelsPerUnit && clone.border == source.border,
                        "Reused mesh must preserve texture, source rectangle, pivot, scale and border.");
                    Require(clone.name == source.name + "_without_spear" &&
                        ReviewedTraversalSpriteGeometry.WithoutSpear(source) == clone,
                        "Variant identity or cache differs.");
                    Require(source.vertices.SequenceEqual(originalVertices) && source.triangles.SequenceEqual(originalTriangles),
                        "The original sprite geometry changed.");
                    var vertices = clone.vertices;
                    var triangles = clone.triangles;
                    Require(triangles.Length == (vertices.Length - 2) * 3,
                        "Concave polygon triangulation has an unexpected triangle count.");
                    float polygonArea = 0f, triangleArea = 0f;
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        polygonArea += Cross(vertices[i], vertices[(i + 1) % vertices.Length]);
                        var pixel = vertices[i] * source.pixelsPerUnit + source.pivot;
                        Require(pixel.x >= 0f && pixel.x <= source.rect.width && pixel.y >= 0f && pixel.y <= source.rect.height,
                            "A mesh vertex lies outside the original texture rectangle.");
                    }
                    for (int i = 0; i < triangles.Length; i += 3)
                    {
                        Require(triangles[i] < vertices.Length && triangles[i + 1] < vertices.Length && triangles[i + 2] < vertices.Length,
                            "Triangle index is outside the vertex array.");
                        float area = Cross(vertices[triangles[i + 1]] - vertices[triangles[i]],
                            vertices[triangles[i + 2]] - vertices[triangles[i]]);
                        Require(area > 0f, "Triangle is degenerate or has reversed winding.");
                        triangleArea += area;
                    }
                    Require(Mathf.Abs(Mathf.Abs(polygonArea) - triangleArea) < .0001f,
                        "Triangles overlap or leave a hole in the drawing polygon.");
                    Probe(source, clone);
                    checkedSprites++;
                }
                catch (Exception exception) { failures.Add(source.name + ": " + exception.Message); }
            }
            if (checkedSprites != 22) failures.Add("Expected 22 reusable source sprites; checked " + checkedSprites + ".");
            string preview = null;
            try { preview = RenderPreview(library.sprites.Where(ReviewedTraversalSpriteGeometry.Supports).OrderBy(s => s.name).ToArray()); }
            catch (Exception exception) { failures.Add("Mesh preview: " + exception.Message); }
            return new { passed = failures.Count == 0, checkedSprites, failures = failures.ToArray(), preview,
                previewLayout = "Four columns, source left / clipped right in each cell; source names above each pair." };
        }

        private static string RenderPreview(Sprite[] sources)
        {
            const int columns = 4;
            const float cellWidth = 8.2f, cellHeight = 4.6f;
            int rows = Mathf.CeilToInt(sources.Length / (float)columns);
            float width = columns * cellWidth, height = rows * cellHeight;
            var host = new GameObject("Traversal geometry preview fixture") { hideFlags = HideFlags.HideAndDontSave };
            var origin = new Vector3(30000f, 30000f, 0f);
            host.transform.position = origin;
            RenderTexture target = null;
            Texture2D image = null;
            var previous = RenderTexture.active;
            try
            {
                var cameraHost = new GameObject("Traversal geometry preview camera") { hideFlags = HideFlags.HideAndDontSave };
                cameraHost.transform.SetParent(host.transform, false);
                cameraHost.transform.localPosition = new Vector3(width * .5f, height * .5f, -10f);
                var camera = cameraHost.AddComponent<Camera>();
                camera.orthographic = true; camera.orthographicSize = height * .5f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.085f, .10f, .14f, 1f);
                camera.cullingMask = 1 << 31; camera.enabled = false;
                camera.allowHDR = false; camera.allowMSAA = false;
                var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                for (int i = 0; i < sources.Length; i++)
                {
                    float x = i % columns * cellWidth;
                    float y = height - (i / columns + 1) * cellHeight;
                    var source = sources[i];
                    for (int side = 0; side < 2; side++)
                    {
                        var drawing = new GameObject((side == 0 ? "Source " : "Clipped ") + source.name)
                            { hideFlags = HideFlags.HideAndDontSave, layer = 31 };
                        drawing.transform.SetParent(host.transform, false);
                        drawing.transform.localPosition = new Vector3(x + side * 4.05f + source.pivot.x / source.pixelsPerUnit,
                            y + source.pivot.y / source.pixelsPerUnit, 0f);
                        var renderer = drawing.AddComponent<SpriteRenderer>();
                        renderer.sprite = side == 0 ? source : ReviewedTraversalSpriteGeometry.WithoutSpear(source);
                    }
                    var label = new GameObject("Label " + source.name) { hideFlags = HideFlags.HideAndDontSave, layer = 31 };
                    label.transform.SetParent(host.transform, false);
                    label.transform.localPosition = new Vector3(x + .2f, y + 4.4f, -.1f);
                    var text = label.AddComponent<TextMesh>();
                    text.font = font; text.fontSize = 48; text.characterSize = .065f;
                    text.anchor = TextAnchor.UpperLeft; text.alignment = TextAlignment.Left;
                    text.color = new Color(.9f, .94f, 1f); text.text = source.name + "     source | clipped";
                    label.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                }
                int pixelWidth = Mathf.RoundToInt(width * 64f), pixelHeight = Mathf.RoundToInt(height * 64f);
                target = new RenderTexture(pixelWidth, pixelHeight, 24, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                target.Create(); camera.targetTexture = target; camera.aspect = width / height;
                camera.Render(); RenderTexture.active = target;
                image = new Texture2D(pixelWidth, pixelHeight, TextureFormat.RGBA32, false);
                image.ReadPixels(new Rect(0, 0, pixelWidth, pixelHeight), 0, 0); image.Apply();
                string path = Path.GetFullPath("output/TraversalArt_20260910/geometry-preview.png");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, image.EncodeToPNG());
                return path;
            }
            finally
            {
                RenderTexture.active = previous;
                if (image) UnityEngine.Object.DestroyImmediate(image);
                if (target) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private static void Probe(Sprite source, Sprite clone)
        {
            Vector2 head, body, blade, tail;
            switch (source.name)
            {
                case "dash_air_01":
                    head = new(137, 121); body = new(112, 173); blade = new(205, 119); tail = new(66, 171); break;
                case "dash_air_02":
                    head = new(164, 133); body = new(108, 157); blade = new(242, 125); tail = new(126, 168); break;
                case "dash_air_03":
                    head = new(130, 125); body = new(117, 164); blade = new(197, 130); tail = new(50, 157); break;
                case "dash_air_04":
                    head = new(130, 125); body = new(118, 172); blade = new(190, 141); tail = new(58, 162); break;
                default:
                    head = new(126, 126); body = new(126, 157); blade = new(69, 197); tail = new(90, 178); break;
            }
            Require(Contains(source, clone, head) && Contains(source, clone, body),
                "The head or torso drawing probe was clipped.");
            Require(!Contains(source, clone, blade) && !Contains(source, clone, tail),
                "An exposed spear endpoint drawing probe remains in the mesh.");
        }

        private static bool Contains(Sprite source, Sprite clone, Vector2 topLeftPixel)
        {
            var point = new Vector2(topLeftPixel.x - source.pivot.x,
                source.rect.height - topLeftPixel.y - source.pivot.y) / source.pixelsPerUnit;
            var vertices = clone.vertices;
            var triangles = clone.triangles;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                var a = vertices[triangles[i]];
                var b = vertices[triangles[i + 1]];
                var c = vertices[triangles[i + 2]];
                if (Cross(b - a, point - a) >= 0f && Cross(c - b, point - b) >= 0f && Cross(a - c, point - c) >= 0f) return true;
            }
            return false;
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
