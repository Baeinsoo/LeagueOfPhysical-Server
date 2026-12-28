using LOP.TriGrab.Brick;

namespace LOP
{
    /// <summary>
    /// 장독 와장창 판 진행(서버 End 페이즈). 시작 틱이 되면 판을 열고, 이번 틱에 쏘기 입력(Fire)이 있는 몸마다
    /// 한 번 치고, 판 엔진을 한 틱 굴린다. 입력의 AimYaw에 왼쪽·오른쪽과 무슨 문제를 보고 쳤는지가 함께 실린다(<see cref="BrickAim"/>).
    /// 늦게 닿은 입력도 <see cref="BrickConfig.LateSwipeTicks"/> 안이면 받는다. 콤보·기절은 누른 틱으로 재고
    /// 완주는 도착한 틱으로 적는다(이미 알린 순위를 뒤집지 않는다).
    /// </summary>
    public sealed class BrickWallMatchSystem : GameFramework.Runner.ITickSystem
    {
        private readonly BrickMatch match;
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly GameFramework.World.IWorld world;
        private readonly BrickWallRunClock clock;
        private bool started;
        //  선수별로 이미 받은 가장 최근 쓴 틱. 재전송으로 같은 늦은 입력이 여러 서버 틱에 실려도 한 번만 적용한다.
        private readonly System.Collections.Generic.Dictionary<string, long> lastStrikeTick =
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

                //  늦게 닿은 입력(클라가 잠깐 멈춘 경우 등). 너무 늦은 것은 버리고 상태를 곧장 다시 알린다(내 화면은 이미
                //  깨뜨렸다). 이미 받은 것보다 뒤의 틱만 받는다. 누른 틱을 속여도 이득은 LateSwipeTicks(0.2초)까지다.
                lastStrikeTick.TryGetValue(player.EntityId, out long last);
                if (!lastStrikeTick.ContainsKey(player.EntityId)) last = long.MinValue;
                foreach (var late in buffer.LateCommands)
                {
                    if (late.Value.Fire == false) continue;
                    if (late.Key < match.StartTick || late.Key <= last) continue;
                    last = late.Key;
                    if (tick - late.Key > BrickConfig.LateSwipeTicks) match.Announce();
                    else Strike(player, late.Value.AimYaw, late.Key, tick);
                }

                var input = buffer.Current;
                if (input != null && input.Fire)
                {
                    last = tick;
                    Strike(player, input.AimYaw, tick, tick);
                }
                lastStrikeTick[player.EntityId] = last;
            }

            match.Tick(tick);
            if (clock.OverSinceTick < 0 && match.Phase == BrickPhase.Over)
            {
                clock.OverSinceTick = tick;
            }
        }

        private void Strike(BrickPlayer player, float yaw, long pressed, long arrived) =>
            match.TryStrike(player.EntityId, BrickAim.DirOf(yaw), pressed, arrived, BrickAim.QuestionOf(yaw));
    }
}
