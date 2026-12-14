using System.Collections.Generic;
using GameFramework;
using NUnit.Framework;

namespace LOP.Tests
{
    /// <summary>
    /// 늦은 날갯짓 2단계(spec 2026-12-14 §9): 스냅이 날갯짓·대시마다 "서버가 결론 냈다" 비트를 싣는다.
    /// 안 실리면 클라는 서버가 이미 처리한 날갯짓도 미결로 보고 되감을 때 한 번 더 넣는다.
    /// </summary>
    public class FlappyLateFlapSnapTests
    {
        private const long SnapTick = 100;

        private sealed class RecordingSession : ISession
        {
            public readonly List<object> Sent = new List<object>();
            public string sessionId => "s-u1";
            public string userId => "u1";
            public bool isConnected => true;
            public void Send<T>(T message, bool reliable = true) where T : IMessage => Sent.Add(message);
            public IMessage Receive() => null;
            public void Dispose() { }
        }

        private static GameFramework.World.Entity Body(string id, InputBuffer buffer)
        {
            var entity = new GameFramework.World.Entity(id);
            entity.Add(new GameFramework.World.Transform());
            entity.Add(new GameFramework.World.Velocity());
            entity.Add(buffer);
            return entity;
        }

        private static EntitySnap SnapOf(GameFramework.World.EntityRegistry registry, string entityId)
        {
            var manager = new SessionManager();
            var session = new RecordingSession();
            manager.AddSession(session);
            new EntitySnapshotBroadcastSystem(registry, manager).Tick(SnapTick, 0.02f);
            foreach (var message in session.Sent)
            {
                if (message is EntitySnapsToC chunk)
                {
                    foreach (var snap in chunk.EntitySnaps)
                    {
                        if (snap.EntityId == entityId) return snap;
                    }
                }
            }
            return null;
        }

        [Test]
        public void 결론_난_날갯짓과_대시를_비트로_싣는다()
        {
            var buffer = new InputBuffer { LateOneShotWindow = 10 };
            buffer.Flaps.Resolved[SnapTick] = OneShotOutcome.OnTime;
            buffer.Flaps.Resolved[SnapTick - 3] = OneShotOutcome.Rescued;
            buffer.Dashes.Resolved[SnapTick - 1] = OneShotOutcome.Expired;
            var registry = new GameFramework.World.EntityRegistry();
            registry.Add(Body("bird-1", buffer));

            var snap = SnapOf(registry, "bird-1");

            Assert.AreEqual((1u << 0) | (1u << 3), snap.JumpSettledBits);
            Assert.AreEqual(1u << 1, snap.DashSettledBits);
            Assert.IsTrue(snap.LateAcks, "비트를 실었다는 표시 — 없으면 클라가 0을 \"결론 남\"으로 본다");
        }

        [Test]
        public void 늦은_날갯짓을_안_켠_몸은_0()
        {
            var buffer = new InputBuffer();
            buffer.Flaps.Resolved[SnapTick] = OneShotOutcome.OnTime;
            var registry = new GameFramework.World.EntityRegistry();
            registry.Add(Body("bot-1", buffer));

            var snap = SnapOf(registry, "bot-1");

            Assert.AreEqual(0u, snap.JumpSettledBits);
            Assert.AreEqual(0u, snap.DashSettledBits);
            Assert.IsFalse(snap.LateAcks);
        }
    }
}
