using UnityEngine;

namespace MagneticSpearPrototype
{
    /// <summary>
    /// Describes the runtime recipe represented by a level-authoring transform.
    /// The transform's world position, Z rotation and XY scale are the source of
    /// truth, so designers can edit the route directly with Unity's normal tools.
    /// </summary>
    public enum PrototypeLevelPieceKind
    {
        Ground,
        MagneticAnchor,
        Hazard,
        SupportBeam,
        DecorationCable,
        MovingPlatform,
        LockedDoor,
        DoorSwitch
    }

    public enum PrototypeSpawnKind
    {
        Player,
        Enemy,
        Boss,
        RecordCore,
        Checkpoint,
        Tutorial,
        CameraStart
    }

    public enum PrototypeBackgroundTheme
    {
        None,
        UndergroundMarket,
        IndustrialPort,
        BusanHarbor,
        SeoulRain
    }

    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class PrototypeLevelPieceAuthoring : MonoBehaviour
    {
        [SerializeField] private string objectId = string.Empty;
        [SerializeField] private PrototypeLevelPieceKind kind;
        [SerializeField] private Color color = new(0.16f, 0.22f, 0.27f, 1f);
        [SerializeField] private bool passThroughPlayer;
        [SerializeField] private float moveSpeed = 2.2f;

        [Tooltip("Moving-platform destination or the transform this authored piece points toward.")]
        [SerializeField] private Transform target;

        [Tooltip("Optional authored counterpart, such as the locked door controlled by a switch.")]
        [SerializeField] private PrototypeLevelPieceAuthoring linkedPiece;

        public string ObjectId => objectId ?? string.Empty;
        public PrototypeLevelPieceKind Kind => kind;
        public Vector2 WorldPosition => transform.position;
        public Vector2 WorldSize => AbsoluteXY(transform.lossyScale);
        public Quaternion WorldRotation => transform.rotation;
        public Color Color => color;
        public bool PassThroughPlayer => passThroughPlayer;
        public float MoveSpeed => moveSpeed;
        public Transform Target => target;
        public PrototypeLevelPieceAuthoring LinkedPiece => linkedPiece;

        public void Configure(
            PrototypeLevelPieceKind pieceKind,
            Vector2 worldPosition,
            Vector2 worldSize,
            Color displayColor,
            bool isPassThroughPlayer = false,
            Transform destination = null,
            PrototypeLevelPieceAuthoring linkedAuthoringPiece = null,
            float worldRotation = 0f,
            string authoredObjectId = "",
            float authoredMoveSpeed = 2.2f)
        {
            if (!string.IsNullOrWhiteSpace(authoredObjectId) || string.IsNullOrWhiteSpace(objectId))
            {
                objectId = authoredObjectId?.Trim() ?? string.Empty;
            }
            kind = pieceKind;
            color = displayColor;
            passThroughPlayer = isPassThroughPlayer;
            moveSpeed = SanitizeMoveSpeed(authoredMoveSpeed);
            target = destination;
            linkedPiece = linkedAuthoringPiece;
            transform.position = new Vector3(worldPosition.x, worldPosition.y, transform.position.z);
            transform.rotation = Quaternion.Euler(0f, 0f, worldRotation);
            transform.localScale = WorldSizeToLocalScale(worldSize);
        }

        public void SetObjectId(string authoredObjectId)
        {
            objectId = authoredObjectId?.Trim() ?? string.Empty;
        }

        public void SetMoveSpeed(float authoredMoveSpeed)
        {
            moveSpeed = SanitizeMoveSpeed(authoredMoveSpeed);
        }

        public void SetTarget(Transform destination)
        {
            target = destination;
        }

        public void SetLinkedPiece(PrototypeLevelPieceAuthoring piece)
        {
            linkedPiece = piece;
        }

        private void OnValidate()
        {
            objectId = objectId?.Trim() ?? string.Empty;
            moveSpeed = SanitizeMoveSpeed(moveSpeed);
            var scale = transform.localScale;
            scale.x = Mathf.Max(0.01f, Mathf.Abs(scale.x));
            scale.y = Mathf.Max(0.01f, Mathf.Abs(scale.y));
            scale.z = 1f;
            transform.localScale = scale;
        }

        private void OnDrawGizmos()
        {
            DrawPieceGizmo(false);
        }

        private void OnDrawGizmosSelected()
        {
            DrawPieceGizmo(true);
        }

        private void DrawPieceGizmo(bool selected)
        {
            var displayColor = EffectiveColor();
            var fill = displayColor;
            fill.a = 0.24f;
            var outline = displayColor;
            outline.a = selected ? 1f : 0.28f;

            var previousMatrix = Gizmos.matrix;
            Gizmos.matrix = Matrix4x4.TRS(
                new Vector3(WorldPosition.x, WorldPosition.y, transform.position.z),
                WorldRotation,
                Vector3.one);
            var size = new Vector3(WorldSize.x, WorldSize.y, 0.08f);
            // The SpriteRenderer preview already shows the authored surface.
            // Only draw a filled gizmo for the selected piece so the complete
            // route does not veil the background and player in Scene View.
            if (selected)
            {
                Gizmos.color = fill;
                Gizmos.DrawCube(Vector3.zero, size);
            }

            Gizmos.color = outline;
            Gizmos.DrawWireCube(Vector3.zero, size);
            Gizmos.matrix = previousMatrix;

            if (target != null)
            {
                Gizmos.color = outline;
                Gizmos.DrawLine(transform.position, target.position);
                Gizmos.DrawWireSphere(target.position, selected ? 0.22f : 0.14f);
            }

            if (linkedPiece != null && linkedPiece != this)
            {
                var linkColor = new Color(1f, 0.73f, 0.2f, selected ? 1f : 0.68f);
                Gizmos.color = linkColor;
                Gizmos.DrawLine(transform.position, linkedPiece.transform.position);
            }
        }

        private Color EffectiveColor()
        {
            if (color.a > 0.001f || color.maxColorComponent > 0.001f)
            {
                return color;
            }

            return kind switch
            {
                PrototypeLevelPieceKind.MagneticAnchor => new Color(0.1f, 0.84f, 0.95f, 1f),
                PrototypeLevelPieceKind.Hazard => new Color(1f, 0.22f, 0.16f, 1f),
                PrototypeLevelPieceKind.MovingPlatform => new Color(0.28f, 0.78f, 1f, 1f),
                PrototypeLevelPieceKind.LockedDoor => new Color(0.94f, 0.44f, 0.18f, 1f),
                PrototypeLevelPieceKind.DoorSwitch => new Color(1f, 0.78f, 0.22f, 1f),
                PrototypeLevelPieceKind.DecorationCable => new Color(0.42f, 0.49f, 0.55f, 1f),
                PrototypeLevelPieceKind.SupportBeam => new Color(0.26f, 0.31f, 0.34f, 1f),
                _ => new Color(0.16f, 0.22f, 0.27f, 1f)
            };
        }

        private Vector3 WorldSizeToLocalScale(Vector2 requestedWorldSize)
        {
            var parentScale = transform.parent != null ? transform.parent.lossyScale : Vector3.one;
            return new Vector3(
                Mathf.Max(0.01f, Mathf.Abs(requestedWorldSize.x)) / SafeAbs(parentScale.x),
                Mathf.Max(0.01f, Mathf.Abs(requestedWorldSize.y)) / SafeAbs(parentScale.y),
                1f);
        }

        private static Vector2 AbsoluteXY(Vector3 value)
        {
            return new Vector2(Mathf.Max(0.01f, Mathf.Abs(value.x)), Mathf.Max(0.01f, Mathf.Abs(value.y)));
        }

        private static float SafeAbs(float value)
        {
            return Mathf.Max(0.0001f, Mathf.Abs(value));
        }

        private static float SanitizeMoveSpeed(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return 2.2f;
            }

            return Mathf.Max(0.01f, Mathf.Abs(value));
        }
    }
}
