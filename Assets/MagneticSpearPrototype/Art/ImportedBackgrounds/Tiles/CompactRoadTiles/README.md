# Compact Road Tilemap

`CompactRoadTilePipeline`이 생성하는 16×16 셀 기반 Tilemap 아트입니다. 각 셀은 논리 8×8 도트를 최근접 2배 확대한 결과이며, 기존 `PixelRoadTiles`와 별도 경로에 저장됩니다.

- `KoreanCompactRoad_16.png`: 범용 마스터 atlas(64 sprites)
- `Themes/*`: 원본 11개 `_Blocks.png`에서 재표본화·양자화한 테마 atlas
- `Preview/*`: atlas, 사용 예, 256-mask, 테마 카탈로그 검토 이미지
- `Assets/MagneticSpearPrototype/Data/Tiles/CompactRoad`: 마스터 RuleTile, 11개 RuleOverrideTile, 수동 feature Tile 48개, 12행 Palette

자동 브러시는 47개 정규화 8-neighbor 규칙으로 모든 256개 입력 mask를 처리합니다. 자동 규칙 collider는 `Grid`, 각 테마 원본 13~16번 셀을 사용하는 수동 feature는 투명 실루엣 기반 `Sprite` collider입니다. 서로 다른 테마 브러시도 같은 연결 그룹으로 판정됩니다.

Unity 메뉴:

- `Tools > Magnetic Spear > Tiles > Compact Road > Build RuleTile Assets`
- `Tools > Magnetic Spear > Tiles > Compact Road > Validate Assets`
- `Tools > Magnetic Spear > Tiles > Compact Road > Open Ready-to-Paint Palette`

CLI:

```powershell
unity --format json command --project-path . prototype_build_compact_road_tiles
unity --format json command --project-path . prototype_validate_compact_road_tiles
unity --format json command --project-path . prototype_open_compact_road_palette
```

또는 `Tools/UnityCli.ps1`의 `compact-road-build`, `compact-road-validate`, `compact-road-open` 동작을 사용할 수 있습니다. 팔레트를 열면 이미 로드된 `RoadVisualTilemap`을 대상으로 선택하며, 일반 Grid/Tilemap을 자동 생성하지 않습니다.

검증은 11개 원본 PNG를 다시 읽어 출력 atlas 픽셀과 완전 비교하고, 64-sprite metadata, 47-rule graph, 11개 override instance, 256 mask의 live 선택, cross-theme 연결, 수동 feature physics shape와 Palette 60칸을 확인합니다.
