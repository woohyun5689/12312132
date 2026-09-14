using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MagneticSpearPrototype
{
    // Create the existing player/manager before the legacy AfterSceneLoad bootstrap.
    // The authored Tilemaps are the actual geometry; nothing is rebuilt in Play mode.
    [DefaultExecutionOrder(-500)]
    public sealed partial class FoundryStageController : MonoBehaviour
    {
        public Transform playerStart;
        public Camera stageCamera;
        public GameObject editorPlayerPreview;
        public PhysicsMaterial2D surfaceMaterial;
        // Match the character size preferred in the 1x Game-view preview:
        // previous size 12.5 * (642px viewport / 1080px output).
        // This framing is part of the game, independent of editor zoom.
        public const float DefaultGameplayCameraSize = 7.4305556f;
        [Header("플레이 화면")]
        [Min(1f), Tooltip("게임 카메라에 보이는 높이의 절반입니다. 기본 7.43은 기존 1x 미리보기에서 선호한 캐릭터 크기에 맞춘 구도입니다.")]
        public float cameraOrthographicSize = DefaultGameplayCameraSize;
        [Header("시작 연출")]
        [Tooltip("새 게임 시작 시 외부 헬리콥터에서 뛰어내립니다.")]
        public bool helicopterArrivalEnabled = true;
        [Tooltip("새 게임에서 내부 임무 설명과 조작 안내를 먼저 표시합니다. 클릭으로 진행, ESC 5초 유지로 건너뜁니다.")]
        public bool briefingIntroEnabled = true;
        [Header("Authored Map Bounds")]
        public Vector2 cameraMinimum = new Vector2(7, 6);
        public Vector2 cameraMaximum = new Vector2(252, 104);
        public Vector2 horizontalLimits = new Vector2(-10, 272);
        public float fallRespawnY = -13;
        public int layoutVersion = 2;
        [Header("Flow Campaign")]
        public float routeRoomPitch = 144f;
        public float[] routeRoomStartXs = new float[0];
        public string[] routeRoomNames = new string[0];
        public string[] routeRoomHints = new string[0];
        public float[] routeRoomBaseHeights = new float[0];
        public int[] routeRoomTargetSeconds = new int[0];
        private MagneticSpearPlayer player;
        private bool cleared;
        private bool paused;
        private bool showControls;
        private float elapsed;
        private double clockSampleTime;
        private bool clockWasRunning;
        private string activeRouteHint;
        private float routeHintRemaining;
        private readonly HashSet<string> shownRouteHints = new HashSet<string>();
        private GUIStyle panelStyle;
        private GUIStyle titleStyle;
        private GUIStyle mutedStyle;
        private GUIStyle centeredStyle;
        private Font hudFont;
        private FoundrySurfaceReadability surfaceReadability;
        private FoundryPlacedFrameLayout placedFrames;
        private FoundryRuleTileTerrain ruleTileTerrain;
        private static string replayScene;

        public bool IsPaused => paused;
        public bool IsCleared => cleared;
        public float ElapsedSeconds => elapsed;
        public string ElapsedText => FormatElapsed();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetReplayRequest() => replayScene = null;
        private bool UsesWallPanelTiles => ruleTileTerrain && ruleTileTerrain.isActiveAndEnabled &&
            ruleTileTerrain.IsReady && ruleTileTerrain.WallPanel;
        private bool UsesStructuralBorders => placedFrames && placedFrames.isActiveAndEnabled;
        private bool UsesYellowBlackSurfaces => UsesWallPanelTiles || (surfaceReadability && surfaceReadability.isActiveAndEnabled &&
            surfaceReadability.Enabled && surfaceReadability.YellowBlackSurfaceMode);

        public void ApplyAuthoredCameraSettings()
        {
            cameraOrthographicSize = Mathf.Max(1f, cameraOrthographicSize);
            if (!stageCamera) return;
            stageCamera.orthographic = true;
            stageCamera.orthographicSize = cameraOrthographicSize;
        }

        private void Awake()
        {
            surfaceReadability = GetComponentInChildren<FoundrySurfaceReadability>(true);
            placedFrames = GetComponentInChildren<FoundryPlacedFrameLayout>(true);
            ruleTileTerrain = GetComponentInChildren<FoundryRuleTileTerrain>(true);
            if (editorPlayerPreview) editorPlayerPreview.SetActive(false);
            Time.timeScale = 1f;
            Physics2D.gravity = new Vector2(0f, -9.81f);
            var actors = new GameObject("Runtime - Player and Spear");
            actors.transform.SetParent(transform);
            var playerObject = new GameObject("Player - Magnetic Spear");
            playerObject.transform.SetParent(actors.transform);
            playerObject.transform.position = playerStart.position;
            var body = playerObject.AddComponent<Rigidbody2D>();
            body.gravityScale = 4f;
            body.freezeRotation = true;
            body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
            body.interpolation = RigidbodyInterpolation2D.Interpolate;
            var capsule = playerObject.AddComponent<CapsuleCollider2D>();
            capsule.size = new Vector2(0.72f, 1.75f);
            capsule.offset = new Vector2(0f, 0.875f);
            capsule.sharedMaterial = surfaceMaterial;
            player = playerObject.AddComponent<MagneticSpearPlayer>();
            var spearObject = new GameObject("Magnetic Spear");
            spearObject.transform.SetParent(actors.transform);
            var spear = spearObject.AddComponent<MagneticSpearWeapon>();
            player.Initialize(spear);
            spear.Initialize(player);

            var managerObject = new GameObject("Foundry Game Manager");
            managerObject.transform.SetParent(actors.transform);
            var manager = managerObject.AddComponent<MagneticGameManager>();
            manager.Initialize(player, spear, null, null, playerStart.position);
            var robotCampaign = Resources.Load<FoundryRobotCampaign>(FoundryRobotCampaign.ResourcePath);
            if (robotCampaign) robotCampaign.Spawn(transform, player, manager);
            // Reuse damage/respawn coroutines, with a traversal-specific HUD below.
            manager.enabled = false;

            stageCamera.tag = "MainCamera";
            ApplyAuthoredCameraSettings();
            if (!stageCamera.GetComponent<AudioListener>()) stageCamera.gameObject.AddComponent<AudioListener>();
            var cameraController = stageCamera.GetComponent<PrototypeCamera2D>() ??
                                   stageCamera.gameObject.AddComponent<PrototypeCamera2D>();
            cameraController.ConfigureTraversalFraming();
            cameraController.Initialize(player, spear);
            var definition = new PrototypeStageDefinition();
            definition.Configure("IRON_FOUNDRY", "Iron Foundry / Ascent", gameObject.scene.path,
                true, 0.5f, "STEEL", "TERRAIN", "FOUNDRY", 640, 360, 1920, 1080,
                cameraOrthographicSize, cameraMinimum.x, cameraMaximum.x, cameraMinimum.y, cameraMaximum.y,
                "Swing, wall kick and tether jump traversal stage.");
            cameraController.ApplyStageDefinition(definition);
            if (helicopterArrivalEnabled)
            {
                var arrival = gameObject.AddComponent<FoundryHelicopterArrival>();
                arrival.Initialize(this, player, manager, cameraController);
            }
            if (briefingIntroEnabled)
                gameObject.AddComponent<FoundryBriefingIntro>().Initialize(manager);
            gameObject.AddComponent<FoundryNewGameLoading>().Initialize(manager);
            ShowRouteHint(CurrentRouteHint());
            InitializeContextualGuidance();
        }

        private void Start()
        {
            if (replayScene == gameObject.scene.path)
            {
                replayScene = null;
                MagneticGameManager.Instance?.BeginGame();
            }
            // Initialize optional presentation only after Awake has created the
            // manager, robot encounters and camera. A HUD failure must never
            // interrupt gameplay initialization.
            FoundryPlayerHealthHologram.Attach(player, this, stageCamera);
        }

        private void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            float playingDelta = clockWasRunning ? (float)System.Math.Max(0, now - clockSampleTime) : 0f;
            clockSampleTime = now;
            clockWasRunning = false;
            if (MagneticGameManager.Instance && MagneticGameManager.Instance.TitleScreenActive) return;
            if (MagneticGameManager.Instance && MagneticGameManager.Instance.OpeningOverlayActive) return;
            if (MagneticGameManager.Instance && MagneticGameManager.Instance.SettingsInputBlocked) return;
            if (!paused && !cleared && (Input.GetKeyDown(KeyCode.H) || Input.GetKeyDown(KeyCode.F1))) SetControlsVisible(!showControls);
            UpdatePlayerFeedback();
            UpdateContextualGuidance();
            if (cleared)
            {
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.JoystickButton0)) RestartStage();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                SetPaused(!paused);
            }
            if (MagneticGameManager.Instance && MagneticGameManager.Instance.OpeningArrivalActive)
            {
                if (paused) UpdateSessionSelection();
                if (Input.GetKeyDown(KeyCode.Backspace)) RestartFromCheckpoint();
                return;
            }
            if (!paused)
            {
                // Start sampling only after gameplay begins, so scene loading is never charged to a new run.
                elapsed += playingDelta;
                clockWasRunning = true;
            }
            else UpdateSessionSelection();
            if (Input.GetKeyDown(KeyCode.Backspace))
            {
                RestartFromCheckpoint();
            }
            if (!paused && player && (player.transform.position.y < fallRespawnY ||
                player.transform.position.x < horizontalLimits.x || player.transform.position.x > horizontalLimits.y))
                MagneticGameManager.Instance?.QueueRespawn();
        }

        public void SetPaused(bool value)
        {
            if (cleared) return;
            var manager = MagneticGameManager.Instance;
            if (!manager) return;
            manager.SetPaused(value);
            paused = manager.IsPaused;
            if (paused) { sessionSelection = 0; sessionMouse = Input.mousePosition; }
        }

        public void ResumePlay() => SetPaused(false);

        public void RestartFromCheckpoint()
        {
            if (cleared) return;
            var manager = MagneticGameManager.Instance;
            if (!manager) return;
            manager.RetryCheckpoint();
            paused = manager.IsPaused;
        }

        public void RestartStage()
        {
            replayScene = gameObject.scene.path;
            Time.timeScale = 1f;
            SceneManager.LoadScene(gameObject.scene.path);
        }

        public void CompleteStage()
        {
            if (cleared) return;
            cleared = true;
            paused = false;
            MagneticGameManager.Instance?.CompleteAuthoredStage();
            player.SetInputEnabled(false);
            player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
            player.Spear.ForceHeld();
        }

        public void ShowRouteHint(string hint)
        {
            if (string.IsNullOrWhiteSpace(hint)) return;
            hint = hint.Trim();
            if (activeRouteHint != hint) routeHintRemaining = 0f;
            activeRouteHint = hint;
            if (shownRouteHints.Add(hint)) routeHintRemaining = 4.5f;
        }

        private string CurrentRouteHint()
        {
            int room = CurrentRouteRoom();
            if (routeRoomHints != null && room < routeRoomHints.Length &&
                !string.IsNullOrWhiteSpace(routeRoomHints[room]))
                return routeRoomHints[room];
            return activeRouteHint;
        }

        private void OnGUI()
        {
            if (MagneticGameManager.Instance && MagneticGameManager.Instance.TitleScreenActive) return;
            if (MagneticGameManager.Instance && MagneticGameManager.Instance.OpeningOverlayActive) return;
            // PrototypeCamera2D renders into a pixel buffer normally presented by
            // MagneticGameManager.OnGUI. This scene owns that presentation instead.
            var presentation = PrototypeCamera2D.GetPresentationRect();
            if (PrototypeCamera2D.PresentationTexture)
                GUI.DrawTexture(presentation, PrototypeCamera2D.PresentationTexture,
                    ScaleMode.StretchToFill, false);
            if (MagneticGameManager.Instance && MagneticGameManager.Instance.OpeningArrivalActive && !paused) return;
            EnsureHudStyles();
            var previousMatrix = GUI.matrix;
            var previousColor = GUI.color;
            // Keep all HUD elements inside the same 16:9 image, including when the
            // Game window is resized or displayed with letterboxing.
            GUI.matrix = Matrix4x4.TRS(new Vector3(presentation.x, presentation.y, 0f),
                Quaternion.identity, new Vector3(presentation.width / 1280f, presentation.height / 720f, 1f));
            try
            {
                // Keep the marked corner HUD panels hidden during gameplay.
                if (!paused && !cleared && GUI.Button(new Rect(1082, 677, 176, 23),
                    showControls ? "H / F1  도움말 닫기" : "H / F1  도움 · 길 안내", mutedStyle))
                    SetControlsVisible(!showControls);
                DrawPlayerFeedback();

                if (showControls && !paused && !cleared)
                {
                    var controls = BuildControlsHelpLayout(22f,
                        MagneticActionAssistProfile.Current.Enabled && MagneticActionAssistProfile.Current.AutoApproach);
                    DrawPanel(controls.Panel, new Color(0.015f, 0.03f, 0.045f, 0.93f));
                    GUI.Label(controls.Title, "자기창 조작 안내", titleStyle);
                    GUI.Label(controls.Body, controls.Text, panelStyle);
                    if (UsesYellowBlackSurfaces)
                        DrawPanel(new Rect(controls.SurfaceSwatch.x - 1f, controls.SurfaceSwatch.y - 1f, 12f, 12f),
                            new Color(.56f, .59f, .58f));
                    DrawPanel(controls.SurfaceSwatch, UsesStructuralBorders ? new Color(.56f, .59f, .62f) : UsesYellowBlackSurfaces
                        ? new Color(.035f, .035f, .035f) : new Color(0.24f, 0.9f, 0.83f));
                    GUI.Label(controls.Surface, controls.SurfaceText, panelStyle);
                    GUI.Label(controls.Hazard, controls.HazardText, mutedStyle);
                    GUI.Label(controls.Footer, controls.FooterText, mutedStyle);
                }

                if (paused || cleared)
                {
                    DrawSessionMenu();
                }
            }
            finally
            {
                GUI.matrix = previousMatrix;
                GUI.color = previousColor;
            }
        }

        private struct ControlsHelpLayout
        {
            public Rect Panel, Title, Body, SurfaceSwatch, Surface, Hazard, Footer;
            public string Text, SurfaceText, HazardText, FooterText;
        }

        private ControlsHelpLayout BuildControlsHelpLayout(float routeHintBottom, bool autoApproach)
        {
            string controlsText = WrappedGuidanceText(
                "A / D   이동 · 벽 쪽 키로 붙잡기\n" +
                "벽 쪽 A / D + W / ↑   벽 오르기\n" +
                "벽 쪽 A / D + S / ↓   벽 내려가기\n" +
                "잡은 뒤 W / S 유지 가능\n" +
                "방향키를 모두 놓으면 손 놓기\n" +
                "Space   점프 · 공중 점프 · 연결 해제 점프\n" +
                "벽에서 Space   벽을 박차고 반대쪽으로 점프\n" +
                (autoApproach ? "우클릭   창 투척 → 자동 접근 · 연속 투척\n"
                    : "우클릭   창 던지기 · 회수 후 다시 던지기\n") +
                "Q   추가 당기기     R   창 회수 · 자동 접근 취소\n" +
                "Shift   대시     좌클릭   공격 · 공중 점프 회복\n" +
                "Esc   일시정지     Backspace   체크포인트 재시작", panelStyle, 434f);
            bool structuralBorders = UsesStructuralBorders;
            string surfaceText = WrappedGuidanceText((structuralBorders ? "회색 벽·천장: 창 부착 가능" : UsesWallPanelTiles ? "검은 벽·천장 타일: 창 부착 가능" : UsesYellowBlackSurfaces
                ? "검은 표면: 창 부착 가능" : "벽·천장에 창을 부착해 이동") +
                "\n일반 바닥 윗면에도 창을 꽂을 수 있습니다.", panelStyle, 414f);
            string hazardText = WrappedGuidanceText(structuralBorders
                ? "노란 벽·천장: 창 부착·벽타기 불가\n바닥 프레임: 회색     붉은 장치: 위험" : UsesWallPanelTiles
                ? "노란 벽·천장 패널: 창 부착 불가 · 벽타기는 가능\n붉은 장치: 위험" : UsesYellowBlackSurfaces
                ? "노란 벽·천장: 창 부착 불가 · 벽타기는 가능\n붉은 장치: 위험"
                : "비부착 벽·천장: 튕김     붉은 장치: 위험", mutedStyle, 434f);
            string footerText = WrappedGuidanceText(
                "노란 화살표: 현재 구간의 다음 이동\n전체 동선은 구역 설명에서 확인하세요.", mutedStyle, 434f);
            float textHeight = panelStyle.CalcHeight(new GUIContent(controlsText), 434f) + 4f;
            float surfaceHeight = Mathf.Max(25f, panelStyle.CalcHeight(new GUIContent(surfaceText), 414f)) + 4f;
            float hazardHeight = Mathf.Max(22f, mutedStyle.CalcHeight(new GUIContent(hazardText), 434f)) + 4f;
            float footerHeight = Mathf.Max(34f, mutedStyle.CalcHeight(new GUIContent(footerText), 434f)) + 4f;
            float surfaceOffset = 49f + textHeight + 10f;
            float hazardOffset = surfaceOffset + surfaceHeight + 4f;
            float footerOffset = hazardOffset + hazardHeight + 4f;
            float controlsHeight = footerOffset + footerHeight + 12f;
            float controlsTop = Mathf.Max(188f, routeHintBottom + 12f);
            float controlsLeft = 22f;
            // Keep measured Korean lines and their bottom padding clear of
            // the lower HUD, even when the room description is long.
            if (controlsTop + controlsHeight > 632f)
            {
                controlsLeft = 502f;
                controlsTop = 88f;
            }
            return new ControlsHelpLayout
            {
                Panel = new Rect(controlsLeft, controlsTop, 474, controlsHeight),
                Title = new Rect(controlsLeft + 16f, controlsTop + 12f, 432, 28),
                Body = new Rect(controlsLeft + 16f, controlsTop + 49f, 434, textHeight),
                SurfaceSwatch = new Rect(controlsLeft + 16f, controlsTop + surfaceOffset + 8f, 10, 10),
                Surface = new Rect(controlsLeft + 36f, controlsTop + surfaceOffset, 414, surfaceHeight),
                Hazard = new Rect(controlsLeft + 16f, controlsTop + hazardOffset, 434, hazardHeight),
                Footer = new Rect(controlsLeft + 16f, controlsTop + footerOffset, 434, footerHeight),
                Text = controlsText, SurfaceText = surfaceText, HazardText = hazardText, FooterText = footerText
            };
        }

        private void EnsureHudStyles()
        {
            if (panelStyle != null) return;
            hudFont = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Noto Sans CJK KR", "Arial" }, 18);
            panelStyle = new GUIStyle(GUI.skin.label)
            {
                font = hudFont,
                fontSize = 15,
                wordWrap = true,
                normal = { textColor = new Color(0.83f, 0.9f, 0.89f) },
                alignment = TextAnchor.UpperLeft
            };
            titleStyle = new GUIStyle(panelStyle) { fontSize = 18, fontStyle = FontStyle.Bold, wordWrap = false };
            mutedStyle = new GUIStyle(panelStyle)
            {
                fontSize = 13,
                wordWrap = false,
                normal = { textColor = new Color(0.61f, 0.73f, 0.73f) }
            };
            centeredStyle = new GUIStyle(panelStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 20 };
        }

        private static void DrawPanel(Rect rect, Color color)
        {
            var previous = GUI.color;
            GUI.color = previous * color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private string FormatElapsed()
        {
            return Mathf.FloorToInt(elapsed / 60f).ToString("00") + ":" +
                   Mathf.FloorToInt(elapsed % 60f).ToString("00");
        }

        private int CurrentRouteRoom()
        {
            if (!player || routeRoomNames == null || routeRoomNames.Length == 0) return 0;
            if (layoutVersion >= 5 && routeRoomStartXs != null && routeRoomStartXs.Length > 0)
            {
                for (int index = Mathf.Min(routeRoomNames.Length, routeRoomStartXs.Length) - 1; index >= 0; index--)
                    if (player.transform.position.x >= routeRoomStartXs[index]) return index;
                return 0;
            }
            return Mathf.Clamp(Mathf.FloorToInt(player.transform.position.x / Mathf.Max(1f, routeRoomPitch)),
                0, routeRoomNames.Length - 1);
        }

        private string CurrentSection()
        {
            if (layoutVersion >= 4 && routeRoomNames != null && routeRoomNames.Length > 0)
            {
                int room = CurrentRouteRoom();
                return (room + 1).ToString("00") + "  " + LocalizeRoomName(routeRoomNames[room]);
            }
            if (!player) return "01  출발 부두";
            float x = player.transform.position.x;
            if (x < 40) return "01  출발 부두";
            if (x < 108) return "02  연결 격납고";
            if (x < 140) return "03  수직 갱도";
            if (x < 194) return "04  가속 통로";
            if (x < 232) return "05  냉각실";
            if (layoutVersion < 3 || x < 260) return "06  배기탑";
            if (x < 432) return "07  크레인 해역";
            if (x < 524) return "08  주조 본관";
            if (x < 696) return "09  유리 지붕";
            if (x < 786) return "10  지하 배수로";
            if (x < 880) return "11  균형추 갱도";
            return "12  옥상 질주";
        }

        private static string LocalizeRoomName(string name)
        {
            return name switch
            {
                "DOCK / LAUNCH BAY" => "부두 · 출발장",
                "DOCK / BROKEN CRANES" => "부두 · 무너진 크레인",
                "DOCK / TWIN SHAFTS" => "부두 · 쌍둥이 갱도",
                "DOCK / PRESS HALL" => "부두 · 압착 설비",
                "FURNACE / RETURN CIRCUIT" => "용광로 · 순환 통로",
                "FURNACE / NEEDLE DROP" => "용광로 · 수직 낙하로",
                "FURNACE / MOVING TRANSFER" => "용광로 · 이동 연결부",
                "FURNACE / PULSE GALLERY" => "용광로 · 펄스 회랑",
                "TOWER / BROKEN STAIRS" => "철탑 · 끊어진 계단",
                "TOWER / CROSSING SENTRIES" => "철탑 · 교차 경비실",
                "TOWER / WALL WEAVE" => "철탑 · 굽이진 벽길",
                "TOWER / CROSS PRESS" => "철탑 · 교차 압착기",
                "SKY / LONG LINKS" => "옥상 · 긴 연결로",
                "SKY / CEILING ROUTE" => "옥상 · 천장 통로",
                "SKY / RUSH MAZE" => "옥상 · 질주 미로",
                "SKY / FINAL COMBINATION" => "옥상 · 마지막 연결",
                _ => name
            };
        }

        private void OnDestroy()
        {
            sessionDialog?.Dispose();
            RestoreContextualGuidanceArrows();
            Time.timeScale = 1f;
            if (hudFont) Destroy(hudFont);
        }
    }
}
