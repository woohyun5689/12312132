using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static class FoundryTraversalChecks
    {
        private static readonly List<string> Results = new();
        private static bool running;
        private const string Report = "output/IronFoundry/traversal-checks.txt";

        [MenuItem("Tools/Iron Foundry/Run Traversal Physics Checks")]
        public static void Run()
        {
            if (!EditorApplication.isPlaying) throw new InvalidOperationException("Enter Play mode first.");
            if (running) return;
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage) throw new InvalidOperationException("Run checks in IronFoundry.");
            stage.StartCoroutine(Check(stage));
        }

        private static IEnumerator Check(FoundryStageController stage)
        {
            running = true;
            Results.Clear();
            Directory.CreateDirectory("output/IronFoundry");
            File.WriteAllText(Report, "RUNNING\n");
            var player = MagneticGameManager.Instance.Player;
            var body = player.GetComponent<Rigidbody2D>();
            var fixtures = new GameObject("Temporary Traversal Physics Fixtures");
            var normal = Fixture(fixtures.transform, "Steel Wall", new Vector2(117, 100), new Vector2(1, 8), false);
            var anchor = Fixture(fixtures.transform, "Anchor", new Vector2(110, 108), Vector2.one, true);
            var originalConstraints = body.constraints;
            try
            {
                player.RecoverAt(new Vector2(110, 99));
                body.constraints = RigidbodyConstraints2D.FreezeRotation;
                Physics2D.SyncTransforms();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                player.DebugQueueJump();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                player.DebugStartDash();
                Require(!player.AirJumpAvailable && !player.AirDashAvailable,
                    "Air actions are consumed before refill (jump=" + player.AirJumpAvailable +
                    ", dash=" + player.AirDashAvailable + ", grounded=" + player.IsGrounded + ")");
                body.constraints = RigidbodyConstraints2D.FreezeAll;
                Require(player.Spear.DebugThrowAt(normal.transform.position), "Throw at steel accepted");
                float timeout = Time.realtimeSinceStartup + 2.5f;
                while (player.Spear.State != SpearState.Held && Time.realtimeSinceStartup < timeout)
                {
                    Require(player.Spear.State != SpearState.Anchored, "Steel never anchors", false);
                    yield return new WaitForFixedUpdate();
                }
                Require(player.Spear.State == SpearState.Held, "Steel rejects spear and recalls");
                Require(player.Spear.DebugThrowAt(anchor.transform.position), "Throw at anchor accepted");
                yield return WaitForAnchor(player);
                Require(player.Traversal.HasRope && player.AirJumpAvailable && player.AirDashAvailable,
                    "Anchor attaches physical rope and refills jump/dash");
                body.constraints = RigidbodyConstraints2D.FreezeRotation;
                body.linearVelocity = new Vector2(8, 0);
                player.DebugSetMove(Vector2.right, true);
                player.DebugSetPull(false);
                float beforeX = body.position.x;
                for (int i = 0; i < 22; i++) yield return new WaitForFixedUpdate();
                Require(player.Traversal.IsSwinging, "Releasing Q keeps swing active");
                Require(body.position.x > beforeX + 0.5f, "Swing keeps tangential movement");
                Require(Vector2.Distance(player.CorePosition, player.Spear.AnchorPosition) <= player.Traversal.RopeLength + 0.4f,
                    "Physical tether enforces maximum rope length");
                player.DebugQueueJump();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                Require(!player.Traversal.HasRope && body.linearVelocity.y > 0 && body.linearVelocity.x > 1,
                    "Swing jump detaches and carries horizontal momentum");

                player.RecoverAt(new Vector2(110, 99));
                player.DebugSetMove(Vector2.zero, false);
                body.constraints = RigidbodyConstraints2D.FreezeAll;
                Require(player.Spear.DebugThrowAt(anchor.transform.position), "Reel setup throw accepted");
                yield return WaitForAnchor(player);
                body.constraints = RigidbodyConstraints2D.FreezeRotation;
                float initialLength = player.Traversal.RopeLength;
                player.DebugSetPull(true);
                for (int i = 0; i < 10; i++) yield return new WaitForFixedUpdate();
                Require(player.IsPulling && player.Traversal.RopeLength < initialLength - 0.5f,
                    "Holding Q reels in the physical tether");
                player.DebugQueueJump();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                Require(!player.Traversal.HasRope && !player.IsPulling && body.linearVelocity.y > 0,
                    "Jump works while Q remains held");

                player.DebugSetPull(false);
                player.RecoverAt(new Vector2(110, 105.8f));
                body.constraints = RigidbodyConstraints2D.FreezeAll;
                Require(player.Spear.DebugThrowAt(anchor.transform.position), "Arrival setup throw accepted");
                yield return WaitForAnchor(player);
                body.constraints = RigidbodyConstraints2D.FreezeRotation;
                player.DebugSetPull(true);
                timeout = Time.realtimeSinceStartup + 2f;
                while (!player.Traversal.ArrivalGranted && Time.realtimeSinceStartup < timeout)
                    yield return new WaitForFixedUpdate();
                Require(player.Traversal.ArrivalGranted && player.AirJumpAvailable && player.AirDashAvailable,
                    "Arrival grants a second aerial refill");

                player.DebugSetPull(false);
                player.RecoverAt(new Vector2(116.12f, 99));
                body.constraints = RigidbodyConstraints2D.FreezeRotation;
                player.DebugSetMove(Vector2.right, true);
                for (int i = 0; i < 8; i++) yield return new WaitForFixedUpdate();
                Require(player.Traversal.IsWallClinging && Mathf.Abs(body.linearVelocity.y) < 0.1f,
                    "Holding toward a steel wall clings without falling");
                player.DebugQueueJump();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                Require(body.linearVelocity.x < -1 && body.linearVelocity.y > 0 && !player.Traversal.IsWallClinging,
                    "Wall jump kicks away and upward");
                Results.Add("ALL PASS");
                File.WriteAllLines(Report, Results);
                Debug.Log("[FOUNDRY TRAVERSAL CHECKS] ALL PASS");
            }
            finally
            {
                player.DebugSetPull(false);
                player.DebugSetMove(Vector2.zero, false);
                body.constraints = originalConstraints;
                player.RecoverAt(stage.playerStart.position);
                Object.Destroy(fixtures);
                running = false;
            }
        }

        private static IEnumerator WaitForAnchor(MagneticSpearPlayer player)
        {
            float timeout = Time.realtimeSinceStartup + 2.5f;
            while (player.Spear.State != SpearState.Anchored && Time.realtimeSinceStartup < timeout)
                yield return new WaitForFixedUpdate();
            Require(player.Spear.State == SpearState.Anchored, "Spear physically hits anchor");
        }

        private static GameObject Fixture(Transform parent, string name, Vector2 position, Vector2 size, bool magnetic)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent);
            obj.transform.position = position;
            obj.AddComponent<BoxCollider2D>().size = size;
            if (magnetic)
            {
                obj.GetComponent<BoxCollider2D>().isTrigger = true;
                obj.AddComponent<MagneticSurface2D>();
            }
            else obj.AddComponent<GroundSurface2D>();
            Physics2D.SyncTransforms();
            return obj;
        }

        private static void Require(bool condition, string description, bool reportPass = true)
        {
            if (condition)
            {
                if (reportPass) Results.Add("PASS: " + description);
                return;
            }
            Results.Add("FAIL: " + description);
            File.WriteAllLines(Report, Results);
            throw new InvalidOperationException("[FOUNDRY TRAVERSAL CHECKS] " + description);
        }
    }
}
