using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    // Presentation only. Reads existing perimeter strokes and occupied tiles;
    // never paints a tile, modifies a collider, or moves an authored object.
    public static class FoundryTerrainEdgePass
    {
        private const string RootName = "지형 표면 디테일 · 충돌 없음";
        private const string Folder = "Assets/MagneticSpearPrototype/Data/IronFoundry/TerrainEdgeDetails";
        private const float Depth = .375f;
        private static readonly HashSet<string> RimNames = new()
        {
            "착지면 · 창 부착 불가", "벽·천장 부착면 테두리",
            "기존 건물 테두리 · 연결부 제외", "아랫면 · 창 부착", "옆면 · 창 부착"
        };

        private sealed class Strip
        {
            public Vector2 start, end, outward;
            public int room;
        }

        [MenuItem("Tools/자기창/화면/지형 가장자리 금속 디테일 적용")]
        private static void MenuApply() => Apply();

        [CliCommand("foundry_apply_terrain_edge_details", "Back up and add inset, collision-free metal edge meshes across the sixteen existing rooms. Does not alter any tile, collider, route, checkpoint or camera setting.")]
        public static object Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Play를 멈추세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || !stage.gameObject.scene.path.EndsWith("/IronFoundry.unity"))
                throw new InvalidOperationException("IronFoundry 씬이 필요합니다.");
            if (stage.transform.Find(RootName)) return new { applied = false, message = "이미 적용됨. 지형 표면 디테일 루트를 확인하세요." };
            var maps = stage.GetComponentsInChildren<Tilemap>().Where(m =>
                m.name == "01_Steel_NoStick" || m.name == "02_Cyan_Stickable").ToArray();
            if (maps.Length != 2) throw new InvalidOperationException("기존 두 충돌 Tilemap을 확인하세요.");
            var shader = Shader.Find("MagneticSpear/Foundry Inset Metal Edge");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("금속 가장자리 셰이더 컴파일이 필요합니다.");
            var strips = ReadStrips(stage, maps);
            int[] rooms = strips.Select(s => s.room).Distinct().OrderBy(x => x).ToArray();
            if (rooms.Length != stage.routeRoomStartXs.Length || rooms.Length != 16)
                throw new InvalidOperationException("모든 16구역의 기존 가장자리가 필요합니다. 감지: " + string.Join(",", rooms));
            string backup = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeFiveVisualRefinements.unity");
            if (!EditorSceneManager.SaveScene(stage.gameObject.scene, backup, true)) throw new IOException("씬 백업 실패");
            EnsureFolder(Folder);
            var material = new Material(shader) { name = "금속 표면 · 얇은 마감과 볼트" };
            AssetDatabase.CreateAsset(material, AssetDatabase.GenerateUniqueAssetPath(Folder + "/InsetMetal.mat"));
            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "지형 표면 디테일 추가");
            root.transform.SetParent(stage.transform, false);
            foreach (var group in strips.GroupBy(s => s.room))
            {
                var mesh = BuildMesh(group, root.transform);
                mesh.name = "Room" + (group.Key + 1).ToString("00") + "_InsetMetal";
                AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath(Folder + "/" + mesh.name + ".asset"));
                var chunk = new GameObject((group.Key + 1).ToString("00") + "구역 · 가장자리 " + group.Count() + "개");
                chunk.transform.SetParent(root.transform, false);
                chunk.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = chunk.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.sortingOrder = 4;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            if (!EditorSceneManager.SaveScene(stage.gameObject.scene)) throw new IOException("씬 저장 실패, 백업: " + backup);
            return new { applied = true, strips = strips.Count, rooms = rooms.Length, inwardDepth = Depth, addedColliders = 0, backup };
        }

        private static List<Strip> ReadStrips(FoundryStageController stage, Tilemap[] maps)
        {
            bool Solid(Vector2 p) => maps.Any(m => m.HasTile(m.WorldToCell(p)));
            var result = new List<Strip>();
            foreach (var rim in stage.GetComponentsInChildren<SpriteRenderer>())
            {
                if (!rim.enabled || !RimNames.Contains(rim.name)) continue;
                Bounds b = rim.bounds;
                bool horizontal = b.size.x > b.size.y;
                Vector2 tangent = horizontal ? Vector2.right : Vector2.up;
                Vector2 axis = horizontal ? Vector2.up : Vector2.right;
                Vector2 a = horizontal ? new Vector2(b.min.x, b.center.y) : new Vector2(b.center.x, b.min.y);
                float length = horizontal ? b.size.x : b.size.y;
                // Validate each half-metre against actual occupancy. This also
                // clips obsolete/covered strokes without touching their objects.
                int count = Mathf.RoundToInt(length * 2f);
                Vector2 lastNormal = Vector2.zero;
                float start = 0;
                for (int i = 0; i <= count; i++)
                {
                    Vector2 normal = Vector2.zero;
                    if (i < count)
                    {
                        Vector2 p = a + tangent * (i * .5f + .25f);
                        bool positive = Solid(p + axis * .20f), negative = Solid(p - axis * .20f);
                        if (positive != negative) normal = positive ? -axis : axis;
                    }
                    if (normal == lastNormal) continue;
                    if (lastNormal != Vector2.zero)
                    {
                        Vector2 from = a + tangent * start, to = a + tangent * (i * .5f);
                        float x = (from.x + to.x) * .5f;
                        int room = 0;
                        for (int n = 1; n < stage.routeRoomStartXs.Length; n++)
                            if (x >= stage.routeRoomStartXs[n]) room = n;
                        result.Add(new Strip { start = from, end = to, outward = lastNormal, room = room });
                    }
                    start = i * .5f;
                    lastNormal = normal;
                }
            }
            return result;
        }

        private static Mesh BuildMesh(IEnumerable<Strip> strips, Transform root)
        {
            var vertices = new List<Vector3>(); var uv = new List<Vector2>();
            var colors = new List<Color>(); var triangles = new List<int>();
            foreach (var s in strips)
            {
                int index = vertices.Count;
                // Begin just inside the collision surface: never cover a small
                // cyan eligibility mark or fake an extension of the safe floor.
                Vector2 a = s.start - s.outward * .015f, b = s.end - s.outward * .015f;
                foreach (var p in new[] { a, b, b - s.outward * Depth, a - s.outward * Depth })
                    vertices.Add(root.InverseTransformPoint(new Vector3(p.x, p.y, 0)));
                bool horizontal = Mathf.Abs(s.outward.y) > .5f;
                float alongA = horizontal ? s.start.x : s.start.y;
                float alongB = horizontal ? s.end.x : s.end.y;
                uv.Add(new Vector2(alongA, 0)); uv.Add(new Vector2(alongB, 0));
                uv.Add(new Vector2(alongB, Depth)); uv.Add(new Vector2(alongA, Depth));
                Color shade = Color.white * (s.outward.y > .5f ? 1f : .69f); shade.a = 1f;
                for (int i = 0; i < 4; i++) colors.Add(shade);
                triangles.AddRange(new[] { index, index + 1, index + 2, index, index + 2, index + 3 });
            }
            var mesh = new Mesh { indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(vertices); mesh.SetUVs(0, uv); mesh.SetColors(colors); mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        [CliCommand("foundry_terrain_edge_status", "Read persistent edge meshes, shader errors, and their no-collision guarantee.")]
        public static object Status()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var root = stage ? stage.transform.Find(RootName) : null;
            var meshes = root ? root.GetComponentsInChildren<MeshFilter>() : Array.Empty<MeshFilter>();
            var maps = stage ? stage.GetComponentsInChildren<Tilemap>().Where(m =>
                m.name == "01_Steel_NoStick" || m.name == "02_Cyan_Stickable").ToArray() : Array.Empty<Tilemap>();
            int samples = 0, outsideSamples = 0;
            foreach (var filter in meshes)
            {
                var vertices = filter.sharedMesh.vertices;
                for (int i = 0; i + 3 < vertices.Length; i += 4)
                foreach (float u in new[] { .005f, .5f, .995f })
                foreach (float v in new[] { .005f, .5f, .995f })
                {
                    Vector3 top = Vector3.Lerp(vertices[i], vertices[i + 1], u);
                    Vector3 bottom = Vector3.Lerp(vertices[i + 3], vertices[i + 2], u);
                    var point = filter.transform.TransformPoint(Vector3.Lerp(top, bottom, v));
                    samples++;
                    if (!maps.Any(m => m.HasTile(m.WorldToCell(point)))) outsideSamples++;
                }
            }
            return new { applied = root != null, rooms = meshes.Length,
                strips = meshes.Sum(m => m.sharedMesh ? m.sharedMesh.vertexCount / 4 : 0),
                colliders = root ? root.GetComponentsInChildren<Collider2D>().Length : 0,
                interiorSamples = samples, outsideSamples,
                persistent = meshes.Length > 0 && meshes.All(m => m.sharedMesh && AssetDatabase.Contains(m.sharedMesh)),
                shaderErrors = ShaderUtil.GetShaderMessages(Shader.Find("MagneticSpear/Foundry Inset Metal Edge"))
                    .Where(m => m.severity.ToString() == "Error").Select(m => m.message).ToArray() };
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = path.Substring(0, path.LastIndexOf('/'));
            EnsureFolder(parent); AssetDatabase.CreateFolder(parent, path.Substring(path.LastIndexOf('/') + 1));
        }
    }
}
