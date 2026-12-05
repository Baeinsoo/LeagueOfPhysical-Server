using LOP.TriGrab.Brick;

namespace LOP
{
    /// <summary>
    /// 벽 허물기 판 진행(서버 End 페이즈). 시작 틱이 되면 판을 열고, 이번 틱에 쏘기 입력(Fire)이 있는 몸마다
    /// 쓸기를 적용하고, 판 엔진을 한 틱 굴린다. 입력의 AimYaw(방향*90도)가 쓸기 방향이다.
    /// 이번 틱에 늦게 닿아 버려진 쓸기도 <see cref="BrickConfig.LateSwipeTicks"/> 안이면 받아 주되,
    /// 쓴 틱이 아니라 서버가 지금 처리하는 틱으로 적용한다(이미 방송한 완주·순위를 소급해 바꾸지 않는다).
    /// </summary>
    public sealed class BrickWallMatchSystem : GameFramework.Runner.ITickSystem
    {
        private readonly BrickMatch match;
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly GameFramework.World.IWorld world;
        private readonly BrickWallRunClock clock;
        private bool started;
        //  선수별로 이미 받은 가장 최근 쓴 틱. 재전송으로 같은 늦은 쓸기가 여러 서버 틱에 실려도 한 번만 적용한다.
        private readonly System.Collections.Generic.Dictionary<string, long> lastSwipeTick =
            new System.Collections.Generic.Dictionary<string, long>();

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
                if (tick < BrickConfig.MatchStartTick(world.GameplayStartTick)) return;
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

                //  늦게 닿아 버려진 쓸기(클라가 잠깐 멈춘 경우 등). 너무 늦은 것은 버린다. 받은 것은 도착한 지금 틱으로
                //  적용한다 — 쓴 틱으로 소급하면 이미 방송한 완주·순위가 뒤집히고, 클라가 쓴 틱을 과거로 찍어 이득을 본다.
                lastSwipeTick.TryGetValue(player.EntityId, out long last);
                if (!lastSwipeTick.ContainsKey(player.EntityId)) last = long.MinValue;
                foreach (var late in buffer.LateCommands)
                {
                    if (late.Value.Fire == false) continue;
                    if (tick - late.Key > BrickConfig.LateSwipeTicks || late.Key < match.StartTick) continue;
                    if (late.Key <= last) continue;
                    last = late.Key;
                    match.TrySwipe(player.EntityId, BrickWallSeats.DirFromYaw(late.Value.AimYaw), tick);
                }

                var input = buffer.Current;
                if (input != null && input.Fire)
                {
                    last = tick;
                    match.TrySwipe(player.EntityId, BrickWallSeats.DirFromYaw(input.AimYaw), tick);
                }
                lastSwipeTick[player.EntityId] = last;
            }

            match.Tick(tick);
            if (clock.OverSinceTick < 0 && match.Phase == BrickPhase.Over)
            {
                clock.OverSinceTick = tick;
            }
        }
    }
}
