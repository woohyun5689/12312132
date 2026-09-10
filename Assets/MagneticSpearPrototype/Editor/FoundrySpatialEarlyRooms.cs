using UnityEngine;

namespace MagneticSpearPrototype.Editor
{
    public static partial class FoundryMapBuilder
    {
        private static SpatialRoom[] CreateEarlySpatialRooms() => new[]
        {
            new SpatialRoom {
                title="첫 건물 · 상승과 하강", hint="건물 옆으로 올라 지붕을 건너세요. 반대편 벽을 따라 내려오면 다음 골목입니다.",
                width=128,roofHeight=64,exitFloor=12,
                masses=new[] { SR(0,-20,16,4),SR(0,20,16,64),SR(32,-20,56,28),SR(32,44,56,64),SR(80,-20,128,12),SR(80,28,128,64) },
                route=new[] { CP(4,8),CP(24,8),CP(24,36),CP(68,36),CP(68,20),CP(124,16) },
                landings=new[] { CP(4,4.05f),CP(44,28.05f),CP(96,12.05f),CP(120,12.05f) }
            },
            new SpatialRoom {
                title="엇갈린 두 갱도",hint="첫 지붕에서 다음 벽을 고르세요. 두 번의 상승은 높이와 착지 위치가 다릅니다.",
                width=132,roofHeight=84,exitFloor=48,
                masses=new[] { SR(0,-20,20,4),SR(0,20,20,84),SR(36,-20,60,28),SR(36,46,60,84),SR(76,-20,132,48),SR(76,66,132,84) },
                route=new[] { CP(4,8),CP(28,8),CP(28,36),CP(68,36),CP(68,56),CP(128,52) },
                landings=new[] { CP(4,4.05f),CP(48,28.05f),CP(92,48.05f),CP(124,48.05f) }
            },
            new SpatialRoom {
                title="끊긴 바닥 · 천장 횡단",hint="바닥 대신 교량 밑면을 이어 사용하세요. 중앙 기둥 위에서 쉬었다가 다음 천장으로 건너갈 수 있습니다.",
                width=136,roofHeight=52,exitFloor=4,
                masses=new[] { SR(0,-20,20,4),SR(0,20,20,52),SR(20,24,48,52),SR(48,26,84,52),SR(84,20,108,52),SR(108,-20,136,4),SR(108,20,136,52),SR(60,-20,72,8) },
                route=new[] { CP(4,8),CP(28,12),CP(48,14),CP(60,16),CP(80,12),CP(96,10),CP(132,8) },
                landings=new[] { CP(4,4.05f),CP(66,8.05f),CP(128,4.05f) },
                hazards=new[] { SR(20,-10,60,-7),SR(72,-10,108,-7) }
            },
            new SpatialRoom {
                title="큰 중정 · 맞은편 하강",hint="넓은 지붕 아래를 가로지른 뒤 오른쪽 건물의 옆면으로 내려가세요. 아래의 붉은 구역은 회복 지점이 아닙니다.",
                width=152,roofHeight=78,exitFloor=12,
                masses=new[] { SR(0,-20,20,4),SR(0,20,20,78),SR(40,-20,68,34),SR(40,60,84,78),SR(100,-20,152,12),SR(100,30,152,78) },
                route=new[] { CP(4,8),CP(30,8),CP(30,44),CP(78,44),CP(88,44),CP(88,20),CP(148,16) },
                landings=new[] { CP(4,4.05f),CP(54,34.05f),CP(116,12.05f),CP(144,12.05f) },
                hazards=new[] { SR(74,0,96,16) }
            },
            new SpatialRoom {
                title="삼층 건물 · 왼쪽 우회",hint="첫 회랑 끝에서 올라간 뒤 중간층을 왼쪽으로 건너세요. 왼쪽 갱도로 한 층 더 올라가면 출구가 오른쪽에 있습니다.",
                width=128,roofHeight=124,exitFloor=100,
                masses=new[] { SR(0,-20,16,4),SR(0,20,16,124),SR(32,-20,80,28),SR(32,46,80,66),SR(32,84,104,100),SR(104,-20,128,100),SR(104,118,128,124) },
                route=new[] { CP(4,8),CP(24,8),CP(24,36),CP(88,36),CP(88,74),CP(24,74),CP(24,108),CP(104,108),CP(124,104) },
                landings=new[] { CP(4,4.05f),CP(52,28.05f),CP(52,66.05f),CP(60,100.05f),CP(120,100.05f) }
            },
            new SpatialRoom {
                title="매달린 건물 아래 · 깊은 하강",hint="왼쪽 벽을 따라 내려가 매달린 건축물 아래로 통과하세요. 출구는 맞은편 건물의 낮은 층에 있습니다.",
                width=144,roofHeight=52,exitFloor=-64,
                masses=new[] { SR(0,-100,20,4),SR(0,20,20,52),SR(36,-24,64,52),SR(80,-100,144,-64),SR(80,-46,144,52) },
                route=new[] { CP(4,8),CP(28,8),CP(28,-32),CP(68,-32),CP(72,-36),CP(84,-56),CP(140,-60) },
                landings=new[] { CP(4,4.05f),CP(96,-63.95f),CP(136,-63.95f) },
                hazards=new[] { SR(20,-84,80,-80) }
            },
            new SpatialRoom {
                title="분리된 지붕 · 두 번의 도약",hint="연결되지 않은 지붕 사이를 천장과 이동 크레인으로 건너세요. 각 지붕에서 다음 착지 높이를 확인할 수 있습니다.",
                width=160,roofHeight=70,exitFloor=20,
                masses=new[] { SR(0,-24,20,4),SR(0,20,20,70),SR(36,-24,60,24),SR(36,42,84,70),SR(84,-24,108,26),SR(84,44,108,70),SR(132,-24,160,20),SR(108,38,160,70) },
                route=new[] { CP(4,8),CP(28,8),CP(28,32),CP(68,32),CP(96,32),CP(120,28),CP(156,24) },
                landings=new[] { CP(4,4.05f),CP(48,24.05f),CP(96,26.05f),CP(152,20.05f) }
            },
            new SpatialRoom {
                title="거대한 상부 교량 · 반대편 상승",hint="큰 교량의 밑면을 따라 이동하세요. 중앙 회복 기둥을 지난 뒤 오른쪽 갱도에서 출구 지붕으로 올라갑니다.",
                width=144,roofHeight=92,exitFloor=36,
                masses=new[] { SR(0,-24,20,4),SR(0,20,20,92),SR(36,32,100,92),SR(62,-24,74,14),SR(116,-24,144,36),SR(116,54,144,92) },
                route=new[] { CP(4,8),CP(28,8),CP(28,24),CP(52,24),CP(86,24),CP(108,24),CP(108,44),CP(140,40) },
                landings=new[] { CP(4,4.05f),CP(68,14.05f),CP(128,36.05f),CP(136,36.05f) },
                hazards=new[] { SR(30,-8,54,-4),SR(80,-8,106,-4) }
            }
        };
    }
}
