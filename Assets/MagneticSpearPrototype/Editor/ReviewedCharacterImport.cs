using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.U2D.Sprites;
using UnityEngine;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Imports the approved v4 character package while preserving asset and sprite identity.</summary>
    public static class ReviewedCharacterImport
    {
        public const string ArtRoot = "Assets/MagneticSpearPrototype/Art/ReviewedCharacter";
        public const string LibraryPath = "Assets/MagneticSpearPrototype/Resources/ReviewedCharacter/CharacterLibrary.asset";
        public const string ManifestPath = "output/sprite_review_20260909/double_jump_v4_original/UnityImport/manifest.json";
        private const int MaximumTextureSize = 2048;
        private static readonly Regex SafeId = new Regex("^[A-Za-z0-9_-]+$");
        // Pin the approved package as well as checking its manifest. In particular,
        // the rejected, redrawn v3 double-jump frames can never enter this import.
        private static readonly Dictionary<string, string> ApprovedHashes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "idle", "d23ce2b240527de8503afa9d39af816067887fa492d54650beb0fe27ce95c8e6" },
            { "run", "8a8a73b3bba4d294cfc9f930b5d4ba173a65a117f390ff57c869f545a3d50eb5" },
            { "jump", "4473350870811bdfa6d938e51d95a59cdac263fa96c854ac2ac3a911d3eb2041" },
            { "attack", "06cbe7dfd0b9253193ba7a806ef69f5a91afa65ceedc5728d48ff98b68349232" },
            { "death", "e84f32f875d110a5e30f3f948c2fa5a264bbfc7579fff7578e6bd5e6011cfa80" },
            { "double_jump", "454fe52965d2b60fb078f276ebdb0edac3b2ad2b499c55a195fb299388b5cc22" }
        };

#pragma warning disable CS0649
        [Serializable] private sealed class Manifest
        {
            public int schemaVersion;
            public float pixelsPerUnit;
            public string rectOrigin, pivotOrigin;
            public Sheet[] sheets;
            public ClipDefinition[] clips;
        }
        [Serializable] private sealed class Sheet
        {
            public string id, file, sha256;
            public int width, height;
            public FrameDefinition[] frames;
        }
        [Serializable] private sealed class FrameDefinition
        {
            public string id;
            public PixelRect rect;
            public Pivot pivot;
        }
        [Serializable] private sealed class PixelRect { public int x, y, width, height; }
        [Serializable] private sealed class Pivot { public float x, y; }
        [Serializable] private sealed class ClipDefinition
        {
            public string id;
            public bool loop;
            public ClipFrame[] frames;
        }
        [Serializable] private sealed class ClipFrame
        {
            public string sheet, frame;
            public float durationMs;
        }
#pragma warning restore CS0649
        private sealed class ValidatedSheet
        {
            public Sheet data;
            public byte[] bytes;
            public string sha256;
        }

        [CliCommand("reviewed_character_import", "Import the approved v4 original-pixel character sheets, 26 sprites and 15 clips, including the reviewed death and double jump. Verify pinned SHA256, preserve asset identity, and save only these assets. No scene edits or dialogs.")]
        public static object Import()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Stop Play before importing character assets.");
            var sheets = ReadValidatedPackage(out var manifest);
            // Complete source validation before the first Assets write.
            EnsureFolder(ArtRoot + "/Sheets");
            EnsureFolder(ArtRoot + "/Animations");
            EnsureFolder(Path.GetDirectoryName(LibraryPath).Replace('\\', '/'));
            var sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
            foreach (var sheet in sheets) ImportSheet(sheet, manifest.pixelsPerUnit, sprites);
            foreach (var clip in manifest.clips) ImportClip(clip, sprites);

            var library = AssetDatabase.LoadAssetAtPath<ReviewedCharacterLibrary>(LibraryPath);
            if (!library)
            {
                Require(!File.Exists(DiskPath(LibraryPath)), "A different asset already occupies " + LibraryPath);
                library = ScriptableObject.CreateInstance<ReviewedCharacterLibrary>();
                AssetDatabase.CreateAsset(library, LibraryPath);
            }
            library.sprites = sheets.SelectMany(s => s.data.frames.Select(f => sprites[FrameKey(s.data.id, f.id)])).ToArray();
            library.clips = manifest.clips.Select(c => new ReviewedCharacterLibrary.Clip
            {
                id = c.id,
                loop = c.loop,
                frames = c.frames.Select(f => new ReviewedCharacterLibrary.Frame
                {
                    sprite = sprites[FrameKey(f.sheet, f.frame)],
                    durationSeconds = f.durationMs / 1000f
                }).ToArray()
            }).ToArray();
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssetIfDirty(library);
            return new { imported = true, library = LibraryPath, sceneEdited = false, status = Status() };
        }

        [CliCommand("reviewed_character_import_status", "Read-only check of all approved source/import PNG hashes, 26 sprite rectangles and pivots, 15 clip timings, library references and pixel-art import settings.")]
        public static object Status()
        {
            var failures = new List<string>();
            List<ValidatedSheet> sheets;
            Manifest manifest;
            try { sheets = ReadValidatedPackage(out manifest); }
            catch (Exception e) { return new { passed = false, failures = new[] { e.Message } }; }
            var rows = new List<object>();
            var sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
            foreach (var sheet in sheets)
            {
                var path = SheetPath(sheet.data.id);
                var importedHash = File.Exists(DiskPath(path)) ? Hash(File.ReadAllBytes(DiskPath(path))) : null;
                if (importedHash != sheet.sha256) failures.Add("Imported PNG differs from approved source: " + path);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (!importer) failures.Add("Missing texture importer: " + path);
                else
                {
                    var settings = new TextureImporterSettings();
                    importer.ReadTextureSettings(settings);
                    if (importer.textureType != TextureImporterType.Sprite || importer.spriteImportMode != SpriteImportMode.Multiple ||
                        importer.spritePixelsPerUnit != 24f || importer.filterMode != FilterMode.Point || importer.mipmapEnabled ||
                        importer.textureCompression != TextureImporterCompression.Uncompressed || importer.crunchedCompression ||
                        importer.alphaSource != TextureImporterAlphaSource.FromInput || !importer.alphaIsTransparency ||
                        importer.wrapMode != TextureWrapMode.Clamp || importer.npotScale != TextureImporterNPOTScale.None ||
                        settings.spriteMeshType != SpriteMeshType.FullRect)
                        failures.Add("Incorrect pixel-art import settings: " + path);
                }
                var imported = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().ToArray();
                if (imported.Length != sheet.data.frames.Length) failures.Add("Unexpected sprite count: " + path);
                foreach (var frame in sheet.data.frames)
                {
                    var sprite = imported.FirstOrDefault(s => s.name == frame.id);
                    if (!sprite) { failures.Add("Missing sprite: " + frame.id); continue; }
                    sprites.Add(FrameKey(sheet.data.id, frame.id), sprite);
                    var expectedRect = UnityRect(sheet.data, frame);
                    var expectedPivot = new Vector2(frame.pivot.x * frame.rect.width, frame.pivot.y * frame.rect.height);
                    if (sprite.rect != expectedRect || (sprite.pivot - expectedPivot).sqrMagnitude > 0.00001f || sprite.pixelsPerUnit != 24f)
                        failures.Add("Sprite rect, pivot or scale differs: " + frame.id);
                }
                rows.Add(new { sheet = sheet.data.id, path, sourceSha256 = sheet.sha256, importedSha256 = importedHash, spriteCount = imported.Length });
            }
            var library = AssetDatabase.LoadAssetAtPath<ReviewedCharacterLibrary>(LibraryPath);
            if (!library) failures.Add("Missing character library.");
            else
            {
                if (library.sprites == null || library.sprites.Length != 26 || library.sprites.Any(s => !s)) failures.Add("Library requires 26 valid sprites.");
                if (library.clips == null || library.clips.Length != 15) failures.Add("Library requires 15 clips.");
                foreach (var expected in manifest.clips)
                {
                    var actual = library.FindClip(expected.id);
                    if (actual == null || actual.frames == null || actual.frames.Length != expected.frames.Length || actual.loop != expected.loop)
                    { failures.Add("Library clip differs: " + expected.id); continue; }
                    for (var i = 0; i < expected.frames.Length; i++)
                    {
                        var frame = expected.frames[i];
                        sprites.TryGetValue(FrameKey(frame.sheet, frame.frame), out var sprite);
                        if (actual.frames[i] == null || actual.frames[i].sprite != sprite || !sprite ||
                            Mathf.Abs(actual.frames[i].durationSeconds - frame.durationMs / 1000f) > 0.000001f)
                            failures.Add("Library frame/timing differs: " + expected.id + "/" + i);
                    }
                }
                foreach (var sprite in sprites.Values)
                    if (library.FindSprite(sprite.name) != sprite) failures.Add("Library sprite lookup differs: " + sprite.name);
            }
            var binding = EditorCurveBinding.PPtrCurve(string.Empty, typeof(SpriteRenderer), "m_Sprite");
            foreach (var expected in manifest.clips)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath(expected.id));
                if (!clip) { failures.Add("Missing animation: " + expected.id); continue; }
                var keys = AnimationUtility.GetObjectReferenceCurve(clip, binding);
                if (keys == null || keys.Length != expected.frames.Length + 1)
                { failures.Add("Animation frame count differs: " + expected.id); continue; }
                float elapsed = 0f;
                for (var i = 0; i < expected.frames.Length; i++)
                {
                    var frame = expected.frames[i];
                    sprites.TryGetValue(FrameKey(frame.sheet, frame.frame), out var sprite);
                    if (keys[i].value != sprite || Mathf.Abs(keys[i].time - elapsed) > 0.00001f)
                        failures.Add("Animation key differs: " + expected.id + "/" + i);
                    elapsed += frame.durationMs / 1000f;
                }
                var terminal = expected.loop ? keys[0].value : keys[keys.Length - 2].value;
                if (keys[keys.Length - 1].value != terminal || Mathf.Abs(keys[keys.Length - 1].time - elapsed) > 0.00001f ||
                    AnimationUtility.GetAnimationClipSettings(clip).loopTime != expected.loop)
                    failures.Add("Animation terminal hold/loop differs: " + expected.id);
            }
            return new { passed = failures.Count == 0, sheetCount = sheets.Count, spriteCount = sprites.Count,
                clipCount = library && library.clips != null ? library.clips.Length : 0, library = LibraryPath,
                sheets = rows.ToArray(), failures = failures.ToArray(), sceneEdited = false };
        }

        private static List<ValidatedSheet> ReadValidatedPackage(out Manifest manifest)
        {
            var manifestPath = DiskPath(ManifestPath);
            Require(File.Exists(manifestPath), "Approved manifest is missing: " + ManifestPath);
            manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(manifestPath));
            Require(manifest != null && manifest.schemaVersion == 1 && manifest.pixelsPerUnit == 24f,
                "Expected the reviewed schema 1 package at 24 pixels per unit.");
            Require(manifest.rectOrigin == "top-left" && manifest.pivotOrigin == "bottom-left-normalized", "Unsupported manifest coordinate convention.");
            Require(manifest.sheets != null && manifest.sheets.Length == 6 && manifest.clips != null && manifest.clips.Length == 15,
                "The accepted package must have 6 sheets and 15 clips.");
            var baseDirectory = Path.GetDirectoryName(manifestPath);
            var prefix = baseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var sheetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var frameNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var frameKeys = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<ValidatedSheet>();
            foreach (var sheet in manifest.sheets)
            {
                Require(sheet != null, "Null sheet.");
                ValidateId(sheet.id);
                Require(sheetIds.Add(sheet.id) && ApprovedHashes.ContainsKey(sheet.id), "Unexpected or duplicate sheet: " + sheet.id);
                Require(!string.IsNullOrWhiteSpace(sheet.file) && !Path.IsPathRooted(sheet.file), "Sheet path must be relative.");
                var source = Path.GetFullPath(Path.Combine(baseDirectory, sheet.file));
                Require(source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && Path.GetExtension(source).Equals(".png", StringComparison.OrdinalIgnoreCase), "Sheet escapes the approved source directory.");
                var bytes = File.ReadAllBytes(source);
                var hash = Hash(bytes);
                Require(hash == ApprovedHashes[sheet.id] && hash == sheet.sha256, "Approved source SHA256 mismatch: " + sheet.id);
                Require(sheet.frames != null && sheet.frames.Length > 0, "Empty sheet: " + sheet.id);
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                try
                {
                    Require(ImageConversion.LoadImage(texture, bytes, true), "Invalid PNG: " + sheet.id);
                    Require(texture.width == sheet.width && texture.height == sheet.height && texture.width <= MaximumTextureSize && texture.height <= MaximumTextureSize, "Unexpected PNG dimensions: " + sheet.id);
                    foreach (var frame in sheet.frames)
                    {
                        Require(frame != null && frame.rect != null && frame.pivot != null, "Missing frame/rect/pivot.");
                        ValidateId(frame.id);
                        Require(frameNames.Add(frame.id), "Duplicate global frame name: " + frame.id);
                        var r = frame.rect;
                        Require(r.x >= 0 && r.y >= 0 && r.width > 0 && r.height > 0 && (long)r.x + r.width <= texture.width && (long)r.y + r.height <= texture.height, "Frame outside PNG: " + frame.id);
                        Require(Finite(frame.pivot.x) && Finite(frame.pivot.y) && frame.pivot.x >= 0 && frame.pivot.x <= 1 && frame.pivot.y >= 0 && frame.pivot.y <= 1, "Invalid normalized pivot: " + frame.id);
                        frameKeys.Add(FrameKey(sheet.id, frame.id));
                    }
                    result.Add(new ValidatedSheet { data = sheet, bytes = bytes, sha256 = hash });
                }
                finally { UnityEngine.Object.DestroyImmediate(texture); }
            }
            Require(frameNames.Count == 26, "The approved package must contain 26 sprites.");
            var clipIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var clip in manifest.clips)
            {
                Require(clip != null, "Null clip.");
                ValidateId(clip.id);
                Require(clipIds.Add(clip.id) && clip.frames != null && clip.frames.Length > 0, "Duplicate or empty clip: " + clip.id);
                double totalMs = 0;
                foreach (var frame in clip.frames)
                {
                    Require(frame != null && frameKeys.Contains(FrameKey(frame.sheet, frame.frame)), "Missing clip frame: " + clip.id);
                    Require(Finite(frame.durationMs) && frame.durationMs >= 1f, "Invalid duration: " + clip.id);
                    totalMs += frame.durationMs;
                }
                Require(totalMs <= 600000, "Clip duration exceeds ten minutes: " + clip.id);
            }
            return result;
        }

        private static void ImportSheet(ValidatedSheet sheet, float ppu, Dictionary<string, Sprite> sprites)
        {
            var path = SheetPath(sheet.data.id);
            var diskPath = DiskPath(path);
            if (!File.Exists(diskPath) || Hash(File.ReadAllBytes(diskPath)) != sheet.sha256)
                File.WriteAllBytes(diskPath, sheet.bytes);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Require(importer, "Texture importer missing: " + path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit = ppu;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.crunchedCompression = false;
            importer.mipmapEnabled = false;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = MaximumTextureSize;
            importer.isReadable = false;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();

            var factories = new SpriteDataProviderFactories();
            factories.Init();
            var provider = factories.GetSpriteEditorDataProviderFromObject(importer);
            Require(provider != null, "Sprite data provider missing; com.unity.2d.sprite is required.");
            provider.InitSpriteEditorDataProvider();
            var existingIds = provider.GetSpriteRects().ToDictionary(r => r.name, r => r.spriteID, StringComparer.Ordinal);
            var rects = new List<SpriteRect>();
            var names = new List<SpriteNameFileIdPair>();
            foreach (var frame in sheet.data.frames)
            {
                // Existing IDs survive subsequent imports. New IDs derive from a
                // stable project namespace and frame name, not a random generator.
                if (!existingIds.TryGetValue(frame.id, out var id))
                    id = new GUID(Hash(Encoding.UTF8.GetBytes("ReviewedCharacter/v4/" + sheet.data.id + "/" + frame.id)).Substring(0, 32));
                rects.Add(new SpriteRect { name = frame.id, spriteID = id, rect = UnityRect(sheet.data, frame),
                    alignment = SpriteAlignment.Custom, pivot = new Vector2(frame.pivot.x, frame.pivot.y), border = Vector4.zero });
                names.Add(new SpriteNameFileIdPair(frame.id, id));
            }
            provider.SetSpriteRects(rects.ToArray());
            var nameProvider = provider.GetDataProvider<ISpriteNameFileIdDataProvider>();
            Require(nameProvider != null, "Sprite name/fileID provider missing.");
            nameProvider.SetNameFileIdPairs(names);
            provider.Apply();
            importer.SaveAndReimport();
            var imported = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().ToDictionary(s => s.name, StringComparer.Ordinal);
            foreach (var frame in sheet.data.frames)
            {
                Require(imported.TryGetValue(frame.id, out var sprite), "Imported sprite missing: " + frame.id);
                sprites.Add(FrameKey(sheet.data.id, frame.id), sprite);
            }
        }

        private static void ImportClip(ClipDefinition definition, Dictionary<string, Sprite> sprites)
        {
            var path = ClipPath(definition.id);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (!clip)
            {
                Require(!File.Exists(DiskPath(path)), "A different asset already occupies " + path);
                clip = new AnimationClip();
                AssetDatabase.CreateAsset(clip, path);
            }
            clip.name = definition.id;
            clip.frameRate = 1000f;
            clip.legacy = false;
            clip.ClearCurves();
            var keys = new ObjectReferenceKeyframe[definition.frames.Length + 1];
            double elapsedMs = 0;
            for (var i = 0; i < definition.frames.Length; i++)
            {
                var frame = definition.frames[i];
                keys[i] = new ObjectReferenceKeyframe { time = (float)(elapsedMs / 1000d), value = sprites[FrameKey(frame.sheet, frame.frame)] };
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

        private static Rect UnityRect(Sheet sheet, FrameDefinition frame) => new Rect(frame.rect.x,
            sheet.height - frame.rect.y - frame.rect.height, frame.rect.width, frame.rect.height);
        private static string SheetPath(string id) => ArtRoot + "/Sheets/" + id + ".png";
        private static string ClipPath(string id) => ArtRoot + "/Animations/" + id + ".anim";
        private static string FrameKey(string sheet, string frame) => sheet + "\n" + frame;
        private static string DiskPath(string relative) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", relative));
        private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
        private static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
        }
        private static void ValidateId(string id) => Require(!string.IsNullOrEmpty(id) && SafeId.IsMatch(id), "Unsafe asset ID: " + id);
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        private static void EnsureFolder(string path)
        {
            var parts = path.Split('/');
            Require(parts.Length > 0 && parts[0] == "Assets", "Expected an Assets-relative folder.");
            var parent = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = parent + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) Require(!string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent, parts[i])), "Cannot create folder: " + next);
                parent = next;
            }
        }
    }
}
