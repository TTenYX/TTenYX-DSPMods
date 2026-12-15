using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx.Configuration;
using BepInEx;
using UnityEngine;

namespace IconFix
{
    /// <summary>
    /// 全量导出：遍历选取器各标签页对应的原型表（通用信号 / 矿脉 / 物品含建筑页 / 配方 / 科技），
    /// 把每个图标的贴图导出 PNG，并用 LDB.signals.IconTag(统一信号ID, bool) 生成文本代码。
    /// 统一信号 ID 换算走 SignalProtoSet.SignalId：signal/item 原值、vein+12000、recipe+20000、tech+40000。
    /// 触发：配置热键（默认 F10，读档进游戏后按一下；F11 与游戏原版快捷键冲突）或 AutoDumpOnLoad（读档后自动执行一次）。
    /// 输出目录：BepInEx/plugins/IconFix-Icons/（icons.tsv + icons.md + png/*.png）。
    /// MOD 注册的残缺信号（无 IconTag 且无 IconPath，如某 MOD 的 301-306）自动跳过，不计入导出。
    /// 原型表数组与贴图成员不做编译期硬绑定：运行时按元素类型/成员名反射查找（含基类链）。
    /// </summary>
    internal static class IconExport
    {
        private const int MaxAutoAttempts = 12;

        internal static ConfigEntry<string> Hotkey;
        internal static ConfigEntry<bool> AutoDumpOnLoad;

        private static float _elapsed;
        private static int _autoAttempts;
        private static bool _done;
        private static int _preloadErrLogged;

        public static void Bind(ConfigFile config)
        {
            Hotkey = config.Bind(
                "Export",
                "Hotkey",
                "F10",
                "Press this key in game to export every signal icon (PNG + code table) to BepInEx/plugins/IconFix-Icons. Can be pressed repeatedly. (F11 is a vanilla game key; F8 is taken by HitchDoctor/dspfx.)\n" +
                "在游戏中按下该键，导出全部信号图标（PNG + 代码表）到 BepInEx/plugins/IconFix-Icons，可重复按。F11 与游戏原版快捷键冲突，F8 已被 HitchDoctor/dspfx 占用。");
            AutoDumpOnLoad = config.Bind(
                "Export",
                "AutoDumpOnLoad",
                false,
                "When on, run the export automatically a few seconds after a save is loaded (menu export would only yield placeholder colors; for unattended collection).\n" +
                "开启后，读档/新开存档进入游戏数秒后自动执行一次导出（主菜单导出只会得到占位色块；用于无人值守收集）。");
        }

        public static void Tick()
        {
            var dataReady = InGame();
            if (Hotkey != null && !string.IsNullOrWhiteSpace(Hotkey.Value)
                && Enum.TryParse(Hotkey.Value.Trim(), true, out KeyCode key)
                && Input.GetKeyDown(key))
            {
                if (!dataReady)
                {
                    IconFixPlugin.Log.LogWarning("[export] 请先读档/新开一个存档进入游戏（落到星球后导出的才是真图标，主菜单图集未加载）");
                    return;
                }
                RunDump("hotkey");
                return;
            }
            if (AutoDumpOnLoad == null || !AutoDumpOnLoad.Value || _done || !dataReady)
            {
                return;
            }
            _elapsed += Time.unscaledDeltaTime;
            if (_elapsed < 5f)
            {
                return;
            }
            _elapsed = 0f;
            _autoAttempts++;
            if (_autoAttempts > MaxAutoAttempts)
            {
                _done = true;
                IconFixPlugin.Log.LogWarning("[export] 自动导出放弃：进入游戏后多次尝试仍未凑齐原型表");
                return;
            }
            RunDump("auto");
        }

        /// <summary>是否已进入游戏（读档/新开存档落到星球上）；主菜单只有空壳数据，图集无内容。</summary>
        private static bool InGame()
        {
            try
            {
                return GameMain.localPlanet != null;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>沿实例类型链找 T[] 字段（字段名不依赖编译期假设）。</summary>
        private static T[] FindArray<T>(object set) where T : class
        {
            for (var t = set.GetType(); t != null && t != typeof(object); t = t.BaseType)
            {
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (f.FieldType == typeof(T[]))
                    {
                        var arr = f.GetValue(set) as T[];
                        if (arr != null && arr.Length > 0)
                        {
                            return arr;
                        }
                    }
                }
            }
            return null;
        }

        /// <summary>按常见成员名找原型上的 Sprite（属性/字段，含基类链）。</summary>
        private static Sprite IconSpriteOf(object proto)
        {
            var t = proto.GetType();
            while (t != null && t != typeof(object))
            {
                foreach (var member in new[] { "iconSprite", "IconSprite", "icon" })
                {
                    var prop = t.GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (prop != null && prop.PropertyType == typeof(Sprite))
                    {
                        return prop.GetValue(proto) as Sprite;
                    }
                    var fld = t.GetField(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (fld != null && fld.FieldType == typeof(Sprite))
                    {
                        return fld.GetValue(proto) as Sprite;
                    }
                }
                t = t.BaseType;
            }
            return null;
        }

        /// <summary>信号 id 的文本代码；空码/失败返回空串（不影响其它行）。</summary>
        private static string TagOf(int id, bool withName)
        {
            try
            {
                var tag = LDB.signals.IconTag(id, withName);
                // 无 IconTag 的信号（如 301-306）会得到 "\;"（空码），视为无效
                if (string.IsNullOrEmpty(tag) || tag == "\\;" || tag == "\\-;")
                {
                    return string.Empty;
                }
                return tag;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static void RunDump(string trigger)
        {
            // 组名 →（统一信号 ID 类型, 原型表）；组顺序即选取器标签页顺序，建筑页来自物品表 GridIndex 2xxx。
            // IconTag 用统一信号 ID 空间：signal/item 原值，vein+12000、recipe+20000、tech+40000。
            var groups = new List<Tuple<string, ESignalType, Array>>();
            groups.Add(Tuple.Create<string, ESignalType, Array>("signal", ESignalType.None, FindArray<SignalProto>(LDB.signals)));
            groups.Add(Tuple.Create<string, ESignalType, Array>("vein", ESignalType.Vein, FindArray<VeinProto>(LDB.veins)));
            groups.Add(Tuple.Create<string, ESignalType, Array>("item", ESignalType.Item, FindArray<ItemProto>(LDB.items)));
            groups.Add(Tuple.Create<string, ESignalType, Array>("recipe", ESignalType.Recipe, FindArray<RecipeProto>(LDB.recipes)));
            groups.Add(Tuple.Create<string, ESignalType, Array>("tech", ESignalType.Tech, FindArray<TechProto>(LDB.techs)));
            var missing = groups.Skip(1).Where(g => g.Item3 == null).Select(g => g.Item1).ToList();
            if (missing.Count > 0)
            {
                if (trigger == "hotkey")
                {
                    IconFixPlugin.Log.LogWarning($"[export] 原型表缺失：{string.Join("/", missing)}（请先读档进入游戏再按）");
                }
                return; // auto 模式留给下一轮重试
            }

            try
            {
                var outDir = Path.Combine(Paths.PluginPath, "IconFix-Icons");
                var pngDir = Path.Combine(outDir, "png");
                if (Directory.Exists(pngDir))
                {
                    Directory.Delete(pngDir, true);
                }
                Directory.CreateDirectory(pngDir);

                var usedNames = new HashSet<string>();
                var rows = new List<string[]>();
                var pngCount = 0;
                var nullSprite = 0;
                var skippedSignals = 0;

                foreach (var group in groups)
                {
                    var arr = group.Item3;
                    if (arr == null)
                    {
                        continue;
                    }
                    foreach (var obj in arr)
                    {
                        var p = obj as Proto;
                        if (p == null)
                        {
                            continue;
                        }
                        // MOD 注册的残缺信号（无 IconTag 且无 IconPath，如某 MOD 加的 301-306）直接跳过，不计入导出
                        if (group.Item2 == ESignalType.None && p is SignalProto brokenSig
                            && string.IsNullOrEmpty(brokenSig.IconTag) && string.IsNullOrEmpty(brokenSig.IconPath))
                        {
                            skippedSignals++;
                            continue;
                        }
                        var preloaded = false;
                        try
                        {
                            // 各类型都有 Preload()（懒加载图标贴图）；SignalProto/TechProto/VeinProto 无参，
                            // ItemProto/RecipeProto 是 Preload(int _index)。反射按参数个数补默认值。
                            var pt = obj.GetType();
                            while (pt != null && pt != typeof(object))
                            {
                                var pm = pt.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                                    .FirstOrDefault(m => m.Name == "Preload");
                                if (pm != null)
                                {
                                    var pars = pm.GetParameters();
                                    var args = pars.Select(p2 => p2.ParameterType.IsValueType ? Activator.CreateInstance(p2.ParameterType) : null).ToArray();
                                    pm.Invoke(obj, args);
                                    preloaded = true;
                                    break;
                                }
                                pt = pt.BaseType;
                            }
                        }
                        catch (Exception pe)
                        {
                            if (_preloadErrLogged < 6)
                            {
                                _preloadErrLogged++;
                                IconFixPlugin.Log.LogWarning($"[export] Preload 异常 {obj.GetType().Name}#{p.ID}: {pe.InnerException?.Message ?? pe.Message}");
                            }
                        }
                        var sprite = IconSpriteOf(obj);
                        if (sprite == null && !preloaded && _preloadErrLogged < 6)
                        {
                            _preloadErrLogged++;
                            IconFixPlugin.Log.LogWarning($"[export] 无 Preload 方法且无贴图: {obj.GetType().Name}#{p.ID}");
                        }
                        var unifiedId = SignalProtoSet.SignalId(group.Item2, p.ID);
                        // 物品表按 GridIndex 分：2xxx 是选取器「建筑」页，其余进「物品」页
                        var rowGroup = group.Item1;
                        if (group.Item2 == ESignalType.Item && p is ItemProto ip && ip.GridIndex / 1000 == 2)
                        {
                            rowGroup = "building";
                        }
                        // 空码一律写明原因，不造假码：残缺信号已在循环头跳过，
                        // 其余空码 = 游戏数据本就无文本码（如普通配方、隐藏原型科技 3301-3306）
                        var pureTag = TagOf(unifiedId, false);
                        var namedTag = pureTag.Length > 0 ? TagOf(unifiedId, true) : string.Empty;
                        var remark = string.Empty;
                        if (pureTag.Length == 0)
                        {
                            remark = "游戏数据无 IconTag";
                        }
                        var pngName = string.Empty;
                        var bytes = SpritePng(sprite);
                        if (bytes != null)
                        {
                            pngName = UniquePngName(usedNames, rowGroup, p.ID, p.SID, pngDir);
                            File.WriteAllBytes(Path.Combine(pngDir, pngName), bytes);
                            pngCount++;
                        }
                        else
                        {
                            nullSprite++;
                        }

                        var tex = sprite != null && sprite.texture != null ? sprite.texture : null;
                        rows.Add(new[]
                        {
                            rowGroup,
                            p.ID.ToString(),
                            unifiedId.ToString(),
                            p.SID ?? string.Empty,
                            p.Name ?? string.Empty,
                            p.name ?? string.Empty,
                            pureTag,
                            namedTag,
                            (tex != null ? $"{tex.width}x{tex.height}" : string.Empty),
                            pngName,
                            remark,
                        });
                    }
                }

                File.WriteAllText(Path.Combine(outDir, "icons.tsv"), Tsv(rows), new UTF8Encoding(true));
                File.WriteAllText(Path.Combine(outDir, "icons.md"), Markdown(rows), new UTF8Encoding(true));
                if (trigger == "auto")
                {
                    _done = true;   // 自动模式成功一次即停；热键模式不锁，可反复导出
                }
                var flagged = rows.Count(r => !string.IsNullOrEmpty(r[10]));
                IconFixPlugin.Log.LogInfo(
                    $"[export] 完成（{trigger}）：{rows.Count} 行（标注 {flagged}），PNG {pngCount} 张（无贴图 {nullSprite}），跳过无数据信号 {skippedSignals}，目录 {outDir}");
            }
            catch (Exception e)
            {
                IconFixPlugin.Log.LogError($"[export] 导出失败：{e}");
                if (trigger == "auto")
                {
                    _done = true;
                }
            }
        }

        private static string UniquePngName(HashSet<string> used, string group, int id, string sid, string pngDir)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var clean = new string((sid ?? string.Empty).Select(c => invalid.Contains(c) ? '_' : c).ToArray());
            var baseName = string.IsNullOrWhiteSpace(clean) ? $"{group}_{id}" : $"{id}_{clean}";
            var name = baseName + ".png";
            var i = 2;
            while (used.Contains(name) || File.Exists(Path.Combine(pngDir, name)))
            {
                name = $"{baseName}_{i++}.png";
            }
            used.Add(name);
            return name;
        }

        private static byte[] SpritePng(Sprite sprite)
        {
            if (sprite == null || sprite.texture == null || sprite.rect.width < 1 || sprite.rect.height < 1)
            {
                return null;
            }
            var w = (int)sprite.rect.width;
            var h = (int)sprite.rect.height;
            var tex = sprite.texture;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            var prev = RenderTexture.active;
            // 用 Blit 子区域拷贝（scale/offset），不用 GL 即时模式——
            // GL.PushMatrix 在 Update 里调用会撑爆矩阵栈（Matrix stack full depth reached）
            Graphics.Blit(tex, rt, new Vector2(sprite.textureRect.width / tex.width, sprite.textureRect.height / tex.height), new Vector2(sprite.textureRect.x / tex.width, sprite.textureRect.y / tex.height));
            RenderTexture.active = rt;
            var outTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            outTex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            outTex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var png = outTex.EncodeToPNG();
            UnityEngine.Object.Destroy(outTex);
            return png;
        }

        private static string Tsv(List<string[]> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine("组别\tID\t统一ID\tSID\t英文名\t显示名\t纯图标码\t带名称码\t贴图尺寸\tPNG文件\t备注");
            foreach (var r in rows)
            {
                for (var i = 0; i < r.Length; i++)
                {
                    if (i > 0)
                    {
                        sb.Append('\t');
                    }
                    sb.Append((r[i] ?? string.Empty).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '));
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private static string Markdown(List<string[]> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# 游戏信号图标总表（IconFix 导出）");
            sb.AppendLine();
            sb.AppendLine("| 组 | ID | 显示名 | 图标代码（纯） | 图标代码（带名） | PNG |");
            sb.AppendLine("| --- | --- | --- | --- | --- | --- |");
            foreach (var r in rows)
            {
                var group = Escape(r[0]);
                var id = Escape(r[1]);
                var name = Escape(r[5]);
                var code = Escape(r[6]);
                var codeNamed = Escape(r[7]);
                var png = string.IsNullOrEmpty(r[9]) ? string.Empty : Escape("png/" + r[9]);
                sb.AppendLine($"| {group} | {id} | {name} | `{code}` | `{codeNamed}` | {png} |");
            }
            return sb.ToString();
        }

        private static string Escape(string s)
        {
            return (s ?? string.Empty).Replace('|', '¦').Replace('\n', ' ').Replace('\r', ' ');
        }
    }
}
