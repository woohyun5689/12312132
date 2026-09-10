using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>
    /// Twenty-four roof-grounded vignettes, using only the unchanged IndustrialNeon
    /// artwork. No floating panels, new ground, camera changes or runtime generation.
    /// </summary>
    public static class FoundryBackdropDistrictComposition
    {
        private const string Art = "Assets/MagneticSpearPrototype/Art/ImportedBackgrounds/";
        private const string CityFolder = "Assets/MagneticSpearPrototype/Data/IronFoundry/SpatialBackdropSprites";
        private const string SliceFolder = CityFolder + "/DistrictComposition";
        private const float Inset = .32f, Margin = .35f;
        private static readonly string[] Identities =
        {
            "상층 송전실", "배관 정비동", "수직 압력 제어탑", "상부 교량 관제탑",
            "고압 변전소", "저층 하역·보관동", "배관 협곡의 송전탑", "고층 통신 제어실",
            "냉각 설비 구역", "저장·검수장", "압력 조절실", "최종 연결 관제동"
        };
        // 0/1 are complete vertical structures sliced from the existing Mid PNG.
        // 2/3/4 are the already-authored Near pipe, stair and pressure silhouettes.
        private static readonly int[] MainKinds = { 0, 2, 1, 0, 1, 3, 0, 1, 4, 3, 4, 1 };
        private static readonly float[] MainHeights = { 19, 11, 21, 23, 18, 10, 21, 22, 13, 10, 15, 23 };
        private static readonly int[] PropKinds = { 1, 0, 7, 11, 1, 3, 0, 2, 9, 5, 7, 8 };

        private sealed class Plan
        {
            public int room, landing, slot;
            public string identity;
            public Transform district;
            public float left, right, y, center, width;
            public FoundryBackdropDepthLayout.Entry[] old;
        }
        private sealed class PixelSource { public int width, height; public Color32[] pixels; }

        [MenuItem("Tools/자기창/화면/중후반 구역별 산업 배경 조합")]
        private static void MenuApply() => Apply();

        [CliCommand("foundry_backdrop_district_preflight", "Read the two intended roof locations per middle/late room before creating assets, scene objects or backups.")]
        public static object Preflight()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var layout = stage ? stage.GetComponentInChildren<FoundryBackdropDepthLayout>() : null;
            if (!stage || !layout) throw new InvalidOperationException("현재 Foundry 배경이 필요합니다.");
            var route = stage.GetComponentsInChildren<FoundryCampaignRoute>()
                .Single(r => r.sections?.Length == 16 && layout.transform.IsChildOf(r.transform));
            var maps = stage.GetComponentsInChildren<Tilemap>()
                .Where(m => m.name == "01_Steel_NoStick" || m.name == "02_Cyan_Stickable").ToArray();
            if (maps.Length != 2) throw new InvalidOperationException("현재 두 지형 타일맵이 필요합니다.");
            var plans = BuildPlans(route, layout, maps);
            return new { ready = plans.Count == 24, count = plans.Count,
                groups = plans.Select(p => new { room = p.room, landing = p.landing, identity = p.identity,
                    x = p.center, y = p.y, width = p.width, roofLeft = p.left, roofRight = p.right,
                    oldGroups = p.old.Length }).ToArray() };
        }

        [CliCommand("foundry_compose_backdrop_districts", "Compose two existing roof locations in every room 05-16, including room08 landing1 and room16 landing4, with complete landmarks, smaller rear structures and existing props. Original groups are preserved inactive; no scene save, map, camera, PNG or parallax changes.")]
        public static object Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈춘 뒤 구역 배경을 배치하세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var layout = stage ? stage.GetComponentInChildren<FoundryBackdropDepthLayout>() : null;
            if (!stage || !layout || !stage.gameObject.scene.path.EndsWith("/IronFoundry.unity"))
                throw new InvalidOperationException("IronFoundry의 현재 접지된 배경이 필요합니다.");
            var receipt = layout.GetComponent<FoundryBackdropDistrictState>();
            if (receipt && receipt.version >= 1) return new { applied = false, reason = "이미 적용한 수동 배치입니다. 재실행으로 덮어쓰지 않습니다.", status = Status() };
            var route = stage.GetComponentsInChildren<FoundryCampaignRoute>()
                .Single(r => r.sections?.Length == 16 && layout.transform.IsChildOf(r.transform));
            var maps = stage.GetComponentsInChildren<Tilemap>()
                .Where(m => m.name == "01_Steel_NoStick" || m.name == "02_Cyan_Stickable").ToArray();
            if (maps.Length != 2 || layout.GetComponentsInChildren<Collider2D>(true).Length != 0)
                throw new InvalidOperationException("기존 두 지형 타일맵과 충돌 없는 배경이 필요합니다.");

            // Preflight uses actual landing roofs, not whichever old skyline happens
            // to be nearest. Thus later-room screenshots cannot miss the changed roof.
            var plans = BuildPlans(route, layout, maps);
            if (plans.Count != 24) throw new InvalidOperationException("5~16구역 각각 두 접지 위치가 필요합니다. 현재 " + plans.Count);
            var materials = Enumerable.Range(0, 3).Select(layer => layout.Entries
                .Where(e => e.layer == layer && e.renderer && e.renderer.sharedMaterial)
                .Select(e => e.renderer.sharedMaterial).FirstOrDefault()).ToArray();
            if (materials.Any(m => !m)) throw new InvalidOperationException("기존 원경/중경/근경 배경 재질을 찾지 못했습니다.");
            var originals = AssetDatabase.LoadAllAssetsAtPath(Art + "MapObjects/Themes/IndustrialNeon/IndustrialNeon_Props.png")
                .OfType<Sprite>().OrderBy(s => s.name).ToArray();
            if (originals.Length != 12) throw new InvalidOperationException("기존 산업 소품 12개가 필요합니다.");

            string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeDistrictComposition.unity");
            if (!EditorSceneManager.SaveScene(stage.gameObject.scene, backup, true)) throw new IOException("구역 배경 변경 전 백업 실패");
            if (!AssetDatabase.IsValidFolder(SliceFolder)) AssetDatabase.CreateFolder(CityFolder, "DistrictComposition");
            var city = new[]
            {
                NativeSlice("Mid_ControlTower_A", Art + "Parallax/Catalog/IndustrialNeon/IndustrialNeon_Mid.png", new Rect(540, 143, 104, 476)),
                NativeSlice("Mid_ControlTower_B", Art + "Parallax/Catalog/IndustrialNeon/IndustrialNeon_Mid.png", new Rect(1440, 143, 112, 480)),
                AssetDatabase.LoadAssetAtPath<Sprite>(CityFolder + "/IndustrialNeon_Spatial_04.asset"),
                AssetDatabase.LoadAssetAtPath<Sprite>(CityFolder + "/IndustrialNeon_Spatial_05.asset"),
                AssetDatabase.LoadAssetAtPath<Sprite>(CityFolder + "/IndustrialNeon_Spatial_06.asset")
            };
            if (city.Any(s => !s)) throw new InvalidOperationException("기존 도시 실루엣 참조가 없습니다.");
            var cache = new Dictionary<Texture2D, PixelSource>();
            var props = originals.Select(sprite => TightProp(sprite, cache)).ToArray();

            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("중후반 두 지붕씩 기존 산업 배경 조합");
            Undo.RecordObject(layout, "배경 수동 배치 등록");
            Undo.RecordObjects(layout.Entries.Where(e => e.renderer)
                .SelectMany(e => new Object[] { e.renderer.transform, e.renderer.gameObject }).ToArray(), "기존 도시 비활성 보존");
            if (!receipt) receipt = Undo.AddComponent<FoundryBackdropDistrictState>(layout.gameObject);
            Undo.RecordObject(receipt, "구역 조합 기록");
            var completed = new List<FoundryBackdropDistrictState.Group>();
            var attachments = new List<(SpriteRenderer renderer, Plan plan, Vector2 bottom)>();
            try
            {
                layout.BeginManualEdit();
                foreach (var plan in plans)
                {
                    var created = new List<SpriteRenderer>();
                    var preserved = new List<SpriteRenderer>();
                    foreach (var old in plan.old)
                        if (old.renderer && old.renderer.gameObject.activeSelf)
                        {
                            old.renderer.gameObject.SetActive(false);
                            preserved.Add(old.renderer);
                        }
                    int style = plan.room - 5;
                    int mainKind = MainKinds[style];
                    if (plan.slot == 1 && mainKind < 2) mainKind = 1 - mainKind;
                    float hand = (plan.room + plan.slot) % 2 == 0 ? 1f : -1f;
                    float largeHeight = MainHeights[style] * (plan.slot == 0 ? 1f : .94f);
                    if (plan.room == 8 && plan.landing == 1) largeHeight = 23f;
                    if (plan.room == 16 && plan.landing == 4) largeHeight = 23f;

                    // The small rear structure has a separate center and half the
                    // landmark height. The same complete tower is never tiled in Y.
                    Place(plan, city[1 - (mainKind % 2)], "작은 뒤쪽 관제 실루엣", 0,
                        -hand * .27f, largeHeight * .52f, .29f, materials[0], created, attachments);
                    Place(plan, city[mainKind], "주역 " + plan.identity, 1,
                        hand * .11f, largeHeight, mainKind < 2 ? .43f : .78f, materials[1], created, attachments);
                    if (plan.room == 8 || plan.room == 16)
                        Place(plan, city[plan.room == 8 ? 3 : 2], "지붕에 연결된 낮은 교량 설비", 1,
                            -hand * .06f, 6.6f, .72f, materials[1], created, attachments);
                    var prop = props[PropKinds[style]];
                    float propHeight = plan.room == 8 || plan.room == 16 ? 4.4f : 3.3f;
                    Place(plan, prop, "기존 " + prop.name + " · " + plan.identity, 2,
                        -hand * .20f, propHeight, .42f, materials[2], created, attachments);
                    completed.Add(new FoundryBackdropDistrictState.Group
                    {
                        roomNumber = plan.room, landingIndex = plan.landing, identity = plan.identity,
                        roofLeft = plan.left, roofRight = plan.right, roofY = plan.y,
                        created = created.ToArray(), preservedInactive = preserved.ToArray()
                    });
                }
                layout.RebuildRegistration();
                layout.CommitManualEdits();
                foreach (var attachment in attachments)
                    layout.SetRoofAttachment(attachment.renderer, attachment.bottom,
                        attachment.plan.left, attachment.plan.right, attachment.plan.y);
                layout.Refresh();
                receipt.version = 1; receipt.groups = completed.ToArray(); receipt.sceneBackup = backup;
                EditorUtility.SetDirty(layout); EditorUtility.SetDirty(receipt);
                foreach (var sprite in city.Concat(props).Distinct()) AssetDatabase.SaveAssetIfDirty(sprite);
                EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
                Undo.CollapseUndoOperations(group);
                SceneView.RepaintAll();
                return new { applied = true, saved = false, backup, groups = completed.Count,
                    created = attachments.Count, next = "Run foundry_finish_backdrop_cut_edges, then foundry_backdrop_district_checks before saving.",
                    status = Status() };
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        private static List<Plan> BuildPlans(FoundryCampaignRoute route, FoundryBackdropDepthLayout layout, Tilemap[] maps)
        {
            var plans = new List<Plan>();
            foreach (var section in route.sections.Where(s => s.roomNumber >= 5 && s.roomNumber <= 16))
            {
                if (section.safeLandings == null || section.safeLandings.Length < 2)
                    throw new InvalidOperationException(section.roomNumber + "구역의 두 착지점이 필요합니다.");
                int second = section.roomNumber == 8 ? 1 : section.roomNumber == 16 ? 4 : section.safeLandings.Length / 2;
                second = Mathf.Clamp(second, 1, section.safeLandings.Length - 1);
                var district = layout.transform.Cast<Transform>().SingleOrDefault(t => t.name.StartsWith(section.roomNumber.ToString("00") + " · "));
                if (!district) throw new InvalidOperationException(section.roomNumber + "구역 배경 부모가 없습니다.");
                int slot = 0;
                foreach (int landing in new[] { 0, second })
                {
                    Vector2 point = section.safeLandings[landing];
                    if (!FindRoof(maps, point, out float left, out float right, out float y))
                        throw new InvalidOperationException(section.roomNumber + "구역 착지점 " + landing + "의 연속 지붕이 없습니다.");
                    float width = Mathf.Min(right - left - Margin * 2f, section.roomNumber == 8 || section.roomNumber == 16 ? 17f : 15f);
                    if (width < 5.5f) throw new InvalidOperationException(section.roomNumber + "구역 착지점 " + landing + "은 배경 조합에 너무 좁습니다.");
                    float center = Mathf.Clamp(point.x + (slot == 0 ? 1.1f : -.7f), left + Margin + width * .5f, right - Margin - width * .5f);
                    if (plans.Any(p => p.room == section.roomNumber && Mathf.Abs(p.y - y) < .01f && Mathf.Abs(p.center - center) < (p.width + width) * .35f))
                        throw new InvalidOperationException(section.roomNumber + "구역 두 배경 위치가 겹칩니다. 대표 착지점을 다시 선택하세요.");
                    var old = layout.Entries.Where(e => e.renderer && e.scaleSilhouette && e.renderer.gameObject.activeInHierarchy &&
                        e.renderer.transform.IsChildOf(district) && e.roofMounted && Mathf.Abs(e.roofY - y) < .1f &&
                        Mathf.Abs(e.renderer.bounds.center.x - center) <= width * .7f).ToArray();
                    plans.Add(new Plan { room = section.roomNumber, landing = landing, slot = slot++,
                        identity = Identities[section.roomNumber - 5], district = district,
                        left = left, right = right, y = y, center = center, width = width, old = old });
                }
            }
            return plans;
        }

        private static bool Solid(Tilemap[] maps, float x, float y) => maps.Any(map => map.HasTile(map.WorldToCell(new Vector3(x, y, 0))));
        private static bool RoofAt(Tilemap[] maps, float x, float y) => Solid(maps, x, y - .10f) &&
            Solid(maps, x, y - Inset - .10f) && !Solid(maps, x, y + .10f);
        private static bool FindRoof(Tilemap[] maps, Vector2 landing, out float left, out float right, out float y)
        {
            y = Mathf.Round(landing.y * 2f) * .5f;
            float center = Mathf.Floor(landing.x * 2f) * .5f + .25f;
            left = center - .25f; right = center + .25f;
            if (!RoofAt(maps, center, y)) return false;
            for (int i = 0; i < 256 && RoofAt(maps, left - .25f, y); i++) left -= .5f;
            for (int i = 0; i < 256 && RoofAt(maps, right + .25f, y); i++) right += .5f;
            return true;
        }

        private static void Place(Plan plan, Sprite sprite, string label, int layer, float offset,
            float desiredHeight, float widthFraction, Material material, List<SpriteRenderer> created,
            List<(SpriteRenderer renderer, Plan plan, Vector2 bottom)> attachments)
        {
            var layerRoot = plan.district.Cast<Transform>().FirstOrDefault(t => t.name.StartsWith((layer + 1).ToString("00") + " · "));
            if (!layerRoot) throw new InvalidOperationException(plan.room + "구역의 깊이층 " + layer + "가 없습니다.");
            float sourceWidth = sprite.bounds.size.x, sourceHeight = sprite.bounds.size.y;
            float scale = Mathf.Min(desiredHeight / sourceHeight, plan.width * widthFraction / sourceWidth);
            float width = sourceWidth * scale;
            float centerX = Mathf.Clamp(plan.center + offset * plan.width,
                plan.left + Margin + width * .5f, plan.right - Margin - width * .5f);
            var go = new GameObject("구역 " + plan.room.ToString("00") + " 지붕 " + plan.landing + " · " + label);
            go.transform.SetParent(layerRoot, false);
            var renderer = go.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite; renderer.sharedMaterial = material; renderer.color = Color.white;
            renderer.sortingOrder = layer == 0 ? -94 : layer == 1 ? -79 : -64;
            // Native texture orientation: do not mirror readable controls/props.
            var parentScale = layerRoot.lossyScale;
            go.transform.localScale = new Vector3(scale / parentScale.x, scale / parentScale.y, 1f);
            Vector2 bottom = new Vector2(centerX, plan.y - Inset);
            go.transform.position = new Vector3(centerX - sprite.bounds.center.x * scale,
                bottom.y - sprite.bounds.min.y * scale, 0f);
            Undo.RegisterCreatedObjectUndo(go, "기존 산업 이미지 지붕 배치");
            created.Add(renderer); attachments.Add((renderer, plan, bottom));
        }

        private static Sprite NativeSlice(string name, string texturePath, Rect rect)
        {
            string path = SliceFolder + "/" + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (existing) return existing;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            if (!texture || rect.xMin < 0 || rect.yMin < 0 || rect.xMax > texture.width || rect.yMax > texture.height)
                throw new InvalidOperationException("기존 이미지의 Sprite 분할 범위를 확인하세요: " + name);
            var sprite = Sprite.Create(texture, rect, new Vector2(.5f, 0f), 32f, 0, SpriteMeshType.FullRect);
            sprite.name = name; AssetDatabase.CreateAsset(sprite, path); return sprite;
        }

        private static Sprite TightProp(Sprite imported, Dictionary<Texture2D, PixelSource> cache)
        {
            if (!cache.TryGetValue(imported.texture, out var source))
            {
                var copy = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                try
                {
                    if (!ImageConversion.LoadImage(copy, File.ReadAllBytes(AssetDatabase.GetAssetPath(imported.texture))))
                        throw new IOException("기존 소품 PNG 읽기 실패");
                    source = new PixelSource { width = copy.width, height = copy.height, pixels = copy.GetPixels32() };
                    cache.Add(imported.texture, source);
                }
                finally { Object.DestroyImmediate(copy); }
            }
            var rect = imported.rect;
            int x0 = Mathf.RoundToInt(rect.xMin), x1 = Mathf.RoundToInt(rect.xMax);
            int y0 = Mathf.RoundToInt(rect.yMin), y1 = Mathf.RoundToInt(rect.yMax);
            int left = x1, right = x0, bottom = y1, top = y0;
            for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++)
                if (source.pixels[y * source.width + x].a >= 128)
                { left = Mathf.Min(left, x); right = Mathf.Max(right, x); bottom = Mathf.Min(bottom, y); top = Mathf.Max(top, y); }
            if (left > right || bottom > top) throw new InvalidOperationException("소품의 실제 불투명 바닥을 찾지 못했습니다: " + imported.name);
            left = Mathf.Max(x0, left - 1); right = Mathf.Min(x1 - 1, right + 1); top = Mathf.Min(y1 - 1, top + 1);
            return NativeSlice(imported.name + "_Grounded", AssetDatabase.GetAssetPath(imported.texture),
                new Rect(left, bottom, right - left + 1, top - bottom + 1));
        }

        [CliCommand("foundry_backdrop_district_checks", "Read the twenty-four authored district groups and verify existing-image references, original roof support, larger landmark/smaller rear-scale separation and preservation. Does not edit the scene.")]
        public static object Status()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var layout = stage ? stage.GetComponentInChildren<FoundryBackdropDepthLayout>() : null;
            var receipt = layout ? layout.GetComponent<FoundryBackdropDistrictState>() : null;
            if (!receipt || receipt.version < 1) return new { applied = false };
            var maps = stage.GetComponentsInChildren<Tilemap>()
                .Where(m => m.name == "01_Steel_NoStick" || m.name == "02_Cyan_Stickable").ToArray();
            var failures = new List<string>();
            if (receipt.groups.Length != 24) failures.Add("중후반 24개 지붕 조합이 아닙니다.");
            foreach (var group in receipt.groups)
            {
                if (group.created.Length < 3 || group.created.Length > 4) failures.Add(group.roomNumber + "구역 조합 개수 오류");
                var landmark = group.created.FirstOrDefault(r => r && r.name.Contains(" · 주역 "));
                var rear = group.created.FirstOrDefault(r => r && r.name.Contains(" · 작은 뒤쪽 관제 실루엣"));
                if (!landmark || !rear || landmark.bounds.size.x * landmark.bounds.size.y < rear.bounds.size.x * rear.bounds.size.y * 1.5f)
                    failures.Add(group.roomNumber + "구역 큰 랜드마크/작은 원경 크기 분리 부족");
                foreach (var renderer in group.created)
                {
                    if (!renderer || !renderer.sprite || !renderer.gameObject.activeInHierarchy) { failures.Add(group.roomNumber + "구역 새 배경 누락"); continue; }
                    var b = renderer.bounds;
                    if (b.min.x < group.roofLeft + Margin - .01f || b.max.x > group.roofRight - Margin + .01f ||
                        Mathf.Abs(b.min.y - (group.roofY - Inset)) > .01f) failures.Add("지붕 밖 배경: " + renderer.name);
                    int samples = Mathf.Max(1, Mathf.CeilToInt(b.size.x / .125f));
                    for (int i = 0; i <= samples; i++)
                        if (!RoofAt(maps, Mathf.Lerp(b.min.x + .002f, b.max.x - .002f, i / (float)samples), group.roofY))
                        { failures.Add("연속 지붕 지지 실패: " + renderer.name); break; }
                    string source = AssetDatabase.GetAssetPath(renderer.sprite.texture);
                    if (!source.StartsWith(Art, StringComparison.Ordinal) || !source.Contains("IndustrialNeon"))
                        failures.Add("원래 산업 이미지가 아닌 참조: " + renderer.name);
                    var entry = layout.Entries.FirstOrDefault(e => e.renderer == renderer);
                    if (entry == null || !entry.roofMounted) failures.Add("수동 배경 등록/접지 기준 누락: " + renderer.name);
                }
                foreach (var old in group.preservedInactive)
                    if (!old || old.gameObject.activeSelf) failures.Add("기존 배경 비활성 보존 실패");
            }
            for (int room = 5; room <= 16; room++)
                if (receipt.groups.Count(g => g.roomNumber == room) != 2) failures.Add(room + "구역 두 위치 미충족");
            if (!receipt.groups.Any(g => g.roomNumber == 8 && g.landingIndex == 1) ||
                !receipt.groups.Any(g => g.roomNumber == 16 && g.landingIndex == 4)) failures.Add("사용자 지적 위치가 조합에 포함되지 않았습니다.");
            if (layout.GetComponentsInChildren<Collider2D>(true).Length != 0) failures.Add("배경에 Collider가 있습니다.");
            return new { applied = true, passed = failures.Count == 0, groups = receipt.groups.Length,
                sprites = receipt.groups.Sum(g => g.created.Length), failures = failures.ToArray(),
                rooms = receipt.groups.Select(g => new { room = g.roomNumber, landing = g.landingIndex, identity = g.identity,
                    count = g.created.Length, roofLeft = g.roofLeft, roofRight = g.roofRight, roofY = g.roofY,
                    maximumHeight = g.created.Where(r => r).Select(r => r.bounds.size.y).DefaultIfEmpty().Max() }).ToArray(),
                saved = false, backup = receipt.sceneBackup };
        }
    }
}
