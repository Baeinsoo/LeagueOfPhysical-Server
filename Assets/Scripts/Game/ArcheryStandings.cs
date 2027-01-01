using System.Collections.Generic;

namespace LOP
{
    /// <summary>
    /// 절벽 양궁에서 누가 언제 떨어졌나(서버 권위). 라운드 마감(<see cref="ArcheryRoundSystem"/>)이 쓰고
    /// 룰(<see cref="ArcheryRuleSystem"/>)이 등수와 끝나는 때를 정할 때 읽는다.
    /// </summary>
    public class ArcheryStandings
    {
        private readonly Dictionary<string, int> outRounds = new Dictionary<string, int>();
        private readonly Dictionary<string, (int points, float meters)> last = new Dictionary<string, (int points, float meters)>();

        /// <summary>승부가 난 틱. 아직이면 null.</summary>
        public long? DecidedTick { get; private set; }

        public long LastTick { get; set; }

        public bool IsOut(string entityId) => outRounds.ContainsKey(entityId);

        public void MarkOut(string entityId, int round) => outRounds[entityId] = round;

        /// <summary>
        /// 이 라운드에 얻은 점수와, 가장 가까운 화살이 가운데에서 떨어진 거리(빗나갔으면 무한대). 남은 칸이 같을 때
        /// 점수 → 거리 순으로 가른다.
        /// </summary>
        public void SetLast(string entityId, int points, float meters) => last[entityId] = (points, meters);

        /// <summary>승부가 났다. 처음 난 틱만 남긴다.</summary>
        public void Decide(long tick) => DecidedTick ??= tick;

        /// <summary>
        /// 앞선 순서로 비교한다(음수면 a가 앞). 버틴 사람이 먼저이고 그 안에서는 남은 칸 → 마지막 라운드에 잘 쏜 순,
        /// 떨어진 사람은 늦게 떨어진 순, 같은 라운드면 그 라운드에 잘 쏜 순이다. 0이면 공동 순위.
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
            if (bySteps != 0)
            {
                return bySteps;
            }
            var lastA = LastOf(a);
            var lastB = LastOf(b);
            int byPoints = lastB.points.CompareTo(lastA.points);
            return byPoints != 0 ? byPoints : lastA.meters.CompareTo(lastB.meters);
        }

        private (int points, float meters) LastOf(string id)
            => last.TryGetValue(id, out var l) ? l : (0, float.PositiveInfinity);
    }
}
