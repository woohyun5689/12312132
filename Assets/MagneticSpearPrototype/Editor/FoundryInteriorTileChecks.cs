using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Actual Tilemap rendering checks confined to disposable asset clones and a preview scene.</summary>
    public static class FoundryInteriorTileChecks
    {
        private const string RulePath = "Assets/MagneticSpearPrototype/Data/IronFoundry/IndustrialNeon_HalfMetre_RuleTile.asset";
        internal const string ConnectedCapTexturePath = "Assets/MagneticSpearPrototype/Art/FoundryInterior/FoundryConnectedRims.png";
        private static readonly Vector3Int[] Neighbors =
        {
            new Vector3Int(-1, -1, 0), new Vector3Int(0, -1, 0), new Vector3Int(1, -1, 0),
            new Vector3Int(-1, 0, 0), new Vector3Int(1, 0, 0),
            new Vector3Int(-1, 1, 0), new Vector3Int(0, 1, 0), new Vector3Int(1, 1, 0)
        };

        [CliCommand("foundry_interior_tile_checks", "Verify all 255 edge topologies, the 256-slice interior atlas, negative coordinate wrapping, real Tilemap paint/erase refresh and override preservation using only disposable clones in a preview scene.")]
        public static object Check()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play before isolated interior-tile checks.");
            var source = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(RulePath);
            var configured = source ? source.m_InstanceTile as CompactRoadConnectedRuleTile : null;
            if (!configured || !configured.HasInteriorAtlas)
                throw new InvalidOperationException("Configure the existing half-metre override instance's interior atlas first.");
            var atlas = configured.InteriorAtlasSprites.ToArray();
            if (configured.InteriorAtlasColumns != 16 || atlas.Length != 256 || atlas.Any(s => !s))
                throw new InvalidOperationException("This fixture expects the configured 16 by 16 atlas, with 256 non-null sprites.");

            var originalScene = SceneManager.GetActiveScene();
            int originalRoots = originalScene.rootCount;
            bool originalDirty = originalScene.isDirty;
            string sourceJson = EditorJsonUtility.ToJson(source);
            string instanceJson = EditorJsonUtility.ToJson(configured);
            string baseJson = EditorJsonUtility.ToJson(source.m_Tile);
            int sourceDirty = EditorUtility.GetDirtyCount(source), instanceDirty = EditorUtility.GetDirtyCount(configured), baseDirty = EditorUtility.GetDirtyCount(source.m_Tile);
            var results = new List<object>();
            var failures = new List<string>();
            var owned = new List<Object>();
            var preview = EditorSceneManager.NewPreviewScene();
            void Require(string label, bool passed, object detail = null)
            { results.Add(new { label, passed, detail }); if (!passed) failures.Add(label); }

            try
            {
                var reference = Clone(source, "InteriorFixture_OriginalEdges", owned);
                ((CompactRoadConnectedRuleTile)reference.m_InstanceTile).ConfigureInteriorAtlas(Array.Empty<Sprite>(), 16);
                var varied = Clone(source, "InteriorFixture_Atlas", owned);
                var variedRule = (CompactRoadConnectedRuleTile)varied.m_InstanceTile;
                var grid = Node(preview, "Isolated interior fixture grid");
                grid.AddComponent<Grid>().cellSize = new Vector3(.5f, .5f, 1f);
                var referenceMap = Node(preview, "Original edge reference", grid.transform).AddComponent<Tilemap>();
                var variedMap = Node(preview, "Interior variation under test", grid.transform).AddComponent<Tilemap>();

                // The interior profile must not change the bound border rules.
                // A native rim cap may be transparent: the continuous material
                // supplies the opaque panel beneath it in every occupied cell.
                var centre = new Vector3Int(63, -64, 0);
                var edgeFailures = new List<int>();
                for (int mask = 0; mask < 255; mask++)
                {
                    SetMask(referenceMap, reference, centre, mask);
                    SetMask(variedMap, varied, centre, mask);
                    if (!SameRenderedData(referenceMap, variedMap, centre)) edgeFailures.Add(mask);
                }
                Require("All 255 incomplete-neighbour topologies preserve the bound border sprite, transform, color and collider data",
                    edgeFailures.Count == 0, new { tested = 255, failedMasks = edgeFailures.ToArray() });

                if (UsesConnectedCaps(reference.m_InstanceTile))
                    CheckConnectedCaps(referenceMap, reference, Require);

                // Surround exactly one 16x16 atlas period with occupied cells.
                // Check the sprite rectangles too, so a wrongly ordered atlas
                // cannot pass just by agreeing with the implementation's selector.
                variedMap.ClearAllTiles(); referenceMap.ClearAllTiles();
                Fill(variedMap, varied, new BoundsInt(-1, -1, 0, 18, 18, 1));
                Fill(referenceMap, reference, new BoundsInt(-1, -1, 0, 18, 18, 1));
                int assembled = 0, sameIdentity = 0, unchangedNonSpriteData = 0;
                var selected = new HashSet<Sprite>();
                bool layout = atlas.Select(s => s.texture).Distinct().Count() == 1;
                for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                {
                    int index = y * 16 + x;
                    var cell = new Vector3Int(x, y, 0);
                    var sprite = variedMap.GetSprite(cell);
                    var expectedRect = new Rect(x * 16, y * 16, 16, 16);
                    layout &= atlas[index].rect == expectedRect && Mathf.Abs(atlas[index].pixelsPerUnit - 32f) < .001f &&
                        Vector2.Distance(atlas[index].bounds.size, Vector2.one * .5f) < .001f;
                    if (sprite == atlas[index]) assembled++;
                    if (variedMap.GetTile(cell) == varied) sameIdentity++;
                    if (SameNonSpriteData(referenceMap, variedMap, cell)) unchangedNonSpriteData++;
                    selected.Add(sprite);
                }
                Require("All 256 interior cells reconstruct the original 256x256 atlas in bottom-left row-major order",
                    assembled == 256 && selected.Count == 256 && layout, new { assembled, distinctSprites = selected.Count, layout });
                Require("Interior selection changes only the sprite, retaining one RuleOverrideTile identity and its other TileData",
                    sameIdentity == 256 && unchangedNonSpriteData == 256, new { sameIdentity, unchangedNonSpriteData });

                var wrapCases = new[]
                {
                    new Vector3Int(-1, -1, 255), new Vector3Int(-16, -16, 0),
                    new Vector3Int(-17, 0, 15), new Vector3Int(16, 0, 0),
                    new Vector3Int(0, 16, 0), new Vector3Int(31, 31, 255),
                    new Vector3Int(-33, 17, 31), new Vector3Int(-16, 15, 240),
                    new Vector3Int(63, 64, 15), new Vector3Int(64, 63, 240)
                };
                int wrapped = 0;
                foreach (var example in wrapCases)
                {
                    var position = new Vector3Int(example.x, example.y, 0);
                    variedMap.ClearAllTiles();
                    SetMask(variedMap, varied, position, 255);
                    if (variedMap.GetSprite(position) == atlas[example.z] && variedRule.InteriorSpriteAt(position) == atlas[example.z]) wrapped++;
                }
                Require("Actual rendered cells wrap correctly at negative coordinates and 16/64-cell boundaries", wrapped == wrapCases.Length,
                    new { tested = wrapCases.Length, passed = wrapped });

                // No RefreshTile/RefreshAllTiles calls after these edits: this
                // verifies the production RuleTile neighbour-refresh behaviour.
                centre = new Vector3Int(-16, 64, 0);
                variedMap.ClearAllTiles(); referenceMap.ClearAllTiles();
                SetMask(variedMap, varied, centre, 255);
                SetMask(referenceMap, reference, centre, 255);
                int removed = 0, restored = 0;
                foreach (var neighbor in Neighbors)
                {
                    variedMap.SetTile(centre + neighbor, null);
                    referenceMap.SetTile(centre + neighbor, null);
                    if (SameRenderedData(referenceMap, variedMap, centre) && variedMap.GetSprite(centre) != atlas[0]) removed++;
                    variedMap.SetTile(centre + neighbor, varied);
                    referenceMap.SetTile(centre + neighbor, reference);
                    if (variedMap.GetSprite(centre) == atlas[0]) restored++;
                }
                Require("Erasing and repainting each cardinal/diagonal neighbour immediately reclassifies the centre", removed == 8 && restored == 8,
                    new { erased = removed, restored });
                var normalTheme = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(
                    "Assets/MagneticSpearPrototype/Data/Tiles/CompactRoad/Themes/IndustrialNeon_CompactRoad_RuleOverrideTile.asset");
                variedMap.SetTile(centre + Vector3Int.right, normalTheme);
                Require("An adjoining existing terrain override remains connected and keeps the centre classified as interior",
                    normalTheme && variedMap.GetSprite(centre) == atlas[0]);

                // Unity's PrepareOverride makes a temporary ScriptableObject
                // clone internally. Track it as well as our explicit clones so
                // this fixture leaves no temporary objects behind.
                var existingRules = new HashSet<int>(Resources.FindObjectsOfTypeAll<CompactRoadConnectedRuleTile>().Select(t => t.GetInstanceID()));
                var beforeSprites = variedRule.InteriorAtlasSprites.ToArray();
                varied.Override();
                foreach (var transient in Resources.FindObjectsOfTypeAll<CompactRoadConnectedRuleTile>())
                    if (!existingRules.Contains(transient.GetInstanceID()) && !EditorUtility.IsPersistent(transient)) owned.Add(transient);
                bool retained = varied.m_InstanceTile == variedRule && variedRule.HasInteriorAtlas && variedRule.InteriorAtlasColumns == 16 &&
                    variedRule.InteriorAtlasSprites.SequenceEqual(beforeSprites);
                variedMap.RefreshAllTiles();
                Require("RuleOverrideTile.Override preserves the instance-only atlas fields and rendered interior", retained && variedMap.GetSprite(centre) == atlas[0]);

                // Source artwork may be larger. These are the imported pixels
                // the real 16px Sprite rectangles address after Unity resizing.
                var imported = atlas[0].texture;
                Require("The complete imported interior atlas is opaque and uses the intended 256x256 canvas",
                    imported.isReadable && imported.width == 256 && imported.height == 256 &&
                    imported.GetPixels32().All(pixel => pixel.a == 255));
                Require("Preview fixture adds no physics components", grid.GetComponentsInChildren<Collider2D>(true).Length == 0 &&
                    grid.GetComponentsInChildren<Rigidbody2D>(true).Length == 0);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
                foreach (var temporary in owned.Distinct().Reverse()) if (temporary) Object.DestroyImmediate(temporary);
            }

            Require("The source override, its instance and the original base RuleTile are unchanged",
                sourceJson == EditorJsonUtility.ToJson(source) && instanceJson == EditorJsonUtility.ToJson(configured) && baseJson == EditorJsonUtility.ToJson(source.m_Tile) &&
                sourceDirty == EditorUtility.GetDirtyCount(source) && instanceDirty == EditorUtility.GetDirtyCount(configured) && baseDirty == EditorUtility.GetDirtyCount(source.m_Tile));
            Require("The user's active scene, root count and dirty state are unchanged",
                SceneManager.GetActiveScene() == originalScene && originalScene.rootCount == originalRoots && originalScene.isDirty == originalDirty);
            return new { passed = failures.Count == 0, sceneEdited = false, assetsEdited = false,
                checks = results.ToArray(), failures = failures.ToArray(),
                scope = "Isolated actual Tilemap/RuleTile selection, cap pixels and refresh; GPU compositing and the live-scene AutoSync scheduler are verified separately." };
        }

        internal static bool UsesConnectedCaps(RuleTile rule) => rule &&
            rule.m_TilingRules.SelectMany(r => r.m_Sprites).Append(rule.m_DefaultSprite)
                .Any(s => s && AssetDatabase.GetAssetPath(s.texture) == ConnectedCapTexturePath);

        private static void CheckConnectedCaps(Tilemap map, RuleOverrideTile tile, Action<string, bool, object> require)
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(ConnectedCapTexturePath);
            bool validTexture = texture && texture.isReadable && texture.width == 128 && texture.height == 128;
            require("Native rim caps use a readable 128x128 atlas", validTexture, null);
            if (!validTexture) return;
            var pixels = texture.GetPixels32();
            var palette = new HashSet<Color32>
            {
                new Color32(92,120,132,255), new Color32(43,51,60,255), new Color32(25,48,65,255),
                new Color32(5,16,24,255), new Color32(15,35,50,255), new Color32(4,9,15,255)
            };
            bool binaryPalette = pixels.All(p => p.a == 0 ? p.r == 0 && p.g == 0 && p.b == 0 : palette.Contains(p));
            bool logicalGrid = true;
            for (int y = 0; y < 128; y += 2)
            for (int x = 0; x < 128; x += 2)
            {
                var pixel = pixels[y * 128 + x];
                logicalGrid &= pixel.Equals(pixels[y * 128 + x + 1]) &&
                    pixel.Equals(pixels[(y + 1) * 128 + x]) && pixel.Equals(pixels[(y + 1) * 128 + x + 1]);
            }
            require("Native caps use only the six existing rim colors and transparent black in exact 2x2 blocks",
                binaryPalette && logicalGrid, new { binaryPalette, logicalGrid });

            var cache = new Dictionary<Sprite, Color32[]>();
            Color32[] CellPixels(Sprite sprite)
            {
                if (!sprite || sprite.texture != texture || sprite.rect.width != 16 || sprite.rect.height != 16) return null;
                if (cache.TryGetValue(sprite, out var cached)) return cached;
                var result = new Color32[256];
                int originX = Mathf.RoundToInt(sprite.rect.x), originY = Mathf.RoundToInt(sprite.rect.y);
                if (originX < 0 || originY < 0 || originX + 16 > 128 || originY + 16 > 128) return null;
                for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++)
                    result[y * 16 + x] = pixels[(originY + y) * 128 + originX + x];
                cache.Add(sprite, result);
                return result;
            }

            // Derive the expected support directly from the actual occupied
            // neighbors, rather than sharing the generator's mask/index code.
            var failedMasks = new List<int>();
            bool interiorTransparent = false;
            for (int mask = 0; mask < 256; mask++)
            {
                SetMask(map, tile, Vector3Int.zero, mask);
                var cap = CellPixels(map.GetSprite(Vector3Int.zero));
                bool correct = cap != null;
                if (correct)
                {
                    for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
                    {
                        int distance = int.MaxValue;
                        foreach (var offset in Neighbors)
                        {
                            if (map.HasTile(offset)) continue;
                            int dx = offset.x < 0 ? x : offset.x > 0 ? 7 - x : 0;
                            int dy = offset.y < 0 ? y : offset.y > 0 ? 7 - y : 0;
                            distance = Math.Min(distance, Math.Max(dx, dy));
                        }
                        correct &= (cap[(y * 2) * 16 + x * 2].a == 255) == (distance < 2);
                    }
                    if (mask == 255) interiorTransparent = cap.All(p => p.a == 0);
                }
                if (!correct) failedMasks.Add(mask);
            }
            require("All 256 actual neighbor masks confine rim ink to the true exterior and concave corners within four pixels",
                failedMasks.Count == 0, new { tested = 256, failedMasks = failedMasks.ToArray() });
            require("Fully surrounded cells have a completely transparent cap over the shared panel", interiorTransparent, null);

            // These silhouettes cover four convex/concave directions, the
            // reported lower-left corner, stairs, thin walls and isolated cells.
            // Compare alpha at adjoining cells: directional rim lighting may
            // legitimately change color where the surface turns a corner.
            var shapes = new[]
            {
                new[] { "#####", "#####", "#####", "#####" },
                new[] { "#####", "##.##", "##.##", "#####" },
                new[] { "##...", "##...", "#####", "#####" },
                new[] { "..###", ".####", "#####" },
                new[] { "..#..", "..#..", "#####", "..#..", "..#.." },
                new[] { "#####" }, new[] { "#", "#", "#", "#" }, new[] { "#" }, new[] { "#.", ".#" }
            };
            int seams = 0, mismatches = 0;
            bool resolved = true;
            foreach (var shape in shapes)
            {
                map.ClearAllTiles();
                var cells = new HashSet<Vector3Int>();
                for (int y = 0; y < shape.Length; y++) for (int x = 0; x < shape[y].Length; x++)
                    if (shape[y][x] == '#') cells.Add(new Vector3Int(x - 3, shape.Length - 1 - y - 2, 0));
                foreach (var cell in cells) map.SetTile(cell, tile);
                foreach (var cell in cells)
                {
                    var first = CellPixels(map.GetSprite(cell));
                    if (first == null) { resolved = false; continue; }
                    foreach (var offset in new[] { Vector3Int.right, Vector3Int.up })
                    {
                        if (!cells.Contains(cell + offset)) continue;
                        var second = CellPixels(map.GetSprite(cell + offset));
                        if (second == null) { resolved = false; continue; }
                        seams++;
                        for (int pixel = 0; pixel < 16; pixel++)
                        {
                            int firstIndex = offset.x == 1 ? pixel * 16 + 15 : 15 * 16 + pixel;
                            int secondIndex = offset.x == 1 ? pixel * 16 : pixel;
                            if (first[firstIndex].a != second[secondIndex].a) mismatches++;
                        }
                    }
                }
            }
            require("Convex corners, concave holes, stairs and one-cell walls keep rim coverage continuous across occupied cell seams",
                resolved && seams > 0 && mismatches == 0, new { shapes = shapes.Length, seams, mismatchedPixels = mismatches, resolved });
        }

        private static RuleOverrideTile Clone(RuleOverrideTile source, string name, List<Object> owned)
        {
            var clone = Object.Instantiate(source);
            clone.name = name; clone.hideFlags = HideFlags.HideAndDontSave; owned.Add(clone);
            clone.m_InstanceTile = Object.Instantiate(source.m_InstanceTile);
            clone.m_InstanceTile.name = name + "_Instance";
            clone.m_InstanceTile.hideFlags = HideFlags.HideAndDontSave; owned.Add(clone.m_InstanceTile);
            return clone;
        }

        private static GameObject Node(Scene scene, string name, Transform parent = null)
        {
            var node = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            SceneManager.MoveGameObjectToScene(node, scene);
            if (parent) node.transform.SetParent(parent, false);
            return node;
        }

        private static void SetMask(Tilemap map, TileBase tile, Vector3Int centre, int mask)
        {
            map.SetTile(centre, tile);
            for (int i = 0; i < Neighbors.Length; i++) map.SetTile(centre + Neighbors[i], (mask & (1 << i)) != 0 ? tile : null);
        }

        private static void Fill(Tilemap map, TileBase tile, BoundsInt bounds)
        {
            var tiles = Enumerable.Repeat(tile, bounds.size.x * bounds.size.y * bounds.size.z).ToArray();
            map.SetTilesBlock(bounds, tiles);
        }

        private static bool SameRenderedData(Tilemap reference, Tilemap actual, Vector3Int cell) =>
            reference.GetSprite(cell) == actual.GetSprite(cell) && SameNonSpriteData(reference, actual, cell);

        private static bool SameNonSpriteData(Tilemap reference, Tilemap actual, Vector3Int cell) =>
            reference.GetColor(cell) == actual.GetColor(cell) && reference.GetTransformMatrix(cell) == actual.GetTransformMatrix(cell) &&
            reference.GetColliderType(cell) == actual.GetColliderType(cell) && reference.GetTileFlags(cell) == actual.GetTileFlags(cell);
    }
}
