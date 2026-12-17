using GameFramework;
using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    public class SkydiveLaserSystemTests
    {
        const float DeltaTime = 0.02f;

        static SkydiveConfig Config()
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
                restitution: 0.35f, downedSeconds: 1f,
                landingStumbleSpeed: 18f, stumbleSeconds: 0.5f);

        //  선반 1800과 1400 사이, x축을 따라 통로를 가로지르는 고정 빔.
        static Laser CrossingLaser()
            => new Laser(new System.Numerics.Vector3(-5f, 1600f, 0f), length: 10f, radius: 0.1f,
                startAngle: 0f, angularSpeed: 0f, sweepHalfRange: 0f, period: 0, onTicks: 0, phase: 0);

        //  선반 1800 부활 지점(30,1800,-10) 바로 아래를 지나는 빔 — "부활 지점 근처를 지나는 빔"
        //  시나리오를 실제로 재현해 무적 창이 없으면 곧바로 다시 걸리게 만든다.
        static Laser LaserNearRespawnPoint()
            => new Laser(new System.Numerics.Vector3(27f, 1600f, -10f), length: 10f, radius: 0.1f,
                startAngle: 0f, angularSpeed: 0f, sweepHalfRange: 0f, period: 0, onTicks: 0, phase: 0);

        static GameFramework.World.Entity Diver(string id, Vector3 position)
        {
            var entity = new GameFramework.World.Entity(id);
            entity.Add(new GameFramework.World.Transform { Position = position.ToNumerics() });
            entity.Add(new GameFramework.World.Velocity());
            entity.Add(new EntityKind(EntityType.Character));
            entity.Add(new GameFramework.World.Simulated());
            entity.Add(new Stamina { Current = 10f });
            entity.Add(new Posture { Axis = 1f, Gliding = true });
            return entity;
        }

        static SkydiveLaserSystem BuildSystem(GameFramework.World.EntityRegistry registry, LaserField laserField,
                                              CheckpointField checkpoints = null)
            => new SkydiveLaserSystem(registry, laserField, Config(), checkpoints ?? SkydiveTestCourse.Checkpoints(), new RecordingEventSink());

        [Test]
        public void 레이저를_지나면_마지막_선반으로_되돌아가고_스태미나가_찬다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = Diver("diver-1", new Vector3(0f, 1650f, 0f));   // 선반 1800 아래, 빔(1600) 위
            registry.Add(diver);

            var laserField = new LaserField();
            laserField.Add(CrossingLaser());

            var system = BuildSystem(registry, laserField);

            system.Tick(1, DeltaTime);   // 첫 틱 — 위치만 캐시
            diver.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 1550f, 0f).ToNumerics();   // 빔을 뚫고 낙하
            system.Tick(2, DeltaTime);   // 이번 틱에 지나온 경로가 빔을 가로지른다
            Assert.AreEqual(1550f, diver.Get<GameFramework.World.Transform>().Position.Y, 0.001f, "죽는 틱에 바로 부활했다");
            DownedTestSupport.RespawnAtEnd(registry, diver);

            var transform = diver.Get<GameFramework.World.Transform>();
            var expected = SkydiveTestCourse.RespawnPoints[1800f] + new Vector3(2f, 0f, 0f);   // 첫 부활은 spread 각도 0
            Assert.AreEqual(expected.x, transform.Position.X, 0.001f);
            Assert.AreEqual(expected.y, transform.Position.Y, 0.001f);
            Assert.AreEqual(expected.z, transform.Position.Z, 0.001f);

            var stamina = diver.Get<Stamina>();
            Assert.AreEqual(Config().StaminaMax, stamina.Current);
            Assert.IsFalse(stamina.Exhausted);

            var posture = diver.Get<Posture>();
            Assert.AreEqual(0f, posture.Axis);
            Assert.IsFalse(posture.Gliding);
        }

        [Test]
        public void 부활은_텔레포트_카운트를_올린다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = Diver("diver-1", new Vector3(0f, 1650f, 0f));
            registry.Add(diver);

            var laserField = new LaserField();
            laserField.Add(CrossingLaser());

            var system = BuildSystem(registry, laserField);

            Assert.AreEqual(0, diver.Get<GameFramework.World.Transform>().TeleportCount);

            system.Tick(1, DeltaTime);
            diver.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 1550f, 0f).ToNumerics();
            system.Tick(2, DeltaTime);
            Assert.AreEqual(0, diver.Get<GameFramework.World.Transform>().TeleportCount, "쓰러지는 틱엔 순간이동이 없다");
            DownedTestSupport.RespawnAtEnd(registry, diver);

            //  클라가 이 카운트 변화를 보고 보간 대신 스냅 처리한다 — 부활은 이어지는 이동이 아니다.
            Assert.AreEqual(1, diver.Get<GameFramework.World.Transform>().TeleportCount);
        }

        [Test]
        public void 첫_틱은_캐시된_위치가_없어_아무도_판정하지_않는다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            //  원점에서 이 위치까지 지나왔다고 잘못 가정하면 빔(1600)을 가로지르는 자리.
            var start = new Vector3(0f, 1700f, 0f);
            var diver = Diver("diver-1", start);
            registry.Add(diver);

            var laserField = new LaserField();
            laserField.Add(CrossingLaser());

            var system = BuildSystem(registry, laserField);

            system.Tick(1, DeltaTime);

            var transform = diver.Get<GameFramework.World.Transform>();
            Assert.AreEqual(start.x, transform.Position.X, 0.001f);
            Assert.AreEqual(start.y, transform.Position.Y, 0.001f);
            Assert.AreEqual(start.z, transform.Position.Z, 0.001f);
            Assert.AreEqual(0, transform.TeleportCount);
        }

        [Test]
        public void 무적_시간_동안은_같은_빔에_다시_걸려도_되돌아가지_않는다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = Diver("diver-1", new Vector3(0f, 1650f, 0f));
            registry.Add(diver);

            var laserField = new LaserField();
            laserField.Add(CrossingLaser());
            laserField.Add(LaserNearRespawnPoint());   // 부활 지점(32,1800,-10) 바로 아래를 지나는 빔

            var system = BuildSystem(registry, laserField);

            system.Tick(1, DeltaTime);
            diver.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 1550f, 0f).ToNumerics();
            system.Tick(2, DeltaTime);   // 쓰러짐
            long endTick = diver.Get<SkydiveDowned>().EndTick;
            system.Tick(3, DeltaTime);   // 쓰러진 동안에도 도는 틱 — 부활 뒤 무적을 여기서 미리 잡는다
            DownedTestSupport.RespawnAtEnd(registry, diver);   // 부활(→ 30,1800,-10) — 무적 창은 쓰러진 동안 이미 잡혀 있다
            system.Tick(endTick, DeltaTime);   // 부활 직후 틱: 기준점만 잡는다

            var transform = diver.Get<GameFramework.World.Transform>();
            int teleportCountAfterFirstRespawn = transform.TeleportCount;
            var stamina = diver.Get<Stamina>();
            stamina.Current = 3f;   // 부활 이후 스태미나를 소모했다고 가정 — 다시 부활하면 안 바뀌어야 한다

            //  무적 창 안에서 부활 지점 바로 아래 빔을 가로지르도록 낙하시킨다(x=32 그대로, y만 내려감).
            //  무적이 없다면 LaserNearRespawnPoint에 곧바로 다시 걸린다.
            var fallThroughAgain = new Vector3(32f, 1550f, -10f);
            transform.Position = fallThroughAgain.ToNumerics();
            system.Tick(endTick + 1, DeltaTime);   // 무적 만료(끝 틱 시각 + 2초) 전

            Assert.AreEqual(fallThroughAgain.x, transform.Position.X, 0.001f);
            Assert.AreEqual(fallThroughAgain.y, transform.Position.Y, 0.001f);
            Assert.AreEqual(fallThroughAgain.z, transform.Position.Z, 0.001f);
            Assert.AreEqual(teleportCountAfterFirstRespawn, transform.TeleportCount);
            Assert.AreEqual(3f, stamina.Current);
        }


        [Test]
        public void 맵이_늦게_떠도_필드의_부활_지점을_쓴다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = Diver("diver-1", new Vector3(0f, 1650f, 0f));
            registry.Add(diver);
            var laserField = new LaserField();
            laserField.Add(CrossingLaser());
            var checkpoints = new CheckpointField();
            var system = BuildSystem(registry, laserField, checkpoints);

            //  시스템이 생긴 뒤에 맵이 떠서 표식이 들어온다.
            checkpoints.Add(3600f, new Vector3(0f, 3600f, 0f));
            checkpoints.Add(2000f, new Vector3(-25f, 2000f, -10f));

            system.Tick(1, DeltaTime);
            diver.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 1550f, 0f).ToNumerics();
            system.Tick(2, DeltaTime);
            DownedTestSupport.RespawnAtEnd(registry, diver, null, checkpoints);

            var p = diver.Get<GameFramework.World.Transform>().Position;
            var expected = new Vector3(-25f, 2000f, -10f) + new Vector3(2f, 0f, 0f);   // 첫 부활은 spread 각도 0
            Assert.AreEqual(expected.x, p.X, 0.001f);
            Assert.AreEqual(expected.y, p.Y, 0.001f);
            Assert.AreEqual(expected.z, p.Z, 0.001f);
        }

        [Test]
        public void 발판_맵에서_레이저에_죽으면_내가_저장한_발판으로()
        {
            //  아래(2000)에 자동 체크포인트가 있어도 저장한 발판(1700)이 이긴다 — 각자 고른 저장이 부활을 정한다.
            var registry = new GameFramework.World.EntityRegistry();
            var diver = Diver("diver-1", new Vector3(0f, 1650f, 0f));
            diver.Add(new SkydiveSave { PadId = 7 });
            registry.Add(diver);
            var laserField = new LaserField();
            laserField.Add(CrossingLaser());
            var checkpoints = new CheckpointField();
            checkpoints.Add(3600f, new Vector3(0f, 3600f, 0f));
            checkpoints.Add(2000f, new Vector3(-25f, 2000f, -10f));
            var pads = new SavePadField();
            pads.Add(7, new Bounds(new Vector3(40f, 1699f, 40f), new Vector3(10f, 2f, 10f)), "테라스");
            var system = new SkydiveLaserSystem(registry, laserField, Config(), checkpoints, new RecordingEventSink(), pads);

            system.Tick(1, DeltaTime);
            diver.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 1550f, 0f).ToNumerics();
            system.Tick(2, DeltaTime);
            DownedTestSupport.RespawnAtEnd(registry, diver, null, checkpoints, pads);

            var p = diver.Get<GameFramework.World.Transform>().Position;
            Assert.AreEqual(40f + 2f, p.X, 0.001f);   // 발판 가운데 + 첫 흩뿌림(각도 0)
            Assert.AreEqual(1700f, p.Y, 0.001f);
            Assert.AreEqual(40f, p.Z, 0.001f);
        }

        [Test]
        public void 레이저로_되돌리면_되돌림_사건을_레이저_원인으로_보낸다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = Diver("diver-1", new Vector3(0f, 1650f, 0f));
            diver.Add(new SkydiveSave { PadId = 7 });
            registry.Add(diver);
            var laserField = new LaserField();
            laserField.Add(CrossingLaser());
            var sink = new RecordingEventSink();
            var system = new SkydiveLaserSystem(registry, laserField, Config(), SkydiveTestCourse.Checkpoints(), sink);

            system.Tick(1, DeltaTime);
            diver.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 1550f, 0f).ToNumerics();
            system.Tick(2, DeltaTime);
            Assert.AreEqual(0, sink.Events.Count, "쓰러지는 틱엔 되돌림 사건이 나가면 안 된다");
            DownedTestSupport.RespawnAtEnd(registry, diver, sink);

            Assert.AreEqual(1, sink.Events.Count);
            var e = (SkydiveRespawnEvent)sink.Events[0];
            Assert.AreEqual("diver-1", e.entityId);
            Assert.AreEqual(SkydiveRespawnCause.Laser, e.cause);
            Assert.AreEqual(7, e.padId);
        }

        [Test]
        public void 되돌리지_않으면_사건도_없다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            registry.Add(Diver("diver-1", new Vector3(0f, 1650f, 0f)));
            var laserField = new LaserField();
            laserField.Add(CrossingLaser());
            var sink = new RecordingEventSink();
            var system = new SkydiveLaserSystem(registry, laserField, Config(), SkydiveTestCourse.Checkpoints(), sink);

            system.Tick(1, DeltaTime);
            system.Tick(2, DeltaTime);

            Assert.AreEqual(0, sink.Events.Count);
        }

        [Test]
        public void 결승한_다이버는_빔을_지나도_되돌리지_않는다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var finished = Diver("done", new Vector3(0f, 1650f, 0f));
            finished.Add(new FinishState { FinishedTick = 1 });
            var running = Diver("run", new Vector3(0f, 1650f, 0f));
            running.Add(new FinishState());
            registry.Add(finished);
            registry.Add(running);
            var laserField = new LaserField();
            laserField.Add(CrossingLaser());
            var sink = new RecordingEventSink();
            var system = new SkydiveLaserSystem(registry, laserField, Config(), SkydiveTestCourse.Checkpoints(), sink);

            system.Tick(1, DeltaTime);
            finished.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 1550f, 0f).ToNumerics();
            running.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 1550f, 0f).ToNumerics();
            system.Tick(2, DeltaTime);

            Assert.AreEqual(1550f, GameFramework.World.EntityMotionExtensions.GetPosition(finished).y, 1e-3f, "결승한 몸을 되돌렸다");
            Assert.IsFalse(SkydiveDown.IsDowned(finished), "결승한 몸을 쓰러뜨렸다");
            Assert.IsTrue(SkydiveDown.IsDowned(running), "대조: 안 끝난 몸만 쓰러뜨려야 한다");
        }
    }
}
