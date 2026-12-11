using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    /// <summary>캡슐 깨기·게이지(맞음 판정)와 필살기(든 0.3초 뒤 밀어내기).</summary>
    public class KnockbackSuperSystemTests
    {
        const float Dt = 0.02f;

        //  탄 속도 30(틱당 0.6 m), 사거리 18, 몸 반지름 0.55, 탄 반지름 0.3, 폭발 반경 2.5, 캡슐 반지름 0.55, 필살기 반경 3.2·든 시간 0.3초(15틱)·속도 ×1.25
        static readonly KnockbackConfig C = new KnockbackConfig(120f, 6f, 10f, 32f, 2f, 0.5f, 5f, 21f, 30f, 18f, 0.3f, 0.55f, 3, 0.95f, 0.26f, 1.2f, 12, 6f, 0.2f, 0.5f, 0.3f, 0.1f, 0.2f, 0.8f, 8f,
            new List<MountedArcheryZoneStageConfig>(), itemsEnabled: 1, capsuleEmptyChance: 0f,
            itemWeightSpeed: 1, itemWeightRange: 0, itemWeightAmmo: 0, itemWeightBomb: 0, itemWeightSpread: 0, itemWeightShield: 0);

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

        KnockbackLoadout Loadout(string id) => registry.Get(id).Get<KnockbackLoadout>();
        int Damage(string id) => registry.Get(id).Get<KnockbackBody>().DamagePercent;
        int Gauge(string id) => Loadout(id).SuperGauge;

        void FireShot(bool isBomb = false, float range = 0f)
            => world.Shots.Add(new KnockbackShot("a", 10, Vector2.zero, Vector2.right, isBomb, range));

        int AddCapsule(float x, float z) => state.AddCapsule(new Vector2(x, z), 0);
        bool Broken(int id)
        {
            foreach (var c in state.Capsules)
            {
                if (c.Id == id) return c.BrokenTick != KnockbackCapsules.Unbroken;
            }
            Assert.Fail("없는 캡슐");
            return false;
        }

        int Count<T>() where T : GameFramework.World.WorldEvent
        {
            int n = 0;
            foreach (var e in sink.Got) if (e is T) n++;
            return n;
        }

        // ---- 캡슐 깨기 ----

        [Test]
        public void ShotBreaksCapsuleBeforeBody()
        {
            AddBody("b", 6f, 0f);
            int cap = AddCapsule(3f, 0f);
            FireShot();

            hit.Tick(14, Dt);

            Assert.IsTrue(Broken(cap));
            Assert.AreEqual(15, state.Capsules[0].BrokenTick, "맞힌 틱 + 1");
            Assert.AreEqual(0, Damage("b"), "캡슐 뒤 몸은 맞지 않는다");
            Assert.AreEqual(0, world.Shots.Shots.Count, "탄은 끝난다");
            Assert.AreEqual(0, Gauge("a"), "캡슐 깨기는 게이지를 안 올린다");
        }

        [Test]
        public void BodyBeforeCapsule_BodyGetsHit_CapsuleStays()
        {
            AddBody("b", 3f, 0f);
            int cap = AddCapsule(6f, 0f);
            FireShot();

            hit.Tick(14, Dt);

            Assert.AreEqual(12, Damage("b"));
            Assert.IsFalse(Broken(cap));
        }

        [Test]
        public void BombBreaksCapsulesInRadius()
        {
            int near = AddCapsule(3f, 0f);
            int inBlast = AddCapsule(3f, 2f);
            int far = AddCapsule(3f, 8f);
            FireShot(isBomb: true);

            hit.Tick(14, Dt);

            Assert.IsTrue(Broken(near), "닿은 캡슐");
            Assert.IsTrue(Broken(inBlast), "터진 반경 안 캡슐");
            Assert.IsFalse(Broken(far), "반경 밖은 그대로");
            Assert.AreEqual(1, Count<KnockbackBlastEvent>());
            var blast = (KnockbackBlastEvent)sink.Got.Find(e => e is KnockbackBlastEvent);
            Assert.AreEqual(3f - (C.CapsuleRadius + C.ShotRadius), blast.position.x, 0.3f, "캡슐 원에 닿은 자리에서 터진다");
        }

        [Test]
        public void BrokenCapsuleDropsItem()
        {
            AddCapsule(3f, 0f);
            FireShot();

            hit.Tick(14, Dt);

            Assert.AreEqual(1, state.Items.Count, "꽝 0%·속도 가중치뿐이라 반드시 속도 아이템");
            Assert.AreEqual(KnockbackItemKind.Speed, state.Items[0].Kind);
            Assert.AreEqual(15, state.Items[0].DropTick);
        }

        [Test]
        public void LongRangeBombDoesNotExplodeAtConfigRange()
        {
            FireShot(isBomb: true, range: 25f);

            hit.Tick(45, Dt);
            Assert.AreEqual(0, Count<KnockbackBlastEvent>(), "설정 사거리 18 m(30틱 뒤)를 넘어도 탄 사거리 25 m 전엔 안 터진다");

            hit.Tick(52, Dt);
            Assert.AreEqual(1, Count<KnockbackBlastEvent>());
        }

        // ---- 게이지 ----

        [Test]
        public void Gauge_HitPlus34_HurtPlus10_BombPlus15_CappedAt100()
        {
            AddBody("b", 3f, 0f);
            FireShot();
            hit.Tick(14, Dt);
            Assert.AreEqual(34, Gauge("a"), "보통 탄 맞힘 +34");
            Assert.AreEqual(10, Gauge("b"), "맞으면 +10");

            AddBody("c", 13f, 0f);
            AddBody("d", 13f, 2f);
            world.Shots.Add(new KnockbackShot("a", 100, Vector2.zero, Vector2.right, true));
            hit.Tick(122, Dt);
            Assert.AreEqual(34 + 30, Gauge("a"), "폭탄은 맞은 사람마다 +15");
            Assert.AreEqual(10, Gauge("c"));
            Assert.AreEqual(10, Gauge("d"));

            Loadout("a").SuperGauge = 90;
            world.Shots.Add(new KnockbackShot("a", 200, Vector2.zero, Vector2.right));
            AddBody("e", 3f, 0f);
            registry.Get("b").Get<GameFramework.World.Transform>().Position = new System.Numerics.Vector3(40f, 0f, 0f);
            registry.Get("c").Get<GameFramework.World.Transform>().Position = new System.Numerics.Vector3(40f, 0f, 20f);
            registry.Get("d").Get<GameFramework.World.Transform>().Position = new System.Numerics.Vector3(40f, 0f, 40f);
            hit.Tick(204, Dt);
            Assert.AreEqual(100, Gauge("a"), "100에서 멈춘다");
        }

        [Test]
        public void Gauge_SuperHitsDoNotCharge()
        {
            AddBody("b", 2f, 0f);
            Loadout("a").SuperGauge = 100;
            registry.Get("a").Get<InputBuffer>().Current = new InputCommand { Super = true };
            super.Tick(100, Dt);
            Assert.AreEqual(0, Gauge("a"), "쓰면 비운다");
            super.Tick(115, Dt);

            Assert.AreEqual(12, Damage("b"), "맞긴 맞았다");
            Assert.AreEqual(0, Gauge("a"), "필살기로 날린 것은 안 오른다");
            Assert.AreEqual(0, Gauge("b"), "맞은 쪽도 안 오른다");
        }

        // ---- 필살기 ----

        void Press(string id, bool pressed = true)
            => registry.Get(id).Get<InputBuffer>().Current = pressed ? new InputCommand { Super = true } : null;

        List<KnockbackSuperEvent> SuperEvents()
        {
            var list = new List<KnockbackSuperEvent>();
            foreach (var e in sink.Got) if (e is KnockbackSuperEvent s) list.Add(s);
            return list;
        }

        [Test]
        public void Super_RequiresFullGauge()
        {
            Loadout("a").SuperGauge = 99;
            Press("a");
            super.Tick(100, Dt);
            Assert.AreEqual(0, SuperEvents().Count);
            Assert.AreEqual(99, Gauge("a"), "못 쓰면 게이지도 그대로");

            Loadout("a").SuperGauge = 100;
            Press("a");
            super.Tick(101, Dt);
            Assert.AreEqual(1, SuperEvents().Count, "양성 대조: 100이면 든다");
        }

        [Test]
        public void Super_NotWhileKnockedOrFalling()
        {
            Loadout("a").SuperGauge = 100;
            Press("a");
            registry.Get("a").Get<KnockbackBody>().KnockbackEndTick = 150;
            super.Tick(100, Dt);
            Assert.AreEqual(0, SuperEvents().Count, "날려지는 중");

            registry.Get("a").Get<KnockbackBody>().KnockbackEndTick = long.MinValue;
            registry.Get("a").Get<GameFramework.World.GroundState>().IsGrounded = false;
            super.Tick(101, Dt);
            Assert.AreEqual(0, SuperEvents().Count, "떨어지는 중");
            Assert.AreEqual(100, Gauge("a"));
        }

        [Test]
        public void Super_SlamsAfter0_3s_AtBodyPosition()
        {
            AddBody("b", 7f, 0f);
            Loadout("a").SuperGauge = 100;
            Press("a");
            super.Tick(100, Dt);

            var start = SuperEvents()[0];
            Assert.AreEqual(100, start.startTick);
            Assert.AreEqual(115, start.slamTick, "0.3초 = 15틱 뒤");
            Assert.IsFalse(start.cancelled);
            Assert.AreEqual(0, Gauge("a"), "든 순간 게이지를 비운다");

            //  든 사이 걸어가 (5, 0)에 선다 — 터지는 중심은 그때 자리다.
            registry.Get("a").Get<GameFramework.World.Transform>().Position = new System.Numerics.Vector3(5f, 0f, 0f);
            Press("a", false);
            for (long t = 101; t < 115; t++)
            {
                super.Tick(t, Dt);
                Assert.AreEqual(0, Damage("b"), $"틱 {t}에는 아직 안 터진다");
            }
            Assert.AreEqual(1, SuperEvents().Count);

            super.Tick(115, Dt);
            Assert.AreEqual(12, Damage("b"));
            Assert.AreEqual(2, SuperEvents().Count);
            var slam = SuperEvents()[1];
            Assert.IsFalse(slam.cancelled);
            Assert.AreEqual(100, slam.startTick);
            Assert.AreEqual(5f, slam.position.x, 0.001f);
            Assert.Greater(registry.Get("b").Get<GameFramework.World.Velocity>().Linear.X, 1f, "바깥(+x)으로");

            super.Tick(116, Dt);
            Assert.AreEqual(2, SuperEvents().Count, "한 번만 터진다");
        }

        [Test]
        public void Super_KnocksEnemiesWithin3_2_NotTeammates()
        {
            AddBody("in", 3.1f, 0f);
            AddBody("out", 0f, 3.5f);
            AddBody("mate", 0f, -2f);
            state.Team["a"] = 1;
            state.Team["mate"] = 1;
            state.Team["in"] = 2;
            state.Team["out"] = 2;
            Loadout("a").SuperGauge = 100;
            Press("a");
            super.Tick(100, Dt);
            Press("a", false);
            super.Tick(115, Dt);

            Assert.AreEqual(12, Damage("in"), "경계 안");
            Assert.AreEqual(0, Damage("out"), "반경 밖");
            Assert.AreEqual(0, Damage("mate"), "같은 팀은 안 민다");
            Assert.AreEqual(0, Damage("a"), "자기도 안 민다");
        }

        [Test]
        public void Super_SpeedTimes1_25()
        {
            AddBody("b", 2f, 0f);
            Loadout("a").SuperGauge = 100;
            Press("a");
            super.Tick(100, Dt);
            Press("a", false);
            super.Tick(115, Dt);

            var refBody = new KnockbackBody();
            var refVelocity = new GameFramework.World.Velocity();
            KnockbackRules.ApplyHit(refBody, refVelocity, Vector2.right, 115, C, Dt);
            Assert.Greater(refVelocity.Linear.X, 1f);
            Assert.AreEqual(refVelocity.Linear.X * 1.25f, registry.Get("b").Get<GameFramework.World.Velocity>().Linear.X, 0.001f);
            Assert.AreEqual(refBody.KnockbackEndTick, registry.Get("b").Get<KnockbackBody>().KnockbackEndTick, "날림 시간은 탄 맞음과 같다");
        }

        [Test]
        public void Super_BreaksCapsules()
        {
            int near = AddCapsule(2f, 0f);
            int far = AddCapsule(8f, 0f);
            Loadout("a").SuperGauge = 100;
            Press("a");
            super.Tick(100, Dt);
            Press("a", false);
            Assert.IsFalse(Broken(near), "터지기 전엔 그대로");
            super.Tick(115, Dt);

            Assert.IsTrue(Broken(near));
            Assert.IsFalse(Broken(far));
            Assert.AreEqual(116, state.Capsules[0].BrokenTick);
            Assert.AreEqual(1, state.Items.Count);
        }

        [Test]
        public void Super_CreditsUser()
        {
            AddBody("b", 2f, 0f);
            Loadout("a").SuperGauge = 100;
            Press("a");
            super.Tick(100, Dt);
            Press("a", false);
            super.Tick(115, Dt);

            state.Eliminate("b", 200);
            Assert.AreEqual("a", state.KoBy["b"]);
        }

        [Test]
        public void Super_CancelledWhenKnockedDuringWindup()
        {
            AddBody("b", 2f, 0f);
            Loadout("a").SuperGauge = 100;
            Press("a");
            super.Tick(100, Dt);
            Press("a", false);

            //  든 사이 누가 쏴서 날려졌다.
            registry.Get("a").Get<KnockbackBody>().KnockbackEndTick = 140;
            super.Tick(105, Dt);

            var events = SuperEvents();
            Assert.AreEqual(2, events.Count);
            Assert.IsTrue(events[1].cancelled, "취소 사건");
            Assert.AreEqual(100, events[1].startTick);

            registry.Get("a").Get<KnockbackBody>().KnockbackEndTick = long.MinValue;
            super.Tick(115, Dt);
            super.Tick(116, Dt);
            Assert.AreEqual(0, Damage("b"), "터지지 않는다");
            Assert.AreEqual(2, SuperEvents().Count, "사건은 취소로 끝났다");
            Assert.AreEqual(0, Gauge("a"), "게이지는 안 돌려준다");
        }

        [Test]
        public void Super_CancelledWhenFallingOrEliminated()
        {
            AddBody("b", 2f, 0f);
            AddBody("c", -2f, 0f);
            foreach (var id in new[] { "a", "c" })
            {
                Loadout(id).SuperGauge = 100;
                Press(id);
            }
            super.Tick(100, Dt);
            Press("a", false);
            Press("c", false);
            registry.Get("a").Get<GameFramework.World.GroundState>().IsGrounded = false;
            state.Eliminate("c", 108);
            super.Tick(109, Dt);
            super.Tick(115, Dt);

            var cancelled = SuperEvents().FindAll(e => e.cancelled);
            Assert.AreEqual(2, cancelled.Count);
            Assert.AreEqual(0, Damage("b"));
        }

        [Test]
        public void Super_PredictedInputDoesNotStart()
        {
            Loadout("a").SuperGauge = 100;
            Press("a");
            registry.Get("a").Get<InputBuffer>().PredictedTicks = 1;
            super.Tick(100, Dt);
            Assert.AreEqual(0, SuperEvents().Count, "빈 틱을 앞 입력으로 메운 것은 누름이 아니다");
        }
    }
}
