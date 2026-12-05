using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using TG = LOP.TriGrab;

namespace LOP.Tests
{
    /// <summary>출발 자리는 대형의 자리(트랙 길 가운데를 n등분한 칸)와 같아야 모든 자리에서 판 모양이 같다.</summary>
    public class TriGrabSpawnSeatTests
    {
        // 맵 SpawnPoint는 원형 판 기준 45° 간격 8개 — 높이만 빌린다.
        private static List<Vector3> MapSlots()
        {
            var list = new List<Vector3>();
            float[] degs = { 90, 45, 0, -45, -90, -135, 180, 135 };
            foreach (float d in degs)
            {
                float a = d * Mathf.Deg2Rad;
                list.Add(new Vector3(Mathf.Cos(a) * 7.8f, 0.1f, Mathf.Sin(a) * 7.8f));
            }
            return list;
        }

        [TestCase(4)]
        [TestCase(5)]
        [TestCase(8)]
        public void 출발_자리는_대형_자리와_같다(int n)
        {
            var slots = MapSlots();
            for (int i = 0; i < n; i++)
            {
                var p = TriGrabRuleSystem.SpawnPositionFor(slots, i, n);
                var seat = TG.TriGrabFormation.SeatPoint(i, n);
                Assert.AreEqual(seat.X, p.x, 1e-4f, $"n={n} 자리 {i}");
                Assert.AreEqual(seat.Y, p.z, 1e-4f, $"n={n} 자리 {i}");
                Assert.AreEqual(0.1f, p.y, 1e-4f, "높이는 맵 자리에서");
                Assert.AreEqual(TG.TriGrabTrack.Seat, TG.TriGrabTrack.SpineDistance(new System.Numerics.Vector2(p.x, p.z)), 1e-3f, "길 가운데");
            }
        }

        [Test]
        public void 맵_자리가_없어도_같은_자리다()
        {
            var p = TriGrabRuleSystem.SpawnPositionFor(new List<Vector3>(), 1, 4);
            var seat = TG.TriGrabFormation.SeatPoint(1, 4);
            Assert.AreEqual(seat.X, p.x, 1e-4f);
            Assert.AreEqual(seat.Y, p.z, 1e-4f);
            Assert.AreEqual(0f, p.y);
        }

        [Test]
        public void 출발할_때_필드_쪽을_본다()
        {
            for (int i = 0; i < 6; i++)
            {
                var p = TriGrabRuleSystem.SpawnPositionFor(new List<Vector3>(), i, 6);
                float yaw = TriGrabRuleSystem.YawFacingField(p) * Mathf.Deg2Rad;
                var look = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
                var ahead = p + look * 1f;
                float before = TG.TriGrabTrack.SpineDistance(new System.Numerics.Vector2(p.x, p.z));
                float after = TG.TriGrabTrack.SpineDistance(new System.Numerics.Vector2(ahead.x, ahead.z));
                Assert.AreEqual(before - 1f, after, 1e-3f, $"자리 {i}");
            }
        }
    }
}
