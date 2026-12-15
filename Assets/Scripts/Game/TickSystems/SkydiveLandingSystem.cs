using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 세게 착지한 사람을 쓰러뜨린다(부활은 SkydiveDownedSystem).
    ///
    /// <para>충격 속도는 <see cref="LandingImpact"/>가 이미 들고 있다 — 이동이 끝나면 그 값을
    /// 다시 구할 수 없어서 공유 이동 단계가 남겨 둔 것이다(<see cref="SkydiveDoorSystem"/>은
    /// 틱과 위치로 다시 계산할 수 있어 나를 것이 없었다).</para>
    /// </summary>
    public class SkydiveLandingSystem : GameFramework.Runner.ITickSystem
    {
        private readonly GameFramework.World.EntityRegistry entityRegistry;
        private readonly SkydiveConfig config;
        private readonly CheckpointField checkpoints;
        private readonly GameFramework.World.IEventSink eventSink;
        private readonly SavePadField savePads;   // 비어 있으면 옛 자동 체크포인트

        private readonly List<GameFramework.World.Entity> divers = new List<GameFramework.World.Entity>();

        public SkydiveLandingSystem(GameFramework.World.EntityRegistry entityRegistry,
                                    SkydiveConfig config,
                                    CheckpointField checkpoints,
                                    GameFramework.World.IEventSink eventSink,
                                    SavePadField savePads = null)
        {
            this.entityRegistry = entityRegistry;
            this.config = config;
            this.checkpoints = checkpoints;
            this.eventSink = eventSink;
            this.savePads = savePads;
        }

        public void Tick(long tick, float deltaTime)
        {
            CollectDivers();
            for (int i = 0; i < divers.Count; i++)
            {
                GameFramework.World.Entity diver = divers[i];
                if (SkydiveDown.IsDowned(diver))
                {
                    continue;
                }
                if (SkydiveLanding.IsLethal(diver, config) == false)
                {
                    continue;
                }
                SkydiveDown.Begin(diver, SkydiveRespawnCause.Landing, tick, deltaTime, config);
            }
        }

        //  걸러내는 기준은 SkydiveDoorSystem.CollectDivers와 같아야 한다 — 판정 대상 집합이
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
