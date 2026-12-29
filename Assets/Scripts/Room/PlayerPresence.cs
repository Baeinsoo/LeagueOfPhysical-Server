using System.Collections.Generic;

namespace LOP
{
    /// <summary>
    /// 이 방의 참가자 중 누가 들어왔고, 누가 판 도중 끊겼나. 롤처럼 끊겨도 판이 끝나기 전에 돌아오면 이어서 하고,
    /// 끝까지 안 돌아오면 꼴찌다 — 그 판단과 "나가 있는 사람은 기다리지 않는다"의 근거가 된다.
    /// 끊긴 순서는 틱이 아니라 순번으로 센다(순서만 필요하다).
    /// </summary>
    public class PlayerPresence
    {
        private readonly HashSet<string> roster = new HashSet<string>();
        private readonly List<string> rosterOrder = new List<string>();
        private readonly HashSet<string> joined = new HashSet<string>();
        private readonly Dictionary<string, long> leftOrder = new Dictionary<string, long>();
        private long nextOrder;
        private bool matchStarted;
        //  승부가 난 순간 자리에 있던 사람. 아직이면 null.
        private HashSet<string> thereAtDecision;

        /// <summary>바뀔 때마다 오른다 — 방송 시스템이 보고 클라에 다시 보낸다(판 도중 "연결 끊김" 표시).</summary>
        public int Version { get; private set; }

        /// <summary>판이 출발했다. 그 전엔 <see cref="IsAway"/>가 늘 false — 기다리지 않기를 시작 전엔 안 건다.</summary>
        public void MarkMatchStarted()
        {
            if (matchStarted) return;
            matchStarted = true;
            Version++;
        }

        public void Begin(IReadOnlyList<string> playerList)
        {
            roster.Clear();
            rosterOrder.Clear();
            joined.Clear();
            leftOrder.Clear();
            nextOrder = 0;
            matchStarted = false;
            thereAtDecision = null;
            foreach (var userId in playerList)
            {
                if (roster.Add(userId)) rosterOrder.Add(userId);
            }
            Version++;
        }

        /// <summary>승부가 났다. 첫 번만 듣는다 — 그 뒤에 들어오거나 나가도 "그 순간 있던 사람"은 안 바뀐다.</summary>
        public void MarkDecided()
        {
            if (thereAtDecision != null) return;
            thereAtDecision = new HashSet<string>(joined);
            thereAtDecision.ExceptWith(leftOrder.Keys);
        }

        /// <summary>승부가 난 순간 자리에 있었나. 승부가 아직이면 false.</summary>
        public bool WasThereAtDecision(string userId) => thereAtDecision != null && thereAtDecision.Contains(userId);

        /// <summary>접속(재접속 포함). 나감 기록을 지운다 — 돌아온 사람은 평소대로 등수를 받는다.</summary>
        public void MarkJoined(string userId)
        {
            if (roster.Contains(userId) == false) return;
            bool changed = joined.Add(userId) | leftOrder.Remove(userId);
            if (changed) Version++;
        }

        /// <summary>들어왔던 사람이 끊김. 안 들어온 채인 사람은 "안 들어옴"으로 남는다.</summary>
        public void MarkLeft(string userId)
        {
            if (joined.Contains(userId) == false) return;
            leftOrder[userId] = nextOrder++;
            Version++;
        }

        /// <summary>
        /// 들어왔다가 지금 끊겨 있나 — 판이 이 사람을 기다리지 말아야 하는지. 한 번도 안 들어온 사람은 아니다:
        /// 그들까지 빼면 시작 전(아무도 안 들어온 순간)에 "남은 사람 없음"으로 판이 끝난다.
        /// </summary>
        public bool IsAway(string userId) => matchStarted && leftOrder.ContainsKey(userId);

        /// <summary>
        /// 출발 뒤 지금 판에 없나 — 끊겼거나(<see cref="IsAway"/>) <b>한 번도 안 들어왔다</b>. 몸만 서 있는 사람을 레이스가
        /// 기다리지 않을 때 쓴다(시작 게이트는 늦는 사람 없이 출발한다). 출발 전엔 늘 false라 로딩 중인 사람을 빼지 않는다.
        /// 명단 밖(봇)은 아니다.
        /// </summary>
        public bool IsAbsent(string userId)
            => matchStarted && roster.Contains(userId) && (leftOrder.ContainsKey(userId) || joined.Contains(userId) == false);

        /// <summary>판 도중 지금 끊겨 있는 사람과 명단 순번(1부터) — 화면이 "2P 선수 연결 끊김"이라고 쓴다. 출발 전엔 비어 있다.</summary>
        public IReadOnlyList<(string userId, int slot)> AwaySlots
        {
            get
            {
                var list = new List<(string, int)>();
                for (int i = 0; i < rosterOrder.Count; i++)
                {
                    if (IsAway(rosterOrder[i])) list.Add((rosterOrder[i], i + 1));
                }
                return list;
            }
        }

        /// <summary>지금 끊겨 있는 사람, 늦게 나간 순(등수가 위인 순).</summary>
        public IReadOnlyList<string> LeftLatestFirst
        {
            get
            {
                var list = new List<string>(leftOrder.Keys);
                list.Sort((x, y) => leftOrder[y].CompareTo(leftOrder[x]));
                return list;
            }
        }

        /// <summary>명단에 있는데 한 번도 들어온 적 없는 사람.</summary>
        public IReadOnlyList<string> NeverJoined
        {
            get
            {
                var list = new List<string>();
                foreach (var userId in roster)
                {
                    if (joined.Contains(userId) == false) list.Add(userId);
                }
                list.Sort(string.CompareOrdinal);
                return list;
            }
        }
    }
}
