using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    public class KnockbackCapsuleSystemTests
    {
        const float Dt = 0.02f;
        const long Start = 100;
        //  예고 1.5초 = 75틱. 첫 묶음 착지 5초 = 250틱, 물결 착지 15·25…65초 = 750·1250…3250틱, 아이템 수명 12초 = 600틱
        const long Warn = 75;
        const long StarterLand = Start + 250;
        const long Wave1Land = Start + 750;
        const long Wave6Land = Start + 3250;

        static KnockbackConfig MakeConfig(int itemsEnabled, float emptyChance = 0.2f, float life = 0f) => new KnockbackConfig(120f, 6f, 10f, 32f, 2f, 0.5f, 5f, 21f, 30f, 18f, 0.3f, 0.55f, 3, 0.95f, 0.26f, 1.2f, 12, 6f, 0.2f, 0.5f, 0.3f, 0.1f, 0.2f, 0.8f, 8f,
            new List<MountedArcheryZoneStageConfig>(), pillars: new KnockbackPillarLayout(4, 13f, 0.5f, 2f),
            itemsEnabled: itemsEnabled, zoneRadiusScale: 1.39f, capsuleEmptyChance: emptyChance, capsuleLifeSeconds: life);

        KnockbackConfig config;
        GameFramework.World.EntityRegistry registry;
        KnockbackMatchState state;
        KnockbackWorld world;
        KnockbackPillars pillars;
        KnockbackCapsuleSystem system;

        void Build(int itemsEnabled = 1, int seed = 7, float life = 0f)
        {
            config = MakeConfig(itemsEnabled, life: life);
            registry = new GameFramework.World.EntityRegistry();
            var floor = config.CreateFloor();
            world = new KnockbackWorld(registry, new GameFramework.World.WorldEventBuffer(), config.CreateMoveSystem(floor, null, 0), null,
                floor, null, null, config) { GameplayStartTick = Start };
            state = new KnockbackMatchState(world.Capsules);
            pillars = new KnockbackPillars(config.Pillars, floor);
            system = new KnockbackCapsuleSystem(state, config, world, registry, new System.Random(seed), pillars);
        }

        [SetUp]
        public void SetUp() => Build();

        GameFramework.World.Entity AddBody(string id, float x, float z, float y = 0f, bool loadout = true)
        {
            var e = new GameFramework.World.Entity(id);
            e.Add(new GameFramework.World.Transform { Position = new System.Numerics.Vector3(x, y, z) });
            e.Add(new GameFramework.World.Velocity());
            e.Add(new KnockbackBody());
            e.Add(new KnockbackGun(3));
            if (loadout) e.Add(new KnockbackLoadout());
            registry.Add(e);
            state.Players.Add(id);
            return e;
        }

        static void MoveTo(GameFramework.World.Entity e, Vector2 p, float y = 0f)
            => e.Get<GameFramework.World.Transform>().Position = new System.Numerics.Vector3(p.x, y, p.y);

        KnockbackLoadout LoadoutOf(string id) => registry.Get(id).Get<KnockbackLoadout>();

        void DropItem(KnockbackItemKind kind, Vector2 at, long dropTick = Start, long expireTick = Start + 600)
        {
            //  뽑기를 거치지 않고 장부에 직접 넣는다 — 줍기 규칙만 본다.
            var c = new KnockbackConfig(120f, 6f, 10f, 12f, 2f, 0.5f, 5f, 11f, 30f, 18f, 0.3f, 0.55f, 3, 0.95f, 0.26f, 1.2f, 12, 6f, 0.2f, 0.5f, 0.3f, 0.1f, 0.2f, 0.8f, 8f,
                new List<MountedArcheryZoneStageConfig>(), itemsEnabled: 1, capsuleEmptyChance: 0f,
                itemWeightSpeed: kind == KnockbackItemKind.Speed ? 1 : 0, itemWeightRange: kind == KnockbackItemKind.Range ? 1 : 0,
                itemWeightAmmo: kind == KnockbackItemKind.Ammo ? 1 : 0,
                itemWeightBomb: kind == KnockbackItemKind.Bomb ? 1 : 0,
                itemWeightSpread: kind == KnockbackItemKind.Spread ? 1 : 0, itemWeightShield: kind == KnockbackItemKind.Shield ? 1 : 0);
            int cap = state.AddCapsule(at, 0);
            Assert.IsTrue(state.BreakCapsule(cap, dropTick - 1, new System.Random(1), c, "s"));
            Assert.AreEqual(kind, state.Items[state.Items.Count - 1].Kind);
            Assert.AreEqual(dropTick, state.Items[state.Items.Count - 1].DropTick);
            state.DrainPickups(new List<GameFramework.World.WorldEvent>());   //  깬 사실은 비우고 줍기만 본다
        }

        [Test]
        public void Floor_IsEmptyUntilStarterWarning()
        {
            system.Tick(Start, Dt);
            system.Tick(StarterLand - Warn - 1, Dt);
            Assert.AreEqual(0, state.Capsules.Count, "빈 바닥에서 시작한다");

            system.Tick(StarterLand - Warn, Dt);
            Assert.AreEqual(8, state.Capsules.Count);
            foreach (var c in state.Capsules) Assert.AreEqual(StarterLand, c.SpawnTick, "예고 때 넣지만 있는 것은 착지부터");
            Assert.AreEqual(8, world.Capsules.All.Count, "월드 목록에도 같이 들어간다");
            Assert.IsFalse(world.Capsules.IsAlive(state.Capsules[0].Id, StarterLand - 1));
            Assert.IsTrue(world.Capsules.IsAlive(state.Capsules[0].Id, StarterLand));

            system.Tick(StarterLand, Dt);
            Assert.AreEqual(8, state.Capsules.Count, "첫 묶음은 한 번만");
        }

        [Test]
        public void Starters_OnePerSpawnDirection_AndRespectPillars()
        {
            for (int seed = 0; seed < 30; seed++)
            {
                Build(1, seed);
                system.Tick(StarterLand - Warn, Dt);
                Assert.AreEqual(8, state.Capsules.Count, $"seed {seed}");
                for (int i = 0; i < 8; i++)
                {
                    var spawn = KnockbackSpawn.Position(i, 8, config.SpawnRadius, pillars.RotationDegrees);
                    var p = state.Capsules[i].Position;
                    Assert.LessOrEqual(Vector2.Angle(new Vector2(spawn.x, spawn.z), p), 12.1f, $"seed {seed} {i}번 방향");
                    Assert.That(p.magnitude, Is.InRange(21f * 0.67f - 1e-3f, 21f * 0.86f + 1e-3f));
                }
                AssertPlacementRules(StarterLand);
            }
        }

        [Test]
        public void StarterCapsule_NeverEmptyAndOnlySpeedOrRange()
        {
            //  물결 캡슐이면 늘 꽝인 설정이라, 아이템이 나오면 첫 묶음 뽑기를 탄 것이다.
            var alwaysEmpty = MakeConfig(1, emptyChance: 1f);
            var seen = new HashSet<KnockbackItemKind>();
            for (int seed = 0; seed < 40; seed++)
            {
                Build(1, seed);
                system.Tick(StarterLand - Warn, Dt);
                Assert.IsTrue(state.BreakCapsule(state.Capsules[0].Id, StarterLand, new System.Random(seed), alwaysEmpty, "s"));
                Assert.AreEqual(1, state.Items.Count, "꽝이 없다");
                seen.Add(state.Items[0].Kind);
            }
            CollectionAssert.AreEquivalent(new[] { KnockbackItemKind.Speed, KnockbackItemKind.Range }, seen);

            system.Tick(Wave1Land - Warn, Dt);
            int before = state.Items.Count;
            Assert.IsTrue(state.BreakCapsule(state.Capsules[state.Capsules.Count - 1].Id, Wave1Land, new System.Random(1), alwaysEmpty, "s"));
            Assert.AreEqual(before, state.Items.Count, "물결은 꽝이 있다");
        }

        [Test]
        public void FallingCapsules_KeepSpacing()
        {
            //  원을 좁혀 물결이 서로 가까이 놓이게 한다. 아직 떨어지는 중인 것과도 떨어져야 한다.
            for (int seed = 0; seed < 30; seed++)
            {
                Build(1, seed);
                state.AddZoneStage(new ZoneStage(1, Start, Start + 300, Start + 900, Vector2.zero, 12f, new Vector2(4f, 0f), 4f, 0f));
                //  이 물결보다 늦게 떨어질 것이 이미 정해져 있어도 그 자리는 피한다.
                state.AddCapsule(new Vector2(4f, 0f), Wave1Land + 100);
                int before = state.Capsules.Count;
                system.Tick(Wave1Land - Warn, Dt);
                Assert.Greater(state.Capsules.Count, before, "물결이 실제로 놓였다");
                AssertPlacementRules(Wave1Land);
            }
        }

        void AssertPlacementRules(long tick)
        {
            var standing = new List<Vector2>();
            pillars.CollectStanding(tick, standing);
            for (int i = 0; i < state.Capsules.Count; i++)
            {
                var a = state.Capsules[i];
                Assert.IsTrue(world.Floor.IsSolid(a.Position.x, a.Position.y, tick), "설 수 있는 칸");
                foreach (var p in standing) Assert.GreaterOrEqual((p - a.Position).magnitude, 2f - 1e-4f, "기둥 2 m 밖");
                for (int j = i + 1; j < state.Capsules.Count; j++)
                {
                    var b = state.Capsules[j];
                    if (a.BrokenTick <= tick || b.BrokenTick <= tick) continue;
                    Assert.GreaterOrEqual((a.Position - b.Position).magnitude, 1.6f - 1e-4f, "서로 1.6 m 밖");
                }
            }
        }

        [Test]
        public void StartCapsules_SameSeedSamePlaces()
        {
            Build(1, 5);
            system.Tick(StarterLand - Warn, Dt);
            var first = new List<Vector2>();
            foreach (var c in state.Capsules) first.Add(c.Position);

            Build(1, 5);
            system.Tick(StarterLand - Warn, Dt);
            Assert.AreEqual(8, first.Count);
            for (int i = 0; i < first.Count; i++) Assert.AreEqual(first[i], state.Capsules[i].Position);
        }

        [Test]
        public void Waves_ThreeEachEveryTenSecondsUntil65()
        {
            system.Tick(StarterLand - Warn, Dt);
            int baseCount = state.Capsules.Count;

            system.Tick(Wave1Land - Warn - 1, Dt);
            Assert.AreEqual(baseCount, state.Capsules.Count);
            system.Tick(Wave1Land - Warn, Dt);
            Assert.AreEqual(baseCount + 3, state.Capsules.Count);
            system.Tick(Wave1Land - Warn + 1, Dt);
            Assert.AreEqual(baseCount + 3, state.Capsules.Count, "한 물결은 한 번");

            for (int w = 1; w < 6; w++) system.Tick(Wave1Land + w * 500 - Warn, Dt);
            Assert.AreEqual(baseCount + 18, state.Capsules.Count);
            Assert.AreEqual(Wave6Land, state.Capsules[state.Capsules.Count - 1].SpawnTick);

            system.Tick(Wave6Land + 500, Dt);
            system.Tick(Wave6Land + 2000, Dt);
            Assert.AreEqual(baseCount + 18, state.Capsules.Count, "65초 뒤엔 더 없다");
        }

        [Test]
        public void Waves_InsideRevealedNextCircle()
        {
            system.Tick(StarterLand - Warn, Dt);
            var center = new Vector2(5f, 0f);
            state.AddZoneStage(new ZoneStage(1, Start, Start + 300, Start + 900, Vector2.zero, 12f, center, 4f, 0f));
            int before = state.Capsules.Count;
            system.Tick(Wave1Land - Warn, Dt);
            Assert.AreEqual(before + 3, state.Capsules.Count);
            for (int i = before; i < state.Capsules.Count; i++)
            {
                Assert.LessOrEqual((state.Capsules[i].Position - center).magnitude, 4f, "다음 원 안");
            }
        }

        [Test]
        public void NoCapsulesWhenItemsDisabled()
        {
            Build(0);
            system.Tick(Start, Dt);
            system.Tick(Wave1Land, Dt);
            system.Tick(Wave6Land, Dt);
            Assert.AreEqual(0, state.Capsules.Count);
            Assert.AreEqual(0, state.Version);
        }

        [Test]
        public void CrateOffWhenItemsEnabled()
        {
            var crate = new KnockbackCrateSystem(state, config, world, registry, new System.Random(1), pillars);
            crate.Tick(Start + 1000, Dt);
            crate.Tick(Start + 2000, Dt);
            Assert.IsFalse(state.Crate.HasValue);

            //  양성 대조 — 아이템이 꺼진 맵에선 상자가 나온다.
            Build(0);
            var crate2 = new KnockbackCrateSystem(state, config, world, registry, new System.Random(1), pillars);
            crate2.Tick(Start + 1000, Dt);
            Assert.IsTrue(state.Crate.HasValue);
        }

        [Test]
        public void BreakCapsule_RecordsNextTickAndDropsItemAtCapsule()
        {
            var always = new KnockbackConfig(120f, 6f, 10f, 12f, 2f, 0.5f, 5f, 11f, 30f, 18f, 0.3f, 0.55f, 3, 0.95f, 0.26f, 1.2f, 12, 6f, 0.2f, 0.5f, 0.3f, 0.1f, 0.2f, 0.8f, 8f,
                new List<MountedArcheryZoneStageConfig>(), itemsEnabled: 1, capsuleEmptyChance: 0f);
            int id = state.AddCapsule(new Vector2(3f, 4f), 50);
            int version = state.Version;

            Assert.IsTrue(state.BreakCapsule(id, 200, new System.Random(3), always, "s"));
            Assert.Greater(state.Version, version);
            Assert.AreEqual(201L, state.Capsules[0].BrokenTick);
            Assert.IsTrue(world.Capsules.IsAlive(id, 200), "깨진 틱 전엔 월드가 아직 막는다(되감기)");
            Assert.IsFalse(world.Capsules.IsAlive(id, 201));
            Assert.AreEqual(1, state.Items.Count);
            Assert.AreEqual(new Vector2(3f, 4f), state.Items[0].Position);
            Assert.AreEqual(201L, state.Items[0].DropTick);
            Assert.AreEqual(201L + 600, state.Items[0].ExpireTick);

            Assert.IsFalse(state.BreakCapsule(id, 202, new System.Random(3), always, "s"), "두 번 깨지 않는다");
            Assert.AreEqual(1, state.Items.Count);
        }

        [Test]
        public void BreakCapsule_EmptyRoll_NoItem()
        {
            var never = new KnockbackConfig(120f, 6f, 10f, 12f, 2f, 0.5f, 5f, 11f, 30f, 18f, 0.3f, 0.55f, 3, 0.95f, 0.26f, 1.2f, 12, 6f, 0.2f, 0.5f, 0.3f, 0.1f, 0.2f, 0.8f, 8f,
                new List<MountedArcheryZoneStageConfig>(), itemsEnabled: 1, capsuleEmptyChance: 1f);
            int id = state.AddCapsule(Vector2.zero, 0);
            Assert.IsTrue(state.BreakCapsule(id, 10, new System.Random(3), never, "s"));
            Assert.AreEqual(0, state.Items.Count);
            Assert.AreEqual(11L, state.Capsules[0].BrokenTick);
        }

        [Test]
        public void Pickup_NearestStandingBody()
        {
            system.Tick(Start, Dt);
            var near = AddBody("near", 0f, 0f);
            var far = AddBody("far", 0f, 0f);
            DropItem(KnockbackItemKind.Speed, new Vector2(8f, 0f));
            MoveTo(near, new Vector2(8.3f, 0f));
            MoveTo(far, new Vector2(8.6f, 0f));
            system.Tick(Start + 1, Dt);
            Assert.AreEqual(1, LoadoutOf("near").SpeedLevel);
            Assert.AreEqual(0, LoadoutOf("far").SpeedLevel);
            Assert.AreEqual(0, state.Items.Count);
            Assert.AreEqual(1, state.PendingPickups.Count, "주운 사람이 사건으로 나간다");
            Assert.AreEqual("near", state.PendingPickups[0].actorId);
            Assert.AreEqual((int)KnockbackItemKind.Speed, state.PendingPickups[0].itemKind);
        }

        [Test]
        public void Pickup_TieGoesToLowerId_AndRadiusEdge()
        {
            system.Tick(Start, Dt);
            var b = AddBody("b", 0f, 0f);
            var a = AddBody("a", 0f, 0f);
            DropItem(KnockbackItemKind.Range, new Vector2(8f, 0f));
            MoveTo(a, new Vector2(8.96f, 0f));
            MoveTo(b, new Vector2(8.96f, 0f));
            system.Tick(Start + 1, Dt);
            Assert.AreEqual(1, state.Items.Count, "0.96 m는 줍기 반경 0.95 밖");
            MoveTo(a, new Vector2(8.5f, 0f));
            MoveTo(b, new Vector2(7.5f, 0f));
            system.Tick(Start + 2, Dt);
            Assert.AreEqual(1, LoadoutOf("a").RangeLevel, "거리가 같으면 id가 앞선 쪽");
            Assert.AreEqual(0, LoadoutOf("b").RangeLevel);
        }

        [Test]
        public void Pickup_ToGauge_RemovesItem_EventFlag()
        {
            system.Tick(Start, Dt);
            var a = AddBody("a", 8f, 0f);
            LoadoutOf("a").SpeedLevel = KnockbackLoadout.MaxSpeedLevel;
            DropItem(KnockbackItemKind.Speed, new Vector2(8f, 0f));
            system.Tick(Start + 1, Dt);
            Assert.AreEqual(KnockbackLoadout.MaxSpeedLevel, LoadoutOf("a").SpeedLevel);
            Assert.AreEqual(0, state.Items.Count, "받을 수 없어도 줍는다");
            Assert.AreEqual(15, LoadoutOf("a").SuperGauge);
            Assert.AreEqual(1, state.PendingPickups.Count);
            Assert.IsTrue(state.PendingPickups[0].toGauge);
            Assert.AreEqual(15, state.PendingPickups[0].gaugeGain);
        }

        [Test]
        public void Pickup_ToGauge_NearFull_ReportsActualGain()
        {
            system.Tick(Start, Dt);
            AddBody("a", 8f, 0f);
            LoadoutOf("a").SpeedLevel = KnockbackLoadout.MaxSpeedLevel;
            LoadoutOf("a").SuperGauge = 91;
            DropItem(KnockbackItemKind.Speed, new Vector2(8f, 0f));
            system.Tick(Start + 1, Dt);
            Assert.AreEqual(100, LoadoutOf("a").SuperGauge);
            Assert.AreEqual(9, state.PendingPickups[0].gaugeGain, "100에서 멈춘 만큼만 알린다");
        }

        [Test]
        public void Pickup_FullSkillSlot_ToGauge_KeepsSkill()
        {
            system.Tick(Start, Dt);
            var a = AddBody("a", 8f, 0f);
            a.Get<KnockbackGun>().Skill = KnockbackSkill.Bomb;
            DropItem(KnockbackItemKind.Spread, new Vector2(8f, 0f));
            DropItem(KnockbackItemKind.Range, new Vector2(8.1f, 0f));
            system.Tick(Start + 1, Dt);
            Assert.AreEqual(KnockbackSkill.Bomb, a.Get<KnockbackGun>().Skill);
            Assert.AreEqual(0, state.Items.Count);
            Assert.AreEqual(15, LoadoutOf("a").SuperGauge);
            Assert.AreEqual(2, state.PendingPickups.Count);
            int toGauge = 0;
            foreach (var p in state.PendingPickups) if (p.toGauge) toGauge++;
            Assert.AreEqual(1, toGauge, "장착한 사거리는 게이지가 아니다");
        }

        [Test]
        public void Pickup_BombSetsHasBombAndAmmoFillsGun()
        {
            system.Tick(Start, Dt);
            var a = AddBody("a", 8f, 0f);
            a.Get<KnockbackGun>().Ammo = 1;
            DropItem(KnockbackItemKind.Bomb, new Vector2(8f, 0f));
            DropItem(KnockbackItemKind.Ammo, new Vector2(8.2f, 0f));
            system.Tick(Start + 1, Dt);
            Assert.AreEqual(KnockbackSkill.Bomb, a.Get<KnockbackGun>().Skill);
            Assert.AreEqual(1, LoadoutOf("a").AmmoBonus);
            Assert.AreEqual(2, a.Get<KnockbackGun>().Ammo);
        }

        [Test]
        public void Pickup_NotWhileFlying_FallingOrEliminated()
        {
            system.Tick(Start, Dt);
            var a = AddBody("a", 8f, 0f);
            DropItem(KnockbackItemKind.Speed, new Vector2(8f, 0f));
            a.Get<KnockbackBody>().KnockbackEndTick = Start + 10;
            system.Tick(Start + 5, Dt);
            Assert.AreEqual(0, LoadoutOf("a").SpeedLevel, "날아가는 중");

            MoveTo(a, new Vector2(8f, 0f), -1f);
            a.Get<KnockbackBody>().KnockbackEndTick = 0;
            system.Tick(Start + 6, Dt);
            Assert.AreEqual(0, LoadoutOf("a").SpeedLevel, "떨어지는 중");

            MoveTo(a, new Vector2(8f, 0f));
            state.EliminatedTick["a"] = Start;
            system.Tick(Start + 7, Dt);
            Assert.AreEqual(0, LoadoutOf("a").SpeedLevel, "탈락");

            state.EliminatedTick.Remove("a");
            system.Tick(Start + 8, Dt);
            Assert.AreEqual(1, LoadoutOf("a").SpeedLevel, "양성 대조 - 서 있으면 줍는다");
        }

        [Test]
        public void Pickup_NotBeforeDropTick()
        {
            system.Tick(Start, Dt);
            var a = AddBody("a", 8f, 0f);
            DropItem(KnockbackItemKind.Speed, new Vector2(8f, 0f), dropTick: Start + 10, expireTick: Start + 610);
            system.Tick(Start + 9, Dt);
            Assert.AreEqual(0, LoadoutOf("a").SpeedLevel);
            system.Tick(Start + 10, Dt);
            Assert.AreEqual(1, LoadoutOf("a").SpeedLevel);
        }

        [Test]
        public void Item_ExpiresAfter12s()
        {
            system.Tick(Start, Dt);
            DropItem(KnockbackItemKind.Speed, new Vector2(8f, 0f), Start + 1, Start + 601);
            system.Tick(Start + 600, Dt);
            Assert.AreEqual(1, state.Items.Count);
            int version = state.Version;
            system.Tick(Start + 601, Dt);
            Assert.AreEqual(0, state.Items.Count);
            Assert.Greater(state.Version, version);
            Assert.AreEqual(0, state.PendingPickups.Count, "시간이 다 돼 사라진 것은 누가 주운 게 아니다");
        }

        [Test]
        public void Item_RemovedWhenFloorGone()
        {
            system.Tick(Start, Dt);
            DropItem(KnockbackItemKind.Speed, new Vector2(8f, 0f), Start + 1, Start + 601);
            system.Tick(Start + 2, Dt);
            Assert.AreEqual(1, state.Items.Count);

            int tile = world.Floor.TileIndexAt(8f, 0f);
            Assert.GreaterOrEqual(tile, 0);
            world.Floor.SetCollapseTick(tile, Start + 3);
            system.Tick(Start + 3, Dt);
            Assert.AreEqual(0, state.Items.Count);
        }

        [Test]
        public void ItemsDisabled_PickupDoesNothing()
        {
            Build(0);
            var a = AddBody("a", 8f, 0f);
            DropItem(KnockbackItemKind.Speed, new Vector2(8f, 0f));
            system.Tick(Start + 1, Dt);
            Assert.AreEqual(0, LoadoutOf("a").SpeedLevel);
        }

        [Test]
        public void 안_깬_캡슐은_착지_15초_뒤_사라지고_바닥에_쌓이지_않는다()
        {
            Build(life: 15f);
            int most = 0;
            var alive = new List<Vector2>();
            for (long t = Start; t <= Wave6Land + 1000; t++)
            {
                system.Tick(t, Dt);
                world.Capsules.CollectAliveCenters(t, alive);
                most = System.Math.Max(most, alive.Count);
            }
            foreach (var capsule in state.Capsules) Assert.AreEqual(capsule.SpawnTick + 750, capsule.ExpireTick);
            Assert.AreEqual(0, alive.Count, "마지막 물결도 15초 뒤엔 없다");
            Assert.LessOrEqual(most, 11, "첫 묶음 8개와 첫 물결 3개가 겹칠 때가 가장 많다");

            var first = state.Capsules[0];
            Assert.IsFalse(state.BreakCapsule(first.Id, first.ExpireTick, new System.Random(1), config, "s"), "사라진 뒤엔 못 깬다");
            Assert.AreEqual(first.ExpireTick, KnockbackStateBroadcastSystem.ToWire(state, registry).Capsules[0].ExpireTick);
            Assert.AreEqual(first.ExpireTick, KnockbackStateBroadcastSystem.ToWire(state, registry).Capsules[0].BrokenTick, "사라지는 때를 모르는 옛 앱도 같은 틱에 치운다");
        }

        [Test]
        public void Broadcast_IncludesCapsulesAndItems()
        {
            int a = state.AddCapsule(new Vector2(1f, 2f), 100);
            int b = state.AddCapsule(new Vector2(-3f, 4f), 120);
            DropItem(KnockbackItemKind.Bomb, new Vector2(-3f, 4f), 301, 901);
            state.BreakCapsule(a, 300, new System.Random(1), config, "s");

            var wire = KnockbackStateBroadcastSystem.ToWire(state, registry);
            Assert.AreEqual(state.Capsules.Count, wire.Capsules.Count);
            Assert.AreEqual(1f, wire.Capsules[0].X);
            Assert.AreEqual(2f, wire.Capsules[0].Z);
            Assert.AreEqual(100L, wire.Capsules[0].SpawnTick);
            Assert.AreEqual(301L, wire.Capsules[0].BrokenTick, "깨진 캡슐은 깨진 틱이 실린다");
            int last = wire.Capsules.Count - 1;
            Assert.AreEqual(-1L, wire.Capsules[1].BrokenTick, "안 깨진 건 -1");
            Assert.AreEqual(0L, wire.Capsules[1].ExpireTick, "수명이 없으면 0");
            Assert.GreaterOrEqual(wire.Items.Count, 1);
            Assert.AreEqual((int)KnockbackItemKind.Bomb, wire.Items[0].Kind);
            Assert.AreEqual(-3f, wire.Items[0].X);
            Assert.AreEqual(301L, wire.Items[0].DropTick);
            Assert.AreEqual(901L, wire.Items[0].ExpireTick);
        }

        [Test]
        public void StateVersionBumps_WhenCapsulesAndItemsChange()
        {
            system.Tick(StarterLand - Warn, Dt);
            int v = state.Version;
            Assert.Greater(v, 0, "시작 캡슐이 생기면 판본이 오른다");
            var a = AddBody("a", 8f, 0f);
            DropItem(KnockbackItemKind.Speed, new Vector2(8f, 0f));
            int v2 = state.Version;
            system.Tick(Start + 1, Dt);
            Assert.Greater(state.Version, v2, "줍기도 판본을 올린다");
        }

        [Test]
        public void CreatorAddsLoadoutOnlyOnItemMaps()
        {
            foreach (var enabled in new[] { 1, 0 })
            {
                var cfg = MakeConfig(enabled);
                var reg = new GameFramework.World.EntityRegistry();
                var creator = new KnockbackPlayerCreator(reg, cfg);
                creator.Create(new CharacterCreationData { entityId = "x", visualId = "v", maxHP = 1, currentHP = 1 });
                Assert.AreEqual(enabled == 1, reg.Get("x").Get<KnockbackLoadout>() != null);
            }
        }
    }
}
