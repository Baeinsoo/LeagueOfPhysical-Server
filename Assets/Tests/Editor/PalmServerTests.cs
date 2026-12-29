using System.Collections.Generic;
using System.Reflection;
using LOP.Event.Entity;
using LOP.TriGrab.Palm;
using MessagePipe;
using NUnit.Framework;
using UnityEngine;
using VContainer;

namespace LOP.Tests
{
    /// <summary>손바닥 수련 서버 — 맵 27 배선, 룰(봇 채우기·끝·등수), 판 진행·방송·봇.</summary>
    public class PalmServerTests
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

        private sealed class FakeCreator : ICharacterCreator
        {
            private readonly GameFramework.World.EntityRegistry registry;
            public readonly List<CharacterCreationData> Created = new List<CharacterCreationData>();
            public FakeCreator(GameFramework.World.EntityRegistry registry) { this.registry = registry; }
            public void Create(CharacterCreationData data)
            {
                Created.Add(data);
                var e = new GameFramework.World.Entity(data.entityId);
                e.Add(new GameFramework.World.Transform { Position = new System.Numerics.Vector3(data.position.x, 0, data.position.z) });
                e.Add(new GameFramework.World.Ownership(data.userId));
                e.Add(new InputBuffer());
                registry.Add(e);
            }
        }

        private sealed class FakeSession : GameFramework.ISession
        {
            public string sessionId { get; set; } = "s1";
            public string userId { get; set; }
            public bool isConnected { get; set; } = true;
            public readonly List<GameFramework.IMessage> Sent = new List<GameFramework.IMessage>();
            public void Send<T>(T message, bool reliable = true) where T : GameFramework.IMessage => Sent.Add(message);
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
            public PalmMatch Match = new PalmMatch(1);
            public BrickWallRunClock Clock = new BrickWallRunClock();
            public PalmRuleSystem Rule;
        }

        private static Fixture BuildRule(int fillSwitch, params string[] humans)
        {
            var f = new Fixture();
            f.Creator = new FakeCreator(f.Registry);
            var spawner = new EntitySpawner(null, f.Registry, f.Creator, null, null,
                new FakePublisher<EntityCreated>(), new FakePublisher<EntityDestroyed>());
            var store = new FakeRoomDataStore { match = new Match { playerList = humans } };
            f.Rule = new PalmRuleSystem(store, spawner, f.Match, f.Clock,
                new TriGrabBotFill(() => fillSwitch, PalmConfig.MinPlayersWithBots));
            f.Rule.Initialize();
            return f;
        }

        private static int Answer(Fixture f, PalmPlayer p) => f.Match.Current(p).Value.Answer;

        //  먼저 끝낸 사람은 순위가 굳었다 — 남은 사람을 기다리는 동안 나가도 그대로다.
        [Test]
        public void 먼저_끝내고_나가도_1등이다()
        {
            var f = BuildRule(0, "u1", "u2");
            var winner = f.Match.Get(System.Linq.Enumerable.First(f.Registry.All,
                e => e.Get<GameFramework.World.Ownership>()?.OwnerId == "u1").Id);
            winner.Idx = f.Match.Height;
            winner.DoneTick = 100;
            Assert.IsFalse(f.Rule.IsDecided, "아직 한 명이 남았다");
            Assert.AreEqual(1, MatchSettlementTests.PlaceAfterLeaving(f.Rule, MatchSettlementTests.Joined("u1", "u2"), "u1"));
        }

        private System.Collections.IList PhaseList(LOPRunner runner, System.Type phase)
        {
            var systems = (System.Collections.IDictionary)typeof(GameFramework.Runner.RunnerBase)
                .GetField("_tickSystems", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(runner);
            return (System.Collections.IList)systems[phase];
        }

        private IObjectResolver BuildScope(int mapId, out LOPRunner runner)
        {
            var go = new GameObject("palm-scope-test");
            spawned.Add(go);
            runner = go.AddComponent<LOPRunner>();
            var registry = new GameFramework.World.EntityRegistry();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(registry);
            builder.Register<GameFramework.World.WorldEventBuffer>(Lifetime.Singleton);
            builder.RegisterInstance<IRoomDataStore>(new FakeRoomDataStore
            {
                match = new Match
                {
                    playerList = new[] { "a" },
                    rounds = new[] { new MatchRound { index = 0, gameModeId = 14, mapId = mapId } },
                },
            });
            builder.RegisterInstance<IMatchSeed>(new Seed());
            builder.RegisterInstance<GameFramework.ISessionManager>(new FakeSessions());
            builder.Register<GameFramework.World.IWorld>(
                c => new FakeWorld(c.Resolve<GameFramework.World.EntityRegistry>(), c.Resolve<GameFramework.World.WorldEventBuffer>()),
                Lifetime.Singleton);
            builder.RegisterInstance<ICharacterCreator>(new FakeCreator(registry));
            builder.RegisterInstance(new EntitySpawner(null, registry, new FakeCreator(registry), null, null,
                new FakePublisher<EntityCreated>(), new FakePublisher<EntityDestroyed>()));
            builder.Register<InputBufferSystem>(Lifetime.Singleton);
            builder.RegisterInstance(new PlayerPresence());
            TriGrabLifetimeScope.RegisterGame(builder, runner);
            return builder.Build();
        }

        // ---- 스코프 배선 ----

        [Test]
        public void MapId27_RegistersPalmSet_Only()
        {
            var container = BuildScope(PalmRuleSystem.PalmMapId, out var runner);
            Assert.IsInstanceOf<PalmRuleSystem>(container.Resolve<IGameRuleSystem>());
            var begin = PhaseList(runner, typeof(LOP.Event.LOPRunner.Update.Begin));
            var end = PhaseList(runner, typeof(LOP.Event.LOPRunner.Update.End));
            Assert.Contains(container.Resolve<PalmBotSystem>(), begin);
            Assert.Contains(container.Resolve<PalmMoveGateSystem>(), begin);
            Assert.Less(begin.IndexOf(container.Resolve<PalmBotSystem>()), begin.IndexOf(container.Resolve<PalmMoveGateSystem>()));
            Assert.Contains(container.Resolve<PalmMatchSystem>(), end);
            Assert.Contains(container.Resolve<PalmStateBroadcastSystem>(), end);
            Assert.Less(end.IndexOf(container.Resolve<PalmMatchSystem>()), end.IndexOf(container.Resolve<PalmStateBroadcastSystem>()));
            Assert.AreEqual(2, begin.Count, "다른 맵의 세트는 틱에 안 물린다");
            Assert.AreEqual(2, end.Count, "다른 맵의 세트는 틱에 안 물린다");
        }

        [Test]
        public void MapId24_KeepsBrickWallSystems()
        {
            var container = BuildScope(BrickWallSeats.BrickWallMapId, out var runner);
            CollectionAssert.AreEqual(new object[] { container.Resolve<BrickWallBotSystem>(), container.Resolve<BrickWallMoveGateSystem>() },
                PhaseList(runner, typeof(LOP.Event.LOPRunner.Update.Begin)));
            CollectionAssert.AreEqual(new object[] { container.Resolve<BrickWallMatchSystem>(), container.Resolve<BrickWallStateBroadcastSystem>() },
                PhaseList(runner, typeof(LOP.Event.LOPRunner.Update.End)));
        }

        [TestCase(BrickWallSeats.BrickWallMapId, typeof(BrickWallRuleSystem))]
        [TestCase(23, typeof(TriGrabRuleSystem))]
        public void OtherMaps_KeepTheirOwnRule(int mapId, System.Type rule)
        {
            var container = BuildScope(mapId, out var runner);
            Assert.IsInstanceOf(rule, container.Resolve<IGameRuleSystem>());
            foreach (var phase in new[] { typeof(LOP.Event.LOPRunner.Update.Begin), typeof(LOP.Event.LOPRunner.Update.End) })
                foreach (var system in PhaseList(runner, phase))
                    StringAssert.DoesNotContain("Palm", system.GetType().Name);
        }

        // ---- 룰 ----

        [Test]
        public void Rule_BotFillTo4()
        {
            var f = BuildRule(0, "u1");
            Assert.AreEqual(4, f.Creator.Created.Count);
            Assert.AreEqual(4, f.Match.Players.Count);
            int bots = 0;
            foreach (var c in f.Creator.Created) if (MountedArcheryBots.IsBot(c.userId)) bots++;
            Assert.AreEqual(3, bots);
            foreach (var c in f.Creator.Created)
            {
                var p = f.Match.Get(c.entityId);
                Assert.IsNotNull(p);
                var body = BrickWallSeats.BodyPos(p.Seat, 4);
                Assert.AreEqual(body.x, c.position.x, 1e-3f);
                Assert.AreEqual(body.z, c.position.z, 1e-3f);
                Assert.AreEqual(BrickWallSeats.BodyYaw(p.Seat, 4), c.rotation.y, 1e-3f);
            }
            Assert.Greater(f.Match.Version, 0);
        }

        [Test]
        public void MatchOver_AfterGrace()
        {
            long over = 1000;
            Assert.IsFalse(PalmRuleSystem.MatchOver(-1, 5000));
            Assert.IsFalse(PalmRuleSystem.MatchOver(over, over + PalmConfig.EndGraceTicks - 1));
            Assert.IsTrue(PalmRuleSystem.MatchOver(over, over + PalmConfig.EndGraceTicks));
            var f = BuildRule(0, "u1");
            Assert.IsFalse(f.Rule.IsMatchOver);
            f.Clock.OverSinceTick = 10; f.Clock.LastTick = 10 + PalmConfig.EndGraceTicks;
            Assert.IsTrue(f.Rule.IsMatchOver);
            Assert.Greater(f.Rule.MatchDurationTicks, PalmConfig.MatchCapTicks);
        }

        [Test]
        public void Outcome_Placements()
        {
            var f = BuildRule(0, "u1", "u2");
            f.Match.Start(0);
            string winnerEntity = f.Creator.Created.Find(c => c.userId == "u2").entityId;
            var winner = f.Match.Get(winnerEntity);
            long tick = 10;
            while (!winner.Done && tick < 100000)
            {
                f.Match.TrySwipe(winnerEntity, Answer(f, winner), tick++);
            }
            Assert.IsTrue(winner.Done);
            var outcome = f.Rule.ResolveOutcome();
            Assert.AreEqual(4, outcome.placements.Count, "봇도 원판과 같은 방식으로 담긴다");
            Assert.AreEqual(1, outcome.placements.Find(p => p.userId == "u2").placement);
            Assert.Greater(outcome.placements.Find(p => p.userId == "u1").placement, 1);
            Assert.IsFalse(outcome.practice);
            Assert.IsTrue(BuildRule(0, "u1").Rule.ResolveOutcome().practice, "혼자 봇과 하면 연습");
        }

        [Test]
        public void Practice_WhenFewerThanTwoHumans()
        {
            Assert.IsTrue(PalmRuleSystem.IsPractice(1));
            Assert.IsFalse(PalmRuleSystem.IsPractice(2));
        }

        // ---- 판 진행 · 이동 막기 · 방송 · 봇 ----

        [Test]
        public void MatchSystem_OpensAtStart_AppliesFireAsSwipe_EndsWhenAllDone()
        {
            var f = BuildRule(0, "u1");
            var world = new FakeWorld(f.Registry, new GameFramework.World.WorldEventBuffer()) { GameplayStartTick = 5 };
            var system = new PalmMatchSystem(f.Match, f.Registry, world, f.Clock);
            system.Tick(5 - 1, 0.02f);
            Assert.AreEqual(PalmPhase.Waiting, f.Match.Phase, "출발 틱 전에는 안 열린다");
            system.Tick(5, 0.02f);
            Assert.AreEqual(PalmPhase.Live, f.Match.Phase);
            Assert.AreEqual(5, f.Match.StartTick);

            var p = f.Match.Players[0];
            var entity = f.Registry.Get(p.EntityId);
            int answer = Answer(f, p);
            entity.Get<InputBuffer>().Current = new InputCommand { Fire = true, AimYaw = answer * 90f };
            system.Tick(5 + 1, 0.02f);
            Assert.AreEqual(1, p.Idx, "맞는 방향 쓸기는 한 칸 나아간다");
            entity.Get<InputBuffer>().Current = new InputCommand { Fire = false, AimYaw = 0f };
            int idx = p.Idx;
            system.Tick(5 + 2, 0.02f);
            Assert.AreEqual(idx, p.Idx, "Fire 없으면 안 쓴다");

            foreach (var q in f.Match.Players) { q.Idx = f.Match.Height; q.DoneTick = 5 + 3; }
            system.Tick(5 + 3, 0.02f);
            Assert.AreEqual(PalmPhase.Over, f.Match.Phase);
            Assert.AreEqual(5 + 3, f.Clock.OverSinceTick);
        }

        [Test]
        public void MatchSystem_UnsetStartTick_NeverOpens()
        {
            var f = BuildRule(0, "u1");
            var world = new FakeWorld(f.Registry, new GameFramework.World.WorldEventBuffer());
            Assert.AreEqual(long.MaxValue, world.GameplayStartTick, "기본값은 아직 모름");
            var system = new PalmMatchSystem(f.Match, f.Registry, world, f.Clock);
            system.Tick(1000, 0.02f);
            system.Tick(long.MaxValue - 1, 0.02f);
            Assert.AreEqual(PalmPhase.Waiting, f.Match.Phase);
        }

        // 사람이 끝까지 못 깨도 판은 엔진 상한에서 Over가 되어 등수가 나오고, 여운 뒤 끝난다.
        // 러너의 강제 종료(출발 틱 기준 MatchDurationTicks 초과)는 그보다 한참 뒤여야 한다 — 먼저 걸리면 여운·결과가 잘린다.
        [Test]
        public void RuleSystem_EndsAtCap_WhileHumanStillPlaying_BeforeRunnerForceEnd()
        {
            var f = BuildRule(0, "u1");
            const long gameplayStart = 5;
            var world = new FakeWorld(f.Registry, new GameFramework.World.WorldEventBuffer()) { GameplayStartTick = gameplayStart };
            var system = new PalmMatchSystem(f.Match, f.Registry, world, f.Clock);
            long start = gameplayStart;
            system.Tick(start, 0.02f);
            Assert.AreEqual(start, f.Match.StartTick);

            long capTick = start + PalmConfig.MatchCapTicks;
            system.Tick(capTick - 1, 0.02f);
            Assert.AreEqual(PalmPhase.Live, f.Match.Phase, "상한 한 틱 전엔 안 끝난다");
            Assert.IsFalse(f.Match.Players[0].Done, "사람은 아직 못 끝냈다");

            system.Tick(capTick, 0.02f);
            Assert.AreEqual(PalmPhase.Over, f.Match.Phase);
            Assert.AreEqual(capTick, f.Clock.OverSinceTick);
            Assert.AreEqual(f.Match.Players.Count, f.Match.Placements().Count, "못 끝낸 사람도 등수가 난다");

            long endTick = capTick + PalmConfig.EndGraceTicks;
            f.Clock.LastTick = endTick - 1;
            Assert.IsFalse(f.Rule.IsMatchOver, "여운 한 틱 전엔 안 끝난다");
            f.Clock.LastTick = endTick;
            Assert.IsTrue(f.Rule.IsMatchOver);

            // 러너가 쓰는 판정(LOPRunner.ShouldForceEnd)에 러너가 읽는 출발 틱 — MatchStartSystem이 world.GameplayStartTick에 꽂는 값 — 과
            // 룰의 제한 시간을 그대로 넣고, 틱을 하나씩 올리며 처음 참이 되는 틱을 관찰한다(식을 시험 안에서 다시 계산하지 않는다).
            long duration = f.Rule.MatchDurationTicks;
            long runnerStart = world.GameplayStartTick;
            long firstForceTick = -1;
            for (long t = runnerStart; t <= runnerStart + duration + 10; t++)
            {
                if (!LOPRunner.ShouldForceEnd(duration, true, t, runnerStart)) continue;
                firstForceTick = t;
                break;
            }
            Assert.Greater(firstForceTick, 0, "강제 종료 틱이 관찰된다");
            Assert.IsFalse(LOPRunner.ShouldForceEnd(duration, false, firstForceTick, runnerStart), "진행 중이 아니면 강제 종료 아님");
            Assert.AreEqual(351, firstForceTick - endTick, "강제 종료는 자연스러운 끝보다 351틱 뒤(여유 350 + 초과 판정 1)");
        }

        // 클라가 잠깐 멈추면 쓸기 입력이 서버에 늦게 닿아 그 틱이 이미 지나 있다(InputBufferSystem.PruneBefore가 버림).
        // 클라는 그 쓸기를 이미 그려 놓았으므로 버리면 지나간 제자가 되돌아온다. 짧게 늦은 쓸기는 받아 주되 도착한 서버 틱으로 적용한다(쓴 틱 소급은 이미 방송한 결과를 뒤집는다).
        [Test]
        public void MatchSystem_LateFire_WithinWindow_AppliedAtArrivalTick()
        {
            var f = BuildRule(0, "u1");
            var world = new FakeWorld(f.Registry, new GameFramework.World.WorldEventBuffer()) { GameplayStartTick = 0 };
            var system = new PalmMatchSystem(f.Match, f.Registry, world, f.Clock);
            system.Tick(0, 0.02f);

            var p = f.Match.Players[0];
            var buffer = f.Registry.Get(p.EntityId).Get<InputBuffer>();
            int answer = Answer(f, p);
            int wrong = (f.Match.Sequence.Question(1, 0).Answer + 1) % 3;
            buffer.LateCommands.Add(new KeyValuePair<long, InputCommand>(12, new InputCommand { Fire = true, AimYaw = answer * 90f }));
            buffer.LateCommands.Add(new KeyValuePair<long, InputCommand>(13, new InputCommand { Fire = false }));
            buffer.LateCommands.Add(new KeyValuePair<long, InputCommand>(14, new InputCommand { Fire = true, AimYaw = wrong * 90f }));
            buffer.LastSeenTick = 20;
            buffer.Current = null;
            system.Tick(20, 0.02f);

            Assert.AreEqual(1, p.Idx, "늦은 맞는 쓸기가 들어갔다");
            Assert.AreEqual(1, p.Miss, "늦은 틀린 쓸기도 들어갔다");
            Assert.AreEqual(20 + PalmConfig.StunTicks, p.StunUntilTick, "멈춤은 도착 틱(20)부터 센다");
            Assert.AreEqual(20, p.LastTick);
            Assert.AreEqual(20, p.InputTick, "서버가 본 입력 틱을 상태에 싣는다");
        }

        private static PalmMatchSystem OpenedSystem(Fixture f)
        {
            var world = new FakeWorld(f.Registry, new GameFramework.World.WorldEventBuffer()) { GameplayStartTick = 0 };
            var system = new PalmMatchSystem(f.Match, f.Registry, world, f.Clock);
            system.Tick(0, 0.02f);
            return system;
        }

        [Test]
        public void MatchSystem_SameLateFire_ResentOverTicks_AppliedOnce()
        {
            var f = BuildRule(0, "u1");
            var system = OpenedSystem(f);
            var p = f.Match.Players[0];
            var buffer = f.Registry.Get(p.EntityId).Get<InputBuffer>();
            int idx = p.Idx, answer = Answer(f, p);
            for (long t = 20; t < 23; t++)
            {
                buffer.LateCommands.Clear();
                buffer.LateCommands.Add(new KeyValuePair<long, InputCommand>(15, new InputCommand { Fire = true, AimYaw = answer * 90f }));
                buffer.Current = null;
                system.Tick(t, 0.02f);
            }
            Assert.AreEqual(idx + 1, p.Idx, "재전송으로 세 번 실려도 한 번만 지난다");
        }

        [Test]
        public void MatchSystem_SameLateWrongFire_ResentOverTicks_StunsOnce()
        {
            var f = BuildRule(0, "u1");
            var system = OpenedSystem(f);
            var p = f.Match.Players[0];
            var buffer = f.Registry.Get(p.EntityId).Get<InputBuffer>();
            int wrong = (Answer(f, p) + 1) % 3;
            for (long t = 20; t < 23; t++)
            {
                buffer.LateCommands.Clear();
                buffer.LateCommands.Add(new KeyValuePair<long, InputCommand>(15, new InputCommand { Fire = true, AimYaw = wrong * 90f }));
                buffer.Current = null;
                system.Tick(t, 0.02f);
            }
            Assert.AreEqual(1, p.Miss, "빗나감도 한 번만");
            Assert.AreEqual(20 + PalmConfig.StunTicks, p.StunUntilTick, "멈춤 끝은 첫 도착 틱 기준, 재전송이 늘리지 않는다");
        }

        [Test]
        public void MatchSystem_OlderLateFire_AfterNewerOne_Ignored()
        {
            var f = BuildRule(0, "u1");
            var system = OpenedSystem(f);
            var p = f.Match.Players[0];
            var buffer = f.Registry.Get(p.EntityId).Get<InputBuffer>();
            int idx = p.Idx, answer = Answer(f, p);
            buffer.LateCommands.Add(new KeyValuePair<long, InputCommand>(15, new InputCommand { Fire = true, AimYaw = answer * 90f }));
            system.Tick(20, 0.02f);
            Assert.AreEqual(idx + 1, p.Idx);

            buffer.LateCommands.Clear();
            buffer.LateCommands.Add(new KeyValuePair<long, InputCommand>(14, new InputCommand { Fire = true, AimYaw = answer * 90f }));
            system.Tick(21, 0.02f);
            Assert.AreEqual(idx + 1, p.Idx, "이미 15를 받은 뒤 온 14는 버린다");
        }

        [Test]
        public void MatchSystem_LateFire_ThroughRealInputBufferPath_AppliedOnce()
        {
            var f = BuildRule(0, "u1");
            var system = OpenedSystem(f);
            var p = f.Match.Players[0];
            var buffer = f.Registry.Get(p.EntityId).Get<InputBuffer>();
            var ibs = new InputBufferSystem();
            int idx = p.Idx, answer = Answer(f, p);

            //  틱 15 입력이 틱 20에 닿았다 — 지각 판정이 LateCommands로 옮긴다
            ibs.Enqueue(buffer, 15, new InputCommand { SequenceNumber = 1, Fire = true, AimYaw = answer * 90f });
            ibs.PruneBefore(buffer, 20);
            buffer.Current = null;
            system.Tick(20, 0.02f);
            Assert.AreEqual(idx + 1, p.Idx);

            //  같은 틱 15가 redundancy로 다시 실려 오면 Enqueue가 다시 받고(처리 시퀀스는 Consume 때만 오른다) 또 지각으로 나온다
            ibs.Enqueue(buffer, 15, new InputCommand { SequenceNumber = 1, Fire = true, AimYaw = answer * 90f });
            ibs.PruneBefore(buffer, 21);
            buffer.Current = null;
            system.Tick(21, 0.02f);
            Assert.AreEqual(idx + 1, p.Idx, "다시 실려도 한 번만");
        }

        [Test]
        public void MatchSystem_LateFire_BeyondWindow_Ignored()
        {
            var f = BuildRule(0, "u1");
            var world = new FakeWorld(f.Registry, new GameFramework.World.WorldEventBuffer()) { GameplayStartTick = 0 };
            var system = new PalmMatchSystem(f.Match, f.Registry, world, f.Clock);
            system.Tick(0, 0.02f);

            var p = f.Match.Players[0];
            var buffer = f.Registry.Get(p.EntityId).Get<InputBuffer>();
            int answer = Answer(f, p);
            buffer.LateCommands.Add(new KeyValuePair<long, InputCommand>(
                40 - PalmConfig.LateSwipeTicks - 1, new InputCommand { Fire = true, AimYaw = answer * 90f }));
            buffer.LastSeenTick = 39;
            system.Tick(40, 0.02f);

            Assert.AreEqual(0, p.Idx, "너무 늦은 쓸기는 버린다");
            Assert.AreEqual(39, p.InputTick, "버렸어도 본 것이다 - 클라가 예측을 거둔다");
        }

        [Test]
        public void 나간_사람은_판_엔진에서_비활성이고_봇은_늘_활성()
        {
            var f = BuildRule(0, "u1");
            var world = new FakeWorld(f.Registry, new GameFramework.World.WorldEventBuffer()) { GameplayStartTick = 0 };
            var presence = new PlayerPresence();
            presence.Begin(new[] { "u1" });
            presence.MarkJoined("u1");
            presence.MarkMatchStarted();
            var system = new PalmMatchSystem(f.Match, f.Registry, world, f.Clock) { Presence = presence };
            PalmPlayer human = null;
            foreach (var p in f.Match.Players)
                if (f.Registry.Get(p.EntityId).Get<GameFramework.World.Ownership>()?.OwnerId == "u1") human = p;
            Assert.IsNotNull(human);

            system.Tick(0, 0.02f);
            Assert.IsTrue(human.Active, "양성 대조 - 들어와 있으면 활성");
            presence.MarkLeft("u1");
            system.Tick(1, 0.02f);
            Assert.IsFalse(human.Active, "나가면 비활성");
            int inactive = 0;
            foreach (var p in f.Match.Players) if (!p.Active) inactive++;
            Assert.AreEqual(1, inactive, "봇은 늘 활성");
            presence.MarkJoined("u1");
            system.Tick(2, 0.02f);
            Assert.IsTrue(human.Active, "돌아오면 다시 활성");
        }

        [Test]
        public void MoveGate_ZeroesMoveKeepsFire()
        {
            var f = BuildRule(0, "u1");
            var gate = new PalmMoveGateSystem(f.Registry, f.Match);
            var buffer = f.Registry.Get(f.Match.Players[0].EntityId).Get<InputBuffer>();
            buffer.Commands[3] = new InputCommand { Horizontal = 1f, Vertical = -1f, Fire = true, AimYaw = 90f, SequenceNumber = 9 };
            gate.Tick(3, 0.02f);
            var c = buffer.Commands[3];
            Assert.AreEqual(0f, c.Horizontal); Assert.AreEqual(0f, c.Vertical);
            Assert.IsTrue(c.Fire); Assert.AreEqual(90f, c.AimYaw); Assert.AreEqual(9, c.SequenceNumber);
        }

        [Test]
        public void Broadcast_OncePerVersion_ReconnectedGetsAgain()
        {
            var match = new PalmMatch(1);
            var s = new FakeSession();
            var sessions = new FakeSessions(); sessions.All.Add(s);
            var system = new PalmStateBroadcastSystem(match, sessions);
            int States() { int n = 0; foreach (var m in s.Sent) if (m is PalmTrainingStateToC) n++; return n; }

            system.Tick(1, 0.02f);
            Assert.AreEqual(0, States(), "판본 0은 안 보낸다");
            match.AddPlayer("e1");
            system.Tick(2, 0.02f); system.Tick(3, 0.02f);
            Assert.AreEqual(1, States());
            match.AddPlayer("e2");
            system.Tick(4, 0.02f);
            Assert.AreEqual(2, States());
            s.isConnected = false; system.Tick(5, 0.02f);
            s.isConnected = true; system.Tick(6, 0.02f);
            Assert.AreEqual(3, States(), "끊겼다 돌아오면 같은 판본도 다시");
        }

        [Test]
        public void BotSystem_EventuallySwipesCorrectlyMostly_AndOnlyBots()
        {
            var f = BuildRule(0, "u1");
            f.Match.Start(0);
            var system = new PalmBotSystem(f.Registry, f.Match, new InputBufferSystem(), new Seed(), MountedArcheryBots.IsBot);
            var match = new PalmMatchSystem(f.Match, f.Registry, new FakeWorld(f.Registry, new GameFramework.World.WorldEventBuffer()) { GameplayStartTick = 0 }, f.Clock);
            for (long t = 1; t <= 400; t++)
            {
                system.Tick(t, 0.02f);
                foreach (var pl in f.Match.Players)
                {
                    var b = f.Registry.Get(pl.EntityId).Get<InputBuffer>();
                    if (b.Commands.TryGetValue(t, out var cmd)) b.Current = cmd;
                }
                match.Tick(t, 0.02f);
            }
            var human = f.Creator.Created.Find(c => c.userId == "u1").entityId;
            Assert.AreEqual(0, f.Match.Get(human).Idx, "사람 몸엔 입력을 안 넣는다");
            foreach (var c in f.Creator.Created)
            {
                if (c.entityId == human) continue;
                Assert.Greater(f.Match.Get(c.entityId).Idx, 2, "봇은 8초 동안 여러 명을 지난다");
            }
        }

        [Test]
        public void Broadcast_LiveResendsEvery25Ticks_NotBefore_NotWhenNotLive()
        {
            var match = new PalmMatch(1);
            match.AddPlayer("e1");
            var s = new FakeSession();
            var sessions = new FakeSessions(); sessions.All.Add(s);
            var system = new PalmStateBroadcastSystem(match, sessions);
            int States() { int n = 0; foreach (var m in s.Sent) if (m is PalmTrainingStateToC) n++; return n; }

            system.Tick(100, 0.02f);
            Assert.AreEqual(1, States());
            system.Tick(100 + PalmStateBroadcastSystem.ResendTicks + 5, 0.02f);
            Assert.AreEqual(1, States(), "판이 안 열렸으면 주기 재전송 없음");

            match.Start(200);   // 판본이 올라 즉시 한 번
            system.Tick(200, 0.02f);
            Assert.AreEqual(2, States());
            system.Tick(200 + PalmStateBroadcastSystem.ResendTicks - 1, 0.02f);
            Assert.AreEqual(2, States(), "25틱 전엔 안 보낸다");
            system.Tick(200 + PalmStateBroadcastSystem.ResendTicks, 0.02f);
            Assert.AreEqual(3, States(), "상태가 같아도 25틱 뒤 다시");
            system.Tick(200 + PalmStateBroadcastSystem.ResendTicks + 1, 0.02f);
            Assert.AreEqual(3, States());
        }

        [Test]
        public void BotSystem_NeverFiresBeforeStunEnds()
        {
            var f = BuildRule(0, "u1");
            f.Match.Start(0);
            var system = new PalmBotSystem(f.Registry, f.Match, new InputBufferSystem(), new Seed(), MountedArcheryBots.IsBot);
            foreach (var pl in f.Match.Players) pl.StunUntilTick = 200;
            for (long t = 1; t < 200; t++) system.Tick(t, 0.02f);
            foreach (var c in f.Creator.Created)
            {
                var b = f.Registry.Get(c.entityId).Get<InputBuffer>();
                foreach (var kv in b.Commands) Assert.IsFalse(kv.Value.Fire, "멈춤 중(틱 " + kv.Key + ")엔 쓰지 않는다");
            }
            bool fired = false;
            for (long t = 200; t < 300; t++) system.Tick(t, 0.02f);
            foreach (var c in f.Creator.Created)
                foreach (var kv in f.Registry.Get(c.entityId).Get<InputBuffer>().Commands) if (kv.Value.Fire) fired = true;
            Assert.IsTrue(fired, "양성 대조: 멈춤이 풀리면 쓴다");
        }

        [Test]
        public void Placements_TwoFinishersSameTick_ShareFirst()
        {
            var f = BuildRule(0, "u1", "u2");
            f.Match.Start(0);
            for (int i = 0; i < 2; i++) { var p = f.Match.Players[i]; p.Idx = f.Match.Height; p.DoneTick = 500; }
            var places = f.Match.Placements();
            Assert.AreEqual(1, places[0].place);
            Assert.AreEqual(1, places[1].place, "같은 틱 완주는 공동 1위");
            Assert.AreEqual(3, places[2].place, "다음은 3위");
        }
    }
}
