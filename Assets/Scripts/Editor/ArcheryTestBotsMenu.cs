using UnityEditor;

namespace LOP.EditorTools
{
    /// <summary>에디터에서 로컬 서버를 돌릴 때 물풍선 양궁 봇 채우기를 켜고 끈다. 켜면 5명까지, 끄면 저장값을 지워 env 규칙으로 돌아간다.</summary>
    public static class ArcheryTestBotsMenu
    {
        private const string Path = "LOP/Debug/물풍선 양궁 시험 봇 채우기";
        private const int FillTo = 5;

        [MenuItem(Path)]
        private static void Toggle()
        {
            if (IsOn()) EditorPrefs.DeleteKey(ArcheryTestBots.EditorPrefsKey);
            else EditorPrefs.SetInt(ArcheryTestBots.EditorPrefsKey, FillTo);
        }

        [MenuItem(Path, true)]
        private static bool ToggleValidate()
        {
            Menu.SetChecked(Path, IsOn());
            return true;
        }

        private static bool IsOn() => EditorPrefs.GetInt(ArcheryTestBots.EditorPrefsKey, 0) > 0;
    }
}
