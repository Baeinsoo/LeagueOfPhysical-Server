using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// Archery 룰(서버). 참가자를 사대에 세운다 — 원형 맵은 SpawnPoint 둘레에 등간격으로,
    /// 사거리 맵은 자기 레인 위에. 판 길이도 맵이 고른다(<see cref="ArcheryCourse.MatchDurationTicks"/>
    /// 로 위임) — 원형 맵은 마스터데이터에 적힌 시간, 사거리 맵은 코스(순서)가 다 지나가는 시간이다.
    /// 등수는 <see cref="ArcheryScore"/>로 가린다 — 점수가 높은 사람이 앞이고 동점은 공동 순위다.
    /// 절벽 양궁만은 끝까지 버틴 순서다(<see cref="ArcheryStandings"/>).
    /// </summary>
    public class ArcheryRuleSystem : IGameRuleSystem, ISettledResults, IMatchDecision
    {
        // 맵에 사대 마커가 없을 때만 쓰는 폴백. 원 둘레에 등간격으로 세운다.
        private const float FallbackRingRadius = 12f;

        private const string KnightVisualId = "Assets/Art/Characters/Knight/Knight.prefab";
        //  한 발 승부·투석기는 새 룩(PolyOne 치비). 프리팹과 원격 등록은 클라 레포(Addressables 키 = 경로).
        private const string ChibiVisualId = "Assets/Characters/Chibi/Chibi.prefab";

        public static string BodyVisualFor(ArcheryCourseKind kind)
            => kind.IsShootOff() || kind == ArcheryCourseKind.Catapult ? ChibiVisualId : KnightVisualId;

        private readonly IRoomDataStore roomDataStore;
        private readonly EntitySpawner entitySpawner;
        private readonly GameFramework.World.EntityRegistry entityRegistry;
        private readonly ArcheryConfig config;
        private readonly ArcheryCourse course;
        private readonly ArcheryStandings standings;
        private readonly ArcheryTestBotFill fillTo;
        private readonly Dictionary<string, string> entityIdToUserId = new Dictionary<string, string>();

        //  시험에서는 안 넣어도 된다 — 없으면 모두 있는 것으로 본다.
        [VContainer.Inject] public PlayerPresence Presence { get; set; }
        [VContainer.Inject] public ArcheryRoundSystem RoundSystem { get; set; }

        public ArcheryRuleSystem(IRoomDataStore roomDataStore, EntitySpawner entitySpawner,
                                 GameFramework.World.EntityRegistry entityRegistry,
                                 ArcheryConfig config, ArcheryCourse course,
                                 ArcheryStandings standings, ArcheryTestBotFill fillTo)
        {
            this.standings = standings;
            this.fillTo = fillTo;
            this.roomDataStore = roomDataStore;
            this.entitySpawner = entitySpawner;
            this.entityRegistry = entityRegistry;
            this.config = config;
            this.course = course;
        }

        public void Initialize()
        {
            entityIdToUserId.Clear();
            if (RoundSystem != null)
            {
                RoundSystem.IsAbsent = id => Presence != null && entityIdToUserId.TryGetValue(id, out var userId) && Presence.IsAbsent(userId);
            }

            var humans = roomDataStore.match.playerList;
            var playerList = new List<string>(humans);
            if (config.CourseKind.IsShootOff())
            {
                int bots = MountedArcheryBots.CountToAdd(fillTo.Read(), humans.Length);
                for (int n = 1; n <= bots; n++)
                {
                    playerList.Add(MountedArcheryBots.UserIdFor(n));
                }
                course.SetRosterCount(playerList.Count);
                if (bots > 0)
                {
                    Debug.Log($"[TestBots] 절벽 양궁 humans={humans.Length} bots={bots}");
                }
            }

            //  레인 위에 사대가 있는 코스(사거리·한 발 승부·투석기). 원형 맵만 SpawnPoint를 쓴다 —
            //  맵이 값으로 방식을 고르고, 룰은 맵 이름을 모른다.
            bool sharedLane = config.CourseKind.IsShootOff() || config.CourseKind == ArcheryCourseKind.Catapult;
            bool laned = config.CourseKind == ArcheryCourseKind.Range || sharedLane;
            var lanes = laned ? ArcheryRangeLayout.FromOpenScenes() : null;

            if (lanes != null)
            {
                string problem = ArcheryRangeValidation.Check(lanes, config.Range, playerList.Count,
                                                              config.CourseKind);
                if (problem != null)
                {
                    //  조용히 이상한 판을 시작하느니 여기서 끊는다 — 원인이 바로 보인다.
                    throw new System.InvalidOperationException("[Archery] " + problem);
                }
            }

            // 사대 위치는 맵이 정한다 — 룰이 좌표를 들고 있으면 맵을 새로 만들 때마다 룰을 고쳐야 한다.
            var slots = lanes == null
                ? SpawnPlacement.Arrange(UnityEngine.Object.FindObjectsByType<SpawnPoint>(
                      FindObjectsInactive.Include, FindObjectsSortMode.None))
                : null;
            if (slots != null && slots.Count == 0)
            {
                Debug.LogWarning("[Archery] 맵에 SpawnPoint가 없다 — 원 둘레에 등간격으로 세운다");
            }

            for (int i = 0; i < playerList.Count; i++)
            {
                Vector3 position;
                Vector3 rotation;

                if (lanes != null)
                {
                    //  한 발 승부·투석기는 레인 0 사대에 스폰한다 — 실제 자리(나란히)는
                    //  ArcheryWorld가 첫 틱부터 틱마다 정한다(ArcheryShootOffSeats).
                    var lane = lanes.Lanes[sharedLane ? 0 : i];
                    position = lane.ShooterPosition;
                    rotation = new Vector3(0f, Mathf.Atan2(lane.Forward.x, lane.Forward.z) * Mathf.Rad2Deg, 0f);
                }
                else
                {
                    position = slots.Count > 0 ? slots[i % slots.Count] : RingSlot(i, playerList.Count);
                    // 가운데를 바라보게 세운다 — 사대는 원의 안쪽을 본다.
                    rotation = new Vector3(0f, Mathf.Atan2(-position.x, -position.z) * Mathf.Rad2Deg, 0f);
                }

                string entityId = entitySpawner.GenerateEntityId();
                entityIdToUserId[entityId] = playerList[i];

                entitySpawner.Spawn(new CharacterCreationData
                {
                    userId = playerList[i],
                    entityId = entityId,
                    visualId = BodyVisualFor(config.CourseKind),
                    characterCode = "",
                    position = position,
                    rotation = rotation,
                    velocity = Vector3.zero,
                    look = MountedArcheryBots.IsBot(playerList[i])
                        ? new PlayerLook(null, MountedArcheryBots.DisplayNameFor(i - humans.Length + 1), 1)
                        : PlayerLookResolver.Resolve(roomDataStore.looks, playerList[i], i),
                });
            }
        }

        private static Vector3 RingSlot(int index, int total)
        {
            float angle = (index / (float)Mathf.Max(total, 1)) * Mathf.PI * 2f;
            return new Vector3(Mathf.Sin(angle) * FallbackRingRadius, 0f, Mathf.Cos(angle) * FallbackRingRadius);
        }

        public void Deinitialize()
        {
            entityIdToUserId.Clear();
        }

        public bool IsDecided => standings.DecidedTick.HasValue;

        /// <summary>
        /// 절벽 양궁은 승부가 나고 그 장면(벌어지는 발판·풍덩·우승)이 다 보인 뒤에 끝난다. 다른 코스는 시간만으로 끝난다.
        /// </summary>
        public bool IsMatchOver => standings.DecidedTick.HasValue
            && standings.LastTick - standings.DecidedTick.Value >= course.GapAfter(course.ClosedTicks.Count - 1) - ArcheryCourse.ResultLeadTicks;

        /// <summary>떨어진 사람은 결과가 정해졌다 — 구경하다 나가도 등수가 그대로다.</summary>
        public bool IsResultSettled(string userId)
        {
            foreach (var pair in entityIdToUserId)
            {
                if (pair.Value == userId) { return standings.IsOut(pair.Key); }
            }
            return false;
        }

        /// <summary>
        /// 이 판의 길이. <b>맵이 정한다</b> — 원형 맵은 데이터에 적힌 60초(3000틱),
        /// 사거리 맵은 순서가 다 지나가는 데 걸리는 시간이다(화살이 남아도 거기서 끝난다).
        /// </summary>
        public long MatchDurationTicks => course.MatchDurationTicks;

        /// <summary>점수가 높은 사람이 앞이다. 동점은 공동 순위.</summary>
        public MatchOutcome ResolveOutcome()
        {
            if (config.CourseKind.IsShootOff())
            {
                return ResolveLastStanding();
            }

            var scores = new List<(string userId, int score, Dictionary<string, int> stats)>();
            foreach (var pair in entityIdToUserId)
            {
                //  판이 끝나기 전에 몸이 사라진 사람(나간 사람)은 전부 0으로 본다.
                var archeryScore = entityRegistry.Get(pair.Key)?.Get<ArcheryScore>();
                int gained = archeryScore?.Gained ?? 0;
                int lost = archeryScore?.Lost ?? 0;
                int value = archeryScore?.Value ?? 0;

                var stats = new Dictionary<string, int>
                {
                    [ArcheryStatKeys.Score] = value,
                    [ArcheryStatKeys.Gained] = gained,
                    [ArcheryStatKeys.Lost] = lost,
                };

                scores.Add((pair.Value, value, stats));
            }
            return ScorePlacements.Resolve(scores);
        }

        //  점수 칸에는 남은 칸을, 얻은 점수 칸에는 과녁 점수의 합을 싣는다.
        private MatchOutcome ResolveLastStanding()
        {
            var rows = new List<(string entityId, string userId, int stepsLeft, ArcheryScore score)>();
            foreach (var pair in entityIdToUserId)
            {
                var score = entityRegistry.Get(pair.Key)?.Get<ArcheryScore>() ?? new ArcheryScore();
                rows.Add((pair.Key, pair.Value, course.Steps.StepsLeft(course.RosterCount, score.Lost), score));
            }
            rows.Sort((a, b) =>
            {
                int order = standings.Compare(a.entityId, a.stepsLeft, b.entityId, b.stepsLeft);
                return order != 0 ? order : string.CompareOrdinal(a.userId, b.userId);
            });

            var outcome = new MatchOutcome();
            int placement = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (i == 0 || standings.Compare(rows[i - 1].entityId, rows[i - 1].stepsLeft,
                                                rows[i].entityId, rows[i].stepsLeft) != 0)
                {
                    placement = i + 1;
                }
                outcome.placements.Add(new MatchPlacement
                {
                    userId = rows[i].userId,
                    placement = placement,
                    stats = new Dictionary<string, int>
                    {
                        [ArcheryStatKeys.Score] = rows[i].stepsLeft,
                        [ArcheryStatKeys.Gained] = rows[i].score.Gained,
                        [ArcheryStatKeys.Lost] = rows[i].score.Lost,
                        [ArcheryStatKeys.ScoreIsSteps] = 1,
                    },
                });
            }
            return outcome;
        }
    }
}
