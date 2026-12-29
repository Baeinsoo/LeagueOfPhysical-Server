using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 캡슐과 떨어진 아이템(서버 End 페이즈, 아이템 맵만). 빈 바닥에서 시작해 첫 묶음과 물결을 하늘에서 떨어뜨린다.
    /// 착지 틱을 예고 시간만큼 먼저 장부에 넣어, 모두가 떨어지기 전에 자리를 안다.
    /// 안 깬 캡슐은 착지 뒤 정해진 시간이 지나면 사라진다(바닥에 쌓이지 않게).
    /// 아이템은 서 있는 가장 가까운 몸이 줍고, 12초가 지나거나 그 자리 칸이 무너지면 사라진다.
    /// 캡슐을 깨는 것은 탄 판정(KnockbackMatchState.BreakCapsule)이다.
    /// </summary>
    public sealed class KnockbackCapsuleSystem : GameFramework.Runner.ITickSystem
    {
        //  이보다 낮으면 바닥 밖으로 빠져 떨어지는 중이다.
        private const float StandingMinY = -0.05f;
        private const int PickTries = 20;
        //  원 경계에서 이만큼 안쪽에 둔다 — 캡슐을 깨러 가다 떨어지지 않게.
        private const float EdgeInset = 1.5f;
        private const float PillarClearance = 2f;
        private const float CapsuleClearance = 1.6f;
        //  첫 묶음은 출발 자리 조금 안쪽에 방향마다 하나씩 둔다(출발 반지름 배수, 각도 흔들림).
        private const float StarterNearScale = 0.67f;
        private const float StarterFarScale = 0.86f;
        private const float StarterJitterDegrees = 12f;

        private readonly KnockbackMatchState state;
        private readonly KnockbackConfig config;
        private readonly KnockbackWorld world;
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly System.Random random;
        private readonly KnockbackPillars pillars;
        private readonly List<Vector2> standingPillars = new List<Vector2>();

        private bool starterPlaced;
        private int wavesDone;

        public KnockbackCapsuleSystem(KnockbackMatchState state, KnockbackConfig config, KnockbackWorld world,
                                      GameFramework.World.EntityRegistry registry, System.Random random,
                                      KnockbackPillars pillars = null)
        {
            this.state = state;
            this.config = config;
            this.world = world;
            this.registry = registry;
            this.random = random;
            this.pillars = pillars;
        }

        public void Tick(long tick, float deltaTime)
        {
            if (config.ItemsEnabled == false)
            {
                return;
            }
            long start = world.GameplayStartTick;
            if (start == long.MaxValue || tick < start)
            {
                return;
            }

            PlaceStarters(tick, start);
            PlaceWaves(tick, start);
            TryPickUp(tick);
            RemoveGone(tick);
        }

        private void PlaceStarters(long tick, long start)
        {
            long landTick = start + config.CapsuleStartTicks;
            if (starterPlaced || tick < landTick - config.CapsuleDropWarnTicks)
            {
                return;
            }
            starterPlaced = true;
            CollectPillars(landTick);
            float rotation = pillars?.RotationDegrees ?? 0f;
            for (int i = 0; i < config.CapsuleStartCount; i++)
            {
                for (int attempt = 0; attempt < PickTries; attempt++)
                {
                    float scale = Mathf.Lerp(StarterNearScale, StarterFarScale, (float)random.NextDouble());
                    float jitter = Mathf.Lerp(-StarterJitterDegrees, StarterJitterDegrees, (float)random.NextDouble());
                    var p = KnockbackSpawn.Position(i, config.CapsuleStartCount, config.SpawnRadius * scale, rotation + jitter);
                    if (TryAdd(new Vector2(p.x, p.z), tick, landTick, starter: true))
                    {
                        break;
                    }
                }
            }
        }

        private void CollectPillars(long tick)
        {
            standingPillars.Clear();
            pillars?.CollectStanding(tick, standingPillars);
        }

        private void PlaceWaves(long tick, long start)
        {
            while (true)
            {
                long waveTick = start + config.CapsuleWaveFirstTicks + (long)wavesDone * config.CapsuleWaveIntervalTicks;
                if (waveTick > start + config.CapsuleWaveLastTicks || tick < waveTick - config.CapsuleDropWarnTicks)
                {
                    return;
                }
                wavesDone++;
                CollectPillars(waveTick);
                for (int i = 0; i < config.CapsuleWaveCount; i++)
                {
                    TryPlaceInCircle(tick, waveTick);
                }
            }
        }

        private void TryPlaceInCircle(long tick, long landTick)
        {
            //  다음 원이 공개돼 있으면 그 안에 둔다 — 곧 사라질 자리에 세우지 않는다.
            Vector2 center = Vector2.zero;
            float radius = world.Floor.ZoneStartRadius;
            if (state.ZoneStages.Count > 0)
            {
                var latest = state.ZoneStages[state.ZoneStages.Count - 1];
                center = latest.toCenter;
                radius = latest.toRadius;
            }
            float reach = radius - EdgeInset;
            if (reach <= 0f)
            {
                return;
            }
            for (int i = 0; i < PickTries; i++)
            {
                //  거리에 제곱근을 써서 면적으로 고르게 퍼뜨린다.
                float distance = reach * Mathf.Sqrt((float)random.NextDouble());
                float angle = (float)random.NextDouble() * Mathf.PI * 2f;
                var point = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
                if (TryAdd(point, tick, landTick, starter: false))
                {
                    return;
                }
            }
        }

        private bool TryAdd(Vector2 point, long tick, long landTick, bool starter)
        {
            if (CanPlace(point, landTick) == false)
            {
                return false;
            }
            //  End 페이즈에 놓으니 이번 틱은 이미 지났다 — 아무리 일러도 다음 틱부터 있다.
            long spawnTick = System.Math.Max(landTick, tick + 1);
            state.AddCapsule(point, spawnTick, starter, config.CapsuleExpireTick(spawnTick));
            return true;
        }

        private bool CanPlace(Vector2 point, long landTick)
        {
            if (world.Floor.IsSolid(point.x, point.y, landTick) == false || WillCollapse(point))
            {
                return false;
            }
            float pillarSqr = PillarClearance * PillarClearance;
            foreach (var pillar in standingPillars)
            {
                if ((pillar - point).sqrMagnitude < pillarSqr) return false;
            }
            float capsuleSqr = CapsuleClearance * CapsuleClearance;
            foreach (var capsule in state.Capsules)
            {
                if (capsule.BrokenTick == KnockbackCapsules.Unbroken && landTick < capsule.ExpireTick && (capsule.Position - point).sqrMagnitude < capsuleSqr) return false;
            }
            return true;
        }

        //  무너지기로 정해진 칸에는 놓지 않는다.
        private bool WillCollapse(Vector2 point)
        {
            int tile = world.Floor.TileIndexAt(point.x, point.y);
            return tile >= 0 && world.Floor.CollapseTickOf(tile) != KnockbackFloor.NoCollapse;
        }

        private void TryPickUp(long tick)
        {
            float reachSqr = config.ItemPickupRadius * config.ItemPickupRadius;
            //  줍는 중 목록이 바뀌므로 복사본으로 돈다.
            var snapshot = new List<KnockbackDroppedItem>(state.Items);
            foreach (var item in snapshot)
            {
                if (tick < item.DropTick || tick >= item.ExpireTick)
                {
                    continue;
                }
                string best = null;
                float bestSqr = float.MaxValue;
                foreach (var id in state.Players)
                {
                    if (state.EliminatedTick.ContainsKey(id) || registry.TryGet(id, out var entity) == false)
                    {
                        continue;
                    }
                    var transform = entity.Get<GameFramework.World.Transform>();
                    var body = entity.Get<KnockbackBody>();
                    var gun = entity.Get<KnockbackGun>();
                    var loadout = entity.Get<KnockbackLoadout>();
                    if (transform == null || body == null || gun == null || loadout == null || transform.Position.Y < StandingMinY)
                    {
                        continue;
                    }
                    //  날아가는 중엔 못 줍는다. 장착 못 하는 아이템도 줍는다(게이지로 바뀐다).
                    if (tick < body.KnockbackEndTick)
                    {
                        continue;
                    }
                    float sqr = (new Vector2(transform.Position.X, transform.Position.Z) - item.Position).sqrMagnitude;
                    //  거리가 같으면 id가 앞선 쪽이 가진다.
                    if (sqr > reachSqr || sqr > bestSqr || (sqr == bestSqr && string.CompareOrdinal(id, best) >= 0))
                    {
                        continue;
                    }
                    best = id;
                    bestSqr = sqr;
                }
                if (best == null)
                {
                    continue;
                }
                var taker = registry.Get(best);
                var takerLoadout = taker.Get<KnockbackLoadout>();
                int gaugeBefore = takerLoadout.SuperGauge;
                var result = KnockbackItemRoll.Take(takerLoadout, taker.Get<KnockbackGun>(), item.Kind, config);
                state.TakeItem(item.Id, best, result == KnockbackTakeResult.ToGauge, takerLoadout.SuperGauge - gaugeBefore);
                //  몸의 상태가 바뀌었으니 방송 판본은 TakeItem이 이미 올렸다.
            }
        }

        private void RemoveGone(long tick)
        {
            var snapshot = new List<KnockbackDroppedItem>(state.Items);
            foreach (var item in snapshot)
            {
                if (tick >= item.ExpireTick || world.Floor.IsSolid(item.Position.x, item.Position.y, tick) == false)
                {
                    state.RemoveItem(item.Id);
                }
            }
        }
    }
}
