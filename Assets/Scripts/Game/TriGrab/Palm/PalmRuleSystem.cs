using System.Collections.Generic;
using LOP.TriGrab.Palm;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 손바닥 수련 룰(서버). 참가자(사람 + 부족하면 봇)를 둥근 자리에 세우고 판 엔진에 등록한다.
    /// 판은 엔진이 Over가 된 뒤 여운이 지나면 끝나고, 등수는 엔진의 Placements(완주 틱 순, 미완주는 남은 수 순)다.
    /// </summary>
    public class PalmRuleSystem : IGameRuleSystem, ISettledResults, IMatchDecision
    {
        public const int PalmMapId = 27;
        private const string BodyCharacterCode = "character_001";
        /// <summary>판 엔진 상한(MatchCapTicks)과 여운이 끝난 뒤에야 러너의 강제 종료가 걸리게 두는 여유.</summary>
        public const long MatchDurationPaddingTicks = 500;

        private readonly IRoomDataStore roomDataStore;
        private readonly EntitySpawner entitySpawner;
        private readonly PalmMatch match;
        private readonly BrickWallRunClock clock;
        private readonly TriGrabBotFill botFill;
        private readonly Dictionary<string, string> entityIdToUserId = new Dictionary<string, string>();
        private int humanCount;

        public PalmRuleSystem(IRoomDataStore roomDataStore, EntitySpawner entitySpawner, PalmMatch match,
                                   BrickWallRunClock clock, TriGrabBotFill botFill = null)
        {
            this.roomDataStore = roomDataStore;
            this.entitySpawner = entitySpawner;
            this.match = match;
            this.clock = clock;
            this.botFill = botFill ?? new TriGrabBotFill(() => 0, 0);
        }

        public void Initialize()
        {
            entityIdToUserId.Clear();
            // 몸은 벽 허물기와 같은 둥근 자리에 서 있기만 한다. 길은 클라 화면에서만 그린다.
            var slots = SpawnPlacement.Arrange(
                Object.FindObjectsByType<SpawnPoint>(FindObjectsInactive.Include, FindObjectsSortMode.None));

            var playerList = roomDataStore.match.playerList;
            humanCount = playerList.Length;
            int total = humanCount + botFill.BotsToAdd(humanCount);
            var entityIds = new string[total];
            for (int i = 0; i < total; i++)
            {
                bool isBot = i >= humanCount;
                string userId = isBot ? MountedArcheryBots.UserIdFor(i - humanCount + 1) : playerList[i];
                string entityId = entitySpawner.GenerateEntityId();
                entityIdToUserId[entityId] = userId;
                entityIds[i] = entityId;
                match.AddPlayer(entityId);
            }
            // 누가 어느 자리에 설지 매치 씨앗으로 섞는다.
            match.ShuffleSeats();

            for (int i = 0; i < total; i++)
            {
                bool isBot = i >= humanCount;
                int botNumber = i - humanCount + 1;
                string entityId = entityIds[i];
                int seat = match.Get(entityId).Seat;
                var position = BrickWallSeats.BodyPos(seat, total);
                position.y = slots.Count > 0 ? slots[seat % slots.Count].y : 0f;
                entitySpawner.Spawn(new CharacterCreationData
                {
                    userId = entityIdToUserId[entityId],
                    entityId = entityId,
                    visualId = DodgeRuleSystem.BodyVisualId,
                    characterCode = BodyCharacterCode,
                    position = position,
                    rotation = new Vector3(0f, BrickWallSeats.BodyYaw(seat, total), 0f),
                    velocity = Vector3.zero,
                    maxHP = 100000,
                    currentHP = 100000,
                    maxMP = 1000,
                    currentMP = 1000,
                    level = 1,
                    currentExp = 0,
                    look = isBot
                        ? new PlayerLook(null, MountedArcheryBots.DisplayNameFor(botNumber), 1)
                        : PlayerLookResolver.Resolve(roomDataStore.looks, entityIdToUserId[entityId], i),
                });
            }
        }

        public void Deinitialize() { }

        public bool IsDecided => clock.OverSinceTick >= 0;

        /// <summary>다 끝낸 사람은 결과가 정해졌다 — 등수가 끝낸 순서라 남은 사람을 기다리는 동안 나가도 그대로다.</summary>
        public bool IsResultSettled(string userId)
        {
            foreach (var pair in entityIdToUserId)
            {
                if (pair.Value == userId) return match.Get(pair.Key)?.Done == true;
            }
            return false;
        }

        public bool IsMatchOver => MatchOver(clock.OverSinceTick, clock.LastTick);

        public static bool MatchOver(long overSinceTick, long now) =>
            overSinceTick >= 0 && now - overSinceTick >= PalmConfig.EndGraceTicks;

        public long MatchDurationTicks => PalmConfig.MatchCapTicks + MatchDurationPaddingTicks;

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
