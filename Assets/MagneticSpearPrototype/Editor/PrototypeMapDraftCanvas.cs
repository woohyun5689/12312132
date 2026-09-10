using System;
using System.Collections.Generic;
using System.Linq;
using MagneticSpearPrototype;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace MagneticSpearPrototypeEditor
{
    /// <summary>A 2D planning surface. Only plain draft data is edited; scene context is read-only.</summary>
    internal sealed class PrototypeMapDraftCanvas
    {
        private enum DragPart { None, Body, Destination, Switch, Pan }

        private struct ContextShape
        {
            internal Vector2 Position, Size;
            internal float Rotation;
            internal string Label;
        }

        private readonly List<ContextShape> context = new();
        private readonly List<Tilemap> roads = new();
        private Vector2 center = new(12f, 4f);
        private float zoom = 24f;
        private Vector2 viewportSize = new(640f, 360f);
        private DragPart dragPart;
        private string dragId;
        private Vector2 dragMouseStart, dragPosition, dragDestination, dragSwitch, dragCenter;
        private bool dragChanged;
        private int dragUndoGroup = -1;
        private int controlId;
        private int contextWorldId;
        private double contextReadTime;
        private GUIStyle labelStyle, smallStyle, overlayStyle;

        public Vector2 Center
        {
            get => center;
            set => center = IsFinite(value) ? value : Vector2.zero;
        }

        /// <summary>Pixels per Unity world unit.</summary>
        public float Zoom
        {
            get => zoom;
            set => zoom = float.IsNaN(value) || float.IsInfinity(value) ? 24f : Mathf.Clamp(value, 2f, 160f);
        }

        public void Frame(IEnumerable<PrototypeMapDraftItem> items)
        {
            var points = new List<Vector2>();
            foreach (var item in items ?? Enumerable.Empty<PrototypeMapDraftItem>())
            {
                if (item == null || !IsFinite(item.Position)) continue;
                var shape = DraftShape(item);
                points.AddRange(BoxCorners(shape.Position, shape.Size, shape.Rotation));
                points.Add(item.Position);
                if (item.FeatureId == "platform")
                    points.AddRange(BoxCorners(item.Destination, item.Size, item.Rotation));
                if (item.FeatureId == "door")
                    points.AddRange(BoxCorners(item.SwitchPosition, item.SwitchSize, item.SwitchRotation));
            }
            FramePoints(points);
        }

        /// <summary>Fits the existing scene reference without selecting or changing scene objects.</summary>
        public bool FrameSceneContext(PrototypeWorldAuthoring world)
        {
            RefreshContext(world, true);
            var points = new List<Vector2>();
            foreach (var shape in context)
                points.AddRange(BoxCorners(shape.Position, shape.Size, shape.Rotation));
            foreach (var map in roads)
            {
                if (map == null || map.GetUsedTilesCount() == 0) continue;
                var bounds = map.localBounds;
                var scale = map.transform.lossyScale;
                var size = new Vector2(Mathf.Abs(bounds.size.x * scale.x), Mathf.Abs(bounds.size.y * scale.y));
                points.AddRange(BoxCorners(map.transform.TransformPoint(bounds.center), size, map.transform.eulerAngles.z));
            }
            return FramePoints(points);
        }

        /// <summary>Shows the player's starting area in this planning surface only.</summary>
        public bool FocusPlayer(PrototypeWorldAuthoring world)
        {
            if (world == null) return false;
            var player = world.GetComponentsInChildren<PrototypeSpawnAuthoring>(true)
                .FirstOrDefault(spawn => spawn != null && spawn.gameObject.activeInHierarchy && spawn.Kind == PrototypeSpawnKind.Player);
            if (player == null || !IsFinite(player.Position)) return false;
            Center = player.Position + new Vector2(5f, 3f);
            Zoom = 28f;
            return true;
        }

        private bool FramePoints(List<Vector2> points)
        {
            points.RemoveAll(p => !IsFinite(p));
            if (points.Count == 0) return false;
            var min = new Vector2(points.Min(p => p.x), points.Min(p => p.y));
            var max = new Vector2(points.Max(p => p.x), points.Max(p => p.y));
            Center = (min + max) * 0.5f;
            var span = max - min + new Vector2(6f, 5f);
            Zoom = Mathf.Min(Mathf.Max(100f, viewportSize.x - 40f) / span.x,
                Mathf.Max(80f, viewportSize.y - 58f) / span.y);
            return true;
        }

        public void Draw(Rect rect, IReadOnlyList<PrototypeMapDraftItem> items,
            PrototypeWorldAuthoring world, string selectedId, bool snap, float cellSize,
            Action<string> onSelect, Action onChanged, Action<Vector2> onPlace = null,
            string placementLabel = null, PrototypeMapDraftItem placementPreview = null,
            bool editable = true, Action onCancelPlacement = null, Action onWillChange = null)
        {
            if (rect.width < 1f || rect.height < 1f) return;
            items ??= Array.Empty<PrototypeMapDraftItem>();
            viewportSize = rect.size;
            controlId = GUIUtility.GetControlID("PrototypeMapDraftCanvas".GetHashCode(), FocusType.Passive, rect);
            EnsureStyles();
            var evt = Event.current;
            var localMouse = evt.mousePosition - rect.position;
            bool placing = editable && onPlace != null;
            bool hovering = rect.Contains(evt.mousePosition) && localMouse.y > 25f && localMouse.y < rect.height - 25f;
            var cursorWorld = snap ? SnapToGrid(ToWorld(localMouse), cellSize) : ToWorld(localMouse);
            if (placing && hovering) EditorGUIUtility.AddCursorRect(rect, MouseCursor.ArrowPlus);
            HandleInput(rect, localMouse, items, selectedId, snap, cellSize, onSelect, onChanged,
                editable, onPlace, onCancelPlacement, onWillChange);
            if (evt.type != EventType.Repaint) return;
            RefreshContext(world);

            GUI.BeginGroup(rect);
            var localRect = new Rect(Vector2.zero, rect.size);
            EditorGUI.DrawRect(localRect, new Color(0.073f, 0.09f, 0.115f));
            Handles.BeginGUI();
            var previousColor = Handles.color;
            try
            {
                DrawGrid(cellSize);
                DrawSceneContext();
                foreach (var item in items)
                    if (item != null && item.Id != selectedId) DrawItem(item, false);
                var selected = items.FirstOrDefault(i => i != null && i.Id == selectedId);
                if (selected != null) DrawItem(selected, true);
                if (placing && hovering && dragPart == DragPart.None)
                    DrawPlacementPreview(cursorWorld, placementPreview);
            }
            finally
            {
                Handles.color = previousColor;
                Handles.EndGUI();
            }

            EditorGUI.DrawRect(new Rect(0f, 0f, rect.width, 25f), new Color(0.04f, 0.055f, 0.08f, 0.94f));
            GUI.Label(new Rect(9f, 4f, rect.width - 18f, 19f),
                "맵 만들기  ·  회색: 현재 맵  /  색상: 도우미에서 놓은 기능", overlayStyle);
            EditorGUI.DrawRect(new Rect(0f, rect.height - 25f, rect.width, 25f), new Color(0.04f, 0.055f, 0.08f, 0.94f));
            var cursor = placing ? cursorWorld : ToWorld(localMouse);
            var status = dragPart == DragPart.Destination ? "발판 도착점 이동 중" :
                dragPart == DragPart.Switch ? "창 스위치 이동 중" :
                placing ? "클릭: 여기에 놓기  ·  휠: 확대  ·  우클릭 드래그: 화면 이동" :
                editable ? "드래그: 위치 바꾸기  ·  휠: 확대  ·  우클릭 드래그: 화면 이동" :
                "보기 전용  ·  휠: 확대  ·  우클릭 드래그: 화면 이동";
            GUI.Label(new Rect(9f, rect.height - 22f, Mathf.Max(0f, rect.width - 145f), 20f), status, overlayStyle);
            GUI.Label(new Rect(rect.width - 136f, rect.height - 22f, 130f, 20f),
                $"X {cursor.x:0.0}  Y {cursor.y:0.0}", overlayStyle);
            if (placing && hovering && dragPart == DragPart.None)
                DrawPlacementHint(localMouse, placementLabel, onCancelPlacement != null);
            if (items.Count == 0 && !placing)
                GUI.Label(new Rect(20f, rect.height * 0.5f - 30f, rect.width - 40f, 64f),
                    "놓고 싶은 기능을 고르고, 맵에서 원하는 곳을 클릭하세요.\n'씬에 적용'을 누르면 실제 맵에도 나타납니다.", overlayStyle);
            GUI.EndGroup();
        }

        private void HandleInput(Rect rect, Vector2 mouse, IReadOnlyList<PrototypeMapDraftItem> items,
            string selectedId, bool snap, float cellSize, Action<string> onSelect, Action onChanged,
            bool editable, Action<Vector2> onPlace, Action onCancelPlacement, Action onWillChange)
        {
            var evt = Event.current;
            if ((!editable || !GUI.enabled) && dragPart != DragPart.None && dragPart != DragPart.Pan)
            {
                // Keep the already-authorized position, but never mutate draft data after editing is locked.
                bool notify = dragChanged;
                EndDrag();
                if (notify) onChanged?.Invoke();
                GUI.changed = true;
                return;
            }
            bool inside = rect.Contains(evt.mousePosition) && mouse.y > 25f && mouse.y < rect.height - 25f;
            bool placing = editable && onPlace != null;
            if (placing && dragPart == DragPart.None && evt.type == EventType.KeyDown &&
                evt.keyCode == KeyCode.Escape && onCancelPlacement != null)
            {
                onCancelPlacement.Invoke();
                GUI.changed = true;
                evt.Use();
                return;
            }
            if (placing && inside && evt.type == EventType.MouseMove)
                GUI.changed = true;
            if (evt.type == EventType.ScrollWheel && inside)
            {
                var before = ToWorld(mouse);
                Zoom *= Mathf.Pow(1.13f, -evt.delta.y);
                Center += before - ToWorld(mouse);
                GUI.changed = true;
                evt.Use();
                return;
            }
            if (evt.type == EventType.MouseDown && inside && GUI.enabled && dragPart == DragPart.None)
            {
                if (evt.button == 1 || evt.button == 2)
                {
                    dragPart = DragPart.Pan;
                    dragCenter = Center;
                }
                else if (evt.button == 0)
                {
                    if (placing)
                    {
                        var position = ToWorld(mouse);
                        if (snap) position = SnapToGrid(position, cellSize);
                        GUIUtility.keyboardControl = 0;
                        onPlace.Invoke(position);
                        GUI.changed = true;
                        evt.Use();
                        return;
                    }
                    var selected = items.FirstOrDefault(i => i != null && i.Id == selectedId);
                    var hit = HitItem(items, selected, mouse, out var part);
                    if (hit == null)
                    {
                        onSelect?.Invoke(null);
                        GUI.changed = true;
                        evt.Use();
                        return;
                    }
                    onSelect?.Invoke(hit.Id);
                    if (!editable)
                    {
                        GUI.changed = true;
                        evt.Use();
                        return;
                    }
                    dragId = hit.Id;
                    dragPart = part;
                    dragPosition = hit.Position;
                    dragDestination = hit.Destination;
                    dragSwitch = hit.SwitchPosition;
                }
                else return;
                dragMouseStart = mouse;
                dragChanged = false;
                GUIUtility.hotControl = controlId;
                GUIUtility.keyboardControl = 0;
                evt.Use();
                return;
            }
            if (GUIUtility.hotControl != controlId || dragPart == DragPart.None) return;
            if (evt.type == EventType.MouseDrag)
            {
                var delta = new Vector2(mouse.x - dragMouseStart.x, dragMouseStart.y - mouse.y) / zoom;
                if (dragPart == DragPart.Pan) Center = dragCenter - delta;
                else
                {
                    var item = items.FirstOrDefault(i => i != null && i.Id == dragId);
                    if (item != null)
                    {
                        Vector2 Snap(Vector2 value) => snap ? SnapToGrid(value, cellSize) : value;
                        if (dragPart == DragPart.Body)
                        {
                            var position = Snap(dragPosition + delta);
                            var offset = position - dragPosition;
                            var destination = dragDestination + offset;
                            var switchPosition = dragSwitch + offset;
                            if (item.Position != position || item.Destination != destination || item.SwitchPosition != switchPosition)
                            {
                                RecordDraftMutation(onWillChange);
                                dragChanged = true;
                                item.Position = position;
                                item.Destination = destination;
                                item.SwitchPosition = switchPosition;
                            }
                        }
                        else if (dragPart == DragPart.Destination)
                        {
                            var destination = Snap(dragDestination + delta);
                            if (item.Destination != destination)
                            {
                                RecordDraftMutation(onWillChange);
                                dragChanged = true;
                                item.Destination = destination;
                            }
                        }
                        else if (dragPart == DragPart.Switch)
                        {
                            var position = Snap(dragSwitch + delta);
                            if (item.SwitchPosition != position)
                            {
                                RecordDraftMutation(onWillChange);
                                dragChanged = true;
                                item.SwitchPosition = position;
                            }
                        }
                    }
                }
                GUI.changed = true;
                evt.Use();
            }
            else if (evt.rawType == EventType.MouseUp)
            {
                bool notify = dragChanged;
                EndDrag();
                if (notify) onChanged?.Invoke();
                GUI.changed = true;
                evt.Use();
            }
            else if (evt.type == EventType.KeyDown && evt.keyCode == KeyCode.Escape)
            {
                bool notify = dragChanged;
                if (dragPart == DragPart.Pan) Center = dragCenter;
                else
                {
                    var item = items.FirstOrDefault(i => i != null && i.Id == dragId);
                    if (item != null && (item.Position != dragPosition || item.Destination != dragDestination || item.SwitchPosition != dragSwitch))
                    {
                        RecordDraftMutation(onWillChange);
                        item.Position = dragPosition;
                        item.Destination = dragDestination;
                        item.SwitchPosition = dragSwitch;
                    }
                }
                EndDrag();
                if (notify) onChanged?.Invoke();
                GUI.changed = true;
                evt.Use();
            }
        }

        private void RecordDraftMutation(Action onWillChange)
        {
            if (onWillChange == null) return;
            if (dragUndoGroup < 0)
            {
                Undo.IncrementCurrentGroup();
                dragUndoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("도우미 배치 위치 이동");
            }
            // RecordObject must run on each frame before that frame's mutation, not only on MouseDown.
            onWillChange.Invoke();
        }

        private void EndDrag()
        {
            if (GUIUtility.hotControl == controlId) GUIUtility.hotControl = 0;
            if (dragUndoGroup >= 0)
            {
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(dragUndoGroup);
                Undo.IncrementCurrentGroup();
                dragUndoGroup = -1;
            }
            dragPart = DragPart.None;
            dragId = null;
            dragChanged = false;
        }

        private PrototypeMapDraftItem HitItem(IReadOnlyList<PrototypeMapDraftItem> items,
            PrototypeMapDraftItem selected, Vector2 mouse, out DragPart part)
        {
            part = DragPart.Body;
            if (selected != null)
            {
                if (selected.FeatureId == "platform" && Vector2.Distance(ToScreen(selected.Destination), mouse) < 12f)
                { part = DragPart.Destination; return selected; }
                if (selected.FeatureId == "door" && HitBox(mouse, selected.SwitchPosition, selected.SwitchSize, selected.SwitchRotation))
                { part = DragPart.Switch; return selected; }
                var selectedShape = DraftShape(selected);
                if (HitBox(mouse, selectedShape.Position, selectedShape.Size, selectedShape.Rotation)) return selected;
            }
            for (int i = items.Count - 1; i >= 0; --i)
            {
                var item = items[i];
                if (item == null) continue;
                var shape = DraftShape(item);
                if (HitBox(mouse, shape.Position, shape.Size, shape.Rotation)) return item;
                if (item.FeatureId == "platform" && Vector2.Distance(ToScreen(item.Destination), mouse) < 12f)
                { part = DragPart.Destination; return item; }
                if (item.FeatureId == "door" && HitBox(mouse, item.SwitchPosition, item.SwitchSize, item.SwitchRotation))
                { part = DragPart.Switch; return item; }
            }
            return null;
        }

        private bool HitBox(Vector2 mouse, Vector2 position, Vector2 size, float angle)
        {
            if (!IsFinite(mouse) || !IsFinite(position)) return false;
            var offset = ToWorld(mouse) - position;
            var local = Rotate(offset, -angle);
            var half = SafeSize(size) * 0.5f;
            return Mathf.Abs(local.x) <= Mathf.Max(half.x, 8f / zoom) &&
                Mathf.Abs(local.y) <= Mathf.Max(half.y, 8f / zoom);
        }

        private void DrawGrid(float cellSize)
        {
            float step = SafeCell(cellSize);
            while (step * zoom < 16f) step *= 2f;
            var min = ToWorld(new Vector2(0f, viewportSize.y));
            var max = ToWorld(new Vector2(viewportSize.x, 0f));
            var minor = new Color(0.14f, 0.175f, 0.22f);
            var major = new Color(0.2f, 0.25f, 0.31f);
            int firstX = Mathf.FloorToInt(min.x / step), lastX = Mathf.CeilToInt(max.x / step);
            int firstY = Mathf.FloorToInt(min.y / step), lastY = Mathf.CeilToInt(max.y / step);
            for (int i = firstX; i <= lastX && i - firstX < 1000; ++i)
            {
                float x = ToScreen(new Vector2(i * step, 0f)).x;
                DrawLine(new Vector2(x, 0f), new Vector2(x, viewportSize.y), i % 5 == 0 ? major : minor);
                if (i % 5 == 0) GUI.Label(new Rect(x + 3f, viewportSize.y - 44f, 60f, 18f), (i * step).ToString("0.#"), smallStyle);
            }
            for (int i = firstY; i <= lastY && i - firstY < 1000; ++i)
            {
                float y = ToScreen(new Vector2(0f, i * step)).y;
                DrawLine(new Vector2(0f, y), new Vector2(viewportSize.x, y), i % 5 == 0 ? major : minor);
                if (i % 5 == 0) GUI.Label(new Rect(5f, y + 2f, 60f, 18f), (i * step).ToString("0.#"), smallStyle);
            }
            var origin = ToScreen(Vector2.zero);
            DrawLine(new Vector2(origin.x, 0f), new Vector2(origin.x, viewportSize.y), new Color(0.32f, 0.53f, 0.39f));
            DrawLine(new Vector2(0f, origin.y), new Vector2(viewportSize.x, origin.y), new Color(0.58f, 0.35f, 0.32f));
        }

        private void RefreshContext(PrototypeWorldAuthoring world, bool force = false)
        {
            int id = world != null ? world.GetInstanceID() : 0;
            if (!force && contextWorldId == id && EditorApplication.timeSinceStartup - contextReadTime < 0.8d) return;
            contextWorldId = id;
            contextReadTime = EditorApplication.timeSinceStartup;
            context.Clear();
            roads.Clear();
            if (world == null) return;
            // Use component reads, not world.Pieces/Spawns: those getters refresh serialized arrays.
            foreach (var piece in world.GetComponentsInChildren<PrototypeLevelPieceAuthoring>(true))
            {
                if (piece == null || !piece.gameObject.activeInHierarchy) continue;
                context.Add(new ContextShape { Position = piece.WorldPosition, Size = piece.WorldSize,
                    Rotation = piece.transform.eulerAngles.z,
                    Label = PrototypeMapFeatureFactory.IsDynamic(piece.Kind) ? piece.name : null });
            }
            foreach (var spawn in world.GetComponentsInChildren<PrototypeSpawnAuthoring>(true))
            {
                if (spawn == null || !spawn.gameObject.activeInHierarchy) continue;
                var shape = FeatureShape(SpawnFeatureId(spawn.Kind), spawn.EnemyType, spawn.Position, spawn.AreaSize, 0f);
                shape.Label = spawn.name;
                context.Add(shape);
            }
            foreach (var root in world.gameObject.scene.GetRootGameObjects())
                foreach (var map in root.GetComponentsInChildren<Tilemap>(true))
                    if (map != null && map.gameObject.activeInHierarchy && map.name == PrototypeBuildPipeline.RoadVisualTilemapName)
                        roads.Add(map);
        }

        private void DrawSceneContext()
        {
            var outline = new Color(0.47f, 0.51f, 0.57f, 0.5f);
            var fill = new Color(0.3f, 0.34f, 0.4f, 0.13f);
            foreach (var shape in context)
            {
                DrawBox(shape.Position, shape.Size, shape.Rotation, outline, fill, 1f);
                if (zoom >= 10f && !string.IsNullOrEmpty(shape.Label))
                    DrawLabel(shape.Position, shape.Size, "씬 · " + shape.Label, new Color(0.58f, 0.61f, 0.66f), false);
            }
            foreach (var map in roads)
            {
                if (map == null) continue;
                var bounds = map.localBounds;
                var worldCenter = map.transform.TransformPoint(bounds.center);
                var scale = map.transform.lossyScale;
                var size = new Vector2(Mathf.Abs(bounds.size.x * scale.x), Mathf.Abs(bounds.size.y * scale.y));
                DrawBox(worldCenter, size, map.transform.eulerAngles.z, outline, Color.clear, 1f);
                // Sample visible cells only. A cap keeps zoomed-out large maps responsive.
                var bottomLeft = map.WorldToCell(ToWorld(new Vector2(0f, viewportSize.y)));
                var topRight = map.WorldToCell(ToWorld(new Vector2(viewportSize.x, 0f)));
                var cellBounds = map.cellBounds;
                int x0 = Mathf.Max(cellBounds.xMin, Mathf.Min(bottomLeft.x, topRight.x) - 1);
                int x1 = Mathf.Min(cellBounds.xMax, Mathf.Max(bottomLeft.x, topRight.x) + 2);
                int y0 = Mathf.Max(cellBounds.yMin, Mathf.Min(bottomLeft.y, topRight.y) - 1);
                int y1 = Mathf.Min(cellBounds.yMax, Mathf.Max(bottomLeft.y, topRight.y) + 2);
                long count = Math.Max(0L, (long)x1 - x0) * Math.Max(0L, (long)y1 - y0);
                if (count > 6000L) continue;
                var cellSize = new Vector2(Mathf.Abs(map.cellSize.x * scale.x), Mathf.Abs(map.cellSize.y * scale.y));
                for (int x = x0; x < x1; ++x)
                    for (int y = y0; y < y1; ++y)
                    {
                        var cell = new Vector3Int(x, y, cellBounds.zMin);
                        if (!map.HasTile(cell)) continue;
                        DrawBox(map.GetCellCenterWorld(cell), cellSize, map.transform.eulerAngles.z,
                            Color.clear, new Color(0.4f, 0.44f, 0.5f, 0.3f), 1f);
                    }
            }
        }

        private void DrawItem(PrototypeMapDraftItem item, bool selected)
        {
            if (!IsFinite(item.Position)) return;
            var color = FeatureColor(item.FeatureId);
            if (!item.Enabled) color = new Color(0.52f, 0.55f, 0.59f);
            if (item.FeatureId == "platform")
            {
                DrawArrow(item.Position, item.Destination, new Color(color.r, color.g, color.b, selected ? 0.95f : 0.5f));
                DrawBox(item.Destination, item.Size, item.Rotation, new Color(color.r, color.g, color.b, 0.5f), Color.clear, 1f);
                DrawHandle(item.Destination, color, selected);
                if (selected) DrawLabel(item.Destination, Vector2.zero, "도착점 · 드래그", color, true);
            }
            if (item.FeatureId == "door")
            {
                var switchColor = item.SwitchEnabled ? new Color(1f, 0.79f, 0.28f) : new Color(0.52f, 0.55f, 0.59f);
                DrawArrow(item.SwitchPosition, item.Position, new Color(switchColor.r, switchColor.g, switchColor.b, selected ? 0.9f : 0.45f));
                DrawBox(item.SwitchPosition, item.SwitchSize, item.SwitchRotation, switchColor,
                    new Color(switchColor.r, switchColor.g, switchColor.b, 0.2f), selected ? 2f : 1f);
                DrawHandle(item.SwitchPosition, switchColor, selected);
                if (selected) DrawLabel(item.SwitchPosition, item.SwitchSize,
                    (item.SwitchEnabled ? "" : "[꺼짐] ") + "창 스위치 · 드래그", switchColor, true);
            }
            var shape = DraftShape(item);
            DrawBox(shape.Position, shape.Size, shape.Rotation, selected ? Color.white : color,
                new Color(color.r, color.g, color.b, selected ? 0.35f : 0.22f), selected ? 2.5f : 1.5f);
            var point = ToScreen(item.Position);
            DrawLine(point + Vector2.left * 4f, point + Vector2.right * 4f, color, 2f);
            DrawLine(point + Vector2.up * 4f, point + Vector2.down * 4f, color, 2f);
            var label = string.IsNullOrWhiteSpace(item.Name) ? FeatureLabel(item.FeatureId) : item.Name;
            label = (item.Enabled ? "" : "[꺼짐] ") + (item.IsExisting ? "[수정] " : "[신규] ") + label;
            DrawLabel(shape.Position, shape.Size, label, color, selected);
        }

        private void DrawPlacementPreview(Vector2 position, PrototypeMapDraftItem preview)
        {
            var color = preview != null ? FeatureColor(preview.FeatureId) : new Color(0.45f, 0.95f, 0.72f);
            var fill = new Color(color.r, color.g, color.b, 0.25f);
            if (preview != null)
            {
                var shape = DraftShape(preview);
                var offset = position - preview.Position;
                DrawBox(shape.Position + offset, shape.Size, shape.Rotation, color, fill, 2f);
                if (preview.FeatureId == "platform")
                {
                    DrawArrow(position, preview.Destination + offset, color);
                    DrawBox(preview.Destination + offset, preview.Size, preview.Rotation,
                        new Color(color.r, color.g, color.b, 0.6f), Color.clear, 1f);
                }
                if (preview.FeatureId == "door")
                {
                    var switchColor = new Color(1f, 0.79f, 0.28f, 0.8f);
                    DrawArrow(preview.SwitchPosition + offset, position, switchColor);
                    DrawBox(preview.SwitchPosition + offset, preview.SwitchSize, preview.SwitchRotation,
                        switchColor, new Color(switchColor.r, switchColor.g, switchColor.b, 0.18f), 1f);
                }
            }
            else DrawBox(position, Vector2.one, 0f, color, fill, 2f);
            var point = ToScreen(position);
            DrawLine(point + Vector2.left * 9f, point + Vector2.right * 9f, color, 2f);
            DrawLine(point + Vector2.up * 9f, point + Vector2.down * 9f, color, 2f);
            DrawHandle(position, color, false);
        }

        private void DrawPlacementHint(Vector2 mouse, string placementLabel, bool canCancel)
        {
            var label = string.IsNullOrWhiteSpace(placementLabel) ? "선택한 기능" : placementLabel;
            string hint = label + "\n클릭해서 놓기" + (canCancel ? "  ·  Esc: 그만 놓기" : "");
            float width = Mathf.Min(260f, Mathf.Max(20f, viewportSize.x - 16f));
            float height = 43f;
            var rect = new Rect(Mathf.Clamp(mouse.x + 18f, 8f, Mathf.Max(8f, viewportSize.x - width - 8f)),
                Mathf.Clamp(mouse.y + 18f, 29f, Mathf.Max(29f, viewportSize.y - height - 29f)), width, height);
            EditorGUI.DrawRect(rect, new Color(0.045f, 0.09f, 0.075f, 0.97f));
            GUI.Label(new Rect(rect.x + 8f, rect.y + 4f, rect.width - 16f, rect.height - 8f), hint, overlayStyle);
        }

        private void DrawBox(Vector2 position, Vector2 size, float rotation, Color outline, Color fill, float width)
        {
            if (!IsFinite(position)) return;
            var half = SafeSize(size) * 0.5f;
            var vertices = new[] {
                (Vector3)ToScreen(position + Rotate(new Vector2(-half.x, -half.y), rotation)),
                (Vector3)ToScreen(position + Rotate(new Vector2(-half.x, half.y), rotation)),
                (Vector3)ToScreen(position + Rotate(new Vector2(half.x, half.y), rotation)),
                (Vector3)ToScreen(position + Rotate(new Vector2(half.x, -half.y), rotation))
            };
            if (vertices.All(v => v.x < -2f) || vertices.All(v => v.x > viewportSize.x + 2f) ||
                vertices.All(v => v.y < -2f) || vertices.All(v => v.y > viewportSize.y + 2f)) return;
            if (fill.a > 0f) { Handles.color = fill; Handles.DrawAAConvexPolygon(vertices); }
            if (outline.a > 0f)
            {
                Handles.color = outline;
                Handles.DrawAAPolyLine(width, vertices[0], vertices[1], vertices[2], vertices[3], vertices[0]);
            }
        }

        private void DrawHandle(Vector2 position, Color color, bool selected)
        {
            if (!IsFinite(position)) return;
            var point = ToScreen(position);
            float radius = selected ? 6f : 4f;
            var diamond = new[] { (Vector3)(point + Vector2.up * radius), (Vector3)(point + Vector2.right * radius),
                (Vector3)(point + Vector2.down * radius), (Vector3)(point + Vector2.left * radius) };
            Handles.color = color;
            Handles.DrawAAConvexPolygon(diamond);
        }

        private void DrawArrow(Vector2 start, Vector2 end, Color color)
        {
            if (!IsFinite(start) || !IsFinite(end)) return;
            var a = ToScreen(start);
            var b = ToScreen(end);
            DrawLine(a, b, color, 1.5f);
            if ((b - a).sqrMagnitude < 64f) return;
            var direction = (b - a).normalized;
            var side = new Vector2(-direction.y, direction.x);
            DrawLine(b, b - direction * 9f + side * 4f, color, 1.5f);
            DrawLine(b, b - direction * 9f - side * 4f, color, 1.5f);
        }

        private void DrawLabel(Vector2 position, Vector2 size, string label, Color color, bool selected)
        {
            if (!IsFinite(position)) return;
            var point = ToScreen(position);
            if (point.x < -180f || point.x > viewportSize.x + 180f || point.y < -60f || point.y > viewportSize.y + 60f) return;
            labelStyle.normal.textColor = color;
            labelStyle.fontStyle = selected ? FontStyle.Bold : FontStyle.Normal;
            var content = new GUIContent(label);
            float width = Mathf.Clamp(labelStyle.CalcSize(content).x + 10f, 38f, 260f);
            var rect = new Rect(point.x - width * 0.5f, point.y + Mathf.Max(8f, SafeSize(size).y * zoom * 0.5f) + 3f, width, 20f);
            EditorGUI.DrawRect(rect, new Color(0.06f, 0.075f, 0.1f, selected ? 0.97f : 0.82f));
            GUI.Label(rect, content, labelStyle);
        }

        private static void DrawLine(Vector2 from, Vector2 to, Color color, float width = 1f)
        {
            Handles.color = color;
            Handles.DrawAAPolyLine(width, (Vector3)from, (Vector3)to);
        }

        private void EnsureStyles()
        {
            if (labelStyle != null) return;
            labelStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip };
            smallStyle = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = new Color(0.43f, 0.49f, 0.57f) } };
            overlayStyle = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = new Color(0.78f, 0.84f, 0.91f) }, wordWrap = true };
        }

        private Vector2 ToScreen(Vector2 point) => new(viewportSize.x * 0.5f + (point.x - center.x) * zoom,
            viewportSize.y * 0.5f - (point.y - center.y) * zoom);

        private Vector2 ToWorld(Vector2 point) => center + new Vector2(point.x - viewportSize.x * 0.5f,
            viewportSize.y * 0.5f - point.y) / zoom;

        private static ContextShape DraftShape(PrototypeMapDraftItem item) =>
            FeatureShape(item.FeatureId, item.EnemyType, item.Position, item.Size, item.Rotation);

        // These bounds mirror PrototypeWorldBootstrap's runtime collider geometry.
        // Spawn AreaSize is used by tutorials only; editing it cannot resize a character or checkpoint.
        private static ContextShape FeatureShape(string id, EnemyArchetype enemy,
            Vector2 position, Vector2 authoredSize, float rotation)
        {
            var size = SafeSize(authoredSize);
            var offset = Vector2.zero;
            switch (id)
            {
                case "player":
                    size = new Vector2(0.72f, 1.75f);
                    offset.y = size.y * 0.5f;
                    break;
                case "boss":
                    size = new Vector2(2.25f, 3.7f);
                    offset.y = size.y * 0.5f;
                    break;
                case "swarm":
                case "guard":
                case "crusher":
                case "enemy":
                    size = enemy switch
                    {
                        EnemyArchetype.IronShardSwarm => new Vector2(0.9f, 0.7f),
                        EnemyArchetype.MagnetizedGuard => new Vector2(1.05f, 1.55f),
                        EnemyArchetype.ArmoredCrusher => new Vector2(1.35f, 2f),
                        _ => Vector2.one
                    };
                    offset.y = size.y * 0.5f;
                    break;
                case "checkpoint":
                    size = new Vector2(1.35f, 3.2f);
                    offset.y = 1.35f;
                    break;
                case "core":
                    size = new Vector2(1.05f, 1.05f);
                    break;
            }
            return new ContextShape { Position = position + offset, Size = size,
                Rotation = id is "platform" or "door" ? rotation : 0f };
        }

        private static string SpawnFeatureId(PrototypeSpawnKind kind) => kind switch
        {
            PrototypeSpawnKind.Player => "player",
            PrototypeSpawnKind.Enemy => "enemy",
            PrototypeSpawnKind.Boss => "boss",
            PrototypeSpawnKind.RecordCore => "core",
            PrototypeSpawnKind.Checkpoint => "checkpoint",
            PrototypeSpawnKind.Tutorial => "tutorial",
            PrototypeSpawnKind.CameraStart => "camera",
            _ => ""
        };

        private static IEnumerable<Vector2> BoxCorners(Vector2 position, Vector2 size, float rotation)
        {
            var half = SafeSize(size) * 0.5f;
            yield return position + Rotate(new Vector2(-half.x, -half.y), rotation);
            yield return position + Rotate(new Vector2(-half.x, half.y), rotation);
            yield return position + Rotate(new Vector2(half.x, half.y), rotation);
            yield return position + Rotate(new Vector2(half.x, -half.y), rotation);
        }

        private static Vector2 Rotate(Vector2 value, float angle)
        {
            if (float.IsNaN(angle) || float.IsInfinity(angle)) angle = 0f;
            float radians = angle * Mathf.Deg2Rad, c = Mathf.Cos(radians), s = Mathf.Sin(radians);
            return new Vector2(value.x * c - value.y * s, value.x * s + value.y * c);
        }

        private static Vector2 SafeSize(Vector2 size) => IsFinite(size)
            ? new Vector2(Mathf.Max(0.05f, Mathf.Abs(size.x)), Mathf.Max(0.05f, Mathf.Abs(size.y))) : Vector2.one;

        private static float SafeCell(float size) => float.IsNaN(size) || float.IsInfinity(size) || size <= 0f ? 0.5f : Mathf.Max(0.01f, size);

        private static Vector2 SnapToGrid(Vector2 value, float cellSize)
        {
            float size = SafeCell(cellSize);
            return new Vector2(Mathf.Round(value.x / size) * size, Mathf.Round(value.y / size) * size);
        }

        private static bool IsFinite(Vector2 value) => !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y);

        private static string FeatureLabel(string id) => PrototypeMapFeatureFactory.Features.FirstOrDefault(f => f.Id == id)?.Label ?? id;

        private static Color FeatureColor(string id) => id switch
        {
            "checkpoint" => new Color(1f, 0.8f, 0.28f),
            "tutorial" => new Color(0.44f, 0.78f, 1f),
            "platform" => new Color(0.27f, 0.8f, 1f),
            "door" => new Color(1f, 0.53f, 0.28f),
            "boss" => new Color(1f, 0.34f, 0.77f),
            "core" => new Color(0.4f, 1f, 0.72f),
            "player" => new Color(0.4f, 1f, 0.6f),
            "camera" => new Color(0.75f, 0.72f, 1f),
            _ => new Color(1f, 0.4f, 0.39f)
        };
    }
}
