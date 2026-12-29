using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 넉백 맞음 판정(서버 End 페이즈, 맨 앞). 서 있는 몸만 표적이다 — 떨어지는 몸은 이미 졌다.
    /// 같은 틱 결과를 모두 적용한 뒤 끝낸다. 서버는 End 전에 월드 사건 버퍼를 비우므로 맞음 사건은 여기서 직접 내보낸다.
    /// </summary>
    public sealed class KnockbackHitSystem : GameFramework.Runner.ITickSystem
    {
        //  이보다 낮으면 바닥 밖으로 빠져 떨어지는 중이다.
        private const float StandingMinY = -0.05f;

        private readonly KnockbackWorld world;
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly KnockbackMatchState state;
        private readonly KnockbackConfig config;
        private readonly GameFramework.World.IEventSink eventSink;
        private readonly float tickInterval;
        private readonly KnockbackPillars pillars;
        private readonly List<UnityEngine.Vector2> standingPillars = new List<UnityEngine.Vector2>();
        private readonly List<(string id, Vector2 position)> targets = new List<(string, Vector2)>();
        private readonly List<(string id, Vector2 position, int team)> blastBodies = new List<(string, Vector2, int)>();
        private readonly List<(string id, Vector2 position)> shotTargets = new List<(string, Vector2)>();
        private readonly List<(KnockbackShot shot, string victimId)> hitScratch = new List<(KnockbackShot, string)>();
        private readonly KnockbackShot[] singleShot = new KnockbackShot[1];
        private readonly HashSet<(string, long)> exploded = new HashSet<(string, long)>();
        //  같은 산탄(쏜 사람·쏜 틱)이 이미 민 몸 — 다른 갈래는 그 몸을 지나간다. 그 산탄 탄이 다 사라지면 지운다.
        private readonly HashSet<(string shooterId, long fireTick, string victimId)> volleyHits = new HashSet<(string, long, string)>();
        private readonly List<KnockbackShot> bombScratch = new List<KnockbackShot>();
        private readonly List<GameFramework.World.WorldEvent> events = new List<GameFramework.World.WorldEvent>();
        private readonly List<(int id, Vector2 position)> aliveCapsules = new List<(int, Vector2)>();
        private readonly List<(KnockbackShot shot, int capsuleId, Vector2 point)> capsuleHits = new List<(KnockbackShot, int, Vector2)>();
        private readonly List<(KnockbackShot shot, int capsuleId, Vector2 point)> capsuleHitScratch = new List<(KnockbackShot, int, Vector2)>();
        //  캡슐 뽑기 난수. 판 씨앗에서 따로 나눈 것이라 캡슐 일정(CapsuleSystem)의 난수와 섞이지 않는다.
        private readonly System.Random random;

        public KnockbackHitSystem(KnockbackWorld world, GameFramework.World.EntityRegistry registry,
                                  KnockbackMatchState state, KnockbackConfig config,
                                  GameFramework.World.IEventSink eventSink, KnockbackPillars pillars,
                                  float tickInterval = 0.02f, System.Random random = null)
        {
            this.random = random ?? new System.Random(0x48495453);
            this.world = world;
            this.registry = registry;
            this.state = state;
            this.config = config;
            this.eventSink = eventSink;
            this.pillars = pillars;
            this.tickInterval = tickInterval;
        }

        //  탄마다 쏜 사람과 같은 팀인 몸을 표적에서 빼 호출한다 — 탄이 아군을 지나 뒤의 상대를 맞히게.
        //  Find는 탄 하나씩 불러도 결과 순서가 탄 목록 순서 그대로다.
        private List<(KnockbackShot shot, string victimId)> FindHits(long tick)
        {
            var shots = world.Shots.Shots;
            var hits = hitScratch;
            hits.Clear();
            capsuleHits.Clear();
            var single = singleShot;
            for (int i = 0; i < shots.Count; i++)
            {
                state.Team.TryGetValue(shots[i].ShooterId, out int shooterTeam);
                shotTargets.Clear();
                foreach (var target in targets)
                {
                    state.Team.TryGetValue(target.id, out int targetTeam);
                    if (!KnockbackTeams.SameTeam(shooterTeam, targetTeam)
                        && KnockbackHits.AlreadyHitByVolley(volleyHits, shots[i], target.id) == false)
                    {
                        shotTargets.Add(target);
                    }
                }
                single[0] = shots[i];
                float capsuleRadius = world.Capsules.Radius;
                hits.AddRange(KnockbackHits.Find(single, shotTargets, standingPillars, pillars.Radius, aliveCapsules, capsuleRadius, tick, config, tickInterval));
                //  캡슐이 몸보다 먼저 닿으면 그 캡슐이 깨지고, 위 Find는 그 몸을 맞힌 것으로 치지 않는다.
                KnockbackHits.FindCapsuleHits(single, shotTargets, standingPillars, pillars.Radius, aliveCapsules, capsuleRadius, tick, config, tickInterval, capsuleHitScratch);
                capsuleHits.AddRange(capsuleHitScratch);
            }
            return hits;
        }

        //  탄이 이번 틱 선분에서 몸의 원에 처음 닿은 자리.
        private Vector2 HitPoint(in KnockbackShot shot, Vector2 bodyPosition, long tick)
        {
            KnockbackHits.Segment(shot, tick, config, tickInterval, out var from, out var to);
            KnockbackHitTest.SegmentHitsCircle(from, to, bodyPosition, config.HitRadius + config.ShotRadiusOf(shot), out float t);
            return Vector2.Lerp(from, to, t);
        }

        //  몸이 아닌 곳에서 폭탄이 끝나는 자리: 이번 틱 선분이 서 있는 기둥에 닿는 자리, 아니면 사거리 끝.
        private bool TryFindBombEnd(in KnockbackShot shot, long tick, out Vector2 at)
        {
            KnockbackHits.Segment(shot, tick, config, tickInterval, out var from, out var to);
            float pillarReach = pillars.Radius + config.ShotRadiusOf(shot);
            float nearest = float.MaxValue;
            for (int p = 0; p < standingPillars.Count; p++)
            {
                if (KnockbackHitTest.SegmentHitsCircle(from, to, standingPillars[p], pillarReach, out float t) && t < nearest)
                {
                    nearest = t;
                }
            }
            if (nearest != float.MaxValue)
            {
                at = Vector2.Lerp(from, to, nearest);
                return true;
            }

            at = to;
            return shot.ReachedRangeEnd(tick, config.ShotSpeed, config.ShotRange, tickInterval);
        }

        //  터진 자리의 반경 안 상대를 밀고, 막타 크레딧과 그림용 사건을 남긴다. 직접 맞힌 몸도 여기서 한 번만 민다.
        private void Explode(in KnockbackShot shot, Vector2 center, long tick)
        {
            state.Team.TryGetValue(shot.ShooterId, out int shooterTeam);
            blastBodies.Clear();
            foreach (var target in targets)
            {
                state.Team.TryGetValue(target.id, out int team);
                blastBodies.Add((target.id, target.position, team));
            }

            foreach (var (id, direction) in KnockbackBlast.Resolve(center, shot.Direction, config.BlastRadius, blastBodies, shot.ShooterId, shooterTeam))
            {
                var victim = registry.Get(id);
                var body = victim.Get<KnockbackBody>();
                var velocity = victim.Get<GameFramework.World.Velocity>();
                if (body == null || velocity == null)
                {
                    continue;
                }
                if (KnockbackRules.TryShieldBlock(victim.Get<KnockbackGun>()))
                {
                    events.Add(new KnockbackShieldBlockEvent(id, shot.ShooterId, shot.FireTick, shot.Lane, direction));
                    continue;
                }
                KnockbackRules.ApplyHit(body, velocity, direction, tick, config, tickInterval);
                state.Credit.RecordShotHit(id, shot.ShooterId, tick);
                events.Add(new KnockbackHitEvent(shot.ShooterId, shot.FireTick, id, direction, shot.Lane));
                KnockbackSuperSystem.AddGauge(registry.Get(shot.ShooterId), config.SuperGainBomb);
                KnockbackSuperSystem.AddGauge(victim, config.SuperGainHurt);
            }

            BreakCapsulesWithin(center, config.BlastRadius, tick, shot.ShooterId);
            world.RemoveShot(shot.ShooterId, shot.FireTick, shot.Lane);
            events.Add(new KnockbackBlastEvent(shot.ShooterId, center, tick));
        }

        //  터진 자리 반경 안(캡슐 원이 걸치면 포함) 캡슐을 모두 깬다.
        private void BreakCapsulesWithin(Vector2 center, float radius, long tick, string shooterId)
        {
            float reach = radius + world.Capsules.Radius;
            for (int i = 0; i < aliveCapsules.Count; i++)
            {
                if ((aliveCapsules[i].position - center).sqrMagnitude <= reach * reach)
                {
                    state.BreakCapsule(aliveCapsules[i].id, tick, random, config, shooterId);
                }
            }
        }

        //  사람·기둥에 안 막히고 사거리 끝까지 간 보통 탄은 그 끝 칸에 금을 낸다. 폭탄은 거기서 터지므로 금이 없다.
        //  다 쓴 탄은 건너뛰어, 월드 정리가 늦어져도 같은 탄이 금을 두 번 내지 않는다.
        private void CrackFloorAtRangeEnd(long tick)
        {
            var floor = world.Floor;
            foreach (var shot in world.Shots.Shots)
            {
                if (shot.IsBomb || tick < shot.FireTick
                    || shot.IsSpent(tick, config.ShotSpeed, config.ShotRange, tickInterval)
                    || shot.ReachedRangeEnd(tick, config.ShotSpeed, config.ShotRange, tickInterval) == false)
                {
                    continue;
                }
                if (BlockedByPillar(shot, tick))
                {
                    continue;
                }

                var end = shot.PositionWithinRange(tick, config.ShotSpeed, config.ShotRange, tickInterval);
                int tile = floor.TileIndexAt(end.x, end.y);
                if (tile < 0 || floor.CollapseTickOf(tile) != KnockbackFloor.NoCollapse || floor.IsSolid(end.x, end.y, tick) == false)
                {
                    continue;
                }

                state.Cracks.TryGetValue(tile, out var crack);
                int cracks = crack.cracks + 1;
                long collapseTick = -1;
                if (cracks >= config.CrackHitsToCollapse)
                {
                    collapseTick = tick + config.CrackCollapseTicks;
                    floor.SetCollapseTick(tile, collapseTick);
                }
                state.Cracks[tile] = (cracks, collapseTick);
                state.MarkChanged();
            }
        }

        private bool HasVolleyShot(string shooterId, long fireTick)
        {
            foreach (var shot in world.Shots.Shots)
            {
                if (shot.FireTick == fireTick && shot.ShooterId == shooterId)
                {
                    return true;
                }
            }
            return false;
        }

        private bool BlockedByPillar(in KnockbackShot shot, long tick)
        {
            KnockbackHits.Segment(shot, tick, config, tickInterval, out var from, out var to);
            float reach = pillars.Radius + config.ShotRadiusOf(shot);
            for (int p = 0; p < standingPillars.Count; p++)
            {
                if (KnockbackHitTest.SegmentHitsCircle(from, to, standingPillars[p], reach, out _))
                {
                    return true;
                }
            }
            return false;
        }

        public void Tick(long tick, float deltaTime)
        {
            if (tick < world.GameplayStartTick || world.Shots.Shots.Count == 0)
            {
                volleyHits.Clear();
                return;
            }

            targets.Clear();
            foreach (var id in state.Players)
            {
                if (state.EliminatedTick.ContainsKey(id) || registry.TryGet(id, out var entity) == false)
                {
                    continue;
                }
                var t = entity.Get<GameFramework.World.Transform>();
                if (t == null || t.Position.Y < StandingMinY)
                {
                    continue;
                }
                targets.Add((id, new Vector2(t.Position.X, t.Position.Z)));
            }

            pillars.CollectStanding(tick, standingPillars);
            world.Capsules.CollectAlive(tick, aliveCapsules);
            var hits = FindHits(tick);

            events.Clear();
            //  터진 폭탄 탄은 여기 적어 두어 같은 틱에 두 번 터지지 않게 한다.
            exploded.Clear();

            //  몸보다 먼저 캡슐에 닿은 탄: 캡슐을 깨고 탄은 끝난다. 폭탄이면 닿은 자리에서 터진다(터짐이 반경 안 캡슐도 깬다).
            foreach (var (shot, capsuleId, point) in capsuleHits)
            {
                state.BreakCapsule(capsuleId, tick, random, config, shot.ShooterId);
                if (shot.IsBomb)
                {
                    Explode(shot, point, tick);
                    exploded.Add((shot.ShooterId, shot.FireTick));
                }
                else
                {
                    world.RemoveShot(shot.ShooterId, shot.FireTick, shot.Lane);
                }
            }
            foreach (var (shot, victimId) in hits)
            {
                if (shot.IsBomb)
                {
                    Vector2 victimPosition = default;
                    foreach (var target in targets)
                    {
                        if (target.id == victimId)
                        {
                            victimPosition = target.position;
                            break;
                        }
                    }
                    Explode(shot, HitPoint(shot, victimPosition, tick), tick);
                    exploded.Add((shot.ShooterId, shot.FireTick));
                    continue;
                }

                //  같은 틱에 같은 산탄의 두 갈래가 한 몸에 닿으면 앞 갈래만 민다 — 뒤 갈래는 지나간다.
                if (KnockbackHits.AlreadyHitByVolley(volleyHits, shot, victimId))
                {
                    continue;
                }
                var victim = registry.Get(victimId);
                var body = victim.Get<KnockbackBody>();
                var velocity = victim.Get<GameFramework.World.Velocity>();
                if (body == null || velocity == null)
                {
                    continue;
                }
                volleyHits.Add((shot.ShooterId, shot.FireTick, victimId));
                world.RemoveShot(shot.ShooterId, shot.FireTick, shot.Lane);
                if (KnockbackRules.TryShieldBlock(victim.Get<KnockbackGun>()))
                {
                    events.Add(new KnockbackShieldBlockEvent(victimId, shot.ShooterId, shot.FireTick, shot.Lane, shot.Direction));
                    continue;
                }
                KnockbackRules.ApplyHit(body, velocity, shot.Direction, tick, config, tickInterval, shot.Glove);
                state.Credit.RecordShotHit(victimId, shot.ShooterId, tick);
                events.Add(new KnockbackHitEvent(shot.ShooterId, shot.FireTick, victimId, shot.Direction, shot.Lane));
                KnockbackSuperSystem.AddGauge(registry.Get(shot.ShooterId), config.SuperGainHit);
                KnockbackSuperSystem.AddGauge(victim, config.SuperGainHurt);
            }

            //  몸을 못 맞힌 폭탄도 기둥에 막히거나 사거리 끝에 닿으면 그 자리에서 터진다.
            var bombs = bombScratch;
            bombs.Clear();
            foreach (var shot in world.Shots.Shots)
            {
                if (shot.IsBomb && tick >= shot.FireTick && exploded.Contains((shot.ShooterId, shot.FireTick)) == false)
                {
                    bombs.Add(shot);
                }
            }
            foreach (var shot in bombs)
            {
                if (TryFindBombEnd(shot, tick, out var at))
                {
                    Explode(shot, at, tick);
                }
            }

            if (config.CrackEnabled)
            {
                CrackFloorAtRangeEnd(tick);
            }

            if (volleyHits.Count > 0)
            {
                volleyHits.RemoveWhere(k => HasVolleyShot(k.shooterId, k.fireTick) == false);
            }

            if (events.Count == 0)
            {
                return;
            }

            state.MarkChanged();
            if (events.Count > 0)
            {
                eventSink.Emit(events);
            }
        }
    }
}
