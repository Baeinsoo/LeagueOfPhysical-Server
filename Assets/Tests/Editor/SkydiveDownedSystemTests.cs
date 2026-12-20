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
        public void 쓰러진_몸은_재도전이_다시_안_건다()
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

            //  문·레이저는 월드 Detection이 쓰러진 몸을 건너뛴다(Shared SkydiveWorldTests). 여기선 End의 재도전만 본다.
            var retry = new RetryField();
            retry.Add(new RetryZone(150f, new Vector3(0f, 270f, 0f)));
            var cfg = DownedTestSupport.Config();

            new SkydiveRetrySystem(registry, retry, cfg, sink).Tick(12, DeltaTime);

            Assert.AreEqual(SkydiveRespawnCause.Landing, diver.Get<SkydiveDowned>().Cause, "원인이 덮어써졌다");
            Assert.AreEqual(99.8f, GameFramework.World.EntityMotionExtensions.GetPosition(diver).y, 1e-3f, "쓰러진 몸이 순간이동했다");
            Assert.AreEqual(0, diver.Get<GameFramework.World.Transform>().TeleportCount);
            Assert.AreEqual(0, sink.Events.Count);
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
