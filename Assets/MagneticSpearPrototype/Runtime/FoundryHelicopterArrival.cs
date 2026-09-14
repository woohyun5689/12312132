using UnityEngine;

namespace MagneticSpearPrototype
{
    /// <summary>Exterior insertion only. Uses the real player and original sprite clips.</summary>
    [DisallowMultipleComponent]
    public sealed class FoundryHelicopterArrival : MonoBehaviour
    {
        public const float ReadyDuration = .65f;
        public const float FlightDuration = 1.2f;
        public const float LandingDuration = .22f;
        private MagneticGameManager manager;
        private MagneticSpearPlayer player;
        private PrototypeCamera2D cameraController;
        private Transform aircraft;
        private Transform rotor;
        private Vector2 landing, exit, frame, aircraftPosition;
        private float elapsed, rotorClock;
        private bool played;

        public bool IsActive { get; private set; }
        public bool HasPlayed => played;
        public float Elapsed => elapsed;
        public Vector2 LandingPosition => landing;
        public Vector2 ExitPosition => exit;
        public string Phase => !played ? "waiting" : !IsActive ? "complete" :
            elapsed < ReadyDuration ? "ready" : elapsed < ReadyDuration + FlightDuration ? "jump" : "landing";

        public void Initialize(FoundryStageController stage, MagneticSpearPlayer target,
            MagneticGameManager owner, PrototypeCamera2D camera)
        {
            player = target;
            manager = owner;
            cameraController = camera;
            landing = stage.playerStart.position;
            frame = stage.stageCamera.transform.position;
            // Measured storyboard: helicopter is in the open space LEFT of the
            // actual start ledge. The background steelwork is not a landing surface.
            aircraftPosition = landing + new Vector2(-5.65f, 5f);
            // Begin inside the cabin, rather than standing outside on its edge.
            exit = landing + new Vector2(-4f, 3.3f);
            var bodySprite = Resources.Load<Sprite>("HelicopterArrival/Body");
            var rotorSprite = Resources.Load<Sprite>("HelicopterArrival/Rotor");
            if (!bodySprite || !rotorSprite)
            {
                Debug.LogError("Helicopter arrival sprites are missing; starting normal gameplay.", this);
                enabled = false;
                return;
            }
            aircraft = new GameObject("Helicopter - Exterior Arrival").transform;
            aircraft.SetParent(transform, false);
            aircraft.position = aircraftPosition;
            AddSprite(aircraft, "Cabin", bodySprite, 20);
            rotor = AddSprite(aircraft, "Main Rotor", rotorSprite, 21).transform;
            manager.SetOpeningArrival(this);
        }

        private static SpriteRenderer AddSprite(Transform parent, string label, Sprite sprite, int order)
        {
            var child = new GameObject(label);
            child.transform.SetParent(parent, false);
            var renderer = child.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.sortingOrder = order;
            return renderer;
        }

        public bool TryBegin()
        {
            if (!enabled || played || !aircraft || !player || !cameraController) return false;
            played = true;
            IsActive = true;
            elapsed = 0f;
            player.BeginExteriorArrival(exit);
            cameraController.HoldArrivalFrame(frame);
            return true;
        }

        private void Update()
        {
            if (!aircraft || !manager || manager.TitleScreenActive || manager.OpeningOverlayActive || manager.IsPaused) return;
            rotorClock += Time.deltaTime;
            // A front-facing spinning blade changes apparent span, not camera-facing angle.
            rotor.localScale = new Vector3(.7f + .3f * Mathf.Abs(Mathf.Cos(rotorClock * 39f)), 1f, 1f);
            float bob = Mathf.Sin(rotorClock * 2.5f) * .045f;
            aircraft.position = aircraftPosition + Vector2.up * bob;
            if (!IsActive) return;
            elapsed += Time.deltaTime;
            if (elapsed < ReadyDuration)
                player.SetExteriorArrivalPose(exit + Vector2.up * bob, "jump_start", 0f, false);
            else if (elapsed < ReadyDuration + FlightDuration)
            {
                float t = (elapsed - ReadyDuration) / FlightDuration;
                var point = SampleFlight(exit, landing, t);
                // Original takeoff/rise/fall drawings at their original world scale.
                string clip = t < .08f ? "jump_start" : t < .2f ? "jump_rise" : "jump_fall";
                player.SetExteriorArrivalPose(point, clip, elapsed - ReadyDuration, true, t < .4f);
            }
            else if (elapsed < ReadyDuration + FlightDuration + LandingDuration)
                player.SetExteriorArrivalPose(landing, "jump_land", elapsed - ReadyDuration - FlightDuration);
            else Finish();
        }

        public static Vector2 SampleFlight(Vector2 from, Vector2 to, float t)
        {
            t = Mathf.Clamp01(t);
            // A short initial hop followed by a downward arc, with exact authored endpoints.
            return Vector2.Lerp(from, to, t) + Vector2.up * (4f * .95f * t * (1f - t));
        }

        private void Finish()
        {
            if (!IsActive) return;
            IsActive = false;
            player.EndExteriorArrival(landing);
            cameraController.ReleaseArrivalFrame();
            manager.FinishOpeningArrival();
        }

        public void Cancel()
        {
            if (!IsActive) return;
            IsActive = false;
            if (player) player.EndExteriorArrival(landing);
            if (cameraController) cameraController.ReleaseArrivalFrame();
        }

        private void OnDisable()
        {
            bool interrupted = IsActive;
            Cancel();
            if (interrupted && manager && manager.gameObject.activeInHierarchy) manager.FinishOpeningArrival();
        }
    }
}
