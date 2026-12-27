using System.Collections.Generic;

namespace LOP
{
    /// <summary>
    /// 연속 명중 세기(서버만). 세 번 이어 맞힐 때마다 1점, 라운드마다 최대 2점이고 라운드가 바뀌면 새로 센다.
    /// <para>빗나갔다는 사실은 화살이 과녁을 다 지나친 뒤에야 안다 — 그 사이 나중에 쏜 화살이 먼저 맞을 수 있다.
    /// 그래서 맞힌 화살의 <b>쏜 틱</b>을 들고 있다가, 빗나간 화살보다 먼저 쏜 것만 지운다.</para>
    /// </summary>
    public sealed class ArcheryStreaks
    {
        public const int HitsPerBonus = 3;
        public const int BonusPoints = 1;
        public const int MaxBonusesPerRound = 2;

        private sealed class Run
        {
            public int Round = -1;
            public int Bonuses;
            public long BrokenAt = -1;   // 연속을 끊은 화살 가운데 가장 나중에 쏜 틱
            public readonly List<long> HitFireTicks = new List<long>();
        }

        private readonly Dictionary<string, Run> runs = new Dictionary<string, Run>();

        /// <summary>맞혔다. 지금 몇 번째 연속인지와 이번에 더 받을 점수를 준다.</summary>
        public (int streak, int bonus) Hit(string shooterId, int round, long fireTick)
        {
            var run = Of(shooterId, round);
            if (fireTick <= run.BrokenAt)
            {
                return (1, 0);   // 느린 화살이 이제야 맞았다 — 그 뒤에 쏜 화살이 이미 연속을 끊었다
            }
            run.HitFireTicks.Add(fireTick);
            int streak = run.HitFireTicks.Count;
            if (streak % HitsPerBonus != 0 || run.Bonuses >= MaxBonusesPerRound)
            {
                return (streak, 0);
            }
            run.Bonuses++;
            return (streak, BonusPoints);
        }

        /// <summary>그 틱에 쏜 화살이 빗나갔거나 벌점을 받았다 — 그 앞까지의 연속이 끝난다.</summary>
        public void Break(string shooterId, long fireTick)
        {
            if (runs.TryGetValue(shooterId, out var run) == false)
            {
                runs[shooterId] = run = new Run();
            }
            run.HitFireTicks.RemoveAll(t => t <= fireTick);
            run.BrokenAt = System.Math.Max(run.BrokenAt, fireTick);
        }

        private Run Of(string shooterId, int round)
        {
            if (runs.TryGetValue(shooterId, out var run) == false)
            {
                runs[shooterId] = run = new Run();
            }
            if (run.Round != round)
            {
                run.Round = round;
                run.Bonuses = 0;
                run.HitFireTicks.Clear();
            }
            return run;
        }
    }
}
