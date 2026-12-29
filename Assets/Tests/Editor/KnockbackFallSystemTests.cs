using System.Collections.Generic;
using NUnit.Framework;

namespace LOP.Tests
{
    public class KnockbackFallSystemTests
    {
        static readonly KnockbackConfig C = new KnockbackConfig(120f, 6f, 10f, 12f, 2f, 0.5f, 5f, 11f, 30f, 18f, 0.3f, 0.55f, 3, 0.95f, 0.26f, 1.2f, 1, 6f, 0.5f, 0.5f, 0.3f, 0.1f, 0.2f, 0.8f, 5f, new System.Collections.Generic.List<MountedArcheryZoneStageConfig>());

        GameFramework.World.EntityRegistry registry;
        KnockbackMatchState state;
        List<string> despawned;
        KnockbackFallSystem system;
        StubWorld world;

        class StubWorld : GameFramework.World.WorldBase
        {
            public StubWorld(GameFramework.World.EntityRegistry registry)
                : base(registry, new GameFramework.World.WorldEventBuffer()) { }
        }

        [SetUp]
        public void SetUp()
        {
            registry = new GameFramework.World.EntityRegistry();
            state = new KnockbackMatchState();
            despawned = new List<string>();
            world = new StubWorld(registry) { GameplayStartTick = 0 };
            system = new KnockbackFallSystem(state, registry, world, C, despawned.Add);
            var e = new GameFramework.World.Entity("1");
            e.Add(new GameFramework.World.Transform());
            registry.Add(e);
            state.Players.Add("1");
        }

        void SetY(float y) =>
            registry.Get("1").Get<GameFramework.World.Transform>().Position = new System.Numerics.Vector3(0, y, 0);

        [Test]
        public void 깊이보다_내려가면_탈락하고_사라진다()
        {
            SetY(-5.1f);
            system.Tick(42, 0.02f);
            Assert.AreEqual(42L, state.EliminatedTick["1"]);
            Assert.AreEqual(1, despawned.Count);
            Assert.AreEqual(42L, state.LastTick);
        }

        [Test]
        public void 깊이_위면_그대로()
        {
            SetY(-4.9f);
            system.Tick(42, 0.02f);
            Assert.IsFalse(state.EliminatedTick.ContainsKey("1"));
            Assert.AreEqual(0, despawned.Count);
        }

        [Test]
        public void 같은_몸은_한_번만()
        {
            SetY(-6f);
            system.Tick(42, 0.02f);
            system.Tick(43, 0.02f);
            Assert.AreEqual(1, despawned.Count);
            Assert.AreEqual(1, state.Eliminations.Count);
        }

        [Test]
        public void 몸이_없어진_사람은_탈락으로_센다()
        {
            state.Players.Add("2");   // 레지스트리에 없는 사람
            system.Tick(42, 0.02f);
            Assert.AreEqual(42L, state.EliminatedTick["2"]);
            Assert.IsFalse(state.EliminatedTick.ContainsKey("1"));

            system.Tick(43, 0.02f);
            Assert.AreEqual(1, state.Eliminations.Count);
        }

        [Test]
        public void 출발_전에는_떨어져도_탈락하지_않는다()
        {
            world.GameplayStartTick = 100;
            SetY(-6f);
            system.Tick(50, 0.02f);
            Assert.IsFalse(state.EliminatedTick.ContainsKey("1"));
            Assert.AreEqual(0, despawned.Count);
            Assert.AreEqual(50L, state.LastTick);

            system.Tick(100, 0.02f);
            Assert.AreEqual(1, despawned.Count);
        }

        static KnockbackConfig WithLimit(int limit) => new KnockbackConfig(120f, 6f, 10f, 12f, 2f, 0.5f, 5f, 11f, 30f, 18f, 0.3f, 0.55f, 3, 0.95f, 0.26f, 1.2f, 1, 6f, 0.5f, 0.5f, 0.3f, 0.1f, 0.2f, 0.8f, 5f, new List<MountedArcheryZoneStageConfig>(), dangerLimit: limit);

        KnockbackBody DangerBody(int percent, int limit)
        {
            system = new KnockbackFallSystem(state, registry, world, WithLimit(limit), despawned.Add);
            var body = new KnockbackBody { DamagePercent = percent };
            registry.Get("1").Add(body);
            AddRival("2");
            return body;
        }

        [Test]
        public void 위험도가_한계에_닿으면_바닥_위에서도_탈락한다()
        {
            var body = DangerBody(299, 300);
            system.Tick(42, 0.02f);
            Assert.AreEqual(0, despawned.Count);

            body.DamagePercent = 300;
            system.Tick(43, 0.02f);
            Assert.AreEqual(43L, state.EliminatedTick["1"]);
            Assert.IsTrue(state.LimitOut.Contains("1"));
            Assert.AreEqual(1, despawned.Count);
        }

        KnockbackBody AddRival(string id)
        {
            var e = new GameFramework.World.Entity(id);
            e.Add(new GameFramework.World.Transform());
            var body = new KnockbackBody();
            e.Add(body);
            registry.Add(e);
            state.Players.Add(id);
            return body;
        }

        [Test]
        public void 승부가_난_뒤에는_이긴_사람이_한계로_탈락하지_않는다()
        {
            DangerBody(320, 300);
            state.Eliminate("2", 41);
            system.Tick(42, 0.02f);
            Assert.IsFalse(state.EliminatedTick.ContainsKey("1"));
        }

        [Test]
        public void 팀전도_승부가_난_뒤에는_한계로_탈락하지_않는다()
        {
            DangerBody(320, 300);
            AddRival("3");
            state.TeamCount = 2;
            state.Team["1"] = 1; state.Team["3"] = 1; state.Team["2"] = 2;
            state.Eliminate("2", 41);
            Assert.IsTrue(state.TeamDecided);
            system.Tick(42, 0.02f);
            Assert.IsFalse(state.EliminatedTick.ContainsKey("1"));
        }

        [Test]
        public void 마지막_둘이_같은_틱에_한계에_닿으면_둘_다_탈락한다()
        {
            DangerBody(300, 300);
            registry.Get("2").Get<KnockbackBody>().DamagePercent = 300;
            system.Tick(42, 0.02f);
            Assert.AreEqual(42L, state.EliminatedTick["1"]);
            Assert.AreEqual(42L, state.EliminatedTick["2"]);
        }

        [Test]
        public void 한계가_0이면_위험도로는_탈락하지_않는다()
        {
            DangerBody(999, 0);
            system.Tick(42, 0.02f);
            Assert.AreEqual(0, despawned.Count);
        }

        [Test]
        public void 이미_떨어지는_중이면_한계가_아니라_낙하로_탈락한다()
        {
            DangerBody(320, 300);
            registry.Get("1").Add(new GameFramework.World.GroundState { IsGrounded = false });
            SetY(-2f);
            system.Tick(42, 0.02f);
            Assert.AreEqual(0, despawned.Count);

            SetY(-6f);
            system.Tick(43, 0.02f);
            Assert.AreEqual(1, despawned.Count);
            Assert.IsFalse(state.LimitOut.Contains("1"));
        }
    }
}
