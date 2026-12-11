using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 세게 착지한 사람을 마지막으로 지난 선반으로 되돌린다.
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

        //  선반별 부활 순번 — 레이저·문과 공유하지 않는다(SkydiveRespawn 주석 참고).
        private readonly Dictionary<float, int> respawnCounts = new Dictionary<float, int>();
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
                if (SkydiveLanding.IsLethal(diver, config) == false)
                {
                    continue;
                }
                Respawn(diver, GameFramework.World.EntityMotionExtensions.GetPosition(diver).y);
            }
        }

        private void Respawn(GameFramework.World.Entity diver, float deathY)
        {
            //  맵이 이 시스템보다 늦게 뜬다 — 생성 때 복사하지 말고 지금 읽는다.
            int padId = diver.Get<SkydiveSave>()?.PadId ?? SkydiveSave.None;
            var shelfYs = checkpoints.ShelfYs;
            float spawnY = checkpoints.SpawnY;
            var respawnPoints = checkpoints.RespawnPoints;
            float shelfY = SkydiveCheckpoints.LastPassedShelfY(deathY, shelfYs, spawnY);
            respawnCounts.TryGetValue(shelfY, out int order);
            SkydiveRespawn.To(diver, deathY, config, shelfYs, spawnY, respawnPoints, ref order, savePads);
            respawnCounts[shelfY] = order;
            eventSink.Emit(new GameFramework.World.WorldEvent[] { new SkydiveRespawnEvent(diver.Id, SkydiveRespawnCause.Landing, padId) });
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
