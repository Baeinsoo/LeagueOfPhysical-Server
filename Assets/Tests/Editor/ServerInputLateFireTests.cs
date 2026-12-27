using System.Collections.Generic;
using GameFramework;
using GameFramework.World;
using NUnit.Framework;

namespace LOP.Tests
{
    /// <summary>늦은 발사가 서버 입력 길·스냅샷·몸 만들기에 이어져 있나(spec 2026-12-27). 규칙 자체는 Shared 시험이 지킨다.</summary>
    public class ServerInputLateFireTests
    {
        private static readonly KnockbackConfig Config = new KnockbackConfig(120f, 6.2f, 14f, 17f, 1.5f, 0f, 5f, 11f,
            17f, 13f, 0.28f, 0.6f, 3, 0.95f, 0.26f, 1.2f, 12, 7f, 0.12f, 0.2f, 0.18f, 0.006f, 1.6f, 0.8f, 5f,
            new List<MountedArcheryZoneStageConfig>());

        private EntityRegistry registry;
        private InputBufferSystem inputs;
        private LateOneShotSystem late;
        private ServerInputSystem serverInput;
        private InputBuffer buffer;
        private KnockbackGun gun;

        [SetUp]
        public void SetUp()
        {
            registry = new EntityRegistry();
            inputs = new InputBufferSystem();
            late = new LateOneShotSystem();
            serverInput = new ServerInputSystem(registry, inputs, late);
            var body = new Entity("body-1");
            body.Add(new Transform());
            body.Add(new Velocity());
            buffer = new InputBuffer { LateFireWindow = KnockbackLateFire.WindowTicks };
            body.Add(buffer);
            gun = new KnockbackGun(3);
            body.Add(gun);
            var readiness = new OneShotReadiness();
            for (long t = 60; t < 124; t++) readiness.RecordFire(t, true);
            body.Add(readiness);
            registry.Add(body);
        }

        [Test]
        public void 이번_틱_커맨드가_있어도_늦은_발사를_누른_방향으로_켠다()
        {
            inputs.Enqueue(buffer, 100, new InputCommand { SequenceNumber = 10, Horizontal = 1f, AimYaw = 5f });
            late.NoteFire(buffer, 97, 90f, 100);

            serverInput.Tick(100, 0.02f);

            Assert.IsTrue(buffer.Current.Fire);
            Assert.AreEqual(90f, buffer.Current.AimYaw);
            Assert.AreEqual(97, buffer.Current.FirePressedTick);
            Assert.AreEqual(1f, buffer.Current.Horizontal);
            Assert.IsFalse(buffer.LastReceived.Fire, "받은 커맨드는 고치지 않는다 — 고치면 빈 틱을 메울 때 섞인다");
        }

        private sealed class FakeSession : ISession
        {
            public string sessionId => "s";
            public string userId => "u";
            public bool isConnected => true;
            public void Send<T>(T message, bool reliable = true) where T : IMessage { }
            public IMessage Receive() => null;
            public void Dispose() { }
        }

        private sealed class FakeClock : GameFramework.Runner.ITickUpdater
        {
            public event System.Action<long> onTick { add { } remove { } }
            public long tick { get; set; }
            public double interval => 0.02;
            public double elapsedTime => 0;
            public long processibleTick => 0;
            public double deltaTime => interval;
            public int catchUpCappedCount => 0;
            public long maxTicksBehind => 0;
            public bool isFaulted => false;
            public long faultedTick => 0;
            public void Run(long tick, double interval, double elapsedTime) { }
            public void Stop() { }
        }

        [Test]
        public void 받은_입력에_실린_발사_기록이_장부까지_간다()
        {
            var spawner = new EntitySpawner(null, registry, null, null, null, null, null);
            var map = (Dictionary<string, string>)typeof(EntitySpawner)
                .GetField("userEntityMap", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(spawner);
            map["u"] = "body-1";
            var handler = new GameInputMessageHandler(registry, inputs, late, spawner, null, new FakeClock { tick = 100 });
            var message = new InputCommandToS { Tick = 100, LateFire = true };
            message.RecentFires.Add(new FirePress { Tick = 97, AimYaw = 30f });

            typeof(GameInputMessageHandler).GetMethod("OnInputCommandToS", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(handler, new object[] { new ClientMessage<InputCommandToS>(new FakeSession(), message) });

            CollectionAssert.Contains(buffer.Fires.Pending, 97L);
            Assert.AreEqual(30f, buffer.FireAims[97]);
        }

        [Test]
        public void 커맨드가_유실된_틱에도_살린다()
        {
            late.NoteFire(buffer, 97, 90f, 100);
            serverInput.Tick(100, 0.02f);
            Assert.IsTrue(buffer.Current.Fire);
        }

        [Test]
        public void 스냅에_발사_결론과_나간_발사를_싣는다()
        {
            buffer.Fires.Resolved[100] = OneShotOutcome.Invalid;
            buffer.Fires.Resolved[97] = OneShotOutcome.Rescued;
            gun.RecentFires[97] = KnockbackSkill.None;

            var snap = SnapOf(100);
            Assert.AreEqual((1u << 0) | (1u << 3), snap.FireSettledBits);
            Assert.AreEqual(1u << 3, snap.FireShotBits);
            Assert.IsTrue(snap.LateFireAcks);
            Assert.IsFalse(snap.LateAcks, "날갯짓 결론은 싣지 않는다 — 넉백은 그 창을 안 켠다");

            buffer.LateFireWindow = 0;
            Assert.IsFalse(SnapOf(100).LateFireAcks);
        }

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

        private EntitySnap SnapOf(long tick)
        {
            var manager = new SessionManager();
            var session = new RecordingSession();
            manager.AddSession(session);
            new EntitySnapshotBroadcastSystem(registry, manager).Tick(tick, 0.02f);
            foreach (var message in session.Sent)
            {
                if (message is EntitySnapsToC chunk) return chunk.EntitySnaps[0];
            }
            return null;
        }

        //  패킷을 받는 길: 옛 앱(표시 없음)의 발사는 기억하지 않는다.
        [TestCase(true, 1)]
        [TestCase(false, 0)]
        public void 새_앱이_보낸_발사만_기억한다(bool lateFire, int expected)
        {
            var message = new InputCommandToS { Tick = 99, LateFire = lateFire };
            message.RecentInputs.Add(new InputCommandEntry { Tick = 98, InputCommand = new global::InputCommand { Fire = true, AimYaw = 45f } });
            message.RecentFires.Add(new FirePress { Tick = 98, AimYaw = 45f });
            GameInputMessageHandler.NoteFires(late, buffer, message, 100);
            Assert.AreEqual(expected, buffer.Fires.Pending.Count);
        }

        [Test]
        public void 겹쳐_보내기보다_오래된_발사도_기록으로_안다()
        {
            var message = new InputCommandToS { Tick = 99, LateFire = true };
            message.RecentFires.Add(new FirePress { Tick = 93, AimYaw = 45f });
            GameInputMessageHandler.NoteFires(late, buffer, message, 100);
            serverInput.Tick(100, 0.02f);
            Assert.IsTrue(buffer.Current.Fire);
            Assert.AreEqual(45f, buffer.Current.AimYaw);
        }

        [Test]
        public void 넉백_몸은_늦은_발사를_켠_채로_만들어진다()
        {
            var r = new EntityRegistry();
            new KnockbackPlayerCreator(r, Config).Create(new CharacterCreationData { entityId = "a", userId = "u", visualId = "v", maxHP = 1, currentHP = 1 });
            var body = r.Get("a");
            Assert.AreEqual(KnockbackLateFire.WindowTicks, body.Get<InputBuffer>().LateFireWindow);
            Assert.AreEqual(0, body.Get<InputBuffer>().LateOneShotWindow);
            Assert.IsNotNull(body.Get<OneShotReadiness>());
        }
    }
}
