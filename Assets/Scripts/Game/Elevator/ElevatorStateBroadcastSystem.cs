using System.Collections.Generic;

namespace LOP
{
    /// <summary>
    /// 엘리베이터 상태 방송(서버 End 페이즈, 맨 마지막).
    /// 상태(<c>ElevatorStateToC</c>)는 판본이 바뀔 때 모든 세션에 신뢰 전송으로 한 번씩 보낸다.
    /// 판이 도는 동안은 안 바뀌어도 0.5초마다 다시 보낸다 — 클라가 미리 들어 본 짐(예측)이 서버에서 무시됐으면 그걸 버리게.
    /// 끊긴 세션은 받은 목록에서 지워 두어, 다시 연결되면 지금 상태를 한 번 더 받는다(삼색 그랩·벽 허물기 방송과 같다).
    /// </summary>
    public sealed class ElevatorStateBroadcastSystem : GameFramework.Runner.ITickSystem
    {
        /// <summary>판이 Live인 동안 상태가 안 바뀌어도 이만큼(0.5초) 지나면 다시 보낸다.</summary>
        public const int ResendTicks = 25;

        private readonly LOP.Elevator.ElevatorMatch match;
        private readonly GameFramework.ISessionManager sessionManager;
        private readonly HashSet<string> receivedSessionIds = new HashSet<string>();
        private int sentVersion;
        private long lastSendTick = long.MinValue;

        public ElevatorStateBroadcastSystem(LOP.Elevator.ElevatorMatch match, GameFramework.ISessionManager sessionManager)
        {
            this.match = match;
            this.sessionManager = sessionManager;
        }

        public void Tick(long tick, float deltaTime)
        {
            var state = match.State;
            if (state.Version == 0) return;
            if (state.Version != sentVersion)
            {
                sentVersion = state.Version;
                receivedSessionIds.Clear();
                lastSendTick = tick;
            }
            else if (state.Phase == LOP.Elevator.ElevatorPhase.Live && tick - lastSendTick >= ResendTicks)
            {
                receivedSessionIds.Clear();
                lastSendTick = tick;
            }

            ElevatorStateToC message = null;
            foreach (var session in sessionManager.GetAllSessions())
            {
                if (session.isConnected == false)
                {
                    receivedSessionIds.Remove(session.sessionId);
                    continue;
                }
                if (receivedSessionIds.Contains(session.sessionId)) continue;
                message ??= LOP.Elevator.ElevatorWire.ToWire(state, tick);
                session.Send(message);
                receivedSessionIds.Add(session.sessionId);
            }
        }
    }
}
