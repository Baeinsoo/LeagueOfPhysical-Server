using VContainer;
using VContainer.Unity;

namespace LOP
{
    /// <summary>Archery 덩어리(서버) — 제자리에 선 사수들, 날아가는 화살.</summary>
    public class ArcheryLifetimeScope : GameLifetimeScope
    {
        // 50Hz. 시뮬이 당긴 시간을 초로 환산할 때 쓴다.
        private const float TickInterval = 0.02f;

        protected override void ConfigureGame(IContainerBuilder builder)
        {
            builder.Register<ArcheryConfigProvider>(Lifetime.Singleton);
            builder.Register<ArcheryConfig>(c => c.Resolve<ArcheryConfigProvider>().Get(), Lifetime.Singleton);

            //  과녁이 언제 어디 서는지를 정하는 한 곳. 명단은 매치 시작 시점의 것을 그대로 쓴다 —
            //  중간에 나간 사람이 있어도 과녁 주인이 밀리지 않게(스펙 6.2절).
            builder.Register<ArcheryCourse>(c => new ArcheryCourse(
                c.Resolve<ArcheryConfig>(),
                c.Resolve<IMatchSeed>(),
                c.Resolve<IRoomDataStore>().match.playerList,
                TickInterval), Lifetime.Singleton);

            builder.Register<ArcheryAimSystem>(Lifetime.Singleton);
            builder.Register<ArcheryWorld>(c => new ArcheryWorld(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<GameFramework.World.WorldEventBuffer>(),
                c.Resolve<ArcheryAimSystem>(),
                c.Resolve<ArcheryCourse>(),
                TickInterval,
                //  사수가 자기 사대 안에서 걷는다. 실제로 도는지는 데이터가 정한다
                //  (코스의 걷는 속도가 0이면 한 줄도 안 돈다 — 원형 맵이 그렇다).
                c.Resolve<MovementSystem>(),
                c.Resolve<KinematicMoveSystem>(),
                c.Resolve<GameFramework.World.IMotionBridge>()), Lifetime.Singleton)
                .As<GameFramework.World.IWorld>().AsSelf();

            builder.Register<ICharacterCreator, ArcheryPlayerCreator>(Lifetime.Singleton);
            builder.Register<IGameRuleSystem, ArcheryRuleSystem>(Lifetime.Singleton);

            builder.Register<ArcheryWaveState>(Lifetime.Singleton);
            builder.Register<ArcheryRoundLog>(Lifetime.Singleton);
            builder.Register<ArcheryStandings>(Lifetime.Singleton);
            builder.Register(c => c.Resolve<ArcheryConfigProvider>().GetTestBotFill(ArcheryTestBots.ReadFillTo), Lifetime.Singleton);
            builder.Register(c => new ArcheryBotSystem(
                c.Resolve<ArcheryWorld>(),
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<ArcheryCourse>(),
                c.Resolve<InputBufferSystem>(),
                c.Resolve<IMatchSeed>().Value,
                TickInterval), Lifetime.Singleton);
            builder.Register(c => new ArcheryHitSystem(
                c.Resolve<ArcheryWorld>(),
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<GameFramework.World.WorldEventBuffer>(),
                c.Resolve<ArcheryCourse>(),
                c.Resolve<ArcheryWaveState>(),
                TickInterval,
                c.Resolve<ArcheryRoundLog>()), Lifetime.Singleton);
            builder.Register(c =>
            {
                //  틱마다 컨테이너를 부르지 않게 월드는 한 번만 꺼내 둔다.
                var world = c.Resolve<ArcheryWorld>();
                return new ArcheryRoundSystem(
                    () => world.GameplayStartTick,
                    () => world.Shots,
                    c.Resolve<GameFramework.World.EntityRegistry>(),
                    c.Resolve<GameFramework.World.WorldEventBuffer>(),
                    c.Resolve<ArcheryCourse>(),
                    c.Resolve<ArcheryRoundLog>(),
                    c.Resolve<ArcheryStandings>(),
                    c.Resolve<PlayerPresence>());
            }, Lifetime.Singleton);
            builder.Register<ArcheryStateBroadcastSystem>(Lifetime.Singleton);

            // 화살이 생긴 *뒤*에 판정해야 하므로 world.Tick 다음인 End에 문다. 그러면 여기서 쌓은
            // 사건은 이번 틱 드레인을 놓쳐 다음 틱(20ms 뒤)에 나간다 — 점수 자체는 스냅샷으로
            // 가므로 이 지연은 연출에만 걸린다.
            builder.RegisterBuildCallback(container =>
            {
                //  봇 입력은 이번 틱 입력을 꺼내기 전(Begin)에 들어가 있어야 한다.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.Begin>(
                    container.Resolve<ArcheryBotSystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(
                    container.Resolve<ArcheryHitSystem>());
                //  같은 틱에 맞은 화살까지 셈에 넣으려고 판정 다음에 라운드를 닫는다.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(
                    container.Resolve<ArcheryRoundSystem>());
                //  판정 다음에 내보낸다 — 같은 틱의 결과가 그 틱에 나간다.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(
                    container.Resolve<ArcheryStateBroadcastSystem>());
            });
        }
    }
}
