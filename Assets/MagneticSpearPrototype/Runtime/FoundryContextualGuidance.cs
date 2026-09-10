using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    // Presentation-only context. The authored route, colliders, marker activation,
    // materials, object visibility and player controls are deliberately untouched.
    public sealed partial class FoundryStageController
    {
        private sealed class GuidanceArrow
        {
            public SpriteRenderer Renderer;
            public float OriginalAlpha;
            public Vector2 ReferencePoint, Direction;
        }

        private readonly List<GuidanceArrow> guidanceArrows = new();
        private int guidanceRoom = -1;
        private uint guidanceSeenRooms;
        private uint guidanceSeenActions;
        private int guidanceActionKey = -1;
        private float guidanceHeaderRemaining;
        private float guidanceActionRemaining;
        private float guidanceActionShown;
        private float guidanceQuietAmount;
        private float guidanceIdleSeconds;
        private Vector2 guidanceProgressPosition;
        private bool guidanceInitialized;
        private GUIStyle guidanceRoomStyle;
        private FoundryCampaignRoute guidanceRoute;
        private FoundryRouteSection guidanceSection;
        private FoundryGuidanceRouteStep guidanceStep;
        private Vector2 guidancePreviousPosition;
        private readonly Dictionary<string, string> guidanceWrappedText = new();

        public bool ControlsVisible => showControls;
        public float GuidanceQuietAmount => guidanceQuietAmount;
        public float GuidanceIdleSeconds => guidanceIdleSeconds;
        public int ContextualArrowRendererCount => guidanceArrows.Count;
        public FoundryGuidanceRouteStep CurrentGuidanceStep => guidanceStep;
        public string ImmediateRouteHint => DescribeRouteStep(guidanceStep);
        public float ExpandedRoomHeaderAmount => showControls ? 1f :
            Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(guidanceHeaderRemaining / .9f)) * (1f - guidanceQuietAmount);
        public bool ContextActionHintVisible => !paused && !cleared && !showControls &&
            guidanceQuietAmount < .65f && (guidanceActionRemaining > 0f || guidanceIdleSeconds >= 6f);

        public void SetControlsVisible(bool visible) => showControls = visible;

        private void InitializeContextualGuidance()
        {
            if (!Application.isPlaying || !player) return;
            if (guidanceArrows.Count == 0)
            {
                // The spatial pass authors each arrow as five flat SpriteRenderer
                // pieces. Exact names exclude hazards, hooks and checkpoint lamps.
                foreach (var renderer in GetComponentsInChildren<SpriteRenderer>())
                {
                    if (!IsContextualRouteArrow(renderer.name)) continue;
                    guidanceArrows.Add(new GuidanceArrow { Renderer = renderer, OriginalAlpha = renderer.color.a });
                }
                var renderers = new List<SpriteRenderer>();
                foreach (var arrow in guidanceArrows) renderers.Add(arrow.Renderer);
                foreach (var arrow in guidanceArrows)
                    ResolveContextualArrow(arrow.Renderer, renderers, out arrow.ReferencePoint, out arrow.Direction);
            }
            guidanceRoute = GetComponentInChildren<FoundryCampaignRoute>();
            guidanceProgressPosition = player.CorePosition;
            guidancePreviousPosition = player.CorePosition;
            guidanceIdleSeconds = 0f;
            guidanceInitialized = true;
            UpdateImmediateRouteStep(CurrentRouteRoom());
            RefreshContextualGuidanceArrows(1f);
        }

        public static bool IsContextualRouteArrow(string objectName) => objectName == "Flow Route Arrow" ||
            objectName == "Flow Arrow Head" || objectName == "Route Arrow" || objectName == "Arrow Head";

        // Bind all five existing pieces to the shaft's direction, so filtering
        // never leaves a misleading half-arrow because a head is rotated ±45°.
        public static void ResolveContextualArrow(SpriteRenderer renderer, IReadOnlyList<SpriteRenderer> arrows,
            out Vector2 referencePoint, out Vector2 direction)
        {
            referencePoint = renderer ? (Vector2)renderer.bounds.center : Vector2.zero;
            direction = Vector2.zero;
            if (!renderer || arrows == null || !IsContextualRouteArrow(renderer.name)) return;
            bool flow = renderer.name.StartsWith("Flow ");
            string shaftName = flow ? "Flow Route Arrow" : "Route Arrow";
            SpriteRenderer shaft = renderer.name == shaftName ? renderer : null;
            if (!shaft)
            {
                float best = 1.8f * 1.8f;
                foreach (var candidate in arrows)
                {
                    if (!candidate || candidate.name != shaftName || candidate.transform.parent != renderer.transform.parent) continue;
                    float distance = ((Vector2)candidate.bounds.center - referencePoint).sqrMagnitude;
                    if (distance < best) { best = distance; shaft = candidate; }
                }
            }
            if (!shaft) return;
            Vector2 center = shaft.bounds.center;
            int count = 0;
            referencePoint = Vector2.zero;
            foreach (var candidate in arrows)
            {
                if (!candidate || candidate.name != shaftName || candidate.transform.parent != shaft.transform.parent ||
                    Vector2.Distance(candidate.bounds.center, center) > 1.2f ||
                    (flow && Vector2.Dot(candidate.transform.right, shaft.transform.right) < .99f)) continue;
                referencePoint += (Vector2)candidate.bounds.center; count++;
            }
            referencePoint = count > 0 ? referencePoint / count : center;
            if (flow) { direction = shaft.transform.right; return; }
            Vector2 heads = Vector2.zero;
            count = 0;
            foreach (var candidate in arrows)
            {
                if (!candidate || candidate.name != "Arrow Head" || candidate.transform.parent != shaft.transform.parent ||
                    Vector2.Distance(candidate.bounds.center, referencePoint) > 1.8f) continue;
                heads += (Vector2)candidate.bounds.center; count++;
            }
            if (count > 0) direction = (heads / count - referencePoint).normalized;
        }

        /// <summary>Pure visual policy; useful to verify without moving any scene object.</summary>
        public static float EvaluateRouteArrowAlpha(float distance, float speed, float idleSeconds, bool expandedHelp)
        {
            if (expandedHelp) return 1f;
            float lost = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(5f, 9f, idleSeconds));
            float radius = Mathf.Lerp(19f, 31f, lost);
            float proximity = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(8f, radius, distance));
            float action = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(10f, 18f, speed));
            return Mathf.Lerp(.24f, .92f, lost) * proximity * Mathf.Lerp(1f, .16f, action);
        }

        private void UpdateContextualGuidance()
        {
            if (!player) return;
            if (!guidanceInitialized) InitializeContextualGuidance();
            int room = CurrentRouteRoom();
            if (room != guidanceRoom)
            {
                guidanceRoom = room;
                uint roomBit = 1u << Mathf.Clamp(room, 0, 31);
                bool firstVisit = (guidanceSeenRooms & roomBit) == 0;
                guidanceSeenRooms |= roomBit;
                guidanceHeaderRemaining = firstVisit ? 4f : 0f;
                guidanceIdleSeconds = 0f;
                guidanceProgressPosition = player.CorePosition;
                if (firstVisit) ShowRouteHint(CurrentRouteHint());
            }
            UpdateImmediateRouteStep(room);

            var manager = MagneticGameManager.Instance;
            bool transition = !manager || manager.IsRespawning || manager.TitleScreenActive || manager.Completed;
            if (!paused && !cleared && !transition)
            {
                float delta = Time.deltaTime;
                bool fast = player.Velocity.sqrMagnitude > 12f * 12f;
                guidanceQuietAmount = Mathf.MoveTowards(guidanceQuietAmount, fast ? 1f : 0f, delta * (fast ? 6f : 3f));
                if (Vector2.Distance(player.CorePosition, guidanceProgressPosition) > 4f)
                {
                    guidanceProgressPosition = player.CorePosition;
                    guidanceIdleSeconds = 0f;
                }
                else if (!showControls) guidanceIdleSeconds += delta;
                if (!showControls)
                {
                    guidanceHeaderRemaining = Mathf.Max(0f, guidanceHeaderRemaining - delta);
                    if (guidanceQuietAmount < .2f)
                        routeHintRemaining = Mathf.Max(0f, routeHintRemaining - delta);
                }
                UpdateFirstActionHint(delta);
            }
            else if (transition)
            {
                guidanceIdleSeconds = 0f;
                guidanceProgressPosition = player.CorePosition;
                guidanceStep = default;
            }
            RefreshContextualGuidanceArrows(paused ? 0f : Time.deltaTime);
        }

        private void UpdateImmediateRouteStep(int room)
        {
            if (!guidanceRoute) guidanceRoute = GetComponentInChildren<FoundryCampaignRoute>();
            FoundryRouteSection selected = null;
            if (guidanceRoute && guidanceRoute.sections != null)
                foreach (var section in guidanceRoute.sections)
                    if (section != null && section.roomNumber == room + 1) { selected = section; break; }
            int previous = guidanceStep.Valid && selected == guidanceSection && Vector2.Distance(player.CorePosition, guidancePreviousPosition) < 20f
                ? guidanceStep.SegmentIndex : -1;
            guidanceSection = selected;
            guidanceStep = EvaluateNextRouteStep(selected, player.CorePosition, previous);
            guidancePreviousPosition = player.CorePosition;
        }

        private int CurrentGuidanceAction()
        {
            if (!player || !player.Spear) return -1;
            if (player.HasBufferedThrow) return 1;
            if (player.Traversal && player.Traversal.IsAutoApproaching) return 2;
            if (player.Traversal && player.Traversal.IsActionReady) return 3;
            return player.Spear.State switch
            {
                SpearState.Held => 0,
                SpearState.Anchored => 4,
                SpearState.Returning => 5,
                _ => -1 // A brief flight need not pop another tutorial panel.
            };
        }

        private void UpdateFirstActionHint(float delta)
        {
            int action = CurrentGuidanceAction();
            if (action != guidanceActionKey)
            {
                guidanceActionKey = action;
                guidanceActionShown = 0f;
                guidanceActionRemaining = action >= 0 && (guidanceSeenActions & (1u << action)) == 0 ? 3.5f : 0f;
            }
            // First-time prompts are not consumed while a fast action hides them.
            // Only the currently valid action is described when motion settles.
            if (action < 0 || showControls || guidanceQuietAmount >= .2f || guidanceActionRemaining <= 0f) return;
            guidanceActionRemaining = Mathf.Max(0f, guidanceActionRemaining - delta);
            guidanceActionShown += delta;
            if (guidanceActionShown >= .5f) guidanceSeenActions |= 1u << action;
        }

        private void RefreshContextualGuidanceArrows(float delta)
        {
            if (!player) return;
            float speed = player.Velocity.magnitude;
            foreach (var arrow in guidanceArrows)
            {
                if (!arrow.Renderer) continue;
                var color = arrow.Renderer.color;
                float target = arrow.OriginalAlpha * EvaluateRouteArrowAlpha(
                    Vector2.Distance(player.CorePosition, arrow.ReferencePoint), speed, guidanceIdleSeconds, showControls) *
                    (IsArrowForNextStep(guidanceSection, guidanceStep, arrow.ReferencePoint, arrow.Direction) ? 1f : 0f);
                // Alpha is the only renderer property changed. Preserve current
                // RGB, sprite/material, enabled state and every authored transform.
                float alpha = Mathf.MoveTowards(color.a, target, Mathf.Max(0f, delta) * 2.8f);
                if (Mathf.Abs(color.a - alpha) > .0001f)
                {
                    color.a = alpha;
                    arrow.Renderer.color = color;
                }
            }
        }

        public float ContextualArrowTargetAlpha(SpriteRenderer renderer)
        {
            if (!player) return 0f;
            foreach (var arrow in guidanceArrows)
                if (arrow.Renderer == renderer)
                    return arrow.OriginalAlpha * EvaluateRouteArrowAlpha(Vector2.Distance(player.CorePosition, arrow.ReferencePoint),
                        player.Velocity.magnitude, guidanceIdleSeconds, showControls) *
                        (IsArrowForNextStep(guidanceSection, guidanceStep, arrow.ReferencePoint, arrow.Direction) ? 1f : 0f);
            return 0f;
        }

        private void RestoreContextualGuidanceArrows()
        {
            foreach (var arrow in guidanceArrows)
            {
                if (!arrow.Renderer) continue;
                var color = arrow.Renderer.color;
                color.a = arrow.OriginalAlpha;
                arrow.Renderer.color = color;
            }
            guidanceArrows.Clear();
            guidanceInitialized = false;
            guidanceRoute = null;
            guidanceSection = null;
            guidanceStep = default;
        }

        private void OnDisable() => RestoreContextualGuidanceArrows();

        private string WrappedGuidanceText(string text, GUIStyle style, float width)
        {
            string key = style.fontSize + "/" + style.fontStyle + "/" + width + "/" + text;
            if (guidanceWrappedText.TryGetValue(key, out var wrapped)) return wrapped;
            if (guidanceWrappedText.Count > 96) guidanceWrappedText.Clear();
            wrapped = WrapHudKoreanText(text, width - 4f, value => style.CalcSize(new GUIContent(value)).x);
            guidanceWrappedText[key] = wrapped;
            return wrapped;
        }

        private float DrawContextualRoomHeader()
        {
            guidanceRoomStyle ??= new GUIStyle(mutedStyle)
            {
                fontSize = 14,
                normal = { textColor = new Color(.76f, .84f, .83f) }
            };
            float expanded = ExpandedRoomHeaderAmount;
            string section = CurrentSection();
            float panelWidth = Mathf.Clamp(titleStyle.CalcSize(new GUIContent(section)).x + 26f, 340f, 474f);
            float textWidth = panelWidth - 26f;
            string title = WrappedGuidanceText(section, titleStyle, textWidth);
            float titleHeight = Mathf.Max(25f, titleStyle.CalcHeight(new GUIContent(title), textWidth));
            float headerHeight = titleHeight + 29f;
            string compactTitle = WrappedGuidanceText(section, guidanceRoomStyle, 474f);
            float compactHeight = Mathf.Max(24f, guidanceRoomStyle.CalcHeight(new GUIContent(compactTitle), 474f));
            var before = GUI.color;
            if (expanded > .001f)
            {
                GUI.color = new Color(before.r, before.g, before.b, before.a * expanded);
                DrawPanel(new Rect(22, 22, panelWidth, headerHeight), new Color(.015f, .03f, .045f, .66f));
                DrawPanel(new Rect(22, 22, 2, headerHeight), new Color(.24f, .82f, .76f, .92f));
                GUI.Label(new Rect(35, 27, textWidth, titleHeight), title, titleStyle);
                GUI.Label(new Rect(35, 27 + titleHeight, textWidth, 20), "자기창  /  " + FormatElapsed(), mutedStyle);
            }
            if (expanded < .999f)
            {
                GUI.color = new Color(before.r, before.g, before.b, before.a * (1f - expanded));
                DrawPanel(new Rect(22, 22, 2, compactHeight - 6f), new Color(.24f, .82f, .76f, .62f));
                GUI.Label(new Rect(32, 20, 474, compactHeight), compactTitle, guidanceRoomStyle);
            }
            GUI.color = before;
            float bottom = expanded > .001f ? 22f + headerHeight : 24f + compactHeight;
            if (!paused && !cleared && guidanceStep.Valid && (showControls || guidanceQuietAmount < .8f))
            {
                float alpha = showControls ? 1f : 1f - guidanceQuietAmount;
                GUI.color = new Color(before.r, before.g, before.b, before.a * alpha);
                DrawPanel(new Rect(22, bottom + 5f, 474f, 27f), new Color(.015f, .03f, .045f, .70f));
                DrawPanel(new Rect(22, bottom + 5f, 2f, 27f), new Color(.95f, .68f, .29f, .85f));
                GUI.Label(new Rect(35, bottom + 8f, 448f, 22f), ImmediateRouteHint, guidanceRoomStyle);
                GUI.color = before;
                bottom += 32f;
            }
            return bottom;
        }
    }
}
