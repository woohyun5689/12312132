using UnityEngine;

namespace MagneticSpearPrototype
{
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class PrototypeSpawnAuthoring : MonoBehaviour
    {
        [SerializeField] private string spawnId = string.Empty;
        [SerializeField] private PrototypeSpawnKind kind;
        [SerializeField] private Vector2 areaSize = Vector2.one;
        [SerializeField] private EnemyArchetype enemyType = EnemyArchetype.IronShardSwarm;
        [TextArea(2, 6)]
        [SerializeField] private string text = string.Empty;

        public string SpawnId => spawnId ?? string.Empty;
        public PrototypeSpawnKind Kind => kind;
        public Vector2 Position => transform.position;
        public Vector2 AreaSize => new(Mathf.Max(0.01f, Mathf.Abs(areaSize.x)), Mathf.Max(0.01f, Mathf.Abs(areaSize.y)));
        public EnemyArchetype EnemyType => enemyType;
        public string Text => text ?? string.Empty;

        public void Configure(
            PrototypeSpawnKind spawnKind,
            Vector2 worldPosition,
            Vector2 authoredAreaSize,
            EnemyArchetype authoredEnemyType = EnemyArchetype.IronShardSwarm,
            string authoredText = "",
            string authoredSpawnId = "")
        {
            if (!string.IsNullOrWhiteSpace(authoredSpawnId) || string.IsNullOrWhiteSpace(spawnId))
            {
                spawnId = authoredSpawnId?.Trim() ?? string.Empty;
            }
            kind = spawnKind;
            areaSize = new Vector2(
                Mathf.Max(0.01f, Mathf.Abs(authoredAreaSize.x)),
                Mathf.Max(0.01f, Mathf.Abs(authoredAreaSize.y)));
            enemyType = authoredEnemyType;
            text = authoredText ?? string.Empty;
            transform.position = new Vector3(worldPosition.x, worldPosition.y, transform.position.z);
        }

        public void SetSpawnId(string authoredSpawnId)
        {
            spawnId = authoredSpawnId?.Trim() ?? string.Empty;
        }

        private void OnValidate()
        {
            spawnId = spawnId?.Trim() ?? string.Empty;
            areaSize.x = Mathf.Max(0.01f, Mathf.Abs(areaSize.x));
            areaSize.y = Mathf.Max(0.01f, Mathf.Abs(areaSize.y));
            text ??= string.Empty;
        }

        private void OnDrawGizmos()
        {
            DrawSpawnGizmo(false);
        }

        private void OnDrawGizmosSelected()
        {
            DrawSpawnGizmo(true);
        }

        private void DrawSpawnGizmo(bool selected)
        {
            var markerColor = SpawnColor(kind);
            var fill = markerColor;
            fill.a = 0.24f;
            var outline = markerColor;
            outline.a = selected ? 1f : 0.34f;
            var size = AreaSize;
            var cubeSize = new Vector3(size.x, size.y, 0.08f);

            // Filled spawn volumes used to cover the small editor character and
            // much of the background even when nothing was selected. Keep the
            // fill for focused editing only; unselected markers remain as a faint
            // wire outline.
            // The Player already has a full editor silhouette. Never place a
            // translucent spawn volume over the character itself.
            if (selected && kind != PrototypeSpawnKind.Player)
            {
                Gizmos.color = fill;
                Gizmos.DrawCube(transform.position, cubeSize);
            }

            Gizmos.color = outline;
            Gizmos.DrawWireCube(transform.position, cubeSize);
            Gizmos.DrawSphere(transform.position, selected ? 0.16f : 0.1f);

            var arrowHeight = Mathf.Max(0.45f, size.y * 0.5f);
            var top = transform.position + Vector3.up * arrowHeight;
            Gizmos.DrawLine(transform.position, top);
            Gizmos.DrawLine(top, top + new Vector3(-0.14f, -0.2f, 0f));
            Gizmos.DrawLine(top, top + new Vector3(0.14f, -0.2f, 0f));
        }

        private static Color SpawnColor(PrototypeSpawnKind spawnKind)
        {
            return spawnKind switch
            {
                PrototypeSpawnKind.Player => new Color(0.25f, 1f, 0.55f, 1f),
                PrototypeSpawnKind.Enemy => new Color(1f, 0.28f, 0.25f, 1f),
                PrototypeSpawnKind.Boss => new Color(0.95f, 0.15f, 0.7f, 1f),
                PrototypeSpawnKind.RecordCore => new Color(0.35f, 1f, 0.7f, 1f),
                PrototypeSpawnKind.Checkpoint => new Color(1f, 0.78f, 0.25f, 1f),
                PrototypeSpawnKind.Tutorial => new Color(0.43f, 0.78f, 1f, 1f),
                PrototypeSpawnKind.CameraStart => new Color(0.8f, 0.8f, 1f, 1f),
                _ => Color.white
            };
        }
    }
}
