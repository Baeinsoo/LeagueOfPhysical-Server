using System.Collections.Generic;

namespace LOP.Tests
{
    /// <summary>내보낸 사건을 모아 두는 시험용 싱크.</summary>
    public sealed class RecordingEventSink : GameFramework.World.IEventSink
    {
        public readonly List<GameFramework.World.WorldEvent> Events = new List<GameFramework.World.WorldEvent>();

        public void Emit(IReadOnlyList<GameFramework.World.WorldEvent> events)
        {
            Events.AddRange(events);
        }
    }
}
