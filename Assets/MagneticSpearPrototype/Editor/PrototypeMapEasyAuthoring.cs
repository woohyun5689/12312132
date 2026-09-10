using System;
using System.Collections.Generic;
using System.Linq;
using MagneticSpearPrototype;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MagneticSpearPrototypeEditor
{
    // Beginner presentation of the same draft store; no scene writes before Apply.
    public sealed partial class PrototypeMapAuthoringWindow
    {
        [SerializeField] private bool easyMode = true;
        [SerializeField] private int easyStep;
        [SerializeField] private int easyCategory;
        private string armedFeature;
        private bool repeatPlacement, preciseSettings, showExisting;
        private Vector2 easyPaletteScroll, easyDetailsScroll, easyReviewScroll;
        private List<string> easyErrors;
        private int lastAppliedCount;
        private GUIStyle easyTitleStyle, easyCardStyle, easyBodyStyle;
        private static readonly string[] EasySteps = { "1. 기능 고르기", "2. 위치·내용 바꾸기", "3. 확인하고 적용" };
        private static readonly string[][] EasyCategories =
        {
            new[] { "player", "camera", "checkpoint", "tutorial" },
            new[] { "swarm", "guard", "crusher", "boss", "core" },
            new[] { "platform", "door" }
        };

        private static string EasyName(string id) => id switch
        {
            "player" => "캐릭터 시작 위치", "camera" => "처음 보이는 화면",
            "checkpoint" => "부활 지점", "tutorial" => "안내문",
            "swarm" => "작은 적", "guard" => "경비 적", "crusher" => "큰 적",
            "boss" => "보스", "core" => "클리어 목표",
            "platform" => "움직이는 발판", "door" => "문 + 창 스위치", _ => id
        };

        private static string EasyHelp(string id) => id switch
        {
            "player" => "게임을 시작할 위치입니다. 캐릭터의 발이 바닥 바로 위에 오게 놓으세요.",
            "camera" => "게임 시작 때 화면 한가운데가 될 위치입니다. 캐릭터 주변에 놓으세요.",
            "checkpoint" => "죽었을 때 다시 시작할 곳입니다. 떨어지지 않는 안전한 바닥에 놓으세요.",
            "tutorial" => "캐릭터가 이 영역에 들어오면 안내 문구가 나타납니다.",
            "swarm" => "기본 근접 적입니다. 걸어 다닐 수 있는 바닥 위에 놓으세요.",
            "guard" => "창이 꽂히는 방향에 제한이 있는 적입니다. 창을 던질 공간을 주세요.",
            "crusher" => "중갑 근접 적입니다. 몸이 들어갈 높이와 전투 공간을 주세요.",
            "boss" => "스테이지의 보스입니다. 기존 보스를 옮겨 배치하며 넓은 전투 공간이 필요합니다.",
            "core" => "보스를 쓰러뜨린 뒤 회수하는 목표입니다. 기본 E키로 회수하면 클리어됩니다.",
            "platform" => "두 지점을 오가는 발판입니다. 도착점이 함께 준비되며 창도 꽂을 수 있습니다.",
            "door" => "창을 꽂으면 문이 열리는 세트입니다. 문과 스위치는 자동으로 연결됩니다.",
            _ => "배치판에서 위치를 정하세요."
        };

        private void DrawEasyAuthoring(PrototypeWorldAuthoring world)
        {
            draftStore ??= PrototypeMapDraftStore.instance;
            draftCanvas ??= new PrototypeMapDraftCanvas();
            EnsureEasyStyles();
            if (Event.current.type == EventType.MouseMove) Repaint();
            if (armedFeature != null && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
            {
                armedFeature = null;
                GUI.FocusControl(null);
                Event.current.Use();
                Repaint();
            }
            EditorGUILayout.LabelField("기능을 고르고, 놓고 싶은 곳을 클릭하세요.", easyTitleStyle);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(world == null ? "편집할 스테이지가 없습니다." : "작업 중: " + world.gameObject.scene.name, easyBodyStyle);
                GUILayout.Label($"적용 대기 {draftStore.Items.Count}개", EditorStyles.boldLabel, GUILayout.Width(118f));
            }
            bool canEdit = world != null && !EditorApplication.isPlayingOrWillChangePlaymode;
            if (world == null)
                EditorGUILayout.HelpBox("게임 스테이지 씬을 여세요. 현재 씬에 스테이지가 없거나 여러 개여서 편집 대상을 정할 수 없습니다.", MessageType.Warning);
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox("Unity 위쪽의 재생 버튼을 눌러 플레이를 멈추면 배치할 수 있습니다.", MessageType.Info);

            int step = GUILayout.Toolbar(easyStep, EasySteps, GUILayout.Height(34f));
            if (step != easyStep) ChangeEasyStep(step, world);
            if (easyStep == 2) DrawEasyReview(world, canEdit);
            else
            {
                EditorGUILayout.Space(5f);
                using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true)))
                {
                    if (easyStep == 0)
                    {
                        using (new EditorGUILayout.VerticalScope(GUILayout.Width(245f))) DrawEasyPalette(world, canEdit);
                    }
                    using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
                    {
                        DrawEasyBoard(world, canEdit);
                        DrawEasyDraftList();
                    }
                    if (easyStep == 1)
                    {
                        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(290f)))
                        {
                            easyDetailsScroll = EditorGUILayout.BeginScrollView(easyDetailsScroll);
                            using (new EditorGUI.DisabledScope(!canEdit)) DrawEasyProperties(world);
                            EditorGUILayout.EndScrollView();
                        }
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (easyStep == 1 && GUILayout.Button("← 기능 더 고르기", GUILayout.Height(33f))) ChangeEasyStep(0, world);
                    GUILayout.FlexibleSpace();
                    using (new EditorGUI.DisabledScope(draftStore.Items.Count == 0))
                        if (GUILayout.Button(easyStep == 0 ? "다음: 위치·내용 바꾸기 →" : "다음: 확인하고 적용 →", GUILayout.Width(240f), GUILayout.Height(33f)))
                            ChangeEasyStep(easyStep + 1, world);
                }
            }

            if (!string.IsNullOrEmpty(notice)) EditorGUILayout.HelpBox(notice, MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("배치안은 자동 임시 저장됩니다. 마지막 단계에서 '씬에 적용'을 누르면 실제 맵에 반영됩니다.", EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("사용법", GUILayout.Width(65f))) OpenAsset(GuidePath);
            }
        }

        private void EnsureEasyStyles()
        {
            easyTitleStyle ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 17, wordWrap = true, margin = new RectOffset(7, 7, 8, 7) };
            easyBodyStyle ??= new GUIStyle(EditorStyles.wordWrappedLabel) { fontSize = 12, padding = new RectOffset(4, 4, 4, 4) };
            easyCardStyle ??= new GUIStyle(GUI.skin.button) { alignment = TextAnchor.MiddleLeft, fontSize = 13, wordWrap = true, padding = new RectOffset(12, 10, 9, 9) };
        }

        private void ChangeEasyStep(int step, PrototypeWorldAuthoring world)
        {
            easyStep = Mathf.Clamp(step, 0, 2);
            armedFeature = null;
            notice = null;
            GUI.FocusControl(null);
            if (easyStep == 1 && !draftStore.Items.Any(i => i.Id == selectedDraftId))
                selectedDraftId = draftStore.Items.FirstOrDefault()?.Id;
            if (easyStep == 2) easyErrors = draftStore.Validate(world);
            Repaint();
        }

        private void DrawEasyPalette(PrototypeWorldAuthoring world, bool canEdit)
        {
            EditorGUILayout.LabelField("무엇을 놓을까요?", EditorStyles.boldLabel);
            easyCategory = GUILayout.Toolbar(easyCategory, new[] { "시작·안내", "적·목표", "장치" }, GUILayout.Height(27f));
            easyPaletteScroll = EditorGUILayout.BeginScrollView(easyPaletteScroll);
            using (new EditorGUI.DisabledScope(!canEdit))
            {
                foreach (string id in EasyCategories[Mathf.Clamp(easyCategory, 0, 2)])
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        string action = armedFeature == id ? "선택됨 · 배치판을 클릭하세요" : "선택해서 놓기";
                        if (GUILayout.Button(new GUIContent(EasyName(id) + "\n" + action, EasyHelp(id)), easyCardStyle, GUILayout.MinHeight(56f)))
                        {
                            armedFeature = armedFeature == id ? null : id;
                            notice = null;
                            GUI.FocusControl(null);
                            Repaint();
                        }
                        EditorGUILayout.LabelField(EasyHelp(id), easyBodyStyle);
                    }
                }
                repeatPlacement = EditorGUILayout.ToggleLeft("같은 기능 여러 개 놓기", repeatPlacement);
                EditorGUILayout.LabelField("켜면 클릭할 때마다 추가됩니다. 시작점·보스·목표는 하나만 사용합니다.", EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.Space(8f);
                showExisting = EditorGUILayout.Foldout(showExisting, "이미 있는 기능 옮기기", true);
                if (showExisting && world != null)
                {
                    EditorGUILayout.LabelField("목록에서 고르면 수정할 복사본을 준비합니다.", easyBodyStyle);
                    filter = EditorGUILayout.TextField("이름 찾기", filter);
                    foreach (var source in world.Spawns.Where(s => s != null).Cast<Component>()
                        .Concat(world.Pieces.Where(p => p != null && PrototypeMapFeatureFactory.IsDynamic(p.Kind))))
                    {
                        // A door is one set: the switch is editable through its door's handle.
                        if (source is PrototypeLevelPieceAuthoring piece && piece.Kind == PrototypeLevelPieceKind.DoorSwitch) continue;
                        string id = PrototypeMapDraftStore.FeatureIdFor(source);
                        if (id == null || (!string.IsNullOrWhiteSpace(filter) && source.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                        if (GUILayout.Button(new GUIContent(EasyName(id) + " · " + source.name, "수정할 배치안을 가져옵니다."), easyCardStyle))
                            Run(() => { Capture(world, source); ChangeEasyStep(1, world); });
                    }
                }
            }
            EditorGUILayout.Space(10f);
            EditorGUILayout.LabelField("길·벽과 배경 편집", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("기능 배치를 마친 뒤 '상세 도구'에서 타일 팔레트와 배경 설정을 열 수 있습니다. 이 도구들은 씬을 직접 편집합니다.", easyBodyStyle);
            EditorGUILayout.EndScrollView();
        }

        private void DrawEasyBoard(PrototypeWorldAuthoring world, bool canEdit)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("배치판", EditorStyles.boldLabel, GUILayout.Width(53f));
                if (GUILayout.Button("시작 위치 보기", GUILayout.Width(108f))) draftCanvas.FocusPlayer(world);
                if (GUILayout.Button("배치안 전체", GUILayout.Width(90f))) draftCanvas.Frame(draftStore.Items);
                if (GUILayout.Button("−", GUILayout.Width(26f))) draftCanvas.Zoom /= 1.3f;
                if (GUILayout.Button("+", GUILayout.Width(26f))) draftCanvas.Zoom *= 1.3f;
                GUILayout.FlexibleSpace();
                snap = GUILayout.Toggle(snap, "격자에 맞추기", GUILayout.Width(100f));
            }
            string hint = armedFeature != null
                ? EasyName(armedFeature) + "을(를) 놓을 곳을 클릭하세요. Esc로 선택을 취소합니다."
                : easyStep == 0 ? "왼쪽에서 기능 선택 → 배치판의 원하는 곳 클릭" : "표식을 끌어 위치를 바꾸고 오른쪽에서 내용을 정하세요.";
            EditorGUILayout.LabelField(hint, easyBodyStyle);
            var rect = GUILayoutUtility.GetRect(240f, 240f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            draftCanvas.Draw(rect, draftStore.Items, world, selectedDraftId, snap, CellSize(world),
                id => { selectedDraftId = id; preciseSettings = false; Repaint(); },
                () => { draftStore.SaveDraft(); Repaint(); },
                onPlace: canEdit && armedFeature != null ? point => PlaceEasyFeature(world, point) : (Action<Vector2>)null,
                placementLabel: armedFeature != null ? EasyName(armedFeature) : null,
                placementPreview: EasyPreview(armedFeature),
                editable: canEdit,
                onCancelPlacement: () => { armedFeature = null; Repaint(); },
                onWillChange: () => Undo.RecordObject(draftStore, "쉬운 제작 배치안 이동"));
            EditorGUILayout.LabelField("배치도입니다. 회색은 현재 맵, 색 표식은 적용할 기능입니다. 실제 모습과 충돌은 적용 후 Play로 확인하세요.", EditorStyles.wordWrappedMiniLabel);
        }

        private void PlaceEasyFeature(PrototypeWorldAuthoring world, Vector2 position)
        {
            if (string.IsNullOrEmpty(armedFeature)) return;
            string id = armedFeature;
            Run(() =>
            {
                var item = draftStore.Add(world, id, Snapped(position, world));
                // Add returns existing singletons at their old position; move the draft explicitly.
                Undo.RecordObject(draftStore, "쉬운 제작 클릭 위치 배치");
                MoveEasyItem(item, Snapped(position, world));
                selectedDraftId = item.Id;
                draftStore.SaveDraft();
                lastAppliedCount = 0;
                notice = EasyName(id) + " 배치안을 준비했습니다. 표식을 끌어 옮길 수 있습니다.";
                if (!repeatPlacement || PrototypeMapDraftStore.IsSingleton(id)) armedFeature = null;
                Repaint();
            });
        }

        private static PrototypeMapDraftItem EasyPreview(string id)
        {
            if (id == null) return null;
            return new PrototypeMapDraftItem
            {
                FeatureId = id, Name = EasyName(id), Destination = Vector2.right * 5f, SwitchPosition = Vector2.left * 3f,
                Size = id switch
                {
                    "platform" => new Vector2(3.2f, 0.42f), "door" => new Vector2(1f, 4f),
                    "checkpoint" => new Vector2(1.35f, 3.2f), "tutorial" => new Vector2(3f, 3f),
                    "boss" => new Vector2(2.25f, 3.7f), _ => Vector2.one
                },
                EnemyType = id switch { "guard" => EnemyArchetype.MagnetizedGuard, "crusher" => EnemyArchetype.ArmoredCrusher, _ => EnemyArchetype.IronShardSwarm }
            };
        }

        private static void MoveEasyItem(PrototypeMapDraftItem item, Vector2 position)
        {
            Vector2 delta = position - item.Position;
            item.Position = position;
            if (item.FeatureId == "platform") item.Destination += delta;
            if (item.FeatureId == "door") item.SwitchPosition += delta;
        }

        private void DrawEasyDraftList()
        {
            EditorGUILayout.LabelField($"내가 준비한 기능 ({draftStore.Items.Count}) · 클릭해서 선택", EditorStyles.miniBoldLabel);
            draftListScroll = EditorGUILayout.BeginScrollView(draftListScroll, GUILayout.Height(86f));
            if (draftStore.Items.Count == 0) EditorGUILayout.LabelField("아직 놓은 기능이 없습니다. 왼쪽에서 하나 골라보세요.", easyBodyStyle);
            foreach (var item in draftStore.Items)
                if (GUILayout.Toggle(selectedDraftId == item.Id, (item.IsExisting ? "옮기기 / 수정 · " : "새로 추가 · ") + EasyName(item.FeatureId) + "  |  " + item.Name, EditorStyles.miniButton))
                {
                    if (selectedDraftId != item.Id) { selectedDraftId = item.Id; draftCanvas.Center = item.Position; preciseSettings = false; }
                }
            EditorGUILayout.EndScrollView();
        }

        private void DrawEasyProperties(PrototypeWorldAuthoring world)
        {
            var item = draftStore.Items.FirstOrDefault(i => i.Id == selectedDraftId);
            if (item == null)
            {
                EditorGUILayout.HelpBox("배치판의 색 표식이나 아래 목록에서 바꿀 기능을 선택하세요.", MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField(EasyName(item.FeatureId), easyTitleStyle);
            EditorGUILayout.LabelField(EasyHelp(item.FeatureId), easyBodyStyle);
            EditorGUILayout.Space(6f);
            string before = JsonUtility.ToJson(item);
            Undo.RecordObject(draftStore, "쉬운 제작 기능 설정");
            EditorGUI.BeginChangeCheck();
            float oldWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 95f;
            item.Name = EditorGUILayout.TextField(new GUIContent("이름", "나중에 찾기 쉬운 이름을 적으세요."), item.Name);
            if (item.FeatureId is "checkpoint" or "tutorial")
            {
                EditorGUILayout.LabelField(item.FeatureId == "checkpoint" ? "부활 지점 표시 문구" : "게임에 띄울 안내 문구");
                item.Text = EditorGUILayout.TextArea(item.Text ?? "", GUILayout.MinHeight(70f));
            }
            if (item.FeatureId is "platform" or "door" or "tutorial")
            {
                EditorGUILayout.Space(5f);
                EditorGUILayout.LabelField(item.FeatureId == "tutorial" ? "안내가 나오는 영역 크기" : "크기", EditorStyles.boldLabel);
                item.Size.x = EditorGUILayout.Slider("너비", item.Size.x, Mathf.Min(0.2f, item.Size.x), Mathf.Max(12f, item.Size.x));
                item.Size.y = EditorGUILayout.Slider("높이", item.Size.y, Mathf.Min(0.2f, item.Size.y), Mathf.Max(12f, item.Size.y));
            }
            if (item.FeatureId == "platform") DrawEasyPlatform(item);
            if (item.FeatureId == "door")
            {
                EditorGUILayout.HelpBox("배치판의 '창 스위치' 표식을 끌어 놓으세요. 연결선이 이어진 문을 엽니다.", MessageType.None);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("스위치를 문 왼쪽에")) item.SwitchPosition = item.Position + Vector2.left * 3f;
                    if (GUILayout.Button("오른쪽에")) item.SwitchPosition = item.Position + Vector2.right * 3f;
                }
                if (!item.SwitchEnabled)
                    EditorGUILayout.HelpBox("이 문은 스위치가 꺼져 있습니다. 숫자로 자세히 조정에서 '스위치 사용'을 켜세요.", MessageType.Warning);
            }
            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("조금씩 옮기기", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                float unit = CellSize(world);
                if (GUILayout.Button("← 왼쪽")) MoveEasyItem(item, item.Position + Vector2.left * unit);
                if (GUILayout.Button("위 ↑")) MoveEasyItem(item, item.Position + Vector2.up * unit);
                if (GUILayout.Button("아래 ↓")) MoveEasyItem(item, item.Position + Vector2.down * unit);
                if (GUILayout.Button("오른쪽 →")) MoveEasyItem(item, item.Position + Vector2.right * unit);
            }
            preciseSettings = EditorGUILayout.Foldout(preciseSettings, "숫자로 자세히 조정", true);
            if (preciseSettings)
            {
                MoveEasyItem(item, EditorGUILayout.Vector2Field("위치", item.Position));
                if (item.FeatureId is "platform" or "door" or "tutorial") item.Size = EditorGUILayout.Vector2Field("크기", item.Size);
                if (item.FeatureId is "platform" or "door") item.Rotation = EditorGUILayout.FloatField("기울기", item.Rotation);
                if (item.FeatureId == "platform")
                {
                    item.Destination = EditorGUILayout.Vector2Field("도착 위치", item.Destination);
                    item.MoveSpeed = EditorGUILayout.FloatField("정확한 속도", item.MoveSpeed);
                }
                if (item.FeatureId == "door")
                {
                    item.SwitchPosition = EditorGUILayout.Vector2Field("스위치 위치", item.SwitchPosition);
                    item.SwitchSize = EditorGUILayout.Vector2Field("스위치 크기", item.SwitchSize);
                    item.SwitchRotation = EditorGUILayout.FloatField("스위치 기울기", item.SwitchRotation);
                    item.SwitchEnabled = EditorGUILayout.Toggle("스위치 사용", item.SwitchEnabled);
                }
            }
            bool singleton = PrototypeMapDraftStore.IsSingleton(item.FeatureId);
            if (!singleton) item.Enabled = EditorGUILayout.ToggleLeft("게임에서 사용하기", item.Enabled);
            EditorGUIUtility.labelWidth = oldWidth;
            bool fieldsChanged = EditorGUI.EndChangeCheck();
            if (fieldsChanged || before != JsonUtility.ToJson(item)) { draftStore.SaveDraft(); easyErrors = null; Repaint(); }
            EditorGUILayout.Space(8f);
            if (GUILayout.Button("선택한 기능 크게 보기", GUILayout.Height(27f))) draftCanvas.Frame(new[] { item });
            using (new EditorGUI.DisabledScope(singleton || item.IsExisting))
                if (GUILayout.Button("하나 더 복사하기", GUILayout.Height(27f)))
                    Run(() => { selectedDraftId = draftStore.Duplicate(item).Id; });
            if (GUILayout.Button("이 기능의 배치 취소", GUILayout.Height(27f)))
                Run(() => { draftStore.Remove(item); selectedDraftId = draftStore.Items.LastOrDefault()?.Id; notice = "선택한 배치안을 취소했습니다."; });
            if (singleton) EditorGUILayout.LabelField("이 기능은 스테이지에 하나만 둡니다. 기존 위치를 옮기는 방식으로 적용됩니다.", EditorStyles.wordWrappedMiniLabel);
        }

        private void DrawEasyPlatform(PrototypeMapDraftItem item)
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("어느 쪽으로 움직일까요?", EditorStyles.boldLabel);
            Vector2 delta = item.Destination - item.Position;
            float distance = Mathf.Max(0.5f, delta.magnitude);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("← 왼쪽")) item.Destination = item.Position + Vector2.left * distance;
                if (GUILayout.Button("오른쪽 →")) item.Destination = item.Position + Vector2.right * distance;
                if (GUILayout.Button("위 ↑")) item.Destination = item.Position + Vector2.up * distance;
                if (GUILayout.Button("아래 ↓")) item.Destination = item.Position + Vector2.down * distance;
            }
            EditorGUI.BeginChangeCheck();
            float newDistance = EditorGUILayout.Slider("이동 거리", distance, Mathf.Min(0.5f, distance), Mathf.Max(20f, distance));
            if (EditorGUI.EndChangeCheck())
            {
                delta = item.Destination - item.Position;
                item.Destination = item.Position + (delta.sqrMagnitude > 0.001f ? delta.normalized : Vector2.right) * newDistance;
            }
            item.MoveSpeed = EditorGUILayout.Slider("느리게 ↔ 빠르게", item.MoveSpeed, Mathf.Min(0.2f, item.MoveSpeed), Mathf.Max(8f, item.MoveSpeed));
            EditorGUILayout.LabelField("도착점 표식을 직접 끌면 대각선 이동도 만들 수 있습니다.", easyBodyStyle);
        }

        private void DrawEasyReview(PrototypeWorldAuthoring world, bool canEdit)
        {
            easyReviewScroll = EditorGUILayout.BeginScrollView(easyReviewScroll);
            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField(draftStore.Items.Count > 0 ? "실제 맵에 넣기 전에 확인하세요." : lastAppliedCount > 0 ? "배치를 적용했습니다." : "아직 적용할 기능이 없습니다.", easyTitleStyle);
            if (draftStore.Items.Count > 0)
            {
                int additions = draftStore.Items.Count(i => !i.IsExisting);
                EditorGUILayout.LabelField($"새로 넣을 기능 {additions}개  /  기존 기능 수정 {draftStore.Items.Count - additions}개", easyBodyStyle);
                foreach (var item in draftStore.Items)
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        using (new EditorGUILayout.VerticalScope())
                        {
                            EditorGUILayout.LabelField((item.IsExisting ? "수정" : "추가") + " · " + EasyName(item.FeatureId) + " · " + item.Name, EditorStyles.boldLabel);
                            string summary = item.FeatureId == "platform" ? "발판과 왕복 도착점을 함께 적용합니다." : item.FeatureId == "door" ? "문과 스위치를 연결해서 적용합니다." : EasyHelp(item.FeatureId);
                            EditorGUILayout.LabelField(summary + (item.Enabled ? "" : "  [게임에서 사용 꺼짐]"), easyBodyStyle);
                        }
                        if (GUILayout.Button("다시 수정", GUILayout.Width(85f), GUILayout.Height(29f)))
                        {
                            selectedDraftId = item.Id;
                            draftCanvas.Center = item.Position;
                            ChangeEasyStep(1, world);
                        }
                    }
                }
                EditorGUILayout.Space(6f);
                if (easyErrors == null)
                    EditorGUILayout.HelpBox("배치가 변경되었습니다. 아래 버튼으로 설정·연결을 다시 점검하세요. 씬에 적용할 때도 자동 점검합니다.", MessageType.Info);
                else if (easyErrors.Count > 0)
                    EditorGUILayout.HelpBox("적용 전에 확인할 내용\n" + string.Join("\n", easyErrors), MessageType.Warning);
                else EditorGUILayout.HelpBox("설정·연결 점검을 통과했습니다. 실제로 지나갈 수 있는지는 적용 후 플레이로 확인하세요.", MessageType.Info);
                if (GUILayout.Button("설정·연결 다시 점검", GUILayout.Height(27f))) easyErrors = draftStore.Validate(world);
                EditorGUILayout.LabelField("씬에 적용하면 위 목록의 기능이 실제 맵에 반영됩니다. 적용한 배치는 Ctrl+Z로 한 번에 되돌릴 수 있습니다.", easyBodyStyle);
            }
            else if (lastAppliedCount > 0)
            {
                EditorGUILayout.HelpBox($"{lastAppliedCount}개 기능을 씬에 반영했습니다. Unity 씬에서 배치를 확인하고 저장한 뒤 Play로 이동·장치 작동을 확인하세요.", MessageType.Info);
                using (new EditorGUI.DisabledScope(!canEdit))
                    if (GUILayout.Button("씬 저장하기", GUILayout.Height(34f))) Run(() =>
                    {
                        bool saved = EditorSceneManager.SaveScene(world.gameObject.scene);
                        notice = saved ? "씬을 저장했습니다. 엑셀은 기존 자동 동기화 설정에 따라 반영됩니다." : "씬 저장이 취소되었습니다.";
                    });
            }
            else EditorGUILayout.LabelField("1단계에서 기능을 고른 뒤 배치판에 놓아보세요.", easyBodyStyle);
            EditorGUILayout.EndScrollView();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("← 배치 계속하기", GUILayout.Height(38f))) ChangeEasyStep(draftStore.Items.Count > 0 ? 1 : 0, world);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(!canEdit || draftStore.Items.Count == 0))
                    if (GUILayout.Button($"씬에 적용 ({draftStore.Items.Count}개)", GUILayout.Width(265f), GUILayout.Height(38f)))
                        Run(() =>
                        {
                            easyErrors = draftStore.Validate(world);
                            if (easyErrors.Count > 0) { notice = "위의 점검 내용을 수정한 뒤 다시 적용하세요."; return; }
                            lastAppliedCount = draftStore.Apply(world);
                            selectedDraftId = null;
                            armedFeature = null;
                            notice = null;
                            Repaint();
                        });
            }
        }
    }
}
