using System;
using System.Collections.Generic;
using System.Reflection;
using GameFramework;
using GameFramework.Runner;
using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    /// <summary>선수 소개와 3·2·1 동안은 판이 안 보인다 — 그동안 칠 수도 없고 조준 시간도 흐르지 않아야 한다.</summary>
    public class PanchigiTurnSystemStartTests
    {
        private const double Interval = 0.02;
        private const long Start = 1000;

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

        private sealed class FakeTicks : ITickUpdater
        {
            public event Action<long> onTick { add { } remove { } }
            public long tick => 0;
            public double interval => Interval;
            public double elapsedTime => 0;
            public long processibleTick => 0;
            public double deltaTime => Interval;
            public int catchUpCappedCount => 0;
            public long maxTicksBehind => 0;
            public bool isFaulted => false;
            public long faultedTick => 0;
            public void Run(long tick, double interval, double elapsedTime) { }
            public void Stop() { }
        }

        private GameObject boardObject;
        private PanchigiWorld world;
        private FakeSession session;
        private PanchigiTurnSystem system;
        private long window;

        [SetUp]
        public void SetUp()
        {
            var md = CardRushScopeWiringTests.RealMasterData();
            window = (long)(md.Tables.TbPanchigiConfig.GetOrDefault(1).AimTimeoutSec / Interval);

            boardObject = new GameObject("board", typeof(BoxCollider), typeof(PanchigiBoard));
            var slot = new GameObject("slot").transform;
            slot.SetParent(boardObject.transform);
            typeof(PanchigiBoard).GetField("formations", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(
                boardObject.GetComponent<PanchigiBoard>(),
                new[] { new PanchigiBoard.Formation { name = md.Tables.TbPanchigiSetup.GetOrDefault(2).Formation, slots = new[] { slot } } });

            var registry = new GameFramework.World.EntityRegistry();
            world = new PanchigiWorld(registry, new GameFramework.World.WorldEventBuffer()) { GameplayStartTick = long.MaxValue };
            var rooms = new FakeRooms { match = new Match { playerList = new[] { "u1", "u2" } } };
            session = new FakeSession { sessionId = "s1", userId = "u1" };
            var sessions = new FakeSessions();
            sessions.All.Add(session);

            system = new PanchigiTurnSystem(new FakeTicks(), rooms, sessions, registry, md, new PanchigiBoardLocator(), world);
            system.Begin(new[] { "p1", "p2" }, new[] { "coin" });

            //  시작 배치의 동전이 멎고 나서야 첫 사람이 조준에 들어간다 — 출발 전에 끝나 있어야 한다.
            int rest = md.Tables.TbPanchigiConfig.GetOrDefault(1).RestTicks;
            Assert.Less(rest, Start - 1);
            for (int t = 1; t <= rest; t++) system.Tick(t, 0.02f);
            Assert.AreEqual("p1", Last.CurrentEntityId);
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(boardObject);

        private PanchigiStateToC Last => (PanchigiStateToC)session.Sent[session.Sent.Count - 1];

        [Test]
        public void 출발하기_전에는_내_차례여도_못_친다()
        {
            Assert.IsFalse(system.CanStrike("u1"), "출발 시각을 아직 모른다");

            world.GameplayStartTick = Start;
            system.Tick(Start - 1, 0.02f);
            Assert.IsFalse(system.CanStrike("u1"), "소개와 3·2·1 중");

            system.Tick(Start, 0.02f);
            Assert.IsTrue(system.CanStrike("u1"));
            Assert.IsFalse(system.CanStrike("u2"));
        }

        [Test]
        public void 로딩과_소개가_길어도_첫_사람의_조준_시간은_출발부터_센다()
        {
            long start = window * 3;
            system.Tick(window * 2, 0.02f);
            world.GameplayStartTick = start;
            system.Tick(window * 2 + 1, 0.02f);

            Assert.AreEqual("p1", Last.CurrentEntityId);
            Assert.AreEqual(start + window, Last.AimDeadlineTick, "출발이 정해지면 마감을 다시 알린다");

            system.Tick(start + window - 1, 0.02f);
            Assert.AreEqual(0, Last.Players[0].Rolls.Count);

            system.Tick(start + window, 0.02f);
            Assert.Greater(Last.Players[0].Rolls.Count, 0, "마감이 지나면 그대로 0점 처리된다");
        }
    }
}
