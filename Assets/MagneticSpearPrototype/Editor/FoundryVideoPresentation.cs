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
        private const string VideoMaterialFolder = AssetFolder + "/VideoAtmosphere";
        private const string VideoArchitectureName = "월드 고정 중경 건축 · 충돌 없음";

        /// <summary>
        /// Dresses all authored route sections without altering traversal geometry.
        /// Returns a newly-created hazard-grid material for the caller's danger fields.
        /// The caller owns scene backup, Undo, save and full-pass cleanup.
        /// </summary>
        public static Material ApplyVideoPresentation(FoundryStageController stage, Transform root,
            FoundryRouteSection[] sections)
        {
            if (!stage || !root || sections == null || sections.Length == 0)
                throw new ArgumentException("스테이지, 새 적용 루트, 구역 기록이 필요합니다.");
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("플레이를 멈춘 뒤 화면 구성을 적용하세요.");
            if (root.Find(VideoArchitectureName))
                throw new InvalidOperationException("새 적용 루트에 중경 건축이 이미 있습니다.");
            var backdrop = stage.GetComponentInChildren<FoundryBackdropLayers>(true);
            if (!backdrop || backdrop.GetComponentsInChildren<SpriteRenderer>(true).Length != 27)
                throw new InvalidOperationException("기존 패럴랙스 배경 27개를 먼저 준비하세요.");
            var tone = Shader.Find("MagneticSpear/Foundry Sprite Tone");
            var grade = Shader.Find("Hidden/MagneticSpear/Foundry Pixel Grade");
            var grid = Shader.Find("MagneticSpear/Foundry Hazard Grid");
            if (!tone || !grade || !grid) throw new InvalidOperationException("영상 분석용 셰이더가 준비되지 않았습니다.");
            var storefronts = LoadVideoSprites(IndustrialArt + "MapObjects/Catalog/Storefront.png");
            var machines = LoadVideoSprites(IndustrialArt + "MapObjects/Themes/IndustrialNeon/IndustrialNeon_Props.png");
            if (storefronts.Length == 0 || machines.Length == 0)
                throw new InvalidOperationException("기존 Storefront / IndustrialNeon 소품 스프라이트가 필요합니다.");
            var plain = whiteSprite;
            if (!plain)
            {
                var tile = AssetDatabase.LoadAssetAtPath<Tile>(AssetFolder + "/Decoration_White.asset");
                plain = tile ? tile.sprite : null;
            }
            if (!plain) throw new InvalidOperationException("기존 흰색 도형 스프라이트가 없습니다.");

            if (!AssetDatabase.IsValidFolder(VideoMaterialFolder))
                AssetDatabase.CreateFolder(AssetFolder, "VideoAtmosphere");
            // Always allocate new material assets. Earlier scene backups retain
            // their own material references, even when the pass is applied twice.
            var terrain = NewVideoMaterial(tone, "전경 · 검은 구조물");
            SetVideoTone(terrain, 0.26f, -0.008f, 0.22f, 0f, new Color(0.05f, 0.071f, 0.067f), 0.071f);
            terrain.SetColor("_ShadowTint", new Color(0.065f, 0.09f, 0.082f));
            terrain.SetFloat("_ShadowStrength", 0.55f);
            var far = NewVideoMaterial(tone, "원경 · 밝은 회청록 도시");
            SetVideoTone(far, 1.18f, 0.025f, 0.48f, 0.34f, new Color(0.38f, 0.47f, 0.48f), 0.76f);
            var middle = NewVideoMaterial(tone, "중경 · 도시 이미지");
            SetVideoTone(middle, 0.94f, 0.015f, 0.42f, 0.24f, new Color(0.27f, 0.34f, 0.34f), 0.58f);
            var near = NewVideoMaterial(tone, "근경 · 도시 이미지");
            SetVideoTone(near, 0.78f, 0.012f, 0.38f, 0.20f, new Color(0.23f, 0.29f, 0.29f), 0.46f);
            var facade = NewVideoMaterial(tone, "중경 · 고정 건물과 패널");
            SetVideoTone(facade, 1f, 0f, 0.62f, 0.025f, new Color(0.22f, 0.28f, 0.28f), 0.50f);
            facade.SetFloat("_SurfaceDetail", 0.16f);
            facade.SetFloat("_SurfacePixelsPerUnit", 16f);
            var detail = NewVideoMaterial(tone, "중경 · 기존 상점과 설비");
            SetVideoTone(detail, 0.94f, 0.015f, 0.44f, 0.14f, new Color(0.22f, 0.28f, 0.28f), 0.48f);
            var device = NewVideoMaterial(tone, "장치 · 작은 청록 표시");
            SetVideoTone(device, 0.9f, 0f, 0.85f, 0f, Color.black, 0.92f);
            device.SetFloat("_Emission", 0.05f);
            var post = NewVideoMaterial(grade, "후처리 · 절제한 국소 발광");
            var danger = NewVideoMaterial(grid, "위험 · 반투명 붉은 격자");

            var tilemaps = stage.GetComponentsInChildren<Tilemap>(true);
            foreach (var map in tilemaps)
            {
                if (map.name == "01_Steel_NoStick" || map.name == "02_Cyan_Stickable")
                {
                    map.color = Color.white;
                    map.GetComponent<TilemapRenderer>().sharedMaterial = terrain;
                    EditorUtility.SetDirty(map);
                    EditorUtility.SetDirty(map.GetComponent<TilemapRenderer>());
                }
                else if (map.name == "03_Cyan_AirHooks_PassThrough")
                {
                    map.color = Color.white;
                    map.GetComponent<TilemapRenderer>().sharedMaterial = device;
                    EditorUtility.SetDirty(map);
                }
            }
            var layerMaterials = new[] { far, middle, near };
            foreach (var renderer in backdrop.GetComponentsInChildren<SpriteRenderer>(true))
            {
                renderer.color = Color.white;
                renderer.sharedMaterial = layerMaterials[Mathf.Clamp((renderer.sortingOrder + 120) / 10, 0, 2)];
                EditorUtility.SetDirty(renderer);
            }
            // Preserve the existing camera binding, artwork, fixed origin and
            // parallax factors. Architectural detail below has no follow script.
            backdrop.RefreshPositions();
            var effect = stage.stageCamera.GetComponent<FoundryPixelAtmosphere>() ??
                         stage.stageCamera.gameObject.AddComponent<FoundryPixelAtmosphere>();
            effect.gradeMaterial = post;
            effect.ConfigureRestrainedCityGrade();
            EditorUtility.SetDirty(effect);

            foreach (var renderer in stage.GetComponentsInChildren<MeshRenderer>(true))
                if (renderer.sharedMaterial && renderer.sharedMaterial.shader &&
                    renderer.sharedMaterial.shader.name == "MagneticSpear/Foundry Light Shaft")
                    renderer.enabled = false;

            var architecture = Child(root, VideoArchitectureName).transform;
            int buildingCount = PopulateVideoArchitecture(architecture, sections, plain, facade, detail, storefronts, machines);
            Debug.Log("[FOUNDRY VIDEO PRESENTATION] 월드 고정 중경 건물 " + buildingCount + "개, 구역 " + sections.Length + "개");
            foreach (var material in new[] { terrain, far, middle, near, facade, detail, device, post, danger })
                EditorUtility.SetDirty(material);
            return danger;
        }

        [CliCommand("foundry_enable_facade_weathering", "Enable static 16px-per-unit weathering only on existing VideoAtmosphere facade materials. Does not rebuild or reassign scene renderers.")]
        public static object EnableFacadeWeathering()
        {
            if (!AssetDatabase.IsValidFolder(VideoMaterialFolder))
                throw new InvalidOperationException("VideoAtmosphere 재질 폴더가 없습니다.");
            var materials = AssetDatabase.FindAssets("t:Material", new[] { VideoMaterialFolder })
                .Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<Material>)
                .Where(material => material && material.name == "중경 · 고정 건물과 패널" &&
                    material.shader && material.shader.name == "MagneticSpear/Foundry Sprite Tone").ToArray();
            if (materials.Length == 0) throw new InvalidOperationException("적용할 고정 건물 재질이 없습니다.");
            foreach (var material in materials)
                if (!material.HasProperty("_SurfaceDetail") || !material.HasProperty("_SurfacePixelsPerUnit"))
                    throw new InvalidOperationException("표면 세부 묘사 셰이더를 먼저 컴파일하세요.");
            Undo.RecordObjects(materials, "고정 중경 표면 질감 켜기");
            foreach (var material in materials)
            {
                material.SetFloat("_SurfaceDetail", 0.16f);
                material.SetFloat("_SurfacePixelsPerUnit", 16f);
                EditorUtility.SetDirty(material);
            }
            AssetDatabase.SaveAssets();
            return new { enabled = true, materialCount = materials.Length, detail = 0.16f, pixelsPerUnit = 16,
                materials = materials.Select(AssetDatabase.GetAssetPath).ToArray() };
        }

        [CliCommand("foundry_refine_video_facades", "Back up the active Foundry scene and rebuild only its video-pass fixed facades with dense windows and mounted services. Terrain, camera and materials stay unchanged.")]
        public static object RefineVideoFacades()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("플레이를 멈추세요.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) throw new InvalidOperationException("현재 Foundry 씬에서 실행하세요.");
            var stage = scene.GetRootGameObjects().SelectMany(obj => obj.GetComponentsInChildren<FoundryStageController>(true)).FirstOrDefault();
            var pass = stage ? stage.transform.Find(VideoPassName) : null;
            var current = pass ? pass.Find(VideoArchitectureName) : null;
            var route = pass ? pass.GetComponent<FoundryCampaignRoute>() : null;
            if (!current || !route || route.sections == null)
                throw new InvalidOperationException("현재 영상 적용 패스의 중경 건축과 구역 기록이 필요합니다. stage="+(stage?stage.name:"null")+" pass="+(pass?pass.name:"null")+" current="+(current?current.name:"null")+" route="+(route?route.name:"null"));
            string pendingName = VideoArchitectureName + " · 교체 준비";
            if (pass.Find(pendingName)) throw new InvalidOperationException("중경 교체 준비 루트가 이미 있습니다. 이전 실행 상태를 확인하세요.");
            var currentRenderers = current.GetComponentsInChildren<SpriteRenderer>(true);
            var facadeSource = currentRenderers.FirstOrDefault(renderer => renderer.name == "회청록 외벽");
            var detailSource = currentRenderers.FirstOrDefault(renderer => renderer.name.EndsWith(" · 후면 설비"));
            if (!facadeSource || !detailSource || !facadeSource.sprite || !facadeSource.sharedMaterial || !detailSource.sharedMaterial)
                throw new InvalidOperationException("현재 중경의 원본 스프라이트와 재질 참조가 없습니다.");
            var storefronts = LoadVideoSprites(IndustrialArt + "MapObjects/Catalog/Storefront.png");
            var machines = LoadVideoSprites(IndustrialArt + "MapObjects/Themes/IndustrialNeon/IndustrialNeon_Props.png");
            if (storefronts.Length == 0 || machines.Length == 0) throw new InvalidOperationException("기존 소품 이미지가 없습니다.");
            string backup = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeFacadeDetail.unity");
            if (!EditorSceneManager.SaveScene(scene, backup, true)) throw new InvalidOperationException("중경 수정 전 백업에 실패했습니다.");
            var replacement = Child(pass, pendingName).transform;
            int count;
            try
            {
                count = PopulateVideoArchitecture(replacement, route.sections, facadeSource.sprite,
                    facadeSource.sharedMaterial, detailSource.sharedMaterial, storefronts, machines);
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(replacement.gameObject);
                throw;
            }
            // This hierarchy exceeds Unity's object-Undo size limit. The scene
            // copy above is the explicit recovery mechanism for this bulk pass.
            UnityEngine.Object.DestroyImmediate(current.gameObject);
            replacement.name = VideoArchitectureName;
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            return new { refined = true, saved, buildings = count, backup,
                scope = "Only fixed video-pass facade objects; same cells, materials and camera" };
        }

        [CliCommand("foundry_seal_facade_rows", "Extend only the fixed facade backing rectangles so vertically stacked building rows do not leave floating horizontal sky seams.")]
        public static object SealVideoFacadeRows()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈추세요.");
            var scene=SceneManager.GetActiveScene();
            if(scene.path!=ScenePath) throw new InvalidOperationException("IronFoundry 씬이 필요합니다.");
            var route=UnityEngine.Object.FindObjectsByType<FoundryCampaignRoute>(FindObjectsSortMode.None)
                .Single(r=>r.gameObject.scene==scene && r.sections.Length==16);
            var architecture=route.transform.Find(VideoArchitectureName);
            if(!architecture) throw new InvalidOperationException("영상 중경이 없습니다.");
            int changed=0;
            foreach(var renderer in architecture.GetComponentsInChildren<SpriteRenderer>())
            {
                if(renderer.name!="회청록 외벽" || renderer.bounds.size.y>=36) continue;
                Undo.RecordObject(renderer.transform,"건물 층 연결");
                var scale=renderer.transform.localScale; scale.y*=36/renderer.bounds.size.y;
                renderer.transform.localScale=scale; changed++;
            }
            Undo.FlushUndoRecordObjects();
            EditorSceneManager.MarkSceneDirty(scene);
            return new { changed,saved=EditorSceneManager.SaveScene(scene) };
        }

        private static int PopulateVideoArchitecture(Transform architecture, FoundryRouteSection[] sections,
            Sprite plain, Material facade, Material detail, Sprite[] storefronts, Sprite[] machines)
        {
            var cells = new Dictionary<Vector2Int, int>();
            for (int sectionIndex = 0; sectionIndex < sections.Length; sectionIndex++)
            {
                var line = sections[sectionIndex]?.centerline;
                if (line == null || line.Length == 0) continue;
                CollectVideoArchitectureCells(cells, line[0], sectionIndex);
                for (int segment = 1; segment < line.Length; segment++)
                {
                    int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(line[segment - 1], line[segment]) / 10f));
                    for (int step = 1; step <= steps; step++)
                        CollectVideoArchitectureCells(cells, Vector2.Lerp(line[segment - 1], line[segment], step / (float)steps), sectionIndex);
                }
            }
            var sectionRoots = new Transform[sections.Length];
            foreach (var cell in cells.OrderBy(item => item.Value).ThenBy(item => item.Key.x).ThenBy(item => item.Key.y))
            {
                int owner = cell.Value;
                if (!sectionRoots[owner]) sectionRoots[owner] = Child(architecture,
                    (sections[owner].roomNumber).ToString("00") + " · " + sections[owner].title).transform;
                AddVideoFacade(sectionRoots[owner], cell.Key, plain, facade, detail, storefronts, machines);
            }
            return cells.Count;
        }

        private static Sprite[] LoadVideoSprites(string path) => AssetDatabase.LoadAllAssetsAtPath(path)
            .OfType<Sprite>().OrderBy(sprite => sprite.name).ToArray();

        private static Material NewVideoMaterial(Shader shader, string label)
        {
            var material = new Material(shader) { name = label };
            string path = AssetDatabase.GenerateUniqueAssetPath(VideoMaterialFolder + "/" + label + ".mat");
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static void SetVideoTone(Material material, float exposure, float brightness, float saturation,
            float fog, Color fogColor, float ceiling)
        {
            material.SetColor("_Color", Color.white);
            material.SetColor("_ShadowTint", new Color(0.085f, 0.095f, 0.10f));
            material.SetFloat("_ShadowStrength", 0.12f);
            material.SetFloat("_Exposure", exposure);
            material.SetFloat("_Brightness", brightness);
            material.SetFloat("_Saturation", saturation);
            material.SetFloat("_Fog", fog);
            material.SetColor("_FogColor", fogColor);
            material.SetFloat("_LuminanceCeiling", ceiling);
            material.SetFloat("_Lift", 0f);
            material.SetFloat("_Emission", 0f);
            material.SetFloat("_EmissionThreshold", 0.78f);
        }

        private static void CollectVideoArchitectureCells(Dictionary<Vector2Int, int> cells, Vector2 point, int owner)
        {
            // Cover a gameplay frame around every horizontal or vertical segment.
            // Deduplication is global, including overlapping/backtracking paths.
            point.y += 4f;
            int minX = Mathf.FloorToInt((point.x - 23f) / 18f);
            int maxX = Mathf.FloorToInt((point.x + 23f) / 18f);
            int minY = Mathf.FloorToInt((point.y - 15f) / 32f);
            int maxY = Mathf.FloorToInt((point.y + 15f) / 32f);
            for (int x = minX; x <= maxX; x++)
                for (int y = minY; y <= maxY; y++)
                {
                    var cell = new Vector2Int(x, y);
                    if (!cells.ContainsKey(cell)) cells.Add(cell, owner);
                }
        }

        private static void AddVideoFacade(Transform parent, Vector2Int cell, Sprite plain, Material facade,
            Material detail, Sprite[] storefronts, Sprite[] machines)
        {
            int seed = unchecked(cell.x * 73856093 ^ cell.y * 19349663 ^ 0x2173);
            var random = new System.Random(seed);
            float width = VideoRange(random, 13.6f, 16.8f);
            float height = VideoRange(random, 36f, 38f);
            Vector2 center = new Vector2((cell.x + 0.5f) * 18f + VideoRange(random, -0.5f, 0.5f),
                (cell.y + 0.5f) * 32f + VideoRange(random, -1.1f, 1.1f));
            var building = Child(parent, "건물 " + cell.x + "," + cell.y + " · 고정 위치").transform;
            building.position = center;
            float value = VideoRange(random, 0.86f, 1.14f);
            var bodyColor = new Color(57f / 255f * value, 72f / 255f * value, 72f / 255f * value);
            VideoRect(building, "회청록 외벽", center, new Vector2(width, height), bodyColor, -56, plain, facade);
            VideoRect(building, "측면 음영", center + Vector2.right * (width * 0.5f - 0.9f),
                new Vector2(1.8f, height), bodyColor * 0.82f, -55, plain, facade);
            VideoRect(building, "옥상 돌출 마감", center + Vector2.up * (height * 0.5f - 0.18f),
                new Vector2(width + 0.45f, 0.36f), bodyColor * 1.12f, -53, plain, facade);

            // Keep maintenance panels at storey scale; a whole gameplay viewport
            // must not become a single blank inset rectangle.
            for (int panel = 0; panel < 4; panel++)
            {
                Vector2 size = new Vector2(VideoRange(random, width * 0.28f, width * 0.51f), VideoRange(random, 3.2f, 5f));
                Vector2 position = center + new Vector2(VideoRange(random, -width * 0.19f, width * 0.15f),
                    height * (0.35f - panel * 0.23f));
                VideoRect(building, "설비 패널 테두리", position, size, bodyColor * 0.78f, -53, plain, facade);
                VideoRect(building, "설비 패널 안쪽", position + new Vector2(0.1f, -0.12f),
                    size - Vector2.one * 0.30f, bodyColor * 1.035f, -52, plain, facade);
            }
            VideoRect(building, "수직 배관", center + new Vector2(-width * 0.39f, VideoRange(random, -2f, 2f)),
                new Vector2(0.22f, height * 0.73f), bodyColor * 1.22f, -50, plain, facade);

            int band = 0;
            for (float localY = -height * 0.5f + 2f; localY < height * 0.5f - 1.2f;
                 localY += VideoRange(random, 3.1f, 3.8f), band++)
            {
                float y = center.y + localY;
                int lights = random.Next(3, 5);
                float bandWidth = width * VideoRange(random, 0.68f, 0.79f);
                float left = center.x - bandWidth * 0.5f + VideoRange(random, -0.35f, 0.35f);
                for (int light = 0; light < lights; light++)
                {
                    float segmentWidth = VideoRange(random, 0.75f, Mathf.Min(1.75f, bandWidth / lights - 0.4f));
                    float windowHeight = VideoRange(random, 0.42f, 0.82f);
                    Vector2 position = new Vector2(left + bandWidth * (light + 0.5f) / lights,
                        y + VideoRange(random, -0.12f, 0.12f));
                    bool unlit = random.NextDouble() < 0.21;
                    var color = unlit ? new Color(0.18f, 0.24f, 0.25f)
                        : random.NextDouble() < 0.32 ? new Color(0.60f, 0.57f, 0.39f)
                        : new Color(0.39f, 0.54f, 0.52f);
                    VideoRect(building, "작은 창 프레임", position,
                        new Vector2(segmentWidth + 0.20f, windowHeight + 0.18f), bodyColor * 0.60f, -50, plain, facade);
                    VideoRect(building, "층별 작은 창", position + Vector2.up * 0.035f,
                        new Vector2(segmentWidth, windowHeight), color, -49, plain, facade);
                    if ((band + light) % 3 == 0)
                        VideoRect(building, "창 중앙 금속살", position,
                            new Vector2(0.075f, windowHeight), bodyColor * 0.62f, -48, plain, facade);
                }
                float ledgeWidth = bandWidth * VideoRange(random, 0.60f, 0.93f);
                VideoRect(building, "층간 배선 홈", new Vector2(center.x - 0.3f, y - 0.82f),
                    new Vector2(ledgeWidth, 0.09f), bodyColor * 0.67f, -50, plain, facade);
                if (band % 2 == 0)
                    VideoRect(building, "배선 홈 가장자리", new Vector2(center.x - 0.3f, y - 0.94f),
                        new Vector2(ledgeWidth, 0.065f), bodyColor * 1.20f, -49, plain, facade);
            }
            float pipeX = center.x + width * 0.34f;
            VideoRect(building, "가는 수직 전선", new Vector2(pipeX, center.y),
                new Vector2(0.08f, height * 0.86f), bodyColor * 0.51f, -47, plain, facade);
            for (int clip = 0; clip < 5; clip++)
                VideoRect(building, "배관 고정 클립", new Vector2(center.x - width * 0.39f, center.y + (clip - 2) * 4.8f),
                    new Vector2(0.48f, 0.12f), bodyColor * 0.79f, -47, plain, facade);

            // Service sprites are smaller, with an explicit frame, shelf and
            // wall brackets. They read as attached machinery rather than pickups.
            for (int service = 0; service < 2; service++)
            {
                var sprite = machines[random.Next(machines.Length)];
                float serviceWidth = VideoRange(random, 2.1f, 3.2f);
                float serviceHeight = serviceWidth * sprite.bounds.size.y / sprite.bounds.size.x;
                Vector2 position = center + new Vector2(service == 0 ? width * 0.15f : -width * 0.20f,
                    service == 0 ? height * 0.13f : -height * 0.20f);
                VideoRect(building, "설비 벽 장착 프레임", position,
                    new Vector2(serviceWidth + 0.48f, serviceHeight + 0.42f), bodyColor * 0.66f, -46, plain, facade);
                VideoProp(building, sprite, position, serviceWidth,
                    new Color(0.88f, 0.94f, 0.91f), -45, detail);
                AddVideoShelf(building, position + Vector2.down * (serviceHeight * 0.5f + 0.1f),
                    serviceWidth + 0.65f, bodyColor, plain, facade);
            }
            if (random.NextDouble() < 0.38)
            {
                var shop = storefronts[random.Next(storefronts.Length)];
                float shopWidth = VideoRange(random, 4.1f, 6.0f);
                float shopHeight = shopWidth * shop.bounds.size.y / shop.bounds.size.x;
                Vector2 position = center + new Vector2(VideoRange(random, -2f, 1f), -height * 0.34f);
                VideoProp(building, shop, position, shopWidth, new Color(0.90f, 0.94f, 0.91f), -45, detail);
                AddVideoShelf(building, position + Vector2.down * (shopHeight * 0.5f + 0.06f),
                    shopWidth + 0.7f, bodyColor, plain, facade);
            }
            for (int sign = 0; sign < 2; sign++)
            {
                Vector2 signCenter = center + new Vector2(sign == 0 ? width * 0.20f : -width * 0.19f,
                    sign == 0 ? height * 0.30f : -height * 0.05f);
                float signWidth = VideoRange(random, 2.0f, 3.5f);
                VideoRect(building, "빈 광고판 · 문구 편집 위치", signCenter,
                    new Vector2(signWidth, 0.84f), sign == 0 ? new Color(0.44f, 0.33f, 0.34f)
                        : new Color(0.32f, 0.47f, 0.43f), -46, plain, facade);
                VideoRect(building, "간판 하단 얇은 조명", signCenter + Vector2.down * 0.43f,
                    new Vector2(signWidth + 0.12f, 0.075f), new Color(0.58f, 0.62f, 0.50f), -45, plain, facade);
            }
        }

        private static void AddVideoShelf(Transform parent, Vector2 position, float width, Color bodyColor,
            Sprite plain, Material material)
        {
            VideoRect(parent, "설비 받침대", position, new Vector2(width, 0.21f), bodyColor * 0.61f, -44, plain, material);
            for (int side = -1; side <= 1; side += 2)
                VideoRect(parent, "벽 고정 브래킷", position + new Vector2(side * width * 0.32f, -0.28f),
                    new Vector2(0.17f, 0.58f), bodyColor * 0.58f, -45, plain, material);
        }

        private static float VideoRange(System.Random random, float minimum, float maximum) =>
            Mathf.Lerp(minimum, maximum, (float)random.NextDouble());

        private static SpriteRenderer VideoRect(Transform parent, string label, Vector2 center, Vector2 size,
            Color color, int order, Sprite sprite, Material material)
        {
            var obj = Child(parent, label);
            obj.transform.position = center;
            var renderer = obj.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.color = new Color(color.r, color.g, color.b, 1f);
            renderer.sortingOrder = order;
            renderer.sharedMaterial = material;
            Vector3 parentScale = parent.lossyScale;
            obj.transform.localScale = new Vector3(size.x / sprite.bounds.size.x / parentScale.x,
                size.y / sprite.bounds.size.y / parentScale.y, 1f);
            return renderer;
        }

        private static void VideoProp(Transform parent, Sprite sprite, Vector2 center, float width,
            Color color, int order, Material material)
        {
            float height = width * sprite.bounds.size.y / Mathf.Max(0.01f, sprite.bounds.size.x);
            VideoRect(parent, sprite.name + " · 후면 설비", center, new Vector2(width, height),
                color, order, sprite, material);
        }
    }
}
