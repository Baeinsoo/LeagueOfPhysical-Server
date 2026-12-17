using NUnit.Framework;

namespace LOP.Tests
{
    public class SkydiveSnapshotTests
    {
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

        [Test]
        public void 스카이다이브_몸은_결승_등수를_갖는다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            new SkydivePlayerCreator(registry, Config()).Create(new CharacterCreationData { entityId = "d1", visualId = "v" });

            Assert.IsNotNull(registry.Get("d1").Get<FinishPlacement>());
        }

        [Test]
        public void 스냅의_저장_발판은_번호_더하기_1이고_없으면_0()
        {
            var withPad = new GameFramework.World.Entity("a");
            withPad.Add(new SkydiveSave { PadId = 2 });
            var noPad = new GameFramework.World.Entity("b");
            noPad.Add(new SkydiveSave());
            var notSkydive = new GameFramework.World.Entity("c");
            var snapA = new EntitySnap { SavePadId = 99 };
            var snapB = new EntitySnap { SavePadId = 99 };
            var snapC = new EntitySnap { SavePadId = 99 };

            EntitySnapshotBroadcastSystem.FillSkydiveSave(snapA, withPad);
            EntitySnapshotBroadcastSystem.FillSkydiveSave(snapB, noPad);
            EntitySnapshotBroadcastSystem.FillSkydiveSave(snapC, notSkydive);

            Assert.AreEqual(3, snapA.SavePadId);
            Assert.AreEqual(0, snapB.SavePadId, "저장 전");
            Assert.AreEqual(0, snapC.SavePadId, "스카이다이브 몸이 아니면 필드를 안 쓴다");
        }

        [Test]
        public void 발판_0과_없음이_구분된다()
        {
            var pad0 = new GameFramework.World.Entity("a");
            pad0.Add(new SkydiveSave { PadId = 0 });
            var snap = new EntitySnap();

            EntitySnapshotBroadcastSystem.FillSkydiveSave(snap, pad0);

            Assert.AreEqual(1, snap.SavePadId);
        }

        [Test]
        public void 스냅에_스태미나_탈진이_실린다()
        {
            var tired = new GameFramework.World.Entity("a");
            tired.Add(new Stamina { Current = 30f, Exhausted = true });
            var fresh = new GameFramework.World.Entity("b");
            fresh.Add(new Stamina { Current = 30f });
            var snapA = new EntitySnap();
            var snapB = new EntitySnap { StaminaExhausted = true };

            EntitySnapshotBroadcastSystem.FillStaminaExhausted(snapA, tired);
            EntitySnapshotBroadcastSystem.FillStaminaExhausted(snapB, fresh);

            Assert.IsTrue(snapA.StaminaExhausted);
            Assert.IsFalse(snapB.StaminaExhausted);
        }

        [Test]
        public void 스냅에_이동_상태를_싣는다()
        {
            //  남의 몸은 받는 클라가 입력으로 굴린다. 낙하→자세 전이는 슬라이더를 잡은 틱에만 일어나
            //  그 틱을 놓치면 영영 낙하로 남으므로 서버 값을 실어 보정한다.
            var diving = new GameFramework.World.Entity("a");
            diving.Add(new MotionState { Value = SkydiveMotionState.Skydiving });
            var notSkydive = new GameFramework.World.Entity("b");
            var snapA = new EntitySnap();
            var snapB = new EntitySnap { MotionState = 99 };

            EntitySnapshotBroadcastSystem.FillSkydiveMotion(snapA, diving);
            EntitySnapshotBroadcastSystem.FillSkydiveMotion(snapB, notSkydive);

            Assert.AreEqual((int)SkydiveMotionState.Skydiving + 1, snapA.MotionState, "값+1 — 0은 '안 보냄'");
            Assert.AreEqual(0, snapB.MotionState, "스카이다이브 몸이 아니면 0");
        }

        [Test]
        public void 쓰러진_몸의_끝_틱과_원인을_싣는다()
        {
            var downed = new GameFramework.World.Entity("a");
            downed.Add(new SkydiveDowned { StartTick = 100, EndTick = 150, Cause = SkydiveRespawnCause.Door });
            var snap = new EntitySnap();

            EntitySnapshotBroadcastSystem.FillSkydiveDowned(snap, downed);

            Assert.AreEqual(100, snap.DownedStartTick);
            Assert.AreEqual(150, snap.DownedEndTick);
            Assert.AreEqual((int)SkydiveRespawnCause.Door + 1, snap.DownedCause, "원인+1 — 0은 '쓰러지지 않음'");
        }

        [Test]
        public void 쓰러지지_않은_몸은_원인_0()
        {
            var alive = new GameFramework.World.Entity("b");
            var snap = new EntitySnap { DownedCause = 9, DownedEndTick = 9 };

            EntitySnapshotBroadcastSystem.FillSkydiveDowned(snap, alive);

            Assert.AreEqual(0, snap.DownedCause);
            Assert.AreEqual(0, snap.DownedEndTick);
        }
    }
}
