using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>
    /// Explicit authoring commands for the six decorative PNGs. These commands
    /// create reusable assets in an isolated preview scene; they never place
    /// objects in, rebuild, or save the user's open scene.
    /// </summary>
    public static class FoundryDecorPropAssets
    {
        public const string ArtFolder = "Assets/MagneticSpearPrototype/Art/FoundryProps";
        public const string PrefabFolder = "Assets/MagneticSpearPrototype/Prefabs/FoundryProps";
        public const string PackagePath = "output/FoundryProps/FoundryDecorProps.unitypackage";
        public const int SortingOrder = -42;

        private sealed class Definition
        {
            public readonly string name;
            public readonly float height;
            public readonly bool ceilingAnchor;

            public Definition(string name, float height, bool ceilingAnchor = false)
            { this.name = name; this.height = height; this.ceilingAnchor = ceilingAnchor; }
        }

        private static readonly Definition[] Definitions =
        {
            new Definition("UtilityCabinet", 2.4f),
            new Definition("RooftopVent", 1.6f),
            new Definition("ValvePipes", 3.2f),
            new Definition("CargoStack", 1.3f),
            new Definition("WorkLamp", 4.3f),
            new Definition("HangingCables", 1.8f, true)
        };

        private sealed class Artwork
        {
            public Definition definition;
            public Vector2Int canvas;
            public RectInt opaque;
            public Vector2 pivot;
            public float pixelsPerUnit;
        }

        public static string[] PropNames => Definitions.Select(item => item.name).ToArray();
        public static string SpritePath(string name) => ArtFolder + "/" + name + ".png";
        public static string PrefabPath(string name) => PrefabFolder + "/" + name + ".prefab";

        /// <summary>Read-only solid artwork bounds at the prefab's unscaled mounting anchor.</summary>
        public static Bounds GetOpaqueLocalBounds(string name)
        {
            var definition = Definitions.FirstOrDefault(item => item.name == name);
            if (definition == null) throw new ArgumentException("Unknown decorative prop: " + name, nameof(name));
            var art = ReadArtwork(definition);
            Vector2 center = (art.opaque.center - Vector2.Scale(art.pivot, art.canvas)) / art.pixelsPerUnit;
            Vector2 size = new Vector2(art.opaque.width, art.opaque.height) / art.pixelsPerUnit;
            return new Bounds(new Vector3(center.x, center.y, 0f), new Vector3(size.x, size.y, 0f));
        }

        [MenuItem("Tools/자기창/배경 소품/PNG 가져오기 및 프리팹 만들기")]
        private static void PrepareMenu() => Debug.Log(Prepare());

        [CliCommand("foundry_prepare_decor_prop_assets", "Import six generated transparent decorative PNGs and create reusable sprite-only prefabs in a preview scene. No open scene changes.")]
        public static object Prepare()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play before preparing decorative prop assets.");

            // Preflight every source before changing any importer or prefab.
            var artwork = Definitions.Select(ReadArtwork).ToArray();
            foreach (var item in artwork) ConfigureImporter(item);
            EnsureFolder(PrefabFolder);

            var preview = EditorSceneManager.NewPreviewScene();
            try
            {
                foreach (var item in artwork)
                {
                    var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath(item.definition.name));
                    if (!sprite) throw new InvalidOperationException("Sprite import failed: " + item.definition.name);
                    GameObject root = null;
                    try
                    {
                        root = new GameObject(item.definition.name);
                        SceneManager.MoveGameObjectToScene(root, preview);
                        var renderer = root.AddComponent<SpriteRenderer>();
                        renderer.sprite = sprite;
                        renderer.sortingLayerID = 0;
                        renderer.sortingOrder = SortingOrder;
                        renderer.color = Color.white;
                        renderer.drawMode = SpriteDrawMode.Simple;
                        // A normal scale and an artwork-based pivot make a drag
                        // into the scene place the solid base on the chosen roof.
                        // No collider or behaviour is added: these are scenery.
                        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(item.definition.name), out bool saved);
                        if (!saved) throw new IOException("Could not save prop prefab: " + item.definition.name);
                    }
                    finally { if (root) Object.DestroyImmediate(root); }
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(preview); }

            // Stable asset paths preserve GUIDs when this explicit command is
            // repeated. Do not SaveAssets globally: unrelated dirty assets belong
            // to the user and are outside the scope of the prop builder.
            var failures = Inspect(out var results);
            if (failures.Count != 0)
                throw new InvalidOperationException("Prop preparation verification failed: " + string.Join("; ", failures));
            return new { prepared = true, count = artwork.Length, sceneEdited = false,
                prefabs = PrefabFolder, props = results, passed = true };
        }

        [MenuItem("Tools/자기창/배경 소품/프리팹 검수")]
        private static void ValidateMenu() => Debug.Log(Validate());

        [CliCommand("foundry_validate_decor_prop_assets", "Read-only validation of prop transparency, anchors, intended world heights, import settings, and six sprite-only prefabs.")]
        public static object Validate()
        {
            var failures = Inspect(out var results);
            return new { passed = failures.Count == 0, count = results.Count,
                failures = failures.ToArray(), props = results, sceneEdited = false };
        }

        [MenuItem("Tools/자기창/배경 소품/Unity 패키지 내보내기")]
        private static void ExportMenu() => Debug.Log(ExportPackage());

        [CliCommand("foundry_export_decor_prop_package", "Validate and export only the six decorative prefab assets and their PNGs; no scene, gameplay script, or unrelated dependency is included.")]
        public static object ExportPackage()
        {
            var failures = Inspect(out _);
            if (failures.Count != 0)
                throw new InvalidOperationException("Prepare valid props before export: " + string.Join("; ", failures));
            Directory.CreateDirectory(Path.GetDirectoryName(PackagePath));
            var paths = Definitions.SelectMany(item => new[] { SpritePath(item.name), PrefabPath(item.name) }).ToArray();
            // Built-in Sprites/Default requires no project material dependency.
            AssetDatabase.ExportPackage(paths, PackagePath, ExportPackageOptions.Default);
            return new { exported = true, path = PackagePath, assets = paths.Length, sceneEdited = false };
        }

        private static void ConfigureImporter(Artwork item)
        {
            string path = SpritePath(item.definition.name);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (!importer) throw new InvalidOperationException("Texture importer missing: " + path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = item.pixelsPerUnit;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.crunchedCompression = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = Mathf.NextPowerOfTwo(Mathf.Max(32, Mathf.Max(item.canvas.x, item.canvas.y)));
            importer.isReadable = false;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            settings.spritePivot = item.pivot;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
        }

        private static Artwork ReadArtwork(Definition definition)
        {
            string path = SpritePath(definition.name);
            if (!File.Exists(path)) throw new FileNotFoundException("Generated prop PNG is required.", path);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(path)))
                    throw new InvalidOperationException("Invalid PNG: " + path);
                int width = texture.width, height = texture.height;
                int left = width, bottom = height, right = -1, top = -1;
                bool transparent = false;
                var pixels = texture.GetPixels32();
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    byte alpha = pixels[y * width + x].a;
                    if (alpha < 32) transparent = true;
                    // The mounting anchor follows solid machinery, not faint
                    // glows or soft edge pixels. Source alpha is never modified.
                    if (alpha < 200) continue;
                    left = Mathf.Min(left, x); right = Mathf.Max(right, x);
                    bottom = Mathf.Min(bottom, y); top = Mathf.Max(top, y);
                }
                if (right < left || top < bottom)
                    throw new InvalidOperationException("No opaque prop geometry: " + path);
                if (!transparent)
                    throw new InvalidOperationException("Prop PNG must contain a transparent background: " + path);
                var opaque = new RectInt(left, bottom, right - left + 1, top - bottom + 1);
                // Use the real silhouette center even if a generated canvas has
                // unequal margins. Ceiling cables attach at their upper edge.
                var pivot = new Vector2(opaque.center.x / width,
                    (definition.ceilingAnchor ? opaque.yMax : opaque.yMin) / (float)height);
                return new Artwork { definition = definition, canvas = new Vector2Int(width, height),
                    opaque = opaque, pivot = pivot, pixelsPerUnit = opaque.height / definition.height };
            }
            finally { Object.DestroyImmediate(texture); }
        }

        private static List<string> Inspect(out List<object> results)
        {
            var failures = new List<string>();
            results = new List<object>();
            foreach (var definition in Definitions)
            {
                Artwork art;
                try { art = ReadArtwork(definition); }
                catch (Exception exception) { failures.Add(exception.Message); continue; }
                string path = SpritePath(definition.name);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (!importer) failures.Add("Missing importer: " + path);
                else
                {
                    var settings = new TextureImporterSettings(); importer.ReadTextureSettings(settings);
                    if (importer.textureType != TextureImporterType.Sprite || importer.spriteImportMode != SpriteImportMode.Single ||
                        settings.spriteMeshType != SpriteMeshType.FullRect || importer.filterMode != FilterMode.Point ||
                        importer.mipmapEnabled || importer.wrapMode != TextureWrapMode.Clamp ||
                        importer.alphaSource != TextureImporterAlphaSource.FromInput || !importer.alphaIsTransparency ||
                        importer.textureCompression != TextureImporterCompression.Uncompressed || importer.crunchedCompression ||
                        importer.npotScale != TextureImporterNPOTScale.None ||
                        !Mathf.Approximately(importer.spritePixelsPerUnit, art.pixelsPerUnit) ||
                        (settings.spritePivot - art.pivot).sqrMagnitude > 0.00000001f)
                        failures.Add("Unexpected sprite import settings: " + path);
                }

                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if (!sprite) failures.Add("Missing sprite: " + path);
                else if (!Mathf.Approximately(sprite.pixelsPerUnit, art.pixelsPerUnit) ||
                         Vector2.Distance(sprite.pivot, Vector2.Scale(art.pivot, art.canvas)) > 0.02f ||
                         sprite.rect.width != art.canvas.x || sprite.rect.height != art.canvas.y)
                    failures.Add("Sprite dimensions, world scale, or mounting anchor differ: " + definition.name);

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(definition.name));
                if (!prefab) failures.Add("Missing prefab: " + definition.name);
                else
                {
                    var renderers = prefab.GetComponentsInChildren<SpriteRenderer>(true);
                    if (renderers.Length != 1 || renderers[0].gameObject != prefab || renderers[0].sprite != sprite ||
                        !renderers[0].enabled || renderers[0].sortingOrder != SortingOrder || renderers[0].sortingLayerID != 0 ||
                        renderers[0].color != Color.white || renderers[0].drawMode != SpriteDrawMode.Simple)
                        failures.Add("Unexpected sprite renderer: " + definition.name);
                    if (prefab.GetComponentsInChildren<Component>(true).Any(component =>
                            !component || !(component is Transform) && !(component is SpriteRenderer)))
                        failures.Add("Prop must have only Transform and SpriteRenderer components: " + definition.name);
                    if (prefab.transform.childCount != 0 || prefab.transform.localScale != Vector3.one ||
                        prefab.transform.localPosition != Vector3.zero || prefab.transform.localRotation != Quaternion.identity)
                        failures.Add("Prop prefab needs one unscaled root at the origin: " + definition.name);
                }
                results.Add(new { name = definition.name, prefab = PrefabPath(definition.name),
                    canvas = new { width = art.canvas.x, height = art.canvas.y },
                    opaque = new { x = art.opaque.x, y = art.opaque.y, width = art.opaque.width, height = art.opaque.height },
                    pixelsPerUnit = art.pixelsPerUnit, width = art.opaque.width / art.pixelsPerUnit,
                    height = art.opaque.height / art.pixelsPerUnit,
                    anchor = definition.ceilingAnchor ? "top-center" : "bottom-center", sortingOrder = SortingOrder });
            }
            return failures;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/');
            if (slash < 1) throw new InvalidOperationException("Cannot create asset folder: " + path);
            EnsureFolder(path.Substring(0, slash));
            AssetDatabase.CreateFolder(path.Substring(0, slash), path.Substring(slash + 1));
        }
    }
}
