using System;
using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    /// <summary>
    /// Applies saved, non-cumulative background-only presentation. Authored
    /// bottom centers and the textured foundations stay fixed in the world.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed partial class FoundryBackdropDepthLayout : MonoBehaviour
    {
        public const string RootName = "공간 배경 · 기존 도시 이미지 3중 겹침";
        [Serializable]
        public sealed class Entry
        {
            public SpriteRenderer renderer;
            public int layer;
            public bool scaleSilhouette;
            public Vector3 authoredLocalPosition;
            public Vector3 authoredLocalScale;
            // Scene-authored roof attachment. Original placement remains available
            // for comparison/recovery, but later depth-scale changes must fit the roof.
            public bool roofMounted;
            public Vector3 roofLocalBottom;
            public float roofScaleLimit;
            public float roofLeft, roofRight, roofY;
            public bool hasCommittedEdit, hadRoofAttachment;
            public Vector3 committedLocalPosition, committedLocalScale;
            public bool hasAppliedPose;
            public Vector3 lastAppliedLocalPosition, lastAppliedLocalScale;
            public Quaternion lastAppliedLocalRotation;
            public Sprite lastAppliedSprite;
            public Transform lastAppliedParent;
            public Vector3 BasePosition => hasCommittedEdit ? committedLocalPosition : authoredLocalPosition;
            public Vector3 BaseScale => hasCommittedEdit ? committedLocalScale : authoredLocalScale;
        }
        [SerializeField, HideInInspector] private Entry[] entries = Array.Empty<Entry>();
        private FoundryBackdropDepthTone[] tones;
        private float nextToneRefresh;
        public IReadOnlyList<Entry> Entries => entries;

        /// <summary>Editor binding only; never resnapshot an already-scaled layout.</summary>
        public void Configure()
        {
            if (name != RootName) throw new InvalidOperationException("Bind only the authored spatial-city background root.");
            RebuildRegistration(entries.Length == 0);
            Refresh();
        }

        private static int LayerIndex(Transform parent)
        {
            if (!parent) return -1;
            if (parent.name.StartsWith("01 · 뒤쪽 도시")) return 0;
            if (parent.name.StartsWith("02 · 서로 겹치는 공장")) return 1;
            if (parent.name.StartsWith("03 · 가까운 설비와 상점")) return 2;
            return -1;
        }

        private void OnEnable() { nextToneRefresh = 0; Refresh(Application.isPlaying); }
        private void LateUpdate() => Refresh(Application.isPlaying);

        public void Refresh(bool applyPlacement = true)
        {
            if (entries == null || entries.Length == 0) return;
            if (HasPendingManualEdits) manualEditing = true;
            var profile = FoundryBackdropDepthProfile.Current;
            if (tones == null || tones.Length != entries.Length)
            {
                tones = new FoundryBackdropDepthTone[entries.Length];
                for (int i = 0; i < entries.Length; i++)
                    tones[i] = new FoundryBackdropDepthTone(entries[i].renderer, entries[i].layer, true);
            }
            bool updateTone = Time.realtimeSinceStartup >= nextToneRefresh;
            if (updateTone) nextToneRefresh = Time.realtimeSinceStartup + .20f;
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (!entry.renderer || !entry.renderer.sprite) continue;
                if (applyPlacement && !manualEditing && entry.scaleSilhouette && entry.renderer.gameObject.activeInHierarchy && !entry.renderer.GetComponent<Collider2D>())
                {
                    float multiplier = profile ? profile.CityScale(entry.layer) : 1f;
                    if (entry.roofMounted) multiplier = Mathf.Min(multiplier, entry.roofScaleLimit);
                    Vector3 scale = entry.BaseScale;
                    var bounds = entry.renderer.sprite.bounds;
                    // Transform-space bottom-center anchoring works with both
                    // centered imported sprites and bottom-pivot city slices.
                    Vector3 pivot = new Vector3(bounds.center.x * scale.x, bounds.min.y * scale.y, 0f);
                    var targetPosition = entry.BasePosition + pivot * (1f - multiplier);
                    var targetScale = new Vector3(scale.x * multiplier, scale.y * multiplier, scale.z);
                    if (entry.roofMounted)
                        targetPosition = entry.roofLocalBottom - new Vector3(
                            bounds.center.x * targetScale.x, bounds.min.y * targetScale.y, 0f);
                    if (entry.renderer.transform.localPosition != targetPosition)
                        entry.renderer.transform.localPosition = targetPosition;
                    if (entry.renderer.transform.localScale != targetScale)
                        entry.renderer.transform.localScale = targetScale;
                    CaptureApplied(entry);
                }
                if (updateTone) tones[i].Apply(profile);
            }
        }

        private void OnDisable()
        {
            if (tones != null) foreach (var tone in tones) tone?.Restore();
            tones = null;
            // Disabling this component must never discard a manual placement.
        }
    }
}
