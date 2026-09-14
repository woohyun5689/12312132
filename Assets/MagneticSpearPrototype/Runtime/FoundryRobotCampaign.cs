using System;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public enum FoundryRobotKind { Flyer, Gunner, Shield, Leaper, Reactor }
    public enum FoundryRobotState { Idle, Windup, Active, Recovery, Dead }

    [Serializable]
    public sealed class FoundryRobotProfile
    {
        public FoundryRobotKind kind;
        public float health = 1, detectionH = 12;
        [Min(0f), Tooltip("기본 이동 속도. 비행형은 Unity 단위/초, 지상형은 H/초입니다. 비행형은 이 값이 실제 최대 이동 속도입니다.")]
        public float moveSpeedH = 1.65f;
        public float triggerH, reachH, windup, recovery = .5f, cooldown = 1.8f;
        [Min(.1f), Tooltip("총병의 초당 탄환 이동 거리입니다. 1H는 플레이어 높이입니다.")]
        public float projectileSpeedH = 16f;
        [Min(.1f), Tooltip("공격 준비·회복·재공격과 탄환·돌진·도약에 적용할 배속입니다. 기본 이동 속도는 별도입니다.")]
        public float attackSpeedMultiplier = 2f;
        public int damage = 1;
        [Tooltip("방패병이 등 뒤의 플레이어 쪽으로 돌아서는 데 필요한 시간입니다.")]
        public float shieldTurnDelay = .4f;
        public static FoundryRobotProfile Default(FoundryRobotKind kind)
        {
            var p = new FoundryRobotProfile { kind = kind };
            switch (kind)
            {
                case FoundryRobotKind.Flyer:
                    p.moveSpeedH=4f;
                    p.attackSpeedMultiplier=4f;
                    p.triggerH=3.9f; p.reachH=3.9f; p.windup=.6f; p.recovery=1.2f; p.cooldown=2.2f; break;
                case FoundryRobotKind.Gunner:
                    p.triggerH=7.8f; p.reachH=10.4f; p.windup=.35f; p.cooldown=1.3f; break;
                case FoundryRobotKind.Shield:
                    p.moveSpeedH=.975f; p.triggerH=1.3f; p.reachH=1.56f;
                    p.windup=.4f; p.cooldown=1.6f; break;
                case FoundryRobotKind.Leaper:
                    p.triggerH=3.9f; p.reachH=1.04f; p.windup=.6f; p.cooldown=2.4f;
                    p.moveSpeedH=2.025f; break;
                case FoundryRobotKind.Reactor:
                    p.health=1; p.triggerH=1.56f; p.reachH=2.34f; p.windup=1;
                    p.damage=2; p.moveSpeedH=1.875f; break;
            }
            return p;
        }
    }

    [Serializable]
    public sealed class FoundryRobotSpawn
    {
        public string id;
        [Range(1,16)] public int stage;
        public FoundryRobotKind kind;
        [Tooltip("월드 좌표의 발 위치. 비행형은 공중 기준점입니다.")]
        public Vector2 position;
        public Vector2 patrolX;
    }

    [CreateAssetMenu(menuName="Iron Foundry/Robot Campaign")]
    public sealed class FoundryRobotCampaign : ScriptableObject
    {
        public const string ResourcePath = "FoundryRobots/Campaign";
        [Tooltip("공격 거리의 1H. 기존 플레이어 충돌체 높이와 같습니다.")]
        public float playerHeight = 1.75f;
        public FoundryRobotProfile[] profiles = Array.Empty<FoundryRobotProfile>();
        public FoundryRobotSpawn[] spawns = Array.Empty<FoundryRobotSpawn>();
        public FoundryRobotProfile Profile(FoundryRobotKind kind)
        {
            foreach (var p in profiles) if (p != null && p.kind == kind) return p;
            return FoundryRobotProfile.Default(kind);
        }

        public void Spawn(Transform parent, MagneticSpearPlayer player, MagneticGameManager manager)
        {
            var root = new GameObject("Runtime - Cyber Robot Encounters");
            root.transform.SetParent(parent, false);
            foreach (var spawn in spawns)
            {
                var go = new GameObject(spawn.id);
                go.transform.SetParent(root.transform, false);
                var robot = go.AddComponent<FoundryRobotEnemy>();
                robot.Initialize(spawn, Profile(spawn.kind), player, playerHeight);
                manager.RegisterRobot(robot);
            }
        }
    }
}
