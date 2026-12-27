using GameFramework;
using GameFramework.Runner;
using MessagePipe;

namespace LOP
{
    public class GameInputMessageHandler : MessageHandlerBase
    {
        private readonly GameFramework.World.EntityRegistry entityRegistry;
        private readonly InputBufferSystem inputBufferSystem;
        private readonly LateOneShotSystem lateOneShotSystem;
        private readonly EntitySpawner entitySpawner;
        private readonly ISubscriber<ClientMessage<InputCommandToS>> inputCommandSubscriber;
        private readonly ITickUpdater tickUpdater;

        public GameInputMessageHandler(
            GameFramework.World.EntityRegistry entityRegistry,
            InputBufferSystem inputBufferSystem,
            LateOneShotSystem lateOneShotSystem,
            EntitySpawner entitySpawner,
            ISubscriber<ClientMessage<InputCommandToS>> inputCommandSubscriber,
            ITickUpdater tickUpdater)
        {
            this.entityRegistry = entityRegistry;
            this.inputBufferSystem = inputBufferSystem;
            this.lateOneShotSystem = lateOneShotSystem;
            this.entitySpawner = entitySpawner;
            this.inputCommandSubscriber = inputCommandSubscriber;
            this.tickUpdater = tickUpdater;
        }

        protected override void Subscribe() => Track(inputCommandSubscriber.Subscribe(OnInputCommandToS));

        private void OnInputCommandToS(ClientMessage<InputCommandToS> received)
        {
            //  세션은 연결에서 이미 찾아 왔다 — 여기서 계정으로 다시 조회하지 않는다.
            ISession session = received.Session;
            string entityId = entitySpawner.GetEntityIdByUserId(session.userId);
            //  관전 중(탈락)인 사람도 입력을 보낼 수 있다 — 몸이 없으면 그냥 버린다.
            //  예전엔 여기서 예외가 나 Mirror가 그 사람의 연결을 끊었다.
            var buffer = entityId == null ? null : entityRegistry.Get(entityId)?.Get<InputBuffer>();
            if (buffer == null)
            {
                return;
            }

            // sliding-window redundancy: recent_inputs의 각 틱을 투입(이미 있는 tick/처리된 seq는 Enqueue가 dedup).
            // 유실된 틱이 다음 패킷의 redundancy로 채워진다.
            // 와이어(proto) → 도메인(InputCommand) 변환은 여기(수신 어댑터)까지 — 버퍼부터는 도메인 타입만.
            //  날갯짓·대시는 아래 번호 거르기보다 먼저 기억한다 — 더 새 커맨드를 이미 처리했으면 옛 번호 커맨드는
            //  Enqueue가 즉시 거부해서 그 안의 날갯짓이 사라진다(spec 2026-12-14 §3 ③). 끈 모드에선 아무것도 안 한다.
            long serverTick = tickUpdater.tick;
            foreach (var entry in received.Message.RecentInputs)
            {
                lateOneShotSystem.Note(buffer, entry.Tick, entry.InputCommand.Jump, entry.InputCommand.Dash, serverTick);
            }
            lateOneShotSystem.NoteHistory(buffer, received.Message.Tick,
                received.Message.JumpHistory, received.Message.DashHistory, serverTick);
            NoteFires(lateOneShotSystem, buffer, received.Message, serverTick);

            foreach (var entry in received.Message.RecentInputs)
            {
                if (inputBufferSystem.Enqueue(buffer, entry.Tick, ToInputCommand(entry.InputCommand)))
                {
                    buffer.TimingTracker.RecordArrival((int)(tickUpdater.tick - entry.Tick));
                }
            }
        }

        //  옮겨진 탄을 그릴 줄 모르는 옛 앱의 발사는 기억하지 않는다 — 그러면 늦은 것은 지금까지처럼 버려진다(spec 2026-12-27 §2).
        public static void NoteFires(LateOneShotSystem lateOneShotSystem, InputBuffer buffer, InputCommandToS message, long serverTick)
        {
            if (message.LateFire == false)
            {
                return;
            }
            foreach (var entry in message.RecentInputs)
            {
                if (entry.InputCommand.Fire)
                {
                    lateOneShotSystem.NoteFire(buffer, entry.Tick, entry.InputCommand.AimYaw, serverTick);
                }
            }
            foreach (var press in message.RecentFires)
            {
                lateOneShotSystem.NoteFire(buffer, press.Tick, press.AimYaw, serverTick);
            }
        }

        private static InputCommand ToInputCommand(global::InputCommand inputCommand)
        {
            return new InputCommand
            {
                SequenceNumber = inputCommand.SequenceNumber,
                Horizontal = inputCommand.Horizontal,
                Vertical = inputCommand.Vertical,
                Jump = inputCommand.Jump,
                AbilityId = inputCommand.AbilityId,
                Posture = inputCommand.Posture,
                Glide = inputCommand.Glide,
                Posing = inputCommand.Posing,
                Dash = inputCommand.Dash,
                AimYaw = inputCommand.AimYaw,
                AimPitch = inputCommand.AimPitch,
                Drawing = inputCommand.Drawing,
                Release = inputCommand.Release,
                Fire = inputCommand.Fire,
                Grab = inputCommand.Grab,
                Super = inputCommand.Super,
                DrawRatio = inputCommand.DrawRatio,
                ViewTick = inputCommand.ViewTick,
            };
        }
    }
}
