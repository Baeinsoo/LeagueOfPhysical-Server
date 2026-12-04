using Vector2 = System.Numerics.Vector2;

namespace LOP
{
    /// <summary>
    /// 서버에서 이동 입력을 고친다(서버 Begin 페이즈, 봇 입력 뒤·입력 확정 앞).
    /// 비틀 중이거나 닫힌 칸 안이면 이동 0, 짐을 들었으면 무게만큼 길이를 자른다.
    /// 클라도 같은 규칙으로 줄여 보내지만 권위는 서버다. 자르기만 하므로 이미 줄인 입력은 그대로 지나간다(두 번 줄지 않는다).
    /// 봇 입력도 이 길을 지난다. 들기(Grab)·차례 번호 등 다른 칸은 그대로 둔다.
    /// </summary>
    public sealed class ElevatorMoveGateSystem : GameFramework.Runner.ITickSystem
    {
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly LOP.Elevator.ElevatorMatch match;
        private readonly GameFramework.World.IWorld world;

        public ElevatorMoveGateSystem(GameFramework.World.EntityRegistry registry, LOP.Elevator.ElevatorMatch match,
                                      GameFramework.World.IWorld world)
        {
            this.registry = registry;
            this.match = match;
            this.world = world;
        }

        public void Tick(long tick, float deltaTime)
        {
            var state = match.State;
            foreach (var id in state.PlayerOrder)
            {
                if (registry.TryGet(id, out var entity) == false) continue;
                var buffer = entity.Get<InputBuffer>();
                var transform = entity.Get<GameFramework.World.Transform>();
                if (buffer == null || transform == null) continue;
                if (state.Players.TryGetValue(id, out var player) == false) continue;

                var pos = new Vector2(transform.Position.X, transform.Position.Z);
                bool locked = LOP.Elevator.ElevatorRules.MoveLocked(player, pos, tick, world.GameplayStartTick);
                int kg = state.CarriedWeight(id);

                if (buffer.Commands.TryGetValue(tick, out var command)) buffer.Commands[tick] = Gate(command, locked, kg);
                //  이번 틱 입력이 유실되면 서버는 마지막 입력의 이동을 이어 쓴다 — 그 길로도 규칙을 넘지 못하게 한다.
                if (buffer.LastReceived != null) buffer.LastReceived = Gate(buffer.LastReceived, locked, kg);
            }
        }

        /// <summary>이동만 바꾼 사본. 잠겼으면 0, 아니면 무게 상한으로 자르기(상한 이하면 그대로).</summary>
        public static InputCommand Gate(InputCommand c, bool locked, int carriedKg)
        {
            var move = locked
                ? Vector2.Zero
                : LOP.Elevator.ElevatorRules.ClampMove(new Vector2(c.Horizontal, c.Vertical), carriedKg);
            return WithMove(c, move.X, move.Y);
        }

        //  InputCommand에는 복사 함수가 없어 모든 칸을 직접 옮긴다. 칸이 늘면 여기도 늘려야 한다(시험이 막는다).
        public static InputCommand WithMove(InputCommand c, float horizontal, float vertical) => new InputCommand
        {
            SequenceNumber = c.SequenceNumber,
            Horizontal = horizontal,
            Vertical = vertical,
            Jump = c.Jump,
            AbilityId = c.AbilityId,
            Posture = c.Posture,
            Glide = c.Glide,
            Posing = c.Posing,
            Dash = c.Dash,
            AimYaw = c.AimYaw,
            AimPitch = c.AimPitch,
            Drawing = c.Drawing,
            Release = c.Release,
            DrawRatio = c.DrawRatio,
            ViewTick = c.ViewTick,
            Fire = c.Fire,
            Grab = c.Grab,
        };
    }
}
