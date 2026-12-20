using System.Collections.Generic;
using BepInEx.Configuration;

namespace BpToolOpt.Config;

internal sealed class OptionDef
{
    internal string Section { get; set; }
    internal string Key { get; set; }
    internal string NameZh { get; set; }
    internal string NameEn { get; set; }
    internal string TipZh { get; set; }
    internal string TipEn { get; set; }
    internal int Order { get; set; }
    internal int Min { get; set; }
    internal int Max { get; set; }
    internal ConfigEntryBase Entry { get; set; }
}

internal static class ModConfig
{
    internal const string SectionInterface = "Interface";
    internal const string SectionEditor = "Editor";
    internal const string SectionBuilding = "Building";
    internal const string SectionTools = "Tools";

    internal const string PageInterface = "TTenYX.DSP.BpToolOpt.settings.interface";
    internal const string PageEditor = "TTenYX.DSP.BpToolOpt.settings.editor";
    internal const string PageBuilding = "TTenYX.DSP.BpToolOpt.settings.building";
    internal const string PageTools = "TTenYX.DSP.BpToolOpt.settings.tools";

    internal static ConfigFile File;
    internal static readonly List<OptionDef> All = new List<OptionDef>();

    // Interface
    internal static ConfigEntry<bool> EnableFolding;
    internal static ConfigEntry<bool> CollapseDescription;
    internal static ConfigEntry<bool> CollapseSizeAnchor;
    internal static ConfigEntry<bool> CollapseFacilities;
    internal static ConfigEntry<bool> CollapseLogistics;
    internal static ConfigEntry<bool> CollapseBeltHints;
    internal static ConfigEntry<bool> CollapseRecipe;
    internal static ConfigEntry<bool> CollapseKeyHints;
    internal static ConfigEntry<bool> ShowKeyHints;
    internal static ConfigEntry<bool> DragSortProperties;
    internal static ConfigEntry<bool> RememberBrowserFolder;
    internal static ConfigEntry<bool> KeepBlueprintDescription;
    internal static ConfigEntry<bool> CameraToggle;
    internal static ConfigEntry<bool> MoveBlueprintsByDrag;

    // Editor
    internal static ConfigEntry<bool> RecipeEditing;
    internal static ConfigEntry<bool> LogisticsEditing;
    internal static ConfigEntry<bool> BeltHintEditing;
    internal static ConfigEntry<bool> TierEditing;
    internal static ConfigEntry<bool> SizeAnchorEditing;
    internal static ConfigEntry<bool> AxisLock;
    internal static ConfigEntry<bool> GridControl;
    internal static ConfigEntry<bool> ResetOnBuildModeExit;
    internal static ConfigEntry<bool> MirrorBlueprints;
    internal static ConfigEntry<bool> BlueprintOnGasGiants;
    internal static ConfigEntry<bool> PasteLockedRecipes;
    internal static ConfigEntry<bool> DragRemove;
    internal static ConfigEntry<bool> DragRemoveExcludeStations;
    internal static ConfigEntry<bool> FactoryUndo;
    internal static ConfigEntry<int> UndoMaxHistory;
    internal static ConfigEntry<bool> UndoExcludeStations;
    internal static ConfigEntry<bool> ShowUndoClearedMessage;

    internal static void Bind(ConfigFile config)
    {
        File = config;
        All.Clear();

        EnableFolding = AddBool(SectionInterface, "EnableFolding", true, 10,
            "启用五区折叠", "Enable five-section folding",
            "为蓝图介绍、大小和锚点、包含设施、物流、腰带提示、配方和按键绑定提示添加折叠标题。",
            "Adds fold headers for blueprint description, size and anchor, facilities, logistics, belt hints, recipes and key-binding hints.");
        CollapseDescription = AddBool(SectionInterface, "CollapseDescription", false, 11,
            "折叠「蓝图介绍」", "Collapse blueprint description",
            "点击标题上的箭头切换；默认展开。", "Switch from the arrow on the heading; expanded by default.");
        CollapseSizeAnchor = AddBool(SectionInterface, "CollapseSizeAnchor", false, 12,
            "折叠「蓝图大小和锚点」", "Collapse size and anchor",
            "点击标题上的箭头切换；默认展开。", "Switch from the arrow on the heading; expanded by default.");
        CollapseFacilities = AddBool(SectionInterface, "CollapseFacilities", false, 13,
            "折叠「包含设施」", "Collapse included facilities",
            "点击标题上的箭头切换；默认展开。", "Switch from the arrow on the heading; expanded by default.");
        CollapseLogistics = AddBool(SectionInterface, "CollapseLogistics", false, 14,
            "折叠「物流」", "Collapse logistics",
            "点击标题上的箭头切换；默认展开。", "Switch from the arrow on the heading; expanded by default.");
        CollapseBeltHints = AddBool(SectionInterface, "CollapseBeltHints", false, 15,
            "折叠「腰带提示」", "Collapse belt hints",
            "点击标题上的箭头切换；默认展开。", "Switch from the arrow on the heading; expanded by default.");
        CollapseRecipe = AddBool(SectionInterface, "CollapseRecipe", false, 16,
            "折叠「配方」", "Collapse recipes",
            "点击标题上的箭头切换；默认展开。", "Switch from the arrow on the heading; expanded by default.");
        CollapseKeyHints = AddBool(SectionInterface, "CollapseKeyHints", true, 17,
            "折叠「按键绑定提示」", "Collapse key binding hints",
            "快捷键列表默认收起；可点标题展开。",
            "The shortcut list starts collapsed; click the heading to expand.");
        ShowKeyHints = AddBool(SectionInterface, "ShowKeyHints", true, 18,
            "按键绑定提示", "Key binding hints",
            "在蓝图检查器里显示可折叠的快捷键列表。",
            "Show the collapsible shortcut list in the blueprint inspector.");
        DragSortProperties = AddBool(SectionInterface, "DragSortProperties", true, 19,
            "属性行拖动排序", "Drag-sort blueprint properties",
            "在蓝图库右侧编辑面板悬停属性行，按住行右端的拖动区上下拖动可调整属性顺序；保存后写入蓝图。",
            "In the Blueprint Browser inspector, hover a property row and drag the zone at its right end to reorder properties; the vanilla Save button writes the new order.");
        RememberBrowserFolder = AddBool(SectionInterface, "RememberBrowserFolder", true, 22,
            "记住浏览目录", "Remember browser folder",
            "重新打开蓝图库时回到上次目录，新建蓝图也使用该目录。",
            "Reopen the blueprint browser at its last folder and use that folder for new blueprints.");
        KeepBlueprintDescription = AddBool(SectionInterface, "KeepBlueprintDescription", true, 23,
            "覆盖时保留介绍和图标", "Keep description and icons on overwrite",
            "把蓝图字符串粘贴到已有蓝图时，按住 Shift 保留介绍与图标。",
            "Hold Shift when pasting a blueprint string into an existing blueprint to keep its description and icons.");
        CameraToggle = AddBool(SectionInterface, "CameraToggle", true, 24,
            "第三人称蓝图视角", "Third-person blueprint view",
            "在蓝图模式用 J 在第三人称与上帝视角之间切换。",
            "Use J while in blueprint mode to toggle third-person and god view.");
        MoveBlueprintsByDrag = AddBool(SectionInterface, "MoveBlueprintsByDrag", true, 25,
            "拖拽移动蓝图", "Drag to move blueprints",
            "在蓝图浏览器中把蓝图或文件夹拖到目标文件夹（或上方路径）后松手。",
            "Drag a blueprint or folder onto a target folder (or an address breadcrumb) in the browser and release.");
        RecipeEditing = AddBool(SectionEditor, "RecipeEditing", true, 110,
            "配方编辑", "Recipe editing",
            "在蓝图检查器显示配方面板，左键替换所选配方。",
            "Show the recipe panel in the blueprint inspector and replace the selected recipe on click.");
        LogisticsEditing = AddBool(SectionEditor, "LogisticsEditing", true, 111,
            "物流物品编辑", "Logistics item editing",
            "在蓝图检查器显示物流面板，左键替换所选物流物品。",
            "Show the logistics panel in the blueprint inspector and replace the selected item on click.");
        BeltHintEditing = AddBool(SectionEditor, "BeltHintEditing", true, 112,
            "腰带提示编辑", "Belt hint editing",
            "在蓝图检查器显示腰带提示面板，左键替换所选提示。",
            "Show the belt hint panel in the blueprint inspector and replace the selected hint on click.");
        TierEditing = AddBool(SectionEditor, "TierEditing", true, 113,
            "建筑等级替换", "Building tier replacement",
            "在“包含设施”里左键建筑图标，循环替换为同级建筑。",
            "Click a building icon in Included facilities to cycle to another tier.");
        SizeAnchorEditing = AddBool(SectionEditor, "SizeAnchorEditing", true, 114,
            "蓝图大小和锚点", "Blueprint size and anchor",
            "允许编辑蓝图大小，并在蓝图检查器中保存锚点位置。",
            "Allow editing blueprint dimensions and saving an anchor position in the inspector.");
        AxisLock = AddBool(SectionEditor, "AxisLock", true, 120,
            "经纬度轴锁", "Latitude / longitude axis lock",
            "在蓝图、建造和改造模式用 Ctrl+T / Ctrl+G 锁定经度或纬度。",
            "Lock longitude or latitude with Ctrl+T / Ctrl+G in blueprint, build and reform modes.");
        GridControl = AddBool(SectionEditor, "GridControl", true, 121,
            "网格捕捉偏移", "Grid snap offset",
            "用 Ctrl+B 在鼠标指向处设定网格捕捉偏移；蓝图、建造和改造共用。",
            "Use Ctrl+B to set a grid snap offset at the cursor; shared by blueprint, build and reform.");
        ResetOnBuildModeExit = AddBool(SectionEditor, "ResetOnBuildModeExit", true, 122,
            "退出时重置轴锁和偏移", "Reset locks on exit",
            "退出蓝图粘贴模式时重置轴锁与网格偏移状态。",
            "Reset axis locks and grid offset when the blueprint paste mode closes.");
        MirrorBlueprints = AddBool(SectionEditor, "MirrorBlueprints", true, 123,
            "蓝图镜像", "Blueprint mirroring",
            "用 Shift+T 经向镜像、Shift+G 纬向镜像当前蓝图预览。",
            "Mirror the current blueprint preview along longitude (Shift+T) or latitude (Shift+G).");
        BlueprintOnGasGiants = AddBool(SectionEditor, "BlueprintOnGasGiants", true, 124,
            "允许蓝图用于气态巨星", "Allow blueprints on gas giants",
            "允许在气态巨星和冰巨星上放置蓝图；非气态建筑会被拒绝。",
            "Allow placing blueprints on gas and ice giants; buildings that cannot work there are refused.");
        PasteLockedRecipes = AddBool(SectionEditor, "PasteLockedRecipes", true, 125,
            "粘贴未解锁配方", "Paste locked recipes",
            "装配机、研究站可保留尚未解锁的配方设置，解锁前不会工作。",
            "Assemblers and labs may keep recipes that are not unlocked yet; they stay idle until unlocked.");
        DragRemove = AddBool(SectionEditor, "DragRemove", true, 126,
            "框选拆除", "Drag remove",
            "在拆除模式按 F3 切换到框选拆除，拖出范围后拆除其中建筑。",
            "Press F3 in dismantle mode to switch to drag remove and dismantle buildings inside a dragged area.");
        DragRemoveExcludeStations = AddBool(SectionEditor, "DragRemoveExcludeStations", true, 127,
            "框选拆除排除物流站", "Exclude stations from drag remove",
            "框选拆除时跳过物流运输站和大矿机。",
            "Skip logistics stations and advanced miners when using drag remove.");
        FactoryUndo = AddBool(SectionEditor, "FactoryUndo", true, 128,
            "工厂撤销 / 重做", "Factory undo / redo",
            "记录并撤销/重做建造、拆除、升级和蓝图粘贴操作。",
            "Record and undo/redo build, dismantle, upgrade and blueprint paste actions.");
        UndoMaxHistory = AddInt(SectionEditor, "UndoMaxHistory", 50, 5, 200, 129,
            "撤销历史上限", "Undo history limit",
            "历史条数超过上限时丢弃最旧一条。",
            "Oldest entries are discarded when history exceeds this limit.");
        UndoExcludeStations = AddBool(SectionEditor, "UndoExcludeStations", true, 130,
            "撤销排除物流站操作", "Exclude station actions from undo",
            "撤销和重做跳过涉及物流运输站的操作。",
            "Undo and redo skip actions involving logistics stations.");
        ShowUndoClearedMessage = AddBool(SectionEditor, "ShowUndoClearedMessage", true, 131,
            "清空撤销历史时提示", "Notify when undo history is cleared",
            "离开星球导致撤销历史清空时显示提示。",
            "Show a notice when leaving a planet clears the undo history.");

    }

    private static ConfigEntry<bool> AddBool(string section, string key, bool defaultValue, int order,
        string nameZh, string nameEn, string tipZh, string tipEn)
    {
        var entry = File.Bind(section, key, defaultValue, $"{tipZh}\n{tipEn}");
        All.Add(new OptionDef
        {
            Section = section, Key = key, NameZh = nameZh, NameEn = nameEn,
            TipZh = tipZh, TipEn = tipEn, Order = order, Entry = entry
        });
        return entry;
    }

    private static ConfigEntry<int> AddInt(string section, string key, int defaultValue, int min, int max, int order,
        string nameZh, string nameEn, string tipZh, string tipEn)
    {
        var desc = new ConfigDescription($"{tipZh}\n{tipEn}", new AcceptableValueRange<int>(min, max));
        var entry = File.Bind(section, key, defaultValue, desc);
        All.Add(new OptionDef
        {
            Section = section, Key = key, NameZh = nameZh, NameEn = nameEn,
            TipZh = tipZh, TipEn = tipEn, Order = order, Min = min, Max = max, Entry = entry
        });
        return entry;
    }

    internal static IReadOnlyList<OptionDef> ForSection(string section)
    {
        var list = new List<OptionDef>();
        for (int i = 0; i < All.Count; i++)
        {
            if (All[i].Section == section) list.Add(All[i]);
        }
        return list;
    }
}
