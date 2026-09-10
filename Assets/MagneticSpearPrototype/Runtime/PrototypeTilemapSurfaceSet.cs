using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

namespace MagneticSpearPrototype
{
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class PrototypeTilemapSurfaceSet : MonoBehaviour
    {
        public const string RoadCollisionNormalName = "Collision_Road_Normal";
        public const string RoadCollisionMagneticName = "Collision_Road_Magnetic";
        public const string WallCollisionNormalName = "Collision_Wall_Normal";
        public const string WallCollisionMagneticName = "Collision_Wall_Magnetic";
        public const string MagneticTriggerTilemapName = "Trigger_Magnetic";
        public const string HazardTriggerTilemapName = "Trigger_Hazard";

        private static readonly string[] GameplayTilemapNames =
        {
            RoadCollisionNormalName,
            RoadCollisionMagneticName,
            WallCollisionNormalName,
            WallCollisionMagneticName,
            MagneticTriggerTilemapName,
            HazardTriggerTilemapName
        };

        [SerializeField] private string stageId = PrototypeGameDatabase.DefaultStageId;
        [SerializeField] private string defaultSurfaceId = "ROAD_NORMAL";
        [SerializeField] private float cellSize = 0.5f;
        [SerializeField] private bool runtimeAuthoritative;
        [SerializeField] private string sourceHash;
        [SerializeField] private string bakedHash;
        [SerializeField] private int bakedCellCount;
        [SerializeField] private int bakedGameplayCellCount;
        [SerializeField] private int revision;

        public string StageId => string.IsNullOrWhiteSpace(stageId)
            ? PrototypeGameDatabase.DefaultStageId
            : stageId;
        public string DefaultSurfaceId => defaultSurfaceId;
        public float CellSize => cellSize;
        public string SourceHash => sourceHash;
        public string BakedHash => bakedHash;
        public int BakedCellCount => bakedCellCount;
        public int BakedGameplayCellCount => bakedGameplayCellCount;
        public int CurrentGameplayCellCount => CountGameplayCells();
        public int Revision => revision;
        public bool RuntimeAuthoritative => runtimeAuthoritative && bakedCellCount > 0 &&
                                            bakedGameplayCellCount > 0 &&
                                            CurrentGameplayCellCount == bakedGameplayCellCount &&
                                            !string.IsNullOrEmpty(sourceHash) && sourceHash == bakedHash &&
                                            MatchesImportedDatabase();

        public bool MatchesCurrentStage(PrototypeWorldAuthoring authoring)
        {
            if (authoring == null || !gameObject.activeInHierarchy ||
                !gameObject.scene.IsValid() || !gameObject.scene.isLoaded ||
                authoring.gameObject.scene != gameObject.scene)
            {
                return false;
            }

            var activeScene = SceneManager.GetActiveScene();
            return activeScene.IsValid() && activeScene == gameObject.scene &&
                string.Equals(StageId.Trim(), authoring.StageId.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Applies the active Scene/stage authority to the six generated gameplay
        /// Tilemaps. Edit-mode validation can call this safely: Scene object state is
        /// changed only while the player is running.
        /// </summary>
        public bool ApplyRuntimeAuthority(PrototypeWorldAuthoring authoring)
        {
            var ownsStaticGeometry = MatchesCurrentStage(authoring) && RuntimeAuthoritative;
            if (Application.isPlaying)
            {
                SetGameplayTilemapsActive(ownsStaticGeometry);
                Physics2D.SyncTransforms();
            }

            return ownsStaticGeometry;
        }

        public void Configure(
            string targetStageId,
            string targetDefaultSurfaceId,
            float targetCellSize,
            bool authoritative,
            string targetSourceHash,
            string targetBakedHash,
            int targetBakedCellCount,
            int targetRevision)
        {
            Configure(
                targetStageId,
                targetDefaultSurfaceId,
                targetCellSize,
                authoritative,
                targetSourceHash,
                targetBakedHash,
                targetBakedCellCount,
                CountGameplayCells(),
                targetRevision);
        }

        public void Configure(
            string targetStageId,
            string targetDefaultSurfaceId,
            float targetCellSize,
            bool authoritative,
            string targetSourceHash,
            string targetBakedHash,
            int targetBakedCellCount,
            int targetBakedGameplayCellCount,
            int targetRevision)
        {
            stageId = string.IsNullOrWhiteSpace(targetStageId)
                ? PrototypeGameDatabase.DefaultStageId
                : targetStageId;
            defaultSurfaceId = string.IsNullOrWhiteSpace(targetDefaultSurfaceId)
                ? "ROAD_NORMAL"
                : targetDefaultSurfaceId;
            cellSize = Mathf.Max(0.01f, targetCellSize);
            sourceHash = targetSourceHash ?? string.Empty;
            bakedHash = targetBakedHash ?? string.Empty;
            bakedCellCount = Mathf.Max(0, targetBakedCellCount);
            bakedGameplayCellCount = Mathf.Max(0, targetBakedGameplayCellCount);
            revision = Mathf.Max(0, targetRevision);
            runtimeAuthoritative = authoritative && bakedCellCount > 0 &&
                                   !string.IsNullOrEmpty(sourceHash) && sourceHash == bakedHash;
        }

        private int CountGameplayCells()
        {
            var count = 0;
            foreach (var tilemapName in GameplayTilemapNames)
            {
                var child = transform.Find(tilemapName);
                var tilemap = child != null ? child.GetComponent<Tilemap>() : null;
                if (tilemap == null)
                {
                    continue;
                }

                var bounds = tilemap.cellBounds;
                if (bounds.size.x <= 0 || bounds.size.y <= 0 || bounds.size.z <= 0)
                {
                    continue;
                }

                // Unity 6 counts occupied entries without scanning every empty
                // coordinate inside a sparse cellBounds rectangle.
                count += tilemap.GetTilesRangeCount(bounds.min, bounds.max - Vector3Int.one);
            }

            return count;
        }

        private bool MatchesImportedDatabase()
        {
            var database = Resources.Load<PrototypeGameDatabase>(PrototypeGameDatabase.ResourceName);
            return database != null && database.Revision == revision &&
                   string.Equals(database.ContentHash, sourceHash, StringComparison.Ordinal);
        }

        private void SetGameplayTilemapsActive(bool active)
        {
            foreach (var tilemapName in GameplayTilemapNames)
            {
                var child = transform.Find(tilemapName);
                if (child == null)
                {
                    continue;
                }

                if (active)
                {
                    child.gameObject.SetActive(true);
                }

                foreach (var collider in child.GetComponents<Collider2D>())
                {
                    collider.enabled = active;
                }

                foreach (var body in child.GetComponents<Rigidbody2D>())
                {
                    body.simulated = active;
                }

                if (!active)
                {
                    child.gameObject.SetActive(false);
                }
            }
        }
    }
}
