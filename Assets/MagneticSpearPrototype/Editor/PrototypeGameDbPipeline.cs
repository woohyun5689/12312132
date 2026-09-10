using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MagneticSpearPrototype;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Unity.Pipeline.Commands;
using Debug = UnityEngine.Debug;

namespace MagneticSpearPrototypeEditor
{
    /// <summary>
    /// Imports the designer-owned XLSX game database, bakes its current stage into the
    /// editable visual Tilemap plus generated physics Tilemaps, and exports Unity Tilemap
    /// edits back into the same workbook. The Open XML reader/writer deliberately lives
    /// in PrototypeGameDbXlsx so this pipeline has no Excel-package dependency.
    /// </summary>
    [InitializeOnLoad]
    public static class PrototypeGameDbPipeline
    {
        public const string WorkbookProjectPath =
            "outputs/20260904_magnetic_spear_excel_sync/MagneticSpear_GameDB.xlsx";
        public const string DatabaseAssetPath =
            "Assets/MagneticSpearPrototype/Resources/PrototypeGameDatabase.asset";

        private const string CollisionMarkerAssetPath =
            "Assets/MagneticSpearPrototype/Data/Tiles/CompactRoad/PrototypeCollisionMarker.asset";
        private const string CompactRoadDataRoot =
            "Assets/MagneticSpearPrototype/Data/Tiles/CompactRoad";
        private const string PlayerPreviewRootName = "EDIT PREVIEW - PLAYER";
        private const string TerrainLayerId = "TERRAIN";
        private const string DefaultSurfaceId = "ROAD_NORMAL";
        private const int CurrentSchemaVersion = 3;
        private const string AutoSyncMenuPath = "Tools/Magnetic Spear/Game DB/Automatic Save Sync";
        private const string AutoSyncEditorPreference =
            "MagneticSpearPrototype.GameDb.AutomaticSaveSync";
        private const double PollIntervalSeconds = 1d;
        private const double DebounceSeconds = 1d;
        private const double InternalWriteSuppressionSeconds = 1.5d;

        // Workbook-facing names are Korean. The runtime model and all validation/hash
        // logic continue to use the canonical identifiers below so localization cannot
        // change gameplay data or stable keys.
        private const string StageSheetName = "스테이지";
        private const string TileCatalogSheetName = "타일 목록";
        private const string SurfaceSheetName = "지형 속성";
        private const string PlacementSheetName = "타일 배치";
        private const string BackgroundThemeSheetName = "배경 테마";
        private const string BackgroundSheetName = "스테이지 배경";
        private const string SpawnSheetName = "스테이지 배치 지점";
        private const string StageObjectSheetName = "스테이지 오브젝트";
        private const string PlayerMovementSheetName = "플레이어 이동";
        private const string PlayerCombatSheetName = "플레이어 전투";
        private const string EnemyStatSheetName = "적 능력치";
        private const string ItemSheetName = "아이템";
        private const string DialogueSheetName = "대사";
        private const string SoundSheetName = "사운드";
        private const string MetaSheetName = "동기화 정보";

        private static readonly string[] SurfaceHeaders =
        {
            "surface_id", "display_name", "terrain_role", "player_collision", "grounded",
            "spear_anchor", "is_trigger", "hazard", "visual_tile_id", "notes"
        };

        private static readonly string[] StageHeaders =
        {
            "stage_id", "display_name", "scene_path", "enabled", "cell_size",
            "default_surface_id", "default_layer_id", "tile_theme_id", "internal_width",
            "internal_height", "output_width", "output_height", "camera_ortho_size",
            "camera_min_x", "camera_max_x", "camera_min_y", "camera_max_y", "notes"
        };

        private static readonly string[] TileCatalogHeaders =
        {
            "tile_theme_id", "tile_id", "display_name", "asset_path", "enabled", "notes"
        };

        private static readonly string[] BackgroundThemeHeaders =
        {
            "theme_id", "display_name", "far_asset_path", "mid_asset_path", "near_asset_path",
            "target_width", "far_sort_order", "mid_sort_order", "near_sort_order", "enabled", "notes"
        };

        private static readonly string[] SpawnHeaders =
        {
            "stage_id", "spawn_id", "display_name", "spawn_kind", "x", "y", "area_width",
            "area_height", "enemy_type", "text", "enabled", "notes"
        };

        private static readonly string[] StageObjectHeaders =
        {
            "stage_id", "object_id", "display_name", "object_kind", "x", "y", "width", "height",
            "rotation", "color_hex", "target_x", "target_y", "linked_object_id", "move_speed",
            "pass_through_player", "enabled", "notes"
        };

        private static readonly string[] PlacementHeaders =
        {
            "stage_id", "layer_id", "x", "y", "z", "tile_id", "surface_id", "rotation",
            "flip_x", "enabled", "source_name", "notes"
        };

        private static readonly string[] BackgroundHeaders =
        {
            "stage_id", "theme_id", "anchor_offset_x", "anchor_offset_y", "far_scroll_x",
            "far_scroll_y", "far_alpha", "mid_scroll_x", "mid_scroll_y", "mid_alpha",
            "near_scroll_x", "near_scroll_y", "near_alpha", "tint_hex", "notes"
        };

        private static readonly string[] PlayerMovementHeaders =
        {
            "stage_id", "profile_id", "display_name", "run_speed", "ground_acceleration_time",
            "air_acceleration", "jump_velocity", "double_jump_velocity", "jump_release_multiplier",
            "coyote_time", "jump_buffer_time", "dash_distance", "dash_duration", "dash_cooldown",
            "gravity_scale", "pull_gravity_scale", "pull_speed", "pull_acceleration",
            "pull_turn_degrees", "pull_input_influence", "arrival_radius", "arrival_choice_window",
            "ground_probe_offset_y", "ground_probe_radius", "enabled", "notes"
        };

        private static readonly string[] PlayerCombatHeaders =
        {
            "stage_id", "profile_id", "display_name", "max_health", "invulnerability_time",
            "respawn_invulnerability_time", "hurt_knockback_x", "hurt_knockback_y_min",
            "attack_buffer_time", "normal_damage", "normal_radius", "normal_hit_stop",
            "normal_cooldown", "charge_time", "charged_damage", "charged_radius", "charged_hit_stop",
            "charged_cooldown", "charged_min_forward_speed", "magnetic_damage", "magnetic_radius",
            "magnetic_hit_stop", "magnetic_cooldown", "catch_damage", "catch_radius", "catch_hit_stop",
            "attack_center_x", "attack_center_y", "attack_aim_y_influence", "throw_speed",
            "maximum_range", "throw_damage", "return_speed", "return_damage", "return_timeout",
            "offscreen_timeout", "anchor_assist_radius", "return_hit_radius", "spear_catch_radius",
            "collision_padding", "anchor_shake_duration", "anchor_shake_magnitude", "enabled", "notes"
        };

        private static readonly string[] EnemyStatHeaders =
        {
            "enemy_id", "display_name", "enemy_kind", "max_health", "move_speed",
            "detection_range_x", "detection_range_y", "patrol_radius", "attack_range",
            "attack_windup", "attack_recovery", "initial_cooldown", "attack_cooldown_phase_1",
            "attack_cooldown_phase_2", "attack_cooldown_phase_3", "attack_damage", "lunge_speed",
            "lunge_vertical_speed", "move_acceleration", "stop_acceleration", "front_guard",
            "can_anchor", "phase_2_health_ratio", "phase_3_health_ratio", "core_hit_radius",
            "anchor_radius", "projectile_speed", "enabled", "notes"
        };

        private static readonly string[] ItemHeaders =
        {
            "item_id", "display_name", "item_kind", "max_stack", "interaction_distance",
            "interaction_key", "auto_grant", "enabled", "notes"
        };

        private static readonly string[] DialogueHeaders =
        {
            "dialogue_id", "stage_id", "display_name", "dialogue_category", "text", "duration",
            "enabled", "notes"
        };

        private static readonly string[] SoundHeaders =
        {
            "sound_id", "display_name", "source_type", "clip_asset_path", "volume", "pitch",
            "spatial_blend", "tone_frequency_hz", "tone_sweep", "tone_duration_seconds",
            "tone_amplitude", "tone_envelope_power", "tone_sample_rate", "enabled", "notes"
        };

        private static readonly string[] MetaHeaders = { "key", "value" };

        private static readonly string[] SurfaceWorkbookHeaders =
        {
            "지형_아이디", "표시_이름", "지형_역할", "플레이어_충돌", "바닥_판정",
            "창_고정", "트리거", "위험", "표시_타일_아이디", "메모"
        };

        private static readonly string[] StageWorkbookHeaders =
        {
            "스테이지_아이디", "표시_이름", "씬_경로", "사용", "셀_크기",
            "기본_지형_아이디", "기본_레이어_아이디", "타일_테마_아이디", "내부_가로",
            "내부_세로", "출력_가로", "출력_세로", "카메라_화면_크기",
            "카메라_최소_가로", "카메라_최대_가로", "카메라_최소_세로", "카메라_최대_세로", "메모"
        };

        private static readonly string[] TileCatalogWorkbookHeaders =
        {
            "타일_테마_아이디", "타일_아이디", "표시_이름", "에셋_경로", "사용", "메모"
        };

        private static readonly string[] BackgroundThemeWorkbookHeaders =
        {
            "테마_아이디", "표시_이름", "원경_에셋_경로", "중경_에셋_경로", "근경_에셋_경로",
            "목표_너비", "원경_정렬_순서", "중경_정렬_순서", "근경_정렬_순서", "사용", "메모"
        };

        private static readonly string[] SpawnWorkbookHeaders =
        {
            "스테이지_아이디", "배치_아이디", "표시_이름", "배치_종류", "가로_좌표", "세로_좌표", "영역_너비",
            "영역_높이", "적_종류", "문구", "사용", "메모"
        };

        private static readonly string[] StageObjectWorkbookHeaders =
        {
            "스테이지_아이디", "오브젝트_아이디", "표시_이름", "오브젝트_종류", "가로_좌표", "세로_좌표", "너비", "높이",
            "회전", "색상_코드", "목표_가로", "목표_세로", "연결_오브젝트_아이디", "이동_속도",
            "플레이어_통과", "사용", "메모"
        };

        private static readonly string[] PlacementWorkbookHeaders =
        {
            "스테이지_아이디", "레이어_아이디", "가로_좌표", "세로_좌표", "깊이_좌표", "타일_아이디", "지형_아이디", "회전",
            "좌우_반전", "사용", "원본_이름", "메모"
        };

        private static readonly string[] BackgroundWorkbookHeaders =
        {
            "스테이지_아이디", "테마_아이디", "기준_보정_가로", "기준_보정_세로", "원경_가로_속도",
            "원경_세로_속도", "원경_투명도", "중경_가로_속도", "중경_세로_속도", "중경_투명도",
            "근경_가로_속도", "근경_세로_속도", "근경_투명도", "색상_코드", "메모"
        };

        private static readonly string[] PlayerMovementWorkbookHeaders =
        {
            "스테이지_아이디", "설정_아이디", "표시_이름", "달리기_속도", "지상_가속_시간",
            "공중_가속도", "점프_속도", "2단_점프_속도", "점프_해제_배율",
            "코요테_시간", "점프_입력_유예", "대시_거리", "대시_시간", "대시_재사용_시간",
            "일반_중력_배율", "당기기_중력_배율", "당기기_속도", "당기기_가속도",
            "당기기_회전_각속도", "당기기_입력_영향도", "도착_반경", "도착_선택_시간",
            "지면_탐색_세로_보정", "지면_탐색_반경", "사용", "메모"
        };

        private static readonly string[] PlayerCombatWorkbookHeaders =
        {
            "스테이지_아이디", "설정_아이디", "표시_이름", "최대_체력", "피격_무적_시간",
            "부활_무적_시간", "피격_넉백_가로", "피격_넉백_최소_세로",
            "공격_입력_유예", "일반_공격_피해", "일반_공격_반경", "일반_히트스톱",
            "일반_공격_재사용", "충전_시간", "충전_공격_피해", "충전_공격_반경", "충전_히트스톱",
            "충전_공격_재사용", "충전_최소_전진_속도", "자성_타격_피해", "자성_타격_반경",
            "자성_타격_히트스톱", "자성_타격_재사용", "회수_연계_피해", "회수_연계_반경", "회수_연계_히트스톱",
            "공격_중심_가로", "공격_중심_세로", "조준_세로_영향도", "창_투척_속도",
            "창_최대_사거리", "창_투척_피해", "창_회수_속도", "창_회수_피해", "창_회수_제한_시간",
            "화면밖_자동_회수_시간", "창_고정_보정_반경", "창_회수_공격_반경", "창_포착_반경",
            "충돌_진행_여유", "고정_카메라_흔들림_시간", "고정_카메라_흔들림_크기", "사용", "메모"
        };

        private static readonly string[] EnemyStatWorkbookHeaders =
        {
            "적_아이디", "표시_이름", "적_분류", "최대_체력", "이동_속도",
            "감지_범위_가로", "감지_범위_세로", "순찰_반경", "공격_범위",
            "공격_예고_시간", "공격_후딜_시간", "초기_재사용_시간", "1단계_공격_재사용",
            "2단계_공격_재사용", "3단계_공격_재사용", "공격_피해", "돌진_속도",
            "돌진_세로_속도", "이동_가속도", "정지_가속도", "전면_방어",
            "창_고정_가능", "2단계_체력_비율", "3단계_체력_비율", "코어_피격_반경",
            "코어_고정_반경", "투사체_속도", "사용", "메모"
        };

        private static readonly string[] ItemWorkbookHeaders =
        {
            "아이템_아이디", "표시_이름", "아이템_분류", "최대_수량", "상호작용_거리",
            "상호작용_키", "자동_지급", "사용", "메모"
        };

        private static readonly string[] DialogueWorkbookHeaders =
        {
            "대사_아이디", "스테이지_아이디", "표시_이름", "대사_분류", "문구", "표시_시간",
            "사용", "메모"
        };

        private static readonly string[] SoundWorkbookHeaders =
        {
            "사운드_아이디", "표시_이름", "소스_분류", "클립_에셋_경로", "음량", "피치",
            "공간_혼합", "합성_주파수", "주파수_변조량", "합성_길이_초",
            "합성_진폭", "감쇠_지수", "표본_주파수", "사용", "메모"
        };

        private static readonly string[] MetaWorkbookHeaders = { "항목", "값" };
        private static readonly string[] RequiredSurfaceIds =
        {
            "ROAD_NORMAL", "WALL_NORMAL", "ROAD_MAGNETIC", "WALL_MAGNETIC",
            "MAGNETIC_HOOK", "HAZARD", "DECORATION"
        };

        private static readonly IReadOnlyDictionary<string, string> InternalToWorkbookTokens =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["MAGNETIC_SPEAR_PROTOTYPE"] = "자기창_프로토타입",
                ["TERRAIN"] = "지형",

                ["ROAD_NORMAL"] = "일반_길",
                ["WALL_NORMAL"] = "일반_벽",
                ["ROAD_MAGNETIC"] = "자성_길",
                ["WALL_MAGNETIC"] = "자성_벽",
                ["MAGNETIC_HOOK"] = "자성_고리",
                ["HAZARD"] = "위험_구역",
                ["DECORATION"] = "장식",
                ["ROAD"] = "길",
                ["WALL"] = "벽",
                ["HOOK"] = "고리",

                ["AUTO"] = "자동_연결",
                ["NONE"] = "없음",
                ["FEATURE_01"] = "수동_특징_01",
                ["FEATURE_02"] = "수동_특징_02",
                ["FEATURE_03"] = "수동_특징_03",
                ["FEATURE_04"] = "수동_특징_04",

                ["BUSAN_HARBOR"] = "부산_항구",
                ["HAN_RIVER_SUNSET"] = "한강_노을",
                ["INCHEON_PORT_FOG"] = "인천항_안개",
                ["INDUSTRIAL_NEON"] = "산업_네온",
                ["JEONJU_HANOK"] = "전주_한옥",
                ["MOUNTAIN_TEMPLE_DAWN"] = "산사_새벽",
                ["SEOUL_NIGHT"] = "서울_야경",
                ["SEOUL_RAIN"] = "서울_비",
                ["SNOWY_HILLSIDE"] = "눈_덮인_언덕",
                ["SPRING_VILLAGE"] = "봄_마을",
                ["UNDERGROUND_MARKET"] = "지하_시장",
                ["INDUSTRIAL_PORT"] = "산업_항구",

                ["PLAYER"] = "플레이어",
                ["ENEMY"] = "적",
                ["BOSS"] = "보스",
                ["RECORD_CORE"] = "기록_코어",
                ["CHECKPOINT"] = "체크포인트",
                ["TUTORIAL"] = "튜토리얼",
                ["CAMERA_START"] = "카메라_시작",
                ["IRON_SHARD_SWARM"] = "철편_군집",
                ["MAGNETIZED_GUARD"] = "자화_경비병",
                ["ARMORED_CRUSHER"] = "중장갑_파쇄자",

                ["PLAYER_START"] = "플레이어_시작",
                ["ENEMY_ARMORED_CRUSHER"] = "적_중장갑_파쇄자",
                ["ENEMY_IRON_SHARD_A"] = "적_철편_군집_1",
                ["ENEMY_IRON_SHARD_B"] = "적_철편_군집_2",
                ["ENEMY_MAGNETIZED_GUARD_A"] = "적_자화_경비병_1",
                ["ENEMY_MAGNETIZED_GUARD_B"] = "적_자화_경비병_2",
                ["BOSS_IRON_VEIN_GATEKEEPER"] = "보스_철맥_문지기",
                ["CHECKPOINT_BLOCKADE_ENTRANCE"] = "체크포인트_봉쇄선_입구",
                ["CHECKPOINT_GATEKEEPER_ANTECHAMBER"] = "체크포인트_문지기_전실",
                ["CHECKPOINT_POWER_FACILITY"] = "체크포인트_전력_시설",
                ["CHECKPOINT_REDEVELOPMENT_ZONE"] = "체크포인트_재개발_구역",
                ["CHECKPOINT_SUBWAY_MAINTENANCE"] = "체크포인트_지하철_유지보수",
                ["TUTORIAL_01_MOVEMENT"] = "튜토리얼_01_이동",
                ["TUTORIAL_02_AIM_AND_THROW"] = "튜토리얼_02_조준과_투척",
                ["TUTORIAL_03_RECALL"] = "튜토리얼_03_회수",
                ["TUTORIAL_04_MAGNETIC_CLIMB"] = "튜토리얼_04_자성_등반",
                ["TUTORIAL_05_FOLD_LEFT"] = "튜토리얼_05_왼쪽_꺾기",
                ["TUTORIAL_06_PRESERVE_MOMENTUM"] = "튜토리얼_06_관성_유지",
                ["TUTORIAL_07_CRANE_DROP"] = "튜토리얼_07_크레인_낙하",
                ["TUTORIAL_08_MAGNETIC_STRIKE"] = "튜토리얼_08_자성_타격",
                ["TUTORIAL_09_FINAL_HOOK"] = "튜토리얼_09_마지막_고리",

                ["MOVING_PLATFORM"] = "이동_발판",
                ["LOCKED_DOOR"] = "잠긴_문",
                ["DOOR_SWITCH"] = "문_스위치",
                ["MOVING_MAGNETIC_PLATE"] = "이동_자성판",
                ["LOCKED_METAL_DOOR"] = "잠긴_금속문",
                ["DOOR_MAGNETIC_SWITCH"] = "문_자성_스위치"
                ,
                ["PLAYER_DEFAULT"] = "기본_플레이어",
                ["STANDARD"] = "일반_적",
                ["IRON_VEIN_GATEKEEPER"] = "철맥_문지기",
                ["MAGNETIC_SPEAR"] = "자기창",
                ["WEAPON"] = "무기",
                ["KEY_ITEM"] = "핵심_아이템",
                ["SYSTEM"] = "시스템",
                ["HUD"] = "화면_안내",
                ["INITIAL_CONTROLS"] = "초기_조작_안내",
                ["CHECKPOINT_ACTIVATED"] = "체크포인트_활성_안내",
                ["CHECKPOINT_RESTART"] = "체크포인트_재시작_안내",
                ["BOSS_INTRO"] = "보스_시작_안내",
                ["BOSS_PHASE_2"] = "보스_2단계_안내",
                ["BOSS_PHASE_3"] = "보스_3단계_안내",
                ["BOSS_DEFEATED"] = "보스_격파_안내",
                ["DOOR_UNLOCKED"] = "문_잠금_해제_안내",
                ["RECORD_CORE_PROMPT"] = "기록_코어_상호작용_안내",
                ["HUD_HP"] = "화면_체력",
                ["HUD_SPEAR"] = "화면_창",
                ["HUD_SPEAR_LOST"] = "화면_창_분실",
                ["HUD_BOSS_NAME"] = "화면_보스_이름",
                ["HUD_PAUSED_TITLE"] = "화면_일시정지_제목",
                ["HUD_PAUSED_CONTENT"] = "화면_일시정지_내용",
                ["HUD_COMPLETE_TITLE"] = "화면_완료_제목",
                ["HUD_COMPLETE_CONTENT"] = "화면_완료_내용",
                ["TITLE_PROJECT"] = "타이틀_프로젝트",
                ["TITLE_MAIN"] = "타이틀_메인",
                ["TITLE_KOREAN"] = "타이틀_한글",
                ["TITLE_TAGLINE"] = "타이틀_문구",
                ["TITLE_START"] = "타이틀_시작",
                ["TITLE_CONTROLS"] = "타이틀_조작_안내",
                ["TITLE_VERSION"] = "타이틀_버전",
                ["SYNTH_TONE"] = "합성음",
                ["ASSET_CLIP"] = "오디오_클립",
                ["JUMP"] = "점프",
                ["DASH"] = "대시",
                ["THROW"] = "투척",
                ["ANCHOR"] = "고정",
                ["PULL"] = "당기기",
                ["RECALL"] = "회수",
                ["HIT"] = "타격",
                ["HURT"] = "피격",
                ["VICTORY"] = "승리"
            };

        private static readonly IReadOnlyDictionary<string, string> WorkbookToInternalTokens =
            BuildReverseLookup(InternalToWorkbookTokens);

        private static readonly IReadOnlyDictionary<string, string> InternalToWorkbookMetaKeys =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["schema_version"] = "구조_버전",
                ["stage_id"] = "스테이지_아이디",
                ["cell_size"] = "셀_크기",
                ["revision"] = "수정_번호",
                ["last_writer"] = "마지막_작성자",
                ["last_sync_utc"] = "마지막_동기화_시각",
                ["coordinate_key"] = "좌표_기준",
                ["content_hash"] = "내용_해시"
            };

        private static readonly IReadOnlyDictionary<string, string> WorkbookToInternalMetaKeys =
            BuildReverseLookup(InternalToWorkbookMetaKeys);

        // Existing designer-facing English is represented in Korean in the workbook,
        // but converted back at the boundary so the current canonical model and hash
        // remain byte-for-byte stable after a pure display-language migration.
        private static readonly IReadOnlyDictionary<string, string> InternalToWorkbookText =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["RuleTile 자동 연결"] = "규칙 타일 자동 연결",
                ["Player Spawn"] = "플레이어 시작 지점",
                ["Iron Shard Swarm A"] = "철편 군집 1",
                ["Iron Shard Swarm B"] = "철편 군집 2",
                ["Magnetized Guard A"] = "자화 경비병 1",
                ["Magnetized Guard B"] = "자화 경비병 2",
                ["Armored Crusher"] = "중장갑 파쇄자",
                ["Boss - Iron-vein Gatekeeper"] = "보스 - 철맥 문지기",
                ["Record Core"] = "기록 코어",
                ["Camera Start - 320x180 Reference"] = "카메라 시작 - 320×180 기준",
                ["Checkpoint - BLOCKADE ENTRANCE"] = "체크포인트 - 봉쇄선 입구",
                ["Checkpoint - SUBWAY MAINTENANCE"] = "체크포인트 - 지하철 유지보수 구역",
                ["Checkpoint - REDEVELOPMENT ZONE"] = "체크포인트 - 재개발 구역",
                ["Checkpoint - POWER FACILITY"] = "체크포인트 - 전력 시설",
                ["Checkpoint - GATEKEEPER ANTECHAMBER"] = "체크포인트 - 문지기 전실",
                ["Tutorial 01 - Movement"] = "튜토리얼 01 - 이동",
                ["Tutorial 02 - Aim and Throw"] = "튜토리얼 02 - 조준과 투척",
                ["Tutorial 03 - Recall"] = "튜토리얼 03 - 회수",
                ["Tutorial 04 - Magnetic Climb"] = "튜토리얼 04 - 자성 등반",
                ["Tutorial 05 - Fold Left"] = "튜토리얼 05 - 왼쪽 꺾기",
                ["Tutorial 06 - Preserve Momentum"] = "튜토리얼 06 - 관성 유지",
                ["Tutorial 07 - Crane Drop"] = "튜토리얼 07 - 크레인 낙하",
                ["Tutorial 08 - Magnetic Strike"] = "튜토리얼 08 - 자성 타격",
                ["Tutorial 09 - Final Hook"] = "튜토리얼 09 - 마지막 고리",
                ["A / D MOVE    SPACE JUMP / DOUBLE JUMP    SHIFT DASH"] =
                    "A/D 키 이동    스페이스 키 점프/2단 점프    시프트 키 대시",
                ["AIM WITH MOUSE - RIGHT CLICK the RED metal switch"] =
                    "마우스로 조준 - 빨간 금속 스위치를 우클릭하세요",
                ["R recalls the spear from every non-held state"] =
                    "창을 들고 있지 않을 때는 언제든 R 키로 회수할 수 있습니다",
                ["Aim high on BLUE metal, throw, then hold Q to climb"] =
                    "높은 파란 금속을 조준해 던진 뒤 Q 키를 길게 눌러 올라가세요",
                ["The route folds LEFT above you - chain the next anchor"] =
                    "경로는 위쪽에서 왼쪽으로 꺾입니다 - 다음 고정점으로 연계하세요",
                ["Keep release momentum: RIGHT climb, LEFT return, RIGHT exit"] =
                    "해제 관성을 유지하세요: 오른쪽 상승, 왼쪽 복귀, 오른쪽 탈출",
                ["Long drop: anchor the crane hook, pull, then steer onto the low deck"] =
                    "긴 낙하: 크레인 고리에 창을 고정해 당긴 뒤 아래쪽 발판으로 방향을 잡으세요",
                ["LEFT CLICK while pulling = magnetic strike without losing speed"] =
                    "끌어당기는 동안 좌클릭하면 속도를 잃지 않고 자성 타격을 합니다",
                ["Climb back LEFT, then use the final hook to descend into the arena"] =
                    "왼쪽으로 다시 올라간 뒤 마지막 고리를 이용해 투기장으로 내려가세요",
                ["BLOCKADE ENTRANCE"] = "봉쇄선 입구",
                ["SUBWAY MAINTENANCE"] = "지하철 유지보수 구역",
                ["REDEVELOPMENT ZONE"] = "재개발 구역",
                ["POWER FACILITY"] = "전력 시설",
                ["GATEKEEPER ANTECHAMBER"] = "문지기 전실",
                ["Moving Magnetic Plate"] = "이동 자성판",
                ["Locked Metal Door"] = "잠긴 금속문",
                ["Door Magnetic Switch"] = "문 자성 스위치",
                ["LOCKED_METAL_DOOR와 연결 (move_speed 미사용)"] =
                    "잠긴 금속문과 연결 (이동 속도 값 미사용)",
                ["자성 스위치가 여는 문 (move_speed 미사용)"] =
                    "자성 스위치가 여는 문 (이동 속도 값 미사용)",

                ["Global Fall Recovery"] = "전역 낙하 복귀 구역",
                ["Subway Switchback Void"] = "지하철 꺾임 낙하 구역",
                ["Redevelopment Shaft Void"] = "재개발 수직 통로 낙하 구역",
                ["Power Zigzag Void"] = "전력 시설 지그재그 낙하 구역",
                ["Mandatory Magnetic Gap"] = "필수 자성 틈새",
                ["Boss Arena Floor"] = "보스 투기장 바닥",
                ["Entrance Floor"] = "입구 바닥",
                ["Subway Shaft Intake"] = "지하철 수직 통로 입구",
                ["Entrance Gap"] = "입구 틈새",
                ["Subway Right Landing"] = "지하철 오른쪽 착지대",
                ["Construction Combat Balcony"] = "공사 구역 전투 발코니",
                ["Transformer Combat Balcony"] = "변전 설비 전투 발코니",
                ["Subway Magnetic Lift Wall"] = "지하철 자성 상승 벽",
                ["Transformer High Return"] = "변전 설비 상부 복귀로",
                ["Facility Magnetic Climb Rail"] = "시설 자성 등반 레일",
                ["Construction High Return"] = "공사 구역 상부 복귀로",
                ["Construction Magnetic Lift Wall"] = "공사 구역 자성 상승 벽",
                ["Crane High Catwalk"] = "크레인 상부 통로",
                ["Power Facility Landing"] = "전력 시설 착지대",
                ["Redevelopment Entry Deck"] = "재개발 구역 진입 발판",
                ["Subway High Return"] = "지하철 상부 복귀로",
                ["Gatekeeper Antechamber Ledge"] = "문지기 전실 발판",
                ["Boss Right Rail"] = "보스 구역 오른쪽 레일",
                ["Crane Beam Anchor"] = "크레인 보 고정점",
                ["Boss Left Rail"] = "보스 구역 왼쪽 레일",
                ["Subway Return Ceiling"] = "지하철 복귀 구간 천장",
                ["Construction Counterweight"] = "공사 구역 균형추",
                ["Transformer Crown Anchor"] = "변전 설비 상단 고정점",
                ["Mandatory Crane Hook"] = "필수 크레인 고리",
                ["Power Exit Hook"] = "전력 시설 출구 고리",
                ["Subway Exit Hook"] = "지하철 출구 고리"
            };

        private static readonly IReadOnlyDictionary<string, string> WorkbookToInternalText =
            BuildReverseLookup(InternalToWorkbookText, false);

        private static readonly Regex FeatureIdPattern = new(
            "^FEATURE_(0[1-4])$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private static bool syncInProgress;
        private static double nextPollTime;
        private static double suppressAutomaticSyncUntil;
        private static bool pendingWorkbookImport;
        private static bool pendingVisualExport;
        private static double workbookImportDue;
        private static double visualExportDue;
        private static string observedWorkbookStamp;
        private static string observedVisualHash;
        private static bool conflictWasReported;

        static PrototypeGameDbPipeline()
        {
            EditorApplication.update += PollForSavedChanges;
            EditorApplication.delayCall += PrimeAutomaticSyncState;
            Menu.SetChecked(AutoSyncMenuPath, AutomaticSyncEnabled);
        }

        private static string WorkbookAbsolutePath => Path.GetFullPath(
            Path.Combine(Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty,
                WorkbookProjectPath));

        private static bool AutomaticSyncEnabled
        {
            get => EditorPrefs.GetBool(AutoSyncEditorPreference, true);
            set
            {
                EditorPrefs.SetBool(AutoSyncEditorPreference, value);
                Menu.SetChecked(AutoSyncMenuPath, value);
            }
        }

        [MenuItem("Tools/Magnetic Spear/Game DB/Import Excel To Unity", priority = 200)]
        private static void ImportFromMenu()
        {
            var result = ImportWorkbook();
            Debug.Log($"[MAGNETIC SPEAR DB] Excel imported: {JsonUtility.ToJson(result)}");
        }

        [MenuItem("Tools/Magnetic Spear/Game DB/Export Unity To Excel", priority = 201)]
        private static void ExportFromMenu()
        {
            var result = ExportWorkbook();
            Debug.Log($"[MAGNETIC SPEAR DB] Unity Tilemap exported: {JsonUtility.ToJson(result)}");
        }

        [MenuItem("Tools/Magnetic Spear/Game DB/Validate Excel Workbook", priority = 202)]
        private static void ValidateFromMenu()
        {
            var result = ValidateWorkbook();
            Debug.Log($"[MAGNETIC SPEAR DB] Excel validation passed: {JsonUtility.ToJson(result)}");
        }

        [MenuItem("Tools/Magnetic Spear/Game DB/Open Excel Workbook", priority = 203)]
        private static void OpenFromMenu()
        {
            OpenWorkbook();
        }

        [MenuItem(AutoSyncMenuPath, priority = 220)]
        private static void ToggleAutomaticSync()
        {
            var enabling = !AutomaticSyncEnabled;
            AutomaticSyncEnabled = enabling;
            conflictWasReported = false;
            if (enabling && (pendingWorkbookImport || pendingVisualExport))
            {
                var now = EditorApplication.timeSinceStartup;
                nextPollTime = now + PollIntervalSeconds;
                if (pendingWorkbookImport) workbookImportDue = now + DebounceSeconds;
                if (pendingVisualExport) visualExportDue = now + DebounceSeconds;
            }
            else
            {
                pendingWorkbookImport = false;
                pendingVisualExport = false;
                PrimeAutomaticSyncState();
            }

            Debug.Log($"[MAGNETIC SPEAR DB] Automatic save sync " +
                      $"{(AutomaticSyncEnabled ? "enabled" : "disabled")}.");
        }

        [MenuItem(AutoSyncMenuPath, true)]
        private static bool ValidateAutomaticSyncMenu()
        {
            Menu.SetChecked(AutoSyncMenuPath, AutomaticSyncEnabled);
            return true;
        }

        [CliCommand("prototype_game_db_import",
            "Import the XLSX game database, gameplay settings, current stage Tilemaps, and background.",
            Tags = new[] { "assets", "scene", "tiles", "database" })]
        public static object ImportFromCommandLine()
        {
            return ImportWorkbook();
        }

        [CliCommand("prototype_game_db_export",
            "Export current Tilemap, stage, gameplay database, camera, spawn, object, and background edits to XLSX.",
            Tags = new[] { "assets", "scene", "tiles", "database" })]
        public static object ExportFromCommandLine()
        {
            return ExportWorkbook();
        }

        [CliCommand("prototype_game_db_validate",
            "Parse and validate all fourteen editable data sheets and _Meta in the XLSX game database.",
            Tags = new[] { "tests", "database" })]
        public static object ValidateFromCommandLine()
        {
            return ValidateWorkbook();
        }

        [CliCommand("prototype_game_db_spawn_dialogues_selftest",
            "Verify Scene spawn dialogue creation in an isolated preview Scene without saving data.",
            Tags = new[] { "tests", "database", "scene" })]
        public static object ValidateSpawnDialoguesFromCommandLine()
        {
            RequireEditMode("validate Scene spawn dialogues");
            const string testStageId = "DIALOGUE_SELFTEST_STAGE";
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("Dialogue Export Self-test");
                SceneManager.MoveGameObjectToScene(root, scene);
                var authoring = root.AddComponent<PrototypeWorldAuthoring>();
                authoring.ConfigureStage(testStageId, PrototypeBackgroundTheme.None);
                var model = new WorkbookModel();

                PrototypeSpawnDefinition AddSpawn(string id, string name, PrototypeSpawnKind kind,
                    string text, bool enabled = true)
                {
                    var gameObject = new GameObject(name);
                    SceneManager.MoveGameObjectToScene(gameObject, scene);
                    gameObject.transform.SetParent(root.transform, false);
                    var marker = gameObject.AddComponent<PrototypeSpawnAuthoring>();
                    marker.Configure(kind, Vector2.zero, Vector2.one,
                        EnemyArchetype.IronShardSwarm, text, id);
                    gameObject.SetActive(enabled);
                    var definition = new PrototypeSpawnDefinition();
                    definition.Configure(testStageId, id, name, kind, Vector2.zero, Vector2.one,
                        EnemyArchetype.IronShardSwarm, text, enabled, string.Empty);
                    model.Spawns.Add(definition);
                    return definition;
                }

                void Require(bool passed, string message)
                {
                    if (!passed)
                    {
                        throw new InvalidOperationException("Spawn dialogue self-test: " + message);
                    }
                }

                var checkpoint = AddSpawn("NEW_CHECKPOINT", "새 체크포인트",
                    PrototypeSpawnKind.Checkpoint, "새 체크포인트 안내");
                var tutorial = AddSpawn("NEW_TUTORIAL", "새 튜토리얼",
                    PrototypeSpawnKind.Tutorial, "새 튜토리얼 안내");
                var disabled = AddSpawn("DISABLED_TUTORIAL", "비활성 튜토리얼",
                    PrototypeSpawnKind.Tutorial, "나중에 활성화할 안내", false);
                var blank = AddSpawn("BLANK_CHECKPOINT", "빈 문구의 체크포인트",
                    PrototypeSpawnKind.Checkpoint, string.Empty);
                AddSpawn("EXISTING_STAGE", "기존 스테이지 안내",
                    PrototypeSpawnKind.Tutorial, "Scene의 별도 문구");
                AddSpawn("EXISTING_GLOBAL", "기존 공통 안내",
                    PrototypeSpawnKind.Checkpoint, "Scene의 다른 문구");

                var existingStage = new PrototypeDialogueDefinition();
                existingStage.Configure("EXISTING_STAGE", testStageId, "명시적으로 편집한 이름",
                    PrototypeDialogueCategory.System, "명시적으로 편집한 대사", 17.25f, false,
                    "보존할 스테이지 메모");
                var existingGlobal = new PrototypeDialogueDefinition();
                existingGlobal.Configure("EXISTING_GLOBAL", string.Empty, "공통 안내",
                    PrototypeDialogueCategory.Hud, "보존할 공통 문구", 8.5f, true, "보존할 공통 메모");
                model.Dialogues.Add(existingStage);
                model.Dialogues.Add(existingGlobal);
                var existingStageSnapshot = JsonUtility.ToJson(existingStage);
                var existingGlobalSnapshot = JsonUtility.ToJson(existingGlobal);
                authoring.RefreshChildren();

                EnsureSceneSpawnDialogues(model, authoring, testStageId);

                var checkpointDialogue = model.Dialogues.Single(item => item.DialogueId == checkpoint.SpawnId);
                var tutorialDialogue = model.Dialogues.Single(item => item.DialogueId == tutorial.SpawnId);
                Require(checkpointDialogue.StageId == testStageId && checkpointDialogue.Text == checkpoint.Text &&
                        checkpointDialogue.Category == PrototypeDialogueCategory.Checkpoint &&
                        checkpointDialogue.Duration == 2.5f && checkpointDialogue.Enabled,
                    "fresh checkpoint did not receive its stage-scoped text and defaults.");
                Require(tutorialDialogue.StageId == testStageId && tutorialDialogue.Text == tutorial.Text &&
                        tutorialDialogue.Category == PrototypeDialogueCategory.Tutorial &&
                        tutorialDialogue.Duration == 6f && tutorialDialogue.Enabled,
                    "fresh tutorial did not receive its stage-scoped text and defaults.");
                Require(!disabled.Enabled && model.Dialogues.Count(item => item.DialogueId == disabled.SpawnId) == 1,
                    "a disabled marker must still have a dialogue for the workbook reader.");
                Require(ReferenceEquals(model.Dialogues.Single(item => item.DialogueId == "EXISTING_STAGE"), existingStage) &&
                        JsonUtility.ToJson(existingStage) == existingStageSnapshot &&
                        ReferenceEquals(model.Dialogues.Single(item => item.DialogueId == "EXISTING_GLOBAL"), existingGlobal) &&
                        JsonUtility.ToJson(existingGlobal) == existingGlobalSnapshot,
                    "existing stage/global dialogue content or settings were replaced.");
                var blankMarker = authoring.Spawns.Single(item => item.SpawnId == blank.SpawnId);
                Require(blank.Text == blank.DisplayName && blankMarker.Text == blank.Text &&
                        model.Dialogues.Single(item => item.DialogueId == blank.SpawnId).Text == blank.Text,
                    "blank text fallback must agree in Scene, spawn record, and dialogue.");

                var firstRows = model.Dialogues.ToArray();
                EnsureSceneSpawnDialogues(model, authoring, testStageId);
                Require(model.Dialogues.Count == 6 && model.Dialogues.SequenceEqual(firstRows),
                    "repeated synthesis must not duplicate or replace dialogue rows.");

                return new
                {
                    passed = true,
                    previewSceneOnly = true,
                    savedData = false,
                    dialogues = model.Dialogues.Count,
                    checks = new[]
                    {
                        "fresh_checkpoint", "fresh_tutorial", "disabled_marker",
                        "existing_stage_and_global_settings", "blank_text_consistency", "idempotent"
                    }
                };
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [CliCommand("prototype_game_db_open",
            "Open the XLSX game database in the operating system's registered spreadsheet application.",
            Tags = new[] { "database" })]
        public static object OpenFromCommandLine()
        {
            return OpenWorkbook();
        }

        private static object ImportWorkbook()
        {
            return RunSynchronized(() =>
            {
                RequireEditMode("import the Excel game database");
                var model = ReadAndValidateWorkbook();
                var stage = RequireCurrentStage(model);
                var maps = GetOrPrepareSurfaceMaps(stage.ScenePath, stage.CellSize);
                var authoring = RequireSceneAuthoring(maps.Scene);
                var stageId = model.StageId;
                var background = model.Backgrounds.First(item =>
                    EqualsId(item.StageId, stageId));
                var bakeRequiresAbort = false;
                try
                {
                    authoring.ConfigureStage(stageId, background.Theme);
                    EditorUtility.SetDirty(authoring);

                    ApplySceneSpawns(model, authoring, stage);
                    ApplyStageObjects(model, authoring, stage);
                    ApplyStageSettings(stage, maps, authoring);
                    var database = CreateOrUpdateDatabaseAsset(model);
                    ApplyBackgroundCatalog(database);
                    var bake = BakeCurrentStage(model, maps, stageId);
                    bakeRequiresAbort = true;
                    ApplyBackground(model, maps.Scene, authoring, background);
                    var removedPreviews = RemoveTemporaryAuthoringRenderers(authoring);
                    ValidatePlayerPreviewPreserved(authoring);
                    CompleteStageBake(model, maps, stageId, bake);
                    bakeRequiresAbort = false;

                    AssetDatabase.SaveAssets();
                    EditorSceneManager.MarkSceneDirty(maps.Scene);
                    if (!EditorSceneManager.SaveScene(maps.Scene, stage.ScenePath))
                    {
                        throw new InvalidOperationException(
                            $"Could not save imported game database scene: {stage.ScenePath}");
                    }

                    return new ImportResult
                    {
                        workbook = WorkbookAbsolutePath,
                        database = AssetDatabase.GetAssetPath(database),
                        stage = stageId,
                        revision = model.Revision,
                        hash = model.ContentHash,
                        surfaces = model.Surfaces.Count,
                        stages = model.Stages.Count,
                        tileAssets = model.TileAssets.Count,
                        backgroundThemes = model.BackgroundThemes.Count,
                        backgrounds = model.Backgrounds.Count,
                        spawns = model.Spawns.Count,
                        stageObjects = model.StageObjects.Count,
                        playerMovements = model.PlayerMovements.Count,
                        playerCombats = model.PlayerCombats.Count,
                        enemyStats = model.EnemyStats.Count,
                        items = model.Items.Count,
                        dialogues = model.Dialogues.Count,
                        sounds = model.Sounds.Count,
                        placements = model.TilePlacements.Count,
                        stagePlacements = bake.SourceCellCount,
                        visualCells = bake.VisualCellCount,
                        gameplayCells = bake.GameplayCellCount,
                        removedTemporaryRenderers = removedPreviews,
                        authoritative = maps.SurfaceSet.RuntimeAuthoritative
                    };
                }
                catch
                {
                    if (bakeRequiresAbort)
                    {
                        AbortStageBake(model, maps, stageId);
                    }
                    throw;
                }
            }, completesSynchronization: true);
        }

        private static object ExportWorkbook()
        {
            return RunSynchronized(() =>
            {
                RequireEditMode("export the Unity Tilemap");
                var model = ReadAndValidateWorkbook();
                var existingStage = RequireCurrentStage(model);
                var maps = GetOrPrepareSurfaceMaps(existingStage.ScenePath, existingStage.CellSize);
                var authoring = RequireSceneAuthoring(maps.Scene);
                var stageId = authoring.StageId;
                var bakeRequiresAbort = false;
                var persistentUnityStateReady = false;
                try
                {
                    model.StageId = stageId;
                    model.TilePlacements = MergeVisualTilemapIntoPlacements(model, maps, stageId);
                    model.Backgrounds = MergeSceneBackgroundIntoDefinitions(model.Backgrounds, authoring, stageId);
                    model.Stages = MergeSceneStageIntoDefinitions(model.Stages, authoring, stageId);
                    model.Spawns = MergeSceneSpawnsIntoDefinitions(model.Spawns, authoring, stageId);
                    model.StageObjects = MergeSceneObjectsIntoDefinitions(model.StageObjects, authoring, stageId);
                    MergeUnityGameplayData(model, LoadDatabaseAsset());
                    EnsureSceneSpawnDialogues(model, authoring, stageId);
                    var stage = RequireCurrentStage(model);
                    model.Revision = Math.Max(model.Revision, LoadDatabaseAsset()?.Revision ?? 0) + 1;
                    model.Meta["schema_version"] = model.SchemaVersion.ToString(CultureInfo.InvariantCulture);
                    model.Meta["stage_id"] = stageId;
                    model.Meta["cell_size"] = stage.CellSize.ToString(
                        "R", CultureInfo.InvariantCulture);
                    model.Meta["revision"] = model.Revision.ToString(CultureInfo.InvariantCulture);
                    model.Meta["last_writer"] = "UNITY";
                    model.Meta["last_sync_utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                    model.Meta["coordinate_key"] = "stage_id+layer_id+x+y+z";
                    model.ContentHash = ComputeContentHash(model);
                    model.Meta["content_hash"] = model.ContentHash;
                    ValidateModel(model, true);

                    var database = CreateOrUpdateDatabaseAsset(model);
                    ApplyBackgroundCatalog(database);
                    var bake = BakeCurrentStage(model, maps, stageId);
                    bakeRequiresAbort = true;
                    var background = model.Backgrounds.First(item => EqualsId(item.StageId, stageId));
                    authoring.ConfigureStage(stageId, background.Theme);
                    EditorUtility.SetDirty(authoring);
                    ApplyStageSettings(stage, maps, authoring);
                    ApplyBackground(model, maps.Scene, authoring, background);
                    var removedPreviews = RemoveTemporaryAuthoringRenderers(authoring);
                    ValidatePlayerPreviewPreserved(authoring);
                    CompleteStageBake(model, maps, stageId, bake);
                    bakeRequiresAbort = false;

                    AssetDatabase.SaveAssets();
                    EditorSceneManager.MarkSceneDirty(maps.Scene);
                    if (!EditorSceneManager.SaveScene(maps.Scene, stage.ScenePath))
                    {
                        throw new InvalidOperationException(
                            $"Could not save exported game database scene: {stage.ScenePath}");
                    }

                    persistentUnityStateReady = true;
                    WriteWorkbookTables(model);

                    return new ExportResult
                    {
                        workbook = WorkbookAbsolutePath,
                        database = AssetDatabase.GetAssetPath(database),
                        stage = stageId,
                        revision = model.Revision,
                        hash = model.ContentHash,
                        stages = model.Stages.Count,
                        tileAssets = model.TileAssets.Count,
                        surfaces = model.Surfaces.Count,
                        backgroundThemes = model.BackgroundThemes.Count,
                        backgrounds = model.Backgrounds.Count,
                        spawns = model.Spawns.Count,
                        stageObjects = model.StageObjects.Count,
                        playerMovements = model.PlayerMovements.Count,
                        playerCombats = model.PlayerCombats.Count,
                        enemyStats = model.EnemyStats.Count,
                        items = model.Items.Count,
                        dialogues = model.Dialogues.Count,
                        sounds = model.Sounds.Count,
                        placements = model.TilePlacements.Count,
                        stagePlacements = bake.SourceCellCount,
                        visualCells = bake.VisualCellCount,
                        gameplayCells = bake.GameplayCellCount,
                        removedTemporaryRenderers = removedPreviews,
                        authoritative = maps.SurfaceSet.RuntimeAuthoritative
                    };
                }
                catch
                {
                    if (!persistentUnityStateReady && bakeRequiresAbort)
                    {
                        AbortStageBake(model, maps, stageId);
                    }
                    throw;
                }
            }, completesSynchronization: true);
        }

        private static object ValidateWorkbook()
        {
            return RunSynchronized(() =>
            {
                var model = ReadAndValidateWorkbook();
                var currentStagePlacements = model.TilePlacements.Count(item =>
                    item.Enabled && EqualsId(item.StageId, model.StageId));
                return new ValidationResult
                {
                    valid = true,
                    workbook = WorkbookAbsolutePath,
                    schemaVersion = model.SchemaVersion,
                    revision = model.Revision,
                    stage = model.StageId,
                    cellSize = model.CellSize,
                    surfaces = model.Surfaces.Count,
                    stages = model.Stages.Count,
                    tileAssets = model.TileAssets.Count,
                    placements = model.TilePlacements.Count,
                    currentStagePlacements = currentStagePlacements,
                    backgroundThemes = model.BackgroundThemes.Count,
                    backgrounds = model.Backgrounds.Count,
                    spawns = model.Spawns.Count,
                    stageObjects = model.StageObjects.Count,
                    playerMovements = model.PlayerMovements.Count,
                    playerCombats = model.PlayerCombats.Count,
                    enemyStats = model.EnemyStats.Count,
                    items = model.Items.Count,
                    dialogues = model.Dialogues.Count,
                    sounds = model.Sounds.Count,
                    hash = model.ContentHash
                };
            });
        }

        private static object OpenWorkbook()
        {
            return RunSynchronized(() =>
            {
                RequireWorkbookExists();
                var startInfo = new ProcessStartInfo
                {
                    FileName = WorkbookAbsolutePath,
                    UseShellExecute = true
                };
                Process.Start(startInfo)?.Dispose();
                return new OpenResult { opened = true, workbook = WorkbookAbsolutePath };
            });
        }

        private static T RunSynchronized<T>(Func<T> action, bool completesSynchronization = false)
        {
            if (syncInProgress)
            {
                throw new InvalidOperationException("A game-database synchronization is already running.");
            }

            syncInProgress = true;
            var completed = false;
            try
            {
                var result = action();
                completed = true;
                return result;
            }
            finally
            {
                try
                {
                    // Only a completed Import/Export has synchronized both sides.
                    // Failed I/O must retain its original direction so the poller can retry it.
                    if (completed && completesSynchronization)
                    {
                        var workbookStamp = ReadWorkbookStamp();
                        var visualHash = TryComputeLoadedVisualHash();
                        pendingWorkbookImport = false;
                        pendingVisualExport = false;
                        conflictWasReported = false;
                        suppressAutomaticSyncUntil = EditorApplication.timeSinceStartup +
                                                       InternalWriteSuppressionSeconds;
                        observedWorkbookStamp = workbookStamp;
                        observedVisualHash = visualHash;
                    }
                }
                finally
                {
                    syncInProgress = false;
                }
            }
        }

        private static WorkbookModel ReadAndValidateWorkbook()
        {
            RequireWorkbookExists();
            var tables = ReadWorkbookTables(out var localizedWorkbook);
            var stageRows = PrepareWorkbookRows(tables, localizedWorkbook,
                StageSheetName, "Stages", StageWorkbookHeaders, StageHeaders);
            var tileCatalogRows = PrepareWorkbookRows(tables, localizedWorkbook,
                TileCatalogSheetName, "TileCatalog", TileCatalogWorkbookHeaders, TileCatalogHeaders);
            var surfaceRows = PrepareWorkbookRows(tables, localizedWorkbook,
                SurfaceSheetName, "SurfaceTypes", SurfaceWorkbookHeaders, SurfaceHeaders);
            var placementRows = PrepareWorkbookRows(tables, localizedWorkbook,
                PlacementSheetName, "TilePlacements", PlacementWorkbookHeaders, PlacementHeaders);
            var backgroundThemeRows = PrepareWorkbookRows(tables, localizedWorkbook,
                BackgroundThemeSheetName, "BackgroundThemes", BackgroundThemeWorkbookHeaders,
                BackgroundThemeHeaders);
            var backgroundRows = PrepareWorkbookRows(tables, localizedWorkbook,
                BackgroundSheetName, "Backgrounds", BackgroundWorkbookHeaders, BackgroundHeaders);
            var spawnRows = PrepareWorkbookRows(tables, localizedWorkbook,
                SpawnSheetName, "StageSpawns", SpawnWorkbookHeaders, SpawnHeaders);
            var objectRows = PrepareWorkbookRows(tables, localizedWorkbook,
                StageObjectSheetName, "StageObjects", StageObjectWorkbookHeaders, StageObjectHeaders);
            var playerMovementRows = PrepareWorkbookRows(tables, localizedWorkbook,
                PlayerMovementSheetName, "PlayerMovement", PlayerMovementWorkbookHeaders, PlayerMovementHeaders);
            var playerCombatRows = PrepareWorkbookRows(tables, localizedWorkbook,
                PlayerCombatSheetName, "PlayerCombat", PlayerCombatWorkbookHeaders, PlayerCombatHeaders);
            var enemyStatRows = PrepareWorkbookRows(tables, localizedWorkbook,
                EnemyStatSheetName, "EnemyStats", EnemyStatWorkbookHeaders, EnemyStatHeaders);
            var itemRows = PrepareWorkbookRows(tables, localizedWorkbook,
                ItemSheetName, "Items", ItemWorkbookHeaders, ItemHeaders);
            var dialogueRows = PrepareWorkbookRows(tables, localizedWorkbook,
                DialogueSheetName, "Dialogues", DialogueWorkbookHeaders, DialogueHeaders);
            var soundRows = PrepareWorkbookRows(tables, localizedWorkbook,
                SoundSheetName, "Sounds", SoundWorkbookHeaders, SoundHeaders);
            var metaRows = PrepareWorkbookRows(tables, localizedWorkbook,
                MetaSheetName, "_Meta", MetaWorkbookHeaders, MetaHeaders);

            var meta = ParseMeta(metaRows);
            var model = new WorkbookModel
            {
                Meta = meta,
                SchemaVersion = ParseRequiredInt(meta, "schema_version", "_Meta"),
                Revision = ParseRequiredInt(meta, "revision", "_Meta"),
                StageId = GetRequired(meta, "stage_id", "_Meta"),
                CellSize = ParseRequiredFloat(meta, "cell_size", "_Meta"),
                Stages = ParseStages(stageRows),
                TileAssets = ParseTileAssets(tileCatalogRows),
                Surfaces = ParseSurfaces(surfaceRows),
                BackgroundThemes = ParseBackgroundThemes(backgroundThemeRows),
                Backgrounds = ParseBackgrounds(backgroundRows),
                StageObjects = ParseStageObjects(objectRows),
                PlayerMovements = ParsePlayerMovements(playerMovementRows),
                PlayerCombats = ParsePlayerCombats(playerCombatRows),
                EnemyStats = ParseEnemyStats(enemyStatRows),
                Items = ParseItems(itemRows),
                Dialogues = ParseDialogues(dialogueRows),
                Sounds = ParseSounds(soundRows)
            };
            model.Spawns = ParseSpawns(spawnRows, model.Dialogues);
            model.TilePlacements = ParsePlacements(placementRows, model.Surfaces);
            model.ContentHash = ComputeContentHash(model);
            ValidateModel(model, true);
            return model;
        }

        private static IReadOnlyDictionary<string,
                IReadOnlyList<IReadOnlyDictionary<string, string>>>
            ReadWorkbookTables(out bool localizedWorkbook)
        {
            try
            {
                var localized = PrototypeGameDbXlsx.ReadTables(WorkbookAbsolutePath, new[]
                {
                    StageSheetName, TileCatalogSheetName, SurfaceSheetName, PlacementSheetName,
                    BackgroundThemeSheetName, BackgroundSheetName, SpawnSheetName,
                    StageObjectSheetName, PlayerMovementSheetName, PlayerCombatSheetName,
                    EnemyStatSheetName, ItemSheetName, DialogueSheetName, SoundSheetName, MetaSheetName
                });
                localizedWorkbook = true;
                return localized;
            }
            catch (InvalidDataException exception) when (
                exception.Message.IndexOf($"'{StageSheetName}'", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Schema v2 workbooks created before the Korean display migration can
                // still be imported/validated. Normal exports target the Korean layout.
                localizedWorkbook = false;
                return PrototypeGameDbXlsx.ReadTables(WorkbookAbsolutePath, new[]
                {
                    "Stages", "TileCatalog", "SurfaceTypes", "TilePlacements", "BackgroundThemes",
                    "Backgrounds", "StageSpawns", "StageObjects", "PlayerMovement", "PlayerCombat",
                    "EnemyStats", "Items", "Dialogues", "Sounds", "_Meta"
                });
            }
        }

        private static IReadOnlyList<IReadOnlyDictionary<string, string>> PrepareWorkbookRows(
            IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>> tables,
            bool localizedWorkbook,
            string localizedSheetName,
            string canonicalSheetName,
            IReadOnlyList<string> localizedHeaders,
            IReadOnlyList<string> canonicalHeaders)
        {
            var sheetName = localizedWorkbook ? localizedSheetName : canonicalSheetName;
            var rows = tables[sheetName];
            if (!localizedWorkbook)
            {
                RequireHeaders(canonicalSheetName, rows, canonicalHeaders);
                return rows;
            }

            RequireHeaders(localizedSheetName, rows, localizedHeaders);
            if (localizedHeaders.Count != canonicalHeaders.Count)
            {
                throw new InvalidDataException(
                    $"Worksheet localization map for '{localizedSheetName}' is internally inconsistent.");
            }

            var results = new List<IReadOnlyDictionary<string, string>>(rows.Count);
            foreach (var row in rows)
            {
                var canonicalRow = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (var index = 0; index < canonicalHeaders.Count; index++)
                {
                    row.TryGetValue(localizedHeaders[index], out var value);
                    canonicalRow[canonicalHeaders[index]] = value ?? string.Empty;
                }

                foreach (var header in canonicalHeaders)
                {
                    var value = canonicalRow[header];
                    if (IsWorkbookBooleanColumn(header))
                    {
                        canonicalRow[header] = ToInternalBooleanLabel(value);
                    }
                    else if (IsWorkbookTokenColumn(header))
                    {
                        canonicalRow[header] = ToInternalToken(value);
                    }
                    else if (IsWorkbookHumanTextColumn(header))
                    {
                        canonicalRow[header] = ToInternalHumanText(value);
                    }
                }

                if (canonicalRow.TryGetValue("key", out var metaKey))
                {
                    var internalMetaKey = ToInternalMetaKey(metaKey);
                    canonicalRow["key"] = internalMetaKey;
                    if (canonicalRow.TryGetValue("value", out var metaValue))
                    {
                        canonicalRow["value"] = ToInternalMetaValue(internalMetaKey, metaValue);
                    }
                }

                results.Add(canonicalRow);
            }

            return results;
        }

        private static List<PrototypeStageDefinition> ParseStages(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
        {
            var results = new List<PrototypeStageDefinition>(rows.Count);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var stageId = NormalizeId(GetRequired(row, "stage_id", $"Stages row {rowNumber}"));
                if (!ids.Add(stageId))
                {
                    throw new InvalidDataException($"Stages row {rowNumber}: duplicate stage_id '{stageId}'.");
                }

                var cellSize = ParseRequiredFloat(row, "cell_size", "Stages", rowNumber);
                var cameraMinX = ParseRequiredFloat(row, "camera_min_x", "Stages", rowNumber);
                var cameraMaxX = ParseRequiredFloat(row, "camera_max_x", "Stages", rowNumber);
                var cameraMinY = ParseRequiredFloat(row, "camera_min_y", "Stages", rowNumber);
                var cameraMaxY = ParseRequiredFloat(row, "camera_max_y", "Stages", rowNumber);
                if (cellSize <= 0f || cameraMinX >= cameraMaxX || cameraMinY >= cameraMaxY)
                {
                    throw new InvalidDataException(
                        $"Stages row {rowNumber}: cell_size must be positive and camera min values must be below max values.");
                }

                var stage = new PrototypeStageDefinition();
                stage.Configure(
                    stageId,
                    GetRequired(row, "display_name", $"Stages row {rowNumber}"),
                    NormalizeAssetPath(GetRequired(row, "scene_path", $"Stages row {rowNumber}")),
                    ParseRequiredBool(row, "enabled", "Stages", rowNumber),
                    cellSize,
                    NormalizeId(GetRequired(row, "default_surface_id", $"Stages row {rowNumber}")),
                    NormalizeId(GetRequired(row, "default_layer_id", $"Stages row {rowNumber}")),
                    NormalizeId(GetRequired(row, "tile_theme_id", $"Stages row {rowNumber}")),
                    ParsePositiveInt(row, "internal_width", "Stages", rowNumber),
                    ParsePositiveInt(row, "internal_height", "Stages", rowNumber),
                    ParsePositiveInt(row, "output_width", "Stages", rowNumber),
                    ParsePositiveInt(row, "output_height", "Stages", rowNumber),
                    ParsePositiveFloat(row, "camera_ortho_size", "Stages", rowNumber),
                    cameraMinX, cameraMaxX, cameraMinY, cameraMaxY,
                    GetOptional(row, "notes"));
                results.Add(stage);
            }

            return results;
        }

        private static List<PrototypeTileAssetDefinition> ParseTileAssets(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
        {
            var results = new List<PrototypeTileAssetDefinition>(rows.Count);
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var themeId = NormalizeId(GetRequired(row, "tile_theme_id", $"TileCatalog row {rowNumber}"));
                var tileId = NormalizeVisualId(GetRequired(row, "tile_id", $"TileCatalog row {rowNumber}"));
                ValidateVisualDirective(tileId, $"TileCatalog row {rowNumber}");
                if (tileId == "NONE")
                {
                    throw new InvalidDataException($"TileCatalog row {rowNumber}: NONE is a blank directive, not an asset.");
                }

                var definition = new PrototypeTileAssetDefinition();
                definition.Configure(themeId, tileId,
                    GetRequired(row, "display_name", $"TileCatalog row {rowNumber}"),
                    NormalizeAssetPath(GetRequired(row, "asset_path", $"TileCatalog row {rowNumber}")),
                    ParseRequiredBool(row, "enabled", "TileCatalog", rowNumber),
                    GetOptional(row, "notes"));
                if (!keys.Add(definition.StableKey))
                {
                    throw new InvalidDataException(
                        $"TileCatalog row {rowNumber}: duplicate key '{definition.StableKey}'.");
                }

                results.Add(definition);
            }

            return results;
        }

        private static List<PrototypeBackgroundThemeDefinition> ParseBackgroundThemes(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
        {
            var results = new List<PrototypeBackgroundThemeDefinition>(rows.Count);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var themes = new HashSet<PrototypeBackgroundTheme>();
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var themeId = NormalizeId(GetRequired(row, "theme_id", $"BackgroundThemes row {rowNumber}"));
                var theme = ParseBackgroundTheme(themeId, rowNumber, "BackgroundThemes");
                if (!ids.Add(themeId) || !themes.Add(theme))
                {
                    throw new InvalidDataException(
                        $"BackgroundThemes row {rowNumber}: duplicate theme '{themeId}'.");
                }

                var definition = new PrototypeBackgroundThemeDefinition();
                definition.Configure(
                    theme,
                    themeId,
                    GetRequired(row, "display_name", $"BackgroundThemes row {rowNumber}"),
                    NormalizeAssetPath(GetRequired(row, "far_asset_path", $"BackgroundThemes row {rowNumber}")),
                    NormalizeAssetPath(GetRequired(row, "mid_asset_path", $"BackgroundThemes row {rowNumber}")),
                    NormalizeAssetPath(GetRequired(row, "near_asset_path", $"BackgroundThemes row {rowNumber}")),
                    ParsePositiveFloat(row, "target_width", "BackgroundThemes", rowNumber),
                    ParseRequiredInt(row, "far_sort_order", "BackgroundThemes", rowNumber),
                    ParseRequiredInt(row, "mid_sort_order", "BackgroundThemes", rowNumber),
                    ParseRequiredInt(row, "near_sort_order", "BackgroundThemes", rowNumber),
                    ParseRequiredBool(row, "enabled", "BackgroundThemes", rowNumber),
                    GetOptional(row, "notes"));
                results.Add(definition);
            }

            return results;
        }

        private static List<PrototypeSpawnDefinition> ParseSpawns(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows,
            IReadOnlyList<PrototypeDialogueDefinition> dialogues)
        {
            var results = new List<PrototypeSpawnDefinition>(rows.Count);
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var kind = ParseSpawnKind(GetRequired(row, "spawn_kind", $"StageSpawns row {rowNumber}"), rowNumber);
                var enemyType = ParseEnemyType(GetRequired(row, "enemy_type", $"StageSpawns row {rowNumber}"),
                    kind, rowNumber);
                var stageId = NormalizeId(GetRequired(row, "stage_id", $"StageSpawns row {rowNumber}"));
                var spawnId = NormalizeId(GetRequired(row, "spawn_id", $"StageSpawns row {rowNumber}"));
                var authoredText = GetOptional(row, "text");
                if (kind is PrototypeSpawnKind.Checkpoint or PrototypeSpawnKind.Tutorial)
                {
                    var dialogue = dialogues.FirstOrDefault(item =>
                        EqualsId(item.DialogueId, spawnId) &&
                        (string.IsNullOrWhiteSpace(item.StageId) || EqualsId(item.StageId, stageId)));
                    if (dialogue == null)
                    {
                        throw new InvalidDataException(
                            $"StageSpawns row {rowNumber}: {kind} requires a Dialogues row whose dialogue_id matches spawn_id '{spawnId}'.");
                    }

                    authoredText = dialogue.Text;
                }

                var definition = new PrototypeSpawnDefinition();
                definition.Configure(
                    stageId,
                    spawnId,
                    GetRequired(row, "display_name", $"StageSpawns row {rowNumber}"),
                    kind,
                    new Vector2(ParseRequiredFloat(row, "x", "StageSpawns", rowNumber),
                        ParseRequiredFloat(row, "y", "StageSpawns", rowNumber)),
                    new Vector2(ParsePositiveFloat(row, "area_width", "StageSpawns", rowNumber),
                        ParsePositiveFloat(row, "area_height", "StageSpawns", rowNumber)),
                    enemyType,
                    authoredText,
                    ParseRequiredBool(row, "enabled", "StageSpawns", rowNumber),
                    GetOptional(row, "notes"));
                if (!keys.Add(definition.StableKey))
                {
                    throw new InvalidDataException(
                        $"StageSpawns row {rowNumber}: duplicate key '{definition.StableKey}'.");
                }

                if ((kind == PrototypeSpawnKind.Checkpoint || kind == PrototypeSpawnKind.Tutorial) &&
                    string.IsNullOrWhiteSpace(definition.Text))
                {
                    throw new InvalidDataException(
                        $"StageSpawns row {rowNumber}: {kind} requires non-empty text.");
                }

                results.Add(definition);
            }

            return results;
        }

        private static List<PrototypeStageObjectDefinition> ParseStageObjects(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
        {
            var results = new List<PrototypeStageObjectDefinition>(rows.Count);
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var kind = ParseStageObjectKind(
                    GetRequired(row, "object_kind", $"StageObjects row {rowNumber}"), rowNumber);
                var colorText = GetRequired(row, "color_hex", $"StageObjects row {rowNumber}");
                if (!ColorUtility.TryParseHtmlString(colorText, out var color))
                {
                    throw new InvalidDataException(
                        $"StageObjects row {rowNumber}: color_hex '{colorText}' is invalid.");
                }

                var position = new Vector2(
                    ParseRequiredFloat(row, "x", "StageObjects", rowNumber),
                    ParseRequiredFloat(row, "y", "StageObjects", rowNumber));
                var target = new Vector2(
                    ParseOptionalFloat(row, "target_x", position.x, "StageObjects", rowNumber),
                    ParseOptionalFloat(row, "target_y", position.y, "StageObjects", rowNumber));
                var definition = new PrototypeStageObjectDefinition();
                definition.Configure(
                    NormalizeId(GetRequired(row, "stage_id", $"StageObjects row {rowNumber}")),
                    NormalizeId(GetRequired(row, "object_id", $"StageObjects row {rowNumber}")),
                    GetRequired(row, "display_name", $"StageObjects row {rowNumber}"),
                    kind,
                    position,
                    new Vector2(ParsePositiveFloat(row, "width", "StageObjects", rowNumber),
                        ParsePositiveFloat(row, "height", "StageObjects", rowNumber)),
                    ParseRequiredFloat(row, "rotation", "StageObjects", rowNumber),
                    color,
                    target,
                    NormalizeOptionalId(GetOptional(row, "linked_object_id")),
                    ParsePositiveFloat(row, "move_speed", "StageObjects", rowNumber),
                    ParseRequiredBool(row, "pass_through_player", "StageObjects", rowNumber),
                    ParseRequiredBool(row, "enabled", "StageObjects", rowNumber),
                    GetOptional(row, "notes"));
                if (!keys.Add(definition.StableKey))
                {
                    throw new InvalidDataException(
                        $"StageObjects row {rowNumber}: duplicate key '{definition.StableKey}'.");
                }

                results.Add(definition);
            }

            return results;
        }

        private static List<PrototypeSurfaceDefinition> ParseSurfaces(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
        {
            var results = new List<PrototypeSurfaceDefinition>(rows.Count);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var id = NormalizeId(GetRequired(row, "surface_id", $"SurfaceTypes row {rowNumber}"));
                if (!ids.Add(id))
                {
                    throw new InvalidDataException($"SurfaceTypes row {rowNumber}: duplicate surface_id '{id}'.");
                }

                var roleText = GetRequired(row, "terrain_role", $"SurfaceTypes row {rowNumber}");
                if (!Enum.TryParse(roleText, true, out PrototypeTerrainRole role))
                {
                    throw new InvalidDataException(
                        $"SurfaceTypes row {rowNumber}: unknown terrain_role '{roleText}'.");
                }

                var definition = new PrototypeSurfaceDefinition();
                definition.Configure(
                    id,
                    GetRequired(row, "display_name", $"SurfaceTypes row {rowNumber}"),
                    role,
                    ParseRequiredBool(row, "player_collision", "SurfaceTypes", rowNumber),
                    ParseRequiredBool(row, "grounded", "SurfaceTypes", rowNumber),
                    ParseRequiredBool(row, "spear_anchor", "SurfaceTypes", rowNumber),
                    ParseRequiredBool(row, "is_trigger", "SurfaceTypes", rowNumber),
                    ParseRequiredBool(row, "hazard", "SurfaceTypes", rowNumber),
                    NormalizeVisualId(GetRequired(row, "visual_tile_id", $"SurfaceTypes row {rowNumber}")),
                    GetOptional(row, "notes"));
                ValidateSurface(definition, rowNumber);
                results.Add(definition);
            }

            return results;
        }

        private static List<PrototypeTilePlacementRecord> ParsePlacements(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows,
            IReadOnlyList<PrototypeSurfaceDefinition> surfaces)
        {
            var surfaceById = surfaces.ToDictionary(item => item.SurfaceId,
                StringComparer.OrdinalIgnoreCase);
            var results = new List<PrototypeTilePlacementRecord>(rows.Count);
            var stableKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var physicalCells = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var stageId = NormalizeId(GetRequired(row, "stage_id", $"TilePlacements row {rowNumber}"));
                var layerId = NormalizeId(GetRequired(row, "layer_id", $"TilePlacements row {rowNumber}"));

                var cell = new Vector3Int(
                    ParseRequiredInt(row, "x", "TilePlacements", rowNumber),
                    ParseRequiredInt(row, "y", "TilePlacements", rowNumber),
                    ParseRequiredInt(row, "z", "TilePlacements", rowNumber));
                if (cell.z != 0)
                {
                    throw new InvalidDataException(
                        $"TilePlacements row {rowNumber}: z must be 0 for a 2D Tilemap.");
                }

                if (Math.Abs(cell.x) > 8192 || Math.Abs(cell.y) > 8192)
                {
                    throw new InvalidDataException(
                        $"TilePlacements row {rowNumber}: cell {cell} exceeds the supported authoring range.");
                }

                var surfaceId = NormalizeId(GetRequired(row, "surface_id",
                    $"TilePlacements row {rowNumber}"));
                if (!surfaceById.TryGetValue(surfaceId, out var surface))
                {
                    throw new InvalidDataException(
                        $"TilePlacements row {rowNumber}: unknown surface_id '{surfaceId}'.");
                }

                var rotation = ParseRequiredInt(row, "rotation", "TilePlacements", rowNumber);
                if (rotation % 90 != 0)
                {
                    throw new InvalidDataException(
                        $"TilePlacements row {rowNumber}: rotation must be a multiple of 90 degrees.");
                }

                var tileId = NormalizeVisualId(GetRequired(row, "tile_id",
                    $"TilePlacements row {rowNumber}"));
                ValidateVisualDirective(tileId, $"TilePlacements row {rowNumber}");
                ValidateVisualDirective(surface.VisualTileId, $"Surface '{surfaceId}'");

                var placement = new PrototypeTilePlacementRecord();
                placement.Configure(
                    stageId,
                    layerId,
                    cell,
                    tileId,
                    surfaceId,
                    rotation,
                    ParseRequiredBool(row, "flip_x", "TilePlacements", rowNumber),
                    ParseRequiredBool(row, "enabled", "TilePlacements", rowNumber),
                    GetOptional(row, "source_name"),
                    GetOptional(row, "notes"));

                if (!stableKeys.Add(placement.StableKey))
                {
                    throw new InvalidDataException(
                        $"TilePlacements row {rowNumber}: duplicate placement key '{placement.StableKey}'.");
                }

                if (placement.Enabled)
                {
                    var physicalKey = $"{stageId}|{cell.x}|{cell.y}|{cell.z}";
                    if (!physicalCells.Add(physicalKey))
                    {
                        throw new InvalidDataException(
                            $"TilePlacements row {rowNumber}: more than one enabled record occupies cell {cell} in stage '{stageId}'.");
                    }
                }

                results.Add(placement);
            }

            return results;
        }

        private static List<PrototypeStageBackgroundDefinition> ParseBackgrounds(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
        {
            var results = new List<PrototypeStageBackgroundDefinition>(rows.Count);
            var stageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var stageId = NormalizeId(GetRequired(row, "stage_id", $"Backgrounds row {rowNumber}"));
                if (!stageIds.Add(stageId))
                {
                    throw new InvalidDataException(
                        $"Backgrounds row {rowNumber}: duplicate stage_id '{stageId}'.");
                }

                var theme = ParseBackgroundTheme(
                    GetRequired(row, "theme_id", $"Backgrounds row {rowNumber}"), rowNumber);
                var tintText = GetRequired(row, "tint_hex", $"Backgrounds row {rowNumber}");
                if (!ColorUtility.TryParseHtmlString(tintText, out var tint))
                {
                    throw new InvalidDataException(
                        $"Backgrounds row {rowNumber}: tint_hex '{tintText}' is not a valid HTML color.");
                }

                var definition = new PrototypeStageBackgroundDefinition();
                definition.Configure(
                    stageId,
                    theme,
                    new Vector2(
                        ParseRequiredFloat(row, "anchor_offset_x", "Backgrounds", rowNumber),
                        ParseRequiredFloat(row, "anchor_offset_y", "Backgrounds", rowNumber)),
                    new Vector2(
                        ParseUnitFloat(row, "far_scroll_x", "Backgrounds", rowNumber),
                        ParseUnitFloat(row, "far_scroll_y", "Backgrounds", rowNumber)),
                    ParseUnitFloat(row, "far_alpha", "Backgrounds", rowNumber),
                    new Vector2(
                        ParseUnitFloat(row, "mid_scroll_x", "Backgrounds", rowNumber),
                        ParseUnitFloat(row, "mid_scroll_y", "Backgrounds", rowNumber)),
                    ParseUnitFloat(row, "mid_alpha", "Backgrounds", rowNumber),
                    new Vector2(
                        ParseUnitFloat(row, "near_scroll_x", "Backgrounds", rowNumber),
                        ParseUnitFloat(row, "near_scroll_y", "Backgrounds", rowNumber)),
                    ParseUnitFloat(row, "near_alpha", "Backgrounds", rowNumber),
                    tint,
                    GetOptional(row, "notes"));
                results.Add(definition);
            }

            return results;
        }

        private static List<PrototypePlayerMovementDefinition> ParsePlayerMovements(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
        {
            var results = new List<PrototypePlayerMovementDefinition>(rows.Count);
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var definition = new PrototypePlayerMovementDefinition();
                definition.Configure(
                    NormalizeId(GetRequired(row, "stage_id", $"PlayerMovement row {rowNumber}")),
                    NormalizeId(GetRequired(row, "profile_id", $"PlayerMovement row {rowNumber}")),
                    GetRequired(row, "display_name", $"PlayerMovement row {rowNumber}"),
                    ParsePositiveFloat(row, "run_speed", "PlayerMovement", rowNumber),
                    ParsePositiveFloat(row, "ground_acceleration_time", "PlayerMovement", rowNumber),
                    ParsePositiveFloat(row, "air_acceleration", "PlayerMovement", rowNumber),
                    ParsePositiveFloat(row, "jump_velocity", "PlayerMovement", rowNumber),
                    ParsePositiveFloat(row, "double_jump_velocity", "PlayerMovement", rowNumber),
                    ParseUnitFloat(row, "jump_release_multiplier", "PlayerMovement", rowNumber),
                    ParseNonNegativeFloat(row, "coyote_time", "PlayerMovement", rowNumber),
                    ParseNonNegativeFloat(row, "jump_buffer_time", "PlayerMovement", rowNumber),
                    ParsePositiveFloat(row, "dash_distance", "PlayerMovement", rowNumber),
                    ParsePositiveFloat(row, "dash_duration", "PlayerMovement", rowNumber),
                    ParseNonNegativeFloat(row, "dash_cooldown", "PlayerMovement", rowNumber),
                    ParsePositiveFloat(row, "gravity_scale", "PlayerMovement", rowNumber),
                    ParseNonNegativeFloat(row, "pull_gravity_scale", "PlayerMovement", rowNumber),
                    ParsePositiveFloat(row, "pull_speed", "PlayerMovement", rowNumber),
                    ParsePositiveFloat(row, "pull_acceleration", "PlayerMovement", rowNumber),
                    ParsePositiveFloat(row, "pull_turn_degrees", "PlayerMovement", rowNumber),
                    ParseUnitFloat(row, "pull_input_influence", "PlayerMovement", rowNumber),
                    ParsePositiveFloat(row, "arrival_radius", "PlayerMovement", rowNumber),
                    ParseNonNegativeFloat(row, "arrival_choice_window", "PlayerMovement", rowNumber),
                    ParseRequiredFloat(row, "ground_probe_offset_y", "PlayerMovement", rowNumber),
                    ParsePositiveFloat(row, "ground_probe_radius", "PlayerMovement", rowNumber),
                    ParseRequiredBool(row, "enabled", "PlayerMovement", rowNumber),
                    GetOptional(row, "notes"));
                if (!keys.Add(definition.StableKey))
                {
                    throw new InvalidDataException(
                        $"PlayerMovement row {rowNumber}: duplicate key '{definition.StableKey}'.");
                }

                results.Add(definition);
            }

            return results;
        }

        private static List<PrototypePlayerCombatDefinition> ParsePlayerCombats(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
        {
            var results = new List<PrototypePlayerCombatDefinition>(rows.Count);
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var definition = new PrototypePlayerCombatDefinition();
                definition.Configure(
                    NormalizeId(GetRequired(row, "stage_id", $"PlayerCombat row {rowNumber}")),
                    NormalizeId(GetRequired(row, "profile_id", $"PlayerCombat row {rowNumber}")),
                    GetRequired(row, "display_name", $"PlayerCombat row {rowNumber}"),
                    ParsePositiveInt(row, "max_health", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "invulnerability_time", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "respawn_invulnerability_time", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "hurt_knockback_x", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "hurt_knockback_y_min", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "attack_buffer_time", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "normal_damage", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "normal_radius", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "normal_hit_stop", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "normal_cooldown", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "charge_time", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "charged_damage", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "charged_radius", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "charged_hit_stop", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "charged_cooldown", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "charged_min_forward_speed", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "magnetic_damage", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "magnetic_radius", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "magnetic_hit_stop", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "magnetic_cooldown", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "catch_damage", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "catch_radius", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "catch_hit_stop", "PlayerCombat", rowNumber),
                    ParseRequiredFloat(row, "attack_center_x", "PlayerCombat", rowNumber),
                    ParseRequiredFloat(row, "attack_center_y", "PlayerCombat", rowNumber),
                    ParseRequiredFloat(row, "attack_aim_y_influence", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "throw_speed", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "maximum_range", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "throw_damage", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "return_speed", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "return_damage", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "return_timeout", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "offscreen_timeout", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "anchor_assist_radius", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "return_hit_radius", "PlayerCombat", rowNumber),
                    ParsePositiveFloat(row, "spear_catch_radius", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "collision_padding", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "anchor_shake_duration", "PlayerCombat", rowNumber),
                    ParseNonNegativeFloat(row, "anchor_shake_magnitude", "PlayerCombat", rowNumber),
                    ParseRequiredBool(row, "enabled", "PlayerCombat", rowNumber),
                    GetOptional(row, "notes"));
                if (!keys.Add(definition.StableKey))
                {
                    throw new InvalidDataException(
                        $"PlayerCombat row {rowNumber}: duplicate key '{definition.StableKey}'.");
                }

                results.Add(definition);
            }

            return results;
        }

        private static List<PrototypeEnemyStatDefinition> ParseEnemyStats(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
        {
            var results = new List<PrototypeEnemyStatDefinition>(rows.Count);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var id = NormalizeId(GetRequired(row, "enemy_id", $"EnemyStats row {rowNumber}"));
                if (!ids.Add(id))
                {
                    throw new InvalidDataException($"EnemyStats row {rowNumber}: duplicate enemy_id '{id}'.");
                }

                var kind = ParseEnemyKind(GetRequired(row, "enemy_kind", $"EnemyStats row {rowNumber}"), rowNumber);
                var phase2 = ParseUnitFloat(row, "phase_2_health_ratio", "EnemyStats", rowNumber);
                var phase3 = ParseUnitFloat(row, "phase_3_health_ratio", "EnemyStats", rowNumber);
                if (kind == PrototypeEnemyKind.Boss && phase3 >= phase2)
                {
                    throw new InvalidDataException(
                        $"EnemyStats row {rowNumber}: a boss requires phase_3_health_ratio below phase_2_health_ratio.");
                }

                var definition = new PrototypeEnemyStatDefinition();
                definition.Configure(
                    id,
                    GetRequired(row, "display_name", $"EnemyStats row {rowNumber}"),
                    kind,
                    ParsePositiveFloat(row, "max_health", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "move_speed", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "detection_range_x", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "detection_range_y", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "patrol_radius", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "attack_range", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "attack_windup", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "attack_recovery", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "initial_cooldown", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "attack_cooldown_phase_1", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "attack_cooldown_phase_2", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "attack_cooldown_phase_3", "EnemyStats", rowNumber),
                    ParsePositiveInt(row, "attack_damage", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "lunge_speed", "EnemyStats", rowNumber),
                    ParseRequiredFloat(row, "lunge_vertical_speed", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "move_acceleration", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "stop_acceleration", "EnemyStats", rowNumber),
                    ParseRequiredBool(row, "front_guard", "EnemyStats", rowNumber),
                    ParseRequiredBool(row, "can_anchor", "EnemyStats", rowNumber),
                    phase2,
                    phase3,
                    ParseNonNegativeFloat(row, "core_hit_radius", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "anchor_radius", "EnemyStats", rowNumber),
                    ParseNonNegativeFloat(row, "projectile_speed", "EnemyStats", rowNumber),
                    ParseRequiredBool(row, "enabled", "EnemyStats", rowNumber),
                    GetOptional(row, "notes"));
                results.Add(definition);
            }

            return results;
        }

        private static List<PrototypeItemDefinition> ParseItems(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
        {
            var results = new List<PrototypeItemDefinition>(rows.Count);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var id = NormalizeId(GetRequired(row, "item_id", $"Items row {rowNumber}"));
                if (!ids.Add(id))
                {
                    throw new InvalidDataException($"Items row {rowNumber}: duplicate item_id '{id}'.");
                }

                var definition = new PrototypeItemDefinition();
                definition.Configure(
                    id,
                    GetRequired(row, "display_name", $"Items row {rowNumber}"),
                    ParseItemKind(GetRequired(row, "item_kind", $"Items row {rowNumber}"), rowNumber),
                    ParsePositiveInt(row, "max_stack", "Items", rowNumber),
                    ParseNonNegativeFloat(row, "interaction_distance", "Items", rowNumber),
                    ParseInteractionKey(GetRequired(row, "interaction_key", $"Items row {rowNumber}"), rowNumber),
                    ParseRequiredBool(row, "auto_grant", "Items", rowNumber),
                    ParseRequiredBool(row, "enabled", "Items", rowNumber),
                    GetOptional(row, "notes"));
                results.Add(definition);
            }

            return results;
        }

        private static List<PrototypeDialogueDefinition> ParseDialogues(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
        {
            var results = new List<PrototypeDialogueDefinition>(rows.Count);
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var definition = new PrototypeDialogueDefinition();
                definition.Configure(
                    NormalizeId(GetRequired(row, "dialogue_id", $"Dialogues row {rowNumber}")),
                    NormalizeOptionalId(GetOptional(row, "stage_id")),
                    GetRequired(row, "display_name", $"Dialogues row {rowNumber}"),
                    ParseDialogueCategory(
                        GetRequired(row, "dialogue_category", $"Dialogues row {rowNumber}"), rowNumber),
                    GetRequired(row, "text", $"Dialogues row {rowNumber}", true),
                    ParseNonNegativeFloat(row, "duration", "Dialogues", rowNumber),
                    ParseRequiredBool(row, "enabled", "Dialogues", rowNumber),
                    GetOptional(row, "notes"));
                if (!keys.Add(definition.StableKey))
                {
                    throw new InvalidDataException(
                        $"Dialogues row {rowNumber}: duplicate key '{definition.StableKey}'.");
                }

                results.Add(definition);
            }

            return results;
        }

        private static List<PrototypeSoundDefinition> ParseSounds(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
        {
            var results = new List<PrototypeSoundDefinition>(rows.Count);
            var sounds = new HashSet<PrototypeSound>();
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var row = rows[index];
                var sound = ParseSound(GetRequired(row, "sound_id", $"Sounds row {rowNumber}"), rowNumber);
                if (!sounds.Add(sound))
                {
                    throw new InvalidDataException($"Sounds row {rowNumber}: duplicate sound_id '{sound}'.");
                }

                var sourceType = ParseSoundSourceType(
                    GetRequired(row, "source_type", $"Sounds row {rowNumber}"), rowNumber);
                var assetPath = NormalizeOptionalAssetPath(GetOptional(row, "clip_asset_path"));
                var clip = string.IsNullOrWhiteSpace(assetPath)
                    ? null
                    : AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
                if (sourceType == PrototypeSoundSourceType.AssetClip && clip == null)
                {
                    throw new InvalidDataException(
                        $"Sounds row {rowNumber}: ASSET_CLIP requires a valid AudioClip asset path; found '{assetPath}'.");
                }

                var frequency = ParsePositiveFloat(row, "tone_frequency_hz", "Sounds", rowNumber);
                var sweep = ParseRequiredFloat(row, "tone_sweep", "Sounds", rowNumber);
                var sampleRate = ParsePositiveInt(row, "tone_sample_rate", "Sounds", rowNumber);
                if (sampleRate < 8000 || sampleRate > 96000 || 1f + sweep <= 0f ||
                    frequency * Mathf.Max(1f, 1f + sweep) >= sampleRate * 0.5f)
                {
                    throw new InvalidDataException(
                        $"Sounds row {rowNumber}: synthesis frequency/sweep/sample rate exceeds the supported range.");
                }

                var definition = new PrototypeSoundDefinition();
                definition.Configure(
                    sound,
                    NormalizeId(GetRequired(row, "sound_id", $"Sounds row {rowNumber}")),
                    GetRequired(row, "display_name", $"Sounds row {rowNumber}"),
                    sourceType,
                    assetPath,
                    clip,
                    ParseUnitFloat(row, "volume", "Sounds", rowNumber),
                    ParseRangedFloat(row, "pitch", 0.01f, 3f, "Sounds", rowNumber),
                    ParseUnitFloat(row, "spatial_blend", "Sounds", rowNumber),
                    frequency,
                    sweep,
                    ParsePositiveFloat(row, "tone_duration_seconds", "Sounds", rowNumber),
                    ParseUnitFloat(row, "tone_amplitude", "Sounds", rowNumber),
                    ParsePositiveFloat(row, "tone_envelope_power", "Sounds", rowNumber),
                    sampleRate,
                    ParseRequiredBool(row, "enabled", "Sounds", rowNumber),
                    GetOptional(row, "notes"));
                results.Add(definition);
            }

            return results;
        }

        private static Dictionary<string, string> ParseMeta(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = index + 5;
                var key = GetRequired(rows[index], "key", $"_Meta row {rowNumber}").Trim();
                var value = GetRequired(rows[index], "value", $"_Meta row {rowNumber}");
                if (!result.TryAdd(key, value))
                {
                    throw new InvalidDataException($"_Meta row {rowNumber}: duplicate key '{key}'.");
                }
            }

            return result;
        }

        private static void ValidateModel(WorkbookModel model, bool resolveCurrentStageAssets)
        {
            if (model.SchemaVersion != CurrentSchemaVersion)
            {
                throw new InvalidDataException(
                    $"Unsupported _Meta schema_version {model.SchemaVersion}; expected {CurrentSchemaVersion}.");
            }

            if (model.Revision < 0)
            {
                throw new InvalidDataException("_Meta revision cannot be negative.");
            }

            if (string.IsNullOrWhiteSpace(model.StageId))
            {
                throw new InvalidDataException("_Meta stage_id cannot be empty.");
            }

            var surfaceIds = new HashSet<string>(
                model.Surfaces.Select(item => item.SurfaceId), StringComparer.OrdinalIgnoreCase);
            foreach (var requiredId in RequiredSurfaceIds)
            {
                if (!surfaceIds.Contains(requiredId))
                {
                    throw new InvalidDataException($"SurfaceTypes is missing required surface '{requiredId}'.");
                }
            }

            var stageIds = new HashSet<string>(model.Stages.Select(item => item.StageId),
                StringComparer.OrdinalIgnoreCase);
            var currentStage = RequireCurrentStage(model);
            if (!currentStage.Enabled)
            {
                throw new InvalidDataException($"Current stage '{model.StageId}' is disabled in Stages.");
            }

            if (Mathf.Abs(model.CellSize - currentStage.CellSize) > 0.0001f)
            {
                throw new InvalidDataException(
                    $"_Meta cell_size ({model.CellSize}) must match Stages[{model.StageId}].cell_size ({currentStage.CellSize}).");
            }

            foreach (var stage in model.Stages)
            {
                if (!surfaceIds.Contains(stage.DefaultSurfaceId))
                {
                    throw new InvalidDataException(
                        $"Stage '{stage.StageId}' references unknown default_surface_id '{stage.DefaultSurfaceId}'.");
                }

                if (string.IsNullOrWhiteSpace(stage.DefaultLayerId) || string.IsNullOrWhiteSpace(stage.TileThemeId))
                {
                    throw new InvalidDataException(
                        $"Stage '{stage.StageId}' requires default_layer_id and tile_theme_id.");
                }

                if ((long)stage.InternalWidth * stage.OutputHeight !=
                    (long)stage.OutputWidth * stage.InternalHeight)
                {
                    throw new InvalidDataException(
                        $"Stage '{stage.StageId}' internal and output resolutions must use the same aspect ratio: " +
                        $"internal={stage.InternalWidth}x{stage.InternalHeight}, " +
                        $"output={stage.OutputWidth}x{stage.OutputHeight}.");
                }

                if (stage.OutputWidth % stage.InternalWidth != 0 ||
                    stage.OutputHeight % stage.InternalHeight != 0 ||
                    stage.OutputWidth / stage.InternalWidth != stage.OutputHeight / stage.InternalHeight)
                {
                    throw new InvalidDataException(
                        $"Stage '{stage.StageId}' output resolution must be an equal whole-number scale of its " +
                        $"internal resolution for crisp pixels: internal={stage.InternalWidth}x{stage.InternalHeight}, " +
                        $"output={stage.OutputWidth}x{stage.OutputHeight}.");
                }

                if (resolveCurrentStageAssets && stage.Enabled &&
                    AssetDatabase.LoadAssetAtPath<SceneAsset>(stage.ScenePath) == null)
                {
                    throw new InvalidDataException(
                        $"Stage '{stage.StageId}' scene_path is missing or is not a Scene asset: {stage.ScenePath}");
                }
            }

            var tileKeys = new HashSet<string>(model.TileAssets.Where(item => item.Enabled)
                .Select(item => item.StableKey), StringComparer.OrdinalIgnoreCase);
            foreach (var stage in model.Stages.Where(item => item.Enabled))
            {
                if (!tileKeys.Contains($"{stage.TileThemeId}|AUTO"))
                {
                    throw new InvalidDataException(
                        $"TileCatalog needs an enabled AUTO row for stage theme '{stage.TileThemeId}'.");
                }
            }

            if (resolveCurrentStageAssets)
            {
                foreach (var tileAsset in model.TileAssets.Where(item => item.Enabled))
                {
                    if (AssetDatabase.LoadAssetAtPath<TileBase>(tileAsset.AssetPath) == null)
                    {
                        throw new InvalidDataException(
                            $"TileCatalog asset is missing or is not a TileBase: {tileAsset.AssetPath}");
                    }
                }
            }

            var backgroundThemesByKind = model.BackgroundThemes.ToDictionary(
                item => item.Theme, item => item);
            var enabledBackgroundThemes = model.BackgroundThemes.Where(item => item.Enabled).ToDictionary(
                item => item.Theme, item => item);
            foreach (var theme in new[]
                     {
                         PrototypeBackgroundTheme.UndergroundMarket,
                         PrototypeBackgroundTheme.IndustrialPort,
                         PrototypeBackgroundTheme.BusanHarbor
                     })
            {
                if (!backgroundThemesByKind.ContainsKey(theme))
                {
                    throw new InvalidDataException(
                        $"BackgroundThemes is missing required catalog theme '{BackgroundThemeId(theme)}'.");
                }
            }

            if (enabledBackgroundThemes.Count == 0)
            {
                throw new InvalidDataException("BackgroundThemes requires at least one enabled playable theme.");
            }

            if (resolveCurrentStageAssets)
            {
                foreach (var theme in backgroundThemesByKind.Values)
                {
                    RequireSpriteAsset(theme.FarAssetPath, $"BackgroundThemes[{theme.ThemeId}].far_asset_path");
                    RequireSpriteAsset(theme.MidAssetPath, $"BackgroundThemes[{theme.ThemeId}].mid_asset_path");
                    RequireSpriteAsset(theme.NearAssetPath, $"BackgroundThemes[{theme.ThemeId}].near_asset_path");
                }
            }

            var background = model.Backgrounds.FirstOrDefault(item => EqualsId(item.StageId, model.StageId));
            if (background == null)
            {
                throw new InvalidDataException(
                    $"Backgrounds has no row for current stage '{model.StageId}'.");
            }

            foreach (var item in model.Backgrounds)
            {
                if (!stageIds.Contains(item.StageId))
                {
                    throw new InvalidDataException(
                        $"Backgrounds references unknown stage_id '{item.StageId}'.");
                }

                RequireSupportedBackgroundTheme(item.Theme,
                    $"Background stage '{item.StageId}'");
                if (!enabledBackgroundThemes.ContainsKey(item.Theme))
                {
                    throw new InvalidDataException(
                        $"Background stage '{item.StageId}' references disabled theme '{BackgroundThemeId(item.Theme)}'.");
                }
            }

            foreach (var placement in model.TilePlacements)
            {
                var stage = model.Stages.FirstOrDefault(item => EqualsId(item.StageId, placement.StageId));
                if (stage == null)
                {
                    throw new InvalidDataException(
                        $"Tile placement '{placement.StableKey}' references unknown stage_id '{placement.StageId}'.");
                }

                if (!EqualsId(placement.LayerId, stage.DefaultLayerId))
                {
                    throw new InvalidDataException(
                        $"Tile placement '{placement.StableKey}' must use stage default_layer_id '{stage.DefaultLayerId}'.");
                }
            }

            ValidateSpawns(model, stageIds);
            ValidateStageObjects(model, stageIds);
            ValidateGameplayData(model, stageIds, resolveCurrentStageAssets);

            var stagePlacements = model.TilePlacements.Where(item =>
                item.Enabled && EqualsId(item.StageId, model.StageId)).ToArray();
            if (stagePlacements.Length == 0)
            {
                throw new InvalidDataException(
                    $"TilePlacements has no enabled cells for current stage '{model.StageId}'.");
            }

            if (!resolveCurrentStageAssets)
            {
                return;
            }

            var surfaceById = model.Surfaces.ToDictionary(item => item.SurfaceId,
                StringComparer.OrdinalIgnoreCase);
            foreach (var placement in stagePlacements)
            {
                ResolveVisualTile(model, currentStage, placement, surfaceById[placement.SurfaceId]);
            }

            RequireCollisionMarkerAsset(false);
        }

        private static PrototypeStageDefinition RequireCurrentStage(WorkbookModel model)
        {
            return RequireStage(model, model.StageId);
        }

        private static PrototypeStageDefinition RequireStage(WorkbookModel model, string stageId)
        {
            var stage = model.Stages.FirstOrDefault(item => EqualsId(item.StageId, stageId));
            return stage ?? throw new InvalidDataException(
                $"Stages has no row for stage_id '{stageId}'.");
        }

        private static Sprite RequireSpriteAsset(string path, string location)
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
            {
                throw new InvalidDataException($"{location} is missing or is not a Sprite: {path}");
            }

            return sprite;
        }

        private static void ValidateSpawns(WorkbookModel model, HashSet<string> stageIds)
        {
            foreach (var spawn in model.Spawns)
            {
                if (!stageIds.Contains(spawn.StageId))
                {
                    throw new InvalidDataException(
                        $"StageSpawns record '{spawn.StableKey}' references unknown stage_id '{spawn.StageId}'.");
                }
            }

            foreach (var stage in model.Stages.Where(item => item.Enabled))
            {
                var active = model.Spawns.Where(item => item.Enabled && EqualsId(item.StageId, stage.StageId))
                    .ToArray();
                foreach (var kind in new[]
                         {
                             PrototypeSpawnKind.Player,
                             PrototypeSpawnKind.CameraStart,
                             PrototypeSpawnKind.Boss,
                             PrototypeSpawnKind.RecordCore
                         })
                {
                    var count = active.Count(item => item.Kind == kind);
                    if (count != 1)
                    {
                        throw new InvalidDataException(
                            $"StageSpawns requires exactly one enabled {SpawnKindId(kind)} row for stage " +
                            $"'{stage.StageId}'; found {count}.");
                    }
                }
            }
        }

        private static void ValidateStageObjects(WorkbookModel model, HashSet<string> stageIds)
        {
            foreach (var item in model.StageObjects)
            {
                if (!stageIds.Contains(item.StageId))
                {
                    throw new InvalidDataException(
                        $"StageObjects record '{item.StableKey}' references unknown stage_id '{item.StageId}'.");
                }

                if (item.Kind == PrototypeLevelPieceKind.DoorSwitch)
                {
                    var linked = model.StageObjects.FirstOrDefault(candidate =>
                        candidate.Enabled && EqualsId(candidate.StageId, item.StageId) &&
                        EqualsId(candidate.ObjectId, item.LinkedObjectId));
                    if (linked == null || linked.Kind != PrototypeLevelPieceKind.LockedDoor)
                    {
                        throw new InvalidDataException(
                            $"Door switch '{item.StableKey}' must link to an enabled LOCKED_DOOR in the same stage.");
                    }
                }
            }
        }

        private static void ValidateGameplayData(
            WorkbookModel model,
            HashSet<string> stageIds,
            bool resolveAssets)
        {
            ValidateUniqueGameplayKeys(model.PlayerMovements, item => item.StableKey, "PlayerMovement");
            ValidateUniqueGameplayKeys(model.PlayerCombats, item => item.StableKey, "PlayerCombat");
            ValidateUniqueGameplayKeys(model.EnemyStats, item => item.EnemyId, "EnemyStats");
            ValidateUniqueGameplayKeys(model.Items, item => item.ItemId, "Items");
            ValidateUniqueGameplayKeys(model.Dialogues, item => item.StableKey, "Dialogues");

            foreach (var definition in model.PlayerMovements)
            {
                if (!stageIds.Contains(definition.StageId))
                {
                    throw new InvalidDataException(
                        $"PlayerMovement '{definition.StableKey}' references unknown stage_id '{definition.StageId}'.");
                }

                RequireText(definition.ProfileId, $"PlayerMovement '{definition.StableKey}' profile_id");
                RequireText(definition.DisplayName, $"PlayerMovement '{definition.StableKey}' display_name");
                RequirePositive(definition.RunSpeed, $"PlayerMovement '{definition.StableKey}' run_speed");
                RequirePositive(definition.GroundAccelerationTime,
                    $"PlayerMovement '{definition.StableKey}' ground_acceleration_time");
                RequirePositive(definition.AirAcceleration,
                    $"PlayerMovement '{definition.StableKey}' air_acceleration");
                RequirePositive(definition.JumpVelocity,
                    $"PlayerMovement '{definition.StableKey}' jump_velocity");
                RequirePositive(definition.DoubleJumpVelocity,
                    $"PlayerMovement '{definition.StableKey}' double_jump_velocity");
                RequireUnit(definition.JumpReleaseMultiplier,
                    $"PlayerMovement '{definition.StableKey}' jump_release_multiplier");
                RequireNonNegative(definition.CoyoteTime,
                    $"PlayerMovement '{definition.StableKey}' coyote_time");
                RequireNonNegative(definition.JumpBufferTime,
                    $"PlayerMovement '{definition.StableKey}' jump_buffer_time");
                RequirePositive(definition.DashDistance,
                    $"PlayerMovement '{definition.StableKey}' dash_distance");
                RequirePositive(definition.DashDuration,
                    $"PlayerMovement '{definition.StableKey}' dash_duration");
                RequireNonNegative(definition.DashCooldown,
                    $"PlayerMovement '{definition.StableKey}' dash_cooldown");
                RequirePositive(definition.GravityScale,
                    $"PlayerMovement '{definition.StableKey}' gravity_scale");
                RequireNonNegative(definition.PullGravityScale,
                    $"PlayerMovement '{definition.StableKey}' pull_gravity_scale");
                RequirePositive(definition.PullSpeed,
                    $"PlayerMovement '{definition.StableKey}' pull_speed");
                RequirePositive(definition.PullAcceleration,
                    $"PlayerMovement '{definition.StableKey}' pull_acceleration");
                RequirePositive(definition.PullTurnDegrees,
                    $"PlayerMovement '{definition.StableKey}' pull_turn_degrees");
                RequireUnit(definition.PullInputInfluence,
                    $"PlayerMovement '{definition.StableKey}' pull_input_influence");
                RequirePositive(definition.ArrivalRadius,
                    $"PlayerMovement '{definition.StableKey}' arrival_radius");
                RequireNonNegative(definition.ArrivalChoiceWindow,
                    $"PlayerMovement '{definition.StableKey}' arrival_choice_window");
                RequireFinite(definition.GroundProbeOffsetY,
                    $"PlayerMovement '{definition.StableKey}' ground_probe_offset_y");
                RequirePositive(definition.GroundProbeRadius,
                    $"PlayerMovement '{definition.StableKey}' ground_probe_radius");
            }

            foreach (var definition in model.PlayerCombats)
            {
                if (!stageIds.Contains(definition.StageId))
                {
                    throw new InvalidDataException(
                        $"PlayerCombat '{definition.StableKey}' references unknown stage_id '{definition.StageId}'.");
                }

                RequireText(definition.ProfileId, $"PlayerCombat '{definition.StableKey}' profile_id");
                RequireText(definition.DisplayName, $"PlayerCombat '{definition.StableKey}' display_name");
                if (definition.MaxHealth < 1)
                {
                    throw new InvalidDataException(
                        $"PlayerCombat '{definition.StableKey}' max_health must be at least 1.");
                }

                RequireNonNegative(definition.InvulnerabilityTime,
                    $"PlayerCombat '{definition.StableKey}' invulnerability_time");
                RequireNonNegative(definition.RespawnInvulnerabilityTime,
                    $"PlayerCombat '{definition.StableKey}' respawn_invulnerability_time");
                RequireNonNegative(definition.HurtKnockbackX,
                    $"PlayerCombat '{definition.StableKey}' hurt_knockback_x");
                RequireNonNegative(definition.HurtKnockbackYMin,
                    $"PlayerCombat '{definition.StableKey}' hurt_knockback_y_min");
                RequireNonNegative(definition.AttackBufferTime,
                    $"PlayerCombat '{definition.StableKey}' attack_buffer_time");
                RequirePositive(definition.NormalDamage, $"PlayerCombat '{definition.StableKey}' normal_damage");
                RequirePositive(definition.NormalRadius, $"PlayerCombat '{definition.StableKey}' normal_radius");
                RequireNonNegative(definition.NormalHitStop,
                    $"PlayerCombat '{definition.StableKey}' normal_hit_stop");
                RequireNonNegative(definition.NormalCooldown,
                    $"PlayerCombat '{definition.StableKey}' normal_cooldown");
                RequirePositive(definition.ChargeTime, $"PlayerCombat '{definition.StableKey}' charge_time");
                RequirePositive(definition.ChargedDamage, $"PlayerCombat '{definition.StableKey}' charged_damage");
                RequirePositive(definition.ChargedRadius, $"PlayerCombat '{definition.StableKey}' charged_radius");
                RequireNonNegative(definition.ChargedHitStop,
                    $"PlayerCombat '{definition.StableKey}' charged_hit_stop");
                RequireNonNegative(definition.ChargedCooldown,
                    $"PlayerCombat '{definition.StableKey}' charged_cooldown");
                RequireNonNegative(definition.ChargedMinForwardSpeed,
                    $"PlayerCombat '{definition.StableKey}' charged_min_forward_speed");
                RequirePositive(definition.MagneticDamage, $"PlayerCombat '{definition.StableKey}' magnetic_damage");
                RequirePositive(definition.MagneticRadius, $"PlayerCombat '{definition.StableKey}' magnetic_radius");
                RequireNonNegative(definition.MagneticHitStop,
                    $"PlayerCombat '{definition.StableKey}' magnetic_hit_stop");
                RequireNonNegative(definition.MagneticCooldown,
                    $"PlayerCombat '{definition.StableKey}' magnetic_cooldown");
                RequirePositive(definition.CatchDamage, $"PlayerCombat '{definition.StableKey}' catch_damage");
                RequirePositive(definition.CatchRadius, $"PlayerCombat '{definition.StableKey}' catch_radius");
                RequireNonNegative(definition.CatchHitStop,
                    $"PlayerCombat '{definition.StableKey}' catch_hit_stop");
                RequireFinite(definition.AttackCenterX, $"PlayerCombat '{definition.StableKey}' attack_center_x");
                RequireFinite(definition.AttackCenterY, $"PlayerCombat '{definition.StableKey}' attack_center_y");
                RequireFinite(definition.AttackAimYInfluence,
                    $"PlayerCombat '{definition.StableKey}' attack_aim_y_influence");
                RequirePositive(definition.ThrowSpeed, $"PlayerCombat '{definition.StableKey}' throw_speed");
                RequirePositive(definition.MaximumRange, $"PlayerCombat '{definition.StableKey}' maximum_range");
                RequirePositive(definition.ThrowDamage, $"PlayerCombat '{definition.StableKey}' throw_damage");
                RequirePositive(definition.ReturnSpeed, $"PlayerCombat '{definition.StableKey}' return_speed");
                RequirePositive(definition.ReturnDamage, $"PlayerCombat '{definition.StableKey}' return_damage");
                RequirePositive(definition.ReturnTimeout, $"PlayerCombat '{definition.StableKey}' return_timeout");
                RequirePositive(definition.OffscreenTimeout,
                    $"PlayerCombat '{definition.StableKey}' offscreen_timeout");
                RequirePositive(definition.AnchorAssistRadius,
                    $"PlayerCombat '{definition.StableKey}' anchor_assist_radius");
                RequirePositive(definition.ReturnHitRadius,
                    $"PlayerCombat '{definition.StableKey}' return_hit_radius");
                RequirePositive(definition.SpearCatchRadius,
                    $"PlayerCombat '{definition.StableKey}' spear_catch_radius");
                RequireNonNegative(definition.CollisionPadding,
                    $"PlayerCombat '{definition.StableKey}' collision_padding");
                RequireNonNegative(definition.AnchorShakeDuration,
                    $"PlayerCombat '{definition.StableKey}' anchor_shake_duration");
                RequireNonNegative(definition.AnchorShakeMagnitude,
                    $"PlayerCombat '{definition.StableKey}' anchor_shake_magnitude");
            }

            foreach (var stage in model.Stages.Where(item => item.Enabled))
            {
                var movements = model.PlayerMovements.Count(item => item.Enabled &&
                    EqualsId(item.StageId, stage.StageId));
                var combats = model.PlayerCombats.Count(item => item.Enabled &&
                    EqualsId(item.StageId, stage.StageId));
                var defaultMovements = model.PlayerMovements.Count(item => item.Enabled &&
                    EqualsId(item.StageId, stage.StageId) &&
                    EqualsId(item.ProfileId, PrototypeGameDatabase.DefaultPlayerProfileId));
                var defaultCombats = model.PlayerCombats.Count(item => item.Enabled &&
                    EqualsId(item.StageId, stage.StageId) &&
                    EqualsId(item.ProfileId, PrototypeGameDatabase.DefaultPlayerProfileId));
                if (movements != 1 || combats != 1 || defaultMovements != 1 || defaultCombats != 1)
                {
                    throw new InvalidDataException(
                        $"Stage '{stage.StageId}' requires exactly one enabled PLAYER_DEFAULT movement and combat row; found totals {movements}/{combats} and defaults {defaultMovements}/{defaultCombats}.");
                }
            }

            foreach (var definition in model.EnemyStats)
            {
                RequireText(definition.EnemyId, "EnemyStats enemy_id");
                RequireText(definition.DisplayName, $"EnemyStats '{definition.EnemyId}' display_name");
                RequirePositive(definition.MaxHealth, $"EnemyStats '{definition.EnemyId}' max_health");
                RequireNonNegative(definition.MoveSpeed, $"EnemyStats '{definition.EnemyId}' move_speed");
                RequireNonNegative(definition.DetectionRangeX,
                    $"EnemyStats '{definition.EnemyId}' detection_range_x");
                RequireNonNegative(definition.DetectionRangeY,
                    $"EnemyStats '{definition.EnemyId}' detection_range_y");
                RequireNonNegative(definition.PatrolRadius,
                    $"EnemyStats '{definition.EnemyId}' patrol_radius");
                RequireNonNegative(definition.AttackRange, $"EnemyStats '{definition.EnemyId}' attack_range");
                RequireNonNegative(definition.AttackWindup,
                    $"EnemyStats '{definition.EnemyId}' attack_windup");
                RequireNonNegative(definition.AttackRecovery,
                    $"EnemyStats '{definition.EnemyId}' attack_recovery");
                RequireNonNegative(definition.InitialCooldown,
                    $"EnemyStats '{definition.EnemyId}' initial_cooldown");
                RequireNonNegative(definition.AttackCooldownPhase1,
                    $"EnemyStats '{definition.EnemyId}' attack_cooldown_phase_1");
                RequireNonNegative(definition.AttackCooldownPhase2,
                    $"EnemyStats '{definition.EnemyId}' attack_cooldown_phase_2");
                RequireNonNegative(definition.AttackCooldownPhase3,
                    $"EnemyStats '{definition.EnemyId}' attack_cooldown_phase_3");
                if (definition.AttackDamage < 1)
                {
                    throw new InvalidDataException(
                        $"EnemyStats '{definition.EnemyId}' attack_damage must be at least 1.");
                }

                RequireNonNegative(definition.LungeSpeed, $"EnemyStats '{definition.EnemyId}' lunge_speed");
                RequireFinite(definition.LungeVerticalSpeed,
                    $"EnemyStats '{definition.EnemyId}' lunge_vertical_speed");
                RequireNonNegative(definition.MoveAcceleration,
                    $"EnemyStats '{definition.EnemyId}' move_acceleration");
                RequireNonNegative(definition.StopAcceleration,
                    $"EnemyStats '{definition.EnemyId}' stop_acceleration");
                RequireUnit(definition.Phase2HealthRatio,
                    $"EnemyStats '{definition.EnemyId}' phase_2_health_ratio");
                RequireUnit(definition.Phase3HealthRatio,
                    $"EnemyStats '{definition.EnemyId}' phase_3_health_ratio");
                if (definition.Kind == PrototypeEnemyKind.Boss &&
                    definition.Phase3HealthRatio >= definition.Phase2HealthRatio)
                {
                    throw new InvalidDataException(
                        $"EnemyStats '{definition.EnemyId}' requires phase_3_health_ratio below phase_2_health_ratio.");
                }

                RequireNonNegative(definition.CoreHitRadius,
                    $"EnemyStats '{definition.EnemyId}' core_hit_radius");
                RequireNonNegative(definition.AnchorRadius,
                    $"EnemyStats '{definition.EnemyId}' anchor_radius");
                RequireNonNegative(definition.ProjectileSpeed,
                    $"EnemyStats '{definition.EnemyId}' projectile_speed");
            }

            var requiredEnemies = new[]
            {
                "IRON_SHARD_SWARM", "MAGNETIZED_GUARD", "ARMORED_CRUSHER", "IRON_VEIN_GATEKEEPER"
            };
            foreach (var id in requiredEnemies)
            {
                var count = model.EnemyStats.Count(item => EqualsId(item.EnemyId, id));
                if (count != 1)
                {
                    throw new InvalidDataException(
                        $"EnemyStats requires exactly one '{id}' row; found {count}.");
                }
            }

            foreach (var id in new[] { "MAGNETIC_SPEAR", "RECORD_CORE" })
            {
                var count = model.Items.Count(item => EqualsId(item.ItemId, id));
                if (count != 1)
                {
                    throw new InvalidDataException(
                        $"Items requires exactly one '{id}' row; found {count}.");
                }
            }

            foreach (var definition in model.Items)
            {
                RequireText(definition.ItemId, "Items item_id");
                RequireText(definition.DisplayName, $"Items '{definition.ItemId}' display_name");
                if (definition.MaxStack < 1)
                {
                    throw new InvalidDataException($"Items '{definition.ItemId}' max_stack must be at least 1.");
                }

                RequireNonNegative(definition.InteractionDistance,
                    $"Items '{definition.ItemId}' interaction_distance");
            }

            foreach (var dialogue in model.Dialogues)
            {
                RequireText(dialogue.DialogueId, "Dialogues dialogue_id");
                RequireText(dialogue.DisplayName, $"Dialogues '{dialogue.StableKey}' display_name");
                RequireText(dialogue.Text, $"Dialogues '{dialogue.StableKey}' text");
                RequireNonNegative(dialogue.Duration, $"Dialogues '{dialogue.StableKey}' duration");
                if (!string.IsNullOrWhiteSpace(dialogue.StageId) && !stageIds.Contains(dialogue.StageId))
                {
                    throw new InvalidDataException(
                        $"Dialogue '{dialogue.StableKey}' references unknown stage_id '{dialogue.StageId}'.");
                }
            }

            foreach (var spawn in model.Spawns.Where(item => item.Enabled &&
                         item.Kind is PrototypeSpawnKind.Checkpoint or PrototypeSpawnKind.Tutorial))
            {
                var count = model.Dialogues.Count(item =>
                    EqualsId(item.DialogueId, spawn.SpawnId) &&
                    (string.IsNullOrWhiteSpace(item.StageId) || EqualsId(item.StageId, spawn.StageId)));
                if (count != 1)
                {
                    throw new InvalidDataException(
                        $"Spawn '{spawn.StableKey}' requires exactly one matching Dialogues row; found {count}.");
                }
            }

            foreach (var id in new[]
                     {
                         "INITIAL_CONTROLS", "CHECKPOINT_ACTIVATED", "CHECKPOINT_RESTART", "BOSS_INTRO",
                         "BOSS_PHASE_2", "BOSS_PHASE_3", "BOSS_DEFEATED", "DOOR_UNLOCKED",
                         "RECORD_CORE_PROMPT", "HUD_HP", "HUD_SPEAR", "HUD_SPEAR_LOST",
                         "HUD_BOSS_NAME", "HUD_PAUSED_TITLE", "HUD_PAUSED_CONTENT",
                         "HUD_COMPLETE_TITLE", "HUD_COMPLETE_CONTENT", "TITLE_PROJECT", "TITLE_MAIN",
                         "TITLE_KOREAN", "TITLE_TAGLINE", "TITLE_START", "TITLE_CONTROLS",
                         "TITLE_VERSION"
                     })
            {
                var count = model.Dialogues.Count(item => EqualsId(item.DialogueId, id));
                if (count != 1)
                {
                    throw new InvalidDataException(
                        $"Dialogues requires exactly one global '{id}' row; found {count}.");
                }
            }

            foreach (PrototypeSound sound in Enum.GetValues(typeof(PrototypeSound)))
            {
                var count = model.Sounds.Count(item => item.Sound == sound);
                if (count != 1)
                {
                    throw new InvalidDataException(
                        $"Sounds requires exactly one '{sound}' row; found {count}.");
                }
            }

            foreach (var sound in model.Sounds)
            {
                RequireText(sound.SoundId, $"Sounds '{sound.Sound}' sound_id");
                RequireText(sound.DisplayName, $"Sounds '{sound.SoundId}' display_name");
                if (!EqualsId(sound.SoundId, sound.Sound.ToString()))
                {
                    throw new InvalidDataException(
                        $"Sounds '{sound.Sound}' sound_id must match its canonical enum name.");
                }

                RequireUnit(sound.Volume, $"Sounds '{sound.SoundId}' volume");
                RequireRange(sound.Pitch, 0.01f, 3f, $"Sounds '{sound.SoundId}' pitch");
                RequireUnit(sound.SpatialBlend, $"Sounds '{sound.SoundId}' spatial_blend");
                RequirePositive(sound.ToneFrequencyHz, $"Sounds '{sound.SoundId}' tone_frequency_hz");
                RequireFinite(sound.ToneSweep, $"Sounds '{sound.SoundId}' tone_sweep");
                RequirePositive(sound.ToneDurationSeconds,
                    $"Sounds '{sound.SoundId}' tone_duration_seconds");
                RequireUnit(sound.ToneAmplitude, $"Sounds '{sound.SoundId}' tone_amplitude");
                RequirePositive(sound.ToneEnvelopePower,
                    $"Sounds '{sound.SoundId}' tone_envelope_power");
                if (sound.ToneSampleRate < 8000 || sound.ToneSampleRate > 96000 ||
                    1f + sound.ToneSweep <= 0f ||
                    sound.ToneFrequencyHz * Mathf.Max(1f, 1f + sound.ToneSweep) >=
                    sound.ToneSampleRate * 0.5f)
                {
                    throw new InvalidDataException(
                        $"Sounds '{sound.SoundId}' synthesis frequency/sweep/sample rate is unsupported.");
                }
            }

            if (resolveAssets)
            {
                foreach (var sound in model.Sounds.Where(item => item.Enabled &&
                             item.SourceType == PrototypeSoundSourceType.AssetClip))
                {
                    if (sound.Clip == null)
                    {
                        throw new InvalidDataException(
                            $"Sound '{sound.SoundId}' requires a valid AudioClip asset: {sound.AssetPath}");
                    }
                }
            }
        }

        private static void ValidateUniqueGameplayKeys<T>(
            IEnumerable<T> items,
            Func<T, string> keySelector,
            string label)
        {
            var duplicate = items.GroupBy(keySelector, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicate != null)
            {
                throw new InvalidDataException($"{label} contains duplicate key '{duplicate.Key}'.");
            }
        }

        private static void RequireText(string value, string label)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidDataException($"{label} is required.");
            }
        }

        private static void RequireFinite(float value, string label)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                throw new InvalidDataException($"{label} must be a finite number.");
            }
        }

        private static void RequireNonNegative(float value, string label)
        {
            RequireFinite(value, label);
            if (value < 0f)
            {
                throw new InvalidDataException($"{label} must be zero or greater.");
            }
        }

        private static void RequirePositive(float value, string label)
        {
            RequireFinite(value, label);
            if (value <= 0f)
            {
                throw new InvalidDataException($"{label} must be greater than zero.");
            }
        }

        private static void RequireUnit(float value, string label)
        {
            RequireRange(value, 0f, 1f, label);
        }

        private static void RequireRange(float value, float minimum, float maximum, string label)
        {
            RequireFinite(value, label);
            if (value < minimum || value > maximum)
            {
                throw new InvalidDataException(
                    $"{label} must be between {minimum.ToString(CultureInfo.InvariantCulture)} and {maximum.ToString(CultureInfo.InvariantCulture)}.");
            }
        }

        private static void ValidateSurface(PrototypeSurfaceDefinition surface, int rowNumber)
        {
            ValidateVisualDirective(surface.VisualTileId, $"SurfaceTypes row {rowNumber}");
            if (surface.Grounded && (!surface.PlayerCollision || surface.IsTrigger ||
                                     surface.TerrainRole != PrototypeTerrainRole.Road))
            {
                throw new InvalidDataException(
                    $"SurfaceTypes row {rowNumber}: grounded surfaces must be non-trigger ROAD collision.");
            }

            if (surface.Hazard && (!surface.IsTrigger || surface.PlayerCollision || surface.SpearAnchor))
            {
                throw new InvalidDataException(
                    $"SurfaceTypes row {rowNumber}: hazards must be non-solid, non-magnetic triggers.");
            }

            if (surface.IsTrigger && surface.PlayerCollision)
            {
                throw new InvalidDataException(
                    $"SurfaceTypes row {rowNumber}: a surface cannot be both player collision and trigger.");
            }

            if (surface.SpearAnchor && !surface.PlayerCollision && !surface.IsTrigger)
            {
                throw new InvalidDataException(
                    $"SurfaceTypes row {rowNumber}: a magnetic surface needs collision or a trigger volume.");
            }

            switch (surface.TerrainRole)
            {
                case PrototypeTerrainRole.Road when !surface.PlayerCollision || surface.IsTrigger:
                case PrototypeTerrainRole.Wall when !surface.PlayerCollision || surface.IsTrigger || surface.Grounded:
                case PrototypeTerrainRole.Hook when !surface.IsTrigger || !surface.SpearAnchor || surface.PlayerCollision:
                case PrototypeTerrainRole.Hazard when !surface.Hazard || !surface.IsTrigger:
                case PrototypeTerrainRole.Decoration when surface.PlayerCollision || surface.IsTrigger ||
                                                          surface.SpearAnchor || surface.Hazard || surface.Grounded:
                    throw new InvalidDataException(
                        $"SurfaceTypes row {rowNumber}: behavior flags do not match terrain_role {surface.TerrainRole}.");
            }
        }

        private static SurfaceMaps GetOrPrepareSurfaceMaps(string scenePath, float cellSize)
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded || !string.Equals(scene.path, scenePath, StringComparison.OrdinalIgnoreCase))
            {
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            }

            var maps = TryGetSurfaceMaps(scene);
            if (maps != null)
            {
                // A previous/legacy hierarchy can have every named Tilemap while
                // still missing the required Rigidbody/Composite configuration.
                EnsureDatabaseSurfaceMaps(scene, cellSize);
                return TryGetSurfaceMaps(scene) ?? throw new InvalidOperationException(
                    "The existing RoadAuthoringGrid could not be repaired for database baking.");
            }

            // Repair/create the surface hierarchy locally. In Unity 6 a
            // CompositeCollider2D can report an error as soon as it is added without
            // a Rigidbody2D, so the database path deliberately adds the body first.
            EnsureDatabaseSurfaceMaps(scene, cellSize);
            return TryGetSurfaceMaps(scene) ?? throw new InvalidOperationException(
                "The game-database pipeline did not create the required RoadAuthoringGrid Tilemaps.");
        }

        private static void EnsureDatabaseSurfaceMaps(Scene scene, float cellSize)
        {
            var root = scene.GetRootGameObjects()
                .FirstOrDefault(item => item.name == PrototypeBuildPipeline.RoadAuthoringGridName);
            if (root == null)
            {
                root = new GameObject(PrototypeBuildPipeline.RoadAuthoringGridName);
                SceneManager.MoveGameObjectToScene(root, scene);
            }

            RemoveMissingManagedScripts(root);
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            root.transform.localScale = Vector3.one;
            var grid = EnsureComponent<Grid>(root);
            grid.cellSize = new Vector3(cellSize, cellSize, 1f);
            grid.cellGap = Vector3.zero;
            grid.cellLayout = GridLayout.CellLayout.Rectangle;
            grid.cellSwizzle = GridLayout.CellSwizzle.XYZ;

            var surfaceSet = EnsureSingleAssetBackedComponent<PrototypeTilemapSurfaceSet>(root);
            if (string.IsNullOrEmpty(surfaceSet.StageId))
            {
                surfaceSet.Configure(PrototypeGameDatabase.DefaultStageId, DefaultSurfaceId,
                    cellSize, false, string.Empty, string.Empty, 0, 0);
            }

            EnsureDatabaseTilemap(root.transform, PrototypeBuildPipeline.RoadVisualTilemapName,
                true, false, false, false, false);
            EnsureDatabaseTilemap(root.transform, PrototypeBuildPipeline.RoadCollisionNormalName,
                false, false, true, false, false);
            EnsureDatabaseTilemap(root.transform, PrototypeBuildPipeline.RoadCollisionMagneticName,
                false, false, true, true, false);
            EnsureDatabaseTilemap(root.transform, PrototypeBuildPipeline.WallCollisionNormalName,
                false, false, false, false, false);
            EnsureDatabaseTilemap(root.transform, PrototypeBuildPipeline.WallCollisionMagneticName,
                false, false, false, true, false);
            EnsureDatabaseTilemap(root.transform, PrototypeBuildPipeline.MagneticTriggerTilemapName,
                false, true, false, true, false);
            EnsureDatabaseTilemap(root.transform, PrototypeBuildPipeline.HazardTriggerTilemapName,
                false, true, false, false, true);

            EditorUtility.SetDirty(root);
            EditorUtility.SetDirty(grid);
            EditorUtility.SetDirty(surfaceSet);
            EditorSceneManager.MarkSceneDirty(scene);
        }

        private static Tilemap EnsureDatabaseTilemap(
            Transform parent,
            string name,
            bool visual,
            bool trigger,
            bool grounded,
            bool magnetic,
            bool hazard)
        {
            var child = parent.Find(name);
            var target = child != null ? child.gameObject : new GameObject(name);
            if (child == null)
            {
                target.transform.SetParent(parent, false);
            }

            RemoveMissingManagedScripts(target);
            // Configure physics while inactive. This also lets the importer repair a
            // partially-created collider hierarchy without Unity evaluating it in
            // between AddComponent calls.
            target.SetActive(false);
            target.transform.localPosition = Vector3.zero;
            target.transform.localRotation = Quaternion.identity;
            target.transform.localScale = Vector3.one;
            var tilemap = EnsureComponent<Tilemap>(target);
            var renderer = EnsureComponent<TilemapRenderer>(target);
            tilemap.tileAnchor = new Vector3(0.5f, 0.5f, 0f);
            tilemap.orientation = Tilemap.Orientation.XY;
            tilemap.color = Color.white;
            renderer.mode = TilemapRenderer.Mode.Chunk;
            renderer.sortingOrder = visual ? PrototypeBuildPipeline.RoadVisualSortingOrder : -200;
            renderer.enabled = visual;

            if (visual)
            {
                foreach (var collider in target.GetComponents<Collider2D>())
                {
                    UnityEngine.Object.DestroyImmediate(collider);
                }

                var body = target.GetComponent<Rigidbody2D>();
                if (body != null) UnityEngine.Object.DestroyImmediate(body);
                SetOptionalComponent<GroundSurface2D>(target, false);
                SetOptionalComponent<MagneticSurface2D>(target, false);
                SetOptionalComponent<PrototypeHazard>(target, false);
                target.SetActive(true);
                return tilemap;
            }

            // Rigidbody first is required for deterministic CompositeCollider2D setup.
            var rigidbody = EnsureSingleComponent<Rigidbody2D>(target);
            rigidbody.bodyType = RigidbodyType2D.Static;
            rigidbody.simulated = true;
            var tilemapCollider = EnsureSingleComponent<TilemapCollider2D>(target);
            var composite = EnsureSingleComponent<CompositeCollider2D>(target);
            foreach (var extraCollider in target.GetComponents<Collider2D>())
            {
                if (extraCollider != tilemapCollider && extraCollider != composite)
                {
                    UnityEngine.Object.DestroyImmediate(extraCollider);
                }
            }

            tilemapCollider.compositeOperation = Collider2D.CompositeOperation.Merge;
            tilemapCollider.isTrigger = trigger;
            composite.isTrigger = trigger;
            composite.geometryType = CompositeCollider2D.GeometryType.Polygons;
            composite.generationType = CompositeCollider2D.GenerationType.Synchronous;
            SetOptionalComponent<GroundSurface2D>(target, grounded);
            SetOptionalComponent<MagneticSurface2D>(target, magnetic);
            SetOptionalComponent<PrototypeHazard>(target, hazard);
            target.SetActive(true);

            EditorUtility.SetDirty(target);
            EditorUtility.SetDirty(tilemap);
            EditorUtility.SetDirty(renderer);
            EditorUtility.SetDirty(rigidbody);
            EditorUtility.SetDirty(tilemapCollider);
            EditorUtility.SetDirty(composite);
            return tilemap;
        }

        private static T EnsureComponent<T>(GameObject target) where T : Component
        {
            // UnityEngine.Object uses native-backed null semantics. An explicit
            // comparison is intentional here: null-coalescing can retain a missing
            // component wrapper and fail on the first property access.
            var component = target.GetComponent<T>();
            return component != null ? component : target.AddComponent<T>();
        }

        private static T EnsureSingleComponent<T>(GameObject target) where T : Component
        {
            var components = target.GetComponents<T>();
            var component = components.Length > 0 ? components[0] : target.AddComponent<T>();
            for (var index = 1; index < components.Length; index++)
            {
                UnityEngine.Object.DestroyImmediate(components[index]);
            }

            return component;
        }

        private static void RemoveMissingManagedScripts(GameObject target)
        {
            var removed = GameObjectUtility.RemoveMonoBehavioursWithMissingScript(target);
            if (removed <= 0)
            {
                return;
            }

            EditorUtility.SetDirty(target);
            Debug.Log($"[MAGNETIC SPEAR DB] Removed {removed} missing script reference(s) from managed object '{target.name}'.");
        }

        private static T EnsureSingleAssetBackedComponent<T>(GameObject target) where T : MonoBehaviour
        {
            T retained = null;
            foreach (var component in target.GetComponents<T>())
            {
                var script = component != null ? MonoScript.FromMonoBehaviour(component) : null;
                var scriptPath = script != null ? AssetDatabase.GetAssetPath(script) : string.Empty;
                if (retained == null && !string.IsNullOrEmpty(scriptPath))
                {
                    retained = component;
                    continue;
                }

                UnityEngine.Object.DestroyImmediate(component);
            }

            if (retained == null)
            {
                retained = target.AddComponent<T>();
            }

            var retainedScript = MonoScript.FromMonoBehaviour(retained);
            var retainedPath = retainedScript != null
                ? AssetDatabase.GetAssetPath(retainedScript)
                : string.Empty;
            if (string.IsNullOrEmpty(retainedPath))
            {
                throw new InvalidOperationException(
                    $"Managed component '{typeof(T).Name}' on '{target.name}' is not backed by a project .cs asset.");
            }

            return retained;
        }

        private static void SetOptionalComponent<T>(GameObject target, bool required) where T : MonoBehaviour
        {
            if (required)
            {
                EnsureSingleAssetBackedComponent<T>(target);
            }
            else
            {
                foreach (var component in target.GetComponents<T>())
                {
                    UnityEngine.Object.DestroyImmediate(component);
                }
            }
        }

        private static SurfaceMaps TryGetSurfaceMaps(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return null;
            }

            var roots = scene.GetRootGameObjects()
                .Where(item => item.name == PrototypeBuildPipeline.RoadAuthoringGridName)
                .ToArray();
            if (roots.Length != 1)
            {
                return null;
            }

            var root = roots[0];
            var surfaceSet = root.GetComponent<PrototypeTilemapSurfaceSet>();
            var visual = FindTilemap(root.transform, PrototypeBuildPipeline.RoadVisualTilemapName);
            var roadNormal = FindTilemap(root.transform, PrototypeBuildPipeline.RoadCollisionNormalName);
            var roadMagnetic = FindTilemap(root.transform, PrototypeBuildPipeline.RoadCollisionMagneticName);
            var wallNormal = FindTilemap(root.transform, PrototypeBuildPipeline.WallCollisionNormalName);
            var wallMagnetic = FindTilemap(root.transform, PrototypeBuildPipeline.WallCollisionMagneticName);
            var magneticTrigger = FindTilemap(root.transform, PrototypeBuildPipeline.MagneticTriggerTilemapName);
            var hazardTrigger = FindTilemap(root.transform, PrototypeBuildPipeline.HazardTriggerTilemapName);
            if (surfaceSet == null || visual == null || roadNormal == null || roadMagnetic == null ||
                wallNormal == null || wallMagnetic == null || magneticTrigger == null || hazardTrigger == null ||
                !IsGeneratedTilemapReady(roadNormal, false, true, false, false) ||
                !IsGeneratedTilemapReady(roadMagnetic, false, true, true, false) ||
                !IsGeneratedTilemapReady(wallNormal, false, false, false, false) ||
                !IsGeneratedTilemapReady(wallMagnetic, false, false, true, false) ||
                !IsGeneratedTilemapReady(magneticTrigger, true, false, true, false) ||
                !IsGeneratedTilemapReady(hazardTrigger, true, false, false, true))
            {
                return null;
            }

            return new SurfaceMaps
            {
                Scene = scene,
                Root = root,
                SurfaceSet = surfaceSet,
                Visual = visual,
                RoadNormal = roadNormal,
                RoadMagnetic = roadMagnetic,
                WallNormal = wallNormal,
                WallMagnetic = wallMagnetic,
                MagneticTrigger = magneticTrigger,
                HazardTrigger = hazardTrigger
            };
        }

        private static bool IsGeneratedTilemapReady(
            Tilemap tilemap,
            bool trigger,
            bool grounded,
            bool magnetic,
            bool hazard)
        {
            if (tilemap == null)
            {
                return false;
            }

            var renderer = tilemap.GetComponent<TilemapRenderer>();
            var tilemapCollider = tilemap.GetComponent<TilemapCollider2D>();
            var composite = tilemap.GetComponent<CompositeCollider2D>();
            var body = tilemap.GetComponent<Rigidbody2D>();
            return renderer != null && !renderer.enabled && tilemapCollider != null && composite != null &&
                   body != null && body.bodyType == RigidbodyType2D.Static &&
                   tilemap.GetComponents<TilemapCollider2D>().Length == 1 &&
                   tilemap.GetComponents<CompositeCollider2D>().Length == 1 &&
                   tilemap.GetComponents<Collider2D>().Length == 2 &&
                   tilemap.GetComponents<Rigidbody2D>().Length == 1 &&
                   tilemapCollider.compositeOperation == Collider2D.CompositeOperation.Merge &&
                   tilemapCollider.isTrigger == trigger && composite.isTrigger == trigger &&
                   (tilemap.GetComponent<GroundSurface2D>() != null) == grounded &&
                   (tilemap.GetComponent<MagneticSurface2D>() != null) == magnetic &&
                   (tilemap.GetComponent<PrototypeHazard>() != null) == hazard;
        }

        private static Tilemap FindTilemap(Transform parent, string name)
        {
            var child = parent.Find(name);
            return child != null ? child.GetComponent<Tilemap>() : null;
        }

        private static PrototypeWorldAuthoring RequireSceneAuthoring(Scene scene)
        {
            var authoring = PrototypeWorldAuthoring.FindInLoadedScene();
            if (authoring == null || authoring.gameObject.scene != scene)
            {
                throw new InvalidOperationException("The editable PrototypeWorldAuthoring root is missing.");
            }

            authoring.RefreshChildren();
            return authoring;
        }

        private static BakeResult BakeCurrentStage(WorkbookModel model, SurfaceMaps maps, string stageId)
        {
            var sourceHash = ComputeStageBakeHash(model, stageId);
            BeginStageBake(model, maps, stageId);

            try
            {
                var marker = RequireCollisionMarkerAsset(true);
                var stage = RequireStage(model, stageId);
                var surfaceById = model.Surfaces.ToDictionary(item => item.SurfaceId,
                    StringComparer.OrdinalIgnoreCase);
                var placements = model.TilePlacements
                    .Where(item => item.Enabled && EqualsId(item.StageId, stageId))
                    .OrderBy(item => item.Cell.z)
                    .ThenBy(item => item.Cell.y)
                    .ThenBy(item => item.Cell.x)
                    .ToArray();

                foreach (var tilemap in maps.AllTilemaps)
                {
                    tilemap.ClearAllTiles();
                }

                var visualCellCount = 0;
                var gameplayCellCount = 0;
                foreach (var placement in placements)
                {
                    var surface = surfaceById[placement.SurfaceId];
                    var visualTile = ResolveVisualTile(model, stage, placement, surface);
                    if (visualTile != null)
                    {
                        maps.Visual.SetTile(placement.Cell, visualTile);
                        maps.Visual.SetTileFlags(placement.Cell, TileFlags.None);
                        maps.Visual.SetTransformMatrix(placement.Cell,
                            CreateTileTransform(placement.Rotation, placement.FlipX));
                        visualCellCount++;
                    }

                    var target = RouteSurfaceToTilemap(surface, maps);
                    if (target != null)
                    {
                        target.SetTile(placement.Cell, marker);
                        gameplayCellCount++;
                    }
                }

                foreach (var tilemap in maps.AllTilemaps)
                {
                    tilemap.CompressBounds();
                    tilemap.RefreshAllTiles();
                    EditorUtility.SetDirty(tilemap);
                }

                if (gameplayCellCount <= 0)
                {
                    throw new InvalidDataException(
                        $"Stage '{stageId}' has no collision or trigger cells, so it cannot become runtime-authoritative.");
                }

                var actualVisualCellCount = GetOccupiedCells(maps.Visual).Count;
                var actualGameplayCellCount = maps.DerivedTilemaps.Sum(tilemap =>
                    GetOccupiedCells(tilemap).Count);
                if (actualVisualCellCount != visualCellCount ||
                    actualGameplayCellCount != gameplayCellCount)
                {
                    throw new InvalidDataException(
                        $"Stage '{stageId}' bake count mismatch. " +
                        $"visual={actualVisualCellCount}/{visualCellCount}, " +
                        $"gameplay={actualGameplayCellCount}/{gameplayCellCount}.");
                }

                EditorUtility.SetDirty(maps.Root);
                EditorSceneManager.MarkSceneDirty(maps.Scene);
                return new BakeResult
                {
                    SourceHash = sourceHash,
                    SourceCellCount = placements.Length,
                    VisualCellCount = visualCellCount,
                    GameplayCellCount = gameplayCellCount
                };
            }
            catch
            {
                AbortStageBake(model, maps, stageId);
                throw;
            }
        }

        private static void BeginStageBake(WorkbookModel model, SurfaceMaps maps, string stageId)
        {
            var sourceHash = ComputeStageBakeHash(model, stageId);
            var stage = RequireStage(model, stageId);
            maps.SurfaceSet.Configure(stageId, stage.DefaultSurfaceId, stage.CellSize,
                false, sourceHash, string.Empty, 0, 0, model.Revision);
            ClearAndDisableDerivedMaps(maps);
            EditorUtility.SetDirty(maps.SurfaceSet);
            EditorUtility.SetDirty(maps.Root);
            EditorSceneManager.MarkSceneDirty(maps.Scene);
        }

        private static void CompleteStageBake(
            WorkbookModel model,
            SurfaceMaps maps,
            string stageId,
            BakeResult bake)
        {
            var expectedHash = ComputeStageBakeHash(model, stageId);
            if (!string.Equals(bake.SourceHash, expectedHash, StringComparison.Ordinal) ||
                bake.SourceCellCount <= 0 || bake.GameplayCellCount <= 0)
            {
                throw new InvalidDataException(
                    $"Stage '{stageId}' cannot be finalized because its verified bake state is incomplete.");
            }

            var actualGameplayCellCount = maps.DerivedTilemaps.Sum(tilemap =>
                GetOccupiedCells(tilemap).Count);
            if (actualGameplayCellCount != bake.GameplayCellCount)
            {
                throw new InvalidDataException(
                    $"Stage '{stageId}' derived Tilemaps changed before finalization: " +
                    $"actual={actualGameplayCellCount}, expected={bake.GameplayCellCount}.");
            }

            foreach (var tilemap in maps.DerivedTilemaps)
            {
                var target = tilemap.gameObject;
                var body = target.GetComponent<Rigidbody2D>();
                var tilemapCollider = target.GetComponent<TilemapCollider2D>();
                var composite = target.GetComponent<CompositeCollider2D>();
                if (body == null || tilemapCollider == null || composite == null)
                {
                    throw new InvalidOperationException(
                        $"{target.name} is missing its generated Rigidbody2D/collider components.");
                }

                target.SetActive(true);
                body.simulated = true;
                tilemapCollider.enabled = true;
                composite.enabled = true;
                tilemapCollider.ProcessTilemapChanges();
                composite.GenerateGeometry();
                EditorUtility.SetDirty(body);
                EditorUtility.SetDirty(tilemapCollider);
                EditorUtility.SetDirty(composite);
            }

            // Source and derived counts are deliberately separate. Decoration/NONE
            // source cells can be valid authoring records without producing physics.
            var stage = RequireStage(model, stageId);
            maps.SurfaceSet.Configure(stageId, stage.DefaultSurfaceId, stage.CellSize,
                true, bake.SourceHash, bake.SourceHash, bake.SourceCellCount,
                bake.GameplayCellCount, model.Revision);
            if (!maps.SurfaceSet.RuntimeAuthoritative)
            {
                throw new InvalidDataException(
                    $"Stage '{stageId}' failed its final runtime-authority cell-count check.");
            }

            EditorUtility.SetDirty(maps.SurfaceSet);
            EditorUtility.SetDirty(maps.Root);
            EditorSceneManager.MarkSceneDirty(maps.Scene);
        }

        private static void AbortStageBake(WorkbookModel model, SurfaceMaps maps, string stageId)
        {
            var sourceHash = ComputeStageBakeHash(model, stageId);
            var stage = RequireStage(model, stageId);
            maps.SurfaceSet.Configure(stageId, stage.DefaultSurfaceId, stage.CellSize,
                false, sourceHash, string.Empty, 0, 0, model.Revision);
            ClearAndDisableDerivedMaps(maps);
            EditorUtility.SetDirty(maps.SurfaceSet);
            EditorUtility.SetDirty(maps.Root);
            EditorSceneManager.MarkSceneDirty(maps.Scene);
        }

        private static void ClearAndDisableDerivedMaps(SurfaceMaps maps)
        {
            foreach (var tilemap in maps.DerivedTilemaps)
            {
                var target = tilemap.gameObject;
                foreach (var collider in target.GetComponents<Collider2D>())
                {
                    collider.enabled = false;
                    EditorUtility.SetDirty(collider);
                }

                var body = target.GetComponent<Rigidbody2D>();
                if (body != null)
                {
                    body.simulated = false;
                    EditorUtility.SetDirty(body);
                }

                tilemap.ClearAllTiles();
                tilemap.CompressBounds();
                tilemap.RefreshAllTiles();
                EditorUtility.SetDirty(tilemap);
            }
        }

        private static Tilemap RouteSurfaceToTilemap(PrototypeSurfaceDefinition surface, SurfaceMaps maps)
        {
            if (surface.Hazard)
            {
                return maps.HazardTrigger;
            }

            if (surface.IsTrigger && surface.SpearAnchor)
            {
                return maps.MagneticTrigger;
            }

            if (!surface.PlayerCollision)
            {
                return null;
            }

            return surface.TerrainRole switch
            {
                PrototypeTerrainRole.Road when surface.SpearAnchor => maps.RoadMagnetic,
                PrototypeTerrainRole.Road => maps.RoadNormal,
                PrototypeTerrainRole.Wall when surface.SpearAnchor => maps.WallMagnetic,
                PrototypeTerrainRole.Wall => maps.WallNormal,
                _ => throw new InvalidDataException(
                    $"Solid surface '{surface.SurfaceId}' must use ROAD or WALL terrain_role.")
            };
        }

        private static TileBase ResolveVisualTile(
            WorkbookModel model,
            PrototypeStageDefinition stage,
            PrototypeTilePlacementRecord placement,
            PrototypeSurfaceDefinition surface)
        {
            var directive = NormalizeVisualId(placement.TileId);
            if (directive == "AUTO")
            {
                directive = NormalizeVisualId(surface.VisualTileId);
            }

            if (directive == "NONE")
            {
                return null;
            }

            if (directive != "AUTO")
            {
                var feature = FeatureIdPattern.Match(directive);
                if (!feature.Success)
                {
                    throw new InvalidDataException(
                        $"Unsupported visual tile directive '{directive}' at {placement.StableKey}.");
                }

            }

            var tileAsset = model.TileAssets.FirstOrDefault(item =>
                item.Enabled && EqualsId(item.TileThemeId, stage.TileThemeId) &&
                EqualsId(item.TileId, directive));
            if (tileAsset == null)
            {
                throw new InvalidDataException(
                    $"TileCatalog has no enabled '{directive}' row for theme '{stage.TileThemeId}' " +
                    $"(placement {placement.StableKey}).");
            }

            var tile = AssetDatabase.LoadAssetAtPath<TileBase>(tileAsset.AssetPath);
            if (tile == null)
            {
                throw new InvalidDataException(
                    $"TileCatalog asset is missing or is not a TileBase: {tileAsset.AssetPath}");
            }

            return tile;
        }

        private static Tile RequireCollisionMarkerAsset(bool createWhenMissing)
        {
            var marker = AssetDatabase.LoadAssetAtPath<Tile>(CollisionMarkerAssetPath);
            if (marker != null)
            {
                if (marker.sprite != null || marker.colliderType != Tile.ColliderType.Grid)
                {
                    throw new InvalidDataException(
                        $"Collision marker must be invisible and use Grid collider geometry: {CollisionMarkerAssetPath}");
                }

                return marker;
            }

            if (!createWhenMissing)
            {
                // Workbook validation may run before the first import. The asset is
                // deterministic and will be created by the bake, so its absence is valid.
                return null;
            }

            EnsureAssetFolder("Assets/MagneticSpearPrototype/Data/Tiles/CompactRoad");
            marker = ScriptableObject.CreateInstance<Tile>();
            marker.name = "PrototypeCollisionMarker";
            marker.sprite = null;
            marker.color = Color.clear;
            marker.transform = Matrix4x4.identity;
            marker.gameObject = null;
            marker.flags = TileFlags.LockAll;
            marker.colliderType = Tile.ColliderType.Grid;
            AssetDatabase.CreateAsset(marker, CollisionMarkerAssetPath);
            EditorUtility.SetDirty(marker);
            return marker;
        }

        private static PrototypeGameDatabase CreateOrUpdateDatabaseAsset(WorkbookModel model)
        {
            EnsureAssetFolder("Assets/MagneticSpearPrototype/Resources");
            var database = LoadDatabaseAsset();
            if (database == null)
            {
                database = ScriptableObject.CreateInstance<PrototypeGameDatabase>();
                database.name = "PrototypeGameDatabase";
                AssetDatabase.CreateAsset(database, DatabaseAssetPath);
            }

            database.ReplaceData(model.Stages, model.TileAssets, model.Surfaces, model.TilePlacements,
                model.BackgroundThemes, model.Backgrounds, model.Spawns, model.StageObjects,
                model.PlayerMovements, model.PlayerCombats, model.EnemyStats, model.Items,
                model.Dialogues, model.Sounds,
                model.ContentHash, model.Revision);
            EditorUtility.SetDirty(database);
            AssetDatabase.SaveAssets();
            return database;
        }

        private static PrototypeGameDatabase LoadDatabaseAsset()
        {
            return AssetDatabase.LoadAssetAtPath<PrototypeGameDatabase>(DatabaseAssetPath);
        }

        internal static bool ApplyBackgroundCatalog(PrototypeGameDatabase database)
        {
            if (database == null ||
                !database.TryGetBackgroundTheme(PrototypeBackgroundTheme.UndergroundMarket, out var underground) ||
                !database.TryGetBackgroundTheme(PrototypeBackgroundTheme.IndustrialPort, out var industrial) ||
                !database.TryGetBackgroundTheme(PrototypeBackgroundTheme.BusanHarbor, out var busan))
            {
                return false;
            }

            const string catalogPath =
                "Assets/MagneticSpearPrototype/Resources/PrototypeBackgroundCatalog.asset";
            var catalog = AssetDatabase.LoadAssetAtPath<PrototypeBackgroundCatalog>(catalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<PrototypeBackgroundCatalog>();
                catalog.name = "PrototypeBackgroundCatalog";
                AssetDatabase.CreateAsset(catalog, catalogPath);
            }

            catalog.undergroundMarketFar = RequireSpriteAsset(underground.FarAssetPath,
                "BackgroundThemes[UNDERGROUND_MARKET].far_asset_path");
            catalog.undergroundMarketMid = RequireSpriteAsset(underground.MidAssetPath,
                "BackgroundThemes[UNDERGROUND_MARKET].mid_asset_path");
            catalog.undergroundMarketNear = RequireSpriteAsset(underground.NearAssetPath,
                "BackgroundThemes[UNDERGROUND_MARKET].near_asset_path");
            catalog.powerFacilityFar = RequireSpriteAsset(industrial.FarAssetPath,
                "BackgroundThemes[INDUSTRIAL_PORT].far_asset_path");
            catalog.powerFacilityMid = RequireSpriteAsset(industrial.MidAssetPath,
                "BackgroundThemes[INDUSTRIAL_PORT].mid_asset_path");
            catalog.powerFacilityNear = RequireSpriteAsset(industrial.NearAssetPath,
                "BackgroundThemes[INDUSTRIAL_PORT].near_asset_path");
            catalog.busanHarborFar = RequireSpriteAsset(busan.FarAssetPath,
                "BackgroundThemes[BUSAN_HARBOR].far_asset_path");
            catalog.busanHarborMid = RequireSpriteAsset(busan.MidAssetPath,
                "BackgroundThemes[BUSAN_HARBOR].mid_asset_path");
            catalog.busanHarborNear = RequireSpriteAsset(busan.NearAssetPath,
                "BackgroundThemes[BUSAN_HARBOR].near_asset_path");
            EditorUtility.SetDirty(catalog);
            return true;
        }

        private static void ApplyStageSettings(
            PrototypeStageDefinition stage,
            SurfaceMaps maps,
            PrototypeWorldAuthoring authoring)
        {
            var grid = maps.Root.GetComponent<Grid>();
            if (grid == null)
            {
                throw new InvalidOperationException("RoadAuthoringGrid is missing its Grid component.");
            }

            grid.cellSize = new Vector3(stage.CellSize, stage.CellSize, 1f);
            EditorUtility.SetDirty(grid);
            PlayerSettings.defaultScreenWidth = stage.OutputWidth;
            PlayerSettings.defaultScreenHeight = stage.OutputHeight;
            var cameraSpawn = authoring.FindSpawn(PrototypeSpawnKind.CameraStart);
            var sceneCamera = cameraSpawn != null ? cameraSpawn.GetComponent<Camera>() : null;
            if (sceneCamera == null)
            {
                throw new InvalidDataException(
                    $"Stage '{stage.StageId}' requires a Camera component on its CAMERA_START spawn.");
            }

            sceneCamera.orthographic = true;
            sceneCamera.orthographicSize = stage.CameraOrthographicSize;
            var controller = sceneCamera.GetComponent<PrototypeCamera2D>();
            if (controller != null)
            {
                controller.ApplyStageDefinition(stage);
                EditorUtility.SetDirty(controller);
            }

            EditorUtility.SetDirty(sceneCamera);
            EditorSceneManager.MarkSceneDirty(maps.Scene);
        }

        private static void ApplySceneSpawns(
            WorkbookModel model,
            PrototypeWorldAuthoring authoring,
            PrototypeStageDefinition stage)
        {
            authoring.RefreshChildren();
            var existing = authoring.Spawns.Where(item => item != null).ToList();
            var definitions = model.Spawns.Where(item => EqualsId(item.StageId, stage.StageId)).ToArray();

            var duplicateSceneId = existing
                .Where(item => !string.IsNullOrWhiteSpace(item.SpawnId))
                .GroupBy(item => item.SpawnId, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicateSceneId != null)
            {
                throw new InvalidOperationException(
                    $"Scene authoring contains duplicate spawn_id '{duplicateSceneId.Key}'. " +
                    "Resolve the duplicate before importing Excel data.");
            }

            var playerObjects = existing.Where(item =>
                item.GetComponent<MagneticSpearPlayer>() != null).ToArray();
            var cameraObjects = existing.Where(item => item.GetComponent<Camera>() != null).ToArray();
            if (playerObjects.Length != 1 || cameraObjects.Length != 1 ||
                ReferenceEquals(playerObjects.FirstOrDefault(), cameraObjects.FirstOrDefault()))
            {
                throw new InvalidOperationException(
                    "Excel import requires exactly one reusable Scene Player and one reusable Scene Camera " +
                    $"before applying StageSpawns; players={playerObjects.Length}, cameras={cameraObjects.Length}.");
            }

            var activePlayer = definitions.Single(item =>
                item.Enabled && item.Kind == PrototypeSpawnKind.Player);
            var activeCamera = definitions.Single(item =>
                item.Enabled && item.Kind == PrototypeSpawnKind.CameraStart);
            var assignments = new Dictionary<PrototypeSpawnDefinition, PrototypeSpawnAuthoring>();
            var used = new HashSet<PrototypeSpawnAuthoring>();
            assignments.Add(activePlayer, playerObjects[0]);
            assignments.Add(activeCamera, cameraObjects[0]);
            used.Add(playerObjects[0]);
            used.Add(cameraObjects[0]);

            foreach (var definition in definitions.Where(item =>
                         !ReferenceEquals(item, activePlayer) && !ReferenceEquals(item, activeCamera)))
            {
                var candidates = existing.Where(item =>
                    !used.Contains(item) && !IsCriticalSpawnObject(item)).ToArray();
                var target = candidates.FirstOrDefault(item =>
                    !string.IsNullOrWhiteSpace(item.SpawnId) &&
                    EqualsId(item.SpawnId, definition.SpawnId));
                if (target == null)
                {
                    var nameMatches = candidates.Where(item =>
                        item.Kind == definition.Kind &&
                        string.Equals(item.gameObject.name, definition.DisplayName,
                            StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (nameMatches.Length > 1)
                    {
                        throw new InvalidOperationException(
                            $"Scene authoring has ambiguous {SpawnKindId(definition.Kind)} markers named " +
                            $"'{definition.DisplayName}'. Assign unique spawn_id values before importing.");
                    }

                    target = nameMatches.FirstOrDefault();
                }

                if (target == null && definitions.Count(item => item.Kind == definition.Kind) == 1)
                {
                    var kindMatches = candidates.Where(item => item.Kind == definition.Kind).ToArray();
                    if (kindMatches.Length > 1)
                    {
                        throw new InvalidOperationException(
                            $"Scene authoring has multiple unmatched {SpawnKindId(definition.Kind)} markers. " +
                            "Assign unique spawn_id values before importing.");
                    }

                    target = kindMatches.FirstOrDefault();
                }

                assignments.Add(definition, target);
                if (target != null)
                {
                    used.Add(target);
                }
            }

            var extras = existing.Where(item => !used.Contains(item)).ToArray();
            var protectedExtra = extras.FirstOrDefault(IsCriticalSpawnObject);
            if (protectedExtra != null)
            {
                throw new InvalidOperationException(
                    $"Refusing to detach unmatched critical spawn object '{protectedExtra.gameObject.name}'. " +
                    "Resolve its Player/Camera component or spawn_id before importing.");
            }

            foreach (var definition in definitions)
            {
                var target = assignments[definition];
                if (target == null)
                {
                    var parentName = definition.Kind is PrototypeSpawnKind.Checkpoint or PrototypeSpawnKind.Tutorial
                        ? "03 CHECKPOINTS AND TUTORIALS"
                        : "02 ACTORS AND CAMERA - MOVE THESE";
                    var targetObject = new GameObject(definition.DisplayName);
                    targetObject.transform.SetParent(EnsureChildGroup(authoring.transform, parentName), false);
                    target = targetObject.AddComponent<PrototypeSpawnAuthoring>();
                }

                target.gameObject.name = definition.DisplayName;
                target.Configure(definition.Kind, definition.Position, definition.AreaSize,
                    definition.EnemyType, definition.Text, definition.SpawnId);
                target.gameObject.SetActive(definition.Enabled);
                EditorUtility.SetDirty(target);
                EditorUtility.SetDirty(target.gameObject);
            }

            if (!assignments[activePlayer].gameObject.activeInHierarchy ||
                assignments[activePlayer].GetComponent<MagneticSpearPlayer>() == null ||
                !assignments[activeCamera].gameObject.activeInHierarchy ||
                assignments[activeCamera].GetComponent<Camera>() == null)
            {
                throw new InvalidOperationException(
                    "The enabled PLAYER and CAMERA_START rows must remain mapped to the reusable " +
                    "Scene Player and Camera components.");
            }

            foreach (var extra in extras)
            {
                RemoveRetiredAuthoringMarker(extra);
            }

            authoring.RefreshChildren();
            var imported = authoring.Spawns.Where(item => item != null).ToArray();
            if (imported.Length != definitions.Length)
            {
                throw new InvalidOperationException(
                    $"StageSpawns import produced {imported.Length} markers; expected {definitions.Length}.");
            }

            foreach (var definition in definitions)
            {
                var matches = imported.Where(item => EqualsId(item.SpawnId, definition.SpawnId)).ToArray();
                if (matches.Length != 1 || matches[0].Kind != definition.Kind ||
                    matches[0].gameObject.activeSelf != definition.Enabled ||
                    definition.Enabled && !matches[0].gameObject.activeInHierarchy)
                {
                    throw new InvalidOperationException(
                        $"StageSpawns row '{definition.StableKey}' did not apply exactly once to the Scene.");
                }
            }

            EditorUtility.SetDirty(authoring);
            EditorSceneManager.MarkSceneDirty(authoring.gameObject.scene);
        }

        private static bool IsCriticalSpawnObject(PrototypeSpawnAuthoring marker)
        {
            return marker != null &&
                   (marker.GetComponentInChildren<MagneticSpearPlayer>(true) != null ||
                    marker.GetComponentInChildren<Camera>(true) != null);
        }

        private static void RemoveRetiredAuthoringMarker(Component marker)
        {
            if (marker == null)
            {
                return;
            }

            var target = marker.gameObject;
            // A deleted Excel row retires only its synchronization marker. Preserve the
            // GameObject even when it looks empty because another serialized object may
            // still reference it; automatic synchronization must not destroy that identity.
            UnityEngine.Object.DestroyImmediate(marker);
            EditorUtility.SetDirty(target);
        }

        private static void ApplyStageObjects(
            WorkbookModel model,
            PrototypeWorldAuthoring authoring,
            PrototypeStageDefinition stage)
        {
            authoring.RefreshChildren();
            var dynamicKinds = new HashSet<PrototypeLevelPieceKind>
            {
                PrototypeLevelPieceKind.MovingPlatform,
                PrototypeLevelPieceKind.LockedDoor,
                PrototypeLevelPieceKind.DoorSwitch
            };
            var existing = authoring.Pieces.Where(item => item != null && dynamicKinds.Contains(item.Kind)).ToList();
            var duplicateSceneId = existing
                .Where(item => !string.IsNullOrWhiteSpace(item.ObjectId))
                .GroupBy(item => item.ObjectId, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicateSceneId != null)
            {
                throw new InvalidOperationException(
                    $"Scene authoring contains duplicate object_id '{duplicateSceneId.Key}'. " +
                    "Resolve the duplicate before importing Excel data.");
            }

            var used = new HashSet<PrototypeLevelPieceAuthoring>();
            var definitions = model.StageObjects.Where(item => EqualsId(item.StageId, stage.StageId)).ToArray();
            var assignments = new Dictionary<PrototypeStageObjectDefinition, PrototypeLevelPieceAuthoring>();
            foreach (var definition in definitions)
            {
                var target = existing.FirstOrDefault(item =>
                                 !used.Contains(item) && !string.IsNullOrWhiteSpace(item.ObjectId) &&
                                 EqualsId(item.ObjectId, definition.ObjectId));
                if (target == null)
                {
                    var nameMatches = existing.Where(item =>
                        !used.Contains(item) && item.Kind == definition.Kind &&
                        string.Equals(item.gameObject.name, definition.DisplayName,
                            StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (nameMatches.Length > 1)
                    {
                        throw new InvalidOperationException(
                            $"Scene authoring has ambiguous {definition.Kind} objects named " +
                            $"'{definition.DisplayName}'. Assign unique object_id values before importing.");
                    }

                    target = nameMatches.FirstOrDefault();
                }

                if (target == null && definitions.Count(item => item.Kind == definition.Kind) == 1)
                {
                    var kindMatches = existing.Where(item =>
                        !used.Contains(item) && item.Kind == definition.Kind).ToArray();
                    if (kindMatches.Length > 1)
                    {
                        throw new InvalidOperationException(
                            $"Scene authoring has multiple unmatched {definition.Kind} objects. " +
                            "Assign unique object_id values before importing.");
                    }

                    target = kindMatches.FirstOrDefault();
                }

                assignments.Add(definition, target);
                if (target != null)
                {
                    used.Add(target);
                }
            }

            var extras = existing.Where(item => !used.Contains(item)).ToArray();
            var byId = new Dictionary<string, PrototypeLevelPieceAuthoring>(StringComparer.OrdinalIgnoreCase);
            foreach (var definition in definitions)
            {
                var target = assignments[definition];
                if (target == null)
                {
                    var targetObject = new GameObject(definition.DisplayName);
                    targetObject.transform.SetParent(
                        EnsureChildGroup(authoring.transform, "01 DYNAMIC OBJECTS - EXCEL"), false);
                    target = targetObject.AddComponent<PrototypeLevelPieceAuthoring>();
                }

                target.gameObject.name = definition.DisplayName;
                Transform destination = null;
                if (definition.Kind == PrototypeLevelPieceKind.MovingPlatform)
                {
                    destination = target.Target;
                    if (destination == null)
                    {
                        var destinationObject = new GameObject($"{definition.DisplayName} - End Handle");
                        destinationObject.transform.SetParent(target.transform.parent, false);
                        destination = destinationObject.transform;
                    }

                    destination.position = new Vector3(definition.TargetPosition.x,
                        definition.TargetPosition.y, destination.position.z);
                    EditorUtility.SetDirty(destination.gameObject);
                }

                target.Configure(definition.Kind, definition.Position, definition.Size, definition.Color,
                    definition.PassThroughPlayer, destination, null, definition.Rotation,
                    definition.ObjectId, definition.MoveSpeed);
                target.gameObject.SetActive(definition.Enabled);
                byId[definition.ObjectId] = target;
                EditorUtility.SetDirty(target);
                EditorUtility.SetDirty(target.gameObject);
            }

            foreach (var definition in definitions.Where(item => item.Kind == PrototypeLevelPieceKind.DoorSwitch))
            {
                if (byId.TryGetValue(definition.ObjectId, out var source) &&
                    byId.TryGetValue(definition.LinkedObjectId, out var linked))
                {
                    source.SetLinkedPiece(linked);
                    EditorUtility.SetDirty(source);
                }
            }

            foreach (var extra in extras)
            {
                RemoveRetiredAuthoringMarker(extra);
            }

            authoring.RefreshChildren();
            var imported = authoring.Pieces.Where(item =>
                item != null && dynamicKinds.Contains(item.Kind)).ToArray();
            if (imported.Length != definitions.Length)
            {
                throw new InvalidOperationException(
                    $"StageObjects import produced {imported.Length} dynamic objects; expected {definitions.Length}.");
            }

            foreach (var definition in definitions)
            {
                var matches = imported.Where(item => EqualsId(item.ObjectId, definition.ObjectId)).ToArray();
                if (matches.Length != 1 || matches[0].Kind != definition.Kind ||
                    matches[0].gameObject.activeSelf != definition.Enabled ||
                    definition.Enabled && !matches[0].gameObject.activeInHierarchy)
                {
                    throw new InvalidOperationException(
                        $"StageObjects row '{definition.StableKey}' did not apply exactly once to the Scene.");
                }
            }

            EditorUtility.SetDirty(authoring);
            EditorSceneManager.MarkSceneDirty(authoring.gameObject.scene);
        }

        private static Transform EnsureChildGroup(Transform parent, string name)
        {
            var found = parent.Find(name);
            if (found != null) return found;
            var group = new GameObject(name).transform;
            group.SetParent(parent, false);
            return group;
        }

        private static void ApplyBackground(
            WorkbookModel model,
            Scene scene,
            PrototypeWorldAuthoring authoring,
            PrototypeStageBackgroundDefinition settings)
        {
            if (!EqualsId(settings.StageId, authoring.StageId))
            {
                throw new InvalidDataException(
                    $"Background stage '{settings.StageId}' does not match Scene stage '{authoring.StageId}'.");
            }

            authoring.ConfigureStage(authoring.StageId, settings.Theme);
            EditorUtility.SetDirty(authoring);
            PrototypeBackgroundZones.Configure(authoring);

            // Use the public scene synchronization path so exact hierarchy names,
            // sprites, repeat tiles, and stage visibility remain owned by the build pipeline.
            PrototypeBuildPipeline.SyncStageParallaxBackgroundFromCli();
            var parallax = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<PrototypeParallaxBackground>(true))
                .FirstOrDefault();
            if (parallax == null)
            {
                throw new InvalidOperationException("The synchronized Scene parallax component is missing.");
            }

            parallax.ApplyGameDatabaseSettings(authoring);
            ApplyBackgroundPreviewSettings(authoring, parallax, settings);
            EditorUtility.SetDirty(parallax);
            EditorSceneManager.MarkSceneDirty(scene);
        }

        private static void ApplyBackgroundPreviewSettings(
            PrototypeWorldAuthoring authoring,
            PrototypeParallaxBackground parallax,
            PrototypeStageBackgroundDefinition settings)
        {
            var cameraSpawn = authoring.FindSpawn(PrototypeSpawnKind.CameraStart);
            var cameraPosition = cameraSpawn != null
                ? (Vector2)cameraSpawn.transform.position
                : new Vector2(-5.5f, 4f);
            var stageAnchor = PrototypeBackgroundZones.GetAnchor(settings.Theme, cameraPosition);

            ApplyThemePreview(parallax.transform, PrototypeParallaxBackground.UndergroundThemeRootName,
                PrototypeBackgroundTheme.UndergroundMarket,
                cameraPosition, stageAnchor, settings);
            ApplyThemePreview(parallax.transform, PrototypeParallaxBackground.IndustrialThemeRootName,
                PrototypeBackgroundTheme.IndustrialPort,
                cameraPosition, stageAnchor, settings);
            ApplyThemePreview(parallax.transform, PrototypeParallaxBackground.BusanThemeRootName,
                PrototypeBackgroundTheme.BusanHarbor,
                cameraPosition, stageAnchor, settings);
        }

        private static void ApplyThemePreview(
            Transform parallaxRoot,
            string rootName,
            PrototypeBackgroundTheme theme,
            Vector2 cameraPosition,
            Vector2 stageAnchor,
            PrototypeStageBackgroundDefinition settings)
        {
            var themeRoot = parallaxRoot.Find(rootName);
            if (themeRoot == null)
            {
                throw new InvalidOperationException($"Synchronized parallax theme root is missing: {rootName}");
            }

            var visible = settings.Theme == theme;
            ApplyLayerPreview(themeRoot, PrototypeParallaxBackground.FarLayerName,
                settings.FarScroll, settings.FarAlpha, settings.Tint,
                visible, cameraPosition, stageAnchor, settings.AnchorOffset);
            ApplyLayerPreview(themeRoot, PrototypeParallaxBackground.MidLayerName,
                settings.MidScroll, settings.MidAlpha,
                Color.Lerp(settings.Tint, Color.black, 0.06f),
                visible, cameraPosition, stageAnchor, settings.AnchorOffset);
            ApplyLayerPreview(themeRoot, PrototypeParallaxBackground.NearLayerName,
                settings.NearScroll, settings.NearAlpha,
                Color.Lerp(settings.Tint, Color.black, 0.12f),
                visible, cameraPosition, stageAnchor, settings.AnchorOffset);
        }

        private static void ApplyLayerPreview(
            Transform themeRoot,
            string layerName,
            Vector2 scroll,
            float alpha,
            Color tint,
            bool visible,
            Vector2 cameraPosition,
            Vector2 stageAnchor,
            Vector2 positionOffset)
        {
            var layer = themeRoot.Find(layerName);
            if (layer == null)
            {
                throw new InvalidOperationException(
                    $"Synchronized parallax layer is missing: {themeRoot.name}/{layerName}");
            }

            var position = PrototypeParallaxBackground.CalculateAnchoredLayerCenter(
                               cameraPosition, stageAnchor, scroll.x, scroll.y) +
                           positionOffset;
            position = PrototypeParallaxBackground.SnapToPresentationGrid(position);
            layer.position = new Vector3(position.x, position.y, 0f);
            foreach (var renderer in layer.GetComponentsInChildren<SpriteRenderer>(true))
            {
                renderer.enabled = true;
                renderer.color = new Color(tint.r, tint.g, tint.b, visible ? alpha : 0f);
                EditorUtility.SetDirty(renderer);
            }

            EditorUtility.SetDirty(layer.gameObject);
        }

        private static int RemoveTemporaryAuthoringRenderers(PrototypeWorldAuthoring authoring)
        {
            authoring.RefreshChildren();
            var renderers = new List<SpriteRenderer>();
            renderers.AddRange(authoring.Pieces
                .Where(item => item != null)
                .Select(item => item.GetComponent<SpriteRenderer>())
                .Where(IsLegacyBuiltInPreview));
            renderers.AddRange(authoring.Spawns
                .Where(item => item != null && item.Kind != PrototypeSpawnKind.Player)
                .Select(item => item.GetComponent<SpriteRenderer>())
                .Where(IsLegacyBuiltInPreview));

            foreach (var renderer in renderers.Distinct().ToArray())
            {
                UnityEngine.Object.DestroyImmediate(renderer);
            }

            if (renderers.Count > 0)
            {
                EditorUtility.SetDirty(authoring.gameObject);
                EditorSceneManager.MarkSceneDirty(authoring.gameObject.scene);
            }

            return renderers.Distinct().Count();
        }

        private static bool IsLegacyBuiltInPreview(SpriteRenderer renderer)
        {
            if (renderer == null || renderer.sprite == null)
            {
                return false;
            }

            var path = AssetDatabase.GetAssetPath(renderer.sprite).Replace('\\', '/');
            return string.Equals(path, "Resources/unity_builtin_extra", StringComparison.OrdinalIgnoreCase) &&
                   (renderer.sprite.name.IndexOf("UISprite", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    renderer.sprite.name.IndexOf("Background", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static void ValidatePlayerPreviewPreserved(PrototypeWorldAuthoring authoring)
        {
            var player = authoring.FindSpawn(PrototypeSpawnKind.Player);
            var previewRoot = player != null ? player.transform.Find(PlayerPreviewRootName) : null;
            var previewCount = previewRoot != null
                ? previewRoot.GetComponentsInChildren<SpriteRenderer>(true).Length
                : 0;
            if (previewCount != 7)
            {
                throw new InvalidOperationException(
                    $"The editable Player preview must retain exactly seven SpriteRenderer parts; found {previewCount}.");
            }

            var remainingTemporary = authoring.Pieces.Count(item =>
                                         item != null && IsLegacyBuiltInPreview(item.GetComponent<SpriteRenderer>())) +
                                     authoring.Spawns.Count(item =>
                                         item != null && item.Kind != PrototypeSpawnKind.Player &&
                                         IsLegacyBuiltInPreview(item.GetComponent<SpriteRenderer>()));
            if (remainingTemporary != 0)
            {
                throw new InvalidOperationException(
                    $"Temporary level/spawn SpriteRenderers remain after database synchronization: {remainingTemporary}.");
            }
        }

        private static List<PrototypeTilePlacementRecord> MergeVisualTilemapIntoPlacements(
            WorkbookModel model,
            SurfaceMaps maps,
            string stageId)
        {
            var surfaces = model.Surfaces.ToDictionary(item => item.SurfaceId,
                StringComparer.OrdinalIgnoreCase);
            var stage = RequireStage(model, stageId);
            var visualCells = GetOccupiedCells(maps.Visual).ToDictionary(item => item.Position);
            var merged = model.TilePlacements
                .Where(item => !EqualsId(item.StageId, stageId))
                .ToList();
            var claimedVisualCells = new HashSet<Vector3Int>();

            foreach (var existing in model.TilePlacements.Where(item => EqualsId(item.StageId, stageId)))
            {
                if (!surfaces.TryGetValue(existing.SurfaceId, out var surface))
                {
                    throw new InvalidDataException(
                        $"Existing placement '{existing.StableKey}' references unknown surface '{existing.SurfaceId}'.");
                }

                var expectedVisual = ResolveVisualTile(model, stage, existing, surface);
                if (expectedVisual == null)
                {
                    if (visualCells.ContainsKey(existing.Cell))
                    {
                        throw new InvalidDataException(
                            $"RoadVisualTilemap cell {existing.Cell} overlaps Excel-only NONE surface '{existing.SurfaceId}'. " +
                            "Change that surface in Excel before painting a visual tile there.");
                    }

                    merged.Add(existing);
                    continue;
                }

                if (!visualCells.TryGetValue(existing.Cell, out var visualCell))
                {
                    // Removing a visible tile in Unity removes its placement record.
                    continue;
                }

                var tileId = InferVisualTileId(model, stage, visualCell.Tile, existing, surface);
                var transform = ReadTileTransform(visualCell.Matrix, existing.Cell);
                var updated = new PrototypeTilePlacementRecord();
                updated.Configure(stageId, stage.DefaultLayerId, existing.Cell, tileId, existing.SurfaceId,
                    transform.Rotation, transform.FlipX, true, existing.SourceName, existing.Notes);
                merged.Add(updated);
                claimedVisualCells.Add(existing.Cell);
            }

            foreach (var visualCell in visualCells.Values.OrderBy(item => item.Position.y)
                         .ThenBy(item => item.Position.x))
            {
                if (claimedVisualCells.Contains(visualCell.Position))
                {
                    continue;
                }

                if (!surfaces.TryGetValue(stage.DefaultSurfaceId, out var defaultSurface))
                {
                    throw new InvalidDataException($"SurfaceTypes is missing '{stage.DefaultSurfaceId}'.");
                }

                var temporary = new PrototypeTilePlacementRecord();
                temporary.Configure(stageId, stage.DefaultLayerId, visualCell.Position, "AUTO", stage.DefaultSurfaceId,
                    0, false, true, "UNITY_TILEMAP", "Auto-added from RoadVisualTilemap");
                var tileId = InferVisualTileId(model, stage, visualCell.Tile, temporary, defaultSurface);
                var transform = ReadTileTransform(visualCell.Matrix, visualCell.Position);
                temporary.Configure(stageId, stage.DefaultLayerId, visualCell.Position, tileId, stage.DefaultSurfaceId,
                    transform.Rotation, transform.FlipX, true,
                    "UNITY_TILEMAP", "Auto-added from RoadVisualTilemap");
                merged.Add(temporary);
            }

            return merged
                .OrderBy(item => item.StageId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.LayerId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Cell.y)
                .ThenBy(item => item.Cell.x)
                .ThenBy(item => item.Cell.z)
                .ToList();
        }

        private static string InferVisualTileId(
            WorkbookModel model,
            PrototypeStageDefinition stage,
            TileBase tile,
            PrototypeTilePlacementRecord existing,
            PrototypeSurfaceDefinition surface)
        {
            var expected = ResolveVisualTile(model, stage, existing, surface);
            if (tile == expected)
            {
                return existing.TileId;
            }

            if (tile is CompactRoadConnectedRuleTile || tile is RuleOverrideTile)
            {
                var surfaceDefault = NormalizeVisualId(surface.VisualTileId);
                if (surfaceDefault != "AUTO")
                {
                    throw new InvalidDataException(
                        $"Surface '{surface.SurfaceId}' defaults to {surfaceDefault}; its AUTO value cannot encode a RuleTile override.");
                }

                return "AUTO";
            }

            var path = AssetDatabase.GetAssetPath(tile).Replace('\\', '/');
            var match = Regex.Match(path, @"_CompactRoad_Feature_(0[1-4])\.asset$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (match.Success)
            {
                return $"FEATURE_{match.Groups[1].Value}";
            }

            throw new InvalidDataException(
                $"RoadVisualTilemap contains an unsupported tile at {existing.Cell}: " +
                $"{(string.IsNullOrEmpty(path) ? tile.name : path)}. Use the CompactRoad RuleTile or FEATURE_01..04.");
        }

        private static List<PrototypeStageBackgroundDefinition> MergeSceneBackgroundIntoDefinitions(
            IReadOnlyList<PrototypeStageBackgroundDefinition> definitions,
            PrototypeWorldAuthoring authoring,
            string stageId)
        {
            var result = new List<PrototypeStageBackgroundDefinition>();
            var replaced = false;
            foreach (var existing in definitions)
            {
                if (!EqualsId(existing.StageId, stageId))
                {
                    result.Add(existing);
                    continue;
                }

                var updated = new PrototypeStageBackgroundDefinition();
                updated.Configure(stageId, authoring.StageBackgroundTheme, existing.AnchorOffset,
                    existing.FarScroll, existing.FarAlpha, existing.MidScroll, existing.MidAlpha,
                    existing.NearScroll, existing.NearAlpha, existing.Tint, existing.Notes);
                result.Add(updated);
                replaced = true;
            }

            if (!replaced)
            {
                var created = PrototypeStageBackgroundDefinition.CreateDefault(stageId);
                var updated = new PrototypeStageBackgroundDefinition();
                updated.Configure(stageId, authoring.StageBackgroundTheme, created.AnchorOffset,
                    created.FarScroll, created.FarAlpha, created.MidScroll, created.MidAlpha,
                    created.NearScroll, created.NearAlpha, created.Tint, created.Notes);
                result.Add(updated);
            }

            return result.OrderBy(item => item.StageId, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static List<PrototypeStageDefinition> MergeSceneStageIntoDefinitions(
            IReadOnlyList<PrototypeStageDefinition> definitions,
            PrototypeWorldAuthoring authoring,
            string stageId)
        {
            var result = new List<PrototypeStageDefinition>(definitions.Count);
            var cameraSpawn = authoring.FindSpawn(PrototypeSpawnKind.CameraStart);
            var sceneCamera = cameraSpawn != null ? cameraSpawn.GetComponent<Camera>() : null;
            var grid = authoring.gameObject.scene.GetRootGameObjects()
                .FirstOrDefault(item => item.name == PrototypeBuildPipeline.RoadAuthoringGridName)
                ?.GetComponent<Grid>();
            foreach (var existing in definitions)
            {
                if (!EqualsId(existing.StageId, stageId))
                {
                    result.Add(existing);
                    continue;
                }

                var updated = new PrototypeStageDefinition();
                updated.Configure(existing.StageId, existing.DisplayName, authoring.gameObject.scene.path,
                    existing.Enabled,
                    grid != null ? grid.cellSize.x : existing.CellSize,
                    existing.DefaultSurfaceId, existing.DefaultLayerId, existing.TileThemeId,
                    existing.InternalWidth, existing.InternalHeight, existing.OutputWidth, existing.OutputHeight,
                    sceneCamera != null ? sceneCamera.orthographicSize : existing.CameraOrthographicSize,
                    existing.CameraMinX, existing.CameraMaxX, existing.CameraMinY, existing.CameraMaxY,
                    existing.Notes);
                result.Add(updated);
            }

            return result.OrderBy(item => item.StageId, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static List<PrototypeSpawnDefinition> MergeSceneSpawnsIntoDefinitions(
            IReadOnlyList<PrototypeSpawnDefinition> definitions,
            PrototypeWorldAuthoring authoring,
            string stageId)
        {
            var result = definitions.Where(item => !EqualsId(item.StageId, stageId)).ToList();
            var previous = definitions.Where(item => EqualsId(item.StageId, stageId)).ToArray();
            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            authoring.RefreshChildren();
            foreach (var spawn in authoring.Spawns.Where(item => item != null)
                         .OrderBy(item => item.Kind).ThenBy(item => item.gameObject.name, StringComparer.OrdinalIgnoreCase))
            {
                var id = NormalizeOptionalId(spawn.SpawnId);
                if (string.IsNullOrEmpty(id))
                {
                    id = previous.FirstOrDefault(item => item.Kind == spawn.Kind &&
                                                         item.DisplayName == spawn.gameObject.name)?.SpawnId;
                }

                id = EnsureUniqueId(id, spawn.gameObject.name, "SPAWN", usedIds);
                spawn.SetSpawnId(id);
                EditorUtility.SetDirty(spawn);
                var old = previous.FirstOrDefault(item => EqualsId(item.SpawnId, id));
                var definition = new PrototypeSpawnDefinition();
                definition.Configure(stageId, id, spawn.gameObject.name, spawn.Kind, spawn.Position,
                    spawn.AreaSize, spawn.EnemyType, spawn.Text, spawn.gameObject.activeSelf,
                    old?.Notes ?? string.Empty);
                result.Add(definition);
            }

            authoring.RefreshChildren();
            return result.OrderBy(item => item.StageId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Kind).ThenBy(item => item.SpawnId, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static List<PrototypeStageObjectDefinition> MergeSceneObjectsIntoDefinitions(
            IReadOnlyList<PrototypeStageObjectDefinition> definitions,
            PrototypeWorldAuthoring authoring,
            string stageId)
        {
            var result = definitions.Where(item => !EqualsId(item.StageId, stageId)).ToList();
            var previous = definitions.Where(item => EqualsId(item.StageId, stageId)).ToArray();
            var dynamicKinds = new HashSet<PrototypeLevelPieceKind>
            {
                PrototypeLevelPieceKind.MovingPlatform,
                PrototypeLevelPieceKind.LockedDoor,
                PrototypeLevelPieceKind.DoorSwitch
            };
            authoring.RefreshChildren();
            var pieces = authoring.Pieces.Where(item => item != null && dynamicKinds.Contains(item.Kind))
                .OrderBy(item => item.Kind).ThenBy(item => item.gameObject.name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var piece in pieces)
            {
                var id = NormalizeOptionalId(piece.ObjectId);
                if (string.IsNullOrEmpty(id))
                {
                    id = previous.FirstOrDefault(item => item.Kind == piece.Kind &&
                                                         item.DisplayName == piece.gameObject.name)?.ObjectId;
                }

                id = EnsureUniqueId(id, piece.gameObject.name, "OBJECT", usedIds);
                piece.SetObjectId(id);
                EditorUtility.SetDirty(piece);
            }

            foreach (var piece in pieces)
            {
                var old = previous.FirstOrDefault(item => EqualsId(item.ObjectId, piece.ObjectId));
                var targetPosition = piece.Target != null ? (Vector2)piece.Target.position : piece.WorldPosition;
                var linkedId = piece.LinkedPiece != null ? NormalizeOptionalId(piece.LinkedPiece.ObjectId) : string.Empty;
                var definition = new PrototypeStageObjectDefinition();
                definition.Configure(stageId, piece.ObjectId, piece.gameObject.name, piece.Kind,
                    piece.WorldPosition, piece.WorldSize, piece.WorldRotation.eulerAngles.z, piece.Color,
                    targetPosition, linkedId, piece.MoveSpeed, piece.PassThroughPlayer,
                    piece.gameObject.activeSelf, old?.Notes ?? string.Empty);
                result.Add(definition);
            }

            authoring.RefreshChildren();
            return result.OrderBy(item => item.StageId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Kind).ThenBy(item => item.ObjectId, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static void MergeUnityGameplayData(WorkbookModel model, PrototypeGameDatabase database)
        {
            if (database == null || database.SchemaVersion != CurrentSchemaVersion)
            {
                return;
            }

            var workbookDialogues = model.Dialogues.ToDictionary(
                item => item.StableKey, item => item, StringComparer.OrdinalIgnoreCase);
            var mergedDialogues = new List<PrototypeDialogueDefinition>(database.Dialogues.Count);
            foreach (var databaseDialogue in database.Dialogues)
            {
                if (databaseDialogue == null)
                {
                    continue;
                }

                var chosenText = databaseDialogue.Text;
                if (workbookDialogues.TryGetValue(databaseDialogue.StableKey, out var workbookDialogue))
                {
                    var sceneSpawn = model.Spawns.FirstOrDefault(item =>
                        EqualsId(item.SpawnId, databaseDialogue.DialogueId) &&
                        (string.IsNullOrWhiteSpace(databaseDialogue.StageId) ||
                         EqualsId(item.StageId, databaseDialogue.StageId)) &&
                        item.Kind is PrototypeSpawnKind.Checkpoint or PrototypeSpawnKind.Tutorial);
                    if (sceneSpawn != null)
                    {
                        var databaseChanged = !string.Equals(
                            databaseDialogue.Text, workbookDialogue.Text, StringComparison.Ordinal);
                        var sceneChanged = !string.Equals(
                            sceneSpawn.Text, workbookDialogue.Text, StringComparison.Ordinal);
                        if (databaseChanged && sceneChanged &&
                            !string.Equals(databaseDialogue.Text, sceneSpawn.Text, StringComparison.Ordinal))
                        {
                            throw new InvalidDataException(
                                $"Dialogue '{databaseDialogue.StableKey}' was changed differently in the database asset and Scene spawn. Resolve one side before exporting.");
                        }

                        if (!databaseChanged && sceneChanged)
                        {
                            chosenText = sceneSpawn.Text;
                        }
                    }
                }

                if (string.Equals(chosenText, databaseDialogue.Text, StringComparison.Ordinal))
                {
                    mergedDialogues.Add(databaseDialogue);
                    continue;
                }

                var updated = new PrototypeDialogueDefinition();
                updated.Configure(databaseDialogue.DialogueId, databaseDialogue.StageId,
                    databaseDialogue.DisplayName, databaseDialogue.Category, chosenText,
                    databaseDialogue.Duration, databaseDialogue.Enabled, databaseDialogue.Notes);
                mergedDialogues.Add(updated);
            }

            model.PlayerMovements = database.PlayerMovements.Where(item => item != null).ToList();
            model.PlayerCombats = database.PlayerCombats.Where(item => item != null).ToList();
            model.EnemyStats = database.EnemyStats.Where(item => item != null).ToList();
            model.Items = database.Items.Where(item => item != null).ToList();
            model.Dialogues = mergedDialogues;
            model.Sounds = database.Sounds.Where(item => item != null)
                .Select(CloneSoundForExport).ToList();
        }

        private static void EnsureSceneSpawnDialogues(
            WorkbookModel model,
            PrototypeWorldAuthoring authoring,
            string stageId)
        {
            // Scene placement and duplication create a spawn before a matching
            // dialogue exists. Complete that new record during export, including
            // disabled markers because the XLSX reader validates those as well.
            // Existing stage/global dialogue settings and explicit edits have
            // already been merged above and must never be replaced by defaults.
            foreach (var spawn in model.Spawns.Where(item => EqualsId(item.StageId, stageId) &&
                         item.Kind is PrototypeSpawnKind.Checkpoint or PrototypeSpawnKind.Tutorial))
            {
                if (model.Dialogues.Any(item => EqualsId(item.DialogueId, spawn.SpawnId) &&
                        (string.IsNullOrWhiteSpace(item.StageId) || EqualsId(item.StageId, spawn.StageId))))
                {
                    continue;
                }

                var text = string.IsNullOrWhiteSpace(spawn.Text) ? spawn.DisplayName : spawn.Text;
                if (string.IsNullOrWhiteSpace(text))
                {
                    text = spawn.Kind == PrototypeSpawnKind.Checkpoint ? "체크포인트" : "안내 문구를 입력하세요.";
                }

                if (!string.Equals(text, spawn.Text, StringComparison.Ordinal))
                {
                    // Keep Scene, StageSpawns, and Dialogues text identical so a
                    // subsequent import cannot change the exported content hash.
                    spawn.Configure(spawn.StageId, spawn.SpawnId, spawn.DisplayName, spawn.Kind,
                        spawn.Position, spawn.AreaSize, spawn.EnemyType, text, spawn.Enabled, spawn.Notes);
                    var marker = authoring.Spawns.FirstOrDefault(item => item != null &&
                        EqualsId(item.SpawnId, spawn.SpawnId));
                    if (marker != null)
                    {
                        marker.Configure(marker.Kind, marker.Position, marker.AreaSize,
                            marker.EnemyType, text, marker.SpawnId);
                        EditorUtility.SetDirty(marker);
                    }
                }

                var checkpoint = spawn.Kind == PrototypeSpawnKind.Checkpoint;
                var dialogue = new PrototypeDialogueDefinition();
                dialogue.Configure(spawn.SpawnId, spawn.StageId, spawn.DisplayName,
                    checkpoint ? PrototypeDialogueCategory.Checkpoint : PrototypeDialogueCategory.Tutorial,
                    text, checkpoint ? 2.5f : 6f, true,
                    "Unity에서 추가한 배치의 안내 문구입니다. 문구와 표시 시간은 대사 시트에서 수정하세요.");
                model.Dialogues.Add(dialogue);
            }
        }

        private static PrototypeSoundDefinition CloneSoundForExport(PrototypeSoundDefinition source)
        {
            var assetPath = source.Clip != null
                ? AssetDatabase.GetAssetPath(source.Clip)
                : source.AssetPath;
            var clone = new PrototypeSoundDefinition();
            clone.Configure(source.Sound, source.SoundId, source.DisplayName, source.SourceType,
                assetPath, source.Clip, source.Volume, source.Pitch, source.SpatialBlend,
                source.ToneFrequencyHz, source.ToneSweep, source.ToneDurationSeconds,
                source.ToneAmplitude, source.ToneEnvelopePower, source.ToneSampleRate,
                source.Enabled, source.Notes);
            return clone;
        }

        private static string EnsureUniqueId(
            string candidate,
            string displayName,
            string fallbackPrefix,
            HashSet<string> usedIds)
        {
            var baseId = string.IsNullOrWhiteSpace(candidate)
                ? Regex.Replace((displayName ?? string.Empty).ToUpperInvariant(), "[^A-Z0-9]+", "_").Trim('_')
                : NormalizeId(candidate);
            if (string.IsNullOrEmpty(baseId)) baseId = fallbackPrefix;
            var id = baseId;
            for (var suffix = 2; !usedIds.Add(id); suffix++) id = $"{baseId}_{suffix}";
            return id;
        }

        private static void WriteWorkbookTables(WorkbookModel model)
        {
            PrototypeGameDbXlsx.WriteTables(WorkbookAbsolutePath, new[]
            {
                new PrototypeGameDbXlsx.TableWriteRequest(StageSheetName, StageWorkbookHeaders,
                    model.Stages.Select(ToStageRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(TileCatalogSheetName, TileCatalogWorkbookHeaders,
                    model.TileAssets.Select(ToTileAssetRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(SurfaceSheetName, SurfaceWorkbookHeaders,
                    model.Surfaces.Select(ToSurfaceRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(PlacementSheetName, PlacementWorkbookHeaders,
                    model.TilePlacements.Select(ToPlacementRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(BackgroundThemeSheetName,
                    BackgroundThemeWorkbookHeaders,
                    model.BackgroundThemes.Select(ToBackgroundThemeRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(BackgroundSheetName, BackgroundWorkbookHeaders,
                    model.Backgrounds.Select(ToBackgroundRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(SpawnSheetName, SpawnWorkbookHeaders,
                    model.Spawns.Select(ToSpawnRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(StageObjectSheetName, StageObjectWorkbookHeaders,
                    model.StageObjects.Select(ToStageObjectRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(PlayerMovementSheetName,
                    PlayerMovementWorkbookHeaders, model.PlayerMovements.Select(ToPlayerMovementRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(PlayerCombatSheetName,
                    PlayerCombatWorkbookHeaders, model.PlayerCombats.Select(ToPlayerCombatRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(EnemyStatSheetName,
                    EnemyStatWorkbookHeaders, model.EnemyStats.Select(ToEnemyStatRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(ItemSheetName,
                    ItemWorkbookHeaders, model.Items.Select(ToItemRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(DialogueSheetName,
                    DialogueWorkbookHeaders, model.Dialogues.Select(ToDialogueRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(SoundSheetName,
                    SoundWorkbookHeaders, model.Sounds.Select(ToSoundRow)),
                new PrototypeGameDbXlsx.TableWriteRequest(MetaSheetName, MetaWorkbookHeaders,
                    BuildMetaRows(model.Meta))
            });
        }

        private static IReadOnlyList<object> ToStageRow(PrototypeStageDefinition item)
        {
            return new object[]
            {
                ToWorkbookToken(item.StageId), ToWorkbookHumanText(item.DisplayName), item.ScenePath,
                ToWorkbookBooleanLabel(item.Enabled), item.CellSize,
                ToWorkbookToken(item.DefaultSurfaceId), ToWorkbookToken(item.DefaultLayerId),
                ToWorkbookToken(item.TileThemeId),
                item.InternalWidth, item.InternalHeight, item.OutputWidth, item.OutputHeight,
                item.CameraOrthographicSize, item.CameraMinX, item.CameraMaxX,
                item.CameraMinY, item.CameraMaxY, ToWorkbookHumanText(item.Notes)
            };
        }

        private static IReadOnlyList<object> ToTileAssetRow(PrototypeTileAssetDefinition item)
        {
            return new object[]
            {
                ToWorkbookToken(item.TileThemeId), ToWorkbookToken(item.TileId),
                ToWorkbookHumanText(item.DisplayName), item.AssetPath,
                ToWorkbookBooleanLabel(item.Enabled), ToWorkbookHumanText(item.Notes)
            };
        }

        private static IReadOnlyList<object> ToSurfaceRow(PrototypeSurfaceDefinition item)
        {
            return new object[]
            {
                ToWorkbookToken(item.SurfaceId), ToWorkbookHumanText(item.DisplayName),
                ToWorkbookToken(item.TerrainRole.ToString().ToUpperInvariant()),
                ToWorkbookBooleanLabel(item.PlayerCollision), ToWorkbookBooleanLabel(item.Grounded),
                ToWorkbookBooleanLabel(item.SpearAnchor), ToWorkbookBooleanLabel(item.IsTrigger),
                ToWorkbookBooleanLabel(item.Hazard), ToWorkbookToken(item.VisualTileId),
                ToWorkbookHumanText(item.Notes)
            };
        }

        private static IReadOnlyList<object> ToBackgroundThemeRow(PrototypeBackgroundThemeDefinition item)
        {
            return new object[]
            {
                ToWorkbookToken(item.ThemeId), ToWorkbookHumanText(item.DisplayName),
                item.FarAssetPath, item.MidAssetPath, item.NearAssetPath,
                item.TargetWidth, item.FarSortingOrder, item.MidSortingOrder, item.NearSortingOrder,
                ToWorkbookBooleanLabel(item.Enabled), ToWorkbookHumanText(item.Notes)
            };
        }

        private static IReadOnlyList<object> ToSpawnRow(PrototypeSpawnDefinition item)
        {
            return new object[]
            {
                ToWorkbookToken(item.StageId), ToWorkbookToken(item.SpawnId),
                ToWorkbookHumanText(item.DisplayName), ToWorkbookToken(SpawnKindId(item.Kind)),
                item.Position.x, item.Position.y, item.AreaSize.x, item.AreaSize.y,
                ToWorkbookToken(EnemyTypeId(item)), ToWorkbookHumanText(item.Text),
                ToWorkbookBooleanLabel(item.Enabled), ToWorkbookHumanText(item.Notes)
            };
        }

        private static IReadOnlyList<object> ToStageObjectRow(PrototypeStageObjectDefinition item)
        {
            var hasTarget = item.Kind == PrototypeLevelPieceKind.MovingPlatform;
            return new object[]
            {
                ToWorkbookToken(item.StageId), ToWorkbookToken(item.ObjectId),
                ToWorkbookHumanText(item.DisplayName), ToWorkbookToken(StageObjectKindId(item.Kind)),
                item.Position.x, item.Position.y, item.Size.x, item.Size.y, item.Rotation,
                $"#{ColorUtility.ToHtmlStringRGBA(item.Color)}",
                hasTarget ? item.TargetPosition.x : string.Empty,
                hasTarget ? item.TargetPosition.y : string.Empty,
                ToWorkbookToken(item.LinkedObjectId), item.MoveSpeed,
                ToWorkbookBooleanLabel(item.PassThroughPlayer), ToWorkbookBooleanLabel(item.Enabled),
                ToWorkbookHumanText(item.Notes)
            };
        }

        private static IReadOnlyList<object> ToPlacementRow(PrototypeTilePlacementRecord item)
        {
            return new object[]
            {
                ToWorkbookToken(item.StageId), ToWorkbookToken(item.LayerId),
                item.Cell.x, item.Cell.y, item.Cell.z, ToWorkbookToken(item.TileId),
                ToWorkbookToken(item.SurfaceId), item.Rotation, ToWorkbookBooleanLabel(item.FlipX),
                ToWorkbookBooleanLabel(item.Enabled), ToWorkbookHumanText(item.SourceName),
                ToWorkbookHumanText(item.Notes)
            };
        }

        private static IReadOnlyList<object> ToBackgroundRow(PrototypeStageBackgroundDefinition item)
        {
            return new object[]
            {
                ToWorkbookToken(item.StageId),
                ToWorkbookToken(BackgroundThemeId(item.Theme)),
                item.AnchorOffset.x,
                item.AnchorOffset.y,
                item.FarScroll.x,
                item.FarScroll.y,
                item.FarAlpha,
                item.MidScroll.x,
                item.MidScroll.y,
                item.MidAlpha,
                item.NearScroll.x,
                item.NearScroll.y,
                item.NearAlpha,
                $"#{ColorUtility.ToHtmlStringRGB(item.Tint)}",
                ToWorkbookHumanText(item.Notes)
            };
        }

        private static IReadOnlyList<object> ToPlayerMovementRow(PrototypePlayerMovementDefinition item)
        {
            return new object[]
            {
                ToWorkbookToken(item.StageId), ToWorkbookToken(item.ProfileId),
                ToWorkbookHumanText(item.DisplayName), item.RunSpeed, item.GroundAccelerationTime,
                item.AirAcceleration, item.JumpVelocity, item.DoubleJumpVelocity,
                item.JumpReleaseMultiplier, item.CoyoteTime, item.JumpBufferTime,
                item.DashDistance, item.DashDuration, item.DashCooldown, item.GravityScale,
                item.PullGravityScale, item.PullSpeed, item.PullAcceleration, item.PullTurnDegrees,
                item.PullInputInfluence, item.ArrivalRadius, item.ArrivalChoiceWindow,
                item.GroundProbeOffsetY, item.GroundProbeRadius, ToWorkbookBooleanLabel(item.Enabled),
                ToWorkbookHumanText(item.Notes)
            };
        }

        private static IReadOnlyList<object> ToPlayerCombatRow(PrototypePlayerCombatDefinition item)
        {
            return new object[]
            {
                ToWorkbookToken(item.StageId), ToWorkbookToken(item.ProfileId),
                ToWorkbookHumanText(item.DisplayName), item.MaxHealth, item.InvulnerabilityTime,
                item.RespawnInvulnerabilityTime, item.HurtKnockbackX, item.HurtKnockbackYMin,
                item.AttackBufferTime, item.NormalDamage, item.NormalRadius, item.NormalHitStop,
                item.NormalCooldown, item.ChargeTime, item.ChargedDamage, item.ChargedRadius,
                item.ChargedHitStop, item.ChargedCooldown, item.ChargedMinForwardSpeed,
                item.MagneticDamage, item.MagneticRadius, item.MagneticHitStop, item.MagneticCooldown,
                item.CatchDamage, item.CatchRadius, item.CatchHitStop, item.AttackCenterX,
                item.AttackCenterY, item.AttackAimYInfluence, item.ThrowSpeed, item.MaximumRange,
                item.ThrowDamage, item.ReturnSpeed, item.ReturnDamage, item.ReturnTimeout,
                item.OffscreenTimeout, item.AnchorAssistRadius, item.ReturnHitRadius,
                item.SpearCatchRadius, item.CollisionPadding, item.AnchorShakeDuration,
                item.AnchorShakeMagnitude, ToWorkbookBooleanLabel(item.Enabled),
                ToWorkbookHumanText(item.Notes)
            };
        }

        private static IReadOnlyList<object> ToEnemyStatRow(PrototypeEnemyStatDefinition item)
        {
            return new object[]
            {
                ToWorkbookToken(item.EnemyId), ToWorkbookHumanText(item.DisplayName),
                ToWorkbookToken(EnemyKindId(item.Kind)), item.MaxHealth, item.MoveSpeed,
                item.DetectionRangeX, item.DetectionRangeY, item.PatrolRadius, item.AttackRange,
                item.AttackWindup, item.AttackRecovery, item.InitialCooldown,
                item.AttackCooldownPhase1, item.AttackCooldownPhase2, item.AttackCooldownPhase3,
                item.AttackDamage, item.LungeSpeed, item.LungeVerticalSpeed, item.MoveAcceleration,
                item.StopAcceleration, ToWorkbookBooleanLabel(item.FrontGuard),
                ToWorkbookBooleanLabel(item.CanAnchor), item.Phase2HealthRatio,
                item.Phase3HealthRatio, item.CoreHitRadius, item.AnchorRadius, item.ProjectileSpeed,
                ToWorkbookBooleanLabel(item.Enabled), ToWorkbookHumanText(item.Notes)
            };
        }

        private static IReadOnlyList<object> ToItemRow(PrototypeItemDefinition item)
        {
            return new object[]
            {
                ToWorkbookToken(item.ItemId), ToWorkbookHumanText(item.DisplayName),
                ToWorkbookToken(ItemKindId(item.Kind)), item.MaxStack, item.InteractionDistance,
                ToWorkbookToken(item.InteractionKey == KeyCode.None ? "NONE" : item.InteractionKey.ToString()),
                ToWorkbookBooleanLabel(item.AutoGrant), ToWorkbookBooleanLabel(item.Enabled),
                ToWorkbookHumanText(item.Notes)
            };
        }

        private static IReadOnlyList<object> ToDialogueRow(PrototypeDialogueDefinition item)
        {
            return new object[]
            {
                ToWorkbookToken(item.DialogueId), ToWorkbookToken(item.StageId),
                ToWorkbookHumanText(item.DisplayName), ToWorkbookToken(DialogueCategoryId(item.Category)),
                ToWorkbookHumanText(item.Text), item.Duration, ToWorkbookBooleanLabel(item.Enabled),
                ToWorkbookHumanText(item.Notes)
            };
        }

        private static IReadOnlyList<object> ToSoundRow(PrototypeSoundDefinition item)
        {
            return new object[]
            {
                ToWorkbookToken(item.SoundId), ToWorkbookHumanText(item.DisplayName),
                ToWorkbookToken(SoundSourceTypeId(item.SourceType)), item.AssetPath,
                item.Volume, item.Pitch, item.SpatialBlend, item.ToneFrequencyHz, item.ToneSweep,
                item.ToneDurationSeconds, item.ToneAmplitude, item.ToneEnvelopePower,
                item.ToneSampleRate, ToWorkbookBooleanLabel(item.Enabled),
                ToWorkbookHumanText(item.Notes)
            };
        }

        private static IEnumerable<IReadOnlyList<object>> BuildMetaRows(
            IReadOnlyDictionary<string, string> meta)
        {
            var preferred = new[]
            {
                "schema_version", "stage_id", "cell_size", "revision", "last_writer",
                "last_sync_utc", "coordinate_key", "content_hash"
            };
            var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in preferred)
            {
                if (meta.TryGetValue(key, out var value))
                {
                    emitted.Add(key);
                    yield return new object[] { ToWorkbookMetaKey(key), ToWorkbookMetaValue(key, value) };
                }
            }

            foreach (var pair in meta.Where(item => !emitted.Contains(item.Key))
                         .OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
            {
                yield return new object[]
                {
                    ToWorkbookMetaKey(pair.Key), ToWorkbookMetaValue(pair.Key, pair.Value)
                };
            }
        }

        private static IReadOnlyList<OccupiedTileCell> GetOccupiedCells(Tilemap tilemap)
        {
            var bounds = tilemap.cellBounds;
            if (bounds.size.x <= 0 || bounds.size.y <= 0 || bounds.size.z <= 0)
            {
                return Array.Empty<OccupiedTileCell>();
            }

            var end = bounds.max - Vector3Int.one;
            var count = tilemap.GetTilesRangeCount(bounds.min, end);
            if (count <= 0)
            {
                return Array.Empty<OccupiedTileCell>();
            }

            var positions = new Vector3Int[count];
            var tiles = new TileBase[count];
            var actual = tilemap.GetTilesRangeNonAlloc(bounds.min, end, positions, tiles);
            var result = new List<OccupiedTileCell>(actual);
            for (var index = 0; index < actual; index++)
            {
                if (tiles[index] == null)
                {
                    continue;
                }

                result.Add(new OccupiedTileCell
                {
                    Position = positions[index],
                    Tile = tiles[index],
                    Matrix = tilemap.GetTransformMatrix(positions[index])
                });
            }

            return result;
        }

        private static Matrix4x4 CreateTileTransform(int rotation, bool flipX)
        {
            return Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0f, 0f, rotation),
                new Vector3(flipX ? -1f : 1f, 1f, 1f));
        }

        private static TileTransform ReadTileTransform(Matrix4x4 matrix, Vector3Int cell)
        {
            var determinant = matrix.m00 * matrix.m11 - matrix.m01 * matrix.m10;
            var flipX = determinant < 0f;
            var signedX = flipX ? -1f : 1f;
            var angle = Mathf.Atan2(matrix.m10 * signedX, matrix.m00 * signedX) * Mathf.Rad2Deg;
            var rotation = Mathf.RoundToInt(angle / 90f) * 90;
            rotation %= 360;
            if (rotation < 0) rotation += 360;

            var expected = CreateTileTransform(rotation, flipX);
            if (!Approximately2D(matrix, expected))
            {
                throw new InvalidDataException(
                    $"RoadVisualTilemap cell {cell} uses a transform that cannot be represented by rotation+flip_x.");
            }

            return new TileTransform { Rotation = rotation, FlipX = flipX };
        }

        private static bool Approximately2D(Matrix4x4 first, Matrix4x4 second)
        {
            return Mathf.Abs(first.m00 - second.m00) < 0.001f &&
                   Mathf.Abs(first.m01 - second.m01) < 0.001f &&
                   Mathf.Abs(first.m10 - second.m10) < 0.001f &&
                   Mathf.Abs(first.m11 - second.m11) < 0.001f &&
                   Mathf.Abs(first.m03 - second.m03) < 0.001f &&
                   Mathf.Abs(first.m13 - second.m13) < 0.001f;
        }

        private static string ComputeContentHash(WorkbookModel model)
        {
            var builder = new StringBuilder(1024 + model.TilePlacements.Count * 64);
            builder.Append("schema|").Append(model.SchemaVersion).Append('\n');
            builder.Append("active-stage|").Append(model.StageId).Append('\n');
            builder.Append("cell|").Append(model.CellSize.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            foreach (var item in model.Stages.OrderBy(item => item.StageId, StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "stage", item.StageId, item.DisplayName, item.ScenePath, item.Enabled,
                    item.CellSize, item.DefaultSurfaceId, item.DefaultLayerId, item.TileThemeId,
                    item.InternalWidth, item.InternalHeight, item.OutputWidth, item.OutputHeight,
                    item.CameraOrthographicSize, item.CameraMinX, item.CameraMaxX,
                    item.CameraMinY, item.CameraMaxY, item.Notes);
            }

            foreach (var item in model.TileAssets.OrderBy(item => item.StableKey,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "tile-asset", item.TileThemeId, item.TileId, item.DisplayName,
                    item.AssetPath, item.Enabled, item.Notes);
            }

            foreach (var item in model.Surfaces.OrderBy(item => item.SurfaceId,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "surface", item.SurfaceId, item.DisplayName, item.TerrainRole,
                    item.PlayerCollision, item.Grounded, item.SpearAnchor, item.IsTrigger, item.Hazard,
                    item.VisualTileId, item.Notes);
            }

            foreach (var item in model.BackgroundThemes.OrderBy(item => item.ThemeId,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "background-theme", item.Theme, item.ThemeId, item.DisplayName,
                    item.FarAssetPath, item.MidAssetPath, item.NearAssetPath, item.TargetWidth,
                    item.FarSortingOrder, item.MidSortingOrder, item.NearSortingOrder,
                    item.Enabled, item.Notes);
            }

            foreach (var item in model.TilePlacements.OrderBy(item => item.StableKey,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "placement", item.StageId, item.LayerId, item.Cell.x, item.Cell.y,
                    item.Cell.z, item.TileId, item.SurfaceId, item.Rotation, item.FlipX, item.Enabled,
                    item.SourceName, item.Notes);
            }

            foreach (var item in model.Backgrounds.OrderBy(item => item.StageId,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "background", item.StageId, item.Theme,
                    item.AnchorOffset.x, item.AnchorOffset.y,
                    item.FarScroll.x, item.FarScroll.y, item.FarAlpha,
                    item.MidScroll.x, item.MidScroll.y, item.MidAlpha,
                    item.NearScroll.x, item.NearScroll.y, item.NearAlpha,
                    item.Tint.r, item.Tint.g, item.Tint.b, item.Notes);
            }

            foreach (var item in model.Spawns.OrderBy(item => item.StableKey,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "spawn", item.StageId, item.SpawnId, item.DisplayName, item.Kind,
                    item.Position.x, item.Position.y, item.AreaSize.x, item.AreaSize.y,
                    item.EnemyType, item.Text, item.Enabled, item.Notes);
            }

            foreach (var item in model.StageObjects.OrderBy(item => item.StableKey,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "stage-object", item.StageId, item.ObjectId, item.DisplayName, item.Kind,
                    item.Position.x, item.Position.y, item.Size.x, item.Size.y, item.Rotation,
                    item.Color.r, item.Color.g, item.Color.b, item.Color.a,
                    item.TargetPosition.x, item.TargetPosition.y, item.LinkedObjectId,
                    item.MoveSpeed, item.PassThroughPlayer, item.Enabled, item.Notes);
            }

            foreach (var item in model.PlayerMovements.OrderBy(item => item.StableKey,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "player-movement", item.StageId, item.ProfileId, item.DisplayName,
                    item.RunSpeed, item.GroundAccelerationTime, item.AirAcceleration, item.JumpVelocity,
                    item.DoubleJumpVelocity, item.JumpReleaseMultiplier, item.CoyoteTime,
                    item.JumpBufferTime, item.DashDistance, item.DashDuration, item.DashCooldown,
                    item.GravityScale, item.PullGravityScale, item.PullSpeed, item.PullAcceleration,
                    item.PullTurnDegrees, item.PullInputInfluence, item.ArrivalRadius,
                    item.ArrivalChoiceWindow, item.GroundProbeOffsetY, item.GroundProbeRadius,
                    item.Enabled, item.Notes);
            }

            foreach (var item in model.PlayerCombats.OrderBy(item => item.StableKey,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "player-combat", item.StageId, item.ProfileId, item.DisplayName,
                    item.MaxHealth, item.InvulnerabilityTime, item.RespawnInvulnerabilityTime,
                    item.HurtKnockbackX, item.HurtKnockbackYMin, item.AttackBufferTime,
                    item.NormalDamage, item.NormalRadius, item.NormalHitStop, item.NormalCooldown,
                    item.ChargeTime, item.ChargedDamage, item.ChargedRadius, item.ChargedHitStop,
                    item.ChargedCooldown, item.ChargedMinForwardSpeed, item.MagneticDamage,
                    item.MagneticRadius, item.MagneticHitStop, item.MagneticCooldown,
                    item.CatchDamage, item.CatchRadius, item.CatchHitStop, item.AttackCenterX,
                    item.AttackCenterY, item.AttackAimYInfluence, item.ThrowSpeed, item.MaximumRange,
                    item.ThrowDamage, item.ReturnSpeed, item.ReturnDamage, item.ReturnTimeout,
                    item.OffscreenTimeout, item.AnchorAssistRadius, item.ReturnHitRadius,
                    item.SpearCatchRadius, item.CollisionPadding, item.AnchorShakeDuration,
                    item.AnchorShakeMagnitude, item.Enabled, item.Notes);
            }

            foreach (var item in model.EnemyStats.OrderBy(item => item.EnemyId,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "enemy-stat", item.EnemyId, item.DisplayName, item.Kind,
                    item.MaxHealth, item.MoveSpeed, item.DetectionRangeX, item.DetectionRangeY,
                    item.PatrolRadius, item.AttackRange, item.AttackWindup, item.AttackRecovery,
                    item.InitialCooldown, item.AttackCooldownPhase1, item.AttackCooldownPhase2,
                    item.AttackCooldownPhase3, item.AttackDamage, item.LungeSpeed,
                    item.LungeVerticalSpeed, item.MoveAcceleration, item.StopAcceleration,
                    item.FrontGuard, item.CanAnchor, item.Phase2HealthRatio, item.Phase3HealthRatio,
                    item.CoreHitRadius, item.AnchorRadius, item.ProjectileSpeed, item.Enabled, item.Notes);
            }

            foreach (var item in model.Items.OrderBy(item => item.ItemId,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "item", item.ItemId, item.DisplayName, item.Kind, item.MaxStack,
                    item.InteractionDistance, item.InteractionKey, item.AutoGrant, item.Enabled, item.Notes);
            }

            foreach (var item in model.Dialogues.OrderBy(item => item.StableKey,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "dialogue", item.DialogueId, item.StageId, item.DisplayName,
                    item.Category, item.Text, item.Duration, item.Enabled, item.Notes);
            }

            foreach (var item in model.Sounds.OrderBy(item => item.SoundId,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "sound", item.SoundId, item.DisplayName, item.SourceType,
                    item.AssetPath, item.Volume, item.Pitch, item.SpatialBlend, item.ToneFrequencyHz,
                    item.ToneSweep, item.ToneDurationSeconds, item.ToneAmplitude,
                    item.ToneEnvelopePower, item.ToneSampleRate, item.Enabled, item.Notes);
            }

            return Sha256(builder.ToString());
        }

        private static string ComputeStageBakeHash(WorkbookModel model, string stageId)
        {
            // The Resources database and the baked Scene share one exact content
            // identity. Any imported surface, placement, background, or stage change
            // therefore invalidates stale Scene authority until the bake succeeds.
            return model.ContentHash;
        }

        private static void AppendFields(StringBuilder builder, params object[] values)
        {
            foreach (var value in values)
            {
                var text = value switch
                {
                    null => string.Empty,
                    float number => number.ToString("R", CultureInfo.InvariantCulture),
                    double number => number.ToString("R", CultureInfo.InvariantCulture),
                    IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                    _ => value.ToString()
                };
                builder.Append(text?.Replace("\\", "\\\\").Replace("|", "\\|")
                    .Replace("\r", "\\r").Replace("\n", "\\n"));
                builder.Append('|');
            }

            builder.Append('\n');
        }

        private static string Sha256(string value)
        {
            using var algorithm = SHA256.Create();
            var bytes = algorithm.ComputeHash(Encoding.UTF8.GetBytes(value));
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (var item in bytes)
            {
                builder.Append(item.ToString("x2", CultureInfo.InvariantCulture));
            }

            return builder.ToString();
        }

        private static void PollForSavedChanges()
        {
            if (!AutomaticSyncEnabled || syncInProgress || EditorApplication.isCompiling ||
                EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            var now = EditorApplication.timeSinceStartup;
            if (now < nextPollTime)
            {
                return;
            }

            nextPollTime = now + PollIntervalSeconds;
            if (now < suppressAutomaticSyncUntil)
            {
                return;
            }

            var workbookStamp = ReadWorkbookStamp();
            var visualHash = TryComputeLoadedVisualHash();
            if (observedWorkbookStamp == null)
            {
                observedWorkbookStamp = workbookStamp;
            }
            else if (!string.Equals(observedWorkbookStamp, workbookStamp, StringComparison.Ordinal))
            {
                observedWorkbookStamp = workbookStamp;
                pendingWorkbookImport = true;
                workbookImportDue = now + DebounceSeconds;
            }

            if (observedVisualHash == null)
            {
                observedVisualHash = visualHash;
            }
            else if (visualHash != null &&
                     !string.Equals(observedVisualHash, visualHash, StringComparison.Ordinal))
            {
                observedVisualHash = visualHash;
                pendingVisualExport = true;
                visualExportDue = now + DebounceSeconds;
            }

            if (pendingWorkbookImport && pendingVisualExport)
            {
                if (!conflictWasReported)
                {
                    conflictWasReported = true;
                    AutomaticSyncEnabled = false;
                    Debug.LogError(
                        "[MAGNETIC SPEAR DB] Excel and Unity authoring/gameplay data changed before synchronization. " +
                        "Automatic sync was disabled to prevent data loss. Choose Import or Export from the Game DB menu.");
                }

                return;
            }

            try
            {
                if (pendingWorkbookImport && now >= workbookImportDue)
                {
                    ImportWorkbook();
                }
                else if (pendingVisualExport && now >= visualExportDue)
                {
                    ExportWorkbook();
                }
            }
            catch (IOException exception)
            {
                // Excel commonly holds a short-lived lock while saving. Keep the
                // pending direction and retry after the next stable debounce window.
                if (pendingWorkbookImport) workbookImportDue = now + DebounceSeconds;
                if (pendingVisualExport) visualExportDue = now + DebounceSeconds;
                Debug.LogWarning($"[MAGNETIC SPEAR DB] Workbook is busy; synchronization will retry: {exception.Message}");
            }
            catch (Exception exception)
            {
                AutomaticSyncEnabled = false;
                if (pendingWorkbookImport) workbookImportDue = now + DebounceSeconds;
                if (pendingVisualExport) visualExportDue = now + DebounceSeconds;
                Debug.LogException(exception);
                Debug.LogError(
                    "[MAGNETIC SPEAR DB] Automatic sync was disabled after a validation or bake failure. " +
                    "The pending direction was preserved; fix the error and re-enable sync or run that direction manually.");
            }
        }

        private static void PrimeAutomaticSyncState()
        {
            nextPollTime = EditorApplication.timeSinceStartup + PollIntervalSeconds;
            observedWorkbookStamp = ReadWorkbookStamp();
            observedVisualHash = TryComputeLoadedVisualHash();
            pendingWorkbookImport = false;
            pendingVisualExport = false;
            conflictWasReported = false;
        }

        private static string ReadWorkbookStamp()
        {
            var path = WorkbookAbsolutePath;
            if (!File.Exists(path))
            {
                return "missing";
            }

            var info = new FileInfo(path);
            return $"{info.LastWriteTimeUtc.Ticks}:{info.Length}";
        }

        private static string TryComputeLoadedVisualHash()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var maps = TryGetSurfaceMaps(scene);
            if (maps == null)
            {
                return null;
            }

            var builder = new StringBuilder();
            foreach (var cell in GetOccupiedCells(maps.Visual)
                         .OrderBy(item => item.Position.z)
                         .ThenBy(item => item.Position.y)
                         .ThenBy(item => item.Position.x))
            {
                var path = AssetDatabase.GetAssetPath(cell.Tile);
                AppendFields(builder, cell.Position.x, cell.Position.y, cell.Position.z,
                    path, cell.Tile != null ? cell.Tile.name : string.Empty,
                    cell.Matrix.m00, cell.Matrix.m01, cell.Matrix.m10, cell.Matrix.m11,
                    cell.Matrix.m03, cell.Matrix.m13);
            }

            var grid = maps.Root.GetComponent<Grid>();
            if (grid != null)
            {
                AppendFields(builder, "grid", grid.cellSize.x, grid.cellSize.y);
            }

            var authoring = PrototypeWorldAuthoring.FindInLoadedScene();
            if (authoring != null && authoring.gameObject.scene == scene)
            {
                authoring.RefreshChildren();
                AppendFields(builder, "stage", authoring.StageId, authoring.StageBackgroundTheme);
                foreach (var spawn in authoring.Spawns.Where(item => item != null)
                             .OrderBy(item => item.SpawnId, StringComparer.OrdinalIgnoreCase)
                             .ThenBy(item => item.gameObject.name, StringComparer.OrdinalIgnoreCase))
                {
                    AppendFields(builder, "spawn", spawn.SpawnId, spawn.gameObject.name, spawn.Kind,
                        spawn.Position.x, spawn.Position.y, spawn.AreaSize.x, spawn.AreaSize.y,
                        spawn.EnemyType, spawn.Text, spawn.gameObject.activeSelf);
                }

                foreach (var piece in authoring.Pieces.Where(item => item != null &&
                                 item.Kind is PrototypeLevelPieceKind.MovingPlatform or
                                     PrototypeLevelPieceKind.LockedDoor or PrototypeLevelPieceKind.DoorSwitch)
                             .OrderBy(item => item.ObjectId, StringComparer.OrdinalIgnoreCase)
                             .ThenBy(item => item.gameObject.name, StringComparer.OrdinalIgnoreCase))
                {
                    AppendFields(builder, "object", piece.ObjectId, piece.gameObject.name, piece.Kind,
                        piece.WorldPosition.x, piece.WorldPosition.y, piece.WorldSize.x, piece.WorldSize.y,
                        piece.WorldRotation.eulerAngles.z, piece.Color.r, piece.Color.g, piece.Color.b,
                        piece.Target != null ? piece.Target.position.x : piece.WorldPosition.x,
                        piece.Target != null ? piece.Target.position.y : piece.WorldPosition.y,
                        piece.LinkedPiece != null ? piece.LinkedPiece.ObjectId : string.Empty,
                        piece.MoveSpeed, piece.PassThroughPlayer, piece.gameObject.activeSelf);
                }

                var cameraSpawn = authoring.FindSpawn(PrototypeSpawnKind.CameraStart);
                var sceneCamera = cameraSpawn != null ? cameraSpawn.GetComponent<Camera>() : null;
                if (sceneCamera != null)
                {
                    AppendFields(builder, "camera", sceneCamera.orthographicSize);
                }
            }

            AppendGameplayDatabaseHash(builder, LoadDatabaseAsset());

            return Sha256(builder.ToString());
        }

        private static void AppendGameplayDatabaseHash(
            StringBuilder builder,
            PrototypeGameDatabase database)
        {
            if (database == null)
            {
                AppendFields(builder, "gameplay-database", "missing");
                return;
            }

            foreach (var item in database.PlayerMovements.Where(item => item != null)
                         .OrderBy(item => item.StableKey,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "db-player-movement", item.StageId, item.ProfileId,
                    item.DisplayName, item.RunSpeed, item.GroundAccelerationTime, item.AirAcceleration,
                    item.JumpVelocity, item.DoubleJumpVelocity, item.JumpReleaseMultiplier,
                    item.CoyoteTime, item.JumpBufferTime, item.DashDistance, item.DashDuration,
                    item.DashCooldown, item.GravityScale, item.PullGravityScale, item.PullSpeed,
                    item.PullAcceleration, item.PullTurnDegrees, item.PullInputInfluence,
                    item.ArrivalRadius, item.ArrivalChoiceWindow, item.GroundProbeOffsetY,
                    item.GroundProbeRadius, item.Enabled, item.Notes);
            }

            foreach (var item in database.PlayerCombats.Where(item => item != null)
                         .OrderBy(item => item.StableKey,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "db-player-combat", item.StageId, item.ProfileId, item.DisplayName,
                    item.MaxHealth, item.InvulnerabilityTime, item.RespawnInvulnerabilityTime,
                    item.HurtKnockbackX, item.HurtKnockbackYMin, item.AttackBufferTime,
                    item.NormalDamage, item.NormalRadius, item.NormalHitStop, item.NormalCooldown,
                    item.ChargeTime, item.ChargedDamage, item.ChargedRadius, item.ChargedHitStop,
                    item.ChargedCooldown, item.ChargedMinForwardSpeed, item.MagneticDamage,
                    item.MagneticRadius, item.MagneticHitStop, item.MagneticCooldown,
                    item.CatchDamage, item.CatchRadius, item.CatchHitStop, item.AttackCenterX,
                    item.AttackCenterY, item.AttackAimYInfluence, item.ThrowSpeed, item.MaximumRange,
                    item.ThrowDamage, item.ReturnSpeed, item.ReturnDamage, item.ReturnTimeout,
                    item.OffscreenTimeout, item.AnchorAssistRadius, item.ReturnHitRadius,
                    item.SpearCatchRadius, item.CollisionPadding, item.AnchorShakeDuration,
                    item.AnchorShakeMagnitude, item.Enabled, item.Notes);
            }

            foreach (var item in database.EnemyStats.Where(item => item != null)
                         .OrderBy(item => item.EnemyId,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "db-enemy-stat", item.EnemyId, item.DisplayName, item.Kind,
                    item.MaxHealth, item.MoveSpeed, item.DetectionRangeX, item.DetectionRangeY,
                    item.PatrolRadius, item.AttackRange, item.AttackWindup, item.AttackRecovery,
                    item.InitialCooldown, item.AttackCooldownPhase1, item.AttackCooldownPhase2,
                    item.AttackCooldownPhase3, item.AttackDamage, item.LungeSpeed,
                    item.LungeVerticalSpeed, item.MoveAcceleration, item.StopAcceleration,
                    item.FrontGuard, item.CanAnchor, item.Phase2HealthRatio, item.Phase3HealthRatio,
                    item.CoreHitRadius, item.AnchorRadius, item.ProjectileSpeed, item.Enabled, item.Notes);
            }

            foreach (var item in database.Items.Where(item => item != null)
                         .OrderBy(item => item.ItemId, StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "db-item", item.ItemId, item.DisplayName, item.Kind,
                    item.MaxStack, item.InteractionDistance, item.InteractionKey, item.AutoGrant,
                    item.Enabled, item.Notes);
            }

            foreach (var item in database.Dialogues.Where(item => item != null)
                         .OrderBy(item => item.StableKey,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "db-dialogue", item.DialogueId, item.StageId, item.DisplayName,
                    item.Category, item.Text, item.Duration, item.Enabled, item.Notes);
            }

            foreach (var item in database.Sounds.Where(item => item != null)
                         .OrderBy(item => item.SoundId,
                         StringComparer.OrdinalIgnoreCase))
            {
                AppendFields(builder, "db-sound", item.SoundId, item.DisplayName, item.SourceType,
                    item.AssetPath, item.Clip != null ? AssetDatabase.GetAssetPath(item.Clip) : string.Empty,
                    item.Volume, item.Pitch, item.SpatialBlend, item.ToneFrequencyHz,
                    item.ToneSweep, item.ToneDurationSeconds, item.ToneAmplitude,
                    item.ToneEnvelopePower, item.ToneSampleRate, item.Enabled, item.Notes);
            }
        }

        private static void RequireHeaders(
            string sheet,
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows,
            IReadOnlyList<string> headers)
        {
            if (rows.Count == 0)
            {
                throw new InvalidDataException($"Worksheet '{sheet}' contains no data rows.");
            }

            foreach (var header in headers)
            {
                if (!rows[0].ContainsKey(header))
                {
                    throw new InvalidDataException(
                        $"Worksheet '{sheet}' is missing required column '{header}'.");
                }
            }
        }

        private static IReadOnlyDictionary<string, string> BuildReverseLookup(
            IReadOnlyDictionary<string, string> source,
            bool normalizeKeys = true)
        {
            var result = new Dictionary<string, string>(
                normalizeKeys ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (var pair in source)
            {
                var key = normalizeKeys ? NormalizeId(pair.Value) : pair.Value;
                if (!result.TryAdd(key, pair.Key))
                {
                    throw new InvalidOperationException(
                        $"Duplicate Korean workbook label '{pair.Value}' in the localization map.");
                }
            }

            return result;
        }

        private static bool IsWorkbookTokenColumn(string header)
        {
            return header is "stage_id" or "default_surface_id" or "default_layer_id" or
                "tile_theme_id" or "theme_id" or "tile_id" or "surface_id" or
                "terrain_role" or "visual_tile_id" or "layer_id" or "spawn_id" or
                "spawn_kind" or "enemy_type" or "object_id" or "object_kind" or
                "linked_object_id" or "profile_id" or "enemy_id" or "enemy_kind" or
                "item_id" or "item_kind" or "interaction_key" or "dialogue_id" or
                "dialogue_category" or "sound_id" or "source_type";
        }

        private static bool IsWorkbookBooleanColumn(string header)
        {
            return header is "enabled" or "player_collision" or "grounded" or "spear_anchor" or
                "is_trigger" or "hazard" or "flip_x" or "pass_through_player" or
                "front_guard" or "can_anchor" or "auto_grant";
        }

        private static bool IsWorkbookHumanTextColumn(string header)
        {
            return header is "display_name" or "text" or "source_name" or "notes";
        }

        private static string ToInternalToken(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            var normalized = NormalizeId(value);
            if (normalized == "해당_없음") return "NONE";
            return WorkbookToInternalTokens.TryGetValue(normalized, out var canonical)
                ? canonical
                : value.Trim();
        }

        private static string ToWorkbookToken(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            var normalized = NormalizeId(value);
            return InternalToWorkbookTokens.TryGetValue(normalized, out var localized)
                ? localized
                : value.Trim();
        }

        private static string ToInternalBooleanLabel(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            return NormalizeId(value) switch
            {
                "예" or "사용" => "TRUE",
                "아니요" or "아니오" or "미사용" => "FALSE",
                _ => value.Trim()
            };
        }

        private static string ToWorkbookBooleanLabel(bool value)
        {
            return value ? "예" : "아니요";
        }

        private static string ToInternalHumanText(string value)
        {
            if (string.IsNullOrEmpty(value)) return value ?? string.Empty;
            return WorkbookToInternalText.TryGetValue(value, out var canonical) ? canonical : value;
        }

        private static string ToWorkbookHumanText(string value)
        {
            if (string.IsNullOrEmpty(value)) return value ?? string.Empty;
            return InternalToWorkbookText.TryGetValue(value, out var localized) ? localized : value;
        }

        private static string ToInternalMetaKey(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            var normalized = NormalizeId(value);
            return WorkbookToInternalMetaKeys.TryGetValue(normalized, out var canonical)
                ? canonical
                : value.Trim();
        }

        private static string ToWorkbookMetaKey(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            return InternalToWorkbookMetaKeys.TryGetValue(value.Trim(), out var localized)
                ? localized
                : value.Trim();
        }

        private static string ToInternalMetaValue(string key, string value)
        {
            if (string.Equals(key, "stage_id", StringComparison.OrdinalIgnoreCase))
            {
                return ToInternalToken(value);
            }

            if (string.Equals(key, "last_writer", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(value?.Trim(), "유니티", StringComparison.Ordinal))
            {
                return "UNITY";
            }

            if (string.Equals(key, "coordinate_key", StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(NormalizeId(value ?? string.Empty),
                     "스테이지_아이디+레이어_아이디+가로_좌표+세로_좌표+깊이_좌표",
                     StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(NormalizeId(value ?? string.Empty),
                     "스테이지_아이디+레이어_아이디+X+Y+Z", StringComparison.OrdinalIgnoreCase)))
            {
                return "stage_id+layer_id+x+y+z";
            }

            return value ?? string.Empty;
        }

        private static string ToWorkbookMetaValue(string key, string value)
        {
            if (string.Equals(key, "stage_id", StringComparison.OrdinalIgnoreCase))
            {
                return ToWorkbookToken(value);
            }

            if (string.Equals(key, "last_writer", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(value?.Trim(), "UNITY", StringComparison.OrdinalIgnoreCase))
            {
                return "유니티";
            }

            if (string.Equals(key, "coordinate_key", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(value?.Trim(), "stage_id+layer_id+x+y+z", StringComparison.OrdinalIgnoreCase))
            {
                return "스테이지_아이디+레이어_아이디+가로_좌표+세로_좌표+깊이_좌표";
            }

            if (string.Equals(key, "last_sync_utc", StringComparison.OrdinalIgnoreCase) &&
                DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var synchronizedAt))
            {
                return synchronizedAt.ToLocalTime().ToString(
                    "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }

            return value ?? string.Empty;
        }

        private static void ValidateVisualDirective(string value, string location)
        {
            var normalized = NormalizeVisualId(value);
            if (normalized != "AUTO" && normalized != "NONE" &&
                !FeatureIdPattern.IsMatch(normalized))
            {
                throw new InvalidDataException(
                    $"{location}: visual tile id must be AUTO, NONE, or FEATURE_01..04; found '{value}'.");
            }
        }

        private static string NormalizeVisualId(string value)
        {
            return NormalizeId(string.IsNullOrWhiteSpace(value) ? "AUTO" : value);
        }

        private static string NormalizeId(string value)
        {
            return value.Trim().ToUpperInvariant().Replace(' ', '_').Replace('-', '_');
        }

        private static string NormalizeOptionalId(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? string.Empty : NormalizeId(value);
        }

        private static string NormalizeAssetPath(string value)
        {
            var path = (value ?? string.Empty).Trim().Replace('\\', '/');
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || path.Contains(".."))
            {
                throw new InvalidDataException(
                    $"Unity asset paths must be project-relative paths under Assets/: '{value}'.");
            }

            return path;
        }

        private static string NormalizeOptionalAssetPath(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? string.Empty : NormalizeAssetPath(value);
        }

        private static PrototypeSpawnKind ParseSpawnKind(string value, int rowNumber)
        {
            return NormalizeId(value) switch
            {
                "PLAYER" => PrototypeSpawnKind.Player,
                "ENEMY" => PrototypeSpawnKind.Enemy,
                "BOSS" => PrototypeSpawnKind.Boss,
                "RECORD_CORE" => PrototypeSpawnKind.RecordCore,
                "CHECKPOINT" => PrototypeSpawnKind.Checkpoint,
                "TUTORIAL" => PrototypeSpawnKind.Tutorial,
                "CAMERA_START" => PrototypeSpawnKind.CameraStart,
                _ => throw new InvalidDataException(
                    $"StageSpawns row {rowNumber}: unknown spawn_kind '{value}'.")
            };
        }

        private static string SpawnKindId(PrototypeSpawnKind kind)
        {
            return kind switch
            {
                PrototypeSpawnKind.Player => "PLAYER",
                PrototypeSpawnKind.Enemy => "ENEMY",
                PrototypeSpawnKind.Boss => "BOSS",
                PrototypeSpawnKind.RecordCore => "RECORD_CORE",
                PrototypeSpawnKind.Checkpoint => "CHECKPOINT",
                PrototypeSpawnKind.Tutorial => "TUTORIAL",
                PrototypeSpawnKind.CameraStart => "CAMERA_START",
                _ => throw new InvalidDataException($"Unsupported spawn kind '{kind}'.")
            };
        }

        private static EnemyArchetype ParseEnemyType(string value, PrototypeSpawnKind kind, int rowNumber)
        {
            var normalized = NormalizeId(value);
            if (kind != PrototypeSpawnKind.Enemy)
            {
                if (normalized != "NONE")
                {
                    throw new InvalidDataException(
                        $"StageSpawns row {rowNumber}: enemy_type must be NONE unless spawn_kind is ENEMY.");
                }

                return EnemyArchetype.IronShardSwarm;
            }

            return normalized switch
            {
                "IRON_SHARD_SWARM" => EnemyArchetype.IronShardSwarm,
                "MAGNETIZED_GUARD" => EnemyArchetype.MagnetizedGuard,
                "ARMORED_CRUSHER" => EnemyArchetype.ArmoredCrusher,
                _ => throw new InvalidDataException(
                    $"StageSpawns row {rowNumber}: ENEMY requires IRON_SHARD_SWARM, MAGNETIZED_GUARD, or ARMORED_CRUSHER.")
            };
        }

        private static PrototypeEnemyKind ParseEnemyKind(string value, int rowNumber)
        {
            return NormalizeId(value) switch
            {
                "STANDARD" => PrototypeEnemyKind.Standard,
                "BOSS" => PrototypeEnemyKind.Boss,
                _ => throw new InvalidDataException(
                    $"EnemyStats row {rowNumber}: enemy_kind must be STANDARD or BOSS; found '{value}'.")
            };
        }

        private static string EnemyKindId(PrototypeEnemyKind kind)
        {
            return kind switch
            {
                PrototypeEnemyKind.Standard => "STANDARD",
                PrototypeEnemyKind.Boss => "BOSS",
                _ => throw new InvalidDataException($"Unsupported enemy kind '{kind}'.")
            };
        }

        private static PrototypeItemKind ParseItemKind(string value, int rowNumber)
        {
            return NormalizeId(value) switch
            {
                "WEAPON" => PrototypeItemKind.Weapon,
                "KEY_ITEM" => PrototypeItemKind.KeyItem,
                _ => throw new InvalidDataException(
                    $"Items row {rowNumber}: item_kind must be WEAPON or KEY_ITEM; found '{value}'.")
            };
        }

        private static string ItemKindId(PrototypeItemKind kind)
        {
            return kind switch
            {
                PrototypeItemKind.Weapon => "WEAPON",
                PrototypeItemKind.KeyItem => "KEY_ITEM",
                _ => throw new InvalidDataException($"Unsupported item kind '{kind}'.")
            };
        }

        private static KeyCode ParseInteractionKey(string value, int rowNumber)
        {
            var normalized = NormalizeId(value);
            if (normalized == "NONE") return KeyCode.None;
            if (Enum.TryParse(value.Trim(), true, out KeyCode key)) return key;
            throw new InvalidDataException(
                $"Items row {rowNumber}: interaction_key '{value}' is not a Unity KeyCode.");
        }

        private static PrototypeDialogueCategory ParseDialogueCategory(string value, int rowNumber)
        {
            return NormalizeId(value) switch
            {
                "TUTORIAL" => PrototypeDialogueCategory.Tutorial,
                "CHECKPOINT" => PrototypeDialogueCategory.Checkpoint,
                "SYSTEM" => PrototypeDialogueCategory.System,
                "HUD" => PrototypeDialogueCategory.Hud,
                _ => throw new InvalidDataException(
                    $"Dialogues row {rowNumber}: unknown dialogue_category '{value}'.")
            };
        }

        private static string DialogueCategoryId(PrototypeDialogueCategory category)
        {
            return category switch
            {
                PrototypeDialogueCategory.Tutorial => "TUTORIAL",
                PrototypeDialogueCategory.Checkpoint => "CHECKPOINT",
                PrototypeDialogueCategory.System => "SYSTEM",
                PrototypeDialogueCategory.Hud => "HUD",
                _ => throw new InvalidDataException($"Unsupported dialogue category '{category}'.")
            };
        }

        private static PrototypeSound ParseSound(string value, int rowNumber)
        {
            if (Enum.TryParse(value.Trim().Replace("_", string.Empty), true, out PrototypeSound sound))
            {
                return sound;
            }

            throw new InvalidDataException($"Sounds row {rowNumber}: unknown sound_id '{value}'.");
        }

        private static PrototypeSoundSourceType ParseSoundSourceType(string value, int rowNumber)
        {
            return NormalizeId(value) switch
            {
                "SYNTH_TONE" => PrototypeSoundSourceType.SynthTone,
                "ASSET_CLIP" => PrototypeSoundSourceType.AssetClip,
                _ => throw new InvalidDataException(
                    $"Sounds row {rowNumber}: source_type must be SYNTH_TONE or ASSET_CLIP; found '{value}'.")
            };
        }

        private static string SoundSourceTypeId(PrototypeSoundSourceType sourceType)
        {
            return sourceType switch
            {
                PrototypeSoundSourceType.SynthTone => "SYNTH_TONE",
                PrototypeSoundSourceType.AssetClip => "ASSET_CLIP",
                _ => throw new InvalidDataException($"Unsupported sound source type '{sourceType}'.")
            };
        }

        private static string EnemyTypeId(PrototypeSpawnDefinition item)
        {
            if (item.Kind != PrototypeSpawnKind.Enemy) return "NONE";
            return item.EnemyType switch
            {
                EnemyArchetype.IronShardSwarm => "IRON_SHARD_SWARM",
                EnemyArchetype.MagnetizedGuard => "MAGNETIZED_GUARD",
                EnemyArchetype.ArmoredCrusher => "ARMORED_CRUSHER",
                _ => throw new InvalidDataException($"Unsupported enemy archetype '{item.EnemyType}'.")
            };
        }

        private static PrototypeLevelPieceKind ParseStageObjectKind(string value, int rowNumber)
        {
            return NormalizeId(value) switch
            {
                "MOVING_PLATFORM" => PrototypeLevelPieceKind.MovingPlatform,
                "LOCKED_DOOR" => PrototypeLevelPieceKind.LockedDoor,
                "DOOR_SWITCH" => PrototypeLevelPieceKind.DoorSwitch,
                _ => throw new InvalidDataException(
                    $"StageObjects row {rowNumber}: only MOVING_PLATFORM, LOCKED_DOOR, and DOOR_SWITCH are allowed; " +
                    "static road/wall/hook/hazard data belongs in TilePlacements.")
            };
        }

        private static string StageObjectKindId(PrototypeLevelPieceKind kind)
        {
            return kind switch
            {
                PrototypeLevelPieceKind.MovingPlatform => "MOVING_PLATFORM",
                PrototypeLevelPieceKind.LockedDoor => "LOCKED_DOOR",
                PrototypeLevelPieceKind.DoorSwitch => "DOOR_SWITCH",
                _ => throw new InvalidDataException($"Unsupported Excel stage-object kind '{kind}'.")
            };
        }

        private static PrototypeBackgroundTheme ParseBackgroundTheme(
            string value,
            int rowNumber,
            string sheetName = "Backgrounds")
        {
            var normalized = NormalizeId(value).Replace("_", string.Empty);
            var theme = normalized switch
            {
                "UNDERGROUNDMARKET" => PrototypeBackgroundTheme.UndergroundMarket,
                "INDUSTRIALPORT" => PrototypeBackgroundTheme.IndustrialPort,
                "BUSANHARBOR" => PrototypeBackgroundTheme.BusanHarbor,
                "SEOULRAIN" => PrototypeBackgroundTheme.SeoulRain,
                _ => PrototypeBackgroundTheme.None
            };
            if (theme == PrototypeBackgroundTheme.None)
            {
                throw new InvalidDataException(
                    $"{sheetName} row {rowNumber}: unknown theme_id '{value}'.");
            }

            // The catalog retains SeoulRain as an optional asset, but the current
            // stage-locked three-theme parallax hierarchy has no SeoulRain root.
            if (theme == PrototypeBackgroundTheme.SeoulRain)
            {
                throw new InvalidDataException(
                    $"{sheetName} row {rowNumber}: SEOUL_RAIN is stored in the catalog but is not a playable stage theme yet.");
            }

            return theme;
        }

        private static string BackgroundThemeId(PrototypeBackgroundTheme theme)
        {
            return theme switch
            {
                PrototypeBackgroundTheme.UndergroundMarket => "UNDERGROUND_MARKET",
                PrototypeBackgroundTheme.IndustrialPort => "INDUSTRIAL_PORT",
                PrototypeBackgroundTheme.BusanHarbor => "BUSAN_HARBOR",
                _ => throw new InvalidDataException(
                    $"Background theme '{theme}' cannot be exported because it is not playable.")
            };
        }

        private static void RequireSupportedBackgroundTheme(
            PrototypeBackgroundTheme theme,
            string location)
        {
            if (theme != PrototypeBackgroundTheme.UndergroundMarket &&
                theme != PrototypeBackgroundTheme.IndustrialPort &&
                theme != PrototypeBackgroundTheme.BusanHarbor)
            {
                throw new InvalidDataException(
                    $"{location}: theme '{theme}' is not supported. Use UNDERGROUND_MARKET, " +
                    "INDUSTRIAL_PORT, or BUSAN_HARBOR.");
            }
        }

        private static string GetRequired(
            IReadOnlyDictionary<string, string> row,
            string key,
            string location)
        {
            if (!row.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidDataException($"{location}: '{key}' is required.");
            }

            return value.Trim();
        }

        private static string GetRequired(
            IReadOnlyDictionary<string, string> values,
            string key,
            string location,
            bool preserveWhitespace = false)
        {
            if (!values.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidDataException($"{location}: '{key}' is required.");
            }

            return preserveWhitespace ? value : value.Trim();
        }

        private static string GetOptional(IReadOnlyDictionary<string, string> row, string key)
        {
            return row.TryGetValue(key, out var value) ? value ?? string.Empty : string.Empty;
        }

        private static int ParseRequiredInt(
            IReadOnlyDictionary<string, string> row,
            string key,
            string sheet,
            int rowNumber)
        {
            var value = GetRequired(row, key, $"{sheet} row {rowNumber}");
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result))
            {
                throw new InvalidDataException(
                    $"{sheet} row {rowNumber}: '{key}' must be an integer; found '{value}'.");
            }

            return result;
        }

        private static int ParseRequiredInt(
            IReadOnlyDictionary<string, string> values,
            string key,
            string location)
        {
            var value = GetRequired(values, key, location);
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result))
            {
                throw new InvalidDataException(
                    $"{location}: '{key}' must be an integer; found '{value}'.");
            }

            return result;
        }

        private static int ParsePositiveInt(
            IReadOnlyDictionary<string, string> row,
            string key,
            string sheet,
            int rowNumber)
        {
            var result = ParseRequiredInt(row, key, sheet, rowNumber);
            if (result <= 0)
            {
                throw new InvalidDataException(
                    $"{sheet} row {rowNumber}: '{key}' must be greater than zero; found {result}.");
            }

            return result;
        }

        private static float ParseRequiredFloat(
            IReadOnlyDictionary<string, string> row,
            string key,
            string sheet,
            int rowNumber)
        {
            var value = GetRequired(row, key, $"{sheet} row {rowNumber}");
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ||
                float.IsNaN(result) || float.IsInfinity(result))
            {
                throw new InvalidDataException(
                    $"{sheet} row {rowNumber}: '{key}' must be a finite number; found '{value}'.");
            }

            return result;
        }

        private static float ParseRequiredFloat(
            IReadOnlyDictionary<string, string> values,
            string key,
            string location)
        {
            var value = GetRequired(values, key, location);
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ||
                float.IsNaN(result) || float.IsInfinity(result))
            {
                throw new InvalidDataException(
                    $"{location}: '{key}' must be a finite number; found '{value}'.");
            }

            return result;
        }

        private static float ParsePositiveFloat(
            IReadOnlyDictionary<string, string> row,
            string key,
            string sheet,
            int rowNumber)
        {
            var result = ParseRequiredFloat(row, key, sheet, rowNumber);
            if (result <= 0f)
            {
                throw new InvalidDataException(
                    $"{sheet} row {rowNumber}: '{key}' must be greater than zero; found {result}.");
            }

            return result;
        }

        private static float ParseNonNegativeFloat(
            IReadOnlyDictionary<string, string> row,
            string key,
            string sheet,
            int rowNumber)
        {
            var result = ParseRequiredFloat(row, key, sheet, rowNumber);
            if (result < 0f)
            {
                throw new InvalidDataException(
                    $"{sheet} row {rowNumber}: '{key}' must be zero or greater; found {result}.");
            }

            return result;
        }

        private static float ParseRangedFloat(
            IReadOnlyDictionary<string, string> row,
            string key,
            float minimum,
            float maximum,
            string sheet,
            int rowNumber)
        {
            var result = ParseRequiredFloat(row, key, sheet, rowNumber);
            if (result < minimum || result > maximum)
            {
                throw new InvalidDataException(
                    $"{sheet} row {rowNumber}: '{key}' must be between {minimum} and {maximum}; found {result}.");
            }

            return result;
        }

        private static float ParseOptionalFloat(
            IReadOnlyDictionary<string, string> row,
            string key,
            float fallback,
            string sheet,
            int rowNumber)
        {
            var value = GetOptional(row, key);
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ||
                float.IsNaN(result) || float.IsInfinity(result))
            {
                throw new InvalidDataException(
                    $"{sheet} row {rowNumber}: '{key}' must be blank or a finite number; found '{value}'.");
            }

            return result;
        }

        private static float ParseUnitFloat(
            IReadOnlyDictionary<string, string> row,
            string key,
            string sheet,
            int rowNumber)
        {
            var result = ParseRequiredFloat(row, key, sheet, rowNumber);
            if (result < 0f || result > 1f)
            {
                throw new InvalidDataException(
                    $"{sheet} row {rowNumber}: '{key}' must be between 0 and 1; found {result}.");
            }

            return result;
        }

        private static bool ParseRequiredBool(
            IReadOnlyDictionary<string, string> row,
            string key,
            string sheet,
            int rowNumber)
        {
            var value = NormalizeId(GetRequired(row, key, $"{sheet} row {rowNumber}"));
            return value switch
            {
                "TRUE" or "1" or "YES" or "Y" => true,
                "FALSE" or "0" or "NO" or "N" => false,
                _ => throw new InvalidDataException(
                    $"{sheet} row {rowNumber}: '{key}' must be TRUE or FALSE; found '{value}'.")
            };
        }

        private static void EnsureAssetFolder(string path)
        {
            var normalized = path.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(normalized))
            {
                return;
            }

            var parent = Path.GetDirectoryName(normalized)?.Replace('\\', '/');
            var name = Path.GetFileName(normalized);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(name))
            {
                throw new InvalidOperationException($"Invalid Unity asset folder path: {path}");
            }

            EnsureAssetFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }

        private static void RequireWorkbookExists()
        {
            if (!File.Exists(WorkbookAbsolutePath))
            {
                throw new FileNotFoundException(
                    $"Magnetic Spear game database workbook is missing: {WorkbookAbsolutePath}",
                    WorkbookAbsolutePath);
            }
        }

        private static void RequireEditMode(string operation)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException($"Exit Play Mode before attempting to {operation}.");
            }
        }

        private static bool EqualsId(string first, string second)
        {
            return string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
        }

        [Serializable]
        private sealed class ImportResult
        {
            public string workbook;
            public string database;
            public string stage;
            public int revision;
            public string hash;
            public int stages;
            public int tileAssets;
            public int surfaces;
            public int backgroundThemes;
            public int backgrounds;
            public int spawns;
            public int stageObjects;
            public int playerMovements;
            public int playerCombats;
            public int enemyStats;
            public int items;
            public int dialogues;
            public int sounds;
            public int placements;
            public int stagePlacements;
            public int visualCells;
            public int gameplayCells;
            public int removedTemporaryRenderers;
            public bool authoritative;
        }

        [Serializable]
        private sealed class ExportResult
        {
            public string workbook;
            public string database;
            public string stage;
            public int revision;
            public string hash;
            public int stages;
            public int tileAssets;
            public int surfaces;
            public int backgroundThemes;
            public int backgrounds;
            public int spawns;
            public int stageObjects;
            public int playerMovements;
            public int playerCombats;
            public int enemyStats;
            public int items;
            public int dialogues;
            public int sounds;
            public int placements;
            public int stagePlacements;
            public int visualCells;
            public int gameplayCells;
            public int removedTemporaryRenderers;
            public bool authoritative;
        }

        [Serializable]
        private sealed class ValidationResult
        {
            public bool valid;
            public string workbook;
            public int schemaVersion;
            public int revision;
            public string stage;
            public float cellSize;
            public int stages;
            public int tileAssets;
            public int surfaces;
            public int placements;
            public int currentStagePlacements;
            public int backgroundThemes;
            public int backgrounds;
            public int spawns;
            public int stageObjects;
            public int playerMovements;
            public int playerCombats;
            public int enemyStats;
            public int items;
            public int dialogues;
            public int sounds;
            public string hash;
        }

        [Serializable]
        private sealed class OpenResult
        {
            public bool opened;
            public string workbook;
        }

        private sealed class WorkbookModel
        {
            public int SchemaVersion;
            public int Revision;
            public float CellSize;
            public string StageId;
            public string ContentHash;
            public List<PrototypeStageDefinition> Stages = new();
            public List<PrototypeTileAssetDefinition> TileAssets = new();
            public List<PrototypeSurfaceDefinition> Surfaces = new();
            public List<PrototypeTilePlacementRecord> TilePlacements = new();
            public List<PrototypeBackgroundThemeDefinition> BackgroundThemes = new();
            public List<PrototypeStageBackgroundDefinition> Backgrounds = new();
            public List<PrototypeSpawnDefinition> Spawns = new();
            public List<PrototypeStageObjectDefinition> StageObjects = new();
            public List<PrototypePlayerMovementDefinition> PlayerMovements = new();
            public List<PrototypePlayerCombatDefinition> PlayerCombats = new();
            public List<PrototypeEnemyStatDefinition> EnemyStats = new();
            public List<PrototypeItemDefinition> Items = new();
            public List<PrototypeDialogueDefinition> Dialogues = new();
            public List<PrototypeSoundDefinition> Sounds = new();
            public Dictionary<string, string> Meta = new(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class SurfaceMaps
        {
            public Scene Scene;
            public GameObject Root;
            public PrototypeTilemapSurfaceSet SurfaceSet;
            public Tilemap Visual;
            public Tilemap RoadNormal;
            public Tilemap RoadMagnetic;
            public Tilemap WallNormal;
            public Tilemap WallMagnetic;
            public Tilemap MagneticTrigger;
            public Tilemap HazardTrigger;

            public IEnumerable<Tilemap> AllTilemaps
            {
                get
                {
                    yield return Visual;
                    foreach (var tilemap in DerivedTilemaps) yield return tilemap;
                }
            }

            public IEnumerable<Tilemap> DerivedTilemaps
            {
                get
                {
                    yield return RoadNormal;
                    yield return RoadMagnetic;
                    yield return WallNormal;
                    yield return WallMagnetic;
                    yield return MagneticTrigger;
                    yield return HazardTrigger;
                }
            }
        }

        private sealed class BakeResult
        {
            public string SourceHash;
            public int SourceCellCount;
            public int VisualCellCount;
            public int GameplayCellCount;
        }

        private sealed class OccupiedTileCell
        {
            public Vector3Int Position;
            public TileBase Tile;
            public Matrix4x4 Matrix;
        }

        private struct TileTransform
        {
            public int Rotation;
            public bool FlipX;
        }
    }
}
