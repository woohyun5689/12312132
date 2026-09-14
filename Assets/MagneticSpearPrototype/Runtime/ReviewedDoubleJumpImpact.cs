using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MagneticSpearPrototype
{
    /// <summary>
    /// The reviewed V6 double-jump effect, drawn independently from the character.
    /// Pixel coordinates match the preview: right is positive X and down is positive Y.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ReviewedDoubleJumpImpact : MonoBehaviour
    {
        public const double DurationMilliseconds = 220d;
        public const float PixelsPerUnit = 24f;
        public const int SortingOrder = 23;

        public enum Tone { Air, Spark, Core }

        public readonly struct PixelQuad
        {
            public readonly int X;
            public readonly int Y;
            public readonly int Width;
            public readonly int Height;
            public readonly Tone ColorTone;
            public readonly float Alpha;

            public PixelQuad(int x, int y, int width, int height, Tone colorTone, float alpha)
            {
                X = x;
                Y = y;
                Width = width;
                Height = height;
                ColorTone = colorTone;
                Alpha = alpha;
            }
        }

        private static readonly Color AirColor = new(0.94f, 0.96f, 0.93f, 1f);
        private static readonly Color SparkColor = new(1f, 0.77f, 0.32f, 1f);
        private static readonly Color CoreColor = new(1f, 0.99f, 0.89f, 1f);
        private static readonly Color RimColor = new(0.10f, 0.12f, 0.15f, 1f);
        private static Material sharedMaterial;
        private static int materialUsers;

        private readonly List<PixelQuad> quads = new(256);
        private readonly List<Vector3> vertices = new(2048);
        private readonly List<Vector2> textureCoordinates = new(2048);
        private readonly List<Color> colors = new(2048);
        private readonly List<int> triangles = new(3072);
        private Mesh mesh;
        private MeshRenderer meshRenderer;
        private double spawnedAt;
        private bool ownsMaterialReference;

        public double AgeMilliseconds { get; private set; }
        // Excludes the lower-edge shadow pass, as does the browser preview sampler.
        public int QuadCount => quads.Count;

        public static ReviewedDoubleJumpImpact Spawn(Vector3 footOrigin, bool facingLeft = false)
        {
            var host = new GameObject("Reviewed Double Jump Impact");
            host.transform.position = footOrigin;
            host.transform.localScale = new Vector3(facingLeft ? -1f : 1f, 1f, 1f) * ReviewedPlayerEffects.VisualScale;
            // No parent: the wind remains at the takeoff point as the player rises.
            return host.AddComponent<ReviewedDoubleJumpImpact>();
        }

        private void Awake()
        {
            spawnedAt = Time.timeAsDouble;
            if (!AcquireMaterial())
            {
                enabled = false;
                Destroy(gameObject);
                return;
            }

            mesh = new Mesh
            {
                name = "Reviewed Double Jump Pixel Quads",
                hideFlags = HideFlags.HideAndDontSave
            };
            mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            meshRenderer = gameObject.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = sharedMaterial;
            meshRenderer.sortingOrder = SortingOrder;
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            meshRenderer.lightProbeUsage = LightProbeUsage.Off;
            meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            RebuildMesh(0d);
        }

        private void Update()
        {
            // Scaled time keeps the complete effect paused during pause or hitstop.
            var age = (Time.timeAsDouble - spawnedAt) * 1000d;
            if (age >= DurationMilliseconds)
            {
                AgeMilliseconds = DurationMilliseconds;
                quads.Clear();
                meshRenderer.enabled = false;
                Destroy(gameObject);
                return;
            }

            if (age > AgeMilliseconds)
            {
                RebuildMesh(age);
            }
        }

        private void RebuildMesh(double ageMilliseconds)
        {
            AgeMilliseconds = ageMilliseconds;
            SampleQuads(ageMilliseconds, quads);
            vertices.Clear();
            textureCoordinates.Clear();
            colors.Clear();
            triangles.Clear();

            // Paint all lower edges first, then the bright geometry, like the preview.
            for (var index = 0; index < quads.Count; index++)
            {
                AppendQuad(quads[index], RimColor, 1, 0.45f);
            }
            for (var index = 0; index < quads.Count; index++)
            {
                var quad = quads[index];
                var color = quad.ColorTone == Tone.Spark ? SparkColor :
                    quad.ColorTone == Tone.Core ? CoreColor : AirColor;
                AppendQuad(quad, color, 0, 1f);
            }

            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, textureCoordinates);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0, false);
            mesh.bounds = new Bounds(new Vector3(0f, -0.35f, 0f), new Vector3(2.3f, 2.3f, 0.2f));
        }

        private void AppendQuad(PixelQuad quad, Color color, int yOffset, float opacity)
        {
            var first = vertices.Count;
            var left = quad.X / PixelsPerUnit;
            var right = (quad.X + quad.Width) / PixelsPerUnit;
            var top = -(quad.Y + yOffset) / PixelsPerUnit;
            var bottom = -(quad.Y + yOffset + quad.Height) / PixelsPerUnit;
            vertices.Add(new Vector3(left, top, 0f));
            vertices.Add(new Vector3(right, top, 0f));
            vertices.Add(new Vector3(right, bottom, 0f));
            vertices.Add(new Vector3(left, bottom, 0f));
            color.a = quad.Alpha * opacity;
            for (var index = 0; index < 4; index++)
            {
                textureCoordinates.Add(Vector2.zero);
                colors.Add(color);
            }
            triangles.Add(first);
            triangles.Add(first + 1);
            triangles.Add(first + 2);
            triangles.Add(first);
            triangles.Add(first + 2);
            triangles.Add(first + 3);
        }

        /// <summary>
        /// Deterministically samples the approved geometry into a reusable list.
        /// The two-pixel downward offset is already included; pass the real foot origin.
        /// </summary>
        public static void SampleQuads(double ageMilliseconds, List<PixelQuad> output)
        {
            output.Clear();
            if (double.IsNaN(ageMilliseconds) || double.IsInfinity(ageMilliseconds) ||
                ageMilliseconds < 0d || ageMilliseconds >= DurationMilliseconds)
            {
                return;
            }

            if (ageMilliseconds < 160d)
            {
                var t = ageMilliseconds / 160d;
                var ease = 1d - (1d - t) * (1d - t);
                var rx = 6d + 13d * ease;
                var ry = 2d + 2.5d * ease;
                var alpha = Math.Pow(1d - t, 0.65d);
                for (var index = 0; index < 32; index++)
                {
                    if (index % 8 < 2) continue;
                    var a = index * Math.PI / 16d;
                    var b = (index + 1) * Math.PI / 16d;
                    Line(output, Math.Cos(a) * rx, Math.Sin(a) * ry + 2d,
                        Math.Cos(b) * rx, Math.Sin(b) * ry + 2d, Tone.Air, alpha);
                }
            }

            if (ageMilliseconds >= 20d && ageMilliseconds < 130d)
            {
                var t = (ageMilliseconds - 20d) / 110d;
                var alpha = 0.85d * (1d - t);
                for (var side = -1; side <= 1; side += 2)
                {
                    Line(output, side * (5d + 4d * t), 4d + 5d * t,
                        side * (9d + 7d * t), 11d + 11d * t, Tone.Air, alpha);
                }
            }

            if (ageMilliseconds >= 30d)
            {
                var t = (ageMilliseconds - 30d) / 190d;
                var alpha = 0.85d * Math.Pow(1d - t, 0.8d);
                var width = t < 0.5d ? 2d : 1d;
                var gravity = t * t * 3d;
                Rect(output, -8d - 12d * t, 4d + 8d * t + gravity, width, 1d, Tone.Air, alpha);
                Rect(output, 8d + 12d * t, 4d + 8d * t + gravity, width, 1d, Tone.Spark, alpha);
                Rect(output, -3d - 4d * t, 8d + 13d * t + gravity, width, 1d, Tone.Air, alpha);
                Rect(output, 4d + 5d * t, 8d + 14d * t + gravity, width, 1d, Tone.Spark, alpha);
            }

            if (ageMilliseconds < 35d)
            {
                var t = ageMilliseconds / 35d;
                var radius = 6d + 2d * t;
                var alpha = 1d - t;
                Line(output, -radius, 2d, radius, 2d, Tone.Air, alpha);
                Line(output, 0d, 2d - radius * 0.65d, 0d, 2d + radius * 0.65d, Tone.Air, alpha);
                Rect(output, -4d, 1d, 9d, 3d, Tone.Spark, alpha);
                Rect(output, -1d, -2d, 3d, 9d, Tone.Spark, alpha);
                Rect(output, 0d, 1d, 1d, 3d, Tone.Core, alpha);
            }
        }

        private static void Rect(List<PixelQuad> output, double x, double y,
            double width, double height, Tone tone, double alpha)
        {
            alpha = Math.Max(0d, Math.Min(1d, alpha));
            if (alpha <= 0.01d) return;
            output.Add(new PixelQuad(RoundPixel(x), RoundPixel(y), Math.Max(1, RoundPixel(width)),
                Math.Max(1, RoundPixel(height)), tone, (float)alpha));
        }

        private static void Line(List<PixelQuad> output, double startX, double startY,
            double endX, double endY, Tone tone, double alpha)
        {
            var x = RoundPixel(startX);
            var y = RoundPixel(startY);
            var targetX = RoundPixel(endX);
            var targetY = RoundPixel(endY);
            var dx = Math.Abs(targetX - x);
            var sx = x < targetX ? 1 : -1;
            var dy = -Math.Abs(targetY - y);
            var sy = y < targetY ? 1 : -1;
            var error = dx + dy;
            for (var step = 0; step < 80; step++)
            {
                Rect(output, x, y, 1d, 1d, tone, alpha);
                if (x == targetX && y == targetY) break;
                var twiceError = 2 * error;
                if (twiceError >= dy) { error += dy; x += sx; }
                if (twiceError <= dx) { error += dx; y += sy; }
            }
        }

        // Math.Round uses banker's rounding; the reviewed JavaScript uses floor(x + .5).
        private static int RoundPixel(double value) => (int)Math.Floor(value + 0.5d);

        private bool AcquireMaterial()
        {
            if (sharedMaterial == null)
            {
                var shader = Shader.Find("Sprites/Default") ??
                    Shader.Find("MagneticSpear/Foundry Sprite Tone");
                if (shader == null)
                {
                    Debug.LogError("Reviewed double-jump impact requires the project's sprite shader.", this);
                    return false;
                }

                sharedMaterial = new Material(shader)
                {
                    name = "Reviewed Double Jump Impact - Vertex Color",
                    hideFlags = HideFlags.HideAndDontSave,
                    mainTexture = Texture2D.whiteTexture,
                    color = Color.white
                };
                // Neutral settings if the project's sprite-tone shader is the fallback.
                if (sharedMaterial.HasProperty("_Saturation")) sharedMaterial.SetFloat("_Saturation", 1f);
                if (sharedMaterial.HasProperty("_ShadowStrength")) sharedMaterial.SetFloat("_ShadowStrength", 0f);
            }

            materialUsers++;
            ownsMaterialReference = true;
            return true;
        }

        private void OnDestroy()
        {
            if (mesh != null) ReleaseObject(mesh);
            if (!ownsMaterialReference) return;
            ownsMaterialReference = false;
            materialUsers = Math.Max(0, materialUsers - 1);
            if (materialUsers != 0 || sharedMaterial == null) return;
            ReleaseObject(sharedMaterial);
            sharedMaterial = null;
        }

        private static void ReleaseObject(UnityEngine.Object resource)
        {
            if (Application.isPlaying) Destroy(resource);
            else DestroyImmediate(resource);
        }
    }
}
