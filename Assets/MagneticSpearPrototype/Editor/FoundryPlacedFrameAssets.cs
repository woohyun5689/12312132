using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;
using FaceKey = MagneticSpearPrototype.Editor.FoundrySurfaceReadabilityPass.FaceKey;
using Geometry = MagneticSpearPrototype.Editor.FoundrySurfaceReadabilityPass.Geometry;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryPlacedFrameAssets
    {
        private const string Folder = "Assets/MagneticSpearPrototype/Data/IronFoundry/GeneratedFrames";
        private const string MaterialPath = Folder + "/GeneratedFrameSprites.mat";
        private const string RootName = "생성 이미지 프레임 · 회색 바닥 / 노란 비부착 벽";
        private const float Ppu = 160f;

        private sealed class Run
        {
            public int side;
            public bool gray;
            public Vector2 a, b, inward;
            public float trimStart, trimEnd;
            public float Length => Vector2.Distance(a, b);
            public Vector2 Tangent => side < 2 ? Vector2.right : Vector2.up;
        }

        private struct Vertex
        {
            public Vector2 position, uv;
            public Vertex(Vector2 p, Vector2 texture) { position = p; uv = texture; }
        }

        private sealed class Batch
        {
            public readonly List<Vector3> vertices = new();
            public readonly List<Vector2> uv = new();
            public readonly List<int> indices = new();
            public void Polygon(List<Vertex> polygon)
            {
                if (polygon.Count < 3) return;
                int first = vertices.Count;
                foreach (var v in polygon) { vertices.Add(v.position); uv.Add(v.uv); }
                for (int i = 1; i < polygon.Count - 1; i++)
                    indices.AddRange(new[] { first, first + i, first + i + 1 });
            }
        }

        public static object Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("컴파일이 끝난 편집 모드에서 실행하세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || !stage.gameObject.scene.path.EndsWith("/IronFoundry.unity"))
                throw new InvalidOperationException("IronFoundry 씬이 필요합니다.");
            var path = FoundryStructuralBorderAssets.TexturePath;
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (!importer) throw new InvalidOperationException("생성 프레임 원본이 없습니다.");
            importer.textureType = TextureImporterType.Default;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 2048;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (!texture || texture.width != 1774 || texture.height != 887)
                throw new InvalidOperationException("승인된 원본 이미지 크기가 다릅니다.");
            EnsureFolder(Folder);
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            var shader = Shader.Find("MagneticSpear/Generated Frame Sprites");
            if (!shader) throw new InvalidOperationException("프레임 스프라이트 셰이더가 필요합니다.");
            if (!material)
            {
                material = new Material(shader) { name = "생성 원본 · 회색 철판과 노란 배관" };
                AssetDatabase.CreateAsset(material, MaterialPath);
            }
            material.shader = shader;
            material.mainTexture = texture;
            material.SetColor("_Color", new Color(.9f, .9f, .9f, 1f));
            var sprites = new[] {
                SourceSprite(texture, "Gray_Straight_H", 160, 60, 144, 100),
                SourceSprite(texture, "Gray_Straight_V", 40, 180, 100, 144),
                SourceSprite(texture, "Gray_Corner", 40, 60, 120, 120),
                SourceSprite(texture, "Yellow_Straight_H", 1044, 60, 144, 100),
                SourceSprite(texture, "Yellow_Straight_V", 924, 180, 100, 144),
                SourceSprite(texture, "Yellow_Corner", 924, 60, 120, 120)
            };
            foreach (int i in new[] { 2, 5 }) CornerOutline(sprites[i]);
            var layout = stage.GetComponentInChildren<FoundryPlacedFrameLayout>(true);
            if (!layout)
            {
                var root = new GameObject(RootName);
                root.transform.SetParent(stage.transform, false);
                layout = root.AddComponent<FoundryPlacedFrameLayout>();
                Undo.RegisterCreatedObjectUndo(root, "생성 원본 프레임 배치");
            }
            Undo.RecordObject(layout, "원본 스프라이트 지정");
            layout.SourceSprites = sprites;
            var surface = stage.GetComponentInChildren<FoundrySurfaceReadability>(true);
            if (surface)
            {
                Undo.RecordObject(surface, "생성 이미지 프레임으로 표시");
                surface.Enabled = true;
                surface.YellowBlackSurfaceMode = false;
                surface.RuleTileOverlayOnly = true;
                surface.MagneticStrength = 0f;
                surface.RefreshPresentation();
                EditorUtility.SetDirty(surface);
            }
            var terrain = stage.GetComponentInChildren<FoundryRuleTileTerrain>(true);
            var terrainMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/MagneticSpearPrototype/Data/IronFoundry/RuleTileTerrain/RuleTileTerrain.mat");
            if (terrainMaterial && terrainMaterial.HasProperty("_FoundryContinuousNoStickPanels"))
            {
                Undo.RecordObject(terrainMaterial, "기존 노란 덧칠 제거");
                terrainMaterial.SetFloat("_FoundryContinuousNoStickPanels", 0f);
                EditorUtility.SetDirty(terrainMaterial);
                if (terrain) terrain.RefreshWallPanelSprites();
                AssetDatabase.SaveAssetIfDirty(terrainMaterial);
            }
            var maps = stage.GetComponentsInChildren<Tilemap>();
            var geometry = FoundrySurfaceReadabilityPass.ReadCurrentGeometry(new[] {
                maps.Single(m => m.name == "01_Steel_NoStick"),
                maps.Single(m => m.name == "02_Cyan_Stickable") }, stage.routeRoomStartXs);
            var receipt = Rebuild(stage, geometry);
            EditorUtility.SetDirty(material);
            EditorUtility.SetDirty(layout);
            AssetDatabase.SaveAssetIfDirty(material);
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            if (!EditorSceneManager.SaveScene(stage.gameObject.scene))
                throw new InvalidOperationException("씬 저장에 실패했습니다.");
            SceneView.RepaintAll();
            return new { applied = true, saved = true, sprites = sprites.Select(s => s.name).ToArray(), receipt };
        }

        private static Sprite SourceSprite(Texture2D texture, string name, int x, int y, int width, int height)
        {
            var sprite = AssetDatabase.LoadAllAssetsAtPath(MaterialPath).OfType<Sprite>().FirstOrDefault(s => s.name == name);
            if (sprite) return sprite;
            sprite = Sprite.Create(texture, new Rect(x, texture.height - y - height, width, height),
                Vector2.zero, Ppu, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            AssetDatabase.AddObjectToAsset(sprite, MaterialPath);
            return sprite;
        }

        // Preserve the entire original L bracket; exclude only the source background and opening.
        // No mirroring, repeated bolt samples or diagonal texture blending at the corner.
        private static void CornerOutline(Sprite sprite)
        {
            var v = new List<Vector2>();
            var t = new List<ushort>();
            foreach (var r in new[] { new Rect(40, 0, 80, 40), new Rect(0, 40, 120, 60), new Rect(0, 100, 100, 20) })
            {
                ushort b = (ushort)v.Count;
                v.AddRange(new[] { new Vector2(r.xMin,120-r.yMin)/Ppu, new Vector2(r.xMax,120-r.yMin)/Ppu,
                    new Vector2(r.xMax,120-r.yMax)/Ppu, new Vector2(r.xMin,120-r.yMax)/Ppu });
                t.AddRange(new ushort[] { b, (ushort)(b+1), (ushort)(b+2), b, (ushort)(b+2), (ushort)(b+3) });
            }
            sprite.OverrideGeometry(v.ToArray(), t.ToArray());
            EditorUtility.SetDirty(sprite);
        }

        public static object Rebuild(FoundryStageController stage, Geometry geometry)
        {
            var layout = stage.GetComponentInChildren<FoundryPlacedFrameLayout>(true);
            if (!layout || layout.SourceSprites == null || layout.SourceSprites.Length != 6) return null;
            var sprites = layout.SourceSprites;
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            var batches = Enumerable.Range(0, geometry.rooms).Select(_ => new Batch()).ToArray();
            var runs = new List<Run>();
            var faceRuns = new Dictionary<FaceKey, Run>();
            var faces = geometry.slices.ToDictionary(s => s.key);
            foreach (var group in geometry.slices.GroupBy(s => (s.key.side,
                axis: s.key.side < 2 ? s.key.y : s.key.x, gray: s.magnetic || s.key.side == 1)))
            {
                Run run = null;
                int previous = int.MinValue;
                foreach (var s in group.OrderBy(s => s.key.side < 2 ? s.key.x : s.key.y))
                {
                    int step = s.key.side < 2 ? s.key.x : s.key.y;
                    if (run == null || step != previous + 1)
                    {
                        run = new Run { side = s.key.side, gray = group.Key.gray,
                            a = s.a - s.inward * .015f, inward = s.inward };
                        runs.Add(run);
                    }
                    run.b = s.b - s.inward * .015f;
                    faceRuns.Add(s.key, run);
                    previous = step;
                }
            }
            var corners = new HashSet<(int, int, int, int)>();
            foreach (var s in geometry.slices)
            foreach (bool start in new[] { true, false })
            {
                bool horizontal = s.key.side < 2;
                int perpendicular = horizontal ? (start ? 2 : 3) : (start ? 0 : 1);
                var key = new FaceKey(s.key.x, s.key.y, perpendicular);
                bool convex = faces.TryGetValue(key, out var other);
                if (!convex)
                {
                    var offset = (horizontal ? Vector2Int.right : Vector2Int.up) * (start ? -1 : 1)
                        - Vector2Int.RoundToInt(s.inward);
                    key = new FaceKey(s.key.x + offset.x, s.key.y + offset.y,
                        horizontal ? (start ? 3 : 2) : (start ? 1 : 0));
                    if (!faces.TryGetValue(key, out other)) continue;
                }
                Vector2 p = (start ? s.a : s.b) - s.inward * .015f;
                Vector2 diagonal = (s.inward + other.inward) * (convex ? 1f : -1f);
                if (!corners.Add((Mathf.RoundToInt(p.x*2), Mathf.RoundToInt(p.y*2), (int)diagonal.x, (int)diagonal.y))) continue;
                var first = faceRuns[s.key]; var second = faceRuns[key];
                float scale = Mathf.Min(1f, first.Length / 1.5f, second.Length / 1.5f);
                int rotation = diagonal.x > 0 ? (diagonal.y < 0 ? 0 : 1) : (diagonal.y > 0 ? 2 : 3);
                var sprite = sprites[first.gray || second.gray ? 2 : 5];
                Vector2 anchor = convex ? new Vector2(0,120)/Ppu : new Vector2(100,20)/Ppu;
                var positions = sprite.vertices.Select(v => p + Rotate(v-anchor,rotation)*scale).ToArray();
                foreach (var run in new[] { first, second })
                {
                    bool atStart = Vector2.Distance(run.a, p) < .02f;
                    Vector2 away = run.Tangent * (atStart ? 1f : -1f);
                    float trim = positions.Max(v => Vector2.Dot(v-p, away));
                    if (atStart) run.trimStart = Mathf.Max(run.trimStart, trim);
                    else run.trimEnd = Mathf.Max(run.trimEnd, trim);
                }
                var uv = sprite.uv; var triangles = sprite.triangles;
                for (int i = 0; i < triangles.Length; i += 3)
                    Emit(new List<Vertex> { new(positions[triangles[i]],uv[triangles[i]]),
                        new(positions[triangles[i+1]],uv[triangles[i+1]]), new(positions[triangles[i+2]],uv[triangles[i+2]]) },
                        geometry.occupied, batches[Room(stage,p.x)]);
            }
            int strips = 0;
            foreach (var run in runs)
            {
                var sprite = sprites[(run.gray ? 0 : 3) + (run.side < 2 ? 0 : 1)];
                float length = run.Length - run.trimStart - run.trimEnd;
                for (float along = 0; along < length - .0001f; along += 144/Ppu)
                {
                    float take = Mathf.Min(144/Ppu, length-along);
                    Vector2 a = run.a + run.Tangent*(run.trimStart+along), b = a+run.Tangent*take;
                    Vector2 n = run.inward*(100/Ppu);
                    var points = new[] { a,b,b+n,a+n };
                    var sample = run.side < 2 ? new[] { new Vector2(0,100),new Vector2(take*Ppu,100),new Vector2(take*Ppu,0),Vector2.zero }
                        : new[] { Vector2.zero,new Vector2(0,take*Ppu),new Vector2(100,take*Ppu),new Vector2(100,0) };
                    var polygon = new List<Vertex>();
                    for (int i=0;i<4;i++) polygon.Add(new Vertex(points[i],
                        new Vector2((sprite.rect.x+sample[i].x)/sprite.texture.width,(sprite.rect.y+sample[i].y)/sprite.texture.height)));
                    Emit(polygon, geometry.occupied, batches[Room(stage,(a.x+b.x)*.5f)]);
                    strips++;
                }
            }
            var renderers = new MeshRenderer[geometry.rooms];
            for (int room = 0; room < geometry.rooms; room++)
            {
                string name = (room+1).ToString("00") + "구역 · 생성 원본 스프라이트";
                var child = layout.transform.Find(name);
                if (!child) { child = new GameObject(name).transform; child.SetParent(layout.transform,false); }
                var filter = child.GetComponent<MeshFilter>(); if (!filter) filter = child.gameObject.AddComponent<MeshFilter>();
                var renderer = child.GetComponent<MeshRenderer>(); if (!renderer) renderer = child.gameObject.AddComponent<MeshRenderer>();
                string path = Folder + "/Room" + (room+1).ToString("00") + "_FrameSprites.asset";
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (!mesh) { mesh = new Mesh { name = name }; AssetDatabase.CreateAsset(mesh,path); }
                else Undo.RegisterCompleteObjectUndo(mesh,"생성 프레임 연결 갱신");
                var batch = batches[room];
                mesh.Clear(false); mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(batch.vertices.Select(v => child.InverseTransformPoint(v)).ToList());
                mesh.SetUVs(0,batch.uv); mesh.SetTriangles(batch.indices,0); mesh.RecalculateBounds();
                filter.sharedMesh = mesh; renderer.sharedMaterial = material; renderer.sortingOrder = 6;
                renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off; renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderers[room] = renderer;
                EditorUtility.SetDirty(mesh); AssetDatabase.SaveAssetIfDirty(mesh);
                EditorUtility.SetDirty(filter); EditorUtility.SetDirty(renderer);
            }
            layout.RoomRenderers = renderers;
            EditorUtility.SetDirty(layout);
            return new { rooms = geometry.rooms, corners = corners.Count, straightSprites = strips };
        }

        private static int Room(FoundryStageController stage, float x)
        {
            int room = 0;
            for (int i=1;i<stage.routeRoomStartXs.Length;i++) if (x >= stage.routeRoomStartXs[i]) room = i;
            return room;
        }

        private static Vector2 Rotate(Vector2 v, int quarter) => quarter == 0 ? v : quarter == 1
            ? new Vector2(-v.y,v.x) : quarter == 2 ? -v : new Vector2(v.y,-v.x);

        // Clip native UV geometry to occupied cells so thin terrain never paints over traversable space.
        private static void Emit(List<Vertex> polygon, HashSet<Vector2Int> occupied, Batch batch)
        {
            int xmin=Mathf.FloorToInt(polygon.Min(v=>v.position.x)*2+.00001f), xmax=Mathf.FloorToInt(polygon.Max(v=>v.position.x)*2-.00001f);
            int ymin=Mathf.FloorToInt(polygon.Min(v=>v.position.y)*2+.00001f), ymax=Mathf.FloorToInt(polygon.Max(v=>v.position.y)*2-.00001f);
            for (int y=ymin;y<=ymax;y++) for(int x=xmin;x<=xmax;x++)
            {
                if (!occupied.Contains(new Vector2Int(x,y))) continue;
                var clipped = Clip(polygon,0,x*.5f,true);
                clipped=Clip(clipped,0,(x+1)*.5f,false);
                clipped=Clip(clipped,1,y*.5f,true);
                clipped=Clip(clipped,1,(y+1)*.5f,false);
                batch.Polygon(clipped);
            }
        }

        private static List<Vertex> Clip(List<Vertex> input, int axis, float value, bool greater)
        {
            var output=new List<Vertex>();
            if(input.Count==0) return output;
            var a=input[input.Count-1];
            bool insideA=greater ? a.position[axis]>=value-.00001f : a.position[axis]<=value+.00001f;
            foreach(var b in input)
            {
                bool insideB=greater ? b.position[axis]>=value-.00001f : b.position[axis]<=value+.00001f;
                if(insideA!=insideB)
                {
                    float t=(value-a.position[axis])/(b.position[axis]-a.position[axis]);
                    output.Add(new Vertex(Vector2.LerpUnclamped(a.position,b.position,t),Vector2.LerpUnclamped(a.uv,b.uv,t)));
                }
                if(insideB) output.Add(b);
                a=b; insideA=insideB;
            }
            return output;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int split=path.LastIndexOf('/');
            EnsureFolder(path.Substring(0,split));
            AssetDatabase.CreateFolder(path.Substring(0,split),path.Substring(split+1));
        }
    }
}
