using System.Collections.Generic;
using UnityEngine;

namespace LOP
{
    /// <summary>떨어졌거나 떨어질 예정인 상자 하나. 떨어지는 틱 전에는 예고만 있고 주울 수 없다.</summary>
    public readonly struct KnockbackCrate
    {
        public readonly int Id;
        public readonly long LandTick;
        public readonly Vector2 Position;

        public KnockbackCrate(int id, long landTick, Vector2 position)
        {
            Id = id;
            LandTick = landTick;
            Position = position;
        }
    }

    /// <summary>캡슐 한 개의 서버 장부. 깨진 틱이 <see cref="KnockbackCapsules.Unbroken"/>이면 아직 안 깨졌다.</summary>
    public readonly struct KnockbackCapsuleFact
    {
        public readonly int Id;
        public readonly Vector2 Position;
        public readonly long SpawnTick;
        public readonly long BrokenTick;
        /// <summary>처음 떨어지는 묶음인가. 뽑기만 다르다.</summary>
        public readonly bool Starter;
        /// <summary>안 깨도 이 틱부터 없다.</summary>
        public readonly long ExpireTick;

        public KnockbackCapsuleFact(int id, Vector2 position, long spawnTick, long brokenTick, bool starter, long expireTick)
        {
            ExpireTick = expireTick;
            Id = id;
            Position = position;
            SpawnTick = spawnTick;
            BrokenTick = brokenTick;
            Starter = starter;
        }
    }

    /// <summary>바닥에 떨어져 있는 아이템 하나. 떨어진 틱부터 줍고, 사라지는 틱이 되면 없어진다.</summary>
    public readonly struct KnockbackDroppedItem
    {
        public readonly int Id;
        public readonly KnockbackItemKind Kind;
        public readonly Vector2 Position;
        public readonly long DropTick;
        public readonly long ExpireTick;

        public KnockbackDroppedItem(int id, KnockbackItemKind kind, Vector2 position, long dropTick, long expireTick)
        {
            Id = id;
            Kind = kind;
            Position = position;
            DropTick = dropTick;
            ExpireTick = expireTick;
        }
    }

    /// <summary>넉백 생존전 판 상태(서버). 누가 참가했고 누가 언제 떨어졌나.</summary>
    public class KnockbackMatchState
    {
        private readonly KnockbackCapsules worldCapsules;

        /// <param name="worldCapsules">월드가 막힘 계산에 쓰는 캡슐 목록. 주면 장부를 바꿀 때 같이 바꾼다(없으면 장부만).</param>
        public KnockbackMatchState(KnockbackCapsules worldCapsules = null)
        {
            this.worldCapsules = worldCapsules;
        }

        /// <summary>참가한 몸의 엔티티 id. 룰이 몸을 세울 때 채운다.</summary>
        public readonly List<string> Players = new List<string>();
        /// <summary>Players 중 시험용 봇의 몸 id. 봇 시스템만 읽는다.</summary>
        public readonly HashSet<string> Bots = new HashSet<string>();
        /// <summary>몸 id → 팀 번호(0 = 개인전). 룰이 자리를 나눌 때 채운다.</summary>
        public readonly Dictionary<string, int> Team = new Dictionary<string, int>();
        /// <summary>0 = 개인전, 2 = 팀전.</summary>
        public int TeamCount;
        public readonly Dictionary<string, long> EliminatedTick = new Dictionary<string, long>();
        /// <summary>몸 id → 장외시킨 사람 id. 자멸이면 항목이 없다.</summary>
        public readonly Dictionary<string, string> KoBy = new Dictionary<string, string>();
        /// <summary>연쇄(날아가는 몸에 부딪힘)로 장외된 몸 id.</summary>
        public readonly HashSet<string> KoChain = new HashSet<string>();
        /// <summary>떨어진 게 아니라 위험도가 한계에 닿아 탈락한 몸 id.</summary>
        public readonly HashSet<string> LimitOut = new HashSet<string>();
        /// <summary>막타 크레딧 장부. 탄 맞음·연쇄가 쓰고 Eliminate가 읽는다.</summary>
        public readonly KnockbackKoCredit Credit = new KnockbackKoCredit();
        public readonly List<(string entityId, long tick)> Eliminations = new List<(string, long)>();

        /// <summary>떨어짐 판정이 마지막으로 돈 틱 — 룰이 "마지막 탈락 뒤 얼마나 지났나"를 잰다.</summary>
        public long LastTick;

        /// <summary>서버가 공개한 원 단계(순서대로). 한 번 공개하면 바뀌지 않는다.</summary>
        public readonly List<ZoneStage> ZoneStages = new List<ZoneStage>();

        /// <summary>지금 상자(충격파 폭탄이 든). 없으면 null. 아무도 안 주운 동안만 있다.</summary>
        public KnockbackCrate? Crate { get; private set; }

        /// <summary>다음에 예고할 상자 번호. 1부터, 상자마다 다르다.</summary>
        public int NextCrateId { get; private set; } = 1;

        public KnockbackCrate AnnounceCrate(long landTick, Vector2 position)
        {
            var crate = new KnockbackCrate(NextCrateId++, landTick, position);
            Crate = crate;
            MarkChanged();
            return crate;
        }

        private readonly List<KnockbackPickupEvent> pendingPickups = new List<KnockbackPickupEvent>();

        /// <summary>아직 내보내지 않은 줍기·깨기 사실. 방송 시스템이 사건으로 내보내고 비운다.</summary>
        public IReadOnlyList<KnockbackPickupEvent> PendingPickups => pendingPickups;

        public void DrainPickups(List<GameFramework.World.WorldEvent> into)
        {
            into.AddRange(pendingPickups);
            pendingPickups.Clear();
        }

        /// <summary>누가 상자를 주웠다(폭탄). 줍기는 반드시 이 길로 — 누가 주웠는지가 사건으로 나간다.</summary>
        public void TakeCrate(string takerId)
        {
            if (Crate is KnockbackCrate crate)
            {
                pendingPickups.Add(new KnockbackPickupEvent(takerId, KnockbackPickupSource.Crate, (int)KnockbackItemKind.Bomb, crate.Position, crate.Id));
            }
            ClearCrate();
        }

        /// <summary>상자가 주인 없이 사라진다(바닥이 무너짐 등).</summary>
        public void ClearCrate()
        {
            Crate = null;
            MarkChanged();
        }

        private readonly List<KnockbackCapsuleFact> capsules = new List<KnockbackCapsuleFact>();
        private readonly List<KnockbackDroppedItem> items = new List<KnockbackDroppedItem>();
        private int nextCapsuleId = 1;
        private int nextItemId = 1;

        /// <summary>지금까지 세운 캡슐 전부(깨진 것 포함 — 클라가 되감아도 그 틱의 모양을 알도록 지우지 않는다).</summary>
        public IReadOnlyList<KnockbackCapsuleFact> Capsules => capsules;

        /// <summary>바닥에 남은 아이템. 줍거나 사라지면 빠진다.</summary>
        public IReadOnlyList<KnockbackDroppedItem> Items => items;

        /// <param name="spawnTick">바닥에 닿는 틱. 미리 넣으면 그때까지는 예고만 보인다.</param>
        public int AddCapsule(Vector2 position, long spawnTick, bool starter = false, long expireTick = KnockbackCapsules.Unbroken)
        {
            int id = nextCapsuleId++;
            capsules.Add(new KnockbackCapsuleFact(id, position, spawnTick, KnockbackCapsules.Unbroken, starter, expireTick));
            worldCapsules?.Add(id, position, spawnTick, expireTick);
            MarkChanged();
            return id;
        }

        /// <summary>
        /// 캡슐을 깬다. tick은 맞힌 틱이고, 깨진 틱은 tick + 1로 적는다 — 되감아 그 틱을 다시 셀 때
        /// 캡슐이 아직 막아야 해서다. 뽑기에서 아이템이 나오면 캡슐 자리에 tick + 1부터 줍게 떨어뜨린다.
        /// 없는 번호이거나 이미 깨졌거나 시간이 다 됐으면 false(같은 틱에 두 번 맞아도 아이템은 한 번).
        /// </summary>
        public bool BreakCapsule(int id, long tick, System.Random rng, KnockbackConfig config, string breakerId)
        {
            int index = capsules.FindIndex(c => c.Id == id);
            if (index < 0 || capsules[index].BrokenTick != KnockbackCapsules.Unbroken || tick >= capsules[index].ExpireTick)
            {
                return false;
            }
            var capsule = capsules[index];
            long brokenTick = tick + 1;
            capsules[index] = new KnockbackCapsuleFact(capsule.Id, capsule.Position, capsule.SpawnTick, brokenTick, capsule.Starter, capsule.ExpireTick);
            worldCapsules?.SetBroken(id, brokenTick);
            pendingPickups.Add(new KnockbackPickupEvent(breakerId, KnockbackPickupSource.Capsule, 0, capsule.Position, capsule.Id));

            var kind = capsule.Starter ? KnockbackItemRoll.RollStarter(rng, config) : KnockbackItemRoll.Roll(rng, config);
            if (kind != KnockbackItemKind.None)
            {
                items.Add(new KnockbackDroppedItem(nextItemId++, kind, capsule.Position, brokenTick, brokenTick + config.ItemLifeTicks));
            }
            MarkChanged();
            return true;
        }

        /// <summary>누가 아이템을 주웠다. 줍기는 반드시 이 길로 — 누가 주웠는지가 사건으로 나간다.</summary>
        public void TakeItem(int id, string takerId, bool toGauge = false, int gaugeGain = 0)
        {
            int index = items.FindIndex(i => i.Id == id);
            if (index < 0)
            {
                return;
            }
            var item = items[index];
            pendingPickups.Add(new KnockbackPickupEvent(takerId, KnockbackPickupSource.Item, (int)item.Kind, item.Position, item.Id, toGauge, gaugeGain));
            items.RemoveAt(index);
            MarkChanged();
        }

        /// <summary>아이템이 주인 없이 사라진다(시간이 다 됨, 바닥이 무너짐).</summary>
        public void RemoveItem(int id)
        {
            if (items.RemoveAll(i => i.Id == id) > 0)
            {
                MarkChanged();
            }
        }

        /// <summary>금 간 칸 번호 → (금 수, 무너지는 틱 — 아직이면 -1). 금 가는 바닥 맵만 쓴다. 판정용 사실은 바닥(KnockbackFloor)에도 넣는다.</summary>
        public readonly SortedDictionary<int, (int cracks, long collapseTick)> Cracks = new SortedDictionary<int, (int, long)>();

        /// <summary>바뀔 때마다 오른다 — 방송 시스템이 판본을 보고 다시 보낸다.</summary>
        public int Version { get; private set; }

        public void MarkChanged() => Version++;

        public void AddZoneStage(ZoneStage stage)
        {
            ZoneStages.Add(stage);
            MarkChanged();
        }

        /// <summary>팀전에서 승부가 정해진 틱(-1 = 아직). 살아 있는 팀이 하나 이하가 된 첫 틱이다.</summary>
        public long TeamDecidedTick { get; private set; } = -1;

        /// <summary>
        /// 승부가 정해진 틱이 끝났을 때 살아 있던 몸들 = 이긴 팀. 비어 있으면 같은 틱 동시 전멸(무승부).
        /// 끝나기를 기다리는 사이 이긴 팀이 떨어져도 승부는 바뀌지 않는다.
        /// </summary>
        public readonly HashSet<string> TeamWinners = new HashSet<string>();

        public bool TeamDecided => TeamDecidedTick >= 0;

        /// <summary>탈락시키는 유일한 길. 이미 탈락했으면 false.</summary>
        public bool Eliminate(string entityId, long tick)
        {
            if (EliminatedTick.ContainsKey(entityId)) return false;
            EliminatedTick[entityId] = tick;
            Credit.Resolve(entityId, tick, out var koBy, out var koChain);
            if (koBy.Length > 0)
            {
                KoBy[entityId] = koBy;
                if (koChain) KoChain.Add(entityId);
            }
            Eliminations.Add((entityId, tick));
            DecideTeamResult(entityId, tick);
            MarkChanged();
            return true;
        }

        private void DecideTeamResult(string entityId, long tick)
        {
            if (TeamCount < 2) return;
            if (TeamDecided)
            {
                //  같은 틱에 떨어진 사람은 "그 틱에 살아 있던" 쪽이 아니다 — 같은 틱 동시 전멸은 무승부.
                if (tick == TeamDecidedTick) TeamWinners.Remove(entityId);
                return;
            }
            var alive = new List<string>();
            foreach (var id in Players)
            {
                if (EliminatedTick.ContainsKey(id) == false) alive.Add(id);
            }
            if (KnockbackTeams.TeamMatchOver(Team, alive) == false) return;
            TeamDecidedTick = tick;
            foreach (var id in alive) TeamWinners.Add(id);
        }

        public int AliveCount()
        {
            int n = 0;
            foreach (var id in Players)
            {
                if (EliminatedTick.ContainsKey(id) == false) n++;
            }
            return n;
        }
    }
}
