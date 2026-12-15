using VContainer;
using VContainer.Unity;

namespace LOP
{
    /// <summary>Skydive 덩어리(서버) — 떨어지는 월드, 하늘에 세우는 룰.</summary>
    public class SkydiveLifetimeScope : GameLifetimeScope
    {
        protected override void ConfigureGame(IContainerBuilder builder)
        {
            builder.Register<SkydiveConfigProvider>(Lifetime.Singleton);
            builder.Register<SkydiveConfig>(c => c.Resolve<SkydiveConfigProvider>().Get(), Lifetime.Singleton);

            builder.Register<SkydiveMoveSystem>(Lifetime.Singleton);
            //  몸개그 장애물(구름 쿠션·먹구름·갈매기·상승 기류) — 시제품이라 배치는 맵 씬이 아니라 공용 코드 표에서 맵 id로 고른다.
            //  클·서가 같은 맵 id로 같은 표를 써야 예측이 권위와 갈리지 않는다.
            builder.Register(c => StormHazardLayout.ForMap(CurrentMapId(c.Resolve<IRoomDataStore>())), Lifetime.Singleton);
            builder.Register<StormHazardSystem>(Lifetime.Singleton);
            builder.Register<StaminaSystem>(Lifetime.Singleton);
            // 맵 씬의 WindVolume 마커가 맵 로드 시 여기에 자기를 넣는다.
            builder.Register<WindField>(Lifetime.Singleton);
            builder.Register<WindDriftSystem>(Lifetime.Singleton);
            //  아래로 떨어지므로 y가 작아지는 방향이다. 마커가 없는 맵을 위해 지면 높이를 폴백으로 준다.
            builder.Register(c => new FinishLineBounds(
                FinishAxis.Y, c.Resolve<SkydiveConfig>().GroundY), Lifetime.Singleton);
            builder.Register(c => new FinishSystem(
                c.Resolve<FinishLineBounds>(), FinishAxis.Y, increasing: false), Lifetime.Singleton);
            // 맵 씬의 DoorVolume 마커가 맵 로드 시 여기에 자기를 넣는다.
            builder.Register<DoorField>(Lifetime.Singleton);
            //  전 축으로 밀린다 — 사람이 옆으로도 밀려나는 게임이다(Flappy는 세로만).
            //  값은 클라와 반드시 같아야 한다. 다르면 예측이 권위와 갈려 러버밴딩이 난다.
            builder.Register(c => new BodyCollisionSystem(
                c.Resolve<SkydiveConfig>().BodyRadius,
                c.Resolve<SkydiveConfig>().BodyHeight,
                c.Resolve<SkydiveConfig>().Restitution,
                UnityEngine.Vector3.one), Lifetime.Singleton);
            builder.Register<GameFramework.World.IWorld>(c => new SkydiveWorld(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<GameFramework.World.WorldEventBuffer>(),
                c.Resolve<SkydiveMoveSystem>(),
                c.Resolve<StaminaSystem>(),
                c.Resolve<WindDriftSystem>(),
                c.Resolve<FinishSystem>(),
                c.Resolve<WindField>(),
                c.Resolve<DoorField>(),
                c.Resolve<BodyCollisionSystem>(),
                c.Resolve<SkydiveConfig>(),
                c.Resolve<GameFramework.Physics.ICollisionQuery>(),
                c.Resolve<GameFramework.World.IMotionBridge>(),
                // 클라와 같은 마스크여야 예측이 권위와 갈리지 않는다.
                UnityEngine.LayerMask.GetMask("Default"),
                c.Resolve<SavePadField>(),
                c.Resolve<ObstacleField>(),
                c.Resolve<CatchTargetField>(),
                c.Resolve<StormHazardField>(),
                c.Resolve<StormHazardSystem>(),
                lasers: c.Resolve<LaserField>()), Lifetime.Singleton);

            builder.Register<ICharacterCreator, SkydivePlayerCreator>(Lifetime.Singleton);
            builder.Register<IGameRuleSystem, SkydiveRuleSystem>(Lifetime.Singleton);

            // 맵 씬의 CheckpointMarker가 맵 로드 시 여기에 자기를 넣는다. 비어 있으면 옛 코드 표로 폴백.
            builder.Register<CheckpointField>(Lifetime.Singleton);
            //  맵 씬의 SavePad가 맵 로드 시 여기에 자기를 넣는다. 하나라도 있으면 부활은 각자 저장한 발판(없으면 출발).
            builder.Register<SavePadField>(Lifetime.Singleton);
            //  맵 씬의 도는 원판·날개·조리개가 맵 로드 시 여기에 자기를 넣는다. 시뮬이 매 틱 문과 같이 세운다.
            builder.Register<ObstacleField>(Lifetime.Singleton);
            //  맵 씬의 StarVolume(별 조각)이 맵 로드 시 여기에 자기를 넣는다 — 닿으면 결승(별 붙잡기).
            builder.Register<CatchTargetField>(Lifetime.Singleton);
            //  맵 씬의 RetryVolume이 맵 로드 시 여기에 자기를 넣는다 — 별을 놓치고 구름 아래로 빠지면 다시 떨어지기.
            builder.Register<RetryField>(Lifetime.Singleton);
            builder.Register(c => new SkydiveRetrySystem(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<RetryField>(),
                c.Resolve<SkydiveConfig>(),
                c.Resolve<GameFramework.World.IEventSink>()), Lifetime.Singleton);

            //  맵 씬의 LaserVolume 마커가 맵 로드 시 여기에 자기를 넣는다.
            builder.Register<LaserField>(Lifetime.Singleton);
            builder.Register(c => new SkydiveLaserSystem(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<LaserField>(),
                c.Resolve<SkydiveConfig>(),
                c.Resolve<CheckpointField>(),
                c.Resolve<GameFramework.World.IEventSink>(),
                c.Resolve<SavePadField>()), Lifetime.Singleton);

            builder.Register(c => new SkydiveDoorSystem(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<DoorField>(),
                c.Resolve<SkydiveConfig>(),
                c.Resolve<CheckpointField>(),
                c.Resolve<GameFramework.World.IEventSink>(),
                c.Resolve<SavePadField>()), Lifetime.Singleton);

            builder.Register(c => new SkydiveLandingSystem(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<SkydiveConfig>(),
                c.Resolve<CheckpointField>(),
                c.Resolve<GameFramework.World.IEventSink>(),
                c.Resolve<SavePadField>()), Lifetime.Singleton);

            builder.Register(c => new SkydiveDownedSystem(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<SkydiveConfig>(),
                c.Resolve<CheckpointField>(),
                c.Resolve<GameFramework.World.IEventSink>(),
                c.Resolve<SavePadField>()), Lifetime.Singleton);

            builder.Register<FinishTrackingSystem>(Lifetime.Singleton);
            // 도착 감시를 러너의 End 페이즈에 문다. 시스템이 스스로 IRunner를 잡으면
            // 러너→룰→도착→러너로 고리가 생겨 컨테이너가 아예 안 만들어진다.
            //
            // 아래 네 시스템끼리의 등록 순서는 결승 판정에는 영향이 없다 — FinishState는
            // world.Tick(러너가 이 End 페이즈보다 먼저 부른다) 안의 SkydiveWorld.Detection이
            // 이미 확정해 두고, FinishTrackingSystem은 그 결과를 옮겨 담을 뿐 스스로 판정하지
            // 않는다(FinishSystem.cs 참고). 그래서 레이저·문·착지가 End 안에서 FinishTrackingSystem보다
            // 앞이든 뒤든 결승 통과 여부는 달라지지 않는다.
            //
            // 죽음(착지·문·레이저)은 이제 즉시 부활이 아니라 쓰러짐이다. 부활은 SkydiveDownedSystem이
            // End의 맨 앞에서 끝 틱에 한다. End 안에서 죽은 몸은 쓰러진 채 남고, 다음 world.Tick이 쓰러진 몸을
            // 통째로 건너뛰므로 이미 비워진 LandingImpact나 죽은 자리를 보고 완주로 잘못 인정할 일이 없다.
            builder.RegisterBuildCallback(container =>
            {
                //  부활이 맨 앞 — 같은 틱에 끝 틱이 된 몸이 먼저 일어나야 아래 판정이 쓰러진 상태를 정확히 본다.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(
                    container.Resolve<SkydiveDownedSystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(
                    container.Resolve<SkydiveLaserSystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(
                    container.Resolve<SkydiveDoorSystem>());
                //  다시 떨어지기는 착지보다 먼저 — 별을 놓치고 구름에 세게 닿은 틱에 착지 사망(저장 발판으로 되돌림)이 먼저 가로채면 안 된다.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(
                    container.Resolve<SkydiveRetrySystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(
                    container.Resolve<SkydiveLandingSystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(
                    container.Resolve<FinishTrackingSystem>());
            });
        }

        private static int CurrentMapId(IRoomDataStore roomDataStore)
        {
            var rounds = roomDataStore.match?.rounds;
            if (rounds == null || rounds.Length == 0)
            {
                return 0;
            }
            return rounds[MatchSceneResolver.CurrentRoundIndex(rounds.Length)].mapId;
        }
    }
}
