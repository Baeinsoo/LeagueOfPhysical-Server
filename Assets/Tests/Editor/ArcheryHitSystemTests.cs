using System.Collections.Generic;
using GameFramework.World;
using NUnit.Framework;
using UnityEngine;

namespace LOP.Tests
{
    public class ArcheryHitSystemTests
    {
        /// <summary>물리 바디가 없는 EditMode 시험이라 아무 일도 하지 않는 빈 구현.</summary>
        private sealed class NoopMotionBridge : GameFramework.World.IMotionBridge
        {
            public void SyncTransforms() { }
            public System.Numerics.Vector3 Depenetrate(Entity entity) => System.Numerics.Vector3.Zero;
            public void Separate(Entity entity) { }
            public void PushMotion(Entity entity) { }
        }

        /// <summary>맵이 없는 시험 — 아무것도 안 맞는다.</summary>
        private sealed class NeverHit : GameFramework.Physics.ICollisionQuery
        {
            public GameFramework.Physics.CollisionHit CapsuleCast(Vector3 p1, Vector3 p2, float radius,
                Vector3 direction, float distance, int layerMask)
                => GameFramework.Physics.CollisionHit.None;

            public GameFramework.Physics.CollisionHit Raycast(Vector3 origin, Vector3 direction,
                float distance, int layerMask)
                => GameFramework.Physics.CollisionHit.None;

            public GameFramework.Physics.CollisionHit[] OverlapSphere(Vector3 center, float radius, int layerMask)
                => System.Array.Empty<GameFramework.Physics.CollisionHit>();
        }

        //  ArcheryWorld가 "자리마다 화살 다시 채우기"를 위해 코스를 묻는다. 여기 시험들은
        //  **웨이브(원형) 설정**이라 StepCount가 0이고 ArrowsPerStand도 0이라 리필이 통째로
        //  건너뛰어진다 — 즉 이 코스는 시험 내용을 바꾸지 않는다.
        private sealed class ZeroSeed : IMatchSeed { public ulong Value => 1UL; }

        private static ArcheryCourse WaveCourse(ArcheryConfig config)
            => new ArcheryCourse(config, new ZeroSeed(), new string[0], TickInterval, () => null);

        const float TickInterval = 0.02f;
        const long StartTick = 1000;
        const ulong Seed = 0xABCDEFUL;

        sealed class FixedSeed : IMatchSeed
        {
            public ulong Value { get; set; }
        }

        //  간격을 숫자로 적어 넣으면 배포 데이터와 조용히 어긋난다(전에 1.4였는데 데이터는 1.2였다).
        //  기준은 종류에서 뽑는다 — 가장 큰 과녁 둘이 딱 맞닿는 거리 = 최대 반경 x 2.
        //  가장 작은 종류의 반지름(0.20)도 배포 `#ArcheryTarget.xlsx`의 최솟값과 같아야 한다 —
        //  안 맞으면 "한 틱에 반지름보다 적게 움직인다" 뚫림 검사가 실제보다 늦게 울린다.
        static ArcheryConfig Config()
        {
            var kinds = new[]
            {
                new ArcheryTargetKind(0.60f, 1, 50, false, ArcheryTargetShape.Sphere, null),
                new ArcheryTargetKind(0.40f, 2, 35, false, ArcheryTargetShape.Sphere, null),
                new ArcheryTargetKind(0.20f, 4, 15, false, ArcheryTargetShape.Sphere, null),
            };

            //  최대 반경은 설정이 스스로 계산한다 — 간격을 0으로 둔 설정을 한 번 만들어 빌려 온다.
            float touching = Build(kinds, 0f).MaxTargetRadius * 2f;
            return Build(kinds, touching);
        }

        static ArcheryConfig Build(ArcheryTargetKind[] kinds, float minSeparation)
            => new ArcheryConfig(
                wavePeriodTicks: 88, minTargets: 2, maxTargets: 3,
                spawnRadius: 2f, spawnMinY: 2f, spawnMaxY: 6f, minSeparation: minSeparation,
                trapRatioMin: 0f, trapRatioMax: 0f,
                shakeFreeSeconds: 1f, shakeRampSeconds: 2f, shakeMaxDegrees: 3f,
                riseHeightMin: 1.2f, riseHeightMax: 2.4f, staggerTicks: 12, restTicks: 20,
                kinds: kinds);

        sealed class Fixture
        {
            public ArcheryHitSystem System;
            public EntityRegistry Registry;
            public ArcheryWorld World;
            public ArcheryConfig Config;
            public ArcheryCourse Course;
            public ArcheryWaveState WaveState;
            public ArcheryRoundLog RoundLog;

            public Entity Archer(string id)
            {
                var entity = new Entity(id);
                entity.Add(new GameFramework.World.Transform());
                entity.Add(new Velocity());
                entity.Add(new ArcheryScore());
                Registry.Add(entity);
                return entity;
            }

            //  사거리 판은 "누가 쏜 화살인가"를 userId로 가린다 — 몸에 주인을 박아 둬야 한다.
            public Entity Archer(string id, string userId)
            {
                var entity = Archer(id);
                entity.Add(new Ownership(userId));
                return entity;
            }

            public int ScoreOf(string id) => Registry.Get(id).Get<ArcheryScore>().Value;

            public List<ArcheryTarget> TargetsOfWave(int wave)
            {
                var targets = new List<ArcheryTarget>();
                Course.Fill(targets, wave, World.GameplayStartTick);
                return targets;
            }

            public int HitEventCount()
            {
                int count = 0;
                foreach (var e in World.EventBuffer.Snapshot)
                {
                    if (e is ArcheryTargetHitEvent) { count++; }
                }
                return count;
            }

            public int LastHitPoints()
            {
                int points = 0;
                foreach (var e in World.EventBuffer.Snapshot)
                {
                    if (e is ArcheryTargetHitEvent hit) { points = hit.points; }
                }
                return points;
            }
        }

        //  레인 몇 개와 그 앞 과녁 자리 하나로 이루어진 임시 씬. EditMode에서도 GameObject는 만들 수 있다.
        sealed class RangeScene : System.IDisposable
        {
            private readonly List<GameObject> spawned = new List<GameObject>();

            public ArcheryRangeLayout Layout { get; }

            public RangeScene(int laneCount, float distance)
            {
                var lanes = new List<ArcheryLane>();
                for (int i = 0; i < laneCount; i++)
                {
                    var root = new GameObject("lane" + i);
                    spawned.Add(root);
                    //  레인을 10m씩 떼어 놓는다 — 옆 레인 과녁이 실수로 선분에 걸리지 않게.
                    root.transform.position = new Vector3(i * 10f, 0f, 0f);

                    var lane = root.AddComponent<ArcheryLane>();
                    lane.Order = i;

                    var stand = new GameObject("stand0");
                    stand.transform.SetParent(root.transform);
                    stand.transform.localPosition = new Vector3(0f, 1.3f, distance);
                    lane.Stands = new[] { stand.transform };

                    lanes.Add(lane);
                }
                Layout = ArcheryRangeLayout.From(lanes);
            }

            public void Dispose()
            {
                foreach (var go in spawned) { Object.DestroyImmediate(go); }
            }
        }

        //  자리 하나짜리 사거리 설정. 과녁은 제자리에 서 있으므로(솟지 않으므로) 쏘기가 쉽다.
        static ArcheryConfig RangeConfig()
        {
            var face = new ArcheryTargetKind(0.61f, 5, 0, false, ArcheryTargetShape.Face, null);
            var stands = new[] { new ArcheryRangeStand(0, 20f, 200, 0f, 0f) };

            return new ArcheryConfig(
                wavePeriodTicks: 88, minTargets: 2, maxTargets: 3,
                spawnRadius: 2f, spawnMinY: 2f, spawnMaxY: 6f, minSeparation: 1.0f,
                trapRatioMin: 0f, trapRatioMax: 0f,
                shakeFreeSeconds: 1f, shakeRampSeconds: 2f, shakeMaxDegrees: 3f,
                riseHeightMin: 1.2f, riseHeightMax: 2.4f, staggerTicks: 12, restTicks: 20,
                kinds: new[] { face },
                courseKind: ArcheryCourseKind.Range, matchDurationTicks: 0,
                range: new ArcheryRangeSettings(face, stands, 25));
        }

        //  한 발 승부: 레인 하나에 모두가 같은 과녁을 쏜다. 가운데 띠 10점, 바깥 띠 3점.
        static ArcheryConfig ShootOffConfig() => ShootOffConfig(1);

        //  라운드 수를 고를 수 있는 한 발 승부. 라운드마다 쏘기 250틱, 사이 간격 200틱.
        static ArcheryConfig ShootOffConfig(int rounds, bool sets = false)
        {
            var bands = new List<ArcheryRingBand>
            {
                new ArcheryRingBand(0.25f, 10),
                new ArcheryRingBand(1.0f, 3),
            };
            var face = new ArcheryTargetKind(0.61f, 5, 0, false, ArcheryTargetShape.Face, bands);
            var stands = new ArcheryRangeStand[rounds];
            for (int i = 0; i < rounds; i++)
            {
                stands[i] = new ArcheryRangeStand(0, 20f, 250, 0f, 0f);
            }

            return new ArcheryConfig(
                wavePeriodTicks: 88, minTargets: 2, maxTargets: 3,
                spawnRadius: 2f, spawnMinY: 2f, spawnMaxY: 6f, minSeparation: 1.0f,
                trapRatioMin: 0f, trapRatioMax: 0f,
                shakeFreeSeconds: 1f, shakeRampSeconds: 2f, shakeMaxDegrees: 3f,
                riseHeightMin: 1.2f, riseHeightMax: 2.4f, staggerTicks: 12, restTicks: 20,
                kinds: new[] { face },
                courseKind: sets ? ArcheryCourseKind.SetLanes : ArcheryCourseKind.ShootOff, matchDurationTicks: 0,
                range: new ArcheryRangeSettings(face, stands, 200, arrowsPerStand: 3));
        }

        /// <summary>과녁 중심에서 옆(x)으로 <paramref name="lateral"/>만큼 비껴 지나가는 화살.</summary>
        static ArcheryShot ShotBeside(string shooterId, long fireTick, ArcheryTarget target,
                                      float lateral, float distance)
        {
            Vector3 origin = target.Origin + new Vector3(lateral, 0f, -distance);
            return new ArcheryShot(shooterId, fireTick, origin, new Vector3(0f, 0f, distance / TickInterval));
        }

        static Fixture BuildRange(long startTick, RangeScene scene, params string[] owners)
        {
            return Build(startTick, RangeConfig(), owners, () => scene.Layout);
        }

        static Fixture Build(long startTick) => Build(startTick, Config());

        static Fixture Build(long startTick, ArcheryConfig config,
                             string[] owners = null,
                             System.Func<ArcheryRangeLayout> layoutSource = null)
        {
            var registry = new EntityRegistry();
            var world = new ArcheryWorld(registry, new WorldEventBuffer(), new ArcheryAimSystem(config),
                                         WaveCourse(config), TickInterval,
                                         //  이 판은 웨이브(원형)라 걷는 속도가 0이다 — 이동 부품을
                                         //  넘기긴 하지만 월드가 통째로 건너뛰므로 한 줄도 안 돈다.
                                         new MovementSystem(new StatsSystem(), new MotionContributionSystem()),
                                         new KinematicMoveSystem(new NeverHit(), 0),
                                         new NoopMotionBridge());
            world.GameplayStartTick = startTick;
            var waveState = new ArcheryWaveState();
            var roundLog = new ArcheryRoundLog();
            var course = new ArcheryCourse(
                config, new FixedSeed { Value = Seed },
                owners ?? new[] { "user-a" }, TickInterval,
                //  웨이브 판은 레인이 없다 — 빈 레이아웃이 정상이다.
                layoutSource ?? (() => ArcheryRangeLayout.From(new ArcheryLane[0])));

            return new Fixture
            {
                Registry = registry,
                World = world,
                Config = config,
                Course = course,
                WaveState = waveState,
                RoundLog = roundLog,
                System = new ArcheryHitSystem(world, registry, world.EventBuffer, course, waveState, TickInterval,
                                              roundLog),
            };
        }

        /// <summary>
        /// 과녁 한가운데를 정확히 지나가는 화살 한 발. 한 틱(0.02초)에 정확히 <paramref name="distance"/>
        /// 만큼 나아가게 속도를 잡아, 그 틱의 선분이 −z 쪽 <paramref name="distance"/>에서 시작해
        /// 과녁 중심에서 끝나게 한다. 멀리서 출발할수록 선분 위에서 늦게 닿는다.
        /// </summary>
        static ArcheryShot ShotThrough(string shooterId, long fireTick, ArcheryTarget target, float distance)
        {
            Vector3 origin = target.Origin + new Vector3(0f, 0f, -distance);
            return new ArcheryShot(shooterId, fireTick, origin, new Vector3(0f, 0f, distance / TickInterval));
        }

        /// <summary>
        /// 그 틱에 과녁이 있을 자리를 정확히 지나가는 화살. 과녁이 움직이므로 "어디로 쏘나"가
        /// 아니라 "언제 어디에 있을 것인가"를 먼저 풀어야 한다. <paramref name="offset"/>을 주면
        /// 가운데에서 그만큼 비켜난 자리를 지난다.
        /// </summary>
        static ArcheryShot ShotThroughMoving(string shooterId, long fireTick, in ArcheryTarget target,
                                             long hitTick, float distance, Vector3 offset = default)
        {
            //  판정이 재는 것과 같은 시각(구간 가운데)의 자리를 노린다.
            Vector3 at = ArcheryTargetMotion.PositionAt(target, hitTick - 0.5, TickInterval) + offset;
            Vector3 origin = at + new Vector3(0f, 0f, -distance);
            float seconds = (hitTick - fireTick) * TickInterval;
            //  한 틱 만에 닿게 잡으면 위 선분이 정확히 그 자리에서 끝난다.
            return new ArcheryShot(shooterId, fireTick, origin, new Vector3(0f, 0f, distance / seconds));
        }

        //  함정만 든 판. 비율을 1로 두고 함정 종류를 하나만 넣으면 뜨는 과녁이 전부 그것이다.
        static ArcheryConfig TrapOnlyConfig()
        {
            var kinds = new[] { new ArcheryTargetKind(0.50f, -5, 100, true, ArcheryTargetShape.Sphere, null) };
            return new ArcheryConfig(
                wavePeriodTicks: 88, minTargets: 2, maxTargets: 3,
                spawnRadius: 2f, spawnMinY: 2f, spawnMaxY: 6f, minSeparation: 1.0f,
                trapRatioMin: 1f, trapRatioMax: 1f,
                shakeFreeSeconds: 1f, shakeRampSeconds: 2f, shakeMaxDegrees: 3f,
                riseHeightMin: 1.2f, riseHeightMax: 2.4f, staggerTicks: 12, restTicks: 20,
                kinds: kinds);
        }

        //  함정 점수를 양수로 적어 둔 데이터. ArcheryHitRules가 부호를 정규화하므로 결과는
        //  음수로 적었을 때와 같아야 한다 — 이 설정이 "그냥 Points를 그대로 싣는" 옛 방식과
        //  진짜 위임을 갈라 준다(음수 데이터로는 둘이 같은 값을 내서 안 갈린다).
        static ArcheryConfig PositiveTrapConfig()
        {
            var kinds = new[] { new ArcheryTargetKind(0.50f, 5, 100, true, ArcheryTargetShape.Sphere, null) };
            return new ArcheryConfig(
                wavePeriodTicks: 88, minTargets: 2, maxTargets: 3,
                spawnRadius: 2f, spawnMinY: 2f, spawnMaxY: 6f, minSeparation: 1.0f,
                trapRatioMin: 1f, trapRatioMax: 1f,
                shakeFreeSeconds: 1f, shakeRampSeconds: 2f, shakeMaxDegrees: 3f,
                riseHeightMin: 1.2f, riseHeightMax: 2.4f, staggerTicks: 12, restTicks: 20,
                kinds: kinds);
        }

        [Test]
        public void 과녁을_지나간_화살은_점수가_된다()
        {
            var f = Build(StartTick);
            f.Archer("a");
            var target = f.TargetsOfWave(0)[0];

            f.World.IngestRemoteShot(ShotThrough("a", StartTick, target, 1.0f));
            f.System.Tick(StartTick + 1, TickInterval);

            Assert.AreEqual(target.Points, f.ScoreOf("a"));
        }

        [Test]
        public void 적중은_사건으로도_남는다()
        {
            var f = Build(StartTick);
            f.Archer("a");
            var target = f.TargetsOfWave(0)[0];

            f.World.IngestRemoteShot(ShotThrough("a", StartTick, target, 1.0f));
            f.System.Tick(StartTick + 1, TickInterval);

            Assert.AreEqual(1, f.HitEventCount());
        }

        [Test]
        public void 먹힌_과녁은_웨이브_상태에_남는다()
        {
            //  이 마스크가 곧 클라에 나가는 값이다 — 사건을 놓친(재접속한) 사람은 이것만 보고
            //  어느 과녁이 사라졌는지 안다.
            var f = Build(StartTick);
            f.Archer("a");
            var target = f.TargetsOfWave(0)[0];

            f.World.IngestRemoteShot(ShotThrough("a", StartTick, target, 1.0f));
            f.System.Tick(StartTick + 1, TickInterval);

            Assert.AreEqual(0, f.WaveState.WaveIndex);
            Assert.IsTrue(f.WaveState.IsConsumed(target.SlotIndex));
        }

        [Test]
        public void 웨이브가_넘어가면_먹힌_기록이_비워진다()
        {
            var f = Build(StartTick);
            f.Archer("a");
            var target = f.TargetsOfWave(0)[0];

            f.World.IngestRemoteShot(ShotThrough("a", StartTick, target, 1.0f));
            f.System.Tick(StartTick + 1, TickInterval);
            //  다음 웨이브로 넘긴다(주기 88틱).
            f.System.Tick(StartTick + 88, TickInterval);

            Assert.AreEqual(1, f.WaveState.WaveIndex);
            Assert.AreEqual(0, f.WaveState.ConsumedMask);
        }

        [Test]
        public void 먹힌_과녁은_두_번_먹히지_않는다()
        {
            var f = Build(StartTick);
            f.Archer("a");
            f.Archer("b");
            var target = f.TargetsOfWave(0)[0];

            f.World.IngestRemoteShot(ShotThrough("a", StartTick, target, 1.0f));
            f.System.Tick(StartTick + 1, TickInterval);

            //  b가 한 틱 뒤에 같은 자리를 지나가도 이미 사라진 과녁이다.
            f.World.IngestRemoteShot(ShotThrough("b", StartTick + 1, target, 1.0f));
            f.System.Tick(StartTick + 2, TickInterval);

            Assert.AreEqual(target.Points, f.ScoreOf("a"));
            Assert.AreEqual(0, f.ScoreOf("b"));
        }

        [Test]
        public void 같은_틱에_두_발이_닿으면_먼저_닿은_쪽이_먹는다()
        {
            var f = Build(StartTick);
            f.Archer("near");
            f.Archer("far");
            var target = f.TargetsOfWave(0)[0];

            //  둘 다 이번 틱에 과녁 중심에서 끝나지만, 가까이서 출발한 쪽이 선분 위에서 먼저 닿는다
            //  (1 − r/d 가 d가 커질수록 크다).
            f.World.IngestRemoteShot(ShotThrough("far", StartTick, target, 2.0f));
            f.World.IngestRemoteShot(ShotThrough("near", StartTick, target, 1.0f));
            f.System.Tick(StartTick + 1, TickInterval);

            Assert.AreEqual(target.Points, f.ScoreOf("near"));
            Assert.AreEqual(0, f.ScoreOf("far"));
        }

        [Test]
        public void 맞은_화살은_다른_과녁을_또_맞히지_않는다()
        {
            var f = Build(StartTick);
            f.Archer("a");
            var targets = f.TargetsOfWave(0);

            //  첫 과녁을 먹은 화살이, 다음 틱에 둘째 과녁 자리에 있어도 다시 먹지 않는다.
            //  (실제로 두 과녁을 잇는 궤적을 만들기 어려우므로, 같은 화살을 두 틱 굴려
            //   점수가 한 번만 오르는 것으로 확인한다.)
            f.World.IngestRemoteShot(ShotThrough("a", StartTick, targets[0], 1.0f));
            f.System.Tick(StartTick + 1, TickInterval);
            f.System.Tick(StartTick + 2, TickInterval);

            Assert.AreEqual(targets[0].Points, f.ScoreOf("a"));
        }

        [Test]
        public void 빗나간_화살은_아무_일도_안_만든다()
        {
            var f = Build(StartTick);
            f.Archer("a");
            var target = f.TargetsOfWave(0)[0];

            //  과녁보다 100m 위를 지나간다.
            var origin = target.Origin + new Vector3(0f, 100f, -1f);
            f.World.IngestRemoteShot(new ArcheryShot("a", StartTick, origin, new Vector3(0f, 0f, 50f)));
            f.System.Tick(StartTick + 1, TickInterval);

            Assert.AreEqual(0, f.ScoreOf("a"));
            Assert.AreEqual(0, f.HitEventCount());
        }

        [Test]
        public void 출발_전에는_판정하지_않는다()
        {
            var f = Build(long.MaxValue);       // 아직 출발 틱을 모른다
            f.Archer("a");

            //  웨이브가 없으므로 과녁 자리도 없다 — 원점을 지나는 화살을 넣어 본다.
            f.World.IngestRemoteShot(new ArcheryShot("a", 0, new Vector3(0f, 3f, -1f), new Vector3(0f, 0f, 50f)));
            f.System.Tick(10, TickInterval);

            Assert.AreEqual(0, f.ScoreOf("a"));
            Assert.AreEqual(0, f.HitEventCount());
        }

        [Test]
        public void 몸이_사라진_사람의_화살도_판을_죽이지_않는다()
        {
            var f = Build(StartTick);           // 쏜 사람을 등록하지 않는다(나간 사람)
            var target = f.TargetsOfWave(0)[0];

            f.World.IngestRemoteShot(ShotThrough("gone", StartTick, target, 1.0f));

            Assert.DoesNotThrow(() => f.System.Tick(StartTick + 1, TickInterval));
            Assert.AreEqual(1, f.HitEventCount());   // 과녁은 먹힌다 — 점수만 갈 데가 없을 뿐
        }

        [Test]
        public void 함정을_맞히면_점수가_깎인다()
        {
            var f = Build(StartTick, TrapOnlyConfig());
            f.Archer("a");
            var target = f.TargetsOfWave(0)[0];
            Assert.IsTrue(target.IsTrap, "함정만 든 설정인데 성한 과녁이 떴다");

            f.World.IngestRemoteShot(ShotThrough("a", StartTick, target, 1.0f));
            f.System.Tick(StartTick + 1, TickInterval);

            Assert.AreEqual(-5, f.ScoreOf("a"));
            Assert.AreEqual(0, f.Registry.Get("a").Get<ArcheryScore>().Gained);
            Assert.AreEqual(5, f.Registry.Get("a").Get<ArcheryScore>().Lost);
        }

        //  연출용 값도 부호가 맞아야 화면에 "-5"로 뜬다.
        [Test]
        public void 함정_적중_사건은_음수를_싣는다()
        {
            var f = Build(StartTick, TrapOnlyConfig());
            f.Archer("a");
            var target = f.TargetsOfWave(0)[0];

            f.World.IngestRemoteShot(ShotThrough("a", StartTick, target, 1.0f));
            f.System.Tick(StartTick + 1, TickInterval);

            Assert.AreEqual(1, f.HitEventCount());
            Assert.AreEqual(-5, f.LastHitPoints());
        }

        [Test]
        public void 함정_점수를_양수로_적어도_벌점이_되고_사건은_음수를_싣는다()
        {
            var f = Build(StartTick, PositiveTrapConfig());
            f.Archer("a");
            var target = f.TargetsOfWave(0)[0];
            Assert.IsTrue(target.IsTrap, "함정만 든 설정인데 성한 과녁이 떴다");
            Assert.AreEqual(5, target.Points, "이 판의 함정은 점수를 양수로 적어 둔 것이어야 한다");

            f.World.IngestRemoteShot(ShotThrough("a", StartTick, target, 1.0f));
            f.System.Tick(StartTick + 1, TickInterval);

            Assert.AreEqual(-5, f.ScoreOf("a"));
            Assert.AreEqual(0, f.Registry.Get("a").Get<ArcheryScore>().Gained);
            Assert.AreEqual(5, f.Registry.Get("a").Get<ArcheryScore>().Lost);
            Assert.AreEqual(-5, f.LastHitPoints());
        }

        //  성한 과녁은 예전 그대로여야 한다 — 규칙 함수를 끼우면서 획득이 벌점 칸으로 새면
        //  합계는 맞고 결과 화면의 내역만 틀린다(눈에 안 띈다).
        [Test]
        public void 성한_과녁은_획득_칸에만_쌓인다()
        {
            var f = Build(StartTick);
            f.Archer("a");
            var target = f.TargetsOfWave(0)[0];

            f.World.IngestRemoteShot(ShotThrough("a", StartTick, target, 1.0f));
            f.System.Tick(StartTick + 1, TickInterval);

            Assert.AreEqual(target.Points, f.Registry.Get("a").Get<ArcheryScore>().Gained);
            Assert.AreEqual(0, f.Registry.Get("a").Get<ArcheryScore>().Lost);
        }

        //  과녁이 움직이므로 "지금 있는 자리"로 쏘면 빗나간다 — 닿을 때 있을 자리를 노려야 한다.
        [Test]
        public void 움직이는_과녁도_맞힐_수_있다()
        {
            var f = Build(StartTick);
            f.Archer("a");
            var target = f.TargetsOfWave(0)[0];

            //  솟는 도중의 한 시점을 노린다.
            long hitTick = target.SpawnTick + 20;
            f.World.IngestRemoteShot(ShotThroughMoving("a", hitTick - 1, target, hitTick, 1.0f));
            f.System.Tick(hitTick, TickInterval);

            Assert.AreEqual(target.Points, f.ScoreOf("a"));
        }

        //  솟기 전 과녁은 아직 무대에 박혀 있다 — 그 자리를 쏴도 맞으면 안 된다.
        //
        //  **첫 슬롯으로는 이걸 잴 수 없다.** 슬롯 0은 웨이브가 시작하는 그 틱에 솟으므로
        //  "솟기 전"이라는 시점 자체가 없다. 뒤 슬롯은 12틱씩 밀려 솟으니 그 사이를 노린다.
        [Test]
        public void 솟기_전_과녁은_못_맞힌다()
        {
            var f = Build(StartTick);
            f.Archer("a");
            var targets = f.TargetsOfWave(0);
            Assert.Greater(targets.Count, 1, "뒤 슬롯이 있어야 '솟기 전'을 잴 수 있다");

            var target = targets[1];
            long earlyTick = target.SpawnTick - 5;
            Assert.Greater(earlyTick, StartTick, "노린 시점이 웨이브 시작보다 앞서면 안 된다");

            //  아직 안 솟았으므로 과녁은 출발점에 있다. 그 자리를 정확히 지나가게 쏜다.
            f.World.IngestRemoteShot(ShotThrough("a", earlyTick - 1, target, 1.0f));
            f.System.Tick(earlyTick, TickInterval);

            Assert.AreEqual(0, f.ScoreOf("a"));
        }

        //  떨어진 과녁도 마찬가지다. 수명이 지나면 무대 아래로 사라진 것이다.
        [Test]
        public void 떨어진_과녁은_못_맞힌다()
        {
            var f = Build(StartTick);
            f.Archer("a");
            var target = f.TargetsOfWave(0)[0];

            long lateTick = target.SpawnTick + Mathf.CeilToInt(target.LifetimeSeconds / TickInterval) + 5;
            f.World.IngestRemoteShot(ShotThroughMoving("a", lateTick - 1, target, lateTick, 1.0f));
            f.System.Tick(lateTick, TickInterval);

            Assert.AreEqual(0, f.ScoreOf("a"));
        }

        //  "한 틱 동안 과녁이 정지한 것으로 봐도 된다"는 근사에 기대고 있다. 그 전제는
        //  과녁이 한 틱에 자기 반지름보다 적게 움직인다는 것이다 — 높이를 올리면 깨진다.
        //  가장 높이 솟는 경우로 재야 한다(그게 제일 빠르다).
        [Test]
        public void 과녁은_한_틱에_자기_반지름보다_적게_움직인다()
        {
            var config = Config();
            float perTick = ArcheryTargetMotion.RiseSpeedFor(config.RiseHeightMax) * TickInterval;

            float smallest = float.MaxValue;
            for (int i = 0; i < config.Kinds.Count; i++)
            {
                smallest = Mathf.Min(smallest, config.Kinds[i].Radius);
            }

            Assert.Less(perTick, smallest,
                $"가장 높이 솟는 과녁이 한 틱에 {perTick:F3}m 움직이는데 가장 작은 과녁 반지름이 "
                + $"{smallest:F3}m다 — 판정이 과녁을 뚫고 지나갈 수 있다. rise_height_max를 낮추거나 "
                + "가장 작은 과녁을 키워야 한다");
        }

        //  판정이 "어디에 맞았나"를 채점까지 흘려보내야 동심원 과녁의 띠가 갈린다.
        //  지금 배포 과녁은 띠가 하나라 점수가 안 바뀌므로, 여기서만 판 과녁을 만들어 확인한다.
        [Test]
        public void 판_과녁은_맞은_자리에_따라_점수가_갈린다()
        {
            var bands = new System.Collections.Generic.List<ArcheryRingBand>
            {
                new ArcheryRingBand(0.25f, 10),
                new ArcheryRingBand(1.0f, 3),
            };

            var target = new ArcheryTarget(
                waveIndex: 0, slotIndex: 0,
                origin: Vector3.zero, riseSpeed: 0f, spawnTick: 0L,
                radius: 0.4f, points: 0, isTrap: false,
                shape: ArcheryTargetShape.Face, bands: bands,
                facing: new Vector3(0f, 0f, -1f),
                lifetimeSeconds: 10f, ownerUserId: string.Empty,
                lateralSpan: 0f, lateralPeriod: 0f);

            //  정중앙을 지나는 선분과, 가장자리 쪽을 지나는 선분.
            ArcheryHitTest.SegmentHitsTarget(
                new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, 1f),
                Vector3.zero, target, target.Radius, out _, out float centerOffset);
            ArcheryHitTest.SegmentHitsTarget(
                new Vector3(0.3f, 0f, -1f), new Vector3(0.3f, 0f, 1f),
                Vector3.zero, target, target.Radius, out _, out float edgeOffset);

            Assert.AreEqual(10, ArcheryHitRules.Resolve(target, centerOffset).Gained);
            Assert.AreEqual(3, ArcheryHitRules.Resolve(target, edgeOffset).Gained);
        }

        //  판정이 구한 '맞은 자리'가 채점까지 실제로 흘러가는지를 **시스템을 지나가며** 잰다.
        //  다른 테스트들은 판정 함수와 채점 함수를 각각 직접 불러서, 둘이 배선됐는지는 못 본다.
        //
        //  공은 겉면에 맞으므로 맞은 자리가 늘 가장자리(1에 가깝다)다. 그래서 띠를 둘 주면
        //  **바깥 띠**가 나와야 한다 — 배선이 끊겨 0이 넘어가면 안쪽 띠가 나온다.
        [Test]
        public void 시스템이_맞은_자리를_채점까지_넘긴다()
        {
            const int Inner = 100;   // 배선이 끊기면 이 값이 나온다
            const int Outer = 7;     // 제대로 흘러가면 이 값이 나온다

            var bands = new List<ArcheryRingBand>
            {
                new ArcheryRingBand(0.5f, Inner),
                new ArcheryRingBand(1.0f, Outer),
            };
            var kinds = new[]
            {
                new ArcheryTargetKind(0.5f, Inner, 100, false, ArcheryTargetShape.Sphere, bands),
            };

            var f = Build(StartTick, Build(kinds, minSeparation: 1.5f));
            f.Archer("a");
            var target = f.TargetsOfWave(0)[0];

            long hitTick = target.SpawnTick + 10;
            f.World.IngestRemoteShot(ShotThroughMoving("a", hitTick - 1, target, hitTick, 1.0f));
            f.System.Tick(hitTick, TickInterval);

            Assert.AreEqual(Outer, f.ScoreOf("a"),
                            "안쪽 띠 점수가 나오면 맞은 자리가 채점에 안 넘어간 것이다");
        }

        [Test]
        public void 남의_과녁은_맞혀도_아무_일이_없다()
        {
            using (var scene = new RangeScene(laneCount: 2, distance: 20f))
            {
                var f = BuildRange(StartTick, scene, "user-a", "user-b");
                f.Archer("e-a", "user-a");

                //  슬롯 1은 user-b의 과녁이다. user-a의 화살이 한가운데를 지나가게 쏜다.
                var theirs = f.TargetsOfWave(0)[1];
                f.World.IngestRemoteShot(ShotThrough("e-a", StartTick, theirs, 1.0f));
                f.System.Tick(StartTick + 1, TickInterval);

                Assert.AreEqual(0, f.ScoreOf("e-a"), "남의 과녁으로 점수가 났다");
                Assert.IsFalse(f.WaveState.IsConsumed(theirs.SlotIndex),
                    "남의 화살에 과녁이 사라졌다 — 태워 버리는 방해가 열린다");
            }
        }

        //  ⚠️ 이 시험은 "과녁이 사라진다"를 재고 있었는데, 2026-09-22에 **사거리 과녁은 맞아도
        //  안 사라지게** 바뀌었다(자리마다 3발을 같은 과녁에 꽂기 위해 — ArcheryHitRules.ConsumedOnHit).
        //  그때 이 시험을 같이 안 고쳐서 main이 깨진 채로 있었다. 클라 에디터만 돌리고 서버
        //  시험을 안 돌린 것이 원인이다.
        [Test]
        public void 주인이_맞히면_점수가_나고_과녁은_남는다()
        {
            using (var scene = new RangeScene(laneCount: 2, distance: 20f))
            {
                var f = BuildRange(StartTick, scene, "user-a", "user-b");
                f.Archer("e-b", "user-b");

                //  바로 위 시험과 **같은 판, 같은 과녁, 같은 화살**이고 쏜 사람만 다르다.
                var theirs = f.TargetsOfWave(0)[1];
                f.World.IngestRemoteShot(ShotThrough("e-b", StartTick, theirs, 1.0f));
                f.System.Tick(StartTick + 1, TickInterval);

                Assert.Greater(f.ScoreOf("e-b"), 0, "주인이 맞혔는데 점수가 안 났다");
                //  주인 있는 과녁(사거리)은 소비되지 않는다 — 사라지면 같은 자리에서 둘째·셋째
                //  화살을 쏠 과녁이 없어져 "자리마다 3발"이 성립하지 않는다.
                Assert.IsFalse(f.WaveState.IsConsumed(theirs.SlotIndex),
                    "맞았다고 사라졌다 — 그러면 그 자리의 남은 화살을 쏠 곳이 없다");
            }
        }

        [Test]
        public void 공유_과녁은_점수_대신_착탄_자리를_기록한다()
        {
            using (var scene = new RangeScene(laneCount: 1, distance: 20f))
            {
                var f = Build(StartTick, ShootOffConfig(), new[] { "user-a", "user-b" }, () => scene.Layout);
                var roundLog = f.RoundLog;
                f.Archer("e1", "user-a");
                f.Archer("e2", "user-b");

                var targets = f.TargetsOfWave(0);
                Assert.AreEqual(1, targets.Count);
                Assert.IsTrue(targets[0].IsShared);

                f.World.IngestRemoteShot(ShotBeside("e1", StartTick, targets[0], 0f, 1.0f));
                f.World.IngestRemoteShot(ShotBeside("e2", StartTick, targets[0], 0.1f, 1.0f));
                f.System.Tick(StartTick + 1, TickInterval);

                //  공유 과녁: 둘 다 맞고, 점수는 안 오르고(라운드 마감 전), 기록판에 둘 다 남는다.
                Assert.AreEqual(0, f.ScoreOf("e1"));
                Assert.AreEqual(0, f.ScoreOf("e2"));
                Assert.IsTrue(roundLog.TryGetTotal(0, "e1", out var d1));
                Assert.IsTrue(roundLog.TryGetTotal(0, "e2", out var d2));
                Assert.Less(d1.Distance, d2.Distance);
                //  사건의 points는 띠 점수(연출용) — 정중앙이면 가장 안쪽 띠 점수.
                Assert.AreEqual(10, f.LastHitPoints());
                Assert.AreEqual(2, f.HitEventCount());
                Assert.IsFalse(f.WaveState.IsConsumed(targets[0].SlotIndex));
            }
        }

        [Test]
        public void 세트에서는_제_과녁에_쏜_세_발만_모두_적힌다()
        {
            using (var scene = new RangeScene(laneCount: 1, distance: 20f))
            {
                var f = Build(StartTick, ShootOffConfig(1, sets: true), new[] { "user-a", "user-b" }, () => scene.Layout);
                f.Archer("e1", "user-a").Add(new ArcheryStance(Vector3.zero, Vector3.forward) { Seat = 0 });
                f.Archer("e2", "user-b").Add(new ArcheryStance(Vector3.zero, Vector3.forward) { Seat = 1 });
                var targets = f.TargetsOfWave(0);
                Assert.AreEqual(2, targets.Count);

                for (int i = 0; i < 3; i++)
                {
                    f.World.IngestRemoteShot(ShotBeside("e1", StartTick + i, targets[0], 0f, 1.0f));
                    f.World.IngestRemoteShot(ShotBeside("e2", StartTick + i, targets[0], 0f, 1.0f));   // 남의 과녁
                }
                for (long t = 1; t <= 4; t++) { f.System.Tick(StartTick + t, TickInterval); }

                Assert.IsTrue(f.RoundLog.TryGetTotal(0, "e1", out var mine));
                Assert.AreEqual(30, mine.Points);
                Assert.IsFalse(f.RoundLog.TryGetTotal(0, "e2", out _), "남의 과녁은 점수가 아니다");
                Assert.AreEqual(3, f.HitEventCount());
            }
        }

        [Test]
        public void 같은_화살은_공유_과녁을_한_번만_기록한다()
        {
            using (var scene = new RangeScene(laneCount: 1, distance: 20f))
            {
                var f = Build(StartTick, ShootOffConfig(), new[] { "user-a" }, () => scene.Layout);
                f.Archer("e1", "user-a");
                var target = f.TargetsOfWave(0)[0];

                f.World.IngestRemoteShot(ShotBeside("e1", StartTick, target, 0.1f, 1.0f));
                f.System.Tick(StartTick + 1, TickInterval);
                Assert.IsTrue(f.RoundLog.TryGetTotal(0, "e1", out var first));

                f.System.Tick(StartTick + 2, TickInterval);
                Assert.IsTrue(f.RoundLog.TryGetTotal(0, "e1", out var second));
                Assert.AreEqual(first.Face, second.Face);
                Assert.AreEqual(first.Distance, second.Distance);
                Assert.AreEqual(1, f.HitEventCount(), "한 화살이 두 번 판정됐다");
            }
        }

        /// <summary>
        /// <paramref name="hitTick"/>에 그 과녁 한가운데로 떨어지는 화살. 오래 나는 화살이라 중력만큼
        /// 위로 쏴서 정확히 그 자리에서 끝나게 맞춘다.
        /// </summary>
        static ArcheryShot ShotLandingAt(string shooterId, long fireTick, in ArcheryTarget target,
                                         long hitTick, float distance)
        {
            Vector3 at = ArcheryTargetMotion.PositionAt(target, hitTick - 0.5, TickInterval);
            float seconds = (hitTick - fireTick) * TickInterval;
            Vector3 origin = at + new Vector3(0f, 0f, -distance);
            var velocity = new Vector3(0f, 0.5f * ArcheryTrajectory.Gravity * seconds, distance / seconds);
            return new ArcheryShot(shooterId, fireTick, origin, velocity);
        }

        [Test]
        public void 간격에_쏜_화살은_다음_라운드_과녁에_안_맞는다()
        {
            using (var scene = new RangeScene(laneCount: 1, distance: 20f))
            {
                var f = Build(StartTick, ShootOffConfig(2), new[] { "user-a", "user-b" }, () => scene.Layout);
                f.Archer("e1", "user-a");
                f.Archer("e2", "user-b");

                long round1Start = StartTick + 250 + 200;
                var next = f.TargetsOfWave(1)[0];
                long hitTick = round1Start + 1;

                //  e1은 0라운드가 끝난 뒤 간격에 쐈다. e2는 1라운드가 열린 뒤 쐈다(대조군).
                f.World.IngestRemoteShot(ShotLandingAt("e1", round1Start - 5, next, hitTick, 1.0f));
                f.World.IngestRemoteShot(ShotLandingAt("e2", round1Start, next, hitTick, 1.0f));
                f.System.Tick(hitTick, TickInterval);

                Assert.IsTrue(f.RoundLog.TryGetTotal(1, "e2", out _), "대조군이 안 맞았다 — 화살 설정이 틀렸다");
                Assert.IsFalse(f.RoundLog.TryGetTotal(1, "e1", out _),
                    "지난 라운드 간격에 쏜 화살이 다음 라운드 과녁에 기록됐다");
                Assert.AreEqual(1, f.HitEventCount());
            }
        }

        [Test]
        public void 판_시작_전에_쏜_화살은_첫_라운드_과녁에_안_맞는다()
        {
            using (var scene = new RangeScene(laneCount: 1, distance: 20f))
            {
                var f = Build(StartTick, ShootOffConfig(2), new[] { "user-a", "user-b" }, () => scene.Layout);
                f.Archer("e1", "user-a");
                f.Archer("e2", "user-b");

                var first = f.TargetsOfWave(0)[0];
                long hitTick = StartTick + 1;

                f.World.IngestRemoteShot(ShotLandingAt("e1", StartTick - 3, first, hitTick, 1.0f));
                f.World.IngestRemoteShot(ShotLandingAt("e2", StartTick, first, hitTick, 1.0f));
                f.System.Tick(hitTick, TickInterval);

                Assert.IsTrue(f.RoundLog.TryGetTotal(0, "e2", out _), "대조군이 안 맞았다 — 화살 설정이 틀렸다");
                Assert.IsFalse(f.RoundLog.TryGetTotal(0, "e1", out _),
                    "판 시작 전에 쏜 화살이 첫 라운드 과녁에 기록됐다");
                Assert.AreEqual(1, f.HitEventCount());
            }
        }

        //  투석기 판 하나: 설정은 Shared 픽스처와 같은 값(소개 80, 180틱마다, 수명 180, 금지물 60%, 대박 28%),
        //  종류는 데이터 #ArcheryTarget 14~22와 같은 값(3차). platesOnly면 도는 접시만, pinataAlways면 무리마다 피냐타가 낀다.
        static ArcheryConfig CatapultConfig(bool platesOnly = false, bool pinataAlways = false)
        {
            ArcheryTargetKind K(int id, float r, int p, int w, bool trap, bool jack, float d0, float d1, float v0, float v1, int stun,
                                ArcheryCatapultMotion m)
                => new ArcheryTargetKind(r, p, w, trap, ArcheryTargetShape.Sphere, new[] { new ArcheryRingBand(1f, p) },
                                         id: id, distanceMinM: d0, distanceMaxM: d1, driftMinMps: v0, driftMaxMps: v1,
                                         stunTicks: stun, isJackpot: jack, motion: m);
            var waterBalloon = K(14, 1.0f, 1, 40, false, false, 30f, 36f, 2f, 3f, 0,
                                 new ArcheryCatapultMotion(heightMinM: 4f, heightMaxM: 10f, bobAmplitudeM: 0.6f, bobHz: 0.48f, lateralHalfM: 12f));
            var plate = K(16, 0.85f, 2, 25, false, false, 36f, 44f, 5.5f, 7f, 0,
                          new ArcheryCatapultMotion(heightMinM: 4f, heightMaxM: 10f, spinHz: 1.1f, spawnSideMinM: 6f, spawnSideMaxM: 14f));
            var pinata = K(19, 0.95f, 5, 1, false, true, 44f, 52f, 0f, 0f, 0,
                           new ArcheryCatapultMotion(heightMinM: 4f, heightMaxM: 10f, spawnSideMinM: 3f, spawnSideMaxM: 8f, lifeTicks: 100,
                                                     swingAmplitudeM: 3f, swingDipM: 1.6f));
            var forbidden = new ArcheryCatapultMotion(heightMinM: 4f, heightMaxM: 10f, lateralHalfM: 10f);
            ArcheryTargetKind[] kinds;
            if (platesOnly) { kinds = new[] { plate }; }
            else if (pinataAlways) { kinds = new[] { waterBalloon, pinata }; }
            else
            {
                kinds = new[]
                {
                    waterBalloon,
                    K(15, 0.75f, 2, 25, false, false, 38f, 46f, 2.5f, 3.5f, 0,
                      new ArcheryCatapultMotion(heightMinM: 2.5f, heightMaxM: 5f, arcMinM: 3f, arcMaxM: 4.5f, lateralHalfM: 12f)),
                    plate,
                    K(17, 0.45f, 3, 20, false, false, 46f, 55f, 0.5f, 1.5f, 0,
                      new ArcheryCatapultMotion(heightMinM: 1f, heightMaxM: 3f, climbMinMps: 3.5f, climbMaxMps: 5f, lateralHalfM: 12f)),
                    K(18, 0.8f, 5, 1, false, true, 46f, 54f, 5.0f, 5.8f, 0,
                      new ArcheryCatapultMotion(heightMinM: 4f, heightMaxM: 10f, spawnSideMinM: 4f, spawnSideMaxM: 8f, lifeTicks: 100)),
                    pinata,
                    K(20, 0.75f, -4, 1, true, false, 32f, 48f, 2.5f, 3.5f, 100, forbidden),
                    K(21, 0.8f, -4, 1, true, false, 32f, 48f, 2.5f, 3.5f, 100, forbidden),
                    K(22, 0.8f, -4, 1, true, false, 32f, 48f, 2f, 3f, 100, forbidden),
                };
            }
            return new ArcheryConfig(
                wavePeriodTicks: 0, minTargets: 0, maxTargets: 0,
                spawnRadius: 16f, spawnMinY: 3.5f, spawnMaxY: 13f, minSeparation: 0f,
                trapRatioMin: 0f, trapRatioMax: 0f,
                shakeFreeSeconds: 0f, shakeRampSeconds: 2.5f, shakeMaxDegrees: 0f,
                riseHeightMin: 0.5f, riseHeightMax: 1.5f, staggerTicks: 0, restTicks: 0,
                kinds: kinds, courseKind: ArcheryCourseKind.Catapult,
                arrowMinSpeedMps: 90f, arrowMaxSpeedMps: 180f,
                catapult: new ArcheryCatapultSettings(3, 80, 1250, 110, 180, 35, 215, 180, 0.6f, 16f,
                                                      jackpotChance: pinataAlways ? 1f : 0.28f));
        }

        //  0번 무리의 짝 A. 발사 틱 = StartTick + 80 + 35.
        static (Fixture f, RangeScene scene, ArcheryTarget target, long hitTick) CatapultWithPairA(params string[] owners)
        {
            var scene = new RangeScene(1, 12f);
            var f = Build(StartTick, CatapultConfig(), owners, () => scene.Layout);
            var target = f.TargetsOfWave(0)[0];
            return (f, scene, target, target.SpawnTick + 20);
        }

        //  아무 무리에서나 쏘면 안 되는 것을 하나 찾는다(씨앗 고정이라 늘 같은 무리).
        static (int volley, ArcheryTarget trap) FirstTrap(Fixture f)
        {
            for (int v = 0; v < f.Config.Catapult.VolleyCount; v++)
            {
                //  개수로 찾으면 안 된다 — 대박만 낀 무리도 개수가 같다. 금지물은 늘 제 자리에 선다.
                var t = f.TargetsOfWave(v);
                foreach (var x in t) { if (x.SlotIndex == ArcheryCatapultGenerator.TrapSlot) { return (v, x); } }
            }
            Assert.Fail("한 판 모든 무리에 쏘면 안 되는 것이 하나도 없다 — 씨앗을 바꿔 볼 것");
            return default;
        }

        [Test]
        public void 투석기_표적은_먼저_맞힌_사람이_먹고_사라진다()
        {
            var (f, scene, target, _) = CatapultWithPairA("user-a", "user-b");
            using (scene)
            {
                //  짝(거울 쪽)은 가운데로 마주 오므로 20틱 뒤엔 A와 겹칠 만큼 가까워진다 — 그러면 늦은 화살 b가
                //  짝을 맞혀 이 시험이 "같은 표적을 둘이 노렸다"를 못 본다. 둘이 아직 떨어진 출발 직후에 쏜다.
                long hit = target.SpawnTick + 1;
                var twin = f.TargetsOfWave(0)[1];
                Assert.Greater(Vector3.Distance(ArcheryTargetMotion.PositionAt(target, hit - 0.5, TickInterval),
                                                ArcheryTargetMotion.PositionAt(twin, hit - 0.5, TickInterval)),
                               target.Radius + twin.Radius, "짝이 겹쳐 있으면 b가 짝을 맞힌다");
                f.Archer("a", "user-a");
                f.Archer("b", "user-b");
                f.World.IngestRemoteShot(ShotThroughMoving("b", hit - 1, target, hit, 2.0f));   // 늦게 닿는다(멀리서)
                f.World.IngestRemoteShot(ShotThroughMoving("a", hit - 1, target, hit, 1.0f));
                f.System.Tick(hit, TickInterval);

                Assert.AreEqual(target.Points, f.ScoreOf("a"));
                Assert.AreEqual(0, f.ScoreOf("b"));
                Assert.IsTrue(f.WaveState.IsConsumed(target.SlotIndex));
                Assert.AreEqual(1, f.HitEventCount());
            }
        }

        [Test]
        public void 투석기_적중_사건은_무리와_표적_번호와_맞은_틱을_싣는다()
        {
            var (f, scene, target, hit) = CatapultWithPairA("user-a");
            using (scene)
            {
                f.Archer("a", "user-a");
                f.World.IngestRemoteShot(ShotThroughMoving("a", hit - 1, target, hit, 1.0f));
                f.System.Tick(hit, TickInterval);
                ArcheryTargetHitEvent sent = null;
                foreach (var e in f.World.EventBuffer.Snapshot) { if (e is ArcheryTargetHitEvent h) { sent = h; } }
                Assert.IsNotNull(sent);
                Assert.AreEqual(0, sent.waveIndex);
                Assert.AreEqual(target.SlotIndex, sent.slotIndex);
                Assert.AreEqual(hit, sent.hitTick);
                Assert.AreEqual(0, sent.stunUntilTick);
            }
        }

        [Test]
        public void 쏘면_안_되는_것을_맞히면_벌점과_사격_금지가_걸린다()
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Build(StartTick, CatapultConfig(), new[] { "user-a" }, () => scene.Layout);
                var archer = f.Archer("a", "user-a");
                archer.Add(new ArcheryAim());
                var (volley, trap) = FirstTrap(f);
                long hit = trap.SpawnTick + 20;
                //  그 무리에 서 있게 판정 시스템을 그 무리 시각으로 먼저 한 번 돌린다(무리가 넘어갈 때 표적을 채운다).
                f.System.Tick(trap.SpawnTick, TickInterval);
                f.World.IngestRemoteShot(ShotThroughMoving("a", hit - 1, trap, hit, 1.0f));
                f.System.Tick(hit, TickInterval);

                Assert.AreEqual(-4, f.ScoreOf("a"));
                Assert.AreEqual(hit + 100, archer.Get<ArcheryAim>().StunnedUntilTick);
                ArcheryTargetHitEvent sent = null;
                foreach (var e in f.World.EventBuffer.Snapshot) { if (e is ArcheryTargetHitEvent h) { sent = h; } }
                Assert.AreEqual(hit + 100, sent.stunUntilTick);
                Assert.AreEqual(volley, sent.waveIndex);
            }
        }

        [Test]
        public void 사격_금지는_더_짧게_줄어들지_않는다()
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Build(StartTick, CatapultConfig(), new[] { "user-a" }, () => scene.Layout);
                var archer = f.Archer("a", "user-a");
                archer.Add(new ArcheryAim { StunnedUntilTick = long.MaxValue - 1 });
                var (_, trap) = FirstTrap(f);
                long hit = trap.SpawnTick + 20;
                f.System.Tick(trap.SpawnTick, TickInterval);
                f.World.IngestRemoteShot(ShotThroughMoving("a", hit - 1, trap, hit, 1.0f));
                f.System.Tick(hit, TickInterval);
                Assert.AreEqual(long.MaxValue - 1, archer.Get<ArcheryAim>().StunnedUntilTick);
            }
        }

        //  도는 접시가 그 각도에 있는 틱(판정 시각 = 틱 - 0.5)을 수명 안에서 찾는다.
        static long PlateTickWhere(in ArcheryTarget plate, System.Func<float, bool> absCos)
        {
            for (long k = plate.SpawnTick + 5; k < plate.SpawnTick + 120; k++)
            {
                if (absCos(Mathf.Abs(Mathf.Cos(ArcheryTargetMotion.SpinAngleAt(plate, k - 0.5, TickInterval))))) { return k; }
            }
            Assert.Fail("수명 안에 그 각도가 없다");
            return 0;
        }

        [Test]
        public void 도는_접시가_옆으로_누우면_가운데에서_반_미터_비켜난_화살은_빗나간다()
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Build(StartTick, CatapultConfig(platesOnly: true), new[] { "user-a" }, () => scene.Layout);
                f.Archer("a", "user-a");
                var plate = f.TargetsOfWave(0)[0];
                Assert.AreEqual(1.1f, plate.SpinHz);
                long edge = PlateTickWhere(plate, c => c < 0.1f);   // 판정 반지름 0.17 m
                f.System.Tick(plate.SpawnTick, TickInterval);
                f.World.IngestRemoteShot(ShotThroughMoving("a", edge - 1, plate, edge, 1.0f, Vector3.up * 0.5f));
                f.System.Tick(edge, TickInterval);
                Assert.AreEqual(0, f.ScoreOf("a"));
                Assert.IsFalse(f.WaveState.IsConsumed(plate.SlotIndex));
            }
        }

        [Test]
        public void 도는_접시를_정면에서_같은_자리로_맞히면_맞는다()
        {
            //  양성 대조 — 위 시험이 "아무 화살도 안 맞는" 이유로 초록이 아니게.
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Build(StartTick, CatapultConfig(platesOnly: true), new[] { "user-a" }, () => scene.Layout);
                f.Archer("a", "user-a");
                var plate = f.TargetsOfWave(0)[0];
                long face = PlateTickWhere(plate, c => c > 0.95f);  // 판정 반지름 0.81 m 이상
                f.System.Tick(plate.SpawnTick, TickInterval);
                f.World.IngestRemoteShot(ShotThroughMoving("a", face - 1, plate, face, 1.0f, Vector3.up * 0.5f));
                f.System.Tick(face, TickInterval);
                Assert.AreEqual(2, f.ScoreOf("a"));
            }
        }

        //  0번 무리의 피냐타(대박 자리). 무리마다 피냐타가 끼는 설정이라 늘 있다.
        static ArcheryTarget PinataOf(Fixture f)
        {
            foreach (var x in f.TargetsOfWave(0)) { if (x.SlotIndex == ArcheryCatapultGenerator.JackpotSlot) { return x; } }
            Assert.Fail("0번 무리에 피냐타가 없다 — jackpotChance 1이 안 먹었다");
            return default;
        }

        [Test]
        public void 피냐타는_그네의_가운데에서_맞힌다()
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Build(StartTick, CatapultConfig(pinataAlways: true), new[] { "user-a" }, () => scene.Layout);
                f.Archer("a", "user-a");
                var pinata = PinataOf(f);
                Assert.AreEqual(3f, pinata.Swing.magnitude, 1e-4f);
                long mid = pinata.SpawnTick + 50;   // 2초 수명의 가운데 — 가장 빠르고 가장 낮다
                f.System.Tick(pinata.SpawnTick, TickInterval);
                f.World.IngestRemoteShot(ShotThroughMoving("a", mid - 1, pinata, mid, 1.0f));
                f.System.Tick(mid, TickInterval);
                Assert.AreEqual(5, f.ScoreOf("a"));
                Assert.IsTrue(f.WaveState.IsConsumed(pinata.SlotIndex));
            }
        }

        [Test]
        public void 피냐타의_출발점을_쏘면_그네가_비켜_가서_빗나간다()
        {
            //  판정이 그네를 모르면(출발점에 서 있다고 보면) 이 화살이 맞는다 — 판정이 움직인 자리로 재는지 지킨다.
            //  클·서가 같은 자리를 보는지는 이 시험이 아니라 제공자 쌍둥이 대조와 실제 판의 요약 비교가 지킨다.
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Build(StartTick, CatapultConfig(pinataAlways: true), new[] { "user-a" }, () => scene.Layout);
                f.Archer("a", "user-a");
                var pinata = PinataOf(f);
                long mid = pinata.SpawnTick + 50;
                Vector3 toOrigin = pinata.Origin - ArcheryTargetMotion.PositionAt(pinata, mid - 0.5, TickInterval);
                Assert.Greater(toOrigin.magnitude, 2f, "그네가 3 m쯤 비켜 있어야 이 시험이 뜻이 있다");
                f.System.Tick(pinata.SpawnTick, TickInterval);
                f.World.IngestRemoteShot(ShotThroughMoving("a", mid - 1, pinata, mid, 1.0f, toOrigin));
                f.System.Tick(mid, TickInterval);
                Assert.AreEqual(0, f.ScoreOf("a"));
                Assert.IsFalse(f.WaveState.IsConsumed(pinata.SlotIndex));
            }
        }

        // ── 과녁 팡팡: 연속 명중·황금 타임·사과맨 ──

        static ArcheryConfig PangpangConfig()
        {
            var baseline = CatapultConfig();
            return new ArcheryConfig(
                wavePeriodTicks: 0, minTargets: 0, maxTargets: 0,
                spawnRadius: 16f, spawnMinY: 3.5f, spawnMaxY: 13f, minSeparation: 0f,
                trapRatioMin: 0f, trapRatioMax: 0f,
                shakeFreeSeconds: 0f, shakeRampSeconds: 2.5f, shakeMaxDegrees: 0f,
                riseHeightMin: 0.5f, riseHeightMax: 1.5f, staggerTicks: 0, restTicks: 0,
                kinds: baseline.Kinds, courseKind: ArcheryCourseKind.Catapult,
                arrowMinSpeedMps: 90f, arrowMaxSpeedMps: 180f, catapult: baseline.Catapult,
                appleMan: new ArcheryAppleMan(
                    new ArcheryTargetKind(0.4f, 5, 0, false, ArcheryTargetShape.Sphere, null, id: 23, distanceMinM: 30f, distanceMaxM: 36f),
                    new ArcheryTargetKind(0.65f, -4, 0, true, ArcheryTargetShape.Sphere, null, id: 24, distanceMinM: 30f, distanceMaxM: 36f,
                                          stunTicks: 100,
                                          motion: new ArcheryCatapultMotion(heightMinM: 2f, heightMaxM: 2f, spawnSideMinM: 1f,
                                                                            spawnSideMaxM: 4f, lifeTicks: 150))));
        }

        static ArcheryTargetHitEvent LastHit(Fixture f)
        {
            ArcheryTargetHitEvent last = null;
            foreach (var e in f.World.EventBuffer.Snapshot) { if (e is ArcheryTargetHitEvent h) { last = h; } }
            return last;
        }

        static ArcheryTarget SlotOf(Fixture f, int volley, int slot)
        {
            foreach (var t in f.TargetsOfWave(volley)) { if (t.SlotIndex == slot) { return t; } }
            Assert.Fail($"무리 {volley}에 {slot}번 자리가 없다");
            return default;
        }

        //  그 무리의 그 자리를 발사 뒤 after틱에 맞힌다.
        static ArcheryTargetHitEvent HitSlot(Fixture f, string shooter, int volley, int slot, int after)
        {
            var target = SlotOf(f, volley, slot);
            long hit = target.SpawnTick + after;
            f.System.Tick(target.SpawnTick, TickInterval);
            f.World.IngestRemoteShot(ShotThroughMoving(shooter, hit - 1, target, hit, 1.0f));
            f.System.Tick(hit, TickInterval);
            var last = LastHit(f);
            Assert.AreEqual(hit, last.hitTick, $"무리 {volley} 자리 {slot}을 못 맞혔다 — 종류 {target.KindId}, 먹힌 자리 {f.WaveState.ConsumedMask}, 끝 {target.LifetimeSeconds}");
            return last;
        }

        //  하늘로 쏜 화살. 과녁이 설 수 있는 거리를 한 틱에 지난다.
        static void MissAt(Fixture f, string shooter, long fireTick)
        {
            f.World.IngestRemoteShot(new ArcheryShot(shooter, fireTick, new Vector3(0f, 200f, 0f), new Vector3(0f, 0f, 5000f)));
            f.System.Tick(fireTick + 1, TickInterval);
        }

        static Fixture Pangpang(RangeScene scene, params string[] owners)
            => Build(StartTick, PangpangConfig(), owners, () => scene.Layout);

        [Test]
        public void 세_번_이어_맞히면_1점을_더_받고_라운드에_두_번까지다()
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Pangpang(scene, "user-a");
                f.Archer("a", "user-a");
                int expected = 0, bonuses = 0;
                //  첫 라운드 무리 0~5(사과맨 무리 2 포함)의 짝을 하나씩 두 번 — 모두 열두 번.
                for (int v = 0; v < 6; v++)
                {
                    for (int slot = 0; slot < 2; slot++)
                    {
                        var e = HitSlot(f, "a", v, slot, 3 + slot * 4);
                        Assert.AreEqual(v * 2 + slot + 1, e.streak);
                        expected += e.points + e.bonusPoints;
                        bonuses += e.bonusPoints;
                        Assert.AreEqual(e.streak == 3 || e.streak == 6 ? 1 : 0, e.bonusPoints);
                    }
                }
                Assert.AreEqual(2, bonuses);
                Assert.AreEqual(expected, f.ScoreOf("a"));
                Assert.AreEqual(1, HitSlot(f, "a", 6, 0, 3).streak, "라운드가 바뀌면 새로 센다");
            }
        }

        [Test]
        public void 빗나가면_연속이_끊긴다()
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Pangpang(scene, "user-a");
                f.Archer("a", "user-a");
                Assert.AreEqual(1, HitSlot(f, "a", 0, 0, 3).streak);
                Assert.AreEqual(2, HitSlot(f, "a", 0, 1, 7).streak);
                MissAt(f, "a", SlotOf(f, 0, 0).SpawnTick + 20);
                Assert.AreEqual(1, HitSlot(f, "a", 1, 0, 3).streak);
            }
        }

        [Test]
        public void 나중에_쏜_화살이_먼저_맞은_뒤_앞_화살이_빗나가면_나중_것만_남는다()
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Pangpang(scene, "user-a");
                f.Archer("a", "user-a");
                Assert.AreEqual(1, HitSlot(f, "a", 0, 0, 3).streak);
                long miss = SlotOf(f, 0, 0).SpawnTick + 4;
                //  느린 화살 — 다음 명중보다 늦게 과녁 거리를 지난다(초속 200 m, 약 16틱).
                f.World.IngestRemoteShot(new ArcheryShot("a", miss, new Vector3(0f, 200f, 0f), new Vector3(0f, 0f, 200f)));
                Assert.AreEqual(2, HitSlot(f, "a", 0, 1, 8).streak);
                for (long t = miss + 5; t < miss + 40; t++) { f.System.Tick(t, TickInterval); }
                Assert.AreEqual(2, HitSlot(f, "a", 1, 0, 3).streak, "빗나간 화살보다 나중에 쏜 명중은 살아 있어야 한다");
            }
        }

        [Test]
        public void 남이_먼저_가져간_과녁을_지나간_화살은_연속을_안_끊는다()
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Pangpang(scene, "user-a", "user-b");
                f.Archer("a", "user-a");
                f.Archer("b", "user-b");
                HitSlot(f, "a", 0, 0, 3);
                //  짝이 멀리 떨어진 무리를 고른다 — 가까우면 화살이 옆 짝을 맞힌다.
                int v = 1;
                while (Mathf.Abs(SlotOf(f, v, 0).Origin.x) < 5f) { v++; }
                Assert.Less(v, 6, "첫 라운드 안에 그런 무리가 있어야 한다");
                var target = SlotOf(f, v, 0);
                long hit = target.SpawnTick + 3;
                HitSlot(f, "b", v, 0, 3);
                //  b가 가져간 바로 다음 틱에 같은 자리를 지나 멀리 날아간다.
                f.World.IngestRemoteShot(ShotThroughMoving("a", hit, target, hit + 1, 1.0f));
                for (long t = hit + 1; t < hit + 80; t++) { f.System.Tick(t, TickInterval); }
                Assert.AreEqual(2, HitSlot(f, "a", v, 1, 90).streak);
            }
        }

        [Test]
        public void 금지물을_맞히면_연속이_끊긴다()
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Pangpang(scene, "user-a");
                f.Archer("a", "user-a").Add(new ArcheryAim());
                int volley = -1;
                for (int v = 0; v < 6 && volley < 0; v++)
                {
                    foreach (var t in f.TargetsOfWave(v)) { if (t.IsTrap && t.StaysOnHit == false) { volley = v; } }
                }
                Assert.GreaterOrEqual(volley, 0, "첫 라운드에 금지물이 없다 — 씨앗을 바꿀 것");
                Assert.AreEqual(1, HitSlot(f, "a", volley, 0, 3).streak);
                Assert.AreEqual(0, HitSlot(f, "a", volley, ArcheryCatapultGenerator.TrapSlot, 8).streak);
                Assert.AreEqual(1, HitSlot(f, "a", volley, 1, 13).streak);
            }
        }

        [Test]
        public void 사과맨의_몸을_맞히면_벌점이지만_계속_걷고_사과는_남이_가져갈_수_있다()
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Pangpang(scene, "user-a", "user-b");
                f.Archer("a", "user-a").Add(new ArcheryAim());
                f.Archer("b", "user-b").Add(new ArcheryAim());
                var body = HitSlot(f, "a", 2, 7, 10);
                Assert.AreEqual(-4, body.points);
                Assert.AreEqual(body.hitTick + 100, body.stunUntilTick);
                Assert.IsFalse(f.WaveState.IsConsumed(7));
                Assert.AreEqual(-4, HitSlot(f, "b", 2, 7, 20).points, "몸은 또 맞을 수 있다");

                var apple = HitSlot(f, "b", 2, 6, 30);
                Assert.AreEqual(5, apple.points);
                Assert.AreEqual(1, apple.streak);
                Assert.IsTrue(f.WaveState.IsConsumed(6));
                Assert.IsTrue(f.WaveState.IsConsumed(7), "사과가 먹히면 몸의 판정도 끝난다");
            }
        }

        [Test]
        public void 사과가_먹힌_뒤_몸에_닿은_화살은_벌점도_연속_끊김도_없다()
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Pangpang(scene, "user-a", "user-b");
                f.Archer("a", "user-a").Add(new ArcheryAim());
                f.Archer("b", "user-b").Add(new ArcheryAim());
                HitSlot(f, "a", 2, 0, 3);
                var body = SlotOf(f, 2, 7);
                long hit = HitSlot(f, "b", 2, 6, 10).hitTick;
                int before = f.HitEventCount();
                f.World.IngestRemoteShot(ShotThroughMoving("a", hit, body, hit + 1, 1.0f));
                for (long t = hit + 1; t < hit + 80; t++) { f.System.Tick(t, TickInterval); }
                Assert.AreEqual(before, f.HitEventCount());
                Assert.AreEqual(2, HitSlot(f, "a", 2, 1, 100).streak);
            }
        }

        [Test]
        public void 내가_먹은_사과_자리를_지난_내_다음_화살은_연속을_안_끊는다()
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Pangpang(scene, "user-a");
                f.Archer("a", "user-a").Add(new ArcheryAim());
                var apple = SlotOf(f, 2, 6);
                long hit = HitSlot(f, "a", 2, 6, 10).hitTick;
                f.World.IngestRemoteShot(ShotThroughMoving("a", hit, apple, hit + 1, 1.0f));
                for (long t = hit + 1; t < hit + 80; t++) { f.System.Tick(t, TickInterval); }
                Assert.AreEqual(2, HitSlot(f, "a", 2, 1, 100).streak);
            }
        }

        [Test]
        public void 끊긴_뒤에_도착한_먼저_쏜_화살은_연속을_다시_잇지_않는다()
        {
            var streaks = new ArcheryStreaks();
            streaks.Hit("a", 0, 80);
            streaks.Hit("a", 0, 90);
            streaks.Break("a", 110);
            Assert.AreEqual((1, 0), streaks.Hit("a", 0, 100));
            Assert.AreEqual((1, 0), streaks.Hit("a", 0, 130));
            Assert.AreEqual((2, 0), streaks.Hit("a", 0, 140));
            Assert.AreEqual((3, 1), streaks.Hit("a", 0, 150));
        }

        [TestCase(1.0f, 2.0f, 0)]    // 사과가 먼저 — 몸은 판정이 끝나 벌점이 없다
        [TestCase(2.0f, 1.0f, -4)]   // 몸이 먼저 — 벌점
        public void 같은_틱에_사과와_몸이_맞으면_먼저_닿은_쪽_순서대로다(float appleFrom, float bodyFrom, int bodyScore)
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Pangpang(scene, "user-a", "user-b");
                f.Archer("a", "user-a").Add(new ArcheryAim());
                f.Archer("b", "user-b").Add(new ArcheryAim());
                var apple = SlotOf(f, 2, 6);
                long hit = apple.SpawnTick + 10;
                f.World.IngestRemoteShot(ShotThroughMoving("a", hit - 1, SlotOf(f, 2, 7), hit, bodyFrom));
                f.World.IngestRemoteShot(ShotThroughMoving("b", hit - 1, apple, hit, appleFrom));
                f.System.Tick(hit, TickInterval);
                Assert.AreEqual(5, f.ScoreOf("b"));
                Assert.AreEqual(bodyScore, f.ScoreOf("a"));
            }
        }

        [Test]
        public void 황금_타임에는_일반_과녁이_두_배다()
        {
            var scene = new RangeScene(1, 12f);
            using (scene)
            {
                var f = Pangpang(scene, "user-a");
                f.Archer("a", "user-a");
                Assert.AreEqual(SlotOf(f, 14, 0).Points, HitSlot(f, "a", 14, 0, 3).points);
                Assert.AreEqual(SlotOf(f, 15, 0).Points * 2, HitSlot(f, "a", 15, 0, 3).points);
            }
        }
    }
}
