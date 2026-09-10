using UnityEngine;

namespace MagneticSpearPrototype.Editor
{
    public static partial class FoundryMapBuilder
    {
        // Authored building masses, not a constant-width extrusion of the route.
        // Coordinates are metres local to each room; route points are body centres.
        // Every room enters above a 4m floor and has a reachable 20m entry ceiling.
        private static SpatialRoom[] CreateLateSpatialRooms()
        {
            return new[]
            {
                new SpatialRoom
                {
                    title = "이중 승강 갱도",
                    hint = "첫 건물 옆으로 오른 뒤 지붕 아래를 건너세요. 두 번째 갱도에서는 더 높은 테라스로 올라갑니다.",
                    width = 176, roofHeight = 88, exitFloor = 48,
                    masses = new[]
                    {
                        SR(0,-20,20,4), SR(0,20,20,88),
                        SR(36,-20,60,26), SR(36,44,60,88),
                        SR(76,-20,100,48), SR(76,66,100,88),
                        SR(116,-20,176,48), SR(116,66,176,88)
                    },
                    route = new[] { CP(4,8), CP(28,8), CP(28,34), CP(68,34), CP(68,56), CP(108,56), CP(172,52) },
                    landings = new[] { CP(4,4.05f), CP(48,26.05f), CP(88,48.05f), CP(128,48.05f), CP(168,48.05f) },
                    hazards = new Rect[0]
                },
                new SpatialRoom
                {
                    title = "광고교 아래 장거리 횡단",
                    hint = "끊어진 바닥 대신 높이가 달라지는 교량 밑면을 이어 쓰세요. 세 개의 넓은 회복턱에서 다음 천장을 고를 수 있습니다.",
                    width = 192, roofHeight = 52, exitFloor = 4,
                    masses = new[]
                    {
                        SR(0,-20,20,4), SR(0,20,32,52),
                        SR(32,24,60,52), SR(60,20,88,52), SR(88,26,116,52),
                        SR(116,18,144,52), SR(144,24,168,52), SR(168,20,192,52),
                        SR(48,-20,68,2), SR(96,-20,116,4), SR(144,-20,164,0), SR(176,-20,192,4)
                    },
                    route = new[] { CP(4,8), CP(24,8), CP(32,0), CP(56,10), CP(76,10), CP(104,16), CP(132,10), CP(156,14), CP(172,12), CP(188,8) },
                    landings = new[] { CP(4,4.05f), CP(56,2.05f), CP(104,4.05f), CP(152,.05f), CP(184,4.05f) },
                    hazards = new Rect[0]
                },
                new SpatialRoom
                {
                    title = "반대편 테라스 · 삼층 우회",
                    hint = "아래 회랑 끝에서 오른 뒤 중간 지붕을 왼쪽으로 건너세요. 반대편 갱도로 한 층 더 올라가면 오른쪽 출구로 이어집니다.",
                    width = 208, roofHeight = 124, exitFloor = 36,
                    masses = new[]
                    {
                        SR(0,-20,20,4), SR(0,20,20,124),
                        SR(36,-20,88,20), SR(36,36,88,60),
                        SR(36,84,64,100), SR(64,84,92,100), SR(92,84,120,100),
                        SR(104,-20,128,100),
                        SR(152,-20,208,36), SR(152,56,208,124)
                    },
                    // The leftward traversal is on a separate floor, never over
                    // the incoming centreline. Only the upper passage reaches the exit.
                    route = new[] { CP(4,8), CP(28,8), CP(28,28), CP(96,28), CP(96,68), CP(28,68), CP(28,108), CP(140,108), CP(140,44), CP(204,40) },
                    landings = new[] { CP(4,4.05f), CP(48,20.05f), CP(72,60.05f), CP(56,100.05f), CP(112,100.05f), CP(168,36.05f), CP(200,36.05f) },
                    hazards = new Rect[0]
                },
                new SpatialRoom
                {
                    title = "안쪽 중정과 상승 테라스",
                    hint = "넓어진 건물 틈에서 다음 벽을 먼저 확인하세요. 낮은 중정의 회복턱에 내려가도 오른쪽 건물 벽으로 다시 올라올 수 있습니다.",
                    width = 192, roofHeight = 72, exitFloor = 28,
                    masses = new[]
                    {
                        SR(0,-20,20,4), SR(0,20,20,72),
                        SR(36,-20,60,20), SR(36,40,60,72),
                        SR(68,-20,80,4),
                        SR(84,-20,112,40), SR(84,60,112,72),
                        SR(136,-20,192,28), SR(136,48,192,72)
                    },
                    route = new[] { CP(4,8), CP(28,8), CP(28,28), CP(72,28), CP(72,48), CP(124,48), CP(124,36), CP(188,32) },
                    landings = new[] { CP(4,4.05f), CP(48,20.05f), CP(74,4.05f), CP(96,40.05f), CP(148,28.05f), CP(184,28.05f) },
                    hazards = new Rect[0]
                },
                new SpatialRoom
                {
                    title = "낙차 교량과 되받아 오르기",
                    hint = "높은 지붕 끝에서 아래 회랑으로 내려갑니다. 낮은 통로를 빠져나온 뒤 맞은편 건물 벽을 잡아 출구 높이까지 올라가세요.",
                    width = 192, roofHeight = 68, exitFloor = 24,
                    masses = new[]
                    {
                        SR(0,-20,20,4), SR(0,20,20,68),
                        SR(36,-20,60,32), SR(36,52,60,68),
                        SR(76,-20,100,0), SR(76,20,100,68),
                        SR(116,-20,140,24), SR(116,44,140,68),
                        SR(156,-20,192,24), SR(156,44,192,68)
                    },
                    route = new[] { CP(4,8), CP(28,8), CP(28,40), CP(68,40), CP(68,8), CP(108,8), CP(108,32), CP(148,32), CP(188,28) },
                    landings = new[] { CP(4,4.05f), CP(48,32.05f), CP(88,.05f), CP(128,24.05f), CP(168,24.05f), CP(184,24.05f) },
                    hazards = new Rect[0]
                },
                new SpatialRoom
                {
                    title = "상부 편도 회랑과 하부 출구",
                    hint = "두 건물의 높이를 차례로 오른 뒤 긴 벽을 따라 내려가세요. 마지막은 낮게 매달린 상부 건축물 아래로 지나갑니다.",
                    width = 208, roofHeight = 100, exitFloor = 8,
                    masses = new[]
                    {
                        SR(0,-20,20,4), SR(0,20,20,100),
                        SR(36,-20,60,24), SR(36,44,60,100),
                        SR(76,-20,100,48), SR(76,68,100,100),
                        SR(120,-20,144,12), SR(120,36,144,100),
                        SR(160,-20,208,8), SR(160,28,208,100)
                    },
                    route = new[] { CP(4,8), CP(28,8), CP(28,32), CP(68,32), CP(68,56), CP(108,56), CP(108,20), CP(152,20), CP(204,12) },
                    landings = new[] { CP(4,4.05f), CP(48,24.05f), CP(88,48.05f), CP(132,12.05f), CP(172,8.05f), CP(200,8.05f) },
                    hazards = new Rect[0]
                },
                new SpatialRoom
                {
                    title = "쌍둥이 기둥 사이 상부 돌파",
                    hint = "중간 회랑을 건넌 뒤 두 건물 사이의 긴 갱도로 올라갑니다. 상부 지붕을 넘어야 마지막 출구 테라스에 내려설 수 있습니다.",
                    width = 208, roofHeight = 104, exitFloor = 44,
                    masses = new[]
                    {
                        SR(0,-20,20,4), SR(0,20,20,104),
                        SR(36,-20,60,20), SR(36,40,60,64),
                        SR(84,-20,108,80),
                        SR(132,-20,208,44), SR(132,64,208,104)
                    },
                    route = new[] { CP(4,8), CP(28,8), CP(28,28), CP(72,28), CP(72,88), CP(120,88), CP(120,52), CP(204,48) },
                    landings = new[] { CP(4,4.05f), CP(48,20.05f), CP(96,80.05f), CP(156,44.05f), CP(200,44.05f) },
                    hazards = new Rect[0]
                },
                new SpatialRoom
                {
                    title = "최종 연결교 · 상승과 낙차의 연결",
                    hint = "높은 지붕, 낮은 교량 밑, 마지막 수직 갱도를 차례로 연결하세요. 출구 앞 빈 공간은 넓은 상부 교량의 밑면을 따라 건넙니다.",
                    width = 240, roofHeight = 100, exitFloor = 48,
                    masses = new[]
                    {
                        SR(0,-20,20,4), SR(0,20,20,100),
                        SR(36,-20,60,28), SR(36,48,60,100),
                        SR(84,-20,108,8), SR(84,24,112,100),
                        SR(128,-20,152,48), SR(128,68,152,100),
                        SR(176,-20,192,44), SR(196,-20,240,48),
                        SR(152,68,180,100), SR(180,68,208,100), SR(208,68,240,100)
                    },
                    route = new[] { CP(4,8), CP(28,8), CP(28,36), CP(72,36), CP(72,16), CP(120,16), CP(120,56), CP(236,52) },
                    landings = new[] { CP(4,4.05f), CP(48,28.05f), CP(96,8.05f), CP(140,48.05f), CP(182,44.05f), CP(232,48.05f) },
                    hazards = new Rect[0]
                }
            };
        }
    }
}
