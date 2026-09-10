using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MagneticSpearPrototype
{
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class PrototypeWorldAuthoring : MonoBehaviour
    {
        [Header("Stage Database")]
        [Tooltip("Stable key used by the Excel game database. Do not rename it per scene object.")]
        [SerializeField] private string stageId = PrototypeGameDatabase.DefaultStageId;

        [Header("Stage Background (changes only when a new stage begins)")]
        [Tooltip("This theme is fixed for the whole Scene. Camera position and checkpoints never change it.")]
        [SerializeField] private PrototypeBackgroundTheme stageBackgroundTheme =
            PrototypeBackgroundTheme.UndergroundMarket;

        [SerializeField, HideInInspector] private PrototypeLevelPieceAuthoring[] pieces = Array.Empty<PrototypeLevelPieceAuthoring>();
        [SerializeField, HideInInspector] private PrototypeSpawnAuthoring[] spawns = Array.Empty<PrototypeSpawnAuthoring>();
        [SerializeField, HideInInspector] private PrototypeBackgroundZoneAuthoring[] zones = Array.Empty<PrototypeBackgroundZoneAuthoring>();

        public PrototypeLevelPieceAuthoring[] Pieces
        {
            get
            {
                EnsureCurrentChildren();
                return pieces ?? Array.Empty<PrototypeLevelPieceAuthoring>();
            }
        }

        public PrototypeSpawnAuthoring[] Spawns
        {
            get
            {
                EnsureCurrentChildren();
                return spawns ?? Array.Empty<PrototypeSpawnAuthoring>();
            }
        }

        public PrototypeBackgroundZoneAuthoring[] Zones
        {
            get
            {
                EnsureCurrentChildren();
                return zones ?? Array.Empty<PrototypeBackgroundZoneAuthoring>();
            }
        }

        public string StageId => string.IsNullOrWhiteSpace(stageId)
            ? PrototypeGameDatabase.DefaultStageId
            : stageId;
        public PrototypeBackgroundTheme StageBackgroundTheme => stageBackgroundTheme;

        public void ConfigureStage(string targetStageId, PrototypeBackgroundTheme backgroundTheme)
        {
            stageId = string.IsNullOrWhiteSpace(targetStageId)
                ? PrototypeGameDatabase.DefaultStageId
                : targetStageId.Trim();
            stageBackgroundTheme = backgroundTheme;
        }

        public static PrototypeWorldAuthoring FindInLoadedScene()
        {
            var activeScene = SceneManager.GetActiveScene();
            var found = FindInScene(activeScene);
            if (found != null)
            {
                return found;
            }

            for (var index = 0; index < SceneManager.sceneCount; index++)
            {
                var scene = SceneManager.GetSceneAt(index);
                if (!scene.isLoaded || scene == activeScene)
                {
                    continue;
                }

                found = FindInScene(scene);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        public void RefreshChildren()
        {
            pieces = GetComponentsInChildren<PrototypeLevelPieceAuthoring>(true);
            spawns = GetComponentsInChildren<PrototypeSpawnAuthoring>(true);
            zones = GetComponentsInChildren<PrototypeBackgroundZoneAuthoring>(true);
        }

        public PrototypeSpawnAuthoring FindSpawn(PrototypeSpawnKind spawnKind)
        {
            foreach (var spawn in Spawns)
            {
                if (spawn != null && spawn.gameObject.activeInHierarchy && spawn.Kind == spawnKind)
                {
                    return spawn;
                }
            }

            return null;
        }

        public PrototypeLevelPieceAuthoring FindFirstPiece(PrototypeLevelPieceKind pieceKind)
        {
            foreach (var piece in Pieces)
            {
                if (piece != null && piece.Kind == pieceKind)
                {
                    return piece;
                }
            }

            return null;
        }

        public PrototypeLevelPieceAuthoring[] FindPieces(PrototypeLevelPieceKind pieceKind)
        {
            var matches = new List<PrototypeLevelPieceAuthoring>();
            foreach (var piece in Pieces)
            {
                if (piece != null && piece.Kind == pieceKind)
                {
                    matches.Add(piece);
                }
            }

            return matches.ToArray();
        }

        public PrototypeBackgroundZoneAuthoring FindZone(PrototypeBackgroundTheme backgroundTheme)
        {
            foreach (var zone in Zones)
            {
                if (zone != null && zone.Theme == backgroundTheme)
                {
                    return zone;
                }
            }

            return null;
        }

        private void Awake()
        {
            RefreshChildren();
            ApplyPreviewVisibility();
        }

        private void OnEnable()
        {
            RefreshChildren();
            ApplyPreviewVisibility();
        }

        private void OnValidate()
        {
            if (string.IsNullOrWhiteSpace(stageId))
            {
                stageId = PrototypeGameDatabase.DefaultStageId;
            }

            RefreshChildren();
        }

        private void OnTransformChildrenChanged()
        {
            RefreshChildren();
            ApplyPreviewVisibility();
        }

        private void ApplyPreviewVisibility()
        {
            foreach (var playerSpawn in Spawns.Where(spawn =>
                         spawn != null && spawn.Kind == PrototypeSpawnKind.Player))
            {
                var previewRoot = playerSpawn.transform.Find("EDIT PREVIEW - PLAYER");
                if (previewRoot == null)
                {
                    continue;
                }

                // The old geometric character is no longer the player artwork.
                // Retain the spawn and its gameplay components, hiding only this
                // legacy editor preview in both Edit and Play modes.
                previewRoot.gameObject.SetActive(false);
            }
        }

        private void EnsureCurrentChildren()
        {
            // Awake/OnEnable can run while Unity is still deserializing later
            // siblings in the Scene. Refresh on access so the AfterSceneLoad world
            // builder always consumes the complete authored hierarchy.
            RefreshChildren();
        }

        private static PrototypeWorldAuthoring FindInScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return null;
            }

            foreach (var rootObject in scene.GetRootGameObjects())
            {
                var found = rootObject.GetComponentInChildren<PrototypeWorldAuthoring>(true);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }
    }
}
