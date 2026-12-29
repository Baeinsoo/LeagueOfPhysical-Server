using System.Collections.Generic;
using GameFramework;
using GameFramework.Runner;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 판치기 진행(서버). End 페이즈에서 돈다 — 물리가 돈 뒤·스냅샷 송신 전이라
    /// "이번 틱 결과를 보고 턴을 정한 뒤 그 상태를 같이 보낸다"가 한 틱 안에 끝난다.
    /// 규칙(<see cref="PanchigiTurn"/>)이 돌려주는 판 조치 — 전부 세우기 / 뒤집힌 것 치우기 / 직전으로 — 를 물리로 실행한다.
    /// </summary>
    public class PanchigiTurnSystem : ITickSystem
    {
        private readonly ITickUpdater tickUpdater;
        private readonly IRoomDataStore roomDataStore;
        private readonly ISessionManager sessionManager;
        private readonly GameFramework.World.EntityRegistry entityRegistry;
        private readonly LOP.MasterData.LOPMasterData masterData;
        private readonly PanchigiBoardLocator boardLocator;
        private readonly GameFramework.World.IWorld world;

        private PanchigiTurn turn;
        private IReadOnlyList<string> coinIds;
        private readonly Dictionary<string, string> userToEntity = new();

        private int restTicks;
        private long aimDeadlineTick;
        private bool started;               // 출발했나 — 선수 소개와 3·2·1 동안은 판이 안 보여 칠 수도, 시간이 흐를 수도 없다
        private long sentAimDeadlineTick = -1;
        private long lastDeadlineTurnCount = -1;   // 마감을 이미 정한 턴인지 — TurnCount는 치거나 시간이 넘을 때마다 바뀐다
        private PanchigiPhase sentPhase = PanchigiPhase.Over;   // 첫 틱에 반드시 한 번 보내도록
        private string sentEntityId;
        private int sentTotalRolls = -1;

        //  이번 상태(phase+차례)를 이미 받은 세션 id들. 늦게 접속하거나 재접속한 세션은 여기 없으니
        //  다음 틱에 현재 상태를 받는다 — "바뀔 때만 보낸다"가 "0명한테 보내고 끝"이 되지 않게 한다.
        private readonly HashSet<string> receivedSessionIds = new();

        private struct CoinPose
        {
            public System.Numerics.Vector3 Position;
            public System.Numerics.Quaternion Rotation;
        }

        private CoinPose[] startPoses;
        private CoinPose[] beforeRoll;                 // 치기 직전 자세 — 파울이면 여기로
        private readonly HashSet<int> parked = new();  // 치운 동전(coinIds 번호) — 판 옆에 굳혀 둔다

        public bool IsOver => turn != null && turn.Phase == PanchigiPhase.Over;

        /// <summary>사람별 합계 점수. 판이 시작되기 전이면 null.</summary>
        public IReadOnlyDictionary<string, int> Totals
        {
            get
            {
                if (turn == null) { return null; }
                var totals = new Dictionary<string, int>();
                foreach (string id in turn.PlayerEntityIds) { totals[id] = turn.Total(id); }
                return totals;
            }
        }

        public PanchigiTurnSystem(ITickUpdater tickUpdater, IRoomDataStore roomDataStore, ISessionManager sessionManager,
            GameFramework.World.EntityRegistry entityRegistry, LOP.MasterData.LOPMasterData masterData,
            PanchigiBoardLocator boardLocator, GameFramework.World.IWorld world)
        {
            this.tickUpdater = tickUpdater;
            this.roomDataStore = roomDataStore;
            this.sessionManager = sessionManager;
            this.entityRegistry = entityRegistry;
            this.masterData = masterData;
            this.boardLocator = boardLocator;
            this.world = world;
        }

        public void Begin(IReadOnlyList<string> playerEntityIds, IReadOnlyList<string> coinEntityIds)
        {
            coinIds = coinEntityIds;

            var config = masterData.Tables.TbPanchigiConfig.GetOrDefault(1);
            turn = new PanchigiTurn(playerEntityIds, config != null ? config.FrameCount : 5, coinEntityIds.Count);
            startPoses = StartPoses();

            //  차례는 엔티티로 돌지만 타격은 userId로 온다 — 한 번만 이어 둔다.
            string[] playerList = roomDataStore.match.playerList;
            for (int i = 0; i < playerList.Length && i < playerEntityIds.Count; i++)
            {
                userToEntity[playerList[i]] = playerEntityIds[i];
                entityToUser[playerEntityIds[i]] = playerList[i];
            }
        }

        /// <summary>판 도중 나가 있는 사람 — 판이 그 사람을 기다리지 않게. 시험 등에서 없으면 아무도 안 나간 것으로 본다.</summary>
        [VContainer.Inject] public PlayerPresence Presence { get; set; }

        private bool IsAway(string userId) => userId != null && Presence != null && Presence.IsAway(userId);

        private readonly Dictionary<string, string> entityToUser = new Dictionary<string, string>();

        /// <summary>지금 조준할 차례인 사람이 판 도중 나가 있으면 조준 시간을 다 기다리지 않고 바로 0점으로 넘긴다.</summary>
        public static bool ShouldForfeitNow(PanchigiPhase phase, string currentUserId, System.Func<string, bool> isAway) =>
            phase == PanchigiPhase.Aiming && currentUserId != null && isAway(currentUserId);

        public bool CanStrike(string userId)
        {
            return started
                && turn != null
                && turn.Phase == PanchigiPhase.Aiming
                && userToEntity.TryGetValue(userId, out string entityId)
                && entityId == turn.CurrentEntityId;
        }

        /// <summary>
        /// 이 유저의 타격을 왜 못 받는지 사람이 읽을 수 있게 적는다. 거절 로그에 붙인다 —
        /// "차례가 아니다"만 남기면 <b>클라는 자기 차례로 보는데</b> 서버가 아니라고 할 때
        /// 어디가 어긋났는지(매핑인지, 국면인지, 정말 남의 차례인지)를 가릴 수가 없다.
        /// </summary>
        public string DescribeStrikeRejection(string userId)
        {
            if (turn == null)
            {
                return "판이 아직 시작되지 않았다";
            }
            if (started == false)
            {
                return "아직 출발 전이다 (선수 소개·카운트다운 중)";
            }
            if (userToEntity.TryGetValue(userId, out string entityId) == false)
            {
                return $"이 유저가 참가자 매핑에 없다 (매핑된 유저: {string.Join(",", userToEntity.Keys)})";
            }
            if (turn.Phase != PanchigiPhase.Aiming)
            {
                return $"지금은 조준 국면이 아니다 (국면={turn.Phase}, 이 유저=엔티티 {entityId})";
            }
            return $"남의 차례다 (이 유저=엔티티 {entityId}, 지금 차례=엔티티 {turn.CurrentEntityId})";
        }

        public void NotifyStruck(string userId)
        {
            if (userToEntity.TryGetValue(userId, out string entityId))
            {
                turn?.OnStruck(entityId);
                //  임펄스는 이미 걸었지만 물리가 아직 안 돌아 자세는 치기 전 그대로다.
                beforeRoll = CapturePoses();
            }
        }

        public void Tick(long tick, float deltaTime)
        {
            if (turn == null || turn.Phase == PanchigiPhase.Over)
            {
                return;
            }

            var config = masterData.Tables.TbPanchigiConfig.GetOrDefault(1);
            if (config == null)
            {
                return;
            }

            long startTick = world.GameplayStartTick;
            started = tick >= startTick;

            if (turn.Phase == PanchigiPhase.Settling)
            {
                TickSettling(config);
            }
            else if (started && (tick >= aimDeadlineTick
                     || ShouldForfeitNow(turn.Phase, turn.CurrentEntityId != null && entityToUser.TryGetValue(turn.CurrentEntityId, out var current) ? current : null, IsAway)))
            {
                Apply(turn.OnAimTimeout());
            }

            //  출발 시각을 아직 모르면 마감도 정할 수 없다 — 정해지는 틱에 정해서 알린다.
            if (turn.Phase == PanchigiPhase.Aiming && startTick != long.MaxValue)
            {
                RefreshAimDeadlineIfNewTurn(System.Math.Max(tick, startTick), config);
            }

            BroadcastIfChanged();
        }

        /// <summary>
        /// 조준 마감은 "이번 조준에 들어선 순간" 한 번만 정한다. 방송 여부(대역폭 최적화)와 묶으면
        /// 안 된다 — 같은 사람이 연달아 차례를 받는 경우(한 프레임의 두 번째) CurrentEntityId가 안
        /// 바뀌어 방송이 스킵되고, 그러면 마감도 영영 안 갱신돼 매 틱 타임아웃이 도는 사고가 난다.
        /// TurnCount는 치거나 시간이 넘을 때마다 반드시 바뀌므로 이걸로 "새 턴인지"를 본다.
        /// </summary>
        private void RefreshAimDeadlineIfNewTurn(long tick, LOP.MasterData.PanchigiConfig config)
        {
            if (turn.TurnCount == lastDeadlineTurnCount)
            {
                return;
            }

            lastDeadlineTurnCount = turn.TurnCount;

            double interval = tickUpdater?.interval ?? 0;
            long window = interval > 0 ? (long)(config.AimTimeoutSec / interval) : 0;
            aimDeadlineTick = tick + window;
        }

        private void TickSettling(LOP.MasterData.PanchigiConfig config)
        {
            if (AllAtRest(config) == false)
            {
                restTicks = 0;
                return;
            }

            if (++restTicks < config.RestTicks)
            {
                return;
            }

            restTicks = 0;

            //  뒤집힘은 판을 되돌리기 *전에* 센다 — 되돌리면 흔적이 사라진다.
            int flipped = CountFlippedOnBoard();
            bool droppedOut = AnyCoinOutOfBoard(boardLocator.Board.Bounds);
            Apply(turn.OnRested(flipped, droppedOut));
        }

        private bool AllAtRest(LOP.MasterData.PanchigiConfig config)
        {
            Bounds bounds = boardLocator.Board.Bounds;
            for (int i = 0; i < coinIds.Count; i++)
            {
                if (parked.Contains(i)) { continue; }   // 치운 동전은 판 밖에 굳어 있다

                var body = Body(i);
                if (body == null) { continue; }

                //  판 밖으로 떨어져 자유낙하하는 동전은 속도가 계속 커져 영영 안 멎는다. 그걸
                //  기다리면 "안 멎어서 되돌리지 못하고, 못 되돌려서 안 멎는" 교착에 빠진다 — 어차피
                //  파울로 직전 자세로 되돌리니 멎은 것으로 쳐도 안전하다.
                if (PanchigiCoin.IsOutOfBoard(body.GetPosition(), bounds))
                {
                    continue;
                }

                if (PanchigiCoin.IsAtRest(body.GetVelocity(), body.GetAngularVelocity(),
                        config.RestSpeedEpsilon, config.RestAngularEpsilon) == false)
                {
                    return false;
                }
            }
            return true;
        }

        private int CountFlippedOnBoard()
        {
            int flipped = 0;
            for (int i = 0; i < coinIds.Count; i++)
            {
                if (parked.Contains(i)) { continue; }
                var body = Body(i);
                if (body != null && PanchigiCoin.IsFlipped(body.GetRotation())) { flipped++; }
            }
            return flipped;
        }

        private void Apply(PanchigiBoardAction action)
        {
            switch (action)
            {
                case PanchigiBoardAction.ResetFull:
                    for (int i = 0; i < coinIds.Count; i++) { Body(i)?.SetKinematic(false); }
                    parked.Clear();
                    ApplyPoses(startPoses);
                    break;
                case PanchigiBoardAction.RemoveFlipped:
                    ParkFlipped();
                    break;
                case PanchigiBoardAction.RestoreBeforeRoll:
                    ApplyPoses(beforeRoll);
                    break;
            }
        }

        /// <summary>
        /// 뒤집힌 동전을 판 옆에 한 줄로 치운다(볼링 핀을 치우듯). 물리를 끄고(키네마틱) 몸과 World 양쪽에
        /// 같은 자세를 쓴다 — 서버 물리 시스템은 키네마틱 몸을 밀지도 읽지도 않으므로 World에 안 쓰면
        /// 스냅샷이 옛 자리를 보낸다. 판 밖이라 타격 처리(판 위 샘플만 고른다)가 자연히 건드리지 않는다.
        /// </summary>
        private void ParkFlipped()
        {
            Bounds bounds = boardLocator.Board.Bounds;
            for (int i = 0; i < coinIds.Count; i++)
            {
                if (parked.Contains(i)) { continue; }
                var entity = entityRegistry.Get(coinIds[i]);
                var body = entity?.Get<GameFramework.World.PhysicsBody>();
                if (body == null || PanchigiCoin.IsFlipped(body.GetRotation()) == false) { continue; }

                CoinPose pose = ParkPose(parked.Count, bounds);
                body.SetKinematic(true);
                body.SetPosition(pose.Position);
                body.SetRotation(pose.Rotation);
                var transform = entity.Get<GameFramework.World.Transform>();
                if (transform != null)
                {
                    transform.Position = pose.Position;
                    transform.Rotation = pose.Rotation;
                }
                parked.Add(i);
            }
        }

        private static CoinPose ParkPose(int slot, Bounds board)
        {
            const float Gap = 0.35f;   // 동전 지름 0.3 + 여유
            return new CoinPose
            {
                Position = new System.Numerics.Vector3(board.max.x + 0.3f, board.max.y + 0.03f, board.min.z + 0.3f + slot * Gap),
                Rotation = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitX, (float)System.Math.PI),
            };
        }

        /// <summary>
        /// 동전들을 이 자세로 옮긴다 — 새 프레임과 파울 되돌리기가 같은 일이다. 치운 동전은 건드리지 않는다.
        /// 동전은 dynamic이라 PhysX가 진실원본이다 — World.Transform에 쓰면 다음 틱에 덮어써진다.
        /// </summary>
        private void ApplyPoses(CoinPose[] poses)
        {
            if (poses == null) { return; }

            for (int i = 0; i < coinIds.Count && i < poses.Length; i++)
            {
                if (parked.Contains(i)) { continue; }
                var body = Body(i);
                if (body == null) { continue; }

                body.SetPosition(poses[i].Position);
                body.SetRotation(poses[i].Rotation);
                body.SetVelocity(System.Numerics.Vector3.Zero);
                body.SetAngularVelocity(System.Numerics.Vector3.Zero);
            }
        }

        private CoinPose[] CapturePoses()
        {
            var poses = new CoinPose[coinIds.Count];
            for (int i = 0; i < coinIds.Count; i++)
            {
                var body = Body(i);
                if (body == null) { continue; }

                poses[i] = new CoinPose { Position = body.GetPosition(), Rotation = body.GetRotation() };
            }
            return poses;
        }

        /// <summary>
        /// 처음 배치 — 자리의 위치에 시작 면(+up). 자리의 회전은 쓰지 않는다: 스폰과 같은 규칙이어야
        /// "처음으로 되돌리기"가 성립한다.
        /// </summary>
        private CoinPose[] StartPoses()
        {
            var setup = masterData.Tables.TbPanchigiSetup.GetOrDefault(roomDataStore.match.playerList.Length);
            if (setup == null || boardLocator.Board.TryGetSlots(setup.Formation, out IReadOnlyList<Transform> slots) == false)
            {
                //  룰 시스템이 스폰할 때 이미 같은 조건으로 터뜨린다 — 여기 오면 그 뒤에 무언가 바뀐 것이다.
                throw new System.InvalidOperationException("판치기 처음 배치를 못 찾았다 — TbPanchigiSetup·씬 대형을 확인할 것.");
            }

            var poses = new CoinPose[slots.Count];
            for (int i = 0; i < slots.Count; i++)
            {
                poses[i] = new CoinPose { Position = slots[i].position.ToNumerics(), Rotation = System.Numerics.Quaternion.Identity };
            }
            return poses;
        }

        private bool AnyCoinOutOfBoard(Bounds bounds)
        {
            for (int i = 0; i < coinIds.Count; i++)
            {
                if (parked.Contains(i)) { continue; }   // 치운 동전은 판 밖이지만 낙이 아니다
                var body = Body(i);
                if (body != null && PanchigiCoin.IsOutOfBoard(body.GetPosition(), bounds))
                {
                    return true;
                }
            }
            return false;
        }

        private GameFramework.World.PhysicsBody Body(int index) => entityRegistry.Get(coinIds[index])?.Get<GameFramework.World.PhysicsBody>();

        /// <summary>
        /// 현재 턴 상태를, 아직 못 받은 연결 세션에게만 보낸다. 상태(국면·차례)가 바뀌면 "받은 세션"
        /// 집합을 비워 전원에게 다시 돌린다 — 룸이 뜨자마자 시작해 아무도 안 붙어 있을 때 보낸 상태는
        /// 그렇게 0명에게 갔다 사라지지 않고, 나중에 접속(또는 재접속)한 세션도 다음 틱에 반드시
        /// 현재 상태를 받는다.
        /// </summary>
        private void BroadcastIfChanged()
        {
            if (turn.Phase == PanchigiPhase.Over)
            {
                return;   // 종료는 기존 매치 종료 경로가 알린다
            }

            //  타격 수도 "달라진 것"에 넣는다. 국면·차례만 보면, 한 프레임의 두 번째처럼 같은 사람이
            //  다시 조준할 때 첫 번째 결과가 점수판에 영영 안 올라간다.
            if (turn.Phase != sentPhase || turn.CurrentEntityId != sentEntityId
                || turn.TotalRolls != sentTotalRolls || aimDeadlineTick != sentAimDeadlineTick)
            {
                sentPhase = turn.Phase;
                sentEntityId = turn.CurrentEntityId;
                sentTotalRolls = turn.TotalRolls;
                sentAimDeadlineTick = aimDeadlineTick;
                receivedSessionIds.Clear();
            }

            var message = new PanchigiStateToC
            {
                Phase = turn.Phase == PanchigiPhase.Aiming ? 1 : 0,
                CurrentEntityId = turn.CurrentEntityId ?? string.Empty,
                AimDeadlineTick = aimDeadlineTick,
            };

            foreach (string id in turn.PlayerEntityIds)
            {
                var player = new PanchigiPlayerRolls { EntityId = id };
                foreach (PanchigiRoll roll in turn.Rolls(id))
                {
                    player.Rolls.Add(new PanchigiRollInfo { Flipped = roll.Flipped, Foul = roll.Foul });
                }
                message.Players.Add(player);
            }

            foreach (var session in sessionManager.GetAllSessions())
            {
                if (session.isConnected == false)
                {
                    //  끊긴 세션은 "받은 적 없음"으로 되돌린다. 재접속은 같은 sessionId를 그대로
                    //  다시 쓰기 때문(LOPRoom.OnPlayerEnter가 세션 객체를 재사용한다), 지워 두지
                    //  않으면 돌아온 플레이어가 자기 차례를 통째로 놓친다. 방을 떠난 세션의 id가
                    //  쌓이는 것도 같이 막는다.
                    receivedSessionIds.Remove(session.sessionId);
                    continue;
                }

                if (receivedSessionIds.Contains(session.sessionId))
                {
                    continue;
                }

                session.Send(message);
                receivedSessionIds.Add(session.sessionId);
            }
        }
    }
}
