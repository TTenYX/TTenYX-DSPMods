using System;

namespace TextBoost
{
    internal static class Language
    {
        internal static Func<bool> IsChinese = () => false;
        internal static string Pick(string zh, string en) => IsChinese() ? zh : en;
    }
}
