using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static partial class FoundryMapBuilder
    {
        private sealed class ChallengeRoom
        {
            public readonly string Name, Hint;
            public readonly float Radius, Spacing;
            public readonly int Seconds;
            public readonly int[] Checkpoints;
            public readonly Vector2[] Path;
            public Vector2 Origin;
            public Vector2[] World;
            public ChallengeRoom(string name, string hint, float radius, float spacing, int seconds,
                int[] checkpoints, params Vector2[] path)
            {
                Name = name; Hint = hint; Radius = radius; Spacing = spacing; Seconds = seconds;
                Checkpoints = checkpoints; Path = path;
            }
        }

        private static Vector2 CP(float x, float y) => new Vector2(x, y);
        private static readonly Vector3Int[] ChallengeNeighbors =
            { Vector3Int.left, Vector3Int.right, Vector3Int.up, Vector3Int.down };
        private static readonly Color ChallengeRed = new Color32(255, 66, 43, 255);
        private static Transform challengeMotion;
        private static readonly ChallengeRoom[] ChallengeRooms =
        {
            new("DOCK / LAUNCH BAY", "RELEASE INTO THE HIGH ARC. LANDING ON EVERY DECK IS OPTIONAL.", 9, 10, 25,
                new[] { 0 }, CP(8,12), CP(50,12), CP(82,38), CP(118,38), CP(146,14), CP(182,14)),
            new("DOCK / BROKEN CRANES", "SOME CYAN LINKS MOVE. TRACK THE CARRIAGE, NOT THE RAIL.", 12, 11, 40,
                new[] { 0,3 }, CP(8,12), CP(42,38), CP(76,64), CP(112,44), CP(146,74), CP(182,74), CP(216,44), CP(252,44)),
            new("DOCK / TWIN SHAFTS", "CLIMB, DROP, THEN CLIMB AGAIN. TEETH GUARD THE SHAFT WALLS.", 7, 10, 45,
                new[] { 0,3,5 }, CP(8,12), CP(34,12), CP(34,100), CP(78,100), CP(78,30), CP(120,30), CP(120,142), CP(154,142)),
            new("DOCK / PRESS HALL", "WATCH THE MOVING PRESS. PASS ABOVE OR BELOW ITS SWEEP.", 8, 10, 35,
                new[] { 0,1 }, CP(8,12), CP(116,12), CP(224,12)),
            new("FURNACE / RETURN CIRCUIT", "THE ROUTE TURNS BACK INSIDE THE TOWER. FOLLOW EACH CORNER.", 8, 10, 55,
                new[] { 0,3,6 }, CP(8,12), CP(40,12), CP(40,116), CP(158,116), CP(158,78),
                CP(86,78), CP(86,40), CP(202,40), CP(202,12), CP(232,12)),
            new("FURNACE / NEEDLE DROP", "BRAKE THE FALL BEFORE EACH OFFSET. RED WALL TEETH RESET YOU.", 6, 9, 40,
                new[] { 0,3,6 }, CP(8,12), CP(36,12), CP(36,-46), CP(62,-46), CP(62,-108),
                CP(36,-108), CP(36,-170), CP(88,-170), CP(88,-208), CP(130,-208)),
            new("FURNACE / MOVING TRANSFER", "AIM AHEAD OF THE MOVING LINKS. KEEP A JUMP FOR THE TRANSFER.", 10, 10, 45,
                new[] { 0,4 }, CP(8,12), CP(48,12), CP(74,38), CP(112,38), CP(138,66), CP(174,66), CP(202,38), CP(240,38)),
            new("FURNACE / PULSE GALLERY", "LASER: AMBER WARNS, RED HURTS, DIM IS SAFE.", 8, 10, 45,
                new[] { 0,2 }, CP(8,12), CP(80,12), CP(80,54), CP(166,54), CP(166,12), CP(244,12)),
            new("TOWER / BROKEN STAIRS", "USE CYAN WALL STRIPS AND WALL KICKS THROUGH THE CLIMB.", 7, 10, 45,
                new[] { 0,5 }, CP(8,12), CP(38,34), CP(38,62), CP(74,62), CP(74,90),
                CP(112,90), CP(112,118), CP(150,118), CP(178,146), CP(212,146)),
            new("TOWER / CROSSING SENTRIES", "THE CHAMBERS ARE WIDE. CHANGE HEIGHT TO EVADE THE SWEEPS.", 13, 11, 45,
                new[] { 0,3 }, CP(8,12), CP(52,42), CP(106,42), CP(146,12), CP(202,12), CP(242,54), CP(288,54)),
            new("TOWER / WALL WEAVE", "FEWER AIR LINKS. THE CYAN WALL PATCHES ARE PART OF THE ROUTE.", 6, 9, 45,
                new[] { 0,5 }, CP(8,12), CP(40,12), CP(40,46), CP(76,46), CP(76,80),
                CP(112,80), CP(112,114), CP(148,114), CP(148,46), CP(196,46)),
            new("TOWER / CROSS PRESS", "TWO SWEEP DIRECTIONS SHARE THE LOW CHAMBER. DO NOT RUSH BLIND.", 9, 10, 45,
                new[] { 0,4 }, CP(8,12), CP(58,12), CP(90,-18), CP(134,-18), CP(166,12), CP(208,12), CP(240,-18), CP(286,-18)),
            new("SKY / LONG LINKS", "LONGER REACHES, FEWER DECKS. USE RELEASE MOMENTUM BETWEEN LINKS.", 14, 13.5f, 45,
                new[] { 0,4 }, CP(8,12), CP(48,38), CP(94,38), CP(132,72), CP(174,72),
                CP(212,108), CP(260,108), CP(300,74), CP(342,74)),
            new("SKY / CEILING ROUTE", "AIM AT THE CYAN CEILING AND WALLS. REEL SHORT THROUGH THE BENDS.", 6, 9, 45,
                new[] { 0,4,7 }, CP(8,12), CP(64,12), CP(64,60), CP(126,60), CP(126,20),
                CP(188,20), CP(188,82), CP(236,82), CP(236,42), CP(286,42)),
            new("SKY / RUSH MAZE", "SHORT CORNERS, MOVING LINKS AND PULSES. RESET YOUR RHYTHM AT EACH REST.", 7, 10, 55,
                new[] { 0,4,8 }, CP(8,12), CP(58,12), CP(58,56), CP(102,56), CP(102,-6),
                CP(148,-6), CP(148,82), CP(192,82), CP(192,28), CP(242,28), CP(242,112), CP(286,112)),
            new("SKY / FINAL COMBINATION", "HIGH CATCH > PULSE > CONTROLLED DROP > LAST CHAIN.", 10, 11, 60,
                new[] { 0,5,8 }, CP(8,12), CP(54,42), CP(104,42), CP(104,94), CP(158,94),
                CP(196,62), CP(244,62), CP(244,14), CP(304,14), CP(340,50), CP(388,50))
        };

        [MenuItem("Tools/Iron Foundry/Build Varied Challenge Campaign")]
        public static void BuildChallengeCampaign()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play mode before changing the campaign.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) throw new InvalidOperationException("Open IronFoundry first.");
            var controller = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<FoundryStageController>(true)).FirstOrDefault();
            if (!controller) throw new InvalidOperationException("Foundry stage controller is missing.");
            Directory.CreateDirectory("Assets/MagneticSpearPrototype/Scenes/Backups");
            string backup = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeChallengeCampaign.unity");
            if (!EditorSceneManager.SaveScene(scene, backup, true)) throw new IOException("Could not back up the scene.");

            BindFlowAssets(controller);
            var grid = controller.transform.Find("GRID - 0.5m Tiles");
            foreach (var map in grid.GetComponentsInChildren<Tilemap>()) map.ClearAllTiles();
            foreach (var child in signs.Cast<Transform>().ToArray()) Object.DestroyImmediate(child.gameObject);
            foreach (var child in checkpoints.Cast<Transform>().ToArray()) Object.DestroyImmediate(child.gameObject);
            var oldSky = controller.transform.Find("Atmosphere - Steel Blue Sky");
            if (oldSky) Object.DestroyImmediate(oldSky.gameObject);
            var oldMotion = controller.transform.Find("MOVING SET PIECES - Challenge Campaign");
            if (oldMotion) Object.DestroyImmediate(oldMotion.gameObject);
            challengeMotion = Child(controller.transform, "MOVING SET PIECES - Challenge Campaign").transform;

            var open = new HashSet<Vector3Int>();
            Vector2 previousExit = Vector2.zero;
            float nextX = 0;
            for (int index = 0; index < ChallengeRooms.Length; index++)
            {
                var room = ChallengeRooms[index];
                room.Origin = new Vector2(nextX, index == 0 ? 0 : previousExit.y - room.Path[0].y);
                room.World = room.Path.Select(point => point + room.Origin).ToArray();
                if (index > 0) CarveChallengeSegment(open, previousExit, room.World[0], 7);
                for (int segment = 0; segment < room.World.Length - 1; segment++)
                    CarveChallengeSegment(open, room.World[segment], room.World[segment + 1], room.Radius);
                previousExit = room.World[room.World.Length - 1];
                nextX = room.Origin.x + room.Path.Max(point => point.x) + 32;
            }
            Vector2 terminal = previousExit + Vector2.right * 28;
            CarveChallengeSegment(open, previousExit, terminal + Vector2.right * 8, 10);
            BuildChallengeShell(open);
            PaintChallengeFloors(open);

            for (int index = 0; index < ChallengeRooms.Length; index++)
            {
                BuildChallengeSetPieces(index);
                BuildChallengeCheckpoints(index);
                BuildChallengeLinks(index);
                BuildChallengeScenery(index);
            }
            Deck(terminal.x - 18, terminal.y - 3, 28, 2);
            FlowCheckpoint(terminal.x - 12, terminal.y - 3, "TERMINAL / FINAL REST");
            Checkpoint(terminal.x, terminal.y - 3, "CHALLENGE CAMPAIGN COMPLETE", true);
            var exitTrigger = checkpoints.GetChild(checkpoints.childCount - 1).GetComponent<BoxCollider2D>();
            exitTrigger.size = new Vector2(6, 16);
            exitTrigger.offset = new Vector2(0, 8);
            Sign(terminal + new Vector2(-13, 7), "END OF THE LINE", "CHALLENGE ROUTE COMPLETE >", 0.13f);

            float minimumX = open.Min(cell => cell.x) * 0.5f - 2;
            float maximumX = open.Max(cell => cell.x) * 0.5f + 2;
            float minimumY = open.Min(cell => cell.y) * 0.5f - 2;
            float maximumY = open.Max(cell => cell.y) * 0.5f + 2;
            var sky = RectSprite(controller.transform, "Atmosphere - Steel Blue Sky",
                new Vector2((minimumX + maximumX) * 0.5f, (minimumY + maximumY) * 0.5f),
                new Vector2(maximumX - minimumX + 80, maximumY - minimumY + 80), Color.white, -100);
            var gradient = AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder + "/SkyGradient.asset");
            if (gradient) sky.sprite = gradient.sprite;
            else sky.color = new Color32(14, 24, 34, 255);

            controller.gameObject.name = "IRON FOUNDRY - 16 Distinct Challenge Rooms";
            controller.layoutVersion = 5;
            controller.routeRoomStartXs = ChallengeRooms.Select(room => room.Origin.x).ToArray();
            controller.routeRoomNames = ChallengeRooms.Select(room => room.Name).ToArray();
            controller.routeRoomHints = ChallengeRooms.Select(room => room.Hint).ToArray();
            controller.routeRoomBaseHeights = ChallengeRooms.Select(room => room.Origin.y).ToArray();
            controller.routeRoomTargetSeconds = ChallengeRooms.Select(room => room.Seconds).ToArray();
            controller.cameraMinimum = new Vector2(minimumX + 10, minimumY + 9);
            controller.cameraMaximum = new Vector2(maximumX - 10, maximumY - 9);
            controller.horizontalLimits = new Vector2(minimumX - 8, maximumX + 8);
            controller.fallRespawnY = minimumY - 18;
            controller.playerStart.position = ChallengeRooms[0].World[0] + new Vector2(0, -2.95f);
            controller.stageCamera.transform.position = controller.playerStart.position + new Vector3(8, 6, -10);
            controller.stageCamera.orthographicSize = 10.5f;
            foreach (var map in grid.GetComponentsInChildren<Tilemap>())
            {
                map.CompressBounds();
                map.RefreshAllTiles();
                var collider = map.GetComponent<TilemapCollider2D>();
                if (collider) collider.ProcessTilemapChanges();
            }
            controller.GetComponent<PrototypeWorldAuthoring>().RefreshChildren();
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the challenge campaign.");
            WriteChallengeDesign(backup);
            FrameEntrance();
            Debug.Log("[IRON FOUNDRY CHALLENGE] Saved 16 distinct routes, moving anchors, presses, pulse beams, " +
                "wall/ceiling targets and " + (ChallengeRooms.Sum(room => room.Checkpoints.Length) + 1) +
                " checkpoints. Timing/difficulty remain unmeasured. Backup: " + backup);
        }

        private static void CarveChallengeSegment(HashSet<Vector3Int> open, Vector2 start, Vector2 end, float radius)
        {
            int samples = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end) / 2));
            for (int sample = 0; sample <= samples; sample++)
            {
                var point = Vector2.Lerp(start, end, (float)sample / samples);
                int minX = Mathf.FloorToInt((point.x - radius) * 2);
                int minY = Mathf.FloorToInt((point.y - radius) * 2);
                int maxX = Mathf.CeilToInt((point.x + radius) * 2);
                int maxY = Mathf.CeilToInt((point.y + radius) * 2);
                for (int y = minY; y < maxY; y++)
                    for (int x = minX; x < maxX; x++) open.Add(new Vector3Int(x, y, 0));
            }
        }

        private static void BuildChallengeShell(HashSet<Vector3Int> open)
        {
            // Outline the union, rather than filling huge inaccessible room rectangles.
            // Closed ceilings and turns keep attack-jump refills from bypassing the route.
            var shell = new HashSet<Vector3Int>();
            foreach (var cell in open)
                foreach (var direction in ChallengeNeighbors)
                    if (!open.Contains(cell + direction)) shell.Add(cell + direction);
            for (int thickness = 0; thickness < 2; thickness++)
                foreach (var cell in shell.ToArray())
                    foreach (var direction in ChallengeNeighbors)
                        if (!open.Contains(cell + direction)) shell.Add(cell + direction);
            var positions = shell.ToArray();
            var tiles = new TileBase[positions.Length];
            Array.Fill(tiles, steelTile);
            steel.SetTiles(positions, tiles);
        }

        private static void PaintChallengeFloors(HashSet<Vector3Int> open)
        {
            var cells = new List<Vector3Int>();
            foreach (var cell in open)
            {
                if (open.Contains(cell + Vector3Int.down)) continue;
                float worldX = cell.x * 0.5f;
                for (int index = ChallengeRooms.Length - 1; index >= 0; index--)
                {
                    var room = ChallengeRooms[index];
                    if (worldX < room.Origin.x) continue;
                    float localX = worldX - room.Origin.x;
                    if (localX <= room.Path[room.Path.Length - 1].x - 10 && (index > 0 || localX > 70))
                        cells.Add(cell);
                    break;
                }
            }
            var tiles = new TileBase[cells.Count];
            Array.Fill(tiles, hazardTile);
            hazards.SetTiles(cells.ToArray(), tiles);
        }

        private static void BuildChallengeCheckpoints(int index)
        {
            var room = ChallengeRooms[index];
            for (int station = 0; station < room.Checkpoints.Length; station++)
            {
                int node = room.Checkpoints[station];
                var point = room.World[node];
                var next = room.World[Mathf.Min(node + 1, room.World.Length - 1)] - point;
                if (Mathf.Abs(next.y) > Mathf.Abs(next.x))
                    point.x += (station % 2 == 0 ? -1 : 1) * (room.Radius - 3);
                Deck(point.x - 3, point.y - 3, 6, 1.5f);
                FlowCheckpoint(point.x, point.y - 3,
                    (index + 1).ToString("00") + " / REST " + (station + 1));
            }
        }

        private static void BuildChallengeLinks(int index)
        {
            var room = ChallengeRooms[index];
            int link = 0;
            for (int segment = 0; segment < room.World.Length - 1; segment++)
            {
                var start = room.World[segment];
                var end = room.World[segment + 1];
                var tangent = (end - start).normalized;
                int count = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end) / room.Spacing));
                for (int sample = 0; sample < count; sample++, link++)
                {
                    var point = Vector2.Lerp(start, end, (float)sample / count);
                    var anchor = point + Vector2.up * (room.Radius >= 12 ? 5 : room.Radius >= 8 ? 3.5f : 2.5f);
                    bool wallTarget = index == 13 || (index == 10 && link % 2 == 0) ||
                                      (index == 8 && Mathf.Abs(tangent.y) > 0.6f);
                    if (wallTarget)
                    {
                        var normal = Mathf.Abs(tangent.y) > 0.6f
                            ? (link % 2 == 0 ? Vector2.right : Vector2.left) : Vector2.up;
                        if (PaintChallengeWallPatch(point + normal * (room.Radius + 0.5f))) continue;
                    }
                    bool moving = (index == 1 && link % 5 == 2) ||
                                  (index == 6 && link % 3 == 1) ||
                                  (index == 12 && link % 6 == 3) ||
                                  (index >= 14 && link % 7 == 3);
                    if (moving)
                    {
                        var normal = new Vector2(-tangent.y, tangent.x);
                        CreateChallengeMover("Moving Cyan Link", anchor - normal * 2.5f, anchor + normal * 2.5f,
                            new Vector2(1.5f, 0.8f), true, 2.2f + (link % 3) * 0.3f, link * 0.29f);
                    }
                    else Hook(anchor.x, anchor.y);
                }
                FlowArrow(start + Vector2.down * 2, tangent);
            }
            var last = room.World[room.World.Length - 1] + Vector2.up * 3;
            Hook(last.x, last.y);
            // Short transfer links connect different elevations/room sizes without a blind leap.
            if (index + 1 < ChallengeRooms.Length)
            {
                var next = ChallengeRooms[index + 1].World[0];
                var end = room.World[room.World.Length - 1];
                int steps = Mathf.CeilToInt(Vector2.Distance(end, next) / 10);
                for (int step = 1; step < steps; step++)
                {
                    var point = Vector2.Lerp(end, next, (float)step / steps) + Vector2.up * 3;
                    Hook(point.x, point.y);
                }
            }
        }

        private static bool PaintChallengeWallPatch(Vector2 target)
        {
            bool painted = false;
            int centerX = Mathf.RoundToInt(target.x * 2);
            int centerY = Mathf.RoundToInt(target.y * 2);
            for (int y = centerY - 4; y <= centerY + 4; y++)
                for (int x = centerX - 4; x <= centerX + 4; x++)
                {
                    var cell = new Vector3Int(x, y, 0);
                    if (!steel.HasTile(cell)) continue;
                    steel.SetTile(cell, null);
                    magnetic.SetTile(cell, magneticTile);
                    painted = true;
                }
            return painted;
        }

        private static void BuildChallengeSetPieces(int index)
        {
            var room = ChallengeRooms[index];
            Vector2 o = room.Origin;
            switch (index)
            {
                case 0:
                    Deck(o.x + 61, o.y + 22, 6, 2);
                    Deck(o.x + 111, o.y + 32, 6, 2);
                    Deck(o.x + 153, o.y + 8, 6, 2);
                    break;
                case 1:
                    foreach (var point in room.World.Skip(1).Take(5))
                    {
                        Fill(girders, girderTile, point.x - 2, point.y - 20, 1, 34);
                        Fill(girders, girderTile, point.x - 10, point.y + 14, 22, 0.5f);
                    }
                    break;
                case 2:
                    ChallengeTooth(o + CP(38,40), CP(2,7), true);
                    ChallengeTooth(o + CP(74,66), CP(2,7), true);
                    ChallengeTooth(o + CP(124,76), CP(2,7), true);
                    ChallengeTooth(o + CP(116,116), CP(2,7), true);
                    break;
                case 3:
                    for (int press = 0; press < 4; press++)
                    {
                        float x = 50 + press * 44;
                        CreateChallengeMover("Vertical Press", o + CP(x,18), o + CP(x,7),
                            CP(2.5f,7), false, 1.8f + press * 0.13f, press * 0.75f);
                    }
                    break;
                case 4:
                    CreateChallengePulse(o + CP(40,66), CP(16,0.75f), 0);
                    CreateChallengePulse(o + CP(158,96), CP(16,0.75f), 1.1f);
                    CreateChallengePulse(o + CP(126,40), CP(0.75f,16), 2.3f);
                    break;
                case 5:
                    ChallengeTooth(o + CP(32,-16), CP(2,6), true);
                    ChallengeTooth(o + CP(66,-76), CP(2,6), true);
                    ChallengeTooth(o + CP(32,-138), CP(2,6), true);
                    ChallengeTooth(o + CP(92,-188), CP(2,6), true);
                    CreateChallengeMover("Drain Crossbar", o + CP(58,-90), o + CP(66,-90),
                        CP(3,1.5f), false, 2.1f, 0.6f);
                    break;
                case 6:
                    Deck(o.x + 89, o.y + 32, 6, 2);
                    Deck(o.x + 165, o.y + 60, 6, 2);
                    break;
                case 7:
                    CreateChallengePulse(o + CP(48,12), CP(0.75f,16), 0.2f);
                    CreateChallengePulse(o + CP(120,54), CP(0.75f,16), 1.4f);
                    CreateChallengePulse(o + CP(204,12), CP(0.75f,16), 2.6f);
                    Deck(o.x + 30, o.y + 8, 8, 1.5f);
                    Deck(o.x + 100, o.y + 50, 8, 1.5f);
                    Deck(o.x + 182, o.y + 8, 8, 1.5f);
                    break;
                case 8:
                    ChallengeTooth(o + CP(42,46), CP(2,9), false);
                    ChallengeTooth(o + CP(70,77), CP(2,9), false);
                    ChallengeTooth(o + CP(116,104), CP(2,9), false);
                    break;
                case 9:
                    CreateChallengeMover("Crossing Sentry A", o + CP(66,35), o + CP(78,49),
                        CP(2.5f,3), false, 2.1f, 0);
                    CreateChallengeMover("Crossing Sentry B", o + CP(168,19), o + CP(180,5),
                        CP(2.5f,3), false, 2.3f, 1.1f);
                    CreateChallengeMover("Crossing Sentry C", o + CP(260,47), o + CP(272,61),
                        CP(2.5f,3), false, 2.5f, 0.4f);
                    break;
                case 10:
                    ChallengeTooth(o + CP(44,30), CP(1.5f,5), true);
                    ChallengeTooth(o + CP(72,64), CP(1.5f,5), true);
                    ChallengeTooth(o + CP(116,98), CP(1.5f,5), true);
                    break;
                case 11:
                    CreateChallengeMover("Cross Press Vertical", o + CP(110,-11), o + CP(110,-25),
                        CP(3,3), false, 2.3f, 0);
                    CreateChallengeMover("Cross Press Horizontal", o + CP(118,-18), o + CP(104,-18),
                        CP(3,3), false, 2.7f, 1.8f);
                    CreateChallengeMover("Exit Press", o + CP(264,-11), o + CP(264,-25),
                        CP(2.5f,5), false, 2.2f, 0.9f);
                    break;
                case 12:
                    foreach (int node in new[] { 2,5,7 })
                    {
                        var point = room.World[node];
                        Deck(point.x - 3, point.y - 5, 6, 2);
                    }
                    CreateChallengeMover("High Air Sentry", o + CP(232,98), o + CP(232,118),
                        CP(2,3), false, 3, 1.2f);
                    break;
                case 13:
                    CreateChallengePulse(o + CP(94,60), CP(0.75f,12), 0.6f);
                    CreateChallengePulse(o + CP(212,82), CP(0.75f,12), 2.1f);
                    break;
                case 14:
                    CreateChallengePulse(o + CP(80,56), CP(0.75f,14), 0.8f);
                    CreateChallengePulse(o + CP(214,28), CP(0.75f,14), 2.3f);
                    CreateChallengeMover("Maze Crossbar", o + CP(143,38), o + CP(153,38),
                        CP(3,2), false, 2.1f, 1.4f);
                    ChallengeTooth(o + CP(54,34), CP(2,6), true);
                    ChallengeTooth(o + CP(246,70), CP(2,6), true);
                    break;
                case 15:
                    CreateChallengePulse(o + CP(136,94), CP(0.8f,20), 0.7f);
                    CreateChallengeMover("Final Drop Sentry", o + CP(236,38), o + CP(252,38),
                        CP(4,2), false, 2.4f, 0.5f);
                    ChallengeTooth(o + CP(110,68), CP(2,8), true);
                    break;
            }
        }

        private static void ChallengeTooth(Vector2 center, Vector2 size, bool lethal)
        {
            Solid(center.x - size.x * 0.5f, center.y - size.y * 0.5f, size.x, size.y);
            if (lethal)
                Danger(center.x - size.x * 0.5f, center.y - size.y * 0.5f, size.x, size.y);
            else
                Stick(center.x - size.x * 0.5f, center.y - size.y * 0.5f, 0.5f, size.y);
        }

        private static FoundryStageMotion2D CreateChallengeMover(string name, Vector2 from, Vector2 to,
            Vector2 size, bool anchor, float seconds, float phase)
        {
            var obj = Child(challengeMotion, name);
            obj.transform.position = from;
            var body = obj.AddComponent<Rigidbody2D>();
            body.bodyType = RigidbodyType2D.Kinematic;
            body.interpolation = RigidbodyInterpolation2D.Interpolate;
            var collider = obj.AddComponent<BoxCollider2D>();
            collider.isTrigger = true;
            collider.size = size;
            if (anchor) obj.AddComponent<MagneticSurface2D>();
            else obj.AddComponent<PrototypeHazard>();
            var motion = obj.AddComponent<FoundryStageMotion2D>();
            motion.motionStart = from;
            motion.motionEnd = to;
            motion.travelSeconds = seconds;
            motion.phaseOffset = phase;
            RectSprite(obj.transform, anchor ? "Moving Link" : "Danger Block", from, size,
                anchor ? Cyan : ChallengeRed, 10);
            if (anchor)
                RectSprite(obj.transform, "Link Core", from, size * 0.45f, new Color32(174,255,239,255), 11);

            var delta = to - from;
            if (delta.sqrMagnitude > 0.01f)
            {
                var rail = RectSprite(signs, anchor ? "Moving Link Rail" : "Hazard Sweep Rail",
                    (from + to) * 0.5f, new Vector2(delta.magnitude + 0.8f, 0.12f),
                    anchor ? new Color(0.15f,0.48f,0.49f) : new Color(0.55f,0.29f,0.16f), -4);
                rail.transform.rotation = Quaternion.Euler(0,0,Mathf.Atan2(delta.y,delta.x) * Mathf.Rad2Deg);
            }
            return motion;
        }

        private static void CreateChallengePulse(Vector2 center, Vector2 size, float phase)
        {
            var motion = CreateChallengeMover("Pulse Laser - Amber Warning", center, center, size, false, 1, phase);
            motion.pulseHazard = true;
            motion.warningSeconds = 0.8f;
            motion.activeSeconds = 1.1f;
            motion.restSeconds = 1.8f;
            var tangent = size.y > size.x ? Vector2.up : Vector2.right;
            float length = Mathf.Max(size.x, size.y);
            foreach (int sign in new[] { -1, 1 })
                RectSprite(signs, "Laser Emitter", center + tangent * sign * length * 0.5f,
                    new Vector2(0.9f,0.9f), Amber, 9);
        }

        private static void BuildChallengeScenery(int index)
        {
            var room = ChallengeRooms[index];
            var palette = new[] { new Color32(25,49,61,255), new Color32(61,37,33,255),
                new Color32(43,44,58,255), new Color32(27,49,65,255) };
            var color = palette[index / 4];
            for (int segment = 0; segment < room.World.Length - 1; segment++)
            {
                var a = room.World[segment];
                var b = room.World[segment + 1];
                var delta = b - a;
                var panel = RectSprite(signs, "Route Chamber Backplate", (a + b) * 0.5f,
                    new Vector2(delta.magnitude + room.Radius * 2, room.Radius * 2 - 1), color, -46);
                panel.transform.rotation = Quaternion.Euler(0,0,Mathf.Atan2(delta.y,delta.x) * Mathf.Rad2Deg);
                var frame = RectSprite(signs, "Chamber Structural Spine", (a + b) * 0.5f,
                    new Vector2(delta.magnitude,0.16f), new Color32(54,72,77,255), -35);
                frame.transform.rotation = panel.transform.rotation;
                for (float distance = 12; distance < delta.magnitude; distance += 24)
                {
                    var lamp = a + delta.normalized * distance + Vector2.up * (room.Radius - 2);
                    Fill(windows, windowTile, lamp.x, lamp.y, 0.5f, 1.5f);
                }
            }
            var entry = room.World[0];
            Sign(entry + new Vector2(-3,room.Radius - 1), (index + 1).ToString("00") + " / " + room.Name,
                index == 7 ? "AMBER > RED > DIM" : "FOLLOW THE AMBER ROUTE", 0.10f);
        }

        private static void WriteChallengeDesign(string backup)
        {
            var text = new StringBuilder();
            text.AppendLine("# Iron Foundry / Varied Challenge Campaign");
            text.AppendLine();
            text.AppendLine("The repeating three-lane room template has been removed.");
            text.AppendLine("16 separately authored centerlines use different widths, elevations, lengths and turn patterns.");
            text.AppendLine("Movement rules are unchanged. Closed route shells prevent over-the-map attack-jump skips.");
            text.AppendLine();
            text.AppendLine("- Moving cyan targets use the existing moving-anchor tether support.");
            text.AppendLine("- Red patrol blocks have visible sweep rails.");
            text.AppendLine("- Pulse lasers: 0.8s amber warning, 1.1s danger, 1.8s safe interval.");
            text.AppendLine("- Wall/ceiling target rooms replace many floating hooks with cyan solid patches.");
            text.AppendLine("- Late open-air links increase spacing to 13.5 world units.");
            text.AppendLine("- Checkpoints are concentrated at challenge boundaries, not every repeated lane.");
            text.AppendLine("- Static steel, magnetic walls, air hooks and floor hazards remain separate Tilemaps.");
            text.AppendLine("- Moving set pieces are separate kinematic objects, not moving whole Tilemaps.");
            text.AppendLine();
            text.AppendLine("| Room | Shape / challenge | Budget seconds | Checkpoints |");
            text.AppendLine("| --- | --- | ---: | ---: |");
            for (int index = 0; index < ChallengeRooms.Length; index++)
            {
                var room = ChallengeRooms[index];
                text.AppendLine("| " + (index + 1) + " | " + room.Name + " | " + room.Seconds +
                    " | " + room.Checkpoints.Length + " |");
            }
            text.AppendLine();
            text.AppendLine("First-run target remains 10-15 minutes. Room budget totals " +
                ChallengeRooms.Sum(room => room.Seconds) + " seconds, not a measured completion time.");
            text.AppendLine("There are " + (ChallengeRooms.Sum(room => room.Checkpoints.Length) + 1) +
                " checkpoints including the final rest, and one exit.");
            text.AppendLine("This generation does not run playtests, validate reachability or measure difficulty.");
            text.AppendLine("Next calibration should focus on moving-link transitions, pulse windows and the long final rooms.");
            text.AppendLine("Backup: " + backup);
            Directory.CreateDirectory("output/IronFoundry");
            File.WriteAllText("output/IronFoundry/challenge-campaign-design.md", text.ToString());
        }
    }
}
