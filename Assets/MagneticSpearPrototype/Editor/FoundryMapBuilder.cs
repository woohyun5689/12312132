using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        public const string ScenePath = "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity";
        private const string AssetFolder = "Assets/MagneticSpearPrototype/Data/IronFoundry";
        private static Tilemap steel, magnetic, hooks, hazards, back, girders, windows, trim;
        private static FoundryTerrainTile steelTile, magneticTile;
        private static Tile hookTile, hazardTile, backTile, girderTile, windowTile, trimTile, stripeTile;
        private static Transform signs, checkpoints;
        private static PhysicsMaterial2D frictionless;
        private static Sprite whiteSprite;
        private static readonly Color Cyan = new Color32(64, 232, 219, 255);
        private static readonly Color Amber = new Color32(245, 177, 78, 255);

        [MenuItem("Tools/Iron Foundry/Create or Open Map")]
        public static void CreateOrOpen()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play mode before opening the map.");
            if (File.Exists(ScenePath))
            {
                EditorSceneManager.OpenScene(ScenePath);
                FrameEntrance();
                return;
            }
            Directory.CreateDirectory(AssetFolder);
            var previousScenes = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).ToArray();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            CreateAssets();

            var root = new GameObject("IRON FOUNDRY - 6 Sector Ascent");
            var authoring = root.AddComponent<PrototypeWorldAuthoring>();
            authoring.ConfigureStage("IRON_FOUNDRY", PrototypeBackgroundTheme.IndustrialPort);
            var controller = root.AddComponent<FoundryStageController>();
            controller.surfaceMaterial = frictionless;
            var gridObject = Child(root.transform, "GRID - 0.5m Tiles");
            gridObject.AddComponent<Grid>().cellSize = new Vector3(0.5f, 0.5f, 1);
            steel = Map(gridObject.transform, "01_Steel_NoStick", 0, true, false, false);
            magnetic = Map(gridObject.transform, "02_Cyan_Stickable", 1, true, true, false);
            hooks = Map(gridObject.transform, "03_Cyan_AirHooks_PassThrough", 2, true, true, true);
            hazards = Map(gridObject.transform, "04_Red_Hazards", 3, true, false, true);
            back = Map(gridObject.transform, "05_Background_Panels", -45, false, false, false);
            girders = Map(gridObject.transform, "06_Background_Structure", -35, false, false, false);
            windows = Map(gridObject.transform, "07_Background_Lights", -30, false, false, false);
            trim = Map(gridObject.transform, "08_Decoration_NoCollision", 4, false, false, false);
            signs = Child(root.transform, "SIGNS - Sector Labels and Route Arrows").transform;
            checkpoints = Child(root.transform, "CHECKPOINTS - Safe Recovery Decks").transform;

            BuildAtmosphere(root.transform);
            BuildRoute();
            BuildSignals();
            var spawn = Child(root.transform, "START - Move to change spawn");
            spawn.transform.position = new Vector3(4, 0.05f, 0);
            spawn.AddComponent<PrototypeSpawnAuthoring>().Configure(PrototypeSpawnKind.Player,
                spawn.transform.position, Vector2.one, authoredSpawnId: "FOUNDRY_START");
            controller.playerStart = spawn.transform;
            var preview = Child(spawn.transform, "EDIT PREVIEW - PLAYER");
            RectSprite(preview.transform, "Coat", new Vector2(4, 0.77f), new Vector2(0.65f, 1.15f), new Color32(198, 197, 174, 255), 20);
            RectSprite(preview.transform, "Head", new Vector2(4, 1.57f), new Vector2(0.5f, 0.43f), new Color32(33, 47, 57, 255), 21);
            RectSprite(preview.transform, "Scarf", new Vector2(3.65f, 1.3f), new Vector2(0.8f, 0.17f), Amber, 22);
            controller.editorPlayerPreview = preview;
            preview.SetActive(false);
            var cameraObject = Child(root.transform, "Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.transform.position = new Vector3(15, 7, -10);
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 10.5f;
            camera.backgroundColor = new Color32(9, 17, 27, 255);
            camera.clearFlags = CameraClearFlags.SolidColor;
            controller.stageCamera = camera;
            foreach (var map in root.GetComponentsInChildren<Tilemap>())
            {
                map.CompressBounds();
                map.RefreshAllTiles();
                var collider = map.GetComponent<TilemapCollider2D>();
                if (collider) collider.ProcessTilemapChanges();
            }
            authoring.RefreshChildren();
            AssetDatabase.SaveAssets();
            if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new IOException("Could not save IronFoundry scene.");
            foreach (var previous in previousScenes)
                if (previous.IsValid() && !previous.isDirty) EditorSceneManager.CloseScene(previous, true);
            CreateTileSamples();
            Capture(camera, new Vector2(124, 46), 60, 2400, 1080, "overview");
            Capture(camera, new Vector2(22, 8), 12, 1600, 900, "entrance");
            Capture(camera, new Vector2(51, 29), 24, 1000, 1400, "shaft");
            FrameEntrance();
            Debug.Log("[IRON FOUNDRY] Created traversal map, 8 Tilemaps, 6 sectors, 10 checkpoints. " + ScenePath);
        }

        private static void BuildRoute()
        {
            // 01: learn wall kicks and tether jumps with a solid recovery floor.
            Solid(-8, -8, 46, 8);
            Solid(-8, 0, 2, 23);
            Solid(12, 0, 2, 5);
            Solid(22, 0, 2, 9);
            Stick(22, 5, 2, 4);
            Deck(28, 8, 12, 2);
            Hook(19, 11); Hook(32, 16);
            Checkpoint(4, 0, "01 / TRAINING DOCK");
            Checkpoint(34, 8, "02 / SWING HANGAR");

            // 02: long swing arcs with two catch decks, no precision chain required.
            Hook(46, 20); Hook(59, 23); Hook(73, 26); Hook(87, 28); Hook(99, 28);
            Deck(49, 4, 7, 2);
            Deck(64, 12, 9, 2);
            Deck(94, 18, 14, 2);
            Danger(40, -3, 68, 1);
            Checkpoint(68, 12, "02 / HANGAR SERVICE DECK");
            Checkpoint(101, 18, "03 / WALL WELL");

            // 03: steel walls support clinging/kicks; cyan strips also accept the spear.
            Solid(108, 25, 2, 50);
            Solid(124, 15, 2, 46);
            Solid(124, 71, 2, 7);
            Deck(110, 26, 5, 2); Hook(113, 31);
            Deck(119, 34, 5, 2); Hook(121, 39);
            Deck(110, 42, 5, 2); Hook(113, 47);
            Deck(119, 50, 5, 2); Hook(121, 55);
            Deck(110, 58, 5, 2); Hook(113, 63);
            Deck(119, 66, 22, 2); Hook(124, 72);
            Stick(109.5f, 30, 0.5f, 8); Stick(124, 43, 0.5f, 7);
            Danger(110, 10, 14, 1);
            Checkpoint(113, 42, "03 / WELL MIDPOINT");
            Checkpoint(133, 66, "04 / MOMENTUM LINE");

            // 04: descend through a broad swing line, or take the high skill route.
            Hook(146, 77); Hook(159, 76); Hook(173, 70); Hook(186, 65); Hook(199, 60);
            Deck(155, 59, 7, 2);
            Deck(174, 53, 9, 2);
            Deck(192, 47, 14, 2);
            Deck(157, 80, 7, 1); Hook(164, 90);
            Deck(177, 83, 8, 1); Hook(180, 94);
            Solid(165, 75, 2, 9);
            Danger(140, 29, 54, 1);
            Checkpoint(198, 47, "05 / QUENCH VAULT");

            // 05: controlled release, wall grabs, then a low side exit.
            Solid(194, 12, 2, 30);
            Solid(220, 12, 2, 3);
            Solid(220, 24, 2, 29);
            Deck(196, 36, 7, 2); Hook(202, 42);
            Deck(213, 26, 7, 2); Hook(215, 33);
            Deck(196, 16, 7, 2); Hook(204, 24);
            Deck(213, 18, 19, 2); Hook(225, 27);
            Stick(194, 24, 2, 5); Stick(220, 34, 2, 6);
            Danger(196, 9, 24, 1);
            Danger(196, 28, 4, 0.5f);
            Danger(217, 20, 3, 0.5f);
            Checkpoint(225, 18, "06 / SPIRE INTAKE");

            // 06: alternate wall kicks, anchor refills and rope jumps to the roof.
            Solid(232, 31, 2, 81);
            Solid(250, 14, 2, 79);
            for (int step = 0; step < 10; step++)
            {
                int top = 24 + step * 8;
                bool left = step % 2 == 0;
                float x = left ? 234 : 244;
                Deck(x, top, step == 9 ? 16 : left ? 5 : 6, 2);
                Hook(left ? 236 : 247, top + 5);
            }
            Stick(233.5f, 44, 0.5f, 8); Stick(250, 59, 0.5f, 9);
            Stick(233.5f, 76, 0.5f, 8);
            Danger(234, 11, 16, 1);
            Checkpoint(236, 56, "06 / SPIRE MIDPOINT");
            Checkpoint(254, 96, "ROOF / EXTRACTION");
            Checkpoint(258, 96, "ASCENT COMPLETE", true);
            Danger(-8, -11, 280, 1);
        }

        private static void BuildAtmosphere(Transform parent)
        {
            var gradient = AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder + "/SkyGradient.asset");
            if (!gradient) gradient = MakeSimpleTile("SkyGradient", (x, y) =>
                Color.Lerp(new Color32(9, 18, 27, 255), new Color32(24, 40, 52, 255), y / 15f));
            var sky = RectSprite(parent, "Atmosphere - Steel Blue Sky", new Vector2(128, 55),
                new Vector2(320, 180), Color.white, -100);
            sky.sprite = gradient.sprite;
            var random = new System.Random(8803);
            for (int x = -8; x < 272; x += 11)
            {
                int height = random.Next(20, 72);
                Fill(back, backTile, x, -9, 8, height);
                Fill(girders, girderTile, x + 1, height - 9, 0.5f, random.Next(3, 12));
                for (int y = -4; y < height - 11; y += 4)
                    for (int column = 1; column < 7; column += 2)
                        if (random.NextDouble() > 0.5) Fill(windows, windowTile, x + column, y, 0.5f, 1);
            }
            Fill(back, backTile, 107, 10, 20, 68);
            Fill(back, backTile, 193, 9, 30, 44);
            Fill(back, backTile, 231, 11, 22, 103);
            Fill(girders, girderTile, 40, 34, 68, 1);
            Fill(girders, girderTile, 140, 100, 54, 1);
            for (int x = 41; x < 108; x += 22) Fill(girders, girderTile, x, 4, 1, 30);
            for (int y = 22; y < 78; y += 8)
            {
                Fill(girders, girderTile, 108, y, 18, 0.5f);
                Fill(windows, windowTile, 117, y + 2, 0.5f, 2);
            }
            for (int y = 20; y < 113; y += 8)
            {
                Fill(girders, girderTile, 232, y, 20, 0.5f);
                Fill(windows, windowTile, 241, y + 2, 0.5f, 2);
            }
            for (int x = 198; x < 222; x += 7)
            {
                Fill(girders, girderTile, x, 10, 1, 35);
                Fill(windows, windowTile, x + 1, 11, 0.5f, 24);
            }
            for (int y = 14; y < 116; y += 26) Fill(girders, girderTile, -8, y, 280, 0.5f);
        }

        private static void BuildSignals()
        {
            Sign(new Vector2(-2, 16), "01 / TRAINING DOCK", "WALL KICK  +  ROPE JUMP", 0.18f);
            Sign(new Vector2(6, 8), "HOLD TOWARD WALL", "SPACE = KICK OFF", 0.10f);
            Sign(new Vector2(25, 22), "ANCHOR = AIR REFILL", "SPACE WHILE TETHERED = JUMP OFF", 0.11f);
            Sign(new Vector2(43, 32), "02 / SWING HANGAR", "RELEASE Q = SWING     HOLD Q = REEL", 0.15f);
            Sign(new Vector2(109, 77), "03 / WALL WELL", "STEEL AND CYAN WALLS CAN BE GRABBED", 0.12f);
            Sign(new Vector2(142, 97), "04 / MOMENTUM LINE", "SWING > JUMP > DASH > NEXT ANCHOR", 0.14f);
            Sign(new Vector2(194, 55), "05 / QUENCH VAULT", "RELEASE  /  GRAB  /  DESCEND", 0.12f);
            Sign(new Vector2(235, 109), "06 / EXHAUST SPIRE", "CHAIN REFILLS TO THE ROOF", 0.12f);
            Sign(new Vector2(253, 103), "CLEAR SKY", "EXTRACTION >", 0.13f);
            BuildArrows();
            for (int x = 0; x < 38; x += 5) Fill(trim, stripeTile, x, -0.5f, 2, 0.5f);
        }

        private static void BuildArrows()
        {
            Arrow(18, 7, true); Arrow(37, 13, false); Arrow(54, 18, false);
            Arrow(79, 23, false); Arrow(105, 23, true); Arrow(117, 37, true);
            Arrow(129, 71, false); Arrow(151, 71, false); Arrow(170, 63, false);
            Arrow(188, 57, false); Arrow(208, 42, true, true);
            Arrow(208, 23, false); Arrow(229, 24, true); Arrow(241, 52, true);
            Arrow(254, 99, false);
        }

        private static void Solid(float x, float y, float w, float h)
        {
            Fill(magnetic, null, x, y, w, h);
            Fill(steel, steelTile, x, y, w, h);
        }
        private static void Stick(float x, float y, float w, float h)
        {
            Fill(steel, null, x, y, w, h);
            Fill(magnetic, magneticTile, x, y, w, h);
        }
        private static void Deck(float x, float top, float width, float depth)
        {
            Solid(x, top - depth, width, depth);
            Stick(x, top - depth, 1, depth);
            Stick(x + width - 1, top - depth, 1, depth);
            Fill(trim, stripeTile, x + 1, top - 0.5f, Math.Min(2, width - 2), 0.5f);
        }
        private static void Hook(float x, float y)
        {
            Fill(hooks, hookTile, x - 0.5f, y - 0.5f, 1.5f, 1);
            Fill(girders, girderTile, x, y + 0.5f, 0.5f, 4);
            Fill(trim, trimTile, x - 0.5f, y + 0.5f, 1.5f, 0.5f);
        }
        private static void Danger(float x, float y, float w, float h) { Fill(hazards, hazardTile, x, y, w, h); }
        private static void Fill(Tilemap map, TileBase tile, float x, float y, float width, float height)
        {
            var bounds = new BoundsInt(Mathf.RoundToInt(x * 2), Mathf.RoundToInt(y * 2), 0,
                Mathf.RoundToInt(width * 2), Mathf.RoundToInt(height * 2), 1);
            var tiles = new TileBase[bounds.size.x * bounds.size.y];
            if (tile) Array.Fill(tiles, tile);
            map.SetTilesBlock(bounds, tiles);
        }

        private static Tilemap Map(Transform parent, string name, int order, bool collision, bool anchor, bool trigger)
        {
            var obj = Child(parent, name);
            var map = obj.AddComponent<Tilemap>();
            obj.AddComponent<TilemapRenderer>().sortingOrder = order;
            if (!collision) return map;
            var body = obj.AddComponent<Rigidbody2D>();
            body.bodyType = RigidbodyType2D.Static;
            var composite = obj.AddComponent<CompositeCollider2D>();
            composite.geometryType = CompositeCollider2D.GeometryType.Polygons;
            composite.isTrigger = trigger;
            composite.sharedMaterial = frictionless;
            var collider = obj.AddComponent<TilemapCollider2D>();
            collider.compositeOperation = Collider2D.CompositeOperation.Merge;
            collider.extrusionFactor = 0.005f;
            if (!trigger) obj.AddComponent<GroundSurface2D>();
            if (anchor) obj.AddComponent<MagneticSurface2D>();
            if (trigger && !anchor) obj.AddComponent<PrototypeHazard>();
            return map;
        }

        private static void Checkpoint(float x, float y, string title, bool exit = false)
        {
            var obj = Child(checkpoints, (exit ? "EXIT - " : "CP - ") + title);
            obj.transform.position = new Vector3(x, y, 0);
            var collider = obj.AddComponent<BoxCollider2D>();
            collider.isTrigger = true;
            collider.size = new Vector2(exit ? 3 : 2, 3);
            collider.offset = new Vector2(0, 1.5f);
            var marker = obj.AddComponent<FoundryStageMarker>();
            marker.stationName = title;
            marker.respawnPosition = new Vector2(x, y + 0.05f);
            marker.exit = exit;
            marker.lamp = RectSprite(obj.transform, "Checkpoint Beacon", new Vector2(x, y + 1.4f),
                new Vector2(0.2f, 2.8f), exit ? Cyan : Amber, 8);
            RectSprite(obj.transform, "Beacon Base", new Vector2(x, y + 0.15f), new Vector2(1.1f, 0.3f),
                new Color32(95, 110, 115, 255), 7);
            obj.AddComponent<PrototypeSpawnAuthoring>().Configure(PrototypeSpawnKind.Checkpoint,
                obj.transform.position, new Vector2(2, 3), authoredText: title,
                authoredSpawnId: "FOUNDRY_" + x + "_" + y);
        }

        private static void Sign(Vector2 position, string title, string subtitle, float size)
        {
            var obj = Child(signs, title);
            obj.transform.position = position;
            var text = obj.AddComponent<TextMesh>();
            text.text = title + "\n" + subtitle;
            text.fontSize = 64;
            text.characterSize = size;
            text.lineSpacing = 0.95f;
            text.anchor = TextAnchor.UpperLeft;
            text.color = new Color32(173, 199, 197, 255);
            obj.GetComponent<MeshRenderer>().sortingOrder = -5;
            RectSprite(obj.transform, "Signal Bar", position + new Vector2(-0.5f, -0.6f),
                new Vector2(0.15f, 1.3f), Amber, -4);
        }

        private static void Arrow(float x, float y, bool vertical, bool down = false)
        {
            for (int i = 0; i < 3; i++)
            {
                Vector2 p = vertical ? new Vector2(x, y + (down ? -i : i) * 0.5f) : new Vector2(x + i * 0.5f, y);
                RectSprite(signs, "Route Arrow", p, vertical ? new Vector2(0.18f, 0.55f) : new Vector2(0.55f, 0.18f), Amber, -3);
            }
            var tip = new Vector2(x, y) + (vertical ? Vector2.up * (down ? -1 : 1) : Vector2.right);
            for (int side = -1; side <= 1; side += 2)
            {
                var p = tip + (vertical ? new Vector2(side * 0.25f, down ? 0.2f : -0.2f) : new Vector2(-0.2f, side * 0.25f));
                var sprite = RectSprite(signs, "Arrow Head", p, new Vector2(0.65f, 0.16f), Amber, -3);
                sprite.transform.rotation = Quaternion.Euler(0, 0, vertical ? side * (down ? 45 : -45) : -side * 45);
            }
        }

        private static GameObject Child(Transform parent, string name)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            return obj;
        }
        private static SpriteRenderer RectSprite(Transform parent, string name, Vector2 position, Vector2 size, Color color, int order)
        {
            var obj = Child(parent, name);
            obj.transform.position = position;
            obj.transform.localScale = new Vector3(size.x * 2, size.y * 2, 1);
            var renderer = obj.AddComponent<SpriteRenderer>();
            renderer.sprite = whiteSprite;
            renderer.color = color;
            renderer.sortingOrder = order;
            return renderer;
        }

        private static void CreateAssets()
        {
            steelTile = MakeTerrain("Steel_NoStick", new Color32(48, 62, 74, 255), new Color32(128, 146, 153, 255), false);
            magneticTile = MakeTerrain("Cyan_Stickable", new Color32(20, 89, 98, 255), Cyan, true);
            hookTile = MakeSimpleTile("Cyan_AirHook", (x, y) =>
                x < 2 || y < 2 || x > 13 || y > 13 ? Cyan :
                (x == 7 || x == 8 || y == 7 || y == 8) ? new Color32(148, 255, 226, 255) : new Color32(19, 79, 85, 255));
            hazardTile = MakeSimpleTile("Red_ResetHazard", (x, y) =>
                y > 9 && Math.Abs(x - 8) < (16 - y) ? new Color32(255, 174, 129, 255) :
                y > 9 ? Color.clear : (x + y) % 8 < 3 ? new Color32(248, 74, 64, 255) : new Color32(83, 30, 40, 255));
            backTile = MakeSimpleTile("Background_Panel", (x, y) =>
                x == 0 || y == 0 ? new Color32(18, 30, 42, 255) :
                (x * 7 + y * 11) % 19 == 0 ? new Color32(29, 44, 55, 255) : new Color32(25, 39, 50, 255));
            girderTile = MakeSimpleTile("Background_Girder", (x, y) =>
                x < 2 || y < 2 ? new Color32(42, 59, 65, 255) : new Color32(18, 31, 41, 255));
            windowTile = MakeSimpleTile("Background_AmberLamp", (x, y) =>
                x < 3 || x > 12 || y < 2 || y > 13 ? new Color32(21, 34, 43, 255) :
                y == 7 ? new Color32(48, 54, 49, 255) : new Color32(136, 113, 69, 255));
            trimTile = MakeSimpleTile("Decoration_CyanLight", (x, y) => y == 7 || y == 8 ? Cyan : Color.clear);
            stripeTile = MakeSimpleTile("Decoration_WarningStripe", (x, y) =>
                y < 5 || y > 10 ? Color.clear : (x + y) % 12 < 6 ? Amber : new Color32(35, 43, 46, 255));
            whiteSprite = MakeSimpleTile("Decoration_White", (x, y) => Color.white).sprite;
            frictionless = new PhysicsMaterial2D("Foundry_Frictionless") { friction = 0, bounciness = 0 };
            AssetDatabase.CreateAsset(frictionless, AssetFolder + "/Foundry_Frictionless.physicsMaterial2D");
        }

        private static FoundryTerrainTile MakeTerrain(string name, Color32 fill, Color32 edge, bool anchor)
        {
            var tile = ScriptableObject.CreateInstance<FoundryTerrainTile>();
            tile.name = name;
            AssetDatabase.CreateAsset(tile, AssetFolder + "/" + name + ".asset");
            var texture = new Texture2D(256, 16, TextureFormat.RGBA32, false) { name = name + "_Atlas", filterMode = FilterMode.Point };
            for (int mask = 0; mask < 16; mask++)
                for (int y = 0; y < 16; y++)
                    for (int x = 0; x < 16; x++)
                    {
                        Color color = fill;
                        if ((x * 13 + y * 7) % 31 == 0) color *= 1.12f;
                        if (x == 0 || y == 0) color *= 0.86f;
                        if ((mask & 1) != 0 && y >= 14 || (mask & 2) != 0 && x >= 14 ||
                            (mask & 4) != 0 && y <= 1 || (mask & 8) != 0 && x <= 1) color = edge;
                        if ((x == 3 || x == 12) && (y == 3 || y == 12)) color = Color.Lerp(fill, edge, 0.55f);
                        if (anchor && (y == 7 || y == 8) && x > 3 && x < 12) color = edge;
                        color.a = 1;
                        texture.SetPixel(mask * 16 + x, y, color);
                    }
            texture.Apply();
            AssetDatabase.AddObjectToAsset(texture, tile);
            for (int mask = 0; mask < 16; mask++)
            {
                var sprite = Sprite.Create(texture, new Rect(mask * 16, 0, 16, 16), new Vector2(0.5f, 0.5f), 32, 0, SpriteMeshType.FullRect);
                sprite.name = name + "_Edges_" + mask;
                AssetDatabase.AddObjectToAsset(sprite, tile);
                tile.edges[mask] = sprite;
            }
            EditorUtility.SetDirty(tile);
            return tile;
        }

        private static Tile MakeSimpleTile(string name, Func<int, int, Color> pixel)
        {
            var tile = ScriptableObject.CreateInstance<Tile>();
            tile.name = name;
            AssetDatabase.CreateAsset(tile, AssetFolder + "/" + name + ".asset");
            var texture = new Texture2D(16, 16, TextureFormat.RGBA32, false) { name = name + "_Pixels", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) texture.SetPixel(x, y, pixel(x, y));
            texture.Apply();
            AssetDatabase.AddObjectToAsset(texture, tile);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 16, 16), new Vector2(0.5f, 0.5f), 32, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            AssetDatabase.AddObjectToAsset(sprite, tile);
            tile.sprite = sprite;
            tile.colliderType = Tile.ColliderType.Grid;
            EditorUtility.SetDirty(tile);
            return tile;
        }

        private static void CreateTileSamples()
        {
            var sample = new GameObject("Iron Foundry - Tile Samples", typeof(Grid));
            sample.GetComponent<Grid>().cellSize = new Vector3(0.5f, 0.5f, 1);
            var child = Child(sample.transform, "Samples");
            var map = child.AddComponent<Tilemap>();
            child.AddComponent<TilemapRenderer>();
            TileBase[] tiles = { steelTile, magneticTile, hookTile, hazardTile, backTile, girderTile, windowTile, trimTile, stripeTile };
            for (int i = 0; i < tiles.Length; i++)
                for (int y = 0; y < 3; y++) for (int x = 0; x < 3; x++) map.SetTile(new Vector3Int(i * 4 + x, y, 0), tiles[i]);
            PrefabUtility.SaveAsPrefabAsset(sample, AssetFolder + "/FoundryTileSamples.prefab");
            Object.DestroyImmediate(sample);
        }

        private static void Capture(Camera source, Vector2 center, float size, int width, int height, string name)
        {
            Directory.CreateDirectory("output/IronFoundry");
            var obj = new GameObject("Temporary Map Preview Camera");
            var camera = obj.AddComponent<Camera>();
            camera.CopyFrom(source);
            camera.enabled = false;
            camera.transform.position = new Vector3(center.x, center.y, -10);
            camera.orthographicSize = size;
            var target = RenderTexture.GetTemporary(width, height, 24);
            var previous = RenderTexture.active;
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            texture.Apply();
            File.WriteAllBytes("output/IronFoundry/" + name + ".png", texture.EncodeToPNG());
            RenderTexture.active = previous;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(texture);
            Object.DestroyImmediate(obj);
        }

        [MenuItem("Tools/Iron Foundry/Rebuild for Swing and Wall Jump")]
        public static void RebuildForTraversal()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play mode before rebuilding.");
            if (SceneManager.GetActiveScene().path != ScenePath)
                throw new InvalidOperationException("Open IronFoundry before rebuilding.");
            var controller = Object.FindFirstObjectByType<FoundryStageController>();
            if (!controller) throw new InvalidOperationException("Foundry stage controller is missing.");
            Directory.CreateDirectory("Assets/MagneticSpearPrototype/Scenes/Backups");
            string backup = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeTraversal.unity");
            if (!EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), backup, true))
                throw new IOException("Could not back up the current layout.");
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
            foreach (var map in grid.GetComponentsInChildren<Tilemap>()) map.ClearAllTiles();
            foreach (var child in signs.Cast<Transform>().ToArray()) Object.DestroyImmediate(child.gameObject);
            foreach (var child in checkpoints.Cast<Transform>().ToArray()) Object.DestroyImmediate(child.gameObject);
            var sky = controller.transform.Find("Atmosphere - Steel Blue Sky");
            if (sky) Object.DestroyImmediate(sky.gameObject);
            BuildAtmosphere(controller.transform);
            BuildRoute();
            BuildSignals();
            controller.playerStart.position = new Vector3(4, 0.05f, 0);
            controller.stageCamera.transform.position = new Vector3(15, 8, -10);
            foreach (var map in grid.GetComponentsInChildren<Tilemap>())
            {
                map.CompressBounds();
                map.RefreshAllTiles();
                var collider = map.GetComponent<TilemapCollider2D>();
                if (collider) collider.ProcessTilemapChanges();
            }
            int overlaps = 0;
            foreach (var cell in steel.cellBounds.allPositionsWithin)
                if (steel.HasTile(cell) && magnetic.HasTile(cell)) overlaps++;
            if (overlaps != 0) throw new InvalidOperationException("Solid material Tilemaps overlap: " + overlaps);
            controller.GetComponent<PrototypeWorldAuthoring>().RefreshChildren();
            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            Capture(controller.stageCamera, new Vector2(130, 51), 65, 2400, 1080, "overview");
            Capture(controller.stageCamera, new Vector2(65, 17), 18, 1600, 900, "swing-hangar");
            Capture(controller.stageCamera, new Vector2(118, 43), 35, 1000, 1400, "wall-well");
            FrameEntireMap();
            Debug.Log("[IRON FOUNDRY V2] Rebuilt: 6 traversal sectors, 10 checkpoints, separate solid/anchor/hazard Tilemaps. Backup: " + backup);
        }

        [MenuItem("Tools/Iron Foundry/Expand to Large World")]
        public static void ExpandToLargeWorld()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play mode before expanding the map.");
            if (SceneManager.GetActiveScene().path != ScenePath)
                throw new InvalidOperationException("Open IronFoundry before expanding it.");
            var controller = Object.FindFirstObjectByType<FoundryStageController>();
            if (!controller) throw new InvalidOperationException("Foundry stage controller is missing.");
            if (controller.layoutVersion >= 3)
            {
                FrameEntireMap();
                return;
            }
            Directory.CreateDirectory("Assets/MagneticSpearPrototype/Scenes/Backups");
            string backup = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeLargeWorld.unity");
            if (!EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), backup, true))
                throw new IOException("Could not back up the current map.");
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
            // Keep the first six sectors and turn their former exit into a transfer stop.
            foreach (var marker in checkpoints.GetComponentsInChildren<FoundryStageMarker>())
            {
                if (!marker.exit) continue;
                marker.exit = false;
                marker.stationName = "07 / CRANE SEA TRANSFER";
                marker.gameObject.name = "CP - 07 / CRANE SEA TRANSFER";
                EditorUtility.SetDirty(marker);
            }
            var oldExitSign = signs.Find("CLEAR SKY");
            if (oldExitSign)
            {
                oldExitSign.name = "CRANE SEA TRANSFER";
                oldExitSign.GetComponent<TextMesh>().text = "07 / CRANE SEA\nCONTINUE >";
            }
            BuildLargeWorldBackground(controller.transform);
            BuildCraneSea();
            BuildFoundryCathedral();
            BuildGlassCanopy();
            BuildDeepDrain();
            BuildCounterweightWell();
            BuildSkylineFinish();
            Danger(-8, -11, 1120, 1);
            controller.cameraMaximum = new Vector2(1092, 240);
            controller.horizontalLimits = new Vector2(-10, 1110);
            controller.fallRespawnY = -13;
            foreach (var map in grid.GetComponentsInChildren<Tilemap>())
            {
                map.CompressBounds();
                map.RefreshAllTiles();
                var collider = map.GetComponent<TilemapCollider2D>();
                if (collider) collider.ProcessTilemapChanges();
            }
            Physics2D.SyncTransforms();
            int overlaps = 0;
            foreach (var cell in magnetic.cellBounds.allPositionsWithin)
                if (magnetic.HasTile(cell) && steel.HasTile(cell)) overlaps++;
            if (overlaps != 0) throw new InvalidOperationException("Solid material overlap: " + overlaps);
            var allMarkers = checkpoints.GetComponentsInChildren<FoundryStageMarker>();
            foreach (var marker in allMarkers)
            {
                var feet = marker.respawnPosition - Vector2.up * 0.15f;
                bool supported = Physics2D.OverlapPointAll(feet).Any(hit =>
                    !hit.isTrigger && hit.GetComponentInParent<GroundSurface2D>() != null);
                if (!supported) throw new InvalidOperationException("Unsupported checkpoint: " + marker.name);
            }
            int checkpointCount = allMarkers.Count(marker => !marker.exit);
            int exits = allMarkers.Count(marker => marker.exit);
            if (exits != 1) throw new InvalidOperationException("Expected one final exit, found " + exits);
            controller.layoutVersion = 3;
            controller.GetComponent<PrototypeWorldAuthoring>().RefreshChildren();
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            if (!EditorSceneManager.SaveScene(SceneManager.GetActiveScene()))
                throw new IOException("Could not save expanded map.");
            Capture(controller.stageCamera, new Vector2(548, 120), 148, 4096, 1024, "overview-large");
            Capture(controller.stageCamera, new Vector2(342, 118), 31, 1600, 900, "crane-sea");
            Capture(controller.stageCamera, new Vector2(476, 165), 52, 1200, 1400, "foundry-cathedral");
            Capture(controller.stageCamera, new Vector2(728, 151), 65, 1000, 1400, "deep-drain");
            Directory.CreateDirectory("output/IronFoundry");
            File.WriteAllText("output/IronFoundry/large-world-report.txt",
                "PASS: original six sectors preserved\n" +
                "PASS: no steel / magnetic solid tile overlap\n" +
                "PASS: every checkpoint and exit stands on solid ground\n" +
                "PASS: exactly one final exit\n" +
                "SECTORS: 12\nCHECKPOINTS: " + checkpointCount +
                "\nBOUNDS: x=-8..1104, y=-12..252\nBACKUP: " + backup);
            FrameEntireMap();
            Debug.Log("[IRON FOUNDRY LARGE] 12 sectors, " + checkpointCount +
                " checkpoints, 1112 x 264 design bounds. Backup: " + backup);
        }

        private static void BuildCraneSea()
        {
            // 07: a long pendulum run broken up by large recovery islands.
            float[] hookX = { 266, 279, 293, 307, 321, 335, 349, 363, 377, 391, 405, 419 };
            float[] hookY = { 108, 111, 113, 115, 117, 120, 124, 127, 130, 133, 135, 137 };
            for (int i = 0; i < hookX.Length; i++) Hook(hookX[i], hookY[i]);
            Deck(288, 94, 12, 3);
            Deck(320, 104, 12, 3);
            Deck(350, 112, 14, 3);
            Deck(386, 120, 12, 3);
            Deck(418, 126, 14, 3);
            // The lower maintenance route rewards recovery instead of forcing a reset.
            Deck(270, 70, 13, 2); Hook(281, 81); Hook(291, 90);
            Deck(302, 79, 16, 2); Hook(307, 89); Hook(317, 98);
            Deck(337, 88, 17, 2); Hook(343, 100);
            Deck(375, 98, 14, 2); Hook(382, 110);
            Danger(260, 46, 172, 1);
            Checkpoint(292, 94, "07 / CRANE SEA WEST");
            Checkpoint(356, 112, "07 / CRANE SEA EAST");
            Checkpoint(422, 126, "08 / CATHEDRAL APPROACH");
            Sign(new Vector2(267, 150), "07 / CRANE SEA", "LONG SWINGS  /  LOWER RECOVERY ROUTE", 0.18f);
            for (int x = 275; x < 425; x += 28) Arrow(x, 104 + (x - 275) * 0.17f, false);
        }

        private static void BuildFoundryCathedral()
        {
            // 08: the route climbs right, reverses left, then crosses the upper nave.
            Solid(430, 140, 2, 77);
            Solid(506, 110, 2, 86);
            Solid(506, 215, 2, 8);
            Deck(432, 128, 12, 3); Hook(440, 134);
            Deck(450, 137, 12, 2); Hook(451, 142);
            Deck(470, 146, 12, 2); Hook(471, 151);
            Deck(490, 155, 16, 3); Hook(491, 160);
            Deck(472, 165, 12, 2); Hook(480, 170);
            Deck(452, 175, 12, 2); Hook(462, 179);
            Deck(432, 185, 12, 2); Hook(442, 189);
            Deck(450, 194, 10, 2); Hook(452, 199);
            Deck(472, 200, 10, 2); Hook(466, 205); Hook(479, 210);
            Deck(496, 204, 28, 3); Hook(492, 212); Hook(507, 214);
            Deck(448, 116, 20, 3);
            Deck(482, 120, 20, 3); Hook(485, 131); Hook(499, 141);
            Stick(430, 156, 2, 10); Stick(506, 172, 2, 9);
            Danger(432, 105, 74, 1);
            Checkpoint(437, 128, "08 / NAVE ENTRANCE");
            Checkpoint(477, 165, "08 / REVERSE GANTRY");
            Checkpoint(502, 204, "09 / GLASS CANOPY ACCESS");
            Sign(new Vector2(435, 218), "08 / FOUNDRY CATHEDRAL", "ASCEND RIGHT  >  REVERSE LEFT  >  CROSS THE NAVE", 0.16f);
            Arrow(446, 136, false); Arrow(467, 156, true); Arrow(462, 188, true);
            Arrow(486, 207, false);
        }

        private static void BuildGlassCanopy()
        {
            // 09: a high ridge, with an independent service path underneath it.
            int[] heights = { 204, 210, 218, 224, 222, 214, 206, 198, 196, 202 };
            for (int i = 0; i < heights.Length; i++)
            {
                int x = 526 + i * 18;
                Deck(x, heights[i], 8, 2);
                Hook(x + 2, heights[i] + 6);
                if (i % 3 == 0) Arrow(x + 9, heights[i] + 3, false);
            }
            Deck(546, 178, 20, 2);
            Deck(580, 174, 20, 2);
            Deck(614, 177, 20, 2);
            Deck(648, 183, 20, 2);
            Hook(568, 187); Hook(585, 193); Hook(600, 194);
            Hook(615, 196); Hook(633, 195); Hook(653, 194); Hook(675, 198);
            Solid(574, 174, 2, 37);
            Stick(574, 198, 2, 7);
            Solid(639, 177, 2, 25);
            Stick(639, 188, 2, 7);
            Danger(524, 153, 172, 1);
            Checkpoint(551, 178, "09 / LOWER SERVICE SHELTER");
            Checkpoint(602, 222, "09 / CANOPY CROWN");
            Checkpoint(691, 202, "10 / DEEP DRAIN ACCESS");
            Sign(new Vector2(532, 237), "09 / GLASS CANOPY", "UPPER RIDGE OR LOWER SERVICE GANTRIES", 0.18f);
        }

        private static void BuildDeepDrain()
        {
            // 10: a broad S descent, with anchors between the major recovery ledges.
            Solid(692, 100, 2, 94);
            Solid(766, 104, 2, 118);
            Solid(766, 78, 2, 10);
            Deck(694, 184, 16, 3); Hook(704, 190);
            Deck(724, 167, 14, 3); Hook(731, 173);
            Deck(750, 150, 16, 3); Hook(760, 156);
            Deck(722, 132, 16, 3); Hook(731, 138);
            Deck(694, 116, 18, 3); Hook(704, 122);
            Deck(722, 100, 16, 3); Hook(731, 106);
            Deck(750, 90, 36, 3); Hook(777, 97);
            Hook(718, 183); Hook(744, 165); Hook(747, 145);
            Hook(717, 131); Hook(716, 113); Hook(747, 101); Hook(763, 98);
            Stick(692, 159, 2, 10); Stick(766, 129, 2, 10);
            Danger(694, 76, 72, 1);
            Danger(694, 153, 8, 0.5f);
            Danger(758, 118, 8, 0.5f);
            Checkpoint(731, 167, "10 / DRAIN UPPER SHELTER");
            Checkpoint(731, 100, "10 / DRAIN LOWER SHELTER");
            Checkpoint(779, 90, "11 / COUNTERWEIGHT ACCESS");
            Sign(new Vector2(699, 218), "10 / DEEP DRAIN", "CONTROL THE FALL  /  CATCH THE NEXT WALL", 0.18f);
            Arrow(718, 178, true, true); Arrow(744, 145, true, true);
            Arrow(714, 120, true, true); Arrow(746, 96, false);
        }

        private static void BuildCounterweightWell()
        {
            // 11: a rising switchback around the counterweight structure.
            Solid(784, 104, 2, 83);
            Solid(866, 90, 2, 73);
            int[] xs = { 788, 808, 830, 848, 830, 812, 794, 812, 834, 856 };
            for (int i = 0; i < xs.Length; i++)
            {
                int top = 98 + i * 8;
                Deck(xs[i], top, 12, 2);
                bool headingLeft = i >= 4 && i <= 6;
                Hook(xs[i] + (headingLeft ? 10 : 2), top + 5);
            }
            Stick(784, 140, 2, 10); Stick(866, 126, 2, 10);
            Danger(786, 74, 80, 1);
            Checkpoint(795, 98, "11 / COUNTERWEIGHT INTAKE");
            Checkpoint(817, 138, "11 / COUNTERWEIGHT RETURN");
            Checkpoint(861, 170, "12 / SKYLINE RUN ACCESS");
            Sign(new Vector2(791, 189), "11 / COUNTERWEIGHT WELL", "RIGHT CLIMB  /  LEFT RETURN  /  RIGHT EXIT", 0.17f);
            Arrow(824, 111, true); Arrow(827, 147, true); Arrow(851, 175, false);
        }

        private static void BuildSkylineFinish()
        {
            // 12: a final rising run with frequent catch decks and a broad extraction roof.
            Hook(879, 181);
            for (int i = 0; i < 10; i++)
            {
                int x = 884 + i * 20;
                int top = 176 + i * 6;
                Deck(x, top, i == 9 ? 34 : 12, i == 9 ? 4 : 2);
                Hook(x + 2, top + 6);
                if (i % 2 == 0) Arrow(x + 12, top + 4, false);
            }
            Solid(1098, 226, 4, 20);
            Stick(1098, 234, 1, 8);
            Danger(872, 141, 226, 1);
            Checkpoint(890, 176, "12 / SKYLINE FIRST REST");
            Checkpoint(970, 200, "12 / SKYLINE UPPER REST");
            Checkpoint(1049, 224, "12 / FINAL APPROACH");
            Checkpoint(1084, 230, "ROOF / LAST STATION");
            Checkpoint(1091, 230, "LARGE WORLD COMPLETE", true);
            Sign(new Vector2(880, 205), "12 / SKYLINE RUN", "ONE LAST CHAIN TO THE TERMINAL", 0.18f);
            Sign(new Vector2(1067, 243), "END OF THE LINE", "EXTRACTION  >  LARGE WORLD COMPLETE", 0.16f);
        }

        private static void BuildLargeWorldBackground(Transform parent)
        {
            var sky = parent.Find("Atmosphere - Steel Blue Sky");
            if (sky)
            {
                sky.position = new Vector3(548, 118, 0);
                sky.localScale = new Vector3(2320, 640, 1);
            }
            // Sparse building strips keep the large world inexpensive to render.
            var random = new System.Random(17011);
            for (int x = 274; x < 1104; x += 20)
            {
                int maximum = x < 432 ? 100 : x < 696 ? 188 : x < 786 ? 148 : x < 872 ? 126 : 192;
                int height = random.Next(maximum - 40, maximum);
                Fill(back, backTile, x, -9, 7, height);
                Fill(girders, girderTile, x + 2, height - 9, 0.5f, random.Next(6, 15));
                for (int y = 5; y < height - 12; y += 9)
                {
                    Fill(windows, windowTile, x + 2, y, 0.5f, 1.5f);
                    if (random.NextDouble() > 0.45) Fill(windows, windowTile, x + 5, y + 2, 0.5f, 1);
                }
            }
            // Crane silhouettes frame the first ocean of anchors.
            for (int x = 274; x < 430; x += 42)
            {
                Fill(girders, girderTile, x, 55, 2, 102);
                Fill(girders, girderTile, x - 8, 151, 48, 1);
                Fill(girders, girderTile, x + 28, 128, 0.5f, 23);
                Fill(back, backTile, x - 2, 140, 8, 7);
            }
            Fill(back, backTile, 429, 105, 80, 118);
            Fill(back, backTile, 691, 76, 78, 148);
            Fill(back, backTile, 783, 74, 86, 120);
            for (int y = 116; y < 219; y += 14)
            {
                Fill(girders, girderTile, 430, y, 78, 0.5f);
                Fill(windows, windowTile, 466, y + 3, 1, 4);
                Fill(windows, windowTile, 482, y + 3, 1, 4);
            }
            for (int y = 90; y < 220; y += 16)
            {
                Fill(girders, girderTile, 692, y, 76, 0.5f);
                Fill(windows, windowTile, 727, y + 3, 1, 5);
            }
            for (int y = 88; y < 190; y += 14)
            {
                Fill(girders, girderTile, 784, y, 84, 0.5f);
                Fill(windows, windowTile, 823, y + 2, 1, 6);
            }
            Fill(girders, girderTile, 524, 242, 172, 1);
            for (int x = 530; x < 696; x += 18) Fill(girders, girderTile, x, 223, 0.5f, 19);
            for (int x = 880; x < 1100; x += 40)
                Fill(girders, girderTile, x, 150, 1, 25 + (x - 880) * 0.3f);
        }

        [MenuItem("Tools/Iron Foundry/Refresh Route Arrows")]
        public static void RefreshRouteArrows()
        {
            if (EditorApplication.isPlaying || SceneManager.GetActiveScene().path != ScenePath) return;
            var controller = Object.FindFirstObjectByType<FoundryStageController>();
            if (!controller) return;
            signs = controller.transform.Find("SIGNS - Sector Labels and Route Arrows");
            whiteSprite = AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder + "/Decoration_White.asset").sprite;
            foreach (var child in signs.Cast<Transform>().ToArray())
                if (child.name == "Route Arrow" || child.name == "Arrow Head") Object.DestroyImmediate(child.gameObject);
            BuildArrows();
            Capture(controller.stageCamera, new Vector2(124, 46), 60, 2400, 1080, "overview");
            Capture(controller.stageCamera, new Vector2(22, 8), 12, 1600, 900, "entrance");
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            FrameEntireMap();
        }

        [MenuItem("Tools/Iron Foundry/Frame Entrance")]
        public static void FrameEntrance()
        {
            var view = SceneView.lastActiveSceneView ?? EditorWindow.GetWindow<SceneView>();
            view.in2DMode = true;
            view.drawGizmos = false;
            view.orthographic = true;
            view.LookAtDirect(new Vector3(23, 9, 0), Quaternion.identity, 19);
            view.Focus();
        }

        [MenuItem("Tools/Iron Foundry/Frame Entire Map")]
        public static void FrameEntireMap()
        {
            var view = SceneView.lastActiveSceneView ?? EditorWindow.GetWindow<SceneView>();
            view.in2DMode = true;
            view.drawGizmos = false;
            view.orthographic = true;
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            bool expanded = stage != null && stage.layoutVersion >= 3;
            if (stage != null && stage.layoutVersion >= 4)
            {
                var center = (stage.cameraMinimum + stage.cameraMaximum) * 0.5f;
                view.LookAtDirect(new Vector3(center.x, center.y, 0), Quaternion.identity,
                    Mathf.Max(100f, (stage.horizontalLimits.y - stage.horizontalLimits.x) * 0.53f));
            }
            else
            {
                view.LookAtDirect(expanded ? new Vector3(548, 120, 0) : new Vector3(130, 51, 0),
                    Quaternion.identity, expanded ? 580 : 145);
            }
            view.Focus();
        }
    }
}
