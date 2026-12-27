using GameFramework;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 넉백 생존전의 몸(서버). 걷고 쏘고 떨어진다. 능력·탈것은 없다.
    /// </summary>
    public class KnockbackPlayerCreator : ICharacterCreator
    {
        private readonly GameFramework.World.EntityRegistry entityRegistry;

        private readonly KnockbackConfig config;

        public KnockbackPlayerCreator(GameFramework.World.EntityRegistry entityRegistry, KnockbackConfig config)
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
            worldEntity.Add(new GameFramework.World.Velocity());
            worldEntity.Add(new EntityKind(EntityType.Character));
            worldEntity.Add(new Appearance(creationData.visualId));
            PlayerLookAttach.Attach(worldEntity, creationData.look);
            worldEntity.Add(new GameFramework.World.Health(creationData.maxHP) { Current = creationData.currentHP });
            worldEntity.Add(new KnockbackGun(config.AmmoMax));
            worldEntity.Add(new KnockbackBody());
            if (config.ItemsEnabled)
            {
                worldEntity.Add(new KnockbackLoadout());
            }
            worldEntity.Add(new GameFramework.World.GroundState { IsGrounded = true });

            // 이 몸이 누구 것인지. 서버 공용 시스템들이 이걸로 엔티티→유저→세션을 찾는다.
            if (string.IsNullOrEmpty(creationData.userId) == false)
            {
                worldEntity.Add(new GameFramework.World.Ownership(creationData.userId));
            }
            //  발사는 한 번만 실리는 입력이라 늦게 오면 통째로 사라진다 — 8틱(0.16초) 안이면 살린다(spec 2026-12-27).
            worldEntity.Add(new InputBuffer { LateFireWindow = KnockbackLateFire.WindowTicks });
            worldEntity.Add(new OneShotReadiness());
            worldEntity.Add(new GameFramework.World.Simulated());

            // 클라와 같은 값이어야 예측이 안 어긋난다. 이 모양이 없으면 키네마틱 이동이 몸을 조용히 건너뛴다.
            worldEntity.Add(new GameFramework.World.CapsuleShape(BodySizes.CharacterRadius, BodySizes.CharacterHeight));
            worldEntity.Add(new GameFramework.World.PhysicsConfig(
                GameFramework.World.BodyKind.Kinematic, freezeRotation: true, isTrigger: false));

            entityRegistry.Add(worldEntity);

            Debug.Log($"[World] Registered knockback body {worldEntity.Id}");
        }
    }
}
