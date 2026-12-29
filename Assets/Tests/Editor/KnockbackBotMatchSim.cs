using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Luban;
using UnityEngine;
using VContainer;

namespace LOP.Tests
{
    /// <summary>
    /// 넉백 봇 판을 화면·네트워크 없이 돌리는 측정 도구. 월드 배선·규칙 시스템·봇·마스터데이터는 서버 것을 그대로 쓴다.
    /// 실제 판과 다른 점: 왕복 지연이 없고, 몸끼리는 콜라이더 없이 몸 충돌 시스템으로만 부딪힌다.
    /// </summary>
    public static class KnockbackBotMatchSim
    {
        const float Dt = KnockbackConfig.TickInterval;
        const string Folder = "Packages/com.baegames.lop.masterdata.server/Runtime.Generated/StreamingAssets/MasterData/";

        public sealed class Result
        {
            public bool Finished;
            public float Seconds;
            public readonly List<float> FallSeconds = new List<float>();
            public readonly List<int> FallDanger = new List<int>();
            public int ByPlayer, ByChain, Alone, ByLimit;
            public int Shots, Hits, ChainHits, Supers;
            /// <summary>원 단계가 끝난 순간마다 남은 사람 수.</summary>
            public readonly List<int> AliveAtStageEnd = new List<int>();
        }

        sealed class Seed : IMatchSeed { public ulong Value { get; set; } }

        sealed class Sink : GameFramework.World.IEventSink
        {
            public Result Result;
            readonly HashSet<(string, long)> supers = new HashSet<(string, long)>();
            public void Emit(IReadOnlyList<GameFramework.World.WorldEvent> events)
            {
                foreach (var e in events)
                {
                    if (e is KnockbackHitEvent) Result.Hits++;
                    //  필살기 하나가 듦·터짐(또는 취소)으로 두 번 나온다.
                    else if (e is KnockbackSuperEvent s && supers.Add((s.userId, s.startTick))) Result.Supers++;
                }
            }
        }

        sealed class NoopMotionBridge : GameFramework.World.IMotionBridge
        {
            public void SyncTransforms() => Physics.SyncTransforms();
            public System.Numerics.Vector3 Depenetrate(GameFramework.World.Entity entity) => System.Numerics.Vector3.Zero;
            public void Separate(GameFramework.World.Entity entity) { }
            public void PushMotion(GameFramework.World.Entity entity) { }
        }

        sealed class Store : IRoomDataStore
        {
            public Room room { get; set; }
            public Match match { get; set; }
            public IReadOnlyDictionary<string, PlayerLookDto> looks { get; set; }
            public MatchOutcome outcome { get; set; }
            public void Clear() { }
        }

        /// <summary>마스터데이터의 맵 행. overrides로 "DamagePerHit" 같은 속성을 바꿔 본다(표는 안 건드린다).</summary>
        public static KnockbackConfig Config(int mapId, IReadOnlyDictionary<string, float> overrides = null)
        {
            var md = new LOP.MasterData.LOPMasterData();
            typeof(LOP.MasterData.LOPMasterData).GetProperty(nameof(LOP.MasterData.LOPMasterData.Tables)).SetValue(md,
                new LOP.MasterData.Tables(f => new ByteBuf(File.ReadAllBytes(Path.GetFullPath(Folder + f + ".bytes")))));
            var store = new Store
            {
                match = new Match { rounds = new[] { new MatchRound { index = 0, gameModeId = 11, mapId = mapId } } },
            };
            var config = new KnockbackConfigProvider(md, store).Get();
            foreach (var pair in overrides ?? new Dictionary<string, float>())
            {
                var field = typeof(KnockbackConfig).GetField($"<{pair.Key}>k__BackingField",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?? throw new System.ArgumentException($"KnockbackConfig에 {pair.Key}가 없다");
                field.SetValue(config, System.Convert.ChangeType(pair.Value, field.FieldType, CultureInfo.InvariantCulture));
            }
            return config;
        }

        public static Result Run(KnockbackConfig config, ulong seedValue, int players = 8)
        {
            var result = new Result();
            var sink = new Sink { Result = result };
            var seed = new Seed { Value = seedValue };
            var registry = new GameFramework.World.EntityRegistry();
            var inputs = new InputBufferSystem();

            var builder = new ContainerBuilder();
            builder.RegisterInstance(config);
            builder.RegisterInstance<IMatchSeed>(seed);
            builder.RegisterInstance(registry);
            builder.RegisterInstance(new GameFramework.World.WorldEventBuffer());
            builder.RegisterInstance<GameFramework.World.IMotionBridge>(new NoopMotionBridge());
            builder.RegisterInstance<GameFramework.Physics.ICollisionQuery>(new GameFramework.Physics.UnityCollisionQuery());
            KnockbackLifetimeScope.RegisterWorld(builder);
            using var container = builder.Build();

            var world = container.Resolve<KnockbackWorld>();
            var pillars = container.Resolve<KnockbackPillars>();
            world.GameplayStartTick = 1;
            var state = new KnockbackMatchState(world.Capsules);
            System.Random Rng(int salt) => new System.Random(unchecked((int)seedValue ^ salt));

            for (int i = 0; i < players; i++)
            {
                string id = "b" + i;
                state.Players.Add(id);
                state.Bots.Add(id);
                state.Team[id] = 0;
                registry.Add(Body(id, KnockbackSpawn.Position(i, players, config.SpawnRadius, pillars.RotationDegrees), config));
            }

            var bots = new KnockbackBotSystem(registry, world, state, config, inputs, seed);
            //  순서는 KnockbackLifetimeScope의 End 등록과 같다.
            var ends = new GameFramework.Runner.ITickSystem[]
            {
                new KnockbackChainCreditSystem(world, state),
                new KnockbackHitSystem(world, registry, state, config, sink, pillars, Dt, Rng(0x48495453)),
                new KnockbackFallSystem(state, registry, world, config, id => registry.Remove(id)),
                new KnockbackSuperSystem(world, registry, state, config, sink, Rng(0x53555052)),
                new KnockbackZoneSystem(state, config, world, Rng(0)),
                new KnockbackCrateSystem(state, config, world, registry, Rng(0x43524154), pillars),
                new KnockbackCapsuleSystem(state, config, world, registry, Rng(0x43415053), pillars),
            };

            var danger = new Dictionary<string, int>();
            long limit = config.MatchDurationTicks(Dt);
            int stagesEnded = 0;
            for (long tick = 1; tick <= limit; tick++)
            {
                bots.Tick(tick, Dt);
                foreach (var entity in registry.All)
                {
                    inputs.Consume(entity.Get<InputBuffer>(), tick);
                    danger[entity.Id] = entity.Get<KnockbackBody>().DamagePercent;
                }
                world.Tick(tick, Dt);
                foreach (var e in world.EventBuffer.Snapshot)
                {
                    if (e is KnockbackShotFiredEvent) result.Shots++;
                }
                world.EventBuffer.Clear();
                result.ChainHits += world.ChainHitsThisTick.Count;

                int before = state.Eliminations.Count;
                foreach (var system in ends) system.Tick(tick, Dt);
                state.DrainPickups(new List<GameFramework.World.WorldEvent>());

                for (int i = before; i < state.Eliminations.Count; i++)
                {
                    string id = state.Eliminations[i].entityId;
                    result.FallSeconds.Add(tick * Dt);
                    result.FallDanger.Add(danger[id]);
                    if (state.LimitOut.Contains(id)) result.ByLimit++;
                    if (state.KoBy.ContainsKey(id) == false) result.Alone++;
                    else if (state.KoChain.Contains(id)) result.ByChain++;
                    else result.ByPlayer++;
                }
                while (stagesEnded < state.ZoneStages.Count && tick >= state.ZoneStages[stagesEnded].shrinkEndTick)
                {
                    result.AliveAtStageEnd.Add(state.AliveCount());
                    stagesEnded++;
                }
                if (state.AliveCount() <= 1)
                {
                    result.Finished = true;
                    result.Seconds = tick * Dt;
                    return result;
                }
            }
            result.Seconds = limit * Dt;
            return result;
        }

        static GameFramework.World.Entity Body(string id, Vector3 at, KnockbackConfig config)
        {
            var e = new GameFramework.World.Entity(id);
            e.Add(new GameFramework.World.Transform { Position = new System.Numerics.Vector3(at.x, at.y, at.z) });
            e.Add(new GameFramework.World.Velocity());
            e.Add(new EntityKind(EntityType.Character));
            e.Add(new KnockbackGun(config.AmmoMax));
            e.Add(new KnockbackBody());
            if (config.ItemsEnabled) e.Add(new KnockbackLoadout());
            e.Add(new GameFramework.World.GroundState { IsGrounded = true });
            e.Add(new InputBuffer());
            e.Add(new GameFramework.World.Simulated());
            e.Add(new GameFramework.World.CapsuleShape(BodySizes.CharacterRadius, BodySizes.CharacterHeight));
            return e;
        }

        /// <summary>한 묶음을 돌려 한 줄로 요약한다. 숫자 뜻은 Header 순서와 같다.</summary>
        public static string Summarize(string name, KnockbackConfig config, int matches, ulong firstSeed = 1)
        {
            var log = Debug.unityLogger.filterLogType;
            Debug.unityLogger.filterLogType = LogType.Warning;
            var all = new List<Result>();
            try
            {
                for (int i = 0; i < matches; i++) all.Add(Run(config, firstSeed + (ulong)i * 7919UL));
            }
            finally
            {
                Debug.unityLogger.filterLogType = log;
            }

            var seconds = all.Select(r => r.Seconds).OrderBy(x => x).ToList();
            float At(double q) => seconds[(int)(q * (seconds.Count - 1))];
            var falls = all.SelectMany(r => r.FallDanger).OrderBy(x => x).ToList();
            float koTotal = Mathf.Max(1, all.Sum(r => r.ByPlayer + r.ByChain + r.Alone));
            var line = new StringBuilder(name);
            void Add(double v, string f = "0.0") => line.Append('\t').Append(v.ToString(f, CultureInfo.InvariantCulture));
            Add(all.Count(r => r.Finished), "0");
            Add(seconds.Average()); Add(At(0.1)); Add(At(0.5)); Add(At(0.9));
            Add(all.Average(r => r.FallSeconds.Count > 0 ? r.FallSeconds[0] : r.Seconds));
            Add(all.Average(r => r.FallSeconds.Count > 5 ? r.Seconds - r.FallSeconds[5] : 0));
            Add(falls.Count > 0 ? falls[falls.Count / 2] : 0, "0");
            Add(100 * all.Sum(r => r.ByPlayer) / koTotal);
            Add(100 * all.Sum(r => r.ByChain) / koTotal);
            Add(100 * all.Sum(r => r.Alone) / koTotal);
            Add(all.Average(r => r.Hits)); Add(100.0 * all.Sum(r => r.Hits) / Mathf.Max(1, all.Sum(r => r.Shots)), "0");
            Add(all.Average(r => r.ChainHits)); Add(all.Average(r => r.Supers));
            for (int s = 0; s < 4; s++) Add(all.Average(r => r.AliveAtStageEnd.Count > s ? r.AliveAtStageEnd[s] : 1));
            Add(100 * all.Sum(r => r.ByLimit) / koTotal);
            return line.ToString();
        }

        public const string Header = "이름\t끝난판\t평균초\t10%\t50%\t90%\t첫탈락초\t둘만남은초\t떨어질때위험도(중앙)\t사람%\t연쇄%\t혼자%\t맞음\t명중%\t연쇄부딪힘\t필살기\t원1뒤\t원2뒤\t원3뒤\t원4뒤\t한계탈락%";
    }
}
