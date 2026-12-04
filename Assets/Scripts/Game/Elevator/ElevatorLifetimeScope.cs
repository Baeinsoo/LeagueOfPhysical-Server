using VContainer;

namespace LOP
{
    /// <summary>엘리베이터 정원 초과 덩어리(서버) — 문이 달린 월드 위에 판 엔진(짐·정원·점수)·봇·이동 게이트·방송을 얹는다.</summary>
    public class ElevatorLifetimeScope : GameLifetimeScope
    {
        protected override void ConfigureGame(IContainerBuilder builder)
        {
            //  문(ElevatorDoors)은 RegisterGame이 등록한다 — 월드와 룰이 같은 문 하나를 나눠 쓴다.
            builder.Register<ElevatorWorld>(Lifetime.Singleton).As<GameFramework.World.IWorld>().AsSelf();
            builder.Register<CharacterCreator>(Lifetime.Singleton);
            builder.Register<ICharacterCreator>(c => new ElevatorCharacterCreator(
                c.Resolve<CharacterCreator>(), c.Resolve<GameFramework.World.EntityRegistry>()), Lifetime.Singleton);
            RegisterGame(builder, runner);
        }

        /// <summary>
        /// 월드·몸 생성기를 뺀 나머지 등록(문·판 엔진·룰·봇·게이트·방송)과 틱 페이즈 연결. 시험이 실제 배선을 지나도록 따로 뺐다.
        /// </summary>
        public static void RegisterGame(IContainerBuilder builder, LOPRunner runner)
        {
            builder.Register<LOP.Elevator.ElevatorDoors>(Lifetime.Singleton);
            builder.Register(c => new LOP.Elevator.ElevatorMatch(unchecked((uint)c.Resolve<IMatchSeed>().Value)), Lifetime.Singleton);
            builder.Register<ElevatorRunClock>(Lifetime.Singleton);
            builder.Register(c => new TriGrabBotFill(ElevatorTestBots.ReadFillTo, LOP.Elevator.ElevatorConfig.MinPlayersWithBots), Lifetime.Singleton);
            builder.Register<IGameRuleSystem>(c => new ElevatorRuleSystem(
                c.Resolve<IRoomDataStore>(),
                c.Resolve<EntitySpawner>(),
                c.Resolve<LOP.Elevator.ElevatorMatch>(),
                c.Resolve<LOP.Elevator.ElevatorDoors>(),
                c.Resolve<ElevatorRunClock>(),
                c.Resolve<TriGrabBotFill>()), Lifetime.Singleton);

            builder.Register(c => new ElevatorMatchSystem(
                c.Resolve<LOP.Elevator.ElevatorMatch>(),
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<GameFramework.World.IWorld>(),
                c.Resolve<ElevatorRunClock>()), Lifetime.Singleton);
            builder.Register(c => new ElevatorMoveGateSystem(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<LOP.Elevator.ElevatorMatch>(),
                c.Resolve<GameFramework.World.IWorld>()), Lifetime.Singleton);
            builder.Register(c => new ElevatorStateBroadcastSystem(
                c.Resolve<LOP.Elevator.ElevatorMatch>(),
                c.Resolve<GameFramework.ISessionManager>()), Lifetime.Singleton);
            builder.Register(c => new ElevatorBotSystem(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<LOP.Elevator.ElevatorMatch>(),
                c.Resolve<InputBufferSystem>(),
                c.Resolve<IMatchSeed>(),
                MountedArcheryBots.IsBot), Lifetime.Singleton);

            // 시스템이 러너를 직접 잡으면 순환이 생겨 빌드 콜백에서 붙인다(TriGrabLifetimeScope와 같다).
            builder.RegisterBuildCallback(container =>
            {
                //  봇 입력은 사람 입력이 처리되기 전(Begin)에 이번 틱 번호로 넣어야 같은 틱에 쓰인다.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.Begin>(container.Resolve<ElevatorBotSystem>());
                //  이동 게이트는 봇 입력이 들어간 뒤, 입력 확정(ServerInputSystem)보다 앞이어야 이번 틱에 먹는다.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.Begin>(container.Resolve<ElevatorMoveGateSystem>());
                //  순서가 뜻이다: 판 진행 → 방송.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<ElevatorMatchSystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<ElevatorStateBroadcastSystem>());
            });
        }
    }
}
