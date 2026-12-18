using GameFramework;
using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    /// <summary>쓰러진 몸을 끝 틱까지 돌려 부활시키는 시험 도우미(실서버의 End 맨 앞 시스템과 같은 조립).</summary>
    public static class DownedTestSupport
    {
        public static SkydiveConfig Config(float downedSeconds = 1f)
            => new SkydiveConfig(
                spreadFallSpeed: 60f, diveFallSpeed: 90f, glideFallSpeed: 6f,
                spreadMoveSpeed: 12f, diveMoveSpeed: 9f, glideMoveSpeed: 14f,
                spreadTurnAccel: 22f, diveTurnAccel: 6f, glideTurnAccel: 18f,
                fallApproach: 29f, postureRate: 4f,
                bodyRadius: 0.4f, bodyHeight: 1.8f, groundY: 0f,
                staminaMax: 100f, glideDrain: 20f, groundRecover: 40f,
                groundMoveSpeed: 4f, groundAccel: 100f, jumpPower: 11f, poseClearance: 5f, fallBrake: 150f,
                glideWindLag: 0.2f, spreadWindLag: 2.06f, diveWindLag: 3.1f,
                landingLethalSpeed: 15f,
                restitution: 0.35f, downedSeconds: downedSeconds,
                landingStumbleSpeed: 18f, stumbleSeconds: 0.5f);

        public static SkydiveDownedSystem System(GameFramework.World.EntityRegistry registry,
                                                 RecordingEventSink sink = null,
                                                 CheckpointField checkpoints = null,
                                                 SavePadField pads = null, float downedSeconds = 1f)
            => new SkydiveDownedSystem(registry, Config(downedSeconds), checkpoints ?? SkydiveTestCourse.Checkpoints(),
                                       sink ?? new RecordingEventSink(), pads);

        public static void RespawnAtEnd(GameFramework.World.EntityRegistry registry, GameFramework.World.Entity diver,
                                        RecordingEventSink sink = null, CheckpointField checkpoints = null,
                                        SavePadField pads = null, float downedSeconds = 1f)
        {
            long endTick = diver.Get<SkydiveDowned>().EndTick;
            System(registry, sink, checkpoints, pads, downedSeconds).Tick(endTick, 0.02f);
        }
    }

    /// <summary>
    /// 공유 월드 Detection이 거는 착지 반죽을 월드 없이 흉내 낸다 — 월드와 같은 규칙 함수
    /// (<see cref="SkydiveLanding.TryBeginDown"/>)를 같은 대상(캐릭터·시뮬 대상)에 부른다.
    /// </summary>
    public sealed class LandingDownStep
    {
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly SkydiveConfig config;
        private readonly RetryField retries;

        public LandingDownStep(GameFramework.World.EntityRegistry registry, SkydiveConfig config, RetryField retries = null)
        {
            this.registry = registry;
            this.config = config;
            this.retries = retries;
        }

        public void Tick(long tick, float deltaTime)
        {
            foreach (var entity in registry.All)
            {
                if (entity.Get<EntityKind>()?.Kind != EntityType.Character || entity.Has<GameFramework.World.Simulated>() == false)
                {
                    continue;
                }
                SkydiveLanding.TryBeginDown(entity, retries, tick, deltaTime, config);
            }
        }
    }

    public class SkydiveDownedSystemTests
    {
        const float DeltaTime = 0.02f;

        static GameFramework.World.Entity Diver(string id, float y)
        {
            var e = new GameFramework.World.Entity(id);
            e.Add(new GameFramework.World.Transform { Position = new Vector3(0f, y, 0f).ToNumerics() });
            e.Add(new GameFramework.World.Velocity());
            e.Add(new EntityKind(EntityType.Character));
            e.Add(new GameFramework.World.Simulated());
            e.Add(new LandingImpact());
            return e;
        }

        static LandingDownStep Landing(GameFramework.World.EntityRegistry r, RecordingEventSink sink = null)
            => new LandingDownStep(r, DownedTestSupport.Config());

        [Test]
        public void 세게_착지하면_그_틱엔_부활하지_않고_쓰러진다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = Diver("a", 10f);
            diver.Get<LandingImpact>().DownwardSpeed = 60f;
            registry.Add(diver);
            var sink = new RecordingEventSink();

            Landing(registry, sink).Tick(5, DeltaTime);

            Assert.AreEqual(10f, GameFramework.World.EntityMotionExtensions.GetPosition(diver).y, 1e-3f);
            Assert.IsTrue(SkydiveDown.IsDowned(diver));
            Assert.AreEqual(SkydiveRespawnCause.Landing, diver.Get<SkydiveDowned>().Cause);
            Assert.AreEqual(0, sink.Events.Count);
        }

        [Test]
        public void 끝_틱_전에는_일어나지_않는다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = Diver("a", 10f);
            diver.Get<LandingImpact>().DownwardSpeed = 60f;
            registry.Add(diver);
            Landing(registry).Tick(5, DeltaTime);

            DownedTestSupport.System(registry).Tick(diver.Get<SkydiveDowned>().EndTick - 1, DeltaTime);

            Assert.IsTrue(SkydiveDown.IsDowned(diver), "대조: 끝 틱 전에 일어났다");
            Assert.AreEqual(10f, GameFramework.World.EntityMotionExtensions.GetPosition(diver).y, 1e-3f);
        }

        [Test]
        public void 끝_틱에_지금과_같은_자리로_부활하고_사건은_한_번()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = Diver("a", 10f);
            diver.Get<LandingImpact>().DownwardSpeed = 60f;
            registry.Add(diver);
            var sink = new RecordingEventSink();
            Landing(registry, sink).Tick(5, DeltaTime);

            var downedSystem = DownedTestSupport.System(registry, sink);
            downedSystem.Tick(diver.Get<SkydiveDowned>().EndTick, DeltaTime);
            downedSystem.Tick(diver.Get<SkydiveDowned>()?.EndTick ?? 1000, DeltaTime);   // 두 번 돌려도 사건은 한 번

            Vector3 expected = SkydiveTestCourse.RespawnPoints[200f] + new Vector3(2f, 0f, 0f);
            Vector3 p = GameFramework.World.EntityMotionExtensions.GetPosition(diver);
            Assert.AreEqual(expected.x, p.x, 1e-3f);
            Assert.AreEqual(expected.y, p.y, 1e-3f);
            Assert.AreEqual(expected.z, p.z, 1e-3f);
            Assert.IsFalse(SkydiveDown.IsDowned(diver));
            Assert.AreEqual(1, sink.Events.Count);
            Assert.AreEqual(SkydiveRespawnCause.Landing, ((SkydiveRespawnEvent)sink.Events[0]).cause);
        }

        [Test]
        public void 쓰러진_몸은_문_레이저_재도전이_다시_안_건다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = new GameFramework.World.Entity("a");
            diver.Add(new GameFramework.World.Transform { Position = new Vector3(0f, 99.8f, 0f).ToNumerics() });
            diver.Add(new GameFramework.World.Velocity());
            diver.Add(new EntityKind(EntityType.Character));
            diver.Add(new GameFramework.World.Simulated());
            diver.Add(new Stamina { Current = 10f });
            diver.Add(new Posture { Axis = 1f, Gliding = true });
            registry.Add(diver);
            SkydiveDown.Begin(diver, SkydiveRespawnCause.Landing, 10, DeltaTime, DownedTestSupport.Config());
            var sink = new RecordingEventSink();

            //  문(닫힌 틱), 레이저(빔 가로지름), 재도전 구역 모두 이 몸 자리에 둔다.
            var go = new GameObject("door-test");
            go.transform.position = new Vector3(0f, 100f, 0f);
            var volume = go.AddComponent<DoorVolume>();
            volume.HalfWidth = 5f; volume.HalfDepth = 5f; volume.Thickness = 0.5f;
            volume.Period = 20; volume.OpenTicks = 6; volume.MoveTicks = 4; volume.Phase = 0;
            try
            {
                var doors = new DoorField();
                doors.Add(volume);
                var lasers = new LaserField();
                lasers.Add(new Laser(new System.Numerics.Vector3(-5f, 99f, 0f), length: 10f, radius: 0.1f,
                    startAngle: 0f, angularSpeed: 0f, sweepHalfRange: 0f, period: 0, onTicks: 0, phase: 0));
                var retry = new RetryField();
                retry.Add(new RetryZone(150f, new Vector3(0f, 270f, 0f)));
                var cfg = DownedTestSupport.Config();
                var cp = SkydiveTestCourse.Checkpoints();

                var laser = new SkydiveLaserSystem(registry, lasers, cfg, cp, sink);
                laser.Tick(12, DeltaTime);
                diver.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 98f, 0f).ToNumerics();
                diver.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 99.8f, 0f).ToNumerics();
                laser.Tick(12, DeltaTime);
                new SkydiveDoorSystem(registry, doors, cfg, cp, sink).Tick(12, DeltaTime);
                new SkydiveRetrySystem(registry, retry, cfg, sink).Tick(12, DeltaTime);

                Assert.AreEqual(SkydiveRespawnCause.Landing, diver.Get<SkydiveDowned>().Cause, "원인이 덮어써졌다");
                Assert.AreEqual(99.8f, GameFramework.World.EntityMotionExtensions.GetPosition(diver).y, 1e-3f, "쓰러진 몸이 순간이동했다");
                Assert.AreEqual(0, diver.Get<GameFramework.World.Transform>().TeleportCount);
                Assert.AreEqual(0, sink.Events.Count);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void 같은_틱_착지와_문이면_쓰러짐_하나_사건_하나()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = Diver("a", 99.8f);
            diver.Add(new FinishState());
            diver.Get<LandingImpact>().DownwardSpeed = 60f;
            registry.Add(diver);
            var sink = new RecordingEventSink();
            var go = new GameObject("door-test");
            go.transform.position = new Vector3(0f, 100f, 0f);
            var volume = go.AddComponent<DoorVolume>();
            volume.HalfWidth = 5f; volume.HalfDepth = 5f; volume.Thickness = 0.5f;
            volume.Period = 20; volume.OpenTicks = 6; volume.MoveTicks = 4; volume.Phase = 0;
            try
            {
                var doors = new DoorField();
                doors.Add(volume);
                var cfg = DownedTestSupport.Config();
                var cp = SkydiveTestCourse.Checkpoints();

                //  착지 반죽은 공유 월드(Detection)가 먼저 건다 → 그 뒤 End의 문은 쓰러진 몸을 건너뛴다(스펙 §8).
                new LandingDownStep(registry, cfg).Tick(12, DeltaTime);
                new SkydiveDoorSystem(registry, doors, cfg, cp, sink).Tick(12, DeltaTime);
                Assert.AreEqual(SkydiveRespawnCause.Landing, diver.Get<SkydiveDowned>().Cause, "월드가 먼저 건 착지가 이긴다");

                DownedTestSupport.RespawnAtEnd(registry, diver, sink);
                Assert.AreEqual(1, sink.Events.Count);
                Assert.AreEqual(SkydiveRespawnCause.Landing, ((SkydiveRespawnEvent)sink.Events[0]).cause);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        static Laser Beam(float x, float z = 0f)
            => new Laser(new System.Numerics.Vector3(x, 1600f, z), length: 10f, radius: 0.1f,
                startAngle: 0f, angularSpeed: 0f, sweepHalfRange: 0f, period: 0, onTicks: 0, phase: 0);

        static GameFramework.World.Entity LaserDiver()
        {
            var e = Diver("a", 1650f);
            e.Add(new Stamina { Current = 10f });
            e.Add(new Posture { Axis = 1f, Gliding = true });
            return e;
        }

        [Test]
        public void 레이저_부활_첫_틱에_죽은_자리에서_쓸지_않는다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = LaserDiver();
            registry.Add(diver);
            var lasers = new LaserField();
            lasers.Add(Beam(-5f));          // 죽이는 빔
            lasers.Add(Beam(3f, -2f));      // 죽은 자리(0,1550,0)→부활 자리(32,1800,-10) 선분만 지나는 빔(두 자리엔 안 닿는다)
            var system = new SkydiveLaserSystem(registry, lasers, DownedTestSupport.Config(), SkydiveTestCourse.Checkpoints(), new RecordingEventSink());

            system.Tick(1, DeltaTime);
            diver.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 1550f, 0f).ToNumerics();
            system.Tick(2, DeltaTime);   // 죽음
            long endTick = diver.Get<SkydiveDowned>().EndTick;
            system.Tick(3, DeltaTime);   // 쓰러진 동안
            DownedTestSupport.RespawnAtEnd(registry, diver);

            //  죽은 자리(1550) → 부활 자리(1800) 선분이 빔(1600)을 지난다. 기준점을 안 비웠다면 여기서 걸린다.
            //  무적을 피하려고 무적이 끝난 시각 뒤 틱을 쓴다.
            long later = endTick + (long)(2.5f / DeltaTime);
            system.Tick(later - 1, DeltaTime);
            system.Tick(later, DeltaTime);

            Assert.IsFalse(SkydiveDown.IsDowned(diver), "부활 뒤 기준점이 남아 죽은 자리에서 쓸어 다시 쓰러졌다");
        }

        [Test]
        public void 레이저_부활_뒤_무적은_지금과_같다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = LaserDiver();
            registry.Add(diver);
            var lasers = new LaserField();
            lasers.Add(Beam(-5f));
            lasers.Add(Beam(27f, -10f));   // 부활 자리 바로 아래
            var system = new SkydiveLaserSystem(registry, lasers, DownedTestSupport.Config(), SkydiveTestCourse.Checkpoints(), new RecordingEventSink());

            system.Tick(1, DeltaTime);
            diver.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 1550f, 0f).ToNumerics();
            system.Tick(2, DeltaTime);
            long endTick = diver.Get<SkydiveDowned>().EndTick;
            system.Tick(3, DeltaTime);
            DownedTestSupport.RespawnAtEnd(registry, diver);
            system.Tick(endTick, DeltaTime);   // 기준점만 잡는다

            diver.Get<GameFramework.World.Transform>().Position = new Vector3(32f, 1550f, -10f).ToNumerics();
            system.Tick(endTick + 1, DeltaTime);
            Assert.IsFalse(SkydiveDown.IsDowned(diver), "부활 직후 무적 안에서 빔에 다시 죽었다");

            //  대조: 무적(2초)이 지난 뒤에는 같은 빔에 죽는다.
            long after = endTick + (long)(2.5f / DeltaTime);
            diver.Get<GameFramework.World.Transform>().Position = new Vector3(32f, 1650f, -10f).ToNumerics();
            system.Tick(after - 1, DeltaTime);
            diver.Get<GameFramework.World.Transform>().Position = new Vector3(32f, 1550f, -10f).ToNumerics();
            system.Tick(after, DeltaTime);
            Assert.IsTrue(SkydiveDown.IsDowned(diver), "무적이 끝났는데도 안 죽는다 — 시험이 아무것도 안 잰다");
        }

        [Test]
        public void 쓰러짐이_한_틱이어도_레이저_사망_뒤_무적이_지켜진다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = LaserDiver();
            registry.Add(diver);
            var lasers = new LaserField();
            lasers.Add(Beam(-5f));
            lasers.Add(Beam(27f, -10f));   // 부활 자리 바로 아래
            var cfg = DownedTestSupport.Config(0.001f);
            var system = new SkydiveLaserSystem(registry, lasers, cfg, SkydiveTestCourse.Checkpoints(), new RecordingEventSink());

            system.Tick(1, DeltaTime);
            diver.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 1550f, 0f).ToNumerics();
            system.Tick(2, DeltaTime);
            long endTick = diver.Get<SkydiveDowned>().EndTick;
            Assert.LessOrEqual(endTick, 3, "시험 전제: 쓰러지는 동안 레이저 틱이 안 돈다");

            DownedTestSupport.RespawnAtEnd(registry, diver, null, null, null, 0.001f);
            system.Tick(endTick, DeltaTime);   // 죽은 자리 -> 부활 자리를 쓸면 안 된다
            Assert.IsFalse(SkydiveDown.IsDowned(diver), "죽은 자리에서 부활 자리로 쓸어 다시 죽었다");

            diver.Get<GameFramework.World.Transform>().Position = new Vector3(32f, 1550f, -10f).ToNumerics();
            system.Tick(endTick + 1, DeltaTime);
            Assert.IsFalse(SkydiveDown.IsDowned(diver), "무적이 안 잡혔다");
        }

        [Test]
        public void 쓰러짐이_한_틱이어도_착지_부활_뒤_죽은_자리에서_쓸지_않는다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = LaserDiver();
            diver.Get<LandingImpact>().DownwardSpeed = 60f;
            registry.Add(diver);
            var lasers = new LaserField();
            //  죽은 자리(0,1650,0) -> 부활 자리(32,1800,-10) 선분이 y=1700에서 (10.7,-3.3)을 지난다. 두 자리엔 안 닿는다.
            lasers.Add(new Laser(new System.Numerics.Vector3(8f, 1700f, -3.3f), length: 10f, radius: 0.1f,
                startAngle: 0f, angularSpeed: 0f, sweepHalfRange: 0f, period: 0, onTicks: 0, phase: 0));
            var cfg = DownedTestSupport.Config(0.001f);
            var laser = new SkydiveLaserSystem(registry, lasers, cfg, SkydiveTestCourse.Checkpoints(), new RecordingEventSink());

            laser.Tick(1, DeltaTime);   // 죽는 자리를 기준점으로 캐시
            new LandingDownStep(registry, cfg).Tick(1, DeltaTime);
            DownedTestSupport.RespawnAtEnd(registry, diver, null, null, null, 0.001f);
            laser.Tick(diver.Get<SkydiveDowned>()?.EndTick ?? 2, DeltaTime);

            Assert.IsFalse(SkydiveDown.IsDowned(diver), "부활 첫 틱에 죽은 자리에서 쓸어 죽었다");
        }

        [Test]
        public void 부활이_던져도_쓰러짐_표식은_이미_떼어져_있다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = new GameFramework.World.Entity("a");   // Transform이 없어 부활이 던진다
            diver.Add(new EntityKind(EntityType.Character));
            diver.Add(new SkydiveDowned { StartTick = 0, EndTick = 1, Cause = SkydiveRespawnCause.Landing, DeathY = 10f });
            registry.Add(diver);

            try { DownedTestSupport.System(registry).Tick(1, DeltaTime); } catch (System.Exception) { }

            Assert.IsFalse(SkydiveDown.IsDowned(diver), "던진 뒤에도 표식이 남아 매 틱 다시 던진다");
        }
    }
}
