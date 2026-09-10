using System;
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
        private const float FlowRoomWidth = 128f;
        private const float FlowRoomPitch = 144f;
        private const float FlowLaneHeight = 28f;
        private enum FlowBeat { Chain, Crest, Weave, WallKick, LowReel, DropCatch, Teeth, Sprint }

        private sealed class FlowRoom
        {
            public readonly string Name, Hint;
            public readonly int Seconds;
            public readonly FlowBeat[] Beats;
            public FlowRoom(string name, string hint, int seconds, params FlowBeat[] beats)
            { Name = name; Hint = hint; Seconds = seconds; Beats = beats; }
        }

        private static readonly FlowRoom[] FlowRooms =
        {
            new("DOCK / FIRST LINK", "HOLD Q AND CLICK THE NEXT CYAN LINK. THE FIRST FLOOR IS SAFE.", 35,
                FlowBeat.Chain, FlowBeat.Chain, FlowBeat.Crest),
            new("DOCK / RELEASE WINDOW", "LET GO OF Q TO SWING. SPACE RELEASES THE ROPE WITH A JUMP.", 40,
                FlowBeat.Crest, FlowBeat.Chain, FlowBeat.Weave),
            new("DOCK / WALL TRANSFER", "STEEL CAN BE WALL-JUMPED, BUT THE SPEAR NEEDS CYAN.", 40,
                FlowBeat.WallKick, FlowBeat.Crest, FlowBeat.WallKick),
            new("DOCK / CONTINUOUS RUN", "KEEP MOVING WHILE THE SPEAR RECALLS. AIM AT THE NEXT LINK.", 45,
                FlowBeat.Sprint, FlowBeat.Weave, FlowBeat.Chain),
            new("RAIL / LOW CLEARANCE", "REEL THE ROPE SHORT. STAY BELOW THE LOW STEEL BEAMS.", 40,
                FlowBeat.LowReel, FlowBeat.Chain, FlowBeat.LowReel),
            new("RAIL / SWITCHBACK", "READ THE AMBER ARROWS BEFORE EACH CHANGE OF DIRECTION.", 45,
                FlowBeat.Weave, FlowBeat.Crest, FlowBeat.WallKick),
            new("RAIL / BROKEN GANTRY", "CATCH LOW, THEN CLIMB. SMALL DECKS ARE RECOVERY OPTIONS.", 45,
                FlowBeat.DropCatch, FlowBeat.WallKick, FlowBeat.Weave),
            new("RAIL / FREIGHT EXPRESS", "CHAIN THE OPEN STRAIGHTS, THEN REEL THROUGH THE EXIT.", 45,
                FlowBeat.Sprint, FlowBeat.LowReel, FlowBeat.Sprint),
            new("FURNACE / HOT FLOOR", "RED RESETS YOU. KEEP THE ROPE SHORT OVER THE FLOOR.", 45,
                FlowBeat.Teeth, FlowBeat.Chain, FlowBeat.Weave),
            new("FURNACE / HIGH CATCH", "RELEASE HIGH AND CATCH THE NEXT LINK ON THE WAY DOWN.", 45,
                FlowBeat.Crest, FlowBeat.DropCatch, FlowBeat.Crest),
            new("FURNACE / STEEL TEETH", "AIM AROUND THE STEEL. CYAN STRIPS ARE THE WALL TARGETS.", 50,
                FlowBeat.WallKick, FlowBeat.Teeth, FlowBeat.LowReel),
            new("FURNACE / PRESSURE EXIT", "MIX LOW REELING, CONTROLLED RELEASE AND WALL TRANSFERS.", 50,
                FlowBeat.Weave, FlowBeat.DropCatch, FlowBeat.Teeth),
            new("SKY / OPEN TRUSS", "LONGER SIGHTLINES. BUILD A STEADY LINK-TO-LINK RHYTHM.", 40,
                FlowBeat.Chain, FlowBeat.Sprint, FlowBeat.Crest),
            new("SKY / NARROW LINE", "USE THE EARLIER RHYTHM WITHOUT RUSHING THE LOW CEILINGS.", 45,
                FlowBeat.LowReel, FlowBeat.Teeth, FlowBeat.Weave),
            new("SKY / FINAL TRANSFER", "WALL KICK, HIGH CATCH, THEN DROP INTO THE LAST RUN.", 50,
                FlowBeat.WallKick, FlowBeat.Crest, FlowBeat.DropCatch),
            new("SKY / LAST CHAIN", "THE FINAL RUN COMBINES THE ROUTE. THE TERMINAL IS BELOW.", 55,
                FlowBeat.Sprint, FlowBeat.Weave, FlowBeat.Sprint)
        };

        [MenuItem("Tools/Iron Foundry/Build 10-15 Minute Flow Campaign")]
        public static void BuildFlowCampaign()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play mode before rebuilding the campaign.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
                throw new InvalidOperationException("Open IronFoundry before rebuilding the campaign.");
            var controller = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<FoundryStageController>(true)).FirstOrDefault();
            if (!controller) throw new InvalidOperationException("Foundry stage controller is missing.");

            Directory.CreateDirectory("Assets/MagneticSpearPrototype/Scenes/Backups");
            string backup = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeFlowCampaign.unity");
            if (!EditorSceneManager.SaveScene(scene, backup, true))
                throw new IOException("Could not back up the current scene.");

            BindFlowAssets(controller);
            var grid = controller.transform.Find("GRID - 0.5m Tiles");
            foreach (var map in grid.GetComponentsInChildren<Tilemap>()) map.ClearAllTiles();
            foreach (var child in signs.Cast<Transform>().ToArray()) Object.DestroyImmediate(child.gameObject);
            foreach (var child in checkpoints.Cast<Transform>().ToArray()) Object.DestroyImmediate(child.gameObject);
            var oldSky = controller.transform.Find("Atmosphere - Steel Blue Sky");
            if (oldSky) Object.DestroyImmediate(oldSky.gameObject);

            controller.gameObject.name = "IRON FOUNDRY - 4 Chapter Flow Campaign";
            controller.layoutVersion = 4;
            controller.routeRoomPitch = FlowRoomPitch;
            controller.routeRoomNames = FlowRooms.Select(room => room.Name).ToArray();
            controller.routeRoomHints = FlowRooms.Select(room => room.Hint).ToArray();
            controller.routeRoomTargetSeconds = FlowRooms.Select(room => room.Seconds).ToArray();
            controller.routeRoomBaseHeights = Enumerable.Range(0, FlowRooms.Length)
                .Select(index => (index / 4) * 96f).ToArray();
            float endX = FlowRooms.Length * FlowRoomPitch;
            float endY = controller.routeRoomBaseHeights[FlowRooms.Length - 1];
            controller.cameraMinimum = new Vector2(7, 7);
            controller.cameraMaximum = new Vector2(endX + 18, endY + 76);
            controller.horizontalLimits = new Vector2(-8, endX + 36);
            controller.fallRespawnY = -14;
            controller.playerStart.position = new Vector3(7, 0.05f, 0);
            controller.stageCamera.transform.position = new Vector3(16, 9, -10);
            controller.stageCamera.orthographicSize = 10.5f;

            var sky = RectSprite(controller.transform, "Atmosphere - Steel Blue Sky",
                new Vector2(endX * 0.5f, 180), new Vector2(endX + 100, 500),
                new Color32(14, 24, 34, 255), -100);
            var gradient = AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder + "/SkyGradient.asset");
            if (gradient) { sky.sprite = gradient.sprite; sky.color = Color.white; }

            Solid(-4, -12, 4, 100);
            for (int index = 0; index < FlowRooms.Length; index++)
                BuildFlowRoom(index, controller.routeRoomBaseHeights[index]);
            Solid(endX, endY - 3, 32, 3);
            Solid(endX + 30, endY, 2, 86);
            Solid(endX, endY + 82, 32, 2);
            FlowCheckpoint(endX + 7, endY, "TERMINAL / LAST SAFE DECK");
            Checkpoint(endX + 23, endY, "FLOW CAMPAIGN COMPLETE", true);
            var finalTrigger = checkpoints.GetChild(checkpoints.childCount - 1).GetComponent<BoxCollider2D>();
            finalTrigger.size = new Vector2(6, 16);
            finalTrigger.offset = new Vector2(0, 8);
            Sign(new Vector2(endX + 3, endY + 23), "END OF THE LINE",
                "4 CHAPTERS / 16 ROOMS / EXTRACTION >", 0.12f);
            Danger(-8, -12, endX + 44, 1);

            // Bake actual editable Tilemaps and colliders, not runtime-generated geometry.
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
            if (!EditorSceneManager.SaveScene(scene))
                throw new IOException("Could not save the flow campaign.");
            WriteFlowDesign(backup);
            FrameEntrance();
            Debug.Log("[IRON FOUNDRY FLOW] Saved 4 chapters, 16 rooms, 48 traversal lines, " +
                "49 checkpoints and 1 exit. First-run duration target: 10-15 minutes, not yet timed. Backup: " + backup);
        }

        private static void BindFlowAssets(FoundryStageController controller)
        {
            var grid = controller.transform.Find("GRID - 0.5m Tiles");
            steel = grid.Find("01_Steel_NoStick").GetComponent<Tilemap>();
            magnetic = grid.Find("02_Cyan_Stickable").GetComponent<Tilemap>();
            hooks = grid.Find("03_Cyan_AirHooks_PassThrough").GetComponent<Tilemap>();
            hazards = grid.Find("04_Red_Hazards").GetComponent<Tilemap>();
            back = grid.Find("05_Background_Panels").GetComponent<Tilemap>();
            girders = grid.Find("06_Background_Structure").GetComponent<Tilemap>();
            windows = grid.Find("07_Background_Lights").GetComponent<Tilemap>();
            trim = grid.Find("08_Decoration_NoCollision").GetComponent<Tilemap>();
            steelTile = AssetDatabase.LoadAssetAtPath<FoundryTerrainTile>(AssetFolder + "/Steel_NoStick.asset");
            magneticTile = AssetDatabase.LoadAssetAtPath<FoundryTerrainTile>(AssetFolder + "/Cyan_Stickable.asset");
            hookTile = AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder + "/Cyan_AirHook.asset");
            hazardTile = AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder + "/Red_ResetHazard.asset");
            backTile = AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder + "/Background_Panel.asset");
            girderTile = AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder + "/Background_Girder.asset");
            windowTile = AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder + "/Background_AmberLamp.asset");
            trimTile = AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder + "/Decoration_CyanLight.asset");
            stripeTile = AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder + "/Decoration_WarningStripe.asset");
            whiteSprite = AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder + "/Decoration_White.asset").sprite;
            signs = controller.transform.Find("SIGNS - Sector Labels and Route Arrows");
            checkpoints = controller.transform.Find("CHECKPOINTS - Safe Recovery Decks");
        }

        private static void BuildFlowRoom(int index, float baseY)
        {
            float x = index * FlowRoomPitch;
            var room = FlowRooms[index];
            float nextBase = index + 1 < FlowRooms.Length ? ((index + 1) / 4) * 96f : baseY;
            Solid(x, baseY - 3, FlowRoomPitch, 3);
            Solid(x, baseY + 14, 2, 70);
            Solid(x + FlowRoomWidth, baseY - 3, 2, 59);
            Solid(x + FlowRoomWidth, baseY + 72, 2, nextBase - baseY + 12);
            Solid(x, baseY + 82, FlowRoomWidth + 2, 2);
            Solid(x + 130, nextBase + 82, 14, 2);
            // Alternating end openings make the route physical, even with repeat air jumps.
            Solid(x, baseY + 26, 112, 2);
            Solid(x + 16, baseY + 54, 114, 2);
            if (nextBase > baseY)
                Solid(x + FlowRoomPitch, baseY - 3, 2, nextBase - baseY + 3);

            FlowCheckpoint(x + 7, baseY, (index + 1).ToString("00") + "A / " + room.Name);
            Hook(x + 7, baseY + 12);
            for (int lane = 0; lane < 3; lane++)
                BuildFlowLane(index, lane, x, baseY + lane * FlowLaneHeight, room.Beats[lane]);

            // Right riser: the landing deck leaves a clear vertical hook channel.
            Deck(x + 114, baseY + 28, 7, 2);
            Hook(x + 123, baseY + 12);
            Hook(x + 123, baseY + 24);
            Hook(x + 123, baseY + 36);
            Stick(x + 128, baseY + 7, 0.5f, 14);
            FlowCheckpoint(x + 117.5f, baseY + 28, (index + 1).ToString("00") + "B / RIGHT TURN");
            FlowArrow(new Vector2(x + 125, baseY + 20), Vector2.up);
            FlowArrow(new Vector2(x + 117, baseY + 39), Vector2.left);

            // Left riser follows the second lane, with no open vertical bypass.
            Deck(x + 10, baseY + 56, 6, 2);
            Hook(x + 7, baseY + 40);
            Hook(x + 7, baseY + 52);
            Hook(x + 7, baseY + 64);
            Stick(x + 1.5f, baseY + 36, 0.5f, 15);
            FlowCheckpoint(x + 13, baseY + 56, (index + 1).ToString("00") + "C / LEFT TURN");
            FlowArrow(new Vector2(x + 4, baseY + 48), Vector2.up);
            FlowArrow(new Vector2(x + 16, baseY + 66), Vector2.right);
            Hook(x + 123, baseY + 68);

            // A downward transfer between rooms; chapter ends instead climb to a new level.
            if (nextBase > baseY)
            {
                for (float y = baseY + 68; y <= nextBase + 8; y += 12) Hook(x + 137, y);
                Stick(x + 144, baseY + 62, 0.5f, nextBase - baseY - 62);
                FlowArrow(new Vector2(x + 139, baseY + 78), Vector2.up);
            }
            else
            {
                for (int y = 60; y >= 12; y -= 12) Hook(x + 137, baseY + y);
                FlowArrow(new Vector2(x + 139, baseY + 48), Vector2.down);
            }
            FlowArrow(new Vector2(x + 140, nextBase + 7), Vector2.right);
            BuildFlowRoomBackground(index, x, baseY);
            Sign(new Vector2(x + 19, baseY + 80), (index + 1).ToString("00") + " / " + room.Name,
                "LOWER > RIGHT TURN > MIDDLE < LEFT TURN > UPPER >", 0.12f);
        }

        private static void BuildFlowLane(int roomIndex, int lane, float roomX, float floor, FlowBeat beat)
        {
            bool reverse = lane == 1;
            if (roomIndex == 0 && lane == 1) Danger(roomX + 43, floor, 16, 0.5f);
            else if (roomIndex > 0 || lane > 1) Danger(roomX + 16, floor, 96, 0.5f);

            if (beat == FlowBeat.LowReel)
            {
                Solid(roomX + 22, floor + 18, 88, 8);
                Fill(trim, stripeTile, roomX + 22, floor + 17.5f, 88, 0.5f);
            }
            for (int step = 0; step < 9; step++)
            {
                float logicalX = 18 + step * 11;
                float x = roomX + (reverse ? FlowRoomWidth - logicalX : logicalX);
                float height = FlowHookHeight(beat, step);
                if (step % 3 == 1 && (beat != FlowBeat.Sprint || step == 4))
                    Deck(x - 4, floor + 2, 8, 1.5f);

                if (beat == FlowBeat.Weave)
                {
                    if (step == 2 || step == 6) Solid(x - 1, floor, 2, 8);
                    if (step == 4 || step == 8) Solid(x - 1, floor + 16, 2, 10);
                }
                else if (beat == FlowBeat.WallKick && (step == 1 || step == 4 || step == 7))
                {
                    Solid(x - 1.5f, floor, 3, 10);
                    Stick(x + (reverse ? 1 : -1.5f), floor + 3, 0.5f, 6);
                }
                else if (beat == FlowBeat.Teeth && (step == 2 || step == 5 || step == 8))
                {
                    Solid(x - 1, floor, 2, 6);
                    Danger(x - 1, floor + 6, 2, 0.5f);
                }
                else if (beat == FlowBeat.DropCatch && (step == 2 || step == 7))
                {
                    Deck(x - 3, floor + (step == 2 ? 6 : 3), 6, 2);
                }
                else if (beat == FlowBeat.Sprint && step == 3)
                {
                    Solid(x - 1, floor, 2, 4);
                    Stick(x - 1, floor + 3.5f, 2, 0.5f);
                }

                Hook(x, floor + height);
                if (step == 1 || step == 5)
                    FlowArrow(new Vector2(x, floor + height - 3),
                        reverse ? Vector2.left : Vector2.right);
            }
            Hook(roomX + (reverse ? 17 : 113), floor + 13);
            Sign(new Vector2(roomX + 22, floor + 24), FlowBeatTitle(beat),
                lane == 0 ? "LINE 1 / RIGHT >" : lane == 1 ? "LINE 2 / < LEFT" : "LINE 3 / RIGHT >",
                0.085f);
        }

        private static float FlowHookHeight(FlowBeat beat, int step)
        {
            switch (beat)
            {
                case FlowBeat.Crest: return new[] { 10, 12, 15, 18, 19, 18, 15, 12, 12 }[step];
                case FlowBeat.Weave: return new[] { 11, 13, 18, 13, 10, 13, 18, 13, 10 }[step];
                case FlowBeat.WallKick: return new[] { 12, 16, 12, 16, 16, 12, 16, 16, 14 }[step];
                case FlowBeat.LowReel: return new[] { 10, 10, 11, 10, 12, 10, 11, 10, 12 }[step];
                case FlowBeat.DropCatch: return new[] { 18, 17, 15, 12, 9, 9, 12, 15, 14 }[step];
                case FlowBeat.Teeth: return new[] { 12, 15, 12, 15, 12, 15, 12, 15, 14 }[step];
                case FlowBeat.Sprint: return new[] { 12, 15, 17, 15, 12, 14, 17, 15, 14 }[step];
                default: return new[] { 12, 14, 16, 16, 14, 12, 14, 16, 14 }[step];
            }
        }

        private static string FlowBeatTitle(FlowBeat beat)
        {
            switch (beat)
            {
                case FlowBeat.Crest: return "HIGH RELEASE";
                case FlowBeat.Weave: return "OVER / UNDER";
                case FlowBeat.WallKick: return "WALL TRANSFER";
                case FlowBeat.LowReel: return "SHORT ROPE";
                case FlowBeat.DropCatch: return "DROP AND CATCH";
                case FlowBeat.Teeth: return "CLEAR THE TEETH";
                case FlowBeat.Sprint: return "CONTINUOUS CHAIN";
                default: return "LINK TO LINK";
            }
        }

        private static void FlowCheckpoint(float x, float y, string title)
        {
            Checkpoint(x, y, title);
            var trigger = checkpoints.GetChild(checkpoints.childCount - 1).GetComponent<BoxCollider2D>();
            // Catch a player passing overhead; landing is optional, the respawn deck is not.
            trigger.size = new Vector2(12, 12);
            trigger.offset = new Vector2(0, 6);
        }

        private static void FlowArrow(Vector2 position, Vector2 direction)
        {
            var side = new Vector2(-direction.y, direction.x);
            for (int index = 0; index < 3; index++)
            {
                var segment = RectSprite(signs, "Flow Route Arrow", position + direction * index * 0.45f,
                    new Vector2(0.5f, 0.15f), Amber, -3);
                segment.transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
            }
            for (int sign = -1; sign <= 1; sign += 2)
            {
                var head = RectSprite(signs, "Flow Arrow Head", position + direction * 1.1f + side * sign * 0.2f,
                    new Vector2(0.6f, 0.15f), Amber, -3);
                head.transform.rotation = Quaternion.Euler(0, 0,
                    Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - sign * 45f);
            }
        }

        private static void BuildFlowRoomBackground(int index, float x, float baseY)
        {
            var palette = new[]
            {
                new Color32(32, 55, 66, 255), new Color32(49, 56, 59, 255),
                new Color32(65, 42, 39, 255), new Color32(31, 53, 67, 255)
            };
            var accent = palette[index / 4];
            // Sparse silhouettes and structural strips avoid giant filled background Tilemaps.
            for (int column = 0; column < 4; column++)
            {
                float columnX = x + 22 + column * 28;
                Fill(back, backTile, columnX, baseY - 8, 5, 86);
                Fill(girders, girderTile, columnX + 2, baseY + 4, 0.5f, 72);
                for (int row = 0; row < 3; row++)
                {
                    Fill(windows, windowTile, columnX + 1, baseY + 7 + row * 28, 0.5f, 3);
                    RectSprite(signs, "Chapter Structural Panel",
                        new Vector2(columnX + 10, baseY + 9 + row * 28),
                        new Vector2(12 + (index % 3) * 2, 5), accent, -46);
                }
            }
            for (int row = 0; row < 3; row++)
                Fill(girders, girderTile, x + 15, baseY + 8 + row * 28, 98, 0.5f);
            for (int stripe = 0; stripe < 6; stripe++)
                Fill(trim, stripeTile, x + 18 + stripe * 18, baseY + 82, 4, 0.5f);
        }

        private static void WriteFlowDesign(string backup)
        {
            var document = new StringBuilder();
            document.AppendLine("# Iron Foundry / Flow Campaign");
            document.AppendLine();
            document.AppendLine("Duration target: 10-15 minutes for a first complete run.");
            document.AppendLine("This is a design budget, NOT a measured playtest result or a minimum-time gate.");
            document.AppendLine("No forced waiting, locked timers, or extra deaths are used to create length.");
            document.AppendLine();
            document.AppendLine("- 4 chapters, 16 rooms, 48 traversal lines.");
            document.AppendLine("- 8 beat types, combined in authored three-beat room sequences.");
            document.AppendLine("- Normal hook spacing is 11 world units; riser spacing is 12.");
            document.AppendLine("- Alternating steel separators require all three lines even with attack-jump refills.");
            document.AppendLine("- 49 pass-through checkpoint zones, supported respawn decks, 1 final exit.");
            document.AppendLine("- Cyan solid surfaces, cyan pass-through hooks, steel and hazards remain separate Tilemaps.");
            document.AppendLine("- Runtime HUD shows the room, line, hint, elapsed time and first-run target.");
            document.AppendLine("- Existing movement, swing, spear assistance and attack-jump rules are unchanged.");
            document.AppendLine();
            document.AppendLine("| Room | Route | Planned seconds |");
            document.AppendLine("| --- | --- | ---: |");
            for (int index = 0; index < FlowRooms.Length; index++)
                document.AppendLine("| " + (index + 1) + " | " + FlowRooms[index].Name + " | " + FlowRooms[index].Seconds + " |");
            document.AppendLine();
            document.AppendLine("Total room budget: " + FlowRooms.Sum(room => room.Seconds) + " seconds (including transfers).");
            document.AppendLine("Timing assumptions include aiming, changing elevation and occasional safe-deck pauses.");
            document.AppendLine("An experienced player can be faster; unfamiliar players can be slower.");
            document.AppendLine("Next calibration: time an ordinary full run; adjust individual rooms, not artificial delays.");
            document.AppendLine();
            document.AppendLine("Previous scene backup: " + backup);
            Directory.CreateDirectory("output/IronFoundry");
            File.WriteAllText("output/IronFoundry/flow-campaign-design.md", document.ToString());
        }
    }
}
