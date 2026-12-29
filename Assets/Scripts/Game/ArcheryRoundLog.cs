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

        private readonly Dictionary<(int round, string shooterId), Impact> impacts
            = new Dictionary<(int, string), Impact>();

        public void Record(int round, string shooterId, Impact impact)
        {
            //  라운드당 한 발이다. 혹시 둘째가 와도 첫 발을 지킨다.
            var key = (round, shooterId);
            if (impacts.ContainsKey(key) == false)
            {
                impacts[key] = impact;
            }
        }

        public bool TryGet(int round, string shooterId, out Impact impact)
            => impacts.TryGetValue((round, shooterId), out impact);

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
