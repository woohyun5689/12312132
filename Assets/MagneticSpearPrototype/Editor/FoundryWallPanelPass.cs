using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    // A deliberate, one-shot map edit. Never runs on scene load or overwrites manual edits.
    public static class FoundryWallPanelPass
    {
        private sealed class Panel
        {
            public int room, side, line;
            public Vector2 center;
            public Vector3Int[] cells;
            public float length, routeDistance;
        }

        [CliCommand("foundry_wall_panel_plan", "Read-only plan for selective non-stick wall/ceiling panels, retaining solid geometry, landings and magnetic run ends.")]
        public static object Preview() => Execute(false);

        [MenuItem("Tools/자기창/맵/벽·천장 비부착 패널 배치")]
        private static void MenuApply() => Execute(true);

        [CliCommand("foundry_apply_wall_panels", "One-shot wall/ceiling difficulty edit: move selected cells from magnetic to normal physics with a distinct warning RuleTile. Keeps solid union, landings, backgrounds and camera. Undo; no automatic save.")]
        public static object Apply() => Execute(true);

        private static object Execute(bool apply)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("컴파일이 완료된 편집 모드에서 실행하세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || stage.gameObject.scene.path != "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity")
                throw new InvalidOperationException("IronFoundry 씬에서 실행하세요.");
            var owner = stage.GetComponentInChildren<FoundryRuleTileTerrain>();
            if (!owner || !owner.IsReady || owner.BuildPending) throw new InvalidOperationException("현재 룰타일 표시 갱신을 먼저 완료하세요.");
            var normal = owner.NormalSource; var magnetic = owner.MagneticSource;
            var existingPanel = AssetDatabase.LoadAssetAtPath<TileBase>(FoundryWallPanelAssets.RulePath);
            if (existingPanel && normal.ContainsTile(existingPanel))
                return new { applied = false, alreadyInstalled = true, message = "이미 배치되어 있습니다. 수동 편집을 보존하며 추가 덮어쓰기를 하지 않습니다." };
            var route = stage.GetComponentsInChildren<FoundryCampaignRoute>().Single(r => r.isActiveAndEnabled);
            var sections = route.sections;
            if (sections.Length != 16 || sections.Sum(s => s.safeLandings.Length) != 77)
                throw new InvalidOperationException("현재 16구역 / 77개 착지점 경로를 확인하세요.");
            var geometry = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(new[] { normal, magnetic }, stage.routeRoomStartXs);
            if (geometry.occupiedCells != 207872) throw new InvalidOperationException("예상 지형과 달라 자동 배치를 보류합니다. 실제 맵을 먼저 검토하세요.");
            var selected = new List<Panel>(); var changed = new HashSet<Vector3Int>();
            foreach (var section in sections.OrderBy(s => s.roomNumber))
            {
                int room = section.roomNumber - 1;
                int length = room < 3 ? 6 : room < 8 ? 8 : 10; // 3m -> 4m -> 5m
                var candidates = new List<Panel>();
                var faces = geometry.slices.Where(s => s.room == room && s.magnetic && s.key.side != 1);
                foreach (var group in faces.GroupBy(s => (s.key.side, line: s.key.side == 0 ? s.key.y : s.key.x)))
                {
                    var sorted = group.OrderBy(s => group.Key.side == 0 ? s.key.x : s.key.y).ToArray();
                    int begin = 0;
                    while (begin < sorted.Length)
                    {
                        int end = begin + 1;
                        int Along(FoundrySurfaceReadabilityPass.Slice s) => group.Key.side == 0 ? s.key.x : s.key.y;
                        while (end < sorted.Length && Along(sorted[end]) == Along(sorted[end - 1]) + 1) end++;
                        // Always retain at least 2m of black attachment area at both ends.
                        int span = group.Key.side == 0 ? length + 2 : length;
                        for (int start = begin + 4; start + span <= end - 4; start += 2)
                        {
                            var chosen = sorted.Skip(start).Take(span).ToArray();
                            var center = (chosen[0].a + chosen[^1].b) * .5f;
                            if (section.safeLandings.Any(p => Vector2.Distance(p, center) < span * .25f + 3f)) continue;
                            float distance = DistanceToRoute(center, section.centerline);
                            if (distance > 12f) continue;
                            var cells = new HashSet<Vector3Int>(); bool touchesFloor = false;
                            foreach (var face in chosen)
                            {
                                var front = normal.WorldToCell(new Vector3(face.key.x * .5f + .25f, face.key.y * .5f + .25f, 0));
                                var inward = new Vector3Int(Mathf.RoundToInt(face.inward.x), Mathf.RoundToInt(face.inward.y), 0);
                                for (int depth = 0; depth < 3; depth++)
                                {
                                    var cell = front + inward * depth;
                                    if (!normal.HasTile(cell) && !magnetic.HasTile(cell)) break;
                                    // Do not repaint any walkable roof/floor surface in this pass.
                                    if (!normal.HasTile(cell + Vector3Int.up) && !magnetic.HasTile(cell + Vector3Int.up)) touchesFloor = true;
                                    cells.Add(cell);
                                }
                            }
                            if (!touchesFloor && cells.Count >= span)
                                candidates.Add(new Panel { room = room + 1, side = group.Key.side, line = group.Key.line,
                                    center = center, cells = cells.ToArray(), length = span * .5f, routeDistance = distance });
                        }
                        begin = end;
                    }
                }
                // Wall actions are the focus; ceiling patches are a smaller secondary challenge.
                foreach (bool ceiling in new[] { false, true })
                {
                    int budget = ceiling ? (room < 8 ? 1 : 2) : (room < 3 ? 2 : room < 8 ? 3 : 4);
                    foreach (var candidate in candidates.Where(c => (c.side == 0) == ceiling)
                        .OrderBy(c => c.routeDistance).ThenBy(c => c.center.x).ThenBy(c => c.center.y))
                    {
                        if (budget <= 0) break;
                        if (selected.Any(p => p.room == candidate.room &&
                            ((p.side == candidate.side && p.line == candidate.line) || Vector2.Distance(p.center, candidate.center) < 9f))) continue;
                        if (candidate.cells.Any(changed.Contains)) continue;
                        selected.Add(candidate); changed.UnionWith(candidate.cells); budget--;
                    }
                }
            }
            var missing = sections.Where(s => !selected.Any(p => p.room == s.roomNumber && p.side != 0)).Select(s => s.roomNumber).ToArray();
            if (missing.Length > 0) throw new InvalidOperationException("안전한 벽 패널 후보가 없는 구역: " + string.Join(",", missing));
            // Reclassify only recorded targets on the replaced physical cells. Route/landing positions are unchanged.
            int removedAnchors = sections.Sum(s => s.anchors.Select((p, i) =>
                s.anchorNormals[i].sqrMagnitude > .5f && changed.Contains(magnetic.WorldToCell(p)) ? 1 : 0).Sum());
            if (apply)
            {
                var panelTile = FoundryWallPanelAssets.Ensure();
                Undo.IncrementCurrentGroup(); int undo = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("벽·천장 비부착 패널 배치");
                var surface = stage.GetComponentInChildren<FoundrySurfaceReadability>();
                Undo.RegisterCompleteObjectUndo(new Object[] { normal, magnetic, owner, route, surface }, "벽 패널 실제 판정·룰타일 적용");
                owner.ConfigureWallPanel(panelTile);
                var positions = changed.OrderBy(p => p.y).ThenBy(p => p.x).ToArray();
                magnetic.SetTiles(positions, new TileBase[positions.Length]);
                normal.SetTiles(positions, Enumerable.Repeat(panelTile, positions.Length).ToArray());
                foreach (var section in sections)
                {
                    var keep = Enumerable.Range(0, section.anchors.Length).Where(i =>
                        section.anchorNormals[i].sqrMagnitude <= .5f || !changed.Contains(magnetic.WorldToCell(section.anchors[i]))).ToArray();
                    section.anchors = keep.Select(i => section.anchors[i]).ToArray();
                    section.anchorNormals = keep.Select(i => section.anchorNormals[i]).ToArray();
                }
                // Retire the thin yellow/black shader bands. Distinct source tiles own the visual distinction.
                surface.YellowBlackSurfaceMode = false;
                surface.MagneticStrength = 0f;
                surface.RuleTileOverlayOnly = true;
                surface.RefreshPresentation();
                foreach (var value in new Object[] { normal, magnetic, owner, route, surface }) EditorUtility.SetDirty(value);
                EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
                Undo.CollapseUndoOperations(undo);
                foreach (var map in new[] { normal, magnetic })
                {
                    var collider = map.GetComponent<TilemapCollider2D>();
                    if (collider && collider.hasTilemapChanges) collider.ProcessTilemapChanges();
                }
                Physics2D.SyncTransforms();
                FoundryRuleTileTerrainPass.Start();
                FoundrySurfaceReadabilityPass.Apply();
            }
            return new { applied = apply, saved = false, panels = selected.Count, changedCells = changed.Count,
                removedUnavailableAnchorRecords = removedAnchors, occupiedCells = geometry.occupiedCells,
                rooms = sections.Select(s => new { room = s.roomNumber, walls = selected.Count(p => p.room == s.roomNumber && p.side != 0),
                    ceilings = selected.Count(p => p.room == s.roomNumber && p.side == 0) }).ToArray(),
                placements = selected.Select(p => new { p.room, side = p.side == 0 ? "ceiling" : "wall", x = p.center.x, y = p.center.y,
                    lengthMetres = p.length, depthMetres = 1.5f, cells = p.cells.Length }).ToArray() };
        }

        private static float DistanceToRoute(Vector2 point, Vector2[] path)
        {
            float best = float.MaxValue;
            for (int i = 0; i < path.Length; i++)
            {
                var a = i == 0 ? path[i] : path[i - 1]; var b = path[i]; var delta = b - a;
                float t = delta.sqrMagnitude < .001f ? 0 : Mathf.Clamp01(Vector2.Dot(point - a, delta) / delta.sqrMagnitude);
                best = Mathf.Min(best, Vector2.Distance(point, a + delta * t));
            }
            return best;
        }
    }
}
