using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MagneticSpearPrototype
{
    public sealed class MagneticGameManager : MonoBehaviour
    {
        private const float HudReferenceWidth = 1280f;
        private const float HudReferenceHeight = 720f;

        private readonly List<MagneticEnemy> enemies = new();
        private readonly List<FoundryRobotEnemy> robots = new();
        // Session checkpoint progress survives retry/respawn; a new scene starts fresh.
        private readonly HashSet<FoundryRobotEnemy> savedDefeatedRobots = new();
        private MagneticSpearPlayer player;
        private MagneticSpearWeapon spear;
        private MagneticBoss boss;
        private GameObject recordCore;
        private PrototypeGameDatabase database;
        private PrototypeItemDefinition recordCoreItem;
        private string activeStageId = PrototypeGameDatabase.DefaultStageId;
        private Vector2 checkpointPosition;
        private string checkpointName = "BLOCKADE ENTRANCE";
        private string tutorialMessage = "A / D MOVE    SPACE JUMP    SHIFT DASH";
        private float tutorialTimer = 6f;
        private bool respawning;
        private bool titleScreenActive;
        private bool paused;
        private bool completed;
        private Coroutine hitStopRoutine;
        private Coroutine respawnRoutine;
        private Coroutine inputEnableRoutine;
        private bool inputEnablePending;
        private float robotGraceUntil;
        private GUIStyle smallStyle;
        private GUIStyle mediumStyle;
        private GUIStyle largeStyle;
        private GUIStyle titleStyle;
        private GUIStyle subtitleStyle;
        private GUIStyle startStyle;
        private GUIStyle captionStyle;
        private string outputResolutionLabel = "1920 x 1080";

        public static MagneticGameManager Instance { get; private set; }
        public MagneticSpearPlayer Player => player;
        public MagneticBoss Boss => boss;
        public bool Completed => completed;
        public bool TitleScreenActive => titleScreenActive;
        public bool IsPaused => paused;
        public bool IsRespawning => respawning;
        public bool RobotGraceActive => Time.time < robotGraceUntil;
        public string CurrentCheckpointName => checkpointName;
        public Vector2 CurrentCheckpointPosition => checkpointPosition;
        public PrototypeBackgroundTheme CurrentStageBackground => PrototypeStageBackgroundState.CurrentTheme;
        public bool CurrentStageCleared => PrototypeStageBackgroundState.CurrentStageCleared;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            Instance = null;
            Time.timeScale = 1f;
        }

        public void Initialize(
            MagneticSpearPlayer targetPlayer,
            MagneticSpearWeapon targetSpear,
            MagneticBoss targetBoss,
            GameObject coreObject,
            Vector2 initialCheckpoint)
        {
            Instance = this;
            player = targetPlayer;
            spear = targetSpear;
            boss = targetBoss;
            recordCore = coreObject;
            database = PrototypeGameplaySettings.LoadDatabase();
            activeStageId = PrototypeGameplaySettings.ResolveActiveStageId(database);
            recordCoreItem = PrototypeGameplaySettings.GetItem(PrototypeGameDatabase.ItemRecordCoreId);
            checkpointPosition = initialCheckpoint;
            ApplyInitialDialogue();
            RefreshOutputResolutionLabel();
            if (recordCore != null)
            {
                recordCore.SetActive(false);
            }

            var smokeMode = System.Array.Exists(System.Environment.GetCommandLineArgs(),
                argument => argument == "--prototype-smoke");
            titleScreenActive = Application.isPlaying && !smokeMode;
            Time.timeScale = titleScreenActive ? 0f : 1f;
            player?.SetInputEnabled(!titleScreenActive);
            if (titleScreenActive)
            {
                spear?.ForceHeld();
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        private void Update()
        {
            if (titleScreenActive)
            {
                player?.SetInputEnabled(false);
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) ||
                    Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.JoystickButton0) ||
                    Input.GetMouseButtonDown(0))
                {
                    BeginGame();
                }

                return;
            }

            tutorialTimer = Mathf.Max(0f, tutorialTimer - Time.unscaledDeltaTime);
            if (completed)
            {
                if (Input.GetKeyDown(KeyCode.Return))
                {
                    RestartWholeDemo();
                }

                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                TogglePause();
            }

            if (paused)
            {
                if (Input.GetKeyDown(KeyCode.Return))
                {
                    RetryCheckpoint();
                }

                if (Input.GetKeyDown(KeyCode.Backspace))
                {
                    Application.Quit();
                }

                return;
            }

            if (recordCore != null && recordCore.activeSelf && player != null &&
                RecordCoreEnabled &&
                Vector2.Distance(player.transform.position, recordCore.transform.position) <= RecordCoreDistance &&
                (recordCoreItem is { AutoGrant: true } || RecordCoreKeyPressed() ||
                 Input.GetKeyDown(KeyCode.JoystickButton1)))
            {
                CompleteDemo();
            }
        }

        private void OnGUI()
        {
            var viewport = PrototypeCamera2D.GetPresentationRect();
            if (PrototypeCamera2D.PresentationTexture != null)
            {
                DrawRect(new Rect(0f, 0f, Screen.width, Screen.height), Color.black);
                GUI.DrawTexture(viewport,
                    PrototypeCamera2D.PresentationTexture, ScaleMode.StretchToFill, false);
            }

            var previousMatrix = GUI.matrix;
            var hudScale = viewport.width / HudReferenceWidth;
            GUI.matrix = Matrix4x4.TRS(new Vector3(viewport.x, viewport.y, 0f), Quaternion.identity,
                new Vector3(hudScale, hudScale, 1f));
            try
            {
                EnsureStyles();
                if (titleScreenActive)
                {
                    DrawTitleScreen();
                }
                else
                {
                    DrawHud();
                    if (paused)
                    {
                        DrawCenteredPanel(DialogueText("HUD_PAUSED_TITLE", "PAUSED"),
                            DialogueText("HUD_PAUSED_CONTENT",
                                "ENTER  RETRY CHECKPOINT\nESC  RESUME\nBACKSPACE  QUIT"), 420f, 205f);
                    }
                    else if (completed)
                    {
                        DrawCenteredPanel(DialogueText("HUD_COMPLETE_TITLE", "RECORD CORE RECOVERED"),
                            DialogueText("HUD_COMPLETE_CONTENT", "PROTOTYPE COMPLETE\n\nENTER  RESTART"),
                            520f, 220f);
                    }
                }
            }
            finally
            {
                GUI.matrix = previousMatrix;
            }
        }

        public void BeginGame()
        {
            if (!titleScreenActive)
            {
                return;
            }

            titleScreenActive = false;
            Time.timeScale = 1f;
            ApplyInitialDialogue();
            SchedulePlayerInputEnable();
            PrototypeAudio2D.Play(PrototypeSound.Checkpoint,
                player != null ? player.transform.position : Vector3.zero);
        }

        private void SchedulePlayerInputEnable()
        {
            if (inputEnableRoutine != null) StopCoroutine(inputEnableRoutine);
            inputEnablePending = true;
            player?.SetInputEnabled(false);
            inputEnableRoutine = StartCoroutine(EnablePlayerInputAfterTransition());
        }

        private IEnumerator EnablePlayerInputAfterTransition()
        {
            // A title, resume or retry click must not also become a gameplay attack.
            yield return null;
            inputEnableRoutine = null;
            inputEnablePending = false;
            RefreshPlayerInputState();
        }

        private void RefreshPlayerInputState()
        {
            player?.SetInputEnabled(!titleScreenActive && !paused && !completed &&
                                    !respawning && !inputEnablePending);
        }

        public void RegisterEnemy(MagneticEnemy enemy)
        {
            if (enemy != null && !enemies.Contains(enemy))
            {
                enemies.Add(enemy);
            }
        }

        public void NotifyEnemyDefeated(MagneticEnemy enemy)
        {
        }

        public void RegisterRobot(FoundryRobotEnemy robot)
        {
            if (robot && !robots.Contains(robot)) robots.Add(robot);
        }

        public bool AreStageRobotsDefeated(int stageNumber)
        {
            if (stageNumber <= 0) return false;
            bool foundStageRobot = false;
            foreach (var robot in robots)
            {
                if (!robot || robot.StageNumber != stageNumber) continue;
                foundStageRobot = true;
                // Sleeping or disabled living robots still block progression.
                if (!robot.IsDefeated) return false;
            }
            // Missing/unregistered encounters must not unlock a combat gate.
            return foundStageRobot;
        }

        public void PreserveClearedRobotStage(int stageNumber)
        {
            if (!AreStageRobotsDefeated(stageNumber)) return;
            foreach (var robot in robots)
                if (robot && robot.StageNumber == stageNumber) savedDefeatedRobots.Add(robot);
        }

        private void SaveDefeatedRobots()
        {
            foreach (var robot in robots)
                if (robot && robot.IsDefeated) savedDefeatedRobots.Add(robot);
        }

        public void ActivateCheckpoint(string displayName, Vector2 position)
        {
            ActivateCheckpoint(string.Empty, displayName, position);
        }

        public void ActivateCheckpoint(string dialogueId, string displayName, Vector2 position)
        {
            checkpointName = displayName;
            checkpointPosition = position;
            SaveDefeatedRobots();
            // Crossing a checkpoint records the next respawn location without
            // teleporting or interrupting the player's current traversal.
            player?.RestoreHealthAtCheckpoint();
            RefreshPlayerInputState();
            if (!string.IsNullOrWhiteSpace(dialogueId) && TryGetDialogue(dialogueId, out _))
            {
                ShowDialogue(dialogueId, $"CHECKPOINT: {displayName}", 2.5f, displayName);
            }
            else
            {
                ShowDialogue("CHECKPOINT_ACTIVATED", $"CHECKPOINT: {displayName}", 2.5f, displayName);
            }

            PrototypeAudio2D.Play(PrototypeSound.Checkpoint, position);
        }

        public void QueueRespawn()
        {
            if (!respawning && !completed && !titleScreenActive)
            {
                respawnRoutine = StartCoroutine(RespawnRoutine());
            }
        }

        public void RetryCheckpoint()
        {
            if (completed || titleScreenActive) return;
            if (respawnRoutine != null)
            {
                StopCoroutine(respawnRoutine);
                respawnRoutine = null;
            }
            respawning = false;

            CancelHitStop();

            paused = false;
            Time.timeScale = 1f;
            ResetEncounterState();
            player?.RecoverAt(checkpointPosition);
            SchedulePlayerInputEnable();
            ShowDialogue("CHECKPOINT_RESTART", $"RESTART: {checkpointName}", 2f, checkpointName);
        }

        public void NotifyBossDefeated()
        {
            spear?.BeginReturn();
            if (recordCore != null && RecordCoreEnabled)
            {
                recordCore.SetActive(true);
            }

            ShowDialogue("BOSS_DEFEATED", "BOSS DOWN - approach the green RECORD CORE and press {0}", 12f,
                RecordCoreKeyLabel());
            PrototypeAudio2D.Play(PrototypeSound.Victory, boss != null ? boss.transform.position : Vector3.zero);
        }

        public void ShowTutorial(string message, float duration = 6f)
        {
            tutorialMessage = message;
            tutorialTimer = duration;
        }

        public void ShowDialogue(string dialogueId, string fallbackText, float fallbackDuration, params object[] args)
        {
            if (TryGetDialogue(dialogueId, out var definition))
            {
                if (!definition.Enabled)
                {
                    tutorialMessage = string.Empty;
                    tutorialTimer = 0f;
                    return;
                }

                ShowTutorial(FormatDialogue(definition.Text, args), definition.Duration);
                return;
            }

            ShowTutorial(FormatDialogue(fallbackText, args), fallbackDuration);
        }

        public void RequestHitStop(float duration)
        {
            if (duration <= 0f || paused || completed || titleScreenActive || respawning)
            {
                return;
            }

            if (hitStopRoutine != null)
            {
                StopCoroutine(hitStopRoutine);
            }

            hitStopRoutine = StartCoroutine(HitStopRoutine(duration));
        }

        private IEnumerator RespawnRoutine()
        {
            respawning = true;
            player?.SetInputEnabled(false);
            spear?.ForceHeld();
            // Death art and recovery share 550ms of unpaused real time. Hit-stop
            // does not cut the final pose short, and a pause cannot use up the
            // remaining animation before the player resumes.
            float deathElapsed = 0f;
            while (deathElapsed < 0.55f)
            {
                yield return null;
                if (!paused) deathElapsed += Time.unscaledDeltaTime;
            }
            while (paused) yield return null;
            ResetEncounterState();
            player?.RecoverAt(checkpointPosition);
            respawning = false;
            respawnRoutine = null;
            SchedulePlayerInputEnable();
        }

        private IEnumerator HitStopRoutine(float duration)
        {
            Time.timeScale = 0.05f;
            yield return new WaitForSecondsRealtime(duration);
            if (!paused && !completed && !titleScreenActive)
            {
                Time.timeScale = 1f;
            }

            hitStopRoutine = null;
        }

        private void TogglePause()
        {
            SetPaused(!paused);
        }

        public void SetPaused(bool value)
        {
            if (completed || titleScreenActive || paused == value) return;
            paused = value;
            CancelHitStop();
            Time.timeScale = paused ? 0f : 1f;
            if (paused) RefreshPlayerInputState();
            else SchedulePlayerInputEnable();
        }

        private void CancelHitStop()
        {
            if (hitStopRoutine != null)
            {
                StopCoroutine(hitStopRoutine);
                hitStopRoutine = null;
            }
        }

        public void CompleteAuthoredStage()
        {
            completed = true;
            if (respawnRoutine != null) StopCoroutine(respawnRoutine);
            respawnRoutine = null;
            respawning = false;
            CancelHitStop();
            paused = false;
            Time.timeScale = 1f;
            spear?.ForceHeld();
            RefreshPlayerInputState();
        }

        private void CompleteDemo()
        {
            CompleteAuthoredStage();
            PrototypeStageBackgroundState.MarkCurrentStageCleared();
            PrototypeAudio2D.Play(PrototypeSound.Victory, recordCore.transform.position);
        }

        private void RestartWholeDemo()
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        private void ResetEncounterState()
        {
            robotGraceUntil = Time.time + 2f;
            foreach (var robot in robots)
                if (robot && !savedDefeatedRobots.Contains(robot)) robot.ResetRobot();
            foreach (var enemy in enemies)
            {
                enemy?.ResetEnemy();
            }

            boss?.ResetBoss();
            if (recordCore != null)
            {
                recordCore.SetActive(false);
            }
        }

        private void DrawHud()
        {
            DrawRect(new Rect(18f, 16f, 168f, 54f), new Color(0.025f, 0.04f, 0.06f, 0.34f));
            GUI.Label(new Rect(28f, 20f, 24f, 18f), DialogueText("HUD_HP", "HP"), smallStyle);
            var maxHealth = player != null ? player.MaxHealth : 3;
            for (var index = 0; index < maxHealth; index++)
            {
                var filled = player != null && index < player.Health;
                DrawRect(new Rect(52f + index * 20f, 25f, 14f, 8f),
                    filled ? new Color(0.24f, 0.77f, 1f) : new Color(0.16f, 0.2f, 0.24f));
            }

            var state = spear != null
                ? spear.State.ToString().ToUpperInvariant()
                : DialogueText("HUD_SPEAR_LOST", "LOST");
            GUI.Label(new Rect(28f, 43f, 148f, 18f),
                $"{DialogueText("HUD_SPEAR", "SPEAR")}  {state}", smallStyle);

            if (boss != null && boss.FightActive)
            {
                var width = Mathf.Min(520f, HudReferenceWidth - 80f);
                var x = (HudReferenceWidth - width) * 0.5f;
                GUI.Label(new Rect(x, 12f, width, 22f),
                    $"{DialogueText("HUD_BOSS_NAME", "IRON-VEIN GATEKEEPER")}  /  PHASE {boss.Phase}",
                    mediumStyle);
                DrawRect(new Rect(x, 38f, width, 16f), new Color(0.04f, 0.05f, 0.06f, 0.72f));
                DrawRect(new Rect(x + 3f, 41f, (width - 6f) * boss.HealthNormalized, 10f),
                    new Color(1f, 0.35f, 0.24f));
            }

            if (tutorialTimer > 0f && !paused && !completed)
            {
                var width = Mathf.Min(560f, HudReferenceWidth - 40f);
                var x = (HudReferenceWidth - width) * 0.5f;
                DrawRect(new Rect(x, HudReferenceHeight - 42f, width, 26f), new Color(0.025f, 0.04f, 0.06f, 0.64f));
                GUI.Label(new Rect(x + 10f, HudReferenceHeight - 40f, width - 20f, 22f), tutorialMessage, mediumStyle);
            }

            if (recordCore != null && recordCore.activeSelf && player != null &&
                RecordCoreEnabled &&
                Vector2.Distance(player.transform.position, recordCore.transform.position) <= RecordCoreDistance)
            {
                GUI.Label(new Rect((HudReferenceWidth - 360f) * 0.5f, HudReferenceHeight * 0.58f, 360f, 34f),
                    DialogueText("RECORD_CORE_PROMPT", "{0}  RECOVER RECORD CORE",
                        RecordCoreKeyLabel()), largeStyle);
            }

            DrawOffscreenSpearIndicator();
        }

        private void DrawTitleScreen()
        {
            DrawRect(new Rect(0f, 0f, HudReferenceWidth, HudReferenceHeight),
                new Color(0.004f, 0.009f, 0.014f, 0.88f));

            var panel = new Rect(190f, 82f, 900f, 556f);
            DrawRect(panel, new Color(0.018f, 0.03f, 0.042f, 0.94f));
            DrawOutline(panel, 2f, new Color(0.24f, 0.77f, 1f, 0.46f));
            DrawRect(new Rect(panel.x, panel.y, 9f, panel.height), new Color(0.24f, 0.77f, 1f, 0.88f));
            DrawRect(new Rect(panel.x + panel.width - 9f, panel.y, 9f, panel.height),
                new Color(1f, 0.35f, 0.24f, 0.82f));

            GUI.Label(new Rect(panel.x + 34f, panel.y + 24f, panel.width - 68f, 24f),
                DialogueText("TITLE_PROJECT", "PROJECT IRON VEIN  //  MAGNETIC PROTOCOL 001"), captionStyle);
            DrawRect(new Rect(panel.x + 54f, panel.y + 76f, panel.width - 108f, 2f),
                new Color(0.24f, 0.77f, 1f, 0.52f));

            GUI.Label(new Rect(panel.x + 40f, panel.y + 100f, panel.width - 80f, 80f),
                DialogueText("TITLE_MAIN", "MAGNETIC SPEAR"), titleStyle);
            GUI.Label(new Rect(panel.x + 40f, panel.y + 174f, panel.width - 80f, 42f),
                DialogueText("TITLE_KOREAN", "자기창"), subtitleStyle);
            GUI.Label(new Rect(panel.x + 40f, panel.y + 232f, panel.width - 80f, 28f),
                DialogueText("TITLE_TAGLINE", "THROW  /  ANCHOR  /  PULL  /  RECALL"), mediumStyle);

            var prompt = new Rect(panel.x + 168f, panel.y + 304f, panel.width - 336f, 68f);
            DrawRect(prompt, new Color(0.03f, 0.065f, 0.086f, 0.96f));
            DrawOutline(prompt, 2f, new Color(0.24f, 0.77f, 1f, 0.72f));
            var pulse = 0.68f + Mathf.PingPong(Time.unscaledTime * 0.65f, 0.32f);
            var previousColor = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, pulse);
            GUI.Label(prompt, DialogueText("TITLE_START", "ENTER / SPACE / LEFT CLICK   START"), startStyle);
            GUI.color = previousColor;

            GUI.Label(new Rect(panel.x + 48f, panel.y + 404f, panel.width - 96f, 56f),
                DialogueText("TITLE_CONTROLS",
                    "A / D  MOVE     SPACE  JUMP     SHIFT  DASH\nMOUSE  AIM & ATTACK     Q  PULL     R  RECALL"),
                mediumStyle);
            GUI.Label(new Rect(panel.x + 48f, panel.y + 500f, panel.width - 96f, 24f),
                DialogueText("TITLE_VERSION", "UNITY 2D PROTOTYPE  /  {0}  /  VERSION 0.1",
                    outputResolutionLabel), captionStyle);
        }

        private bool RecordCoreEnabled => recordCoreItem == null || recordCoreItem.Enabled;
        private float RecordCoreDistance => recordCoreItem != null
            ? recordCoreItem.InteractionDistance
            : 2.2f;

        private bool RecordCoreKeyPressed()
        {
            var key = recordCoreItem != null ? recordCoreItem.InteractionKey : KeyCode.E;
            return key != KeyCode.None && Input.GetKeyDown(key);
        }

        private string RecordCoreKeyLabel()
        {
            var key = recordCoreItem != null ? recordCoreItem.InteractionKey : KeyCode.E;
            return key == KeyCode.None ? string.Empty : key.ToString().ToUpperInvariant();
        }

        private void ApplyInitialDialogue()
        {
            ShowDialogue("INITIAL_CONTROLS", "A / D MOVE    SPACE JUMP    SHIFT DASH", 6f);
        }

        private bool TryGetDialogue(string dialogueId, out PrototypeDialogueDefinition definition)
        {
            database ??= PrototypeGameplaySettings.LoadDatabase();
            if (database != null)
            {
                return database.TryGetDialogue(dialogueId, activeStageId, out definition);
            }

            definition = null;
            return false;
        }

        private string DialogueText(string dialogueId, string fallbackText, params object[] args)
        {
            if (TryGetDialogue(dialogueId, out var definition))
            {
                return definition.Enabled ? FormatDialogue(definition.Text, args) : string.Empty;
            }

            return FormatDialogue(fallbackText, args);
        }

        private static string FormatDialogue(string text, params object[] args)
        {
            var source = text ?? string.Empty;
            if (args == null || args.Length == 0)
            {
                return source;
            }

            try
            {
                return string.Format(CultureInfo.InvariantCulture, source, args);
            }
            catch (System.FormatException)
            {
                return source;
            }
        }

        private void RefreshOutputResolutionLabel()
        {
            var database = Resources.Load<PrototypeGameDatabase>(PrototypeGameDatabase.ResourceName);
            if (database == null)
            {
                outputResolutionLabel = $"{Mathf.Max(1, Screen.width)} x {Mathf.Max(1, Screen.height)}";
                return;
            }

            var activeScenePath = (SceneManager.GetActiveScene().path ?? string.Empty).Replace('\\', '/');
            PrototypeStageDefinition configuredStage = null;
            foreach (var stage in database.Stages)
            {
                if (stage != null && stage.Enabled &&
                    string.Equals((stage.ScenePath ?? string.Empty).Replace('\\', '/'), activeScenePath,
                        System.StringComparison.OrdinalIgnoreCase))
                {
                    configuredStage = stage;
                    break;
                }
            }

            if (configuredStage == null)
            {
                database.TryGetStage(PrototypeGameDatabase.DefaultStageId, out configuredStage);
            }

            outputResolutionLabel = configuredStage != null
                ? $"{configuredStage.OutputWidth} x {configuredStage.OutputHeight}"
                : $"{Mathf.Max(1, Screen.width)} x {Mathf.Max(1, Screen.height)}";
        }

        private void DrawOffscreenSpearIndicator()
        {
            if (spear == null || spear.State == SpearState.Held || Camera.main == null)
            {
                return;
            }

            var viewport = Camera.main.WorldToViewportPoint(spear.Position);
            if (viewport.z > 0f && viewport.x >= 0f && viewport.x <= 1f && viewport.y >= 0f && viewport.y <= 1f)
            {
                return;
            }

            var direction = spear.Position - (Vector2)player.transform.position;
            var arrow = Mathf.Abs(direction.x) > Mathf.Abs(direction.y)
                ? direction.x > 0f ? ">" : "<"
                : direction.y > 0f ? "^" : "v";
            GUI.Label(new Rect(HudReferenceWidth - 180f, 24f, 160f, 26f),
                $"SPEAR {arrow} {direction.magnitude:0.0}u", mediumStyle);
        }

        private string SectionName()
        {
            if (player == null)
            {
                return string.Empty;
            }

            var x = player.transform.position.x;
            return x switch
            {
                < 14f => "01 BLOCKADE ENTRANCE",
                < 35f => "02 SUBWAY MAINTENANCE",
                < 71.5f => "03 REDEVELOPMENT GAP",
                < 98f => "04 POWER FACILITY",
                _ => "05 MAGNETIC ANOMALY CORE"
            };
        }

        private void DrawCenteredPanel(string title, string content, float width, float height)
        {
            var rect = new Rect((HudReferenceWidth - width) * 0.5f, (HudReferenceHeight - height) * 0.5f, width, height);
            DrawRect(rect, new Color(0.02f, 0.035f, 0.05f, 0.96f));
            GUI.Label(new Rect(rect.x + 20f, rect.y + 24f, rect.width - 40f, 42f), title, largeStyle);
            GUI.Label(new Rect(rect.x + 24f, rect.y + 88f, rect.width - 48f, rect.height - 100f), content, mediumStyle);
        }

        private void EnsureStyles()
        {
            if (smallStyle != null)
            {
                return;
            }

            smallStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                normal = { textColor = new Color(0.78f, 0.84f, 0.88f) }
            };
            mediumStyle = new GUIStyle(smallStyle)
            {
                fontSize = 16,
                alignment = TextAnchor.MiddleCenter
            };
            largeStyle = new GUIStyle(mediumStyle)
            {
                fontSize = 24,
                fontStyle = FontStyle.Bold
            };
            titleStyle = new GUIStyle(largeStyle)
            {
                fontSize = 52,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.88f, 0.94f, 0.98f) }
            };
            subtitleStyle = new GUIStyle(largeStyle)
            {
                fontSize = 25,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.24f, 0.77f, 1f) }
            };
            startStyle = new GUIStyle(largeStyle)
            {
                fontSize = 18,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = Color.white }
            };
            captionStyle = new GUIStyle(smallStyle)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.48f, 0.61f, 0.7f) }
            };
        }

        private static void DrawOutline(Rect rect, float thickness, Color color)
        {
            DrawRect(new Rect(rect.x, rect.y, rect.width, thickness), color);
            DrawRect(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
            DrawRect(new Rect(rect.x, rect.y, thickness, rect.height), color);
            DrawRect(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
        }

        private static void DrawRect(Rect rect, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            Time.timeScale = 1f;
        }
    }

    public sealed class PrototypeCheckpoint : MonoBehaviour
    {
        private string dialogueId;
        private string displayName;
        private Vector2 respawnPosition;
        private bool activated;
        private MeshRenderer indicator;

        public void Initialize(string name, Vector2 respawn, MeshRenderer visual)
        {
            Initialize(string.Empty, name, respawn, visual);
        }

        public void Initialize(string targetDialogueId, string name, Vector2 respawn, MeshRenderer visual)
        {
            dialogueId = targetDialogueId?.Trim() ?? string.Empty;
            displayName = name;
            respawnPosition = respawn;
            indicator = visual;
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (activated || other.GetComponentInParent<MagneticSpearPlayer>() == null)
            {
                return;
            }

            activated = true;
            PrototypeShapeFactory.SetColor(indicator, new Color(0.29f, 0.87f, 0.5f));
            MagneticGameManager.Instance?.ActivateCheckpoint(dialogueId, displayName, respawnPosition);
        }
    }

    public sealed class PrototypeTutorialTrigger : MonoBehaviour
    {
        private string dialogueId;
        private string message;
        private bool triggered;

        public void Initialize(string text)
        {
            Initialize(string.Empty, text);
        }

        public void Initialize(string targetDialogueId, string text)
        {
            dialogueId = targetDialogueId?.Trim() ?? string.Empty;
            message = text;
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (triggered || other.GetComponentInParent<MagneticSpearPlayer>() == null)
            {
                return;
            }

            triggered = true;
            MagneticGameManager.Instance?.ShowDialogue(dialogueId, message, 6f);
        }
    }

    public sealed class PrototypeDoorSwitch : MonoBehaviour, IPrototypeMagneticTarget
    {
        private GameObject door;
        private Collider2D doorCollider;
        private MeshRenderer doorRenderer;
        private bool opened;

        public Transform AnchorTransform => transform;

        public void Initialize(GameObject targetDoor)
        {
            door = targetDoor;
            doorCollider = door != null ? door.GetComponent<Collider2D>() : null;
            doorRenderer = door != null ? door.GetComponent<MeshRenderer>() : null;
        }

        public bool CanAnchor(Vector2 travelDirection, Vector2 hitPoint) => true;
        public Vector2 GetAnchorPosition(Vector2 originalHitPoint) => transform.position;

        public void OnSpearAnchored(MagneticSpearWeapon spear)
        {
            if (opened)
            {
                return;
            }

            opened = true;
            if (doorCollider != null)
            {
                doorCollider.enabled = false;
            }

            PrototypeShapeFactory.SetColor(doorRenderer, new Color(0.12f, 0.18f, 0.2f, 0.28f));
            MagneticGameManager.Instance?.ShowDialogue("DOOR_UNLOCKED",
                "LOCK RELEASED - press R to recall the spear", 4f);
        }

        public void OnSpearReleased(MagneticSpearWeapon spear)
        {
        }
    }

    public sealed class MovingMagneticPlatform : MonoBehaviour, IPrototypeMagneticTarget
    {
        private Vector2 pointA;
        private Vector2 pointB;
        private float speed;
        private float phase;

        public Transform AnchorTransform => transform;

        public void Initialize(Vector2 first, Vector2 second, float travelSpeed)
        {
            pointA = first;
            pointB = second;
            speed = travelSpeed;
        }

        private void FixedUpdate()
        {
            var distance = Mathf.Max(0.01f, Vector2.Distance(pointA, pointB));
            phase += Time.fixedDeltaTime * speed / distance;
            var t = Mathf.PingPong(phase, 1f);
            transform.position = Vector2.Lerp(pointA, pointB, Mathf.SmoothStep(0f, 1f, t));
        }

        public bool CanAnchor(Vector2 travelDirection, Vector2 hitPoint) => true;
        public Vector2 GetAnchorPosition(Vector2 originalHitPoint) => GetComponent<Collider2D>().ClosestPoint(originalHitPoint);
        public void OnSpearAnchored(MagneticSpearWeapon spear) { }
        public void OnSpearReleased(MagneticSpearWeapon spear) { }
    }

    public static class PrototypeAudio2D
    {
        private static readonly Dictionary<string, AudioClip> SynthClips = new();
        private static PrototypeGameDatabase database;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ResetCache()
        {
            // Imported audio clips bypass this cache; it owns only synthesized clips.
            foreach (var clip in SynthClips.Values)
            {
                if (!clip) continue;
                if (Application.isPlaying) Object.Destroy(clip);
                else Object.DestroyImmediate(clip);
            }
            SynthClips.Clear();
            database = null;
        }

        public static void Play(PrototypeSound sound, Vector3 position)
        {
            var definition = GetDefinition(sound);
            if (!definition.Enabled)
            {
                return;
            }

            var clip = definition.SourceType == PrototypeSoundSourceType.AssetClip && definition.Clip != null
                ? definition.Clip
                : GetSynthClip(definition);
            if (clip == null)
            {
                return;
            }

            var host = new GameObject($"Runtime Tone - {sound}");
            host.transform.position = position;
            var source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = definition.SpatialBlend;
            source.volume = definition.Volume;
            source.pitch = definition.Pitch;
            source.clip = clip;
            source.Play();
            var playbackSpeed = Mathf.Max(0.01f, Mathf.Abs(source.pitch));
            Object.Destroy(host, source.clip.length / playbackSpeed + 0.05f);
        }

        private static PrototypeSoundDefinition GetDefinition(PrototypeSound sound)
        {
            database ??= PrototypeGameplaySettings.LoadDatabase();
            return database != null && database.TryGetSound(sound, out var definition)
                ? definition
                : PrototypeSoundDefinition.CreateDefault(sound);
        }

        private static AudioClip GetSynthClip(PrototypeSoundDefinition definition)
        {
            var cacheKey = string.Join("|",
                definition.Sound,
                definition.ToneSampleRate.ToString(CultureInfo.InvariantCulture),
                definition.ToneDurationSeconds.ToString("R", CultureInfo.InvariantCulture),
                definition.ToneFrequencyHz.ToString("R", CultureInfo.InvariantCulture),
                definition.ToneSweep.ToString("R", CultureInfo.InvariantCulture),
                definition.ToneAmplitude.ToString("R", CultureInfo.InvariantCulture),
                definition.ToneEnvelopePower.ToString("R", CultureInfo.InvariantCulture));
            if (SynthClips.TryGetValue(cacheKey, out var clip))
            {
                return clip;
            }

            var sampleRate = Mathf.Clamp(definition.ToneSampleRate, 8000, 192000);
            var duration = Mathf.Clamp(definition.ToneDurationSeconds, 0.001f, 30f);
            var sampleCount = Mathf.CeilToInt(sampleRate * duration);
            var samples = new float[sampleCount];
            for (var index = 0; index < sampleCount; index++)
            {
                var time = index / (float)sampleRate;
                var normalized = index / (float)sampleCount;
                var sweep = 1f + normalized * definition.ToneSweep;
                var envelope = Mathf.Pow(1f - normalized, definition.ToneEnvelopePower);
                samples[index] = Mathf.Sin(time * definition.ToneFrequencyHz * sweep * Mathf.PI * 2f) *
                                 envelope * definition.ToneAmplitude;
            }

            clip = AudioClip.Create($"Runtime {definition.Sound} Tone", sampleCount, 1, sampleRate, false);
            clip.SetData(samples, 0);
            SynthClips.Add(cacheKey, clip);
            return clip;
        }
    }
}
