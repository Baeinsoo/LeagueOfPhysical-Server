using VContainer;

namespace LOP
{
    /// <summary>TriGrab 덩어리(서버) — 걷는 몸 위에 판 엔진(카드·갈고리·점수)·봇·방송을 얹는다.</summary>
    public class TriGrabLifetimeScope : GameLifetimeScope
    {
        protected override void ConfigureGame(IContainerBuilder builder)
        {
            builder.Register<GameFramework.World.IWorld>(c => new LOPWorld(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<GameFramework.World.WorldEventBuffer>(),
                c.Resolve<MovementSystem>(),
                c.Resolve<AbilitySystem>(),
                c.Resolve<StatusEffectSystem>(),
                c.Resolve<AbilityEffectExecutor>(),
                //  몸끼리는 서로 지나간다 — 이동 sweep은 맵(Default)만 보고, 몸끼리 밀어내기도 하지 않는다.
                //  좁은 길에서 내 예측은 남의 몸을 과거 자리(보간)로 보고 서버는 지금 자리로 봐서, 몸에 막혔다 풀릴 때마다
                //  되감기로 1 m 넘게 튀었다(12-03 판 실측). 서버와 같은 설정이어야 한다.
                new KinematicMoveSystem(c.Resolve<GameFramework.Physics.ICollisionQuery>(), UnityEngine.LayerMask.GetMask("Default")),
                new MotionBridge(UnityEngine.LayerMask.GetMask("Default"), 0, 1f),
                c.Resolve<AbilityActivator>()), Lifetime.Singleton);
            builder.Register<CharacterCreator>(Lifetime.Singleton);
            builder.Register<ICharacterCreator>(c => new TriGrabCharacterCreator(
                c.Resolve<CharacterCreator>(), c.Resolve<GameFramework.World.EntityRegistry>()), Lifetime.Singleton);
            RegisterGame(builder, runner);
        }

        /// <summary>
        /// 월드·몸 생성기를 뺀 나머지 등록(판 엔진·룰·봇·방송)과 틱 페이즈 연결. 시험이 실제 배선을 지나도록 따로 뺐다.
        /// </summary>
        public static void RegisterGame(IContainerBuilder builder, LOPRunner runner)
        {
            //  세 판 세트를 모두 등록하고 맵 id로 하나만 쓴다 — 안 고른 쪽은 만들어지지도 틱에 물리지도 않는다.
            RegisterRing(builder);
            RegisterBrick(builder);
            RegisterPalm(builder);
            builder.Register<IGameRuleSystem>(c => MapId(c.Resolve<IRoomDataStore>()) switch
            {
                BrickWallSeats.BrickWallMapId => c.Resolve<BrickWallRuleSystem>(),
                PalmRuleSystem.PalmMapId => c.Resolve<PalmRuleSystem>(),
                _ => c.Resolve<TriGrabRuleSystem>(),
            }, Lifetime.Singleton);

            // 시스템이 러너를 직접 잡으면 순환이 생겨 빌드 콜백에서 붙인다(DodgeLifetimeScope와 같다).
            builder.RegisterBuildCallback(container =>
            {
                int mapId = MapId(container.Resolve<IRoomDataStore>());
                if (mapId == PalmRuleSystem.PalmMapId)
                {
                    runner.RegisterSystem<LOP.Event.LOPRunner.Update.Begin>(container.Resolve<PalmBotSystem>());
                    runner.RegisterSystem<LOP.Event.LOPRunner.Update.Begin>(container.Resolve<PalmMoveGateSystem>());
                    runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<PalmMatchSystem>());
                    runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<PalmStateBroadcastSystem>());
                    return;
                }
                if (mapId == BrickWallSeats.BrickWallMapId)
                {
                    runner.RegisterSystem<LOP.Event.LOPRunner.Update.Begin>(container.Resolve<BrickWallBotSystem>());
                    runner.RegisterSystem<LOP.Event.LOPRunner.Update.Begin>(container.Resolve<BrickWallMoveGateSystem>());
                    runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<BrickWallMatchSystem>());
                    runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<BrickWallStateBroadcastSystem>());
                    return;
                }
                //  봇 입력은 사람 입력이 처리되기 전(Begin)에 이번 틱 번호로 넣어야 같은 틱에 쓰인다.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.Begin>(container.Resolve<TriGrabBotSystem>());
                //  이동 막기는 봇 입력이 들어간 뒤, 입력 확정(ServerInputSystem)보다 앞이어야 이번 틱에 먹는다.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.Begin>(container.Resolve<TriGrabMoveGateSystem>());
                //  순서가 뜻이다: 판 진행 → 방송.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<TriGrabMatchSystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(container.Resolve<TriGrabStateBroadcastSystem>());
            });
        }

        private static void RegisterRing(IContainerBuilder builder)
        {
            builder.Register(c => new LOP.TriGrab.TriGrabMatch(unchecked((int)c.Resolve<IMatchSeed>().Value)), Lifetime.Singleton);
            builder.Register<TriGrabRunClock>(Lifetime.Singleton);
            builder.Register(c => new TriGrabBotFill(TriGrabTestBots.ReadFillTo, LOP.TriGrab.TriGrabConfig.MinPlayersWithBots), Lifetime.Singleton);
            builder.Register<TriGrabRuleSystem>(Lifetime.Singleton);

            builder.Register<TriGrabMatchSystem>(Lifetime.Singleton);
            builder.Register(c => new TriGrabMoveGateSystem(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<LOP.TriGrab.TriGrabMatch>()), Lifetime.Singleton);
            builder.Register<TriGrabStateBroadcastSystem>(Lifetime.Singleton);
            builder.Register(c => new TriGrabBotSystem(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<LOP.TriGrab.TriGrabMatch>(),
                c.Resolve<InputBufferSystem>(),
                c.Resolve<IMatchSeed>(),
                MountedArcheryBots.IsBot), Lifetime.Singleton);
        }

        private static void RegisterBrick(IContainerBuilder builder)
        {
            builder.Register(c => new LOP.TriGrab.Brick.BrickMatch(unchecked((uint)c.Resolve<IMatchSeed>().Value)), Lifetime.Singleton);
            builder.Register<BrickWallRunClock>(Lifetime.Singleton);
            builder.Register(c => new BrickWallRuleSystem(
                c.Resolve<IRoomDataStore>(),
                c.Resolve<EntitySpawner>(),
                c.Resolve<LOP.TriGrab.Brick.BrickMatch>(),
                c.Resolve<BrickWallRunClock>(),
                new TriGrabBotFill(TriGrabTestBots.ReadFillTo, LOP.TriGrab.Brick.BrickConfig.MinPlayersWithBots)), Lifetime.Singleton);
            builder.Register<BrickWallMatchSystem>(Lifetime.Singleton);
            builder.Register<BrickWallMoveGateSystem>(Lifetime.Singleton);
            builder.Register<BrickWallStateBroadcastSystem>(Lifetime.Singleton);
            builder.Register(c => new BrickWallBotSystem(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<LOP.TriGrab.Brick.BrickMatch>(),
                c.Resolve<InputBufferSystem>(),
                c.Resolve<IMatchSeed>(),
                MountedArcheryBots.IsBot), Lifetime.Singleton);
        }

        private static void RegisterPalm(IContainerBuilder builder)
        {
            builder.Register(c => new LOP.TriGrab.Palm.PalmMatch(unchecked((uint)c.Resolve<IMatchSeed>().Value)), Lifetime.Singleton);
            builder.Register(c => new PalmRuleSystem(
                c.Resolve<IRoomDataStore>(),
                c.Resolve<EntitySpawner>(),
                c.Resolve<LOP.TriGrab.Palm.PalmMatch>(),
                c.Resolve<BrickWallRunClock>(),
                new TriGrabBotFill(TriGrabTestBots.ReadFillTo, LOP.TriGrab.Palm.PalmConfig.MinPlayersWithBots)), Lifetime.Singleton);
            builder.Register<PalmMatchSystem>(Lifetime.Singleton);
            builder.Register<PalmMoveGateSystem>(Lifetime.Singleton);
            builder.Register<PalmStateBroadcastSystem>(Lifetime.Singleton);
            builder.Register(c => new PalmBotSystem(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<LOP.TriGrab.Palm.PalmMatch>(),
                c.Resolve<InputBufferSystem>(),
                c.Resolve<IMatchSeed>(),
                MountedArcheryBots.IsBot), Lifetime.Singleton);
        }

        /// <summary>이번 판 맵 id. 읽을 수 없으면 0(원판으로 간다).</summary>
        private static int MapId(IRoomDataStore roomDataStore)
        {
            var rounds = roomDataStore.match?.rounds;
            return rounds == null || rounds.Length == 0 ? 0 : rounds[MatchSceneResolver.CurrentRoundIndex(rounds.Length)].mapId;
        }
    }
}
