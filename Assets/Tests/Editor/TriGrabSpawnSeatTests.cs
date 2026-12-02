using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    /// <summary>대형 자리(i번째 = i·360°/n)와 실제 출발 자리가 같은 각도여야 모든 자리에서 판 모양이 같다.</summary>
    public class TriGrabSpawnSeatTests
    {
        // 맵 SpawnPoint는 45° 간격 8개(n=8 아닌 판에서 어긋났던 배치).
        private static List<Vector3> MapSlots()
        {
            var list = new List<Vector3>();
            float[] degs = { 90, 45, 0, -45, -90, -135, 180, 135 };
            foreach (float d in degs)
            {
                float a = d * Mathf.Deg2Rad;
                list.Add(new Vector3(Mathf.Cos(a) * 7.8f, 0f, Mathf.Sin(a) * 7.8f));
            }
            return list;
        }

        [TestCase(4)]
        [TestCase(5)]
        [TestCase(8)]
        public void 출발_각도는_대형_자리_각도와_같다(int n)
        {
            var slots = MapSlots();
            for (int i = 0; i < n; i++)
            {
                var p = TriGrabRuleSystem.SpawnPositionFor(slots, i, n);
                double expected = i * 2.0 * Math.PI / n;
                double actual = Math.Atan2(p.z, p.x);
                double diff = Math.Abs(Math.IEEERemainder(actual - expected, 2.0 * Math.PI));
                Assert.Less(diff, 1e-3, $"n={n} 자리 {i}");
                Assert.AreEqual(TriGrabRuleSystem.SpawnRingRadius, new Vector2(p.x, p.z).magnitude, 1e-3f, "고리 반지름");
            }
        }

        [Test]
        public void 맵_자리가_없어도_같은_각도다()
        {
            var p = TriGrabRuleSystem.SpawnPositionFor(new List<Vector3>(), 1, 4);
            Assert.AreEqual(Mathf.PI / 2f, Mathf.Atan2(p.z, p.x), 1e-3f);
        }
    }
}
