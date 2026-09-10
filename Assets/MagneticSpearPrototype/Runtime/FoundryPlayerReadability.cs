using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    /// <summary>Presentation only; the same six lower-limb parts in Play and the authored idle preview.</summary>
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class FoundryPlayerReadability : MonoBehaviour
    {
        [InspectorName("다리·발 윤곽 보강"), Range(0, 1)] public float strength = 1f;
        [Tooltip("기존 다리와 신발 안쪽에만 명도 차이를 줍니다. 지형·충돌·이동·배경 색감은 바꾸지 않습니다.")]
        [InspectorName("하체 윤곽 재질")]
        public Material readabilityMaterial;
        private readonly List<Part> parts = new();
        private MaterialPropertyBlock block;
        private float lastStrength = -1;

        private sealed class Part
        {
            public Renderer renderer;
            public Material material;
            public MaterialPropertyBlock original;
            public Vector4 bounds;
            public bool rear, boot;
        }

        public int ManagedPartCount => parts.Count;

        public static bool IsLowerLimb(string partName) => partName is
            "Rear Thigh" or "Rear Shin" or "Front Thigh" or "Front Shin" or
            "Rear Utility Boot" or "Front Utility Boot" or "Rear Boot" or "Front Boot";

        private void OnEnable() => Refresh();
        private void OnValidate() => lastStrength = -1;
        private void Update() { if (lastStrength != strength) Refresh(); }
        private void OnDisable() => Restore();

        public void Refresh()
        {
            var material = readabilityMaterial ? readabilityMaterial : Resources.Load<Material>("FoundryPlayerReadability");
            if (!material || !material.shader || !material.shader.isSupported) { Restore(); return; }
            block ??= new MaterialPropertyBlock();
            if (parts.Count == 0)
            {
                foreach (Transform child in transform)
                {
                    if (!IsLowerLimb(child.name) || !child.TryGetComponent<Renderer>(out var renderer)) continue;
                    Bounds bounds;
                    if (renderer is SpriteRenderer sprite && sprite.sprite) bounds = sprite.sprite.bounds;
                    else if (child.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh) bounds = filter.sharedMesh.bounds;
                    else continue;
                    var original = new MaterialPropertyBlock(); renderer.GetPropertyBlock(original);
                    parts.Add(new Part { renderer = renderer, material = renderer.sharedMaterial, original = original,
                        bounds = new Vector4(bounds.center.x, bounds.center.y, bounds.size.x, bounds.size.y),
                        rear = child.name.StartsWith("Rear"), boot = child.name.EndsWith("Boot") });
                }
            }
            foreach (var part in parts)
            {
                if (!part.renderer) continue;
                part.renderer.sharedMaterial = material;
                part.renderer.GetPropertyBlock(block);
                block.SetFloat("_Strength", Mathf.Clamp01(strength));
                block.SetFloat("_Rear", part.rear ? 1 : 0);
                block.SetFloat("_Boot", part.boot ? 1 : 0);
                block.SetVector("_Bounds", part.bounds);
                part.renderer.SetPropertyBlock(block);
            }
            lastStrength = strength;
        }

        private void Restore()
        {
            foreach (var part in parts)
            {
                if (!part.renderer) continue;
                part.renderer.sharedMaterial = part.material;
                part.renderer.SetPropertyBlock(part.original);
            }
            parts.Clear(); lastStrength = -1;
        }
    }
}
