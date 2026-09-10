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
    /// <summary>Reconnect already-scaled checkpoint objects to the current authored terrain.</summary>
    public static class FoundryCharacterScaleCheckpoints
    {
        private const float FootLift = .05f;
        private const float BodyWidth = .8f, ClearHeight = 2.05f;
        private const string ScenePath = "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity";

        private sealed class Context
        {
            public FoundryStageController stage;
            public FoundryCampaignRoute route;
            public Tilemap normal, magnetic;
            public readonly List<Rect> obstacles = new List<Rect>();
            public bool Occupied(Vector2 p)
            { var cell = normal.WorldToCell(p); return normal.HasTile(cell) || magnetic.HasTile(cell); }
            public bool Cell(Vector3Int cell) => normal.HasTile(cell) || magnetic.HasTile(cell);
            public bool Clear(Rect rect, bool avoidObstacles = true)
            {
                var min = normal.WorldToCell(new Vector2(rect.xMin + .001f, rect.yMin + .001f));
                var max = normal.WorldToCell(new Vector2(rect.xMax - .001f, rect.yMax - .001f));
                for (int y = min.y; y <= max.y; y++) for (int x = min.x; x <= max.x; x++)
                    if (Cell(new Vector3Int(x, y, 0))) return false;
                return !avoidObstacles || !obstacles.Any(r => r.Overlaps(rect));
            }
            public bool Supported(Vector2 foot)
            {
                foreach (float dx in new[] { -.38f, 0f, .38f })
                    if (!Occupied(foot + new Vector2(dx, -.1f)) || Occupied(foot + new Vector2(dx, .01f))) return false;
                return Clear(new Rect(foot.x - BodyWidth * .5f, foot.y + .005f, BodyWidth, ClearHeight));
            }
            public float Ceiling(float x, float floor)
            {
                var cell = normal.WorldToCell(new Vector2(x, floor + .01f));
                for (int y = cell.y; y < cell.y + 128; y++)
                    if (Cell(new Vector3Int(cell.x, y, 0))) return normal.CellToWorld(new Vector3Int(cell.x, y, 0)).y;
                return floor + 64f;
            }
        }

        private sealed class GatePlan
        {
            public FoundryStageGate2D gate;
            public Vector3 position, scale;
            public Rect box;
        }

        private sealed class LandingPlan
        {
            public FoundryRouteSection section;
            public int index, forward;
            public FoundryStageMarker marker;
            public Vector2 foot;
            public Vector2 triggerSize;
            public GatePlan gate;
        }

        [CliCommand("foundry_character_scale_repair_checkpoints", "After world coordinates are scaled and 0.5m terrain is rerasterized, fit the current start, 77 landings and 22 existing checkpoint/gate pairs to the new floor/ceiling. Preserve inactive markers, IDs, links, art, prefabs and the original player capsule. No terrain writes, new components or scene save.")]
        public static object Repair()
        {
            var context = Read();
            var markers = context.stage.GetComponentsInChildren<FoundryStageMarker>(true);
            var gates = context.stage.GetComponentsInChildren<FoundryStageGate2D>(true);
            string protectedBefore = ProtectedState(context, markers, gates);
            Vector3 startScale = context.stage.playerStart.localScale;
            var gatePlans = gates.Where(g => g.isActiveAndEnabled).ToDictionary(g => g, g => FitGate(context, g));
            var plans = new List<LandingPlan>();
            foreach (var section in context.route.sections.OrderBy(s => s.roomNumber))
            for (int i = 0; i < section.safeLandings.Length; i++)
            {
                string station = section.roomNumber.ToString("00") + " · 회복 지붕 " + (i + 1);
                var marker = markers.Single(m => !m.exit && m.stationName == station);
                bool active = marker.isActiveAndEnabled;
                var gate = active ? gatePlans[marker.checkpointGate] : null;
                int forward = section.roomNumber == 5 && i > 0 ? -1 : 1;
                var original = section.safeLandings[i];
                var foot = FindFoot(context, original, p => (gate == null ||
                    (GateDistance(gate.box, p.x, forward) >= 1.001f && Mathf.Abs(p.y - FootLift - gate.box.yMin) < .001f)) &&
                    !gatePlans.Values.Any(g => g.box.Overlaps(new Rect(p.x - .4f, p.y, .8f, ClearHeight))),
                    station, 4f, 2f);
                Vector2 trigger = default;
                if (active)
                {
                    float maxWidth = 2f * (GateDistance(gate.box, foot.x, forward) - .121f);
                    float width = Mathf.Min(Mathf.Max(1f, Box(marker.GetComponent<BoxCollider2D>()).width), maxWidth);
                    Require(width >= 1f, station + ": not enough room for a one-metre checkpoint sensor.");
                    float floor = foot.y - FootLift;
                    float ceiling = new[] { foot.x - width * .5f + .01f, foot.x, foot.x + width * .5f - .01f }
                        .Min(x => context.Ceiling(x, floor));
                    float height = Mathf.Min(ceiling - floor - .05f, Mathf.Max(2.1f, Box(marker.GetComponent<BoxCollider2D>()).height));
                    Require(height >= 2.05f && context.Clear(new Rect(foot.x - width * .5f, floor + .01f, width, height - .01f)),
                        station + ": checkpoint sensor does not fit the current floor/ceiling or overlaps a hazard.");
                    trigger = new Vector2(width, height);
                }
                plans.Add(new LandingPlan { section = section, index = i, marker = marker, forward = forward, foot = foot, gate = gate, triggerSize = trigger });
            }
            var closedDoors = gatePlans.Values.Select(g => g.box).ToArray();
            var start = FindFoot(context, context.stage.playerStart.position,
                p => !closedDoors.Any(r => r.Overlaps(new Rect(p.x - .4f, p.y, .8f, ClearHeight))), "Player start", 3f, 2f);
            Require(plans.Count == 77 && plans.Count(p => p.gate != null) == 22, "Expected exactly 77 landings and 22 linked active saves.");

            // Finish all geometry decisions before changing any existing object.
            Undo.IncrementCurrentGroup(); int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("축소 맵의 시작·착지·저장문 접지 보정");
            var changed = new List<Object> { context.route, context.stage.playerStart };
            foreach (var plan in plans)
            {
                changed.Add(plan.marker); changed.Add(plan.marker.transform);
                if (plan.gate != null)
                {
                    changed.Add(plan.marker.GetComponent<BoxCollider2D>());
                    var authoring = plan.marker.GetComponent<PrototypeSpawnAuthoring>(); if (authoring) changed.Add(authoring);
                    changed.Add(plan.gate.gate.transform);
                }
            }
            Undo.RecordObjects(changed.Distinct().ToArray(), "기존 착지점과 문 치수 보정");
            try
            {
                foreach (var gate in gatePlans.Values)
                {
                    gate.gate.transform.localScale = gate.scale;
                    gate.gate.transform.position = gate.position;
                    Dirty(gate.gate.transform);
                }
                foreach (var plan in plans)
                {
                    plan.section.safeLandings[plan.index] = plan.foot;
                    var marker = plan.marker;
                    marker.respawnPosition = plan.foot;
                    marker.transform.position = new Vector3(plan.foot.x, plan.foot.y - FootLift, marker.transform.position.z);
                    Dirty(marker); Dirty(marker.transform);
                    if (plan.gate == null) continue;
                    var trigger = marker.GetComponent<BoxCollider2D>();
                    var scale = marker.transform.lossyScale;
                    trigger.size = new Vector2(plan.triggerSize.x / Mathf.Abs(scale.x), plan.triggerSize.y / Mathf.Abs(scale.y));
                    trigger.offset = new Vector2(0f, trigger.size.y * .5f);
                    var authoring = marker.GetComponent<PrototypeSpawnAuthoring>();
                    if (authoring)
                    {
                        authoring.Configure(authoring.Kind, marker.transform.position, plan.triggerSize,
                            authoring.EnemyType, authoring.Text, authoring.SpawnId);
                        Dirty(authoring);
                    }
                    Dirty(trigger);
                }
                context.stage.playerStart.position = new Vector3(start.x, start.y, context.stage.playerStart.position.z);
                Dirty(context.stage.playerStart); Dirty(context.route);
                Require(context.stage.playerStart.localScale == startScale, "Player start scale changed.");
                Require(ProtectedState(context, markers, gates) == protectedBefore, "A protected marker, gate identity/link or prefab reference changed.");
                foreach (var plan in plans.Where(p => p.gate != null))
                {
                    var actualGate = Box(plan.gate.gate.blocker);
                    var trigger = Box(plan.marker.GetComponent<BoxCollider2D>());
                    float sensorEdge = plan.forward > 0 ? trigger.xMax : trigger.xMin;
                    Require(GateDistance(actualGate, plan.foot.x, plan.forward) >= 1f && GateDistance(actualGate, sensorEdge, plan.forward) >= .12f,
                        plan.marker.stationName + ": insufficient respawn/sensor separation after applying parent scale.");
                    Require(actualGate.yMin <= plan.foot.y + .1f && actualGate.yMax >= plan.foot.y + 2f,
                        plan.marker.stationName + ": closed gate does not cover the full player passage.");
                }
                EditorSceneManager.MarkSceneDirty(context.stage.gameObject.scene);
                Undo.CollapseUndoOperations(undo);
                return new { repaired = true, saved = false, safeLandings = plans.Count, activeSaves = 22, inactiveCurrentMarkers = 55,
                    gates = gatePlans.Count, start = new { x = start.x, y = start.y }, originalPlayerCapsule = new { width = .72f, height = 1.75f },
                    placements = plans.Select(p => new { room = p.section.roomNumber, landing = p.index + 1, x = p.foot.x, y = p.foot.y,
                        save = p.gate != null, gateHeight = p.gate?.box.height, gateWidth = p.gate?.box.width }).ToArray(), protectedStatePreserved = true };
            }
            catch { Undo.RevertAllDownToGroup(undo); throw; }
        }

        private static Context Read()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Stop Play before repairing authored checkpoint geometry.");
            var scene = SceneManager.GetActiveScene(); Require(scene.path == ScenePath, "Open IronFoundry.");
            var stage = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<FoundryStageController>(true)).Single();
            var route = stage.GetComponentsInChildren<FoundryCampaignRoute>().Single(r => r.sections?.Length == 16 && r.sections.Sum(s => s.safeLandings?.Length ?? 0) == 77);
            var maps = stage.GetComponentsInChildren<Tilemap>(true);
            var context = new Context { stage = stage, route = route, normal = maps.Single(m => m.name == "01_Steel_NoStick"), magnetic = maps.Single(m => m.name == "02_Cyan_Stickable") };
            Require(stage.playerStart, "Player start is missing.");
            var origin = context.normal.CellToWorld(Vector3Int.zero);
            Require((context.normal.CellToWorld(Vector3Int.right) - origin - Vector3.right * .5f).sqrMagnitude < .000001f &&
                (context.normal.CellToWorld(Vector3Int.up) - origin - Vector3.up * .5f).sqrMagnitude < .000001f &&
                (context.magnetic.CellToWorld(Vector3Int.one) - context.normal.CellToWorld(Vector3Int.one)).sqrMagnitude < .000001f,
                "Keep matching, axis-aligned 0.5m physical Tilemaps before this repair.");
            var markers = stage.GetComponentsInChildren<FoundryStageMarker>(true);
            var current = route.sections.SelectMany(s => s.safeLandings.Select((p, i) => markers.Single(m => !m.exit && m.stationName == s.roomNumber.ToString("00") + " · 회복 지붕 " + (i + 1)))).ToArray();
            Require(current.Count(m => m.isActiveAndEnabled) == 22 && current.Count(m => !m.gameObject.activeInHierarchy) == 55,
                "Keep the original 22 saves and 55 inactive current-route markers.");
            var gates = stage.GetComponentsInChildren<FoundryStageGate2D>(true);
            Require(gates.Length == 22 && gates.All(g => g.isActiveAndEnabled) && current.Where(m => m.isActiveAndEnabled).Select(m => m.checkpointGate).Distinct().Count() == 22,
                "Keep the existing 22 linked gate instances.");
            foreach (var marker in current.Where(m => m.isActiveAndEnabled))
            {
                var trigger = marker.GetComponent<BoxCollider2D>();
                Require(marker.checkpointGate && gates.Contains(marker.checkpointGate) && trigger && trigger.enabled && trigger.isTrigger,
                    marker.stationName + ": original gate link or trigger is missing.");
                AxisAligned(marker.transform);
            }
            foreach (var box in stage.GetComponentsInChildren<BoxCollider2D>())
            {
                if (!box.enabled || box.GetComponentInParent<FoundryStageGate2D>() || box.GetComponentInParent<FoundryStageMarker>()) continue;
                if (!box.isTrigger || box.GetComponentInParent<PrototypeHazard>()) context.obstacles.Add(Box(box));
            }
            foreach (var motion in stage.GetComponentsInChildren<FoundryStageMotion2D>())
            {
                var box = motion.GetComponent<BoxCollider2D>(); if (!box || !box.enabled) continue;
                var world = Box(box); var offset = world.center - (Vector2)motion.transform.position;
                var min = Vector2.Min(motion.motionStart, motion.motionEnd) + offset - world.size * .5f;
                var max = Vector2.Max(motion.motionStart, motion.motionEnd) + offset + world.size * .5f;
                context.obstacles.Add(Rect.MinMaxRect(min.x, min.y, max.x, max.y));
            }
            return context;
        }

        private static GatePlan FitGate(Context context, FoundryStageGate2D gate)
        {
            Require(gate.blocker && gate.blocker.transform == gate.transform && gate.closedRenderer && gate.openRenderer &&
                !gate.blocker.isTrigger && Mathf.Abs(gate.openingDuration - .8f) < .001f, gate.name + ": original gate configuration is incomplete.");
            AxisAligned(gate.transform);
            var box = Box(gate.blocker); GatePlan best = null; float score = float.MaxValue;
            var cell = context.normal.WorldToCell(new Vector2(box.center.x, box.yMin));
            for (int y = cell.y - 3; y <= cell.y + 3; y++)
            {
                float floor = context.normal.CellToWorld(new Vector3Int(cell.x, y, 0)).y;
                if (!context.Occupied(new Vector2(box.center.x, floor - .01f)) || context.Occupied(new Vector2(box.center.x, floor + .01f))) continue;
                float ceiling = context.Ceiling(box.center.x, floor), height = ceiling - floor;
                if (height < 2.1f || height >= 64f) continue;
                float factor = height / box.height, width = box.width * factor;
                var target = new Rect(box.center.x - width * .5f, floor, width, height);
                if (!context.Clear(new Rect(target.xMin + .005f, floor + .005f, width - .01f, height - .01f))) continue;
                if (new[] { target.xMin + .01f, target.center.x, target.xMax - .01f }.Any(x =>
                    !context.Occupied(new Vector2(x, floor - .01f)) || !context.Occupied(new Vector2(x, ceiling + .01f)))) continue;
                float candidateScore = Mathf.Abs(floor - box.yMin) * 4f + Mathf.Abs(height - box.height);
                if (candidateScore >= score) continue;
                var position = gate.transform.position;
                var scale = gate.transform.localScale;
                best = new GatePlan { gate = gate, box = target,
                    scale = new Vector3(scale.x * factor, scale.y * factor, scale.z),
                    position = new Vector3(target.center.x - (box.center.x - position.x) * factor,
                        floor - (box.yMin - position.y) * factor, position.z) };
                score = candidateScore;
            }
            Require(best != null, gate.name + ": no nearby continuous floor/ceiling passage fits the existing door. Repair terrain locally before retrying.");
            return best;
        }

        private static Vector2 FindFoot(Context context, Vector2 original, Func<Vector2, bool> extra, string label, float horizontal, float vertical)
        {
            var cell = context.normal.WorldToCell(original - Vector2.up * FootLift);
            Vector2 best = default; float score = float.MaxValue;
            int rows = Mathf.CeilToInt(vertical * 2f);
            for (int dy = -rows; dy <= rows; dy++)
            {
                float floor = context.normal.CellToWorld(new Vector3Int(cell.x, cell.y + dy, 0)).y;
                for (float dx = -horizontal; dx <= horizontal + .001f; dx += .25f)
                {
                    var candidate = new Vector2(original.x + dx, floor + FootLift);
                    float distance = Mathf.Abs(candidate.y - original.y) * 5f + Mathf.Abs(dx);
                    if (distance >= score || !extra(candidate) || !context.Supported(candidate)) continue;
                    best = candidate; score = distance;
                }
            }
            Require(score < float.MaxValue, label + ": no supported, clear 0.8m × 2.05m landing within the bounded search. Repair terrain locally before retrying.");
            return best;
        }

        private static Rect Box(BoxCollider2D box)
        {
            Require(box, "An existing BoxCollider2D is required.");
            var half = box.size * .5f;
            Vector2 min = new Vector2(float.PositiveInfinity, float.PositiveInfinity), max = -min;
            foreach (var corner in new[] { new Vector2(-half.x, -half.y), new Vector2(half.x, -half.y),
                new Vector2(-half.x, half.y), new Vector2(half.x, half.y) })
            {
                Vector2 point = box.transform.TransformPoint(box.offset + corner);
                min = Vector2.Min(min, point); max = Vector2.Max(max, point);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }
        private static float GateDistance(Rect box, float x, int forward) => forward > 0 ? box.xMin - x : x - box.xMax;
        private static void AxisAligned(Transform transform) => Require(Quaternion.Angle(transform.rotation, Quaternion.identity) < .001f &&
            transform.lossyScale.x > .0001f && transform.lossyScale.y > .0001f, transform.name + ": expected an axis-aligned positive transform.");
        private static void Dirty(Object value)
        { EditorUtility.SetDirty(value); if (PrefabUtility.IsPartOfPrefabInstance(value)) PrefabUtility.RecordPrefabInstancePropertyModifications(value); }
        private static string ProtectedState(Context context, FoundryStageMarker[] markers, FoundryStageGate2D[] gates)
        {
            return string.Join("\n", markers.Select(m => m.GetInstanceID() + "|" + m.stationName + "|" + m.hint + "|" + m.exit + "|" +
                m.enabled + "|" + m.gameObject.activeSelf + "|" + m.gameObject.activeInHierarchy + "|" + (m.checkpointGate ? m.checkpointGate.GetInstanceID() : 0) + "|" +
                (m.GetComponent<PrototypeSpawnAuthoring>() ? m.GetComponent<PrototypeSpawnAuthoring>().SpawnId : ""))) +
                string.Join("\n", gates.Select(g => g.GetInstanceID() + "|" + g.requiredPreviousStageId + "|" + g.openingDuration + "|" +
                    g.gameObject.activeSelf + "|" + g.enabled + "|" + (g.progress ? g.progress.GetInstanceID() : 0) + "|" +
                    g.closedRenderer.sprite.GetInstanceID() + "|" + g.openRenderer.sprite.GetInstanceID() + "|" +
                    PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(g.gameObject))) + "|" + context.stage.playerStart.localScale;
        }
        private static void Require(bool passed, string message) { if (!passed) throw new InvalidOperationException(message); }
    }
}
