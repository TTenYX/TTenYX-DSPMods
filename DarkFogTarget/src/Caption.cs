using System;
using System.Collections.Generic;
using System.Globalization;

namespace DarkFogTarget;

internal static class Caption
{
    internal static string Title(Phase phase, bool zh) => phase switch
    {
        Phase.Incoming => zh ? "来袭：" : "Incoming: ",
        Phase.Forecast => zh ? "预计：" : "Forecast: ",
        Phase.NoTarget => zh ? "暂无目标" : "No target",
        _ => ""
    };

    // Planet names are player input and may contain markup or line breaks.
    internal static string Clean(string name) => (name ?? "").Replace('<', '＜').Replace('>', '＞')
        .Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();

    internal static string WithStar(string name, string star)
    {
        if (string.IsNullOrEmpty(star) || name.IndexOf(star, StringComparison.OrdinalIgnoreCase) >= 0) return name;
        return name.Length == 0 ? star : name + " · " + star;
    }

    internal static string Detail(Phase phase, bool zh, List<string> names, string star)
    {
        string title = Title(phase, zh);
        if (names.Count == 0) return WithStar(title, star);
        var text = title + WithStar(Clean(names[0]), star);
        for (int i = 1; i < names.Count; i++) text += "\n" + WithStar(Clean(names[i]), star);
        return text;
    }

    // Keep both ends of a name (in particular the planet number) and never cut
    // through a surrogate pair. Called only when the destination changes.
    internal static string Fit(string prefix, string name, string suffix, Func<string, bool> fits)
    {
        string full = prefix + name + suffix;
        if (fits(full)) return full;
        int[] starts = StringInfo.ParseCombiningCharacters(name);
        int lo = 0, hi = starts.Length - 1;
        string best = prefix + "…" + suffix;
        while (lo <= hi)
        {
            int keep = (lo + hi) / 2;
            int tail = keep / 2;
            string test = prefix + name.Substring(0, starts[keep - tail]) + "…" +
                (tail == 0 ? "" : name.Substring(starts[starts.Length - tail])) + suffix;
            if (fits(test)) { best = test; lo = keep + 1; }
            else hi = keep - 1;
        }
        return best;
    }
}
