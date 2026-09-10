using System;
using System.Collections.Generic;
using System.IO;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Imports the generated art and authors a reusable prefab without editing the open scene.</summary>
    public static class FoundryStageGateAssets
    {
        public const string ClosedPath = "Assets/MagneticSpearPrototype/Art/StageGates/FoundryStageGate_Closed.png";
        public const string OpenPath = "Assets/MagneticSpearPrototype/Art/StageGates/FoundryStageGate_Open.png";
        public const string PrefabPath = "Assets/MagneticSpearPrototype/Prefabs/StageGates/FoundryStageGate.prefab";
        public const float PixelsPerUnit = 128f;

        [MenuItem("Tools/자기창/스테이지 문/이미지 가져오기 및 프리팹 만들기")]
        private static void PrepareMenu() => Debug.Log(JsonUtility.ToJson(Prepare()));

        [CliCommand("foundry_prepare_stage_gate_assets", "Import the generated closed/open gate PNGs and create the reusable FoundryStageGate prefab. Does not edit or save any open scene.")]
        public static object Prepare()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play before importing the gate art and creating its prefab.");
            var closedPixels = ReadOpaqueBounds(ClosedPath, out var closedSize);
            var openPixels = ReadOpaqueBounds(OpenPath, out var openSize);
            if (closedSize != openSize)
                throw new InvalidOperationException("Closed and open artwork must use the same canvas dimensions.");
            // Both states share a pivot at the bottom of the metal housing. Margins
            // stay in the sprite rect so opening cannot move or rescale the art.
            int bottom = Mathf.Min(closedPixels.yMin, openPixels.yMin);
            var pivot = new Vector2(0.5f, bottom / (float)closedSize.y);
            ConfigureImporter(ClosedPath, pivot);
            ConfigureImporter(OpenPath, pivot);
            var closed = AssetDatabase.LoadAssetAtPath<Sprite>(ClosedPath);
            var open = AssetDatabase.LoadAssetAtPath<Sprite>(OpenPath);
            if (!closed || !open) throw new InvalidOperationException("The gate PNGs did not import as sprites.");
            EnsureFolder("Assets/MagneticSpearPrototype/Prefabs/StageGates");
            var previewScene = EditorSceneManager.NewPreviewScene();
            GameObject root = null;
            try
            {
                root = new GameObject("FoundryStageGate");
                SceneManager.MoveGameObjectToScene(root, previewScene);
                root.transform.localScale = new Vector3(0.5f, 0.5f, 1f);
                var openRenderer = MakeRenderer(root.transform, "Open · 청록 통과", open, 4);
                var closedRenderer = MakeRenderer(root.transform, "Closed · 잠긴 강철벽", closed, 5);
                var blocker = root.AddComponent<BoxCollider2D>();
                // Keep the collider inside the visible housing; transparent margins
                // must never create an invisible extension of the blocking wall.
                float inset = closedPixels.width * 0.04f;
                blocker.size = new Vector2((closedPixels.width - inset * 2f) / PixelsPerUnit,
                    closedPixels.height / PixelsPerUnit);
                blocker.offset = new Vector2((closedPixels.center.x - closedSize.x * 0.5f) / PixelsPerUnit,
                    (closedPixels.center.y - bottom) / PixelsPerUnit);
                blocker.isTrigger = false;
                var gate = root.AddComponent<FoundryStageGate2D>();
                root.GetComponent<SortingGroup>().sortingOrder = 5;
                gate.closedRenderer = closedRenderer;
                gate.openRenderer = openRenderer;
                gate.blocker = blocker;
                gate.requiredPreviousStageId = "STAGE_01";
                gate.openingDuration = 0.8f;
                openRenderer.enabled = false;
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool saved);
                if (!saved) throw new InvalidOperationException("Saving the FoundryStageGate prefab failed.");
            }
            finally
            {
                if (root) Object.DestroyImmediate(root);
                EditorSceneManager.ClosePreviewScene(previewScene);
            }
            AssetDatabase.SaveAssets();
            return new { prepared = true, prefab = PrefabPath, pixelsPerUnit = PixelsPerUnit,
                canvas = new { width = closedSize.x, height = closedSize.y },
                closedOpaqueBounds = BoundsInfo(closedPixels), openOpaqueBounds = BoundsInfo(openPixels),
                pivot = new { x = pivot.x, y = pivot.y }, sceneEdited = false, status = Status() };
        }

        [CliCommand("foundry_export_stage_gate_package", "Export the gate prefab, both PNGs and its three runtime scripts for this game, without unrelated scene dependencies. The optional trigger requires MagneticSpearPlayer.")]
        public static object ExportPackage()
        {
            if (!AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath))
                throw new InvalidOperationException("Prepare the gate prefab before exporting it.");
            const string path = "output/StageGates/FoundryStageGate.unitypackage";
            Directory.CreateDirectory("output/StageGates");
            AssetDatabase.ExportPackage(new[] { PrefabPath, ClosedPath, OpenPath,
                "Assets/MagneticSpearPrototype/Runtime/FoundryStageGate2D.cs",
                "Assets/MagneticSpearPrototype/Runtime/FoundryStageProgress2D.cs",
                "Assets/MagneticSpearPrototype/Runtime/FoundryStageClearTrigger2D.cs" }, path, ExportPackageOptions.Recurse);
            return new { exported = true, path };
        }

        [CliCommand("foundry_stage_gate_asset_status", "Check gate sprite import settings, aligned sprite pivots, prefab references and initial blocking state without changing assets or scenes.")]
        public static object Status()
        {
            var failures = new List<string>();
            var closed = AssetDatabase.LoadAssetAtPath<Sprite>(ClosedPath);
            var open = AssetDatabase.LoadAssetAtPath<Sprite>(OpenPath);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            InspectImporter(ClosedPath, failures);
            InspectImporter(OpenPath, failures);
            if (!closed || !open) failures.Add("Both closed/open sprites are required.");
            else if (closed.rect != open.rect || closed.pivot != open.pivot || closed.pixelsPerUnit != open.pixelsPerUnit)
                failures.Add("Closed/open sprite canvas, pivot and PPU must match exactly.");
            var gate = prefab ? prefab.GetComponent<FoundryStageGate2D>() : null;
            if (!gate) failures.Add("The gate prefab or its runtime component is missing.");
            else
            {
                if (!gate.closedRenderer || gate.closedRenderer.sprite != closed) failures.Add("Closed sprite reference is missing or incorrect.");
                if (!gate.openRenderer || gate.openRenderer.sprite != open) failures.Add("Open sprite reference is missing or incorrect.");
                if (!gate.blocker || gate.blocker.isTrigger || !gate.blocker.enabled) failures.Add("The default gate must have an enabled solid blocker.");
                if (string.IsNullOrWhiteSpace(gate.requiredPreviousStageId)) failures.Add("A previous-stage ID is required.");
                if (gate.closedRenderer && gate.openRenderer)
                {
                    if (gate.closedRenderer.sortingOrder <= gate.openRenderer.sortingOrder) failures.Add("Closed art must sort above the open state for the wipe.");
                    if (gate.closedRenderer.transform.localPosition != gate.openRenderer.transform.localPosition ||
                        gate.closedRenderer.transform.localScale != gate.openRenderer.transform.localScale)
                        failures.Add("State renderer positions and scales must match.");
                    if (!gate.closedRenderer.enabled || gate.openRenderer.enabled) failures.Add("Prefab must initially display only the closed state.");
                }
            }
            return new { passed = failures.Count == 0, prefab = PrefabPath, failures = failures.ToArray(),
                collider = gate && gate.blocker ? new { sizeX = gate.blocker.size.x, sizeY = gate.blocker.size.y,
                    offsetX = gate.blocker.offset.x, offsetY = gate.blocker.offset.y } : null };
        }

        private static SpriteRenderer MakeRenderer(Transform parent, string name, Sprite sprite, int order)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent, false);
            var renderer = child.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.sortingOrder = order;
            return renderer;
        }

        private static void ConfigureImporter(string path, Vector2 pivot)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (!importer) throw new InvalidOperationException("Texture importer missing: " + path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = PixelsPerUnit;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.crunchedCompression = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 2048;
            importer.isReadable = false;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            settings.spritePivot = pivot;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
        }

        private static void InspectImporter(string path, List<string> failures)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (!importer) { failures.Add("Missing texture: " + path); return; }
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            if (importer.textureType != TextureImporterType.Sprite || importer.spriteImportMode != SpriteImportMode.Single ||
                settings.spriteMeshType != SpriteMeshType.FullRect || importer.filterMode != FilterMode.Point ||
                importer.mipmapEnabled || importer.wrapMode != TextureWrapMode.Clamp || !importer.alphaIsTransparency ||
                importer.textureCompression != TextureImporterCompression.Uncompressed || importer.spritePixelsPerUnit != PixelsPerUnit)
                failures.Add("Unexpected sprite import settings: " + path);
        }

        private static RectInt ReadOpaqueBounds(string path, out Vector2Int size)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Generated gate artwork is required before setup.", path);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(path))) throw new InvalidOperationException("Invalid gate PNG: " + path);
                size = new Vector2Int(texture.width, texture.height);
                var pixels = texture.GetPixels32();
                int left = size.x, right = -1, bottom = size.y, top = -1;
                int transparent = 0;
                for (int y = 0; y < size.y; y++)
                for (int x = 0; x < size.x; x++)
                {
                    if (pixels[y * size.x + x].a < 200) { transparent++; continue; }
                    left = Mathf.Min(left, x); right = Mathf.Max(right, x);
                    bottom = Mathf.Min(bottom, y); top = Mathf.Max(top, y);
                }
                if (right < left) throw new InvalidOperationException("Artwork is entirely transparent: " + path);
                if (transparent == 0) throw new InvalidOperationException("Gate artwork needs a transparent background: " + path);
                return new RectInt(left, bottom, right - left + 1, top - bottom + 1);
            }
            finally { Object.DestroyImmediate(texture); }
        }

        private static object BoundsInfo(RectInt rect) => new { x = rect.x, y = rect.y, width = rect.width, height = rect.height };

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = path.Substring(0, path.LastIndexOf('/'));
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(path.LastIndexOf('/') + 1));
        }
    }
}
