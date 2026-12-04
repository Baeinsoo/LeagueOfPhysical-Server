using LOP.TriGrab.Brick;

namespace LOP
{
    /// <summary>
    /// 벽 허물기 판 진행(서버 End 페이즈). 시작 틱이 되면 판을 열고, 이번 틱에 쏘기 입력(Fire)이 있는 몸마다
    /// 쓸기를 적용하고, 판 엔진을 한 틱 굴린다. 입력의 AimYaw(방향*90도)가 쓸기 방향이다.
    /// 이번 틱에 늦게 닿아 버려진 쓸기도 <see cref="BrickConfig.LateSwipeTicks"/> 안이면 쓴 틱으로 받아 준다.
    /// </summary>
    public sealed class BrickWallMatchSystem : GameFramework.Runner.ITickSystem
    {
        private readonly BrickMatch match;
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly GameFramework.World.IWorld world;
        private readonly BrickWallRunClock clock;
        private bool started;

        [VContainer.Inject] public PlayerPresence Presence { get; set; }

        public BrickWallMatchSystem(BrickMatch match, GameFramework.World.EntityRegistry registry,
                                    GameFramework.World.IWorld world, BrickWallRunClock clock)
        {
            this.match = match;
            this.registry = registry;
            this.world = world;
            this.clock = clock;
        }

        public void Tick(long tick, float deltaTime)
        {
            clock.LastTick = tick;
            if (!started)
            {
                if (tick < world.GameplayStartTick) return;
                started = true;
                match.Start(tick);
            }

            foreach (var player in match.Players)
            {
                if (registry.TryGet(player.EntityId, out var entity) == false) continue;
                //  봇(명단 밖)은 IsAbsent가 늘 false라 늘 활성이다.
                string userId = entity.Get<GameFramework.World.Ownership>()?.OwnerId;
                match.SetActive(player.EntityId, Presence == null || userId == null || !Presence.IsAbsent(userId));
                var buffer = entity.Get<InputBuffer>();
                if (buffer == null) continue;
                player.InputTick = buffer.LastSeenTick;

                //  늦게 닿아 버려진 쓸기(클라가 잠깐 멈춘 경우 등). 클라는 이미 그려 놓았으므로 짧게 늦은 것은
                //  쓴 틱 그대로 판정한다 — 기절 끝 틱·순위가 클라 예측과 같아진다. 너무 늦은 것은 버린다.
                foreach (var late in buffer.LateCommands)
                {
                    if (late.Value.Fire == false) continue;
                    if (tick - late.Key > BrickConfig.LateSwipeTicks || late.Key < match.StartTick) continue;
                    match.TrySwipe(player.EntityId, BrickWallSeats.DirFromYaw(late.Value.AimYaw), late.Key);
                }

                var input = buffer.Current;
                if (input == null || input.Fire == false) continue;
                match.TrySwipe(player.EntityId, BrickWallSeats.DirFromYaw(input.AimYaw), tick);
            }

            match.Tick(tick);
            if (clock.OverSinceTick < 0 && match.Phase == BrickPhase.Over)
            {
                clock.OverSinceTick = tick;
            }
        }
    }
}
