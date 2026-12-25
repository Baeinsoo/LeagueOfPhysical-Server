using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    /// <summary>수치 맞추기에 쓰는 봇 판 측정 도구가 믿을 만한지: 판이 끝나고, 같은 씨앗은 같은 판이고, 바꾼 값이 실제로 먹는다.</summary>
    public class KnockbackBotMatchSimTests
    {
        [SetUp]
        public void NoStrayColliders()
        {
            Assert.IsFalse(Physics.CheckBox(new Vector3(0f, 1.5f, 0f), new Vector3(40f, 1.4f, 40f), Quaternion.identity, LayerMask.GetMask("Default", "Character")),
                "열린 씬에 콜라이더가 있으면 판이 그것에 부딪힌다");
        }

        [Test]
        public void 봇_여덟_판이_끝까지_돌고_일곱이_떨어진다()
        {
            var r = KnockbackBotMatchSim.Run(KnockbackBotMatchSim.Config(25), 1);

            Assert.IsTrue(r.Finished);
            Assert.GreaterOrEqual(r.FallSeconds.Count, 7);
            Assert.Greater(r.Shots, 20);
            Assert.Greater(r.Hits, 10);
        }

        [Test]
        public void 같은_씨앗은_같은_판()
        {
            var a = KnockbackBotMatchSim.Run(KnockbackBotMatchSim.Config(25), 5);
            var b = KnockbackBotMatchSim.Run(KnockbackBotMatchSim.Config(25), 5);
            var other = KnockbackBotMatchSim.Run(KnockbackBotMatchSim.Config(25), 6);

            Assert.AreEqual(a.Seconds, b.Seconds);
            Assert.AreEqual(a.FallSeconds, b.FallSeconds);
            Assert.AreEqual(a.Hits, b.Hits);
            Assert.AreNotEqual(a.FallSeconds, other.FallSeconds);
        }

        [Test]
        public void 바꾼_값이_판에_먹는다()
        {
            var none = KnockbackBotMatchSim.Config(25, new System.Collections.Generic.Dictionary<string, float> { ["DamagePerHit"] = 0f, ["HazardDamagePerSecond"] = 0f });

            var r = KnockbackBotMatchSim.Run(none, 1);

            Assert.Greater(r.FallDanger.Count, 0);
            Assert.That(r.FallDanger, Is.All.EqualTo(0));
        }
    }
}
