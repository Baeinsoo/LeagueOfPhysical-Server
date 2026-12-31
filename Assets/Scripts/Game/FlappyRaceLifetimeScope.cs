using UnityEngine;
using VContainer;

namespace LOP
{
    /// <summary>Flappy Race 덩어리(서버) — 새 월드·새 생성기·레이스 룰.</summary>
    public class FlappyRaceLifetimeScope : GameLifetimeScope
    {
        protected override void ConfigureGame(IContainerBuilder builder)
        {
            builder.Register<FlappyConfigProvider>(Lifetime.Singleton);
            builder.Register<FlappyConfig>(c => c.Resolve<FlappyConfigProvider>().Get(), Lifetime.Singleton);

            builder.Register<FlappyMoveSystem>(Lifetime.Singleton);
            builder.Register<FlappyStunSystem>(Lifetime.Singleton);
            builder.Register<FlappyDashSystem>(Lifetime.Singleton);
            //  연속 날갯짓 세기·고비 보상. 양쪽(클·서) 다 등록하고 월드에 넘겨야 한다 — 한쪽만 세면 고비마다 게이지가 갈린다.
            builder.Register<FlappyFlapComboSystem>(Lifetime.Singleton);
            //  새는 +x로 달린다. 폴백을 주지 않는다 — 마커가 없으면 룰이 Initialize에서 터뜨린다.
            builder.Register(c => new FinishLineBounds(FinishAxis.X), Lifetime.Singleton);
            builder.Register(c => new FinishSystem(
                c.Resolve<FinishLineBounds>(), FinishAxis.X, increasing: true), Lifetime.Singleton);
            // 맵 씬의 FlappyWindmill 마커가 맵 로드 시 여기에 자기를 넣는다. 등록이 없으면 마커의
            // [Inject]가 그 자리에서 씬 주입을 끊는다(WindField/LaserField와 같은 이유).
            builder.Register<FlappyWindmillField>(Lifetime.Singleton);
            // 진자·셔터 마커도 맵 로드 때 여기 들어온다. 양쪽 다 등록해야 한다 — 한쪽만 돌리면 곧장 갈린다.
            builder.Register<FlappyPendulumField>(Lifetime.Singleton);
            builder.Register<FlappyShutterField>(Lifetime.Singleton);
            // 승강기·낙석 마커도 맵 로드 때 여기 들어온다(진자·셔터와 같은 이유) — 클·서 양쪽 다 등록해야 한다.
            builder.Register<FlappyLiftField>(Lifetime.Singleton);
            builder.Register<FlappyRockfallField>(Lifetime.Singleton);
            // 광산 그랑프리의 굴착기·발판·승강기(박자 움직임)와 열차·비탈 광차(길 따라 달리기). 꼬리 바람도 뒤엣것이 답하므로
            // 한쪽만 등록하면 전진 속도까지 갈린다.
            builder.Register<FlappyCycleMoverField>(Lifetime.Singleton);
            builder.Register<FlappyPathMoverField>(Lifetime.Singleton);
            // 부스트 패드도 같은 이유로 등록이 필요하다. 이건 특히 양쪽 다 해야 한다 — 한쪽만
            // 등록하면 그쪽만 패드를 밟아 전진 속도가 갈린다.
            builder.Register<FlappyBoostPadField>(Lifetime.Singleton);
            // 빛 알갱이 무더기도 같은 이유로 양쪽 다 등록해야 한다 — 한쪽만 알면 게이지가 갈린다.
            builder.Register<FlappyMoteField>(Lifetime.Singleton);
            // 맵이 추격자·수동 대시를 켜는지. 맵 씬의 FlappyMapRules 마커가 맵 로드 시 여기에 값을
            // 넣는다. FlappyDashSystem·FlappyChaserSystem이 이걸 주입받으므로 등록이 없으면
            // 씬 주입이 끊긴다 — 부스트 패드와 같은 이유로 양쪽(클·서) 다 등록해야 한다.
            builder.Register<FlappyMapRulesField>(Lifetime.Singleton);
            // 기류 마커도 맵 로드 때 여기 들어온다. 양쪽 다 등록해야 한다 — 한쪽만 기류를 알면 세로 속도가 갈린다.
            builder.Register<FlappyAirflowField>(Lifetime.Singleton);
            // sweep이 볼 것은 맵 지오메트리뿐이다 — 새끼리는 아예 부딪히지 않는다(서로 통과한다).
            // 새의 물리 몸은 PhysicsFollower가 만들면서 무조건 Character 레이어에 둔다. 그래서 이
            // 마스크에 Character가 없는 한 새끼리는 sweep에 걸리지 않는다.
            // (겉모습 프리팹 Bird.prefab에는 콜라이더가 없어 물리에는 아예 존재하지 않는다.)
            builder.Register<GameFramework.World.IWorld>(c => new FlappyWorld(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                c.Resolve<GameFramework.World.WorldEventBuffer>(),
                c.Resolve<FlappyMoveSystem>(),
                c.Resolve<FlappyStunSystem>(),
                c.Resolve<FlappyDashSystem>(),
                c.Resolve<FinishSystem>(),
                c.Resolve<FlappyWindmillField>(),
                c.Resolve<FlappyBoostPadField>(),
                c.Resolve<GameFramework.Physics.ICollisionQuery>(),
                c.Resolve<GameFramework.World.IMotionBridge>(),
                LayerMask.GetMask("Default", FlappyHologram.LayerName), c.Resolve<FlappyPendulumField>(), c.Resolve<FlappyShutterField>(),
                c.Resolve<FlappyLiftField>(), c.Resolve<FlappyRockfallField>(), c.Resolve<FlappyMoteField>(),
                c.Resolve<FlappyFlapComboSystem>(),
                c.Resolve<FlappyCycleMoverField>(), c.Resolve<FlappyPathMoverField>()), Lifetime.Singleton);
            //  시험용 봇 — 채울 인원은 env(에디터는 메뉴)로 켠다. 꺼져 있으면 명단이 비어 봇 시스템은 아무 일도 안 한다.
            builder.Register<FlappyBotRoster>(Lifetime.Singleton);
            builder.Register(c =>
            {
                var store = c.Resolve<IRoomDataStore>();
                var md = c.Resolve<LOP.MasterData.LOPMasterData>();
                return new FlappyTestBotFill(FlappyTestBots.ReadFillTo, () => store.match != null && md.Tables.TbQueue.GetOrDefault(store.match.queueId) is { HasVisibleRank: true });
            }, Lifetime.Singleton);
            builder.Register(c => new FlappyBotSystem(
                c.Resolve<GameFramework.World.EntityRegistry>(),
                (FlappyWorld)c.Resolve<GameFramework.World.IWorld>(),
                c.Resolve<FlappyBotRoster>(),
                c.Resolve<FlappyConfig>(),
                c.Resolve<FlappyMapRulesField>(),
                c.Resolve<FlappyPathMoverField>(),
                c.Resolve<InputBufferSystem>(),
                c.Resolve<IMatchSeed>(),
                LayerMask.GetMask("Default", FlappyHologram.LayerName)), Lifetime.Singleton);
            builder.Register<ICharacterCreator, FlappyBirdCreator>(Lifetime.Singleton);
            builder.Register<IGameRuleSystem, FlappyRaceRuleSystem>(Lifetime.Singleton);

            builder.Register<FinishTrackingSystem>(Lifetime.Singleton);
            builder.Register<FlappyChaserSystem>(Lifetime.Singleton);
            //  연속 날갯짓 고비 세기(서버만) — 판 끝 결과 자루로 로비에 가서 코인이 된다. 룰이 생성자로 받으니 빠지면 컨테이너가 바로 깨진다.
            builder.Register<FlappyComboTallySystem>(Lifetime.Singleton);

            //  도착 감시를 러너의 End 페이즈에 문다. 시스템이 스스로 IRunner를 잡으면
            //  러너→룰→도착→러너로 고리가 생겨 컨테이너가 아예 안 만들어진다.
            //  추격자는 그 뒤여야 한다 — 앞에 두면 같은 틱에 결승선을 넘은 새를 잡는다.
            //  콤보 세기는 추격자보다 앞이어야 한다 — World.Tick은 이미 끝났으니 이번 틱 값을 먼저 봐도 안전하고,
            //  추격자가 뒤에서 몸을 Despawn해도 콤보가 이미 그 틱의 고비를 셌다(리뷰: 같은 틱에 고비를 넘기며
            //  잡히면 추격자 뒤일 때 그 고비를 영영 놓친다).
            builder.RegisterBuildCallback(container =>
            {
                //  봇 입력은 사람 입력이 처리되기 전(Begin)에 넣어야 같은 틱에 쓰인다.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.Begin>(container.Resolve<FlappyBotSystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(
                    container.Resolve<FinishTrackingSystem>());
                //  월드가 이번 틱 연속 수를 정한 뒤(End 페이즈) 본다. 등록이 빠지면 고비가 늘 0이다 — 판은 멀쩡해 눈에 안 띈다.
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(
                    container.Resolve<FlappyComboTallySystem>());
                runner.RegisterSystem<LOP.Event.LOPRunner.Update.End>(
                    container.Resolve<FlappyChaserSystem>());
            });
        }
    }
}
