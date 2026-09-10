using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    // Exercise the same press/held/release processor as live input. The fixture is
    // remote and non-simulated; only its elapsed timers are controlled for sampling.
    public static class ReviewedAttackTransitionChecks
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private const string Output = "output/sprite_review_20260909/attack_transition_v8";
        private static readonly Vector3 Origin = new(12000f, 12000f, 0f);
        private static readonly List<string> Results = new();
        private static readonly List<string> Failures = new();
        private static readonly List<string> Captures = new();

        [CliCommand("reviewed_attack_transition_status", "Read the latest isolated attack input-transition check results and capture paths.")]
        public static object Status() => new
        {
            passed = Results.Count, failures = Failures.ToArray(),
            report = Output + "/attack-transition-checks.txt", captures = Captures.ToArray()
        };

        [CliCommand("reviewed_attack_preview_start", "Begin the live game for an explicitly requested attack preview; separate from isolated verification.")]
        public static object StartPreview()
        {
            if (!EditorApplication.isPlaying || !MagneticGameManager.Instance)
                throw new InvalidOperationException("Start Play mode before beginning the preview.");
            MagneticGameManager.Instance.BeginGame();
            return new { started = !MagneticGameManager.Instance.TitleScreenActive };
        }

        [CliCommand("reviewed_attack_transition_checks", "Exercise normal, charged, buffered, dash-overlap and airborne held attacks through the real input processor on a remote layer-31 fixture; render its stages and clean up without changing live input, physics, player or timeScale.")]
        public static object Run()
        {
            var manager = MagneticGameManager.Instance;
            if (!EditorApplication.isPlaying || EditorApplication.isPaused || !manager || !manager.Player ||
                manager.TitleScreenActive || manager.IsPaused)
                throw new InvalidOperationException("Begin the game in an unpaused Play session before running isolated attack checks.");
            Results.Clear(); Failures.Clear(); Captures.Clear();
            Directory.CreateDirectory(Output);
            var live = manager.Player;
            var snapshot = Snapshot(live, manager);
            var existingTones = new HashSet<int>(Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Select(source => source.GetInstanceID()));
            GameObject host = null, spearHost = null;
            try
            {
                host = new GameObject("Reviewed attack isolated fixture");
                host.transform.position = Origin;
                var body = host.AddComponent<Rigidbody2D>();
                body.simulated = false;
                var capsule = host.AddComponent<CapsuleCollider2D>();
                capsule.size = new Vector2(.72f, 1.75f);
                capsule.offset = new Vector2(0f, .875f);
                var player = host.AddComponent<MagneticSpearPlayer>();
                spearHost = new GameObject("Reviewed attack isolated spear");
                spearHost.transform.position = Origin;
                var spear = spearHost.AddComponent<MagneticSpearWeapon>();
                player.Initialize(spear); spear.Initialize(player);
                Layer(host.transform); Layer(spearHost.transform);
                var size = capsule.size;
                var offset = capsule.offset;
                var scale = host.transform.localScale;
                var library = (ReviewedCharacterLibrary)Get(player, "reviewedLibrary");
                Require(library != null, "Approved sprite library is loaded.");
                var clip = library.FindClip("attack");
                Require(clip != null && clip.frames.Length == 4 &&
                    clip.frames[0].sprite.name == "attack_03", "Release clip starts with the supplied slash frame.");
                var duration = clip.frames.Sum(frame => frame.durationSeconds);
                Require(Near(duration, .24f), "Attack presentation retains its approved 240 ms duration.");

                ResetFixture(player, true);
                Input(player, true, true, false);
                Require((bool)Get(player, "chargingAttack") && !(bool)Get(player, "attackBuffered"),
                    "A normal press enters preparation through production input-buffer consumption.");
                AssertSprite(player, "attack_00", "Normal press preparation");
                Capture("Unity_Attack_01_Press.png");
                Input(player, false, true, false);
                AssertSprite(player, "attack_00", "Normal held preparation");
                Set(player, "chargeTimer", Mathf.Max(0f, player.CombatSettings.ChargeTime - .001f));
                var normalVelocity = body.linearVelocity;
                Input(player, false, false, true);
                Require(!((bool)Get(player, "chargingAttack")) && Near((float)Get(player, "attackCooldown"), player.CombatSettings.NormalCooldown) &&
                    body.linearVelocity == normalVelocity, "Short release takes the normal cooldown branch without charged velocity.");
                AssertSprite(player, "attack_03", "Normal release impulse");
                Capture("Unity_Attack_02_Release.png");
                SampleRecovery(player, clip, "Normal", true);
                AssertSprite(player, "idle_00", "Normal return to idle");

                ResetFixture(player, true);
                Input(player, true, true, false);
                Set(player, "chargeTimer", player.CombatSettings.ChargeTime);
                AssertSprite(player, "attack_00", "Threshold charge preparation");
                Input(player, false, false, true);
                Require(Near((float)Get(player, "attackCooldown"), player.CombatSettings.ChargedCooldown) &&
                    Near(body.linearVelocity.x, player.CombatSettings.ChargedMinForwardSpeed),
                    "Release at the actual charge threshold uses charged cooldown and forward speed.");
                AssertSprite(player, "attack_03", "Charged release impulse");
                SampleRecovery(player, clip, "Charged", false);

                ResetFixture(player, true);
                Input(player, true, true, false);
                Set(player, "chargeTimer", 0f);
                Input(player, false, false, true);
                Input(player, true, true, false);
                Require((bool)Get(player, "attackBuffered") && !((bool)Get(player, "chargingAttack")),
                    "A second press during cooldown remains queued through the input processor.");
                AssertSprite(player, "attack_03", "Buffered second press during strike");
                Input(player, false, false, true);
                Require((bool)Get(player, "attackBuffered") && (bool)Get(player, "bufferedAttackReleased"),
                    "Releasing the queued click records its release without starting early.");
                AssertSprite(player, "attack_03", "Buffered second release during strike");
                Set(player, "visualAttackTimer", 0f);
                AssertSprite(player, "attack_00", "Released click waiting after the previous visual ends");
                Set(player, "attackCooldown", 0f);
                Input(player, false, false, false);
                Require(!(bool)Get(player, "attackBuffered") && !(bool)Get(player, "chargingAttack") &&
                    Near((float)Get(player, "attackCooldown"), player.CombatSettings.NormalCooldown),
                    "After cooldown a previously released click immediately triggers the next normal attack.");
                AssertSprite(player, "attack_03", "Buffered attack consumption");
                SampleRecovery(player, clip, "Buffered", false);

                ResetFixture(player, true);
                Set(player, "dashTimer", .1f);
                Refresh(player);
                Require(!player.UsesReviewedSprite && Parts(player).All(part => part.enabled) &&
                    ((Transform)Get(spear, "spearVisualRoot")).gameObject.activeSelf,
                    "Dash alone retains its existing unsupported-pose fallback.");
                Input(player, true, true, false);
                AssertSprite(player, "attack_00", "Dash overlapping attack preparation");
                Set(player, "chargeTimer", 0f);
                Input(player, false, false, true);
                AssertSprite(player, "attack_03", "Dash overlapping released strike");
                Set(player, "attackCooldown", .05f);
                Input(player, true, true, false); Input(player, false, false, true);
                Set(player, "visualAttackTimer", 0f);
                AssertSprite(player, "attack_00", "Dash overlapping a released queued attack");
                Set(player, "attackCooldown", 0f);
                Input(player, false, false, false);
                AssertSprite(player, "attack_03", "Dash overlapping buffered strike consumption");
                Set(player, "dashTimer", 0f);
                SampleRecovery(player, clip, "Dash overlap", false);

                ResetFixture(player, false);
                body.linearVelocity = new Vector2(2.75f, 4f);
                Set(player, "doubleJumpAvailable", false);
                Input(player, true, true, false);
                AssertSprite(player, "attack_00", "Airborne preparation");
                var airborneVelocity = body.linearVelocity;
                Set(player, "chargeTimer", 0f);
                Input(player, false, false, true);
                Require(player.AirJumpAvailable && body.linearVelocity == airborneVelocity,
                    "Airborne normal release restores the air slot without altering velocity.");
                AssertSprite(player, "attack_03", "Airborne release impulse");
                SampleRecovery(player, clip, "Airborne", false);
                Require(player.ReviewedAnimation == "jump_rise", "Airborne recovery rejoins current rising motion.");

                Require(capsule.size == size && capsule.offset == offset && host.transform.localScale == scale && !body.simulated,
                    "Fixture collider, scale and disabled simulation are unchanged.");
            }
            catch (Exception exception)
            {
                var cause = exception is TargetInvocationException && exception.InnerException != null ? exception.InnerException : exception;
                Failures.Add(cause.GetType().Name + ": " + cause.Message);
            }
            finally
            {
                foreach (var source in Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (!existingTones.Contains(source.GetInstanceID()) && source.name.StartsWith("Runtime Tone - ", StringComparison.Ordinal) &&
                        Vector3.Distance(source.transform.position, Origin) < 10f) Object.DestroyImmediate(source.gameObject);
                if (host) Object.DestroyImmediate(host);
                if (spearHost) Object.DestroyImmediate(spearHost);
                if (snapshot != Snapshot(live, manager))
                    Failures.Add("Live player, input/settings, physics, checkpoint or time configuration changed.");
                else Results.Add("PASS: Live player, input/settings, physics, checkpoint and time configuration are unchanged.");
                File.WriteAllLines(Output + "/attack-transition-checks.txt", new[]
                {
                    "Reviewed attack transitions: " + Results.Count + " pass, " + Failures.Count + " failures.",
                    "Scope: synchronous actual press/held/release processing on a remote non-simulated fixture; controlled elapsed charge/cooldown/animation timers.",
                    "Checks cover visual continuity and production input branches. They do not simulate OS mouse events or physical campaign traversal."
                }.Concat(Results).Concat(Failures.Select(failure => "FAIL: " + failure)));
            }
            return Status();
        }

        private static void ResetFixture(MagneticSpearPlayer player, bool grounded)
        {
            Set(player, "attackCooldown", 0f); Set(player, "chargeTimer", 0f);
            Set(player, "chargingAttack", false); Set(player, "dashTimer", 0f);
            Call(player, "ClearBufferedAttack"); Call(player, "ResetActionVisuals");
            Set(player, "grounded", grounded); Set(player, "aimDirection", Vector2.right);
            player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
            Refresh(player);
        }

        private static void Input(MagneticSpearPlayer player, bool down, bool held, bool up)
        {
            Call(player, "ProcessAttackInput", down, held, up);
            Refresh(player);
        }

        private static void SampleRecovery(MagneticSpearPlayer player, ReviewedCharacterLibrary.Clip clip, string label, bool capture)
        {
            var duration = clip.frames.Sum(frame => frame.durationSeconds);
            float cursor = 0f;
            for (int i = 0; i < clip.frames.Length; i++)
            {
                float age = cursor + clip.frames[i].durationSeconds * .5f;
                Set(player, "visualAttackTimer", duration - age);
                AssertSprite(player, clip.frames[i].sprite.name, label + " recovery frame " + i);
                if (capture && i == 1) Capture("Unity_Attack_03_Recovery.png");
                cursor += clip.frames[i].durationSeconds;
            }
            Set(player, "visualAttackTimer", 0f);
            Refresh(player);
            AssertSprite(player, null, label + " completed recovery");
        }

        private static void AssertSprite(MagneticSpearPlayer player, string expected, string label)
        {
            Refresh(player);
            var spear = player.Spear;
            var movementTrail = (TrailRenderer)Get(player, "movementTrail");
            var spearTrail = (TrailRenderer)Get(spear, "trail");
            Require(player.UsesReviewedSprite && (expected == null || player.ReviewedSpriteFrame == expected) &&
                Parts(player).Length > 0 && Parts(player).All(part => !part.enabled) &&
                !((Transform)Get(spear, "spearVisualRoot")).gameObject.activeSelf &&
                !movementTrail.enabled && !movementTrail.emitting && !spearTrail.enabled && !spearTrail.emitting,
                label + " uses " + (expected ?? player.ReviewedSpriteFrame) + " with every procedural body part, held spear and trail suppressed.");
        }

        private static void Refresh(MagneticSpearPlayer player)
        {
            var body = player.GetComponent<Rigidbody2D>();
            var position = player.transform.position;
            var velocity = body.linearVelocity;
            var gravity = body.gravityScale;
            Call(player, "UpdateReviewedSprites", 0f);
            if (player.transform.position != position || body.linearVelocity != velocity || body.gravityScale != gravity)
                throw new InvalidOperationException("Sprite rendering changed fixture position, velocity or gravity.");
        }

        private static string Snapshot(MagneticSpearPlayer live, MagneticGameManager manager)
        {
            var values = new List<string>
            {
                live.transform.position.ToString("R"), live.transform.rotation.ToString("R"), live.transform.localScale.ToString("R"),
                live.Velocity.ToString("R"), live.Health.ToString(), live.enabled.ToString(), live.Spear.State.ToString(),
                manager.CurrentCheckpointPosition.ToString("R"), manager.IsPaused.ToString(), manager.TitleScreenActive.ToString(),
                Time.timeScale.ToString("R"), Time.fixedDeltaTime.ToString("R"), Time.maximumDeltaTime.ToString("R"),
                Physics2D.gravity.ToString("R"), Physics2D.simulationMode.ToString(), Physics2D.autoSyncTransforms.ToString(),
                Physics2D.queriesHitTriggers.ToString(), JsonUtility.ToJson(live.MovementSettings), JsonUtility.ToJson(live.CombatSettings),
                File.ReadAllText("ProjectSettings/InputManager.asset"), File.ReadAllText("ProjectSettings/ProjectSettings.asset")
            };
            foreach (var field in new[] { "inputEnabled", "debugMoveOverride", "debugMoveInput", "debugPull", "chargingAttack", "attackBuffered", "chargeTimer", "attackCooldown" })
                values.Add(field + "=" + Get(live, field));
            var body = live.GetComponent<Rigidbody2D>();
            values.Add(body.simulated + ":" + body.gravityScale.ToString("R") + ":" + body.constraints);
            return string.Join("\n", values);
        }

        private static void Capture(string file)
        {
            var cameraHost = new GameObject("Reviewed attack capture camera");
            var target = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            var previous = RenderTexture.active;
            try
            {
                var camera = cameraHost.AddComponent<Camera>();
                camera.enabled = false; camera.orthographic = true;
                camera.orthographicSize = 512f / 96f * .5f;
                camera.transform.position = Origin + new Vector3(0f, 1.35f, -10f);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.055f, .065f, .085f, 1f);
                camera.cullingMask = 1 << 31; camera.allowHDR = false; camera.allowMSAA = false;
                camera.targetTexture = target; camera.Render();
                RenderTexture.active = target;
                image = new Texture2D(512, 512, TextureFormat.RGBA32, false);
                image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0); image.Apply();
                var path = Path.Combine(Output, file);
                File.WriteAllBytes(path, image.EncodeToPNG()); Captures.Add(path);
            }
            finally
            {
                RenderTexture.active = previous;
                if (image) Object.DestroyImmediate(image);
                target.Release(); Object.DestroyImmediate(target); Object.DestroyImmediate(cameraHost);
            }
        }

        private static Renderer[] Parts(MagneticSpearPlayer player) => (Renderer[])Get(player, "proceduralBodyRenderers");
        private static void Layer(Transform root)
        {
            root.gameObject.layer = 31;
            foreach (Transform child in root) Layer(child);
        }
        private static bool Near(float a, float b) => Mathf.Abs(a - b) < .0001f;
        private static void Require(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
            Results.Add("PASS: " + label);
        }
        private static object Get(object target, string field) => target.GetType().GetField(field, Members).GetValue(target);
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, Members).SetValue(target, value);
        private static void Call(object target, string method, params object[] args) => target.GetType().GetMethod(method, Members).Invoke(target, args);
    }
}
