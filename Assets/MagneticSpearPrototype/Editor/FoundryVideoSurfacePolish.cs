using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryVideoSurfacePolish
    {
        private const string EngravingName = "창 부착 가능 · 작은 청록 각인";

        [CliCommand("foundry_polish_video_surfaces", "Move corner-adjacent surface target records along their existing magnetic faces, or remove unusable records, preserving all terrain and materials.")]
        public static object Polish()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("플레이를 멈춘 뒤 표면 고정점을 보정하세요.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != FoundryMapBuilder.ScenePath)
                throw new InvalidOperationException("IronFoundry 씬을 먼저 여세요.");
            var stage = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<FoundryStageController>()).Single();
            var maps = stage.GetComponentsInChildren<Tilemap>();
            var solid = maps.Single(map => map.name == "01_Steel_NoStick");
            var magnetic = maps.Single(map => map.name == "02_Cyan_Stickable");
            var routes = Object.FindObjectsByType<FoundryCampaignRoute>(FindObjectsSortMode.None)
                .Where(route => route.gameObject.scene == scene && route.gameObject.activeInHierarchy).ToArray();
            if (routes.Length == 0) throw new InvalidOperationException("보정할 활성 경로 기록이 없습니다.");

            int changed = 0, removed = 0;
            var rooms = new List<object>();
            foreach (var route in routes)
            {
                if (route.sections == null) continue;
                Undo.RecordObject(route, "표면 고정점 모서리 보정");
                foreach (var section in route.sections)
                {
                    if (section.anchorNormals == null || section.anchorNormals.Length == 0) continue;
                    if (section.anchors == null || section.anchors.Length != section.anchorNormals.Length)
                        throw new InvalidOperationException(section.roomNumber + "구역의 고정점과 법선 개수가 다릅니다.");
                    var roomRoot = route.transform.Cast<Transform>()
                        .FirstOrDefault(child => child.name.StartsWith(section.roomNumber.ToString("00") + " · ", StringComparison.Ordinal));
                    var marks = roomRoot ? roomRoot.GetComponentsInChildren<SpriteRenderer>()
                        .Where(renderer => renderer.name == EngravingName).ToArray() : Array.Empty<SpriteRenderer>();
                    var anchors = new List<Vector2>();
                    var normals = new List<Vector2>();
                    int roomChanged = 0, roomRemoved = 0;
                    for (int index = 0; index < section.anchors.Length; index++)
                    {
                        var original = section.anchors[index];
                        var normal = section.anchorNormals[index].normalized;
                        if (normal.sqrMagnitude < 0.5f || ValidSurface(solid, magnetic, original, normal))
                        { anchors.Add(original); normals.Add(section.anchorNormals[index]); continue; }

                        var marker = marks.Where(mark => mark && mark.gameObject.activeSelf &&
                                Vector2.Distance(mark.transform.position, original + normal * 0.27f) < 0.4f)
                            .OrderBy(mark => Vector2.Distance(mark.transform.position, original + normal * 0.27f)).FirstOrDefault();
                        var tangent = new Vector2(-normal.y, normal.x);
                        Vector2 replacement = original;
                        bool found = false;
                        for (int distance = 1; distance <= 3 && !found; distance++)
                            foreach (int sign in new[] { -1, 1 })
                            {
                                var cell = magnetic.WorldToCell(original + tangent * (distance * sign));
                                Vector2 candidate = magnetic.GetCellCenterWorld(cell);
                                if (!ValidSurface(solid, magnetic, candidate, normal)) continue;
                                if (anchors.Any(anchor => Vector2.Distance(anchor, candidate) < 0.4f) ||
                                    section.anchors.Skip(index + 1).Any(anchor => Vector2.Distance(anchor, candidate) < 0.4f)) continue;
                                replacement = candidate; found = true; break;
                            }
                        if (found)
                        {
                            anchors.Add(replacement); normals.Add(normal); changed++; roomChanged++;
                            if (marker)
                            {
                                Undo.RecordObject(marker.transform, "청록 각인 위치 보정");
                                marker.transform.position += (Vector3)(replacement - original);
                            }
                        }
                        else
                        {
                            removed++; roomRemoved++;
                            if (marker)
                            {
                                Undo.RecordObject(marker.gameObject, "사용할 수 없는 청록 각인 숨기기");
                                marker.gameObject.SetActive(false);
                            }
                        }
                    }
                    if (roomChanged + roomRemoved == 0) continue;
                    section.anchors = anchors.ToArray();
                    section.anchorNormals = normals.ToArray();
                    rooms.Add(new { room = section.roomNumber, changed = roomChanged, removed = roomRemoved, remaining = anchors.Count });
                    EditorUtility.SetDirty(route);
                }
            }
            bool saved = false;
            if (changed + removed > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("표면 고정점 보정 씬 저장에 실패했습니다.");
                saved = true;
            }
            return new { changed, removed, saved, scene = scene.path, rooms };
        }

        private static bool SolidAt(Tilemap solid, Tilemap magnetic, Vector2 point) =>
            solid.HasTile(solid.WorldToCell(point)) || magnetic.HasTile(magnetic.WorldToCell(point));

        private static bool ValidSurface(Tilemap solid, Tilemap magnetic, Vector2 anchor, Vector2 normal)
        {
            if (!magnetic.HasTile(magnetic.WorldToCell(anchor)) || SolidAt(solid, magnetic, anchor + normal * 0.65f)) return false;
            float clearance = Mathf.Abs(normal.y) > 0.5f ? 1.3f : 0.65f;
            if (!CapsuleClear(solid, magnetic, anchor + normal * clearance, new Vector2(0.5f, 1.8f))) return false;
            if (!CapsuleClear(solid, magnetic, anchor + normal * 5f, new Vector2(0.72f, 1.75f))) return false;
            for (float distance = 0.35f; distance <= 5f; distance += 0.2f)
                if (SolidAt(solid, magnetic, anchor + normal * distance)) return false;
            return true;
        }

        private static bool CapsuleClear(Tilemap solid, Tilemap magnetic, Vector2 center, Vector2 size)
        {
            float radius = size.x * 0.5f;
            float stem = Mathf.Max(0, size.y * 0.5f - radius);
            var minimum = solid.WorldToCell(center - size * 0.5f);
            var maximum = solid.WorldToCell(center + size * 0.5f);
            for (int y = minimum.y; y <= maximum.y; y++) for (int x = minimum.x; x <= maximum.x; x++)
            {
                var cell = new Vector3Int(x, y, 0);
                if (!solid.HasTile(cell) && !magnetic.HasTile(cell)) continue;
                Vector2 a = solid.CellToWorld(cell), b = solid.CellToWorld(cell + Vector3Int.right + Vector3Int.up);
                float dx = Mathf.Max(Mathf.Min(a.x, b.x) - center.x, 0, center.x - Mathf.Max(a.x, b.x));
                float dy = Mathf.Max(Mathf.Min(a.y, b.y) - (center.y + stem), 0, (center.y - stem) - Mathf.Max(a.y, b.y));
                if (dx * dx + dy * dy < radius * radius - 0.00001f) return false;
            }
            return true;
        }
    }
}
