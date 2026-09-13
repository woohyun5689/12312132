using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public static class FoundryRobotDeathAnimation
    {
        private static readonly Dictionary<(FoundryRobotKind, float), Sprite[]> Clips = new();
        private static readonly float[] FrameEnds = { .06f, .15f, .24f, .36f, .48f, .60f, .75f, .95f };
        public const float FadeStart = 1.35f;
        public const float Duration = 1.7f;
        private static Material material;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetClipCache() => Clips.Clear();

        public static Material Material
        {
            get
            {
                if (!material)
                {
                    var shader = Resources.Load<Shader>("Shaders/RobotDeath");
                    if (!shader) { Debug.LogError("Missing robot destruction shader."); return null; }
                    material = new Material(shader) { name = "Robot destruction - background removal" };
                }
                return material;
            }
        }

        // Source sheet pixels per pixel of the existing walk sprite. Keeps the first death pose the same size.
        private static float SourceScale(FoundryRobotKind kind) => kind switch
        {
            FoundryRobotKind.Flyer => 200f / 34f,
            FoundryRobotKind.Gunner => 332f / 51f,
            FoundryRobotKind.Shield => 324f / 51f,
            FoundryRobotKind.Leaper => 256f / 46f,
            _ => 264f / 39f
        };

        private static float FloorPixel(FoundryRobotKind kind, int row) => kind switch
        {
            FoundryRobotKind.Flyer => row == 0 ? 458 : 370,
            FoundryRobotKind.Gunner => row == 0 ? 458 : 380,
            FoundryRobotKind.Shield => row == 0 ? 458 : 362,
            FoundryRobotKind.Leaper => row == 0 ? 464 : 385,
            _ => row == 0 ? 474 : 378
        };

        public static float HoverOffset(float walkPixelsPerUnit) => 98f / (SourceScale(FoundryRobotKind.Flyer) * walkPixelsPerUnit);

        public static Sprite[] Load(FoundryRobotKind kind, float walkPixelsPerUnit)
        {
            var key = (kind, walkPixelsPerUnit);
            if (Clips.TryGetValue(key, out var cached) && FoundryRobotVisual.HasLiveFrames(cached)) return cached;
            var texture = Resources.Load<Texture2D>("FoundryRobots/" + kind + "_death");
            if (!texture) { Debug.LogError("Missing robot destruction sheet: " + kind); return null; }
            int width = texture.width / 4, height = texture.height / 2;
            var frames = new Sprite[8];
            for (int index = 0; index < frames.Length; index++)
            {
                int row = index / 4;
                // The reference sheets use top-left cell coordinates; Sprite.Create uses bottom-left.
                var rect = new Rect(index % 4 * width, (1 - row) * height, width, height);
                var pivot = new Vector2(180f / 384f, 1f - FloorPixel(kind, row) / 512f);
                frames[index] = Sprite.Create(texture, rect, pivot, SourceScale(kind) * walkPixelsPerUnit,
                    0, SpriteMeshType.FullRect);
                frames[index].name = kind + "_death_" + index;
            }
            Clips[key] = frames;
            return frames;
        }

        public static int FrameAt(float age)
        {
            for (int index = 0; index < FrameEnds.Length; index++)
                if (age < FrameEnds[index]) return index;
            return 7;
        }
    }
}
