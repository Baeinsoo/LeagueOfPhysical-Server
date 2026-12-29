using NUnit.Framework;

namespace LOP.Tests
{
    /// <summary>승부가 난 뒤 우승 장면이 나오는 몇 초 사이에 나가도 등수가 그대로인가.</summary>
    public class MatchSettlementTests
    {
        private sealed class FakeRule : IGameRuleSystem, IMatchDecision
        {
            public bool IsDecided { get; set; }
            public void Initialize() { }
            public void Deinitialize() { }
            public bool IsMatchOver => false;
            public long MatchDurationTicks => 0;
            public MatchOutcome ResolveOutcome() => null;
        }

        public static PlayerPresence Joined(params string[] users)
        {
            var p = new PlayerPresence();
            p.Begin(users);
            foreach (var u in users) p.MarkJoined(u);
            p.MarkMatchStarted();
            return p;
        }

        /// <summary>승부가 난 틱이 끝난 뒤 이 사람이 나가고, 그대로 판이 끝났을 때의 등수.</summary>
        public static int PlaceAfterLeaving(IGameRuleSystem rule, PlayerPresence presence, string leaver)
        {
            MatchSettlement.Track(rule, presence);
            presence.MarkLeft(leaver);
            MatchSettlement.Track(rule, presence);
            var o = MatchOutcomeFinalizer.Finalize(rule.ResolveOutcome(), presence.LeftLatestFirst, presence.NeverJoined,
                u => MatchSettlement.IsSettled(rule, presence, u), 400, 0, 0.02);
            foreach (var p in o.placements) if (p.userId == leaver) return p.placement;
            return -1;
        }

        [Test]
        public void 승부가_난_뒤_나가면_정해진_것이다()
        {
            var rule = new FakeRule();
            var p = Joined("a", "b");
            MatchSettlement.Track(rule, p);
            Assert.IsFalse(MatchSettlement.IsSettled(rule, p, "a"), "승부가 나기 전");
            rule.IsDecided = true;
            MatchSettlement.Track(rule, p);
            p.MarkLeft("a");
            MatchSettlement.Track(rule, p);
            Assert.IsTrue(MatchSettlement.IsSettled(rule, p, "a"));
        }

        [Test]
        public void 승부가_날_때_없던_사람은_나중에_다녀가도_정해지지_않는다()
        {
            var rule = new FakeRule { IsDecided = true };
            var p = new PlayerPresence();
            p.Begin(new[] { "left", "never", "here" });
            p.MarkJoined("left");
            p.MarkJoined("here");
            p.MarkMatchStarted();
            p.MarkLeft("left");
            MatchSettlement.Track(rule, p);
            p.MarkJoined("left");
            p.MarkJoined("never");
            MatchSettlement.Track(rule, p);
            Assert.IsFalse(MatchSettlement.IsSettled(rule, p, "left"));
            Assert.IsFalse(MatchSettlement.IsSettled(rule, p, "never"));
            Assert.IsTrue(MatchSettlement.IsSettled(rule, p, "here"));
        }

        [Test]
        public void 명단_밖_사람은_정해지지_않는다()
        {
            var rule = new FakeRule { IsDecided = true };
            var p = Joined("a");
            MatchSettlement.Track(rule, p);
            Assert.IsFalse(MatchSettlement.IsSettled(rule, p, "stranger"));
        }

        //  점수로 겨루는 종목도 끝난 뒤 몇 초 동안 결과를 보여 준다.
        [Test]
        public void 점수제_종목은_판이_끝난_틱부터_승부가_난_것이다()
        {
            var ring = new TriGrabRunClock();
            var brick = new BrickWallRunClock();
            var palm = new BrickWallRunClock();
            var rules = new IGameRuleSystem[]
            {
                new TriGrabRuleSystem(null, null, null, ring),
                new BrickWallRuleSystem(null, null, null, brick),
                new PalmRuleSystem(null, null, null, palm),
            };
            foreach (var rule in rules) Assert.IsFalse(Decided(rule), rule.GetType().Name);
            ring.OverSinceTick = brick.OverSinceTick = palm.OverSinceTick = 100;
            foreach (var rule in rules) Assert.IsTrue(Decided(rule), rule.GetType().Name);
        }

        [Test]
        public void 물풍선_양궁은_승부가_난_틱부터다()
        {
            var standings = new ArcheryStandings();
            var rule = new ArcheryRuleSystem(null, null, null, null, null, standings, null);
            Assert.IsFalse(Decided(rule));
            standings.Decide(100);
            Assert.IsTrue(Decided(rule));
        }

        private static bool Decided(IGameRuleSystem rule) => rule is IMatchDecision { IsDecided: true };
    }
}
