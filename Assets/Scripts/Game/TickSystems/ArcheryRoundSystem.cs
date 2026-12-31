using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 절벽 양궁의 라운드를 닫는다. 시간이 다 됐거나 남은 사람이 모두 쏘고 화살이 다 닿았으면 닫고,
    /// 1등보다 못 쏜 만큼 발판을 벌리고 결과 사건을 낸다. <b>서버에서만 돈다.</b>
    /// </summary>
    public class ArcheryRoundSystem : GameFramework.Runner.ITickSystem
    {
        private readonly System.Func<long> gameplayStartTick;
        private readonly System.Func<IReadOnlyList<ArcheryShot>> flying;
        private readonly GameFramework.World.EntityRegistry entityRegistry;
        private readonly GameFramework.World.WorldEventBuffer eventBuffer;
        private readonly ArcheryCourse course;
        private readonly ArcheryRoundLog log;
        private readonly ArcheryStandings standings;
        private readonly List<ArcheryRoundShot> shots = new List<ArcheryRoundShot>();

        //  다음에 닫을 라운드. 틱을 건너뛰어도 밀린 라운드를 차례로 다 닫는다.
        private int nextRound;

        public ArcheryRoundSystem(System.Func<long> gameplayStartTick,
                                  System.Func<IReadOnlyList<ArcheryShot>> flying,
                                  GameFramework.World.EntityRegistry entityRegistry,
                                  GameFramework.World.WorldEventBuffer eventBuffer,
                                  ArcheryCourse course, ArcheryRoundLog log, ArcheryStandings standings)
        {
            this.gameplayStartTick = gameplayStartTick;
            this.flying = flying;
            this.entityRegistry = entityRegistry;
            this.eventBuffer = eventBuffer;
            this.course = course;
            this.log = log;
            this.standings = standings;
        }

        public void Tick(long tick, float deltaTime)
        {
            standings.LastTick = tick;
            long start = gameplayStartTick();
            if (course.IsShootOff == false || start == long.MaxValue)
            {
                return;
            }

            while (standings.DecidedTick == null && nextRound < course.StepCount)
            {
                long timeUp = course.RoundCloseTick(nextRound, start);
                bool early = tick < timeUp;
                if (early && (tick < course.RoundStartTick(nextRound, start)
                              || EveryArrowLanded(nextRound, start, tick) == false))
                {
                    return;
                }
                long closeTick = early ? tick : timeUp;
                Close(nextRound, closeTick, deltaTime);
                nextRound++;
            }
        }

        //  남은 사람이 모두 이 라운드 화살을 쐈고, 그 화살이 꽂혔거나 과녁을 지나갔나.
        private bool EveryArrowLanded(int round, long start, long tick)
        {
            foreach (var entity in entityRegistry.All)
            {
                if (entity.Has<ArcheryScore>() == false || standings.IsOut(entity.Id))
                {
                    continue;
                }
                var quiver = entity.Get<ArcheryQuiver>();
                if (quiver == null || quiver.RefilledWave != round || quiver.Remaining > 0)
                {
                    return false;
                }
            }

            long roundStart = course.RoundStartTick(round, start);
            var arrows = flying();
            for (int i = 0; i < arrows.Count; i++)
            {
                var arrow = arrows[i];
                if (arrow.FireTick < roundStart || log.TryGet(round, arrow.ShooterId, out _))
                {
                    continue;
                }
                if (tick - arrow.FireTick < course.SlowestFlightTicks(round) + 2)
                {
                    return false;
                }
            }
            return true;
        }

        private void Close(int round, long tick, float tickInterval)
        {
            shots.Clear();
            foreach (var entity in entityRegistry.All)
            {
                if (entity.Has<ArcheryScore>() == false || standings.IsOut(entity.Id))
                {
                    continue;
                }
                bool hit = log.TryGet(round, entity.Id, out var impact);
                shots.Add(new ArcheryRoundShot(entity.Id, hit, impact.Face, impact.Distance, impact.Points));
                standings.SetLastDistance(entity.Id, hit ? impact.Distance : float.PositiveInfinity);
            }

            var placements = ArcheryShootOffRanking.Rank(shots);
            int players = course.RosterCount;
            int best = ArcherySteps.BestOf(placements, players);
            int tenPush = ArcherySteps.TenPushOf(placements, players, course.TenPushSteps);
            int alive = 0;
            int mostLost = 0;
            foreach (var p in placements)
            {
                var score = entityRegistry.Get(p.ShooterId).Get<ArcheryScore>();
                score.Gained += p.Points;
                int lost = Mathf.Min(score.Lost + ArcherySteps.LossOf(p.Points, best, tenPush), ArcherySteps.StartSteps(players));
                mostLost = Mathf.Max(mostLost, lost - score.Lost);
                score.Lost = lost;
                if (ArcherySteps.IsOut(players, score.Lost))
                {
                    standings.MarkOut(p.ShooterId, round);
                }
                else
                {
                    alive++;
                }
            }

            bool decided = alive <= (players > 1 ? 1 : 0) || round == course.StepCount - 1;
            var show = new ArcheryResultShow(placements.Count, mostLost, someoneFalls: alive < placements.Count, tenPush > 0,
                                             firstOrLast: round == 0 || round == course.StepCount - 1);
            course.CloseNextRound(tick, show.GapTicks(decided, tickInterval));
            eventBuffer.Append(new ArcheryRoundResultEvent(round, course.MultiplierAt(round), placements));
            log.Forget(round);

            if (decided)
            {
                standings.Decide(tick);
            }
        }
    }
}
