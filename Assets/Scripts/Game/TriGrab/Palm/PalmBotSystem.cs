using System.Collections.Generic;
using LOP.TriGrab.Palm;

namespace LOP
{
    /// <summary>
    /// 손바닥 수련 봇의 손발(서버 Begin 페이즈). 두뇌(<see cref="PalmBotBrain"/>)가 정한 틱이 되면 Fire + AimYaw(방향*90)를
    /// 사람 입력과 같은 길로 이번 틱 번호에 넣는다. 다음 쓸기 틱은 쓸기 결과가 반영된 뒤(다음 틱) 새로 정한다.
    /// </summary>
    public sealed class PalmBotSystem : GameFramework.Runner.ITickSystem
    {
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly PalmMatch match;
        private readonly InputBufferSystem inputBufferSystem;
        private readonly uint seedBase;
        private readonly System.Func<string, bool> isBot;
        private readonly Dictionary<string, PalmBotBrain> brains = new Dictionary<string, PalmBotBrain>();
        private readonly Dictionary<string, long> nextSwipe = new Dictionary<string, long>();
        private readonly Dictionary<string, bool> swiped = new Dictionary<string, bool>();
        private readonly Dictionary<string, long> sequences = new Dictionary<string, long>();

        public PalmBotSystem(GameFramework.World.EntityRegistry registry, PalmMatch match,
                                  InputBufferSystem inputBufferSystem, IMatchSeed matchSeed, System.Func<string, bool> isBot)
        {
            this.registry = registry;
            this.match = match;
            this.inputBufferSystem = inputBufferSystem;
            this.isBot = isBot;
            seedBase = unchecked((uint)matchSeed.Value ^ 0x50414C4Du);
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
                if (match.Phase == PalmPhase.Live && !player.Done)
                {
                    if (brains.TryGetValue(id, out var brain) == false)
                    {
                        brain = new PalmBotBrain(unchecked(seedBase + (uint)brains.Count * 7919u));
                        brains[id] = brain;
                    }
                    bool first = !nextSwipe.ContainsKey(id);
                    if (first || swiped.TryGetValue(id, out var s) && s)
                    {
                        nextSwipe[id] = brain.NextSwipeTick(player, tick);
                        swiped[id] = false;
                    }
                    // 멈춘 동안 쓰면 판 엔진이 무시하니 풀릴 때까지 기다린다.
                    long due = System.Math.Max(nextSwipe[id], player.StunUntilTick);
                    if (tick >= due)
                    {
                        command.Fire = true;
                        command.AimYaw = brain.ChooseDir(match.Current(player).Value) * 90f;
                        swiped[id] = true;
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
