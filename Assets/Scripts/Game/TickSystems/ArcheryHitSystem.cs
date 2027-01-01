using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 화살이 과녁에 닿았는지 매 틱 판정하고, 닿았으면 점수를 주고 그 과녁을 치운다.
    ///
    /// <para><b>서버에서만 돈다.</b> 클라는 적중을 예측하지 않는다 — 과녁이 두세 개뿐이라 남이 먼저
    /// 맞혔을 확률이 높고, 미리 띄운 점수가 눈앞에서 취소되는 것은 아예 안 보여 주는 것만 못하다
    /// (2026-07-12에 같은 이유로 클라 데미지 예측을 짓지 않기로 했다).</para>
    ///
    /// <para>과녁이 <b>뜨는</b> 것은 양쪽이 씨앗으로 계산하므로 통신하지 않는다. 여기서 통신하는 것은
    /// "누가 먼저 먹었나" 하나뿐이다.</para>
    /// </summary>
    public class ArcheryHitSystem : GameFramework.Runner.ITickSystem
    {
        private readonly ArcheryWorld world;
        private readonly GameFramework.World.EntityRegistry entityRegistry;
        private readonly GameFramework.World.WorldEventBuffer eventBuffer;
        private readonly ArcheryCourse course;
        private readonly float tickInterval;

        private readonly ArcheryWaveState waveState;
        private readonly ArcheryRoundLog roundLog;

        // 이미 무언가를 맞힌 화살. 서버는 되감지 않으므로 그냥 필드다
        // (월드의 저장/복원에 넣으면 서버가 확정한 사실이 되감기에 되살아난다).
        private readonly HashSet<(string shooterId, long fireTick)> spentArrows
            = new HashSet<(string, long)>();

        //  투석기: 연속 명중. 빗나갔는지까지 정해진 화살(settled)과, 남이 막 가져간 과녁을 지나간 화살(robbed)을 적어 둔다.
        private readonly ArcheryStreaks streaks = new ArcheryStreaks();
        private readonly HashSet<(string shooterId, long fireTick)> settledArrows = new HashSet<(string, long)>();
        private readonly HashSet<(string shooterId, long fireTick)> robbedArrows = new HashSet<(string, long)>();
        private readonly Dictionary<int, (string shooterId, long tick)> takenBy = new Dictionary<int, (string, long)>();

        /// <summary>과녁이 먹힌 뒤 이 틱 안에 쏜 화살까지는 "이미 없어진 것을 모르고 쐈다"로 본다(0.3초 — 소식이 가는 시간 + 반응).</summary>
        private const int RobbedGraceTicks = 15;

        private readonly List<ArcheryTarget> targets = new List<ArcheryTarget>();
        private readonly List<Candidate> candidates = new List<Candidate>();

        private readonly struct Candidate
        {
            public readonly float T;

            /// <summary>맞은 자리가 중심에서 얼마나 벗어났나(0~1). 채점이 띠를 찾는 데 쓴다.</summary>
            public readonly float Offset;

            public readonly string ShooterId;
            public readonly long FireTick;
            public readonly int Slot;

            /// <summary>맞은 자리 − 과녁 중심(미터). 한 발 승부가 착탄 기록에 쓴다.</summary>
            public readonly Vector3 Impact;

            public Candidate(float t, float offset, string shooterId, long fireTick, int slot, Vector3 impact)
            {
                T = t; Offset = offset; ShooterId = shooterId; FireTick = fireTick; Slot = slot; Impact = impact;
            }
        }

        public ArcheryHitSystem(ArcheryWorld world,
                                GameFramework.World.EntityRegistry entityRegistry,
                                GameFramework.World.WorldEventBuffer eventBuffer,
                                ArcheryCourse course,
                                ArcheryWaveState waveState,
                                float tickInterval,
                                ArcheryRoundLog roundLog)
        {
            this.world = world;
            this.entityRegistry = entityRegistry;
            this.eventBuffer = eventBuffer;
            this.course = course;
            this.waveState = waveState;
            this.tickInterval = tickInterval;
            this.roundLog = roundLog;
        }

        public void Tick(long tick, float deltaTime)
        {
            int step = course.IndexAt(tick, world.GameplayStartTick);
            if (step < 0)
            {
                return;   // 아직 출발 전
            }
            //  사거리 코스는 순서가 끝나면 더 이상 과녁이 없다(웨이브 맵은 StepCount가 0이라 안 걸린다).
            if (course.StepCount > 0 && step >= course.StepCount)
            {
                return;
            }

            if (step != waveState.WaveIndex)
            {
                course.Fill(targets, step, world.GameplayStartTick);
                // 지난 묶음의 과녁은 이미 사라졌다 — 기록을 들고 있을 이유가 없다.
                waveState.BeginWave(step);
                takenBy.Clear();
            }

            CollectCandidates(tick);
            ApplyCandidates(tick);
            if (course.IsCatapult)
            {
                SettleMisses(tick);
            }
            ForgetOldArrows(tick);
        }

        // 먼저 다 모은다 — 찾는 대로 바로 적용하면 엔티티 순회 순서가 승자를 정하게 된다.
        private void CollectCandidates(long tick)
        {
            candidates.Clear();

            var shots = world.Shots;
            for (int s = 0; s < shots.Count; s++)
            {
                var shot = shots[s];
                if (spentArrows.Contains((shot.ShooterId, shot.FireTick)))
                {
                    continue;
                }

                //  이번 틱에 지나온 선분. 쏜 바로 그 틱이면 출발점에서 한 틱만큼 나아간 구간이다.
                float toSeconds = (tick - shot.FireTick) * tickInterval;
                float fromSeconds = Mathf.Max(toSeconds - tickInterval, 0f);
                if (toSeconds < 0f)
                {
                    continue;   // 아직 떠나지 않은 화살(되감기 중에만 생긴다)
                }

                Vector3 from = ArcheryTrajectory.PositionAt(shot, fromSeconds);
                Vector3 to = ArcheryTrajectory.PositionAt(shot, toSeconds);

                //  누가 쏜 화살인가. 예약된 과녁은 주인만 가져간다 —
                //  엔티티 id가 아니라 userId로 비교한다(과녁은 매치 시작 명단으로 예약되므로).
                var shooter = entityRegistry.Get(shot.ShooterId);
                int seat = shooter?.Get<ArcheryStance>()?.Seat ?? -1;
                string shooterUserId = shooter
                    ?.Get<GameFramework.World.Ownership>()?.OwnerId ?? string.Empty;

                for (int i = 0; i < targets.Count; i++)
                {
                    bool taken = waveState.IsConsumed(targets[i].SlotIndex);
                    if (taken && WasRobbed(targets[i], shot) == false)
                    {
                        continue;
                    }

                    //  남의 과녁이면 여기서 끝난다 — 점수도 없고 과녁도 안 사라진다.
                    //  (사라지게 두면 남의 과녁을 태워 버리는 방해가 열린다.)
                    if (ArcheryHitRules.CanTake(targets[i], shooterUserId) == false || course.MayHit(targets[i], seat) == false)
                    {
                        continue;
                    }

                    //  한 발 승부: 그 라운드에 쏜 화살만 그 라운드 과녁에 맞는다. 간격이나 판 시작 전에
                    //  쏜 화살이 다음 과녁에 닿으면 바람도 엉뚱한 라운드 것이고, 리필 뒤 한 발을 더 쏘게 된다.
                    if (targets[i].IsShared
                        && course.IndexAt(shot.FireTick, world.GameplayStartTick) != targets[i].WaveIndex)
                    {
                        continue;
                    }

                    //  화살 선분은 [tick-1, tick] 구간이다. 과녁을 tick에서만 재면 반 틱 어긋나므로
                    //  구간 가운데를 그 구간의 대표 시각으로 삼는다. 한 틱에 과녁이 자기 반지름보다
                    //  적게 움직이므로 그 사이 정지한 것으로 봐도 된다(테스트가 그 조건을 지킨다).
                    //
                    //  있는 자리와 살아 있는지를 **같은 시각**으로 묻는다. 다른 시각으로 물으면
                    //  뜨고 지는 경계에서 "자리는 여기인데 이미 죽었다"가 되어, 반 틱(10ms)만큼
                    //  맞았는데 점수가 안 나는 구간이 생긴다.
                    double at = tick - 0.5;

                    //  아직 안 솟았거나 이미 떨어진 과녁은 없는 것이다.
                    if (ArcheryTargetMotion.IsAlive(targets[i], at, tickInterval) == false)
                    {
                        continue;
                    }

                    Vector3 targetAt = ArcheryTargetMotion.PositionAt(targets[i], at, tickInterval);
                    //  도는 접시는 옆으로 누울수록 작아진다 — 위치와 같은 시각으로 묻는다(클라 꽂힘·화면 회전과 같은 함수).
                    float radius = ArcheryTargetMotion.RadiusAt(targets[i], at, tickInterval);

                    if (ArcheryHitTest.SegmentHitsTarget(from, to, targetAt, targets[i], radius,
                                                         out float t, out float offset))
                    {
                        if (taken)
                        {
                            robbedArrows.Add((shot.ShooterId, shot.FireTick));
                            continue;
                        }
                        candidates.Add(new Candidate(t, offset, shot.ShooterId, shot.FireTick,
                                                     targets[i].SlotIndex,
                                                     Vector3.Lerp(from, to, t) - targetAt));
                    }
                }
            }
        }

        private void ApplyCandidates(long tick)
        {
            if (candidates.Count == 0)
            {
                return;
            }

            //  먼저 닿은 화살이 먹는다. 완전히 같은 시각이면 쏜 사람 id로 갈라 결과를 못박는다
            //  (안 그러면 목록 순서, 즉 엔티티 순회 순서가 승자를 정한다).
            candidates.Sort((a, b) =>
            {
                int byTime = a.T.CompareTo(b.T);
                return byTime != 0 ? byTime : string.CompareOrdinal(a.ShooterId, b.ShooterId);
            });

            for (int i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (spentArrows.Contains((candidate.ShooterId, candidate.FireTick)))
                {
                    continue;   // 이 화살은 이 틱에 이미 다른 과녁을 먹었다
                }
                var target = TargetOfSlot(candidate.Slot);

                //  사라지는 과녁만 여기서 자리를 잡는다. TryConsume이 거짓이면 이 틱에 더 먼저
                //  닿은 화살이 이미 먹은 것이다.
                //
                //  <b>주인 있는 과녁(사거리)은 안 사라진다</b> — 자리마다 여러 발을 **같은 과녁에**
                //  꽂는 것이 실제 양궁의 모양이고, 사라지게 두면 첫 발이 맞는 순간 남은 화살이
                //  쏠 곳을 잃는다. 훔쳐 갈 사람은 CanTake가 이미 막았고, 무한 득점은 화살 수가 막는다.
                if (ArcheryHitRules.ConsumedOnHit(target) && waveState.TryConsume(candidate.Slot) == false)
                {
                    robbedArrows.Add((candidate.ShooterId, candidate.FireTick));   // 같은 틱에 남이 먼저 닿았다
                    continue;
                }

                //  사과맨의 몸은 맞아도 남지만, 이 틱에 사과가 먼저 먹혔으면 판정이 끝났다 — 벌점도 없고 연속도 안 끊긴다.
                if (target.StaysOnHit && waveState.IsConsumed(candidate.Slot))
                {
                    robbedArrows.Add((candidate.ShooterId, candidate.FireTick));
                    continue;
                }
                if (target.StaysOnHit == false)
                {
                    takenBy[candidate.Slot] = (candidate.ShooterId, tick);
                }
                if (target.LinkedSlot >= 0)
                {
                    waveState.TryConsume(target.LinkedSlot);
                    takenBy[target.LinkedSlot] = (candidate.ShooterId, tick);
                }

                //  무슨 일이 일어나는지는 여기서 정하지 않는다 — 공유 규칙 함수 하나가 정한다.
                var outcome = ArcheryHitRules.Resolve(target, candidate.Offset);
                spentArrows.Add((candidate.ShooterId, candidate.FireTick));

                if (target.IsShared)
                {
                    //  한 발 승부: 점수는 라운드 마감에 준다(1등과 견줘야 깎을 칸이 정해진다). 여기선 어디를 맞혔는지만 적는다.
                    //  사건의 points는 띠 점수 — 해설이 "10점!"을 고르는 데만 쓴다.
                    Vector2 face = ArcheryFaceCoords.ToFaceOffset(candidate.Impact, target.Facing, 1f);
                    roundLog.Record(target.WaveIndex, candidate.ShooterId, candidate.FireTick, course.ArrowsPerStand,
                                    new ArcheryRoundLog.Impact(face, face.magnitude, outcome.Gained));
                    eventBuffer.Append(new ArcheryTargetHitEvent(
                        candidate.ShooterId, candidate.FireTick, outcome.Gained));
                    continue;
                }

                int streak = 0, bonus = 0;
                if (course.IsCatapult)
                {
                    if (target.IsTrap)
                    {
                        streaks.Break(candidate.ShooterId, candidate.FireTick);
                    }
                    else
                    {
                        (streak, bonus) = streaks.Hit(candidate.ShooterId, course.RoundOfStep(target.WaveIndex), candidate.FireTick);
                    }
                }

                var score = entityRegistry.Get(candidate.ShooterId)?.Get<ArcheryScore>();
                if (score != null)
                {
                    score.Gained += outcome.Gained + bonus;
                    score.Lost += outcome.Lost;
                }

                //  쏘면 안 되는 것: 이 틱 다음부터 StunTicks 동안 활을 못 든다. 이미 더 긴 금지가 걸려 있으면 그대로 둔다.
                long stunUntil = 0;
                if (outcome.StunTicks > 0)
                {
                    stunUntil = tick + outcome.StunTicks;
                    var aim = entityRegistry.Get(candidate.ShooterId)?.Get<ArcheryAim>();
                    if (aim != null && aim.StunnedUntilTick < stunUntil)
                    {
                        aim.StunnedUntilTick = stunUntil;
                    }
                }

                eventBuffer.Append(new ArcheryTargetHitEvent(
                    candidate.ShooterId, candidate.FireTick, outcome.Delta,
                    waveIndex: target.WaveIndex, slotIndex: candidate.Slot, hitTick: tick, stunUntilTick: stunUntil,
                    streak: streak, bonusPoints: bonus));
            }
        }

        //  이미 먹힌 과녁인데, 이 화살을 쏠 때는 아직 있다고 볼 만했나. 제가 먹은 것은 해당 없다 —
        //  다만 사과맨(사과·몸)은 사과를 누가 먹었든 판정이 끝난 것이라 늘 봐준다.
        private bool WasRobbed(in ArcheryTarget target, in ArcheryShot shot)
        {
            return takenBy.TryGetValue(target.SlotIndex, out var by)
                && (by.shooterId != shot.ShooterId || target.StaysOnHit || target.LinkedSlot >= 0)
                && shot.FireTick <= by.tick + RobbedGraceTicks;
        }

        //  과녁이 설 수 있는 가장 먼 곳을 지났거나 땅 아래로 내려간 화살은 더 맞을 것이 없다 — 여기서 빗나감을 정한다.
        private void SettleMisses(long tick)
        {
            var lane = course.SharedLane;
            if (lane.HasValue == false)
            {
                return;
            }
            var shots = world.Shots;
            for (int s = 0; s < shots.Count; s++)
            {
                var shot = shots[s];
                var key = (shot.ShooterId, shot.FireTick);
                if (spentArrows.Contains(key) || settledArrows.Contains(key))
                {
                    continue;
                }
                float seconds = (tick - shot.FireTick) * tickInterval;
                if (seconds < 0f || seconds > ArcheryTrajectory.LifetimeSeconds + tickInterval * 0.5f)
                {
                    continue;   // 수명이 끝난 화살은 맞힌 기록도 지워졌다 — 다시 보면 맞힌 화살을 빗나갔다고 센다
                }
                Vector3 at = ArcheryTrajectory.PositionAt(shot, seconds) - lane.Value.ShooterPosition;
                bool past = Vector3.Dot(at, lane.Value.Forward) > course.FarthestTargetM
                         || at.y < 0f || seconds >= ArcheryTrajectory.LifetimeSeconds - tickInterval * 0.5f;
                if (past == false)
                {
                    continue;
                }
                settledArrows.Add(key);
                if (robbedArrows.Contains(key) == false)
                {
                    streaks.Break(shot.ShooterId, shot.FireTick);
                }
            }
        }

        private ArcheryTarget TargetOfSlot(int slot)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i].SlotIndex == slot)
                {
                    return targets[i];
                }
            }
            return default;
        }

        // 수명이 다한 화살은 목록에서도 사라지므로 기록을 들고 있을 이유가 없다.
        private void ForgetOldArrows(long tick)
        {
            long lifetimeTicks = (long)(ArcheryTrajectory.LifetimeSeconds / tickInterval) + 1;
            spentArrows.RemoveWhere(a => tick - a.fireTick > lifetimeTicks);
            settledArrows.RemoveWhere(a => tick - a.fireTick > lifetimeTicks);
            robbedArrows.RemoveWhere(a => tick - a.fireTick > lifetimeTicks);
        }
    }
}
