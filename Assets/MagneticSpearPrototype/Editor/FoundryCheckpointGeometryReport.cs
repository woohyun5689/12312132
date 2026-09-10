using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Read-only scene geometry evidence for checkpoint/gate placement.</summary>
    public static class FoundryCheckpointGeometryReport
    {
        [CliCommand("foundry_checkpoint_geometry_report", "Inspect active checkpoint floor spans, route direction, headroom and nearby hazards. Writes a text report only; never modifies scene objects or terrain.")]
        public static object Report()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage) throw new InvalidOperationException("An active Foundry stage is required.");
            var route = stage.GetComponentsInChildren<FoundryCampaignRoute>()
                .Single(r => r.sections != null && r.sections.Length == 16);
            var grid = stage.transform.Find("GRID - 0.5m Tiles");
            var solid = grid.Find("01_Steel_NoStick").GetComponent<Tilemap>();
            var magnet = grid.Find("02_Cyan_Stickable").GetComponent<Tilemap>();
            var danger = stage.GetComponentsInChildren<PrototypeHazard>()
                .SelectMany(h => h.GetComponents<Collider2D>()).Where(c => c.enabled).ToArray();
            var movers = stage.GetComponentsInChildren<FoundryStageMotion2D>();
            var markers = stage.GetComponentsInChildren<FoundryStageMarker>()
                .Where(m => !m.exit).OrderBy(m => m.stationName).ToArray();
            Func<Vector2, bool> occupied = p => solid.HasTile(solid.WorldToCell(p)) || magnet.HasTile(magnet.WorldToCell(p));
            Func<Vector2, bool> supported = p => new[] { -.5f, 0f, .5f }
                .All(dx => occupied(p + new Vector2(dx, -.15f)) && !occupied(p + new Vector2(dx, .1f)));
            var lines = new List<string> {
                "CHECKPOINT GEOMETRY (read only)",
                "Station | feet | direction | floor span (supported sample centers) | ceiling clearance | safe horizontal candidates | nearby hazard/mover sweeps"
            };
            var rows = new List<object>();
            foreach (var marker in markers)
            {
                Vector2 feet = marker.respawnPosition;
                var room = route.sections.OrderBy(s => s.safeLandings.Min(p => Vector2.Distance(p, feet))).First();
                int landing = Array.FindIndex(room.safeLandings, p => Vector2.Distance(p, feet) < .1f);
                Vector2 tangent = ClosestTangent(room.centerline, feet + Vector2.up * 3f);
                float left = feet.x, right = feet.x;
                if (supported(feet))
                {
                    for (float d = .5f; d <= 100f && supported(feet + Vector2.left * d); d += .5f) left = feet.x - d;
                    for (float d = .5f; d <= 100f && supported(feet + Vector2.right * d); d += .5f) right = feet.x + d;
                }
                float ceiling = Clearance(feet, occupied);
                var candidates = new List<object>();
                var candidateText = new List<string>();
                for (float dx = -6f; dx <= 6f; dx += 2f)
                {
                    Vector2 candidate = feet + Vector2.right * dx;
                    var area = new Bounds(candidate + Vector2.up * 1.1f, new Vector3(1.4f, 2.1f, 1f));
                    bool safe = supported(candidate) && Clearance(candidate, occupied) > 2.2f &&
                        danger.All(c => !c.bounds.Intersects(area));
                    float headroom = Clearance(candidate, occupied);
                    candidates.Add(new { dx, x = candidate.x, y = candidate.y, supported = supported(candidate), safe, headroom });
                    if (safe) candidateText.Add(dx + "(" + headroom + "m)");
                }
                var near = new Bounds(feet + Vector2.up * 7f, new Vector3(30f, 20f, 1f));
                var nearby = danger.Where(c => c.bounds.Intersects(near)).Select(c => c.name + " " + c.bounds).ToList();
                foreach (var mover in movers)
                {
                    var box = mover.GetComponent<BoxCollider2D>();
                    if (!box) continue;
                    Vector2 pad = Vector2.Scale(box.size, mover.transform.lossyScale) * .5f;
                    Vector2 minimum = Vector2.Min(mover.motionStart, mover.motionEnd) - pad;
                    Vector2 maximum = Vector2.Max(mover.motionStart, mover.motionEnd) + pad;
                    var sweep = new Bounds((minimum + maximum) * .5f, maximum - minimum + Vector2.one * .1f);
                    sweep.size += Vector3.forward;
                    if (sweep.Intersects(near)) nearby.Add(mover.name + " sweep " + minimum + ".." + maximum);
                }
                var trigger = marker.GetComponent<BoxCollider2D>();
                rows.Add(new { room = room.roomNumber, station = marker.stationName, landingIndex = landing,
                    x = feet.x, y = feet.y, directionX = tangent.x, directionY = tangent.y,
                    floorLeft = left, floorRight = right, ceiling, candidates,
                    triggerSize = new { x = trigger.size.x, y = trigger.size.y },
                    triggerOffset = new { x = trigger.offset.x, y = trigger.offset.y }, nearby });
                lines.Add(marker.stationName + " | " + feet + " | " + tangent + " | " + left + ".." + right +
                    " | " + ceiling + " | " + string.Join(",", candidateText) + " | " + string.Join("; ", nearby));
            }
            const string report = "output/IronFoundry/checkpoint-geometry-report.txt";
            Directory.CreateDirectory(Path.GetDirectoryName(report));
            File.WriteAllLines(report, lines);
            return new { scene = stage.gameObject.scene.path, dirty = stage.gameObject.scene.isDirty,
                activeCheckpoints = markers.Length, rows, report };
        }

        private static float Clearance(Vector2 feet, Func<Vector2, bool> occupied)
        {
            for (float h = .1f; h <= 40f; h += .25f)
                if (new[] { -.6f, 0f, .6f }.Any(dx => occupied(feet + new Vector2(dx, h))))
                    return Mathf.Round(h * 100f) / 100f;
            return 40f;
        }

        private static Vector2 ClosestTangent(Vector2[] route, Vector2 point)
        {
            float best = float.MaxValue;
            Vector2 tangent = Vector2.right;
            for (int i = 1; i < route.Length; i++)
            {
                Vector2 delta = route[i] - route[i - 1];
                float t = Mathf.Clamp01(Vector2.Dot(point - route[i - 1], delta) / Mathf.Max(.001f, delta.sqrMagnitude));
                float distance = Vector2.Distance(point, route[i - 1] + t * delta);
                if (distance >= best) continue;
                best = distance;
                tangent = delta.normalized;
            }
            return tangent;
        }
    }
}
