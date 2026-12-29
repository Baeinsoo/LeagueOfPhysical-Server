namespace LOP
{
    /// <summary>
    /// 승부가 났나. 승부가 난 뒤에도 우승 장면을 보여 주느라 판은 몇 초 더 이어진다(<see cref="IGameRuleSystem.IsMatchOver"/>는
    /// 그다음에 참이 된다). 그 몇 초 사이에 나간 사람의 등수를 지키려고 러너가 묻는다. 한번 참이면 계속 참이다.
    /// </summary>
    public interface IMatchDecision
    {
        bool IsDecided { get; }
    }
}
