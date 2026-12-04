using System;

namespace LOP
{
    /// <summary>
    /// 로컬 시험용 봇 채우기 스위치(엘리베이터). 값은 "판을 이 인원까지 채운다"는 목표 인원이고 0이면 꺼짐.
    /// 읽는 곳은 엘리베이터 규칙 하나뿐이다 — 다른 모드가 같은 env를 읽으면 봇이 새어 들어간다.
    /// 채우는 규칙(최소 4명, 8명 상한)은 삼색 그랩과 같아서 <see cref="TriGrabBotFill"/>를 그대로 쓴다.
    /// </summary>
    public static class ElevatorTestBots
    {
        public const string EnvName = "ELEVATOR_TEST_BOTS";
        private const string EditorPrefsKeyBase = "LOP.Debug.ElevatorTestBots";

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
}
