using System;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Explicit editing transactions, never a per-frame Scene builder.</summary>
    public sealed class FoundryBackdropWorkbench : EditorWindow
    {
        private Vector2 scroll;
        private string message = "배경만 편집합니다. 길·벽 타일, 충돌체, 카메라 설정은 바꾸지 않습니다.";
        private readonly Vector2[] offsets = new Vector2[3];
        private readonly float[] scales = { 1f, 1f, 1f };
        private FoundryBackdropLayers loadedBackdrop;

        [MenuItem("Tools/자기창/배경 편집 도우미")]
        public static void Open() => GetWindow<FoundryBackdropWorkbench>("배경 편집 도우미").Show();

        [CliCommand("foundry_open_background_workbench", "Open the Korean background-only Scene editing and roof-reconnection helper. Does not apply or save anything.")]
        public static object OpenCommand() { Open(); return new { opened = true, edited = false, saved = false }; }

        private void OnGUI()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var layout = stage ? stage.GetComponentInChildren<FoundryBackdropDepthLayout>() : null;
            var backdrop = stage ? stage.GetComponentInChildren<FoundryBackdropLayers>(true) : null;
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("내가 배치하고, 버튼으로 확정하는 배경", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("1. 편집 시작 → 2. 씬에서 배경 이동·크기 조절 또는 복제 → 3. 현재 배치 확정\n지붕을 바꿨다면 ‘지붕 다시 연결’을 누르세요. 저장은 확인 후 Ctrl+S입니다.", MessageType.Info);
            if (!layout || !backdrop)
            {
                EditorGUILayout.HelpBox("IronFoundry 씬의 활성 도시 배경과 3중 원경이 필요합니다.", MessageType.Warning);
                EditorGUILayout.EndScrollView(); return;
            }
            if (loadedBackdrop != backdrop) { loadedBackdrop = backdrop; ReadLayerValues(backdrop); }
            var registration = layout.InspectRegistration();
            EditorGUILayout.LabelField($"등록된 배경 {registration.registered}개 · 미등록 {registration.unregisteredActive}개 · 삭제된 참조 {registration.missingReferences}개");
            var parallaxIntegrity = backdrop.InspectParallaxIntegrity();
            EditorGUILayout.LabelField($"원경 27조각: 참조 {parallaxIntegrity.references}/27 · 누락 이미지 {parallaxIntegrity.missingSprites} · 비활성 {parallaxIntegrity.inactive} · 표시 꺼짐 {parallaxIntegrity.disabled}");
            bool preview = EditorGUILayout.ToggleLeft("현재 씬 편집 구역에 원경 미리보기 (게임 카메라/저장 배치 변경 없음)", FoundryParallaxScenePreview.Enabled);
            if (preview != FoundryParallaxScenePreview.Enabled) FoundryParallaxScenePreview.SetEnabled(preview);
            if (preview && FoundryParallaxScenePreview.PausedForDirectEditing(backdrop))
                EditorGUILayout.HelpBox("실제 원경 조각을 선택했거나 직접 옮기는 중이므로 미리보기를 잠시 멈췄습니다. 현재 배치를 확정하고 조각 선택을 해제하면 현재 편집 구역 미리보기가 다시 보입니다.", MessageType.Info);
            bool pending = layout.HasPendingManualEdits || backdrop.HasPendingManualEdits;
            EditorGUILayout.LabelField(pending ? "상태: 직접 편집한 내용이 있습니다. 확정하면 다음 플레이에도 유지됩니다." : "상태: 현재 배치가 보존되어 있습니다.");
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("① 씬에서 직접 배치 시작", GUILayout.Height(30))) Run(layout, backdrop, () =>
                {
                    layout.BeginManualEdit(); backdrop.BeginManualEdit(); Selection.activeGameObject = layout.gameObject;
                    return "편집 중: Hierarchy에서 01/02/03 레이어 안의 배경을 골라 옮기거나 크기를 조절하세요. 자동으로 원위치로 돌리지 않습니다.";
                });
                if (GUILayout.Button("② 추가·삭제·복제한 배경 다시 등록")) Run(layout, backdrop, () =>
                {
                    var report = layout.RebuildRegistration();
                    return $"새 배경 {report.added}개 등록, 사라진 참조 {report.removed}개 정리. 비활성 원본과 철골 마감 자식은 추가하지 않습니다.\n" + string.Join("\n", report.warnings);
                });
                if (GUILayout.Button("③ 현재 배치 확정", GUILayout.Height(30))) Run(layout, backdrop, () =>
                {
                    // Validate/commit the constrained parallax first; errors do not
                    // partially commit the independent static-background transaction.
                    backdrop.CommitManualEdits(); layout.CommitManualEdits(); ReadLayerValues(backdrop);
                    return "현재 배치를 확정했습니다. 직접 옮긴 건물의 이전 지붕 연결은 해제됩니다. 필요하면 아래에서 다시 연결한 뒤 Ctrl+S로 저장하세요.";
                });
                EditorGUILayout.Space(8);
                if (GUILayout.Button("④ 현재 타일맵 기준 지붕 다시 연결")) Run(layout, backdrop, () =>
                {
                    var result = FoundryBackdropRoofPass.Apply();
                    return "지붕 재연결 완료. 4m 이내에 전체 폭을 받치는 지붕이 없으면 수동 위치를 유지하고 경고합니다. ‘배경 검사’에서 확인하세요.\n" + FormatResult(result);
                });
                if (GUILayout.Button("⑤ 잘린 옆끝 철골 마감 갱신")) Run(layout, backdrop, () =>
                {
                    FoundryBackdropEdgeFinishEditor.Apply();
                    return "기존 철골 마감을 현재 원본 크기·배치에 맞춰 갱신했습니다. 새 PNG는 만들지 않습니다.";
                });
                if (GUILayout.Button("현재 타일 기준 표면 표시 다시 생성")) Run(layout, backdrop, () =>
                {
                    return "길·벽의 충돌과 타일은 그대로 두고 현재 노출면의 표시만 갱신했습니다.\n" + FormatResult(FoundrySurfaceReadabilityPass.Apply());
                });
                EditorGUILayout.HelpBox("새 건물·소품은 ‘공간 배경’의 구역별 01 / 02 / 03 레이어 안에 추가하세요. 콜라이더는 넣지 마세요. 비활성 원본은 보관용이며 다시 켠 뒤 등록할 수 있습니다.", MessageType.None);
                EditorGUILayout.Space(8);
                EditorGUILayout.LabelField("이어지는 원경 · 레이어 전체 위치와 크기", EditorStyles.boldLabel);
                if (!parallaxIntegrity.Valid) EditorGUILayout.HelpBox(string.Join("\n", parallaxIntegrity.failures), MessageType.Warning);
                if (GUILayout.Button("누락되거나 꺼진 원경 조각만 복구 (Undo 가능)"))
                {
                    try { message = FormatResult(FoundryParallaxMaintenance.Repair(backdrop)); }
                    catch (Exception e) { message = e.Message; }
                }
                EditorGUILayout.HelpBox("삭제·누락 조각은 자동으로 다시 만들지 않습니다. 위 복구 버튼만 기존 원본으로 되살립니다. 정상 조각의 위치, 카메라, 배경 이동 속도는 바꾸지 않으며 저장은 Ctrl+S입니다.", MessageType.None);
                EditorGUILayout.HelpBox("원경은 레이어마다 9장씩 이어집니다. 씬에서 한 레이어의 대표 1장만 옮기고 X/Y 크기를 같은 비율로 바꾼 뒤 확정하거나, 아래 공통값을 사용하세요. 여러 장을 서로 다르게 고치면 확정을 중단하고 현재 편집을 보존합니다.\n세로 위치와 최소 크기는 화면에 반복선·빈틈이 생기지 않는 범위로 제한됩니다.", MessageType.Info);
                string[] names = { "원경 · 가장 먼 도시", "중경 · 중간 도시", "근경 · 가까운 도시" };
                for (int i = 0; i < 3; i++)
                {
                    EditorGUILayout.LabelField(names[i]);
                    offsets[i] = EditorGUILayout.Vector2Field("공통 위치 보정 (m)", offsets[i]);
                    scales[i] = EditorGUILayout.FloatField("공통 크기 배율", scales[i]);
                }
                if (GUILayout.Button("입력한 원경 공통값 적용")) Run(layout, backdrop, () =>
                {
                    for (int i = 0; i < 3; i++) if (float.IsNaN(scales[i]) || float.IsInfinity(scales[i]) || scales[i] <= 0f ||
                        float.IsNaN(offsets[i].x) || float.IsInfinity(offsets[i].x) || float.IsNaN(offsets[i].y) || float.IsInfinity(offsets[i].y))
                        throw new InvalidOperationException("위치는 유한한 숫자, 크기는 0보다 큰 숫자로 입력하세요.");
                    for (int i = 0; i < 3; i++) backdrop.SetManualLayerAdjustment(i, offsets[i], scales[i]);
                    return "원경 27장에 레이어별 공통값을 적용했습니다. 카메라와 이동 속도는 바꾸지 않았습니다.";
                });
                if (GUILayout.Button("저장된 원경 공통값 다시 읽기")) ReadLayerValues(backdrop);
            }
            if (GUILayout.Button("배경 검사 · 등록 / 지붕 / 원경 이음새 / 옆끝 마감"))
            {
                try
                {
                    var depth = FoundryBackdropDepthEditor.Checks(); var roofs = FoundryBackdropRoofPass.Check();
                    var finish = FoundryBackdropEdgeFinishEditor.Check(); var parallax = FoundryParallaxMaintenance.Status();
                    Debug.Log("배경 깊이 검사: " + FormatResult(depth));
                    Debug.Log("배경 지붕 검사: " + FormatResult(roofs));
                    Debug.Log("배경 옆끝 마감 검사: " + FormatResult(finish));
                    Debug.Log("원경 27조각 검사: " + FormatResult(parallax));
                    bool passed = Passed(depth) && Passed(roofs) && Passed(finish) && Passed(parallax);
                    message = (passed ? "전체 통과: 등록·지붕·원경·옆끝 마감이 정상입니다." : "연결 수정 필요: 하나 이상의 검사가 통과하지 못했습니다. 편집 확정 → 지붕 재연결 → 옆끝 마감 갱신을 확인하세요.") +
                        "\nConsole에 네 검사 상세 결과를 출력했습니다.";
                }
                catch (Exception e) { message = e.Message; }
            }
            EditorGUILayout.HelpBox("확정하지 않고 Play해도 정적 배경의 직접 배치는 원복하지 않습니다. 원경 1장 편집은 Play에서 임시로 9장에 적용되며, Play를 끝내면 편집 전환 직전의 씬 상태가 돌아옵니다. 여러 장의 충돌하는 편집은 그대로 보존하고 Console에 안내합니다.", MessageType.None);
            EditorGUILayout.HelpBox(message, MessageType.Info);
            EditorGUILayout.EndScrollView();
        }
        private void ReadLayerValues(FoundryBackdropLayers backdrop)
        { for (int i = 0; i < 3; i++) { offsets[i] = backdrop.GetManualLayerOffset(i); scales[i] = backdrop.GetManualLayerScale(i); } }
        private static bool Passed(object result) => result?.GetType().GetProperty("passed")?.GetValue(result) is bool value && value;
        private static string FormatResult(object value)
        {
            if (value == null) return "없음";
            if (value is string text) return text;
            if (value is System.Collections.IEnumerable list)
                return "[" + string.Join(", ", list.Cast<object>().Select(FormatResult)) + "]";
            var type = value.GetType();
            if (type.IsPrimitive || type.IsEnum) return value.ToString();
            var members = type.GetProperties().Where(p => p.GetIndexParameters().Length == 0)
                .Select(p => p.Name + ": " + FormatResult(p.GetValue(value)))
                .Concat(type.GetFields().Select(f => f.Name + ": " + FormatResult(f.GetValue(value))));
            return "{ " + string.Join("\n", members) + " }";
        }
        private void Run(FoundryBackdropDepthLayout layout, FoundryBackdropLayers backdrop, Func<string> action)
        {
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("배경 편집 도우미");
            Undo.RecordObjects(new Object[] { layout, backdrop }, "배경 편집 기준");
            Undo.RecordObjects(layout.GetComponentsInChildren<SpriteRenderer>(true).Concat(backdrop.GetComponentsInChildren<SpriteRenderer>(true))
                .Select(r => (Object)r.transform).Distinct().ToArray(), "배경 위치·크기");
            try { message = action(); }
            catch (Exception e) { message = e.Message; Debug.LogWarning("배경 편집: " + e.Message); }
            finally
            {
                EditorUtility.SetDirty(layout); EditorUtility.SetDirty(backdrop);
                EditorSceneManager.MarkSceneDirty(layout.gameObject.scene); Undo.CollapseUndoOperations(group); SceneView.RepaintAll();
            }
        }
    }

    [CustomEditor(typeof(FoundryBackdropDepthLayout))]
    internal sealed class FoundryBackdropLayoutInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            EditorGUILayout.HelpBox("씬에서 배경 위치·크기를 직접 바꿀 수 있습니다. 도우미에서 등록·확정·지붕 재연결을 진행하세요.", MessageType.Info);
            if (GUILayout.Button("배경 편집 도우미 열기")) FoundryBackdropWorkbench.Open();
            DrawDefaultInspector();
        }
    }
}
