using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Read-only checks against the actual re-authored cells and unchanged player art.</summary>
    public static class FoundryCharacterScaleChecks
    {
        private static readonly Vector2 PlayerSize = new(.72f, 1.75f);
        private const float HeadHeight = 2f;
        private const float Skin = .02f;
        private const int Chunk = 64;

        [CliCommand("foundry_character_scale_checks", "Read actual terrain, every safe landing, exposed magnetic target, checkpoint gate and imported player pixels. Reports measured map/player ratios; does not change or save the scene.")]
        public static object Check()
        {
            var failures = new List<string>();
            var notes = new List<string>();
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage) throw new InvalidOperationException("Active foundry stage is missing.");
            var routes = stage.GetComponentsInChildren<FoundryCampaignRoute>(true)
                .Where(r => r.isActiveAndEnabled).ToArray();
            if (routes.Length != 1) throw new InvalidOperationException("Exactly one active campaign route is required; found " + routes.Length + ".");
            var sections = routes[0].sections ?? Array.Empty<FoundryRouteSection>();
            if (sections.Length != 16 || sections.Any(s => s == null) ||
                !sections.Select(s => s.roomNumber).OrderBy(n => n).SequenceEqual(Enumerable.Range(1, 16)))
                failures.Add("The active campaign must retain the same 16 distinct rooms.");
            var maps = stage.GetComponentsInChildren<Tilemap>(true);
            var normal = maps.Single(m => m.name == "01_Steel_NoStick");
            var magnetic = maps.Single(m => m.name == "02_Cyan_Stickable");
            var grid = normal.GetComponentInParent<Grid>();
            if (!grid || !Near(grid.cellSize, new Vector3(.5f, .5f, 0f), false) || !Near(grid.transform.lossyScale, Vector3.one))
                failures.Add("The authored Grid must remain unscaled with half-metre X/Y cells.");
            if (!Near(stage.transform.lossyScale, Vector3.one)) failures.Add("Stage root scale is not one.");
            if (!stage.playerStart || !Near(stage.playerStart.lossyScale, Vector3.one)) failures.Add("Player start scale is not one.");
            if (stage.editorPlayerPreview && !Near(stage.editorPlayerPreview.transform.lossyScale, Vector3.one))
                failures.Add("Editable character preview scale is not one.");
            bool aligned = CheckMaps(normal, magnetic, failures);
            var extent = ScanOccupied(normal, magnetic);
            if (extent.overlap > 0) failures.Add("Normal/magnetic physical maps overlap at " + extent.overlap + " cells.");
            if (extent.union == 0) failures.Add("No authored solid terrain remains.");
            float width = extent.union == 0 ? 0 : normal.CellToWorld(new Vector3Int(extent.maxX + 1, 0, 0)).x - normal.CellToWorld(new Vector3Int(extent.minX, 0, 0)).x;
            float height = extent.union == 0 ? 0 : normal.CellToWorld(new Vector3Int(0, extent.maxY + 1, 0)).y - normal.CellToWorld(new Vector3Int(0, extent.minY, 0)).y;

            int landings = 0, floorProbes = 0, anchorCount = 0, exposedAnchors = 0, pathSamples = 0;
            var roomReports = new List<object>();
            var markers = stage.GetComponentsInChildren<FoundryStageMarker>(true);
            foreach (var section in sections.Where(s => s != null))
            {
                int previousFailures = failures.Count;
                string room = "Room " + section.roomNumber;
                if (section.safeLandings == null || section.centerline == null || section.anchors == null)
                { failures.Add(room + ": route arrays are incomplete."); continue; }
                for (int index = 0; index < section.safeLandings.Length; index++)
                {
                    string label = room + " landing " + index;
                    Vector2 foot = section.safeLandings[index];
                    if (!Finite(foot)) { failures.Add(label + ": non-finite position."); continue; }
                    landings++;
                    if (aligned) CheckLanding(normal, magnetic, foot, label, failures, ref floorProbes);
                    string station = section.roomNumber.ToString("00") + " · 회복 지붕 " + (index + 1);
                    var matching = markers.Where(m => !m.exit && m.stationName == station).ToArray();
                    if (matching.Length != 1) failures.Add(label + ": exact station marker count is " + matching.Length + ".");
                    else if (Vector2.Distance(matching[0].respawnPosition, foot) > .01f)
                        failures.Add(label + ": checkpoint respawn and route landing disagree.");
                }
                if (section.anchorNormals == null || section.anchorNormals.Length != section.anchors.Length)
                    failures.Add(room + ": anchor/normal array sizes disagree.");
                else for (int index = 0; index < section.anchors.Length; index++)
                {
                    var anchor = section.anchors[index];
                    var direction = section.anchorNormals[index];
                    anchorCount++;
                    if (!Finite(anchor) || !Finite(direction)) { failures.Add(room + " anchor " + index + ": non-finite coordinate/normal."); continue; }
                    if (direction.sqrMagnitude < .5f) continue; // An intentional air hook has no surface normal.
                    exposedAnchors++;
                    direction.Normalize();
                    if (!magnetic.HasTile(magnetic.WorldToCell(anchor))) failures.Add(room + " anchor " + index + ": target is not on magnetic cells at " + anchor + ".");
                    if (SolidAt(normal, magnetic, anchor + direction * .65f)) failures.Add(room + " anchor " + index + ": normal faces solid terrain at " + anchor + ".");
                    float separation = Mathf.Abs(direction.y) > .5f ? 1.3f : .65f;
                    if (aligned && !CapsuleClear(normal, magnetic, anchor + direction * separation, PlayerSize - Vector2.one * Skin))
                        failures.Add(room + " anchor " + index + ": player-sized approach capsule is obstructed at " + anchor + ".");
                }
                // Sample every route segment, not just its endpoints. These are body-centre records.
                for (int index = 0; aligned && index < section.centerline.Length; index++)
                {
                    var end = section.centerline[index];
                    var begin = index > 0 ? section.centerline[index - 1] : end;
                    if (!Finite(begin) || !Finite(end)) { failures.Add(room + ": non-finite centreline."); continue; }
                    int count = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(begin, end) / .25f));
                    for (int sample = 0; sample <= count; sample++)
                    {
                        var point = Vector2.Lerp(begin, end, sample / (float)count);
                        pathSamples++;
                        if (CapsuleClear(normal, magnetic, point, PlayerSize - Vector2.one * Skin)) continue;
                        // Centreline records communicate flow, not a mandatory
                        // straight-line player trajectory between every node.
                        notes.Add(room + ": straight route-guide segment " + index + " intersects terrain at " + point + "; review the playable curved/surface route.");
                        break;
                    }
                }
                roomReports.Add(new { room = section.roomNumber, safeLandings = section.safeLandings.Length,
                    anchors = section.anchors.Length, failures = failures.Count - previousFailures });
            }
            if (landings != 77) failures.Add("The campaign must retain 77 real safe landings; found " + landings + ".");
            if (stage.playerStart && aligned) CheckLanding(normal, magnetic, stage.playerStart.position, "Player start", failures, ref floorProbes);
            var activeMarkers = markers.Where(m => m.isActiveAndEnabled && !m.exit).ToArray();
            var gates = stage.GetComponentsInChildren<FoundryStageGate2D>(true).Where(g => g.isActiveAndEnabled).ToArray();
            if (activeMarkers.Length != 22) failures.Add("Active checkpoint count changed: " + activeMarkers.Length + ".");
            if (markers.Count(m => m.exit && m.isActiveAndEnabled) != 1) failures.Add("Expected exactly one active final exit.");
            if (gates.Length != 22 || activeMarkers.Select(m => m.checkpointGate).Distinct().Count() != 22)
                failures.Add("Each of the 22 active checkpoints must retain its own active gate.");
            foreach (var marker in activeMarkers) CheckGate(marker, gates, failures);

            var original = Resources.Load<ReviewedCharacterLibrary>(ReviewedCharacterLibrary.ResourcePath);
            var motion = Resources.Load<ReviewedCharacterLibrary>("ReviewedCharacterV14/CharacterLibrary");
            int originalSprites = CheckSpritePpu(original, 24f, "original", failures);
            int motionSprites = CheckSpritePpu(motion, 64f, "v14", failures);
            var idle = original ? original.FindSprite("idle_00") : null;
            float? visibleHeight = idle ? MeasureVisibleHeight(idle) : null;
            if (!visibleHeight.HasValue) failures.Add("Cannot measure the imported idle sprite's visible pixels.");
            else if (visibleHeight.Value > HeadHeight + .1f) notes.Add("Idle visible height exceeds the 2m design headroom: " + visibleHeight.Value + "m.");
            var camera = stage.stageCamera;
            if (!camera || !camera.orthographic || !Near(camera.transform.lossyScale, Vector3.one))
                failures.Add("Authored orthographic camera is missing or transform-scaled.");
            var livePlayer = stage.GetComponentsInChildren<MagneticSpearPlayer>(true).FirstOrDefault(p => p.isActiveAndEnabled);
            if (livePlayer)
            {
                var capsule = livePlayer.GetComponent<CapsuleCollider2D>();
                if (!capsule || Vector2.Distance(capsule.size, PlayerSize) > .001f || Vector2.Distance(capsule.offset, new Vector2(0, .875f)) > .001f ||
                    !Near(livePlayer.transform.lossyScale, Vector3.one)) failures.Add("Runtime player capsule/scale differs from the checked .72 x 1.75m contract.");
            }
            return new { passed = failures.Count == 0, failures, notes, scene = stage.gameObject.scene.path,
                sceneDirty = stage.gameObject.scene.isDirty, rooms = roomReports, safeLandings = landings, floorProbes,
                anchors = anchorCount, exposedAnchors, pathSamples, activeCheckpoints = activeMarkers.Length, activeGates = gates.Length,
                normalCells = extent.normal, magneticCells = extent.magnetic, occupiedCells = extent.union, overlappingCells = extent.overlap,
                measuredMapWidthMetres = width, measuredMapHeightMetres = height, mapWidthInCharacterHeights = width / HeadHeight,
                capsule = new { width = PlayerSize.x, height = PlayerSize.y }, requiredHeadHeightMetres = HeadHeight,
                originalSpriteCount = originalSprites, originalPpu = 24, motionSpriteCount = motionSprites, motionPpu = 64,
                actualIdleVisibleHeightMetres = visibleHeight, cameraVerticalMetres = camera ? camera.orthographicSize * 2f : 0f,
                idleScreenHeightPercent = camera && visibleHeight.HasValue ? visibleHeight.Value / (camera.orthographicSize * 2f) * 100f : (float?)null };
        }

        [CliCommand("foundry_character_scale_fixtures", "Exercise the actual pure CompactCell mapping on positive and negative 2x2 groups, sparse walls, floors and disconnected cells. No Unity scene objects or assets are created.")]
        public static object CheckFixtures()
        {
            var failures = new List<string>();
            int tested = 0;
            // Integer floor division is intentionally independent of the
            // production Mathf.FloorToInt(float * factor) implementation.
            int HalfFloor(int number) => number >= 0 ? number / 2 : (number - 1) / 2;
            for (int y = -19; y <= 19; y++) for (int x = -19; x <= 19; x++)
            {
                var input = new Vector3Int(x, y, 0);
                var expected = new Vector3Int(HalfFloor(x), HalfFloor(y), 0);
                if (FoundryCharacterScalePass.CompactCell(input) != expected) failures.Add("Incorrect cell mapping at " + input + ".");
                tested++;
            }
            for (int y = -4; y <= 4; y++) for (int x = -4; x <= 4; x++)
            {
                var expected = new Vector3Int(x, y, 0);
                var group = new[] { new Vector3Int(x * 2, y * 2, 0), new Vector3Int(x * 2 + 1, y * 2, 0),
                    new Vector3Int(x * 2, y * 2 + 1, 0), new Vector3Int(x * 2 + 1, y * 2 + 1, 0) };
                if (!group.Select(FoundryCharacterScalePass.CompactCell).Distinct().SequenceEqual(new[] { expected }))
                    failures.Add("A complete 2x2 group did not collapse to exactly one cell at " + expected + ".");
                tested++;
            }
            var sparseWall = Enumerable.Range(-8, 16).Select(y => new Vector3Int(-3, y, 0));
            var mappedWall = sparseWall.Select(FoundryCharacterScalePass.CompactCell).Distinct().ToArray();
            if (mappedWall.Length != 8 || mappedWall.Any(p => p.x != -2) ||
                !mappedWall.Select(p => p.y).OrderBy(y => y).SequenceEqual(Enumerable.Range(-4, 8)))
                failures.Add("One-cell-thick negative-X wall is lost or disconnected.");
            var sparseFloor = Enumerable.Range(-8, 16).Select(x => new Vector3Int(x, -3, 0));
            var mappedFloor = sparseFloor.Select(FoundryCharacterScalePass.CompactCell).Distinct().ToArray();
            if (mappedFloor.Length != 8 || mappedFloor.Any(p => p.y != -2) ||
                !mappedFloor.Select(p => p.x).OrderBy(x => x).SequenceEqual(Enumerable.Range(-4, 8)))
                failures.Add("One-cell-thick negative-Y floor is lost or disconnected.");
            var disjoint = new[] { new Vector3Int(-4, 0, 0), new Vector3Int(2, 0, 0) }
                .Select(FoundryCharacterScalePass.CompactCell).ToHashSet();
            if (disjoint.Count != 2 || disjoint.Contains(Vector3Int.zero)) failures.Add("Disconnected cells were filled across a gap.");
            tested += 3;
            return new { passed = failures.Count == 0, cases = tested, failures,
                scope = "Actual pure production cell-coordinate mapping only; complete scene occupancy is checked separately." };
        }

        private static bool CheckMaps(Tilemap normal, Tilemap magnetic, List<string> failures)
        {
            bool aligned = true;
            foreach (var map in new[] { normal, magnetic })
            {
                var origin = map.CellToWorld(Vector3Int.zero);
                if (!Near(map.CellToWorld(Vector3Int.right) - origin, Vector3.right * .5f) ||
                    !Near(map.CellToWorld(Vector3Int.up) - origin, Vector3.up * .5f) ||
                    !Near(map.transform.lossyScale, Vector3.one))
                { aligned = false; failures.Add(map.name + ": expected unrotated, unscaled .5m authored cells."); }
                var collider = map.GetComponent<TilemapCollider2D>();
                if (!map.gameObject.activeInHierarchy || !collider || !collider.enabled) failures.Add(map.name + ": physical source is inactive or missing its collider.");
                else if (collider.hasTilemapChanges) failures.Add(map.name + ": physics has pending TilemapCollider2D changes; allow collider processing before gameplay verification.");
            }
            if (!Near(normal.CellToWorld(Vector3Int.zero), magnetic.CellToWorld(Vector3Int.zero)))
            { aligned = false; failures.Add("Normal/magnetic cells use different origins."); }
            return aligned;
        }

        private static void CheckLanding(Tilemap normal, Tilemap magnetic, Vector2 foot, string label, List<string> failures, ref int probes)
        {
            foreach (float dx in new[] { -.30f, 0f, .30f })
            {
                probes++;
                if (!SolidAt(normal, magnetic, foot + new Vector2(dx, -.12f))) failures.Add(label + ": missing floor support at x offset " + dx + ".");
            }
            if (!CapsuleClear(normal, magnetic, foot + Vector2.up * .875f, PlayerSize - Vector2.one * Skin))
                failures.Add(label + ": .72 x 1.75m body capsule overlaps terrain at " + foot + ".");
            // A standing sprite reaches 2m even though the physics capsule is 1.75m.
            var headMin = foot + new Vector2(-PlayerSize.x * .5f + Skin, PlayerSize.y);
            var headMax = foot + new Vector2(PlayerSize.x * .5f - Skin, HeadHeight - Skin);
            if (!BoxClear(normal, magnetic, headMin, headMax)) failures.Add(label + ": less than 2m head clearance at " + foot + ".");
        }

        private static void CheckGate(FoundryStageMarker marker, FoundryStageGate2D[] gates, List<string> failures)
        {
            string label = marker.stationName;
            var trigger = marker.GetComponent<BoxCollider2D>();
            var gate = marker.checkpointGate;
            if (!trigger || !trigger.enabled || !trigger.isTrigger) failures.Add(label + ": checkpoint trigger is missing or not active.");
            if (!gate || !gates.Contains(gate) || !gate.blocker || gate.blocker.isTrigger)
            { failures.Add(label + ": linked active solid gate is missing."); return; }
            if (string.IsNullOrEmpty(gate.requiredPreviousStageId) || !gate.requiredPreviousStageId.StartsWith("CHECKPOINT_", StringComparison.Ordinal))
                failures.Add(label + ": local checkpoint gate identity is invalid.");
            if (!gate.closedRenderer || !gate.openRenderer || !gate.closedRenderer.sprite || !gate.openRenderer.sprite)
                failures.Add(label + ": two-state gate art is missing.");
            var size = Vector3.Scale(gate.blocker.size, Abs(gate.blocker.transform.lossyScale));
            var centre = gate.blocker.transform.TransformPoint(gate.blocker.offset);
            var gateBounds = new Bounds(centre, size);
            if (size.y < HeadHeight - Skin || gateBounds.min.y > marker.respawnPosition.y + .1f || gateBounds.max.y < marker.respawnPosition.y + HeadHeight - Skin)
                failures.Add(label + ": closed gate no longer covers the 2m player passage.");
            float direction = Mathf.Sign(centre.x - marker.respawnPosition.x);
            float nearEdge = direction >= 0 ? gateBounds.min.x : gateBounds.max.x;
            if ((nearEdge - marker.respawnPosition.x) * direction < PlayerSize.x * .5f + .12f)
                failures.Add(label + ": gate overlaps the stationary respawn capsule.");
            if (trigger)
            {
                var triggerBounds = new Bounds(trigger.transform.TransformPoint(trigger.offset), Vector3.Scale(trigger.size, Abs(trigger.transform.lossyScale)));
                float edge = direction >= 0 ? triggerBounds.max.x : triggerBounds.min.x;
                if ((nearEdge - edge) * direction < .12f - .001f) failures.Add(label + ": trigger/gate approach gap is under .12m.");
                if (triggerBounds.max.y < marker.respawnPosition.y + .25f || triggerBounds.min.y > marker.respawnPosition.y + PlayerSize.y)
                    failures.Add(label + ": player cannot touch the checkpoint trigger while standing.");
            }
        }

        // Exact capsule-vs-axis-aligned tile rectangles, not just five sample points.
        public static bool CapsuleClear(Tilemap normal, Tilemap magnetic, Vector2 centre, Vector2 size)
        {
            float radius = size.x * .5f;
            float segmentHalf = Mathf.Max(0f, size.y * .5f - radius);
            var low = normal.WorldToCell(centre - size * .5f);
            var high = normal.WorldToCell(centre + size * .5f);
            for (int y = low.y; y <= high.y; y++) for (int x = low.x; x <= high.x; x++)
            {
                var cell = new Vector3Int(x, y, 0);
                if (!normal.HasTile(cell) && !magnetic.HasTile(cell)) continue;
                Vector2 min = normal.CellToWorld(cell), max = min + Vector2.one * .5f;
                float dx = Mathf.Max(min.x - centre.x, 0f, centre.x - max.x);
                float dy = Mathf.Max(min.y - (centre.y + segmentHalf), 0f, centre.y - segmentHalf - max.y);
                if (dx * dx + dy * dy < radius * radius - .00001f) return false;
            }
            return true;
        }

        private static bool BoxClear(Tilemap normal, Tilemap magnetic, Vector2 min, Vector2 max)
        {
            var low = normal.WorldToCell(min + Vector2.one * .0001f);
            var high = normal.WorldToCell(max - Vector2.one * .0001f);
            for (int y = low.y; y <= high.y; y++) for (int x = low.x; x <= high.x; x++)
                if (normal.HasTile(new Vector3Int(x, y, 0)) || magnetic.HasTile(new Vector3Int(x, y, 0))) return false;
            return true;
        }

        private sealed class OccupiedExtent
        {
            public int normal, magnetic, union, overlap;
            public int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        }

        private static OccupiedExtent ScanOccupied(Tilemap normal, Tilemap magnetic)
        {
            var result = new OccupiedExtent();
            var a = normal.cellBounds; var b = magnetic.cellBounds;
            int minX = Mathf.Min(a.xMin, b.xMin), minY = Mathf.Min(a.yMin, b.yMin);
            int maxX = Mathf.Max(a.xMax, b.xMax), maxY = Mathf.Max(a.yMax, b.yMax);
            var normalTiles = new TileBase[Chunk * Chunk]; var magneticTiles = new TileBase[Chunk * Chunk];
            for (int y = minY; y < maxY; y += Chunk) for (int x = minX; x < maxX; x += Chunk)
            {
                var bounds = new BoundsInt(x, y, 0, Chunk, Chunk, 1);
                normal.GetTilesBlockNonAlloc(bounds, normalTiles); magnetic.GetTilesBlockNonAlloc(bounds, magneticTiles);
                for (int index = 0; index < normalTiles.Length; index++)
                {
                    bool n = normalTiles[index], m = magneticTiles[index];
                    if (n) result.normal++; if (m) result.magnetic++; if (n && m) result.overlap++;
                    if (!n && !m) continue;
                    result.union++; int cx = x + index % Chunk, cy = y + index / Chunk;
                    result.minX = Mathf.Min(result.minX, cx); result.maxX = Mathf.Max(result.maxX, cx);
                    result.minY = Mathf.Min(result.minY, cy); result.maxY = Mathf.Max(result.maxY, cy);
                }
            }
            return result;
        }

        private static int CheckSpritePpu(ReviewedCharacterLibrary library, float expected, string label, List<string> failures)
        {
            if (!library || library.sprites == null || library.sprites.Length == 0) { failures.Add(label + " character library is missing/empty."); return 0; }
            foreach (var sprite in library.sprites)
                if (!sprite || Mathf.Abs(sprite.pixelsPerUnit - expected) > .001f) failures.Add(label + ": imported sprite PPU contract changed: " + (sprite ? sprite.name : "missing") + ".");
            return library.sprites.Length;
        }

        private static float? MeasureVisibleHeight(Sprite sprite)
        {
            string path = AssetDatabase.GetAssetPath(sprite.texture);
            if (!File.Exists(path)) return null;
            Texture2D decoded = null;
            try
            {
                decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(decoded, File.ReadAllBytes(path), false)) return null;
                var pixels = decoded.GetPixels32(); var rect = sprite.rect;
                int low = int.MaxValue, high = int.MinValue;
                for (int y = (int)rect.yMin; y < (int)rect.yMax; y++) for (int x = (int)rect.xMin; x < (int)rect.xMax; x++)
                    if (pixels[y * decoded.width + x].a > 25) { low = Mathf.Min(low, y); high = Mathf.Max(high, y); }
                return low == int.MaxValue ? 0f : (high - low + 1) / sprite.pixelsPerUnit;
            }
            finally { if (decoded) Object.DestroyImmediate(decoded); }
        }

        private static bool SolidAt(Tilemap normal, Tilemap magnetic, Vector2 point) => normal.HasTile(normal.WorldToCell(point)) || magnetic.HasTile(magnetic.WorldToCell(point));
        private static bool Finite(Vector2 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsInfinity(p.x) && !float.IsInfinity(p.y);
        private static bool Near(Vector3 a, Vector3 b, bool z = true) => Mathf.Abs(a.x - b.x) < .0001f && Mathf.Abs(a.y - b.y) < .0001f && (!z || Mathf.Abs(a.z - b.z) < .0001f);
        private static Vector3 Abs(Vector3 v) => new(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
    }
}
