using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 닫힌 문에 끼었는지 매 틱 판정하고, 끼었으면 쓰러뜨린다(부활은 SkydiveDownedSystem).
    ///
    /// <para><see cref="SkydiveLaserSystem"/>과 같은 모양이지만 스윕이 필요 없다 — 문은 안 움직이는
    /// 판정(위치 겹침)만 보면 된다. 레이저는 빔이 지나가는 순간을 놓치지 않으려 이전 틱 위치까지
    /// 스윕하지만, 문은 매 틱 "지금 겹치는가"만 물어도 충분하다(닫힌 문은 몇 틱 동안 계속 닫혀
    /// 있어서 한 틱을 놓칠 일이 없다).</para>
    /// </summary>
    public class SkydiveDoorSystem : GameFramework.Runner.ITickSystem
    {
        private readonly GameFramework.World.EntityRegistry entityRegistry;
        private readonly DoorField doorField;
        private readonly SkydiveConfig config;
        private readonly CheckpointField checkpoints;
        private readonly GameFramework.World.IEventSink eventSink;
        private readonly SavePadField savePads;   // 비어 있으면 옛 자동 체크포인트

        private readonly List<GameFramework.World.Entity> divers = new List<GameFramework.World.Entity>();

        public SkydiveDoorSystem(GameFramework.World.EntityRegistry entityRegistry,
                                 DoorField doorField,
                                 SkydiveConfig config,
                                 CheckpointField checkpoints,
                                 GameFramework.World.IEventSink eventSink,
                                 SavePadField savePads = null)
        {
            this.entityRegistry = entityRegistry;
            this.doorField = doorField;
            this.config = config;
            this.checkpoints = checkpoints;
            this.eventSink = eventSink;
            this.savePads = savePads;
        }

        public void Tick(long tick, float deltaTime)
        {
            CollectDivers();
            IReadOnlyList<DoorVolume> doors = doorField.All;
            for (int i = 0; i < divers.Count; i++)
            {
                GameFramework.World.Entity diver = divers[i];
                if (SkydiveDown.IsDowned(diver))
                {
                    continue;
                }
                Vector3 p = GameFramework.World.EntityMotionExtensions.GetPosition(diver);
                //  이동이 쓰는 캡슐과 같은 규격이어야 한다 — 축을 반지름만큼 안으로 당긴다.
                var bottom = new System.Numerics.Vector3(p.x, p.y + config.BodyRadius, p.z);
                var top = new System.Numerics.Vector3(p.x, p.y + config.BodyHeight - config.BodyRadius, p.z);

                for (int d = 0; d < doors.Count; d++)
                {
                    if (DoorGeometry.Crushes(doors[d].ToDoor(), tick, bottom, top, config.BodyRadius))
                    {
                        SkydiveDown.Begin(diver, SkydiveRespawnCause.Door, tick, deltaTime, config);
                        break;
                    }
                }
            }
        }

        //  걸러내는 기준은 SkydiveLaserSystem.CollectDivers와 같아야 한다 — 판정 대상 집합이
        //  어긋나면 안 된다.
        private void CollectDivers()
        {
            divers.Clear();
            foreach (GameFramework.World.Entity entity in entityRegistry.All)
            {
                if (entity.Get<EntityKind>()?.Kind != EntityType.Character)
                {
                    continue;
                }
                if (entity.Has<GameFramework.World.Simulated>() == false)
                {
                    continue;
                }
                //  결승한 몸은 되돌리지 않는다 — 잡힘은 End 전에 정해져, 같은 틱에 빔·문에 닿아도 이미 이긴 사람이다(SkydiveRetry와 같은 기준).
                if (entity.Get<FinishState>()?.Finished ?? false)
                {
                    continue;
                }
                divers.Add(entity);
            }
        }
    }
}
