using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Production-mesh GPU fixtures and read-only live face/property-block verification.</summary>
    public static class FoundrySurfaceClassificationChecks
    {
        private const string ShaderName = "MagneticSpear/Foundry Surface Readability";
        private const int Width = 1024, Height = 512;
        private static readonly string[] Properties = { "_YellowBlackSurfaceMode", "_NonMagneticTint", "_MagneticBlackTint", "_ClassificationBandWidth" };
        private static readonly Color Yellow = new(.64f, .46f, .14f, 1f);
        private static readonly Color Black = new(.025f, .03f, .035f, 1f);
        private static readonly Vector2[] Inward = { Vector2.down, Vector2.right, Vector2.left, Vector2.up };
        private static readonly Vector2[] FaceStart = { new(.5f, .985f), new(.015f, .5f), new(.985f, .5f), new(.5f, .015f) };
        private static readonly string[] SideNames = { "top", "left wall", "right wall", "bottom" };

        [CliCommand("foundry_surface_classification_checks", "Read all live surface flags, production geometry coverage and yellow/black material property blocks. No scene, tile, material or mesh writes.")]
        public static object CheckScene()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage) throw new InvalidOperationException("An active Foundry scene is required.");
            var failures = new List<string>();
            var settings = stage.GetComponentsInChildren<FoundrySurfaceReadability>(true).Single();
            var normal = stage.GetComponentsInChildren<Tilemap>(true).Single(m => m.name == "01_Steel_NoStick");
            var magnetic = stage.GetComponentsInChildren<Tilemap>(true).Single(m => m.name == "02_Cyan_Stickable");
            var geometry = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(new[] { normal, magnetic }, stage.routeRoomStartXs);
            var filters = settings.GetComponentsInChildren<MeshFilter>(true);
            var coverage = FoundrySurfaceReadabilityPass.CompareGeometry(geometry, filters);
            if (!coverage.passed) failures.Add("Stored surface meshes no longer match every actual exposed collision face.");
            var shader = Shader.Find(ShaderName);
            var shaderErrors = ShaderErrors(shader);
            if (shaderErrors.Length > 0) failures.AddRange(shaderErrors);
            if (!settings.isActiveAndEnabled || !settings.Enabled || !settings.YellowBlackSurfaceMode)
                failures.Add("Yellow/black surface classification is not active.");
            int checkedVertices = 0, magneticVertices = 0, normalVertices = 0;
            foreach (var filter in filters)
            {
                var mesh = filter.sharedMesh;
                if (!mesh) { failures.Add(filter.name + ": missing surface mesh."); continue; }
                var flags = mesh.uv2; var vertices = mesh.vertices;
                if (flags.Length != vertices.Length || vertices.Length % 4 != 0)
                { failures.Add(filter.name + ": malformed per-face flag arrays."); continue; }
                for (int start = 0; start < flags.Length; start += 4)
                {
                    for (int i = start; i < start + 4; i++)
                    {
                        checkedVertices++;
                        if (flags[i] != flags[start] || (flags[i].x != 0f && flags[i].x != 1f))
                            failures.Add(filter.name + ": non-constant/non-binary magnetic flag at vertex " + i + ".");
                        if (flags[i].x > .5f) magneticVertices++; else normalVertices++;
                    }
                }
            }
            var block = new MaterialPropertyBlock();
            int checkedRenderers = 0;
            foreach (var renderer in settings.SurfaceRenderers)
            {
                if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy)
                { failures.Add("A configured surface renderer is missing or hidden."); continue; }
                checkedRenderers++;
                if (!renderer.sharedMaterial || renderer.sharedMaterial.shader != shader || Properties.Any(p => !renderer.sharedMaterial.HasProperty(p)))
                    failures.Add(renderer.name + ": wrong material/shader classification properties.");
                renderer.GetPropertyBlock(block);
                if (block.GetFloat("_YellowBlackSurfaceMode") < .5f ||
                    !Near(block.GetColor("_NonMagneticTint"), settings.NonMagneticTint) ||
                    !Near(block.GetColor("_MagneticBlackTint"), settings.MagneticBlackTint) ||
                    Mathf.Abs(block.GetFloat("_ClassificationBandWidth") - Mathf.Clamp(settings.ClassificationBandWidth, .125f, .3125f)) > .0001f)
                    failures.Add(renderer.name + ": renderer property block is stale or misclassified.");
            }
            if (settings.GetComponentsInChildren<Collider2D>(true).Length != 0)
                failures.Add("Classification display must not add physics colliders.");
            return new { passed = failures.Count == 0, failures, coverage, shaderErrors,
                rooms = geometry.rooms, normalFaces = geometry.NeutralFaces, magneticFaces = geometry.MagneticFaces,
                checkedRenderers, checkedVertices, normalVertices, magneticVertices,
                topology = geometry.topologyHash, storedTopology = settings.BuiltTopologyHash,
                classificationBandWidthMetres = settings.ClassificationBandWidth,
                nonMagneticTint = Colour(settings.NonMagneticTint), magneticBlackTint = Colour(settings.MagneticBlackTint),
                sceneDirty = stage.gameObject.scene.isDirty,
                scope = "Read-only actual face coverage and shader input binding; run the separate render fixtures for GPU output." };
        }

        [CliCommand("foundry_surface_classification_fixtures", "Render temporary production-generated normal/magnetic tile surface meshes offscreen; read back top, both walls, bottom, transparency and selectable band widths. Keeps user scenes and assets unchanged.")]
        public static object RunFixtures()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play before isolated rendering fixtures.");
            var shader = Shader.Find(ShaderName);
            var shaderErrors = ShaderErrors(shader);
            if (shaderErrors.Length != 0) return new { passed = false, failures = shaderErrors };
            var userScene = SceneManager.GetActiveScene();
            bool dirty = userScene.isDirty; int roots = userScene.rootCount;
            var loadedScenes = Enumerable.Range(0, SceneManager.sceneCount).Select(i => SceneManager.GetSceneAt(i))
                .Select(s => (scene: s, dirty: s.isDirty, roots: s.rootCount)).ToArray();
            var previousTarget = RenderTexture.active;
            var preview = EditorSceneManager.NewPreviewScene();
            var results = new List<object>(); var failures = new List<string>(); var samples = new List<object>();
            Mesh mesh = null; Material material = null; RenderTexture target = null; Texture2D readback = null;
            Tile tile = null;
            void Test(string name, bool passed)
            { results.Add(new { name, passed }); if (!passed) failures.Add(name); }
            try
            {
                var grid = Node(preview, "Isolated classification Grid").AddComponent<Grid>();
                grid.cellSize = new Vector3(.5f, .5f, 1f);
                var normal = Node(preview, "01_Steel_NoStick", grid.transform).AddComponent<Tilemap>();
                var magnetic = Node(preview, "02_Cyan_Stickable", grid.transform).AddComponent<Tilemap>();
                tile = ScriptableObject.CreateInstance<Tile>(); tile.hideFlags = HideFlags.HideAndDontSave;
                for (int y = 0; y < 2; y++) for (int x = 0; x < 2; x++)
                { normal.SetTile(new Vector3Int(x, y, 0), tile); magnetic.SetTile(new Vector3Int(x + 4, y, 0), tile); }
                var surfaceObject = Node(preview, "Isolated actual face renderer");
                var filter = surfaceObject.AddComponent<MeshFilter>(); var renderer = surfaceObject.AddComponent<MeshRenderer>();
                var geometry = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(new[] { normal, magnetic }, new[] { 0f });
                mesh = FoundrySurfaceReadabilityPass.CreateMeshForRoom(geometry, 0, surfaceObject.transform);
                mesh.hideFlags = HideFlags.HideAndDontSave; filter.sharedMesh = mesh;
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                renderer.sharedMaterial = material;
                var settings = surfaceObject.AddComponent<FoundrySurfaceReadability>();
                settings.AutoRebuildInEditor = false;
                settings.YellowBlackSurfaceMode = true;
                settings.NonMagneticTint = Yellow;
                settings.MagneticBlackTint = Black;
                settings.ClassificationBandWidth = .25f;
                // The new mode must win over both old overlay-only and zero
                // legacy magnetic strength; otherwise magnets disappear.
                settings.RuleTileOverlayOnly = true;
                settings.MagneticStrength = 0f;
                settings.Configure(new[] { renderer }, Array.Empty<MeshRenderer>());
                Test("Actual occupancy supplies 8 normal and 8 magnetic exterior faces only", geometry.occupiedCells == 8 && geometry.NeutralFaces == 8 && geometry.MagneticFaces == 8 &&
                    FoundrySurfaceReadabilityPass.CompareGeometry(geometry, new[] { filter }).passed);
                Test("Temporary material exposes all four classification properties", Properties.All(material.HasProperty));
                Test("No classification fixture collider is created", surfaceObject.GetComponentsInChildren<Collider2D>(true).Length == 0);
                var sourceHash = geometry.topologyHash;
                target = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
                { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point, useMipMap = false, autoGenerateMips = false, antiAliasing = 1 };
                if (!target.Create()) throw new InvalidOperationException("Offscreen render target could not be created.");
                readback = new Texture2D(Width, Height, TextureFormat.RGBAFloat, false, true) { hideFlags = HideFlags.HideAndDontSave };
                var block = new MaterialPropertyBlock();
                foreach (float band in new[] { .25f, .125f, .3125f })
                {
                    settings.ClassificationBandWidth = band; settings.RefreshPresentation(); renderer.GetPropertyBlock(block);
                    Render(mesh, material, block, target, readback);
                    for (int kind = 0; kind < 2; kind++) for (int side = 0; side < 4; side++)
                    {
                        Vector2 origin = FaceStart[side] + Vector2.right * (kind * 2f);
                        var inward = Inward[side];
                        // The outer face mesh begins 15mm inside collision. Stay
                        // away from corner intersections and raster boundaries.
                        var inside = Pixel(readback, origin + inward * (band * .5f));
                        var beyond = Pixel(readback, origin + inward * (band + .035f));
                        var outside = Pixel(readback, origin - inward * .08f);
                        string label = (kind == 0 ? "normal yellow " : "magnetic black ") + SideNames[side] + " / band " + band;
                        bool colour = kind == 0 ? YellowLike(inside) : BlackLike(inside);
                        Test(label + " has opaque classification pixels", inside.a > .98f && colour);
                        Test(label + " does not paint beyond its inward band", Mathf.Abs(beyond.a) < .005f);
                        Test(label + " never paints outside physical terrain", Mathf.Abs(outside.a) < .005f);
                        samples.Add(new { kind = kind == 0 ? "nonmagnetic" : "magnetic", side = SideNames[side], band,
                            inside = Colour(inside), pastBand = Colour(beyond), outside = Colour(outside) });
                    }
                    Test("Both building interiors remain transparent / band " + band,
                        Pixel(readback, new Vector2(.5f, .5f)).a < .005f && Pixel(readback, new Vector2(2.5f, .5f)).a < .005f);
                }
                // Black cannot be mistaken for a transparent missing renderer:
                // alpha above was measured separately from dark RGB.
                settings.YellowBlackSurfaceMode = false; settings.RefreshPresentation(); renderer.GetPropertyBlock(block);
                Render(mesh, material, block, target, readback);
                Test("Disabling new mode preserves old overlay-only plus zero-strength transparency",
                    Pixel(readback, new Vector2(.25f, .89f)).a < .005f && Pixel(readback, new Vector2(2.25f, .89f)).a < .005f);
                settings.RuleTileOverlayOnly = false; settings.RefreshPresentation(); renderer.GetPropertyBlock(block);
                Render(mesh, material, block, target, readback);
                Test("Disabling new mode retains legacy opaque metal presentation",
                    Pixel(readback, new Vector2(.25f, .89f)).a > .98f && Pixel(readback, new Vector2(2.25f, .89f)).a > .98f);
                var after = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(new[] { normal, magnetic }, new[] { 0f });
                Test("Rendering and changing presentation never alter source cells or UV2 coverage", sourceHash == after.topologyHash &&
                    FoundrySurfaceReadabilityPass.CompareGeometry(after, new[] { filter }).passed);
            }
            catch (Exception exception) { failures.Add(exception.ToString()); }
            finally
            {
                RenderTexture.active = previousTarget;
                EditorSceneManager.ClosePreviewScene(preview);
                if (mesh) Object.DestroyImmediate(mesh); if (material) Object.DestroyImmediate(material);
                if (tile) Object.DestroyImmediate(tile); if (readback) Object.DestroyImmediate(readback);
                if (target) { target.Release(); Object.DestroyImmediate(target); }
            }
            Test("User active scene, root counts and dirty flags remain unchanged",
                SceneManager.GetActiveScene() == userScene && userScene.rootCount == roots && userScene.isDirty == dirty &&
                loadedScenes.All(s => s.scene.IsValid() && s.scene.rootCount == s.roots && s.scene.isDirty == s.dirty));
            return new { passed = failures.Count == 0, tests = results.Count, results, failures, samples,
                preservedScene = userScene.path,
                scope = "GPU readback of temporary production-generated meshes; no user camera, tilemap, material, asset or Undo edits." };
        }

        private static void Render(Mesh mesh, Material material, MaterialPropertyBlock block, RenderTexture target, Texture2D readback)
        {
            var commands = new CommandBuffer { name = "Isolated yellow-black surface GPU fixture" };
            try
            {
                commands.SetRenderTarget(target);
                commands.ClearRenderTarget(true, true, Color.clear);
                commands.SetViewProjectionMatrices(Matrix4x4.identity,
                    GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(-.5f, 3.5f, -.5f, 1.5f, -1f, 1f), true));
                commands.DrawMesh(mesh, Matrix4x4.identity, material, 0, 0, block);
                Graphics.ExecuteCommandBuffer(commands);
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false); readback.Apply(false, false);
            }
            finally { commands.Release(); }
        }

        private static Color Pixel(Texture2D texture, Vector2 point)
        {
            int x = Mathf.Clamp(Mathf.FloorToInt((point.x + .5f) * Width / 4f), 0, Width - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt((point.y + .5f) * Height / 2f), 0, Height - 1);
            return texture.GetPixel(x, y);
        }
        private static bool YellowLike(Color c) => c.r > .12f && c.g > .06f && c.r > c.g * 1.08f && c.g > c.b * 1.5f;
        private static bool BlackLike(Color c) => c.r >= -.001f && c.g >= -.001f && c.b >= -.001f && Mathf.Max(c.r, c.g, c.b) < .15f;
        private static bool Near(Color a, Color b) => Mathf.Abs(a.r - b.r) < .001f && Mathf.Abs(a.g - b.g) < .001f && Mathf.Abs(a.b - b.b) < .001f && Mathf.Abs(a.a - b.a) < .001f;
        private static object Colour(Color c) => new { r = c.r, g = c.g, b = c.b, a = c.a };
        private static string[] ShaderErrors(Shader shader) => !shader ? new[] { "Surface shader is missing." } :
            ShaderUtil.GetShaderMessages(shader).Where(m => m.severity.ToString() == "Error").Select(m => m.message).ToArray();
        private static GameObject Node(Scene scene, string name, Transform parent = null)
        {
            var node = EditorUtility.CreateGameObjectWithHideFlags(name, HideFlags.HideAndDontSave);
            SceneManager.MoveGameObjectToScene(node, scene); if (parent) node.transform.SetParent(parent, false); return node;
        }
    }
}
