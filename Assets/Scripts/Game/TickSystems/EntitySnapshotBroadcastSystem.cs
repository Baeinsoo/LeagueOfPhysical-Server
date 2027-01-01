using System.Collections.Generic;
using GameFramework;

namespace LOP
{
    /// <summary>구 LOPRunner.EndUpdate(엔티티 스냅샷 청킹·브로드캐스트 부분) + BuildAllEntitySnaps 이동.</summary>
    public class EntitySnapshotBroadcastSystem : GameFramework.Runner.ITickSystem
    {
        private readonly GameFramework.World.EntityRegistry entityRegistry;
        private readonly ISessionManager sessionManager;

        public EntitySnapshotBroadcastSystem(GameFramework.World.EntityRegistry entityRegistry, ISessionManager sessionManager)
        {
            this.entityRegistry = entityRegistry;
            this.sessionManager = sessionManager;
        }

        public void Tick(long tick, float deltaTime)
        {
            EntitySnap[] allEntitySnaps = BuildAllEntitySnaps(tick, deltaTime);

            // durable 스냅샷 → unreliable(막 배송). 유실돼도 다음 스냅이 최신 전체를 덮음.
            // Mirror unreliable은 큰 메시지 조각내기(fragment) 불가 → 배치 한도(≈1184B) 초과 시 통째 드롭.
            // 그래서 엔티티를 바이트 예산으로 나눠 여러 메시지(같은 tick)로 청킹(서브셋 청킹, Quake/Source식).
            // 각 청크 독립 → 하나 유실돼도 그 엔티티만 한 틱 놓치고 다음 틱 복구(fragment-재조립의 손실 복리 회피).
            const int MaxEntityBytesPerMessage = 1000;   // 한도(1184) 밑 여유(tick 필드·메시지 프레이밍 몫).

            List<EntitySnapsToC> chunks = new List<EntitySnapsToC>();   // 세션 무관(같은 스냅) → 한 번 만들어 모두에게.
            EntitySnapsToC chunk = new EntitySnapsToC { Tick = tick };
            int chunkBytes = 0;
            foreach (var snap in allEntitySnaps)
            {
                int snapBytes = snap.CalculateSize() + 2;   // +반복 필드 태그/길이 근사
                if (chunk.EntitySnaps.Count > 0 && chunkBytes + snapBytes > MaxEntityBytesPerMessage)
                {
                    chunks.Add(chunk);
                    chunk = new EntitySnapsToC { Tick = tick };
                    chunkBytes = 0;
                }
                chunk.EntitySnaps.Add(snap);
                chunkBytes += snapBytes;
            }
            if (chunk.EntitySnaps.Count > 0)
            {
                chunks.Add(chunk);
            }

            foreach (var session in sessionManager.GetAllSessions())
            {
                foreach (var entitySnapsToC in chunks)
                {
                    session.Send(entitySnapsToC, reliable: false);
                }
            }
        }

        private EntitySnap[] BuildAllEntitySnaps(long tick, float deltaTime)
        {
            var entitySnapList = new List<EntitySnap>();

            foreach (var worldEntity in entityRegistry.All)
            {
                GameFramework.World.Health health = worldEntity?.Get<GameFramework.World.Health>();
                var snap = new EntitySnap
                {
                    EntityId = worldEntity.Id,
                    Position = MapperConfig.mapper.Map<ProtoVector3>(GameFramework.World.EntityMotionExtensions.GetPosition(worldEntity)),
                    Rotation = MapperConfig.mapper.Map<ProtoVector3>(GameFramework.World.EntityMotionExtensions.GetRotation(worldEntity)),
                    Velocity = MapperConfig.mapper.Map<ProtoVector3>(GameFramework.World.EntityMotionExtensions.GetVelocity(worldEntity)),
                    MaxHP = health?.Max ?? 0,
                    CurrentHP = health?.Current ?? 0,
                };

                snap.Grounded = worldEntity.Get<GameFramework.World.GroundState>()?.IsGrounded ?? false;
                var stun = worldEntity.Get<FlappyStun>();
                //  남은 시간이 아니라 "끝나는 절대 틱"을 보낸다 — 받는 쪽이 자기 틱과 빼면 되고,
                //  스냅이 늦게 도착해도 값이 낡지 않는다(어빌리티의 ability_end_tick과 같은 관례).
                snap.StunEndTick = FlappyTickDuration.EndTick(stun?.StunRemaining ?? 0f, tick, deltaTime);
                snap.InvulnEndTick = FlappyTickDuration.EndTick(stun?.InvulnRemaining ?? 0f, tick, deltaTime);

                //  대시도 같은 관례로 "끝나는 절대 틱"을 보낸다. 게이지는 발동 자격의 권위라
                //  함께 싣는다 — 이것이 없으면 클라만 가득 찼다고 믿는 상태가 고쳐지지 않는다.
                var dash = worldEntity.Get<FlappyDash>();
                snap.DashEndTick = FlappyTickDuration.EndTick(dash?.DashRemaining ?? 0f, tick, deltaTime);
                snap.DashCharge = dash?.Charge ?? 0f;
                snap.DiveTicks = dash?.DiveTicks ?? 0;

                //  연속 날갯짓 수(spec 2026-10-27). 고비 보상이 이 수에서 나오므로 클라가 내 새 예측을 이 값으로 맞춘다.
                //  개수라 끝 틱으로 바꾸지 않는다(ADR-0015는 줄어드는 시간 값의 관례다). 새가 아니면 0이 나가고 안 실린다.
                //  모두에게 같은 청크를 보내므로 남의 수도 실리지만(1~2바이트) 클라는 내 새 것만 읽는다.
                snap.FlapCombo = worldEntity.Get<FlappyFlapCombo>()?.Count ?? 0;

                //  늦은 날갯짓 2단계(spec 2026-12-14 §9): 날갯짓·대시마다 결론 냈는지. 클라는 이 비트가 없는 제 날갯짓을
                //  "서버가 아직 모른다"로 보고 되감을 때 다시 넣는다. 켠 몸(내 새)만 — 나머지는 0이라 안 실린다.
                var inputBuffer = worldEntity.Get<InputBuffer>();
                if (inputBuffer != null && inputBuffer.LateOneShotWindow > 0)
                {
                    snap.JumpSettledBits = inputBuffer.Flaps.SettledBits(tick);
                    snap.DashSettledBits = inputBuffer.Dashes.SettledBits(tick);
                    snap.LateAcks = true;   // 0 비트를 "아직 모름"으로 읽어도 된다는 표시 — 없으면 클라는 다 결론 난 것으로 본다
                }

                //  결승선이 없는 게임에는 이 컴포넌트가 없다 — 그러면 0(아직)이 나간다.
                //  아래 Skydive 전용 필드와 같은 방식이다.
                snap.FinishPlacement = worldEntity.Get<FinishPlacement>()?.Value ?? 0;

                //  이 컴포넌트가 없는 게임에는 0이 나가고 아무도 안 읽는다(finish_placement와 같은 방식).
                var archeryScore = worldEntity.Get<ArcheryScore>();
                snap.Score = archeryScore?.Value ?? 0;
                snap.ArcheryLost = archeryScore?.Lost ?? 0;
                var quiver = worldEntity.Get<ArcheryQuiver>();
                snap.ArcherySpentRound = quiver != null && quiver.Remaining <= 0 ? quiver.RefilledWave + 1 : 0;
                snap.ArcheryArrowsRound = quiver != null ? quiver.RefilledWave + 1 : 0;
                snap.ArcheryArrowsLeft = quiver?.Remaining ?? 0;

                //  넉백 판 전용. 이 컴포넌트가 없는 게임에는 0이 나가고 아무도 안 읽는다.
                var knockbackBody = worldEntity.Get<KnockbackBody>();
                snap.KnockbackEndTick = knockbackBody != null && knockbackBody.KnockbackEndTick > 0 ? knockbackBody.KnockbackEndTick : 0;
                snap.DamagePercent = knockbackBody?.DamagePercent ?? 0;
                //  총 상태는 클라 예측과 비교해 갈리면 되감는다. 총이 없는 몸은 0(다른 모드 스냅을 키우지 않게).
                var knockbackGun = worldEntity.Get<KnockbackGun>();
                if (knockbackGun != null)
                {
                    snap.KnockbackAmmo = knockbackGun.Ammo;
                    snap.KnockbackNextReloadTick = knockbackGun.NextReloadTick;
                    snap.KnockbackCooldownEndTick = knockbackGun.CooldownEndTick;
                    snap.KnockbackSkill = (int)knockbackGun.Skill;
                    snap.KnockbackRapidEndTick = knockbackGun.RapidEndTick;
                    //  내 발사마다 서버가 어떻게 했나(spec 2026-12-27 §3). 클라가 아직 모르는 것·거절된 것을 이걸로 가른다.
                    if (inputBuffer != null && inputBuffer.LateFireWindow > 0)
                    {
                        snap.FireSettledBits = inputBuffer.Fires.SettledBits(tick);
                        snap.FireShotBits = knockbackGun.FiredBits(tick);
                        snap.LateFireAcks = true;
                    }
                }

                //  스탯·게이지는 클라 예측과 비교해 갈리면 되감는다. 아이템 없는 맵의 몸은 컴포넌트가 없어 0이다.
                var knockbackLoadout = worldEntity.Get<KnockbackLoadout>();
                if (knockbackLoadout != null)
                {
                    snap.KnockbackSpeedLevel = knockbackLoadout.SpeedLevel;
                    snap.KnockbackRangeLevel = knockbackLoadout.RangeLevel;
                    snap.KnockbackAmmoBonus = knockbackLoadout.AmmoBonus;
                    snap.KnockbackGloveLevel = knockbackLoadout.GloveLevel;
                    snap.KnockbackSuperGauge = knockbackLoadout.SuperGauge;
                }

                FillCardRush(snap, worldEntity);

                var activation = worldEntity.Get<Abilities>()?.Activation;
                if (activation != null)
                {
                    snap.ActiveAbilityId = activation.Value.AbilityId;
                    snap.AbilityEndTick = activation.Value.RecoveryEndTick;
                }

                FillSkydiveSave(snap, worldEntity);
                FillSkydiveMotion(snap, worldEntity);
                FillSkydiveDowned(snap, worldEntity);

                //  Skydive 전용 필드. 이 컴포넌트가 없는 게임(Flappy·FlapWang·판치기)에서는
                //  posture/stamina가 null이라 기본값(0/false)이 나가고, 그 게임들은 이 필드를
                //  읽지 않으므로 영향이 없다. 두 번씩 읽던 걸 지역변수로 한 번만 조회하도록 정리.
                var posture = worldEntity.Get<Posture>();
                var stamina = worldEntity.Get<Stamina>();
                snap.PostureAxis = posture?.Axis ?? 0f;
                snap.Gliding = posture?.Gliding ?? false;
                snap.Stamina = stamina?.Current ?? 0f;
                //  텔레포트(레이저 피격 등) 여부를 클라가 구분하도록 카운터를 함께 싣는다.
                snap.TeleportCount = worldEntity.Get<GameFramework.World.Transform>()?.TeleportCount ?? 0;
                FillStaminaExhausted(snap, worldEntity);
                //  태풍의 눈 몸개그 장애물 — 서버만 맞은 경우 클라가 이것으로 알고 되감는다. 없는 게임은 0.
                var storm = worldEntity.Get<StormState>();
                if (storm != null)
                {
                    snap.StormStunEndTick = storm.StunEndTick;
                    snap.StormLiftEndTick = storm.LiftEndTick;
                    snap.StormEjectX = storm.EjectX;
                    snap.StormEjectZ = storm.EjectZ;
                    snap.StormGullOnHeadEndTick = storm.GullOnHeadEndTick;
                    snap.StormCushionReadyTick = storm.CushionReadyTick;
                    snap.StormCloudReadyTick = storm.CloudReadyTick;
                    snap.StormGullReadyTick = storm.GullReadyTick;
                    snap.StormUpdraftReadyTick = storm.UpdraftReadyTick;
                    snap.StormLastHitKind = (int)storm.LastHitKind;
                    snap.StormLastHitTick = storm.LastHitTick;
                }

                var statusEffects = worldEntity.Get<StatusEffects>();
                if (statusEffects != null)
                {
                    foreach (var e in statusEffects.Effects)
                    {
                        snap.StatusEffects.Add(new ProtoActiveEffect
                        {
                            EffectId = e.EffectId,
                            ExpireTick = e.ExpireTick,
                            StackCount = e.StackCount,
                        });
                    }
                }

                var contributions = worldEntity?.Get<MotionContributions>();
                if (contributions != null)
                {
                    foreach (var c in contributions.Items)
                    {
                        snap.MotionContributions.Add(new ProtoMotionContribution
                        {
                            Horizontal = new ProtoVector3 { X = c.Horizontal.X, Y = c.Horizontal.Y, Z = c.Horizontal.Z },
                            Mode = (int)c.Mode,
                            Priority = c.Priority,
                            StartTick = c.StartTick,
                            EndTick = c.EndTick,
                            DecayPerTick = c.DecayPerTick,
                        });
                    }
                }

                entitySnapList.Add(snap);
            }

            return entitySnapList.ToArray();
        }

        //  저장 발판 번호 + 1. 0 = 없음(proto 기본값이라 아예 안 실린다). 스카이다이브 몸에만 쓴다.
        //  탈진(바닥난 뒤 20% 안 찼나 — 활공 못 함). 클라 예측·고리 색이 쓴다.
        public static void FillStaminaExhausted(EntitySnap snap, GameFramework.World.Entity entity)
        {
            snap.StaminaExhausted = entity.Get<Stamina>()?.Exhausted ?? false;
        }

        /// <summary>
        /// 이동 상태(걷기·낙하·자세). 남의 몸은 받는 클라가 입력으로 굴리는데, 낙하→자세 전이는 슬라이더를
        /// 잡은 틱에만 일어나 그 틱을 놓치면 영영 낙하로 남는다 — 서버 값으로 바로잡게 싣는다. 값+1, 스카이다이브 몸이 아니면 0.
        /// </summary>
        public static void FillSkydiveMotion(EntitySnap snap, GameFramework.World.Entity entity)
        {
            var motion = entity.Get<MotionState>();
            //  값+1로 싣는다 — 0은 "안 보냄"이라 받는 쪽이 걷기(0)로 오해하지 않는다(save_pad_id와 같은 방식).
            snap.MotionState = motion != null ? (int)motion.Value + 1 : 0;
        }

        //  쓰러짐: 시작·끝 틱 + 원인+1. 0은 "쓰러지지 않음"이라 원인 0(레이저)과 헷갈리지 않는다. DeathY는 서버 전용이라 안 싣는다.
        public static void FillSkydiveDowned(EntitySnap snap, GameFramework.World.Entity entity)
        {
            var downed = entity.Get<SkydiveDowned>();
            snap.DownedStartTick = downed?.StartTick ?? 0;
            snap.DownedEndTick = downed?.EndTick ?? 0;
            snap.DownedCause = downed != null ? (int)downed.Cause + 1 : 0;
        }

        public static void FillSkydiveSave(EntitySnap snap, GameFramework.World.Entity entity)
        {
            var save = entity.Get<SkydiveSave>();
            snap.SavePadId = save != null && save.PadId >= 0 ? save.PadId + 1 : 0;
        }

        //  카드 러시 판 전용. 클라가 내 선수 예측을 이 21칸으로 맞춘다(하나라도 빠지면 그 칸만 다른 어긋남을 영영 못 고친다).
        //  선수가 아닌 몸은 0(다른 모드 스냅을 키우지 않게 — 넉백 총 칸과 같은 방식). 지속은 이미 "끝나는(시작한) 절대 틱"이라 그대로 싣는다.
        //  최고 연속·맞은 수는 서버 통계라 안 싣는다.
        private static void FillCardRush(EntitySnap snap, GameFramework.World.Entity entity)
        {
            var runner = entity.Get<CardRushRunner>();
            if (runner == null)
            {
                return;
            }
            var s = runner.State;
            snap.CardPosMm = s.PosMm;
            snap.CardUseCount = s.UseCount;
            snap.CardSpinStartTick = s.SpinStartTick;
            snap.CardDashStartTick = s.DashStartTick;
            snap.CardStunEndTick = s.StunEndTick;
            snap.CardObstacleIndex = s.ObstacleIndex;
            snap.CardObstacleTick = s.ObstacleTick;
            snap.CardZoneIndex = s.ZoneIndex;
            snap.CardZoneTick = s.ZoneTick;
            snap.CardObstacleEvent = s.ObstacleEvent;
            snap.CardObstacleEventTick = s.ObstacleEventTick;
            snap.CardZoneEvent = s.ZoneEvent;
            snap.CardZoneEventTick = s.ZoneEventTick;
            snap.CardFinishTick = s.FinishTick;
            snap.CardCleanStreak = s.CleanStreak;
            snap.CardWhiffTick = s.WhiffTick;
            snap.CardLockTick = s.LockTick;
            snap.CardExpireTick = s.ExpireTick;
            snap.CardJumpStartTick = s.RushEndTick;   // 옛 점프 칸을 골드 러시 끝 틱으로 재사용
            snap.CardShotTick = s.ShotTick;
            snap.CardShotFromMm = s.ShotFromMm;
            snap.CardRollStartTick = s.RollStartTick;
        }
    }
}
