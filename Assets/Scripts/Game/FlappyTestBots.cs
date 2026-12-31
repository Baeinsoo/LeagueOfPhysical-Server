using System;
using System.Collections.Generic;

namespace LOP
{
    /// <summary>
    /// 시험용 봇 채우기 스위치(플래피). 값은 "판을 이 인원까지 채운다"는 목표 인원이고 0이면 꺼짐.
    /// 읽는 곳은 플래피 규칙 하나뿐이다. 봇 아이디·이름·인원 계산은 다른 모드와 같은 <see cref="MountedArcheryBots"/> 규칙을 쓴다.
    /// </summary>
    public static class FlappyTestBots
    {
        public const string EnvName = "FLAPPY_TEST_BOTS";
        private const string EditorPrefsKeyBase = "LOP.Debug.FlappyTestBots";

        /// <summary>EditorPrefs는 컴퓨터 전체가 공유한다. 프로젝트 경로를 키에 넣어 다른 체크아웃으로 새지 않게 한다.</summary>
        public static string ScopedKey(string projectPath) => $"{EditorPrefsKeyBase}:{projectPath}";

#if UNITY_EDITOR
        public static string EditorPrefsKey => ScopedKey(UnityEngine.Application.dataPath);
#endif

        public static int ReadFillTo()
        {
            int? editorValue = null;
#if UNITY_EDITOR
            if (UnityEditor.EditorPrefs.HasKey(EditorPrefsKey))
            {
                editorValue = UnityEditor.EditorPrefs.GetInt(EditorPrefsKey);
            }
#endif
            return MountedArcheryTestBots.Resolve(Environment.GetEnvironmentVariable(EnvName), editorValue);
        }
    }

    /// <summary>플래피 규칙이 받는 봇 채우기 목표 인원. 랭크 판이면 늘 0이다 — 봇이 하나라도 섞이면 판 전체가 연습이 되어 점수가 안 남는다.</summary>
    public sealed class FlappyTestBotFill
    {
        private readonly Func<int> read;
        private readonly Func<bool> ranked;

        public FlappyTestBotFill(Func<int> read, Func<bool> ranked)
        {
            this.read = read;
            this.ranked = ranked;
        }

        public int Read() => ranked() ? 0 : read();
    }

    /// <summary>이번 판의 봇 몸들. 규칙이 세우고 <see cref="FlappyBotSystem"/>이 몬다.</summary>
    public sealed class FlappyBotRoster
    {
        private readonly List<(string entityId, int number)> bots = new List<(string, int)>();

        public IReadOnlyList<(string entityId, int number)> Bots => bots;

        public void Add(string entityId, int number) => bots.Add((entityId, number));

        public void Clear() => bots.Clear();

        public bool Contains(string entityId)
        {
            foreach (var bot in bots) { if (bot.entityId == entityId) { return true; } }
            return false;
        }
    }
}
