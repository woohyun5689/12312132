using UnityEngine;

namespace MagneticSpearPrototype
{
    // Presentation only: reads the shipping player/weapon/manager state. No
    // level generation, movement tuning, health changes or checkpoint writes.
    public sealed partial class FoundryStageController
    {
        private int feedbackPreviousHealth = -1;
        private string feedbackCheckpointName;
        private Vector2 feedbackCheckpointPosition;
        private bool feedbackInitialized;
        private float checkpointNoticeRemaining;
        private float hurtFeedbackRemaining;
        private GUIStyle feedbackTitleStyle;
        private GUIStyle feedbackSmallStyle;
        private GUIStyle feedbackHintStyle;
        private GUIStyle feedbackCenteredStyle;
        private GUIStyle sessionButtonStyle;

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
        public bool CheckpointNoticeVisible => checkpointNoticeRemaining > 0f && !paused && !cleared;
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
            var manager = MagneticGameManager.Instance;
            if (!feedbackInitialized)
            {
                feedbackInitialized = true;
                feedbackPreviousHealth = player.Health;
                feedbackCheckpointName = manager ? manager.CurrentCheckpointName : null;
                feedbackCheckpointPosition = manager ? manager.CurrentCheckpointPosition : Vector2.zero;
            }
            if (player.Health < feedbackPreviousHealth) hurtFeedbackRemaining = .24f;
            feedbackPreviousHealth = player.Health;
            if (manager && (feedbackCheckpointName != manager.CurrentCheckpointName ||
                            feedbackCheckpointPosition != manager.CurrentCheckpointPosition))
            {
                feedbackCheckpointName = manager.CurrentCheckpointName;
                feedbackCheckpointPosition = manager.CurrentCheckpointPosition;
                checkpointNoticeRemaining = 2.5f;
            }
            if (!paused && !cleared)
            {
                hurtFeedbackRemaining = Mathf.Max(0f, hurtFeedbackRemaining - Time.unscaledDeltaTime);
                checkpointNoticeRemaining = Mathf.Max(0f, checkpointNoticeRemaining - Time.unscaledDeltaTime);
            }
        }

        private void DrawPlayerFeedback()
        {
            if (!player || paused || cleared) return;
            EnsureFeedbackStyles();
            var cyan = new Color(.30f, .88f, .80f);
            var amber = new Color(1f, .73f, .34f);
            var dim = new Color(.43f, .52f, .54f);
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
            DrawPanel(new Rect(1098, 22, 160, 44), new Color(.015f, .03f, .045f, .70f));
            GUI.Label(new Rect(1110, 27, 138, 20), FeedbackHealthText, feedbackTitleStyle);
            int maximum = Mathf.Max(1, player.MaxHealth);
            int health = Mathf.Clamp(player.Health, 0, maximum);
            var healthColor = hurt || health <= 1 ? new Color(.98f, .43f, .35f) : cyan;
            if (maximum <= 8)
            {
                float width = (136f - (maximum - 1) * 3f) / maximum;
                for (int i = 0; i < maximum; i++)
                    DrawPanel(new Rect(1110 + i * (width + 3f), 54, width, 5), i < health ? healthColor : new Color(.15f, .20f, .22f));
            }
            else
            {
                DrawPanel(new Rect(1110, 54, 136, 5), new Color(.15f, .20f, .22f));
                DrawPanel(new Rect(1110, 54, 136f * health / maximum, 5), healthColor);
            }
            if (CheckpointNoticeVisible)
            {
                var noticeColor = GUI.color;
                GUI.color = new Color(noticeColor.r, noticeColor.g, noticeColor.b,
                    noticeColor.a * Mathf.Clamp01(checkpointNoticeRemaining / .5f));
                DrawPanel(new Rect(502, 22, 276, 48), new Color(.015f, .045f, .044f, .83f));
                DrawPanel(new Rect(502, 22, 2, 48), cyan);
                GUI.Label(new Rect(515, 27, 250, 20), "저장 지점 갱신", feedbackTitleStyle);
                GUI.Label(new Rect(515, 48, 250, 18), FeedbackCheckpointText, feedbackSmallStyle);
                GUI.color = noticeColor;
            }

            // Essential state never disappears during action or expanded help.
            // Only the explanatory sentence is first-time / contextual.
            bool attached = player.Spear && player.Spear.State == SpearState.Anchored;
            DrawPanel(new Rect(22, 644, 348, 54), new Color(.015f, .03f, .045f, .70f));
            DrawPanel(new Rect(22, 644, 2, 54), attached ? cyan : amber);
            GUI.Label(new Rect(34, 649, 324, 21), FeedbackSpearStatus, feedbackTitleStyle);
            DrawActionSlot(new Rect(34, 676, 152, 18), "공중 점프", player.AirJumpAvailable, cyan, dim);
            DrawActionSlot(new Rect(206, 676, 154, 18), "공중 대시", player.AirDashAvailable, cyan, dim);
            if (ContextActionHintVisible)
            {
                string hint = SpearActionHint();
                float height = feedbackHintStyle.CalcHeight(new GUIContent(hint), 436f);
                var hintColor = GUI.color;
                float fade = guidanceIdleSeconds >= 6f ? 1f : Mathf.Clamp01(guidanceActionRemaining / .6f);
                GUI.color = new Color(hintColor.r, hintColor.g, hintColor.b,
                    hintColor.a * fade * (1f - GuidanceQuietAmount));
                DrawPanel(new Rect(22, 634 - height - 14, 460, height + 14), new Color(.015f, .03f, .045f, .70f));
                GUI.Label(new Rect(34, 634 - height - 7, 436, height), hint, feedbackHintStyle);
                GUI.color = hintColor;
            }
            if (MagneticGameManager.Instance && MagneticGameManager.Instance.IsRespawning)
            {
                float noticeX = showControls ? 490f : 430f;
                DrawPanel(new Rect(noticeX, 513, 420, 62), new Color(.015f, .03f, .045f, .93f));
                GUI.Label(new Rect(noticeX + 18, 521, 384, 24), "마지막 저장 지점으로 복귀 중", feedbackTitleStyle);
                GUI.Label(new Rect(noticeX + 18, 548, 384, 20), FeedbackCheckpointText, feedbackSmallStyle);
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
            EnsureFeedbackStyles();
            DrawPanel(new Rect(0, 0, 1280, 720), new Color(.005f, .015f, .025f, .68f));
            DrawPanel(new Rect(410, 219, 460, 292), new Color(.018f, .035f, .05f, .97f));
            GUI.Label(new Rect(434, 242, 412, 36), cleared ? "스테이지 클리어" : "일시정지", centeredStyle);
            GUI.Label(new Rect(434, 289, 412, 27),
                cleared ? "완주 기록  " + FormatElapsed() : "마지막 저장  ·  " + FeedbackCheckpointText,
                feedbackCenteredStyle);
            if (cleared)
            {
                if (SessionButton(new Rect(448, 352, 384, 48), "처음부터 다시 시작  ·  Enter")) RestartStage();
                GUI.Label(new Rect(448, 423, 384, 44), "수고하셨습니다. 모든 구역을 통과했습니다.",
                    feedbackCenteredStyle);
            }
            else
            {
                if (SessionButton(new Rect(448, 345, 384, 46), "계속하기  ·  Esc")) ResumePlay();
                if (SessionButton(new Rect(448, 408, 384, 46), "저장 지점에서 재시작  ·  Backspace")) RestartFromCheckpoint();
                GUI.Label(new Rect(448, 472, 384, 22), "재시작하면 마지막 저장 지점으로 돌아갑니다.", feedbackSmallStyle);
            }
        }

        private bool SessionButton(Rect rect, string text)
        {
            bool hovered = rect.Contains(Event.current.mousePosition);
            DrawPanel(rect, hovered ? new Color(.12f, .28f, .29f) : new Color(.065f, .12f, .15f));
            DrawPanel(new Rect(rect.x, rect.y, 3, rect.height), new Color(.30f, .88f, .80f));
            return GUI.Button(rect, text, sessionButtonStyle);
        }

        private void EnsureFeedbackStyles()
        {
            if (feedbackTitleStyle != null) return;
            feedbackTitleStyle = new GUIStyle(titleStyle) { fontSize = 14 };
            feedbackSmallStyle = new GUIStyle(panelStyle) { fontSize = 13, wordWrap = false };
            feedbackHintStyle = new GUIStyle(feedbackSmallStyle) { wordWrap = true };
            feedbackCenteredStyle = new GUIStyle(feedbackSmallStyle) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            sessionButtonStyle = new GUIStyle(feedbackTitleStyle)
            {
                fontSize = 16,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = null }, hover = { background = null, textColor = Color.white },
                active = { background = null, textColor = Color.white }, focused = { background = null, textColor = Color.white }
            };
        }
    }
}
