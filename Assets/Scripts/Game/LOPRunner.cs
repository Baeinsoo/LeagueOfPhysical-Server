using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using GameFramework;
using GameFramework.Runner;
using GameFramework.Physics;
using VContainer;
using LOP.Event.LOPRunner.Update;
using GameFramework.Netcode;

namespace LOP
{
    [SceneInjectMonoBehaviour]
    public class LOPRunner : RunnerBase
    {
        [Inject] private GameFramework.World.IWorld world;

        [Inject] private IMapLoader mapLoader;
        [Inject] private IGameRuleSystem gameRuleSystem;
        [Inject] private INetworkTime networkTimeSource;
        [Inject] private IRoomDataStore roomDataStore;
        [Inject] private PlayerPresence presence;
        [Inject] private LOP.MasterData.LOPMasterData masterData;

        // Slice 5-B: 파이프라인 스텝 — 순서대로 직접 호출(넷코드 순서 불변식이 코드에 명시).
        [Inject] private MatchStartSystem matchStartSystem;
        [Inject] private ServerInputSystem serverInputSystem;
        [Inject] private PhysicsSimulationSystem physicsSimulationSystem;
        [Inject] private DeathResolveSystem deathResolveSystem;
        [Inject] private WorldEventDrainSystem worldEventDrainSystem;
        [Inject] private InputTimingFeedbackSystem inputTimingFeedbackSystem;
        [Inject] private EntitySnapshotBroadcastSystem entitySnapshotBroadcastSystem;
        [Inject] private EntityInputBroadcastSystem entityInputBroadcastSystem;
        [Inject] private UserEntitySnapshotSystem userEntitySnapshotSystem;
        [Inject] private PresenceBroadcastSystem presenceBroadcastSystem;
        [Inject] private DespawnFlushSystem despawnFlushSystem;

        private readonly Restorer restorer = new Restorer();

        public override async Task InitializeAsync()
        {
            gameState = RunnerState.Initializing;

            var oldSimulationMode = Physics.simulationMode;
            var oldAutoSyncTransforms = Physics.autoSyncTransforms;

            restorer.action += () =>
            {
                Physics.simulationMode = oldSimulationMode;
                Physics.autoSyncTransforms = oldAutoSyncTransforms;
            };

            Physics.simulationMode = SimulationMode.Script;
            Physics.autoSyncTransforms = false;
            Physics.gravity = new Vector3(0, -9.81f * 2, 0);

            // 맵 로딩과 베이스 초기화를 병렬로 — 둘 다 끝나길 기다린다.
            var mapLoadTask = mapLoader.LoadAsync(ResolveMapScenePath());

            await base.InitializeAsync();

            networkTime = networkTimeSource;
            ((LOPTickUpdater)tickUpdater).networkTime = networkTimeSource;

            await mapLoadTask;

            gameRuleSystem.Initialize();

            gameState = RunnerState.Initialized;
        }

        /// <summary>이 판에서 로드할 맵 씬. 매치의 이번 라운드가 가리키는 맵에서 온다.</summary>
        private string ResolveMapScenePath()
        {
            var rounds = roomDataStore.match?.rounds;
            var roundIndex = MatchSceneResolver.CurrentRoundIndex(rounds?.Length ?? 0);
            var round = rounds[roundIndex];
            var map = MatchSceneResolver.RequireRow(
                "TbMap", round.mapId, masterData.Tables.TbMap.GetOrDefault(round.mapId));

            return MatchSceneResolver.RequireScenePath("TbMap", round.mapId, map.ScenePath);
        }

        public override async Task DeinitializeAsync()
        {
            gameRuleSystem.Deinitialize();

            await base.DeinitializeAsync();

            restorer.Dispose();

            await mapLoader.UnloadAsync();
        }

        public override void Run(long tick, double interval, double elapsedTime)
        {
            base.Run(tick, interval, elapsedTime);

            gameState = RunnerState.Playing;
        }

        public override void Stop()
        {
            base.Stop();

            gameState = RunnerState.Paused;
        }

        /// <summary>매치 종료 진입점. 종료 판정은 서버 권위이고, 클라는 통보를 받아 같은 이름의 메서드로 들어온다.</summary>
        public void EndMatch()
        {
            //  타이머가 매 프레임 부르므로 첫 호출만 유효해야 한다. 아래 등수 산출이 그때마다
            //  다시 도는 것을 막는다(예전엔 gameState 세터의 동일값 가드에 우연히 기대고 있었다).
            if (gameState == RunnerState.GameOver)
            {
                return;
            }

            //  등수는 지금 뽑는다 — 게임이 아직 살아 있을 때만 알 수 있는 값이라(엔티티·점수),
            //  방이 닫히는 시점에는 이미 늦다. 보고는 LOPRoom이 방을 닫기 전에 한다.
            //  끝까지 안 돌아온 사람은 꼴찌(늦게 나간 쪽이 위), 플레이 시간은 전원 같은 값(나간 사람
            //  포함 — 로비가 left 표시로 보고 0 처리한다) — 둘 다 보상의 유일한 입력이라 한 곳에서 묶는다.
            roomDataStore.outcome = MatchOutcomeFinalizer.Finalize(
                gameRuleSystem.ResolveOutcome(), presence.LeftLatestFirst, presence.NeverJoined,
                userId => MatchSettlement.IsSettled(gameRuleSystem, presence, userId),
                tickUpdater.tick, matchStartSystem.StartTick, tickUpdater.interval);

            //  [진단용 임시] 등수가 실제로 어떻게 나왔는지 눈으로 볼 데가 없어서 남긴다.
            //  결과 화면이 완주 시간까지 보여 주게 되면 지운다.
            {
                var parts = new System.Collections.Generic.List<string>();
                foreach (var placement in roomDataStore.outcome.placements)
                {
                    parts.Add($"{placement.placement}위 {placement.userId}");
                }
                Debug.Log($"[Outcome] tick={tickUpdater.tick} " + string.Join(" · ", parts));
            }

            matchStartSystem.Finish();

            gameState = RunnerState.GameOver;
        }

        protected override void UpdateRunner()
        {
            RunPhase<Begin>(tickUpdater.tick, (float)tickUpdater.deltaTime);
            //  이번 틱이 출발틱인지가 먼저 정해져야 월드가 그걸 보고 굴린다.
            matchStartSystem.Tick(tickUpdater.tick, (float)tickUpdater.interval);
            //  출발한 뒤에만 "나간 사람은 기다리지 않는다"를 건다 — 대기 화면에서 잠깐 끊긴 사람 때문에 판이 시작 전에 흐트러지지 않게.
            if (matchStartSystem.Phase == MatchPhase.InProgress) presence.MarkMatchStarted();
            serverInputSystem.Tick(tickUpdater.tick, (float)tickUpdater.interval);
            world.Tick(tickUpdater.tick, (float)tickUpdater.interval);
            physicsSimulationSystem.Tick(tickUpdater.tick, (float)tickUpdater.interval);
            deathResolveSystem.Tick(tickUpdater.tick, (float)tickUpdater.interval);
            worldEventDrainSystem.Tick(tickUpdater.tick, (float)tickUpdater.interval);
            inputTimingFeedbackSystem.Tick(tickUpdater.tick, (float)tickUpdater.interval);
            RunPhase<End>(tickUpdater.tick, (float)tickUpdater.deltaTime);
            entitySnapshotBroadcastSystem.Tick(tickUpdater.tick, (float)tickUpdater.interval);
            //  스냅샷과 같은 틱의 입력을 함께 보낸다 — 받는 쪽이 둘을 같은 틱으로 짝지어 쓴다.
            entityInputBroadcastSystem.Tick(tickUpdater.tick, (float)tickUpdater.interval);
            userEntitySnapshotSystem.Tick(tickUpdater.tick, (float)tickUpdater.interval);
            //  판 도중 끊긴 사람 — 바뀔 때만 보낸다(다시 들어온 사람은 한 번 더 받는다).
            presenceBroadcastSystem.Tick(tickUpdater.tick, (float)tickUpdater.interval);
            despawnFlushSystem.Tick(tickUpdater.tick, (float)tickUpdater.interval);

            //  이번 틱을 다 굴리고 내보낸 뒤에 끝을 본다 — 마지막 상태까지 클라에 가고 나서 끝난다.
            if (initialized) MatchSettlement.Track(gameRuleSystem, presence);
            CheckMatchOver();
        }

        //  유니티 프레임(LateUpdate)이 아니라 러너 틱 끝에서 본다. 프레임 경계에서 보면 밀린 틱을
        //  한 프레임에 최대 8개까지 몰아 돌기 때문에, 조건이 참이 된 틱과 실제로 끝나는 틱이 최대
        //  7틱 어긋난다 — 같은 입력이라도 서버 프레임레이트에 따라 다른 틱에 끝난다는 뜻이다.
        //  룰 판정은 렌더 클럭이 아니라 시뮬 클럭에 있어야 한다.
        /// <summary>제한 시간 강제 종료 조건. 출발 틱부터 세어 durationTicks를 넘긴 첫 틱에 참이 된다.</summary>
        public static bool ShouldForceEnd(long durationTicks, bool inProgress, long tick, long startTick) =>
            durationTicks > 0 && inProgress && tick - startTick > durationTicks;

        private void CheckMatchOver()
        {
            //  끝나는 길이 둘이다: 룰이 끝났다고 하거나, 제한 시간이 지나거나. 제한 시간은
            //  게임마다 다르고(판치기는 시간 대신 턴 수로 끝난다) 0이면 시간으로는 안 끝낸다.
            //  시간은 방이 부팅된 때가 아니라 출발한 때부터 잰다 — 부팅 기준이면 참가자를
            //  기다리는 동안 판이 시작도 못 하고 끝난다(로컬 대기 상한이 600초라 특히).
            long durationTicks = gameRuleSystem.MatchDurationTicks;
            if (initialized
                && (gameRuleSystem.IsMatchOver
                    || ShouldForceEnd(durationTicks, matchStartSystem.Phase == MatchPhase.InProgress,
                                      tickUpdater.tick, matchStartSystem.StartTick)))
            {
                EndMatch();
            }
        }
    }
}
