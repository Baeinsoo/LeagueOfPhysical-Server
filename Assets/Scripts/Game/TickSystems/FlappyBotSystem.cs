using System.Collections.Generic;

namespace LOP
{
    /// <summary>
    /// 플래피 시험용 봇의 손발(서버 Begin 페이즈). 봇마다 조종사(<see cref="FlappyBotPilot"/>)에게 묻고, 답을 사람 입력과 같은 길로
    /// 이번 틱에 넣는다 — 그래서 봇도 사람과 똑같이 날고, 부딪히고, 게이지를 모아 대시한다.
    /// </summary>
    public sealed class FlappyBotSystem : GameFramework.Runner.ITickSystem
    {
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly FlappyWorld world;
        private readonly FlappyBotRoster roster;
        private readonly FlappyConfig config;
        private readonly FlappyMapRulesField rules;
        private readonly FlappyPathMoverField wind;
        private readonly InputBufferSystem inputBufferSystem;
        private readonly int seed;
        private readonly int layerMask;

        private readonly List<FlappyBotPilot> pilots = new List<FlappyBotPilot>();
        private FlappyBotSight sight;
        private long sequence;

        public FlappyBotSystem(GameFramework.World.EntityRegistry registry, FlappyWorld world, FlappyBotRoster roster, FlappyConfig config,
                               FlappyMapRulesField rules, FlappyPathMoverField wind, InputBufferSystem inputBufferSystem, IMatchSeed matchSeed, int layerMask)
        {
            this.registry = registry;
            this.world = world;
            this.roster = roster;
            this.config = config;
            this.rules = rules;
            this.wind = wind;
            this.inputBufferSystem = inputBufferSystem;
            this.layerMask = layerMask;
            seed = unchecked((int)matchSeed.Value);
        }

        public void Tick(long tick, float deltaTime)
        {
            if (roster.Bots.Count == 0)
            {
                pilots.Clear();
                sight = null;   // 맵이 바뀌면 봐 둔 길도 버린다
                return;
            }
            if (sight == null)
            {
                sight = new FlappyBotSight(world.PoseMovers, layerMask);
                foreach (var bot in roster.Bots)
                {
                    pilots.Add(new FlappyBotPilot(config, rules, sight, wind, FlappyBotSkill.ForNumber(bot.number), unchecked(seed * 31 + bot.number), deltaTime));
                }
            }
            sight.Advance(tick, deltaTime);
            sequence++;
            for (int i = 0; i < pilots.Count; i++)
            {
                var bird = registry.Get(roster.Bots[i].entityId);
                var buffer = bird?.Get<InputBuffer>();
                if (buffer == null)
                {
                    continue;
                }
                bool flap = false, dash = false;
                if (tick >= world.GameplayStartTick && (bird.Get<FinishState>()?.Finished ?? false) == false)
                {
                    pilots[i].Think(tick, FlappyBotBodyOf.Read(bird, config), out flap, out dash);
                }
                else if (world.GameplayStartTick - tick == 2 + 2 * i)
                {
                    pilots[i].Prepare(world.GameplayStartTick, FlappyBotBodyOf.Read(bird, config));   // 봇마다 두 틱씩 떨어뜨려 미리 생각한다
                }
                //  번호는 사람 입력처럼 하나씩 올린다 — 입력 시스템이 번호 틈을 유실로 센다.
                inputBufferSystem.Enqueue(buffer, tick, new InputCommand { SequenceNumber = sequence, Jump = flap, Dash = dash });
            }
        }
    }
}
