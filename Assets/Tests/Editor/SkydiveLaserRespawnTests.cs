using GameFramework;
using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    public class SkydiveLaserRespawnTests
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

        //  레이저 쓰러짐은 공유 월드(Detection)가 건다 — 월드와 같은 규칙 함수로 쓰러뜨린다(from = 틱 시작 자리).
        //  판정 자체는 Shared의 SkydiveWorldTests가 지킨다.
        static void SweepFall(GameFramework.World.Entity diver, LaserField laserField)
        {
            Vector3 from = diver.Get<GameFramework.World.Transform>().Position.ToUnity();
            diver.Get<GameFramework.World.Transform>().Position = new Vector3(0f, 1550f, 0f).ToNumerics();   // 빔을 뚫고 낙하
            if (LaserHit(diver, laserField, from))
            {
                SkydiveDown.Begin(diver, SkydiveRespawnCause.Laser, 2, DeltaTime, Config());
            }
        }

        static bool LaserHit(GameFramework.World.Entity diver, LaserField laserField, Vector3 from)
            => SkydiveHazardDown.HitByLaser(diver, laserField.All, from, 2, Config(), out _);

        [Test]
        public void 레이저를_지나면_마지막_선반으로_되돌아가고_스태미나가_찬다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var diver = Diver("diver-1", new Vector3(0f, 1650f, 0f));   // 선반 1800 아래, 빔(1600) 위
            registry.Add(diver);

            var laserField = new LaserField();
            laserField.Add(CrossingLaser());


            SweepFall(diver, laserField);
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


            Assert.AreEqual(0, diver.Get<GameFramework.World.Transform>().TeleportCount);

            SweepFall(diver, laserField);
            Assert.AreEqual(0, diver.Get<GameFramework.World.Transform>().TeleportCount, "쓰러지는 틱엔 순간이동이 없다");
            DownedTestSupport.RespawnAtEnd(registry, diver);

            //  클라가 이 카운트 변화를 보고 보간 대신 스냅 처리한다 — 부활은 이어지는 이동이 아니다.
            Assert.AreEqual(1, diver.Get<GameFramework.World.Transform>().TeleportCount);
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

            //  부활 시스템이 생긴 뒤에 맵이 떠서 표식이 들어온다.
            checkpoints.Add(3600f, new Vector3(0f, 3600f, 0f));
            checkpoints.Add(2000f, new Vector3(-25f, 2000f, -10f));

            SweepFall(diver, laserField);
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
            
            SweepFall(diver, laserField);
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
            
            SweepFall(diver, laserField);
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
            
            //  빔을 안 지나면 쓰러뜨리지 않고, 쓰러진 몸이 없으면 부활 시스템도 사건을 안 보낸다.
            var diver = registry.Get("diver-1");
            Assert.IsFalse(LaserHit(diver, laserField, new Vector3(0f, 1650f, 0f)));
            DownedTestSupport.System(registry, sink).Tick(1000, DeltaTime);

            Assert.AreEqual(0, sink.Events.Count);
        }
    }
}
