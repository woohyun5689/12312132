using System;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public enum PlayerEffectKind { Vertical, Horizontal, Spin, Launch, Recall, Diagonal, Hit, GroundWave, Dash, Dust }

    public sealed class ReviewedPlayerEffectLibrary : ScriptableObject
    {
        [Serializable]
        public sealed class Clip
        {
            public PlayerEffectKind kind;
            public Sprite[] frames;
            public float[] seconds;
            public float duration;

            public Sprite At(float normalizedAge)
            {
                if (frames == null || frames.Length == 0) return null;
                float time = Mathf.Clamp01(normalizedAge) * duration;
                for (int i = 0; i < frames.Length - 1; i++)
                {
                    time -= seconds[i];
                    if (time < 0f) return frames[i];
                }
                return frames[frames.Length - 1];
            }
        }

        public string sourceSha256;
        public Clip[] clips;
        public Clip Find(PlayerEffectKind kind)
        {
            if (clips != null) foreach (var clip in clips) if (clip.kind == kind) return clip;
            return null;
        }
    }
}
