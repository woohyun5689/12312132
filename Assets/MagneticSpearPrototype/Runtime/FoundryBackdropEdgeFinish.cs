using System;
using UnityEngine;

namespace MagneticSpearPrototype
{
    /// <summary>Scene-authored end posts reuse existing art and inherit the city's scale/tone.</summary>
    [ExecuteAlways, DisallowMultipleComponent, DefaultExecutionOrder(11000)]
    public sealed class FoundryBackdropEdgeFinish : MonoBehaviour
    {
        [Serializable]
        public sealed class Joint
        {
            public SpriteRenderer source;
            public Transform assembly;
            public SpriteRenderer column, flange;
            public bool sourceRight;
            public int highestCrossingPixel;
            public Vector3 unflippedLocalPosition;
        }
        [SerializeField] private Joint[] joints = Array.Empty<Joint>();
        public Joint[] Joints => joints;
        private MaterialPropertyBlock properties;
        private float nextRefresh;
        public void Configure(Joint[] value) { joints = value; Refresh(); }
        private void OnEnable() => Refresh();
        private void LateUpdate()
        {
            if (Time.realtimeSinceStartup < nextRefresh) return;
            Refresh();
        }
        public void Refresh()
        {
            nextRefresh = Time.realtimeSinceStartup + .20f;
            properties ??= new MaterialPropertyBlock();
            foreach (var joint in joints)
            {
                if (!joint.source || !joint.assembly) continue;
                var position = joint.unflippedLocalPosition;
                if (joint.source.flipX) position.x = -position.x;
                if (joint.assembly.localPosition != position) joint.assembly.localPosition = position;
                joint.source.GetPropertyBlock(properties);
                Inherit(joint.column, joint.source, properties);
                Inherit(joint.flange, joint.source, properties);
            }
        }
        private static void Inherit(SpriteRenderer part, SpriteRenderer source, MaterialPropertyBlock block)
        {
            if (!part) return;
            if (part.sharedMaterial != source.sharedMaterial) part.sharedMaterial = source.sharedMaterial;
            if (part.color != source.color) part.color = source.color;
            if (part.sortingLayerID != source.sortingLayerID) part.sortingLayerID = source.sortingLayerID;
            if (part.sortingOrder != source.sortingOrder + 1) part.sortingOrder = source.sortingOrder + 1;
            if (part.enabled != source.enabled) part.enabled = source.enabled;
            if (part.flipX != source.flipX) part.flipX = source.flipX;
            part.SetPropertyBlock(block);
        }
    }
}
