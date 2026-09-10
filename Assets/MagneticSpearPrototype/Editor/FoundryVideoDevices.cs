using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    public static partial class FoundryMapBuilder
    {
        private const string VideoDevicesName = "이동 설비 · 건축 경로";
        private const string VideoDevicesPending = VideoDevicesName + " · 적용 중";
        private const string VideoDeviceReport = "output/IronFoundry/video-device-smoke.txt";
        private static bool videoDeviceSmokeRunning;

        [CliCommand("foundry_add_video_devices", "Restore optional moving cranes, upper-lane presses and room 08 pulse hazards without changing authored terrain or the surface route.")]
        public static object AddVideoDevices()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 멈춘 뒤 이동 설비를 추가하세요.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) throw new InvalidOperationException("현재 IronFoundry 씬에서 실행하세요.");
            var stage = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<FoundryStageController>()).Single();
            var route = stage.GetComponentsInChildren<FoundryCampaignRoute>()
                .Single(r => r.sections != null && r.sections.Length == 16);
            if (route.transform.Find(VideoDevicesPending)) throw new InvalidOperationException("이동 설비 적용이 중단됐습니다. 현재 씬과 BeforeVideoDevices 백업을 확인하세요.");
            if (route.transform.Find(VideoDevicesName)) return new { applied = false, message = "이동 설비가 이미 있습니다." };
            var hazardMaterial = route.GetComponentsInChildren<SpriteRenderer>()
                .Select(r => r.sharedMaterial).FirstOrDefault(m => m && m.shader && m.shader.name == "MagneticSpear/Foundry Hazard Grid");
            if (!hazardMaterial) throw new InvalidOperationException("현재 영상 패스의 붉은 격자 재질이 필요합니다.");
            BindFlowAssets(stage);
            var plans = new List<VideoDevicePlan>();
            foreach (int room in new[] { 7, 13, 16, 4, 10, 12 })
            {
                bool crane = room == 7 || room == 13 || room == 16;
                var section = route.sections.Single(s => s.roomNumber == room);
                var size = crane ? new Vector2(3f, 0.5f) : new Vector2(2f, 3f);
                VideoDevicePlan plan = null;
                // Preserve the existing long horizontal placement first. The
                // authored architectural rooms may instead offer a shorter,
                // gently sloping upper lane: fit the travel span, not the device.
                for (int attempt = 0; attempt < 2 && plan == null; attempt++)
                {
                    bool compactLane = attempt == 1;
                    for (int segment = 1; segment < section.centerline.Length; segment++)
                    {
                        var a = section.centerline[segment - 1]; var b = section.centerline[segment];
                        var delta = b - a;
                        float length = delta.magnitude;
                        if (compactLane)
                        {
                            if (length < 18f || Mathf.Abs(delta.x) < 0.01f ||
                                Mathf.Abs(delta.y / delta.x) > 0.15f) continue;
                        }
                        else if (Mathf.Abs(delta.y) > 0.1f || length < 36f) continue;
                        var direction = delta.normalized;
                        float margin = compactLane ? Mathf.Min(10f, length * 0.25f) : 10f;
                        var from = a + direction * margin + Vector2.up * (crane ? 4f : 3f);
                        var to = b - direction * margin + Vector2.up * (crane ? 4f : 3f);
                        if (!VideoDeviceSweepClear(from, to, size)) continue;
                        // The same conservative terrain and saved-landing
                        // checks also apply to every shorter fallback lane.
                        if (section.safeLandings.Any(p => VideoDevicePointNearSweep(p + Vector2.up * 0.875f, from, to, size + new Vector2(1.5f, 3f)))) continue;
                        plan = new VideoDevicePlan { room = room, crane = crane, from = from, to = to, size = size }; break;
                    }
                }
                if (plan == null) throw new InvalidOperationException(room + "구역에 안전한 설비 공간이 없습니다. 36m 이상 수평 경로와 18m 이상·기울기 0.15 이하의 짧은 경로 모두 지형/착지대 검사를 통과하지 못했습니다.");
                plans.Add(plan);
            }

            string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/MagneticSpearPrototype/Scenes/Backups/IronFoundry_BeforeVideoDevices.unity");
            if (!EditorSceneManager.SaveScene(scene, backup, true)) throw new IOException("이동 설비 추가 전 백업에 실패했습니다.");
            var root = Child(route.transform, VideoDevicesPending);
            Undo.RegisterCreatedObjectUndo(root, "이동 설비 추가");
            var oldSigns = signs; var oldMotion = challengeMotion;
            var devices = new List<object>(); int pulsed = 0;
            try
            {
                signs = Child(root.transform, "천장 고정 레일 · 지지 케이블").transform;
                challengeMotion = Child(root.transform, "이동 크레인 · 압착기").transform;
                var bodyMaterial = steel.GetComponent<UnityEngine.Tilemaps.TilemapRenderer>().sharedMaterial;
                var cyanMaterial = hooks.GetComponent<UnityEngine.Tilemaps.TilemapRenderer>().sharedMaterial;
                foreach (var plan in plans)
                {
                    string title = plan.room.ToString("00") + (plan.crane ? " · 이동 크레인" : " · 압착기");
                    var motion = CreateChallengeMover(title, plan.from, plan.to, plan.size, plan.crane, plan.crane ? 5.2f : 4.4f, plan.room * 0.37f);
                    var visual = motion.transform.Find(plan.crane ? "Moving Link" : "Danger Block").GetComponent<SpriteRenderer>();
                    visual.name = plan.crane ? "이동 크레인 본체 · 충돌 크기" : "압착기 격자 · 충돌 크기";
                    visual.sharedMaterial = plan.crane ? bodyMaterial : hazardMaterial;
                    visual.color = plan.crane ? new Color(0.4f, 0.5f, 0.48f, 1f) : Color.white;
                    if (plan.crane)
                    {
                        var inset = motion.transform.Find("Link Core").GetComponent<SpriteRenderer>();
                        inset.name = "창 부착 가능 · 청록 띠";
                        inset.transform.localScale = new Vector3((plan.size.x - 0.4f) * 2f, 0.1f * 2f, 1f);
                        inset.sharedMaterial = cyanMaterial; inset.color = new Color(0.24f, 0.68f, 0.62f, 1f);
                    }
                    var rail = signs.GetChild(signs.childCount - 1).GetComponent<SpriteRenderer>();
                    rail.name = title + " · 고정 레일";
                    float railOffset = plan.size.y * 0.5f + 0.65f;
                    rail.transform.position += Vector3.up * railOffset;
                    rail.sharedMaterial = bodyMaterial; rail.color = new Color(0.32f, 0.4f, 0.38f, 1f);
                    RectSprite(motion.transform, "레일 연결봉", plan.from + Vector2.up * (railOffset * 0.5f),
                        new Vector2(0.065f, railOffset), new Color(0.24f, 0.32f, 0.3f, 1f), 9).sharedMaterial = bodyMaterial;
                    foreach (float t in new[] { 0f, 0.5f, 1f })
                    {
                        Vector2 bottom = Vector2.Lerp(plan.from, plan.to, t) + Vector2.up * railOffset;
                        float top = bottom.y;
                        for (float y = bottom.y + 0.25f; y < bottom.y + 18f; y += 0.25f)
                            if (SolidAt(new Vector2(bottom.x, y))) { top = y; break; }
                        if (top <= bottom.y) continue;
                        RectSprite(signs, "천장 지지 케이블", new Vector2(bottom.x, (bottom.y + top) * 0.5f),
                            new Vector2(0.05f, top - bottom.y), new Color(0.28f, 0.35f, 0.33f, 1f), -5).sharedMaterial = bodyMaterial;
                    }
                    devices.Add(new { room = plan.room, role = plan.crane ? "이동 크레인" : "압착기", from = new {x=plan.from.x,y=plan.from.y}, to = new {x=plan.to.x,y=plan.to.y}, size = new {x=plan.size.x,y=plan.size.y} });
                }
                foreach (var hazard in route.GetComponentsInChildren<PrototypeHazard>()
                    .Where(h => h.name.StartsWith("08 · ", StringComparison.Ordinal)).ToArray())
                {
                    var box = hazard.GetComponent<BoxCollider2D>();
                    if (!box) continue;
                    var body = hazard.GetComponent<Rigidbody2D>();
                    if (!body) body = Undo.AddComponent<Rigidbody2D>(hazard.gameObject);
                    else Undo.RecordObject(body, "08구역 점멸 전력 설정");
                    body.bodyType = RigidbodyType2D.Kinematic; body.gravityScale = 0; body.freezeRotation = true;
                    var pulse = hazard.GetComponent<FoundryStageMotion2D>();
                    if (!pulse) pulse = Undo.AddComponent<FoundryStageMotion2D>(hazard.gameObject);
                    else Undo.RecordObject(pulse, "08구역 점멸 주기 설정");
                    pulse.motionStart = pulse.motionEnd = hazard.transform.position;
                    pulse.pulseHazard = true; pulse.warningSeconds = 1.1f; pulse.activeSeconds = 1.3f; pulse.restSeconds = 2.2f;
                    EditorUtility.SetDirty(pulse); pulsed++;
                }
                Physics2D.SyncTransforms();
                root.name = VideoDevicesName; EditorSceneManager.MarkSceneDirty(scene);
                try { if (!EditorSceneManager.SaveScene(scene)) throw new IOException("이동 설비 씬 저장에 실패했습니다. 백업: " + backup); }
                catch { root.name = VideoDevicesPending; throw; }
            }
            finally { signs = oldSigns; challengeMotion = oldMotion; }
            return new { applied = true, devices, pulseZones = pulsed, saved = true, backup };
        }

        private sealed class VideoDevicePlan
        {
            public int room;
            public bool crane;
            public Vector2 from, to, size;
        }

        private static bool VideoDeviceSweepClear(Vector2 from, Vector2 to, Vector2 size)
        {
            int samples = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(from, to) / 0.5f));
            for (int i = 0; i <= samples; i++)
            {
                var center = Vector2.Lerp(from, to, (float)i / samples);
                for (float x = -size.x * 0.5f - 0.1f; x <= size.x * 0.5f + 0.1f; x += 0.25f)
                    for (float y = -size.y * 0.5f - 0.1f; y <= size.y * 0.5f + 0.1f; y += 0.25f)
                        if (SolidAt(center + new Vector2(x, y))) return false;
            }
            return true;
        }

        private static bool VideoDevicePointNearSweep(Vector2 point, Vector2 from, Vector2 to, Vector2 size)
        {
            return point.x >= Mathf.Min(from.x, to.x) - size.x * 0.5f && point.x <= Mathf.Max(from.x, to.x) + size.x * 0.5f &&
                   point.y >= Mathf.Min(from.y, to.y) - size.y * 0.5f && point.y <= Mathf.Max(from.y, to.y) + size.y * 0.5f;
        }

        [CliCommand("foundry_video_device_smoke", "Observe real moving-device positions for one second in Play; verify roles, motion limits, and collider/visual sizes without changing gameplay state.")]
        public static object RunVideoDeviceSmoke()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused || Time.timeScale <= 0f)
                throw new InvalidOperationException("일시정지하지 않은 Play에서 이동 설비 검수를 실행하세요.");
            if (videoDeviceSmokeRunning) return new { started = false, running = true };
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || stage.gameObject.scene.path != ScenePath) throw new InvalidOperationException("Foundry 플레이가 필요합니다.");
            var route = stage.GetComponentsInChildren<FoundryCampaignRoute>().Single(r => r.sections != null && r.sections.Length == 16);
            var root = route.transform.Find(VideoDevicesName);
            if (!root) throw new InvalidOperationException("추가한 이동 설비가 없습니다.");
            var movers = root.GetComponentsInChildren<FoundryStageMotion2D>().Where(m => Vector2.Distance(m.motionStart, m.motionEnd) > 0.1f).ToArray();
            if (movers.Length != 6) throw new InvalidOperationException("검수할 이동 크레인 3개와 압착기 3개가 필요합니다.");
            videoDeviceSmokeRunning = true; stage.StartCoroutine(VideoDeviceSmoke(movers));
            return new { started = true, report = VideoDeviceReport, devices = movers.Length };
        }

        private static IEnumerator VideoDeviceSmoke(FoundryStageMotion2D[] movers)
        {
            var results = new List<string> { "RUNNING: observe six devices for one second; no player or time-scale changes" };
            Directory.CreateDirectory("output/IronFoundry");
            var start = movers.Select(m => m.GetComponent<Rigidbody2D>().position).ToArray();
            var distances = new float[movers.Length]; bool passed = true;
            File.WriteAllLines(VideoDeviceReport, results);
            try
            {
                float deadline = Time.realtimeSinceStartup + 1f;
                while (Time.realtimeSinceStartup < deadline)
                {
                    for (int i = 0; i < movers.Length; i++)
                    {
                        var motion = movers[i]; var position = motion.GetComponent<Rigidbody2D>().position;
                        distances[i] = Mathf.Max(distances[i], Vector2.Distance(start[i], position));
                        var span = motion.motionEnd - motion.motionStart;
                        float t = Vector2.Dot(position - motion.motionStart, span) / Mathf.Max(0.001f, span.sqrMagnitude);
                        if (t < -0.01f || t > 1.01f || Vector2.Distance(position, motion.motionStart + span * Mathf.Clamp01(t)) > 0.06f)
                        { results.Add("FAIL: outside motion range " + motion.name); passed = false; }
                    }
                    yield return null;
                }
                for (int i = 0; i < movers.Length; i++)
                {
                    var motion = movers[i]; var box = motion.GetComponent<BoxCollider2D>();
                    bool crane = motion.GetComponent<MagneticSurface2D>();
                    bool hazard = motion.GetComponent<PrototypeHazard>();
                    bool expectedCrane = motion.name.Contains("이동 크레인");
                    var visual = motion.GetComponentsInChildren<SpriteRenderer>().Single(r => r.name.EndsWith(" · 충돌 크기", StringComparison.Ordinal));
                    var actualSize = Vector2.Scale(box.size, (Vector2)box.transform.lossyScale);
                    bool sizeMatches = Vector2.Distance(actualSize, (Vector2)visual.bounds.size) < 0.02f;
                    bool valid = distances[i] > 0.05f && crane == expectedCrane && hazard != expectedCrane && box.isTrigger && sizeMatches &&
                                 motion.GetComponent<Rigidbody2D>().bodyType == RigidbodyType2D.Kinematic;
                    if (!valid) passed = false;
                    results.Add((valid ? "PASS: " : "FAIL: ") + motion.name + " moved=" + distances[i].ToString("F3") +
                        "m role=" + (crane ? "magnetic" : "hazard") + " visual/collider=" + sizeMatches);
                }
                results.Add(passed ? "ALL PASS: six real movers, bounded motion, role and visual/collider agreement" : "FAIL: inspect device results");
            }
            finally
            {
                videoDeviceSmokeRunning = false;
                if (!results.Any(r => r.StartsWith("ALL PASS", StringComparison.Ordinal) || r.StartsWith("FAIL", StringComparison.Ordinal)))
                    results.Add("FAIL: smoke observation interrupted");
                File.WriteAllLines(VideoDeviceReport, results);
            }
        }
    }
}
