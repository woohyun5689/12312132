using UnityEngine;
using UnityEngine.Tilemaps;

namespace MagneticSpearPrototype
{
    // The two original Tilemaps retain all physics and magnetic classification.
    // This component only selects which saved terrain presentation is visible.
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class FoundryRuleTileTerrain : MonoBehaviour
    {
        [Header("원본 01 일반 / 02 자기 타일맵을 편집하세요")]
        [Space(2)]
        [Tooltip("일반/자기 원본 타일을 편집하면 에디터에서 표시만 갱신합니다.")]
        public bool AutoSyncInEditor = true;
        [SerializeField] private Tilemap normalSource;
        [SerializeField] private Tilemap magneticSource;
        [SerializeField] private Tilemap visualMap;
        [SerializeField] private TileBase rule;
        [SerializeField, Tooltip("01 일반 지형에 이 타일을 칠한 칸만 별도 비부착 벽 재질로 표시합니다.")]
        private TileBase wallPanel;
        [SerializeField] private TilemapRenderer normalRenderer;
        [SerializeField] private TilemapRenderer magneticRenderer;
        [SerializeField] private TilemapRenderer visualRenderer;
        [SerializeField] private bool originalNormalEnabled;
        [SerializeField] private bool originalMagneticEnabled;
        [SerializeField] private FoundrySurfaceReadability surfaceOverlay;
        [SerializeField] private bool originalOverlayOnly;
        [SerializeField] private bool configured;
        [SerializeField] private bool ready;
        [SerializeField] private bool buildPending;
        [SerializeField] private int builtCellCount;

        public Tilemap NormalSource => normalSource;
        public Tilemap MagneticSource => magneticSource;
        public Tilemap VisualMap => visualMap;
        public TileBase Rule => rule;
        public TileBase WallPanel => wallPanel;
        public bool IsReady => ready;
        public bool BuildPending => buildPending;
        public int BuiltCellCount => builtCellCount;

        public void Configure(Tilemap normal, Tilemap magnetic, Tilemap visual,
            TileBase tile, FoundrySurfaceReadability overlay)
        {
            if (configured && (normalSource != normal || magneticSource != magnetic || visualMap != visual || rule != tile))
                throw new System.InvalidOperationException("기존 룰타일 표시의 원본 연결을 바꾸지 않았습니다.");
            if (!configured)
            {
                normalSource = normal; magneticSource = magnetic; visualMap = visual; rule = tile;
                normalRenderer = normal.GetComponent<TilemapRenderer>();
                magneticRenderer = magnetic.GetComponent<TilemapRenderer>();
                visualRenderer = visual.GetComponent<TilemapRenderer>();
                originalNormalEnabled = normalRenderer && normalRenderer.enabled;
                originalMagneticEnabled = magneticRenderer && magneticRenderer.enabled;
                surfaceOverlay = overlay;
                originalOverlayOnly = overlay && overlay.RuleTileOverlayOnly;
                configured = true;
            }
            RefreshPresentation();
        }

        public void ConfigureWallPanel(TileBase panel)
        {
            if (!configured || !rule || !panel || panel == rule)
                throw new System.InvalidOperationException("기존 지형 표시와 별도의 비부착 벽 룰타일이 필요합니다.");
            if (wallPanel && wallPanel != panel)
                throw new System.InvalidOperationException("이미 등록된 비부착 벽 타일을 다른 자산으로 덮어쓰지 않았습니다.");
            var original = rule is RuleOverrideTile originalOverride ? originalOverride.m_Tile as CompactRoadConnectedRuleTile : rule as CompactRoadConnectedRuleTile;
            var candidate = panel is RuleOverrideTile panelOverride ? panelOverride.m_Tile as CompactRoadConnectedRuleTile : panel as CompactRoadConnectedRuleTile;
            if (!original || !candidate || string.IsNullOrEmpty(original.ConnectionGroup) || original.ConnectionGroup != candidate.ConnectionGroup)
                throw new System.InvalidOperationException("비부착 벽 타일은 기존 지형과 같은 연결 그룹의 룰타일이어야 합니다.");
            if (wallPanel == panel) return;
            wallPanel = panel;
            BeginEditorBuild();
        }

        public TileBase RuleFor(TileBase normalTile, TileBase magneticTile) =>
            normalTile ? (wallPanel && normalTile == wallPanel ? wallPanel : rule) : magneticTile ? rule : null;

        public void BeginEditorBuild()
        {
            buildPending = true;
            RefreshPresentation();
        }

        public void CompleteEditorBuild(int occupiedCells)
        {
            builtCellCount = occupiedCells;
            ready = true; buildPending = false;
            RefreshPresentation();
        }

        public void CancelEditorBuild()
        {
            ready = false; buildPending = false;
            RefreshPresentation();
        }

        private void OnEnable() => RefreshPresentation();
        private void OnValidate() => RefreshPresentation();
        private void Update() => RefreshPresentation();

        public void RefreshPresentation()
        {
            if (!configured) return;
            bool show = isActiveAndEnabled && ready && !buildPending;
            SetEnabled(visualRenderer, show);
            SetEnabled(normalRenderer, show ? false : originalNormalEnabled);
            SetEnabled(magneticRenderer, show ? false : originalMagneticEnabled);
            SetOverlay(show ? true : originalOverlayOnly);
        }

        private void OnDisable()
        {
            if (!configured) return;
            SetEnabled(visualRenderer, false);
            SetEnabled(normalRenderer, originalNormalEnabled);
            SetEnabled(magneticRenderer, originalMagneticEnabled);
            SetOverlay(originalOverlayOnly);
        }

        private static void SetEnabled(Renderer renderer, bool value)
        {
            if (renderer && renderer.enabled != value) renderer.enabled = value;
        }

        private void SetOverlay(bool value)
        {
            if (!surfaceOverlay || surfaceOverlay.RuleTileOverlayOnly == value) return;
            surfaceOverlay.RuleTileOverlayOnly = value;
            surfaceOverlay.RefreshPresentation();
        }
    }
}
