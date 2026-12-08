using NUnit.Framework;

namespace LOP.Tests
{
    public class FlappyBodyVisualTests
    {
        // 플래피도 몸은 치비 — 새는 클라가 꾸미기 칸 wing_mount에서 골라 그림 탈것으로 붙인다.
        [Test]
        public void 플래피는_치비()
        {
            Assert.AreEqual("Assets/Characters/Chibi/Chibi.prefab", FlappyRaceRuleSystem.BodyVisualId);
        }
    }
}
