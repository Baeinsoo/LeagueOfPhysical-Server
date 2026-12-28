using System.Collections.Generic;
using NUnit.Framework;

namespace LOP.Tests
{
    public class KnockbackHitSystemTests
    {
        const float Dt = 0.02f;

        static readonly KnockbackConfig C = new KnockbackConfig(120f, 6f, 10f, 12f, 2f, 0.5f, 5f, 11f, 30f, 18f, 0.3f, 0.55f, 3, 0.95f, 0.26f, 1.2f, 12, 6f, 0.2f, 0.5f, 0.3f, 0.1f, 0.2f, 0.8f, 8f, new List<MountedArcheryZoneStageConfig>());

        sealed class FakeSink : GameFramework.World.IEventSink
        {
            public readonly List<GameFramework.World.WorldEvent> Got = new List<GameFramework.World.WorldEvent>();
            public void Emit(IReadOnlyList<GameFramework.World.WorldEvent> events) => Got.AddRange(events);
        }

        GameFramework.World.EntityRegistry registry;
        KnockbackMatchState state;
        KnockbackWorld world;
        FakeSink sink;
        KnockbackHitSystem system;

        [SetUp]
        public void SetUp()
        {
            registry = new GameFramework.World.EntityRegistry();
            state = new KnockbackMatchState();
            sink = new FakeSink();
            world = new KnockbackWorld(registry, new GameFramework.World.WorldEventBuffer(), C.CreateMoveSystem(C.CreateFloor(), null, 0), null,
                C.CreateFloor(), null, null, C) { GameplayStartTick = 0 };
            system = new KnockbackHitSystem(world, registry, state, C, sink, new KnockbackPillars(KnockbackPillarLayout.None, C.CreateFloor()), Dt);
            AddBody("a", 0f, 0f, 0f);
            AddBody("b", 3f, 0f, 0f);
            world.Shots.Add(new KnockbackShot("a", 10, new UnityEngine.Vector2(0f, 0f), new UnityEngine.Vector2(1f, 0f)));
        }

        void AddBody(string id, float x, float y, float z)
        {
            var e = new GameFramework.World.Entity(id);
            e.Add(new GameFramework.World.Transform { Position = new System.Numerics.Vector3(x, y, z) });
            e.Add(new GameFramework.World.Velocity());
            e.Add(new KnockbackBody());
            registry.Add(e);
            state.Players.Add(id);
        }

        [Test]
        public void 맞으면_피해와_넉백()
        {
            int version = state.Version;
            system.Tick(14, Dt);

            var body = registry.Get("b").Get<KnockbackBody>();
            Assert.AreEqual(12, body.DamagePercent);
            Assert.AreEqual(8.4f, registry.Get("b").Get<GameFramework.World.Velocity>().Linear.X, 1e-3f);
            Assert.AreEqual(0, world.Shots.Shots.Count);
            Assert.AreEqual(1, sink.Got.Count);
            var hit = (KnockbackHitEvent)sink.Got[0];
            Assert.AreEqual(("a", 10L, "b"), (hit.shooterId, hit.fireTick, hit.victimId));
            Assert.AreEqual(1f, hit.direction.x, 1e-6f, "맞음 사건은 탄이 날던 방향을 싣는다");
            Assert.AreEqual(0f, hit.direction.y, 1e-6f);
            Assert.Greater(state.Version, version);

            //  탄이 목록에서 빠졌으니 다음 틱에 또 맞지 않는다
            system.Tick(15, Dt);
            Assert.AreEqual(12, body.DamagePercent);
            Assert.AreEqual(1, sink.Got.Count);
        }

        [Test]
        public void 왕주먹_탄은_조금_더_민다()
        {
            world.RemoveShot("a", 10, 0);
            world.Shots.Add(new KnockbackShot("a", 10, new UnityEngine.Vector2(0f, 0f), new UnityEngine.Vector2(1f, 0f), glove: 2));
            system.Tick(14, Dt);
            //  보통 8.4 = (6 + 12 × 0.2) — 두 단계면 10% 세다.
            Assert.AreEqual(8.4f * 1.1f, registry.Get("b").Get<GameFramework.World.Velocity>().Linear.X, 1e-3f);
        }

        [Test]
        public void 맞으면_쏜_사람이_막타_크레딧에_기록된다()
        {
            system.Tick(14, Dt);
            state.Eliminate("b", 14 + 150);
            Assert.AreEqual("a", state.KoBy["b"]);
            Assert.IsFalse(state.KoChain.Contains("b"));
        }

        [Test]
        public void 떨어지는_몸은_안_맞는다()
        {
            registry.Get("b").Get<GameFramework.World.Transform>().Position = new System.Numerics.Vector3(3f, -1f, 0f);
            system.Tick(14, Dt);
            Assert.AreEqual(0, registry.Get("b").Get<KnockbackBody>().DamagePercent);
            Assert.AreEqual(1, world.Shots.Shots.Count);
            Assert.AreEqual(0, sink.Got.Count);
        }

        [Test]
        public void 탈락한_몸은_안_맞는다()
        {
            state.Eliminate("b", 5);
            system.Tick(14, Dt);
            Assert.AreEqual(0, registry.Get("b").Get<KnockbackBody>().DamagePercent);
        }

        [Test]
        public void 서_있는_기둥에_먼저_닿으면_뒤의_몸은_안_맞는다()
        {
            var floor = C.CreateFloor();
            var pillars = new KnockbackPillars(new KnockbackPillarLayout(1, 4f, 0.9f, 3f), floor);
            var dir = pillars.Center(0).normalized;
            var behind = dir * 4.6f;
            AddBody("c", behind.x, 0f, behind.y);
            world.Shots.Remove("a", 10, 0);
            world.Shots.Add(new KnockbackShot("a", 10, UnityEngine.Vector2.zero, dir));

            //  틱 17 선분 3.6~4.2: 시작이 이미 기둥 원 안이고, 몸 "c"의 원(3.75~)도 지난다.
            var blocked = new KnockbackHitSystem(world, registry, state, C, sink, pillars, Dt);
            blocked.Tick(17, Dt);
            Assert.AreEqual(0, registry.Get("c").Get<KnockbackBody>().DamagePercent);
            Assert.AreEqual(1, world.Shots.Shots.Count);

            //  양성 대조 - 기둥이 없으면 같은 틱에 맞는다.
            var open = new KnockbackHitSystem(world, registry, state, C, sink, new KnockbackPillars(KnockbackPillarLayout.None, floor), Dt);
            open.Tick(17, Dt);
            Assert.AreEqual(12, registry.Get("c").Get<KnockbackBody>().DamagePercent);
        }

        [Test]
        public void 같은_팀_몸은_지나가고_뒤의_상대를_맞힌다()
        {
            AddBody("c", 2.4f, 0f, 0f);
            state.Team["a"] = 1;
            state.Team["c"] = 1;
            state.Team["b"] = 2;
            system.Tick(14, Dt);

            Assert.AreEqual(0, registry.Get("c").Get<KnockbackBody>().DamagePercent, "같은 팀은 안 맞는다");
            Assert.AreEqual(12, registry.Get("b").Get<KnockbackBody>().DamagePercent, "뒤의 상대가 맞는다");
        }

        [Test]
        public void 개인전은_앞의_몸을_맞힌다()
        {
            AddBody("c", 2.4f, 0f, 0f);
            system.Tick(14, Dt);

            Assert.AreEqual(12, registry.Get("c").Get<KnockbackBody>().DamagePercent);
            Assert.AreEqual(0, registry.Get("b").Get<KnockbackBody>().DamagePercent);
        }
    }
}
