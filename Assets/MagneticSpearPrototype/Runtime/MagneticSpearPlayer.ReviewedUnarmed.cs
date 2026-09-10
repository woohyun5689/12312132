using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed partial class MagneticSpearPlayer
    {
        private readonly Dictionary<string, ReviewedCharacterLibrary.Clip> reviewedUnarmedClips = new();

        private void BuildReviewedUnarmedClips()
        {
            reviewedUnarmedClips.Clear();
            if (!reviewedLibrary) return;
            var sprites = new Dictionary<string, Sprite>();
            foreach (var sprite in Resources.LoadAll<Sprite>("ReviewedUnarmed"))
                sprites[sprite.name] = sprite;

            // Keep takeoff, apex, fall, landing and second-jump timing identical
            // to the armed character; only replace the supplied drawings.
            foreach (var id in new[] { "idle", "run", "jump_start", "jump_rise",
                         "jump_apex", "jump_fall", "jump_land", "double_jump" })
            {
                var source = reviewedLibrary.FindClip(id);
                if (source?.frames == null) continue;
                var frames = new ReviewedCharacterLibrary.Frame[source.frames.Length];
                bool complete = true;
                for (int i = 0; i < frames.Length; i++)
                {
                    var original = source.frames[i];
                    if (!original.sprite || !sprites.TryGetValue("unarmed_" + original.sprite.name, out var sprite))
                    { complete = false; break; }
                    frames[i] = new ReviewedCharacterLibrary.Frame
                    { sprite = sprite, durationSeconds = original.durationSeconds };
                }
                if (!complete) continue;
                // Include the two additional relaxed poses from the idle sheet.
                if (id == "idle" && sprites.TryGetValue("unarmed_idle_04", out var idle4) &&
                    sprites.TryGetValue("unarmed_idle_05", out var idle5))
                {
                    var sequence = new List<ReviewedCharacterLibrary.Frame>(frames)
                    {
                        new() { sprite = idle4, durationSeconds = .42f },
                        new() { sprite = idle5, durationSeconds = .42f }
                    };
                    frames = sequence.ToArray();
                }
                reviewedUnarmedClips[id] = new ReviewedCharacterLibrary.Clip
                { id = id, alignmentMode = "foot", loop = source.loop, frames = frames };
            }
        }

        private ReviewedCharacterLibrary.Clip FindReviewedUnarmedClip(string id) =>
            reviewedUnarmedClips.TryGetValue(id, out var clip) ? clip : null;
    }
}
