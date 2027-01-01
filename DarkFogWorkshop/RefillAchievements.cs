using System;
using System.Collections.Generic;
using System.Text;
using static DarkFogWorkshop.DarkFogWorkshop;

namespace DarkFogWorkshop
{
    internal static class RefillAchievements
    {
        // 只在玩家打开确认框时读取原版成就面板使用的表；不请求平台同步、不读写账号文件。
        internal static string Warning()
        {
            try
            {
                var system = DSPGame.achievementSystem;
                var history = GameMain.history;
                if (system == null || !system.loaded || history == null ||
                    (system.loadError != AchievementSystem.EAchievementLoadError.NoError &&
                     system.loadError != AchievementSystem.EAchievementLoadError.NoSaveFile))
                    return Unavailable();
                return Describe(LDB.achievements?.dataArray, system.achievements, history.hasUsedPropertyBanAchievement);
            }
            catch (Exception e)
            {
                Log?.LogWarning("[Workshop UI] Cannot check achievements: " + e.Message);
                return Unavailable();
            }
        }

        private static string Unavailable() => Tr(
            "无法核对成就状态。实际扣费可能限制本存档的部分成就。",
            "Achievement status unavailable. Spending may block some achievements in this save.");

        internal static string Describe(AchievementProto[] catalog, Dictionary<int, AchievementState> states, bool restricted)
        {
            if (catalog == null || catalog.Length == 0 || states == null || states.Count == 0) return Unavailable();
            var names = new StringBuilder();
            int count = 0;
            bool incomplete = false;
            foreach (var proto in catalog)
            {
                if (proto == null || proto.AllowUseProperty) continue;
                if (!states.TryGetValue(proto.ID, out var state) || state.id != proto.ID)
                {
                    incomplete = true;
                    continue;
                }
                if (state.unlocked) continue;
                if (string.IsNullOrWhiteSpace(proto.name)) { incomplete = true; continue; }
                names.Append("\n·  ").Append(proto.name);
                ++count;
            }
            if (count == 0) return incomplete ? Unavailable() : Tr(
                "没有尚未解锁且受元数据限制的成就。",
                "No locked achievements are subject to the metadata restriction.");
            string heading = restricted
                ? Tr("本存档已受元数据限制，以下 {0} 项成就无法解锁：",
                    "Metadata already blocks these {0} locked achievements in this save:")
                : Tr("实际扣费后，本存档将无法再解锁以下 {0} 项成就：",
                    "Spending will block these {0} locked achievements in this save:");
            return "<color=#FFAC72BF>" + string.Format(heading, count) + "</color>" + names + "\n" +
                (incomplete ? Tr("部分成就状态无法核对，未列出。", "Unavailable achievement states are not listed.")
                            : Tr("已解锁的成就不受影响。", "Unlocked achievements are unaffected."));
        }
    }
}
