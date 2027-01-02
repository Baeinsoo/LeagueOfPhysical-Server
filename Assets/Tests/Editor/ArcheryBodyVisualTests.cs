using NUnit.Framework;

namespace LOP.Tests
{
    public class ArcheryBodyVisualTests
    {
        [Test]
        public void 절벽_양궁은_치비_나머지는_기사()
        {
            Assert.AreEqual("Assets/Characters/Chibi/Chibi.prefab", ArcheryRuleSystem.BodyVisualFor(ArcheryCourseKind.ShootOff));
            Assert.AreEqual("Assets/Characters/Chibi/Chibi.prefab", ArcheryRuleSystem.BodyVisualFor(ArcheryCourseKind.SetLanes));
            Assert.AreEqual("Assets/Art/Characters/Knight/Knight.prefab", ArcheryRuleSystem.BodyVisualFor(ArcheryCourseKind.Range));
        }
    }
}
