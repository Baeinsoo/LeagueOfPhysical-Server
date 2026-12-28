namespace LOP
{
    /// <summary>
    /// 장독 와장창에서는 모두 제자리다 — 모든 몸의 이동 입력을 서버에서 0으로 만든다(서버 Begin 페이즈).
    /// 입력 확정(ServerInputSystem)보다 앞이라 버퍼의 이번 틱 커맨드를 고쳐 둔다. 쏘기(Fire)·시퀀스 번호는 그대로.
    /// </summary>
    public sealed class BrickWallMoveGateSystem : GameFramework.Runner.ITickSystem
    {
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly LOP.TriGrab.Brick.BrickMatch match;

        public BrickWallMoveGateSystem(GameFramework.World.EntityRegistry registry, LOP.TriGrab.Brick.BrickMatch match)
        {
            this.registry = registry;
            this.match = match;
        }

        public void Tick(long tick, float deltaTime)
        {
            foreach (var player in match.Players)
            {
                if (registry.TryGet(player.EntityId, out var entity) == false) continue;
                var buffer = entity.Get<InputBuffer>();
                if (buffer == null) continue;
                if (buffer.Commands.TryGetValue(tick, out var command)) buffer.Commands[tick] = WithoutMove(command);
                if (buffer.LastReceived != null) buffer.LastReceived = WithoutMove(buffer.LastReceived);
            }
        }

        private static InputCommand WithoutMove(InputCommand c) => new InputCommand
        {
            SequenceNumber = c.SequenceNumber,
            Horizontal = 0f,
            Vertical = 0f,
            Fire = c.Fire,
            AimYaw = c.AimYaw,
            ViewTick = c.ViewTick,
        };
    }
}
