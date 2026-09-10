using System;
using UnityEngine;

namespace MagneticSpearPrototype
{
    /// <summary>
    /// Moves an already-authored, stage-locked backdrop. The editor creates three
    /// layers of nine SpriteRenderers; Play never creates or replaces scene objects.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(10000)]
    public sealed partial class FoundryBackdropLayers : MonoBehaviour
    {
        public const int LayerCount = 3;
        public const int TilesPerLayer = 9;
        public const int RendererCount = LayerCount * TilesPerLayer;

        [SerializeField] private Camera targetCamera;
        [Tooltip("씬에 저장된 원경/중경/근경 각 9개. 레이어별로 아래쪽 행부터 왼쪽→오른쪽 순서입니다.")]
        [SerializeField] private SpriteRenderer[] authoredTiles = new SpriteRenderer[RendererCount];
        [Tooltip("스테이지 배경의 고정 기준점입니다. 이동하거나 체크포인트를 지나도 다시 잡지 않습니다.")]
        [SerializeField] private Vector2 referenceOrigin;
        [Tooltip("배경 한 장의 월드 너비입니다. 카메라가 매우 넓어지면 빈틈 방지를 위해 필요한 만큼만 확대합니다.")]
        [SerializeField, Min(1f)] private float tileWidth = 75f;
        [Tooltip("화면에서 움직이는 비율입니다. 0이면 카메라에 고정, 1이면 지형과 같은 속도입니다.")]
        [SerializeField] private Vector2 farScroll = new Vector2(0.12f, 0.04f);
        [SerializeField] private Vector2 midScroll = new Vector2(0.30f, 0.12f);
        [SerializeField] private Vector2 nearScroll = new Vector2(0.50f, 0.25f);
        [Tooltip("수직으로 이어지지 않는 도시 원본의 위아래 반복선이 화면에 들어오지 않게 제한합니다. 수평 패럴랙스는 유지됩니다.")]
        [SerializeField] private bool singleSkylineBand;
        [Tooltip("각 원본 PNG에서 읽은 하단 투명 여백 비율입니다. 캔버스 끝이 아니라 실제 도시 바닥선이 화면 밖에 있도록 제한합니다. X=원경, Y=중경, Z=근경.")]
        [SerializeField] private Vector3 skylineBottomPadding;
        private FoundryBackdropDepthTone[] depthTones;

        public Vector2 ReferenceOrigin => referenceOrigin;
        public void UseSingleSkylineBand(bool enabled) { singleSkylineBand = enabled; RefreshPositions(); }
        public float ArtworkBottomPadding(int layer) => Mathf.Clamp(skylineBottomPadding[layer], 0f, .8f);
        public void SetArtworkBottomPadding(Vector3 padding) { skylineBottomPadding = padding; RefreshPositions(); }

        /// <summary>
        /// Bind scene objects created by an editor builder, in layer-major order:
        /// Far[0..8], Mid[9..17], Near[18..26], each row-major from bottom-left.
        /// Supply three existing sprites; this method does not create any objects.
        /// Keep the layer parents unrotated with positive, nonzero scale.
        /// </summary>
        public void Configure(Camera camera, SpriteRenderer[] tiles, Sprite[] sprites,
            Vector2 origin, float width = 75f)
        {
            if (!camera) throw new ArgumentNullException(nameof(camera));
            if (tiles == null || tiles.Length != RendererCount)
                throw new ArgumentException("Create exactly 27 scene SpriteRenderers before binding the backdrop.", nameof(tiles));
            if (sprites == null || sprites.Length != LayerCount)
                throw new ArgumentException("Supply the existing Far, Mid and Near sprites, in that order.", nameof(sprites));
            for (int layer = 0; layer < LayerCount; layer++)
                if (!sprites[layer]) throw new ArgumentException("A background layer sprite is missing.", nameof(sprites));
            for (int index = 0; index < RendererCount; index++)
                if (!tiles[index]) throw new ArgumentException("An authored background renderer is missing.", nameof(tiles));

            if (depthTones != null) foreach (var tone in depthTones) tone?.Restore();
            depthTones = null;
            targetCamera = camera;
            authoredTiles = (SpriteRenderer[])tiles.Clone();
            referenceOrigin = origin;
            tileWidth = Mathf.Max(1f, width);
            for (int layer = 0; layer < LayerCount; layer++)
            {
                var tint = layer == 0 ? new Color(0.34f, 0.43f, 0.50f, 1f)
                    : layer == 1 ? new Color(0.42f, 0.50f, 0.56f, 1f)
                    : new Color(0.49f, 0.55f, 0.60f, 1f);
                for (int tile = 0; tile < TilesPerLayer; tile++)
                {
                    var renderer = authoredTiles[layer * TilesPerLayer + tile];
                    renderer.sprite = sprites[layer];
                    renderer.drawMode = SpriteDrawMode.Simple;
                    renderer.color = tint;
                    renderer.sortingOrder = -120 + layer * 10;
                    renderer.enabled = true;
                    renderer.transform.rotation = Quaternion.identity;
                }
            }
            parallaxManualEditing = false;
            CaptureParallaxReference();
            RefreshPositions();
        }

        private void OnEnable()
        {
            EnsureParallaxReference();
            if (Application.isPlaying) RefreshPositions();
        }

        private void OnDisable()
        {
            if (depthTones != null) foreach (var tone in depthTones) tone?.Restore();
            depthTones = null;
        }

        private void OnValidate()
        {
            tileWidth = Mathf.Max(1f, tileWidth);
            farScroll = ClampScroll(farScroll);
            midScroll = ClampScroll(midScroll);
            nearScroll = ClampScroll(nearScroll);
        }

        private static Vector2 ClampScroll(Vector2 scroll) =>
            new Vector2(Mathf.Clamp01(scroll.x), Mathf.Clamp01(scroll.y));

        private void LateUpdate()
        {
            if (Application.isPlaying) RefreshPositions();
            else ApplyParallaxDepthTones();
        }

        /// <summary>Pure presentation geometry for route-wide seam checks; never moves the camera.</summary>
        public bool TryGetPlane(int layer, Vector2 cameraPosition, float halfHeight, float halfWidth,
            out Vector2 span, out Vector2 planeOrigin, out Vector2Int centerCell)
        {
            span = planeOrigin = Vector2.zero; centerCell = Vector2Int.zero;
            if (layer < 0 || layer >= LayerCount || authoredTiles == null || authoredTiles.Length != RendererCount) return false;
            var source = GetLayerSource(layer);
            if (!source || !source.sprite) return false;
            Vector2 spriteSize = source.sprite.bounds.size;
            if (spriteSize.x <= 0f || spriteSize.y <= 0f) return false;
            var depth = FoundryBackdropDepthProfile.Current;
            float aspect = spriteSize.x / spriteSize.y;
            float layerScale = depth ? depth.ImageScale(layer) : 1f;
            float width = Mathf.Max(tileWidth * layerScale * GetManualLayerScale(layer), halfWidth + .1f, (halfHeight + .1f) * aspect);
            float bottomPadding = singleSkylineBand ? ArtworkBottomPadding(layer) : 0f;
            if (singleSkylineBand) width = Mathf.Max(width, (halfHeight * 2f + 1f) * aspect / (1f - bottomPadding));
            float height = width / aspect;
            Vector2 scroll = ClampScroll(layer == 0 ? farScroll : layer == 1 ? midScroll : nearScroll);
            Vector2 delta = cameraPosition - referenceOrigin;
            planeOrigin = referenceOrigin + new Vector2(delta.x * (1f - scroll.x), delta.y * (1f - scroll.y));
            // Keep the original lower edge when a near image grows. Phase is a
            // constant world offset, never re-based at a checkpoint or room.
            float verticalAlignment = depth && depth.Enabled ? (height - tileWidth / aspect) * .5f : 0f;
            Vector2 editOffset = GetManualLayerOffset(layer);
            planeOrigin.x += width * (depth ? depth.ImagePhase(layer) : 0f) + editOffset.x;
            planeOrigin.y += verticalAlignment;
            if (singleSkylineBand)
            {
                float verticalTravel = Mathf.Max(0, height * .5f - halfHeight - .5f);
                planeOrigin.y = cameraPosition.y - Mathf.Clamp(delta.y * scroll.y - verticalAlignment - editOffset.y,
                    -verticalTravel + height * bottomPadding, verticalTravel);
            }
            else planeOrigin.y += editOffset.y;
            span = new Vector2(width, height);
            centerCell = new Vector2Int(Mathf.FloorToInt((cameraPosition.x - planeOrigin.x) / width + .5f),
                Mathf.FloorToInt((cameraPosition.y - planeOrigin.y) / height + .5f));
            return true;
        }

        public bool SingleSkylineBand => singleSkylineBand;

        /// <summary>Also callable by an editor builder immediately before saving.</summary>
        public void RefreshPositions()
        {
            if (!targetCamera || authoredTiles == null || authoredTiles.Length != RendererCount) return;
            EnsureParallaxReference();
            if (HasPendingManualEdits)
            {
                if (!Application.isPlaying) { parallaxManualEditing = true; ApplyParallaxDepthTones(); return; }
                // Play uses a temporary layer-wide preview, while Unity retains
                // the untouched pre-Play Scene edits when Play ends.
                try { CommitManualEdits(); }
                catch (InvalidOperationException exception)
                {
                    parallaxManualEditing = true;
                    if (!parallaxPlayWarning) { Debug.LogWarning(exception.Message, this); parallaxPlayWarning = true; }
                    return;
                }
            }
            // Entering the helper without moving a copy must not freeze Play.
            if (parallaxManualEditing && !Application.isPlaying) return;
            if (Application.isPlaying) parallaxManualEditing = false;
            Vector2 cameraPosition = targetCamera.transform.position;
            float halfHeight = Mathf.Max(0.01f, targetCamera.orthographicSize);
            float halfWidth = halfHeight * Mathf.Max(0.01f, targetCamera.aspect);
            var depth = FoundryBackdropDepthProfile.Current;
            if (depthTones == null || depthTones.Length != RendererCount)
            {
                depthTones = new FoundryBackdropDepthTone[RendererCount];
                for (int index = 0; index < RendererCount; index++)
                    depthTones[index] = new FoundryBackdropDepthTone(authoredTiles[index], index / TilesPerLayer, false);
            }
            for (int layer = 0; layer < LayerCount; layer++)
            {
                var source = GetLayerSource(layer);
                if (!source || !source.sprite) continue;
                Vector2 spriteSize = source.sprite.bounds.size;
                if (spriteSize.x <= 0f || spriteSize.y <= 0f) continue;

                if (!TryGetPlane(layer, cameraPosition, halfHeight, halfWidth,
                    out var span, out var planeOrigin, out var centerCell)) continue;
                float width = span.x, height = span.y;
                float scale = width / spriteSize.x;

                // Offset copies by whole artwork spans instead of resetting the
                // origin to the camera. This preserves parallax after arbitrarily
                // long travel, checkpoint teleports, and vertical climbs or drops.
                int centerColumn = centerCell.x, centerRow = centerCell.y;
                for (int tile = 0; tile < TilesPerLayer; tile++)
                {
                    var renderer = authoredTiles[layer * TilesPerLayer + tile];
                    if (!renderer || !renderer.sprite) continue;
                    depthTones[layer * TilesPerLayer + tile].Apply(depth);
                    int column = centerColumn + tile % 3 - 1;
                    int row = centerRow + tile / 3 - 1;
                    Vector2 center = planeOrigin + new Vector2(column * width, row * height);
                    Vector2 pivotOffset = renderer.sprite.bounds.center * scale;
                    var child = renderer.transform;
                    var position = new Vector3(center.x - pivotOffset.x, center.y - pivotOffset.y, 0f);
                    var parentScale = child.parent ? child.parent.lossyScale : Vector3.one;
                    var localScale = new Vector3(
                        scale / Mathf.Max(0.0001f, parentScale.x),
                        scale / Mathf.Max(0.0001f, parentScale.y), 1f);
                    if (child.position != position) child.position = position;
                    if (child.localScale != localScale) child.localScale = localScale;
                }
            }
            CaptureParallaxReference();
        }
    }
}
