using System;
using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>두뇌가 보는 다른 몸 하나(서 있고 살아 있는 몸만 들어온다). 좌표는 바닥 평면(x, z).</summary>
    public readonly struct KnockbackBotBody
    {
        public readonly string Id;
        public readonly Vector2 Position;
        public readonly Vector2 Velocity;

        public KnockbackBotBody(string id, Vector2 position, Vector2 velocity)
        {
            Id = id;
            Position = position;
            Velocity = velocity;
        }
    }

    /// <summary>두뇌가 보는 날아가는 탄 하나.</summary>
    public readonly struct KnockbackBotShot
    {
        public readonly string ShooterId;
        public readonly long FireTick;
        public readonly Vector2 Origin;
        public readonly Vector2 Direction;

        public KnockbackBotShot(string shooterId, long fireTick, Vector2 origin, Vector2 direction)
        {
            ShooterId = shooterId;
            FireTick = fireTick;
            Origin = origin;
            Direction = direction;
        }
    }

    /// <summary>두뇌가 한 틱에 보는 모든 것. 월드를 직접 만지지 않고 이 값만 보므로 두뇌는 순수하다.</summary>
    public struct KnockbackBotView
    {
        public string SelfId;
        public long Tick;
        public float TickInterval;
        public bool Started;
        public Vector2 Position;
        public Vector2 Velocity;
        public IReadOnlyList<KnockbackBotBody> Enemies;
        public IReadOnlyList<KnockbackBotShot> Shots;
        public (Vector2 center, float radius) Zone;
        public (Vector2 center, float radius) NextZone;
        public KnockbackConfig Config;
        public int Ammo;
        public long CooldownEndTick;
        public long KnockbackEndTick;
        public bool Falling;
        public KnockbackSkill Skill;
        //  떨어진(주울 수 있는) 상자 자리. 없거나 아직 떨어지기 전이면 null.
        public Vector2? CratePosition;
        //  내가 선 칸이 곧 무너질 예정(깜박이는 중)이면 그 칸의 가운데. 아니면 null.
        public Vector2? WarningTileCenter;
        //  내 탄이 실제로 가는 거리(사거리 스탯 포함). 0이면 설정 사거리.
        public float ShotRange;
        public int SuperGauge;
        //  살아 있는 캡슐 자리(아이템 맵만).
        public IReadOnlyList<Vector2> Capsules;
        //  내가 지금 주울 수 있는 떨어진 아이템 자리(최대 스탯·찬 스킬 칸 때문에 못 받는 것은 뺀다).
        public IReadOnlyList<Vector2> TakeableItems;
    }

    /// <summary>
    /// 넉백 시험용 봇의 머리. 실력은 봇마다 무작위(반응·앞질러 겨눔·조준 오차·피하기·거리·발사 간격)로 달라
    /// 판이 한 가지 패턴으로 굳지 않는다. 우선순위: 날아오는 탄 피하기 → 바닥이 줄어드는 가장자리에서 중심으로 → 적과 거리 유지·옆걸음.
    /// </summary>
    public sealed class KnockbackBotBrain
    {
        const float EdgeMargin = 3.5f;
        const float DodgeWindowSeconds = 0.8f;
        const float DodgeDistance = 1.3f;
        //  이 안의 상자만 집으러 간다.
        const float CrateChaseDistance = 6f;
        //  적이 사거리 밖일 때 이 안의 캡슐을 쏜다 / 이 안의 줍을 수 있는 아이템으로 간다 / 이 안에 적이 있으면 필살기.
        const float CapsuleShootDistance = 7f;
        const float ItemChaseDistance = 8f;
        const float SuperUseDistance = 2.8f;

        readonly System.Random rng;
        readonly float reactionSeconds;
        readonly float lead;
        readonly float aimError;
        readonly float dodgeSkill;
        readonly float preferredDistance;
        readonly float fireIntervalSeconds;

        long nextFireTick = long.MinValue;
        long nextStrafeFlipTick = long.MinValue;
        float strafeSign;

        string targetId;
        long nextRetargetTick = long.MinValue;

        /// <summary>지금 붙잡고 있는 적(없으면 null). 시험이 목표 유지를 확인하는 데 쓴다.</summary>
        public string TargetId => targetId;

        public KnockbackBotBrain(System.Random rng)
        {
            this.rng = rng;
            reactionSeconds = Range(0.12f, 0.32f);
            lead = Range(0.35f, 0.9f);
            aimError = Range(0.05f, 0.14f);
            dodgeSkill = Range(0.5f, 1.0f);
            preferredDistance = Range(6f, 8.5f);
            fireIntervalSeconds = Range(0.7f, 1.3f);
            strafeSign = rng.NextDouble() < 0.5 ? -1f : 1f;
        }

        float Range(float min, float max) => min + (float)rng.NextDouble() * (max - min);

        public InputCommand Think(KnockbackBotView view)
        {
            var command = new InputCommand { ViewTick = view.Tick };
            if (view.Started == false)
            {
                return command;
            }

            var target = HoldTarget(view, out float distance);

            //  하나만 고르지 않고 섞는다 — 갈림길마다 틱 단위로 갈아타면 몸이 떨린다.
            Vector2 move = Dodge(view) + Inward(view) + LeaveWarningTile(view);
            if ((CrateGoal(view) ?? ItemGoal(view)) is Vector2 pickup)
            {
                //  피하기·가장자리보다 약하고 적과의 거리 유지보다 앞선다.
                move += (pickup - view.Position).normalized * 1.2f;
            }
            else if (target.HasValue)
            {
                move += KeepDistance(view, target.Value, distance);
            }

            if (move.sqrMagnitude > 1f)
            {
                move.Normalize();
            }
            command.Horizontal = move.x;
            command.Vertical = move.y;

            float range = view.ShotRange > 0f ? view.ShotRange : view.Config.ShotRange;
            if (target.HasValue && distance <= range)
            {
                TryFire(view, target.Value, distance, command);
            }
            else if (NearestCapsule(view, Mathf.Min(CapsuleShootDistance, range)) is Vector2 capsule)
            {
                //  쏠 적이 없으면 가까운 캡슐을 깨서 아이템을 노린다.
                FireAt(view, capsule, command);
            }

            if (WantsSuper(view))
            {
                command.Super = true;
            }
            return command;
        }

        static bool WantsSuper(KnockbackBotView view)
        {
            if (view.SuperGauge < KnockbackLoadout.MaxSuperGauge || view.Falling || view.Tick < view.KnockbackEndTick || view.Enemies == null)
            {
                return false;
            }
            foreach (var enemy in view.Enemies)
            {
                if (enemy.Id != view.SelfId && Vector2.Distance(enemy.Position, view.Position) <= SuperUseDistance)
                {
                    return true;
                }
            }
            return false;
        }

        static Vector2? NearestCapsule(KnockbackBotView view, float within)
            => Nearest(view.Capsules, view.Position, within);

        static Vector2? ItemGoal(KnockbackBotView view)
            => view.Tick < view.KnockbackEndTick ? null : Nearest(view.TakeableItems, view.Position, ItemChaseDistance);

        static Vector2? Nearest(IReadOnlyList<Vector2> points, Vector2 from, float within)
        {
            if (points == null) return null;
            Vector2? best = null;
            float bestDistance = within;
            foreach (var point in points)
            {
                float d = Vector2.Distance(point, from);
                if (d <= bestDistance)
                {
                    bestDistance = d;
                    best = point;
                }
            }
            return best;
        }

        //  집으러 갈 상자 자리. 날려지는 중이거나 이미 폭탄을 들었거나 너무 멀면 null.
        static Vector2? CrateGoal(KnockbackBotView view)
        {
            if (view.CratePosition.HasValue == false || view.Skill != KnockbackSkill.None || view.Tick < view.KnockbackEndTick)
            {
                return null;
            }
            return Vector2.Distance(view.CratePosition.Value, view.Position) <= CrateChaseDistance ? view.CratePosition : null;
        }

        // 목표는 0.6~1.2초마다, 또는 목표가 사라졌을 때만 가장 가까운 적으로 바꾼다.
        KnockbackBotBody? HoldTarget(KnockbackBotView view, out float distance)
        {
            distance = float.MaxValue;
            if (view.Enemies == null) return null;

            KnockbackBotBody? held = null;
            KnockbackBotBody? nearest = null;
            float nearestDistance = float.MaxValue;
            foreach (var enemy in view.Enemies)
            {
                if (enemy.Id == view.SelfId) continue;
                if (enemy.Id == targetId) held = enemy;
                float d = Vector2.Distance(enemy.Position, view.Position);
                if (d < nearestDistance)
                {
                    nearestDistance = d;
                    nearest = enemy;
                }
            }

            if (held.HasValue == false || view.Tick >= nextRetargetTick)
            {
                held = nearest;
                targetId = nearest?.Id;
                nextRetargetTick = view.Tick + Mathf.RoundToInt(Range(0.6f, 1.2f) / view.TickInterval);
            }
            if (held.HasValue) distance = Vector2.Distance(held.Value.Position, view.Position);
            return held;
        }

        // 날아오는 탄마다 진행 방향에 수직으로, 탄이 지나갈 쪽의 반대로 비킨다. 아슬아슬할수록 세게.
        Vector2 Dodge(KnockbackBotView view)
        {
            var sum = Vector2.zero;
            if (view.Shots == null) return sum;
            float speed = view.Config.ShotSpeed;
            float dt = view.TickInterval;
            foreach (var shot in view.Shots)
            {
                if (shot.ShooterId == view.SelfId) continue;
                //  쏜 지 반응 시간이 지나야 알아챈다.
                if ((view.Tick - shot.FireTick) * dt < reactionSeconds) continue;

                var at = shot.Origin + shot.Direction * (speed * (view.Tick - shot.FireTick) * dt);
                var toMe = view.Position - at;
                float along = Vector2.Dot(toMe, shot.Direction);
                if (along < 0f || along > speed * DodgeWindowSeconds) continue;
                float side = shot.Direction.x * toMe.y - shot.Direction.y * toMe.x;
                if (Mathf.Abs(side) > DodgeDistance) continue;

                // 탄이 정확히 몸 가운데를 향하면 어느 쪽이든 같다 — 옆걸음 방향을 따른다.
                float away = Mathf.Abs(side) < 0.05f ? strafeSign : Mathf.Sign(side);
                float weight = (DodgeDistance - Mathf.Abs(side)) / DodgeDistance * 2.6f * dodgeSkill;
                sum += new Vector2(-shot.Direction.y, shot.Direction.x) * away * weight;
            }
            return sum;
        }

        // 다음 원이 공개됐으면 그 안쪽, 아니면 지금 원 안쪽. 가장자리 여유선에 다가갈수록 서서히 세게 중심으로 당긴다.
        Vector2 Inward(KnockbackBotView view)
        {
            var circle = view.NextZone;
            if (circle.radius <= 0f) circle = view.Zone;
            var offset = circle.center - view.Position;
            float weight = Mathf.Clamp01((offset.magnitude - (circle.radius - EdgeMargin)) / 1.2f);
            return weight <= 0f ? Vector2.zero : offset.normalized * weight * 2f;
        }

        //  깜박이는 칸 위에 서 있으면 칸 가운데에서 멀어지는 쪽(가운데 위면 원 가운데 쪽)으로 서둘러 벗어난다.
        static Vector2 LeaveWarningTile(KnockbackBotView view)
        {
            if (view.WarningTileCenter.HasValue == false) return Vector2.zero;
            var away = view.Position - view.WarningTileCenter.Value;
            if (away.sqrMagnitude < 0.01f)
            {
                var circle = view.NextZone.radius > 0f ? view.NextZone : view.Zone;
                away = circle.center - view.Position;
                if (away.sqrMagnitude < 0.01f) away = Vector2.right;
            }
            return away.normalized * 2.5f;
        }

        Vector2 KeepDistance(KnockbackBotView view, KnockbackBotBody enemy, float distance)
        {
            if (view.Tick >= nextStrafeFlipTick)
            {
                if (nextStrafeFlipTick != long.MinValue && rng.NextDouble() < 0.5) strafeSign = -strafeSign;
                nextStrafeFlipTick = view.Tick + Mathf.RoundToInt(Range(0.7f, 2.1f) / view.TickInterval);
            }
            var toEnemy = (enemy.Position - view.Position).normalized;
            //  산탄은 6 m 안에서만 쏘므로, 든 동안은 그 안으로 붙는다.
            float preferred = view.Skill == KnockbackSkill.Spread ? Mathf.Min(preferredDistance, SpreadFireDistance - 1.5f) : preferredDistance;
            float radial = distance > preferred + 1f ? 1f : distance < preferred - 1f ? -1f : 0f;
            var side = new Vector2(-toEnemy.y, toEnemy.x) * strafeSign * 0.7f;
            return toEnemy * radial + side;
        }

        //  산탄은 퍼지므로 가까울 때만 쓴다.
        const float SpreadFireDistance = 6f;

        void TryFire(KnockbackBotView view, KnockbackBotBody enemy, float distance, InputCommand command)
        {
            if (view.Skill == KnockbackSkill.Spread && distance > SpreadFireDistance)
            {
                return;
            }
            //  탄이 도착하는 동안 적이 걸어갈 만큼 앞을 겨눈다(얼마나 믿고 앞지를지는 봇마다 다르다).
            var aimPoint = enemy.Position + enemy.Velocity * (distance / view.Config.ShotSpeed) * lead;
            FireAt(view, aimPoint, command);
        }

        void FireAt(KnockbackBotView view, Vector2 aimPoint, InputCommand command)
        {
            long interval = Math.Max(1, Mathf.RoundToInt(fireIntervalSeconds / view.TickInterval));
            if (nextFireTick == long.MinValue)
            {
                nextFireTick = view.Tick + interval;
            }
            if (view.Tick < nextFireTick) return;

            //  탄이 없거나 연사 간격 중이면 눌러도 헛방이다. 예약 틱을 밀지 않아야 탄이 차는 순간 바로 쏜다.
            //  날려지는 중·떨어지는 중엔 월드가 발사를 버린다. 예약 틱을 밀지 않아야 끝나는 순간 바로 쏜다.
            if (view.Tick < view.KnockbackEndTick || view.Falling) return;
            if (view.Ammo < 1 || view.Tick < view.CooldownEndTick) return;

            var to = aimPoint - view.Position;
            float yaw = Mathf.Atan2(to.x, to.y) + (float)(rng.NextDouble() + rng.NextDouble() - 1.0) * aimError;
            command.Fire = true;
            command.AimYaw = yaw * Mathf.Rad2Deg;
            nextFireTick = view.Tick + interval;
        }
    }
}
