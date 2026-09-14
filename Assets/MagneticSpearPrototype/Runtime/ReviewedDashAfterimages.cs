using UnityEngine;

namespace MagneticSpearPrototype
{
    // Captures existing sprite geometry only. Fade, tint and pixel breakup are
    // rendered by the shader; no generated textures or gameplay objects are used.
    internal sealed class ReviewedDashAfterimages
    {
        private const int Capacity = 24;
        private static readonly int AgeId = Shader.PropertyToID("_Age");
        private static readonly int ColorId = Shader.PropertyToID("_GhostColor");
        private static readonly int DirectionId = Shader.PropertyToID("_TrailDirection");
        private readonly SpriteRenderer[] ghosts = new SpriteRenderer[Capacity];
        private readonly MaterialPropertyBlock[] properties = new MaterialPropertyBlock[Capacity];
        private readonly float[] ages = new float[Capacity];
        private readonly float[] lifetimes = new float[Capacity];
        private readonly GameObject root;
        private readonly Material material;
        private int cursor;
        private bool emitting;
        private Vector3 previousPosition;
        private float distanceSinceGhost;
        private float timeSinceGhost;

        public ReviewedDashAfterimages(Shader shader)
        {
            material = new Material(shader) { name = "Dash attack-red afterimages", hideFlags = HideFlags.HideAndDontSave };
            // Remains in world space so previous poses do not follow the player.
            root = new GameObject("Dash Afterimages") { hideFlags = HideFlags.DontSave };
            for (int i = 0; i < Capacity; i++)
            {
                var host = new GameObject("Dash ghost " + i) { hideFlags = HideFlags.DontSave };
                host.transform.SetParent(root.transform, false);
                ghosts[i] = host.AddComponent<SpriteRenderer>();
                ghosts[i].sharedMaterial = material;
                ghosts[i].enabled = false;
                properties[i] = new MaterialPropertyBlock();
            }
        }

        public void Tick(SpriteRenderer source, Vector3 playerPosition, bool leaveAfterimages,
            float delta, float lifetime, float spacing, Color color, float poseInterval = 0f)
        {
            // Scaled delta keeps pause and hit-stop aligned with the character.
            if (delta <= 0f) return;
            for (int i = 0; i < Capacity; i++)
            {
                if (!ghosts[i].enabled) continue;
                ages[i] += delta;
                if (ages[i] >= lifetimes[i]) { ghosts[i].enabled = false; continue; }
                properties[i].SetFloat(AgeId, ages[i] / lifetimes[i]);
                ghosts[i].SetPropertyBlock(properties[i]);
            }

            if (!leaveAfterimages || !source || !source.enabled || !source.sprite)
            {
                emitting = false;
                distanceSinceGhost = 0f;
                timeSinceGhost = 0f;
                return;
            }
            lifetime = Mathf.Clamp(lifetime, .05f, .6f);
            spacing = Mathf.Clamp(spacing, .15f, 1.2f);
            if (!emitting)
            {
                emitting = true;
                previousPosition = playerPosition;
                distanceSinceGhost = 0f;
                timeSinceGhost = 0f;
                if (poseInterval > 0f)
                    Capture(source, source.transform.position, source.flipX ? Vector3.left : Vector3.right, lifetime, color);
                return;
            }

            Vector3 segment = playerPosition - previousPosition;
            float distance = segment.magnitude;
            // A respawn/teleport must never draw a line across the entire level.
            if (distance > 6f)
            {
                Clear();
                return;
            }
            // Air strikes can rotate in place, so capture poses on game time.
            if (poseInterval > 0f)
            {
                timeSinceGhost += delta;
                if (timeSinceGhost >= poseInterval)
                {
                    Capture(source, source.transform.position, distance > .0001f ? segment / distance :
                        source.flipX ? Vector3.left : Vector3.right, lifetime, color);
                    timeSinceGhost %= poseInterval;
                }
                previousPosition = playerPosition;
                distanceSinceGhost = 0f;
                return;
            }
            timeSinceGhost = 0f;
            if (distance > .0001f)
            {
                Vector3 direction = segment / distance;
                Vector3 spriteOffset = source.transform.position - playerPosition;
                float next = spacing - distanceSinceGhost;
                int count = 0;
                while (next <= distance && count < Capacity)
                {
                    // Interpolate along the traveled segment, so lower frame rates
                    // do not leave wider gaps. Capture the currently visible mesh,
                    // including the spearless dash mask and the left/right flip.
                    Capture(source, previousPosition + direction * next + spriteOffset,
                        direction, lifetime, color);
                    next += spacing;
                    count++;
                }
                distanceSinceGhost = (distanceSinceGhost + distance) % spacing;
            }
            previousPosition = playerPosition;
        }

        private void Capture(SpriteRenderer source, Vector3 position, Vector3 direction,
            float lifetime, Color color)
        {
            int index = cursor;
            cursor = (cursor + 1) % Capacity;
            var ghost = ghosts[index];
            ghost.sprite = source.sprite;
            ghost.flipX = source.flipX;
            ghost.flipY = source.flipY;
            ghost.color = Color.white;
            ghost.sortingLayerID = source.sortingLayerID;
            ghost.sortingOrder = source.sortingOrder - 1;
            ghost.maskInteraction = source.maskInteraction;
            ghost.gameObject.layer = source.gameObject.layer;
            ghost.transform.SetPositionAndRotation(position, source.transform.rotation);
            ghost.transform.localScale = source.transform.lossyScale;
            ages[index] = 0f;
            lifetimes[index] = lifetime;
            properties[index].SetFloat(AgeId, 0f);
            properties[index].SetColor(ColorId, color);
            properties[index].SetVector(DirectionId, new Vector4(direction.x, direction.y, 0f, 0f));
            ghost.SetPropertyBlock(properties[index]);
            ghost.enabled = true;
        }

        public void Clear()
        {
            emitting = false;
            distanceSinceGhost = 0f;
            timeSinceGhost = 0f;
            for (int i = 0; i < Capacity; i++)
                if (ghosts[i]) ghosts[i].enabled = false;
        }

        public void Dispose()
        {
            Clear();
            if (root) Object.Destroy(root);
            if (material) Object.Destroy(material);
        }
    }
}
