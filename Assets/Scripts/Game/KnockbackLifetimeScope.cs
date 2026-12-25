using UnityEngine;
using VContainer;

namespace LOP
{
    /// <summary>Knockback 덩어리(서버) — 칸 바닥 위에서 걷다 떨어지면 탈락하는 몸들.</summary>
    public class KnockbackLifetimeScope : GameLifetimeScope
    {
        protected override void ConfigureGame(IContainerBuilder builder)
        {
            builder.Register<KnockbackConfigProvider>(Lifetime.Singleton);
            builder.Register<KnockbackConfig>(c => c.Resolve<KnockbackConfigProvider>().Get(), Lifetime.Singleton);
            builder.Register<KnockbackMatchMode>(c => c.Resolve<KnockbackConfigProvider>().GetMatchMode(), Lifetime.Singleton);

            RegisterWorld(builder);

            builder.Register<ICharacterCreator, KnockbackPlayerCreator>(Lifetime.Singleton);
            builder.Register(c => new KnockbackMatchState(c.Resolve<KnockbackWorld>().Capsules), Lifetime.Singleton);
            builder.Register(c => new KnockbackFallSystem(
                c.Resolve<KnockbackMatchState>(),
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<GameFramework.World.IWorld>(),
                c.Resolve<KnockbackConfig>(),
                c.Resolve<EntitySpawner>().Despawn), Lifetime.Singleton);
            builder.Register(c => c.Resolve<KnockbackConfigProvider>().GetTestBotFill(KnockbackTestBots.ReadFillTo), Lifetime.Singleton);
            builder.Register<IGameRuleSystem, KnockbackRuleSystem>(Lifetime.Singleton);

            builder.Register(c => new KnockbackHitSystem(
                c.Resolve<KnockbackWorld>(),
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<KnockbackMatchState>(),
                c.Resolve<KnockbackConfig>(),
                c.Resolve<GameFramework.World.IEventSink>(),
                c.Resolve<KnockbackPillars>(),
                random: new System.Random(unchecked((int)c.Resolve<IMatchSeed>().Value ^ 0x48495453))), Lifetime.Singleton);
            builder.Register(c => new KnockbackSuperSystem(
                c.Resolve<KnockbackWorld>(),
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<KnockbackMatchState>(),
                c.Resolve<KnockbackConfig>(),
                c.Resolve<GameFramework.World.IEventSink>(),
                new System.Random(unchecked((int)c.Resolve<IMatchSeed>().Value ^ 0x53555052))), Lifetime.Singleton);
            builder.Register(c => new KnockbackZoneSystem(
                c.Resolve<KnockbackMatchState>(),
                c.Resolve<KnockbackConfig>(),
                c.Resolve<KnockbackWorld>(),
                new System.Random(unchecked((int)c.Resolve<IMatchSeed>().Value))), Lifetime.Singleton);
            //  존 시스템과 난수 줄기를 나누려고 씨앗에 상수를 섞는다 — 같으면 상자 자리가 다음 원 자리와 붙어 다닌다.
            builder.Register(c => new KnockbackCrateSystem(
                c.Resolve<KnockbackMatchState>(),
                c.Resolve<KnockbackConfig>(),
                c.Resolve<KnockbackWorld>(),
                c.Resolve<GameFramework.World.EntityRegistry>(),
                new System.Random(unchecked((int)c.Resolve<IMatchSeed>().Value ^ 0x43524154)),
                c.Resolve<KnockbackPillars>()), Lifetime.Singleton);
            builder.Register(c => new KnockbackCapsuleSystem(
                c.Resolve<KnockbackMatchState>(),
                c.Resolve<KnockbackConfig>(),
                c.Resolve<KnockbackWorld>(),
                c.Resolve<GameFramework.World.EntityRegistry>(),
                new System.Random(unchecked((int)c.Resolve<IMatchSeed>().Value ^ 0x43415053)),
                c.Resolve<KnockbackPillars>()), Lifetime.Singleton);
            builder.Register(c => new KnockbackChainCreditSystem(
                c.Resolve<KnockbackWorld>(),
                c.Resolve<KnockbackMatchState>()), Lifetime.Singleton);
            builder.Register<KnockbackStateBroadcastSystem>(Lifetime.Singleton);
            builder.Register(c => new KnockbackBotSystem(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<KnockbackWorld>(),
                c.Resolve<KnockbackMatchState>(),
                c.Resolve<KnockbackConfig>(),
                c.Resolve<InputBufferSystem>(),
                c.Resolve<IMatchSeed>()), Lifetime.Singleton);

            // 시스템이 러너를 직접 잡으면 순환이 생겨 빌드 콜백에서 붙인다(DodgeLifetimeScope와 같다).
            builder.RegisterBuildCallback(container =>
            {
                //  봇 입력은 사람 입력이 처리되기 전(Begin)에 이번 틱 번호로 넣어야 같은 틱에 쓰인다.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.Begin>(container.Resolve<KnockbackBotSystem>());
                //  순서가 뜻이다: 연쇄 크레딧(이번 틱 탄 맞음이 덮기 전) → 맞음 → 떨어짐/사라짐 → 원 공개 → 방송.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<KnockbackChainCreditSystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<KnockbackHitSystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<KnockbackFallSystem>());
                //  필살기는 맞음·떨어짐 뒤에: 그 틱에 날려졌거나 떨어지기 시작한 사람의 든 필살기를 같은 틱에 취소한다.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<KnockbackSuperSystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<KnockbackZoneSystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<KnockbackCrateSystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<KnockbackCapsuleSystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<KnockbackStateBroadcastSystem>());
            });
        }

        /// <summary>
        /// 월드와 월드가 쓰는 시스템을 등록한다. 설정(KnockbackConfig)과 공용 서비스는 부르는 쪽이 등록한다.
        /// 시험이 실제 배선을 지나도록 따로 뺐다.
        /// </summary>
        public static void RegisterWorld(IContainerBuilder builder)
        {
            // 바닥은 월드와 이동 시스템이 같은 한 개를 나눠 쓴다.
            builder.Register<KnockbackFloor>(c => c.Resolve<KnockbackConfig>().CreateFloor(), Lifetime.Singleton);
            builder.Register<KnockbackMoveSystem>(c => c.Resolve<KnockbackConfig>().CreateMoveSystem(
                c.Resolve<KnockbackFloor>(),
                c.Resolve<GameFramework.Physics.ICollisionQuery>(),
                LayerMask.GetMask("Default", "Character")), Lifetime.Singleton);

            builder.Register(c => new KnockbackFireSystem(c.Resolve<KnockbackConfig>()), Lifetime.Singleton);
            builder.Register(c => new BodyCollisionSystem(
                BodySizes.CharacterRadius, BodySizes.CharacterHeight,
                c.Resolve<KnockbackConfig>().BodyRestitution, new UnityEngine.Vector3(1, 0, 1)), Lifetime.Singleton);

            builder.Register(c => new KnockbackPillars(c.Resolve<KnockbackConfig>().Pillars, c.Resolve<KnockbackFloor>(), c.Resolve<IMatchSeed>()), Lifetime.Singleton);
            //  IDisposable이라 스코프가 끝날 때 컨테이너가 기둥 몸(GameObject)을 지운다.
            builder.Register(c => new KnockbackPillarColliders(c.Resolve<KnockbackPillars>()), Lifetime.Singleton);

            builder.Register<KnockbackWorld>(c => new KnockbackWorld(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<GameFramework.World.WorldEventBuffer>(),
                c.Resolve<KnockbackMoveSystem>(),
                c.Resolve<GameFramework.World.IMotionBridge>(),
                c.Resolve<KnockbackFloor>(),
                c.Resolve<KnockbackFireSystem>(),
                c.Resolve<BodyCollisionSystem>(),
                c.Resolve<KnockbackConfig>(),
                c.Resolve<KnockbackPillars>(),
                //  내 몸 맞음 예측(KnockbackOwnHitPrediction)은 주지 않는다 — 서버에선 모든 몸이 시뮬 대상이라
                //  켜면 KnockbackHitSystem보다 먼저 탄을 먹어 맞음 사건·막타 크레딧이 사라진다.
                c.Resolve<KnockbackPillarColliders>()), Lifetime.Singleton)
                .As<GameFramework.World.IWorld>().AsSelf();
        }
    }
}
