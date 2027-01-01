using System.Collections.Generic;
using GameFramework;
using NUnit.Framework;

namespace LOP.Tests
{
    /// <summary>깎인 칸이 스냅에 실린다. 안 실리면 클라의 발판이 라운드마다 처음 자리로 돌아간다.</summary>
    public class ArcheryLostSnapTests
    {
        private sealed class RecordingSession : ISession
        {
            public readonly List<object> Sent = new List<object>();
            public RecordingSession(string userId) { this.userId = userId; }
            public string sessionId => "s-" + userId;
            public string userId { get; }
            public bool isConnected => true;
            public void Send<T>(T message, bool reliable = true) where T : IMessage => Sent.Add(message);
            public IMessage Receive() => null;
            public void Dispose() { }
        }

        private static GameFramework.World.Entity Body(string id)
        {
            var entity = new GameFramework.World.Entity(id);
            entity.Add(new GameFramework.World.Transform());
            entity.Add(new GameFramework.World.Velocity());
            return entity;
        }

        private static EntitySnap SnapOf(GameFramework.World.EntityRegistry registry, string entityId)
        {
            var manager = new SessionManager();
            var session = new RecordingSession("u1");
            manager.AddSession(session);
            new EntitySnapshotBroadcastSystem(registry, manager).Tick(1, 0.02f);
            foreach (var message in session.Sent)
            {
                if (message is EntitySnapsToC chunk)
                {
                    foreach (var snap in chunk.EntitySnaps)
                    {
                        if (snap.EntityId == entityId)
                        {
                            return snap;
                        }
                    }
                }
            }
            return null;
        }

        [Test]
        public void 깎인_칸을_점수와_따로_싣는다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var body = Body("archer");
            body.Add(new ArcheryScore { Gained = 26, Lost = 5 });
            registry.Add(body);

            var snap = SnapOf(registry, "archer");
            Assert.AreEqual(5, snap.ArcheryLost);
            Assert.AreEqual(21, snap.Score);
        }

        [TestCase(0, 3, 4, 4)]    // 셋째 라운드(3)를 다 썼다
        [TestCase(1, 3, 0, 4)]
        [TestCase(0, -1, 0, 0)]   // 아직 한 번도 안 채웠다
        public void 화살을_다_쓴_라운드와_남은_화살을_싣는다(int remaining, int round, int expected, int arrowsRound)
        {
            var registry = new GameFramework.World.EntityRegistry();
            var body = Body("archer");
            body.Add(new ArcheryQuiver { Remaining = remaining, RefilledWave = round });
            registry.Add(body);

            var snap = SnapOf(registry, "archer");
            Assert.AreEqual(expected, snap.ArcherySpentRound);
            Assert.AreEqual((arrowsRound, remaining), (snap.ArcheryArrowsRound, snap.ArcheryArrowsLeft));
        }
    }
}
