using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    /// <summary>산탄(한 몸은 한 번)과 방패(밀림 하나를 통째로 막음) — 서버 맞음 판정과 필살기.</summary>
    public class KnockbackShieldHitSystemTests
    {
        const float Dt = 0.02f;
        //  탄 속도 30(틱당 0.6 m), 사거리 18, 몸 반지름 0.55, 탄 반지름 0.3, 폭발 반경 2.5, 필살기 반경 3.2·든 시간 15틱
        static readonly KnockbackConfig C = new KnockbackConfig(120f, 6f, 10f, 32f, 2f, 0.5f, 5f, 21f, 30f, 18f, 0.3f, 0.55f, 3, 0.95f, 0.26f, 1.2f, 12, 6f, 0.2f, 0.5f, 0.3f, 0.1f, 0.2f, 0.8f, 8f,
            new List<MountedArcheryZoneStageConfig>(), itemsEnabled: 1);

        sealed class FakeSink : GameFramework.World.IEventSink
        {
            public readonly List<GameFramework.World.WorldEvent> Got = new List<GameFramework.World.WorldEvent>();
            public void Emit(IReadOnlyList<GameFramework.World.WorldEvent> events) => Got.AddRange(events);
        }

        GameFramework.World.EntityRegistry registry;
        KnockbackMatchState state;
        KnockbackWorld world;
        FakeSink sink;
        KnockbackHitSystem hit;
        KnockbackSuperSystem super;

        [SetUp]
        public void SetUp()
        {
            registry = new GameFramework.World.EntityRegistry();
            var floor = C.CreateFloor();
            world = new KnockbackWorld(registry, new GameFramework.World.WorldEventBuffer(), C.CreateMoveSystem(floor, null, 0), null,
                floor, null, null, C) { GameplayStartTick = 0 };
            state = new KnockbackMatchState(world.Capsules);
            sink = new FakeSink();
            hit = new KnockbackHitSystem(world, registry, state, C, sink, new KnockbackPillars(KnockbackPillarLayout.None, floor), Dt, new System.Random(1));
            super = new KnockbackSuperSystem(world, registry, state, C, sink, new System.Random(2), Dt);
            AddBody("a", 0f, 0f);
        }

        GameFramework.World.Entity AddBody(string id, float x, float z)
        {
            var e = new GameFramework.World.Entity(id);
            e.Add(new GameFramework.World.Transform { Position = new System.Numerics.Vector3(x, 0f, z) });
            e.Add(new GameFramework.World.Velocity());
            e.Add(new KnockbackBody());
            e.Add(new KnockbackGun(3));
            e.Add(new KnockbackLoadout());
            e.Add(new GameFramework.World.GroundState { IsGrounded = true });
            e.Add(new InputBuffer());
            registry.Add(e);
            state.Players.Add(id);
            return e;
        }

        int Damage(string id) => registry.Get(id).Get<KnockbackBody>().DamagePercent;
        int Gauge(string id) => registry.Get(id).Get<KnockbackLoadout>().SuperGauge;
        KnockbackSkill Skill(string id) => registry.Get(id).Get<KnockbackGun>().Skill;
        Vector2 Speed(string id) { var v = registry.Get(id).Get<GameFramework.World.Velocity>().Linear; return new Vector2(v.X, v.Z); }

        List<T> Events<T>() where T : GameFramework.World.WorldEvent
        {
            var list = new List<T>();
            foreach (var e in sink.Got) if (e is T t) list.Add(t);
            return list;
        }

        void RunHits(long from = 10, long to = 25)
        {
            for (long t = from; t <= to; t++) hit.Tick(t, Dt);
        }

        // ---- 산탄 ----

        [Test]
        public void Spread_SameVictim_OneHit()
        {
            AddBody("b", 3f, 0f);
            AddBody("c", 3f, 3f);
            //  갈래 0·1이 같은 길로 b를, 갈래 2가 c를 지난다.
            world.Shots.Add(new KnockbackShot("a", 10, Vector2.zero, Vector2.right, lane: 0));
            world.Shots.Add(new KnockbackShot("a", 10, new Vector2(0f, 0.1f), Vector2.right, lane: 1));
            world.Shots.Add(new KnockbackShot("a", 10, new Vector2(0f, 3f), Vector2.right, lane: 2));
            RunHits();

            Assert.AreEqual(12, Damage("b"), "같은 산탄은 한 몸을 한 번만 민다");
            Assert.AreEqual(12, Damage("c"), "다른 몸은 셋째 갈래에 맞는다");
            var hits = Events<KnockbackHitEvent>();
            Assert.AreEqual(2, hits.Count);
            Assert.AreEqual(1, hits.FindAll(h => h.victimId == "b").Count);
            Assert.AreEqual(2, hits.Find(h => h.victimId == "c").lane);
        }

        [Test]
        public void Spread_OtherVolleyStillHits()
        {
            AddBody("b", 3f, 0f);
            world.Shots.Add(new KnockbackShot("a", 10, Vector2.zero, Vector2.right, lane: 0));
            world.Shots.Add(new KnockbackShot("a", 30, Vector2.zero, Vector2.right, lane: 0));
            RunHits(10, 45);
            Assert.AreEqual(24, Damage("b"), "다음 발(다른 쏜 틱)은 다시 민다");
        }

        // ---- 방패 ----

        [Test]
        public void Shield_BlocksShot()
        {
            AddBody("b", 3f, 0f).Get<KnockbackGun>().Skill = KnockbackSkill.Shield;
            world.Shots.Add(new KnockbackShot("a", 10, Vector2.zero, Vector2.right));
            RunHits();

            Assert.AreEqual(0, Damage("b"));
            Assert.AreEqual(Vector2.zero, Speed("b"));
            Assert.AreEqual(long.MinValue, registry.Get("b").Get<KnockbackBody>().KnockbackEndTick);
            Assert.AreEqual(KnockbackSkill.None, Skill("b"));
            Assert.AreEqual(0, Gauge("a"), "막히면 쏜 사람 게이지도 안 찬다");
            Assert.AreEqual(0, Gauge("b"));
            Assert.AreEqual(0, world.Shots.Shots.Count, "막은 탄은 사라진다");
            Assert.AreEqual(0, Events<KnockbackHitEvent>().Count);
            var blocks = Events<KnockbackShieldBlockEvent>();
            Assert.AreEqual(1, blocks.Count);
            Assert.AreEqual(("b", "a", 10L, false), (blocks[0].blockerId, blocks[0].shooterId, blocks[0].fireTick, blocks[0].super));
            state.Eliminate("b", 200);
            Assert.IsFalse(state.KoBy.ContainsKey("b"), "막은 탄은 막타 크레딧을 남기지 않는다");
        }

        [Test]
        public void Shield_BlocksBomb_OthersPushed()
        {
            AddBody("b", 3f, 0f).Get<KnockbackGun>().Skill = KnockbackSkill.Shield;
            AddBody("c", 3f, 1.2f);
            world.Shots.Add(new KnockbackShot("a", 10, Vector2.zero, Vector2.right, isBomb: true));
            RunHits();

            Assert.AreEqual(0, Damage("b"));
            Assert.AreEqual(KnockbackSkill.None, Skill("b"));
            Assert.AreEqual(12, Damage("c"), "폭탄은 그대로 터져 반경 안 다른 몸은 민다");
            Assert.AreEqual(1, Events<KnockbackShieldBlockEvent>().Count);
            Assert.AreEqual(1, Events<KnockbackBlastEvent>().Count);
        }

        [Test]
        public void Shield_TwoHitsSameTick_SecondLands()
        {
            AddBody("b", 3f, 0f).Get<KnockbackGun>().Skill = KnockbackSkill.Shield;
            AddBody("c", 6f, 0f);
            world.Shots.Add(new KnockbackShot("a", 10, Vector2.zero, Vector2.right));
            world.Shots.Add(new KnockbackShot("c", 10, new Vector2(6f, 0f), Vector2.left));
            RunHits();

            Assert.AreEqual(12, Damage("b"), "첫째는 막고 둘째는 맞는다");
            Assert.AreEqual(KnockbackSkill.None, Skill("b"));
            Assert.AreEqual(1, Events<KnockbackShieldBlockEvent>().Count);
            Assert.AreEqual("a", Events<KnockbackShieldBlockEvent>()[0].shooterId, "장부 순서(쏜 사람 이름순)대로 첫째를 막는다");
            Assert.AreEqual(1, Events<KnockbackHitEvent>().Count);
        }

        [Test]
        public void Shield_BlocksSuper()
        {
            AddBody("b", 2f, 0f).Get<KnockbackGun>().Skill = KnockbackSkill.Shield;
            AddBody("c", 0f, 2f);
            registry.Get("a").Get<KnockbackLoadout>().SuperGauge = 100;
            registry.Get("a").Get<InputBuffer>().Current = new InputCommand { Super = true };
            super.Tick(100, Dt);
            registry.Get("a").Get<InputBuffer>().Current = null;
            super.Tick(115, Dt);

            Assert.AreEqual(0, Damage("b"));
            Assert.AreEqual(KnockbackSkill.None, Skill("b"));
            Assert.AreEqual(12, Damage("c"), "양성 대조 — 방패 없는 몸은 밀린다");
            var blocks = Events<KnockbackShieldBlockEvent>();
            Assert.AreEqual(1, blocks.Count);
            Assert.IsTrue(blocks[0].super);
            Assert.AreEqual("a", blocks[0].shooterId);
            state.Eliminate("b", 300);
            Assert.IsFalse(state.KoBy.ContainsKey("b"));
        }
    }
}
