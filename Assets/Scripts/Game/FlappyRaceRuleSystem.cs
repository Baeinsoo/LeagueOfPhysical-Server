using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// Flappy Race 룰(서버). 참가자마다 새를 세우고, 전원이 결승선을 넘으면 판을 끝내고 등수를 답한다.
    /// 누가 먼저 닿았는지 세는 일은 <see cref="FinishTrackingSystem"/>이 매 틱 한다 — 룰에는
    /// 틱이 없어서 나눠 두었다(판치기의 룰/턴 짝과 같은 구조).
    /// </summary>
    public class FlappyRaceRuleSystem : IGameRuleSystem, ISettledResults
    {
        // 맵에 스폰 마커가 없을 때만 쓰는 폴백 간격. 같은 자리에 겹쳐 세우면 누가 누군지 안 보인다.
        private const float SpawnSpacingY = 2f;
        //  몸은 다른 모드처럼 치비다. 새는 클라가 꾸미기 칸 wing_mount에서 골라 그림 탈것으로 붙인다.
        public const string BodyVisualId = "Assets/Characters/Chibi/Chibi.prefab";

        private readonly IRoomDataStore roomDataStore;
        private readonly EntitySpawner entitySpawner;
        private readonly GameFramework.World.EntityRegistry entityRegistry;

        private readonly FinishTrackingSystem finishSystem;
        private readonly FlappyChaserSystem chaserSystem;
        private readonly FlappyComboTallySystem comboTally;
        private readonly FlappyTestBotFill botFill;
        private readonly FlappyBotRoster roster;

        //  등수를 답할 때 통과 기록(entityId)을 userId로 옮기고, 못 들어온 사람의 몸을 되찾는 데 쓴다.
        private readonly Dictionary<string, string> entityIdToUserId = new Dictionary<string, string>();

        /// <summary>판 도중 나가 있는 사람 — 판이 그 사람을 기다리지 않게. 시험 등에서 없으면 아무도 안 나간 것으로 본다.</summary>
        [VContainer.Inject] public PlayerPresence Presence { get; set; }

        private bool IsAway(string userId) => userId != null && Presence != null && Presence.IsAway(userId);

        public FlappyRaceRuleSystem(IRoomDataStore roomDataStore, EntitySpawner entitySpawner,
                                    GameFramework.World.EntityRegistry entityRegistry,
                                    FinishTrackingSystem finishSystem,
                                    FlappyChaserSystem chaserSystem,
                                    FlappyComboTallySystem comboTally,
                                    FlappyTestBotFill botFill = null, FlappyBotRoster roster = null)
        {
            this.roomDataStore = roomDataStore;
            this.entitySpawner = entitySpawner;
            this.entityRegistry = entityRegistry;
            this.finishSystem = finishSystem;
            this.chaserSystem = chaserSystem;
            this.comboTally = comboTally;
            this.botFill = botFill;
            this.roster = roster ?? new FlappyBotRoster();
        }

        public void Initialize()
        {
            //  나가 있는 사람의 완주는 기다리지 않는다(몸이 입력 없이 서 있어 결승에 못 간다).
            //  봇도 기다리지 않는다 — 사람이 다 들어왔는데 느린 봇 때문에 화면이 멈춰 있으면 안 된다.
            finishSystem.IsAwayEntity = id => roster.Contains(id) || (entityIdToUserId.TryGetValue(id, out var u) && IsAway(u));
            //  마커가 없으면 여기서 크게 터뜨린다 — 결승선을 짐작해 세우면 판이 엉뚱한 데서 끝나거나
            //  영영 안 끝나는데, 둘 다 조용히 굴러가 원인을 찾기 어렵다. 실제 판정은 추적 시스템이
            //  같은 마커를 다시 찾아서 한다(형상 기준이라 좌표가 아니라 바운드가 필요해서다).
            RequireFinishLineMarker();

            //  지난 판이 남아 있으면 이번 판 등수 꼬리에 "나간 사람"으로 둔갑해 붙는다.
            entityIdToUserId.Clear();
            roster.Clear();

            //  시작 지점은 맵이 정한다 — 룰이 좌표를 들고 있으면 맵을 새로 만들 때마다 룰을 고쳐야 한다.
            //  비활성 마커까지 찾는다: 마커는 보일 필요가 없어 꺼 둘 수도 있다.
            var slots = SpawnPlacement.Arrange(
                UnityEngine.Object.FindObjectsByType<SpawnPoint>(FindObjectsInactive.Include, FindObjectsSortMode.None));
            if (slots.Count == 0)
            {
                Debug.LogWarning("[FlappyRace] 맵에 SpawnPoint가 없다 — 원점에 세로로 세운다");
            }

            var playerList = roomDataStore.match.playerList;
            int fill = botFill?.Read() ?? 0;
            int botCount = MountedArcheryBots.CountToAdd(fill, playerList.Length);
            if (fill > 0)
            {
                Debug.Log($"[TestBots] fillTo={fill} humans={playerList.Length} bots={botCount}");
            }
            for (int i = 0; i < playerList.Length + botCount; i++)
            {
                //  봇은 사람 다음 번호의 자리를 쓴다.
                int botNumber = i - playerList.Length + 1;
                string userId = botNumber > 0 ? MountedArcheryBots.UserIdFor(botNumber) : playerList[i];
                //  자리가 사람보다 적으면 앞에서부터 다시 쓴다. 겹쳐 서긴 해도 아무도 맵 밖에 나지 않는다.
                Vector3 position = slots.Count > 0
                    ? slots[i % slots.Count]
                    : new Vector3(0f, i * SpawnSpacingY, 0f);

                string entityId = entitySpawner.GenerateEntityId();
                entityIdToUserId[entityId] = userId;
                if (botNumber > 0) { roster.Add(entityId, botNumber); }
                finishSystem.Watch(entityId);
                chaserSystem.Watch(entityId);
                comboTally.Watch(entityId, userId);

                entitySpawner.Spawn(CreationDataFor(userId, entityId, position,
                    PlayerLookResolver.Resolve(roomDataStore.looks, userId, i)));
            }
        }

        /// <summary>플래피 몸 하나의 생성 데이터. 몸은 치비 — 새는 클라가 룩의 wing_mount 칸으로 골라 붙인다.</summary>
        public static CharacterCreationData CreationDataFor(string userId, string entityId, Vector3 position, PlayerLook look)
        {
            return new CharacterCreationData
            {
                userId = userId,
                entityId = entityId,
                visualId = BodyVisualId,
                characterCode = "",
                position = position,
                rotation = Vector3.zero,
                velocity = Vector3.zero,
                look = look,
            };
        }

        //  결승선은 맵이 정한다(스폰 지점과 같은 이유). 비활성 마커까지 찾는다 — 보일 필요가 없어
        //  꺼 둘 수 있다.
        private static void RequireFinishLineMarker()
        {
            var markers = UnityEngine.Object.FindObjectsByType<FinishLine>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (markers.Length != 1)
            {
                throw new InvalidOperationException(
                    $"[FlappyRace] 맵에 FinishLine 마커가 정확히 하나 있어야 한다 (발견: {markers.Length}개).");
            }
        }

        public void Deinitialize()
        {
            entityIdToUserId.Clear();
            roster.Clear();
            finishSystem.Reset();
            chaserSystem.Reset();
            comboTally.Reset();
            raceOverSinceTick = -1;
        }

        //  마지막 완주자 여운(10-26 결정) — 완주 조건이 참이 되는 그 틱에 바로 끝내면, 막 결승선을
        //  넘은 사람은 자기 FINISH 도장·등수 도장·기록 줄·NEW BEST!(완주 뒤 최대 2.55초 뒤에 뜬다)를
        //  하나도 못 보고 결과 화면으로 넘어간다. 그래서 조건이 참이 된 뒤 3초를 더 기다린다.
        //  MountedArcheryRuleSystem의 탈락 여운과 같은 자리·같은 이름(FinishGraceTicks)이다.
        public const long FinishGraceTicks = 150;   // 3.0s × 50Hz(LOPRunner의 틱 간격과 같다)

        //  조건이 "처음" 참이 된 틱만 기억한다(래치) — entityRegistry 조회 순서 등으로 한 틱
        //  깜빡여도(참→거짓→참) 그때마다 다시 3초를 세면 여운이 끝없이 밀릴 수 있다.
        private long raceOverSinceTick = -1;

        /// <summary>
        /// 남아 있는 새가 전원 결승선에 닿거나, 아무도 달리고 있지 않으면 — 그 틱으로부터 3초
        /// 뒤에 끝난다(여운). 시간 상한은 러너가 따로 본다.
        ///
        /// <para>지금 틱은 <see cref="FinishTrackingSystem.LastTick"/>으로 잰다 — 룰 자체에는
        /// 틱이 없어서고(클래스 주석 참고), 여기 쓰는 값은 프레임 시간이 아니라 반드시 시뮬 틱이어야
        /// 한다(LOPRunner.CheckMatchOver 주석: 프레임 경계는 틱을 최대 8개까지 몰아 돈다).</para>
        /// </summary>
        public bool IsMatchOver
        {
            get
            {
                bool allFinished = finishSystem.AllWatchedFinished || EveryoneAccountedFor;
                if (allFinished && raceOverSinceTick < 0)
                {
                    raceOverSinceTick = finishSystem.LastTick;
                }
                return raceOverSinceTick >= 0
                    && finishSystem.LastTick - raceOverSinceTick >= FinishGraceTicks;
            }
        }

        /// <summary>완주했거나 벽에 잡혔으면 결과가 정해졌다 — 그 뒤 관전 화면에서 나가도 제자리.</summary>
        public bool IsResultSettled(string userId)
        {
            string entityId = EntityOf(userId);
            if (entityId == null) return false;
            if (finishSystem.HasFinished(entityId)) return true;
            foreach (var id in chaserSystem.EliminatedOrder)
            {
                if (id == entityId) return true;
            }
            return false;
        }

        private string EntityOf(string userId)
        {
            foreach (var pair in entityIdToUserId)
            {
                if (pair.Value == userId) return pair.Key;
            }
            return null;
        }


        //  전원이 잡히는 판을 위한 조건이다. 결승선 추적은 몸이 없는 사람을 세지 않는데
        //  (나간 사람을 기다리면 판이 영영 안 끝난다), 전원이 잡히면 셀 사람이 하나도 없어져
        //  "전원 통과"가 거짓이 된다. 그대로 두면 90초 상한까지 빈 화면을 기다린다.
        //
        //  탈락자가 한 명 이상일 때만 보는 이유는 스폰 직전이다 — 아직 몸이 하나도 없는 그
        //  순간을 "전원 정리됨"으로 읽으면 시작하자마자 판이 끝난다.
        private bool EveryoneAccountedFor
        {
            get
            {
                if (chaserSystem.EliminatedOrder.Count == 0)
                {
                    return false;
                }
                foreach (var pair in entityIdToUserId)
                {
                    if (finishSystem.HasFinished(pair.Key))
                    {
                        continue;
                    }
                    if (entityRegistry.Get(pair.Key) != null && IsAway(pair.Value) == false)
                    {
                        return false;   // 아직 달리는 새가 있다(나가 있는 사람의 새는 기다리지 않는다)
                    }
                }
                return true;
            }
        }

        //  50Hz × 150초. 전원이 결승선을 넘으면 그 전에 끝나고, 이건 아무도 못 들어왔을 때의 상한이다.
        //  결승선(약 623m)까지 6.8m/s로 스턴 없이 92초라, 예전 비율(주행의 약 1.55배)대로 잡았다.
        //  남는 58초는 스턴(1.2초) 약 48번 분량이다.
        //  코스 길이나 전진 속도를 바꾸면 이 값도 같이 본다 — 90초로 두었다가 완주가 불가능해진 적이 있다.
        public long MatchDurationTicks => 7500;

        /// <summary>
        /// 먼저 닿은 순서로 등수를 매긴다. 규칙 자체는 <see cref="FinishPlacements"/>에 있고 여기는
        /// 이 게임의 진행도(달린 거리 = x)를 넘길 뿐이다.
        /// </summary>
        public MatchOutcome ResolveOutcome()
        {
            var unfinished = new List<(string userId, float progress)>();
            var left = new List<string>();

            foreach (var pair in entityIdToUserId)
            {
                if (finishSystem.HasFinished(pair.Key))
                {
                    continue;
                }
                var body = entityRegistry.Get(pair.Key)?.Get<GameFramework.World.Transform>();
                if (body != null)
                {
                    unfinished.Add((pair.Value, body.Position.X));   // +x로 달리므로 클수록 앞선다
                    continue;
                }
                //  몸이 없는 사람은 둘이다 — 잡힌 사람과 그냥 나간 사람. 잡힌 쪽이 위다.
                if (chaserSystem.IsEliminated(pair.Key) == false)
                {
                    left.Add(pair.Value);
                }
            }

            //  잡힌 순서 그대로 옮긴다. 딕셔너리 순회 순서로 모으면 "늦게 잡힌 사람이 위"가 깨진다.
            var eliminated = new List<string>();
            foreach (string entityId in chaserSystem.EliminatedOrder)
            {
                if (entityIdToUserId.TryGetValue(entityId, out string userId))
                {
                    eliminated.Add(userId);
                }
            }

            var outcome = FinishPlacements.Resolve(finishSystem.Ordered, entityIdToUserId,
                unfinished, eliminated, left);
            //  연속 날갯짓 고비 횟수 — 로비가 고비 코인으로 바꾼다(spec 2026-10-28). 나간 사람은 LeaverRanking이 left를 더해 로비가 0으로 친다.
            comboTally.AttachTo(outcome);
            //  완주 1/0 — 로비 퀘스트 "완주하기"·"기절 없이 완주"가 읽는다(spec 2026-10-30 §4).
            var finishedUsers = new HashSet<string>();
            foreach (var pair in entityIdToUserId)
            {
                if (finishSystem.HasFinished(pair.Key)) finishedUsers.Add(pair.Value);
            }
            RaceStatKeys.AttachFinished(outcome, entityIdToUserId.Values, finishedUsers);
            LogLateFlaps();
            return outcome;
        }

        //  늦게 온 날갯짓을 판마다 남긴다(spec 2026-12-14 §4.6) — 실기기에서도 "사라질 뻔한 날갯짓"이 얼마나 되는지 본다.
        //  판 끝에 몸이 남은 새만 센다(추격자에 잡혀 빠진 새는 장부도 함께 사라졌다).
        private void LogLateFlaps()
        {
            foreach (var pair in entityIdToUserId)
            {
                var buffer = entityRegistry.Get(pair.Key)?.Get<InputBuffer>();
                if (buffer == null || buffer.LateOneShotWindow <= 0)
                {
                    continue;
                }
                Debug.Log($"[LateFlap] entity={pair.Key} apply={buffer.LateOneShotApply} " +
                          $"flap[{buffer.Flaps.Summary()}] dash[{buffer.Dashes.Summary()}]");
            }
        }
    }
}
