using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class ReviewedPlayerEffectChecks
    {
        private const string Output = "output/PlayerEffects_20260911";
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Vector3 Origin = new(28000f, 28000f, 0f);

        [CliCommand("reviewed_player_effect_checks", "Check the supplied 77 frames, actual attack/throw/recall/dash/landing/contact hooks, pooling, follow positions and cleanup with isolated runtime fixtures; render effect previews.")]
        public static object Run()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused) throw new InvalidOperationException("Use unpaused Play.");
            var scene = SceneManager.GetActiveScene();
            bool dirty = scene.isDirty; int roots = scene.rootCount;
            var live = MagneticGameManager.Instance ? MagneticGameManager.Instance.Player : null;
            var livePosition = live ? live.transform.position : Vector3.zero;
            var liveVelocity = live ? live.Velocity : Vector2.zero;
            float timescale = Time.timeScale;
            var results = new List<string>(); var failures = new List<string>(); var captures = new List<string>();
            GameObject host = null, spearHost = null, targetHost = null;
            void Require(bool okay, string label) { if (!okay) throw new InvalidOperationException(label); results.Add(label); }
            try
            {
                var library = Resources.Load<ReviewedPlayerEffectLibrary>("ReviewedPlayerEffects/Library");
                Require(library && library.clips.Length == 10 && library.clips.Sum(c => c.frames.Length) == 77,
                    "Ten supplied effects / 77 original frames are loaded.");
                int[] counts = { 9, 6, 6, 5, 6, 8, 8, 7, 10, 12 };
                foreach (var clip in library.clips)
                {
                    Require(clip.frames.Length == counts[(int)clip.kind] && clip.seconds.All(t => t > 0f) &&
                        clip.frames.All(s => s && s.texture.filterMode == FilterMode.Point && s.pixelsPerUnit == 96f),
                        clip.kind + " retains source count, point filtering, timing and pixel scale.");
                    Require(clip.At(0f) == clip.frames[0] && clip.At(1f) == clip.frames.Last(), clip.kind + " has valid animation endpoints.");
                }
                host = new GameObject("Supplied effects isolated player") { layer = 31 };
                host.transform.position = Origin;
                var body = host.AddComponent<Rigidbody2D>(); body.simulated = false;
                var capsule = host.AddComponent<CapsuleCollider2D>(); capsule.size = new Vector2(.72f, 1.75f); capsule.offset = new Vector2(0f, .875f);
                var player = host.AddComponent<MagneticSpearPlayer>();
                spearHost = new GameObject("Supplied effects isolated spear") { layer = 31 };
                spearHost.transform.position = Origin;
                var spear = spearHost.AddComponent<MagneticSpearWeapon>();
                player.Initialize(spear); spear.Initialize(player);
                Layer(host.transform); Layer(spearHost.transform);

                void Reset(bool grounded, Vector2 direction)
                {
                    player.RecoverAt(Origin); Set(player, "grounded", grounded); Set(player, "aimDirection", direction);
                    Set(player, "invulnerabilityTimer", 0f);
                    Call(player, "UpdateReviewedSprites", 0f);
                }
                void Attack(DamageKind kind) => Call(player, "PerformAttack", 1f, kind, player.CombatSettings.NormalRadius, 0f);
                ReviewedPlayerEffects Effects() => host.GetComponent<ReviewedPlayerEffects>();
                void Capture(string name, float age = .09f)
                {
                    var effects = Effects();
                    Call(player, "UpdateReviewedSprites", 0f);
                    Call(player, "UpdateReviewedSprites", age);
                    Call(spear, "ApplyVisualState");
                    Call(effects, "Advance", age);
                    string file = Output + "/" + name + ".png";
                    Render(file); captures.Add(file);
                }

                foreach (var kind in new[] { DamageKind.Melee, DamageKind.ChargedMelee, DamageKind.MagneticStrike, DamageKind.CatchStrike })
                foreach (var direction in new[] { Vector2.right, Vector2.left, Vector2.up, Vector2.down })
                {
                    Reset(false, direction); Attack(kind);
                    Require(Effects().LastAttackEffect == PlayerEffectKind.Spin && Effects().ActiveCount == 1,
                        "Air " + kind + " toward " + direction + " uses rotation slash once, without another slash.");
                }
                Reset(false, Vector2.right); Attack(DamageKind.Melee); Capture("01_air_spin");
                Reset(false, Vector2.left); Attack(DamageKind.ChargedMelee); Capture("02_air_spin_left");
                Reset(true, Vector2.right); Attack(DamageKind.Melee);
                Require(Effects().ActiveCount == 0, "Normal ground attack adds no new slash over the existing artwork.");
                Capture("03_ground_horizontal");
                Require(player.ReviewedSpriteFrame == "attack_03", "The ground strike retains its original character frame and painted slash.");
                Reset(false, Vector2.right); Attack(DamageKind.Melee);
                var following = Effects().GetComponentsInChildren<SpriteRenderer>().First(r => r.enabled && r.sprite.name.StartsWith("spin_"));
                Vector3 slashPosition = following.transform.position;
                host.transform.position += Vector3.right;
                Call(Effects(), "Advance", 0f);
                Require(Vector3.Distance(following.transform.position, slashPosition + Vector3.right) < .005f, "Attack effect follows the character during the strike.");

                Reset(true, Vector2.up); Attack(DamageKind.Melee);
                Require(Effects().ActiveCount == 0, "Normal ground upward attack also retains the existing slash.");
                Capture("04_ground_vertical");
                Reset(true, Vector2.right); Attack(DamageKind.ChargedMelee);
                Require(Effects().LastAttackEffect == PlayerEffectKind.Diagonal && Effects().Emissions(PlayerEffectKind.GroundWave) > 0,
                    "Ground charged attack uses diagonal slash and a small ground wave.");
                Capture("05_ground_heavy");

                Reset(false, Vector2.right);
                Require(spear.Throw(Vector2.right, false), "Actual spear throw starts.");
                Require(Effects().Emissions(PlayerEffectKind.Launch) > 0, "Successful throw emits the launch trail.");
                int attackCount = Effects().Emissions(PlayerEffectKind.Spin);
                Attack(DamageKind.Melee);
                Require(Effects().Emissions(PlayerEffectKind.Spin) == attackCount, "Rejected unarmed attack emits no slash.");
                spear.transform.position = Origin + new Vector3(1.7f, 1f, 0f);
                Capture("06_spear_launch", .06f);
                var launch = Effects().GetComponentsInChildren<SpriteRenderer>().First(r => r.enabled && r.sprite.name.StartsWith("launch_"));
                Require(Vector2.Distance(launch.transform.position, spear.VisualTipPosition) < .005f, "Launch trail stays on the actual spear tip.");
                spear.BeginReturn();
                Require(Effects().Emissions(PlayerEffectKind.Recall) > 0 &&
                    !Effects().GetComponentsInChildren<SpriteRenderer>().Any(r => r.enabled && r.sprite && r.sprite.name.StartsWith("launch_")),
                    "Recall replaces the outgoing trail, reusing its renderer.");
                Capture("07_spear_recall", .07f);
                spear.ForceHeld();
                Require(Effects().ActiveCount == 0, "Catching/recovering the spear removes its trail.");
                void ImmediateRecovery(SpearState state) { if (state == SpearState.Flying) spear.ForceHeld(); }
                spear.StateChanged += ImmediateRecovery;
                try
                {
                    spear.Throw(Vector2.right, false);
                    Require(spear.State == SpearState.Held && Effects().ActiveCount == 0,
                        "A state listener that immediately recovers the spear cannot leave a stale launch trail.");
                }
                finally { spear.StateChanged -= ImmediateRecovery; }

                Reset(true, Vector2.left); player.DebugSetMove(Vector2.left, true); player.DebugStartDash();
                Require(Effects().Emissions(PlayerEffectKind.Dash) > 0 && Effects().Emissions(PlayerEffectKind.Dust) > 0,
                    "Real grounded dash emits a mirrored trail and takeoff dust.");
                Capture("08_dash_left", .07f);
                Reset(true, Vector2.right); Call(player, "NotifyReviewedLanding", 18f);
                Require(Effects().ActiveCount == 2, "Hard landing emits dust and a ground wave.");
                Capture("09_hard_landing", .10f);

                Reset(true, Vector2.right);
                targetHost = new GameObject("Supplied effects contact fixture") { layer = 31 };
                targetHost.transform.position = player.AttackCenterFor(Vector2.right);
                targetHost.AddComponent<BoxCollider2D>().size = Vector2.one * .3f;
                var target = targetHost.AddComponent<ReviewedEffectDamageProbe>();
                Physics2D.SyncTransforms();
                int hitsBefore = Effects().Emissions(PlayerEffectKind.Hit);
                Attack(DamageKind.Melee);
                Require(target.hits == 1 && Effects().Emissions(PlayerEffectKind.Hit) == hitsBefore + 1, "Accepted real melee contact emits exactly one hit burst.");
                Call(player, "TickActiveAttack", .02f);
                Require(target.hits == 1 && Effects().Emissions(PlayerEffectKind.Hit) == hitsBefore + 1, "A persistent overlap does not duplicate damage or hit effects.");
                Capture("10_melee_hit", .06f);
                var hit = Effects().GetComponentsInChildren<SpriteRenderer>().First(r => r.enabled && r.sprite.name.StartsWith("hit_"));
                var hitPosition = hit.transform.position;
                host.transform.position += Vector3.right * 2f;
                Call(Effects(), "Advance", 0f);
                Require(Vector3.Distance(hitPosition, hit.transform.position) < .005f, "Impact remains at contact while the player moves.");

                for (int i = 0; i < 100; i++) Effects().Impact(Origin);
                Require(Effects().CreatedSlots == ReviewedPlayerEffects.Capacity && Effects().ActiveCount <= ReviewedPlayerEffects.Capacity,
                    "One hundred impacts reuse at most sixteen renderers.");
                Require(host.GetComponentsInChildren<Collider2D>().Length == 1 && host.GetComponentsInChildren<Rigidbody2D>().Length == 1,
                    "Effects add no colliders or physics bodies.");
                Call(Effects(), "Advance", 0f);
                Require(Effects().ActiveCount == ReviewedPlayerEffects.Capacity, "Zero elapsed game time keeps the animations paused.");
                Call(Effects(), "Advance", 1f);
                Require(Effects().ActiveCount == 0, "Completed one-shot effects release every slot.");
                Effects().Impact(Origin); player.RecoverAt(Origin);
                Require(Effects().ActiveCount == 0, "Checkpoint recovery clears old effects.");
                Effects().Impact(Origin); player.enabled = false;
                Require(Effects().ActiveCount == 0, "Disabling the player clears all effects.");
            }
            catch (Exception exception) { failures.Add((exception.InnerException ?? exception).ToString()); }
            finally
            {
                // The existing dash helper normally destroys its detached root
                // at frame end. This synchronous fixture owns it and closes it now.
                if (host)
                {
                    var player = host.GetComponent<MagneticSpearPlayer>();
                    var helper = typeof(MagneticSpearPlayer).GetField("dashAfterimages", Members).GetValue(player);
                    if (helper != null)
                    {
                        var ownedRoot = helper.GetType().GetField("root", Members).GetValue(helper) as GameObject;
                        if (ownedRoot) Object.DestroyImmediate(ownedRoot);
                    }
                }
                if (targetHost) Object.DestroyImmediate(targetHost);
                if (host) Object.DestroyImmediate(host);
                if (spearHost) Object.DestroyImmediate(spearHost);
                foreach (var audio in Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
                    if (audio.name.StartsWith("Runtime Tone - ") && Vector3.Distance(audio.transform.position, Origin) < 20f) Object.DestroyImmediate(audio.gameObject);
            }
            if (scene != SceneManager.GetActiveScene() || scene.rootCount != roots || scene.isDirty != dirty || Time.timeScale != timescale ||
                (live && (live.transform.position != livePosition || live.Velocity != liveVelocity)))
                failures.Add($"Live state differs: roots {roots}/{scene.rootCount}, dirty {dirty}/{scene.isDirty}, time {timescale}/{Time.timeScale}, position {livePosition}/{(live ? live.transform.position : Vector3.zero)}, velocity {liveVelocity}/{(live ? live.Velocity : Vector2.zero)}.");
            Directory.CreateDirectory(Output);
            File.WriteAllLines(Output + "/effect-checks.txt", results.Select(s => "PASS: " + s).Concat(failures.Select(s => "FAIL: " + s)));
            return new { passed = failures.Count == 0, tests = results.Count, failures, captures, report = Output + "/effect-checks.txt" };
        }

        private static void Render(string path)
        {
            var host = new GameObject("Effect preview camera");
            var target = new RenderTexture(640, 448, 24); Texture2D image = null;
            var previous = RenderTexture.active;
            try
            {
                var camera = host.AddComponent<Camera>(); camera.enabled = false; camera.orthographic = true; camera.orthographicSize = 2.1f;
                camera.transform.position = Origin + new Vector3(.25f, 1.05f, -10f);
                camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.10f, .12f, .15f);
                camera.cullingMask = 1 << 31; camera.allowHDR = false; camera.allowMSAA = false; camera.targetTexture = target;
                camera.Render(); RenderTexture.active = target;
                image = new Texture2D(640, 448, TextureFormat.RGBA32, false);
                image.ReadPixels(new Rect(0, 0, 640, 448), 0, 0); image.Apply();
                Directory.CreateDirectory(Output); File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; if (image) Object.DestroyImmediate(image); target.Release(); Object.DestroyImmediate(target); Object.DestroyImmediate(host); }
        }
        private static void Layer(Transform node) { node.gameObject.layer = 31; foreach (Transform child in node) Layer(child); }
        private static void Set(object target, string name, object value) => target.GetType().GetField(name, Members).SetValue(target, value);
        private static void Call(object target, string name, params object[] args) => target.GetType().GetMethod(name, Members).Invoke(target, args);
    }

    public sealed class ReviewedEffectDamageProbe : MonoBehaviour, IPrototypeDamageable
    {
        public int hits;
        public bool IsAlive => true;
        public bool ApplyDamage(float amount, DamageKind kind, Vector2 point, Vector2 direction) { hits++; return true; }
    }
}
