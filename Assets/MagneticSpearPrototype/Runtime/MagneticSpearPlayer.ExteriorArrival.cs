using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed partial class MagneticSpearPlayer
    {
        private bool exteriorArrivalActive;
        private bool arrivalBodyWasSimulated;
        private bool arrivalSpearWasActive;
        private string arrivalClip;
        private float arrivalClipAge;
        private bool arrivalVisible;
        private bool arrivalBehindCabin;
        private int arrivalOriginalSortingOrder;
        public bool ExteriorArrivalActive => exteriorArrivalActive;
        public bool ExteriorArrivalVisible => exteriorArrivalActive && arrivalVisible;

        public void BeginExteriorArrival(Vector2 position)
        {
            if (exteriorArrivalActive) return;
            arrivalBodyWasSimulated = body.simulated;
            arrivalSpearWasActive = spear && spear.gameObject.activeSelf;
            RecoverAt(position);
            arrivalOriginalSortingOrder = reviewedRenderer ? reviewedRenderer.sortingOrder : 24;
            exteriorArrivalActive = true;
            SetInputEnabled(false);
            body.simulated = false;
            body.linearVelocity = Vector2.zero;
            if (spear) spear.gameObject.SetActive(false);
            SetExteriorArrivalPose(position, "jump_start", 0f, false);
        }

        public void SetExteriorArrivalPose(Vector2 position, string clip, float age,
            bool visible = true, bool behindCabin = false)
        {
            if (!exteriorArrivalActive) return;
            transform.position = position;
            body.position = position;
            facingDirection = 1f;
            arrivalClip = clip;
            arrivalClipAge = age;
            arrivalVisible = visible;
            arrivalBehindCabin = behindCabin;
            UpdateExteriorArrivalSprite();
        }

        private void UpdateExteriorArrivalSprite()
        {
            if (!reviewedRenderer || !reviewedLibrary) return;
            var clip = FindReviewedUnarmedClip(arrivalClip) ?? reviewedLibrary.FindClip(arrivalClip);
            var sprite = SampleReviewedClip(clip, arrivalClipAge);
            if (sprite) reviewedRenderer.sprite = sprite;
            reviewedClipId = arrivalClip;
            reviewedRenderer.enabled = arrivalVisible;
            // The opaque cabin covers the player until the jump clears its door.
            reviewedRenderer.sortingOrder = arrivalBehindCabin ? 19 : arrivalOriginalSortingOrder;
            reviewedRenderer.flipX = false;
            reviewedRenderer.color = Color.white;
            reviewedRenderer.transform.localPosition = Vector3.zero;
            reviewedRenderer.transform.localRotation = Quaternion.identity;
            reviewedRenderer.transform.localScale = Vector3.one;
            if (movementTrail) { movementTrail.emitting = false; movementTrail.Clear(); }
        }

        public void EndExteriorArrival(Vector2 position)
        {
            if (!exteriorArrivalActive) return;
            body.simulated = arrivalBodyWasSimulated;
            if (spear) spear.gameObject.SetActive(arrivalSpearWasActive);
            RecoverAt(position);
            exteriorArrivalActive = false;
            arrivalVisible = false;
            arrivalBehindCabin = false;
            if (reviewedRenderer)
            {
                reviewedRenderer.sortingOrder = arrivalOriginalSortingOrder;
                reviewedRenderer.enabled = true;
            }
            SetInputEnabled(false); // Manager releases input after the transition frame.
            ResetReviewedSprites();
            UpdateReviewedSprites(0f);
        }
    }
}
