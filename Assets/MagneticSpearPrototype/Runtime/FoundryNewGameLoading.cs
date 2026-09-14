using UnityEngine;

namespace MagneticSpearPrototype
{
    /// <summary>Three-second New Game transition using the approved red/cyan spinner.</summary>
    [DisallowMultipleComponent]
    public sealed class FoundryNewGameLoading : MonoBehaviour
    {
        public const float DisplayDuration = 3f;
        private MagneticGameManager manager;
        private Texture2D frames;
        private double startedAt;
        private bool played;
        public bool IsActive { get; private set; }
        public bool AssetsReady => frames && frames.width == 1152 && frames.height == 96;
        public float Elapsed { get; private set; }
        public int FrameIndex => Mathf.FloorToInt(Elapsed / .09f) % 12;

        public void Initialize(MagneticGameManager owner)
        {
            manager = owner;
            frames = Resources.Load<Texture2D>("FoundryIntro/LoadingSpinner");
            manager.SetNewGameLoading(this);
        }

        public bool TryBegin()
        {
            if (!isActiveAndEnabled || played) return false;
            if (!AssetsReady)
            {
                Debug.LogError("New Game loading spinner missing; continuing to intro.", this);
                return false;
            }
            played = IsActive = true;
            Elapsed = 0;
            startedAt = Time.realtimeSinceStartupAsDouble;
            manager.Player.SetInputEnabled(false);
            Time.timeScale = 0;
            return true;
        }

        private void Update()
        {
            if (!IsActive) return;
            Elapsed = (float)(Time.realtimeSinceStartupAsDouble - startedAt);
            if (Elapsed < DisplayDuration) return;
            IsActive = false;
            manager.FinishNewGameLoading();
        }

        public void Cancel()
        {
            if (!IsActive) return;
            IsActive = false;
            Time.timeScale = 1;
        }

        private void OnDisable()
        {
            bool interrupted = IsActive;
            Cancel();
            if (interrupted && manager && manager.gameObject.activeInHierarchy)
                manager.FinishNewGameLoading();
        }

        private void OnGUI()
        {
            if (!IsActive) return;
            Matrix4x4 matrix = GUI.matrix;
            Color color = GUI.color;
            int depth = GUI.depth;
            try
            {
                GUI.depth = -2200;
                GUI.matrix = Matrix4x4.identity;
                GUI.color = Color.black;
                // Opaque #000000, including any letterbox area.
                GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),Texture2D.whiteTexture);
                GUI.color = Color.white;
                Rect viewport = PrototypeCamera2D.GetPresentationRect();
                GUI.matrix = Matrix4x4.TRS(new Vector3(viewport.x,viewport.y,0),Quaternion.identity,
                    new Vector3(viewport.width/1280f,viewport.height/720f,1));
                GUI.DrawTextureWithTexCoords(new Rect(1144,584,96,96),frames,
                    new Rect(FrameIndex/12f,0,1f/12f,1),true);
            }
            finally { GUI.matrix = matrix; GUI.color = color; GUI.depth = depth; }
        }
    }
}
