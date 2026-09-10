using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

namespace MagneticSpearPrototype.Editor
{
    public static partial class FoundryMapBuilder
    {
        private const string SpatialSpriteFolder = AssetFolder + "/SpatialBackdropSprites";
        private const string SpatialBackdropRootName = "공간 배경 · 기존 도시 이미지 3중 겹침";

        [CliCommand("foundry_ground_spatial_backdrop",
            "Back up the active Foundry scene, preserve the previous backdrop inactive, and rebuild only the spatial city layers with grounded textured supports. No terrain, shader or camera changes.")]
        public static object GroundSpatialBackdrop()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("플레이를 멈춘 뒤 배경 기초를 적용하세요.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) throw new InvalidOperationException("IronFoundry 씬에서 실행하세요.");
            var stage = UnityEngine.Object.FindFirstObjectByType<FoundryStageController>();
            var route = stage ? stage.GetComponentsInChildren<FoundryCampaignRoute>()
                .SingleOrDefault(candidate => candidate.name == SpatialPassName) : null;
            Transform current = route ? route.transform.Find(SpatialBackdropRootName) : null;
            if (!current || route.sections == null || route.sections.Length != 16)
                throw new InvalidOperationException("현재 공간 재설계의 16구역과 배경 루트가 필요합니다.");
            string backup = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeGroundedBackdrop.unity");
            if (!EditorSceneManager.SaveScene(scene, backup, true))
                throw new InvalidOperationException("배경 교체 전 씬 백업에 실패했습니다.");

            string preservedName = SpatialBackdropRootName + " · 기초 연결 전 보존 " +
                                   DateTime.Now.ToString("yyyyMMdd_HHmmss");
            current.name = preservedName;
            current.gameObject.SetActive(false);
            int count;
            try
            {
                count = BuildSpatialBackdrop(stage, route.transform, route.sections);
                AssetDatabase.SaveAssets();
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("배경 변경 후 씬 저장 실패");
            }
            catch
            {
                Transform partial = route.transform.Find(SpatialBackdropRootName);
                if (partial)
                {
                    partial.name = SpatialBackdropRootName + " · 적용 실패 보존 " + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                    partial.gameObject.SetActive(false);
                }
                current.name = SpatialBackdropRootName;
                current.gameObject.SetActive(true);
                EditorSceneManager.MarkSceneDirty(scene);
                throw;
            }
            return new { rebuilt = true, sprites = count, backup, preservedInactive = preservedName,
                scope = "Only city backdrop placement and existing-image structural supports" };
        }

        /// <summary>
        /// Scene-authored depth composition, not another screen-sized facade grid.
        /// The existing 27 parallax renderers, their images and material values are
        /// untouched. These local districts are stationary, collider-free pieces
        /// of the user's existing transparent IndustrialNeon artwork.
        /// </summary>
        public static int BuildSpatialBackdrop(FoundryStageController stage, Transform parent,
            FoundryRouteSection[] sections)
        {
            if (!stage || !parent || sections == null || sections.Length == 0)
                throw new ArgumentException("공간 배경에는 스테이지, 새 부모, 구역 경로가 필요합니다.");
            if (parent.Find(SpatialBackdropRootName))
                throw new InvalidOperationException("공간 배경이 이미 있습니다. 새 적용 루트에서 실행하세요.");

            // Read existing presets only. This pass changes shape, overlap and
            // placement; it deliberately has no SetFloat / SetColor / new shader.
            Material distant = SpatialExistingMaterial("중경 · 도시 이미지");
            Material middle = SpatialExistingMaterial("근경 · 도시 이미지");
            Material close = SpatialExistingMaterial("중경 · 기존 상점과 설비");
            Sprite[] city = SpatialCitySlices();
            Sprite support = SpatialFoundationSlice();
            Tilemap[] terrain = stage.GetComponentsInChildren<Tilemap>()
                .Where(map => map.name == "01_Steel_NoStick" || map.name == "02_Cyan_Stickable").ToArray();
            if (terrain.Length != 2) throw new InvalidOperationException("배경 기초를 맞출 현재 충돌 타일맵 두 개가 필요합니다.");
            float lowestFoundation = sections.Where(section => section?.centerline != null)
                .SelectMany(section => section.centerline).Min(point => point.y) - 42f;
            Sprite[] shops = LoadVideoSprites(IndustrialArt + "MapObjects/Catalog/Storefront.png");
            Sprite[] machines = LoadVideoSprites(IndustrialArt + "MapObjects/Themes/IndustrialNeon/IndustrialNeon_Props.png");
            if (shops.Length == 0 || machines.Length == 0)
                throw new InvalidOperationException("기존 상점과 산업 설비 스프라이트가 필요합니다.");

            var root = Child(parent, SpatialBackdropRootName).transform;
            var placedCenters = new List<Vector2>();
            int spriteCount = 0;
            foreach (FoundryRouteSection section in sections)
            {
                if (section?.centerline == null || section.centerline.Length < 2) continue;
                Transform district = Child(root, section.roomNumber.ToString("00") + " · " + section.title).transform;
                Transform distanceLayer = Child(district, "01 · 뒤쪽 도시 · 투명 틈 유지 · 충돌 없음").transform;
                Transform middleLayer = Child(district, "02 · 서로 겹치는 공장 · 충돌 없음").transform;
                Transform closeLayer = Child(district, "03 · 가까운 설비와 상점 · 충돌 없음").transform;
                List<Vector2> nodes = SpatialDistrictNodes(section.centerline);
                for (int index = 0; index < nodes.Count; index++)
                {
                    Vector2 point = nodes[index];
                    // A return route sees the same fixed district from its other
                    // side instead of stacking a duplicate city at each visit.
                    if (placedCenters.Any(previous => Mathf.Abs(previous.x - point.x) < 17f &&
                                                      Mathf.Abs(previous.y - point.y) < 15f)) continue;
                    placedCenters.Add(point);
                    var random = new System.Random(section.roomNumber * 1723 + index * 367 + 91);
                    int variant = (section.roomNumber + index) % 4;
                    float hand = ((section.roomNumber + index) & 1) == 0 ? -1f : 1f;

                    // 1. A broad detailed skyline behind the playable opening.
                    // Its varying tower heights leave the original far image
                    // visible above and between the transparent structures.
                    Sprite distantSprite = city[variant];
                    float distantWidth = distantSprite.bounds.size.x * VideoRange(random, 1.85f, 2.10f);
                    var distantRenderer = SpatialPlacedSprite(distanceLayer, "뒤 도시 " + index.ToString("00"), distantSprite,
                        point + new Vector2(hand * 4.5f, -18f), distantWidth, -94, distant,
                        (index & 1) == 1);
                    spriteCount++;
                    spriteCount += SpatialConnectFoundation(distantRenderer, support, terrain, lowestFoundation);

                    // 2. Offset a different, smaller silhouette in front. Both
                    // scale and base level vary; there is no 18 x 32 metre wall
                    // grid or repeated rectangular backing filling the viewport.
                    Sprite middleSprite = city[(variant + 2) % 4];
                    float middleWidth = middleSprite.bounds.size.x * VideoRange(random, 1.55f, 1.80f);
                    var middleRenderer = SpatialPlacedSprite(middleLayer, "엇갈린 중경 " + index.ToString("00"), middleSprite,
                        point + new Vector2(-hand * 10f, -11f + VideoRange(random, -2.5f, 1f)),
                        middleWidth, -79, middle, false);
                    spriteCount++;
                    spriteCount += SpatialConnectFoundation(middleRenderer, support, terrain, lowestFoundation);

                    // 3. Only an edge of the opening carries close machinery.
                    // These detailed raster silhouettes replace the oversized
                    // flat panel, rather than disguising it with more windows.
                    Sprite nearSprite = city[4 + (section.roomNumber + index) % 3];
                    float closeWidth = VideoRange(random, 12f, 17f);
                    var closeRenderer = SpatialPlacedSprite(closeLayer, "가까운 설비 " + index.ToString("00"), nearSprite,
                        point + new Vector2(hand * VideoRange(random, 11f, 16f), -8.5f),
                        closeWidth, -64, close, (index & 1) == 0);
                    spriteCount++;
                    spriteCount += SpatialConnectFoundation(closeRenderer, support, terrain, lowestFoundation);
                }
                // Loose props used to inherit the airborne sampling height.
                // Mount them only where an existing real roof supports their
                // whole footprint; do not introduce more suspended PNG bottoms.
                if (section.safeLandings != null)
                    for (int landing = 1; landing < section.safeLandings.Length; landing += 3)
                    {
                        Vector2 point = section.safeLandings[landing];
                        bool useShop = (landing + section.roomNumber) % 2 == 0;
                        Sprite prop = useShop ? shops[(landing + section.roomNumber) % shops.Length] :
                            machines[new[] { 0, 2, 3, 7, 9 }[(landing + section.roomNumber) % 5] % machines.Length];
                        float width = useShop ? 4.6f : 3.0f;
                        if (!SpatialFindRoof(terrain, point.x, width, point.y + .4f, point.y - 1f, 1f, out float roof)) continue;
                        SpatialPlacedSprite(closeLayer, "지붕에 놓인 기존 " + (useShop ? "상점 " : "설비 ") + landing,
                            prop, new Vector2(point.x, roof - .05f), width, -57, close, false);
                        spriteCount++;
                    }
            }
            Debug.Log("[FOUNDRY SPATIAL BACKDROP] 구역 " + sections.Length + "개 / 도시 묶음 " +
                      placedCenters.Count + "개 / 기존 이미지 배치 " + spriteCount +
                      "개. 기존 패럴랙스, 재질, 카메라, 충돌 지형은 변경하지 않았습니다.");
            return spriteCount;
        }

        private static int SpatialConnectFoundation(SpriteRenderer skyline, Sprite columnSprite,
            Tilemap[] terrain, float lowestFoundation)
        {
            Bounds bounds = skyline.bounds;
            float baseY = bounds.min.y;
            float width = bounds.size.x;
            float centerX = bounds.center.x;
            if (SpatialFindRoof(terrain, centerX, width, baseY + .2f, baseY - 8f, .85f, out float broadRoof))
            {
                // Let the actual foreground roof mask the cut edge. The city
                // silhouette remains at its native aspect ratio; no stretching.
                skyline.transform.position += Vector3.up * (broadRoof - .25f - baseY);
                return 0;
            }

            // A high district must physically read as part of a tower, rather
            // than a rectangular picture hovering over the lower-floor view.
            // Narrow textured piers carry its lower beam to real terrain. The
            // space between the piers stays transparent, unlike the old wall.
            float columnWidth = Mathf.Clamp(width * .23f, 3.0f, 5.8f);
            int count = width > 24f ? 2 : 1;
            int created = 0;
            for (int column = 0; column < count; column++)
            {
                float offset = count == 1 ? 0f : (column == 0 ? -1f : 1f) * width * .29f;
                float x = centerX + offset;
                float bottom = lowestFoundation;
                if (SpatialFindRoof(terrain, x, columnWidth, baseY - .1f, lowestFoundation, .7f, out float roof))
                    bottom = roof - .35f;
                float height = baseY + .18f - bottom;
                if (height < .1f) continue;

                var obj = Child(skyline.transform.parent, skyline.name + " · 하부 연결동 " + (column + 1));
                var renderer = obj.AddComponent<SpriteRenderer>();
                renderer.sprite = columnSprite;
                renderer.sharedMaterial = skyline.sharedMaterial;
                renderer.sortingOrder = skyline.sortingOrder - 1;
                renderer.color = Color.white;
                renderer.drawMode = SpriteDrawMode.Tiled;
                renderer.tileMode = SpriteTileMode.Continuous;
                float scale = columnWidth / columnSprite.bounds.size.x;
                renderer.size = new Vector2(columnSprite.bounds.size.x, height / scale);
                obj.transform.localScale = Vector3.one * scale;
                obj.transform.position = new Vector3(x, bottom, 0f);
                created++;
            }
            return created;
        }

        private static bool SpatialFindRoof(Tilemap[] terrain, float centerX, float width,
            float maximumY, float minimumY, float requiredCoverage, out float roof)
        {
            const int samples = 7;
            for (float y = Mathf.Ceil(maximumY * 2f) * .5f; y >= minimumY; y -= .5f)
            {
                int covered = 0;
                for (int sample = 0; sample < samples; sample++)
                {
                    float x = centerX + width * Mathf.Lerp(-.46f, .46f, sample / (float)(samples - 1));
                    Vector3 point = new Vector3(x, y - .15f, 0f);
                    if (terrain.Any(map => map.HasTile(map.WorldToCell(point)))) covered++;
                }
                if (covered / (float)samples < requiredCoverage) continue;
                roof = y;
                return true;
            }
            roof = minimumY;
            return false;
        }

        private static Sprite SpatialFoundationSlice()
        {
            const string name = "IndustrialNeon_Spatial_Foundation";
            string path = SpatialSpriteFolder + "/" + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (existing) return existing;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(
                IndustrialArt + "Parallax/Catalog/IndustrialNeon/IndustrialNeon_Mid.png");
            // The source's fully opaque 120 x 92px windowed lower factory body.
            // Tile this real image vertically; never stretch a single bottom
            // pixel row and never fill the gap with a monochrome rectangle.
            var sprite = Sprite.Create(texture, new Rect(680, 160, 120, 92),
                new Vector2(.5f, 0f), 32f, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            AssetDatabase.CreateAsset(sprite, path);
            return sprite;
        }

        private static List<Vector2> SpatialDistrictNodes(Vector2[] line)
        {
            var nodes = new List<Vector2> { line[0] + Vector2.up * 4f };
            float carry = 0f;
            for (int segment = 1; segment < line.Length; segment++)
            {
                Vector2 delta = line[segment] - line[segment - 1];
                float length = delta.magnitude;
                if (length < 0.1f) continue;
                // Vertical passages need closer changes of skyline height, but
                // a horizontal run should not repeat the same tower every step.
                float stride = Mathf.Abs(delta.y) > Mathf.Abs(delta.x) ? 22f : 31f;
                float distance = Mathf.Max(1f, stride - carry);
                while (distance <= length)
                {
                    nodes.Add(line[segment - 1] + delta * (distance / length) + Vector2.up * 4f);
                    distance += stride;
                }
                carry = Mathf.Max(0f, length - (distance - stride));
                // Avoid losing the local city at the top of an abrupt turn.
                if (segment < line.Length - 1 &&
                    (nodes[nodes.Count - 1] - (line[segment] + Vector2.up * 4f)).sqrMagnitude > 20f * 20f)
                {
                    nodes.Add(line[segment] + Vector2.up * 4f);
                    carry = 0f;
                }
            }
            Vector2 last = line[line.Length - 1] + Vector2.up * 4f;
            if ((nodes[nodes.Count - 1] - last).sqrMagnitude > 17f * 17f) nodes.Add(last);
            return nodes;
        }

        private static Material SpatialExistingMaterial(string name)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(VideoMaterialFolder + "/" + name + ".mat");
            if (!material) throw new InvalidOperationException("기존 화면 재질이 없습니다: " + name);
            return material;
        }

        private static Sprite[] SpatialCitySlices()
        {
            if (!AssetDatabase.IsValidFolder(SpatialSpriteFolder))
                AssetDatabase.CreateFolder(AssetFolder, "SpatialBackdropSprites");
            string prefix = IndustrialArt + "Parallax/Catalog/IndustrialNeon/IndustrialNeon_";
            var mid = AssetDatabase.LoadAssetAtPath<Texture2D>(prefix + "Mid.png");
            var near = AssetDatabase.LoadAssetAtPath<Texture2D>(prefix + "Near.png");
            if (!mid || !near) throw new InvalidOperationException("기존 산업 지구 Mid / Near 이미지가 없습니다.");

            // These rectangles were inspected against the 1672 x 941 original.
            // They only reference portions of the unchanged source PNG; the
            // original sprite importer and all existing references stay intact.
            var sources = new[] { mid, mid, mid, mid, near, near, near };
            var rectangles = new[]
            {
                new Rect(20, 143, 280, 260),
                new Rect(270, 143, 385, 476),
                new Rect(644, 143, 512, 415),
                new Rect(1120, 143, 535, 480),
                new Rect(30, 143, 515, 335),
                new Rect(615, 143, 395, 225),
                new Rect(1070, 143, 575, 500)
            };
            var sprites = new Sprite[rectangles.Length];
            for (int i = 0; i < sprites.Length; i++)
            {
                string assetPath = SpatialSpriteFolder + "/IndustrialNeon_Spatial_" + i.ToString("00") + ".asset";
                sprites[i] = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
                if (sprites[i]) continue;
                if (rectangles[i].xMax > sources[i].width || rectangles[i].yMax > sources[i].height)
                    throw new InvalidOperationException("기존 산업 지구 이미지 해상도가 변경되어 분할 범위를 다시 확인해야 합니다.");
                sprites[i] = Sprite.Create(sources[i], rectangles[i], new Vector2(0.5f, 0f), 32f,
                    0, SpriteMeshType.FullRect);
                sprites[i].name = "IndustrialNeon_Spatial_" + i.ToString("00");
                AssetDatabase.CreateAsset(sprites[i], assetPath);
            }
            return sprites;
        }

        private static SpriteRenderer SpatialPlacedSprite(Transform parent, string label, Sprite sprite,
            Vector2 bottom, float width, int order, Material material, bool flip)
        {
            var obj = Child(parent, label);
            var renderer = obj.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.sharedMaterial = material;
            renderer.sortingOrder = order;
            renderer.color = Color.white;
            renderer.flipX = flip;
            float scale = width / Mathf.Max(0.001f, sprite.bounds.size.x);
            obj.transform.localScale = Vector3.one * scale;
            // Both the imported props (centre pivot) and the city slices (bottom
            // pivot) share the same bottom-aligned placement contract.
            obj.transform.position = new Vector3(bottom.x - sprite.bounds.center.x * scale,
                bottom.y - sprite.bounds.min.y * scale, 0f);
            return renderer;
        }
    }
}
