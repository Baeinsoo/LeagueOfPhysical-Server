using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 필살기 "내 주변 밀어내기"(서버 End 페이즈). 게이지가 가득 찬 몸이 서서 필살기 입력을 보내면 게이지를 비우고
    /// 0.3초 들었다가, 그 순간 몸 자리를 중심으로 반경 안 상대를 밀고 캡슐을 깬다.
    /// 든 사이에 쓴 사람이 날려지거나 떨어지면 터지지 않고 취소된다(게이지는 안 돌려준다).
    /// 맞음 판정(HitSystem)·떨어짐(FallSystem) 뒤에 돈다 — 그 틱에 날려졌거나 떨어지기 시작했으면 같은 틱에 바로 취소하려고.
    /// 필살기로 날린 것은 게이지를 올리지 않는다(맞은 쪽도).
    /// </summary>
    public sealed class KnockbackSuperSystem : GameFramework.Runner.ITickSystem
    {
        //  이보다 낮으면 바닥 밖으로 빠져 떨어지는 중이다.
        private const float StandingMinY = -0.05f;

        private sealed class Pending
        {
            public string UserId;
            public long StartTick;
            public long SlamTick;
        }

        private readonly KnockbackWorld world;
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly KnockbackMatchState state;
        private readonly KnockbackConfig config;
        private readonly GameFramework.World.IEventSink eventSink;
        private readonly System.Random random;
        private readonly float tickInterval;

        private readonly List<Pending> pending = new List<Pending>();
        private readonly List<(string id, Vector2 position, int team)> bodies = new List<(string, Vector2, int)>();
        private readonly List<(int id, Vector2 position)> aliveCapsules = new List<(int, Vector2)>();
        private readonly List<GameFramework.World.WorldEvent> events = new List<GameFramework.World.WorldEvent>();

        public KnockbackSuperSystem(KnockbackWorld world, GameFramework.World.EntityRegistry registry,
                                    KnockbackMatchState state, KnockbackConfig config,
                                    GameFramework.World.IEventSink eventSink, System.Random random = null,
                                    float tickInterval = 0.02f)
        {
            this.world = world;
            this.registry = registry;
            this.state = state;
            this.config = config;
            this.eventSink = eventSink;
            this.random = random ?? new System.Random(0x53555052);
            this.tickInterval = tickInterval;
        }

        /// <summary>게이지를 올린다(100에서 멈춤). 스탯 컴포넌트가 없는 몸(아이템 없는 맵)이나 null이면 아무것도 안 한다.</summary>
        public static void AddGauge(GameFramework.World.Entity entity, int amount)
        {
            var loadout = entity?.Get<KnockbackLoadout>();
            if (loadout == null || amount <= 0)
            {
                return;
            }
            loadout.SuperGauge = System.Math.Min(KnockbackLoadout.MaxSuperGauge, loadout.SuperGauge + amount);
        }

        public void Tick(long tick, float deltaTime)
        {
            if (tick < world.GameplayStartTick)
            {
                return;
            }
            events.Clear();

            ResolvePending(tick);
            StartNew(tick);

            if (events.Count > 0)
            {
                state.MarkChanged();
                eventSink.Emit(events);
            }
        }

        private static bool IsStanding(GameFramework.World.Entity entity, long tick)
        {
            var transform = entity.Get<GameFramework.World.Transform>();
            var body = entity.Get<KnockbackBody>();
            if (transform == null || body == null || transform.Position.Y < StandingMinY || tick < body.KnockbackEndTick)
            {
                return false;
            }
            var ground = entity.Get<GameFramework.World.GroundState>();
            return ground == null || ground.IsGrounded;
        }

        private Vector2 PositionOf(GameFramework.World.Entity entity)
        {
            var p = entity.Get<GameFramework.World.Transform>().Position;
            return new Vector2(p.X, p.Z);
        }

        private bool CanUse(string id, long tick, out GameFramework.World.Entity entity)
        {
            entity = null;
            return state.EliminatedTick.ContainsKey(id) == false
                && registry.TryGet(id, out entity)
                && IsStanding(entity, tick);
        }

        //  든 시간이 끝난 것은 터뜨리고, 쓴 사람이 날려졌거나 떨어지거나 탈락한 것은 취소한다.
        //  취소 판정을 모두 먼저 끝낸 뒤 터뜨린다 — 같은 틱에 서로 터뜨리면 둘 다 터져야 하고, 앞 순서가 뒤를 끊으면 안 된다.
        private void ResolvePending(long tick)
        {
            if (pending.Count == 0)
            {
                return;
            }
            var slams = new List<Pending>();
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var p = pending[i];
                if (CanUse(p.UserId, tick, out var entity) == false)
                {
                    var at = entity != null && entity.Get<GameFramework.World.Transform>() != null ? PositionOf(entity) : Vector2.zero;
                    events.Add(new KnockbackSuperEvent(p.UserId, p.StartTick, p.SlamTick, at, true));
                    pending.RemoveAt(i);
                }
                else if (tick >= p.SlamTick)
                {
                    slams.Add(p);
                    pending.RemoveAt(i);
                }
            }
            slams.Sort((a, b) => string.CompareOrdinal(a.UserId, b.UserId));

            if (slams.Count == 0)
            {
                return;
            }
            CollectBodies();
            world.Capsules.CollectAlive(tick, aliveCapsules);
            var centers = new List<(Pending p, Vector2 center)>();
            foreach (var p in slams)
            {
                centers.Add((p, PositionOf(registry.Get(p.UserId))));
            }
            foreach (var (p, center) in centers)
            {
                Slam(p, center, tick);
            }
        }

        private void CollectBodies()
        {
            bodies.Clear();
            foreach (var id in state.Players)
            {
                if (state.EliminatedTick.ContainsKey(id) || registry.TryGet(id, out var entity) == false)
                {
                    continue;
                }
                var transform = entity.Get<GameFramework.World.Transform>();
                if (transform == null || transform.Position.Y < StandingMinY)
                {
                    continue;
                }
                state.Team.TryGetValue(id, out int team);
                bodies.Add((id, new Vector2(transform.Position.X, transform.Position.Z), team));
            }
        }

        private void Slam(Pending p, Vector2 center, long tick)
        {
            state.Team.TryGetValue(p.UserId, out int team);
            foreach (var (id, direction) in KnockbackBlast.Resolve(center, Vector2.right, config.SuperRadius, bodies, p.UserId, team))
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
                    events.Add(new KnockbackShieldBlockEvent(id, p.UserId, p.StartTick, 0, direction, super: true));
                    continue;
                }
                KnockbackRules.ApplyHit(body, velocity, direction, tick, config, tickInterval);
                var v = velocity.Linear;
                velocity.Linear = new System.Numerics.Vector3(v.X * config.SuperSpeedScale, v.Y, v.Z * config.SuperSpeedScale);
                state.Credit.RecordShotHit(id, p.UserId, tick);
            }

            float reach = config.SuperRadius + world.Capsules.Radius;
            foreach (var capsule in aliveCapsules)
            {
                if ((capsule.position - center).sqrMagnitude <= reach * reach)
                {
                    state.BreakCapsule(capsule.id, tick, random, config, p.UserId);
                }
            }
            events.Add(new KnockbackSuperEvent(p.UserId, p.StartTick, p.SlamTick, center, false));
        }

        private void StartNew(long tick)
        {
            foreach (var id in state.Players)
            {
                if (CanUse(id, tick, out var entity) == false)
                {
                    continue;
                }
                var loadout = entity.Get<KnockbackLoadout>();
                var buffer = entity.Get<InputBuffer>();
                //  입력을 못 받아 앞 입력으로 메운 틱엔 누른 것으로 치지 않는다.
                if (loadout == null || buffer?.Current == null || buffer.Current.Super == false || buffer.PredictedTicks != 0
                    || loadout.SuperGauge < KnockbackLoadout.MaxSuperGauge || pending.Exists(p => p.UserId == id))
                {
                    continue;
                }

                loadout.SuperGauge = 0;
                var entry = new Pending { UserId = id, StartTick = tick, SlamTick = tick + config.SuperWindupTicks };
                pending.Add(entry);
                events.Add(new KnockbackSuperEvent(id, entry.StartTick, entry.SlamTick, PositionOf(entity), false));
            }
        }
    }
}
