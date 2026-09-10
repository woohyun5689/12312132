using System;
using System.Collections.Generic;
using System.IO;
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
    public static partial class FoundryMapBuilder
    {
        private const string ScreenPassName = "화면 구성 · 산업 지구 옥상";
        private const string PendingScreenPassName = ScreenPassName + " · 적용 중단/진행 중";
        private const string IndustrialArt = "Assets/MagneticSpearPrototype/Art/ImportedBackgrounds/";
        private static readonly Vector2[] RooftopAnchors =
        {
            new(18, 20), new(30, 25), new(43, 29), new(54, 38),
            new(46, 47), new(34, 50), new(47, 55), new(61, 57),
            new(76, 54), new(89, 51), new(103, 43), new(115, 36),
            new(127, 31), new(140, 28), new(153, 23), new(166, 22), new(181, 21), new(193, 20)
        };
        private static readonly Vector3[] RooftopDecks =
        {
            // left edge, top, width. Tall building masses make the landable silhouette legible.
            new(-4, 9, 24), new(27, 17, 10), new(49, 31, 11),
            new(28, 43, 12), new(63, 46, 8), new(82, 44, 10),
            new(110, 28, 14), new(139, 18, 10), new(162, 12, 10), new(179, 11, 17)
        };

        [MenuItem("Tools/자기창/실제 맵/산업 지구 화면·옥상 동선 적용")]
        [CliCommand("foundry_apply_screen_pass", "Back up Foundry, dress the existing campaign with imported industrial art and reauthor only its first rooftop room.")]
        public static object ApplyScreenCompositionPass()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈춘 뒤 적용하세요.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) throw new InvalidOperationException("IronFoundry 씬을 먼저 여세요.");
            var stage = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<FoundryStageController>()).Single();
            if (stage.transform.Find(PendingScreenPassName))
                throw new InvalidOperationException("이전 화면 구성 적용이 완료되지 않았습니다. " +
                    "Assets/MagneticSpearPrototype/Scenes/Backups의 해당 IronFoundry_BeforeScreenComposition 백업으로 " +
                    "IronFoundry 씬을 복구한 뒤 다시 적용하세요. 현재 씬은 자동으로 되돌리지 않았습니다.");
            if (stage.transform.Find(ScreenPassName))
                return new { applied = false, message = "이미 적용된 씬입니다. 현재 타일맵에서 직접 편집할 수 있습니다." };
            if (stage.layoutVersion != 5) throw new InvalidOperationException("16개 챌린지 구역 버전의 씬에서 사용하세요.");

            var sprites = new[] { "Far", "Mid", "Near" }.Select(layer =>
                AssetDatabase.LoadAssetAtPath<Sprite>(IndustrialArt + "Parallax/Catalog/IndustrialNeon/IndustrialNeon_" + layer + ".png")).ToArray();
            var sourceRule = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>("Assets/MagneticSpearPrototype/Data/Tiles/CompactRoad/Themes/IndustrialNeon_CompactRoad_RuleOverrideTile.asset");
            var props = AssetDatabase.LoadAllAssetsAtPath(IndustrialArt + "MapObjects/Themes/IndustrialNeon/IndustrialNeon_Props.png").OfType<Sprite>().OrderBy(s => s.name).ToArray();
            if (sprites.Any(s => s == null) || sourceRule == null || props.Length != 12)
                throw new InvalidOperationException("기존 산업 배경·룰타일·오브젝트 리소스를 확인하세요.");
            var rule = FoundryScaleRule(sourceRule);
            Directory.CreateDirectory("Assets/MagneticSpearPrototype/Scenes/Backups");
            string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeScreenComposition.unity");
            if (!EditorSceneManager.SaveScene(scene, backup, true)) throw new IOException("씬 백업에 실패했습니다.");
            BindFlowAssets(stage);
            var root = Child(stage.transform, PendingScreenPassName);
            var scenery = Child(root.transform, "건축 소품 · 충돌 없음").transform;
            RebuildRooftopEntrance(stage);
            RestyleCampaign(stage, rule, props, scenery);
            BuildRooftopDressing(props, scenery);

            var backdrop = Child(root.transform, "원경·중경·근경 · 스테이지 고정");
            var renderers = new List<SpriteRenderer>();
            foreach (string layer in new[] { "원경", "중경", "근경" })
            {
                var layerRoot = Child(backdrop.transform, layer);
                for (int row = -1; row <= 1; row++)
                    for (int column = -1; column <= 1; column++)
                        renderers.Add(Child(layerRoot.transform, $"배경 {column}, {row}").AddComponent<SpriteRenderer>());
            }
            stage.cameraOrthographicSize = 12.5f;
            stage.ApplyAuthoredCameraSettings();
            stage.stageCamera.transform.position = new Vector3(13.5f, 14.5f, -10f);
            backdrop.AddComponent<FoundryBackdropLayers>().Configure(stage.stageCamera, renderers.ToArray(), sprites, new Vector2(13.5f, 21f), 78f);
            var originalSky = stage.transform.Find("Atmosphere - Steel Blue Sky");
            if (originalSky) originalSky.gameObject.SetActive(false);
            stage.routeRoomNames[0] = "산업 지구 / 옥상 진입";
            stage.routeRoomHints[0] = "높은 고정점으로 올라가 반대편 옥상에 착지하세요.";
            stage.routeRoomTargetSeconds[0] = 70;
            stage.GetComponent<PrototypeWorldAuthoring>().RefreshChildren();
            foreach (var map in stage.GetComponentsInChildren<Tilemap>())
            {
                map.CompressBounds();
                map.RefreshAllTiles();
                var collider = map.GetComponent<TilemapCollider2D>();
                if (collider) collider.ProcessTilemapChanges();
            }
            EditorUtility.SetDirty(stage);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            root.name = ScreenPassName;
            try
            {
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("변경한 씬 저장에 실패했습니다. 백업: " + backup);
            }
            catch
            {
                root.name = PendingScreenPassName;
                EditorSceneManager.MarkSceneDirty(scene);
                throw;
            }
            FrameEntrance();
            Debug.Log("[FOUNDRY SCREEN] Imported industrial art, 3-layer parallax, RuleTile terrain, rooftop entry. Backup: " + backup);
            return new { applied = true, backup, scene = scene.path, rooftopAnchors = RooftopAnchors.Length, backdropSprites = renderers.Count, preservedLaterRooms = 15 };
        }

        [CliCommand("foundry_finish_screen_pass", "Refresh authored terrain colliders and save the current screen pass after an interrupted editor refresh.")]
        public static object FinishScreenPass()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) throw new InvalidOperationException("Foundry 씬을 여세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || !stage.transform.Find(ScreenPassName)) throw new InvalidOperationException("적용할 화면 구성이 없습니다.");
            var sourceRule = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>("Assets/MagneticSpearPrototype/Data/Tiles/CompactRoad/Themes/IndustrialNeon_CompactRoad_RuleOverrideTile.asset");
            var scaledRule = FoundryScaleRule(sourceRule);
            stage.GetComponentsInChildren<Tilemap>().Single(m => m.name == "01_Steel_NoStick").SwapTile(sourceRule, scaledRule);
            foreach (var map in stage.GetComponentsInChildren<Tilemap>())
            {
                map.RefreshAllTiles();
                var collider = map.GetComponent<TilemapCollider2D>();
                if (collider) collider.ProcessTilemapChanges();
            }
            EditorUtility.SetDirty(stage);
            AssetDatabase.SaveAssets();
            bool saved = EditorSceneManager.SaveScene(scene);
            return new { saved, scene = scene.path };
        }

        private static RuleOverrideTile FoundryScaleRule(RuleOverrideTile source)
        {
            // Reuse the texture and rules, but match this stage's 0.5m cells. The shared
            // atlas importer belongs to the other scene and must retain its 16 PPU.
            string path = AssetFolder + "/IndustrialNeon_HalfMetre_RuleTile.asset";
            var result = AssetDatabase.LoadAssetAtPath<RuleOverrideTile>(path);
            if (result) return result;
            if (!source || !source.m_Tile) throw new InvalidOperationException("원본 룰타일이 없습니다.");
            result = ScriptableObject.CreateInstance<RuleOverrideTile>();
            result.name = "산업 지형 · 0.5칸 룰타일";
            result.m_Tile = source.m_Tile;
            AssetDatabase.CreateAsset(result, path);
            foreach (var pair in source.m_Sprites)
            {
                var sprite = pair.m_OverrideSprite ? pair.m_OverrideSprite : pair.m_OriginalSprite;
                if (!sprite) continue;
                Vector2 pivot = new Vector2(sprite.pivot.x / sprite.rect.width, sprite.pivot.y / sprite.rect.height);
                var scaled = Sprite.Create(sprite.texture, sprite.rect, pivot, sprite.pixelsPerUnit * 2f, 0, SpriteMeshType.FullRect);
                scaled.name = sprite.name + "_HalfMetre";
                AssetDatabase.AddObjectToAsset(scaled, result);
                result[pair.m_OriginalSprite] = scaled;
            }
            result.Override();
            EditorUtility.SetDirty(result);
            return result;
        }

        private static void RebuildRooftopEntrance(FoundryStageController stage)
        {
            // Bound this edit to room 01 only. Room 02 begins at x214; its transfer is kept from x196.
            foreach (var map in new[] { steel, magnetic, hooks, hazards, back, girders, windows, trim })
                Fill(map, null, -5, -10, 201, 80);
            foreach (Transform sign in signs)
                if (sign.position.x < 196) sign.gameObject.SetActive(false);
            foreach (Transform station in checkpoints)
                if (station.position.x < 196) station.gameObject.SetActive(false);

            Solid(-5, -8, 1, 76);
            Solid(-5, 65, 201, 2);
            // Building faces have deliberately unequal elevations and silhouette widths.
            float[] depths = { 15, 14, 22, 7, 6, 28, 17, 12, 9, 8 };
            for (int i = 0; i < RooftopDecks.Length; i++)
            {
                var deck = RooftopDecks[i];
                Deck(deck.x, deck.y, deck.z, depths[i]);
            }
            // Optional catch ledges break long falls without flattening the main route.
            Deck(39, 10, 6, 2); Deck(66, 22, 6, 2); Deck(96, 15, 6, 2);
            Stick(49, 24, 0.5f, 6); Stick(36.5f, 12, 0.5f, 4);
            foreach (var anchor in RooftopAnchors) Hook(anchor.x, anchor.y);
            Danger(20, -7, 176, 1);
            FlowCheckpoint(8, 9, "옥상 진입");
            FlowCheckpoint(54, 31, "상층 발판");
            FlowCheckpoint(86, 44, "지붕 연결로");
            FlowCheckpoint(116, 28, "하강 착지대");
            FlowCheckpoint(186, 11, "다음 구역 입구");
            stage.playerStart.position = new Vector3(8f, 9.05f, 0f);
            stage.playerStart.GetComponent<PrototypeSpawnAuthoring>().Configure(PrototypeSpawnKind.Player,
                stage.playerStart.position, Vector2.one, authoredSpawnId: "FOUNDRY_START");
            FlowArrow(new Vector2(16, 11), new Vector2(1, 1).normalized);
            FlowArrow(new Vector2(54, 33), new Vector2(-1, 1).normalized);
            FlowArrow(new Vector2(33, 45), Vector2.right);
            FlowArrow(new Vector2(88, 46), new Vector2(1, -1).normalized);
            FlowArrow(new Vector2(184, 13), Vector2.right);
        }

        private static void RestyleCampaign(FoundryStageController stage, TileBase rule, Sprite[] props, Transform scenery)
        {
            // ColliderType.Grid is configured on every rule. Only steel imagery is replaced.
            steel.SwapTile(steelTile, rule);
            steel.color = new Color(0.68f, 0.72f, 0.78f, 1f);
            magnetic.color = new Color(0.65f, 0.9f, 0.91f, 1f);
            hooks.color = new Color(0.76f, 0.96f, 0.94f, 1f);
            back.GetComponent<TilemapRenderer>().enabled = false;
            girders.color = new Color(0.64f, 0.67f, 0.75f, 0.75f);
            windows.color = new Color(0.72f, 0.66f, 0.58f, 0.6f);
            foreach (Transform child in signs)
            {
                if (child.name == "Route Chamber Backplate" || child.name == "Chamber Structural Spine")
                    child.gameObject.SetActive(false);
                var text = child.GetComponent<TextMesh>();
                if (text != null)
                {
                    text.characterSize = Mathf.Min(text.characterSize, 0.045f);
                    text.color = new Color(0.48f, 0.55f, 0.6f, 0.75f);
                }
                foreach (var renderer in child.GetComponentsInChildren<SpriteRenderer>())
                    if (renderer.name.Contains("Arrow")) renderer.color = new Color(0.92f, 0.61f, 0.25f, 0.7f);
            }
            foreach (var marker in stage.GetComponentsInChildren<FoundryStageMarker>())
            {
                if (marker.lamp) marker.lamp.transform.localScale = new Vector3(0.2f, 2.7f, 1f);
                if (marker.transform.position.x >= 196 && !marker.exit)
                {
                    PutProp(scenery, props[2], (Vector2)marker.transform.position + Vector2.left * 2.5f, 3.7f, new Color(0.6f, 0.65f, 0.7f));
                    PutProp(scenery, props[11], (Vector2)marker.transform.position + Vector2.down * 3.2f, 6f, new Color(0.4f, 0.46f, 0.54f));
                }
            }
        }

        private static void BuildRooftopDressing(Sprite[] props, Transform scenery)
        {
            PutProp(scenery, props[0], new Vector2(-0.5f, 9), 6.5f, Color.white);
            PutProp(scenery, props[2], new Vector2(3.5f, 9), 4f, Color.white);
            PutProp(scenery, props[4], new Vector2(17.5f, 9), 4.4f, Color.white);
            PutProp(scenery, props[1], new Vector2(30, 17), 4.8f, Color.white);
            PutProp(scenery, props[7], new Vector2(57, 31), 4.4f, Color.white);
            PutProp(scenery, props[2], new Vector2(30, 43), 3.4f, Color.white);
            PutProp(scenery, props[3], new Vector2(84, 44), 4.5f, Color.white);
            PutProp(scenery, props[5], new Vector2(118, 28), 5f, Color.white);
            PutProp(scenery, props[4], new Vector2(165, 12), 4f, Color.white);
            foreach (var deck in RooftopDecks)
            {
                for (float x = deck.x + 2f; x < deck.x + deck.z - 1f; x += 5.5f)
                    PutProp(scenery, props[9], new Vector2(x, deck.y - 6.2f), 5.6f, new Color(0.46f, 0.5f, 0.6f));
                // Small amber roof lip: guide the landing edge without outlining the entire block.
                RectSprite(scenery, "착지면 표시", new Vector2(deck.x + deck.z * 0.5f, deck.y - 0.06f),
                    new Vector2(Mathf.Min(deck.z - 2, 7), 0.07f), new Color(0.6f, 0.7f, 0.72f), 6);
            }
            foreach (var anchor in RooftopAnchors)
                PutProp(scenery, props[11], anchor + new Vector2(0, 0.7f), 3f, new Color(0.45f, 0.55f, 0.63f));
        }

        private static void PutProp(Transform parent, Sprite sprite, Vector2 bottom, float width, Color color)
        {
            var obj = Child(parent, sprite.name);
            var renderer = obj.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.color = color;
            renderer.sortingOrder = 5;
            float scale = width / Mathf.Max(0.01f, sprite.bounds.size.x);
            obj.transform.localScale = new Vector3(scale, scale, 1);
            obj.transform.position = bottom + Vector2.up * (sprite.bounds.size.y * scale * 0.5f - 0.18f * scale);
        }

        [CliCommand("foundry_screen_pass_status", "Read the scene presentation setup and starter route without changing it.")]
        public static object ScreenPassStatus()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage) throw new InvalidOperationException("Foundry 스테이지가 없습니다.");
            var layers = stage.GetComponentInChildren<FoundryBackdropLayers>();
            var maps = stage.GetComponentsInChildren<Tilemap>();
            var grid = stage.transform.Find("GRID - 0.5m Tiles").GetComponent<Grid>();
            var solid = maps.Single(m => m.name == "01_Steel_NoStick");
            var magnet = maps.Single(m => m.name == "02_Cyan_Stickable");
            var sampleSprite = solid.GetSprite(grid.WorldToCell(new Vector3(8f, 8f, 0f)));
            var spriteSize = sampleSprite ? sampleSprite.bounds.size : Vector3.zero;
            bool supports = RooftopDecks.All(d =>
            {
                var cell = grid.WorldToCell(new Vector3(d.x + d.z * 0.5f, d.y - 0.1f));
                return solid.HasTile(cell) || magnet.HasTile(cell);
            });
            return new
            {
                scene = stage.gameObject.scene.path, sceneDirty = stage.gameObject.scene.isDirty,
                applied = stage.transform.Find(ScreenPassName) != null,
                pending = stage.transform.Find(PendingScreenPassName) != null,
                gridCellSize = new { x = grid.cellSize.x, y = grid.cellSize.y },
                sampledSolidHasSprite = sampleSprite != null,
                solidSpriteBoundsSize = new { x = spriteSize.x, y = spriteSize.y },
                orthographicSize = stage.stageCamera.orthographicSize,
                visibleWorldWidth = stage.stageCamera.orthographicSize * 2f * 16f / 9f,
                visibleWorldHeight = stage.stageCamera.orthographicSize * 2f,
                backdropSprites = layers ? layers.GetComponentsInChildren<SpriteRenderer>().Length : 0,
                safeDecksHaveSolidSupport = supports, firstAnchorFromSpawn = Vector2.Distance(stage.playerStart.position, RooftopAnchors[0]),
                maxNeighborAnchorSpacing = Enumerable.Range(0, RooftopAnchors.Length - 1).Max(i => Vector2.Distance(RooftopAnchors[i], RooftopAnchors[i + 1])),
                checkpoints = stage.GetComponentsInChildren<FoundryStageMarker>().Count(m => !m.exit),
                rooms = stage.routeRoomNames.Length,
                note = "지형 지지·간격 점검입니다. 전체 16개 구역의 클리어 가능성을 보장하는 플레이테스트는 아닙니다."
            };
        }
    }
}
