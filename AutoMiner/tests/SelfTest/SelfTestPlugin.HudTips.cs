using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace AutoMiner.SelfTest
{
    public sealed partial class SelfTestPlugin
    {
        private static readonly string[] HudExpected =
        {
            "正在搜索矿机位置 · 同矿簇重复按键不会重算 · 最长约 10 秒",
            "已安排 10 台采矿机，累计覆盖 63 点次，不同矿点 22/22",
            "已排 3/3 · 绿模 3 · 白模 0 · 失败 0 · 预计未覆盖 0 台",
            "预计未接入现有电网 1 簇，以建成后为准"
        };

        private int hudPhase, hudFrames, hudMaxActive;
        private float hudStart;
        private bool hudShot;
        private string hudLast = "";
        private Vector2 hudShotAnchor;
        private readonly List<string> hudSeen = new();
        private readonly List<float> hudSeenAt = new();
        private readonly List<string> hudProblems = new();

        private void BeginHudTips()
        {
            var panel = LiveField(AutoMinerInstance(), "panel");
            LiveCall(panel, "CloseAtCross");
            SetPanelRequest(false);
            hudPhase = 0;
            hudFrames = 0;
            hudMaxActive = 0;
            hudShot = false;
            hudLast = "";
            hudSeen.Clear();
            hudSeenAt.Clear();
            hudProblems.Clear();
            hudStart = Time.unscaledTime;
            CallHud("Clear");
            stage = Stage.HudTips;
        }

        private static void CallHud(string method, params object[] args)
        {
            var type = ResolveType("AutoMiner.HudNotice");
            var call = type.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (call == null) throw new MissingMethodException(type.FullName + "." + method);
            call.Invoke(null, args);
        }

        private static void NotifyHud(string chinese, string english)
        {
            var type = ResolveType("AutoMiner.AutoMinerPlugin");
            var call = type.GetMethod("Notify", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (call == null) throw new MissingMethodException(type.FullName + ".Notify");
            call.Invoke(null, new object[] { chinese, english });
        }

        private static List<string> ActiveHudTexts()
        {
            var ui = UIRoot.instance?.uiGame;
            if (ui == null || !ui.active || ui.generalTips == null) return new List<string>();
            return ui.generalTips.GetComponentsInChildren<UIRealtimeTip>(false)
                .Where(tip => tip != null && tip.gameObject != null && tip.gameObject.activeSelf &&
                    tip.textComp != null && !string.IsNullOrEmpty(tip.textComp.text))
                .Select(tip => tip.textComp.text).ToList();
        }

        // The private window can open away from the desktop pointer. Position
        // the captured tip inside the viewport so the screenshot proves the
        // single-line rendering; production anchoring stays at the pointer.
        private static bool PlaceHudTipForShot(string text, out Vector2 anchor)
        {
            anchor = default;
            var ui = UIRoot.instance?.uiGame;
            if (ui == null || ui.generalTips == null) return false;
            var panel = ui.generalTips.panelRect;
            anchor = new Vector2(panel.width * 0.32f, panel.height * 0.48f);
            foreach (var tip in ui.generalTips.GetComponentsInChildren<UIRealtimeTip>(false))
            {
                if (tip == null || tip.textComp == null || tip.textComp.text != text) continue;
                tip.rectTrans.anchoredPosition = anchor;
                var wanted = typeof(UIRealtimeTip).GetField("posWanted", BindingFlags.Instance | BindingFlags.NonPublic);
                if (wanted == null) return false;
                wanted.SetValue(tip, anchor);
                return true;
            }
            return false;
        }

        private void RunHudTips()
        {
            if (!IsIsolatedHotkeyRun())
            {
                stage = Stage.Hotkeys;
                return;
            }
            switch (hudPhase)
            {
                case 0:
                    if (UIRoot.instance?.uiGame == null || !UIRoot.instance.uiGame.active) return;
                    if (ActiveHudTexts().Count > 0 && Time.unscaledTime < hudStart + 2f) return;
                    CallHud("Clear");
                    hudStart = Time.unscaledTime;
                    hudPhase = 1;
                    hudFrames = 0;
                    NotifyHud(HudExpected[0],
                        "Searching for miner sites · Repeating the same deposit keeps its place · up to about 10 seconds");
                    break;
                case 1:
                    ++hudFrames;
                    if (hudFrames == 2)
                        NotifyHud(HudExpected[1],
                            "Queued 10 mining machines, 63 total bindings, 22/22 distinct nodes");
                    if (hudFrames < 4) return;
                    NotifyHud(
                        "已排 3/3 · 绿模 3 · 白模 0 · 失败 0 · 预计未覆盖 0 台\n预计未接入现有电网 1 簇，以建成后为准。",
                        "Queued 3/3 · Funded 3 · White 0 · Failed 0 · Est. uncovered 0\n" +
                        "Est. unlinked deposits: 1. Check after construction.");
                    hudPhase = 2;
                    hudFrames = 0;
                    break;
                case 2:
                    SampleHudTips();
                    break;
                case 3:
                    if (++hudFrames < 15) return;
                    FinishHudTips();
                    break;
            }
        }

        private void SampleHudTips()
        {
            var active = ActiveHudTexts();
            hudMaxActive = Math.Max(hudMaxActive, active.Count);
            foreach (var text in active)
                if (text.Contains("\n")) hudProblems.Add("multiline:" + text.Replace("\n", " | "));

            if (active.Count == 1)
            {
                var text = active[0];
                if (text != hudLast)
                {
                    if (hudSeenAt.Count > 0)
                    {
                        var gap = Time.unscaledTime - hudStart - hudSeenAt[hudSeenAt.Count - 1];
                        if (gap < 0.8f || gap > 1.3f) hudProblems.Add($"gap={gap:F2}s before {text}");
                    }
                    hudSeen.Add(text);
                    hudSeenAt.Add(Time.unscaledTime - hudStart);
                    hudLast = text;
                    if (text == HudExpected[1] && !hudShot)
                    {
                        if (PlaceHudTipForShot(text, out var anchor))
                        {
                            ScreenShot("live-hud-tip-single.png");
                            hudShotAnchor = anchor;
                            hudShot = true;
                        }
                    }
                }
            }
            else if (active.Count > 1)
            {
                hudProblems.Add("overlap:" + string.Join(" | ", active));
            }

            if (hudSeen.Count >= HudExpected.Length)
            {
                hudPhase = 3;
                hudFrames = 0;
            }
        }

        private void FinishHudTips()
        {
            var ordered = hudSeen.SequenceEqual(HudExpected);
            var gaps = new List<float>();
            for (var i = 1; i < hudSeenAt.Count; ++i) gaps.Add(hudSeenAt[i] - hudSeenAt[i - 1]);
            var clean = hudSeen.All(text => !text.EndsWith("。") && !text.EndsWith(".") && !text.Contains("\n"));
            var ok = ordered && hudMaxActive == 1 && clean && hudProblems.Count == 0 && gaps.All(gap => gap >= 0.8f && gap <= 1.3f);
            Record("hud tip serial timing", ok,
                $"seen={string.Join(" | ", hudSeen)}; at={string.Join(",", hudSeenAt.Select(v => v.ToString("F2")))}; " +
                $"maxActive={hudMaxActive}; clean={clean}; problems={string.Join("; ", hudProblems)}");
            Record("hud tip single screenshot", hudShot,
                hudShot ? $"live-hud-tip-single.png captured while the placement summary was shown; viewport anchor={hudShotAnchor}" :
                    "screenshot not captured");
            CallHud("Clear");
            stage = Stage.Hotkeys;
        }
    }
}
