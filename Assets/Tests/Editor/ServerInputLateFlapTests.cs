using GameFramework.World;
using NUnit.Framework;

namespace LOP.Tests
{
    /// <summary>서버 입력 확정이 늦게 온 날갯짓을 살리는 길에 이어져 있나(spec 2026-12-14). 결론 규칙 자체는 Shared 시험이 지킨다.</summary>
    public class ServerInputLateFlapTests
    {
        private EntityRegistry registry;
        private InputBufferSystem inputs;
        private LateOneShotSystem late;
        private ServerInputSystem serverInput;
        private InputBuffer buffer;

        [SetUp]
        public void SetUp()
        {
            registry = new EntityRegistry();
            inputs = new InputBufferSystem();
            late = new LateOneShotSystem();
            serverInput = new ServerInputSystem(registry, inputs, late);

            var bird = new Entity("bird-1");
            buffer = new InputBuffer { LateOneShotWindow = 10 };
            bird.Add(buffer);
            var readiness = new OneShotReadiness();
            for (long t = 60; t < 124; t++) readiness.Record(t, true, true);
            bird.Add(readiness);
            registry.Add(bird);
        }

        [Test]
        public void 이번_틱_커맨드가_유실된_틱에도_늦은_날갯짓을_살린다()
        {
            late.Note(buffer, 97, jump: true, dash: false, serverTick: 100);

            serverInput.Tick(100, 0.02f);

            Assert.IsNotNull(buffer.Current);
            Assert.IsTrue(buffer.Current.Jump);
            Assert.AreEqual(1, buffer.Flaps.Counts[(int)OneShotOutcome.Rescued]);
        }

        [Test]
        public void 이번_틱_커맨드가_있어도_늦은_날갯짓을_살린다()
        {
            inputs.Enqueue(buffer, 100, new InputCommand { SequenceNumber = 10, Horizontal = 1f });
            late.Note(buffer, 97, jump: true, dash: false, serverTick: 100);

            serverInput.Tick(100, 0.02f);

            Assert.IsTrue(buffer.Current.Jump);
            Assert.AreEqual(1f, buffer.Current.Horizontal);
        }

        [Test]
        public void 끈_버퍼는_늦은_날갯짓을_안_살린다()
        {
            buffer.LateOneShotWindow = 0;
            late.Note(buffer, 97, jump: true, dash: false, serverTick: 100);

            serverInput.Tick(100, 0.02f);

            Assert.IsFalse(buffer.Current.Jump);
        }
    }
}
