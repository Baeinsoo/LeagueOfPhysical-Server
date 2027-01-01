using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 절벽 양궁의 라운드를 닫는다. 시간이 다 됐거나 남은 사람이 모두 쏘고 화살이 다 닿았으면(나간 사람은 안 기다린다) 닫고,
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

        /// <summary>그 몸의 주인이 지금 판에 없나(끊겼거나 안 들어왔다). 안 정하면 모두 있는 것으로 본다.</summary>
        public System.Func<string, bool> IsAbsent { get; set; }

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

        //  남은 사람이 모두 이 라운드 화살을 쐈고, 그 화살이 꽂혔거나 과녁을 지나갔나. 나간 사람은 빼고 본다 —
        //  다만 모두 나갔으면 거짓이다. 안 그러면 돌아오기도 전에 라운드가 줄줄이 지나가 버린다.
        private bool EveryArrowLanded(int round, long start, long tick)
        {
            bool anyoneHere = false;
            foreach (var entity in entityRegistry.All)
            {
                if (entity.Has<ArcheryScore>() == false || standings.IsOut(entity.Id) || IsAbsent?.Invoke(entity.Id) == true)
                {
                    continue;
                }
                anyoneHere = true;
                var quiver = entity.Get<ArcheryQuiver>();
                if (quiver == null || quiver.RefilledWave != round || quiver.Remaining > 0)
                {
                    return false;
                }
            }
            if (anyoneHere == false)
            {
                return false;
            }

            long roundStart = course.RoundStartTick(round, start);
            var arrows = flying();
            for (int i = 0; i < arrows.Count; i++)
            {
                var arrow = arrows[i];
                if (arrow.FireTick < roundStart || log.HasArrow(round, arrow.ShooterId, arrow.FireTick))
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
                bool hit = log.TryGetTotal(round, entity.Id, out var impact);
                shots.Add(new ArcheryRoundShot(entity.Id, hit, impact.Face, impact.Distance, impact.Points));
                standings.SetLast(entity.Id, impact.Points, hit ? impact.Distance : float.PositiveInfinity);
            }

            var placements = course.IsSetLanes ? ArcheryShootOffRanking.RankBySum(shots) : ArcheryShootOffRanking.Rank(shots);
            var steps = course.Steps;
            int players = course.RosterCount;
            int best = steps.BestOf(placements, players);
            int tenPush = steps.TenPushOf(placements, players);
            int alive = 0;
            int mostLost = 0;
            bool closeCall = false;
            foreach (var p in placements)
            {
                var score = entityRegistry.Get(p.ShooterId).Get<ArcheryScore>();
                score.Gained += p.Points;
                int lost = Mathf.Min(score.Lost + steps.LossOf(p.Points, best, round, tenPush), steps.StartSteps(players));
                mostLost = Mathf.Max(mostLost, lost - score.Lost);
                closeCall |= steps.IsCloseCall(steps.StepsLeft(players, lost), lost - score.Lost);
                score.Lost = lost;
                if (steps.IsOut(players, score.Lost))
                {
                    standings.MarkOut(p.ShooterId, round);
                }
                else
                {
                    alive++;
                }
            }

            bool decided = alive <= (players > 1 ? 1 : 0) || round == course.StepCount - 1;
            bool someoneFalls = alive < placements.Count;
            var show = course.IsSetLanes
                ? ArcheryResultShow.ForSet(placements.Count, mostLost, someoneFalls, closeCall,
                                           headsUp: decided == false && steps.NeedsHeadsUp(round, placements.Count, alive))
                : new ArcheryResultShow(placements.Count, mostLost, someoneFalls, tenPush > 0,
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
