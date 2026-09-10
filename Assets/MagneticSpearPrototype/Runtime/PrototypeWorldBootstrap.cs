using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public static class PrototypeWorldBootstrap
    {
        private const string SceneBackgroundRootName = "Five Layer Hybrid Parallax Background";
        private static PhysicsMaterial2D frictionlessMaterial;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreatePlayablePrototype()
        {
            var authoring = PrototypeWorldAuthoring.FindInLoadedScene();
            // Authority is a scene/stage safety gate, so apply it even when another
            // bootstrap owner already exists (for example after additive loading).
            ApplyTilemapRuntimeAuthority(authoring);
            var currentManager = UnityEngine.Object.FindObjectsByType<MagneticGameManager>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(manager => manager != null && manager.gameObject.activeInHierarchy &&
                                           (authoring == null ||
                                            manager.gameObject.scene == authoring.gameObject.scene));
            if (currentManager != null)
            {
                return;
            }

            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            Physics2D.gravity = new Vector2(0f, -9.81f);
            BuildWorld();
        }

        public static GameObject BuildWorld()
        {
            var authoring = PrototypeWorldAuthoring.FindInLoadedScene();
            PrototypeBackgroundZones.Configure(authoring);
            var root = new GameObject("PROJECT IRON VEIN - MAGNETIC SPEAR PROTOTYPE");
            CreateBackground(root.transform);
            CreateLevelGeometry(root.transform, authoring);
            var player = CreatePlayer(root.transform, authoring, out var spear);

            var managerObject = new GameObject("Prototype Game Manager");
            managerObject.transform.SetParent(root.transform);
            var manager = managerObject.AddComponent<MagneticGameManager>();

            CreateEnemies(root.transform, player, manager, authoring);
            var boss = CreateBoss(root.transform, player, authoring);
            var recordCore = CreateRecordCore(root.transform, authoring);
            CreateCheckpointsAndTutorials(root.transform, authoring);
            CreateCamera(root.transform, player, spear, authoring);
            var playerSpawn = FindSpawn(authoring, PrototypeSpawnKind.Player)?.Position ??
                new Vector2(-9f, -1.45f);
            manager.Initialize(player, spear, boss, recordCore, playerSpawn);

            if (Environment.GetCommandLineArgs().Any(argument => argument == "--prototype-smoke"))
            {
                managerObject.AddComponent<PrototypeSmokeRunner>().Initialize(
                    player,
                    spear,
                    new Vector2(6.5f, 2.45f),
                    new Vector2(57.2f, 10.75f),
                    new Vector2(70.5f, 7.4f),
                    71.5f);
            }

            return root;
        }

        private static MagneticSpearPlayer CreatePlayer(
            Transform parent,
            PrototypeWorldAuthoring authoring,
            out MagneticSpearWeapon spear)
        {
            var playerSpawn = FindSpawn(authoring, PrototypeSpawnKind.Player);
            var player = playerSpawn != null
                ? playerSpawn.GetComponent<MagneticSpearPlayer>()
                : null;
            GameObject playerObject;
            if (player != null)
            {
                // The editable Scene player remains in the authored hierarchy. Do
                // not reparent it under the temporary runtime root: editor
                // validation destroys that root after every pass.
                playerObject = player.gameObject;
                if (Application.isPlaying)
                {
                    var authoredCapsule = playerObject.GetComponent<CapsuleCollider2D>();
                    if (authoredCapsule != null)
                    {
                        authoredCapsule.sharedMaterial = FrictionlessMaterial;
                    }
                }
            }
            else
            {
                playerObject = new GameObject("Player - Magnetic Spear User");
                playerObject.transform.SetParent(parent);
                playerObject.transform.position = playerSpawn?.Position ?? new Vector2(-9f, -1.45f);
                var body = playerObject.AddComponent<Rigidbody2D>();
                body.gravityScale = 4f;
                body.freezeRotation = true;
                body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
                body.interpolation = RigidbodyInterpolation2D.Interpolate;
                var capsule = playerObject.AddComponent<CapsuleCollider2D>();
                capsule.size = new Vector2(0.72f, 1.75f);
                capsule.offset = new Vector2(0f, 0.875f);
                capsule.sharedMaterial = FrictionlessMaterial;
                player = playerObject.AddComponent<MagneticSpearPlayer>();
            }

            spear = null;
            var spearItem = PrototypeGameplaySettings.GetItem(PrototypeGameDatabase.ItemMagneticSpearId);
            if (!ShouldCreateInitialSpear(spearItem))
            {
                player.Initialize(null);
                return player;
            }

            var spearObject = new GameObject("Magnetic Recall Spear - Runtime Mesh");
            spearObject.transform.SetParent(parent);
            spear = spearObject.AddComponent<MagneticSpearWeapon>();
            player.Initialize(spear);
            spear.Initialize(player);
            return player;
        }

        private static bool ShouldCreateInitialSpear(PrototypeItemDefinition item)
        {
            // This prototype has no stackable inventory runtime. The unique spear's
            // initial equipment is therefore governed only by Enabled + AutoGrant;
            // MaxStack remains data for a future inventory implementation.
            return item != null && item.Enabled && item.AutoGrant;
        }

        private static void CreateEnemies(
            Transform parent,
            MagneticSpearPlayer player,
            MagneticGameManager manager,
            PrototypeWorldAuthoring authoring)
        {
            var authoredSpawns = FindSpawns(authoring, PrototypeSpawnKind.Enemy).ToArray();
            if (authoredSpawns.Length > 0 || UsesDatabaseDrivenSpawns(authoring))
            {
                foreach (var spawn in authoredSpawns)
                {
                    CreateEnemy(parent, manager, player, spawn.EnemyType, spawn.gameObject.name, spawn.Position);
                }

                return;
            }

            CreateEnemy(parent, manager, player, EnemyArchetype.IronShardSwarm, "Iron Shard Swarm A", new Vector2(29f, 4.45f));
            CreateEnemy(parent, manager, player, EnemyArchetype.IronShardSwarm, "Iron Shard Swarm B", new Vector2(46.5f, 4.25f));
            CreateEnemy(parent, manager, player, EnemyArchetype.MagnetizedGuard, "Magnetized Guard A", new Vector2(39.5f, 8.45f));
            CreateEnemy(parent, manager, player, EnemyArchetype.MagnetizedGuard, "Magnetized Guard B", new Vector2(75f, 1.15f));
            CreateEnemy(parent, manager, player, EnemyArchetype.ArmoredCrusher, "Armored Crusher", new Vector2(85f, 5.45f));
        }

        private static void CreateEnemy(
            Transform parent,
            MagneticGameManager manager,
            MagneticSpearPlayer player,
            EnemyArchetype type,
            string name,
            Vector2 position)
        {
            var enemyObject = new GameObject(name);
            enemyObject.transform.SetParent(parent);
            enemyObject.transform.position = position;
            var body = enemyObject.AddComponent<Rigidbody2D>();
            body.gravityScale = 4f;
            body.freezeRotation = true;
            body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
            body.interpolation = RigidbodyInterpolation2D.Interpolate;
            var collider = enemyObject.AddComponent<BoxCollider2D>();
            collider.size = type switch
            {
                EnemyArchetype.IronShardSwarm => new Vector2(0.9f, 0.7f),
                EnemyArchetype.MagnetizedGuard => new Vector2(1.05f, 1.55f),
                EnemyArchetype.ArmoredCrusher => new Vector2(1.35f, 2f),
                _ => Vector2.one
            };
            collider.offset = new Vector2(0f, collider.size.y * 0.5f);
            collider.sharedMaterial = FrictionlessMaterial;
            var enemy = enemyObject.AddComponent<MagneticEnemy>();
            enemy.Initialize(type, player, position);
            manager.RegisterEnemy(enemy);
        }

        private static MagneticBoss CreateBoss(
            Transform parent,
            MagneticSpearPlayer player,
            PrototypeWorldAuthoring authoring)
        {
            var bossObject = new GameObject("BOSS - Iron-vein Gatekeeper");
            bossObject.transform.SetParent(parent);
            var position = FindSpawn(authoring, PrototypeSpawnKind.Boss)?.Position ??
                new Vector2(108f, -1.45f);
            bossObject.transform.position = position;
            var body = bossObject.AddComponent<Rigidbody2D>();
            body.gravityScale = 4f;
            body.freezeRotation = true;
            body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
            body.interpolation = RigidbodyInterpolation2D.Interpolate;
            var collider = bossObject.AddComponent<BoxCollider2D>();
            collider.size = new Vector2(2.25f, 3.7f);
            collider.offset = new Vector2(0f, 1.85f);
            collider.sharedMaterial = FrictionlessMaterial;
            var boss = bossObject.AddComponent<MagneticBoss>();
            boss.Initialize(player, position);
            return boss;
        }

        private static GameObject CreateRecordCore(Transform parent, PrototypeWorldAuthoring authoring)
        {
            var core = new GameObject("Record Core - Press E");
            core.transform.SetParent(parent);
            core.transform.position = FindSpawn(authoring, PrototypeSpawnKind.RecordCore)?.Position ??
                new Vector2(118f, -0.65f);
            var outer = PrototypeShapeFactory.Circle(core.transform, "Green Record Core", Vector2.zero,
                new Vector2(1.05f, 1.05f), new Color(0.29f, 0.87f, 0.5f), 20, 24);
            outer.transform.localPosition = Vector3.zero;
            var inner = PrototypeShapeFactory.Circle(core.transform, "Record Core Inner", Vector2.zero,
                new Vector2(0.48f, 0.48f), new Color(0.04f, 0.12f, 0.1f), 21, 20);
            inner.transform.localPosition = Vector3.zero;
            return core;
        }

        private static void CreateLevelGeometry(Transform parent, PrototypeWorldAuthoring authoring)
        {
            var tilemapOwnsStaticGeometry = ApplyTilemapRuntimeAuthority(authoring);
            if (authoring != null && authoring.Pieces.Length > 0)
            {
                CreateAuthoredLevelGeometry(parent, authoring, tilemapOwnsStaticGeometry);
                return;
            }

            // A successfully baked stage already owns every static gameplay cell.
            // Never layer the legacy hard-coded graybox over a Tilemap-only scene.
            if (tilemapOwnsStaticGeometry)
            {
                return;
            }

            CreateDefaultLevelGeometry(parent);
        }

        private static bool ApplyTilemapRuntimeAuthority(PrototypeWorldAuthoring authoring)
        {
            var surfaceSets = UnityEngine.Object.FindObjectsByType<PrototypeTilemapSurfaceSet>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            var selected = surfaceSets.FirstOrDefault(surfaceSet =>
                surfaceSet != null && surfaceSet.MatchesCurrentStage(authoring));
            var ownsStaticGeometry = false;
            foreach (var surfaceSet in surfaceSets)
            {
                if (surfaceSet == null)
                {
                    continue;
                }

                if (surfaceSet == selected)
                {
                    ownsStaticGeometry = surfaceSet.ApplyRuntimeAuthority(authoring);
                }
                else
                {
                    // A loaded scene can contain only one current stage authority.
                    // Explicitly turn every unrelated or duplicate derived set off.
                    surfaceSet.ApplyRuntimeAuthority(null);
                }
            }

            if (surfaceSets.Count(surfaceSet =>
                    surfaceSet != null && surfaceSet.MatchesCurrentStage(authoring)) > 1)
            {
                Debug.LogWarning(
                    "[MAGNETIC SPEAR TILES] Multiple Tilemap surface sets match the current Scene/stage; " +
                    $"only '{selected?.gameObject.name}' was granted runtime authority.");
            }

            return ownsStaticGeometry;
        }

        private static void CreateAuthoredLevelGeometry(
            Transform parent,
            PrototypeWorldAuthoring authoring,
            bool tilemapOwnsStaticGeometry)
        {
            var root = new GameObject("Dynamic Gameplay Objects - Scene Authored Layout").transform;
            root.SetParent(parent);
            var runtimePieces = new Dictionary<PrototypeLevelPieceAuthoring, GameObject>();

            foreach (var piece in authoring.Pieces)
            {
                if (piece == null || !piece.gameObject.activeInHierarchy ||
                    piece.Kind == PrototypeLevelPieceKind.DoorSwitch)
                {
                    continue;
                }

                GameObject runtimeObject = piece.Kind switch
                {
                    PrototypeLevelPieceKind.Ground =>
                        tilemapOwnsStaticGeometry
                            ? null
                            : CreateGround(root, piece.gameObject.name, piece.WorldPosition, piece.WorldSize, piece.Color),
                    PrototypeLevelPieceKind.MagneticAnchor =>
                        tilemapOwnsStaticGeometry
                            ? null
                            : CreateAnchor(root, piece.gameObject.name, piece.WorldPosition, piece.WorldSize,
                                piece.PassThroughPlayer),
                    PrototypeLevelPieceKind.Hazard =>
                        tilemapOwnsStaticGeometry
                            ? null
                            : CreateHazard(root, piece.gameObject.name, piece.WorldPosition, piece.WorldSize),
                    // Support beams and cables were code-drawn graybox decoration.
                    // Imported Tilemap/background art now owns the static presentation.
                    PrototypeLevelPieceKind.SupportBeam => null,
                    PrototypeLevelPieceKind.DecorationCable => null,
                    PrototypeLevelPieceKind.MovingPlatform =>
                        CreateMovingPlatform(root, piece.WorldPosition,
                            piece.Target != null ? (Vector2)piece.Target.position : piece.WorldPosition,
                            piece.WorldSize, piece.MoveSpeed),
                    PrototypeLevelPieceKind.LockedDoor =>
                        PrototypeShapeFactory.Box(root, piece.gameObject.name, piece.WorldPosition, piece.WorldSize,
                            piece.Color, 7, true),
                    _ => null
                };

                if (runtimeObject == null)
                {
                    continue;
                }

                runtimeObject.transform.rotation = piece.WorldRotation;
                runtimePieces[piece] = runtimeObject;
            }

            foreach (var piece in authoring.Pieces)
            {
                if (piece == null || !piece.gameObject.activeInHierarchy ||
                    piece.Kind != PrototypeLevelPieceKind.DoorSwitch)
                {
                    continue;
                }

                var switchObject = PrototypeShapeFactory.Circle(root, piece.gameObject.name, piece.WorldPosition,
                    piece.WorldSize, piece.Color, 10, 20);
                switchObject.transform.rotation = piece.WorldRotation;
                switchObject.AddComponent<CircleCollider2D>().radius = 0.5f;
                if (piece.LinkedPiece != null && runtimePieces.TryGetValue(piece.LinkedPiece, out var linkedDoor))
                {
                    switchObject.AddComponent<PrototypeDoorSwitch>().Initialize(linkedDoor);
                }
                else
                {
                    Debug.LogWarning($"[MAGNETIC SPEAR AUTHORING] Door switch '{piece.name}' has no authored door link.");
                }
            }
        }

        private static void CreateDefaultLevelGeometry(Transform parent)
        {
            var root = new GameObject("Graybox Level - Edit Runtime Builder").transform;
            root.SetParent(parent);
            var concrete = new Color(0.08f, 0.11f, 0.13f);
            var construction = new Color(0.12f, 0.11f, 0.09f);
            var facility = new Color(0.07f, 0.11f, 0.13f);

            // 01 / Entrance: keep a short, readable ground lesson before the route
            // begins folding vertically.
            CreateGround(root, "Entrance Floor", new Vector2(0f, -2f), new Vector2(24f, 1f), concrete);
            CreateGround(root, "Boss Arena Floor", new Vector2(107.5f, -2f), new Vector2(29f, 1f), new Color(0.06f, 0.08f, 0.11f));

            // 02 / Subway switchback: climb the right wall, reverse left above the
            // entry lane, then cut down-right into the next safe deck.
            CreateGround(root, "Subway Shaft Intake", new Vector2(18f, -2f), new Vector2(8f, 1f), concrete);
            CreateGround(root, "Subway Right Landing", new Vector2(29f, 4.2f), new Vector2(10f, 0.5f), concrete);
            CreateGround(root, "Subway High Return", new Vector2(20.5f, 8.2f), new Vector2(7f, 0.5f), concrete);
            CreateAnchor(root, "Subway Magnetic Lift Wall", new Vector2(23f, 2f), new Vector2(0.7f, 8f));
            CreateAnchor(root, "Subway Return Ceiling", new Vector2(25.8f, 11f), new Vector2(3.6f, 0.5f));
            CreateAnchor(root, "Subway Exit Hook", new Vector2(35f, 5.3f), new Vector2(0.55f, 0.55f), true);

            // 03 / Redevelopment S-curve: the safe deck is followed by a right climb,
            // a left-hand reversal, a high right traverse, and a long descending pull.
            CreateGround(root, "Redevelopment Entry Deck", new Vector2(36.5f, 1f), new Vector2(7f, 0.5f), construction);
            CreateGround(root, "Construction Combat Balcony", new Vector2(46.5f, 4f), new Vector2(9f, 0.5f), construction);
            CreateGround(root, "Construction High Return", new Vector2(39.5f, 8.2f), new Vector2(7f, 0.5f), construction);
            CreateGround(root, "Crane High Catwalk", new Vector2(54f, 10.5f), new Vector2(7f, 0.5f), construction);
            CreateAnchor(root, "Construction Magnetic Lift Wall", new Vector2(41f, 4.2f), new Vector2(0.7f, 7.2f));
            CreateAnchor(root, "Construction Counterweight", new Vector2(39.5f, 12.3f), new Vector2(0.55f, 2f));
            CreateAnchor(root, "Crane Beam Anchor", new Vector2(54f, 14f), new Vector2(4f, 0.5f));
            CreateAnchor(root, "Mandatory Crane Hook", new Vector2(70.5f, 7.4f), new Vector2(0.55f, 0.55f), true);
            PrototypeShapeFactory.Box(root, "Crane Hook Cable", new Vector2(70.5f, 12f), new Vector2(0.14f, 8.8f),
                new Color(0.12f, 0.18f, 0.2f), 4);

            // 04 / Power facility zigzag: land low, climb right, reverse to the high
            // left deck, then descend to the boss antechamber. The moving plate is an
            // optional timing route rather than a required wait.
            CreateGround(root, "Power Facility Landing", new Vector2(75f, 0.9f), new Vector2(7f, 0.5f), facility);
            CreateGround(root, "Transformer Combat Balcony", new Vector2(85f, 5.2f), new Vector2(9f, 0.5f), facility);
            CreateGround(root, "Transformer High Return", new Vector2(79.5f, 10.5f), new Vector2(8f, 0.5f), facility);
            CreateGround(root, "Gatekeeper Antechamber Ledge", new Vector2(95f, 2f), new Vector2(6f, 0.5f), facility);
            CreateAnchor(root, "Facility Magnetic Climb Rail", new Vector2(80f, 4.8f), new Vector2(0.65f, 7.4f));
            CreateAnchor(root, "Transformer Crown Anchor", new Vector2(86.5f, 14f), new Vector2(2f, 0.5f));
            CreateMovingPlatform(root, new Vector2(75.8f, 4.5f), new Vector2(75.8f, 9.8f));
            CreateAnchor(root, "Power Exit Hook", new Vector2(92f, 7.6f), new Vector2(0.55f, 0.55f), true);

            // Structural silhouettes make the folded route readable without adding
            // image assets or changing the restored dry night-city background.
            CreateSupportBeam(root, "Subway Diagonal Brace", new Vector2(23f, -1.8f), new Vector2(29f, 4f), concrete);
            CreateSupportBeam(root, "Construction Left Brace", new Vector2(41f, 1f), new Vector2(39.5f, 8f), construction);
            CreateSupportBeam(root, "Crane Catwalk Brace", new Vector2(50.5f, 4.5f), new Vector2(54f, 10.3f), construction);
            CreateSupportBeam(root, "Transformer Return Brace", new Vector2(85f, 5f), new Vector2(79.5f, 10.3f), facility);

            var door = PrototypeShapeFactory.Box(root, "Locked Metal Door", new Vector2(9f, 2.5f), new Vector2(0.65f, 9f),
                new Color(0.24f, 0.28f, 0.31f), 7, true);
            var switchObject = PrototypeShapeFactory.Circle(root, "Door Magnetic Switch", new Vector2(6.5f, 2.45f),
                new Vector2(0.8f, 0.8f), new Color(1f, 0.35f, 0.24f), 10, 20);
            switchObject.AddComponent<CircleCollider2D>().radius = 0.5f;
            switchObject.AddComponent<PrototypeDoorSwitch>().Initialize(door);

            CreateAnchor(root, "Boss Left Rail", new Vector2(101f, 4.2f), new Vector2(0.55f, 3.4f));
            CreateAnchor(root, "Boss Right Rail", new Vector2(116f, 4.5f), new Vector2(0.55f, 3.8f));

            CreateHazard(root, "Entrance Gap", new Vector2(13f, -5.5f), new Vector2(2f, 7f));
            CreateHazard(root, "Subway Switchback Void", new Vector2(25.5f, -6f), new Vector2(25f, 7f));
            CreateHazard(root, "Redevelopment Shaft Void", new Vector2(48f, -6f), new Vector2(20f, 7f));
            CreateHazard(root, "Mandatory Magnetic Gap", new Vector2(64.5f, -6f), new Vector2(15f, 7f));
            CreateHazard(root, "Power Zigzag Void", new Vector2(86.25f, -6f), new Vector2(15.5f, 7f));
            CreateHazard(root, "Global Fall Recovery", new Vector2(55f, -13f), new Vector2(160f, 4f));
        }

        private static void CreateBackground(Transform parent)
        {
            var sceneBackground = UnityEngine.Object
                .FindObjectsByType<PrototypeParallaxBackground>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(background =>
                    background != null &&
                    background.gameObject.name == SceneBackgroundRootName &&
                    background.gameObject.activeInHierarchy &&
                    background.gameObject.scene.IsValid() &&
                    background.gameObject.scene == parent.gameObject.scene &&
                    !background.transform.IsChildOf(parent));
            if (sceneBackground != null)
            {
                // The imported Far/Mid/Near renderers are the complete background.
                return;
            }

            var root = new GameObject(SceneBackgroundRootName).transform;
            root.SetParent(parent);
            root.gameObject.AddComponent<PrototypeParallaxBackground>();
        }

        private static void CreateCheckpointsAndTutorials(
            Transform parent,
            PrototypeWorldAuthoring authoring)
        {
            var root = new GameObject("Tutorial and Checkpoint Triggers").transform;
            root.SetParent(parent);
            var checkpoints = FindSpawns(authoring, PrototypeSpawnKind.Checkpoint).ToArray();
            if (checkpoints.Length > 0 || UsesDatabaseDrivenSpawns(authoring))
            {
                foreach (var checkpoint in checkpoints)
                {
                    CreateCheckpoint(root, checkpoint.SpawnId, checkpoint.Text, checkpoint.Position);
                }
            }
            else
            {
                CreateCheckpoint(root, "BLOCKADE ENTRANCE", new Vector2(-9f, -1.45f));
                CreateCheckpoint(root, "SUBWAY MAINTENANCE", new Vector2(15f, -1.45f));
                CreateCheckpoint(root, "REDEVELOPMENT ZONE", new Vector2(35.5f, 1.25f));
                CreateCheckpoint(root, "POWER FACILITY", new Vector2(73f, 1.15f));
                CreateCheckpoint(root, "GATEKEEPER ANTECHAMBER", new Vector2(95f, 2.25f));
            }

            var tutorials = FindSpawns(authoring, PrototypeSpawnKind.Tutorial).ToArray();
            if (tutorials.Length > 0 || UsesDatabaseDrivenSpawns(authoring))
            {
                foreach (var tutorial in tutorials)
                {
                    CreateTutorial(root, tutorial.Position, tutorial.AreaSize, tutorial.SpawnId, tutorial.Text);
                }

                return;
            }

            CreateTutorial(root, new Vector2(-8f, -1.45f), new Vector2(1.4f, 3.2f),
                "A / D MOVE    SPACE JUMP / DOUBLE JUMP    SHIFT DASH");
            CreateTutorial(root, new Vector2(2.5f, -1.45f), new Vector2(1.4f, 3.2f),
                "AIM WITH MOUSE - RIGHT CLICK the RED metal switch");
            CreateTutorial(root, new Vector2(10.5f, -1.45f), new Vector2(1.4f, 3.2f),
                "R recalls the spear from every non-held state");
            CreateTutorial(root, new Vector2(16f, -1.45f), new Vector2(1.5f, 3.4f),
                "Aim high on BLUE metal, throw, then hold Q to climb");
            CreateTutorial(root, new Vector2(29f, 4.45f), new Vector2(2.2f, 3.4f),
                "The route folds LEFT above you - chain the next anchor");
            CreateTutorial(root, new Vector2(36.5f, 1.25f), new Vector2(2f, 3.4f),
                "Keep release momentum: RIGHT climb, LEFT return, RIGHT exit");
            CreateTutorial(root, new Vector2(54f, 10.75f), new Vector2(2.2f, 3.4f),
                "Long drop: anchor the crane hook, pull, then steer onto the low deck");
            CreateTutorial(root, new Vector2(75f, 1.15f), new Vector2(2.2f, 3.4f),
                "LEFT CLICK while pulling = magnetic strike without losing speed");
            CreateTutorial(root, new Vector2(85f, 5.45f), new Vector2(2.2f, 3.4f),
                "Climb back LEFT, then use the final hook to descend into the arena");
        }

        private static void CreateCamera(
            Transform parent,
            MagneticSpearPlayer player,
            MagneticSpearWeapon spear,
            PrototypeWorldAuthoring authoring)
        {
            var cameraStart = FindSpawn(authoring, PrototypeSpawnKind.CameraStart);
            Camera camera = null;
            var cameraObject = cameraStart != null && cameraStart.TryGetComponent(out camera)
                ? cameraStart.gameObject
                : new GameObject("Main Camera - Runtime Fallback");

            if (camera == null)
            {
                cameraObject.transform.SetParent(parent);
                var startPosition = cameraStart?.Position ?? new Vector2(-5.5f, 4f);
                cameraObject.transform.position = new Vector3(startPosition.x, startPosition.y, -10f);
                camera = cameraObject.AddComponent<Camera>();
                camera.orthographic = true;
                camera.orthographicSize = PrototypeCamera2D.DefaultCompositionOrthographicSize;
                camera.backgroundColor = new Color(0.018f, 0.035f, 0.052f);
                camera.clearFlags = CameraClearFlags.SolidColor;
            }

            cameraObject.tag = "MainCamera";
            camera.enabled = true;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            var controller = cameraObject.GetComponent<PrototypeCamera2D>() ??
                cameraObject.AddComponent<PrototypeCamera2D>();
            if (Application.isPlaying)
            {
                var listener = cameraObject.GetComponent<AudioListener>();
                if (listener == null)
                {
                    listener = cameraObject.AddComponent<AudioListener>();
                }

                if (listener != null)
                {
                    listener.enabled = true;
                }

                controller.Initialize(player, spear);
            }
        }

        private static GameObject CreateGround(Transform parent, string name, Vector2 position, Vector2 size, Color color)
        {
            var ground = PrototypeShapeFactory.Box(parent, name, position, size, color, 2, true);
            ground.AddComponent<GroundSurface2D>();
            ground.GetComponent<BoxCollider2D>().sharedMaterial = FrictionlessMaterial;
            const float edgeThickness = 0.14f;
            var localEdgeHeight = edgeThickness / Mathf.Max(0.01f, size.y);
            PrototypeShapeFactory.Box(ground.transform, "Readable Top Edge", Vector2.zero,
                new Vector2(1f, localEdgeHeight), Color.Lerp(color, Color.white, 0.28f), 3).transform.localPosition =
                new Vector3(0f, 0.5f - localEdgeHeight * 0.5f, 0f);
            return ground;
        }

        private static GameObject CreateAnchor(
            Transform parent,
            string name,
            Vector2 position,
            Vector2 size,
            bool passThroughPlayer = false)
        {
            var anchor = PrototypeShapeFactory.Box(parent, name, position, size, new Color(0.18f, 0.25f, 0.29f), 6, true);
            var anchorCollider = anchor.GetComponent<BoxCollider2D>();
            anchorCollider.sharedMaterial = FrictionlessMaterial;
            anchorCollider.isTrigger = passThroughPlayer;
            anchor.AddComponent<MagneticSurface2D>();
            const float edgeThickness = 0.14f;
            var lineSize = size.x > size.y
                ? new Vector2(0.78f, edgeThickness / Mathf.Max(0.01f, size.y))
                : new Vector2(edgeThickness / Mathf.Max(0.01f, size.x), 0.78f);
            var line = PrototypeShapeFactory.Box(anchor.transform, "Subtle Magnetic Edge", Vector2.zero,
                lineSize,
                new Color(0.16f, 0.48f, 0.62f, 0.68f), 7);
            line.transform.localPosition = Vector3.zero;
            return anchor;
        }

        private static GameObject CreateMovingPlatform(
            Transform parent,
            Vector2 first,
            Vector2 second,
            Vector2? authoredSize = null,
            float moveSpeed = 2.2f)
        {
            var platform = PrototypeShapeFactory.Box(parent, "Moving Magnetic Plate", first,
                authoredSize ?? new Vector2(3.2f, 0.42f), new Color(0.18f, 0.29f, 0.32f), 8, true);
            platform.AddComponent<GroundSurface2D>();
            platform.GetComponent<BoxCollider2D>().sharedMaterial = FrictionlessMaterial;
            var body = platform.AddComponent<Rigidbody2D>();
            body.bodyType = RigidbodyType2D.Kinematic;
            body.interpolation = RigidbodyInterpolation2D.Interpolate;
            platform.AddComponent<MovingMagneticPlatform>().Initialize(first, second, Mathf.Max(0.01f, moveSpeed));
            return platform;
        }

        private static void CreateSupportBeam(Transform parent, string name, Vector2 first, Vector2 second, Color color)
        {
            var delta = second - first;
            var beam = PrototypeShapeFactory.Box(parent, name, (first + second) * 0.5f,
                new Vector2(delta.magnitude, 0.16f), Color.Lerp(color, Color.black, 0.28f), 1);
            beam.transform.right = delta.normalized;
        }

        private static GameObject CreateHazard(Transform parent, string name, Vector2 position, Vector2 size)
        {
            var hazard = new GameObject(name);
            hazard.transform.SetParent(parent);
            hazard.transform.position = position;
            var collider = hazard.AddComponent<BoxCollider2D>();
            collider.size = size;
            collider.isTrigger = true;
            hazard.AddComponent<PrototypeHazard>();
            return hazard;
        }

        private static void CreateCheckpoint(
            Transform parent,
            string dialogueId,
            string name,
            Vector2 position)
        {
            var checkpoint = new GameObject($"Checkpoint - {name}");
            checkpoint.transform.SetParent(parent);
            checkpoint.transform.position = position;
            var collider = checkpoint.AddComponent<BoxCollider2D>();
            // Checkpoints sit on recovery decks. A compact volume avoids activating
            // one while the player crosses the same X coordinate on another floor.
            collider.size = new Vector2(1.35f, 3.2f);
            collider.offset = new Vector2(0f, 1.35f);
            collider.isTrigger = true;
            var indicatorObject = PrototypeShapeFactory.Box(checkpoint.transform, "Checkpoint Beam", Vector2.zero,
                new Vector2(0.1f, 2.2f), new Color(0.24f, 0.77f, 1f), 9);
            indicatorObject.transform.localPosition = new Vector3(0f, 1.05f, 0f);
            checkpoint.AddComponent<PrototypeCheckpoint>().Initialize(dialogueId, name, position,
                indicatorObject.GetComponent<MeshRenderer>());
        }

        private static void CreateCheckpoint(Transform parent, string name, Vector2 position)
        {
            CreateCheckpoint(parent, string.Empty, name, position);
        }

        private static void CreateTutorial(
            Transform parent,
            Vector2 position,
            Vector2 size,
            string dialogueId,
            string message)
        {
            var trigger = new GameObject($"Tutorial - {message}");
            trigger.transform.SetParent(parent);
            trigger.transform.position = position;
            var collider = trigger.AddComponent<BoxCollider2D>();
            collider.size = size;
            collider.isTrigger = true;
            trigger.AddComponent<PrototypeTutorialTrigger>().Initialize(dialogueId, message);
        }

        private static void CreateTutorial(Transform parent, Vector2 position, Vector2 size, string message)
        {
            CreateTutorial(parent, position, size, string.Empty, message);
        }

        private static PrototypeSpawnAuthoring FindSpawn(
            PrototypeWorldAuthoring authoring,
            PrototypeSpawnKind kind)
        {
            return authoring == null
                ? null
                : authoring.Spawns.FirstOrDefault(spawn =>
                    spawn != null && spawn.gameObject.activeInHierarchy && spawn.Kind == kind);
        }

        private static IEnumerable<PrototypeSpawnAuthoring> FindSpawns(
            PrototypeWorldAuthoring authoring,
            PrototypeSpawnKind kind)
        {
            return authoring == null
                ? Enumerable.Empty<PrototypeSpawnAuthoring>()
                : authoring.Spawns.Where(spawn =>
                    spawn != null && spawn.gameObject.activeInHierarchy && spawn.Kind == kind);
        }

        private static bool UsesDatabaseDrivenSpawns(PrototypeWorldAuthoring authoring)
        {
            if (authoring == null)
            {
                return false;
            }

            var database = Resources.Load<PrototypeGameDatabase>(PrototypeGameDatabase.ResourceName);
            return database != null && database.SchemaVersion >= 2 && database.Spawns.Any(spawn =>
                spawn != null && string.Equals(spawn.StageId, authoring.StageId,
                    StringComparison.OrdinalIgnoreCase));
        }

        private static PhysicsMaterial2D FrictionlessMaterial
        {
            get
            {
                if (frictionlessMaterial != null)
                {
                    return frictionlessMaterial;
                }

                frictionlessMaterial = new PhysicsMaterial2D("Runtime Frictionless")
                {
                    friction = 0f,
                    bounciness = 0f,
                    hideFlags = HideFlags.HideAndDontSave
                };
                return frictionlessMaterial;
            }
        }
    }

    public sealed class PrototypeSmokeRunner : MonoBehaviour
    {
        private MagneticSpearPlayer player;
        private MagneticSpearWeapon spear;
        private Vector2 anchor;
        private Vector2 gapStart;
        private Vector2 gapAnchor;
        private float landingThreshold;
        private bool failed;

        public void Initialize(
            MagneticSpearPlayer targetPlayer,
            MagneticSpearWeapon targetSpear,
            Vector2 targetAnchor,
            Vector2 mandatoryGapStart,
            Vector2 mandatoryGapAnchor,
            float mandatoryLandingThreshold)
        {
            player = targetPlayer;
            spear = targetSpear;
            anchor = targetAnchor;
            gapStart = mandatoryGapStart;
            gapAnchor = mandatoryGapAnchor;
            landingThreshold = mandatoryLandingThreshold;
            spear.StateChanged += state => Debug.Log($"[MAGNETIC SPEAR SMOKE TRACE] state={state} position={spear.Position}");
            StartCoroutine(RunSmokeTest());
        }

        private IEnumerator RunSmokeTest()
        {
            yield return null;
            yield return new WaitForFixedUpdate();
            player.RecoverAt(new Vector2(1f, -1.45f));
            if (!spear.DebugThrowAt(anchor))
            {
                Fail("throw command rejected");
                yield break;
            }

            var timeout = Time.realtimeSinceStartup + 2f;
            while (spear.State != SpearState.Anchored && Time.realtimeSinceStartup < timeout)
            {
                yield return new WaitForFixedUpdate();
            }

            if (spear.State != SpearState.Anchored)
            {
                Fail($"expected Anchored, got {spear.State}");
                yield break;
            }

            var pullStart = (Vector2)player.transform.position;
            player.DebugSetPull(true);
            for (var index = 0; index < 24; index++)
            {
                yield return new WaitForFixedUpdate();
            }

            player.DebugSetPull(false);
            if (Vector2.Distance(pullStart, player.transform.position) < 0.5f)
            {
                Fail("magnetic pull did not move player");
                yield break;
            }

            spear.BeginReturn();
            timeout = Time.realtimeSinceStartup + 2f;
            while (spear.State != SpearState.Held && Time.realtimeSinceStartup < timeout)
            {
                yield return new WaitForFixedUpdate();
            }

            if (spear.State != SpearState.Held)
            {
                Fail($"expected Held after recall, got {spear.State}");
                yield break;
            }

            // Route acquisition checks isolate traversal geometry. Mobile magnetic
            // enemies could otherwise walk into a test ray and create a false hit.
            foreach (var enemy in FindObjectsByType<MagneticEnemy>(FindObjectsSortMode.None))
            {
                enemy.gameObject.SetActive(false);
            }

            yield return VerifyRouteAnchor(new Vector2(25f, 4.45f), new Vector2(25.8f, 11f), "subway-left-return");
            if (failed) yield break;
            yield return VerifyRouteAnchor(new Vector2(49.5f, 4.25f), new Vector2(39.5f, 12.3f), "construction-left-return");
            if (failed) yield break;
            yield return VerifyRouteAnchor(new Vector2(42f, 8.45f), new Vector2(54f, 14f), "crane-high-traverse", 2f);
            if (failed) yield break;
            yield return VerifyRouteAnchor(new Vector2(88.5f, 5.45f), new Vector2(86.5f, 14f), "facility-high-return");
            if (failed) yield break;
            yield return VerifyRouteAnchor(new Vector2(83.2f, 10.75f), new Vector2(92f, 7.6f), "power-exit-descent");
            if (failed) yield break;

            player.RecoverAt(gapStart);
            if (!spear.DebugThrowAt(gapAnchor))
            {
                Fail("mandatory-gap throw command rejected");
                yield break;
            }

            timeout = Time.realtimeSinceStartup + 2f;
            while (spear.State != SpearState.Anchored && Time.realtimeSinceStartup < timeout)
            {
                yield return new WaitForFixedUpdate();
            }

            if (spear.State != SpearState.Anchored)
            {
                Fail($"mandatory-gap anchor failed, state={spear.State}");
                yield break;
            }

            player.DebugSetMove(Vector2.right, true);
            player.DebugSetPull(true);
            timeout = Time.realtimeSinceStartup + 3.5f;
            while (!(player.transform.position.x >= landingThreshold && player.IsGrounded) && Time.realtimeSinceStartup < timeout)
            {
                yield return new WaitForFixedUpdate();
            }

            player.DebugSetPull(false);
            player.DebugSetMove(Vector2.zero, false);
            if (player.transform.position.x < landingThreshold || !player.IsGrounded)
            {
                Fail($"mandatory magnetic gap was not crossed, x={player.transform.position.x:0.00}");
                yield break;
            }

            Debug.Log("[MAGNETIC SPEAR SMOKE] PASS throw-anchor-pull-recall + mandatory-gap-checkpoint");
            yield return null;
            Application.Quit(0);
        }

        private IEnumerator VerifyRouteAnchor(Vector2 start, Vector2 target, string label, float tolerance = 1.1f)
        {
            player.RecoverAt(start);
            if (!spear.DebugThrowAt(target))
            {
                failed = true;
                Fail($"{label} throw command rejected");
                yield break;
            }

            var timeout = Time.realtimeSinceStartup + 2f;
            while (spear.State != SpearState.Anchored && Time.realtimeSinceStartup < timeout)
            {
                yield return new WaitForFixedUpdate();
            }

            if (spear.State != SpearState.Anchored || Vector2.Distance(spear.AnchorPosition, target) > tolerance)
            {
                failed = true;
                Fail($"{label} anchor failed, state={spear.State}, position={spear.AnchorPosition}");
                yield break;
            }

            spear.BeginReturn();
            timeout = Time.realtimeSinceStartup + 2f;
            while (spear.State != SpearState.Held && Time.realtimeSinceStartup < timeout)
            {
                yield return new WaitForFixedUpdate();
            }

            if (spear.State != SpearState.Held)
            {
                failed = true;
                Fail($"{label} recall failed, state={spear.State}");
            }
        }

        private static void Fail(string reason)
        {
            Debug.LogError($"[MAGNETIC SPEAR SMOKE] FAIL {reason}");
            Application.Quit(2);
        }
    }
}
