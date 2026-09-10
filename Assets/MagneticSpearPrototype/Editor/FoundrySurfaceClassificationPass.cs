using System;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundrySurfaceClassificationPass
    {
        [MenuItem("Tools/자기창/화면/노랑·검정 창 부착 표면 적용")]
        private static void MenuApply() => Apply();

        [CliCommand("foundry_apply_surface_classification", "Enable yellow non-stick / matte black stickable exposed faces on existing verified meshes. No terrain, physics, artwork, camera or automatic save changes.")]
        public static object Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("컴파일이 완료된 편집 모드에서 실행하세요.");
            var stage = UnityEngine.Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || stage.gameObject.scene.path != "Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity")
                throw new InvalidOperationException("현재 IronFoundry 씬에서 실행하세요.");
            var surface = stage.GetComponentInChildren<FoundrySurfaceReadability>();
            if (!surface || !surface.EditorRebuildBound || surface.RendererCount != 16)
                throw new InvalidOperationException("기존 16구역 표면 메시가 필요합니다.");
            var coverage = FoundrySurfaceReadabilityPass.Check();
            if (!(bool)coverage.GetType().GetProperty("allPass").GetValue(coverage))
                throw new InvalidOperationException("현재 타일과 표면 표시를 먼저 일치시키세요.");
            var shader = Shader.Find("MagneticSpear/Foundry Surface Readability");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("표면 셰이더 오류를 확인하세요.");
            Undo.RecordObject(surface, "노랑·검정 창 부착 판정 표시");
            surface.YellowBlackSurfaceMode = true;
            surface.Enabled = true;
            // Retain user-adjustable tint/width values when this action is repeated.
            surface.RefreshPresentation();
            EditorUtility.SetDirty(surface);
            foreach (var renderer in surface.SurfaceRenderers)
            {
                // Rename only the known generated description, not user names.
                if (!renderer || !renderer.name.EndsWith("구역 · 일반 회색 / 부착 청록", StringComparison.Ordinal)) continue;
                Undo.RecordObject(renderer.gameObject, "표면 구분 설명 갱신");
                renderer.name = renderer.name.Replace("일반 회색 / 부착 청록", "노랑 부착 불가 / 검정 부착 가능");
            }
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            SceneView.RepaintAll();
            return new { applied = true, saved = false, rooms = surface.RendererCount,
                bandWidthMetres = surface.ClassificationBandWidth, physicsChanged = false,
                shaderErrors = ShaderUtil.GetShaderMessages(shader).Where(m => m.severity.ToString() == "Error").Select(m => m.message).ToArray() };
        }
    }
}
