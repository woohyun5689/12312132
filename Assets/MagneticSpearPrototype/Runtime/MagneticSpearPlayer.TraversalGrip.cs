using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed partial class MagneticSpearPlayer
    {
        internal bool TryGetReviewedTraversalGrip(out Vector2 worldGrip)
        {
            worldGrip = default;
            if (!UsesReviewedSprite || !reviewedRenderer.sprite) return false;

            var sprite = reviewedRenderer.sprite;
            // Centers of the lowered free hands in the original 75 by 80
            // frames, in bottom-left pixels. The raised hand remains the pivot.
            Vector2 handPixel;
            switch (sprite.name)
            {
                case "wall_hang_00": handPixel = new Vector2(25.5f, 25.5f); break;
                case "wall_hang_01": handPixel = new Vector2(33.5f, 25.5f); break;
                default: return false;
            }

            var localGrip = (handPixel - sprite.pivot) / sprite.pixelsPerUnit;
            if (reviewedRenderer.flipX) localGrip.x = -localGrip.x;
            if (reviewedRenderer.flipY) localGrip.y = -localGrip.y;
            worldGrip = reviewedRenderer.transform.TransformPoint(localGrip);
            return true;
        }
    }
}
