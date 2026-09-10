using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed class PrototypeHazard : MonoBehaviour
    {
        private void OnTriggerEnter2D(Collider2D other)
        {
            if (other.GetComponentInParent<MagneticSpearPlayer>() != null)
            {
                MagneticGameManager.Instance?.QueueRespawn();
            }
        }
    }
}
