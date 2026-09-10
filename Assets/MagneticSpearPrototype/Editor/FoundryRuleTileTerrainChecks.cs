using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Read-only scene checks; the small rule fixtures live only in a preview scene.</summary>
    public static class FoundryRuleTileTerrainChecks
    {
        private const string VisualName = "10_RuleTile_Terrain_Visual_NoCollision";
        private const string RulePath = "Assets/MagneticSpearPrototype/Data/IronFoundry/IndustrialNeon_HalfMetre_RuleTile.asset";
        private const int Chunk = 64;
        private static string baselineScene;
        private static string baselineNormal;
        private static string baselineMagnetic;
        private static string baselineProtected;
        private static readonly Vector3Int[] Cardinal =
        { Vector3Int.left, Vector3Int.right, Vector3Int.up, Vector3Int.down };

        [CliCommand("foundry_rule_tile_terrain_baseline", "Read source tile fingerprints, colliders, routes, checkpoints, background sprites and camera into memory before terrain presentation changes. Does not edit or save anything.")]
        public static object Baseline()
        {
            var stage = Stage();
            var maps = Maps(stage);
            var scan = Scan(maps.normal, maps.magnetic, null, null);
            baselineScene = stage.gameObject.scene.path;
            baselineNormal = scan.normalHash;
            baselineMagnetic = scan.magneticHash;
            baselineProtected = ProtectedHash(stage, maps.normal, maps.magnetic);
            return new { captured = true, scene = baselineScene, scan.normalCount, scan.magneticCount,
                scan.unionCount, baselineNormal, baselineMagnetic, baselineProtected, sceneDirty = stage.gameObject.scene.isDirty };
        }

        [CliCommand("foundry_rule_tile_terrain_checks", "Read every source/visual cell in fixed 64-cell chunks and verify exact union coverage, existing RuleTile references, half-metre alignment, cross-material rule joins, no new visual colliders and any captured preservation baseline. Never edits or saves the scene.")]
        public static object CheckScene()
        {
            var stage = Stage();
            var maps = Maps(stage);
            var visual = stage.GetComponentsInChildren<Tilemap>(true).SingleOrDefault(m => m.name == VisualName);
            var rule = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(RulePath);
            var owner = visual ? visual.GetComponent<FoundryRuleTileTerrain>() : null;
            var wallPanel = owner ? owner.WallPanel : null;
            var failures = new List<string>();
            if (!visual) failures.Add("Terrain visual Tilemap is missing.");
            if (!rule || !rule.m_InstanceTile) failures.Add("Existing half-metre RuleTile or its override instance is missing.");
            var scan = Scan(maps.normal, maps.magnetic, visual, rule, wallPanel);
            if (wallPanel)
            {
                var connected = rule ? rule.m_InstanceTile as CompactRoadConnectedRuleTile : null;
                var panelRule = ResolvedRule(wallPanel) as CompactRoadConnectedRuleTile;
                if (!connected || !panelRule || !AssetDatabase.Contains(wallPanel) ||
                    !connected.RuleMatch(1, wallPanel) || !panelRule.RuleMatch(1, rule))
                    failures.Add("Registered wall panel is not a persistent, mutually connected terrain RuleTile.");
                if (panelRule)
                {
                    if (panelRule.m_DefaultColliderType != Tile.ColliderType.Grid ||
                        panelRule.m_TilingRules.Any(r => r.m_ColliderType != Tile.ColliderType.Grid))
                        failures.Add("Normal-source wall panels must keep full Grid collision in every rule.");
                    var panelSprites = panelRule.m_TilingRules.SelectMany(r => r.m_Sprites)
                        .Append(panelRule.m_DefaultSprite).Concat(panelRule.InteriorAtlasSprites).Distinct().ToArray();
                    if (panelSprites.Length == 0 || panelSprites.Any(s => !s ||
                        Mathf.Abs(s.bounds.size.x - .5f) > .0001f || Mathf.Abs(s.bounds.size.y - .5f) > .0001f))
                        failures.Add("Every configured wall-panel sprite must retain half-metre dimensions.");
                }
            }
            if (scan.missing != 0 || scan.extra != 0 || scan.wrongRule != 0)
                failures.Add($"Union mismatch: missing={scan.missing}, extra={scan.extra}, wrongRule={scan.wrongRule}.");
            if (visual)
            {
                if (visual.GetComponentsInChildren<Collider2D>(true).Length != 0 || visual.GetComponentsInChildren<Rigidbody2D>(true).Length != 0)
                    failures.Add("Visual terrain must not own collision components.");
                if (!visual.gameObject.activeInHierarchy || !visual.GetComponent<TilemapRenderer>() || !visual.GetComponent<TilemapRenderer>().enabled)
                    failures.Add("Terrain visual renderer is not active.");
                foreach (var source in new[] { maps.normal, maps.magnetic })
                {
                    if (!Near(source.CellToWorld(Vector3Int.zero), visual.CellToWorld(Vector3Int.zero)) ||
                        !Near(source.CellToWorld(new Vector3Int(123, -37, 0)), visual.CellToWorld(new Vector3Int(123, -37, 0))) ||
                        source.tileAnchor != visual.tileAnchor || source.orientation != visual.orientation || source.orientationMatrix != visual.orientationMatrix)
                        failures.Add(source.name + " coordinates do not match the visual Tilemap.");
                }
                if (Mathf.Abs(Vector3.Distance(visual.CellToWorld(Vector3Int.zero), visual.CellToWorld(Vector3Int.right)) - .5f) > .0001f ||
                    Mathf.Abs(Vector3.Distance(visual.CellToWorld(Vector3Int.zero), visual.CellToWorld(Vector3Int.up)) - .5f) > .0001f)
                    failures.Add("Visual cells are not half a metre.");
                if (rule && FoundryInteriorTileChecks.UsesConnectedCaps(rule.m_InstanceTile))
                    CheckContinuousPanelBinding(visual, rule.m_InstanceTile as CompactRoadConnectedRuleTile, failures);
            }
            foreach (var source in new[] { maps.normal, maps.magnetic })
                if (!source.GetComponent<TilemapCollider2D>() || !source.GetComponent<TilemapCollider2D>().enabled)
                    failures.Add(source.name + " is missing its enabled physical TilemapCollider2D.");

            int joinSamples = 0, panelJoinSamples = 0;
            if (visual && rule && rule.m_InstanceTile)
            {
                foreach (var position in scan.joinSamples)
                {
                    var expected = ExpectedSprites(rule.m_InstanceTile, position,
                        p => maps.normal.HasTile(p) || maps.magnetic.HasTile(p));
                    if (!expected.Contains(visual.GetSprite(position)))
                        failures.Add("Cross-material union rule is stale or disconnected at " + position + ".");
                    joinSamples++;
                }
                var panelRule = ResolvedRule(wallPanel);
                foreach (var position in scan.panelJoinSamples)
                {
                    var expected = panelRule ? ExpectedSprites(panelRule, position,
                        p => maps.normal.HasTile(p) || maps.magnetic.HasTile(p)) : Array.Empty<Sprite>();
                    if (!expected.Contains(visual.GetSprite(position)))
                        failures.Add("Wall-panel union rule is stale or disconnected at " + position + ".");
                    panelJoinSamples++;
                }
            }
            if (scan.magneticCount > 0 && joinSamples == 0)
                failures.Add("No adjoining normal/magnetic terrain was checked.");
            var routes = stage.GetComponentsInChildren<FoundryCampaignRoute>(true);
            int sections = routes.Sum(r => r.sections?.Length ?? 0);
            int safeLandings = routes.Sum(r => r.sections?.Sum(s => s.safeLandings?.Length ?? 0) ?? 0);
            int checkpoints = stage.GetComponentsInChildren<FoundryStageMarker>(true).Count(m => !m.exit && m.gameObject.activeInHierarchy);
            string protectedHash = ProtectedHash(stage, maps.normal, maps.magnetic);
            bool hasBaseline = baselineScene == stage.gameObject.scene.path && baselineNormal != null;
            bool preserved = !hasBaseline || (baselineNormal == scan.normalHash && baselineMagnetic == scan.magneticHash && baselineProtected == protectedHash);
            if (!preserved) failures.Add("Source tile, collision, route, background or camera state changed since the in-memory baseline.");
            return new { passed = failures.Count == 0, scene = stage.gameObject.scene.path, scan.normalCount,
                scan.magneticCount, scan.unionCount, scan.visualCount, scan.missing, scan.extra, scan.wrongRule,
                wallPanelCells = scan.wallPanelCount, wallPanel = wallPanel ? AssetDatabase.GetAssetPath(wallPanel) : null,
                normalHash = scan.normalHash, magneticHash = scan.magneticHash, protectedHash,
                crossMaterialJoinSamples = joinSamples, wallPanelJoinSamples = panelJoinSamples,
                routeSections = sections, safeLandings, checkpoints,
                baselineAvailable = hasBaseline, preservationMatchesBaseline = hasBaseline ? (bool?)preserved : null,
                failures = failures.ToArray(), sceneDirty = stage.gameObject.scene.isDirty };
        }

        [CliCommand("foundry_rule_tile_fixture_checks", "Exercise actual existing RuleTile convex/concave corners, one-cell walls, connected material boundaries, add/remove refresh, half-metre sprite scale and PNG alpha only in an isolated preview scene. No asset creation or user-scene mutation.")]
        public static object CheckFixtures()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play for the isolated rule fixtures.");
            var original = SceneManager.GetActiveScene();
            bool dirty = original.isDirty;
            int roots = original.rootCount;
            var tile = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(RulePath);
            if (!tile || !tile.m_InstanceTile) throw new InvalidOperationException("Existing half-metre RuleTile is missing.");
            var sceneOwner = original.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<FoundryRuleTileTerrain>(true)).SingleOrDefault();
            var wallPanel = sceneOwner ? sceneOwner.WallPanel : null;
            var preview = EditorSceneManager.NewPreviewScene();
            var results = new List<object>();
            var failures = new List<string>();
            var decoded = new Dictionary<Texture2D, Texture2D>();
            void Check(string name, bool passed)
            { results.Add(new { name, passed }); if (!passed) failures.Add(name); }
            try
            {
                var root = Node(preview, "Rule fixture grid");
                root.AddComponent<Grid>().cellSize = new Vector3(.5f, .5f, 1f);
                var map = Node(preview, "Rule fixture", root.transform).AddComponent<Tilemap>();
                var center = Vector3Int.zero;
                for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++)
                    map.SetTile(new Vector3Int(x, y, 0), tile);
                map.RefreshAllTiles();
                var filled = map.GetSprite(center);
                var convex = map.GetSprite(new Vector3Int(-1, 1, 0));
                Check("Filled interior selects a real authored fill variant", ExpectedSprites(tile.m_InstanceTile, center, map.HasTile).Contains(filled));
                Check("Convex top-left corner selects its authored edge sprite", convex && convex != filled &&
                    ExpectedSprites(tile.m_InstanceTile, new Vector3Int(-1, 1, 0), map.HasTile).Contains(convex));
                map.SetTile(new Vector3Int(1, 1, 0), null);
                var concave = map.GetSprite(center);
                Check("Removing a diagonal refreshes the adjacent concave corner", concave && concave != filled &&
                    ExpectedSprites(tile.m_InstanceTile, center, map.HasTile).Contains(concave));
                map.SetTile(new Vector3Int(1, 1, 0), tile);
                Check("Adding the diagonal restores the continuous filled interior", map.GetSprite(center) == filled);
                map.ClearAllTiles();
                for (int y = -2; y <= 2; y++) map.SetTile(new Vector3Int(0, y, 0), tile);
                var vertical = map.GetSprite(center);
                Check("One-cell vertical wall keeps both exposed side edges", vertical && vertical != filled &&
                    ExpectedSprites(tile.m_InstanceTile, center, map.HasTile).Contains(vertical));
                map.ClearAllTiles();
                for (int x = -2; x <= 2; x++) map.SetTile(new Vector3Int(x, 0, 0), tile);
                var horizontal = map.GetSprite(center);
                Check("One-cell horizontal platform differs from the vertical wall", horizontal && horizontal != vertical &&
                    ExpectedSprites(tile.m_InstanceTile, center, map.HasTile).Contains(horizontal));
                map.SetTile(Vector3Int.right, null);
                var end = map.GetSprite(center);
                Check("Removing the adjoining terrain changes the platform end", end && end != horizontal);
                map.SetTile(Vector3Int.right, tile);
                Check("Replacing the adjoining terrain restores its connected edge", map.GetSprite(center) == horizontal);

                var connected = tile.m_InstanceTile as CompactRoadConnectedRuleTile;
                var normalTheme = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(
                    "Assets/MagneticSpearPrototype/Data/Tiles/CompactRoad/Themes/IndustrialNeon_CompactRoad_RuleOverrideTile.asset");
                Check("Existing normal/theme overrides share the terrain connection group", connected && normalTheme && connected.RuleMatch(1, normalTheme));
                map.SetTile(Vector3Int.right, normalTheme);
                Check("Adjacent existing override brushes do not expose a material boundary", map.GetSprite(center) == horizontal);

                // Exercise the production chunk operation using separately authored source maps.
                var normal = Node(preview, "Normal source", root.transform).AddComponent<Tilemap>();
                var magnetic = Node(preview, "Magnetic source", root.transform).AddComponent<Tilemap>();
                var fixtureBounds = new BoundsInt(-2, -1, 0, 5, 3, 1);
                var desired = new TileBase[15];
                for (int x = -2; x <= 0; x++) normal.SetTile(new Vector3Int(x, 0, 0), normalTheme);
                for (int x = 0; x <= 2; x++) magnetic.SetTile(new Vector3Int(x, 0, 0), normalTheme);
                map.ClearAllTiles();
                int Sync(out int occupied)
                {
                    int changes = FoundryRuleTileTerrainPass.FillUnion(normal.GetTilesBlock(fixtureBounds),
                        magnetic.GetTilesBlock(fixtureBounds), map.GetTilesBlock(fixtureBounds), tile, desired, out occupied);
                    if (changes > 0) map.SetTilesBlock(fixtureBounds, desired);
                    return changes;
                }
                int firstChanges = Sync(out int firstOccupied);
                Check("Production union joins separate normal and magnetic source maps", firstChanges == 5 && firstOccupied == 5 && map.GetSprite(center) == horizontal);
                Check("Repeated union refresh is idempotent", Sync(out int repeatedOccupied) == 0 && repeatedOccupied == 5);
                normal.SetTile(center, null);
                Check("Removing an overlapping source preserves the other source's terrain", Sync(out int overlapOccupied) == 0 && overlapOccupied == 5 && map.GetSprite(center) == horizontal);
                magnetic.SetTile(center, null);
                Check("Removing the last source clears the visual cell and exposes its neighbor edge", Sync(out int removedOccupied) == 1 && removedOccupied == 4 &&
                    !map.HasTile(center) && map.GetSprite(Vector3Int.left) != horizontal);
                magnetic.SetTile(center, normalTheme);
                Check("Adding source terrain reconnects the actual rendered RuleTile", Sync(out int addedOccupied) == 1 && addedOccupied == 5 && map.GetSprite(center) == horizontal);
                var foreign = map.GetTilesBlock(fixtureBounds);
                foreign[0] = normalTheme;
                bool foreignRejected = false;
                try { FoundryRuleTileTerrainPass.FillUnion(normal.GetTilesBlock(fixtureBounds), magnetic.GetTilesBlock(fixtureBounds), foreign, tile, desired, out _); }
                catch (InvalidOperationException) { foreignRejected = true; }
                Check("An unrelated user tile in the visual map is rejected", foreignRejected && map.GetSprite(center) == horizontal);
                Check("Source tile references survive union refresh", normal.GetTile(Vector3Int.left) == normalTheme && magnetic.GetTile(center) == normalTheme);

                if (wallPanel)
                {
                    normal.ClearAllTiles(); magnetic.ClearAllTiles(); map.ClearAllTiles();
                    normal.SetTile(Vector3Int.left, normalTheme);
                    normal.SetTile(center, wallPanel);
                    magnetic.SetTile(Vector3Int.right, normalTheme);
                    int SyncPanel(out int occupied)
                    {
                        int changes = FoundryRuleTileTerrainPass.FillUnion(normal.GetTilesBlock(fixtureBounds),
                            magnetic.GetTilesBlock(fixtureBounds), map.GetTilesBlock(fixtureBounds), tile, wallPanel, desired, out occupied);
                        if (changes > 0) map.SetTilesBlock(fixtureBounds, desired);
                        return changes;
                    }
                    Check("Only an explicitly painted normal wall keeps the registered panel tile",
                        SyncPanel(out int panelOccupied) == 3 && panelOccupied == 3 && map.GetTile(center) == wallPanel &&
                        map.GetTile(Vector3Int.left) == tile && map.GetTile(Vector3Int.right) == tile);
                    Check("Per-cell selection preserves normal floors, magnetic terrain and conservative overlap",
                        sceneOwner.RuleFor(normalTheme, null) == tile && sceneOwner.RuleFor(null, normalTheme) == tile &&
                        sceneOwner.RuleFor(wallPanel, normalTheme) == wallPanel && sceneOwner.RuleFor(null, null) == null);
                    var panelRule = ResolvedRule(wallPanel);
                    Check("Wall-panel and original terrain rules connect in both directions",
                        connected && panelRule && connected.RuleMatch(1, wallPanel) && panelRule.RuleMatch(1, tile));
                    Check("Mixed wall-panel boundary resolves both actual sprites from the shared occupied union",
                        panelRule && ExpectedSprites(panelRule, center, map.HasTile).Contains(map.GetSprite(center)) &&
                        ExpectedSprites(tile.m_InstanceTile, Vector3Int.right, map.HasTile).Contains(map.GetSprite(Vector3Int.right)));
                    Check("Mixed-material refresh is idempotent", SyncPanel(out int panelRepeat) == 0 && panelRepeat == 3);
                    normal.SetTile(center, null); magnetic.SetTile(center, normalTheme);
                    Check("Replacing the panel by magnetic terrain restores the original dark rule",
                        SyncPanel(out int replacedOccupied) == 1 && replacedOccupied == 3 && map.GetTile(center) == tile);
                    magnetic.SetTile(center, null); normal.SetTile(center, wallPanel);
                    Check("Repainting a normal wall restores the panel without changing union occupancy",
                        SyncPanel(out int restoredOccupied) == 1 && restoredOccupied == 3 && map.GetTile(center) == wallPanel);
                    foreign = map.GetTilesBlock(fixtureBounds); foreign[0] = normalTheme; foreignRejected = false;
                    try { FoundryRuleTileTerrainPass.FillUnion(normal.GetTilesBlock(fixtureBounds), magnetic.GetTilesBlock(fixtureBounds), foreign, tile, wallPanel, desired, out _); }
                    catch (InvalidOperationException) { foreignRejected = true; }
                    Check("Mixed-material refresh still refuses unrelated user tiles", foreignRejected && map.GetTile(center) == wallPanel);
                }

                var interiorSprites = connected && connected.HasInteriorAtlas ? connected.InteriorAtlasSprites.ToArray() : Array.Empty<Sprite>();
                var sprites = tile.m_InstanceTile.m_TilingRules.SelectMany(r => r.m_Sprites).Append(tile.m_InstanceTile.m_DefaultSprite)
                    .Concat(interiorSprites).Distinct().ToArray();
                Check("All resolved edge and configured interior sprites remain half-metre assets in the bound RuleTile", sprites.All(s => s && AssetDatabase.GetAssetPath(s) == RulePath &&
                    Mathf.Abs(s.pixelsPerUnit - 32f) < .001f && Mathf.Abs(s.bounds.size.x - .5f) < .001f && Mathf.Abs(s.bounds.size.y - .5f) < .001f));
                bool nonempty = true, fillOpaque = true, capAlphaBinary = true;
                bool continuousCaps = FoundryInteriorTileChecks.UsesConnectedCaps(tile.m_InstanceTile);
                int capSprites = 0;
                var fillSprites = interiorSprites.Length > 0 ? interiorSprites : ExpectedSprites(tile.m_InstanceTile, center, p => true);
                foreach (var sprite in sprites)
                {
                    Texture2D png;
                    if (interiorSprites.Contains(sprite))
                    {
                        // Sprite rectangles address the imported 256px atlas,
                        // not the larger ImageGen source file on disk.
                        png = sprite.texture;
                        if (!png.isReadable) throw new InvalidOperationException("The configured interior atlas must be readable for imported-pixel verification.");
                    }
                    else if (!decoded.TryGetValue(sprite.texture, out png))
                    {
                        png = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                        decoded.Add(sprite.texture, png);
                        if (!png.LoadImage(File.ReadAllBytes(AssetDatabase.GetAssetPath(sprite.texture)))) throw new IOException("Could not decode the existing atlas PNG.");
                    }
                    var rect = sprite.rect;
                    var pixels = png.GetPixels(Mathf.RoundToInt(rect.x), Mathf.RoundToInt(rect.y), Mathf.RoundToInt(rect.width), Mathf.RoundToInt(rect.height));
                    bool isCap = AssetDatabase.GetAssetPath(sprite.texture) == FoundryInteriorTileChecks.ConnectedCapTexturePath;
                    if (isCap)
                    {
                        // Empty cap sprites are intentional for fully connected
                        // cells. The material supplies the opaque world-space
                        // panel; cap support itself is checked for all 256 masks
                        // by FoundryInteriorTileChecks.
                        capSprites++;
                        capAlphaBinary &= pixels.All(p => p.a == 0f || p.a == 1f);
                    }
                    else nonempty &= pixels.Any(p => p.a > .99f);
                    if (fillSprites.Contains(sprite)) fillOpaque &= pixels.All(p => p.a > .99f);
                }
                Check("Every sprite contains opaque artwork or is a recognized binary rim cap", nonempty && capAlphaBinary);
                Check("Transparent rim caps always have a configured opaque panel atlas beneath them",
                    !continuousCaps || (capSprites > 0 && interiorSprites.Length == 256 && fillOpaque));
                Check("Interior fill variants are opaque across the whole cell", fillOpaque);
                Check("Rule fixture adds no collision component", map.GetComponents<Collider2D>().Length == 0);
            }
            finally
            {
                foreach (var png in decoded.Values) Object.DestroyImmediate(png);
                EditorSceneManager.ClosePreviewScene(preview);
            }
            Check("User scene roots, active scene and dirty state are unchanged", SceneManager.GetActiveScene() == original &&
                original.rootCount == roots && original.isDirty == dirty);
            return new { passed = failures.Count == 0, results = results.ToArray(), failures = failures.ToArray() };
        }

        private static FoundryStageController Stage()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play for authored terrain checks.");
            var scene = SceneManager.GetActiveScene();
            var stage = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<FoundryStageController>(true)).SingleOrDefault();
            if (!stage) throw new InvalidOperationException("Open the authored Foundry scene.");
            return stage;
        }

        private static void CheckContinuousPanelBinding(Tilemap visual, CompactRoadConnectedRuleTile rule, List<string> failures)
        {
            var renderer = visual.GetComponent<TilemapRenderer>();
            var material = renderer ? renderer.sharedMaterial : null;
            if (!material || !material.shader || material.shader.name != "MagneticSpear/Foundry Sprite Tone" ||
                !material.HasProperty("_FoundryContinuousPanels") || material.GetFloat("_FoundryContinuousPanels") < .5f ||
                !material.HasProperty("_FoundryPanelTex"))
            {
                failures.Add("Transparent terrain caps require the enabled continuous-panel terrain material.");
                return;
            }
            var panel = material.GetTexture("_FoundryPanelTex") as Texture2D;
            bool correctPanel = rule && rule.HasInteriorAtlas && rule.InteriorAtlasColumns == 16 &&
                rule.InteriorAtlasSprites.Count == 256 && panel && panel.width == 256 && panel.height == 256 &&
                panel.isReadable && rule.InteriorAtlasSprites.All(s => s && s.texture == panel);
            if (!correctPanel || !panel.GetPixels32().All(p => p.a == 255))
                failures.Add("The cap material must bind the same complete opaque 256x256 panel atlas as the RuleTile interior.");

            // The shader's phase is deliberately world-anchored: one logical
            // pixel is 1/16 metre, matching two texture pixels at 32 PPU. These
            // checks protect its fixed origin/orientation from silent map edits.
            if (!Near(visual.CellToWorld(Vector3Int.zero), Vector3.zero) ||
                !Near(visual.CellToWorld(Vector3Int.right), new Vector3(.5f, 0f, 0f)) ||
                !Near(visual.CellToWorld(Vector3Int.up), new Vector3(0f, .5f, 0f)) ||
                visual.tileAnchor != new Vector3(.5f, .5f, 0f) ||
                visual.orientation != Tilemap.Orientation.XY || visual.orientationMatrix != Matrix4x4.identity)
                failures.Add("Continuous panel sampling expects an axis-aligned half-metre grid at world origin with centered tile anchors.");
        }

        private static (Tilemap normal, Tilemap magnetic) Maps(FoundryStageController stage)
        {
            var maps = stage.GetComponentsInChildren<Tilemap>(true);
            return (maps.Single(m => m.name == "01_Steel_NoStick"), maps.Single(m => m.name == "02_Cyan_Stickable"));
        }

        private sealed class ScanResult
        {
            public int normalCount, magneticCount, unionCount, visualCount, missing, extra, wrongRule, wallPanelCount;
            public string normalHash, magneticHash;
            public readonly List<Vector3Int> joinSamples = new List<Vector3Int>();
            public readonly List<Vector3Int> panelJoinSamples = new List<Vector3Int>();
        }

        private static ScanResult Scan(Tilemap normal, Tilemap magnetic, Tilemap visual, TileBase rule, TileBase wallPanel = null)
        {
            var bounds = normal.cellBounds;
            bounds.SetMinMax(Vector3Int.Min(bounds.min, magnetic.cellBounds.min), Vector3Int.Max(bounds.max, magnetic.cellBounds.max));
            if (visual) bounds.SetMinMax(Vector3Int.Min(bounds.min, visual.cellBounds.min), Vector3Int.Max(bounds.max, visual.cellBounds.max));
            var result = new ScanResult();
            ulong normalHash = 14695981039346656037UL, magneticHash = normalHash;
            var identities = new Dictionary<TileBase, ulong>();
            var a = new TileBase[Chunk * Chunk];
            var b = new TileBase[Chunk * Chunk];
            var v = visual ? new TileBase[Chunk * Chunk] : null;
            int xStart = Mathf.FloorToInt(bounds.xMin / (float)Chunk) * Chunk;
            int yStart = Mathf.FloorToInt(bounds.yMin / (float)Chunk) * Chunk;
            for (int z = bounds.zMin; z < bounds.zMax; z++)
            for (int y = yStart; y < bounds.yMax; y += Chunk)
            for (int x = xStart; x < bounds.xMax; x += Chunk)
            {
                var block = new BoundsInt(x, y, z, Chunk, Chunk, 1);
                normal.GetTilesBlockNonAlloc(block, a);
                magnetic.GetTilesBlockNonAlloc(block, b);
                if (visual) visual.GetTilesBlockNonAlloc(block, v);
                for (int i = 0; i < a.Length; i++)
                {
                    bool hasA = a[i], hasB = b[i], occupied = hasA || hasB;
                    bool hasVisual = v != null && v[i];
                    if (!occupied && !hasVisual) continue;
                    var position = new Vector3Int(x + i % Chunk, y + i / Chunk, z);
                    if (hasA) { result.normalCount++; HashCell(ref normalHash, position, a[i], identities); }
                    if (hasB) { result.magneticCount++; HashCell(ref magneticHash, position, b[i], identities); }
                    if (occupied) result.unionCount++;
                    if (hasVisual) result.visualCount++;
                    if (visual && occupied && !hasVisual) result.missing++;
                    if (hasVisual && !occupied) result.extra++;
                    bool isPanel = hasA && wallPanel && a[i] == wallPanel;
                    if (isPanel) result.wallPanelCount++;
                    if (hasVisual && v[i] != (isPanel ? wallPanel : rule)) result.wrongRule++;
                    if (hasB && !hasA && result.joinSamples.Count < 64 && Cardinal.Any(d => normal.HasTile(position + d)))
                        result.joinSamples.Add(position);
                    if (isPanel && result.panelJoinSamples.Count < 64 && Cardinal.Any(d =>
                        (normal.HasTile(position + d) || magnetic.HasTile(position + d)) && normal.GetTile(position + d) != wallPanel))
                        result.panelJoinSamples.Add(position);
                }
            }
            result.normalHash = normalHash.ToString("x16");
            result.magneticHash = magneticHash.ToString("x16");
            return result;
        }

        private static void HashCell(ref ulong hash, Vector3Int p, TileBase tile, Dictionary<TileBase, ulong> identities)
        {
            if (!identities.TryGetValue(tile, out ulong identity))
            {
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(tile, out string guid, out long localId);
                identity = 14695981039346656037UL;
                foreach (char c in guid + ":" + localId) Mix(ref identity, c);
                identities.Add(tile, identity);
            }
            Mix(ref hash, unchecked((uint)p.x)); Mix(ref hash, unchecked((uint)p.y));
            Mix(ref hash, unchecked((uint)p.z)); Mix(ref hash, identity);
        }

        private static void Mix(ref ulong hash, ulong value)
        { unchecked { hash = (hash ^ value) * 1099511628211UL; } }

        private static RuleTile ResolvedRule(TileBase tile) =>
            tile is RuleOverrideTile overlay ? overlay.m_InstanceTile : tile as RuleTile;

        private static Sprite[] ExpectedSprites(RuleTile rule, Vector3Int position, Func<Vector3Int, bool> occupied)
        {
            if (rule is CompactRoadConnectedRuleTile connected && connected.HasInteriorAtlas)
            {
                bool interior = true;
                for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                    if ((x != 0 || y != 0) && !occupied(position + new Vector3Int(x, y, 0))) interior = false;
                if (interior) return new[] { connected.InteriorSpriteAt(position) };
            }
            foreach (var candidate in rule.m_TilingRules)
            {
                if (candidate.m_RuleTransform != RuleTile.TilingRuleOutput.Transform.Fixed)
                    throw new InvalidOperationException("This check expects the authored fixed-orientation terrain rules.");
                bool match = true;
                for (int i = 0; i < candidate.m_Neighbors.Count; i++)
                {
                    int condition = candidate.m_Neighbors[i];
                    bool neighbor = occupied(position + candidate.m_NeighborPositions[i]);
                    if ((condition == 1 && !neighbor) || (condition == 2 && neighbor)) { match = false; break; }
                }
                if (match) return candidate.m_Sprites;
            }
            return new[] { rule.m_DefaultSprite };
        }

        private static string ProtectedHash(FoundryStageController stage, Tilemap normal, Tilemap magnetic)
        {
            var text = new StringBuilder();
            void Add(Object value) { if (value) text.Append(value.GetType().FullName).Append(':').Append(EditorJsonUtility.ToJson(value)).Append('\n'); }
            Add(stage); Add(stage.playerStart); Add(stage.stageCamera);
            if (stage.stageCamera) Add(stage.stageCamera.transform);
            foreach (var map in new[] { normal, magnetic })
            {
                Add(map.transform);
                Add(map.layoutGrid);
                text.Append(map.name).Append(':').Append(map.cellBounds).Append(':').Append(map.tileAnchor)
                    .Append(':').Append(map.orientation).Append(':').Append(map.orientationMatrix).Append(':').Append(map.color)
                    .Append(':').Append(map.gameObject.layer).Append(':').Append(map.gameObject.tag).Append('\n');
                foreach (var component in map.GetComponents<Component>())
                    if (component is Collider2D || component is Rigidbody2D || component is MonoBehaviour) Add(component);
            }
            foreach (var component in stage.GetComponentsInChildren<MonoBehaviour>(true))
                if (component is FoundryCampaignRoute || component is FoundryStageMarker || component.GetType().Name.StartsWith("FoundryBackdrop", StringComparison.Ordinal)) Add(component);
            foreach (var sprite in stage.GetComponentsInChildren<SpriteRenderer>(true))
            { Add(sprite); Add(sprite.transform); }
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()))).Replace("-", "").ToLowerInvariant();
        }

        private static GameObject Node(Scene scene, string name, Transform parent = null)
        {
            var node = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            SceneManager.MoveGameObjectToScene(node, scene);
            if (parent) node.transform.SetParent(parent, false);
            return node;
        }

        private static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < .0000001f;
    }
}
