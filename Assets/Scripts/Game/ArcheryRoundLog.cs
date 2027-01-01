using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 한 발 승부에서 라운드마다 누가 어디를 맞혔나(서버 권위). 판정(<see cref="ArcheryHitSystem"/>)이
    /// 쓰고 라운드 마감(<see cref="ArcheryRoundSystem"/>)이 읽는다 — 둘 다 들여다보는 값이라 따로 둔다
    /// (<see cref="ArcheryWaveState"/>와 같은 이유).
    /// </summary>
    public class ArcheryRoundLog
    {
        /// <summary>과녁 가운데를 원점으로 한 자리(m), 가운데에서의 거리(m), 과녁 점수.</summary>
        public readonly struct Impact
        {
            public readonly Vector2 Face;
            public readonly float Distance;
            public readonly int Points;

            public Impact(Vector2 face, float distance, int points)
            {
                Face = face;
                Distance = distance;
                Points = points;
            }
        }

        private readonly Dictionary<(int round, string shooterId), List<(long fireTick, Impact impact)>> impacts
            = new Dictionary<(int, string), List<(long, Impact)>>();

        /// <param name="most">한 사람이 한 라운드에 쏠 수 있는 화살 수. 그보다 많이 와도 먼저 온 것만 지킨다.</param>
        public void Record(int round, string shooterId, long fireTick, int most, Impact impact)
        {
            var key = (round, shooterId);
            if (impacts.TryGetValue(key, out var arrows) == false)
            {
                impacts[key] = arrows = new List<(long, Impact)>();
            }
            if (arrows.Count < most && HasArrow(round, shooterId, fireTick) == false)
            {
                arrows.Add((fireTick, impact));
            }
        }

        public bool HasArrow(int round, string shooterId, long fireTick)
            => impacts.TryGetValue((round, shooterId), out var arrows) && arrows.Exists(a => a.fireTick == fireTick);

        /// <summary>그 라운드에 맞힌 화살을 합친 것 — 점수는 모두 더하고, 자리와 거리는 가장 가까운 화살 것이다. 하나도 못 맞혔으면 false.</summary>
        public bool TryGetTotal(int round, string shooterId, out Impact total)
        {
            total = default;
            if (impacts.TryGetValue((round, shooterId), out var arrows) == false)
            {
                return false;
            }
            int points = 0;
            var nearest = arrows[0].impact;
            foreach (var (_, impact) in arrows)
            {
                points += impact.Points;
                if (impact.Distance < nearest.Distance) { nearest = impact; }
            }
            total = new Impact(nearest.Face, nearest.Distance, points);
            return true;
        }

        public void Forget(int round)
        {
            var stale = new List<(int, string)>();
            foreach (var key in impacts.Keys)
            {
                if (key.round == round) { stale.Add(key); }
            }
            foreach (var key in stale) { impacts.Remove(key); }
        }
    }
}
