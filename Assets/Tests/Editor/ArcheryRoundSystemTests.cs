using System.Collections.Generic;
using GameFramework.World;
using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    public class ArcheryRoundSystemTests
    {
        sealed class Seed : IMatchSeed { public ulong Value => 1UL; }
        const float TickInterval = 0.02f;
        const long Start = 1000;

        //  라운드 셋: 250틱 노출 + 200틱 간격. 순서 계산에 씬이 필요 없다. 10 m를 가장 느린 화살(60 m/s)이 9틱에 난다.
        static ArcheryCourse Course(int players, int tenPush = 0)
        {
            var stands = new List<ArcheryRangeStand>
            {
                new ArcheryRangeStand(0, 10f, 250, 0f, 0f),
                new ArcheryRangeStand(0, 10f, 250, 0f, 0f),
                new ArcheryRangeStand(0, 10f, 250, 0f, 0f),
            };
            var range = new ArcheryRangeSettings(default, stands, 200);
            var config = new ArcheryConfig(120, 3, 5, 3.5f, 0.3f, 0.6f, 1.2f, 0f, 1f,
                                           1.2f, 2.5f, 0f, 1.2f, 2.4f, 12, 20,
                                           new List<ArcheryTargetKind>(), ArcheryCourseKind.ShootOff, 0, range,
                                           tenPushSteps: tenPush);
            var course = new ArcheryCourse(config, new Seed(), new string[0], TickInterval, () => null);
            course.SetRosterCount(players);
            return course;
        }

        sealed class Fixture
        {
            public EntityRegistry Registry = new EntityRegistry();
            public WorldEventBuffer Events = new WorldEventBuffer();
            public ArcheryRoundLog Log = new ArcheryRoundLog();
            public ArcheryStandings Standings = new ArcheryStandings();
            public List<ArcheryShot> Arrows = new List<ArcheryShot>();
            public ArcheryCourse Course;
            public ArcheryRoundSystem System;
            public long StartTick = Start;

            public Fixture(params string[] archers) : this(0, archers) { }

            public Fixture(int tenPush, string[] archers)
            {
                Course = ArcheryRoundSystemTests.Course(archers.Length, tenPush);
                foreach (var id in archers)
                {
                    var e = new Entity(id);
                    e.Add(new ArcheryScore());
                    e.Add(new ArcheryQuiver { Remaining = 1, RefilledWave = 0 });
                    Registry.Add(e);
                }
                System = new ArcheryRoundSystem(() => StartTick, () => Arrows, Registry, Events, Course, Log, Standings);
            }

            public ArcheryScore Score(string id) => Registry.Get(id).Get<ArcheryScore>();

            public void Hit(int round, string id, int points, float distance = 0.1f)
                => Log.Record(round, id, new ArcheryRoundLog.Impact(new Vector2(distance, 0f), distance, points));

            public void Shoot(string id, long tick)
            {
                Registry.Get(id).Get<ArcheryQuiver>().Remaining = 0;
                Arrows.Add(new ArcheryShot(id, tick, Vector3.zero, Vector3.forward * 60f));
            }

            public List<ArcheryRoundResultEvent> Results()
            {
                var list = new List<ArcheryRoundResultEvent>();
                foreach (var e in Events.Snapshot)
                {
                    if (e is ArcheryRoundResultEvent r) { list.Add(r); }
                }
                return list;
            }
        }

        [Test]
        public void 시간이_남고_덜_쏜_사람이_있으면_안_닫는다()
        {
            var f = new Fixture("a", "b");
            f.Shoot("a", Start + 10);
            f.Hit(0, "a", 9);
            f.System.Tick(Start + 249, TickInterval);
            Assert.AreEqual(0, f.Results().Count);
        }

        [Test]
        public void 시간이_다_되면_1등보다_못_쏜_만큼_발판이_벌어진다()
        {
            var f = new Fixture("a", "b", "c");
            f.Hit(0, "a", 7, 0.2f);
            f.Hit(0, "b", 9, 0.05f);
            f.System.Tick(Start + 250, TickInterval);

            Assert.AreEqual(2, f.Score("a").Lost);
            Assert.AreEqual(0, f.Score("b").Lost);
            Assert.AreEqual(3, f.Score("c").Lost);   // 빗나감 — 최대 세 칸
            Assert.AreEqual(9, f.Score("b").Gained);
            Assert.AreEqual("b", f.Results()[0].placements[0].ShooterId);
            Assert.AreEqual(9, f.Results()[0].placements[0].Points);
        }

        [Test]
        public void 누가_10점을_쏘면_못_쏜_사람은_한_칸_더_잃고_결과도_그만큼_길다()
        {
            var f = new Fixture(1, new[] { "a", "b", "c", "d" });
            f.Hit(0, "a", 10);
            f.Hit(0, "b", 10);
            f.Hit(0, "c", 9);
            f.System.Tick(Start + 250, TickInterval);

            Assert.AreEqual(0, f.Score("a").Lost);
            Assert.AreEqual(0, f.Score("b").Lost);
            Assert.AreEqual(2, f.Score("c").Lost);
            Assert.AreEqual(4, f.Score("d").Lost);
            Assert.AreEqual(new ArcheryResultShow(4, 4, false, true, true).GapTicks(false, TickInterval), f.Course.ClosedGaps[0]);
        }

        [Test]
        public void 모두_쏘고_화살이_다_닿으면_바로_닫고_다음_라운드가_당겨진다()
        {
            var f = new Fixture("a", "b");
            f.Shoot("a", Start + 60);
            f.Hit(0, "a", 9);
            f.Shoot("b", Start + 80);   // 빗나가 날아가는 중
            f.System.Tick(Start + 85, TickInterval);
            Assert.AreEqual(0, f.Results().Count);

            f.System.Tick(Start + 95, TickInterval);
            Assert.AreEqual(1, f.Results().Count);
            //  a가 9점이라 0점인 b가 세 칸 벌어지는 것까지 보여 주고 넘어간다.
            int gap = new ArcheryResultShow(2, 3, false, false, true).GapTicks(false, TickInterval);
            Assert.AreEqual(gap, f.Course.ClosedGaps[0]);
            Assert.AreEqual(Start + 95 + gap, f.Course.RoundStartTick(1, Start));
        }

        [Test]
        public void 떨어진_사람이_있거나_승부가_나면_결과를_더_오래_보여_준다()
        {
            var f = new Fixture("a", "b", "c");
            f.Score("c").Lost = ArcherySteps.StartSteps(3) - 1;
            f.Hit(0, "a", 10);
            f.Hit(0, "b", 10);
            f.System.Tick(Start + 250, TickInterval);
            Assert.AreEqual(new ArcheryResultShow(3, 1, true, false, true).GapTicks(false, TickInterval), f.Course.ClosedGaps[0],
                            "마지막 한 칸만 벌어지고 떨어진다");

            f = new Fixture("a", "b");
            f.Score("b").Lost = ArcherySteps.StartSteps(2) - 2;
            f.Hit(0, "a", 10);
            f.System.Tick(Start + 250, TickInterval);
            Assert.AreEqual(new ArcheryResultShow(2, 2, true, false, true).GapTicks(true, TickInterval), f.Course.ClosedGaps[0]);
        }

        [Test]
        public void 지난_라운드에_비운_화살통으로_다음_라운드가_닫히지_않는다()
        {
            var f = new Fixture("a");
            f.Shoot("a", Start + 60);
            f.System.Tick(Start + 95, TickInterval);
            f.System.Tick(f.Course.RoundStartTick(1, Start), TickInterval);   // 다음 라운드가 막 섰고 화살통은 아직 옛것
            Assert.AreEqual(1, f.Results().Count);
        }

        [Test]
        public void 틱을_건너뛰어도_밀린_라운드를_모두_닫고_같은_라운드는_한_번만_닫는다()
        {
            var f = new Fixture("a", "b");
            long second = Start + 250 + new ArcheryResultShow(2, 0, false, false, true).GapTicks(false, TickInterval) + 250;
            f.System.Tick(second + 100, TickInterval);
            f.System.Tick(second + 101, TickInterval);
            Assert.AreEqual(2, f.Results().Count);
            Assert.AreEqual(second, f.Course.ClosedTicks[1]);
        }

        [Test]
        public void 칸을_다_쓰면_떨어지고_한_명_남으면_승부가_난다()
        {
            var f = new Fixture("a", "b");
            f.Score("b").Lost = ArcherySteps.StartSteps(2) - 1;
            f.Hit(0, "a", 10);
            f.System.Tick(Start + 250, TickInterval);

            Assert.IsTrue(f.Standings.IsOut("b"));
            Assert.AreEqual(ArcherySteps.StartSteps(2), f.Score("b").Lost);
            Assert.AreEqual(Start + 250, f.Standings.DecidedTick);

            f.System.Tick(Start + 2000, TickInterval);
            Assert.AreEqual(1, f.Results().Count, "승부가 난 뒤엔 라운드를 더 닫지 않는다");
        }

        [Test]
        public void 떨어진_사람은_다음_라운드_결과에_없고_기다려_주지도_않는다()
        {
            var f = new Fixture("a", "b", "c");
            f.Score("c").Lost = ArcherySteps.StartSteps(3) - 1;
            f.Hit(0, "a", 10);
            f.Hit(0, "b", 10);
            f.System.Tick(Start + 250, TickInterval);
            Assert.IsNull(f.Standings.DecidedTick);

            long second = f.Course.RoundStartTick(1, Start);
            foreach (var id in new[] { "a", "b" })
            {
                f.Registry.Get(id).Get<ArcheryQuiver>().RefilledWave = 1;
                f.Shoot(id, second + 20);
            }
            f.System.Tick(second + 60, TickInterval);
            Assert.AreEqual(2, f.Results().Count);
            Assert.AreEqual(2, f.Results()[1].placements.Count);
        }

        [Test]
        public void 마지막_라운드까지_버티면_거기서_승부가_난다()
        {
            var f = new Fixture("a", "b");
            int first = new ArcheryResultShow(2, 0, false, false, true).GapTicks(false, TickInterval);
            int second = new ArcheryResultShow(2, 0, false, false, false).GapTicks(false, TickInterval);
            Assert.Less(second, first, "평범한 라운드는 짧게 넘어간다");
            long last = Start + 250 + first + 250 + second + 250;
            f.System.Tick(last, TickInterval);
            Assert.AreEqual(3, f.Results().Count);
            Assert.AreEqual(last, f.Standings.DecidedTick);
        }

        [Test]
        public void 혼자면_칸을_다_써야_끝난다()
        {
            var f = new Fixture("a");
            f.Hit(0, "a", 8);
            f.System.Tick(Start + 250, TickInterval);
            Assert.AreEqual(2, f.Score("a").Lost);
            Assert.IsNull(f.Standings.DecidedTick);
        }

        [Test]
        public void 출발_전이면_아무_일도_없다()
        {
            var f = new Fixture("a");
            f.StartTick = long.MaxValue;
            f.System.Tick(5000, TickInterval);
            Assert.AreEqual(0, f.Results().Count);
        }

        [Test]
        public void 등수는_버틴_사람의_남은_칸_다음은_마지막_화살_떨어진_사람은_늦은_순()
        {
            var s = new ArcheryStandings();
            s.MarkOut("early", 2);
            s.MarkOut("late", 5);
            s.SetLastDistance("near", 0.1f);
            s.SetLastDistance("far", 0.3f);
            Assert.Less(s.Compare("far", 5, "near", 4), 0);
            Assert.Less(s.Compare("near", 4, "far", 4), 0);
            Assert.Less(s.Compare("far", 1, "late", 0), 0);
            Assert.Less(s.Compare("late", 0, "early", 0), 0);
            Assert.AreEqual(0, s.Compare("early", 0, "early", 0));
        }

        [Test]
        public void 같은_라운드에_떨어지면_마지막_화살이_가까운_사람이_앞이다()
        {
            var s = new ArcheryStandings();
            s.SetLastDistance("close", 0.05f);
            s.SetLastDistance("missed", float.PositiveInfinity);
            s.MarkOut("close", 4);
            s.MarkOut("missed", 4);
            Assert.Less(s.Compare("close", 0, "missed", 0), 0);
            Assert.Greater(s.Compare("missed", 0, "close", 0), 0);
        }
    }
}
