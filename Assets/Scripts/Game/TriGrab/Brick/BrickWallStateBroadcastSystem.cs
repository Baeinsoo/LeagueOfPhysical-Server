using System.Collections.Generic;
using LOP.TriGrab.Brick;

namespace LOP
{
    /// <summary>
    /// 벽 허물기 상태 방송(서버 End 페이즈, 맨 마지막). 판본이 바뀔 때 모든 연결된 세션에 신뢰 전송으로 한 번씩 보낸다.
    /// 끊긴 세션은 받은 목록에서 지워 두어, 다시 연결되면 지금 상태를 한 번 더 받는다(TriGrabStateBroadcastSystem과 같다).
    /// </summary>
    public sealed class BrickWallStateBroadcastSystem : GameFramework.Runner.ITickSystem
    {
        private readonly BrickMatch match;
        private readonly GameFramework.ISessionManager sessionManager;
        private readonly HashSet<string> receivedSessionIds = new HashSet<string>();
        private int sentVersion;
        private long lastSendTick = long.MinValue;
        /// <summary>판이 진행 중이면 상태가 안 바뀌어도 이만큼(0.5초) 지나면 다시 보낸다 — 서버가 무시한 예측 쓸기를 클라가 버리게.</summary>
        public const int ResendTicks = 25;

        public BrickWallStateBroadcastSystem(BrickMatch match, GameFramework.ISessionManager sessionManager)
        {
            this.match = match;
            this.sessionManager = sessionManager;
        }

        public void Tick(long tick, float deltaTime)
        {
            if (match.Version == 0) return;
            if (match.Version != sentVersion)
            {
                sentVersion = match.Version;
                receivedSessionIds.Clear();
                lastSendTick = tick;
            }
            else if (match.Phase == BrickPhase.Live && tick - lastSendTick >= ResendTicks)
            {
                receivedSessionIds.Clear();
                lastSendTick = tick;
            }

            BrickWallStateToC stateMessage = null;
            foreach (var session in sessionManager.GetAllSessions())
            {
                if (session.isConnected == false)
                {
                    receivedSessionIds.Remove(session.sessionId);
                    continue;
                }
                if (receivedSessionIds.Contains(session.sessionId) == false)
                {
                    stateMessage ??= LOP.TriGrab.BrickWallWire.ToWire(match, tick);
                    session.Send(stateMessage);
                    receivedSessionIds.Add(session.sessionId);
                }
            }
        }
    }
}
