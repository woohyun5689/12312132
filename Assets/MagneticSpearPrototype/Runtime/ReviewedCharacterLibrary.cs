using System;
using UnityEngine;

namespace MagneticSpearPrototype
{
    /// <summary>The reviewed sprite frames and their authored timing, loaded without an Animator.</summary>
    public sealed class ReviewedCharacterLibrary : ScriptableObject
    {
        public const string ResourcePath = "ReviewedCharacter/CharacterLibrary";

        [Serializable]
        public sealed class Frame
        {
            public Sprite sprite;
            public float durationSeconds;
            public bool hasHandAnchor;
            public Vector2 handOffset;
        }

        [Serializable]
        public sealed class Clip
        {
            public string id;
            public bool loop;
            public string alignmentMode;
            public Frame[] frames;
        }

        public Sprite[] sprites = Array.Empty<Sprite>();
        public Clip[] clips = Array.Empty<Clip>();

        public Clip FindClip(string id)
        {
            if (clips == null || string.IsNullOrEmpty(id)) return null;
            foreach (var clip in clips)
                if (clip != null && string.Equals(clip.id, id, StringComparison.Ordinal)) return clip;
            return null;
        }

        public Sprite FindSprite(string id)
        {
            if (sprites == null || string.IsNullOrEmpty(id)) return null;
            foreach (var sprite in sprites)
                if (sprite && string.Equals(sprite.name, id, StringComparison.Ordinal)) return sprite;
            return null;
        }
    }
}
