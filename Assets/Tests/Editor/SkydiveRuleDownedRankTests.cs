using GameFramework;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    public class SkydiveRuleDownedRankTests
    {
        static GameFramework.World.Entity Body(string id, float y)
        {
            var e = new GameFramework.World.Entity(id);
            e.Add(new GameFramework.World.Transform { Position = new Vector3(0f, y, 0f).ToNumerics() });
            e.Add(new GameFramework.World.Velocity());
            e.Add(new EntityKind(EntityType.Character));
            e.Add(new GameFramework.World.Simulated());
            e.Add(new FinishState());
            return e;
        }

        [Test]
        public void 시간_상한에_쓰러져_있던_몸은_죽은_깊이가_아니라_부활_자리_기준으로_등수가_매겨진다()
        {
            var registry = new GameFramework.World.EntityRegistry();
            var downed = Body("e-downed", 10f);     // 바닥 근처에서 죽었다 — 부활 자리는 선반 200
            var living = Body("e-living", 100f);    // 살아서 부활 자리(200)보다 낮다
            registry.Add(downed);
            registry.Add(living);
            SkydiveDown.Begin(downed, SkydiveRespawnCause.Landing, 10, 0.02f, DownedTestSupport.Config());

            var rule = new SkydiveRuleSystem(null, null, registry, new FinishTrackingSystem(registry))
            {
                Checkpoints = SkydiveTestCourse.Checkpoints(),
                SavePads = new SavePadField(),
            };
            var map = (Dictionary<string, string>)typeof(SkydiveRuleSystem)
                .GetField("entityIdToUserId", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .GetValue(rule);
            map["e-downed"] = "u-downed";
            map["e-living"] = "u-living";

            var outcome = rule.ResolveOutcome();

            int Of(string u) => outcome.placements.Find(p => p.userId == u).placement;
            Assert.Less(Of("u-living"), Of("u-downed"), "쓰러진 몸이 죽은 깊이로 산 사람보다 앞에 섰다");
        }
    }
}
