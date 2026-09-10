using System;
using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed partial class FoundryBackdropDepthLayout
    {
        [Serializable]
        public sealed class RegistrationReport
        {
            public int registered, added, removed, unregisteredActive, missingReferences, backgroundColliders;
            public string[] warnings = Array.Empty<string>();
            public bool Valid => unregisteredActive == 0 && missingReferences == 0 && backgroundColliders == 0 && warnings.Length == 0;
        }
        [SerializeField, InspectorName("씬 직접 편집 중 · 현재 위치 보존")] private bool manualEditing;
        public bool ManualEditing => manualEditing;
        public bool HasRoofPlacementHistory
        {
            get { foreach (var e in entries) if (e.roofMounted || e.hadRoofAttachment) return true; return false; }
        }
        public bool HasPendingManualEdits
        {
            get
            {
                foreach (var entry in entries)
                {
                    if (!entry.renderer || !entry.renderer.gameObject.activeInHierarchy) continue;
                    EnsureAppliedReference(entry);
                    if (PoseChanged(entry)) return true;
                }
                return false;
            }
        }
        public void BeginManualEdit()
        {
            foreach (var entry in entries) if (entry.renderer) EnsureAppliedReference(entry);
            manualEditing = true;
        }

        /// <summary>Adopts the current appearance without snapping, saving or cumulative scaling.</summary>
        public void CommitManualEdits()
        {
            RebuildRegistration();
            foreach (var entry in entries)
            {
                if (!entry.renderer || !entry.renderer.sprite || !entry.renderer.gameObject.activeInHierarchy) continue;
                EnsureAppliedReference(entry);
                if (!PoseChanged(entry)) continue;
                entry.hadRoofAttachment |= entry.roofMounted;
                entry.roofMounted = false;
                AdoptAppearance(entry);
                CaptureApplied(entry);
            }
            manualEditing = false;
            nextToneRefresh = 0;
            Refresh(false);
        }

        /// <summary>Diff actual children; original authored records and inactive preservation remain intact.</summary>
        public RegistrationReport RebuildRegistration(bool initializeLegacy = false)
        {
            var previous = new Dictionary<SpriteRenderer, Entry>();
            var next = new List<Entry>();
            int removed = 0, added = 0;
            foreach (var entry in entries)
            {
                if (!entry.renderer || !entry.renderer.transform.IsChildOf(transform) || IsEdgeFinishPart(entry.renderer.transform) ||
                    LayerOf(entry.renderer.transform) < 0 || previous.ContainsKey(entry.renderer)) { removed++; continue; }
                EnsureAppliedReference(entry);
                previous.Add(entry.renderer, entry);
                entry.layer = LayerOf(entry.renderer.transform);
                next.Add(entry);
            }
            foreach (var renderer in GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (previous.ContainsKey(renderer) || !renderer.gameObject.activeInHierarchy || IsEdgeFinishPart(renderer.transform)) continue;
                int layer = LayerOf(renderer.transform);
                if (layer < 0 || !renderer.sprite || renderer.GetComponent<Collider2D>()) continue;
                string label = renderer.name;
                // Initial legacy foundations keep their original role. Every
                // subsequently added/duplicated background is roof-eligible,
                // including descriptive Korean names containing the separator.
                bool primary = !initializeLegacy || !label.Contains(" · ");
                var entry = new Entry { renderer = renderer, layer = layer, scaleSilhouette = primary,
                    authoredLocalPosition = renderer.transform.localPosition, authoredLocalScale = renderer.transform.localScale };
                // A new object already has the user-selected displayed scale.
                AdoptAppearance(entry); CaptureApplied(entry);
                next.Add(entry); added++;
            }
            if (tones != null) foreach (var tone in tones) tone?.Restore();
            tones = null;
            entries = next.ToArray();
            var report = InspectRegistration(); report.added = added; report.removed = removed;
            return report;
        }

        public RegistrationReport InspectRegistration()
        {
            var known = new HashSet<SpriteRenderer>();
            var warnings = new List<string>();
            int missing = 0, unregistered = 0;
            foreach (var entry in entries)
            {
                if (!entry.renderer) { missing++; continue; }
                if (!known.Add(entry.renderer)) warnings.Add("중복 등록: " + entry.renderer.name);
                if (!entry.renderer.transform.IsChildOf(transform)) warnings.Add("배경 밖으로 이동한 참조: " + entry.renderer.name);
                if (!entry.renderer.sprite) warnings.Add("이미지가 없는 배경: " + entry.renderer.name);
            }
            foreach (var renderer in GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (!renderer.gameObject.activeInHierarchy || IsEdgeFinishPart(renderer.transform)) continue;
                if (!known.Contains(renderer))
                {
                    unregistered++;
                    warnings.Add((LayerOf(renderer.transform) < 0 ? "01/02/03 레이어 안으로 옮긴 뒤 등록: " : "새 배경 등록 필요: ") + renderer.name);
                }
            }
            return new RegistrationReport { registered = entries.Length, unregisteredActive = unregistered,
                missingReferences = missing, backgroundColliders = GetComponentsInChildren<Collider2D>(true).Length, warnings = warnings.ToArray() };
        }

        /// <summary>Stores a verified roof anchor; call Refresh explicitly to place it.</summary>
        public void PreserveManualPlacement(SpriteRenderer renderer)
        {
            foreach (var entry in entries) if (entry.renderer == renderer && renderer && renderer.sprite)
            {
                entry.hadRoofAttachment |= entry.roofMounted;
                entry.roofMounted = false;
                AdoptAppearance(entry); CaptureApplied(entry);
                return;
            }
        }

        /// <summary>Stores a verified roof anchor; call Refresh explicitly to place it.</summary>
        public void SetRoofAttachment(SpriteRenderer renderer, Vector2 worldBottom, float left, float right, float y)
        {
            Entry selected = null;
            foreach (var entry in entries) if (entry.renderer == renderer) { selected = entry; break; }
            if (selected == null || !renderer || !renderer.sprite) throw new InvalidOperationException("배경을 먼저 재등록하세요.");
            if (!selected.scaleSilhouette) { selected.scaleSilhouette = true; AdoptAppearance(selected); }
            var parent = renderer.transform.parent;
            float width = renderer.sprite.bounds.size.x * Mathf.Abs(selected.BaseScale.x * (parent ? parent.lossyScale.x : 1f));
            float space = Mathf.Min(worldBottom.x - left - .35f, right - .35f - worldBottom.x) * 2f;
            if (width <= .001f || space <= 0f) throw new InvalidOperationException("이미지 폭과 지붕 범위를 확인하세요.");
            selected.roofMounted = selected.hadRoofAttachment = true;
            selected.roofLocalBottom = parent ? parent.InverseTransformPoint(new Vector3(worldBottom.x, worldBottom.y, 0)) : (Vector3)worldBottom;
            selected.roofScaleLimit = space / width;
            selected.roofLeft = left; selected.roofRight = right; selected.roofY = y;
            CaptureApplied(selected);
        }
        private int LayerOf(Transform child)
        {
            for (var parent = child.parent; parent && parent != transform; parent = parent.parent)
            {
                int layer = LayerIndex(parent);
                if (layer >= 0) return layer;
            }
            return -1;
        }
        public static bool IsEdgeFinishPart(Transform child)
        {
            for (var parent = child; parent; parent = parent.parent)
                if (parent.name.Contains("연결교 마감 · 기존 철골")) return true;
            return false;
        }
        private static float LayerMultiplier(Entry entry)
        {
            var profile = FoundryBackdropDepthProfile.Current;
            return entry.scaleSilhouette && profile ? profile.CityScale(entry.layer) : 1f;
        }
        private static void EnsureAppliedReference(Entry entry)
        {
            if (entry.hasAppliedPose && !entry.lastAppliedParent && entry.renderer)
                entry.lastAppliedParent = entry.renderer.transform.parent;
            if (entry.hasAppliedPose || !entry.renderer) return;
            var scale = entry.BaseScale;
            var position = entry.BasePosition;
            if (entry.scaleSilhouette && entry.renderer.sprite)
            {
                float multiplier = LayerMultiplier(entry);
                if (entry.roofMounted) multiplier = Mathf.Min(multiplier, entry.roofScaleLimit);
                var bounds = entry.renderer.sprite.bounds;
                position += new Vector3(bounds.center.x * scale.x, bounds.min.y * scale.y, 0) * (1f - multiplier);
                scale = new Vector3(scale.x * multiplier, scale.y * multiplier, scale.z);
                if (entry.roofMounted) position = entry.roofLocalBottom - new Vector3(bounds.center.x * scale.x, bounds.min.y * scale.y, 0);
            }
            entry.lastAppliedLocalPosition = position; entry.lastAppliedLocalScale = scale;
            entry.lastAppliedLocalRotation = entry.renderer.transform.localRotation;
            entry.lastAppliedParent = entry.renderer.transform.parent;
            entry.lastAppliedSprite = entry.renderer.sprite; entry.hasAppliedPose = true;
        }
        private static bool PoseChanged(Entry entry) =>
            (entry.renderer.transform.localPosition - entry.lastAppliedLocalPosition).sqrMagnitude > .000001f ||
            (entry.renderer.transform.localScale - entry.lastAppliedLocalScale).sqrMagnitude > .000001f ||
            Quaternion.Angle(entry.renderer.transform.localRotation, entry.lastAppliedLocalRotation) > .01f ||
            entry.renderer.sprite != entry.lastAppliedSprite ||
            entry.renderer.transform.parent != entry.lastAppliedParent;
        private static void CaptureApplied(Entry entry)
        {
            entry.lastAppliedLocalPosition = entry.renderer.transform.localPosition;
            entry.lastAppliedLocalScale = entry.renderer.transform.localScale;
            entry.lastAppliedLocalRotation = entry.renderer.transform.localRotation;
            entry.lastAppliedParent = entry.renderer.transform.parent;
            entry.lastAppliedSprite = entry.renderer.sprite; entry.hasAppliedPose = true;
        }
        private static void AdoptAppearance(Entry entry)
        {
            float multiplier = Mathf.Max(.01f, LayerMultiplier(entry));
            var scale = entry.renderer.transform.localScale;
            var position = entry.renderer.transform.localPosition;
            if (entry.scaleSilhouette)
            {
                var bounds = entry.renderer.sprite.bounds;
                var bottom = position + new Vector3(bounds.center.x * scale.x, bounds.min.y * scale.y, 0);
                scale = new Vector3(scale.x / multiplier, scale.y / multiplier, scale.z);
                position = bottom - new Vector3(bounds.center.x * scale.x, bounds.min.y * scale.y, 0);
            }
            entry.hasCommittedEdit = true;
            entry.committedLocalPosition = position; entry.committedLocalScale = scale;
        }
    }
}
