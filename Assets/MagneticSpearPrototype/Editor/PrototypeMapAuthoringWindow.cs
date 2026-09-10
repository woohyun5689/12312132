using System;
using System.Collections.Generic;
using System.Linq;
using MagneticSpearPrototype;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototypeEditor
{
    /// <summary>Draft placement stays in editor-local data until the explicit Apply action.</summary>
    public sealed partial class PrototypeMapAuthoringWindow : EditorWindow
    {
        internal const string GuidePath = "Assets/MagneticSpearPrototype/맵제작_사용가이드.md";
        private const string RulePath = "Assets/MagneticSpearPrototype/Data/Tiles/CompactRoad/KoreanCompactRoad_RuleTile.asset";
        private Vector2 scroll;
        private Vector2 placement;
        private bool snap = true;
        private int tab;
        private string notice;
        private string filter = "";
        [SerializeField] private string selectedDraftId;
        private Vector2 paletteScroll, draftListScroll, propertyScroll;
        private PrototypeMapDraftCanvas draftCanvas;
        private PrototypeMapDraftStore draftStore;
        private readonly string[] tabs = { "배치안 편집", "타일과 배경", "씬 배치 점검" };

        [MenuItem("Tools/자기창/맵 제작 도우미", priority = 0)]
        public static void ShowWindow()
        {
            var window = GetWindow<PrototypeMapAuthoringWindow>();
            window.titleContent = new GUIContent("맵 제작 도우미");
            window.minSize = new Vector2(960f, 720f);
            window.tab = 0;
            window.easyMode = true;
            window.easyStep = 0;
            window.armedFeature = null;
            window.notice = null;
            var main = EditorGUIUtility.GetMainWindowPosition();
            window.position = new Rect(main.x + Mathf.Max(20f, (main.width - 1140f) * 0.5f),
                main.y + 70f, 1140f, Mathf.Clamp(main.height - 120f, 720f, 840f));
            window.Show();
            window.Focus();
        }

        [CliCommand("prototype_open_map_authoring", "Open the Korean map feature placement and help window without changing the scene.", Tags = new[] { "scene", "authoring" })]
        public static object OpenFromCli()
        {
            ShowWindow();
            var window = Resources.FindObjectsOfTypeAll<PrototypeMapAuthoringWindow>().First();
            return new { opened = true, menu = "Tools/자기창/맵 제작 도우미", position = window.position.ToString(), focused = window.hasFocus };
        }

        private void OnEnable()
        {
            draftStore = PrototypeMapDraftStore.instance;
            draftCanvas = new PrototypeMapDraftCanvas();
            wantsMouseMove = true;
            armedFeature = null;
            easyErrors = null;
            Selection.selectionChanged += Repaint;
            EditorApplication.hierarchyChanged += Repaint;
            Undo.undoRedoPerformed += OnDraftUndoRedo;
            if (draftStore.Items.Count > 0) draftCanvas.Frame(draftStore.Items);
            else draftCanvas.FocusPlayer(CurrentWorld());
        }

        private void OnDisable()
        {
            Selection.selectionChanged -= Repaint;
            EditorApplication.hierarchyChanged -= Repaint;
            Undo.undoRedoPerformed -= OnDraftUndoRedo;
            if (draftStore != null && draftStore.Items.Count > 0) draftStore.SaveDraft();
        }

        private void OnDraftUndoRedo() { if (draftStore != null) draftStore.SaveDraft(); easyErrors = null; Repaint(); }

        private void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("자기창 · 맵 제작 도우미", EditorStyles.boldLabel);
                int mode = GUILayout.Toolbar(easyMode ? 0 : 1, new[] { "쉬운 제작", "상세 도구" }, GUILayout.Width(220f), GUILayout.Height(25f));
                if ((mode == 0) != easyMode) { easyMode = mode == 0; armedFeature = null; notice = null; }
            }
            if (easyMode)
            {
                DrawEasyAuthoring(CurrentWorld());
                return;
            }
            EditorGUILayout.LabelField("도우미 안에서 배치안 만들기 → 위치·설정 확인 → 씬에 적용", EditorStyles.wordWrappedLabel);
            var world = CurrentWorld();
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("현재 스테이지", world, typeof(PrototypeWorldAuthoring), true);
            if (world == null)
                EditorGUILayout.HelpBox("현재 씬에 스테이지 저작 루트가 정확히 하나 있어야 합니다. MagneticSpearPrototype 씬에서 사용하세요.", MessageType.Warning);
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox("배치는 플레이를 정지한 뒤 수정하세요. 실행 중인 오브젝트의 변경은 저장되지 않습니다.", MessageType.Info);
            tab = GUILayout.Toolbar(tab, tabs);
            if (tab == 0)
            {
                DrawPlacement(world);
            }
            else
            {
                scroll = EditorGUILayout.BeginScrollView(scroll);
                using (new EditorGUI.DisabledScope(world == null || EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (tab == 1) DrawTiles(world);
                    if (tab == 2) DrawValidation(world);
                }
                EditorGUILayout.EndScrollView();
            }
            if (!string.IsNullOrEmpty(notice)) EditorGUILayout.HelpBox(notice, MessageType.Info);
            if (GUILayout.Button("전체 기능 사용 가이드 열기")) OpenAsset(GuidePath);
        }

        private void DrawPlacement(PrototypeWorldAuthoring world)
        {
            draftStore ??= PrototypeMapDraftStore.instance;
            draftCanvas ??= new PrototypeMapDraftCanvas();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField($"미적용 배치안: {draftStore.Items.Count}개", EditorStyles.boldLabel, GUILayout.Width(160f));
                if (draftStore.Items.Count > 0)
                    EditorGUILayout.LabelField("대상: " + draftStore.StageId + " / " + System.IO.Path.GetFileNameWithoutExtension(draftStore.ScenePath));
                GUILayout.FlexibleSpace();
                snap = GUILayout.Toggle(snap, "격자 맞춤", GUILayout.Width(90f));
                if (GUILayout.Button("배치안 전체 보기", GUILayout.Width(130f))) draftCanvas.Frame(draftStore.Items);
                if (GUILayout.Button("씬 화면 중심 보기", GUILayout.Width(140f)) && SceneView.lastActiveSceneView != null)
                    draftCanvas.Center = SceneView.lastActiveSceneView.pivot;
            }
            EditorGUILayout.HelpBox("이 탭의 추가·이동·설정 변경은 배치안에만 저장됩니다. 아래 '씬에 적용'을 눌러야 실제 오브젝트가 바뀝니다. 회색 배경 표시는 현재 씬을 참고한 도식이며 게임 화면 미리보기는 아닙니다.", MessageType.Info);

            using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true)))
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(220f)))
                {
                    EditorGUILayout.LabelField("기능을 배치안에 추가", EditorStyles.boldLabel);
                    placement = EditorGUILayout.Vector2Field("추가할 월드 좌표", placement);
                    if (GUILayout.Button("배치판 중심 좌표 사용")) placement = draftCanvas.Center;
                    paletteScroll = EditorGUILayout.BeginScrollView(paletteScroll);
                    using (new EditorGUI.DisabledScope(world == null || EditorApplication.isPlayingOrWillChangePlaymode))
                    {
                        foreach (var feature in PrototypeMapFeatureFactory.Features)
                        {
                            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                            {
                                EditorGUILayout.LabelField(feature.Label, EditorStyles.wordWrappedLabel);
                                if (GUILayout.Button(feature.Singleton ? "배치안으로 가져오기 / 추가" : "배치안에 추가"))
                                    Run(() =>
                                    {
                                        var item = draftStore.Add(world, feature.Id, Snapped(placement, world));
                                        selectedDraftId = item.Id;
                                        draftCanvas.Center = item.Position;
                                        notice = "배치안에 준비했습니다. 실제 씬은 '씬에 적용'을 누른 뒤 반영됩니다.";
                                    });
                            }
                        }
                        if (GUILayout.Button("플레이어 시작점 가져오기")) CaptureSpawn(world, PrototypeSpawnKind.Player);
                        if (GUILayout.Button("카메라 시작점 가져오기")) CaptureSpawn(world, PrototypeSpawnKind.CameraStart);
                        EditorGUILayout.Space();
                        EditorGUILayout.LabelField("기존 기능 가져오기", EditorStyles.boldLabel);
                        EditorGUILayout.LabelField("선택한 기능의 복사본을 도우미에서 수정합니다.", EditorStyles.wordWrappedMiniLabel);
                        if (GUILayout.Button("Hierarchy 선택 기능 가져오기")) Run(() =>
                        {
                            var selected = Selection.activeGameObject;
                            Component component = selected != null ? (Component)selected.GetComponent<PrototypeSpawnAuthoring>() ?? selected.GetComponent<PrototypeLevelPieceAuthoring>() : null;
                            if (component == null) throw new InvalidOperationException("Hierarchy에서 배치 지점이나 이동 발판·문·스위치 본체를 선택하세요.");
                            Capture(world, component);
                        });
                        if (world != null)
                        {
                            filter = EditorGUILayout.TextField("검색", filter);
                            foreach (var spawn in world.Spawns.Where(s => s != null)) DrawCaptureButton(world, spawn);
                            foreach (var piece in world.Pieces.Where(p => p != null && PrototypeMapFeatureFactory.IsDynamic(p.Kind))) DrawCaptureButton(world, piece);
                        }
                    }
                    EditorGUILayout.EndScrollView();
                }

                using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
                {
                    EditorGUILayout.LabelField("배치판 · 왼쪽 드래그: 이동 / 휠: 확대 / 가운데·오른쪽 드래그: 화면 이동", EditorStyles.wordWrappedMiniLabel);
                    var rect = GUILayoutUtility.GetRect(240f, 280f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                    draftCanvas.Draw(rect, draftStore.Items, world, selectedDraftId, snap, CellSize(world),
                        id => { selectedDraftId = id; Repaint(); }, () => { draftStore.SaveDraft(); Repaint(); },
                        editable: world != null && !EditorApplication.isPlayingOrWillChangePlaymode,
                        onWillChange: () => Undo.RecordObject(draftStore, "도우미 배치안 이동"));
                    if (GUI.changed) Repaint();
                    EditorGUILayout.LabelField("배치안 목록 · 새 항목은 추가, 기존 항목은 변경으로 적용", EditorStyles.miniBoldLabel);
                    draftListScroll = EditorGUILayout.BeginScrollView(draftListScroll, GUILayout.Height(122f));
                    foreach (var item in draftStore.Items)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            bool selected = selectedDraftId == item.Id;
                            if (GUILayout.Toggle(selected, (item.IsExisting ? "[변경] " : "[추가] ") + item.Name, EditorStyles.miniButton)) selectedDraftId = item.Id;
                            if (GUILayout.Button("보기", GUILayout.Width(42f))) { selectedDraftId = item.Id; draftCanvas.Center = item.Position; }
                        }
                    }
                    EditorGUILayout.EndScrollView();
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(265f)))
                {
                    propertyScroll = EditorGUILayout.BeginScrollView(propertyScroll);
                    DrawDraftProperties();
                    EditorGUILayout.EndScrollView();
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(draftStore.Items.Count == 0))
                {
                    if (GUILayout.Button("배치안 모두 비우기", GUILayout.Width(150f))) Run(() => { draftStore.Clear(); selectedDraftId = null; notice = "미적용 배치안을 비웠습니다. 씬의 오브젝트는 삭제하지 않았습니다."; });
                    using (new EditorGUI.DisabledScope(world == null || EditorApplication.isPlayingOrWillChangePlaymode))
                    {
                        if (GUILayout.Button("배치안 점검", GUILayout.Width(125f))) Run(() =>
                        {
                            var errors = draftStore.Validate(world);
                            notice = errors.Count == 0 ? "배치안 점검 통과. '씬에 적용'을 눌러 반영할 수 있습니다." : string.Join("\n", errors.Take(5));
                        });
                        GUILayout.FlexibleSpace();
                        if (GUILayout.Button($"씬에 적용 ({draftStore.Items.Count}개)", GUILayout.Width(210f), GUILayout.Height(30f))) Run(() =>
                        {
                            int count = draftStore.Apply(world);
                            selectedDraftId = null;
                            notice = $"{count}개 배치안을 씬에 적용했습니다. Ctrl+Z로 이번 씬 적용을 되돌릴 수 있습니다. 엑셀은 기존 자동 동기화 설정에 따라 반영됩니다.";
                        });
                    }
                }
            }
            EditorGUILayout.LabelField("배치안은 이 프로젝트의 Library에 임시 저장됩니다. 타일과 배경 탭의 기존 씬·엑셀 도구는 배치안과 별도입니다.", EditorStyles.wordWrappedMiniLabel);
        }

        private void DrawDraftProperties()
        {
            var item = draftStore.Items.FirstOrDefault(i => i.Id == selectedDraftId);
            EditorGUILayout.LabelField("선택한 배치안 설정", EditorStyles.boldLabel);
            if (item == null)
            {
                EditorGUILayout.HelpBox("왼쪽에서 기능을 추가하거나 배치판의 표식을 선택하세요. 모든 설정은 이 도우미 안에서 먼저 편집합니다.", MessageType.Info);
                return;
            }
            var feature = PrototypeMapFeatureFactory.Features.FirstOrDefault(f => f.Id == item.FeatureId);
            string help = feature != null ? feature.Help.Replace("Inspector", "오른쪽 설정") :
                item.FeatureId == "player" ? "플레이어 발밑의 시작 위치입니다. 바닥 위에 놓으세요." : "카메라 시작 화면의 중심 위치입니다.";
            EditorGUILayout.HelpBox(help, MessageType.None);
            EditorGUILayout.LabelField(item.IsExisting ? "기존 기능 수정안 · 적용 전 원본 유지" : "새 기능 추가안 · 아직 씬에 없음", EditorStyles.wordWrappedMiniLabel);
            Undo.RecordObject(draftStore, "도우미 배치안 설정 수정");
            EditorGUI.BeginChangeCheck();
            float oldWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 88f;
            item.Name = EditorGUILayout.TextField("이름", item.Name);
            bool singleton = item.FeatureId is "boss" or "core" or "player" or "camera";
            using (new EditorGUI.DisabledScope(singleton)) item.Enabled = EditorGUILayout.Toggle("사용", item.Enabled);
            var newPosition = EditorGUILayout.Vector2Field("위치 (월드 좌표)", item.Position);
            var delta = newPosition - item.Position;
            if (delta != Vector2.zero)
            {
                item.Position = newPosition;
                if (item.FeatureId == "platform") item.Destination += delta;
                if (item.FeatureId == "door") item.SwitchPosition += delta;
            }
            if (item.FeatureId is "platform" or "door" or "tutorial")
                item.Size = EditorGUILayout.Vector2Field(item.FeatureId == "tutorial" ? "안내 영역 크기" : "본체 크기", item.Size);
            if (item.FeatureId is "platform" or "door")
                item.Rotation = EditorGUILayout.FloatField("회전 (Z)", item.Rotation);
            if (item.FeatureId == "platform")
            {
                item.Destination = EditorGUILayout.Vector2Field("도착점 (월드 좌표)", item.Destination);
                item.MoveSpeed = EditorGUILayout.FloatField("이동 속도", item.MoveSpeed);
                EditorGUILayout.HelpBox("배치판에서 도착점 손잡이를 따로 드래그할 수 있습니다. 본체를 옮기면 도착점도 함께 이동합니다.", MessageType.None);
            }
            if (item.FeatureId == "door")
            {
                item.SwitchPosition = EditorGUILayout.Vector2Field("스위치 위치 (월드)", item.SwitchPosition);
                item.SwitchSize = EditorGUILayout.Vector2Field("스위치 크기", item.SwitchSize);
                item.SwitchRotation = EditorGUILayout.FloatField("스위치 회전", item.SwitchRotation);
                item.SwitchEnabled = EditorGUILayout.Toggle("스위치 사용", item.SwitchEnabled);
                EditorGUILayout.HelpBox("문과 스위치의 연결은 적용할 때 함께 설정합니다. 스위치 표식을 따로 드래그해 위치를 정하세요.", MessageType.None);
            }
            if (item.FeatureId is "checkpoint" or "tutorial")
            {
                EditorGUILayout.LabelField(item.FeatureId == "checkpoint" ? "체크포인트 이름 / 표시 문구" : "안내 문구");
                item.Text = EditorGUILayout.TextArea(item.Text ?? "", GUILayout.MinHeight(64f));
            }
            if (item.FeatureId is "swarm" or "guard" or "crusher")
                item.EnemyType = (EnemyArchetype)EditorGUILayout.Popup("적 종류", (int)item.EnemyType, PrototypeAuthoringInspectorLabels.EnemyNames);
            EditorGUIUtility.labelWidth = oldWidth;
            if (EditorGUI.EndChangeCheck()) { draftStore.SaveDraft(); Repaint(); }
            if (item.FeatureId == "checkpoint") EditorGUILayout.HelpBox("발밑 기준. 실제 감지 범위는 1.35 × 3.2, 중심 Y +1.35로 고정입니다.", MessageType.None);
            if (singleton) EditorGUILayout.HelpBox("스테이지당 하나인 필수 지점입니다. 기존 지점의 위치를 변경하며 복제하지 않습니다.", MessageType.None);
            if (GUILayout.Button("선택한 배치안 중심 보기")) draftCanvas.Center = item.Position;
            using (new EditorGUI.DisabledScope(singleton || item.IsExisting))
                if (GUILayout.Button("새 배치안 복제")) Run(() => { var copy = draftStore.Duplicate(item); selectedDraftId = copy.Id; });
            if (GUILayout.Button("이 배치안 취소")) Run(() => { draftStore.Remove(item); selectedDraftId = null; notice = "이 항목의 미적용 변경만 취소했습니다."; });
        }

        private static float CellSize(PrototypeWorldAuthoring world)
        {
            var grid = world != null ? FindInScene<Grid>(world.gameObject.scene).FirstOrDefault(g => g.name == PrototypeBuildPipeline.RoadAuthoringGridName) : null;
            return grid != null ? Mathf.Max(0.01f, grid.cellSize.x) : 0.5f;
        }

        private Vector2 Snapped(Vector2 value, PrototypeWorldAuthoring world)
        {
            if (!snap) return value;
            float size = CellSize(world);
            return new Vector2(Mathf.Round(value.x / size) * size, Mathf.Round(value.y / size) * size);
        }

        private void CaptureSpawn(PrototypeWorldAuthoring world, PrototypeSpawnKind kind) => Run(() =>
        {
            var spawn = world.FindSpawn(kind);
            if (spawn == null) throw new InvalidOperationException("현재 씬에서 활성 시작점을 찾을 수 없습니다.");
            Capture(world, spawn);
        });

        private void Capture(PrototypeWorldAuthoring world, Component component)
        {
            var item = draftStore.Capture(world, component);
            selectedDraftId = item.Id;
            draftCanvas.Center = item.Position;
            notice = "기존 기능을 배치안으로 가져왔습니다. 오른쪽 설정 또는 배치판에서 변경하고 '씬에 적용'을 누르세요.";
        }

        private void DrawCaptureButton(PrototypeWorldAuthoring world, Component component)
        {
            if (!string.IsNullOrWhiteSpace(filter) && component.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) return;
            if (GUILayout.Button(new GUIContent(component.name, "씬 원본을 그대로 두고 도우미에 수정안을 만듭니다."), EditorStyles.miniButton))
                Run(() => Capture(world, component));
        }

        private void DrawTiles(PrototypeWorldAuthoring world)
        {
            EditorGUILayout.HelpBox("이 탭은 기존 씬·엑셀을 편집하는 별도 도구입니다. 배치안 편집 탭의 '씬에 적용' 대상은 기능 오브젝트이며, 타일 그리기·배경·엑셀 변경은 배치안에 보관되지 않습니다.", MessageType.Info);
            EditorGUILayout.LabelField("길 / 벽 / 창 고정 / 위험 구역", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("RoadVisualTilemap에는 보이는 길을 그립니다. Rule Tile은 그림의 연결 규칙입니다. 창 고정 여부와 충돌은 엑셀의 '타일 배치 → 지형 ID' 및 '지형 속성'으로 지정합니다. 새로 그린 칸에는 스테이지의 기본 지형(현재 일반 길)이 적용됩니다.", MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("길 그리기 · Tile Palette")) Run(() => EditorApplication.ExecuteMenuItem("Tools/Magnetic Spear/Tiles/Compact Road/Open Ready-to-Paint Palette"));
                if (GUILayout.Button("Rule Tile 연결 규칙")) OpenAsset(RulePath);
            }
            if (GUILayout.Button("길 타일맵 선택"))
                Select(FindInScene<Tilemap>(world.gameObject.scene).FirstOrDefault(t => t.name == PrototypeBuildPipeline.RoadVisualTilemapName));
            var database = Resources.Load<PrototypeGameDatabase>(PrototypeGameDatabase.ResourceName);
            if (database != null)
                foreach (var surface in database.Surfaces)
                    EditorGUILayout.LabelField(surface.SurfaceId + " · " + surface.DisplayName,
                        $"플레이어 충돌: {(surface.PlayerCollision ? "예" : "아니오")} / 창 고정: {(surface.SpearAnchor ? "예" : "아니오")} / 위험: {(surface.Hazard ? "예" : "아니오")}", EditorStyles.wordWrappedLabel);
            EditorGUILayout.HelpBox("Collision_Road/Wall_Normal/Magnetic, Trigger_Magnetic, Trigger_Hazard는 DB에서 만드는 판정 레이어입니다. 직접 칠하면 다음 동기화 때 다시 생성됩니다. 지형 변경은 원본 타일 배치 정보에서 하세요.", MessageType.Warning);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("스테이지 배경과 카메라", EditorStyles.boldLabel);
            if (GUILayout.Button("스테이지 배경 설정 선택")) Select(world);
            EditorGUILayout.LabelField("배경은 스테이지 전체에 고정됩니다. 패럴랙스 속도·투명도·위치 보정은 '스테이지 배경', 이미지 경로는 '배경 테마' 시트에서 수정합니다. 맵을 넓혔다면 '스테이지' 시트의 카메라 최소/최대 좌표도 넓혀 주세요.", EditorStyles.wordWrappedLabel);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("엑셀 연동", EditorStyles.boldLabel);
            if (GUILayout.Button("엑셀 DB 열기")) Run(() => PrototypeGameDbPipeline.OpenFromCommandLine());
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Unity → 엑셀 저장·동기화")) Run(() => { PrototypeGameDbPipeline.ExportFromCommandLine(); notice = "현재 씬 정보를 엑셀에 저장했습니다."; });
                if (GUILayout.Button("엑셀 → Unity 적용")) Run(() => { PrototypeGameDbPipeline.ImportFromCommandLine(); notice = "엑셀 정보를 씬에 적용했습니다."; });
            }
            bool auto = EditorPrefs.GetBool("MagneticSpearPrototype.GameDb.AutomaticSaveSync", true);
            EditorGUILayout.LabelField("자동 동기화: " + (auto ? "켜짐" : "꺼짐 (Console 오류 확인)"));
            if (GUILayout.Button(auto ? "자동 동기화 끄기" : "자동 동기화 켜기"))
                EditorApplication.ExecuteMenuItem("Tools/Magnetic Spear/Game DB/Automatic Save Sync");
            EditorGUILayout.HelpBox("Unity 변경 후 잠시 멈추면 자동 반영됩니다. 엑셀은 저장한 뒤 반영됩니다. 양쪽을 동시에 수정하면 충돌로 자동 동기화가 멈추므로, 저장할 원본 방향을 확인하고 위 버튼을 사용하세요. 불러오기·내보내기는 씬도 저장합니다.", MessageType.Info);
        }

        private void DrawValidation(PrototypeWorldAuthoring world)
        {
            if (world == null) return;
            if (GUILayout.Button("현재 씬 배치 점검")) notice = string.Join("\n", PrototypeMapFeatureFactory.Check(world));
            EditorGUILayout.LabelField("기능 목록 · 클릭하면 해당 오브젝트 선택", EditorStyles.boldLabel);
            filter = EditorGUILayout.TextField("이름 검색", filter);
            foreach (var spawn in world.Spawns.Where(s => s != null)) DrawEntry(spawn);
            foreach (var piece in world.Pieces.Where(p => p != null && PrototypeMapFeatureFactory.IsDynamic(p.Kind))) DrawEntry(piece);
            EditorGUILayout.HelpBox("점검은 누락·중복·연결 상태를 확인합니다. 실제 점프 거리나 보스 클리어 가능 여부는 플레이 테스트로 확인하세요. 비활성화된 기능은 목록에 [꺼짐]으로 표시됩니다.", MessageType.None);
        }

        private void DrawEntry(Component item)
        {
            if (!string.IsNullOrWhiteSpace(filter) && item.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) return;
            if (GUILayout.Button((item.gameObject.activeInHierarchy ? "" : "[꺼짐] ") + item.name, EditorStyles.miniButton)) Select(item);
        }

        private void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) { notice = "작업을 완료하지 못했습니다: " + ex.Message; Debug.LogException(ex); }
        }

        private void OpenAsset(string path)
        {
            var asset = AssetDatabase.LoadAssetAtPath<Object>(path);
            if (asset == null) { notice = "파일을 찾을 수 없습니다: " + path; return; }
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
            if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) AssetDatabase.OpenAsset(asset);
            else EditorApplication.ExecuteMenuItem("Window/General/Inspector");
        }

        private void SelectSpawn(PrototypeWorldAuthoring world, PrototypeSpawnKind kind)
        {
            var found = world != null ? world.FindSpawn(kind) : null;
            if (found != null) Select(found);
            else notice = "시작점이 없습니다. 배치 점검에서 필수 지점 누락을 확인하세요.";
        }

        private static void Select(Object value)
        {
            if (value == null) return;
            Selection.activeObject = value is Component component ? component.gameObject : value;
            EditorGUIUtility.PingObject(Selection.activeObject);
            EditorApplication.ExecuteMenuItem("Window/General/Inspector");
        }

        internal static PrototypeWorldAuthoring CurrentWorld()
        {
            var worlds = FindInScene<PrototypeWorldAuthoring>(SceneManager.GetActiveScene()).ToArray();
            return worlds.Length == 1 ? worlds[0] : null;
        }

        internal static IEnumerable<T> FindInScene<T>(Scene scene) where T : Component =>
            scene.IsValid() && scene.isLoaded ? scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)) : Enumerable.Empty<T>();
    }

    internal static class PrototypeMapFeatureFactory
    {
        internal sealed class Feature
        {
            public string Id, Label, Help;
            public bool Singleton;
            public Feature(string id, string label, string help, bool singleton = false) { Id = id; Label = label; Help = help; Singleton = singleton; }
        }

        internal static readonly Feature[] Features =
        {
            new Feature("checkpoint", "체크포인트 · 재시작 위치", "닿으면 부활 위치를 기록합니다. 안전한 바닥 바로 위에 발밑 기준으로 배치하세요."),
            new Feature("tutorial", "안내문 · 진입 시 표시", "영역에 들어오면 한 번 표시됩니다. Inspector에서 영역 크기와 안내 문구를 수정하세요."),
            new Feature("swarm", "적 · 철편 군집체", "기본 근접 적입니다. 발밑 기준으로 바닥 위에 배치합니다. 능력치는 엑셀 '적 능력치'에서 수정합니다."),
            new Feature("guard", "적 · 자화 경비체", "방향에 따라 창 고정이 제한되는 경비 적입니다. Inspector와 '적 능력치'에서 조건을 확인하세요."),
            new Feature("crusher", "적 · 중갑 파쇄체", "중갑 근접 적입니다. 충분한 전투 공간을 확보하세요."),
            new Feature("platform", "이동 발판 + 도착점", "창을 꽂을 수 있는 왕복 발판입니다. 본체와 도착점을 함께 생성합니다. 도착점을 옮기면 이동 경로가 바뀝니다."),
            new Feature("door", "잠긴 문 + 창 스위치", "문과 연결된 스위치를 함께 만듭니다. 스위치에 창을 꽂으면 문이 열립니다. E 상호작용이 아닙니다."),
            new Feature("boss", "보스 · 철맥 수문장", "스테이지당 한 지점만 사용합니다. 기존 지점을 선택해 이동하세요. 전투 시작과 이탈 복구 범위는 보스 시작 위치를 기준으로 따라갑니다.", true),
            new Feature("core", "기록 코어 · 클리어 목표", "보스 처치 후 활성화됩니다. 가까이에서 E로 획득하면 클리어합니다(키·거리는 엑셀 아이템 설정). 기존 지점이 있으면 선택합니다.", true)
        };

        internal static bool IsDynamic(PrototypeLevelPieceKind kind) => kind is PrototypeLevelPieceKind.MovingPlatform or PrototypeLevelPieceKind.LockedDoor or PrototypeLevelPieceKind.DoorSwitch;

        internal static GameObject Create(PrototypeWorldAuthoring world, string id, Vector2 position, bool undo = true)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 정지한 뒤 배치하세요.");
            if (world == null || !world.gameObject.scene.IsValid()) throw new InvalidOperationException("스테이지 저작 루트가 필요합니다.");
            var feature = Features.FirstOrDefault(f => f.Id == id) ?? throw new ArgumentException("알 수 없는 기능: " + id);
            if (feature.Singleton)
            {
                var kind = id == "boss" ? PrototypeSpawnKind.Boss : PrototypeSpawnKind.RecordCore;
                var existing = world.Spawns.FirstOrDefault(s => s != null && s.Kind == kind);
                if (existing != null) return existing.gameObject;
            }

            if (undo) { Undo.IncrementCurrentGroup(); Undo.SetCurrentGroupName(feature.Label + " 추가"); }
            var groupIndex = Undo.GetCurrentGroup();
            var root = new GameObject(GameObjectUtility.GetUniqueNameForSibling(world.transform, feature.Label));
            SceneManager.MoveGameObjectToScene(root, world.gameObject.scene);
            root.transform.position = position;
            root.transform.SetParent(world.transform, true);
            try
            {
                if (id == "platform")
                {
                    var destination = Child(root.transform, "도착점 · W로 이동 경로 수정", position + Vector2.right * 5f);
                    Piece(root.transform, "이동 발판 · 크기와 속도 설정", PrototypeLevelPieceKind.MovingPlatform, position, new Vector2(3.2f, 0.42f), new Color(0.28f, 0.78f, 1f), destination);
                }
                else if (id == "door")
                {
                    var door = Piece(root.transform, "잠긴 문 · 스위치로 열림", PrototypeLevelPieceKind.LockedDoor, position, new Vector2(1f, 4f), new Color(0.94f, 0.44f, 0.18f));
                    var control = Piece(root.transform, "창 스위치 · 연결된 문을 열기", PrototypeLevelPieceKind.DoorSwitch, position + Vector2.left * 3f, Vector2.one, new Color(1f, 0.78f, 0.22f));
                    control.SetLinkedPiece(door);
                }
                else
                {
                    var kind = id switch { "checkpoint" => PrototypeSpawnKind.Checkpoint, "tutorial" => PrototypeSpawnKind.Tutorial, "boss" => PrototypeSpawnKind.Boss, "core" => PrototypeSpawnKind.RecordCore, _ => PrototypeSpawnKind.Enemy };
                    var enemy = id switch { "guard" => EnemyArchetype.MagnetizedGuard, "crusher" => EnemyArchetype.ArmoredCrusher, _ => EnemyArchetype.IronShardSwarm };
                    var size = kind switch { PrototypeSpawnKind.Checkpoint => new Vector2(1.35f, 3.2f), PrototypeSpawnKind.Tutorial => new Vector2(3f, 3f), PrototypeSpawnKind.Boss => new Vector2(2.25f, 3.7f), _ => Vector2.one };
                    root.AddComponent<PrototypeSpawnAuthoring>().Configure(kind, position, size, enemy,
                        id == "checkpoint" ? "새 체크포인트" : id == "tutorial" ? "여기에 안내 문구를 입력하세요." : "", "SPAWN_" + Guid.NewGuid().ToString("N"));
                }
                if (undo) { Undo.RegisterCreatedObjectUndo(root, feature.Label + " 추가"); Undo.CollapseUndoOperations(groupIndex); }
                world.RefreshChildren();
                EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
                return root;
            }
            catch
            {
                Object.DestroyImmediate(root);
                throw;
            }
        }

        private static Transform Child(Transform parent, string name, Vector2 position)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            child.position = position;
            return child;
        }

        private static PrototypeLevelPieceAuthoring Piece(Transform parent, string name, PrototypeLevelPieceKind kind, Vector2 position, Vector2 size, Color color, Transform destination = null)
        {
            var component = Child(parent, name, position).gameObject.AddComponent<PrototypeLevelPieceAuthoring>();
            component.Configure(kind, position, size, color, destination: destination, authoredObjectId: "OBJECT_" + Guid.NewGuid().ToString("N"));
            return component;
        }

        internal static List<string> Check(PrototypeWorldAuthoring world)
        {
            var issues = new List<string>();
            foreach (var kind in new[] { PrototypeSpawnKind.Player, PrototypeSpawnKind.CameraStart, PrototypeSpawnKind.Boss, PrototypeSpawnKind.RecordCore })
            {
                int count = world.Spawns.Count(s => s != null && s.gameObject.activeInHierarchy && s.Kind == kind);
                var label = kind switch { PrototypeSpawnKind.Player => "플레이어", PrototypeSpawnKind.CameraStart => "카메라", PrototypeSpawnKind.Boss => "보스", _ => "기록 코어" };
                if (count != 1) issues.Add($"{label}: 활성 지점이 {count}개입니다. 정확히 하나 필요합니다.");
            }
            var allIds = world.Spawns.Where(s => s != null && !string.IsNullOrEmpty(s.SpawnId)).Select(s => "지점:" + s.SpawnId)
                .Concat(world.Pieces.Where(p => p != null && IsDynamic(p.Kind) && !string.IsNullOrEmpty(p.ObjectId)).Select(p => "오브젝트:" + p.ObjectId));
            foreach (var group in allIds.GroupBy(k => k, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                issues.Add("중복 ID: " + group.Key + " — 다음 내보내기에서 ID를 구분합니다. 연결 대상도 확인하세요.");
            foreach (var piece in world.Pieces.Where(p => p != null && p.gameObject.activeInHierarchy))
            {
                if (piece.Kind == PrototypeLevelPieceKind.MovingPlatform && (piece.Target == null || Vector2.Distance(piece.WorldPosition, piece.Target.position) < 0.01f))
                    issues.Add(piece.name + ": 이동 발판 도착점이 없거나 출발점과 같습니다.");
                if (piece.Target != null && piece.Target.gameObject.scene != world.gameObject.scene)
                    issues.Add(piece.name + ": 도착점이 다른 씬에 있습니다.");
                if (piece.Kind == PrototypeLevelPieceKind.DoorSwitch && (piece.LinkedPiece == null || piece.LinkedPiece.Kind != PrototypeLevelPieceKind.LockedDoor || !piece.LinkedPiece.gameObject.activeInHierarchy || !world.Pieces.Contains(piece.LinkedPiece)))
                    issues.Add(piece.name + ": 같은 스테이지의 활성 잠긴 문을 연결하세요.");
            }
            var orphans = PrototypeMapAuthoringWindow.FindInScene<PrototypeSpawnAuthoring>(world.gameObject.scene).Count(s => !world.Spawns.Contains(s)) + PrototypeMapAuthoringWindow.FindInScene<PrototypeLevelPieceAuthoring>(world.gameObject.scene).Count(p => !world.Pieces.Contains(p));
            if (orphans > 0) issues.Add($"저작 루트 바깥에 기능 {orphans}개가 있습니다. 스테이지 저작 루트 아래로 이동하세요.");
            var surface = PrototypeMapAuthoringWindow.FindInScene<PrototypeTilemapSurfaceSet>(world.gameObject.scene).FirstOrDefault(s => s.MatchesCurrentStage(world));
            if (!PrototypeMapAuthoringWindow.FindInScene<Tilemap>(world.gameObject.scene).Any(t => t.name == PrototypeBuildPipeline.RoadVisualTilemapName))
                issues.Add("길 원본 RoadVisualTilemap이 현재 씬에 없습니다. 새 맵을 이 이름의 타일맵에 그리거나 타일 배치 원본을 준비하세요.");
            if (surface == null || !surface.RuntimeAuthoritative) issues.Add("타일 충돌 정보가 최신이 아닙니다. 엑셀 동기화 상태와 Console을 확인하세요.");
            if (issues.Count == 0) issues.Add("필수 지점, 이동 발판, 문 연결, 타일 충돌 정보: 점검 통과.");
            return issues;
        }

        [CliCommand("prototype_map_authoring_check", "Read-only validation of currently authored map feature links and required markers.", Tags = new[] { "scene", "tests" })]
        public static object CheckFromCli()
        {
            var world = PrototypeMapAuthoringWindow.CurrentWorld();
            return new { scene = SceneManager.GetActiveScene().path, messages = world != null ? Check(world).ToArray() : new[] { "현재 씬의 스테이지 저작 루트가 없거나 중복됩니다." } };
        }

        [CliCommand("prototype_map_authoring_self_test", "Test feature creation in an isolated preview scene; no map or workbook is saved.", Tags = new[] { "tests", "authoring" })]
        public static object SelfTest()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Edit mode required.");
            var original = SceneManager.GetActiveScene();
            var dirty = original.isDirty;
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("Authoring Test Only");
                SceneManager.MoveGameObjectToScene(root, scene);
                var world = root.AddComponent<PrototypeWorldAuthoring>();
                root.transform.position = new Vector3(20f, 10f, 0f);
                root.transform.localScale = new Vector3(2f, 3f, 1f);
                var start = new Vector2(-4f, 12f);
                foreach (var feature in Features) Create(world, feature.Id, start, false);
                Create(world, "checkpoint", start + Vector2.right, false);
                var bossCount = world.Spawns.Count(s => s.Kind == PrototypeSpawnKind.Boss);
                Create(world, "boss", start + Vector2.one * 90f, false);
                Require(world.Spawns.Count(s => s.Kind == PrototypeSpawnKind.Boss) == bossCount, "Boss singleton reuse");
                var allIds = world.Spawns.Select(s => s.SpawnId).Concat(world.Pieces.Select(p => p.ObjectId)).ToArray();
                Require(allIds.All(id => !string.IsNullOrEmpty(id)) && allIds.Distinct().Count() == allIds.Length, "Unique database IDs");
                var platform = world.FindFirstPiece(PrototypeLevelPieceKind.MovingPlatform);
                Require(platform != null && platform.Target != null && Vector2.Distance(platform.Target.position, start + Vector2.right * 5f) < 0.001f, "Moving platform endpoint");
                Require(Vector2.Distance(platform.WorldSize, new Vector2(3.2f, 0.42f)) < 0.001f, "Size under scaled parent");
                var control = world.FindFirstPiece(PrototypeLevelPieceKind.DoorSwitch);
                Require(control != null && control.LinkedPiece != null && control.LinkedPiece.Kind == PrototypeLevelPieceKind.LockedDoor, "Switch linked to correct door");
                Require(world.Spawns.Count(s => s.Kind == PrototypeSpawnKind.Enemy) == 3, "Three enemy archetypes");
                Require(world.Spawns.Where(s => s.Kind == PrototypeSpawnKind.Enemy).Select(s => s.EnemyType).Distinct().Count() == 3, "Enemy types distinct");
                var oldBossStart = new Vector2(108f, -1.45f);
                var shift = new Vector2(-160f, 32f);
                var newBossStart = oldBossStart + shift;
                Require(MagneticBoss.EncounterBoundsAt(newBossStart).Contains(newBossStart), "Relocated boss activation");
                Require(!MagneticBoss.EncounterBoundsAt(newBossStart).Contains(oldBossStart), "Boss ignores old arena");
                Require(MagneticBoss.NeedsArenaRecovery(newBossStart + Vector2.down * 4f, newBossStart) && !MagneticBoss.NeedsArenaRecovery(newBossStart, newBossStart), "Boss recovery boundary");
                Require(Vector2.Distance(MagneticBoss.ArenaRecoveryPosition(oldBossStart + Vector2.right * 20f, oldBossStart) + shift,
                    MagneticBoss.ArenaRecoveryPosition(newBossStart + Vector2.right * 20f, newBossStart)) < 0.001f, "Boss recovery translation");
                var inspector = UnityEditor.Editor.CreateEditor(platform);
                try { Require(inspector is PrototypeLevelPieceAuthoringInspector, "Korean inspector binding"); }
                finally { Object.DestroyImmediate(inspector); }
                Require(original == SceneManager.GetActiveScene() && original.isDirty == dirty, "Original scene unchanged");
                return new { passed = true, features = Features.Length, checks = 13, isolatedPreviewScene = true };
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        private static void Require(bool success, string label) { if (!success) throw new InvalidOperationException("Authoring self-test failed: " + label); }
    }
}
