using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    /// <summary>줍기·깨기는 누가 했는지와 함께만 적힌다 — 방송 시스템이 그 사실을 사건으로 내보낸다.</summary>
    public class KnockbackPickupFactsTests
    {
        sealed class FakeSink : GameFramework.World.IEventSink
        {
            public readonly List<GameFramework.World.WorldEvent> Got = new List<GameFramework.World.WorldEvent>();
            public void Emit(IReadOnlyList<GameFramework.World.WorldEvent> events) => Got.AddRange(events);
        }

        static KnockbackConfig Always() => new KnockbackConfig(120f, 6f, 10f, 12f, 2f, 0.5f, 5f, 11f, 30f, 18f, 0.3f, 0.55f, 3, 0.95f, 0.26f, 1.2f, 12, 6f, 0.2f, 0.5f, 0.3f, 0.1f, 0.2f, 0.8f, 8f,
            new List<MountedArcheryZoneStageConfig>(), itemsEnabled: 1, capsuleEmptyChance: 0f);

        [Test]
        public void TakeItem_RecordsTaker_And_RemovesItem()
        {
            var state = new KnockbackMatchState();
            int cap = state.AddCapsule(new Vector2(2f, 3f), 0);
            Assert.IsTrue(state.BreakCapsule(cap, 10, new System.Random(1), Always(), "shooter"));
            var picks = new List<KnockbackPickupEvent>(state.PendingPickups);
            Assert.AreEqual(1, picks.Count);
            Assert.AreEqual(("shooter", KnockbackPickupSource.Capsule, cap), (picks[0].actorId, picks[0].source, picks[0].id));

            Assert.AreEqual(1, state.Items.Count, "빈 캡슐 확률 0");
            var item = state.Items[0];
            state.TakeItem(item.Id, "taker");
            Assert.AreEqual(0, state.Items.Count);
            var last = state.PendingPickups[state.PendingPickups.Count - 1];
            Assert.AreEqual(("taker", KnockbackPickupSource.Item, (int)item.Kind, item.Id), (last.actorId, last.source, last.itemKind, last.id));
        }

        [Test]
        public void TakeCrate_RecordsBombPickup()
        {
            var state = new KnockbackMatchState();
            var crate = state.AnnounceCrate(5, new Vector2(1f, -1f));
            state.TakeCrate("p");
            Assert.IsNull(state.Crate);
            Assert.AreEqual(1, state.PendingPickups.Count);
            var e = state.PendingPickups[0];
            Assert.AreEqual(("p", KnockbackPickupSource.Crate, (int)KnockbackItemKind.Bomb, crate.Id), (e.actorId, e.source, e.itemKind, e.id));
        }

        [Test]
        public void Broadcast_EmitsPendingPickups_Once()
        {
            var state = new KnockbackMatchState();
            state.AnnounceCrate(5, Vector2.zero);
            state.TakeCrate("p");
            var sink = new FakeSink();
            var system = new KnockbackStateBroadcastSystem(state, new GameFramework.World.EntityRegistry(), new NoSessions(), sink);
            system.Tick(1, 0.02f);
            system.Tick(2, 0.02f);
            Assert.AreEqual(1, sink.Got.Count);
            Assert.IsInstanceOf<KnockbackPickupEvent>(sink.Got[0]);
            Assert.AreEqual(0, state.PendingPickups.Count);
        }

        sealed class NoSessions : GameFramework.ISessionManager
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
    }
}
