using UnityEngine;

namespace LOP
{
    /// <summary>
    /// 탈락 판정(서버 End 페이즈). 바닥 칸이 없는 곳에서 몸이 낙하 깊이보다 내려가거나,
    /// 위험도가 한계에 닿으면 탈락시키고 몸을 치운다.
    /// </summary>
    public class KnockbackFallSystem : GameFramework.Runner.ITickSystem
    {
        private readonly KnockbackMatchState state;
        private readonly GameFramework.World.EntityRegistry registry;
        private readonly GameFramework.World.IWorld world;
        private readonly KnockbackConfig config;
        private readonly System.Action<string> despawn;

        public KnockbackFallSystem(KnockbackMatchState state, GameFramework.World.EntityRegistry registry,
                                   GameFramework.World.IWorld world, KnockbackConfig config, System.Action<string> despawn)
        {
            this.state = state;
            this.registry = registry;
            this.world = world;
            this.config = config;
            this.despawn = despawn;
        }

        public void Tick(long tick, float deltaTime)
        {
            state.LastTick = tick;
            if (tick < world.GameplayStartTick)
            {
                return;
            }
            //  승부가 난 뒤 판이 닫히기까지 몇 초 — 이긴 사람이 그사이 한계로 터지지 않게 한다.
            //  둘이 같은 틱에 닿으면 둘 다 탈락해야 하니 틱을 시작할 때 한 번만 본다.
            bool decided = state.TeamDecided || state.AliveCount() <= 1;
            foreach (var id in state.Players)
            {
                if (state.EliminatedTick.ContainsKey(id))
                {
                    continue;
                }
                //  몸이 레지스트리에서 사라졌다(접속이 끊겨 치워짐 등) — 떨어진 것과 같게 그 틱에 탈락으로 센다.
                if (!registry.TryGet(id, out var entity))
                {
                    state.Eliminate(id, tick);
                    Debug.Log($"[Knockback] body missing {id} tick {tick}");
                    continue;
                }
                bool fell = entity.Get<GameFramework.World.Transform>().Position.Y < -config.FallDepth;
                if (fell == false && (decided || ReachedLimit(entity) == false))
                {
                    continue;
                }

                if (fell == false)
                {
                    state.LimitOut.Add(id);
                }
                state.Eliminate(id, tick);
                Debug.Log($"[Knockback] {(fell ? "fell" : "danger limit")} {id} tick {tick}");
                despawn(id);
            }
        }

        //  이미 판 밖에서 떨어지는 중이면 낙하로 끝나게 둔다 — 발밑에 튀어나올 바닥이 없다.
        private bool ReachedLimit(GameFramework.World.Entity entity)
        {
            var body = entity.Get<KnockbackBody>();
            return body != null && KnockbackRules.AtDangerLimit(body.DamagePercent, config)
                && entity.Get<GameFramework.World.GroundState>()?.IsGrounded != false;
        }
    }
}
