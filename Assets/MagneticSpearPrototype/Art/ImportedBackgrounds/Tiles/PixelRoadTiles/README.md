# 도트 길 Rule Tile

원본 11개 블록 시트를 훼손하지 않고 Unity Tilemap용 64×64 도트 타일로 변환한 결과입니다.

## 폴더

- `Themes`: 테마별 256×256 PNG. 각 시트는 64×64 Sprite 16개로 분할됨
- `RuleTiles`: `SpringVillage` 마스터 RuleTile 1개와 테마별 RuleOverrideTile 10개
- `ManualTiles`: 자동 연결에 넣으면 어색한 특수 표면·채움·계단·격자·배수구 타일

## 자동 연결 인덱스

| 인덱스 | 용도 |
|---|---|
| 01 | 기본 상단/보행면 |
| 02 | 낮은 확률의 파손 상단 변형 |
| 05 | 내부 채움 |
| 09/10 | 두꺼운 지형의 좌우 끝 |
| 11/12 | 얇은 돌출부의 좌우 끝 |

이 시트는 완전한 47타일 블롭 지형 세트가 아니므로 플랫폼 상단 중심 규칙만 사용합니다. `03/04`, `06~08`, `13~16`은 `ManualTiles`에서 직접 칠합니다.

자동 셀은 반복 배치 시 투명 틈이 생기지 않도록 역할별 연결 면만 보정했습니다. 테마마다 다른 `09/10` 캡과 `13/14` 경사 방향도 이름에 맞게 매핑했으며, `SpringVillage`의 배경 연결형 마젠타 프린지와 중복 경사를 정리했습니다.

## 사용

1. Unity에서 `Window > 2D > Tile Palette`를 엽니다.
2. `RuleTiles`에서 원하는 테마의 RuleTile 또는 RuleOverrideTile을 팔레트로 드래그합니다.
3. 특수 표면, 계단, 격자와 배수구는 같은 테마의 `ManualTiles`에서 추가합니다.
4. 현재 에셋은 시각 전용으로 Collider가 `None`입니다. 프로토타입의 기존 충돌체를 그대로 사용합니다.

`ManualTiles`는 자동 지형의 이웃으로 판정되지 않으므로 경사나 배수구 경계에서 RuleTile은 끝 캡을 선택합니다. 이는 플랫폼 상단 중심 구성의 의도된 동작이며, 완전 자동 경사 전이가 필요하면 별도 전이 규칙을 추가해야 합니다.

도트 시트를 다시 만들려면 `Tools > Magnetic Spear > Tiles > Build Pixel Road Rule Tiles`을 실행하거나 다음 CLI 명령을 사용합니다.

```powershell
unity --format json command --project-path . prototype_build_road_tiles --confirm true
unity --format json command --project-path . prototype_validate_road_tiles
```

원본 1254×1254 PNG와 `.meta`는 수정하지 않습니다.
