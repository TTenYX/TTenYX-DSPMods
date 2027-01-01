# -*- coding: utf-8 -*-
from pathlib import Path
from openpyxl import Workbook
from openpyxl.styles import Font, PatternFill, Alignment, Border, Side
from openpyxl.worksheet.datavalidation import DataValidation
from openpyxl.formatting.rule import CellIsRule
from openpyxl.utils import get_column_letter

ROOT = Path(__file__).resolve().parents[1]
OUT_XLSX = ROOT / "docs" / "BlueprintPlus-0.1.0-功能验收表.xlsx"
OUT_MD = ROOT / "docs" / "功能验收表.md"

R = [
("A 准备与设置", "A-01", "设置页接入", "打开 DSPCore 的模组设置 → BlueprintPlus", "界面 / 蓝图编辑两组共 30 项设置，名称与说明正常显示"),
("A 准备与设置", "A-02", "按键页接入", "打开 DSPCore 按键页 → BlueprintPlus", "9 个动作全部存在，默认键：J、Ctrl+T、Ctrl+G、Ctrl+B、Shift+T、Shift+G、Ctrl+Z、Shift+Z、F3"),
("A 准备与设置", "A-03", "设置即时生效", "关闭「显示键绑定提示」→ 应用；再开启 → 应用；另改一个值后 Cancel", "应用后开关立即生效，无需重启；Cancel 不改原值"),
("A 准备与设置", "A-04", "折叠状态持久化", "收起「蓝图介绍」→ 关闭并重开蓝图库；退出游戏再进", "两处都保持收起；cfg 写入 CollapseDescription=true"),
("A 准备与设置", "A-05", "热键重绑", "在 DSPCore 按键页把 J 或 Ctrl+Z 改到别的键，再用旧键 / 新键测试", "新键生效，旧键不再触发"),
("B 五区折叠", "B-01", "默认展开", "打开蓝图库，选一个有多区数据的蓝图", "五区都有 ▼ 标题，正文默认展开；键位提示默认收起"),
("B 五区折叠", "B-02", "介绍折叠", "点「▼ 蓝图介绍」标题", "正文与区内操作隐藏，标题保留，后续内容上移；再点恢复"),
("B 五区折叠", "B-03", "大小锚点折叠", "点「▼ 蓝图大小和锚点」标题", "宽度/高度/锚点九宫格隐藏，标题保留；再点恢复"),
("B 五区折叠", "B-04", "设施折叠", "点「▼ 包含设施」标题", "设施计数与设施图标隐藏，后续内容上移；再点恢复"),
("B 五区折叠", "B-05", "物流折叠", "点「▼ 物流」标题", "物流条目隐藏，标题保留；再点恢复"),
("B 五区折叠", "B-06", "腰带提示折叠", "点「▼ 腰带提示」标题", "四个信号图标隐藏，标题保留；再点恢复"),
("B 五区折叠", "B-07", "三入口共享", "在蓝图库 / 复制 / 粘贴三个入口打开检查器，并在其中一处折叠一区", "三处显示同样折叠状态；切换后保持"),
("B 五区折叠", "B-08", "总开关", "设置里把「启用五区折叠」关 → 应用", "折叠标题消失，原版布局恢复；再打开恢复"),
("C 检查器编辑", "C-01", "大小输入", "改宽度/高度（1–999）", "数值/拖动框刷新，范围外被限制"),
("C 检查器编辑", "C-02", "锚点", "点 3×3 锚点中的一个，然后旋转蓝图 / 重新打开", "锚点高亮正确；粘贴时使用该锚点，保存重开仍在"),
("C 检查器编辑", "C-03", "配方替换", "在「配方」区点一个配方图标 → 选择目标配方", "同 recipeId 的建筑替换配方；图标更新，保存后仍有效"),
("C 检查器编辑", "C-04", "物流物品", "在「物流」区点一项 → 选择物品", "对应物流站槽位的物品改变，图标和文字更新"),
("C 检查器编辑", "C-05", "腰带提示修改", "在「腰带提示」区点一个信号图标 → 选新信号", "所有使用旧信号的腰带改为新信号，count 保持"),
("C 检查器编辑", "C-06", "建筑等级替换", "在「包含设施」点一个设施图标 → 选择可升级项", "对应等级的建筑 itemId 被替换；无可用升级时不生效"),
("C 检查器编辑", "C-07", "面板开关", "分别关掉 RecipeEditing / LogisticsEditing / BeltHintEditing / TierEditing / SizeAnchorEditing 后应用", "对应面板隐藏；重新开启恢复"),
("C 检查器编辑", "C-08", "保存持久化", "编辑大小/锚点或配方后保存蓝图，关闭并重开", "改动保留；蓝图可粘贴"),
("D 蓝图库", "D-01", "粘贴按钮", "在蓝图库选中一个蓝图，点顶部新增的粘贴图标", "直接进入该蓝图的粘贴模式"),
("D 蓝图库", "D-02", "记住目录", "进入一个子文件夹，关闭蓝图库再打开", "回到上次的目录"),
("D 蓝图库", "D-03", "保留介绍/图标", "打开已有蓝图，把另一段蓝图字符串粘贴进去时按住 Shift", "原介绍、图标布局保留；松开 Shift 的普通粘贴不保留"),
("D 蓝图库", "D-04", "拖到文件夹", "按住一个蓝图文件拖动到另一个文件夹图标上松手", "文件被移动，列表刷新"),
("D 蓝图库", "D-05", "拖到面包屑", "拖动一个文件夹到上方路径面包屑的上一级", "文件夹移动到该路径，当前列表刷新"),
("D 蓝图库", "D-06", "拖拽防误操作", "拖到同名目录（已有同名项）；把文件夹拖进它自己的子目录", "给出拒绝提示或不变；不覆盖，不把文件夹移进自身"),
("D 蓝图库", "D-07", "相机切换", "进入蓝图粘贴模式，记录视角；按 J，再按 J", "第三人称 ↔ 上帝视角切换；退出重进后行为按当前配置"),
("E 放置辅助", "E-01", "经度轴锁", "在蓝图粘贴模式，鼠标指向地面按 Ctrl+T，移动鼠标；再按一次", "光标被锁在经度线上；第二次解除"),
("E 放置辅助", "E-02", "纬度轴锁", "同上按 Ctrl+G，移动鼠标；再按一次", "光标被锁在纬度线上；第二次解除"),
("E 放置辅助", "E-03", "网格捕捉偏移", "在蓝图/建造/改造模式按 Ctrl+B 记录鼠标处偏移，移动鼠标；再按 Ctrl+B", "捕捉网格整体平移到该点；再按取消"),
("E 放置辅助", "E-04", "退出重置", "开启「退出时重置轴锁和偏移」→ 设置轴锁/偏移 → 退出蓝图粘贴模式再进入", "轴锁与偏移被清空"),
("E 放置辅助", "E-05", "蓝图镜像", "在蓝图粘贴模式按 Shift+T（经向）、Shift+G（纬向）看预览；再按取消", "预览相应镜像（建筑/旋转/区域一起）；关闭时按重置设置复位"),
("E 放置辅助", "E-06", "气态巨星", "去气态/冰巨星：试一份含非 BuildInGas 建筑的蓝图；再试一份只含气态可建建筑的蓝图", "前者提示并拒绝；后者允许预览/粘贴"),
("E 放置辅助", "E-07", "未解锁配方", "粘贴带尚未解锁配方的装配机/研究站；之后解锁该配方", "建筑保留配方但停机，状态文字提示；解锁后开始工作"),
("F 拆除与撤销", "F-01", "框选拆除开关", "进入拆除模式，按 F3；检查鼠标/拆除工具变化；再按 F3", "进入/退出框选拆除状态，可拖选范围"),
("F 拆除与撤销", "F-02", "框选拆除执行", "拆掉范围框覆盖若干建筑，松手", "范围内的建筑被拆除；范围外不受影响"),
("F 拆除与撤销", "F-03", "排除物流站", "打开「框选拆除排除物流站」，框选包含物流站的区域", "物流站/大矿机不拆；关掉后再试会拆"),
("F 拆除与撤销", "F-04", "撤销框选拆除", "刚完成 F-02 后按 Ctrl+Z", "拆掉的建筑恢复；按 Shift+Z 再拆掉"),
("F 拆除与撤销", "F-05", "普通操作撤销/重做", "分别建造一个建筑、拆一个建筑、升级一个建筑、粘贴一份蓝图，随后 Ctrl+Z / Shift+Z", "每类动作可撤销、可重做；撤销后新动作清空重做栈"),
("F 拆除与撤销", "F-06", "历史上限", "把 UndoMaxHistory 设 5→重启→连续做 >5 个动作，然后连按 Ctrl+Z", "最多撤销 5 步，最旧记录被丢弃"),
("F 拆除与撤销", "F-07", "撤销排除物流站", "开启 UndoExcludeStations 后，对含物流站的操作撤销", "涉及物流站的操作不被撤销/重做"),
("F 拆除与撤销", "F-08", "离星清空提示", "做几个可撤销操作 → 去别的星球；看是否提示；再按 Ctrl+Z", "提示历史已清空（若 ShowUndoClearedMessage=true），不能再撤销"),
("G 快捷键提示", "G-01", "快捷键提示面板", "打开蓝图库，点「▶ 键绑定提示」展开", "列出 J / Ctrl+T / Ctrl+G / Ctrl+B / Shift+T / Shift+G / Ctrl+Z / Shift+Z / F3 及说明"),
("G 快捷键提示", "G-02", "显示开关", "设置里关掉 ShowKeyHints 再开", "整个快捷键提示区隐藏/恢复"),
("H 数据与边界", "H-01", "v4 旧蓝图与数据保存", "打开一份 BlueprintTweaks 的 v4 蓝图，设置锚点并保存重开", "v4 内容保留；BlueprintPlus 尾部可读，锚点仍在"),
("H 数据与边界", "H-02", "未知 TLV 不丢", "用带自定义 TLV 的 v4 蓝图，保存一次再打开", "未知 v4 TLV 原样保留（需开发者核对）"),
("H 数据与边界", "H-03", "坏校验块容错", "开发者构造坏 CRC 的蓝图文本并导入", "v4 原数据仍可读，只忽略 BlueprintPlus 块"),
("H 数据与边界", "H-04", "与 BPT 互斥", "启用并加载 BlueprintTweaks 后启动", "BlueprintPlus 提示“未启用”，不双打补丁；BPT 仍可正常加载"),
("H 数据与边界", "H-05", "Nebula 安全模式", "安装并启用 Nebula 主插件（非 API-only）启动", "进入安全隔离提示；不能改蓝图/世界存档"),
]

HEADERS = ["编号", "分组", "功能", "操作步骤", "预期结果", "结果", "备注"]
# ensure group field correct index; rows above first field is group and second id for most
# (some rows have misplaced group field - normalize below)
fixed=[]
for r in R:
    if len(r)==6 and r[0]=="C-02":
        fixed.append(("C 检查器编辑", r[0], r[1], r[2], r[3], r[4]))
    else:
        fixed.append(r)
R=fixed

wb=Workbook()
ws=wb.active; ws.title="使用说明"
ws.sheet_view.showGridLines=False
ws["A1"]="BlueprintPlus 0.1.0 功能验收表"
ws["A1"].font=Font(size=20,bold=True,color="176B87")
ws["A2"]="环境：Dyson Sphere Program 0.10.35.29659 · BepInEx 5.4.17 · DSPCore · TEST profile"
ws["A3"]="建议在一个新的沙盒/测试存档里逐项测试。当前 TEST：BlueprintPlus 0.1.0 已启用，BlueprintTweaks 已停用。"
ws["A4"]="填表方式：在「功能验收」页的『结果』下拉选择「通过 / 失败 / 跳过 / 未测」；『备注』写观察到的现象或复现步骤。"
ws["A5"]="验收前：先打开设置页确认 30 项选项；先打开 DSPCore 按键页确认 9 个热键。"
ws["A6"]="说明：折叠、面板、设置切换属轻量选项即时生效；重型功能（镜像/气态巨星/锁配方/框选拆除/撤销）的启用开关在启动时决定补丁接入，改后请重开游戏。"
ws["A8"]="统计"; ws["A8"].font=Font(bold=True,size=14)
ws["A9"]="总项"; ws["B9"]=len(R)
ws["A10"]="通过"; ws["B10"]='=COUNTIF(功能验收!F:F,"通过")'
ws["A11"]="失败"; ws["B11"]='=COUNTIF(功能验收!F:F,"失败")'
ws["A12"]="未测"; ws["B12"]='=COUNTIF(功能验收!F:F,"未测")'
ws["A13"]="跳过"; ws["B13"]='=COUNTIF(功能验收!F:F,"跳过")'
ws.column_dimensions['A'].width=22; ws.column_dimensions['B'].width=18

ws2=wb.create_sheet("功能验收")
ws2.append(HEADERS)
for c in range(1,8):
    cell=ws2.cell(1,c); cell.font=Font(bold=True,color="FFFFFF"); cell.fill=PatternFill("solid",fgColor="176B87"); cell.alignment=Alignment(horizontal="center",vertical="center")
for row in R:
    ws2.append([row[1],row[0],row[2],row[3],row[4],"未测",""])
widths=[10,16,20,65,60,12,30]
for i,w in enumerate(widths,1): ws2.column_dimensions[get_column_letter(i)].width=w
thin=Side(style="thin",color="C8DDE5")
for row in ws2.iter_rows(min_row=2,max_row=ws2.max_row):
    for cell in row:
        cell.alignment=Alignment(wrap_text=True,vertical="top")
        cell.border=Border(bottom=thin)
    row[5].alignment=Alignment(horizontal="center",vertical="center")
ws2.freeze_panes="A2"; ws2.auto_filter.ref=f"A1:G{ws2.max_row}"
dv=DataValidation(type="list",formula1='"未测,通过,失败,跳过"',allow_blank=False)
ws2.add_data_validation(dv); dv.add(f"F2:F{ws2.max_row}")
for word,color,fill in [("通过","1E6B3A","D9F2E4"),("失败","9C1C1C","FBE0E0"),("未测","7A5A00","FFF4CC"),("跳过","555555","E8E8E8")]:
    ws2.conditional_formatting.add(f"F2:F{ws2.max_row}", CellIsRule(operator="equal",formula=['"'+word+'"'],fill=PatternFill(fill_type="solid",fgColor=fill),font=Font(color=color,bold=True)))

ws3=wb.create_sheet("热键与设置")
ws3.append(["类型","键 / 配置","默认值","说明"]); 
for c in range(1,5):
    cell=ws3.cell(1,c); cell.font=Font(bold=True,color="FFFFFF"); cell.fill=PatternFill("solid",fgColor="176B87")
hotkeys=[
("热键","J","切换第三人称 / 上帝蓝图视角"),
("热键","Ctrl+T","锁定经度"),
("热键","Ctrl+G","锁定纬度"),
("热键","Ctrl+B","设定 / 取消网格捕捉偏移"),
("热键","Shift+T","经向镜像"),
("热键","Shift+G","纬向镜像"),
("热键","Ctrl+Z","工厂撤销"),
("热键","Shift+Z","工厂重做"),
("热键","F3","拆除模式内切换框选拆除"),
]
for k,v,d in hotkeys: ws3.append([k,v,"",d])
settings=[("Interface","EnableFolding",True),("Interface","CollapseDescription",False),("Interface","CollapseSizeAnchor",False),("Interface","CollapseFacilities",False),("Interface","CollapseLogistics",False),("Interface","CollapseBeltHints",False),("Interface","CollapseRecipe",False),("Interface","CollapseKeyHints",True),("Interface","ShowKeyHints",True),("Interface","AddPasteButton",True),("Interface","RememberBrowserFolder",True),("Interface","KeepBlueprintDescription",True),("Interface","CameraToggle",True),("Interface","MoveBlueprintsByDrag",True),("Editor","RecipeEditing",True),("Editor","LogisticsEditing",True),("Editor","BeltHintEditing",True),("Editor","TierEditing",True),("Editor","SizeAnchorEditing",True),("Editor","AxisLock",True),("Editor","GridControl",True),("Editor","ResetOnBuildModeExit",True),("Editor","MirrorBlueprints",True),("Editor","BlueprintOnGasGiants",True),("Editor","PasteLockedRecipes",True),("Editor","DragRemove",True),("Editor","DragRemoveExcludeStations",True),("Editor","FactoryUndo",True),("Editor","UndoMaxHistory",50),("Editor","UndoExcludeStations",True),("Editor","ShowUndoClearedMessage",True)]
for sec,k,d in settings: ws3.append(["设置",f"{sec}/{k}",str(d),""])
for i,w in enumerate([12,40,10,50],1): ws3.column_dimensions[get_column_letter(i)].width=w
for row in ws3.iter_rows(min_row=2):
    for c in row: c.alignment=Alignment(wrap_text=True,vertical="top")

ws4=wb.create_sheet("边界与可选")
ws4.append(["编号","项目","状态 / 说明"])
rows4=[
("O-01","forcePaste、自动地基填铺","按 grill 约定不在 0.1.0 范围"),
("O-02","配置缺失/旧版 DSPCore","设置页不可用时写 Warning；cfg 折叠仍应工作"),
("O-03","未知 BPT v4 TLV","只保留，不公开 serializer API"),
("O-04","旧 BPT cfg 迁移","不迁移，使用 BlueprintPlus 自己的 cfg 默认值"),
("O-05","多语言/分辨率","中文/英文与 3200×1800 实机已看过；其他未验证"),
("O-06","r2modman 停用/启用往返","待用户下次开 r2modman 时确认"),
("O-07","行为级真机验证","自动探针已补验：快捷键提示面板、蓝图粘贴模式入口、相机 J 切换、镜像开关。其余项目与视觉结果由用户按本表实测填写。"),
]
for r in rows4: ws4.append(r)
ws4.column_dimensions['A'].width=10; ws4.column_dimensions['B'].width=30; ws4.column_dimensions['C'].width=90
for row in ws4.iter_rows(min_row=2):
    for c in row: c.alignment=Alignment(wrap_text=True,vertical="top")

OUT_XLSX.parent.mkdir(parents=True,exist_ok=True)
wb.save(OUT_XLSX)

# markdown preview
lines=["# BlueprintPlus 0.1.0 功能验收表","", "环境：DSP 0.10.35.29659 · BepInEx 5.4.17 · DSPCore · TEST profile。新沙盒/测试存档中逐项填写。", "", "| 编号 | 功能 | 操作步骤 | 预期结果 | 结果 | 备注 |","|---|---|---|---|---|---|"]
for r in R:
    cells=[r[1],r[2],r[3].replace('|','\\|').replace('\n','<br>'),r[4].replace('|','\\|').replace('\n','<br>'),"",""]
    lines.append("| " + " | ".join(cells) + " |")
lines += ["", "## 热键", "J：第三人称蓝图视角；Ctrl+T / Ctrl+G：经度 / 纬度锁；Ctrl+B：网格捕捉偏移；Shift+T / Shift+G：经向 / 纬向镜像；Ctrl+Z / Shift+Z：撤销 / 重做；F3：拆除模式内切换框选拆除。", "", "## 未包含（grill 约定）", "forcePaste、自动地基填铺。重型功能开关改动后建议重开游戏。"]
OUT_MD.write_text("\n".join(lines)+"\n",encoding="utf-8")
print("wrote", OUT_XLSX, OUT_MD, "rows", len(R))
from collections import Counter
print(Counter(r[0] for r in R))
