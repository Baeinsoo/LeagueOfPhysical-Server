using GameFramework;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// Flappy Race의 플레이어 몸(새)을 만든다(서버). 캐릭터와 달리 체력·마나·레벨·어빌리티가 없다.
    /// </summary>
    public class FlappyBirdCreator : ICharacterCreator
    {
        private readonly GameFramework.World.EntityRegistry entityRegistry;
        private readonly FlappyConfig config;

        public FlappyBirdCreator(GameFramework.World.EntityRegistry entityRegistry, FlappyConfig config)
        {
            this.entityRegistry = entityRegistry;
            this.config = config;
        }

        public void Create(CharacterCreationData creationData)
        {
            var worldEntity = new GameFramework.World.Entity(creationData.entityId);
            worldEntity.Add(new GameFramework.World.Transform
            {
                Position = creationData.position.ToNumerics(),
                Rotation = Quaternion.Euler(creationData.rotation).ToNumerics(),
            });
            worldEntity.Add(new GameFramework.World.Velocity { Linear = creationData.velocity.ToNumerics() });
            worldEntity.Add(new EntityKind(EntityType.Character));
            worldEntity.Add(new Appearance(creationData.visualId));
            PlayerLookAttach.Attach(worldEntity, creationData.look);
            worldEntity.Add(new MotionContributions());
            // 새 몸은 시뮬이 쓰는 그 값(TbFlappyConfig)에서 온다 — 물리 팔로워가 다른 몸을 세우면
            // 겹침 밀어내기가 시뮬이 모르는 위치 점프를 만든다. BodyLength가 지름보다 크면 누운
            // 캡슐이다(FlappyBodyShape — 클·서가 같은 식을 쓴다).
            worldEntity.Add(FlappyBodyShape.For(config));
            //  기수 머리 판정 원 — 클·서가 같은 식으로 붙여야 머리가 닿는 장면에서 예측과 권위가 안 갈린다.
            FlappyHead head = FlappyBodyShape.HeadFor(config);
            if (head.Exists)
            {
                worldEntity.Add(new FlappyHeadShape(head));
            }
            worldEntity.Add(new FinishState());
            worldEntity.Add(new FinishPlacement());
            // 지금까지 EntityBinder가 하드코딩하던 값을 그대로 옮긴 것 — 거동 변화 없음.
            worldEntity.Add(new GameFramework.World.PhysicsConfig(
                GameFramework.World.BodyKind.Kinematic, freezeRotation: true, isTrigger: false));
            worldEntity.Add(new FlappyStun());
            worldEntity.Add(new FlappyDash());
            worldEntity.Add(new FlappyFlapCombo());

            if (string.IsNullOrEmpty(creationData.userId) == false)
            {
                worldEntity.Add(new GameFramework.World.Ownership(creationData.userId));
                //  날갯짓이 조작의 전부라 늦게 온 날갯짓이 사라지면 크게 끌려 내려간다 — 10틱(0.2초) 안이면 살린다(spec 2026-12-14).
                worldEntity.Add(new InputBuffer
                {
                    LateOneShotWindow = LateFlapWindowTicks,
                    LateOneShotApply = LateFlapApply(),
                });
                worldEntity.Add(new OneShotReadiness());
            }
            worldEntity.Add(new GameFramework.World.Simulated());   // 서버는 모든 몸을 시뮬한다
            entityRegistry.Add(worldEntity);

            Debug.Log($"[World] Registered flappy bird {worldEntity.Id}");
        }

        private const int LateFlapWindowTicks = 10;

        //  측정 판에서 "살리지 않으면 몇 개가 사라지나"를 재려고 에디터에서만 끌 수 있게 둔다(기본 켬).
        private static bool LateFlapApply()
        {
#if UNITY_EDITOR
            return UnityEditor.EditorPrefs.GetBool("LOP.Debug.LateFlapApply", true);
#else
            return true;
#endif
        }
    }
}
