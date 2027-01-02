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
        static int SetGap(params (string id, int points, int loss, int left)[] ends)
        {
            var list = new List<ArcherySetEnd>();
            foreach (var e in ends) { list.Add(new ArcherySetEnd(e.id, e.points, e.loss, e.left)); }
            return new ArcheryResultShow(new ArcherySetStory(list, 30, decided: false)).GapTicks(false, TickInterval);
        }

        static ArcheryCourse Course(int players, int tenPush = 0, bool sets = false)
        {
            var stands = new List<ArcheryRangeStand>
            {
                new ArcheryRangeStand(0, 10f, 250, 0f, 0f),
                new ArcheryRangeStand(0, 10f, 250, 0f, 0f),
                new ArcheryRangeStand(0, 10f, 250, 0f, 0f),
            };
            var range = new ArcheryRangeSettings(default, stands, 200, sets ? 3 : 1);
            var config = new ArcheryConfig(120, 3, 5, 3.5f, 0.3f, 0.6f, 1.2f, 0f, 1f,
                                           1.2f, 2.5f, 0f, 1.2f, 2.4f, 12, 20,
                                           new List<ArcheryTargetKind>(), sets ? ArcheryCourseKind.SetLanes : ArcheryCourseKind.ShootOff, 0, range,
                                           steps: sets ? SetSteps : new ArcherySteps(tenPush: tenPush));
            var course = new ArcheryCourse(config, new Seed(), new string[0], TickInterval, () => null);
            course.SetRosterCount(players);
            return course;
        }

        static readonly ArcherySteps SetSteps = new ArcherySteps(startBase: 5, maxLoss: 5, finalFrom: 2, finalExtra: 2, soloTarget: 27);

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

            public Fixture(int tenPush, string[] archers, bool sets = false)
            {
                Course = ArcheryRoundSystemTests.Course(archers.Length, tenPush, sets);
                foreach (var id in archers)
                {
                    var e = new Entity(id);
                    e.Add(new ArcheryScore());
                    e.Add(new ArcheryQuiver { Remaining = Course.ArrowsPerStand, RefilledWave = 0 });
                    Registry.Add(e);
                }
                System = new ArcheryRoundSystem(() => StartTick, () => Arrows, Registry, Events, Course, Log, Standings);
            }

            public ArcheryScore Score(string id) => Registry.Get(id).Get<ArcheryScore>();

            public void Hit(int round, string id, int points, float distance = 0.1f)
                => Log.Record(round, id, Arrows.FindLast(a => a.ShooterId == id).FireTick, Course.ArrowsPerStand, new ArcheryRoundLog.Impact(new Vector2(distance, 0f), distance, points));

            public void Shoot(string id, long tick)
            {
                Registry.Get(id).Get<ArcheryQuiver>().Remaining--;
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
            Assert.AreEqual(new ArcheryResultShow(4, 4, false, 1, true).GapTicks(false, TickInterval), f.Course.ClosedGaps[0]);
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
            int gap = new ArcheryResultShow(2, 3, false, 0, true).GapTicks(false, TickInterval);
            Assert.AreEqual(gap, f.Course.ClosedGaps[0]);
            Assert.AreEqual(Start + 95 + gap, f.Course.RoundStartTick(1, Start));
        }

        [Test]
        public void 떨어진_사람이_있거나_승부가_나면_결과를_더_오래_보여_준다()
        {
            var f = new Fixture("a", "b", "c");
            f.Score("c").Lost = new ArcherySteps().StartSteps(3) - 1;
            f.Hit(0, "a", 10);
            f.Hit(0, "b", 10);
            f.System.Tick(Start + 250, TickInterval);
            Assert.AreEqual(new ArcheryResultShow(3, 1, true, 0, true).GapTicks(false, TickInterval), f.Course.ClosedGaps[0],
                            "마지막 한 칸만 벌어지고 떨어진다");

            f = new Fixture("a", "b");
            f.Score("b").Lost = new ArcherySteps().StartSteps(2) - 2;
            f.Hit(0, "a", 10);
            f.System.Tick(Start + 250, TickInterval);
            Assert.AreEqual(new ArcheryResultShow(2, 2, true, 0, true).GapTicks(true, TickInterval), f.Course.ClosedGaps[0]);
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
            long second = Start + 250 + new ArcheryResultShow(2, 0, false, 0, true).GapTicks(false, TickInterval) + 250;
            f.System.Tick(second + 100, TickInterval);
            f.System.Tick(second + 101, TickInterval);
            Assert.AreEqual(2, f.Results().Count);
            Assert.AreEqual(second, f.Course.ClosedTicks[1]);
        }

        [Test]
        public void 칸을_다_쓰면_떨어지고_한_명_남으면_승부가_난다()
        {
            var f = new Fixture("a", "b");
            f.Score("b").Lost = new ArcherySteps().StartSteps(2) - 1;
            f.Hit(0, "a", 10);
            f.System.Tick(Start + 250, TickInterval);

            Assert.IsTrue(f.Standings.IsOut("b"));
            Assert.AreEqual(new ArcherySteps().StartSteps(2), f.Score("b").Lost);
            Assert.AreEqual(Start + 250, f.Standings.DecidedTick);

            f.System.Tick(Start + 2000, TickInterval);
            Assert.AreEqual(1, f.Results().Count, "승부가 난 뒤엔 라운드를 더 닫지 않는다");
        }

        [Test]
        public void 떨어진_사람은_다음_라운드_결과에_없고_기다려_주지도_않는다()
        {
            var f = new Fixture("a", "b", "c");
            f.Score("c").Lost = new ArcherySteps().StartSteps(3) - 1;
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
            int first = new ArcheryResultShow(2, 0, false, 0, true).GapTicks(false, TickInterval);
            int second = new ArcheryResultShow(2, 0, false, 0, false).GapTicks(false, TickInterval);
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
            s.SetLast("near", 9, 0.1f);
            s.SetLast("far", 9, 0.3f);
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
            s.SetLast("close", 10, 0.05f);
            s.SetLast("missed", 0, float.PositiveInfinity);
            s.MarkOut("close", 4);
            s.MarkOut("missed", 4);
            Assert.Less(s.Compare("close", 0, "missed", 0), 0);
            Assert.Greater(s.Compare("missed", 0, "close", 0), 0);
        }

        [Test]
        public void 세트는_모두_세_발을_쏘고_다_닿아야_닫히고_합계로_견준다()
        {
            var f = new Fixture(0, new[] { "a", "b" }, sets: true);
            for (int i = 0; i < 3; i++)
            {
                f.Shoot("a", Start + 20 + i * 30);
                f.Hit(0, "a", 9, 0.1f + i * 0.01f);
            }
            for (int i = 0; i < 2; i++)
            {
                f.Shoot("b", Start + 20 + i * 30);
                f.Hit(0, "b", 8, 0.2f);
            }
            f.System.Tick(Start + 120, TickInterval);
            Assert.AreEqual(0, f.Results().Count, "b가 한 발 남았다");

            f.Shoot("b", Start + 130);
            f.System.Tick(Start + 132, TickInterval);
            Assert.AreEqual(0, f.Results().Count, "b의 마지막 화살이 날고 있다");
            f.Hit(0, "b", 7, 0.3f);
            f.System.Tick(Start + 140, TickInterval);

            var placements = f.Results()[0].placements;
            Assert.AreEqual(27, placements[0].Points);
            Assert.AreEqual(23, placements[1].Points);
            Assert.AreEqual(0.2f, placements[1].Distance, 1e-4f, "가장 가까운 화살");
            Assert.AreEqual(0, f.Score("a").Lost);
            Assert.AreEqual(4, f.Score("b").Lost);
            Assert.AreEqual(SetGap(("a", 27, 0, 7), ("b", 23, 4, 3)), f.Course.ClosedGaps[0]);
        }

        [Test]
        public void 막판_세트는_1등이_아니면_더_벌어진다()
        {
            var f = new Fixture(0, new[] { "a", "b", "c" }, sets: true);
            f.Hit(0, "a", 9); f.Hit(0, "b", 9); f.Hit(0, "c", 9);
            f.System.Tick(Start + 250, TickInterval);
            f.Hit(1, "a", 9); f.Hit(1, "b", 8);
            f.System.Tick(f.Course.RoundCloseTick(1, Start), TickInterval);
            Assert.AreEqual(0, f.Score("a").Lost);
            Assert.AreEqual(3, f.Score("b").Lost, "1점 차이 + 막판 2칸");
            Assert.AreEqual(7, f.Score("c").Lost);
            Assert.AreEqual(SetGap(("a", 9, 0, 8), ("b", 8, 3, 5), ("c", 0, 7, 1)), f.Course.ClosedGaps[1], "한 칸 남긴 c를 비출 시간까지");
        }

        [Test]
        public void 나간_사람은_기다리지_않고_세트를_닫는다()
        {
            var f = new Fixture(0, new[] { "a", "b" }, sets: true);
            bool away = false;
            f.System.IsAbsent = id => away && id == "b";
            for (int i = 0; i < 3; i++)
            {
                f.Shoot("a", Start + 20 + i * 30);
                f.Hit(0, "a", 9, 0.1f + i * 0.01f);
            }
            f.System.Tick(Start + 120, TickInterval);
            Assert.AreEqual(0, f.Results().Count, "b가 아직 쏘는 중이다");
            away = true;
            f.System.Tick(Start + 121, TickInterval);
            Assert.AreEqual(1, f.Results().Count);
            Assert.AreEqual(5, f.Score("b").Lost, "안 쏜 만큼은 잃는다");
        }

        [Test]
        public void 남은_사람이_모두_나갔으면_시간_끝까지_기다린다()
        {
            var f = new Fixture(0, new[] { "a", "b" }, sets: true);
            f.System.IsAbsent = _ => true;
            f.System.Tick(Start + 120, TickInterval);
            Assert.AreEqual(0, f.Results().Count);
            f.System.Tick(Start + 250, TickInterval);
            Assert.AreEqual(1, f.Results().Count);
        }

        [Test]
        public void 한_사람이_쏠_수_있는_만큼만_적고_같은_화살은_두_번_안_센다()
        {
            var log = new ArcheryRoundLog();
            foreach (long tick in new long[] { 10, 10, 20, 30, 40 })
            {
                log.Record(0, "a", tick, 3, new ArcheryRoundLog.Impact(Vector2.zero, 0f, 9));
            }
            Assert.IsTrue(log.TryGetTotal(0, "a", out var total));
            Assert.AreEqual(27, total.Points);
            Assert.IsFalse(log.HasArrow(0, "a", 40));
        }

        [Test]
        public void 남은_칸이_같으면_마지막_세트_합계가_높은_사람이_앞이다()
        {
            var s = new ArcheryStandings();
            s.SetLast("sum", 25, 0.3f);
            s.SetLast("near", 20, 0.01f);
            Assert.Less(s.Compare("sum", 3, "near", 3), 0);
        }
    }
}
