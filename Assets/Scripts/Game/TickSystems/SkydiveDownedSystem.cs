using System.Collections.Generic;

namespace LOP
{
    /// <summary>
    /// 쓰러진 몸이 끝 틱에 닿으면 마지막으로 지난 선반(또는 저장 발판)으로 되돌린다.
    /// 착지·문·레이저는 죽음을 "쓰러짐"으로만 만들고, 실제 부활은 여기서만 한다.
    /// </summary>
    public class SkydiveDownedSystem : GameFramework.Runner.ITickSystem
    {
        private readonly GameFramework.World.EntityRegistry entityRegistry;
        private readonly SkydiveConfig config;
        private readonly CheckpointField checkpoints;
        private readonly GameFramework.World.IEventSink eventSink;
        private readonly SavePadField savePads;   // 비어 있으면 옛 자동 체크포인트

        //  부활 순번(흩뿌림용)은 원인별·선반별로 센다 — 원인끼리 섞으면 위험마다 다르게 퍼지던 옛 동작이 바뀐다.
        private readonly Dictionary<(SkydiveRespawnCause, float), int> respawnCounts =
            new Dictionary<(SkydiveRespawnCause, float), int>();
        private readonly List<GameFramework.World.Entity> due = new List<GameFramework.World.Entity>();

        public SkydiveDownedSystem(GameFramework.World.EntityRegistry entityRegistry,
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
            due.Clear();
            foreach (GameFramework.World.Entity entity in entityRegistry.All)
            {
                SkydiveDowned downed = entity.Get<SkydiveDowned>();
                if (downed != null && tick >= downed.EndTick)
                {
                    due.Add(entity);
                }
            }

            for (int i = 0; i < due.Count; i++)
            {
                Respawn(due[i], due[i].Get<SkydiveDowned>());
            }
        }

        private void Respawn(GameFramework.World.Entity diver, SkydiveDowned downed)
        {
            //  맵이 이 시스템보다 늦게 뜬다 — 생성 때 복사하지 말고 지금 읽는다.
            //  표식을 먼저 뗀다 — 부활이 던져도 매 틱 같은 몸에서 다시 던지며 판이 멈추지 않게.
            SkydiveRespawnCause cause = downed.Cause;
            float deathY = downed.DeathY;
            diver.Remove<SkydiveDowned>();
            int padId = diver.Get<SkydiveSave>()?.PadId ?? SkydiveSave.None;
            var shelfYs = checkpoints.ShelfYs;
            float spawnY = checkpoints.SpawnY;
            var respawnPoints = checkpoints.RespawnPoints;
            float shelfY = SkydiveCheckpoints.LastPassedShelfY(deathY, shelfYs, spawnY);
            var key = (cause, shelfY);
            respawnCounts.TryGetValue(key, out int order);
            SkydiveRespawn.To(diver, deathY, config, shelfYs, spawnY, respawnPoints, ref order, savePads);
            respawnCounts[key] = order;
            eventSink.Emit(new GameFramework.World.WorldEvent[] { new SkydiveRespawnEvent(diver.Id, cause, padId) });
        }
    }
}
