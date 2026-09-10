using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Actual no-stick TileBase occupancy and first-collider checks; no colour-based inference.</summary>
    public static class FoundryWallPanelChecks
    {
        private const string RulePath = "Assets/MagneticSpearPrototype/Data/IronFoundry/NoStickWallPanel_RuleTile.asset";
        private static readonly Vector3Int[] Directions = { Vector3Int.left, Vector3Int.right, Vector3Int.down, Vector3Int.up };
        private static string baselineScene, baselineUnion, baselineLandings;
        private static bool running;
        private static string phase = "not run";
        private static double startedAt, finishedAt;
        private static readonly List<string> PlayResults = new(), PlayFailures = new();
        private static int completedShots;
        private static Snapshot activeSnapshot;

        private sealed class Face
        {
            public Vector3Int cell;
            public Vector2 point, normal;
            public int room;
        }
        private sealed class Geometry
        {
            public FoundryStageController stage;
            public FoundryCampaignRoute route;
            public Tilemap normal, magnetic;
            public TileBase panelTile;
            public readonly HashSet<Vector3Int> normalCells = new(), magneticCells = new(), union = new(), panels = new();
            public readonly List<Face> panelFaces = new(), magneticFaces = new();
            public string unionHash, landingHash;
            public int overlap, landingCount;
        }

        [CliCommand("foundry_wall_panel_baseline", "Capture actual occupied-cell union and every landing coordinate before magnetic/nonmagnetic transfer. Read-only; no source-classification hash is assumed to remain unchanged.")]
        public static object Baseline()
        {
            var data = Read();
            baselineScene = data.stage.gameObject.scene.path; baselineUnion = data.unionHash; baselineLandings = data.landingHash;
            return new { captured = true, scene = baselineScene, occupied = data.union.Count, safeLandings = data.landingCount,
                unionHash = baselineUnion, landingHash = baselineLandings, sceneDirty = data.stage.gameObject.scene.isDirty };
        }

        [CliCommand("foundry_wall_panel_checks", "Inspect actual panel tiles, exposed wall/ceiling faces and first physical collisions. Compare optional pre-edit union/landing hashes and reuse the full character-scale safety checks.")]
        public static object Check([CliArg("expected_union", "Optional union hash returned by baseline, useful across script reloads.")] string expectedUnion = "",
            [CliArg("expected_landings", "Optional landing hash returned by baseline, useful across script reloads.")] string expectedLandings = "")
        {
            var data = Read(); var failures = new List<string>();
            if (!data.panelTile || data.panels.Count == 0) failures.Add("The dedicated no-stick panel TileBase is missing from physical map 01.");
            if (data.overlap != 0) failures.Add("Physical normal/magnetic cells overlap: " + data.overlap + ".");
            if (data.union.Count != 207872) failures.Add("The existing occupied terrain count changed: " + data.union.Count + ".");
            if (data.landingCount != 77) failures.Add("All 77 safe landing records must remain.");
            int walls = data.panelFaces.Count(f => Mathf.Abs(f.normal.x) > .5f);
            int ceilings = data.panelFaces.Count(f => f.normal.y < -.5f);
            if (walls == 0 || ceilings == 0) failures.Add("Actual panel tiles must form both exposed walls and ceiling undersides, not only floor paint.");
            foreach (var map in new[] { data.normal, data.magnetic })
            {
                var collider = map.GetComponent<TilemapCollider2D>();
                if (!collider || !collider.enabled || collider.isTrigger || !map.GetComponent<GroundSurface2D>()) failures.Add(map.name + ": physical terrain/wall-climb contract is missing.");
                else if (collider.hasTilemapChanges) failures.Add(map.name + ": collider still has pending tile changes.");
            }
            if (data.normal.GetComponentInParent<MagneticSurface2D>() || !data.magnetic.GetComponent<MagneticSurface2D>())
                failures.Add("Map-level real magnetic-target classification is incorrect.");
            int firstHits = 0, coveredByClosedGate = 0; var rayFailures = new List<object>();
            foreach (var face in data.panelFaces)
            {
                // A zero-radius first-hit test checks the exact cell's face;
                // the separate live throws use the real .25m spear radius.
                var origin = face.point + face.normal * .4f;
                var hit = FirstRay(origin, -face.normal, .65f, null);
                bool pass = hit.collider && IsNormalCollider(hit.collider, data) &&
                    Target(hit.collider) == null && Vector2.Distance(hit.point, face.point) < .08f;
                // A closed checkpoint gate may deliberately cover part of an
                // otherwise valid panel. Only that known solid blocker receives
                // an occlusion exemption; still verify the exact physical panel
                // hit behind it, rather than accepting a source tile by name.
                var gate = hit.collider ? hit.collider.GetComponentInParent<FoundryStageGate2D>() : null;
                if (!pass && gate && gate.isActiveAndEnabled && !gate.IsOpen && gate.blocker &&
                    gate.blocker.enabled && !gate.blocker.isTrigger && hit.collider == gate.blocker)
                {
                    var underlying = Physics2D.RaycastAll(origin, -face.normal, .65f)
                        .Where(h => Eligible(h.collider, null) && IsNormalCollider(h.collider, data))
                        .OrderBy(h => h.distance).FirstOrDefault(h => Vector2.Distance(h.point, face.point) < .08f);
                    if (underlying.collider && Target(underlying.collider) == null)
                    { pass = true; coveredByClosedGate++; }
                }
                if (pass) firstHits++;
                else if (rayFailures.Count < 32) rayFailures.Add(new { face.room, x = face.point.x, y = face.point.y,
                    nx = face.normal.x, ny = face.normal.y, collider = hit.collider ? hit.collider.name : null });
            }
            if (firstHits != data.panelFaces.Count) failures.Add("Actual first physical hit is not the expected nonmagnetic panel on " + (data.panelFaces.Count - firstHits) + " faces.");
            if (string.IsNullOrEmpty(expectedUnion) && baselineScene == data.stage.gameObject.scene.path) expectedUnion = baselineUnion;
            if (string.IsNullOrEmpty(expectedLandings) && baselineScene == data.stage.gameObject.scene.path) expectedLandings = baselineLandings;
            bool? sameUnion = string.IsNullOrEmpty(expectedUnion) ? null : data.unionHash == expectedUnion;
            bool? sameLandings = string.IsNullOrEmpty(expectedLandings) ? null : data.landingHash == expectedLandings;
            if (sameUnion == false) failures.Add("The original occupied-cell union changed, not just material classification.");
            if (sameLandings == false) failures.Add("A safe landing position changed.");
            var character = FoundryCharacterScaleChecks.Check();
            bool characterPass = (bool)character.GetType().GetProperty("passed").GetValue(character);
            if (!characterPass)
            {
                failures.Add("Full character-scale landing/anchor/gate safety checks failed.");
                if (character.GetType().GetProperty("failures").GetValue(character) is IEnumerable<string> detail) failures.AddRange(detail);
            }
            return new { passed = failures.Count == 0, failures, panelTile = RulePath, panelCells = data.panels.Count,
                exposedPanelFaces = data.panelFaces.Count, wallFaces = walls, ceilingFaces = ceilings,
                verifiedPanelFaces = firstHits, verifiedFirstHits = firstHits - coveredByClosedGate, coveredByClosedGate,
                rayFailures, roomCounts = data.panelFaces.GroupBy(f => f.room).OrderBy(g => g.Key)
                    .Select(g => new { room = g.Key, walls = g.Count(f => Mathf.Abs(f.normal.x) > .5f), ceilings = g.Count(f => f.normal.y < -.5f) }).ToArray(),
                occupiedCells = data.union.Count, overlappingCells = data.overlap, safeLandings = data.landingCount,
                unionHash = data.unionHash, landingHash = data.landingHash, unionMatchesBaseline = sameUnion, landingsMatchBaseline = sameLandings,
                characterScalePassed = characterPass, sceneDirty = data.stage.gameObject.scene.isDirty,
                scope = "Actual physical source cells and colliders; nullable baseline results are not preservation claims. Live flights are separate." };
        }

        [CliCommand("foundry_wall_panel_play_status", "Read bounded actual no-stick panel throw/black-neighbour/climb test progress.")]
        public static object PlayStatus() => new { running, phase, completedShots, failed = PlayFailures.Count,
            failures = PlayFailures.ToArray(), results = PlayResults.ToArray(),
            seconds = startedAt > 0 ? (running ? EditorApplication.timeSinceStartup : finishedAt) - startedAt : 0 };

        [CliCommand("foundry_wall_panel_play_checks", "Use actual placed panel walls/ceilings and adjacent black terrain: raw spear flights must fail on panels and anchor on black surfaces; verify one real panel wall still climbs. Runtime state restored in finally; no tiles/gates are changed.")]
        public static object PlayChecks()
        {
            if (running) return new { started = false, running };
            var data = Read(); var manager = MagneticGameManager.Instance; var player = manager ? manager.Player : null;
            if (!EditorApplication.isPlaying || EditorApplication.isPaused || Time.timeScale <= 0f || !player || !player.Spear || !player.Traversal)
                throw new InvalidOperationException("Use an initialized, unpaused Play session.");
            if (data.stage.IsCleared || data.stage.IsPaused || manager.IsRespawning || manager.Completed || manager.TitleScreenActive ||
                player.Health != player.MaxHealth || player.Spear.State != SpearState.Held || !player.IsGrounded || player.HasBufferedThrow)
                throw new InvalidOperationException("Start with a grounded, full-health player holding the spear and no recovery/clear transition.");
            foreach (string field in new[] { "respawnRoutine", "hitStopRoutine", "inputEnableRoutine" })
                if (Get<Coroutine>(manager, field) != null) throw new InvalidOperationException("Wait for manager transitions before panel checks.");
            var follow = data.stage.stageCamera.GetComponent<PrototypeCamera2D>();
            if (follow && Get<Coroutine>(follow, "shakeRoutine") != null) throw new InvalidOperationException("Wait for camera shake before panel checks.");
            var plan = SelectShots(data, player);
            if (!plan.Any(s => !s.magnetic && Mathf.Abs(s.face.normal.x) > .5f) || !plan.Any(s => !s.magnetic && s.face.normal.y < -.5f))
                throw new InvalidOperationException("No clear real wall-and-ceiling raw-shot test plan was found.");
            PlayResults.Clear(); PlayFailures.Clear(); completedShots = 0; phase = "starting";
            activeSnapshot = new Snapshot(data.stage, player); running = true; startedAt = EditorApplication.timeSinceStartup;
            try { data.stage.StartCoroutine(Run(data, player, plan, activeSnapshot)); }
            catch { running = false; activeSnapshot.Restore(); activeSnapshot = null; throw; }
            return new { started = true, plannedShots = plan.Count, maximumSeconds = 90,
                scope = "At most one wall and ceiling per room, each paired with actual nearby black terrain; raw Throw(false), no aim assistance." };
        }

        private sealed class Shot { public Face face; public Vector2 foot; public bool magnetic; }
        private static List<Shot> SelectShots(Geometry data, MagneticSpearPlayer player)
        {
            var shots = new List<Shot>();
            foreach (var group in data.panelFaces.Where(f => f.normal.y < -.5f || Mathf.Abs(f.normal.x) > .5f)
                .GroupBy(f => (f.room, ceiling: f.normal.y < -.5f)).OrderBy(g => g.Key.room).ThenBy(g => g.Key.ceiling))
            {
                Shot selected = null, black = null;
                // Keep the .25m spear sweep away from classification joins.
                foreach (var face in group.OrderBy(f => f.point.x).ThenBy(f => f.point.y))
                {
                    var tangent = new Vector3Int(Mathf.RoundToInt(-face.normal.y), Mathf.RoundToInt(face.normal.x), 0);
                    if (!data.panels.Contains(face.cell + tangent) || !data.panels.Contains(face.cell - tangent)) continue;
                    if (!TryShot(data, player, face, false, out selected)) continue;
                    foreach (var candidate in data.magneticFaces.Where(f => f.room == face.room && Vector2.Dot(f.normal, face.normal) > .99f &&
                        Vector2.Distance(f.point, face.point) <= 10f).OrderBy(f => Vector2.Distance(f.point, face.point)))
                    {
                        if (TryShot(data, player, candidate, true, out black)) break;
                    }
                    if (black != null) break;
                    selected = null;
                }
                if (selected == null || black == null) throw new InvalidOperationException("No safe clear panel + black-neighbour flight pair for room " + group.Key.room + (group.Key.ceiling ? " ceiling." : " wall."));
                shots.Add(selected); shots.Add(black);
            }
            return shots;
        }
        private static bool TryShot(Geometry data, MagneticSpearPlayer player, Face face, bool magnetic, out Shot shot)
        {
            shot = null;
            foreach (float distance in new[] { 3f, 4f, 5f, 2f })
            {
                Vector2 core = face.point + face.normal * distance;
                Vector2 foot = core - Vector2.up * .875f;
                if (foot.x <= data.stage.horizontalLimits.x + 1f || foot.x >= data.stage.horizontalLimits.y - 1f || foot.y < data.stage.fallRespawnY + 2f) continue;
                if (Physics2D.OverlapCapsuleAll(core, new Vector2(.70f, 1.73f), CapsuleDirection2D.Vertical, 0f)
                    .Any(c => c && c.enabled && c.gameObject.activeInHierarchy && !c.transform.IsChildOf(player.transform) && !c.GetComponentInParent<MagneticSpearWeapon>())) continue;
                var hit = FirstCircle(core, player.CombatSettings.AnchorAssistRadius, -face.normal, distance + .2f, player);
                if (!hit.collider || Vector2.Distance(hit.point, face.point) > .3f || (Target(hit.collider) != null) != magnetic) continue;
                if (!magnetic && !IsNormalCollider(hit.collider, data)) continue;
                if (magnetic && hit.collider.GetComponentInParent<FoundryStageMotion2D>()) continue;
                shot = new Shot { face = face, foot = foot, magnetic = magnetic }; return true;
            }
            return false;
        }

        private static IEnumerator Run(Geometry data, MagneticSpearPlayer player, List<Shot> shots, Snapshot snapshot)
        {
            var body = player.GetComponent<Rigidbody2D>(); var spear = player.Spear; bool finished = false;
            var steps = new Stack<IEnumerator>(); steps.Push(Sequence());
            try
            {
                snapshot.IsolateMarkers();
                while (steps.Count > 0)
                {
                    object next = null; bool failed = false;
                    try
                    {
                        Require(EditorApplication.timeSinceStartup - startedAt < 90, "90-second live panel check budget exceeded.");
                        if (!steps.Peek().MoveNext()) { (steps.Pop() as IDisposable)?.Dispose(); continue; }
                        next = steps.Peek().Current;
                        if (next is IEnumerator nested) { steps.Push(nested); continue; }
                    }
                    catch (Exception error) { PlayFailures.Add(error.Message); failed = true; }
                    if (failed) break;
                    yield return next;
                }
                finished = steps.Count == 0 && PlayFailures.Count == 0;
            }
            finally
            {
                while (steps.Count > 0) (steps.Pop() as IDisposable)?.Dispose();
                try { snapshot.Restore(); } catch (Exception error) { PlayFailures.Add("Restoration: " + error.Message); finished = false; }
                activeSnapshot = null; running = false; finishedAt = EditorApplication.timeSinceStartup;
                if (!finished && PlayFailures.Count == 0) PlayFailures.Add("Interrupted before completion.");
                phase = finished && PlayFailures.Count == 0 ? "all pass" : "failed or interrupted";
                Debug.Log("[WALL PANEL CHECKS] " + phase + "; shots=" + completedShots + "; failures=" + PlayFailures.Count);
            }

            IEnumerator Sequence()
            {
                foreach (var shot in shots)
                {
                    phase = "room " + shot.face.room + (shot.face.normal.y < -.5f ? " ceiling " : " wall ") + (shot.magnetic ? "black anchors" : "panel rejects");
                    player.DebugSetPull(false); player.RecoverAt(shot.foot); player.SetInputEnabled(false);
                    player.DebugSetMove(Vector2.zero, true); body.constraints = RigidbodyConstraints2D.FreezeAll;
                    Physics2D.SyncTransforms(); yield return new WaitForFixedUpdate();
                    var direction = (shot.face.point - player.CatchPoint).normalized;
                    var first = FirstCircle(player.CatchPoint, player.CombatSettings.AnchorAssistRadius, direction, player.CombatSettings.MaximumRange, player);
                    Require(first.collider && Vector2.Distance(first.point, shot.face.point) < .5f && (Target(first.collider) != null) == shot.magnetic,
                        phase + ": the actual hand-origin spear-width ray is obstructed by " + (first.collider ? first.collider.name : "nothing") + ".");
                    Require(spear.Throw(direction, false) && !spear.LastThrowAssisted, phase + ": raw Throw(false) was not accepted.");
                    double deadline = EditorApplication.timeSinceStartup + 1.6;
                    while (spear.State == SpearState.Flying && EditorApplication.timeSinceStartup < deadline) yield return new WaitForFixedUpdate();
                    if (shot.magnetic)
                        Require(spear.State == SpearState.Anchored && player.Traversal.HasRope && Vector2.Distance(spear.AnchorPosition, shot.face.point) < .6f,
                            phase + ": real black terrain did not physically anchor.");
                    else
                        Require(spear.State is SpearState.Returning or SpearState.Held && !player.Traversal.HasRope,
                            phase + ": nonmagnetic panel incorrectly anchored or failed to resolve flight.");
                    Require(!player.Traversal.IsAutoApproaching && player.Health == player.MaxHealth && !MagneticGameManager.Instance.IsRespawning,
                        phase + ": unexpected automatic movement or hazard/recovery.");
                    completedShots++; PlayResults.Add("PASS: " + phase + " at " + shot.face.point + ".");
                    spear.ForceHeld();
                }
                var wall = shots.First(s => !s.magnetic && Mathf.Abs(s.face.normal.x) > .5f).face;
                phase = "actual no-stick panel still permits wall climb";
                Vector2 core = wall.point + wall.normal * .38f;
                int side = Mathf.RoundToInt(-wall.normal.x);
                player.DebugSetPull(false);
                player.RecoverAt(core - Vector2.up * .875f); player.SetInputEnabled(true);
                body.constraints = RigidbodyConstraints2D.FreezeRotation; body.linearVelocity = Vector2.zero;
                player.DebugSetMove(new Vector2(side, 0f), true); Physics2D.SyncTransforms();
                // RecoverAt deliberately delays wall reattachment. Match the established wall-climb
                // fixture: catch first, warm up upward movement, then measure sustained ascent.
                for (int tick = 0; tick < 11; tick++) yield return new WaitForFixedUpdate();
                Require(player.Traversal.IsWallClinging && !player.Traversal.IsWallClimbing && player.Traversal.WallSide == side,
                    "Toward-wall input did not catch the actual no-stick panel at " + wall.point + ". " + ClimbState(player));
                player.DebugSetMove(new Vector2(side, 1f), true);
                for (int tick = 0; tick < 3; tick++) yield return new WaitForFixedUpdate();
                float initialY = body.position.y;
                for (int tick = 0; tick < 18; tick++)
                {
                    yield return new WaitForFixedUpdate();
                    Require(player.Traversal.IsWallClinging && player.Traversal.IsWallClimbing &&
                            player.Traversal.WallSide == side && body.linearVelocity.y > .1f,
                        "Actual no-stick panel lost sustained upward wall climbing at tick " + tick + ". " + ClimbState(player));
                    Require(player.Health == player.MaxHealth && !MagneticGameManager.Instance.IsRespawning,
                        "Panel climb encountered a hazard. " + ClimbState(player));
                }
                Require(body.position.y > initialY + .35f,
                    "Actual no-stick panel ascent was too short: rise=" + (body.position.y - initialY).ToString("F3") + "m. " + ClimbState(player));
                PlayResults.Add("PASS: real no-stick panel wall climb rose " + (body.position.y - initialY).ToString("F2") + "m.");
            }
        }

        private static string ClimbState(MagneticSpearPlayer player) =>
            $"position={player.transform.position}, v={player.Velocity}, grounded={player.IsGrounded}, cling={player.Traversal.IsWallClinging}, climb={player.Traversal.IsWallClimbing}, slide={player.Traversal.IsWallSliding}, side={player.Traversal.WallSide}, rope={player.Traversal.HasRope}, health={player.Health}.";

        private static Geometry Read()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage) throw new InvalidOperationException("Active Foundry stage is missing.");
            var maps = stage.GetComponentsInChildren<Tilemap>(true);
            var data = new Geometry { stage = stage, route = stage.GetComponentsInChildren<FoundryCampaignRoute>(true).Single(r => r.isActiveAndEnabled),
                normal = maps.Single(m => m.name == "01_Steel_NoStick"), magnetic = maps.Single(m => m.name == "02_Cyan_Stickable"),
                panelTile = AssetDatabase.LoadAssetAtPath<TileBase>(RulePath) };
            var buffer = new TileBase[4096];
            void Scan(Tilemap map, HashSet<Vector3Int> cells, bool panels)
            {
                var b = map.cellBounds;
                for (int y = b.yMin; y < b.yMax; y += 64) for (int x = b.xMin; x < b.xMax; x += 64)
                {
                    int width = Mathf.Min(64, b.xMax - x), height = Mathf.Min(64, b.yMax - y);
                    int count = map.GetTilesBlockNonAlloc(new BoundsInt(x, y, 0, width, height, 1), buffer);
                    for (int i = 0; i < count; i++) if (buffer[i])
                    {
                        var cell = new Vector3Int(x + i % width, y + i / width, 0); cells.Add(cell); data.union.Add(cell);
                        if (panels && data.panelTile && buffer[i] == data.panelTile) data.panels.Add(cell);
                    }
                }
            }
            Scan(data.normal, data.normalCells, true); Scan(data.magnetic, data.magneticCells, false);
            data.overlap = data.normalCells.Count(c => data.magneticCells.Contains(c));
            void Faces(HashSet<Vector3Int> cells, List<Face> faces)
            {
                foreach (var cell in cells) foreach (var direction in Directions)
                {
                    if (data.union.Contains(cell + direction)) continue;
                    var point = (Vector2)data.normal.GetCellCenterWorld(cell) + (Vector2)(Vector3)direction * .25f;
                    int room = 1;
                    for (int r = 1; r < stage.routeRoomStartXs.Length; r++) if (point.x >= stage.routeRoomStartXs[r]) room = r + 1;
                    faces.Add(new Face { cell = cell, point = point, normal = (Vector2)(Vector3)direction, room = room });
                }
            }
            Faces(data.panels, data.panelFaces); Faces(data.magneticCells, data.magneticFaces);
            data.unionHash = Hash(string.Join(";", data.union.OrderBy(c => c.y).ThenBy(c => c.x).Select(c => c.x + "," + c.y)));
            var landingText = new StringBuilder();
            foreach (var room in data.route.sections.OrderBy(s => s.roomNumber))
            {
                landingText.Append(room.roomNumber).Append(':');
                foreach (var point in room.safeLandings)
                { landingText.Append(point.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(point.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(';'); data.landingCount++; }
            }
            data.landingHash = Hash(landingText.ToString()); return data;
        }
        private static RaycastHit2D FirstRay(Vector2 origin, Vector2 direction, float distance, MagneticSpearPlayer player) =>
            Physics2D.RaycastAll(origin, direction, distance).Where(h => Eligible(h.collider, player)).OrderBy(h => h.distance).FirstOrDefault();
        private static RaycastHit2D FirstCircle(Vector2 origin, float radius, Vector2 direction, float distance, MagneticSpearPlayer player) =>
            Physics2D.CircleCastAll(origin, radius, direction, distance).Where(h => Eligible(h.collider, player)).OrderBy(h => h.distance).FirstOrDefault();
        private static bool Eligible(Collider2D collider, MagneticSpearPlayer player) => collider && collider.enabled && collider.gameObject.activeInHierarchy &&
            (!player || !collider.transform.IsChildOf(player.transform)) && !collider.GetComponentInParent<MagneticSpearWeapon>() &&
            (!collider.isTrigger || Target(collider) != null);
        private static IPrototypeMagneticTarget Target(Collider2D collider) => PrototypeComponentLookup.FindInterfaceInParents<IPrototypeMagneticTarget>(collider);
        private static bool IsNormalCollider(Collider2D collider, Geometry data)
        {
            if (!collider) return false;
            var sourceBody = data.normal.GetComponent<Rigidbody2D>();
            return collider.gameObject == data.normal.gameObject || (sourceBody && collider.attachedRigidbody == sourceBody);
        }
        private static string Hash(string text)
        { using var sha = SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", ""); }

        private sealed class Values
        {
            private readonly object target; private readonly Dictionary<FieldInfo, object> values;
            public Values(object target)
            {
                this.target = target;
                values = target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Where(f => !f.IsInitOnly && !f.IsDefined(typeof(SerializeField), false) &&
                        (f.FieldType.IsValueType || f.FieldType == typeof(string)))
                    .ToDictionary(f => f, f => f.GetValue(target));
            }
            public void Restore() { foreach (var value in values) value.Key.SetValue(target, value.Value); }
        }
        private sealed class Snapshot
        {
            private readonly FoundryStageController stage; private readonly MagneticSpearPlayer player;
            private readonly MagneticGameManager manager; private readonly Rigidbody2D body; private readonly PrototypeCamera2D camera;
            private readonly Values[] values;
            private readonly Vector3 position, cameraPosition, spearPosition; private readonly Quaternion rotation, cameraRotation, spearRotation;
            private readonly Vector2 bodyPosition, velocity; private readonly float gravity, angularVelocity, bodyRotation, cameraSize, timeScale;
            private readonly RigidbodyConstraints2D constraints; private readonly Transform spearParent;
            private readonly Collider2D[] markers; private readonly bool[] markerEnabled; private readonly string[] hints;
            private readonly Transform[] visuals; private readonly Vector3[] visualPositions, visualScales; private readonly Quaternion[] visualRotations;
            private readonly string landingHash, unionHash; private bool restored;
            public Snapshot(FoundryStageController stage, MagneticSpearPlayer player)
            {
                this.stage = stage; this.player = player; manager = MagneticGameManager.Instance; body = player.GetComponent<Rigidbody2D>();
                camera = stage.stageCamera.GetComponent<PrototypeCamera2D>();
                var targets = new List<object> { stage, player, player.Spear, player.Traversal, manager }; if (camera) targets.Add(camera);
                values = targets.Select(t => new Values(t)).ToArray();
                position = player.transform.position; rotation = player.transform.rotation; bodyPosition = body.position; bodyRotation = body.rotation;
                velocity = body.linearVelocity; angularVelocity = body.angularVelocity; gravity = body.gravityScale; constraints = body.constraints; timeScale = Time.timeScale;
                cameraPosition = stage.stageCamera.transform.position; cameraRotation = stage.stageCamera.transform.rotation; cameraSize = stage.stageCamera.orthographicSize;
                spearParent = player.Spear.transform.parent; spearPosition = player.Spear.transform.position; spearRotation = player.Spear.transform.rotation;
                markers = stage.GetComponentsInChildren<FoundryStageMarker>(true).SelectMany(m => m.GetComponents<Collider2D>()).ToArray();
                markerEnabled = markers.Select(c => c.enabled).ToArray(); hints = Get<HashSet<string>>(stage, "shownRouteHints").ToArray();
                visuals = player.GetComponentsInChildren<Transform>(true).Where(t => t != player.transform).ToArray();
                visualPositions = visuals.Select(t => t.localPosition).ToArray(); visualScales = visuals.Select(t => t.localScale).ToArray(); visualRotations = visuals.Select(t => t.localRotation).ToArray();
                var data = Read(); landingHash = data.landingHash; unionHash = data.unionHash;
            }
            public void IsolateMarkers() { foreach (var marker in markers) if (marker) marker.enabled = false; }
            public void Restore()
            {
                if (restored) return; restored = true;
                foreach (string field in new[] { "respawnRoutine", "hitStopRoutine", "inputEnableRoutine" })
                { var routine = Get<Coroutine>(manager, field); if (routine != null) manager.StopCoroutine(routine); Set(manager, field, null); }
                if (camera) { var shake = Get<Coroutine>(camera, "shakeRoutine"); if (shake != null) camera.StopCoroutine(shake); Set(camera, "shakeRoutine", null); }
                Time.timeScale = 1f; player.DebugSetPull(false); player.RecoverAt(position);
                player.transform.SetPositionAndRotation(position, rotation); body.position = bodyPosition; body.rotation = bodyRotation;
                body.linearVelocity = velocity; body.angularVelocity = angularVelocity; body.gravityScale = gravity; body.constraints = constraints;
                foreach (var value in values) value.Restore();
                player.Spear.transform.SetParent(spearParent, true); player.Spear.transform.SetPositionAndRotation(spearPosition, spearRotation);
                for (int i = 0; i < visuals.Length; i++) if (visuals[i]) { visuals[i].SetLocalPositionAndRotation(visualPositions[i], visualRotations[i]); visuals[i].localScale = visualScales[i]; }
                var shown = Get<HashSet<string>>(stage, "shownRouteHints"); shown.Clear(); foreach (string hint in hints) shown.Add(hint);
                for (int i = 0; i < markers.Length; i++) if (markers[i]) markers[i].enabled = markerEnabled[i];
                stage.stageCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation); stage.stageCamera.orthographicSize = cameraSize;
                stage.GetComponentInChildren<FoundryBackdropLayers>()?.RefreshPositions(); Time.timeScale = timeScale; Physics2D.SyncTransforms();
                var data = Read(); Require(data.unionHash == unionHash && data.landingHash == landingHash, "Tests changed terrain occupancy or authored landings.");
                PlayResults.Add("RESTORED: player, spear, input state, marker colliders, camera and time; no gates or authored terrain changed.");
            }
        }
        private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(target);
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(target, value);
        private static void Require(bool passed, string message) { if (!passed) throw new InvalidOperationException(message); }
    }
}
