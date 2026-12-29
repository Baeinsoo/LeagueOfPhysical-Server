using System.Collections.Generic;

namespace LOP
{
    /// <summary>
    /// 물풍선 양궁에서 누가 언제 떨어졌나(서버 권위). 라운드 마감(<see cref="ArcheryRoundSystem"/>)이 쓰고
    /// 룰(<see cref="ArcheryRuleSystem"/>)이 등수와 끝나는 때를 정할 때 읽는다.
    /// </summary>
    public class ArcheryStandings
    {
        private readonly Dictionary<string, int> outRounds = new Dictionary<string, int>();
        private readonly Dictionary<string, float> lastDistances = new Dictionary<string, float>();
        private readonly HashSet<string> awayAtDecision = new HashSet<string>();

        /// <summary>승부가 난 틱. 아직이면 null.</summary>
        public long? DecidedTick { get; private set; }

        public long LastTick { get; set; }

        public bool IsOut(string entityId) => outRounds.ContainsKey(entityId);

        public void MarkOut(string entityId, int round) => outRounds[entityId] = round;

        /// <summary>이 라운드 화살이 가운데에서 떨어진 거리. 빗나갔으면 무한대 — 남은 칸이 같을 때 이걸로 가른다.</summary>
        public void SetLastDistance(string entityId, float meters) => lastDistances[entityId] = meters;

        /// <summary>승부가 났다. <paramref name="awayUserIds"/>는 그 순간 끊겨 있던 사람이다.</summary>
        public void Decide(long tick, IReadOnlyList<string> awayUserIds)
        {
            if (DecidedTick.HasValue)
            {
                return;
            }
            DecidedTick = tick;
            awayAtDecision.UnionWith(awayUserIds);
        }

        /// <summary>승부가 날 때 자리에 있던 사람은 등수가 정해졌다 — 우승 장면에서 나가도 그대로다.</summary>
        public bool WasThereAtDecision(string userId) 
            => DecidedTick.HasValue && awayAtDecision.Contains(userId) == false;

        /// <summary>
        /// 앞선 순서로 비교한다(음수면 a가 앞). 버틴 사람이 먼저이고 그 안에서는 남은 칸 → 마지막 화살이 가까운 순,
        /// 떨어진 사람은 늦게 떨어진 순, 같은 라운드면 마지막 화살이 가까운 순이다. 0이면 공동 순위.
        /// </summary>
        public int Compare(string a, int stepsLeftA, string b, int stepsLeftB)
        {
            bool aOut = outRounds.TryGetValue(a, out int roundA);
            bool bOut = outRounds.TryGetValue(b, out int roundB);
            if (aOut != bOut)
            {
                return aOut ? 1 : -1;
            }
            if (aOut && roundA != roundB)
            {
                return roundB.CompareTo(roundA);
            }
            int bySteps = stepsLeftB.CompareTo(stepsLeftA);
            return bySteps != 0 ? bySteps : DistanceOf(a).CompareTo(DistanceOf(b));
        }

        private float DistanceOf(string id)
            => lastDistances.TryGetValue(id, out float d) ? d : float.PositiveInfinity;
    }
}
