namespace LOP
{
    /// <summary>서버 틱 시스템이 적어 두고 룰이 읽는 시계 — 룰은 틱을 직접 받지 못한다.</summary>
    public sealed class BrickWallRunClock
    {
        public long LastTick;
        /// <summary>판이 Over가 된 걸 처음 본 틱. 아직이면 -1.</summary>
        public long OverSinceTick = -1;
    }
}
