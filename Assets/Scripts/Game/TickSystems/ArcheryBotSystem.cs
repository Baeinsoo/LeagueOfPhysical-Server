using System.Collections.Generic;
using GameFramework;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 절벽 양궁 시험용 봇의 손(서버 Begin 페이즈). 사람 입력과 같은 길로 이번 틱 입력을 넣으므로
    /// 봇도 사람과 똑같이 당기고 쏜다. 얼마나 빗나갈지는 봇마다 다르고, 판 씨앗에서 뽑아 다시 돌리면 같은 판이 나온다.
    /// </summary>
    public sealed class ArcheryBotSystem : GameFramework.Runner.ITickSystem
    {
        private readonly ArcheryWorld world;
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly ArcheryCourse course;
        private readonly InputBufferSystem inputBufferSystem;
        private readonly ulong seed;
        private readonly float tickInterval;
        private readonly Dictionary<string, Plan> plans = new Dictionary<string, Plan>();
        private readonly List<ArcheryTarget> targets = new List<ArcheryTarget>();

        private sealed class Plan
        {
            public long Sequence;
            public int Round = -1;
            public int Arrow;
            public long DrawTick;
            public long ReleaseTick;
            public Vector2 Miss;   // 과녁 반지름을 1로 본 빗나감
        }

        public ArcheryBotSystem(ArcheryWorld world, GameFramework.World.EntityRegistry registry, ArcheryCourse course,
                                InputBufferSystem inputBufferSystem, ulong seed, float tickInterval)
        {
            this.world = world;
            this.registry = registry;
            this.course = course;
            this.inputBufferSystem = inputBufferSystem;
            this.seed = seed;
            this.tickInterval = tickInterval;
        }

        public void Tick(long tick, float deltaTime)
        {
            if (course.IsShootOff == false)
            {
                return;
            }
            int round = course.IndexAt(tick, world.GameplayStartTick);
            bool playing = round >= 0 && round < course.StepCount;
            if (playing)
            {
                course.Fill(targets, round, world.GameplayStartTick);
            }

            foreach (var entity in registry.All)
            {
                string userId = entity.Get<GameFramework.World.Ownership>()?.OwnerId;
                if (MountedArcheryBots.IsBot(userId) == false || entity.Has<InputBuffer>() == false)
                {
                    continue;
                }
                if (plans.TryGetValue(entity.Id, out var plan) == false)
                {
                    plans[entity.Id] = plan = new Plan();
                }
                if (playing && plan.Round != round)
                {
                    Decide(plan, userId, round, 0, course.RoundStartTick(round, world.GameplayStartTick));
                }
                else if (playing && tick > plan.ReleaseTick && plan.Arrow + 1 < course.ArrowsPerStand)
                {
                    Decide(plan, userId, round, plan.Arrow + 1, plan.ReleaseTick);
                }

                var command = new InputCommand { SequenceNumber = ++plan.Sequence };
                int face = course.IsSetLanes ? entity.Get<ArcheryStance>()?.Seat ?? -1 : 0;
                if (playing && face >= 0 && face < targets.Count)
                {
                    Vector3 eye = entity.Get<GameFramework.World.Transform>().Position.ToUnity()
                                + new Vector3(0f, ArcheryAimSystem.EyeHeight, 0f);
                    (command.AimYaw, command.AimPitch) = AimAt(targets[face], eye, plan.Miss, tick);
                    command.Drawing = tick >= plan.DrawTick && tick < plan.ReleaseTick;
                    command.DrawRatio = command.Drawing ? 1f : 0f;
                    command.Release = tick == plan.ReleaseTick;
                }
                inputBufferSystem.Enqueue(entity.Get<InputBuffer>(), tick, command);
            }
        }

        private void Decide(Plan plan, string userId, int round, int arrow, long from)
        {
            var rng = new GameFramework.Rng.DeterministicRandom(GameFramework.Rng.Hashing.Combine(
                GameFramework.Rng.Hashing.Combine(seed, GameFramework.Rng.Hashing.Fnv1a64(userId)), (ulong)(round + arrow * 1000)));
            plan.Round = round;
            plan.Arrow = arrow;
            plan.DrawTick = from + rng.Range(20, 70);
            //  쏘기 좋은 순간(1.2~2.2초) 언저리에서 놓는다.
            plan.ReleaseTick = plan.DrawTick + rng.Range(55, 105);

            //  봇마다 솜씨가 다르다 — 과녁 반지름의 18~34%쯤 흩어진다. 네 값을 더해 가운데로 모이게 한다.
            float spread = Mathf.Lerp(0.18f, 0.34f, GameFramework.Rng.Hashing.Fnv1a64(userId) % 100 / 100f);
            plan.Miss = new Vector2(Bell(ref rng), Bell(ref rng)) * spread;
        }

        private static float Bell(ref GameFramework.Rng.DeterministicRandom rng)
        {
            float sum = 0f;
            for (int i = 0; i < 4; i++) { sum += rng.Range(-1f, 1f); }
            return sum * 0.87f;
        }

        //  화살이 닿을 때 과녁이 있을 자리를 겨눈다. 떨어지는 만큼은 월드가 알아서 위로 쏴 준다.
        private (float yaw, float pitch) AimAt(in ArcheryTarget target, Vector3 eye, Vector2 miss, long tick)
        {
            float speed = course.ArrowMaxSpeed;
            float flight = (target.Origin - eye).magnitude / speed;
            Vector3 at = ArcheryTargetMotion.PositionAt(target, tick + flight / tickInterval, tickInterval);
            Vector3 right = ArcheryTargetMotion.ShooterRightAxis(target.Facing);
            at += (right * miss.x + Vector3.up * miss.y) * target.Radius;

            Vector3 d = (at - eye).normalized;
            return (Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, Mathf.Asin(d.y) * Mathf.Rad2Deg);
        }
    }
}
