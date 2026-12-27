using System.Collections.Generic;
using System.Reflection;
using LOP.Event.Entity;
using MessagePipe;
using NUnit.Framework;
using UnityEngine;
using VContainer;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace LOP.Tests
{
    /// <summary>엘리베이터 서버 — 스코프 배선, 이동 게이트, 판 진행(시작·들기·튕김 순간 이동), 봇 채우기, 끝·등수, 방송.</summary>
    public class ElevatorServerTests
    {
        private sealed class FakePublisher<T> : IPublisher<T> { public void Publish(T message) { } }

        private sealed class FakeRoomDataStore : IRoomDataStore
        {
            public Room room { get; set; }
            public Match match { get; set; }
            public MatchOutcome outcome { get; set; }
            public IReadOnlyDictionary<string, PlayerLookDto> looks { get; set; }
            public void Clear() { }
        }

        private sealed class Seed : IMatchSeed { public ulong Value => 7UL; }

        private sealed class FakeWorld : GameFramework.World.WorldBase
        {
            public FakeWorld(GameFramework.World.EntityRegistry registry, GameFramework.World.WorldEventBuffer buffer)
                : base(registry, buffer) { }
        }

        //  몸 하나를 월드에 세우는 가짜 — 위치·속도·소유자·입력 버퍼만 있으면 판 진행·게이트·봇이 쓴다.
        private sealed class FakeCreator : ICharacterCreator
        {
            private readonly GameFramework.World.EntityRegistry registry;
            public readonly List<CharacterCreationData> Created = new List<CharacterCreationData>();
            public FakeCreator(GameFramework.World.EntityRegistry registry) { this.registry = registry; }
            public void Create(CharacterCreationData data)
            {
                Created.Add(data);
                var e = new GameFramework.World.Entity(data.entityId);
                e.Add(new GameFramework.World.Transform { Position = new NVector3(data.position.x, 0, data.position.z) });
                e.Add(new GameFramework.World.Velocity());
                e.Add(new GameFramework.World.Ownership(data.userId));
                e.Add(new InputBuffer());
                registry.Add(e);
            }
        }

        private sealed class FakeSession : GameFramework.ISession
        {
            public string sessionId { get; set; }
            public string userId { get; set; }
            public bool isConnected { get; set; } = true;
            public readonly List<GameFramework.IMessage> Sent = new List<GameFramework.IMessage>();
            public readonly List<bool> Reliable = new List<bool>();
            public void Send<T>(T message, bool reliable = true) where T : GameFramework.IMessage
            {
                Sent.Add(message);
                Reliable.Add(reliable);
            }
            public GameFramework.IMessage Receive() => null;
            public void Dispose() { }
        }

        private sealed class FakeSessions : GameFramework.ISessionManager
        {
            public readonly List<GameFramework.ISession> All = new List<GameFramework.ISession>();
            public IReadOnlyCollection<GameFramework.ISession> GetAllSessions() => All;
            public void AddSession(GameFramework.ISession session) => All.Add(session);
            public void RemoveSession(GameFramework.ISession session) => All.Remove(session);
            public GameFramework.ISession GetSessionById(string sessionId) => throw new System.NotImplementedException();
            public GameFramework.ISession GetSessionByUserId(string userId) => throw new System.NotImplementedException();
            public T GetSessionById<T>(string sessionId) where T : GameFramework.ISession => throw new System.NotImplementedException();
            public T GetSessionByUserId<T>(string userId) where T : GameFramework.ISession => throw new System.NotImplementedException();
            public bool TryGetSessionById(string sessionId, out GameFramework.ISession session) => throw new System.NotImplementedException();
            public bool TryGetSessionByUserId<T>(string userId, out T session) where T : GameFramework.ISession => throw new System.NotImplementedException();
            public void RemoveSessionById(string sessionId) => throw new System.NotImplementedException();
            public void RemoveSessionByUserId(string userId) => throw new System.NotImplementedException();
        }

        private readonly List<GameObject> spawned = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in spawned) if (go != null) Object.DestroyImmediate(go);
            spawned.Clear();
        }

        private sealed class Fixture
        {
            public GameFramework.World.EntityRegistry Registry = new GameFramework.World.EntityRegistry();
            public FakeCreator Creator;
            public LOP.Elevator.ElevatorMatch Match = new LOP.Elevator.ElevatorMatch(1u);
            public LOP.Elevator.ElevatorDoors Doors = new LOP.Elevator.ElevatorDoors();
            public ElevatorRunClock Clock = new ElevatorRunClock();
            public ElevatorRuleSystem Rule;
        }

        private static Fixture BuildRule(int fillSwitch, params string[] humans)
        {
            var f = new Fixture();
            f.Creator = new FakeCreator(f.Registry);
            var spawner = new EntitySpawner(null, f.Registry, f.Creator, null, null,
                new FakePublisher<EntityCreated>(), new FakePublisher<EntityDestroyed>());
            var store = new FakeRoomDataStore { match = new Match { playerList = humans } };
            f.Rule = new ElevatorRuleSystem(store, spawner, f.Match, f.Doors, f.Clock,
                new TriGrabBotFill(() => fillSwitch, LOP.Elevator.ElevatorConfig.MinPlayersWithBots));
            f.Rule.Initialize();
            return f;
        }

        private static FakeWorld WorldStartingAt(Fixture f, long startTick) =>
            new FakeWorld(f.Registry, new GameFramework.World.WorldEventBuffer()) { GameplayStartTick = startTick };

        private static void Step(ElevatorMatchSystem system, long from, long to)
        {
            for (long t = from; t <= to; t++) system.Tick(t, 0.02f);
        }

        private static void PlaceBody(Fixture f, string id, float x, float y, float z)
        {
            f.Registry.Get(id).Get<GameFramework.World.Transform>().Position = new NVector3(x, y, z);
        }

        // ---- 스코프 배선 ----

        [Test]
        public void Scope_RegisterGame_ResolvesAllSystems()
        {
            var go = new GameObject("elevator-scope-test");
            spawned.Add(go);
            var runner = go.AddComponent<LOPRunner>();

            var registry = new GameFramework.World.EntityRegistry();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(registry);
            builder.Register<GameFramework.World.WorldEventBuffer>(Lifetime.Singleton);
            builder.RegisterInstance<IRoomDataStore>(new FakeRoomDataStore { match = new Match { playerList = new[] { "a" } } });
            builder.RegisterInstance<IMatchSeed>(new Seed());
            builder.RegisterInstance<GameFramework.ISessionManager>(new FakeSessions());
            builder.Register<GameFramework.World.IWorld>(
                c => new FakeWorld(c.Resolve<GameFramework.World.EntityRegistry>(), c.Resolve<GameFramework.World.WorldEventBuffer>()),
                Lifetime.Singleton);
            builder.RegisterInstance<ICharacterCreator>(new FakeCreator(registry));
            builder.RegisterInstance(new EntitySpawner(null, registry, new FakeCreator(registry), null, null,
                new FakePublisher<EntityCreated>(), new FakePublisher<EntityDestroyed>()));
            builder.Register<InputBufferSystem>(Lifetime.Singleton);
            var presence = new PlayerPresence();   // 실제로는 방 스코프가 등록한다
            builder.RegisterInstance(presence);

            ElevatorLifetimeScope.RegisterGame(builder, runner);
            var container = builder.Build();

            Assert.IsInstanceOf<ElevatorRuleSystem>(container.Resolve<IGameRuleSystem>());
            Assert.AreSame(container.Resolve<LOP.Elevator.ElevatorMatch>(), container.Resolve<LOP.Elevator.ElevatorMatch>());
            Assert.AreSame(container.Resolve<LOP.Elevator.ElevatorDoors>(), container.Resolve<LOP.Elevator.ElevatorDoors>(),
                "문은 월드와 룰이 하나를 나눠 쓴다");
            Assert.AreEqual(7u, container.Resolve<LOP.Elevator.ElevatorMatch>().State.Seed, "판 씨앗에서 엔진 씨앗");

            var systems = (System.Collections.IDictionary)typeof(GameFramework.Runner.RunnerBase)
                .GetField("_tickSystems", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(runner);
            var begin = (System.Collections.IList)systems[typeof(LOP.Event.LOPRunner.Update.Begin)];
            var end = (System.Collections.IList)systems[typeof(LOP.Event.LOPRunner.Update.End)];
            var bot = container.Resolve<ElevatorBotSystem>();
            var gate = container.Resolve<ElevatorMoveGateSystem>();
            var matchSystem = container.Resolve<ElevatorMatchSystem>();
            var broadcast = container.Resolve<ElevatorStateBroadcastSystem>();
            Assert.Contains(bot, begin, "봇 입력은 Begin — 빠지면 봇이 영영 안 움직인다");
            Assert.Contains(gate, begin, "이동 게이트는 Begin — 입력 확정 앞");
            Assert.Less(begin.IndexOf(bot), begin.IndexOf(gate), "봇 입력도 게이트를 지난다");
            Assert.Contains(matchSystem, end);
            Assert.AreSame(presence, matchSystem.Presence, "나간 사람을 알 수 있게 주입된다");
            Assert.Contains(broadcast, end);
            Assert.Less(end.IndexOf(matchSystem), end.IndexOf(broadcast), "판 진행이 방송보다 먼저");
        }

        // ---- 이동 게이트 ----

        [Test]
        public void Gate_Locked_ZeroMove_KeepsGrabAndSequence()
        {
            var input = new InputCommand { SequenceNumber = 7, Horizontal = 1f, Vertical = 0.5f, Grab = true, ViewTick = 42 };
            var gated = ElevatorMoveGateSystem.Gate(input, true, 0);
            Assert.AreEqual(0f, gated.Horizontal);
            Assert.AreEqual(0f, gated.Vertical);
            Assert.IsTrue(gated.Grab, "들기는 그대로");
            Assert.AreEqual(7L, gated.SequenceNumber, "차례 번호는 그대로");
            Assert.AreEqual(42L, gated.ViewTick);
            Assert.AreEqual(1f, input.Horizontal, "받은 커맨드는 건드리지 않고 사본을 고친다");
        }

        [Test]
        public void Gate_CopiesEveryField_OnlyMoveChanges()
        {
            //  InputCommand에 칸이 늘었는데 복사에서 빠지면 이 시험이 막는다 — 모든 칸에 0이 아닌 값을 넣어 본다.
            var input = new InputCommand();
            foreach (var prop in typeof(InputCommand).GetProperties())
            {
                if (!prop.CanWrite) continue;
                object value = prop.PropertyType == typeof(bool) ? true
                    : prop.PropertyType == typeof(int) ? (object)7
                    : prop.PropertyType == typeof(long) ? (object)9L
                    : (object)0.25f;
                prop.SetValue(input, value);
            }
            var gated = ElevatorMoveGateSystem.Gate(input, true, 0);
            foreach (var prop in typeof(InputCommand).GetProperties())
            {
                if (!prop.CanWrite) continue;
                if (prop.Name == nameof(InputCommand.Horizontal) || prop.Name == nameof(InputCommand.Vertical))
                {
                    Assert.AreEqual(0f, (float)prop.GetValue(gated), prop.Name + " — 잠겨 0");
                    continue;
                }
                Assert.AreEqual(prop.GetValue(input), prop.GetValue(gated), prop.Name + " — 그대로 복사");
            }
        }

        [Test]
        public void Gate_ClampsToSpeedFactor()
        {
            var gated = ElevatorMoveGateSystem.Gate(new InputCommand { Vertical = 1f, Grab = true }, false, 5);
            Assert.AreEqual(0.6f, new NVector2(gated.Horizontal, gated.Vertical).Length(), 1e-4f, "5kg = 1 − 0.08×5");
            Assert.AreEqual(0f, gated.Horizontal, 1e-6f, "방향은 그대로");
            Assert.IsTrue(gated.Grab);
        }

        [Test]
        public void Gate_AlreadyScaled_Unchanged()
        {
            //  클라가 이미 줄여 보낸 입력을 서버가 한 번 더 줄이면 클라 예측과 서버가 갈린다.
            var gated = ElevatorMoveGateSystem.Gate(new InputCommand { Vertical = 0.5f }, false, 5);
            Assert.AreEqual(0f, gated.Horizontal, 1e-6f);
            Assert.AreEqual(0.5f, gated.Vertical, 1e-6f);
        }

        [Test]
        public void Gate_EmptyHanded_Unchanged()
        {
            var gated = ElevatorMoveGateSystem.Gate(new InputCommand { Horizontal = 0.6f, Vertical = 0.8f }, false, 0);
            Assert.AreEqual(0.6f, gated.Horizontal, 1e-6f);
            Assert.AreEqual(0.8f, gated.Vertical, 1e-6f);
        }

        [Test]
        public void GateSystem_FrozenBody_ZeroesBufferedAndLastReceived_OthersKeepMove()
        {
            var f = BuildRule(0, "u1");
            var world = WorldStartingAt(f, 0);
            var gate = new ElevatorMoveGateSystem(f.Registry, f.Match, world);
            var inputs = new InputBufferSystem();
            string a = f.Match.State.PlayerOrder[0], b = f.Match.State.PlayerOrder[1];
            f.Match.State.Players[a].FreezeUntilTick = 100;

            var bufferA = f.Registry.Get(a).Get<InputBuffer>();
            var bufferB = f.Registry.Get(b).Get<InputBuffer>();
            inputs.Enqueue(bufferA, 50, new InputCommand { SequenceNumber = 1, Horizontal = 0.6f, Vertical = 0.8f });
            inputs.Enqueue(bufferB, 50, new InputCommand { SequenceNumber = 1, Horizontal = 0.6f, Vertical = 0.8f });
            bufferA.LastReceived = new InputCommand { Horizontal = 1f };
            gate.Tick(50, 0.02f);

            var ca = inputs.Consume(bufferA, 50);
            var cb = inputs.Consume(bufferB, 50);
            Assert.AreEqual(0f, ca.Horizontal); Assert.AreEqual(0f, ca.Vertical);
            Assert.AreEqual(0f, f.Registry.Get(a).Get<InputBuffer>().LastReceived.Horizontal, "유실 틱에 이어 쓰는 이동도 막는다");
            Assert.AreEqual(0.6f, cb.Horizontal, 1e-6f, "양성 대조 — 안 얼은 사람은 그대로");
            Assert.AreEqual(0.8f, cb.Vertical, 1e-6f);
        }

        // ---- 판 진행 ----

        [Test]
        public void MatchSystem_StartsAtGameplayStartTick()
        {
            var f = BuildRule(0, "u1");
            var world = WorldStartingAt(f, 20);
            var system = new ElevatorMatchSystem(f.Match, f.Registry, world, f.Clock);

            Step(system, 0, 19);
            Assert.AreEqual(LOP.Elevator.ElevatorPhase.Waiting, f.Match.State.Phase, "시작 틱 전");
            Assert.AreEqual(19L, f.Clock.LastTick);

            //  서버가 시작 틱을 건너뛰어도 엔진은 월드와 같은 시작 틱을 쓴다 — 문 여닫이와 닫힘 판정이 맞아야 한다.
            system.Tick(23, 0.02f);
            Assert.AreEqual(LOP.Elevator.ElevatorPhase.Live, f.Match.State.Phase);
            Assert.AreEqual(20L, f.Match.State.StartTick, "match.Start(world.GameplayStartTick)");
            Assert.AreEqual(20L + LOP.Elevator.ElevatorConfig.MatchTicks, f.Match.State.EndTick);
        }

        [Test]
        public void MatchSystem_GrabInput_PicksBox()
        {
            var f = BuildRule(0, "u1");
            var system = new ElevatorMatchSystem(f.Match, f.Registry, WorldStartingAt(f, 0), f.Clock);
            system.Tick(0, 0.02f);
            Assert.AreEqual(LOP.Elevator.ElevatorPhase.Live, f.Match.State.Phase, "전제: 판이 열렸다");

            string id = f.Match.State.PlayerOrder[0];
            var box = f.Match.State.Boxes[0];
            PlaceBody(f, id, box.Pos.X, 0f, box.Pos.Y);

            system.Tick(1, 0.02f);
            Assert.AreEqual(-1, f.Match.State.Players[id].CarriedBoxId, "양성 대조 — 들기 입력이 없으면 안 든다");

            f.Registry.Get(id).Get<InputBuffer>().Current = new InputCommand { Grab = true };
            system.Tick(2, 0.02f);
            Assert.AreEqual(box.Id, f.Match.State.Players[id].CarriedBoxId, "Grab이 켜진 틱에 발밑 짐을 든다");
            Assert.AreEqual(id, box.Holder);
        }

        [Test]
        public void MatchSystem_Overload_TeleportsRiders_IncrementsTeleportCount_ZeroVelocity()
        {
            var f = BuildRule(0, "u1");   // 사람 1 + 봇 3 = 4명, 정원 10
            var system = new ElevatorMatchSystem(f.Match, f.Registry, WorldStartingAt(f, 0), f.Clock);
            system.Tick(0, 0.02f);
            var state = f.Match.State;
            Assert.AreEqual(10, state.Capacity);

            //  1호기 안에 넷: 셋은 5kg씩(합 15 > 10), 하나는 빈손 — 빈손도 같이 튕긴다.
            var order = state.PlayerOrder;
            float[] xs = { -6.5f, -5.5f, -4.5f, -3.5f };
            for (int i = 0; i < order.Count; i++)
            {
                PlaceBody(f, order[i], xs[i], 0.25f, 5.5f);
                f.Registry.Get(order[i]).Get<GameFramework.World.Velocity>().Linear = new NVector3(1f, 0f, 2f);
                if (i == 3) continue;
                var box = new LOP.Elevator.ElevatorBox { Id = 900 + i, Pos = new NVector2(xs[i], 5.5f), Weight = 5, Floor = 99, Holder = order[i] };
                state.Boxes.Add(box);
                state.Players[order[i]].CarriedBoxId = box.Id;
            }

            long close = LOP.Elevator.ElevatorCycle.CloseTick(0, 0, 0);
            Step(system, 1, close - 1);
            foreach (var id in order)
            {
                Assert.AreEqual(0, f.Registry.Get(id).Get<GameFramework.World.Transform>().TeleportCount, "닫히기 전엔 안 옮긴다");
            }

            system.Tick(close, 0.02f);
            Assert.AreEqual(LOP.Elevator.ElevatorCloseResult.Overload, state.Cars[0].LastResult);
            for (int i = 0; i < order.Count; i++)
            {
                var body = f.Registry.Get(order[i]);
                var t = body.Get<GameFramework.World.Transform>();
                var to = LOP.Elevator.ElevatorLayout.EjectPosition(0, i, order.Count);
                Assert.AreEqual(1, t.TeleportCount, $"{i}번 — 순간 이동이라 클라가 녹이지 않는다");
                Assert.AreEqual(to.X, t.Position.X, 1e-4f);
                Assert.AreEqual(to.Y, t.Position.Z, 1e-4f);
                Assert.AreEqual(0.25f, t.Position.Y, 1e-6f, "높이는 그대로");
                Assert.AreEqual(NVector3.Zero, body.Get<GameFramework.World.Velocity>().Linear, "속도 0");
                Assert.AreEqual(close + LOP.Elevator.ElevatorConfig.FreezeTicks, state.Players[order[i]].FreezeUntilTick);
            }
            Assert.AreEqual(0, state.Players[order[0]].Score, "정원 초과는 점수 없음");
        }

        [Test]
        public void MatchSystem_AbsentHuman_DropsBox_BotStaysActive()
        {
            var f = BuildRule(0, "u1");
            var presence = new PlayerPresence();
            presence.Begin(new[] { "u1" });
            presence.MarkJoined("u1");
            presence.MarkMatchStarted();
            var system = new ElevatorMatchSystem(f.Match, f.Registry, WorldStartingAt(f, 0), f.Clock) { Presence = presence };
            var human = f.Match.State.PlayerOrder[0];
            PlaceBody(f, human, -2f, 0.25f, 0f);
            system.Tick(0, 0.02f);
            var box = new LOP.Elevator.ElevatorBox { Id = 900, Pos = new NVector2(-2f, 0f), Weight = 3, Floor = 99, Holder = human };
            f.Match.State.Boxes.Add(box);
            f.Match.State.Players[human].CarriedBoxId = 900;

            system.Tick(1, 0.02f);
            Assert.AreEqual(900, f.Match.State.Players[human].CarriedBoxId, "양성 대조 — 들어와 있으면 그대로 든다");
            presence.MarkLeft("u1");
            system.Tick(2, 0.02f);
            Assert.AreEqual(-1, f.Match.State.Players[human].CarriedBoxId, "나가면 짐을 발밑에 내려놓는다");
            Assert.IsFalse(box.Held);
        }

        // ---- 봇 채우기 · 스폰 ----

        [Test]
        public void BotFill_To4()
        {
            var fill = new TriGrabBotFill(() => 0, LOP.Elevator.ElevatorConfig.MinPlayersWithBots);
            Assert.AreEqual(3, fill.BotsToAdd(1));
            Assert.AreEqual(2, fill.BotsToAdd(2));
            Assert.AreEqual(0, fill.BotsToAdd(5), "사람이 더 많으면 안 채운다");

            var f = BuildRule(0, "u1");
            Assert.AreEqual(4, f.Creator.Created.Count);
            Assert.AreEqual(4, f.Match.State.PlayerOrder.Count);
            Assert.AreEqual("u1", f.Creator.Created[0].userId, "사람이 먼저");
            int bots = 0;
            for (int i = 0; i < f.Creator.Created.Count; i++)
            {
                var c = f.Creator.Created[i];
                if (MountedArcheryBots.IsBot(c.userId)) bots++;
                Assert.AreEqual(c.entityId, f.Match.State.PlayerOrder[i], "등록 순서 = 스폰 순서");
                var seat = LOP.Elevator.ElevatorLayout.SeatPosition(i);
                Assert.AreEqual(seat.X, c.position.x, 1e-4f, "출발 자리");
                Assert.AreEqual(seat.Y, c.position.z, 1e-4f);
                Assert.AreEqual(LOP.Elevator.ElevatorLayout.SeatYaw, c.rotation.y, 1e-4f, "엘리베이터 쪽을 본다");
            }
            Assert.AreEqual(3, bots);
            Assert.Greater(f.Match.State.Version, 0, "서 있는 모습을 판 시작 전에 보낸다");
        }

        // ---- 끝 · 등수 ----

        [Test]
        public void MatchOver_AfterGrace150()
        {
            Assert.IsFalse(ElevatorRuleSystem.MatchOver(-1, 9999), "Over가 아직");
            Assert.IsFalse(ElevatorRuleSystem.MatchOver(1000, 1149));
            Assert.IsTrue(ElevatorRuleSystem.MatchOver(1000, 1150));

            var f = BuildRule(0, "u1");
            Assert.AreEqual(4500L + 500L, f.Rule.MatchDurationTicks, "안전 상한 = 판 길이 + 500");
            Assert.IsFalse(f.Rule.IsResultSettled("u1"));

            var system = new ElevatorMatchSystem(f.Match, f.Registry, WorldStartingAt(f, 0), f.Clock);
            Step(system, 0, LOP.Elevator.ElevatorConfig.MatchTicks - 1);
            Assert.AreEqual(-1L, f.Clock.OverSinceTick, "판 끝 전");
            Assert.IsFalse(f.Rule.IsMatchOver);
            long over = LOP.Elevator.ElevatorConfig.MatchTicks;
            system.Tick(over, 0.02f);
            Assert.AreEqual(over, f.Clock.OverSinceTick, "Over가 된 틱을 적는다");
            Step(system, over + 1, over + 149);
            Assert.IsFalse(f.Rule.IsMatchOver, "여운 중");
            system.Tick(over + 150, 0.02f);
            Assert.IsTrue(f.Rule.IsMatchOver);
        }

        [Test]
        public void Outcome_PlacementsTies_PracticeBelow2Humans()
        {
            var f = BuildRule(0, "u1");
            var ids = f.Match.State.PlayerOrder;
            f.Match.State.Players[ids[0]].Score = 5;
            f.Match.State.Players[ids[1]].Score = 5;
            f.Match.State.Players[ids[2]].Score = 3;
            f.Match.State.Players[ids[3]].Score = 0;
            var outcome = f.Rule.ResolveOutcome();
            Assert.IsTrue(outcome.practice, "사람 하나면 연습");
            Assert.AreEqual(4, outcome.placements.Count);
            var byUser = new Dictionary<string, int>();
            foreach (var p in outcome.placements) byUser[p.userId] = p.placement;
            Assert.AreEqual(1, byUser["u1"]);
            Assert.AreEqual(1, byUser[MountedArcheryBots.UserIdFor(1)], "같은 점수는 공동");
            Assert.AreEqual(3, byUser[MountedArcheryBots.UserIdFor(2)], "공동 1위 다음은 3위");
            Assert.AreEqual(4, byUser[MountedArcheryBots.UserIdFor(3)]);

            Assert.IsFalse(BuildRule(0, "u1", "u2").Rule.ResolveOutcome().practice, "사람 둘이면 겨룬 판");
            Assert.IsTrue(ElevatorRuleSystem.IsPractice(1));
            Assert.IsFalse(ElevatorRuleSystem.IsPractice(2));
        }

        // ---- 방송 ----

        [Test]
        public void Broadcast_SendsOnVersionChange_AndResendsEvery25WhileLive()
        {
            var match = new LOP.Elevator.ElevatorMatch(1u);
            var s = new FakeSession { sessionId = "s1" };
            var sessions = new FakeSessions(); sessions.All.Add(s);
            var system = new ElevatorStateBroadcastSystem(match, sessions);
            int States() { int n = 0; foreach (var m in s.Sent) if (m is ElevatorStateToC) n++; return n; }

            system.Tick(1, 0.02f);
            Assert.AreEqual(0, s.Sent.Count, "판본 0은 안 보낸다");

            match.State.Version++;
            system.Tick(2, 0.02f);
            Assert.AreEqual(1, States());
            Assert.IsTrue(s.Reliable[0], "상태는 신뢰 전송");
            for (long t = 3; t <= 60; t++) system.Tick(t, 0.02f);
            Assert.AreEqual(1, States(), "Waiting에선 안 바뀌면 다시 안 보낸다");

            match.State.Version++;
            match.State.Phase = LOP.Elevator.ElevatorPhase.Live;
            system.Tick(100, 0.02f);
            Assert.AreEqual(2, States(), "판본이 바뀌면 바로");
            for (long t = 101; t < 100 + ElevatorStateBroadcastSystem.ResendTicks; t++) system.Tick(t, 0.02f);
            Assert.AreEqual(2, States(), "25틱 전엔 다시 안 보낸다");
            system.Tick(100 + ElevatorStateBroadcastSystem.ResendTicks, 0.02f);
            Assert.AreEqual(3, States(), "Live 중엔 25틱마다 다시");
            for (long t = 126; t <= 150; t++) system.Tick(t, 0.02f);
            Assert.AreEqual(4, States());

            s.isConnected = false;
            system.Tick(151, 0.02f);
            s.isConnected = true;
            system.Tick(152, 0.02f);
            Assert.AreEqual(5, States(), "끊겼다 돌아오면 같은 판본도 다시");
        }

        // ---- 봇 ----

        [Test]
        public void Bots_EnqueueThisTickInput_HumansUntouched()
        {
            var f = BuildRule(0, "u1");
            var matchSystem = new ElevatorMatchSystem(f.Match, f.Registry, WorldStartingAt(f, 0), f.Clock);
            var bots = new ElevatorBotSystem(f.Registry, f.Match, new InputBufferSystem(), new Seed(), MountedArcheryBots.IsBot);
            matchSystem.Tick(0, 0.02f);

            long t = 1;
            bots.Tick(t, 0.02f);
            var order = f.Match.State.PlayerOrder;
            Assert.AreEqual(0, f.Registry.Get(order[0]).Get<InputBuffer>().Commands.Count, "사람 몸에는 안 넣는다");
            for (int i = 1; i < order.Count; i++)
            {
                var buffer = f.Registry.Get(order[i]).Get<InputBuffer>();
                Assert.AreEqual(1, buffer.Commands.Count, "봇 몸마다 이번 틱 입력 하나");
                Assert.IsTrue(buffer.Commands.ContainsKey(t));
                Assert.AreEqual(1L, buffer.Commands[t].SequenceNumber);
            }
            bots.Tick(t + 1, 0.02f);
            Assert.AreEqual(2L, f.Registry.Get(order[1]).Get<InputBuffer>().Commands[t + 1].SequenceNumber, "차례 번호가 하나씩 오른다");
        }
    }
}
