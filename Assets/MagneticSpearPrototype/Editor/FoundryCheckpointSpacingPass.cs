using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static partial class FoundryMapBuilder
    {
        // Each room entry saves progress through the previous challenge. Only
        // six long/multi-phase rooms keep a second save, at a deliberate break.
        // These zero-based indices select markers, NOT safe landing geometry.
        private static readonly Dictionary<int, int> SpacedCheckpointMidpoints = new()
        {
            { 5, 2 }, { 10, 2 }, { 11, 3 }, { 13, 2 }, { 15, 2 }, { 16, 2 }
        };

        private sealed class CheckpointSpacingEntry
        {
            public FoundryRouteSection room;
            public int landing;
            public FoundryStageMarker marker;
            public bool keep;
        }

        private static List<CheckpointSpacingEntry> ReadCheckpointSpacingPlan(
            out FoundryStageController stage, out FoundryCampaignRoute route)
        {
            stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || stage.gameObject.scene.path != ScenePath)
                throw new InvalidOperationException("IronFoundry 씬을 연 뒤 실행하세요.");
            route = stage.GetComponentsInChildren<FoundryCampaignRoute>()
                .Single(r => r.name == SpatialPassName);
            if (route.sections == null || route.sections.Length != 16 ||
                route.sections.Sum(r => r.safeLandings?.Length ?? 0) != 77)
                throw new InvalidOperationException("현재 16구역 · 77개 휴식 발판 설계인지 먼저 확인하세요.");
            var root = stage.transform.Find("CHECKPOINTS - Safe Recovery Decks");
            if (!root || !root.gameObject.activeInHierarchy)
                throw new InvalidOperationException("활성 체크포인트 루트를 찾을 수 없습니다.");
            var markers = root.GetComponentsInChildren<FoundryStageMarker>(true);
            var entries = new List<CheckpointSpacingEntry>();
            foreach (var room in route.sections.OrderBy(r => r.roomNumber))
            {
                if (room.safeLandings == null || room.safeLandings.Length == 0)
                    throw new InvalidOperationException(room.roomNumber + "구역의 입구 발판이 없습니다.");
                for (int i = 0; i < room.safeLandings.Length; i++)
                {
                    string station = room.roomNumber.ToString("00") + " · 회복 지붕 " + (i + 1);
                    var matches = markers.Where(m => !m.exit && m.stationName == station).ToArray();
                    if (matches.Length != 1 ||
                        Vector2.Distance(matches[0].respawnPosition, room.safeLandings[i]) > .1f)
                        throw new InvalidOperationException(station + "의 저장 표식이 이동되거나 중복되었습니다. 수동 편집을 먼저 확인하세요.");
                    var marker = matches[0];
                    if (marker.GetComponentsInChildren<Tilemap>(true).Length != 0 ||
                        marker.GetComponentsInChildren<Collider2D>(true).Any(c => !c.isTrigger))
                        throw new InvalidOperationException(station + " 아래에 실제 지형이 있습니다. 자동 비활성화를 중단합니다.");
                    bool keep = i == 0 || (SpacedCheckpointMidpoints.TryGetValue(room.roomNumber, out int middle) && i == middle);
                    entries.Add(new CheckpointSpacingEntry { room = room, landing = i, marker = marker, keep = keep });
                }
            }
            if (entries.Count(e => e.keep) != 22 || entries.Select(e => e.marker).Distinct().Count() != 77)
                throw new InvalidOperationException("22개 저장 지점 계획과 현재 씬이 일치하지 않습니다.");
            var selectedMarkers = new HashSet<FoundryStageMarker>(entries.Select(e => e.marker));
            if (markers.Any(m => m.gameObject.activeInHierarchy && !m.exit && !selectedMarkers.Contains(m)))
                throw new InvalidOperationException("계획 밖의 활성 저장 표식이 있습니다. 임의로 끄지 않습니다.");
            if (markers.Count(m => m.exit && m.gameObject.activeInHierarchy) != 1)
                throw new InvalidOperationException("별도의 활성 출구 표식을 확인하세요.");
            return entries;
        }

        [CliCommand("foundry_checkpoint_spacing_status", "Preview 77-to-22 save-marker spacing and report actual active markers; never alters landing geometry or scene state.")]
        public static object CheckpointSpacingStatus()
        {
            var entries = ReadCheckpointSpacingPlan(out var stage, out var route);
            return new
            {
                scene = stage.gameObject.scene.path,
                sceneDirty = stage.gameObject.scene.isDirty,
                playing = EditorApplication.isPlaying,
                safeLandings = entries.Count,
                activeSaves = entries.Count(e => e.marker.gameObject.activeInHierarchy),
                plannedSaves = entries.Count(e => e.keep),
                plannedRestOnly = entries.Count(e => !e.keep),
                matchesPlan = entries.All(e => e.marker.gameObject.activeInHierarchy == e.keep),
                exits = stage.GetComponentsInChildren<FoundryStageMarker>().Count(m => m.exit),
                rooms = entries.GroupBy(e => e.room).Select(g => new
                {
                    room = g.Key.roomNumber,
                    title = g.Key.title,
                    // One-based numbers match the Korean station label in the Inspector.
                    retainedLandingNumbers = g.Where(e => e.keep).Select(e => e.landing + 1).ToArray(),
                    activeLandingNumbers = g.Where(e => e.marker.gameObject.activeInHierarchy).Select(e => e.landing + 1).ToArray()
                }).ToArray()
            };
        }

        [MenuItem("Tools/자기창/실제 맵/저장 구간 줄이기 · 77 → 22")]
        [CliCommand("foundry_apply_checkpoint_spacing", "Back up the scene and retain 16 entry saves plus six deliberate midpoints (22 saves). Disable only excess marker objects; preserve every safe landing, tile, launch surface and exit.")]
        public static object ApplyCheckpointSpacing()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("플레이를 멈춘 뒤 저장 구간을 수정하세요.");
            var entries = ReadCheckpointSpacingPlan(out var stage, out var route);
            int before = entries.Count(e => e.marker.gameObject.activeInHierarchy);
            if (entries.All(e => e.marker.gameObject.activeSelf == e.keep))
                return new { applied = false, activeSaves = before, message = "22개 저장 지점 구성이 이미 적용되어 있습니다." };

            string backup = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeCheckpointSpacing.unity");
            if (!EditorSceneManager.SaveScene(stage.gameObject.scene, backup, true))
                throw new IOException("저장 구간 변경 전 씬 백업에 실패했습니다.");
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("저장 구간 77 → 22 · 휴식 발판 유지");
            foreach (var entry in entries)
            {
                var go = entry.marker.gameObject;
                Undo.RecordObject(go, "저장 표식 사용 여부");
                go.SetActive(entry.keep);
                go.name = (entry.keep ? "저장 사용 · " : "저장 꺼짐 · 발판 유지 · ") + entry.marker.stationName;
                EditorUtility.SetDirty(go);
            }
            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            if (!EditorSceneManager.SaveScene(stage.gameObject.scene))
                throw new IOException("변경된 씬 저장 실패. 변경 전 백업: " + backup);
            return new { applied = true, before, activeSaves = 22, disabledSaves = 55, safeLandings = 77, exits = 1, backup };
        }
    }
}
