using System.Collections.Generic;
using Vector2 = System.Numerics.Vector2;

namespace LOP
{
    /// <summary>
    /// 엘리베이터 판 진행(서버 End 페이즈). 모두 걷고 난 뒤: 시작 틱이 되면 판을 열고,
    /// 이번 틱에 들기 입력(Grab)이 있는 몸마다 짐을 들거나 놓게 하고, 판 엔진을 한 틱 굴린다.
    /// 정원 초과로 튕겨 나온 몸은 순간 이동시킨다 — TeleportCount가 올라 클라가 녹이지 않고 바로 옮긴다.
    /// </summary>
    public sealed class ElevatorMatchSystem : GameFramework.Runner.ITickSystem
    {
        private readonly LOP.Elevator.ElevatorMatch match;
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly GameFramework.World.IWorld world;
        private readonly ElevatorRunClock clock;
        private readonly List<LOP.Elevator.ElevatorEjection> ejections = new List<LOP.Elevator.ElevatorEjection>();
        private readonly System.Func<string, Vector2> bodyXz;
        private bool started;

        /// <summary>판 도중 나가 있는 사람. 판 엔진이 그 사람의 짐을 내려놓고 칸 정원에서 뺀다. 시험 등에서 없으면 아무도 안 나간 것으로 본다.</summary>
        [VContainer.Inject] public PlayerPresence Presence { get; set; }

        public ElevatorMatchSystem(LOP.Elevator.ElevatorMatch match, GameFramework.World.EntityRegistry registry,
                                   GameFramework.World.IWorld world, ElevatorRunClock clock)
        {
            this.match = match;
            this.registry = registry;
            this.world = world;
            this.clock = clock;
            bodyXz = BodyXz;
        }

        private Vector2 BodyXz(string id)
        {
            var transform = registry.Get(id)?.Get<GameFramework.World.Transform>();
            return transform == null ? Vector2.Zero : new Vector2(transform.Position.X, transform.Position.Z);
        }

        public void Tick(long tick, float deltaTime)
        {
            clock.LastTick = tick;
            if (!started)
            {
                if (tick < world.GameplayStartTick) return;
                started = true;
                //  문은 월드가 world.GameplayStartTick으로 여닫는다 — 판 엔진도 같은 값으로 시작해야 닫힘 판정이 문과 맞는다.
                match.Start(world.GameplayStartTick);
                (world as ElevatorWorld)?.CheckStart(match);
            }

            foreach (var id in match.State.PlayerOrder)
            {
                if (registry.TryGet(id, out var entity) == false) continue;
                //  봇(명단 밖)은 IsAbsent가 늘 false라 늘 활성이다.
                string userId = entity.Get<GameFramework.World.Ownership>()?.OwnerId;
                match.SetActive(id, Presence == null || userId == null || !Presence.IsAbsent(userId));
                var input = entity.Get<InputBuffer>()?.Current;
                if (input == null || input.Grab == false) continue;
                match.TryGrab(id, BodyXz(id), tick);
            }

            ejections.Clear();
            match.Tick(tick, bodyXz, ejections);
            foreach (var ejection in ejections)
            {
                if (registry.TryGet(ejection.EntityId, out var entity) == false) continue;
                var transform = entity.Get<GameFramework.World.Transform>();
                if (transform == null) continue;
                GameFramework.World.EntityMotionExtensions.Teleport(entity,
                    new UnityEngine.Vector3(ejection.To.X, transform.Position.Y, ejection.To.Y));
                if (entity.Has<GameFramework.World.Velocity>())
                {
                    GameFramework.World.EntityMotionExtensions.SetVelocity(entity, UnityEngine.Vector3.zero);
                }
            }

            if (clock.OverSinceTick < 0 && match.State.Phase == LOP.Elevator.ElevatorPhase.Over)
            {
                clock.OverSinceTick = tick;
            }
        }
    }
}
