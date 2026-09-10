using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public struct FoundryGuidanceRouteStep
    {
        public bool Valid;
        public int SegmentIndex;
        public Vector2 ProgressPoint, Target, Direction;
        public bool IsLanding;
    }

    public sealed partial class FoundryStageController
    {
        // Read-only interpretation of authored route records. This is a HUD
        // target, not a new anchor, collision surface or movement command.
        public static FoundryGuidanceRouteStep EvaluateNextRouteStep(FoundryRouteSection section,
            Vector2 position, int previousSegment = -1)
        {
            var path = section?.centerline;
            if (path == null || path.Length < 2) return default;
            int segment = ClosestRouteSegment(path, position, previousSegment, out var progress);
            if (segment < 0 || Vector2.Distance(position, progress) > 28f) return default;
            // At a corner, advance to its outgoing leg; a nearby earlier arrow
            // must not keep pointing across a shaft when the next move is down.
            while (Vector2.Distance(progress, path[segment + 1]) <= 1.2f && segment + 2 < path.Length)
            {
                segment++;
                progress = path[segment];
            }
            Vector2 leg = path[segment + 1] - path[segment];
            if (leg.sqrMagnitude < .001f) return default;
            var result = new FoundryGuidanceRouteStep { Valid = true, SegmentIndex = segment,
                ProgressPoint = progress, Target = path[segment + 1], Direction = leg.normalized };
            float closestForward = Vector2.Distance(progress, result.Target);
            if (section.safeLandings != null)
            foreach (var landing in section.safeLandings)
            {
                // Safe landing records are foot positions. Match the body core
                // to the route before considering only landings on THIS leg.
                Vector2 core = landing + Vector2.up * .88f;
                int landingSegment = ClosestRouteSegment(path, core, segment, out var projected);
                float ahead = Vector2.Dot(projected - progress, result.Direction);
                if (landingSegment != segment || ahead <= 2f || ahead >= closestForward ||
                    Vector2.Distance(core, projected) > 8f || Vector2.Distance(position, core) < 2f) continue;
                closestForward = ahead;
                result.Target = core;
                result.IsLanding = true;
            }
            return result;
        }

        public static int ClosestRouteSegment(Vector2[] path, Vector2 point, int previousSegment, out Vector2 projected)
        {
            int best = -1;
            float distance = float.PositiveInfinity;
            projected = point;
            if (path == null) return best;
            for (int i = 0; i + 1 < path.Length; i++)
            {
                Vector2 delta = path[i + 1] - path[i];
                if (delta.sqrMagnitude < .001f) continue;
                var candidate = path[i] + delta * Mathf.Clamp01(Vector2.Dot(point - path[i], delta) / delta.sqrMagnitude);
                float score = (point - candidate).sqrMagnitude;
                bool equalButContinuous = Mathf.Abs(score - distance) <= .01f && previousSegment >= 0 &&
                    Mathf.Abs(i - previousSegment) < Mathf.Abs(best - previousSegment);
                if (score < distance - .01f || equalButContinuous)
                { distance = score; projected = candidate; best = i; }
            }
            return best;
        }

        public static bool IsArrowForNextStep(FoundryRouteSection section, FoundryGuidanceRouteStep step,
            Vector2 arrowPosition, Vector2 arrowDirection)
        {
            if (!step.Valid || section?.centerline == null || arrowDirection.sqrMagnitude < .1f) return false;
            int segment = ClosestRouteSegment(section.centerline, arrowPosition, step.SegmentIndex, out var projected);
            return segment == step.SegmentIndex && Vector2.Distance(arrowPosition, projected) <= 9f &&
                Vector2.Dot(arrowDirection.normalized, step.Direction) >= .72f &&
                Vector2.Dot(projected - step.ProgressPoint, step.Direction) >= -7f;
        }

        public static string DescribeRouteStep(FoundryGuidanceRouteStep step)
        {
            if (!step.Valid) return "다음 이동: 구역 전체 동선을 확인하세요";
            string horizontal = step.Direction.x > .32f ? "오른쪽" : step.Direction.x < -.32f ? "왼쪽" : "";
            string vertical = step.Direction.y > .32f ? "위" : step.Direction.y < -.32f ? "아래" : "";
            string direction = (horizontal + " " + vertical).Trim();
            return "다음 이동: " + direction + (step.IsLanding ? " · 다음 착지 지점" : " · 다음 방향 전환점");
        }

        /// <summary>Wrap at authored spaces, keeping ordinary Korean words intact.
        /// Only a single overlong token falls back to Unicode text-element breaks.</summary>
        public static string WrapHudKoreanText(string text, float width, Func<string, float> measure)
        {
            if (string.IsNullOrEmpty(text) || measure == null || width <= 0f) return text ?? "";
            var output = new List<string>();
            foreach (string paragraph in text.Replace("\r\n", "\n").Split('\n'))
            {
                var line = new StringBuilder();
                foreach (string word in paragraph.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string next = line.Length > 0 ? line + " " + word : word;
                    if (measure(next) <= width) { line.Clear(); line.Append(next); continue; }
                    if (line.Length > 0) { output.Add(line.ToString()); line.Clear(); }
                    if (measure(word) <= width) { line.Append(word); continue; }
                    var elements = StringInfo.GetTextElementEnumerator(word);
                    while (elements.MoveNext())
                    {
                        string element = elements.GetTextElement();
                        if (line.Length > 0 && measure(line + element) > width)
                        { output.Add(line.ToString()); line.Clear(); }
                        line.Append(element);
                    }
                }
                output.Add(line.ToString());
            }
            return string.Join("\n", output);
        }
    }
}
