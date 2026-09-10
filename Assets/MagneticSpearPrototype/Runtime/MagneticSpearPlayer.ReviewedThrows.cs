using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed partial class MagneticSpearPlayer
    {
        private ReviewedCharacterLibrary.Clip[] reviewedThrowClips;
        private string reviewedThrowClipId;
        private Vector2 reviewedThrowDirection = Vector2.right;

        private void BuildReviewedThrowClips()
        {
            var angles = Resources.LoadAll<Sprite>("ReviewedTraversal/ThrowAngles");
            var upward = Resources.Load<Sprite>("ReviewedTraversal/ThrowUp");
            reviewedThrowClips = new ReviewedCharacterLibrary.Clip[4];
            var names = new[] { "spear_throw_horizontal", "spear_throw_shallow", "spear_throw_diagonal" };
            for (int i = 0; i < names.Length; i++)
                foreach (var sprite in angles)
                    if (sprite.name == names[i])
                    {
                        reviewedThrowClips[i] = MakeReviewedThrowClip(names[i], sprite);
                        break;
                    }
            if (upward) reviewedThrowClips[3] = MakeReviewedThrowClip("spear_throw_up", upward);
        }

        private static ReviewedCharacterLibrary.Clip MakeReviewedThrowClip(string id, Sprite sprite) => new()
        {
            id = id, alignmentMode = "foot", loop = false,
            frames = new[] { new ReviewedCharacterLibrary.Frame
                { sprite = sprite, durationSeconds = VisualThrowDuration } }
        };

        private ReviewedCharacterLibrary.Clip FindReviewedThrowClip(string id)
        {
            if (id == null || reviewedThrowClips == null) return null;
            foreach (var clip in reviewedThrowClips)
                if (clip != null && clip.id == id) return clip;
            return null;
        }

        private static bool IsReviewedThrowClip(string id) =>
            id != null && id.StartsWith("spear_throw_", System.StringComparison.Ordinal);

        private void SelectReviewedThrow(Vector2 direction)
        {
            reviewedThrowDirection = direction;
            // Lock the pose to the actual released spear, including aim assistance.
            // Moving the mouse afterwards cannot change an in-progress throw.
            float elevation = Mathf.Atan2(direction.y, Mathf.Abs(direction.x)) * Mathf.Rad2Deg;
            reviewedThrowClipId = elevation >= 67.5f ? "spear_throw_up" :
                elevation >= 30f ? "spear_throw_diagonal" :
                elevation >= 7.5f ? "spear_throw_shallow" : "spear_throw_horizontal";
        }
    }
}
