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
                staminaMax: 100f, glideDrain: 20f, groundRecover: 40f, emergencyGlideTime: 1f,
                groundMoveSpeed: 4f, groundAccel: 100f, jumpPower: 11f, poseClearance: 5f, fallBrake: 150f,
                glideWindLag: 0.2f, spreadWindLag: 2.06f, diveWindLag: 3.1f,
                landingLethalSpeed: 15f,
                restitution: 0.35f);

        [Test]
        public void SkydiveDiver_HasFinishPlacement()
        {
            var registry = new GameFramework.World.EntityRegistry();
            new SkydivePlayerCreator(registry, Config()).Create(new CharacterCreationData { entityId = "d1", visualId = "v" });

            Assert.IsNotNull(registry.Get("d1").Get<FinishPlacement>());
        }

        [Test]
        public void Snap_SavePadId_IsPadPlusOne_ZeroWhenNoSave()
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
        public void Snap_PadZero_IsDistinctFromNone()
        {
            var pad0 = new GameFramework.World.Entity("a");
            pad0.Add(new SkydiveSave { PadId = 0 });
            var snap = new EntitySnap();

            EntitySnapshotBroadcastSystem.FillSkydiveSave(snap, pad0);

            Assert.AreEqual(1, snap.SavePadId);
        }
    }
}
