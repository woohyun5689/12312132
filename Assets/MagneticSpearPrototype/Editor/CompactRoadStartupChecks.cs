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
    /// <summary>Independent slow RuleTile comparisons, confined to disposable tiles and a preview scene.</summary>
    public static class CompactRoadStartupChecks
    {
        private const string MasterPath = "Assets/MagneticSpearPrototype/Data/Tiles/CompactRoad/KoreanCompactRoad_RuleTile.asset";
        private static readonly Vector3Int[] Neighbors =
        {
            new Vector3Int(-1, -1, 0), new Vector3Int(0, -1, 0), new Vector3Int(1, -1, 0),
            new Vector3Int(-1, 0, 0), new Vector3Int(1, 0, 0),
            new Vector3Int(-1, 1, 0), new Vector3Int(0, 1, 0), new Vector3Int(1, 1, 0)
        };

        [CliCommand("compact_road_startup_checks", "Compare optimized connected-tile outputs with the original RuleTile matcher for every neighborhood, mixed connection groups, signed coordinates, custom outputs/transforms, rule edits and fallback paths. Uses disposable preview objects only.")]
        public static object Check()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play before isolated startup tile checks.");

            var originalScene = SceneManager.GetActiveScene();
            int originalRoots = originalScene.rootCount;
            bool originalDirty = originalScene.isDirty;
            var paths = new[] { MasterPath, FoundryWallPanelAssets.SourceRulePath, FoundryWallPanelAssets.RulePath };
            var sources = paths.Select(AssetDatabase.LoadAssetAtPath<TileBase>).ToArray();
            if (sources.Any(tile => !tile)) throw new InvalidOperationException("A production terrain tile is missing.");
            var protectedObjects = sources.Cast<Object>().Concat(sources.OfType<RuleOverrideTile>()
                .SelectMany(tile => new Object[] { tile.m_Tile, tile.m_InstanceTile })).Where(value => value).Distinct().ToArray();
            var sourceJson = protectedObjects.Select(value => EditorJsonUtility.ToJson(value)).ToArray();
            var sourceDirty = protectedObjects.Select(EditorUtility.GetDirtyCount).ToArray();
            var owned = new List<Object>();
            var results = new List<object>();
            var preview = EditorSceneManager.NewPreviewScene();
            int cases = 0;
            CompactRoadStartupProbeTile probe = null;
            try
            {
                var grid = Node(preview, "Startup tile comparison");
                grid.AddComponent<Grid>();
                var map = Node(preview, "Isolated tilemap", grid.transform).AddComponent<Tilemap>();
                probe = Own(ScriptableObject.CreateInstance<CompactRoadStartupProbeTile>(), owned);
                probe.Reference = Own(ScriptableObject.CreateInstance<CompactRoadStartupReferenceTile>(), owned);
                var outsider = Own(ScriptableObject.CreateInstance<Tile>(), owned);
                var sameGroup = Own(ScriptableObject.CreateInstance<CompactRoadConnectedRuleTile>(), owned);
                var otherGroup = Own(ScriptableObject.CreateInstance<CompactRoadConnectedRuleTile>(), owned);
                otherGroup.ConnectionGroup = "UnrelatedStartupFixture";
                var sameOverride = Own(ScriptableObject.CreateInstance<RuleOverrideTile>(), owned);
                sameOverride.m_Tile = sameGroup; sameOverride.m_InstanceTile = sameGroup;
                var otherOverride = Own(ScriptableObject.CreateInstance<RuleOverrideTile>(), owned);
                otherOverride.m_Tile = otherGroup; otherOverride.m_InstanceTile = otherGroup;
                var unrelated = new TileBase[] { null, outsider, otherGroup, otherOverride };
                var positions = new[] { Vector3Int.zero, new Vector3Int(-17, -33, 0), new Vector3Int(63, -64, 0) };

                void Select(TileBase tile, string label)
                {
                    map.ClearAllTiles();
                    probe.ActualTile = tile;
                    probe.Target = tile is RuleOverrideTile overlay
                        ? (CompactRoadConnectedRuleTile)overlay.m_InstanceTile
                        : (CompactRoadConnectedRuleTile)tile;
                    probe.Label = label;
                    sameGroup.ConnectionGroup = probe.Target.ConnectionGroup;
                }

                void Compare(Vector3Int centre, int mask)
                {
                    probe.CaseLabel = "mask=" + mask + ", position=" + centre;
                    map.SetTile(centre, probe);
                    var connected = new TileBase[] { sameGroup, sameOverride };
                    for (int index = 0; index < Neighbors.Length; index++)
                        map.SetTile(centre + Neighbors[index], (mask & (1 << index)) != 0
                            ? connected[index % connected.Length] : unrelated[index % unrelated.Length]);
                    int before = probe.Captures;
                    map.RefreshTile(centre);
                    map.GetSprite(centre);
                    if (probe.Captures <= before)
                        throw new InvalidOperationException("The tilemap did not invoke the comparison probe.");
                    cases++;
                }

                foreach (var source in sources)
                {
                    var clone = Clone(source, owned);
                    Select(clone, source.name);
                    int before = cases;
                    foreach (var centre in positions)
                    {
                        map.ClearAllTiles();
                        for (int mask = 0; mask < 256; mask++) Compare(centre, mask);
                    }
                    results.Add(new { label = source.name + ": all masks, mixed groups and signed coordinates", cases = cases - before });
                }

                var custom = (CompactRoadConnectedRuleTile)Clone(sources[0], owned);
                custom.ConfigureInteriorAtlas(Array.Empty<Sprite>(), 16);
                var sprites = custom.m_TilingRules.SelectMany(rule => rule.m_Sprites).Where(sprite => sprite).Distinct().Take(2).ToArray();
                if (sprites.Length != 2) throw new InvalidOperationException("The source must have two test sprites.");
                var outputObject = Node(preview, "Rule output sentinel");
                outputObject.SetActive(false);
                var defaultObject = Node(preview, "Default output sentinel");
                defaultObject.SetActive(false);
                custom.m_DefaultSprite = sprites[1];
                custom.m_DefaultGameObject = defaultObject;
                custom.m_DefaultColliderType = Tile.ColliderType.Sprite;
                Select(custom, "Custom output and transform");
                int customBefore = cases;
                foreach (RuleTile.TilingRuleOutput.OutputSprite output in Enum.GetValues(typeof(RuleTile.TilingRuleOutput.OutputSprite)))
                foreach (RuleTile.TilingRuleOutput.Transform orientation in Enum.GetValues(typeof(RuleTile.TilingRuleOutput.Transform)))
                {
                    custom.m_TilingRules = new List<RuleTile.TilingRule>
                    {
                        new RuleTile.TilingRule
                        {
                            m_Neighbors = new List<int> { 1, 2, 37 },
                            m_NeighborPositions = new List<Vector3Int> { Vector3Int.left, Vector3Int.up, Vector3Int.right },
                            m_RuleTransform = orientation,
                            m_Output = output,
                            m_RandomTransform = orientation,
                            m_PerlinScale = .23f,
                            m_Sprites = sprites,
                            m_GameObject = outputObject,
                            m_ColliderType = (Tile.ColliderType)((int)orientation % 3),
                            m_MinAnimationSpeed = .7f,
                            m_MaxAnimationSpeed = 1.3f
                        }
                    };
                    custom.UpdateNeighborPositions();
                    probe.Label = "Custom " + output + "/" + orientation;
                    map.ClearAllTiles();
                    for (int mask = 0; mask < 256; mask++) Compare(positions[1], mask);
                }
                results.Add(new { label = "Single, Random and Animation outputs with every rule/random transform and distinct collider/GameObject defaults", cases = cases - customBefore });

                probe.Label = "Live rule edits and extended-neighbor fallback";
                custom.m_TilingRules = new List<RuleTile.TilingRule>
                {
                    new RuleTile.TilingRule
                    {
                        m_Neighbors = new List<int> { 1 },
                        m_NeighborPositions = new List<Vector3Int> { Vector3Int.right },
                        m_Sprites = new[] { sprites[0] },
                        m_GameObject = outputObject,
                        m_ColliderType = Tile.ColliderType.Grid
                    }
                };
                var edited = custom.m_TilingRules[0];
                var cell = positions[2];
                int editsBefore = cases;
                map.ClearAllTiles();
                Compare(cell, 0);
                // Intentionally avoid UpdateNeighborPositions between these writes:
                // GetTileData must read public rule data as it exists now.
                edited.m_Neighbors[0] = 2;
                Compare(cell, 0);
                edited.m_Sprites[0] = sprites[1];
                edited.m_ColliderType = Tile.ColliderType.None;
                edited.m_GameObject = defaultObject;
                Compare(cell, 0);
                edited.m_Neighbors[0] = 1;
                foreach (var offset in new[] { new Vector3Int(2, 0, 0), new Vector3Int(-2, 1, 0), new Vector3Int(0, 0, 1), Vector3Int.zero })
                {
                    edited.m_NeighborPositions[0] = offset;
                    map.SetTile(cell + offset, sameGroup);
                    Compare(cell, 0);
                    map.SetTile(cell + offset, null);
                    Compare(cell, 0);
                }
                edited.m_NeighborPositions[0] = Vector3Int.left;
                edited.m_Neighbors.Add(2); // Base uses the shorter of the two lists.
                Compare(cell, 255);
                edited.m_Neighbors[0] = 99; // Unknown conditions are "any" in this sealed connected tile.
                Compare(cell, 0);
                edited.m_NeighborPositions.Add(Vector3Int.left);
                edited.m_Neighbors[0] = 1; // Conflicting duplicate conditions must fail.
                Compare(cell, 255);
                var savedNeighbors = edited.m_Neighbors;
                edited.m_Neighbors = null;
                probe.ExpectException = true;
                Compare(cell, 0);
                edited.m_Neighbors = savedNeighbors;
                probe.ExpectException = false;
                Compare(cell, 255);
                results.Add(new { label = "Live conditions/output edits, extended and z/centre neighbors, short lists, unknown/duplicate conditions and recovery after an exception", cases = cases - editsBefore });

                // Reapplying a real RuleOverrideTile must keep its current atlas and
                // expose the refreshed instance rules to the matcher immediately.
                var overrideClone = (RuleOverrideTile)Clone(sources.OfType<RuleOverrideTile>().First(), owned);
                Select(overrideClone, "Reapplied RuleOverrideTile");
                Compare(positions[1], 255);
                var existing = new HashSet<int>(Resources.FindObjectsOfTypeAll<CompactRoadConnectedRuleTile>().Select(tile => tile.GetInstanceID()));
                overrideClone.Override();
                foreach (var transient in Resources.FindObjectsOfTypeAll<CompactRoadConnectedRuleTile>())
                    if (!existing.Contains(transient.GetInstanceID()) && !EditorUtility.IsPersistent(transient)) owned.Add(transient);
                Compare(positions[1], 255);
                Compare(positions[1], 85);
                results.Add(new { label = "RuleOverrideTile reapplies and preserves its configured interior atlas", cases = 3 });
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
                foreach (var value in owned.Distinct().Reverse()) if (value) Object.DestroyImmediate(value);
            }

            bool sourcesUnchanged = protectedObjects.Select(value => EditorJsonUtility.ToJson(value)).SequenceEqual(sourceJson) &&
                protectedObjects.Select(EditorUtility.GetDirtyCount).SequenceEqual(sourceDirty);
            bool sceneUnchanged = SceneManager.GetActiveScene() == originalScene && originalScene.rootCount == originalRoots &&
                originalScene.isDirty == originalDirty;
            // Managed data remains readable after destroying the probe's native object.
            var failures = probe.Failures.ToArray();
            return new { passed = failures.Length == 0 && sourcesUnchanged && sceneUnchanged, cases, captures = probe.Captures,
                sourcesUnchanged, sceneUnchanged, checks = results.ToArray(), failures };
        }

        private static T Own<T>(T value, List<Object> owned) where T : Object
        {
            value.hideFlags = HideFlags.HideAndDontSave;
            owned.Add(value);
            return value;
        }

        private static TileBase Clone(TileBase source, List<Object> owned)
        {
            var copy = Own(Object.Instantiate(source), owned);
            if (copy is RuleOverrideTile overlay)
                overlay.m_InstanceTile = Own(Object.Instantiate(((RuleOverrideTile)source).m_InstanceTile), owned);
            return copy;
        }

        private static GameObject Node(Scene scene, string name, Transform parent = null)
        {
            var value = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            SceneManager.MoveGameObjectToScene(value, scene);
            if (parent) value.transform.SetParent(parent, false);
            return value;
        }
    }

    // This inherits the original package matcher and deliberately does not inherit
    // CompactRoadConnectedRuleTile. Both paths see exactly the same real ITilemap.
    internal sealed class CompactRoadStartupReferenceTile : RuleTile
    {
        [NonSerialized] public CompactRoadConnectedRuleTile Target;

        public override bool RuleMatch(int neighbor, TileBase other) => Target.RuleMatch(neighbor, other);

        public override void GetTileData(Vector3Int position, ITilemap tilemap, ref TileData tileData)
        {
            m_DefaultSprite = Target.m_DefaultSprite;
            m_DefaultGameObject = Target.m_DefaultGameObject;
            m_DefaultColliderType = Target.m_DefaultColliderType;
            m_TilingRules = Target.m_TilingRules;
            base.GetTileData(position, tilemap, ref tileData);
            if (!Target.HasInteriorAtlas) return;
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
                if ((x != 0 || y != 0) && !RuleMatch(TilingRuleOutput.Neighbor.This,
                    tilemap.GetTile(position + new Vector3Int(x, y, 0)))) return;
            var sprite = Target.InteriorSpriteAt(position);
            if (!sprite) return;
            tileData.sprite = sprite;
            tileData.transform = Matrix4x4.identity;
        }
    }

    internal sealed class CompactRoadStartupProbeTile : TileBase
    {
        [NonSerialized] public TileBase ActualTile;
        [NonSerialized] public CompactRoadConnectedRuleTile Target;
        [NonSerialized] public CompactRoadStartupReferenceTile Reference;
        [NonSerialized] public string Label;
        [NonSerialized] public string CaseLabel;
        [NonSerialized] public bool ExpectException;
        [NonSerialized] public int Captures;
        [NonSerialized] public List<string> Failures = new List<string>();

        public override void GetTileData(Vector3Int position, ITilemap tilemap, ref TileData tileData)
        {
            if (!ActualTile || !Target || !Reference) return;
            Captures++;
            Reference.Target = Target;
            var actual = InitialData();
            var expected = InitialData();
            Exception actualError = null, expectedError = null;
            try { ActualTile.GetTileData(position, tilemap, ref actual); }
            catch (Exception error) { actualError = error; }
            try { Reference.GetTileData(position, tilemap, ref expected); }
            catch (Exception error) { expectedError = error; }
            bool passed = ExpectException
                ? actualError != null && actualError.GetType() == expectedError?.GetType()
                : actualError == null && expectedError == null && Same(actual, expected);
            if (!passed && Failures.Count < 24)
                Failures.Add(Label + " / " + CaseLabel + ": actual error=" + actualError?.GetType().Name +
                    ", reference error=" + expectedError?.GetType().Name + ", fieldsEqual=" + Same(actual, expected));

            // The probe only returns art. Compared GameObjects and colliders must
            // never be instantiated into the disposable map as a side effect.
            tileData.sprite = actual.sprite;
            tileData.transform = Matrix4x4.identity;
            tileData.color = Color.white;
            tileData.gameObject = null;
            tileData.colliderType = Tile.ColliderType.None;
            tileData.flags = TileFlags.None;
        }

        private static TileData InitialData() => new TileData
        {
            color = new Color(.21f, .43f, .67f, .89f),
            transform = Matrix4x4.Scale(new Vector3(2f, 3f, 1f)),
            flags = TileFlags.LockAll,
            colliderType = Tile.ColliderType.Sprite
        };

        private static bool Same(TileData left, TileData right) =>
            left.sprite == right.sprite && left.gameObject == right.gameObject &&
            left.colliderType == right.colliderType && left.flags == right.flags &&
            left.color == right.color && left.transform == right.transform;
    }
}
