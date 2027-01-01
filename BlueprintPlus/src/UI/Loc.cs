namespace BlueprintPlus.UI;

internal static class Loc
{
    internal static bool Chinese
    {
        get
        {
            int lcid = Localization.CurrentLanguageLCID;
            return lcid == 2052 || lcid == 1028;
        }
    }

    internal static string L(string zh, string en)
    {
        return Chinese ? zh : en;
    }
}
