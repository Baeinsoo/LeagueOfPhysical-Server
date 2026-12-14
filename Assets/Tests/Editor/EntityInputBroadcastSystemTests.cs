using System.Collections.Generic;
using NUnit.Framework;

namespace LOP.Tests
{
    /// <summary>남의 입력 되뿌리기 — 받는 클라가 남의 몸을 굴리는 데 쓰는 값이 빠지지 않는가.</summary>
    public class EntityInputBroadcastSystemTests
    {
        sealed class FakeSession : GameFramework.ISession
        {
            public string sessionId { get; set; }
            public string userId { get; set; }
            public bool isConnected { get; set; } = true;
            public readonly List<GameFramework.IMessage> Sent = new List<GameFramework.IMessage>();
            public void Send<T>(T message, bool reliable = true) where T : GameFramework.IMessage => Sent.Add(message);
            public GameFramework.IMessage Receive() => null;
            public void Dispose() { }
        }

        sealed class FakeSessions : GameFramework.ISessionManager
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

        //  받는 클라의 스카이다이브 월드는 Posing으로 "낙하 → 자세" 전이를 하고, Glide로 패러세일을 편다.
        //  이 셋이 빠지면 남의 몸이 영영 선 채로 낙하해 패러세일·자세가 안 보인다(12-14 두 클라로 확인).
        [Test]
        public void 스카이다이브_자세_입력을_되뿌린다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = new GameFramework.World.Entity("7");
            diver.Add(new InputBuffer { Current = new InputCommand { Posing = true, Glide = true, Posture = 0.6f } });
            registry.Add(diver);
            var session = new FakeSession { sessionId = "s1" };
            var sessions = new FakeSessions();
            sessions.All.Add(session);

            new EntityInputBroadcastSystem(registry, sessions).Tick(10, 0.02f);

            var message = (EntityInputsToC)session.Sent[0];
            var sent = message.Entities[0].RecentInputs[0].InputCommand;
            Assert.IsTrue(sent.Posing);
            Assert.IsTrue(sent.Glide);
            Assert.AreEqual(0.6f, sent.Posture, 1e-6f);
        }
    }
}
