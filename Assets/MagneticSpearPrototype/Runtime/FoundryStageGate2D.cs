using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Rendering;

namespace MagneticSpearPrototype
{
    /// <summary>
    /// A reusable progression gate. Closed/open artwork uses the same canvas and pivot.
    /// The closed sprite needs a SpriteMask-compatible material, such as Sprites/Default.
    /// A matching clear event reveals the open image upward; collision releases only at
    /// the end. This component does not complete the campaign or infer room completion.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(BoxCollider2D), typeof(SortingGroup))]
    public sealed class FoundryStageGate2D : MonoBehaviour
    {
        [Header("통과 조건")]
        [Tooltip("이 ID와 정확히 일치하는 이전 스테이지의 클리어만 문을 엽니다.")]
        public string requiredPreviousStageId = "STAGE_01";
        [Tooltip("비워 두면 부모의 진행 상태를 사용합니다. 독립 문은 OnStageCleared(ID)를 연결하세요.")]
        public FoundryStageProgress2D progress;
        [Tooltip("연결된 저장 포인트의 저장 완료가 필요합니다. 독립 문은 비워 두세요.")]
        public FoundryStageMarker requiredCheckpoint;
        [Min(0), Tooltip("전원 처치가 필요한 몬스터 스테이지 번호입니다. 다음 구역 입구 문에는 이전 구역 번호를 넣습니다. 0은 전투 조건 없음입니다.")]
        public int requiredRobotStage;

        [Header("같은 크기와 피벗의 닫힘 / 열림 이미지")]
        public SpriteRenderer closedRenderer;
        public SpriteRenderer openRenderer;
        public BoxCollider2D blocker;
        [Min(0.01f)] public float openingDuration = 0.8f;
        public UnityEvent onOpened = new UnityEvent();

        private enum GateState { Locked, Opening, Open }
        private GateState state;
        private float openingElapsed;
        private bool openingRequested;
        private bool visualsInitialized;
        private FoundryStageProgress2D boundProgress;
        private SpriteMask retractMask;
        private Sprite maskSprite;
        private Bounds closedBounds;
        private SpriteMaskInteraction previousMaskInteraction;

        public bool IsUnlocked => state != GateState.Locked;
        public bool IsOpening => state == GateState.Opening;
        public bool IsOpen => state == GateState.Open;
        public float OpeningProgress => state == GateState.Open ? 1f :
            state == GateState.Opening ? Mathf.Clamp01(openingElapsed / Mathf.Max(0.01f, openingDuration)) : 0f;

        private void Reset()
        {
            blocker = GetComponent<BoxCollider2D>();
            blocker.isTrigger = false;
        }

        private void Awake()
        {
            EnsureBlocker();
            blocker.enabled = true;
            EnsureVisuals();
        }

        private void OnEnable()
        {
            EnsureVisuals();
            BindProgress();
        }

        private void Start()
        {
            // Also supports components added and configured during the same runtime frame.
            EnsureVisuals();
            BindProgress();
        }

        private void OnDisable() => UnbindProgress();

        private void EnsureBlocker()
        {
            if (!blocker) blocker = GetComponent<BoxCollider2D>();
            blocker.isTrigger = false;
        }

        private bool EnsureVisuals()
        {
            if (visualsInitialized) return true;
            if (!closedRenderer || !openRenderer || closedRenderer == openRenderer ||
                !closedRenderer.sprite || !openRenderer.sprite) return false;
            previousMaskInteraction = closedRenderer.maskInteraction;
            closedRenderer.enabled = true;
            openRenderer.enabled = false;
            visualsInitialized = true;
            return true;
        }

        private void BindProgress()
        {
            var source = progress ? progress : GetComponentInParent<FoundryStageProgress2D>();
            if (boundProgress != source)
            {
                UnbindProgress();
                boundProgress = source;
                if (boundProgress)
                {
                    boundProgress.StageCleared += OnStageCleared;
                    boundProgress.ProgressReset += Relock;
                }
            }
            if (!boundProgress) return;
            if (boundProgress.IsStageCleared(requiredPreviousStageId))
            {
                openingRequested = true;
                if (state == GateState.Locked && RequirementsMet() && EnsureVisuals())
                {
                    PreserveClearedRobots();
                    CompleteOpening();
                }
            }
            else if (state != GateState.Locked) Relock();
        }

        private void UnbindProgress()
        {
            if (!boundProgress) return;
            boundProgress.StageCleared -= OnStageCleared;
            boundProgress.ProgressReset -= Relock;
            boundProgress = null;
        }

        /// <summary>UnityEvent-compatible entry point; ID comparison is exact and case-sensitive.</summary>
        public void OnStageCleared(string stageId) => TryOpenForStage(stageId);

        /// <summary>Returns true for a matching accepted clear, including an already-unlocked gate.</summary>
        public bool TryOpenForStage(string stageId)
        {
            if (string.IsNullOrWhiteSpace(requiredPreviousStageId) ||
                !string.Equals(stageId, requiredPreviousStageId, System.StringComparison.Ordinal)) return false;
            if (state != GateState.Locked) return true;
            openingRequested = true;
            if (!RequirementsMet()) return false;
            if (!EnsureVisuals()) return false;
            // Commit before the animation so dying while the door opens cannot
            // resurrect the cleared room, even when saving preceded its last kill.
            PreserveClearedRobots();
            EnsureBlocker();
            blocker.enabled = true;
            CreateRetractMask();
            state = GateState.Opening;
            openingElapsed = 0f;
            openRenderer.enabled = true;
            ApplyRetraction(0f);
            return true;
        }

        private bool RequirementsMet()
        {
            if (requiredCheckpoint && !requiredCheckpoint.IsActivated) return false;
            if (requiredRobotStage <= 0) return true;
            var manager = MagneticGameManager.Instance;
            return manager && manager.AreStageRobotsDefeated(requiredRobotStage);
        }

        private void PreserveClearedRobots()
        {
            if (requiredRobotStage > 0)
                MagneticGameManager.Instance?.PreserveClearedRobotStage(requiredRobotStage);
        }

        private void CreateRetractMask()
        {
            closedBounds = closedRenderer.localBounds;
            if (!retractMask)
            {
                var texture = Texture2D.whiteTexture;
                maskSprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f), 1f, 0, SpriteMeshType.FullRect);
                maskSprite.name = "Stage gate retract mask (runtime)";
                var maskObject = new GameObject("Gate opening mask (runtime)");
                maskObject.layer = closedRenderer.gameObject.layer;
                maskObject.transform.SetParent(closedRenderer.transform, false);
                retractMask = maskObject.AddComponent<SpriteMask>();
                retractMask.sprite = maskSprite;
                retractMask.alphaCutoff = 0.5f;
            }
            retractMask.isCustomRangeActive = true;
            retractMask.frontSortingLayerID = closedRenderer.sortingLayerID;
            retractMask.backSortingLayerID = closedRenderer.sortingLayerID;
            retractMask.frontSortingOrder = closedRenderer.sortingOrder;
            retractMask.backSortingOrder = Mathf.Max(short.MinValue, closedRenderer.sortingOrder - 1);
            retractMask.enabled = true;
            closedRenderer.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
        }

        private void Update()
        {
            // A saved checkpoint need not be entered again after the final kill.
            // Only gates with a pending request inspect their remaining requirements.
            if (state == GateState.Locked && openingRequested)
                TryOpenForStage(requiredPreviousStageId);
            if (state != GateState.Opening) return;
            openingElapsed += Time.deltaTime;
            float amount = OpeningProgress;
            ApplyRetraction(Mathf.SmoothStep(0f, 1f, amount));
            if (amount >= 1f) CompleteOpening();
        }

        private void ApplyRetraction(float amount)
        {
            // The top remains stationary while the bottom edge rises. Matching frame
            // pixels in the open sprite remain in place throughout the reveal.
            if (!retractMask) return;
            var maskTransform = retractMask.transform;
            maskTransform.localPosition = closedBounds.center + Vector3.up * (closedBounds.extents.y * amount);
            maskTransform.localScale = new Vector3(
                closedBounds.size.x / maskSprite.bounds.size.x,
                Mathf.Max(0.0001f, closedBounds.size.y * (1f - amount) / maskSprite.bounds.size.y), 1f);
        }

        private void CompleteOpening()
        {
            if (state == GateState.Open) return;
            EnsureBlocker();
            openRenderer.enabled = true;
            closedRenderer.enabled = false;
            if (retractMask) retractMask.enabled = false;
            state = GateState.Open;
            openingElapsed = Mathf.Max(0.01f, openingDuration);
            // Release only after no closed-door pixels remain in the passage.
            blocker.enabled = false;
            onOpened.Invoke();
        }

        private void Relock()
        {
            state = GateState.Locked;
            openingElapsed = 0f;
            openingRequested = false;
            EnsureBlocker();
            blocker.enabled = true;
            if (retractMask) retractMask.enabled = false;
            if (closedRenderer)
            {
                closedRenderer.maskInteraction = previousMaskInteraction;
                closedRenderer.enabled = true;
            }
            if (openRenderer) openRenderer.enabled = false;
        }

        private void OnDestroy()
        {
            UnbindProgress();
            if (closedRenderer && visualsInitialized) closedRenderer.maskInteraction = previousMaskInteraction;
            if (retractMask) Destroy(retractMask.gameObject);
            if (maskSprite) Destroy(maskSprite);
        }
    }
}
