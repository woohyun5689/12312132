using UnityEngine;

namespace MagneticSpearPrototype
{
    // Presentation only: reads the shipping player/weapon/manager state. No
    // level generation, movement tuning, health changes or checkpoint writes.
    public sealed partial class FoundryStageController
    {
        private int feedbackPreviousHealth = -1;
        private bool feedbackInitialized;
        private float hurtFeedbackRemaining;
        private GUIStyle feedbackTitleStyle;
        private GUIStyle feedbackSmallStyle;
        private GUIStyle feedbackHintStyle;
        private GUIStyle feedbackCenteredStyle;
        private IpolsDialogView sessionDialog;
        private int sessionSelection;
        private Vector2 sessionMouse;

        public int SessionSelectedIndex => sessionSelection;
        public bool DialogAssetsReady => sessionDialog != null && sessionDialog.AssetsReady;

        public string FeedbackSpearStatus
        {
            get
            {
                if (!player || !player.Spear) return "창 준비 중";
                if (MagneticGameManager.Instance && MagneticGameManager.Instance.IsRespawning) return "복귀 중";
                if (player.HasBufferedThrow) return "회수 후 재투척 대기";
                if (player.Traversal && player.Traversal.IsAutoApproaching) return "자동 접근 · 거리 보정";
                if (player.Traversal && player.Traversal.IsActionReady) return "연결 해제 · 다음 액션";
                if (player.IsPulling) return "당기는 중";
                return player.Spear.State switch
                {
                    SpearState.Held => "창 준비",
                    SpearState.Flying => "창 비행 중",
                    SpearState.Anchored => "창 부착 · 연결 유지",
                    SpearState.Returning => "창 회수 중",
                    _ => "창 상태 확인"
                };
            }
        }

        public string FeedbackHealthText => player ? "체력  " + player.Health + " / " + player.MaxHealth : "체력  —";
        // Save confirmation is shown on the terminal screen, without a HUD banner.
        public bool CheckpointNoticeVisible => false;
        public string FeedbackCheckpointText
        {
            get
            {
                var manager = MagneticGameManager.Instance;
                string name = manager ? manager.CurrentCheckpointName : null;
                return string.IsNullOrWhiteSpace(name) || name == "BLOCKADE ENTRANCE"
                    ? "출발 지점" : name.Replace("회복 지붕", "저장 지점");
            }
        }

        private void UpdatePlayerFeedback()
        {
            if (!player) return;
            if (!feedbackInitialized)
            {
                feedbackInitialized = true;
                feedbackPreviousHealth = player.Health;
            }
            if (player.Health < feedbackPreviousHealth) hurtFeedbackRemaining = .24f;
            feedbackPreviousHealth = player.Health;
            if (!paused && !cleared)
            {
                hurtFeedbackRemaining = Mathf.Max(0f, hurtFeedbackRemaining - Time.unscaledDeltaTime);
            }
        }

        private void DrawPlayerFeedback()
        {
            if (!player || paused || cleared) return;
            EnsureFeedbackStyles();
            bool hurt = hurtFeedbackRemaining > 0f;
            if (hurt)
            {
                float alpha = .45f * Mathf.Clamp01(hurtFeedbackRemaining / .24f);
                var color = new Color(.92f, .24f, .20f, alpha);
                // Brief thin edge pulse, not a screen-wide tint or a new shader.
                DrawPanel(new Rect(0, 0, 1280, 4), color);
                DrawPanel(new Rect(0, 716, 1280, 4), color);
                DrawPanel(new Rect(0, 4, 4, 712), color);
                DrawPanel(new Rect(1276, 4, 4, 712), color);
            }
        }

        private string SpearActionHint()
        {
            if (!player || !player.Spear) return string.Empty;
            if (player.HasBufferedThrow) return "마우스로 다음 방향 조준  ·  R 예약 취소";
            if (player.Traversal && player.Traversal.IsAutoApproaching)
                return "Space: 점프  ·  Shift: 대시  ·  R: 접근 취소";
            if (player.Traversal && player.Traversal.IsActionReady)
                return "우클릭: 다음 투척  ·  Space: 점프  ·  Shift: 대시";
            return player.Spear.State switch
            {
                SpearState.Anchored => "Q 누르기: 당기기  ·  Space: 연결 해제 점프  ·  R: 회수",
                SpearState.Returning => "우클릭: 회수 후 다시 던지기 예약",
                SpearState.Flying => "R: 창 회수",
                _ => MagneticActionAssistProfile.Current.Enabled && MagneticActionAssistProfile.Current.AutoApproach
                    ? "우클릭: 창 투척 → 자동 접근  ·  마우스: 방향 선택"
                    : "우클릭: 창 던지기  ·  마우스: 조준"
            };
        }

        private void DrawActionSlot(Rect rect, string label, bool remaining, Color ready, Color dim)
        {
            // This is a remaining aerial action, not a claim that cooldown,
            // wall/tether conditions and every other input gate are satisfied.
            DrawPanel(new Rect(rect.x, rect.y + 4, 7, 7), remaining ? ready : dim);
            GUI.Label(new Rect(rect.x + 15, rect.y - 2, rect.width - 15, rect.height + 4),
                label + (remaining ? "  남음" : "  소모됨"), feedbackSmallStyle);
        }

        private void DrawSessionMenu()
        {
            if (MagneticGameManager.Instance && MagneticGameManager.Instance.SettingsInputBlocked) return;
            sessionDialog ??= new IpolsDialogView();
            sessionDialog.Begin(cleared ? IpolsDialogView.Window.Results : IpolsDialogView.Window.Pause);
            try
            {
                if (cleared)
                {
                    sessionDialog.Record(ElapsedText);
                    sessionDialog.Text(new Rect(230, 565, 1076, 58), "수고하셨습니다.", 36);
                    sessionDialog.Text(new Rect(230, 623, 1076, 58), "모든 구역을 통과했습니다.", 36);
                    if (sessionDialog.Button(IpolsDialogView.ReplayRect, "처음부터 다시 시작", true, "Enter")) RestartStage();
                }
                else
                {
                    sessionDialog.Text(new Rect(246, 286, 1044, 78), "마지막 저장  ·  " + FeedbackCheckpointText, 38);
                    if (sessionDialog.Button(IpolsDialogView.ResumeRect, "계속하기", sessionSelection == 0, "Esc")) ResumePlay();
                    if (sessionDialog.Button(IpolsDialogView.RetryRect, "저장 지점에서 재시작", sessionSelection == 1, "Backspace")) RestartFromCheckpoint();
                    if (sessionDialog.Button(IpolsDialogView.PauseSettingsRect, "설정", sessionSelection == 2))
                        OpenSessionSettings();
                }
            }
            finally { sessionDialog.End(); }
        }

        private void UpdateSessionSelection()
        {
            if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W))
                sessionSelection = (sessionSelection + 2) % 3;
            if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S))
                sessionSelection = (sessionSelection + 1) % 3;
            Vector2 mouse = Input.mousePosition;
            if ((mouse - sessionMouse).sqrMagnitude > .5f)
            {
                Vector2 point = new(mouse.x, Screen.height - mouse.y);
                if (IpolsDialogView.ScreenRect(IpolsDialogView.ResumeRect).Contains(point)) sessionSelection = 0;
                else if (IpolsDialogView.ScreenRect(IpolsDialogView.RetryRect).Contains(point)) sessionSelection = 1;
                else if (IpolsDialogView.ScreenRect(IpolsDialogView.PauseSettingsRect).Contains(point)) sessionSelection = 2;
            }
            sessionMouse = mouse;
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.JoystickButton0))
            {
                if (sessionSelection == 0) ResumePlay();
                else if (sessionSelection == 1) RestartFromCheckpoint();
                else OpenSessionSettings();
            }
        }

        private void OpenSessionSettings()
        {
            var manager = MagneticGameManager.Instance;
            if (manager) manager.GetComponent<IpolsTitleScreen>()?.OpenGameplaySettings();
        }

        private void EnsureFeedbackStyles()
        {
            if (feedbackTitleStyle != null) return;
            feedbackTitleStyle = new GUIStyle(titleStyle) { fontSize = 14 };
            feedbackSmallStyle = new GUIStyle(panelStyle) { fontSize = 13, wordWrap = false };
            feedbackHintStyle = new GUIStyle(feedbackSmallStyle) { wordWrap = true };
            feedbackCenteredStyle = new GUIStyle(feedbackSmallStyle) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
        }
    }
}
