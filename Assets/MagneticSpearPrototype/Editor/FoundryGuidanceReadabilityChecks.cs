using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryGuidanceReadabilityChecks
    {
        private const string Report = "output/IronFoundry/guidance-readability-checks.txt";

        [CliCommand("foundry_guidance_readability_checks", "Isolated Edit-mode route/arrow/Hangul-wrap regression fixtures. No production player, camera, map, physics, scene save or authored data edits.")]
        public static object Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Play를 종료한 뒤 격리 안내/UI 검사를 실행하세요.");
            var sceneStates = Enumerable.Range(0, SceneManager.sceneCount).Select(index => SceneManager.GetSceneAt(index))
                .Where(scene => scene.isLoaded).Select(scene => new SceneSnapshot(scene)).ToArray();
            var preview = EditorSceneManager.NewPreviewScene();
            GameObject root = null;
            Font font = null;
            var checks = new List<string>();
            try
            {
                root = new GameObject("격리 길 안내 검사 · 저장하지 않음");
                SceneManager.MoveGameObjectToScene(root, preview);
                root.hideFlags = HideFlags.HideAndDontSave;
                var descent = Route(new Vector2(4, 8), new Vector2(28, 8), new Vector2(28, -32), new Vector2(68, -32));
                descent.title = "06  매달린 건물 아래 · 깊은 하강";
                descent.hint = "왼쪽 벽을 따라 내려가 매달린 건축물 아래로 통과하세요. 출구는 맞은편 건물의 낮은 층에 있습니다.";
                string authoredBefore = JsonUtility.ToJson(descent);
                var entry = Step(descent, 4, 4.93f);
                Require(entry.Valid && entry.SegmentIndex == 0 && entry.Direction == Vector2.right &&
                    FoundryStageController.DescribeRouteStep(entry).Contains("오른쪽"),
                    "Room 6 entry correctly says right before its later left-wall descent.", checks);
                var down = Step(descent, 28, 5);
                Require(down.Valid && down.SegmentIndex == 1 && down.Direction == Vector2.down,
                    "The shaft entry changes immediate guidance to down.", checks);
                var lower = Step(descent, 34, -31);
                Require(lower.Valid && lower.SegmentIndex == 2 && lower.Direction == Vector2.right,
                    "The lower corridor resumes rightward guidance after descent.", checks);

                var returnRoute = Route(new Vector2(4, 8), new Vector2(28, 8), new Vector2(28, 28),
                    new Vector2(96, 28), new Vector2(96, 68), new Vector2(28, 68), new Vector2(28, 108),
                    new Vector2(140, 108), new Vector2(140, 44), new Vector2(204, 40));
                var returning = FoundryStageController.EvaluateNextRouteStep(returnRoute, new Vector2(70, 65), 2);
                Require(returning.Valid && returning.SegmentIndex == 4 && returning.Direction == Vector2.left,
                    "Room 11 upper return points left; a stale lower-floor segment cannot override it.", checks);
                Require(Step(returnRoute, 28, 106).Direction == Vector2.up &&
                    Step(returnRoute, 28, 107.5f).Direction == Vector2.right,
                    "The upper turn transitions only when the next corridor is reached.", checks);

                var landingRoute = Route(new Vector2(0, 5), new Vector2(30, 5));
                landingRoute.safeLandings = new[] { new Vector2(2, 1), new Vector2(18, 1), new Vector2(26, 1) };
                var landing = Step(landingRoute, 5, 5);
                Require(landing.IsLanding && landing.Direction == Vector2.right &&
                    Vector2.Distance(landing.Target, new Vector2(18, 1.88f)) < .001f &&
                    FoundryStageController.DescribeRouteStep(landing).Contains("착지"),
                    "The nearest forward landing on the current leg becomes the target, not a passed landing.", checks);
                Require(!Step(returnRoute, 70, 500).Valid &&
                    !FoundryStageController.EvaluateNextRouteStep(null, Vector2.zero).Valid &&
                    !Step(Route(Vector2.zero, Vector2.zero), 0, 0).Valid,
                    "Missing, degenerate and far-away route data cannot invent an immediate direction.", checks);
                var duplicates = Route(Vector2.zero, new Vector2(10, 0), new Vector2(10, 0), new Vector2(10, 12));
                Require(Step(duplicates, 10, 0).Direction == Vector2.up,
                    "Duplicate authored corner points are safely skipped.", checks);

                Require(FoundryStageController.IsArrowForNextStep(descent, entry, new Vector2(12, 8), Vector2.right) &&
                    !FoundryStageController.IsArrowForNextStep(descent, entry, new Vector2(12, 8), Vector2.left) &&
                    !FoundryStageController.IsArrowForNextStep(descent, entry, new Vector2(36, -32), Vector2.right) &&
                    !FoundryStageController.IsArrowForNextStep(descent, entry, new Vector2(28, 2), Vector2.down),
                    "Arrow emphasis excludes opposite arrows, future turns and other floors.", checks);
                Require(FoundryStageController.IsArrowForNextStep(descent, down, new Vector2(28, 2), Vector2.down) &&
                    !FoundryStageController.IsArrowForNextStep(descent, down, new Vector2(12, 8), Vector2.right),
                    "The descent arrow and immediate down hint agree after the turn.", checks);

                var tile = AssetDatabase.LoadAssetAtPath<Tile>("Assets/MagneticSpearPrototype/Data/IronFoundry/Decoration_White.asset");
                if (!tile || !tile.sprite) throw new InvalidOperationException("기존 Decoration_White.sprite가 필요합니다.");
                var arrows = FlowArrow(root.transform, tile.sprite, new Vector2(28, 2), Vector2.down);
                arrows.AddRange(FlowArrow(root.transform, tile.sprite, new Vector2(12, 8), Vector2.right));
                var poses = arrows.Select(renderer => new ArrowSnapshot(renderer)).ToArray();
                Vector2 expectedCenter = new Vector2(28, 2) + Vector2.down * .45f;
                foreach (var renderer in arrows.Take(5))
                {
                    FoundryStageController.ResolveContextualArrow(renderer, arrows, out var center, out var direction);
                    Require(Vector2.Distance(center, expectedCenter) < .001f && Vector2.Dot(direction, Vector2.down) > .999f,
                        "One complete five-piece Flow arrow shares its shaft center/direction: " + renderer.name, checks);
                }
                Require(poses.All(pose => pose.Unchanged()) && root.GetComponentsInChildren<Collider2D>(true).Length == 0,
                    "Arrow resolution changes no pose, color, sprite or renderer state and creates no physics.", checks);

                font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Noto Sans CJK KR", "Arial" }, 18);
                var body = new GUIStyle { font = font, fontSize = 15, wordWrap = true };
                var title = new GUIStyle(body) { fontSize = 18, fontStyle = FontStyle.Bold, wordWrap = false };
                Func<string, float> bodyMeasure = value => body.CalcSize(new GUIContent(value)).x;
                string wrapped = FoundryStageController.WrapHudKoreanText(descent.hint, 444, bodyMeasure);
                Require(wrapped.Contains("통과하세요.") && SameWords(wrapped, descent.hint) &&
                    wrapped.Split('\n').All(line => bodyMeasure(line) <= 444.05f),
                    "Actual Korean font wraps whole words within the 448-pixel hint text area.", checks);
                string longHint = "아래 회랑 끝에서 오른 뒤 중간 지붕을 왼쪽으로 건너세요. 반대편 갱도로 한 층 더 올라가면 오른쪽 출구로 이어집니다.";
                string longWrapped = FoundryStageController.WrapHudKoreanText(longHint, 444, bodyMeasure);
                Require(longWrapped.Contains("건너세요.") && longWrapped.Contains("이어집니다.") && SameWords(longWrapped, longHint),
                    "Return-route wording stays intact and retains authored meaning.", checks);
                string finalTitle = "16  최종 연결교 · 상승과 낙차의 연결";
                float panelWidth = Mathf.Clamp(title.CalcSize(new GUIContent(finalTitle)).x + 26, 340, 474);
                float textWidth = panelWidth - 26;
                string wrappedTitle = FoundryStageController.WrapHudKoreanText(finalTitle, textWidth - 4,
                    value => title.CalcSize(new GUIContent(value)).x);
                Require(SameWords(finalTitle, wrappedTitle) && wrappedTitle.Split('\n').All(line =>
                    title.CalcSize(new GUIContent(line)).x <= textWidth) &&
                    title.CalcHeight(new GUIContent(wrappedTitle), textWidth) > 0,
                    "The long room 16 title is preserved inside the measured title panel.", checks);
                float titleHeight = Mathf.Max(25, title.CalcHeight(new GUIContent(wrappedTitle), textWidth));
                float hintHeight = body.CalcHeight(new GUIContent(longWrapped), 448);
                float headerBottom = 22 + titleHeight + 29 + 32;
                float hintBottom = headerBottom + 8 + hintHeight + 39;
                var muted = new GUIStyle(body) { fontSize = 13, wordWrap = false };
                CheckControlsHelpLayout(root.transform, body, muted, hintBottom, checks);
                string unicode = "😀😀😀😀😀😀😀😀";
                string unicodeWrap = FoundryStageController.WrapHudKoreanText(unicode, 3,
                    value => new StringInfo(value).LengthInTextElements);
                Require(unicodeWrap.Replace("\n", "") == unicode && unicodeWrap.Split('\n').All(line =>
                    new StringInfo(line).LengthInTextElements <= 3 && !char.IsLowSurrogate(line[0]) &&
                    !char.IsHighSurrogate(line[line.Length - 1])),
                    "An oversized unspaced token wraps only at Unicode text-element boundaries.", checks);
                Require(JsonUtility.ToJson(descent) == authoredBefore,
                    "Authored title, full-room prose, centerline and landing records remain byte-for-byte unchanged.", checks);
            }
            finally
            {
                if (font) Object.DestroyImmediate(font);
                if (root) Object.DestroyImmediate(root);
                EditorSceneManager.ClosePreviewScene(preview);
            }
            Require(sceneStates.All(state => state.Unchanged()),
                "All production scene root identities and dirty states are unchanged after fixture disposal.", checks);
            Directory.CreateDirectory("output/IronFoundry");
            File.WriteAllLines(Report, new[] { "Foundry guidance readability: " + checks.Count + " PASS",
                "Isolated preview-scene tests; no production scene, player, map, camera or physics mutation." }.Concat(checks));
            return new { passed = checks.Count, failures = 0, report = Report };
        }

        private static FoundryRouteSection Route(params Vector2[] points) => new FoundryRouteSection { centerline = points };
        private static FoundryGuidanceRouteStep Step(FoundryRouteSection section, float x, float y) =>
            FoundryStageController.EvaluateNextRouteStep(section, new Vector2(x, y));
        private static bool SameWords(string first, string second) =>
            string.Concat(first.Where(c => !char.IsWhiteSpace(c))) == string.Concat(second.Where(c => !char.IsWhiteSpace(c)));

        private static void CheckControlsHelpLayout(Transform parent, GUIStyle body, GUIStyle muted,
            float hintBottom, ICollection<string> checks)
        {
            var fixture = new GameObject("격리 조작 안내 레이아웃 · 비활성");
            fixture.transform.SetParent(parent, false);
            fixture.SetActive(false);
            var controller = fixture.AddComponent<FoundryStageController>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(FoundryStageController).GetField("panelStyle", flags).SetValue(controller, body);
            typeof(FoundryStageController).GetField("mutedStyle", flags).SetValue(controller, muted);
            var buildLayout = typeof(FoundryStageController).GetMethod("BuildControlsHelpLayout", flags);
            foreach (bool autoApproach in new[] { false, true })
            foreach (float proseBottom in new[] { 170f, hintBottom, 430f })
            {
                object layout = buildLayout.Invoke(controller, new object[] { proseBottom, autoApproach });
                Rect panel = LayoutValue<Rect>(layout, "Panel");
                string text = LayoutValue<string>(layout, "Text");
                Require(text.Contains("W / ↑") && text.Contains("S / ↓") &&
                    text.Contains("벽에서 Space") && text.Contains("반대쪽으로 점프"),
                    "Live help includes wall ascent, descent and the directional Space wall jump.", checks);
                Require(panel.xMin >= 22 && panel.xMax <= 1258 && panel.yMin >= 22 && panel.yMax < 677 &&
                    (panel.xMin >= 502 || (panel.yMin >= proseBottom + 12 && panel.yMax <= 632)),
                    "Live help fits below or beside long route prose and clears the lower HUD.", checks);
                foreach (string section in new[] { "Body", "Surface", "Hazard", "Footer" })
                {
                    Rect rect = LayoutValue<Rect>(layout, section);
                    string sectionText = LayoutValue<string>(layout, section == "Body" ? "Text" : section + "Text");
                    var style = section == "Body" || section == "Surface" ? body : muted;
                    float measuredHeight = style.CalcHeight(new GUIContent(sectionText), rect.width);
                    float measuredWidth = sectionText.Split('\n').Max(line => style.CalcSize(new GUIContent(line)).x);
                    // Footer bottom and panel bottom use differently associated
                    // float sums. Permit subpixel rounding at the 12 px inset.
                    const float roundingTolerance = .05f;
                    bool fits = rect.xMin >= panel.xMin + 12 - roundingTolerance &&
                        rect.xMax <= panel.xMax - 12 + roundingTolerance &&
                        rect.yMin >= panel.yMin + 12 - roundingTolerance &&
                        rect.yMax <= panel.yMax - 12 + roundingTolerance &&
                        measuredHeight <= rect.height - 3.9f && measuredWidth <= rect.width;
                    Require(fits, "Live " + section + " text retains measured Hangul width, height and bottom padding." +
                        (fits ? "" : $" Panel={panel}, text={rect}, measured={measuredWidth:F3}x{measuredHeight:F3}, " +
                            $"bottomPadding={panel.yMax - rect.yMax:F5}, proseBottom={proseBottom:F3}, auto={autoApproach}"), checks);
                }
                Require(LayoutValue<Rect>(layout, "Body").yMax < LayoutValue<Rect>(layout, "Surface").yMin &&
                    LayoutValue<Rect>(layout, "Surface").yMax < LayoutValue<Rect>(layout, "Hazard").yMin &&
                    LayoutValue<Rect>(layout, "Hazard").yMax < LayoutValue<Rect>(layout, "Footer").yMin,
                    "The enlarged live help body, surface legend and footer do not overlap.", checks);
            }
        }

        private static T LayoutValue<T>(object layout, string field) =>
            (T)layout.GetType().GetField(field).GetValue(layout);

        private static void Require(bool condition, string label, ICollection<string> checks)
        { if (!condition) throw new InvalidOperationException(label); checks.Add("PASS: " + label); }

        private static List<SpriteRenderer> FlowArrow(Transform parent, Sprite sprite, Vector2 origin, Vector2 direction)
        {
            var pieces = new List<SpriteRenderer>();
            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            for (int i = 0; i < 3; i++)
                pieces.Add(Piece(parent, sprite, "Flow Route Arrow", origin + direction * i * .45f, new Vector2(.5f, .15f), angle));
            Vector2 side = new Vector2(-direction.y, direction.x);
            foreach (int sign in new[] { -1, 1 })
                pieces.Add(Piece(parent, sprite, "Flow Arrow Head", origin + direction * 1.1f + side * sign * .2f,
                    new Vector2(.6f, .15f), angle - sign * 45));
            return pieces;
        }

        private static SpriteRenderer Piece(Transform parent, Sprite sprite, string name, Vector2 position, Vector2 size, float angle)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            obj.transform.position = position;
            obj.transform.rotation = Quaternion.Euler(0, 0, angle);
            obj.transform.localScale = new Vector3(size.x / sprite.bounds.size.x, size.y / sprite.bounds.size.y, 1);
            var renderer = obj.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite; renderer.color = new Color(.9f, .65f, .23f, .7f);
            return renderer;
        }

        private sealed class SceneSnapshot
        {
            private readonly Scene scene;
            private readonly bool dirty;
            private readonly int[] roots;
            public SceneSnapshot(Scene scene)
            { this.scene = scene; dirty = scene.isDirty; roots = scene.GetRootGameObjects().Select(obj => obj.GetInstanceID()).OrderBy(id => id).ToArray(); }
            public bool Unchanged() => scene.IsValid() && scene.isLoaded && scene.isDirty == dirty &&
                roots.SequenceEqual(scene.GetRootGameObjects().Select(obj => obj.GetInstanceID()).OrderBy(id => id));
        }
        private sealed class ArrowSnapshot
        {
            private readonly SpriteRenderer renderer;
            private readonly string serializedRenderer, serializedTransform;
            public ArrowSnapshot(SpriteRenderer renderer)
            { this.renderer = renderer; serializedRenderer = EditorJsonUtility.ToJson(renderer); serializedTransform = EditorJsonUtility.ToJson(renderer.transform); }
            public bool Unchanged() => renderer && EditorJsonUtility.ToJson(renderer) == serializedRenderer &&
                EditorJsonUtility.ToJson(renderer.transform) == serializedTransform;
        }
    }
}
