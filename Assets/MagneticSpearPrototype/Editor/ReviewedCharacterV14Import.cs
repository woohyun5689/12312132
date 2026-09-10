using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Imports the 26 active v14 clips, preserving the original package and excluding removed rope artwork.</summary>
    public static class ReviewedCharacterV14Import
    {
        public const string ArtRoot = "Assets/MagneticSpearPrototype/Art/ReviewedCharacterV14";
        public const string LibraryPath = "Assets/MagneticSpearPrototype/Resources/ReviewedCharacterV14/CharacterLibrary.asset";
        public const string ResourcePath = "ReviewedCharacterV14/CharacterLibrary";
        public const string ManifestPath = "output/sprite_review_20260909/redrawn_motions_v14/unity_application/manifest.json";
        public const string ExportRoot = "output/sprite_review_20260909/redrawn_motions_v14/export";
        public const float PixelsPerUnit = 64f;
        private const string ApprovedManifestSha256 = "b6a45475a3dac9d5bc9df1fec367bf86971473a236312ce7b6fab500c204b40f";
        private static readonly Regex SafeId = new Regex("^[a-z0-9_]+$");
        // These exact clips were removed from the active game at the user's request.
        // Their approved source PNGs remain in the pinned review archive.
        private static readonly HashSet<string> RemovedRopeClipIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "rope_pull_start", "rope_pull", "rope_swing", "rope_hang",
            "rope_brake", "rope_arrival", "land_rope"
        };

#pragma warning disable CS0649
        [Serializable] private sealed class Manifest
        {
            public int schemaVersion;
            public string package, pivotOrigin, sourceManifestSha256;
            public float pixelsPerUnit;
            public FrameDefinition[] frames;
            public ClipDefinition[] clips;
        }
        [Serializable] private sealed class FrameDefinition
        {
            public string id, clipId, file, sha256, alignmentMode;
            public int width, height;
            public Pivot pivot;
            public float[] handTopLeft;
        }
        [Serializable] private sealed class Pivot { public float x, y; }
        [Serializable] private sealed class ClipDefinition
        {
            public string id, label, group, alignmentMode;
            public bool loop, airborne;
            public ClipFrame[] frames;
        }
        [Serializable] private sealed class ClipFrame { public string id; public float durationMs; }
#pragma warning restore CS0649
        private sealed class ValidatedFrame { public FrameDefinition data; public byte[] bytes; }

        [CliCommand("v14_character_import", "Validate all 198 archived v14 PNGs, then import only 156 active sprites and 26 clips, excluding the seven removed rope motions. Preserve the pinned source package, original sprites, physics and scenes.")]
        public static object Import()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Stop Play before importing v14 assets.");
            var sources = ActiveSources(ReadValidatedPackage(out var manifest));
            var activeClips = ActiveClips(manifest);
            // Validate every source before the first asset write; reimport never deletes or replaces old artwork.
            EnsureFolder(ArtRoot + "/Frames");
            EnsureFolder(ArtRoot + "/Animations");
            EnsureFolder(Path.GetDirectoryName(LibraryPath).Replace('\\', '/'));
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var source in sources)
                {
                    var path = FramePath(source.data.id);
                    var disk = DiskPath(path);
                    if (!File.Exists(disk) || Hash(File.ReadAllBytes(disk)) != source.data.sha256)
                        File.WriteAllBytes(disk, source.bytes);
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }

            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var source in sources) ConfigureTexture(source.data);
            }
            finally { AssetDatabase.StopAssetEditing(); }

            var sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
            foreach (var source in sources)
            {
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(FramePath(source.data.id));
                Require(sprite && sprite.name == source.data.id, "Imported sprite missing: " + source.data.id);
                sprites.Add(source.data.id, sprite);
            }
            foreach (var definition in activeClips) ImportClip(definition, sprites);
            var library = AssetDatabase.LoadAssetAtPath<ReviewedCharacterLibrary>(LibraryPath);
            if (!library)
            {
                Require(!File.Exists(DiskPath(LibraryPath)), "A different asset occupies " + LibraryPath);
                library = ScriptableObject.CreateInstance<ReviewedCharacterLibrary>();
                AssetDatabase.CreateAsset(library, LibraryPath);
            }
            library.sprites = sources.Select(f => sprites[f.data.id]).ToArray();
            library.clips = activeClips.Select(c => new ReviewedCharacterLibrary.Clip
            {
                id = c.id, loop = c.loop, alignmentMode = c.alignmentMode,
                frames = c.frames.Select(f => new ReviewedCharacterLibrary.Frame
                {
                    sprite = sprites[f.id], durationSeconds = f.durationMs / 1000f,
                    hasHandAnchor = HasHandAnchor(manifest.frames.First(x => x.id == f.id)),
                    handOffset = HandOffset(manifest.frames.First(x => x.id == f.id))
                }).ToArray()
            }).ToArray();
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssetIfDirty(library);
            return new { imported = true, library = LibraryPath, originalLibraryEdited = false, sceneEdited = false, status = Status() };
        }

        [CliCommand("v14_character_import_status", "Read-only validation of all 198 archived source PNGs and audit of the 156 active imported sprites and 26 library/animation clips. Removed rope artwork is excluded from active counts; unused files outside the library are ignored.")]
        public static object Status()
        {
            var failures = new List<string>();
            List<ValidatedFrame> allSources;
            Manifest manifest;
            try { allSources = ReadValidatedPackage(out manifest); }
            catch (Exception e) { return new { passed = false, failures = new[] { e.Message }, sceneEdited = false }; }
            var sources = ActiveSources(allSources);
            var activeClips = ActiveClips(manifest);
            var sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
            int hashMatches = 0, settingsMatches = 0, pivotMatches = 0;
            foreach (var source in sources)
            {
                var frame = source.data;
                var path = FramePath(frame.id);
                var disk = DiskPath(path);
                if (File.Exists(disk) && Hash(File.ReadAllBytes(disk)) == frame.sha256) hashMatches++;
                else failures.Add("PNG differs or is missing: " + frame.id);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (!importer) failures.Add("Texture importer missing: " + frame.id);
                else
                {
                    var settings = new TextureImporterSettings();
                    importer.ReadTextureSettings(settings);
                    if (importer.textureType == TextureImporterType.Sprite && importer.spriteImportMode == SpriteImportMode.Single &&
                        importer.spritePixelsPerUnit == PixelsPerUnit && importer.filterMode == FilterMode.Point &&
                        !importer.mipmapEnabled && importer.textureCompression == TextureImporterCompression.Uncompressed &&
                        !importer.crunchedCompression && importer.alphaSource == TextureImporterAlphaSource.FromInput &&
                        importer.alphaIsTransparency && importer.wrapMode == TextureWrapMode.Clamp &&
                        importer.npotScale == TextureImporterNPOTScale.None && settings.spriteMeshType == SpriteMeshType.FullRect &&
                        settings.spriteAlignment == (int)SpriteAlignment.Custom && importer.maxTextureSize >= 256)
                        settingsMatches++;
                    else failures.Add("Pixel-art import settings differ: " + frame.id);
                }
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if (!sprite) { failures.Add("Sprite missing: " + frame.id); continue; }
                sprites.Add(frame.id, sprite);
                var pivot = new Vector2(frame.pivot.x * frame.width, frame.pivot.y * frame.height);
                if (sprite.name == frame.id && sprite.rect == new Rect(0, 0, 256, 256) &&
                    sprite.pixelsPerUnit == PixelsPerUnit && (sprite.pivot - pivot).sqrMagnitude < .00001f)
                    pivotMatches++;
                else failures.Add("Sprite name/rect/pivot/scale differs: " + frame.id);
            }
            var library = AssetDatabase.LoadAssetAtPath<ReviewedCharacterLibrary>(LibraryPath);
            if (!library) failures.Add("Additive library is missing.");
            else
            {
                if (library.sprites == null || library.sprites.Length != 156 || library.sprites.Any(s => !s)) failures.Add("Library requires exactly 156 active sprites.");
                if (library.clips == null || library.clips.Length != 26) failures.Add("Library requires exactly 26 active clips.");
                if (library.clips != null && library.clips.Any(c => c != null && RemovedRopeClipIds.Contains(c.id)))
                    failures.Add("Removed rope clips are still referenced by the active library.");
                foreach (var source in sources)
                    if (!sprites.TryGetValue(source.data.id, out var sprite) || library.FindSprite(source.data.id) != sprite)
                        failures.Add("Library sprite reference differs: " + source.data.id);
            }
            var rows = new List<object>();
            var binding = EditorCurveBinding.PPtrCurve(string.Empty, typeof(SpriteRenderer), "m_Sprite");
            foreach (var definition in activeClips)
            {
                var actual = library ? library.FindClip(definition.id) : null;
                bool validLibraryClip = actual != null && actual.loop == definition.loop && actual.alignmentMode == definition.alignmentMode &&
                    actual.frames != null && actual.frames.Length == 6;
                if (!validLibraryClip) failures.Add("Library clip differs: " + definition.id);
                var animation = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath(definition.id));
                var keys = animation ? AnimationUtility.GetObjectReferenceCurve(animation, binding) : null;
                bool validKeys = keys != null && keys.Length == 7;
                if (!validKeys) failures.Add("Animation is missing or has wrong key count: " + definition.id);
                float elapsed = 0;
                for (int i = 0; i < 6; i++)
                {
                    var expected = definition.frames[i];
                    var frameDefinition = manifest.frames.First(f => f.id == expected.id);
                    sprites.TryGetValue(expected.id, out var sprite);
                    if (validLibraryClip && (actual.frames[i] == null || actual.frames[i].sprite != sprite || !sprite ||
                        Mathf.Abs(actual.frames[i].durationSeconds - expected.durationMs / 1000f) > .000001f ||
                        actual.frames[i].hasHandAnchor != HasHandAnchor(frameDefinition) ||
                        (actual.frames[i].handOffset - HandOffset(frameDefinition)).sqrMagnitude > .0000001f))
                        failures.Add("Library frame/timing differs: " + definition.id + "/" + i);
                    if (validKeys && (keys[i].value != sprite || Mathf.Abs(keys[i].time - elapsed) > .00001f))
                        failures.Add("Animation frame/timing differs: " + definition.id + "/" + i);
                    elapsed += expected.durationMs / 1000f;
                }
                if (validKeys && (keys[6].value != (definition.loop ? keys[0].value : keys[5].value) ||
                    Mathf.Abs(keys[6].time - elapsed) > .00001f || AnimationUtility.GetAnimationClipSettings(animation).loopTime != definition.loop))
                    failures.Add("Animation terminal/loop differs: " + definition.id);
                rows.Add(new { id = definition.id, alignment = definition.alignmentMode, loop = definition.loop,
                    frameCount = 6, durationSeconds = elapsed, sequence = definition.frames.Select(f => f.id).ToArray() });
            }
            return new { passed = failures.Count == 0, sourceFrames = allSources.Count, activeSourceFrames = sources.Count, importedSprites = sprites.Count,
                pngHashesMatched = hashMatches, settingsMatched = settingsMatches, pivotsMatched = pivotMatches,
                clipCount = activeClips.Length, sampledUniqueSprites = activeClips.SelectMany(c => c.frames).Select(f => f.id).Distinct().Count(),
                archivedClipCount = manifest.clips.Length - activeClips.Length, archivedFrameCount = allSources.Count - sources.Count,
                excludedClipIds = RemovedRopeClipIds.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
                pixelsPerUnit = PixelsPerUnit, library = LibraryPath, manifestSha256 = ApprovedManifestSha256,
                clips = rows.ToArray(), failures = failures.ToArray(), originalLibraryEdited = false, sceneEdited = false };
        }

        private static List<ValidatedFrame> ActiveSources(List<ValidatedFrame> sources)
        {
            var active = sources.Where(f => !RemovedRopeClipIds.Contains(f.data.clipId)).ToList();
            Require(active.Count == 156, "Expected exactly 156 active non-rope source frames.");
            return active;
        }

        private static ClipDefinition[] ActiveClips(Manifest manifest)
        {
            var active = manifest.clips.Where(c => !RemovedRopeClipIds.Contains(c.id)).ToArray();
            Require(active.Length == 26, "Expected exactly 26 active non-rope clips.");
            return active;
        }

        private static List<ValidatedFrame> ReadValidatedPackage(out Manifest manifest)
        {
            var bytes = File.ReadAllBytes(DiskPath(ManifestPath));
            Require(Hash(bytes) == ApprovedManifestSha256, "v14 Unity manifest differs from the approved package.");
            manifest = JsonUtility.FromJson<Manifest>(System.Text.Encoding.UTF8.GetString(bytes));
            Require(manifest != null && manifest.schemaVersion == 1 && manifest.package == "redrawn_motions_v14" &&
                manifest.pixelsPerUnit == PixelsPerUnit && manifest.pivotOrigin == "bottom-left-normalized", "Unsupported v14 import contract.");
            Require(Hash(File.ReadAllBytes(DiskPath(ExportRoot + "/manifest.json"))) == manifest.sourceManifestSha256,
                "v14 source export manifest differs from the approved package.");
            Require(manifest.frames != null && manifest.frames.Length == 198 && manifest.clips != null && manifest.clips.Length == 33,
                "v14 requires exactly 198 frames and 33 clips.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<ValidatedFrame>();
            foreach (var frame in manifest.frames)
            {
                Require(frame != null && ValidId(frame.id) && ids.Add(frame.id) && frame.file == frame.id + ".png", "Unsafe or duplicate frame ID.");
                Require(frame.width == 256 && frame.height == 256 && frame.pivot != null &&
                    Finite(frame.pivot.x) && Finite(frame.pivot.y) && frame.pivot.x >= 0 && frame.pivot.x <= 1 && frame.pivot.y >= 0 && frame.pivot.y <= 1,
                    "Invalid frame/pivot: " + frame.id);
                Require(frame.alignmentMode == "foot" || frame.alignmentMode == "hand" || frame.alignmentMode == "pelvis", "Unsupported anchor: " + frame.id);
                var png = File.ReadAllBytes(DiskPath(ExportRoot + "/frames/" + frame.file));
                Require(Hash(png) == frame.sha256, "Approved PNG SHA256 mismatch: " + frame.id);
                Require(png.Length > 24 && png[0] == 137 && png[1] == 80 && png[2] == 78 && png[3] == 71 &&
                    ReadBigEndian(png, 16) == 256 && ReadBigEndian(png, 20) == 256, "Invalid PNG dimensions: " + frame.id);
                result.Add(new ValidatedFrame { data = frame, bytes = png });
            }
            var clipIds = new HashSet<string>(StringComparer.Ordinal);
            var usedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var clip in manifest.clips)
            {
                Require(clip != null && ValidId(clip.id) && clipIds.Add(clip.id) && clip.frames != null && clip.frames.Length == 6, "Invalid v14 clip.");
                foreach (var frame in clip.frames)
                {
                    Require(frame != null && ids.Contains(frame.id) && frame.id.StartsWith(clip.id + "_", StringComparison.Ordinal) &&
                        Finite(frame.durationMs) && frame.durationMs >= 1 && frame.durationMs <= 10000, "Invalid clip frame: " + clip.id);
                    usedIds.Add(frame.id);
                }
            }
            Require(usedIds.Count == 196, "v14 playback must reference 196 images, retaining two rope alternatives.");
            return result;
        }

        private static void ConfigureTexture(FrameDefinition frame)
        {
            var path = FramePath(frame.id);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Require(importer, "Texture importer missing: " + path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = PixelsPerUnit;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.crunchedCompression = false;
            importer.mipmapEnabled = false;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 256;
            importer.isReadable = false;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            settings.spritePivot = new Vector2(frame.pivot.x, frame.pivot.y);
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
        }

        private static void ImportClip(ClipDefinition definition, Dictionary<string, Sprite> sprites)
        {
            var path = ClipPath(definition.id);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (!clip)
            {
                Require(!File.Exists(DiskPath(path)), "A different asset occupies " + path);
                clip = new AnimationClip();
                AssetDatabase.CreateAsset(clip, path);
            }
            clip.name = definition.id;
            clip.frameRate = 1000f;
            clip.legacy = false;
            clip.ClearCurves();
            var keys = new ObjectReferenceKeyframe[definition.frames.Length + 1];
            double elapsedMs = 0;
            for (int i = 0; i < definition.frames.Length; i++)
            {
                var frame = definition.frames[i];
                keys[i] = new ObjectReferenceKeyframe { time = (float)(elapsedMs / 1000d), value = sprites[frame.id] };
                elapsedMs += frame.durationMs;
            }
            keys[keys.Length - 1] = new ObjectReferenceKeyframe { time = (float)(elapsedMs / 1000d),
                value = definition.loop ? keys[0].value : keys[keys.Length - 2].value };
            AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve(string.Empty, typeof(SpriteRenderer), "m_Sprite"), keys);
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = definition.loop;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            EditorUtility.SetDirty(clip);
            AssetDatabase.SaveAssetIfDirty(clip);
        }

        private static string FramePath(string id) => ArtRoot + "/Frames/" + id + ".png";
        private static bool HasHandAnchor(FrameDefinition frame) => frame.handTopLeft != null && frame.handTopLeft.Length == 2;
        private static Vector2 HandOffset(FrameDefinition frame) => HasHandAnchor(frame)
            ? new Vector2((frame.handTopLeft[0] - frame.pivot.x * frame.width) / PixelsPerUnit,
                ((1f - frame.pivot.y) * frame.height - frame.handTopLeft[1]) / PixelsPerUnit)
            : Vector2.zero;
        private static string ClipPath(string id) => ArtRoot + "/Animations/" + id + ".anim";
        private static string DiskPath(string relative) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", relative));
        private static bool ValidId(string id) => !string.IsNullOrEmpty(id) && SafeId.IsMatch(id);
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static int ReadBigEndian(byte[] bytes, int offset) => (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
        private static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
        }
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        private static void EnsureFolder(string path)
        {
            var parts = path.Split('/');
            Require(parts.Length > 0 && parts[0] == "Assets", "Expected an Assets-relative folder.");
            var parent = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                var next = parent + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) Require(!string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent, parts[i])), "Cannot create folder: " + next);
                parent = next;
            }
        }
    }
}
