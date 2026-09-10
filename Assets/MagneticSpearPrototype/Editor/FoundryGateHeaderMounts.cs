using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Static visual joins between the existing checkpoint gate headers and their ceilings.</summary>
    public static class FoundryGateHeaderMounts
    {
        public const string TexturePath = "Assets/MagneticSpearPrototype/Art/StageGates/FoundryGateHeaderMount.png";
        public const string HeaderName = "GateHeaderMount - Static steel lintel";
        private const string ScenePath = "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity";
        private const int Width = 64, Height = 32, PixelsPerUnit = 128, HeaderOrder = 3;
        private const float CeilingOverlap = .08f, HeaderOverlap = .10f, Tolerance = .006f;

        private sealed class Artwork
        {
            public int width, height;
            public Color32[] pixels;
            public int[] top;
            public RectInt opaque;
        }

        private sealed class Plan
        {
            public FoundryStageGate2D gate;
            public Artwork closedArt, openArt;
            public float left, right, ceiling, closedHeader, openHeader, bottom, top;
            public Vector3 localPosition;
            public Vector2 localSize;
        }

        private sealed class Context
        {
            public Scene scene;
            public FoundryStageController stage;
            public FoundryStageGate2D[] gates;
            public Tilemap[] terrain;
            public readonly List<Plan> plans = new();
            public readonly List<string> issues = new();
            public bool Solid(float x, float y) => terrain.Any(t => t.HasTile(t.WorldToCell(new Vector3(x, y, 0f))));
        }

        [CliCommand("foundry_gate_header_preflight", "Read both gate PNG silhouettes and actual ceiling tiles for all 22 checkpoints. Plan only a static visual lintel; does not edit assets or scenes.")]
        public static object Preflight()
        {
            var context = ReadContext();
            return Report(context, false);
        }

        [MenuItem("Tools/자기창/스테이지 문/천장과 문 상부 연결")]
        [CliCommand("foundry_apply_gate_headers", "Create native pixel lintel art and add or update one static sliced SpriteRenderer behind each checkpoint gate's two original states. Verifies all existing gate/collider/transform/checkpoint data unchanged. No automatic scene save.")]
        public static object Apply()
        {
            var context = ReadContext();
            Require(context.issues.Count == 0, string.Join("; ", context.issues));
            string before = ProtectedFingerprint(context);
            var sprite = PrepareSprite();
            Undo.IncrementCurrentGroup();
            int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("문 위 빈 공간을 천장에 연결");
            int created = 0, updated = 0;
            try
            {
                foreach (var plan in context.plans)
                {
                    var child = plan.gate.transform.Find(HeaderName);
                    if (!child)
                    {
                        var node = new GameObject(HeaderName, typeof(SpriteRenderer));
                        SceneManager.MoveGameObjectToScene(node, context.scene);
                        Undo.RegisterCreatedObjectUndo(node, "문 상부 연결판");
                        Undo.SetTransformParent(node.transform, plan.gate.transform, "문 상부 연결판 부모");
                        child = node.transform;
                        created++;
                    }
                    else updated++;
                    var renderer = child.GetComponent<SpriteRenderer>();
                    Undo.RecordObjects(new Object[] { child.gameObject, child, renderer }, "문 상부 연결판 크기");
                    child.gameObject.SetActive(true);
                    child.gameObject.layer = plan.gate.gameObject.layer;
                    child.localPosition = plan.localPosition;
                    child.localRotation = Quaternion.identity;
                    child.localScale = Vector3.one;
                    renderer.sprite = sprite;
                    renderer.drawMode = SpriteDrawMode.Sliced;
                    renderer.size = plan.localSize;
                    renderer.color = Color.white;
                    renderer.flipX = renderer.flipY = false;
                    renderer.maskInteraction = SpriteMaskInteraction.None;
                    renderer.sortingLayerID = plan.gate.closedRenderer.sortingLayerID;
                    renderer.sortingOrder = HeaderOrder;
                    renderer.sharedMaterial = plan.gate.closedRenderer.sharedMaterial;
                    renderer.enabled = true;
                    // The added child is stored as a scene prefab override. The
                    // original root, states, blocker and event links are untouched.
                    if (PrefabUtility.IsPartOfPrefabInstance(child))
                    {
                        PrefabUtility.RecordPrefabInstancePropertyModifications(child);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                    }
                }
                var failures = InspectHeaders(context);
                string after = ProtectedFingerprint(context);
                Require(before == after, "기존 문/충돌/Transform/저장 포인트 상태가 변경되었습니다.");
                Require(failures.Count == 0, string.Join("; ", failures));
                EditorSceneManager.MarkSceneDirty(context.scene);
                Undo.CollapseUndoOperations(undo);
                SceneView.RepaintAll();
                return new { applied = true, created, updated, count = context.plans.Count, saved = false,
                    protectedBefore = before, protectedAfter = after, existingGameplayAndTransformsUnchanged = true,
                    texture = TexturePath, status = Report(context, true) };
            }
            catch
            {
                Undo.RevertAllDownToGroup(undo);
                throw;
            }
        }

        [CliCommand("foundry_gate_header_checks", "Read-only validation of all 22 static header joins, exact native art, ceiling and metal overlap, sorting and absence of added gameplay components.")]
        public static object Checks()
        {
            var context = ReadContext();
            return Report(context, true);
        }

        private static Context ReadContext()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling,
                "컴파일이 완료된 Edit 모드에서 실행하세요.");
            var scene = SceneManager.GetActiveScene();
            Require(scene.path == ScenePath, "IronFoundry 씬을 여세요.");
            var stage = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<FoundryStageController>(true)).Single();
            var gateRoot = stage.transform.Find(FoundryCheckpointGateLayout.GateRootName);
            Require(gateRoot, "현재 저장 포인트 문 루트가 없습니다.");
            var context = new Context { scene = scene, stage = stage,
                gates = gateRoot.GetComponentsInChildren<FoundryStageGate2D>(true).OrderBy(g => g.requiredPreviousStageId, StringComparer.Ordinal).ToArray(),
                terrain = stage.GetComponentsInChildren<Tilemap>(true).Where(t => t.name == "01_Steel_NoStick" || t.name == "02_Cyan_Stickable").ToArray() };
            Require(context.gates.Length == 22 && context.terrain.Length == 2, "기존 문22개와 물리 타일맵2개가 필요합니다.");
            var artwork = new Dictionary<Sprite, Artwork>();
            foreach (var gate in context.gates)
            {
                try
                {
                    Require(gate.gameObject.activeInHierarchy && gate.blocker && gate.closedRenderer && gate.openRenderer,
                        "활성 문과 기존 collider/두 상태 renderer가 필요합니다.");
                    var sorting = gate.GetComponent<SortingGroup>();
                    Require(sorting && sorting.enabled && gate.closedRenderer.transform.parent == gate.transform &&
                        gate.openRenderer.transform.parent == gate.transform && gate.closedRenderer.sortingOrder == 5 &&
                        gate.openRenderer.sortingOrder == 4 && gate.closedRenderer.sortingLayerID == gate.openRenderer.sortingLayerID,
                        "기존 문 SortingGroup과 상태 sprite 순서4/5를 확인하세요.");
                    Require(AxisAligned(gate.transform) && AxisAligned(gate.closedRenderer.transform) && AxisAligned(gate.openRenderer.transform) &&
                        AxisAligned(gate.blocker.transform), "현재 수직·등방 배율 문만 지원합니다.");
                    Require(Mathf.Abs(gate.transform.lossyScale.x - gate.transform.lossyScale.y) < .001f,
                        "기존 문 배율이 등방형이 아닙니다.");
                    foreach (var renderer in new[] { gate.closedRenderer, gate.openRenderer })
                    {
                        Require(renderer.sprite && !renderer.flipX && !renderer.flipY && renderer.drawMode == SpriteDrawMode.Simple,
                            "기존 단순 문 sprite의 flip/그리기 설정을 확인하세요.");
                        if (!artwork.ContainsKey(renderer.sprite)) artwork.Add(renderer.sprite, ReadArtwork(renderer.sprite));
                    }
                    var matches = Enumerable.Range(0, gate.transform.childCount).Select(i => gate.transform.GetChild(i)).Where(t => t.name == HeaderName).ToArray();
                    Require(matches.Length <= 1, "중복 연결판이 있습니다.");
                    if (matches.Length == 1)
                        Require(matches[0].childCount == 0 && matches[0].GetComponents<Component>().Length == 2 &&
                            matches[0].GetComponent<SpriteRenderer>(), "기존 연결판 이름의 다른 오브젝트는 수정하지 않습니다.");
                    var closed = artwork[gate.closedRenderer.sprite];
                    var open = artwork[gate.openRenderer.sprite];
                    var plan = new Plan { gate = gate, closedArt = closed, openArt = open };
                    plan.left = Mathf.Min(PixelToWorld(gate.closedRenderer, closed, closed.opaque.xMin, 0).x,
                        PixelToWorld(gate.openRenderer, open, open.opaque.xMin, 0).x);
                    plan.right = Mathf.Max(PixelToWorld(gate.closedRenderer, closed, closed.opaque.xMax, 0).x,
                        PixelToWorld(gate.openRenderer, open, open.opaque.xMax, 0).x);
                    // Computing the authored collider box also works when a
                    // disabled collider would return empty Collider2D.bounds.
                    var box = gate.blocker;
                    plan.ceiling = box.transform.TransformPoint(box.offset + Vector2.up * (box.size.y * .5f)).y;
                    plan.closedHeader = CenterHeaderTop(gate.closedRenderer, closed);
                    plan.openHeader = CenterHeaderTop(gate.openRenderer, open);
                    plan.bottom = Mathf.Min(plan.closedHeader, plan.openHeader) - HeaderOverlap;
                    plan.top = plan.ceiling + CeilingOverlap;
                    Require(plan.right > plan.left && plan.ceiling - plan.bottom > .10f && plan.ceiling - plan.bottom < 2.5f,
                        "문 상부 연결 범위가 예상한 작은 틈을 벗어납니다.");
                    plan.localPosition = gate.transform.InverseTransformPoint(new Vector3((plan.left + plan.right) * .5f,
                        (plan.bottom + plan.top) * .5f, gate.closedRenderer.transform.position.z));
                    plan.localSize = new Vector2((plan.right - plan.left) / gate.transform.lossyScale.x,
                        (plan.top - plan.bottom) / gate.transform.lossyScale.y);
                    Require(plan.localSize.x >= 16f / PixelsPerUnit && plan.localSize.y >= 16f / PixelsPerUnit,
                        "연결판이 9-slice 경계보다 작습니다.");
                    ValidateContacts(context, plan);
                    context.plans.Add(plan);
                }
                catch (Exception exception) { context.issues.Add(gate.name + ": " + exception.Message); }
            }
            return context;
        }

        private static bool AxisAligned(Transform transform) => Quaternion.Angle(transform.rotation, Quaternion.identity) < .001f &&
            transform.lossyScale.x > 0f && transform.lossyScale.y > 0f;

        private static Artwork ReadArtwork(Sprite sprite)
        {
            string path = AssetDatabase.GetAssetPath(sprite.texture);
            Require(path == FoundryStageGateAssets.ClosedPath || path == FoundryStageGateAssets.OpenPath,
                "기존 원본 문 PNG만 대상으로 합니다.");
            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                Require(ImageConversion.LoadImage(decoded, File.ReadAllBytes(path), false), "문 PNG를 읽을 수 없습니다.");
                var art = new Artwork { width = decoded.width, height = decoded.height, pixels = decoded.GetPixels32(),
                    top = Enumerable.Repeat(-1, decoded.width).ToArray() };
                int left = art.width, bottom = art.height, right = -1, top = -1;
                for (int y = 0; y < art.height; y++) for (int x = 0; x < art.width; x++)
                {
                    if (art.pixels[y * art.width + x].a < 200) continue;
                    left = Math.Min(left, x); right = Math.Max(right, x);
                    bottom = Math.Min(bottom, y); top = Math.Max(top, y);
                    art.top[x] = Math.Max(art.top[x], y);
                }
                Require(right >= left && top >= bottom, "문 PNG의 불투명 실루엣이 없습니다.");
                art.opaque = new RectInt(left, bottom, right - left + 1, top - bottom + 1);
                return art;
            }
            finally { Object.DestroyImmediate(decoded); }
        }

        private static Vector3 PixelToWorld(SpriteRenderer renderer, Artwork art, float x, float y)
        {
            var sprite = renderer.sprite;
            var local = new Vector3((x * sprite.texture.width / art.width - sprite.rect.x - sprite.pivot.x) / sprite.pixelsPerUnit,
                (y * sprite.texture.height / art.height - sprite.rect.y - sprite.pivot.y) / sprite.pixelsPerUnit, 0f);
            return renderer.transform.TransformPoint(local);
        }

        private static float CenterHeaderTop(SpriteRenderer renderer, Artwork art)
        {
            int first = Mathf.CeilToInt(art.opaque.xMin + art.opaque.width * .45f);
            int last = Mathf.FloorToInt(art.opaque.xMin + art.opaque.width * .55f);
            float lowest = float.PositiveInfinity;
            for (int x = first; x <= last; x++)
            {
                Require(art.top[x] >= 0, "문 중앙 횡봉의 불투명 픽셀이 없습니다.");
                lowest = Mathf.Min(lowest, PixelToWorld(renderer, art, x + .5f, art.top[x] + 1f).y);
            }
            return lowest;
        }

        private static void ValidateContacts(Context context, Plan plan)
        {
            int samples = Mathf.CeilToInt((plan.right - plan.left) / .125f);
            for (int i = 0; i <= samples; i++)
            {
                float x = Mathf.Lerp(plan.left + .015f, plan.right - .015f, i / (float)samples);
                Require(context.Solid(x, plan.ceiling + .04f) && !context.Solid(x, plan.ceiling - .04f),
                    "문 전체 폭 위에 실제 연속 천장이 없습니다: x=" + x.ToString("F3", CultureInfo.InvariantCulture));
            }
            foreach (var pair in new[] { (plan.gate.closedRenderer, plan.closedArt), (plan.gate.openRenderer, plan.openArt) })
            {
                var renderer = pair.Item1; var art = pair.Item2;
                // Check the whole inner header span, not only its center. The
                // plate's bottom must meet real metal in both gate states.
                int first = Mathf.CeilToInt(art.opaque.xMin + art.opaque.width * .10f);
                int last = Mathf.FloorToInt(art.opaque.xMin + art.opaque.width * .90f);
                for (int x = first; x <= last; x += 2)
                {
                    float worldX = PixelToWorld(renderer, art, x + .5f, 0f).x;
                    var local = renderer.transform.InverseTransformPoint(new Vector3(worldX, plan.bottom + .05f, renderer.transform.position.z));
                    var sprite = renderer.sprite;
                    int y = Mathf.FloorToInt((local.y * sprite.pixelsPerUnit + sprite.pivot.y + sprite.rect.y) / sprite.texture.height * art.height);
                    Require(y >= 0 && y < art.height && art.pixels[y * art.width + x].a >= 200,
                        "연결판 밑단이 " + renderer.name + " 횡봉에 닿지 않습니다: source x=" + x);
                }
            }
        }

        private static Color32[] NativePixels()
        {
            var pixels = new Color32[Width * Height];
            for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++)
            {
                int lx = x / 2, ly = y / 2;
                // Gate art uses Sprites/Default, whereas terrain is tone-mapped.
                // Match its displayed steel colors so the lintel reads as part
                // of the wall rather than a blue opening above the mechanism.
                int rgb = 0x0D151C;
                if (lx == 0 || lx == 31 || ly == 0 || ly == 15) rgb = 0x040609;
                else if (ly == 14) rgb = 0x1D2125;
                else if (lx == 1 || lx == 30 || ly == 1) rgb = 0x060B10;
                else if (ly == 13) rgb = 0x141D25;
                pixels[y * Width + x] = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
            }
            return pixels;
        }

        private static Sprite PrepareSprite()
        {
            Require(AssetDatabase.IsValidFolder("Assets/MagneticSpearPrototype/Art/StageGates"), "기존 문 아트 폴더가 없습니다.");
            var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false);
            byte[] png;
            try { texture.SetPixels32(NativePixels()); texture.Apply(false, false); png = texture.EncodeToPNG(); }
            finally { Object.DestroyImmediate(texture); }
            if (!File.Exists(TexturePath) || !File.ReadAllBytes(TexturePath).SequenceEqual(png)) File.WriteAllBytes(TexturePath, png);
            AssetDatabase.ImportAsset(TexturePath, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(TexturePath) as TextureImporter;
            Require(importer, "연결판 PNG 임포터가 없습니다.");
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = PixelsPerUnit;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.crunchedCompression = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = Width;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = false;
            importer.isReadable = true;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteAlignment = (int)SpriteAlignment.Center;
            settings.spritePivot = new Vector2(.5f, .5f);
            settings.spriteBorder = new Vector4(8f, 8f, 8f, 8f);
            settings.spriteGenerateFallbackPhysicsShape = false;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(TexturePath);
            Require(ValidSprite(sprite), "생성된 연결판의 임포트 설정이 일치하지 않습니다.");
            return sprite;
        }

        private static bool ValidSprite(Sprite sprite) => sprite && sprite.texture.width == Width && sprite.texture.height == Height &&
            sprite.texture.isReadable && Mathf.Abs(sprite.pixelsPerUnit - PixelsPerUnit) < .001f &&
            sprite.rect == new Rect(0f, 0f, Width, Height) && sprite.pivot == new Vector2(Width * .5f, Height * .5f) &&
            sprite.border == new Vector4(8f, 8f, 8f, 8f) && sprite.vertices.Length == 4 && sprite.triangles.Length == 6 &&
            sprite.texture.GetPixels32().SequenceEqual(NativePixels());

        private static List<string> InspectHeaders(Context context)
        {
            var failures = new List<string>(context.issues);
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(TexturePath);
            if (!ValidSprite(sprite)) failures.Add("64×32 불투명 2px 격자/128PPU/8px 9-slice 연결판 아트가 다릅니다.");
            foreach (var plan in context.plans)
            {
                var child = plan.gate.transform.Find(HeaderName);
                var renderer = child ? child.GetComponent<SpriteRenderer>() : null;
                if (!child || !renderer) { failures.Add(plan.gate.name + ": 연결판 누락"); continue; }
                bool correct = child.childCount == 0 && child.GetComponents<Component>().Length == 2 &&
                    child.gameObject.activeSelf && child.gameObject.layer == plan.gate.gameObject.layer && renderer.enabled && renderer.sprite == sprite &&
                    renderer.drawMode == SpriteDrawMode.Sliced && Vector2.Distance(renderer.size, plan.localSize) < Tolerance &&
                    Vector3.Distance(child.localPosition, plan.localPosition) < Tolerance && child.localRotation == Quaternion.identity &&
                    child.localScale == Vector3.one && renderer.sortingOrder == HeaderOrder &&
                    renderer.sortingLayerID == plan.gate.closedRenderer.sortingLayerID && renderer.sharedMaterial == plan.gate.closedRenderer.sharedMaterial &&
                    renderer.maskInteraction == SpriteMaskInteraction.None && renderer.color == Color.white && !renderer.flipX && !renderer.flipY;
                if (!correct) failures.Add(plan.gate.name + ": 연결판 크기·위치·정렬 또는 장식 전용 컴포넌트 확인 필요");
                var world = renderer.bounds;
                if (Mathf.Abs(world.min.x - plan.left) > Tolerance || Mathf.Abs(world.max.x - plan.right) > Tolerance ||
                    Mathf.Abs(world.min.y - plan.bottom) > Tolerance || Mathf.Abs(world.max.y - plan.top) > Tolerance)
                    failures.Add(plan.gate.name + ": 표시된 연결판 bounds가 실제 천장/횡봉 접면과 다릅니다.");
            }
            return failures;
        }

        private static object Report(Context context, bool inspect)
        {
            var failures = inspect ? InspectHeaders(context) : context.issues;
            return new { passed = failures.Count == 0, count = context.plans.Count, gates = context.gates.Length,
                sceneEdited = false, saved = false, failures = failures.ToArray(), texture = TexturePath,
                ceilingOverlap = CeilingOverlap, headerOverlap = HeaderOverlap, localSortingOrder = HeaderOrder,
                protectedFingerprint = ProtectedFingerprint(context),
                plans = context.plans.Select(p => new { gate = p.gate.name, id = p.gate.requiredPreviousStageId,
                    p.left, p.right, p.ceiling, p.closedHeader, p.openHeader, p.bottom, p.top,
                    gapHeight = p.ceiling - Mathf.Min(p.closedHeader, p.openHeader),
                    localPosition = new { x = p.localPosition.x, y = p.localPosition.y, z = p.localPosition.z },
                    localSize = new { x = p.localSize.x, y = p.localSize.y },
                    exists = p.gate.transform.Find(HeaderName) != null }).ToArray() };
        }

        private static string ProtectedFingerprint(Context context)
        {
            var objects = new HashSet<Object>();
            foreach (var gate in context.gates)
            {
                foreach (var transform in gate.GetComponentsInChildren<Transform>(true))
                {
                    if (transform.name == HeaderName && transform.parent == gate.transform) continue;
                    objects.Add(transform.gameObject);
                    foreach (var component in transform.GetComponents<Component>()) objects.Add(component);
                }
                if (gate.progress) objects.Add(gate.progress);
            }
            foreach (var marker in context.stage.GetComponentsInChildren<FoundryStageMarker>(true).Where(m => m.checkpointGate && context.gates.Contains(m.checkpointGate)))
            {
                objects.Add(marker.gameObject);
                foreach (var component in marker.GetComponents<Component>()) objects.Add(component);
            }
            var text = new StringBuilder();
            foreach (var value in objects.Where(o => o).OrderBy(o => o.GetInstanceID()))
            {
                text.Append(value.GetInstanceID()).Append(':').Append(value.GetType().FullName).Append(':');
                if (value is Transform transform)
                {
                    // Adding the allowed child changes m_Children. Protect the
                    // existing transform values and sibling order explicitly.
                    text.Append(transform.localPosition.ToString("R")).Append('|').Append(transform.localRotation.ToString("R"))
                        .Append('|').Append(transform.localScale.ToString("R")).Append('|').Append(transform.parent ? transform.parent.GetInstanceID() : 0)
                        .Append('|').Append(transform.GetSiblingIndex());
                }
                else text.Append(EditorJsonUtility.ToJson(value));
                text.Append('\n');
            }
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()))).Replace("-", "").ToLowerInvariant();
        }

        private static void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); }
    }
}
