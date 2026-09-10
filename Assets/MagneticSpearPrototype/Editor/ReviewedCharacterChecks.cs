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
    public static class ReviewedCharacterChecks
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private const string Output = "output/sprite_review_20260909/applied_v7";
        private static readonly List<string> Results = new();
        private static readonly List<string> Failures = new();
        private static readonly Vector3 Origin = new(12000f, 12000f, 0f);

        [CliCommand("reviewed_character_status", "Read the live player's reviewed sprite, fallback, effect count and latest isolated integration-check results.")]
        public static object Status()
        {
            var player = MagneticGameManager.Instance ? MagneticGameManager.Instance.Player : null;
            return new { play = EditorApplication.isPlaying, player = player ? player.name : null,
                library = player && player.HasReviewedSpriteLibrary, spriteVisible = player && player.UsesReviewedSprite,
                animation = player ? player.ReviewedAnimation : null, frame = player ? player.ReviewedSpriteFrame : null,
                airJumpEffects = player ? player.ReviewedAirJumpEffectCount : 0,
                passed = Results.Count, failures = Failures.ToArray(), report = Output + "/integration-checks.txt" };
        }

        [CliCommand("reviewed_character_checks", "Run isolated synchronous production jump/attack/damage and sprite checks, render three layer-31 captures, and destroy all test objects. No real-player, map, timeScale or scene save changes.")]
        public static object Run()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused)
                throw new InvalidOperationException("Run in an initialized Play session.");
            Results.Clear(); Failures.Clear();
            Directory.CreateDirectory(Output);
            var manager = MagneticGameManager.Instance;
            if (manager && (manager.TitleScreenActive || manager.IsPaused))
                throw new InvalidOperationException("Begin the game and close the pause menu before running the isolated checks.");
            var live = manager ? manager.Player : null;
            var livePosition = live ? live.transform.position : Vector3.zero;
            var liveVelocity = live ? live.Velocity : Vector2.zero;
            var liveHealth = live ? live.Health : 0;
            var checkpoint = manager ? manager.CurrentCheckpointPosition : Vector2.zero;
            var timescale = Time.timeScale;
            var existingEffects = new HashSet<int>(Object.FindObjectsByType<ReviewedDoubleJumpImpact>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Select(effect => effect.GetInstanceID()));
            var existingTones = new HashSet<int>(Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None)
                .Select(source => source.GetInstanceID()));
            GameObject host = null, spearHost = null;
            try
            {
                host = new GameObject("Reviewed character isolated checks");
                host.transform.position = Origin;
                var body = host.AddComponent<Rigidbody2D>();
                body.simulated = false;
                var capsule = host.AddComponent<CapsuleCollider2D>();
                capsule.size = new Vector2(.72f, 1.75f);
                capsule.offset = new Vector2(0f, .875f);
                var player = host.AddComponent<MagneticSpearPlayer>();
                spearHost = new GameObject("Reviewed character isolated spear");
                spearHost.transform.position = Origin;
                var spear = spearHost.AddComponent<MagneticSpearWeapon>();
                player.Initialize(spear);
                spear.Initialize(player);
                Layer(host.transform); Layer(spearHost.transform);
                var size = capsule.size;
                var offset = capsule.offset;
                var playerScale = host.transform.localScale;
                Set(player, "grounded", true);
                Set(player, "aimDirection", Vector2.right);
                Refresh(player);
                Require(player.HasReviewedSpriteLibrary && player.ReviewedAnimation == "idle" &&
                    player.ReviewedSpriteFrame == "idle_00", "Approved resource library drives the live idle renderer.");
                var parts = (Renderer[])Get(player, "proceduralBodyRenderers");
                var spearVisual = (Transform)Get(spear, "spearVisualRoot");
                Require(parts.Length > 0 && parts.All(part => !part.enabled) && !spearVisual.gameObject.activeSelf,
                    "Sprite body suppresses every old body renderer and the duplicate held spear.");
                Require(!((TrailRenderer)Get(player, "movementTrail")).enabled && !((TrailRenderer)Get(spear, "trail")).enabled,
                    "Reviewed art has no leftover procedural body cone or held-weapon trail dot.");
                Capture(player, "Unity_Idle.png");

                Set(player, "doubleJumpAvailable", true);
                body.linearVelocity = new Vector2(2.75f, 0f);
                player.DebugQueueJump();
                Call(player, "TryConsumeJumpBuffer");
                Require(Near(player.Velocity.x, 2.75f) && Near(player.Velocity.y, 16f) &&
                    player.AirJumpAvailable && player.ReviewedAirJumpEffectCount == 0,
                    "Production grounded jump applies 16 m/s immediately, preserving X and the air slot without air VFX.");
                player.DebugQueueJump();
                Call(player, "TryConsumeJumpBuffer");
                Require(Near(player.Velocity.y, 13.3f) && Near(player.Velocity.x, 2.75f) &&
                    !player.AirJumpAvailable && player.ReviewedAirJumpEffectCount == 1 &&
                    player.ReviewedSpriteFrame == "double_jump_00",
                    "Production second jump immediately applies 13.3 m/s, consumes one slot and starts one effect/first pose.");
                var firstEffect = NewEffects(existingEffects).Single();
                Require(firstEffect.transform.parent == null && firstEffect.transform.position == Origin && firstEffect.QuadCount > 0,
                    "The actual spawned air effect is independent and anchored at the impulse's foot position.");
                var airVelocity = player.Velocity;
                player.DebugQueueJump();
                Call(player, "TryConsumeJumpBuffer");
                Require(player.Velocity == airVelocity && player.ReviewedAirJumpEffectCount == 1,
                    "Denied third jump neither changes velocity nor creates another effect.");
                Set(player, "jumpBufferTimer", 0f);

                var library = (ReviewedCharacterLibrary)Get(player, "reviewedLibrary");
                var jumpClip = library.FindClip("double_jump");
                Require(jumpClip != null && jumpClip.frames.Length == 3 &&
                    Near(jumpClip.frames[0].durationSeconds, .04f) && Near(jumpClip.frames[1].durationSeconds, .06f) &&
                    Near(jumpClip.frames[2].durationSeconds, .08f), "The approved double-jump timings remain 40/60/80 ms.");
                var ages = new[] { 0f, .0399f, .04f, .0999f, .1f, .1799f };
                var frames = new[] { "double_jump_00", "double_jump_00", "double_jump_01", "double_jump_01", "double_jump_02", "double_jump_02" };
                for (int i = 0; i < ages.Length; i++)
                {
                    Set(player, "reviewedAirJumpAge", ages[i]);
                    Refresh(player);
                    Require(player.ReviewedSpriteFrame == frames[i], "Runtime sprite boundary at " + (ages[i] * 1000f).ToString("F1") + " ms selects " + frames[i] + ".");
                }
                Set(player, "reviewedAirJumpAge", .18f);
                Refresh(player);
                Require(player.ReviewedAnimation == "jump_rise", "At 180 ms the double-jump clip rejoins current vertical motion.");
                Set(player, "reviewedAirJumpAge", .06f);
                host.transform.position = Origin + Vector3.up * (13.3f * .06f - .5f * 39.24f * .06f * .06f);
                body.position = host.transform.position;
                Call(firstEffect, "RebuildMesh", 60d);
                Layer(firstEffect.transform);
                Refresh(player);
                Require(firstEffect.transform.position == Origin, "Air ring stays at takeoff as the character rises.");
                Capture(player, "Unity_DoubleJump_60ms.png");

                host.transform.position = Origin;
                body.position = Origin;
                Set(player, "attackCooldown", 0f);
                Call(player, "PerformAttack", player.CombatSettings.NormalDamage, DamageKind.Melee,
                    player.CombatSettings.NormalRadius, player.CombatSettings.NormalHitStop);
                Require(player.AirJumpAvailable, "Actual airborne attack restores one air jump even with no target.");
                player.DebugQueueJump();
                Call(player, "TryConsumeJumpBuffer");
                Require(!player.AirJumpAvailable && player.ReviewedAirJumpEffectCount == 2 &&
                    player.ReviewedSpriteFrame == "double_jump_00",
                    "A restored air slot allows a new impulse/effect and immediately interrupts the attack with the first air-jump pose.");
                Set(player, "visualAttackTimer", 0f);

                Require(spear.Throw(Vector2.right), "Production spear throw succeeds from held state.");
                Refresh(player);
                Require(!player.UsesReviewedSprite && parts.All(part => part.enabled) && spearVisual.gameObject.activeSelf,
                    "While spear is flying, procedural weaponless body and external spear remain visible.");
                Require(((TrailRenderer)Get(spear, "trail")).enabled && ((TrailRenderer)Get(spear, "trail")).emitting,
                    "Actual thrown-spear trail resumes after the held sprite hides it.");
                spear.BeginReturn(); Refresh(player);
                Require(!player.UsesReviewedSprite && spearVisual.gameObject.activeSelf,
                    "Returning spear stays separate without a second spear in sprite hands.");
                spear.ForceHeld();
                Set(player, "visualThrowTimer", 0f);
                Set(player, "dashTimer", .1f); Refresh(player);
                Require(!player.UsesReviewedSprite && spearVisual.gameObject.activeSelf,
                    "Unsupported dash keeps its procedural pose and held spear.");
                Set(player, "dashTimer", 0f);
                Set(player, "chargingAttack", true); Refresh(player);
                Require(player.UsesReviewedSprite && parts.All(part => !part.enabled) && !spearVisual.gameObject.activeSelf,
                    "Charge preparation retains the sprite body and suppresses procedural body/held spear.");
                Set(player, "chargingAttack", false);

                Set(player, "invulnerabilityTimer", 0f);
                int healthBefore = player.Health;
                Require(player.TakeDamage(1, Origin + Vector3.left) && player.Health == healthBefore - 1,
                    "Actual nonlethal damage changes only the isolated player's health and applies knockback.");
                Set(player, "invulnerabilityTimer", .16f); Refresh(player);
                var renderer = (SpriteRenderer)Get(player, "reviewedRenderer");
                Require(renderer.enabled && renderer.color.g < .9f, "Damage feedback reaches the sprite renderer.");

                // Do not call lethal TakeDamage: that would invoke the real scene manager's respawn.
                Set(player, "<Health>k__BackingField", 0);
                Call(player, "NotifyReviewedDamage");
                Require(player.ReviewedSpriteFrame == "death_00", "Controlled lethal state starts the accepted generated death pose.");
                Set(player, "reviewedDeathAge", .121f); Refresh(player);
                Require(player.ReviewedSpriteFrame == "death_01", "Death progresses into the generated kneel pose.");
                Set(player, "reviewedDeathAge", .55f); Refresh(player);
                Require(player.ReviewedSpriteFrame == "death_02", "Death retains the accepted generated final pose.");
                foreach (var effect in NewEffects(existingEffects)) effect.gameObject.SetActive(false);
                Capture(player, "Unity_Death_Final.png");
                player.RecoverAt(Origin);
                Set(player, "grounded", true); Refresh(player);
                Require(player.Health == player.MaxHealth && player.ReviewedAnimation == "idle" &&
                    (float)Get(player, "reviewedAirJumpAge") < 0f && !(bool)Get(player, "reviewedDeathStarted"),
                    "Production checkpoint recovery clears death/jump presentation and returns to idle.");
                Require(capsule.size == size && capsule.offset == offset && host.transform.localScale == playerScale && !body.simulated,
                    "Collider dimensions, body scale and disabled fixture simulation remain unchanged.");
                var quads = new List<ReviewedDoubleJumpImpact.PixelQuad>();
                ReviewedDoubleJumpImpact.SampleQuads(219d, quads);
                Require(quads.Count > 0, "Last air fragments are still present before 220 ms.");
                ReviewedDoubleJumpImpact.SampleQuads(220d, quads);
                Require(quads.Count == 0, "Approved impact geometry ends at 220 ms.");
            }
            catch (Exception exception)
            {
                var cause = exception is TargetInvocationException && exception.InnerException != null ? exception.InnerException : exception;
                Failures.Add(cause.GetType().Name + ": " + cause.Message);
            }
            finally
            {
                foreach (var effect in NewEffects(existingEffects)) Object.DestroyImmediate(effect.gameObject);
                foreach (var source in Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
                    if (!existingTones.Contains(source.GetInstanceID()) && source.name.StartsWith("Runtime Tone - ", StringComparison.Ordinal) &&
                        Vector3.Distance(source.transform.position, Origin) < 10f) Object.DestroyImmediate(source.gameObject);
                if (host) Object.DestroyImmediate(host);
                if (spearHost) Object.DestroyImmediate(spearHost);
                if (Time.timeScale != timescale || (live && (live.transform.position != livePosition || live.Velocity != liveVelocity || live.Health != liveHealth)) ||
                    (manager && manager.CurrentCheckpointPosition != checkpoint))
                    Failures.Add("Live player, checkpoint or timeScale changed during isolated synchronous checks.");
                else Results.Add("PASS: Live player position/velocity/health, checkpoint and timeScale are unchanged.");
                File.WriteAllLines(Output + "/integration-checks.txt", new[] {
                    "Reviewed character integration: " + Results.Count + " pass, " + Failures.Count + " failures.",
                    "Scope: synchronous production branches on a remote, non-simulated fixture; controlled pose captures at 96 screen pixels/unit.",
                    "Death selection is controlled by fixture health/age; this does not assert an end-to-end real manager respawn or physical campaign traversal." }
                    .Concat(Results).Concat(Failures.Select(failure => "FAIL: " + failure)));
            }
            return new { passed = Results.Count, failures = Failures.ToArray(), report = Output + "/integration-checks.txt",
                captures = new[] { Output + "/Unity_Idle.png", Output + "/Unity_DoubleJump_60ms.png", Output + "/Unity_Death_Final.png" } };
        }

        private static void Refresh(MagneticSpearPlayer player)
        {
            var body = player.GetComponent<Rigidbody2D>();
            var position = player.transform.position;
            var velocity = body.linearVelocity;
            var gravity = body.gravityScale;
            Call(player, "UpdateReviewedSprites", 0f);
            if (player.transform.position != position || body.linearVelocity != velocity || body.gravityScale != gravity)
                throw new InvalidOperationException("Sprite presentation changed root position, velocity or gravity.");
        }

        private static ReviewedDoubleJumpImpact[] NewEffects(HashSet<int> existing) =>
            Object.FindObjectsByType<ReviewedDoubleJumpImpact>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(effect => !existing.Contains(effect.GetInstanceID())).ToArray();

        private static void Capture(MagneticSpearPlayer player, string file)
        {
            var cameraHost = new GameObject("Reviewed capture camera");
            var target = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            var previousTarget = RenderTexture.active;
            try
            {
                var camera = cameraHost.AddComponent<Camera>();
                camera.enabled = false; camera.orthographic = true;
                camera.orthographicSize = 512f / 96f * .5f;
                camera.transform.position = Origin + new Vector3(0f, 1.35f, -10f);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.055f, .065f, .085f, 1f);
                camera.cullingMask = 1 << 31;
                camera.allowHDR = false; camera.allowMSAA = false;
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image = new Texture2D(512, 512, TextureFormat.RGBA32, false);
                image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0); image.Apply();
                File.WriteAllBytes(Path.Combine(Output, file), image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previousTarget;
                if (image) Object.DestroyImmediate(image);
                target.Release(); Object.DestroyImmediate(target); Object.DestroyImmediate(cameraHost);
            }
        }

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
