# 가져온 배경 리소스

- 원본: `D:\2D_RPG\Assets\Game\Art`
- 가져온 날짜: 2026-08-21
- 폴더: `Environment`, `Parallax`, `Tiles`, `MapObjects`
- 원본 이미지: PNG 68개
- 파생 이미지: 도트 Rule Tile 시트 PNG 11개
- 현재 합계: PNG 79개
- 상태: 원본 보관과 도트 Rule Tile 제작 완료, 대표 씬에는 아직 배치하지 않음

원본 파일은 이동하거나 수정하지 않았습니다. PNG와 기존 Unity `.meta` 파일을 함께 복사해 Point 필터와 Sprite 임포트 설정을 유지했습니다.

## 도트 Rule Tile 파생본

- 원본: `Tiles/Themes/<Theme>/<Theme>_Blocks.png` 11개
- 출력: `Tiles/PixelRoadTiles/Themes/<Theme>/<Theme>_RoadTiles_64.png`
- 변환: 16개 셀을 각각 분리하고 투명 여백을 정리한 뒤 64×64로 축소, 테마별 64색 팔레트로 양자화
- 보정: 자동 길 셀의 연결 면, 테마별 좌우 캡과 경사 방향, `SpringVillage`의 배경 연결형 마젠타 프린지와 누락 경사 보정
- 재구성: 정확한 64×64 셀 16개를 4×4의 256×256 시트로 배치
- 임포트: Sprite Multiple, PPU 64, Point, Clamp, Mipmap Off, Uncompressed
- 연결: `SpringVillage` RuleTile 1개와 다른 테마 RuleOverrideTile 10개

이 파생본은 에디터 전용 `PixelRoadTilePipeline`으로 다시 만들 수 있으며, 원본 파일과 원본 Unity GUID는 변경하지 않습니다. 전용 검증은 셀 개수뿐 아니라 연결 면 알파, 경사 방향, Rule ID와 마젠타 잔재도 검사합니다.
