using UnityEngine;
using UnityEngine.Rendering;

namespace MagneticSpearPrototype
{
    // One reusable quad. The shader draws and erodes the arc without a texture.
    internal sealed class ReviewedAirAttackEffect
    {
        private readonly GameObject host;
        private readonly Mesh mesh;
        private readonly Material material;
        private readonly MeshRenderer renderer;
        private readonly MaterialPropertyBlock properties = new();
        private static readonly int ProgressId = Shader.PropertyToID("_Progress");
        private float age, duration;
        public bool Active => renderer && renderer.enabled;

        public ReviewedAirAttackEffect(Transform owner, Shader shader)
        {
            host = new GameObject("Air attack shader arc");
            host.layer = owner.gameObject.layer;
            host.transform.SetParent(owner, false);
            mesh = new Mesh { name = "Air attack quad", hideFlags = HideFlags.DontSave };
            mesh.vertices = new[] { new Vector3(-.5f,-.5f), new Vector3(.5f,-.5f), new Vector3(.5f,.5f), new Vector3(-.5f,.5f) };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            mesh.triangles = new[] { 0,1,2,0,2,3 };
            mesh.RecalculateBounds();
            host.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = host.AddComponent<MeshRenderer>();
            material = new Material(shader) { name = "Air attack arc (Runtime)", hideFlags = HideFlags.DontSave };
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
        }

        public void Play(Vector2 center, Vector2 direction, SpriteRenderer character, bool heavy)
        {
            age = 0f; duration = .24f;
            float diameter = (heavy ? 2.9f : 2.6f) * ReviewedPlayerEffects.VisualScale;
            host.transform.localScale = new Vector3(diameter, diameter * .78f, 1f);
            host.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
            host.transform.position = center;
            if (character)
            {
                renderer.sortingLayerID = character.sortingLayerID;
                renderer.sortingOrder = character.sortingOrder + 2;
            }
            properties.SetFloat(ProgressId, 0f);
            renderer.SetPropertyBlock(properties);
            renderer.enabled = true;
        }

        public void Tick(float delta, Vector2 center)
        {
            if (!Active) return;
            age += Mathf.Max(0f, delta);
            if (age >= duration) { Clear(); return; }
            host.transform.position = center;
            properties.SetFloat(ProgressId, age / duration);
            renderer.SetPropertyBlock(properties);
        }
        public void Clear() { if (renderer) renderer.enabled = false; }
        public void Dispose()
        {
            Clear();
            Object.Destroy(host); Object.Destroy(mesh); Object.Destroy(material);
        }
    }
}
