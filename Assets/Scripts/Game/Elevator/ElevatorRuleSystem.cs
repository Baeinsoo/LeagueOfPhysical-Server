using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 엘리베이터 정원 초과 룰(서버). 복도에 벽·문을 세우고, 참가자(사람 + 4명까지 봇)를 출발 자리에 세워 판 엔진에 등록한다.
    /// 판은 엔진이 Over(4500틱)가 된 뒤 여운 150틱이 지나면 끝나고, 등수는 엔진의 Placements(점수 내림차순, 같은 점수는 공동)다.
    /// 짐·문·점수는 ElevatorMatchSystem이 매 틱 굴린다.
    /// </summary>
    public class ElevatorRuleSystem : IGameRuleSystem, ISettledResults
    {
        private const string BodyCharacterCode = "character_001";

        /// <summary>판 길이(MatchTicks)에 카운트다운·여운을 더한 안전 상한. 러너가 이 시간이 지나면 강제로 끝낸다.</summary>
        public const long MatchDurationPaddingTicks = 500;

        private readonly IRoomDataStore roomDataStore;
        private readonly EntitySpawner entitySpawner;
        private readonly LOP.Elevator.ElevatorMatch match;
        private readonly LOP.Elevator.ElevatorDoors doors;
        private readonly ElevatorRunClock clock;
        private readonly TriGrabBotFill botFill;
        private readonly Dictionary<string, string> entityIdToUserId = new Dictionary<string, string>();
        private readonly LOP.MasterData.LOPMasterData masterData;
        private int humanCount;

        public ElevatorRuleSystem(IRoomDataStore roomDataStore, EntitySpawner entitySpawner, LOP.Elevator.ElevatorMatch match,
                                  LOP.Elevator.ElevatorDoors doors, ElevatorRunClock clock, TriGrabBotFill botFill = null,
                                  LOP.MasterData.LOPMasterData masterData = null)
        {
            this.masterData = masterData;
            this.roomDataStore = roomDataStore;
            this.entitySpawner = entitySpawner;
            this.match = match;
            this.doors = doors;
            this.clock = clock;
            this.botFill = botFill ?? new TriGrabBotFill(() => 0, 0);
        }

        public void Initialize()
        {
            entityIdToUserId.Clear();
            //  서버는 룰 초기화 전에 맵(빌린 FlapWangMap)이 올라와 있다. 없으면 문 없이 돌아 판정이 클라와 갈린다 — 크게 남긴다.
            if (!LOP.Elevator.ElevatorArena.Apply(doors, MapSceneName()))
            {
                Debug.LogWarning("[Elevator] 맵 씬이 아직 없다 — 벽·문 없이 돈다");
            }

            var playerList = roomDataStore.match.playerList;
            humanCount = playerList.Length;
            int botCount = botFill.BotsToAdd(humanCount);
            int total = humanCount + botCount;
            for (int i = 0; i < total; i++)
            {
                bool isBot = i >= humanCount;
                int botNumber = i - humanCount + 1;
                string userId = isBot ? MountedArcheryBots.UserIdFor(botNumber) : playerList[i];
                string entityId = entitySpawner.GenerateEntityId();
                entityIdToUserId[entityId] = userId;
                var player = match.AddPlayer(entityId);

                var seat = LOP.Elevator.ElevatorLayout.SeatPosition(player.Seat);
                entitySpawner.Spawn(new CharacterCreationData
                {
                    userId = userId,
                    entityId = entityId,
                    visualId = DodgeRuleSystem.BodyVisualId,
                    characterCode = BodyCharacterCode,
                    position = new Vector3(seat.X, 0f, seat.Y),
                    rotation = new Vector3(0f, LOP.Elevator.ElevatorLayout.SeatYaw, 0f),
                    velocity = Vector3.zero,
                    maxHP = 100000,
                    currentHP = 100000,
                    maxMP = 1000,
                    currentMP = 1000,
                    level = 1,
                    currentExp = 0,
                    look = isBot
                        ? new PlayerLook(null, MountedArcheryBots.DisplayNameFor(botNumber), 1)
                        : PlayerLookResolver.Resolve(roomDataStore.looks, userId, i),
                });
            }
            match.State.Version++;   // 사람·봇이 서 있는 모습을 판이 시작하기 전부터 보낸다
        }

        //  불러온 맵 씬 이름은 이번 라운드 맵 행(TbMap)의 씬 경로에서 뽑는다. 마스터데이터가 없으면(시험) 기본 상수.
        private string MapSceneName()
        {
            string scenePath = null;
            var rounds = roomDataStore.match?.rounds;
            if (masterData != null && rounds != null && rounds.Length > 0)
            {
                scenePath = masterData.Tables.TbMap.GetOrDefault(rounds[0].mapId)?.ScenePath;
            }
            return LOP.Elevator.ElevatorArena.SceneNameFromPath(scenePath);
        }

        public void Deinitialize() { }

        /// <summary>판이 끝난 뒤에만 결과가 정해진다 — 점수는 끝까지 바뀔 수 있다.</summary>
        public bool IsResultSettled(string userId) => false;

        /// <summary>Over가 된 지 여운(EndGraceTicks)이 지났으면 끝. 상한은 MatchDurationTicks가 맡는다.</summary>
        public bool IsMatchOver => MatchOver(clock.OverSinceTick, clock.LastTick);

        public static bool MatchOver(long overSinceTick, long now) =>
            overSinceTick >= 0 && now - overSinceTick >= LOP.Elevator.ElevatorConfig.EndGraceTicks;

        public long MatchDurationTicks => LOP.Elevator.ElevatorConfig.MatchTicks + MatchDurationPaddingTicks;

        /// <summary>사람이 둘 이상이어야 겨룬 판이다 — 혼자 봇과 한 판은 연습.</summary>
        public static bool IsPractice(int humanCount) => humanCount < 2;

        public MatchOutcome ResolveOutcome()
        {
            var outcome = new MatchOutcome();
            foreach (var (entityId, place) in match.Placements())
            {
                if (entityIdToUserId.TryGetValue(entityId, out var user))
                {
                    outcome.placements.Add(new MatchPlacement { userId = user, placement = place });
                }
            }
            outcome.practice = IsPractice(humanCount);
            return outcome;
        }
    }
}
