using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutoMiner;

// One notice is shown at a time. Native UIRealtimeTip objects float at the
// pointer independently, so search -> placement -> grid summaries otherwise
// overlap when they arrive on different frames. Queue lines, reveal the next
// after one second and hide the previous one first so the cadence never stacks.
internal sealed class HudNoticeQueue
{
    internal const float IntervalSeconds = 1f;
    internal const int MaxPending = 8;

    internal readonly struct Item
    {
        internal readonly string Text;
        internal readonly bool Sound;

        internal Item(string text, bool sound)
        {
            Text = text;
            Sound = sound;
        }
    }

    private readonly Queue<Item> pending = new();
    private float nextAt = float.NegativeInfinity;

    internal int Count => pending.Count;

    // HUD lines use no closing sentence punctuation; internal punctuation is
    // kept. A plain ellipsis is not treated as a closing period.
    internal static string CleanLine(string raw)
    {
        if (raw == null) return string.Empty;
        var line = raw.Trim();
        while (line.Length > 0)
        {
            var last = line[line.Length - 1];
            if (last == '。' || last == '．')
            {
                line = line.Substring(0, line.Length - 1).TrimEnd();
                continue;
            }
            if (last == '.' && (line.Length < 2 || line[line.Length - 2] != '.'))
            {
                line = line.Substring(0, line.Length - 1).TrimEnd();
                continue;
            }
            break;
        }
        return line;
    }

    internal void Enqueue(string message)
    {
        if (string.IsNullOrEmpty(message)) return;
        var first = true;
        foreach (var raw in message.Split('\n'))
        {
            var line = CleanLine(raw);
            if (line.Length == 0) continue;
            pending.Enqueue(new Item(line, first));
            first = false;
            while (pending.Count > MaxPending) pending.Dequeue();
        }
    }

    internal bool TryDequeue(float now, out Item item)
    {
        item = default;
        if (pending.Count == 0 || now < nextAt) return false;
        item = pending.Dequeue();
        nextAt = now + IntervalSeconds;
        return true;
    }

    internal void Reset()
    {
        pending.Clear();
        nextAt = float.NegativeInfinity;
    }
}

internal static class HudNotice
{
    private static readonly HudNoticeQueue queue = new();
    private static UIRealtimeTip activeTip;
    private static bool trackWarningLogged;

    internal static int PendingCount => queue.Count;

    internal static void Enqueue(string message)
    {
        queue.Enqueue(message);
        Flush();
    }

    internal static void Tick()
    {
        if (queue.Count > 0) Flush();
    }

    internal static void Clear()
    {
        queue.Reset();
        if (activeTip != null && activeTip.gameObject != null) activeTip.gameObject.SetActive(false);
        activeTip = null;
        trackWarningLogged = false;
    }

    private static void Flush()
    {
        var ui = UIRoot.instance?.uiGame;
        if (ui == null || !ui.active || ui.generalTips == null) return;
        if (activeTip != null && !activeTip.gameObject.activeSelf) activeTip = null;
        if (!queue.TryDequeue(Time.unscaledTime, out var item)) return;

        if (activeTip != null && activeTip.gameObject != null) activeTip.gameObject.SetActive(false);
        var activeBefore = new HashSet<int>();
        foreach (var tip in ui.generalTips.GetComponentsInChildren<UIRealtimeTip>(true))
            if (tip != null && tip.gameObject != null && tip.gameObject.activeSelf)
                activeBefore.Add(tip.GetInstanceID());

        UIRealtimeTip.Popup(item.Text, item.Sound);

        activeTip = null;
        foreach (var tip in ui.generalTips.GetComponentsInChildren<UIRealtimeTip>(true))
        {
            if (tip == null || tip.gameObject == null || !tip.gameObject.activeSelf) continue;
            if (activeBefore.Contains(tip.GetInstanceID())) continue;
            if (tip.textComp != null && tip.textComp.text == item.Text)
            {
                activeTip = tip;
                break;
            }
        }
        if (activeTip == null && !trackWarningLogged)
        {
            trackWarningLogged = true;
            AutoMinerPlugin.Warn("Could not track the native HUD tip; notice spacing may be less reliable.");
        }
    }
}
