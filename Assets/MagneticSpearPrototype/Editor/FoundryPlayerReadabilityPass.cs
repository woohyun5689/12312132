using System;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryPlayerReadabilityPass
    {
        public const string MaterialPath = "Assets/MagneticSpearPrototype/Resources/FoundryPlayerReadability.mat";

        [CliCommand("foundry_apply_player_readability", "Create a persistent lower-limb shader material and apply the same six-part presentation to the existing idle preview. Does not save the scene or edit movement/colliders.")]
        public static object Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("편집 모드에서 적용하세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var root = stage && stage.editorPlayerPreview ? stage.editorPlayerPreview.transform.Find("IDLE PREVIEW - Articulated Magnetic Spear") : null;
            if (!root) throw new InvalidOperationException("기존 분절형 캐릭터 미리보기가 필요합니다.");
            var shader = Shader.Find("MagneticSpear/Player Lower Limb Readability");
            if (!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("다리 가독성 셰이더 오류");
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (!material) { material = new Material(shader) { name = "FoundryPlayerReadability" }; AssetDatabase.CreateAsset(material, MaterialPath); }
            var component = root.GetComponent<FoundryPlayerReadability>();
            if (!component) component = Undo.AddComponent<FoundryPlayerReadability>(root.gameObject);
            Undo.RecordObject(component, "다리·발 가독성 설정");
            // Resource material keeps the shader in player builds. The component
            // owns MPBs and refreshes them after reload, without editing colours.
            component.readabilityMaterial = material;
            component.Refresh();
            EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            AssetDatabase.SaveAssets();
            return new { applied = true, lowerLimbParts = component.ManagedPartCount, sceneSaved = false };
        }

        [CliCommand("foundry_player_readability_checks", "Isolated six-limb material/MPB restoration checks; no scene, collision or gameplay changes.")]
        public static object Check()
        {
            var scene = EditorSceneManager.NewPreviewScene();
            var root = new GameObject("Readability isolated test");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
            Material material = null;
            try
            {
                var shader = Shader.Find("MagneticSpear/Player Lower Limb Readability");
                Require(shader && shader.isSupported && !ShaderUtil.ShaderHasError(shader), "shader compiled");
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                foreach (string name in new[] { "Rear Thigh", "Rear Shin", "Front Thigh", "Front Shin", "Rear Utility Boot", "Front Utility Boot", "Head", "Light Gray Short Jacket" })
                    PrototypeShapeFactory.Box(root.transform, name, Vector2.zero, new Vector2(.2f, .4f), new Color(.06f, .09f, .14f));
                var renderers = root.GetComponentsInChildren<Renderer>();
                var originals = renderers.Select(r => r.sharedMaterial).ToArray();
                var matrices = renderers.Select(r => r.localToWorldMatrix).ToArray();
                var component = root.AddComponent<FoundryPlayerReadability>();
                component.readabilityMaterial = material; component.Refresh();
                Require(component.ManagedPartCount == 6, "exactly six lower limb parts");
                var block = new MaterialPropertyBlock();
                for (int i = 0; i < renderers.Length; i++)
                {
                    bool managed = FoundryPlayerReadability.IsLowerLimb(renderers[i].name);
                    Require(renderers[i].sharedMaterial == (managed ? material : originals[i]), "only lower limbs use material");
                    renderers[i].GetPropertyBlock(block);
                    Require(block.GetColor("_Color") == new Color(.06f, .09f, .14f), "original colour preserved");
                    Require(renderers[i].localToWorldMatrix == matrices[i], "silhouette and pose preserved");
                }
                component.strength = 0; component.Refresh();
                renderers[0].GetPropertyBlock(block); Require(block.GetFloat("_Strength") == 0, "strength zero bypass");
                component.enabled = false;
                Require(renderers.Select((r, i) => r.sharedMaterial == originals[i]).All(x => x), "disable restores material");
                renderers[0].GetPropertyBlock(block); Require(block.GetFloat("_Strength") == 0, "disable restores MPB");
                component.enabled = true;
                Require(component.ManagedPartCount == 6 && root.GetComponentsInChildren<Collider2D>().Length == 0, "reenable without collider or duplicate");
                var gpu = CheckGpu(root, component, renderers);
                return new { allPass = true, managedParts = 6, poseUnchanged = true, coloursPreserved = true, bypassAndRestore = true, gpu };
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); if (material) Object.DestroyImmediate(material); }
        }

        private static object CheckGpu(GameObject root, FoundryPlayerReadability component, Renderer[] renderers)
        {
            foreach (var renderer in renderers) renderer.enabled = renderer == renderers[0];
            renderers[0].transform.localScale = new Vector3(.6f, .8f, 1);
            var cameraObject = new GameObject("Isolated lower-limb GPU camera");
            cameraObject.transform.SetParent(root.transform, false);
            cameraObject.transform.localPosition = new Vector3(0, 0, -10);
            var camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false; camera.scene = root.scene;
            camera.orthographic = true; camera.orthographicSize = .6f; camera.aspect = 1;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.clear;
            var previous = RenderTexture.active;
            var target = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Texture2D read = null;
            try
            {
                target.Create(); camera.targetTexture = target;
                read = new Texture2D(64, 64, TextureFormat.RGBA32, false, true);
                Color[] Render(float strength)
                {
                    component.strength = strength; component.Refresh(); camera.Render();
                    RenderTexture.active = target; read.ReadPixels(new Rect(0, 0, 64, 64), 0, 0); read.Apply();
                    return read.GetPixels();
                }
                var baseline = Render(0); var enhanced = Render(1);
                int changedInside = 0, outside = 0;
                float strongest = 0;
                for (int i = 0; i < baseline.Length; i++)
                {
                    var a = baseline[i]; var b = enhanced[i];
                    float delta = Mathf.Max(Mathf.Abs(a.r-b.r), Mathf.Abs(a.g-b.g), Mathf.Abs(a.b-b.b));
                    Require(Mathf.Abs(a.a-b.a) < .005f, "GPU alpha and silhouette unchanged");
                    if (a.a < .01f) { outside++; Require(delta < .005f, "GPU no outside glow or background changes"); }
                    else { if (delta > .02f) changedInside++; strongest = Mathf.Max(strongest, b.r, b.g, b.b); }
                }
                Require(changedInside > 100 && outside > 100, "GPU leg fill is visible only inside shape");
                Require(strongest < .7f, "GPU restrained, non-emissive edge brightness");
                return new { changedInside, outsidePreserved = outside, peak = strongest };
            }
            finally
            {
                camera.targetTexture = null; RenderTexture.active = previous;
                target.Release(); Object.DestroyImmediate(target); if (read) Object.DestroyImmediate(read);
            }
        }

        private static void Require(bool value, string check) { if (!value) throw new InvalidOperationException(check); }
    }
}
