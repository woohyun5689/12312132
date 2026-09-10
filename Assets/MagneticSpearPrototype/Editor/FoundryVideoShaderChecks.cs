using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>
    /// Uses an analytic GPU color fixture, never game art or synthetic gameplay
    /// events. All textures and preview overrides are transient and restored.
    /// </summary>
    public static class FoundryVideoShaderChecks
    {
        private const string ReportPath = "output/IronFoundry/video-shader-checks.txt";
        private const int Width = 320, Height = 180;
        private static readonly List<string> Results = new();
        private static readonly List<string> Failures = new();
        private static string lastRun = "not run";

        [MenuItem("Tools/자기창/화면/영상 참고 셰이더 설정")]
        public static void SelectProfile()
        {
            var profile = FoundryVideoShaderProfile.Current;
            if (!profile) throw new InvalidOperationException("영상 참고 셰이더 설정 에셋을 찾을 수 없습니다.");
            Selection.activeObject = profile;
            EditorGUIUtility.PingObject(profile);
        }

        [CliCommand("foundry_video_shader_status", "Read video-reference shader readiness, persistent references and actual presentation/attachment counters without modifying the scene.")]
        public static object Status()
        {
            var effect = FindEffect();
            var profile = FoundryVideoShaderProfile.Current;
            var material = profile ? profile.LightMaterial : null;
            var shader = material ? material.shader : null;
            string profilePath = AssetDatabase.GetAssetPath(profile);
            string materialPath = AssetDatabase.GetAssetPath(material);
            string shaderPath = AssetDatabase.GetAssetPath(shader);
            bool buildReference = !string.IsNullOrEmpty(profilePath) &&
                profilePath.Contains("/Resources/") && !string.IsNullOrEmpty(materialPath) &&
                !string.IsNullOrEmpty(shaderPath) &&
                AssetDatabase.GetDependencies(profilePath, true).Contains(materialPath) &&
                AssetDatabase.GetDependencies(profilePath, true).Contains(shaderPath);
            return new
            {
                effect = effect ? effect.gameObject.name : null,
                Ready = effect && effect.Ready,
                VideoEffectsReady = effect && effect.VideoEffectsReady,
                VideoEffectsBypassed = effect && effect.VideoEffectsBypassed,
                VideoRenderCount = effect ? effect.VideoRenderCount : 0,
                AttachmentFlashCount = effect ? effect.AttachmentFlashCount : 0,
                AttachmentFlashAge = effect ? effect.AttachmentFlashAge : -1f,
                ActiveTemporaryTextureCount = effect ? effect.ActiveTemporaryTextureCount : 0,
                VideoSourceSize = effect ? effect.VideoSourceSize : Vector2Int.zero,
                profileAsset = profilePath,
                enabled = profile && profile.Enabled,
                material = materialPath,
                shader = shaderPath,
                shaderPasses = material ? material.passCount : 0,
                shaderErrors = ShaderErrors(shader),
                materialBuildReference = buildReference,
                sceneDirty = DirtyScenes(),
                isPlaying = EditorApplication.isPlaying,
                lastRun,
                checks = Results.Count,
                failures = Failures.ToArray(),
                report = ReportPath
            };
        }

        [CliCommand("foundry_video_shader_bypass", "Temporarily bypass only the added video-reference effect; does not modify its profile or save the scene.")]
        public static object Bypass(bool enabled)
        {
            var effect = FindEffect();
            if (!effect) throw new InvalidOperationException("Active FoundryPixelAtmosphere camera required.");
            effect.VideoEffectsBypassed = enabled;
            // A paused Game view holds its last presentation texture. Render
            // only the camera to compare the same physics frame immediately.
            if (EditorApplication.isPlaying && EditorApplication.isPaused)
                effect.GetComponent<Camera>().Render();
            SceneView.RepaintAll();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            return new { VideoEffectsBypassed = effect.VideoEffectsBypassed, sceneDirty = DirtyScenes() };
        }

        [CliCommand("foundry_video_shader_checks", "Edit-mode GPU checks of the actual three-pass light path: colored halos, neutral preservation, bloom cap and temporary texture cleanup. No scene or profile edits.")]
        public static object Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Run in Edit mode so real motion and attachment uniforms cannot affect the analytic fixture.");
            var effect = FindEffect();
            var profile = FoundryVideoShaderProfile.Current;
            if (!effect || !effect.VideoEffectsReady || !profile)
                throw new InvalidOperationException("Ready Foundry camera and enabled persistent video shader profile required.");
            if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat) ||
                !SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat))
                throw new InvalidOperationException("GPU float textures required for quantitative checks.");

            Results.Clear(); Failures.Clear();
            lastRun = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            var initialDirtyScenes = DirtyScenes();
            bool initialProfileDirty = EditorUtility.IsDirty(profile);
            bool originalBypass = effect.VideoEffectsBypassed;
            bool originalSrgbWrite = GL.sRGBWrite;
            var originalActive = RenderTexture.active;
            int initialTextures = effect.ActiveTemporaryTextureCount;
            int initialRenders = effect.VideoRenderCount;
            RenderTexture source = null, baselineTarget = null, resultTarget = null;
            Texture2D fixture = null, baselineRead = null, resultRead = null;
            try
            {
                Check("three supported shader passes", profile.LightMaterial.passCount == 3 &&
                    profile.LightMaterial.shader.isSupported && ShaderErrors(profile.LightMaterial.shader).Length == 0);

                fixture = new Texture2D(Width, Height, TextureFormat.RGBAFloat, false, true)
                { name = "Transient analytic shader fixture", hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                var pixels = new Color[Width * Height];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = Color.black;
                // Three separate, non-gameplay emitters on a black field.
                Fill(pixels, 52, 88, 8, 8, new Color(.05f, 1f, .95f, 1f));
                Fill(pixels, 156, 88, 8, 8, new Color(1f, .52f, .10f, 1f));
                Fill(pixels, 260, 88, 8, 8, new Color(1f, .03f, .02f, 1f));
                // Neutral gray and a hard black/gray edge are farther away
                // than both finite blur kernels. Source geometry must stay sharp.
                Fill(pixels, 112, 12, 96, 24, new Color(.32f, .32f, .32f, 1f));
                Fill(pixels, 12, 14, 60, 18, new Color(.22f, .22f, .22f, 1f));
                fixture.SetPixels(pixels); fixture.Apply(false, false);
                source = NewTarget("Fixture source");
                baselineTarget = NewTarget("Fixture bypass");
                resultTarget = NewTarget("Fixture enabled");
                GL.sRGBWrite = false;
                Graphics.Blit(fixture, source);
                effect.VideoEffectsBypassed = true;
                effect.RenderVideoLighting(source, baselineTarget);
                baselineRead = Read(baselineTarget);
                Color[] baseline = baselineRead.GetPixels();
                float baselineError = MaximumDifference(pixels, baseline);
                Check("bypass preserves the exact source", baselineError < .002f,
                    "maximum RGB error=" + baselineError.ToString("F6"));

                effect.VideoEffectsBypassed = false;
                effect.RenderVideoLighting(source, resultTarget);
                resultRead = Read(resultTarget);
                Color[] rendered = resultRead.GetPixels();
                CheckHalo("cyan", baseline, rendered, 52, 88, 1);
                CheckHalo("orange", baseline, rendered, 156, 88, 0);
                CheckHalo("red", baseline, rendered, 260, 88, 0);

                float blackError = RegionDifference(baseline, rendered, 4, 148, 312, 24);
                Check("black stays black outside the finite bloom radius", blackError < .0005f,
                    "maximum RGB error=" + blackError.ToString("F6"));
                float grayError = RegionDifference(baseline, rendered, 118, 16, 84, 14);
                Check("non-emissive neutral gray is not regraded", grayError < .0005f,
                    "maximum RGB error=" + grayError.ToString("F6"));
                float edgeError = RegionDifference(baseline, rendered, 8, 10, 68, 27);
                Check("source black/gray edges stay pixel sharp", edgeError < .0005f,
                    "maximum RGB error=" + edgeError.ToString("F6"));

                float largestAddition = 0f, largestSubtraction = 0f;
                for (int i = 0; i < baseline.Length; i++)
                {
                    var delta = rendered[i] - baseline[i];
                    largestAddition = Mathf.Max(largestAddition, delta.r, delta.g, delta.b);
                    largestSubtraction = Mathf.Max(largestSubtraction, -delta.r, -delta.g, -delta.b);
                }
                Check("added light obeys the configured brightness cap",
                    largestAddition <= Mathf.Clamp(profile.BloomLimit, 0f, .35f) + .002f && largestSubtraction < .002f,
                    "maximum addition=" + largestAddition.ToString("F6") + ", cap=" + profile.BloomLimit.ToString("F3"));

                bool leak = effect.ActiveTemporaryTextureCount != initialTextures;
                for (int i = 0; i < 12; i++)
                {
                    effect.RenderVideoLighting(source, resultTarget);
                    leak |= effect.ActiveTemporaryTextureCount != initialTextures;
                }
                Check("13 enabled renders release all temporary render textures", !leak &&
                    effect.VideoRenderCount - initialRenders == 13,
                    "render delta=" + (effect.VideoRenderCount - initialRenders) +
                    ", retained temporary textures=" + (effect.ActiveTemporaryTextureCount - initialTextures));
                Check("all executed shader passes compile without errors", ShaderErrors(profile.LightMaterial.shader).Length == 0);
            }
            catch (Exception exception)
            {
                Check("GPU execution completed", false, exception.GetType().Name + ": " + exception.Message);
            }
            finally
            {
                effect.VideoEffectsBypassed = originalBypass;
                RenderTexture.active = originalActive;
                GL.sRGBWrite = originalSrgbWrite;
                DisposeTarget(source); DisposeTarget(baselineTarget); DisposeTarget(resultTarget);
                if (fixture) Object.DestroyImmediate(fixture);
                if (baselineRead) Object.DestroyImmediate(baselineRead);
                if (resultRead) Object.DestroyImmediate(resultRead);
                Check("scene/profile and transient preview state restored",
                    initialDirtyScenes.SequenceEqual(DirtyScenes()) &&
                    initialProfileDirty == EditorUtility.IsDirty(profile) &&
                    effect.VideoEffectsBypassed == originalBypass &&
                    effect.ActiveTemporaryTextureCount == initialTextures &&
                    RenderTexture.active == originalActive);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllLines(ReportPath, new[]
            {
                "Foundry video-reference shader GPU checks — " + lastRun,
                "320x180 linear float analytic fixture; actual RenderVideoLighting; Edit mode; no gameplay events.",
                "PASS: " + (Results.Count - Failures.Count) + "/" + Results.Count
            }.Concat(Results));
            return new { passed = Failures.Count == 0, completed = Results.Count,
                failed = Failures.Count, failures = Failures.ToArray(), results = Results.ToArray(), report = ReportPath };
        }

        private static FoundryPixelAtmosphere FindEffect()
        {
            var effects = Object.FindObjectsByType<FoundryPixelAtmosphere>(FindObjectsSortMode.None);
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var cameraEffect = stage && stage.stageCamera ? stage.stageCamera.GetComponent<FoundryPixelAtmosphere>() : null;
            return cameraEffect && cameraEffect.isActiveAndEnabled ? cameraEffect :
                effects.FirstOrDefault(candidate => candidate.isActiveAndEnabled);
        }

        private static string[] ShaderErrors(Shader shader) => !shader ? new[] { "Shader missing" } :
            ShaderUtil.GetShaderMessages(shader).Where(message => message.severity.ToString() == "Error")
                .Select(message => message.message).ToArray();

        private static string[] DirtyScenes()
        {
            var paths = new List<string>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isDirty) paths.Add(string.IsNullOrEmpty(scene.path) ? scene.name : scene.path);
            }
            return paths.OrderBy(path => path).ToArray();
        }

        private static RenderTexture NewTarget(string name)
        {
            var target = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
            { name = name, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp, useMipMap = false, autoGenerateMips = false };
            target.Create();
            return target;
        }

        private static Texture2D Read(RenderTexture target)
        {
            var texture = new Texture2D(Width, Height, TextureFormat.RGBAFloat, false, true)
                { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            texture.Apply(false, false);
            return texture;
        }

        private static void DisposeTarget(RenderTexture target)
        {
            if (!target) return;
            target.Release(); Object.DestroyImmediate(target);
        }

        private static void Fill(Color[] pixels, int x, int y, int width, int height, Color color)
        {
            for (int row = y; row < y + height; row++)
                for (int col = x; col < x + width; col++) pixels[row * Width + col] = color;
        }

        private static void CheckHalo(string name, Color[] baseline, Color[] rendered, int x, int y, int channel)
        {
            float gain = 0f;
            int samples = 0;
            // A one-pixel rim outside the source patch, never the bright source.
            for (int row = y - 1; row <= y + 8; row++)
                for (int col = x - 1; col <= x + 8; col++)
                {
                    if (row >= y && row < y + 8 && col >= x && col < x + 8) continue;
                    var delta = rendered[row * Width + col] - baseline[row * Width + col];
                    gain += delta[channel]; samples++;
                }
            gain /= samples;
            Check(name + " light creates a local halo outside its source", gain > .001f,
                "mean channel addition=" + gain.ToString("F6"));
        }

        private static float MaximumDifference(Color[] first, Color[] second)
        {
            float maximum = 0f;
            for (int i = 0; i < first.Length; i++) maximum = Mathf.Max(maximum, Difference(first[i], second[i]));
            return maximum;
        }

        private static float RegionDifference(Color[] first, Color[] second, int x, int y, int width, int height)
        {
            float maximum = 0f;
            for (int row = y; row < y + height; row++)
                for (int col = x; col < x + width; col++)
                    maximum = Mathf.Max(maximum, Difference(first[row * Width + col], second[row * Width + col]));
            return maximum;
        }

        private static float Difference(Color a, Color b) =>
            Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b));

        private static void Check(string label, bool passed, string detail = null)
        {
            string line = (passed ? "PASS " : "FAIL ") + label + (detail == null ? "" : " — " + detail);
            Results.Add(line);
            if (!passed) Failures.Add(line);
        }
    }
}
