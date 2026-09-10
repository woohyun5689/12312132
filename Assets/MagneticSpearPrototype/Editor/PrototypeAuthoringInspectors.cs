using System;
using System.Linq;
using MagneticSpearPrototype;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MagneticSpearPrototypeEditor
{
    // Authoring data remains unchanged; these inspectors localize its existing
    // fields and explain what the runtime builder actually consumes.
    internal static class PrototypeAuthoringInspectorLabels
    {
        public static readonly string[] PieceNames =
        {
            "일반 지형 · 창 고정 불가", "자성 고정점 · 창 고정 가능", "위험 구역 · 즉시 재시작",
            "장식 보 · 기존 편집 표식", "장식 케이블 · 기존 편집 표식", "이동 발판 · 자성 왕복",
            "잠긴 문", "문 스위치 · 창으로 작동"
        };

        public static readonly string[] SpawnNames =
        {
            "플레이어 시작점", "일반 적 배치", "보스 배치", "기록 코어 · 클리어 목표",
            "체크포인트 · 재시작 지점", "안내 문구 구역", "카메라 시작점"
        };

        public static readonly string[] ThemeNames =
        {
            "미지정 · 기본 배경으로 대체", "지하 시장", "산업 항구", "부산 항구", "서울 비"
        };

        public static readonly string[] EnemyNames = { "철편 군집체", "자화 경비체", "중갑 파쇄체" };

        public static string PieceName(PrototypeLevelPieceKind kind) => NameAt(PieceNames, (int)kind);
        public static string SpawnName(PrototypeSpawnKind kind) => NameAt(SpawnNames, (int)kind);
        public static string ThemeName(PrototypeBackgroundTheme theme) => NameAt(ThemeNames, (int)theme);

        private static string NameAt(string[] names, int index) =>
            index >= 0 && index < names.Length ? names[index] : "알 수 없는 종류";

        public static void EnumField(SerializedObject data, string propertyName, string label, string[] names)
        {
            var property = data.FindProperty(propertyName);
            EditorGUI.BeginChangeCheck();
            var value = EditorGUILayout.Popup(label, property.intValue, names);
            if (EditorGUI.EndChangeCheck())
            {
                property.intValue = value;
            }
        }

        public static void Field(SerializedObject data, string propertyName, string label, string tooltip = "")
        {
            EditorGUILayout.PropertyField(data.FindProperty(propertyName), new GUIContent(label, tooltip), true);
        }

        public static void StableId(SerializedObject data, string propertyName, string sheet)
        {
            using (new EditorGUI.DisabledScope(true))
            {
                Field(data, propertyName, "엑셀 연결 ID", "이 값으로 엑셀의 동일한 행과 연결됩니다.");
            }

            EditorGUILayout.HelpBox($"엑셀 「{sheet}」 시트와 연결됩니다. ID는 연결 보존을 위해 읽기 전용입니다. " +
                                    "위치·설정을 편집한 뒤 씬을 저장하세요. 자동 저장 동기화가 켜져 있어야 엑셀에 반영됩니다.",
                MessageType.Info);
        }

        public static PrototypeWorldAuthoring CheckWorld(Component component)
        {
            var world = component.GetComponentInParent<PrototypeWorldAuthoring>(true);
            if (world == null)
            {
                EditorGUILayout.HelpBox("스테이지 관리 오브젝트의 자식이 아닙니다. 현재 런타임 생성/엑셀 내보내기에서 " +
                                        "누락될 수 있습니다. PrototypeWorldAuthoring이 있는 오브젝트 아래로 옮기세요.",
                    MessageType.Warning);
            }
            else if (!component.gameObject.activeInHierarchy)
            {
                EditorGUILayout.HelpBox("오브젝트 또는 상위 오브젝트가 비활성 상태입니다. 플레이할 때 배치 기능이 생성되지 않습니다.",
                    MessageType.Warning);
            }

            if (Application.isPlaying)
            {
                EditorGUILayout.HelpBox("재생 중에는 편집 표식 변경이 이미 생성된 플레이 오브젝트에 즉시 적용되지 않습니다. " +
                                        "배치는 재생을 종료한 뒤 수정하고 다시 플레이해 확인하세요.", MessageType.Warning);
            }
            return world;
        }

        public static void TransformHelp(bool sizeUsed)
        {
            EditorGUILayout.HelpBox(sizeUsed
                    ? "이동 도구(W)로 중심 위치, 크기 도구(R)로 가로·세로 크기, 회전 도구(E)로 Z 회전을 조절합니다. " +
                      "상위 오브젝트의 크기도 최종 크기에 포함됩니다."
                    : "이동 도구(W)로 배치 위치를 조절합니다. 크기·회전은 플레이 중 생성되는 캐릭터 크기나 판정 범위를 바꾸지 않습니다.",
                MessageType.None);
        }

        public static void SceneLabel(Vector3 position, string text)
        {
            Handles.Label(position, text, EditorStyles.whiteLabel);
        }
    }

    [CustomEditor(typeof(PrototypeLevelPieceAuthoring))]
    public sealed class PrototypeLevelPieceAuthoringInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            var piece = (PrototypeLevelPieceAuthoring)target;
            serializedObject.Update();
            EditorGUILayout.LabelField("맵 기능 오브젝트", EditorStyles.boldLabel);
            PrototypeAuthoringInspectorLabels.EnumField(serializedObject, "kind", "기능 종류",
                PrototypeAuthoringInspectorLabels.PieceNames);
            var kind = (PrototypeLevelPieceKind)serializedObject.FindProperty("kind").intValue;
            var exportsToObjectSheet = kind == PrototypeLevelPieceKind.MovingPlatform ||
                kind == PrototypeLevelPieceKind.LockedDoor || kind == PrototypeLevelPieceKind.DoorSwitch;
            if (exportsToObjectSheet)
            {
                PrototypeAuthoringInspectorLabels.StableId(serializedObject, "objectId", "스테이지 오브젝트");
            }
            else
            {
                using (new EditorGUI.DisabledScope(true))
                    PrototypeAuthoringInspectorLabels.Field(serializedObject, "objectId", "기존 편집 표식 ID");
                EditorGUILayout.HelpBox("이 종류의 기존 표식은 엑셀 「스테이지 오브젝트」 내보내기 대상이 아닙니다. " +
                    "길·벽·고리·위험 구역은 타일맵과 「타일 배치」/「지형 속성」에서 관리합니다.", MessageType.Info);
            }
            EditorGUILayout.HelpBox(Description(kind), MessageType.Info);
            PrototypeAuthoringInspectorLabels.TransformHelp(true);
            PrototypeAuthoringInspectorLabels.Field(serializedObject, "color", "편집 표식 색상",
                "씬 기즈모 색상입니다. 일반 지형·잠긴 문·문 스위치의 런타임 기본 도형 색상에도 사용됩니다. " +
                "자성 고정점·이동 발판은 런타임 고정 색상, 위험 구역은 보이지 않는 판정입니다.");

            if (kind == PrototypeLevelPieceKind.MagneticAnchor)
            {
                PrototypeAuthoringInspectorLabels.Field(serializedObject, "passThroughPlayer", "플레이어 통과 허용",
                    "켜면 창은 고정할 수 있지만 플레이어는 통과합니다. 매달리기용 고리에 사용하세요.");
            }
            else if (kind == PrototypeLevelPieceKind.MovingPlatform)
            {
                PrototypeAuthoringInspectorLabels.Field(serializedObject, "moveSpeed", "왕복 이동 속도",
                    "월드 거리/초 기준의 이동 속도 계수입니다. 양 끝에서는 부드럽게 감속·가속합니다.");
                PrototypeAuthoringInspectorLabels.Field(serializedObject, "target", "도착점 오브젝트",
                    "이 Transform의 월드 X/Y 위치까지 왕복합니다. 자기 자신의 위치가 출발점입니다.");
            }
            else if (kind == PrototypeLevelPieceKind.DoorSwitch)
            {
                PrototypeAuthoringInspectorLabels.Field(serializedObject, "linkedPiece", "열어 줄 잠긴 문",
                    "잠긴 문 종류인 맵 기능 오브젝트를 넣으세요. 창이 스위치에 꽂히면 해당 문의 충돌을 해제합니다.");
            }

            serializedObject.ApplyModifiedProperties();
            var world = PrototypeAuthoringInspectorLabels.CheckWorld(piece);
            if (exportsToObjectSheet && string.IsNullOrWhiteSpace(piece.ObjectId))
            {
                EditorGUILayout.HelpBox("아직 연결 ID가 없습니다. 정상적으로 씬을 엑셀로 내보내면 ID가 부여됩니다.", MessageType.Info);
            }
            else if (world != null && world.Pieces.Count(other => other != null &&
                         string.Equals(other.ObjectId, piece.ObjectId, StringComparison.OrdinalIgnoreCase)) > 1)
            {
                EditorGUILayout.HelpBox("동일한 연결 ID를 가진 오브젝트가 있습니다. 저장 동기화가 중복 ID를 정리하는지 확인하세요. " +
                                        "새 기능은 맵 제작 도우미에서 추가하면 고유 ID로 만들어집니다.", MessageType.Warning);
            }
            DrawLinkWarnings(piece, world);
        }

        private static string Description(PrototypeLevelPieceKind kind)
        {
            return kind switch
            {
                PrototypeLevelPieceKind.Ground => "서 있을 수 있는 일반 바닥/벽입니다. 창은 꽂히지 않습니다. " +
                    "현재 타일맵이 정적 지형을 담당하는 스테이지에서는 이 기존 표식 대신 타일맵과 엑셀 「지형 속성」을 사용하세요.",
                PrototypeLevelPieceKind.MagneticAnchor => "창을 꽂고 끌어당기기 이동을 할 수 있는 자성 면입니다. " +
                    "플레이어 통과 여부를 선택할 수 있습니다. 타일맵이 정적 지형을 담당하면 해당 타일의 「지형 속성」으로 설정해야 합니다.",
                PrototypeLevelPieceKind.Hazard => "플레이어가 닿으면 체크포인트로 재시작하는 위험 판정입니다. " +
                    "체력 피해를 조금씩 주는 기능은 아닙니다. 타일맵이 정적 지형을 담당하면 위험 타일의 「지형 속성」으로 설정하세요.",
                PrototypeLevelPieceKind.SupportBeam or PrototypeLevelPieceKind.DecorationCable =>
                    "기존 회색 상자 맵의 장식 표식입니다. 현재 플레이에서는 별도 장식을 생성하지 않습니다. " +
                    "장식 이미지는 SpriteRenderer 또는 장식 타일맵으로 배치하세요.",
                PrototypeLevelPieceKind.MovingPlatform => "출발점과 도착점 사이를 반복 왕복하는 발판입니다. " +
                    "플레이어 충돌과 창 고정이 가능합니다. 씬의 도착점 손잡이를 드래그해 이동 경로를 조절할 수 있습니다.",
                PrototypeLevelPieceKind.LockedDoor => "플레이어를 가로막는 문입니다. 문 스위치의 「열어 줄 잠긴 문」에 이 오브젝트를 연결하세요. " +
                    "스위치 작동 후 충돌이 해제되고 문이 흐려집니다.",
                PrototypeLevelPieceKind.DoorSwitch => "창을 꽂으면 연결된 문의 잠금을 한 번 해제합니다. " +
                    "연결할 문을 지정해야 작동하며, 창을 회수해도 다시 잠기지 않습니다.",
                _ => "지원되는 기능 종류를 선택하세요."
            };
        }

        private static void DrawLinkWarnings(PrototypeLevelPieceAuthoring piece, PrototypeWorldAuthoring world)
        {
            if (piece.Kind == PrototypeLevelPieceKind.MovingPlatform)
            {
                if (piece.Target == null)
                    EditorGUILayout.HelpBox("도착점이 없어 발판이 움직이지 않습니다. 별도 빈 오브젝트를 만들고 도착점으로 지정하세요.", MessageType.Warning);
                else if (piece.Target == piece.transform || Vector2.Distance(piece.WorldPosition, piece.Target.position) < 0.01f)
                    EditorGUILayout.HelpBox("출발점과 도착점이 같습니다. 도착점을 다른 위치로 이동하세요.", MessageType.Warning);
                else if (piece.Target.gameObject.scene != piece.gameObject.scene)
                    EditorGUILayout.HelpBox("도착점이 다른 씬 또는 프로젝트 에셋에 있습니다. 같은 씬의 Transform을 지정하세요.", MessageType.Warning);
            }
            if (piece.Kind != PrototypeLevelPieceKind.DoorSwitch) return;
            if (piece.LinkedPiece == null)
                EditorGUILayout.HelpBox("연결된 문이 없습니다. 「열어 줄 잠긴 문」에 잠긴 문 오브젝트를 넣으세요.", MessageType.Warning);
            else if (piece.LinkedPiece.Kind != PrototypeLevelPieceKind.LockedDoor)
                EditorGUILayout.HelpBox("연결된 오브젝트가 잠긴 문 종류가 아닙니다. 잘못된 오브젝트의 충돌을 끌 수 있으므로 잠긴 문을 연결하세요.", MessageType.Error);
            else if (piece.LinkedPiece.GetComponentInParent<PrototypeWorldAuthoring>(true) != world ||
                     !piece.LinkedPiece.gameObject.activeInHierarchy)
                EditorGUILayout.HelpBox("연결된 문이 같은 스테이지 관리 오브젝트 아래에 없거나 비활성 상태여서 플레이 중 연결되지 않습니다.", MessageType.Warning);
        }

        private void OnSceneGUI()
        {
            var piece = (PrototypeLevelPieceAuthoring)target;
            PrototypeAuthoringInspectorLabels.SceneLabel(piece.transform.position + Vector3.up * (piece.WorldSize.y * 0.5f + 0.3f),
                PrototypeAuthoringInspectorLabels.PieceName(piece.Kind));
            if (piece.Kind == PrototypeLevelPieceKind.DoorSwitch && piece.LinkedPiece != null)
            {
                using (new Handles.DrawingScope(new Color(1f, 0.78f, 0.25f)))
                    Handles.DrawDottedLine(piece.transform.position, piece.LinkedPiece.transform.position, 5f);
                PrototypeAuthoringInspectorLabels.SceneLabel(piece.LinkedPiece.transform.position, "연결된 문: " + piece.LinkedPiece.name);
            }
            if (piece.Kind != PrototypeLevelPieceKind.MovingPlatform || piece.Target == null) return;
            var destination = piece.Target;
            PrototypeAuthoringInspectorLabels.SceneLabel(destination.position + Vector3.up * 0.3f, "왕복 도착점 · 드래그하여 이동");
            using (new Handles.DrawingScope(Color.cyan))
                Handles.DrawDottedLine(piece.transform.position, destination.position, 5f);
            if (Application.isPlaying || destination == piece.transform || destination.gameObject.scene != piece.gameObject.scene) return;
            EditorGUI.BeginChangeCheck();
            var position = Handles.PositionHandle(destination.position, Quaternion.identity);
            if (!EditorGUI.EndChangeCheck()) return;
            Undo.RecordObject(destination, "이동 발판 도착점 이동");
            position.z = destination.position.z;
            destination.position = position;
            PrefabUtility.RecordPrefabInstancePropertyModifications(destination);
            EditorSceneManager.MarkSceneDirty(destination.gameObject.scene);
        }
    }

    [CustomEditor(typeof(PrototypeSpawnAuthoring))]
    public sealed class PrototypeSpawnAuthoringInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            var spawn = (PrototypeSpawnAuthoring)target;
            serializedObject.Update();
            EditorGUILayout.LabelField("캐릭터 / 진행 기능 배치", EditorStyles.boldLabel);
            PrototypeAuthoringInspectorLabels.StableId(serializedObject, "spawnId", "스테이지 배치 지점");
            PrototypeAuthoringInspectorLabels.EnumField(serializedObject, "kind", "배치 종류", PrototypeAuthoringInspectorLabels.SpawnNames);
            var kind = (PrototypeSpawnKind)serializedObject.FindProperty("kind").intValue;
            EditorGUILayout.HelpBox(Description(kind), MessageType.Info);
            PrototypeAuthoringInspectorLabels.TransformHelp(false);
            if (kind == PrototypeSpawnKind.Enemy)
                PrototypeAuthoringInspectorLabels.EnumField(serializedObject, "enemyType", "적 종류", PrototypeAuthoringInspectorLabels.EnemyNames);
            using (new EditorGUI.DisabledScope(kind != PrototypeSpawnKind.Tutorial))
                PrototypeAuthoringInspectorLabels.Field(serializedObject, "areaSize",
                    kind == PrototypeSpawnKind.Tutorial ? "안내 발동 범위 (가로 / 세로)" : "씬 편집 표식 크기 (판정과 별개)",
                    "안내 문구 구역에서만 실제 트리거 크기입니다. 월드 단위이며 Transform Scale과 별개입니다.");
            if (kind == PrototypeSpawnKind.Checkpoint || kind == PrototypeSpawnKind.Tutorial)
                PrototypeAuthoringInspectorLabels.Field(serializedObject, "text",
                    kind == PrototypeSpawnKind.Checkpoint ? "체크포인트 이름" : "표시할 안내 문구",
                    "대사 시트에 같은 배치 ID의 활성 대사가 있으면 그 대사가 우선합니다.");
            serializedObject.ApplyModifiedProperties();
            var world = PrototypeAuthoringInspectorLabels.CheckWorld(spawn);
            if (string.IsNullOrWhiteSpace(spawn.SpawnId))
                EditorGUILayout.HelpBox("아직 연결 ID가 없습니다. 정상적으로 씬을 엑셀로 내보내면 ID가 부여됩니다.", MessageType.Info);
            else if (world != null && world.Spawns.Count(other => other != null &&
                         string.Equals(other.SpawnId, spawn.SpawnId, StringComparison.OrdinalIgnoreCase)) > 1)
                EditorGUILayout.HelpBox("동일한 연결 ID의 배치 지점이 있습니다. 저장 동기화 후 고유 ID가 되었는지 확인하세요.", MessageType.Warning);
            if (world != null && IsSingleKind(spawn.Kind) && world.Spawns.Count(other => other != null &&
                    other.gameObject.activeInHierarchy && other.Kind == spawn.Kind) > 1)
                EditorGUILayout.HelpBox("이 종류는 스테이지당 한 곳만 사용됩니다. 현재 여러 곳이 있어 계층 순서상 첫 활성 배치 지점이 선택됩니다.", MessageType.Warning);
        }

        private static bool IsSingleKind(PrototypeSpawnKind kind) => kind == PrototypeSpawnKind.Player ||
            kind == PrototypeSpawnKind.Boss || kind == PrototypeSpawnKind.RecordCore || kind == PrototypeSpawnKind.CameraStart;

        private static string Description(PrototypeSpawnKind kind) => kind switch
        {
            PrototypeSpawnKind.Player => "플레이어의 시작 위치이자 첫 재시작 위치입니다. 발바닥 위치를 바닥 바로 위에 놓으세요. " +
                "이동·전투 능력치는 엑셀 「플레이어 이동」과 「플레이어 전투」에서 조절합니다.",
            PrototypeSpawnKind.Enemy => "이 위치에 일반 적 한 마리가 생성됩니다. 발바닥 위치 기준입니다. " +
                "적 종류를 선택하고 체력·공격력·감지/이동 범위는 엑셀 「적 능력치」에서 조절하세요.",
            PrototypeSpawnKind.Boss => "보스가 생성될 발바닥 위치입니다. 스테이지당 첫 활성 보스 지점만 사용합니다. " +
                "전투 시작 영역은 발밑 기준 X -8~+9, Y -3.55~+4.45입니다. 씬의 분홍 테두리로 표시됩니다. " +
                "배치 위치를 옮기면 전투/복구 영역도 따라갑니다. 엑셀은 활성 보스 지점을 정확히 하나 요구합니다.",
            PrototypeSpawnKind.RecordCore => "보스를 처치한 뒤 나타나는 클리어 목표의 중심 위치입니다. " +
                "상호작용 키·거리·사용 여부는 엑셀 「아이템」에서 조절합니다. 이 영역 크기가 획득 거리는 아닙니다.",
            PrototypeSpawnKind.Checkpoint => "통과하면 이후 재시작 위치가 이 Transform 위치로 바뀝니다. " +
                "실제 발동 판정은 가로 1.35 × 세로 3.2, 중심은 이 위치보다 Y +1.35입니다. " +
                "씬의 노란 실제 판정 테두리를 확인하고 바닥 바로 위에 배치하세요. 표식 크기는 판정에 적용되지 않습니다.",
            PrototypeSpawnKind.Tutorial => "플레이어가 지정 범위에 처음 들어오면 안내 문구를 표시합니다. " +
                "범위는 아래 가로/세로 값이며 위치가 중심입니다. 대사 시트에서 같은 배치 ID의 대사도 수정할 수 있습니다.",
            PrototypeSpawnKind.CameraStart => "플레이 시작 화면과 배경 정렬의 기준 위치입니다. " +
                "현재 카메라가 붙어 있으면 그 카메라를 사용합니다. 화면 비율·추적 경계는 엑셀 「스테이지」에서 조절하세요.",
            _ => "지원되는 배치 종류를 선택하세요."
        };

        private void OnSceneGUI()
        {
            var spawn = (PrototypeSpawnAuthoring)target;
            var position = spawn.transform.position;
            PrototypeAuthoringInspectorLabels.SceneLabel(position + Vector3.up * 0.25f,
                PrototypeAuthoringInspectorLabels.SpawnName(spawn.Kind));
            if (spawn.Kind == PrototypeSpawnKind.Checkpoint)
            {
                using (new Handles.DrawingScope(new Color(1f, 0.8f, 0.1f)))
                    Handles.DrawWireCube(position + Vector3.up * 1.35f, new Vector3(1.35f, 3.2f, 0f));
                PrototypeAuthoringInspectorLabels.SceneLabel(position + Vector3.up * 3.05f, "실제 체크포인트 판정 1.35 × 3.2");
            }
            else if (spawn.Kind == PrototypeSpawnKind.Tutorial)
            {
                using (new Handles.DrawingScope(Color.cyan))
                    Handles.DrawWireCube(position, new Vector3(spawn.AreaSize.x, spawn.AreaSize.y, 0f));
                PrototypeAuthoringInspectorLabels.SceneLabel(position + Vector3.up * (spawn.AreaSize.y * 0.5f + 0.25f), "실제 안내 발동 범위");
            }
            else if (spawn.Kind == PrototypeSpawnKind.Boss)
            {
                var bounds = MagneticBoss.EncounterBoundsAt(position);
                using (new Handles.DrawingScope(new Color(1f, 0.25f, 0.7f)))
                    Handles.DrawWireCube(new Vector3(bounds.center.x, bounds.center.y, position.z), new Vector3(bounds.width, bounds.height, 0f));
                PrototypeAuthoringInspectorLabels.SceneLabel(new Vector3(bounds.xMin, bounds.yMax, position.z), "보스 전투 시작 범위 · 시작점과 함께 이동");
            }
        }
    }

    [CustomEditor(typeof(PrototypeWorldAuthoring))]
    public sealed class PrototypeWorldAuthoringInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            var world = (PrototypeWorldAuthoring)target;
            serializedObject.Update();
            EditorGUILayout.LabelField("스테이지 관리", EditorStyles.boldLabel);
            PrototypeAuthoringInspectorLabels.StableId(serializedObject, "stageId", "스테이지");
            PrototypeAuthoringInspectorLabels.EnumField(serializedObject, "stageBackgroundTheme", "스테이지 배경 테마",
                PrototypeAuthoringInspectorLabels.ThemeNames);
            serializedObject.ApplyModifiedProperties();
            EditorGUILayout.HelpBox("맵 기능과 배치 지점은 이 오브젝트의 자식으로 놓으세요. " +
                "Tools → 자기창 → 맵 제작 도우미에서 기존 기능을 추가할 수 있습니다. " +
                "플레이어·보스·기록 코어·카메라 시작점은 각각 첫 활성 지점 한 곳을 사용합니다.", MessageType.Info);
            EditorGUILayout.HelpBox("배경은 스테이지 시작 시 결정됩니다. 같은 스테이지를 이동하거나 체크포인트를 지나도 테마가 바뀌지 않습니다. " +
                "불러온 엑셀 데이터가 우선하므로 여기서 수정한 테마는 씬 저장 동기화를 마친 뒤 확인하세요. " +
                "레이어 속도·투명도·위치 보정은 엑셀 「스테이지 배경」에서 조절합니다.", MessageType.Info);
            EditorGUILayout.LabelField("하위 맵 기능", world.Pieces.Length.ToString());
            EditorGUILayout.LabelField("하위 배치 지점", world.Spawns.Length.ToString());
            EditorGUILayout.LabelField("하위 배경 가이드", world.Zones.Length.ToString());
            if (world.FindSpawn(PrototypeSpawnKind.Player) == null)
                EditorGUILayout.HelpBox("활성 플레이어 시작점이 없습니다. 현재 런타임은 기본 좌표를 대신 사용합니다. 기존 플레이어의 활성 상태와 저작 루트 위치를 확인하세요.", MessageType.Warning);
        }
    }

    [CustomEditor(typeof(PrototypeBackgroundZoneAuthoring))]
    public sealed class PrototypeBackgroundZoneAuthoringInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            var zone = (PrototypeBackgroundZoneAuthoring)target;
            serializedObject.Update();
            EditorGUILayout.LabelField("배경 구도 가이드", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("씬에서 배경 구도를 살펴보는 편집 가이드입니다. " +
                "이 영역 진입은 배경 전환이나 섞기 효과를 발생시키지 않습니다. " +
                "스테이지 테마는 스테이지 관리/엑셀에서 설정하세요.", MessageType.Info);
            PrototypeAuthoringInspectorLabels.EnumField(serializedObject, "theme", "가이드 테마", PrototypeAuthoringInspectorLabels.ThemeNames);
            PrototypeAuthoringInspectorLabels.Field(serializedObject, "feather", "가이드 바깥 여백",
                "씬의 바깥 테두리에만 적용되는 여백입니다. 실제 배경 전환 거리가 아닙니다.");
            using (new EditorGUI.DisabledScope(true))
                PrototypeAuthoringInspectorLabels.Field(serializedObject, "anchor", "기존 정렬 기준 (참고)",
                    "현재 스테이지 패럴랙스는 카메라 시작점과 엑셀 위치 보정을 기준으로 정렬합니다.");
            serializedObject.ApplyModifiedProperties();
            EditorGUILayout.HelpBox("이동(W)으로 가이드 중심, 크기(R)로 가이드 가로·세로를 조절합니다. " +
                "이 크기는 실제 배경 스프라이트 크기가 아닙니다. " +
                "패럴랙스 위치는 카메라 시작점과 엑셀 「스테이지 배경」의 위치 보정으로 조절하세요.", MessageType.None);
            PrototypeAuthoringInspectorLabels.CheckWorld(zone);
            var bounds = zone.Bounds;
            EditorGUILayout.LabelField("가이드 월드 크기", $"{bounds.width:0.##} × {bounds.height:0.##}");
        }

        private void OnSceneGUI()
        {
            var zone = (PrototypeBackgroundZoneAuthoring)target;
            PrototypeAuthoringInspectorLabels.SceneLabel(zone.transform.position,
                "배경 구도 가이드 · " + PrototypeAuthoringInspectorLabels.ThemeName(zone.Theme) + "\n영역 진입으로 배경이 전환되지 않음");
        }
    }
}
