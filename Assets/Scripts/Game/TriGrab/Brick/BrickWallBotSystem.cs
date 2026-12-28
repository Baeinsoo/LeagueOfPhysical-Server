using System.Collections.Generic;
using LOP.TriGrab.Brick;

namespace LOP
{
    /// <summary>
    /// 장독 와장창 봇의 손발(서버 Begin 페이즈). 두뇌(<see cref="BrickBotBrain"/>)가 정한 틱이 되면 Fire + AimYaw(<see cref="BrickAim"/>)를
    /// 사람 입력과 같은 길로 이번 틱 번호에 넣는다. 다음에 칠 틱은 친 결과가 반영된 뒤(다음 틱) 새로 정한다.
    /// </summary>
    public sealed class BrickWallBotSystem : GameFramework.Runner.ITickSystem
    {
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly BrickMatch match;
        private readonly InputBufferSystem inputBufferSystem;
        private readonly uint seedBase;
        private readonly System.Func<string, bool> isBot;
        private readonly Dictionary<string, BrickBotBrain> brains = new Dictionary<string, BrickBotBrain>();
        private readonly Dictionary<string, long> nextStrike = new Dictionary<string, long>();
        private readonly Dictionary<string, bool> struck = new Dictionary<string, bool>();
        private readonly Dictionary<string, long> sequences = new Dictionary<string, long>();

        public BrickWallBotSystem(GameFramework.World.EntityRegistry registry, BrickMatch match,
                                  InputBufferSystem inputBufferSystem, IMatchSeed matchSeed, System.Func<string, bool> isBot)
        {
            this.registry = registry;
            this.match = match;
            this.inputBufferSystem = inputBufferSystem;
            this.isBot = isBot;
            seedBase = unchecked((uint)matchSeed.Value ^ 0x42574254u);
        }

        public void Tick(long tick, float deltaTime)
        {
            foreach (var player in match.Players)
            {
                if (registry.TryGet(player.EntityId, out var entity) == false || entity.Has<InputBuffer>() == false) continue;
                var owner = entity.Get<GameFramework.World.Ownership>();
                if (owner == null || !isBot(owner.OwnerId)) continue;

                string id = player.EntityId;
                var command = new InputCommand();
                if (match.Phase == BrickPhase.Live && !player.Done)
                {
                    if (brains.TryGetValue(id, out var brain) == false)
                    {
                        brain = new BrickBotBrain(unchecked(seedBase + (uint)brains.Count * 7919u));
                        brains[id] = brain;
                    }
                    bool first = !nextStrike.ContainsKey(id);
                    if (first || struck.TryGetValue(id, out var s) && s)
                    {
                        nextStrike[id] = brain.NextStrikeTick(match.Sequence, player, tick, first);
                        struck[id] = false;
                    }
                    if (tick >= nextStrike[id])
                    {
                        command.Fire = true;
                        command.AimYaw = BrickAim.Yaw(brain.ChooseDir(match.Sequence, player), BrickAim.QuestionOf(player));
                        struck[id] = true;
                    }
                }
                sequences.TryGetValue(id, out long sequence);
                command.SequenceNumber = ++sequence;
                sequences[id] = sequence;
                inputBufferSystem.Enqueue(entity.Get<InputBuffer>(), tick, command);
            }
        }
    }
}
