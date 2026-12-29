using System.Collections.Generic;

namespace LOP
{
    /// <summary>
    /// 넉백 상태 방송(서버 End 페이즈, 맨 마지막). 판본이 바뀌면 모든 세션에 한 번씩,
    /// 새로 붙은 세션에도 한 번 보낸다. MountedArcheryStateBroadcastSystem과 같은 모양이다.
    /// </summary>
    public sealed class KnockbackStateBroadcastSystem : GameFramework.Runner.ITickSystem
    {
        private readonly KnockbackMatchState state;
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly GameFramework.ISessionManager sessionManager;
        private readonly HashSet<string> receivedSessionIds = new HashSet<string>();
        private readonly GameFramework.World.IEventSink eventSink;
        private readonly List<GameFramework.World.WorldEvent> pickups = new List<GameFramework.World.WorldEvent>();
        private int sentVersion;

        public KnockbackStateBroadcastSystem(KnockbackMatchState state, GameFramework.World.EntityRegistry registry,
                                             GameFramework.ISessionManager sessionManager, GameFramework.World.IEventSink eventSink)
        {
            this.eventSink = eventSink;
            this.state = state;
            this.registry = registry;
            this.sessionManager = sessionManager;
        }

        public void Tick(long tick, float deltaTime)
        {
            //  이번 틱에 누가 주웠다·깼다 — 연출용 사건(사실은 아래 상태가 싣는다).
            if (state.PendingPickups.Count > 0)
            {
                pickups.Clear();
                state.DrainPickups(pickups);
                eventSink.Emit(pickups);
            }

            if (state.Version == 0)
            {
                return;
            }
            if (state.Version != sentVersion)
            {
                sentVersion = state.Version;
                receivedSessionIds.Clear();
            }

            KnockbackStateToC message = null;
            foreach (var session in sessionManager.GetAllSessions())
            {
                if (session.isConnected == false)
                {
                    receivedSessionIds.Remove(session.sessionId);
                    continue;
                }
                if (receivedSessionIds.Contains(session.sessionId))
                {
                    continue;
                }
                message ??= ToWire(state, registry);
                session.Send(message);
                receivedSessionIds.Add(session.sessionId);
            }
        }

        public static KnockbackStateToC ToWire(KnockbackMatchState state, GameFramework.World.EntityRegistry registry)
        {
            var message = new KnockbackStateToC { Version = state.Version, TeamCount = state.TeamCount };
            foreach (var id in state.Players)
            {
                int damage = 0;
                if (registry.TryGet(id, out var entity))
                {
                    damage = entity.Get<KnockbackBody>()?.DamagePercent ?? 0;
                }
                message.Players.Add(new KnockbackPlayerWire
                {
                    EntityId = id,
                    EliminatedTick = state.EliminatedTick.TryGetValue(id, out var t) ? t : -1,
                    DamagePercent = damage,
                    Team = state.Team.TryGetValue(id, out var team) ? team : 0,
                    KoBy = state.KoBy.TryGetValue(id, out var koBy) ? koBy : string.Empty,
                    KoChain = state.KoChain.Contains(id),
                    LimitOut = state.LimitOut.Contains(id),
                });
            }
            foreach (var s in state.ZoneStages)
            {
                message.ZoneStages.Add(new MountedZoneStageWire
                {
                    Index = s.index,
                    RevealTick = s.revealTick,
                    ShrinkStartTick = s.shrinkStartTick,
                    ShrinkEndTick = s.shrinkEndTick,
                    FromX = s.fromCenter.x,
                    FromZ = s.fromCenter.y,
                    FromRadius = s.fromRadius,
                    ToX = s.toCenter.x,
                    ToZ = s.toCenter.y,
                    ToRadius = s.toRadius,
                    DamagePerSecond = s.damagePerSecond,
                });
            }
            if (state.Crate.HasValue)
            {
                var crate = state.Crate.Value;
                message.Crate = new KnockbackCrateWire { Id = crate.Id, LandTick = crate.LandTick, X = crate.Position.x, Z = crate.Position.y };
            }
            foreach (var pair in state.Cracks)
            {
                message.Cracks.Add(new KnockbackCrackWire { Tile = pair.Key, Cracks = pair.Value.cracks, CollapseTick = pair.Value.collapseTick });
            }
            foreach (var capsule in state.Capsules)
            {
                //  안 깨져도 사라지는 틱을 깨진 틱으로 싣는다 — ExpireTick을 모르는 옛 앱도 같은 틱에 치운다.
                long goneTick = System.Math.Min(capsule.BrokenTick, capsule.ExpireTick);
                message.Capsules.Add(new KnockbackCapsuleWire
                {
                    Id = capsule.Id,
                    X = capsule.Position.x,
                    Z = capsule.Position.y,
                    SpawnTick = capsule.SpawnTick,
                    BrokenTick = goneTick == KnockbackCapsules.Unbroken ? -1 : goneTick,
                    ExpireTick = capsule.ExpireTick == KnockbackCapsules.Unbroken ? 0 : capsule.ExpireTick,
                });
            }
            foreach (var item in state.Items)
            {
                message.Items.Add(new KnockbackItemWire
                {
                    Id = item.Id,
                    Kind = (int)item.Kind,
                    X = item.Position.x,
                    Z = item.Position.y,
                    DropTick = item.DropTick,
                    ExpireTick = item.ExpireTick,
                });
            }
            return message;
        }
    }
}
