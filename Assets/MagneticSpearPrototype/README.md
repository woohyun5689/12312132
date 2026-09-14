# 자기창 2D 액션 플랫포머 프로토타입

Unity `6000.3.15f1`용 단일 씬 2D 프로토타입입니다. 기획서의 투척 → 고정 → 자기 가속 → 이동 중 공격 → 귀환 루프를 검증하도록 구성했습니다.

## 실행

- Unity에서 `Assets/MagneticSpearPrototype/Scenes/MagneticSpearPrototype.unity`를 열고 Play
- 또는 `Builds/MagneticSpearPrototype/MagneticSpearPrototype.exe` 실행
- ‘이폴스’ 타이틀 화면에서 `↑ / ↓` 또는 `W / S`로 선택하고 `Enter / Space`로 확인합니다. 각 메뉴는 마우스로도 누를 수 있습니다. 현재 `IronFoundry.unity`에서도 플레이 전에 이 타이틀이 표시됩니다.
- 타이틀은 승인된 파란 산업 도시 배경과 빨간 제목·선택 표시를 사용합니다. `새 게임`은 플레이 시작, `설정`은 음량과 화면 모드, `게임 종료`는 실행 종료입니다. 에디터에서는 종료가 Play를 멈추며 화면 모드 전환은 빌드에서 사용합니다.
- 체크포인트는 현재 실행 세션 안에서만 유지되므로 `이어하기`는 비활성 상태입니다. 타이틀·설정에서는 게임 시간과 플레이어 입력이 잠기며, 메뉴 클릭이 게임 공격으로 전달되지 않게 전환 프레임을 둡니다.
- `IronFoundry`에서 `새 게임`을 누르면 순수 검정(#000000) 화면 오른쪽 아래에 빨간색·네온 하늘색 원형 로딩 표시가 3초간 회전한 뒤 내부 브리핑 인트로가 시작됩니다. 로딩 중에는 조작과 게임 시간이 멈춥니다. 인트로는 클릭으로 다음 대사/조작 안내로 진행하며, ESC를 5초 연속 누르면 오른쪽 아래 SKIP 글자가 차오르고 하차 장면으로 넘어갑니다. ESC를 놓으면 채움이 초기화됩니다. 대사는 `Resources/FoundryIntro/Dialogue.json`에서 수정하며, 플레이어 응답은 `...`만 표시합니다.
- 인트로가 끝나면 플레이어가 헬리콥터 안에 숨겨진 상태에서 도약하여 오른쪽 시작 발판으로 뛰어내립니다. 약 2초 후 착지하면 이동·공격·창 조작이 풀립니다. 하차 중 일시정지와 체크포인트 재시작을 지원하며, 일반 사망/체크포인트 재시작에는 로딩·인트로·하차를 반복하지 않습니다. Stage Controller의 `Helicopter Arrival Enabled`로 하차를, `Briefing Intro Enabled`로 브리핑을 끌 수 있습니다. 배치와 캐릭터 크기는 기존 시작점과 원본 스프라이트의 월드 크기를 사용합니다.

씬에는 `[SCENE AUTHORING - EDIT THIS LAYOUT]` 루트 아래에 지형, 스폰, 체크포인트, 튜토리얼 트리거와 패럴랙스 배경 앵커가 저장됩니다. Edit Mode의 Scene 뷰에서 이 오브젝트를 이동·회전·스케일하고 저장하면 Play가 그 배치를 그대로 읽습니다. `02 ACTORS AND CAMERA - MOVE THESE`의 Player는 `Rigidbody2D`, `CapsuleCollider2D`, `MagneticSpearPlayer`가 붙은 실제 씬 GameObject이므로, Transform을 옮기면 Play 시작 위치도 같이 바뀍니다. Player의 Scene용 `SpriteRenderer` 프리뷰는 Play에서 꺼지고 런타임 절차형 visual이 동일한 Player에 붙습니다. 창, 적, 보스, 매니저 등 동적 오브젝트는 여전히 Play 시 생성·초기화됩니다.

비 없는 5단 하이브리드 구성은 절차형 하늘, 가져온 Far/Mid/Near 이미지 3단, 절제된 절차형 전경을 겹칩니다. 패럴랙스 이미지는 별도 Scene root `Five Layer Hybrid Parallax Background` 아래에 `UndergroundMarket`, `IndustrialPort`, `BusanHarbor` 3개 테마 × Far/Mid/Near 3개 레이어 × 중앙/좌/우 반복본, 총 27개 `SpriteRenderer`로 저장됩니다. 반복본은 좌우 반전하지 않아 건축물이 이음새에서 거울처럼 접히지 않습니다. 이 렌더러는 Edit/Play가 공유하며 런타임에서 다시 생성하지 않습니다. Scene에서는 루트의 `Stage Background Theme`과 일치하는 현재 스테이지 테마만 표시하고, Play도 그 `SpriteRenderer`와 배치를 그대로 사용합니다. 세 이미지 레이어는 편집 가능한 `CameraStart` 프레임에서 같은 원점으로 정렬되고, 서로 다른 속도로 움직입니다. 배경 세트는 카메라 위치나 체크포인트가 아니라 씬의 `Stage Background Theme`으로 스테이지 전체에 고정됩니다. 현재 단일 스테이지는 `UndergroundMarket`을 끝까지 유지하며, 보스 격파 후 기록 코어를 회수해 클리어한 다음 실제 다음 스테이지가 시작될 때만 `IndustrialPort`, `BusanHarbor` 순으로 바꿀 수 있습니다. 산나비와 같은 16:9 구도를 기준으로 월드를 런타임 `RenderTexture` 프레임 버퍼에서 정확히 320×180으로 렌더한 뒤 1920×1080 화면에 정수 6배 표시합니다. 카메라 `Orthographic Size`는 `12.5`, 카메라와 배경 위치는 7.2 PPU 그리드에 맞추며, 창 비율이 달라져도 화면을 늘이지 않고 레터박스/필러박스로 16:9 플레이 영역을 유지합니다. 이 프레임 버퍼는 저장되는 이미지 에셋이 아닙니다.

## 배경음악과 음량

- `Resources/GameplayMusic`의 네 곡(`Magnetic Spear` 2곡, `회색 강철 도시의 맥박` 2곡)을 플레이 중 무작위로 연속 재생합니다. 직전 곡은 다음 선택에서 제외하며, 곡 전환은 오디오 시계로 예약합니다.
- 타이틀 화면부터 재생하며, 새 게임·로딩·내부 브리핑·플레이로 넘어가도 같은 곡이 이어집니다. 일시정지·설정·사망·체크포인트 복귀 중에도 계속 재생되며 클리어 시 정지합니다.
- 타이틀의 `설정` 또는 플레이 중 `Esc → 설정`에서 `전체 음량`과 `배경음악 음량`을 각각 조절합니다. 마우스 슬라이더 또는 위아래로 항목 선택 후 좌우 키를 사용하며, 변경값은 다음 실행에도 유지됩니다. 배경음악 기본 음량은 70%입니다.
- 긴 음악은 스트리밍으로 불러옵니다. 원본 MP3 내부의 도입부·마무리·무음은 편집하지 않았습니다.
- 이번 배경음악 및 설정 변경에서는 사용자 요청에 따라 테스트·플레이 실행·빌드를 수행하지 않았습니다.

## 씬에서 맵 수정

1. Play를 멈춘 Edit Mode에서 Hierarchy의 `[SCENE AUTHORING - EDIT THIS LAYOUT]`을 펼칩니다. Play Mode에서 바꾼 Transform은 종료할 때 Unity가 되돌리므로 씬 수정은 Edit Mode에서 합니다.
2. `01 GEOMETRY - MOVE AND SCALE`의 지형·자석 앵커·위험물은 Move/Rotate/Scale 도구로 배치합니다.
3. `02 ACTORS AND CAMERA - MOVE THESE`의 Player는 마커가 아니라 `Rigidbody2D`, `CapsuleCollider2D`, `MagneticSpearPlayer`가 붙은 실제 씬 GameObject입니다. 이 Player를 옮기고 저장하면 Play도 그 위치에서 시작합니다. 적·보스 표시자는 런타임 생성 위치를 정하는 스폰 마커입니다. 이 그룹의 `Main Camera - EDITABLE 320x180 START FRAME`은 실제 Unity Camera이며, 선택하면 Scene 뷰에서 프레임과 시작 위치를 확인할 수 있습니다. Play는 이 씬 카메라를 그대로 재사용하며, 픽셀 그리드 일치를 위해 `Orthographic Size`는 `12.5`를 유지합니다.
4. `03 CHECKPOINTS AND TUTORIALS`의 트리거는 위치와 크기를 조절하고, 튜토리얼 문구는 Inspector에서 수정합니다.
5. 루트 Inspector의 `Stage Background Theme`에서 이 스테이지 전체의 배경을 정합니다. 별도 Scene root `Five Layer Hybrid Parallax Background`에는 3개 테마의 Far/Mid/Near와 각 레이어의 좌우 반복본까지 27개 `SpriteRenderer`가 실제로 저장되며, Scene에서는 현재 선택한 테마만 보입니다. `04 PARALLAX STAGE BACKGROUNDS - ANCHORS ONLY`의 오브젝트는 맵 구성 참고용이며 배경 정렬점이나 플레이 중 전환 트리거가 아닙니다.
6. `Ctrl+S`로 씬을 저장하고 Play로 결과를 확인합니다.

루트가 삭제되었을 때만 `Tools > Magnetic Spear > Scene > Prepare Editable World Layout` 또는 `prototype_prepare_scene_authoring`으로 기본 저작 레이아웃을 다시 만들 수 있습니다. 정상 루트가 이미 있으면 기존 배치를 덮어쓰지 않고 선택·포커스만 합니다. `RoadVisualTilemap`은 별도의 시각 저작 레이어이며 게임플레이 충돌체를 만들지 않습니다.

## Unity CLI

Unity CLI와 실험 패키지 `com.unity.pipeline`이 연결되어 있어 실행 중인 에디터를 터미널에서 제어할 수 있습니다. 프로젝트 루트에서 다음 명령을 사용합니다.

```powershell
unity --format json status --project-path .
unity --format json command --project-path . prototype_status
unity --format json command --project-path . prototype_validate
unity --format json command --project-path . prototype_prepare_scene_authoring
unity --format json command --project-path . prototype_focus_scene_camera
unity --format json command --project-path . prototype_reveal_scene_player
unity --format json command --project-path . prototype_sync_stage_parallax
unity --format json command --project-path . prototype_rebuild_background_catalog
unity --format json command --project-path . prototype_build_road_tiles --confirm true
unity --format json command --project-path . prototype_validate_road_tiles
unity --format json command --project-path . prototype_build_compact_road_tiles
unity --format json command --project-path . prototype_validate_compact_road_tiles
unity --format json command --project-path . prototype_open_compact_road_palette
unity --format json command --project-path . prototype_build_windows --confirm true
```

`Tools/UnityCli.ps1` 래퍼를 사용하면 `status`, `validate`, `build`, `open`, `commands` 동작을 짧게 실행할 수 있습니다.

```powershell
.\Tools\UnityCli.ps1 status
.\Tools\UnityCli.ps1 validate
.\Tools\UnityCli.ps1 compact-road-build
.\Tools\UnityCli.ps1 compact-road-validate
.\Tools\UnityCli.ps1 compact-road-open
.\Tools\UnityCli.ps1 reveal-scene-player
.\Tools\UnityCli.ps1 sync-stage-parallax
```

CLI와 Pipeline은 아직 실험 단계이므로 `Packages/manifest.json`과 `Packages/packages-lock.json`에 기록된 패키지 버전을 프로젝트와 함께 유지합니다.

## 조작

| 기능 | 키보드/마우스 |
|---|---|
| 이동 | `A` / `D` |
| 점프 / 공중 점프 | `Space` |
| 대시 | `Left Shift` |
| 기본 / 0.6초 차징 공격 | 마우스 왼쪽 |
| 조준 | 마우스 |
| 창 투척 | 마우스 오른쪽 |
| 자기 가속 | `Q` 유지 |
| 창 귀환 | `R` |
| 기록 코어 회수 | `E` |
| 일시정지 | `Esc` |

게임패드는 점프(A), 공격(X), 대시(RB), 가속(LT 버튼 계열), 귀환(Y)의 보조 입력이 들어 있지만, 마우스 조준/트리거 축 차이 때문에 현재 검증 기준은 키보드·마우스입니다.

자동 접근은 지형의 부착점 3.8m 앞에서 줄을 해제하고 창을 즉시 회수합니다. 위쪽 지형으로 접근하면 짧게 전진·상승하며 일반 공중 이동으로 이어지고, 창 끝에서 정지하지 않습니다. 도착 후 0.24초는 점프·대시·공격을 이어 갈 수 있는 입력 여유이며 이동을 멈추지 않습니다. 공중 점프와 대시는 도착 시 다시 채워지고, 적에게 접근할 때는 실제 자기장 공격 사거리를 유지합니다. 자동 접근을 끈 수동 투척은 기존 Q 당기기와 스윙을 유지합니다.

## 직접 맵 제작하기

`Tools > 자기창 > 맵 제작 도우미`를 열면 초보자용 **쉬운 제작**에서 시작합니다. **1. 기능 고르기 → 2. 위치·내용 바꾸기 → 3. 확인하고 적용** 순서로 진행하세요. **시작·안내 / 적·목표 / 장치**에서 설명 카드를 고르고 배치판을 클릭하면 기능이 준비됩니다. 기본은 한 번 배치이며 여러 개를 놓을 때 **같은 기능 여러 개 놓기**를 켭니다.

**2. 위치·내용 바꾸기**에서 표식을 선택해 위치와 문구를 수정합니다. **움직이는 발판**은 방향·거리·빠르기를 고르고, **문 + 창 스위치**는 연결된 표식을 따로 옮깁니다. 좌표 등은 **숫자로 자세히 조정**에서 입력합니다. **캐릭터 시작 위치**(플레이어 시작점), **처음 보이는 화면**(카메라 시작점), **보스**, **클리어 목표**(기록 코어)는 기존 지점을 가져와 이동합니다. 그 밖의 기존 기능은 **이미 있는 기능 옮기기**에서 가져옵니다. **씬에 적용**을 눌러야 실제 씬이 바뀌며, 적용은 Unity의 `Ctrl+Z` 한 번으로 되돌릴 수 있습니다. 적용 후 씬을 저장하고 Play로 확인하세요.

**상세 도구**에는 기존 배치안 편집, 타일과 배경, 씬 배치 점검 탭이 있으며 쉬운 제작과 같은 배치안을 사용합니다. 가져온 뒤 원본 기능이나 대상 씬/스테이지가 달라지면 적용을 중단하고 충돌을 알려줍니다. 적용 후 대기 목록은 비워지며, 배치안을 버려도 기존 씬 기능은 삭제되지 않습니다. 배치안은 `Library/MagneticSpear/MapDraft.asset`에 로컬 저장되므로 창 닫기나 스크립트 재컴파일 후에도 이어집니다. `Library` 삭제나 다른 컴퓨터로 공유하기 전에는 씬에 적용하고 저장하세요. 엑셀에는 **씬에 적용한 결과부터** 기존 자동 동기화로 반영됩니다.

배치판은 기능의 위치·영역·연결 확인용입니다. 길과 벽은 Scene의 Tile Palette에서 직접 만듭니다. **상세 도구 → 타일과 배경**의 타일 편집·배경·DB 도구는 씬/DB를 직접 처리하며 배치안에 대기하지 않습니다. 처음 놓아 보는 예제와 기능별 설명, 지형 분류, 엑셀 시트 안내는 [맵 제작 사용 가이드](맵제작_사용가이드.md)를 참고하세요. 도우미를 여는 것만으로 맵을 다시 배치하거나 저장하지 않습니다.

## 구현 범위

- 5.5 타일/초 이동, 코요테 0.10초, 점프 버퍼 0.12초, 가변 점프, 공중 1회 점프
- 3.5 타일/0.18초 대시
- 창 투척 14 타일/초, 최대 18 타일, 금속/적 고정, 0.8초 귀환 안전 복구
- `Q` 자기 가속 최고 12 타일/초, 120도/초 방향 보정, 0.75 타일 도달 반경
- 기본 1.0 / 차징 2.2 / 투척 0.8 / 귀환 0.56 / 가속 공격 1.4 / 회수 공격 1.6
- HP 3, 피격 무적 0.8초, 낙사/사망 체크포인트 복구
- 철편 군집체, 자화 경비체, 중갑 파쇄체 3종
- 70%/35% 전환을 갖는 3단계 철맥 수문장
- 시작, 지하철, 재개발, 변전 시설, 보스 앞의 5개 체크포인트
- 지하철·재개발·변전 시설을 우상승/좌회전/고저차 하강으로 접어 배치한 다층 지그재그 동선
- 보스 처치 후 기록 코어 `E` 상호작용과 종료 화면
- 코드 생성 단음 효과음, 카메라 선행/제한 줌아웃, HUD, 일시정지
- 배경·제목·메뉴 이미지가 분리된 `이폴스` 타이틀 화면과 시작 전 입력 잠금
- 절차형 하늘 + 이미지 Far/Mid/Near + 절차형 전경의 5단 패럴랙스, 스테이지 고정 배경, 7.2 PPU 픽셀 스냅
- Edit/Play 공용으로 씬에 저장되는 3 테마 × Far/Mid/Near × 중앙/좌/우 반복본 27개 패럴랙스 `SpriteRenderer`
- 씬에 저장되는 지형 39개, Player 1개, 스폰·트리거, 패럴랙스 배경 앵커 3개의 Edit Mode 저작 레이아웃

## 이미지 에셋 정책

승인된 타이틀 이미지 3장은 `Resources/IpolsTitle`에 원본 PNG로 보관합니다. `IpolsTitleScreen`이 배경과 로고를 표시하고, 메뉴 이미지를 행별로 읽어 `IpolsTitleMenu` 셰이더로 선택·비활성 상태를 표현합니다. 새 이미지 파일을 런타임에 생성하지 않습니다. 타이틀은 게임 월드의 픽셀 버퍼 바깥에서 같은 16:9 영역에 표시되며, 별도 씬이나 맵 재배치는 필요하지 않습니다. 가져오기 설정은 Point, Clamp, 미맵 없음, 비압축, 원본 크기 유지입니다.

기존 `D:\2D_RPG` 프로젝트에서 가져온 배경·오브젝트·타일 PNG는 `Assets/MagneticSpearPrototype/Art/ImportedBackgrounds` 아래에 원본 그대로 보관합니다. 이 가운데 패럴랙스 카탈로그 12장은 기본 3개 스테이지 세트용 9장과 선택 보관된 `SeoulRain` 3장으로 구성합니다. 기본 플레이에는 `SeoulRain`과 `PrototypeRainField`를 사용하지 않습니다. 11개 원본 블록 시트에서 만든 기존 64×64 도트 파생 시트 11개는 `Tiles/PixelRoadTiles`, 새 16×16 compact atlas와 검토 preview 38개는 `Tiles/CompactRoadTiles`에 서로의 GUID를 건드리지 않는 별도 시스템으로 보관합니다. `RoadVisualTilemap`은 시각 전용 저작 레이어이며 게임플레이 충돌체를 생성하지 않습니다.

캐릭터 Player의 호스트 GameObject와 물리 컴포넌트는 씬에 저장되지만, 보이는 캐릭터 visual은 Play 시 `MeshFilter`/`MeshRenderer`, `LineRenderer`, `TrailRenderer`로 붙습니다. Scene용 `SpriteRenderer` 프리뷰는 대신 Play에서 비활성화됩니다. 창, 적, 보스, 이펙트 등 동적 오브젝트는 계속 Collider2D와 절차형 렌더러를 조합해 런타임 생성합니다. 런타임에는 이미지 생성 코드가 없으며, 에디터 전용 `PixelRoadTilePipeline`만 원본을 보존한 채 도트 파생 시트를 다시 만드는 데 `Texture2D.EncodeToPNG`를 사용합니다.

에디터 메뉴 `Tools > Magnetic Spear > Validate Prototype`는 이미지 폴더 범위, 12장 카탈로그 의존성, Point/Clamp/PPU100/미맵 설정, Scene에 저장된 27개 패럴랙스 `SpriteRenderer`와 현재 테마 표시 상태, 반복본 좌우 반전 부재, 단일 패럴랙스 컴포넌트, 카메라 12.5 구도, 위치 기반 배경 전환 부재, 비 효과 부재, 배경 충돌체 부재, 실제 씬 Player와 Scene-to-Runtime 배치 일치 여부를 같이 검사합니다.

## 도트 길 Rule Tile

- 공식 `2D Tilemap Extras 6.0.3`의 `RuleTile`/`RuleOverrideTile` 사용
- 원본 1254×1254 시트와 기존 GUID는 그대로 유지
- 투명 여백을 제거한 뒤 타일당 64×64, 테마당 64색, 시트당 256×256으로 파생
- 시트당 16개, 총 176개 Sprite를 `Point / Clamp / Mipmap Off / Uncompressed / PPU 64`로 임포트
- `SpringVillage_RoadRuleTile` 1개를 기준으로 나머지 10개 테마는 Rule Override Tile로 구성
- 계단·특수 표면·격자·배수구 등은 테마마다 수동 Tile 10개로 분리
- 자동 셀의 연결 면을 보정하고, 테마별 좌우 캡·경사 방향과 Rule ID를 검증
- `SpringVillage` 원본의 배경 연결형 마젠타 프린지를 제거하고 누락된 반대 방향 경사를 파생
- Rule Tile과 수동 Tile의 Collider는 현재 `None`으로, 기존 프로토타입 충돌체에 영향을 주지 않는 시각 전용 상태

사용법과 인덱스 표는 `Assets/MagneticSpearPrototype/Art/ImportedBackgrounds/Tiles/PixelRoadTiles/README.md`에 정리했습니다.

## Compact Road Tilemap

- 16×16 atlas cell 안에서 논리 8×8 도트를 최근접 2배 확대
- 범용 master `CompactRoadConnectedRuleTile` 1개와 원본 11개 source theme의 `RuleOverrideTile`
- 47개 canonical 8-neighbor 규칙으로 raw mask 256개 전체 처리
- source theme마다 13~16번 원본 셀을 보존한 수동 feature 4개(`Sprite` collider)
- 범용 + 11개 theme의 12행 Palette, 행마다 자동 brush 1개와 수동 feature 4개
- `RoadVisualTilemap`을 자동 선택하는 open 명령과 source pixel provenance/idempotence 검증

상세 사용법은 `Assets/MagneticSpearPrototype/Art/ImportedBackgrounds/Tiles/CompactRoadTiles/README.md`에 정리했습니다. 기존 `PixelRoadTiles` pipeline과 산출물은 수정하지 않습니다.

## Play 시작 최적화

Editor의 Enter Play Mode Options는 `DisableDomainReload`만 사용합니다. 씬은 매번 다시 로드하며, 게임 진행·플레이어·카메라는 처음 상태에서 시작합니다. 새 런타임 정적 상태나 이벤트를 추가할 때는 `RuntimeInitializeOnLoadMethod(SubsystemRegistration)`에서 초기화하고 반복 Play를 확인해야 합니다. 스크립트를 수정한 뒤 컴파일하는 과정은 계속 필요합니다.

Compact Road 타일은 셀 하나의 규칙을 평가하는 동안만 주변 연결 조회를 공유합니다. 규칙 결과나 스프라이트를 영구 캐시하지 않아 페인트·지우기·RuleOverride 변경이 즉시 반영됩니다. 표면 자동 갱신은 검증한 타일맵의 변경 여부를 먼저 비교하고, 대기 중인 편집이 있으면 저장·Play 전에 처리합니다.

시작 시간은 `foundry_play_entry_measure --label 이름`으로 재고 `foundry_play_entry_timing_status`로 확인할 수 있습니다. 이 측정은 현재 씬을 저장하거나 다시 열지 않습니다. 검사 후에는 일반 Stop으로 편집 상태로 돌아갑니다.
