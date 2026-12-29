using System;
using System.Collections.Generic;
using GameFramework;
using MessagePipe;
using NUnit.Framework;

namespace LOP.Tests
{
    /// <summary>출발 틱 = 확정한 틱 + 선수 소개 시간 + 3초. 소개 시간은 그 순간 경기장에 선 선수 수(봇 포함)로 정해진다.</summary>
    public class MatchStartSystemTests
    {
        private sealed class FakeRooms : IRoomDataStore
        {
            public Room room { get; set; }
            public Match match { get; set; }
            public MatchOutcome outcome { get; set; }
            public IReadOnlyDictionary<string, PlayerLookDto> looks { get; set; }
            public void Clear() { }
        }

        private sealed class FakeSession : ISession
        {
            public string sessionId { get; set; }
            public string userId { get; set; }
            public bool isConnected { get; set; } = true;
            public readonly List<IMessage> Sent = new List<IMessage>();
            public void Send<T>(T message, bool reliable = true) where T : IMessage => Sent.Add(message);
            public IMessage Receive() => null;
            public void Dispose() { }
        }

        private sealed class FakeSessions : ISessionManager
        {
            public readonly List<ISession> All = new List<ISession>();
            public IReadOnlyCollection<ISession> GetAllSessions() => All;
            public void AddSession(ISession session) => All.Add(session);
            public void RemoveSession(ISession session) => All.Remove(session);
            public ISession GetSessionById(string sessionId) => throw new NotImplementedException();
            public ISession GetSessionByUserId(string userId) => throw new NotImplementedException();
            public T GetSessionById<T>(string sessionId) where T : ISession => throw new NotImplementedException();
            public T GetSessionByUserId<T>(string userId) where T : ISession => throw new NotImplementedException();
            public bool TryGetSessionById(string sessionId, out ISession session) => throw new NotImplementedException();
            public bool TryGetSessionByUserId<T>(string userId, out T session) where T : ISession => throw new NotImplementedException();
            public void RemoveSessionById(string sessionId) => throw new NotImplementedException();
            public void RemoveSessionByUserId(string userId) => throw new NotImplementedException();
        }

        private sealed class FakeWorld : GameFramework.World.IWorld
        {
            public GameFramework.World.EntityRegistry EntityRegistry { get; } = new GameFramework.World.EntityRegistry();
            public GameFramework.World.WorldEventBuffer EventBuffer => null;
            public long GameplayStartTick { get; set; } = long.MaxValue;
            public long? FirstSavedTick => null;
            public long? LatestSavedTick => null;
            public void Tick(long tick, float deltaTime) { }
            public void SaveState(long tick) { }
            public bool LoadState(long tick) => false;
            public bool TryGetSavedMotion(long tick, string entityId, out GameFramework.Netcode.EntitySnapshot motion)
            {
                motion = default;
                return false;
            }
        }

        private sealed class ReadyChannel : ISubscriber<ClientMessage<MatchReadyToS>>, IDisposable
        {
            private IMessageHandler<ClientMessage<MatchReadyToS>> handler;
            public IDisposable Subscribe(IMessageHandler<ClientMessage<MatchReadyToS>> h, params MessageHandlerFilter<ClientMessage<MatchReadyToS>>[] filters)
            {
                handler = h;
                return this;
            }
            public void Send(ISession from) => handler.Handle(new ClientMessage<MatchReadyToS>(from, new MatchReadyToS()));
            public void Dispose() { }
        }

        private static (MatchStartSystem system, FakeWorld world, FakeSession me, ReadyChannel ready) Make(int gameModeId, int bodies)
        {
            var world = new FakeWorld();
            for (int i = 0; i < bodies; i++)
            {
                var e = new GameFramework.World.Entity("p" + i);
                e.Add(new PlayerLook(null, "선수 " + i, 1));
                world.EntityRegistry.Add(e);
            }
            //  선수가 아닌 것(상자·아이템)은 세지 않는다.
            world.EntityRegistry.Add(new GameFramework.World.Entity("crate"));

            var rooms = new FakeRooms
            {
                match = new Match { playerList = new[] { "me" }, rounds = new[] { new MatchRound { gameModeId = gameModeId } } },
            };
            var me = new FakeSession { sessionId = "s", userId = "me" };
            var sessions = new FakeSessions();
            sessions.All.Add(me);
            var ready = new ReadyChannel();
            var system = new MatchStartSystem(rooms, sessions, world, ready);
            ((VContainer.Unity.IInitializable)system).Initialize();
            return (system, world, me, ready);
        }

        [TestCase(11, 8, 525)]
        [TestCase(12, 8, 525)]
        [TestCase(11, 2, 255)]
        [TestCase(13, 8, 525)]
        [TestCase(99, 8, 250)]
        public void 준비되면_선수_소개만큼_뒤에_출발한다(int gameModeId, int bodies, long lead)
        {
            var (system, world, me, ready) = Make(gameModeId, bodies);
            system.Tick(1000, 0.02f);
            Assert.AreEqual(long.MaxValue, world.GameplayStartTick);

            ready.Send(me);
            system.Tick(1001, 0.02f);

            Assert.AreEqual(1001 + lead, world.GameplayStartTick);
            Assert.AreEqual(1001 + lead, ((MatchStartToC)me.Sent[me.Sent.Count - 1]).StartTick);
        }

        [Test]
        public void 확정한_뒤_선수가_사라져도_출발은_그대로다()
        {
            var (system, world, me, ready) = Make(11, 8);
            ready.Send(me);
            system.Tick(1000, 0.02f);
            world.EntityRegistry.Remove("p3");
            system.Tick(1001, 0.02f);
            Assert.AreEqual(1525, world.GameplayStartTick);
        }

        [Test]
        public void 대기_상한으로_떠나도_소개_시간은_같다()
        {
            var (system, world, _, _) = Make(11, 8);
            long tick = 1000;
            system.Tick(tick, 0.02f);
            //  상한은 환경(로컬·실서비스)마다 달라 확정될 때까지 민다.
            while (world.GameplayStartTick == long.MaxValue && tick < 40000) system.Tick(++tick, 0.02f);
            Assert.AreEqual(tick + 525, world.GameplayStartTick);
        }
    }
}
