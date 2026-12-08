using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    public class FlappyBodyVisualTests
    {
        // 플래피도 몸은 치비 — 새는 클라가 꾸미기 칸 wing_mount에서 골라 그림 탈것으로 붙인다.
        // 스폰이 실제로 쓰는 생성 데이터를 본다(상수만 보면 스폰이 다른 값을 넣어도 초록이다).
        [Test]
        public void 플래피_스폰은_치비_외형으로_만든다()
        {
            var look = new PlayerLook(null, "p", 1);
            var data = FlappyRaceRuleSystem.CreationDataFor("user-1", "entity-1", new Vector3(1f, 2f, 0f), look);

            Assert.AreEqual("Assets/Characters/Chibi/Chibi.prefab", data.visualId);
            Assert.AreEqual("user-1", data.userId);
            Assert.AreEqual("entity-1", data.entityId);
            Assert.AreEqual(new Vector3(1f, 2f, 0f), data.position);
            Assert.AreSame(look, data.look);
        }
    }
}
