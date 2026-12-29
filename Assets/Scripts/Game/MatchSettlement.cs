namespace LOP
{
    /// <summary>
    /// 이 사람의 결과가 정해졌나를 한 곳에서 답한다. 룰이 정해졌다고 하거나(완주·탈락), 승부가 난 순간 자리에 있었으면
    /// 정해진 것이다 — 우승 장면을 보다 나간 우승자가 꼴찌가 되면 안 된다.
    /// </summary>
    public static class MatchSettlement
    {
        /// <summary>매 틱 끝에 부른다. 승부가 난 첫 틱에 자리에 있던 사람을 적어 둔다.</summary>
        public static void Track(IGameRuleSystem rule, PlayerPresence presence)
        {
            if (rule is IMatchDecision { IsDecided: true }) presence.MarkDecided();
        }

        public static bool IsSettled(IGameRuleSystem rule, PlayerPresence presence, string userId)
            => presence.WasThereAtDecision(userId)
               || (rule is ISettledResults settled && settled.IsResultSettled(userId));
    }
}
