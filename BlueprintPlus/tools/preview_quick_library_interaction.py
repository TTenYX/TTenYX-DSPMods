"""Static review plate for quick-library direct binding, in-use highlight and white hints.

No game I/O. The layout follows QuickBlueprintLayout / QuickBlueprintWindow /
QuickBlueprintSettingsWindow constants, but this is not a Unity render.
"""

from preview_quick_blueprints import OUT, S, Sheet, p
from preview_quick_library import BG, CARD_H, CARDS, DIM, DX, DY, EDGE, GLASS, INK, SEAM, SIDE, TOP, W, card, pin
from preview_quick_library_settings import frame, gear

CARD_W = 100
PICK_BAR = 38
USE_RIM = '#c6f7ff'
BADGE = '#126494'

OIL = ('14400 油井\n（简化版）', 'oil-extractor')
IN_USE = [
    ('原矿分拣', 'mining-drill'),
    ('物流枢纽', 'interstellar-logistic-station'),
    OIL,
    ('引力矩阵', 'lab-2'),
    ('基础炼油', 'oil-refinery'),
    ('2160 蓝矩阵\n循环产线', 'lab'),
    ('高级化工\n模块单元', 'chemical-plant-2'),
    OIL,
    ('抽水站', 'water-pump'),
    ('量子芯片', 'assembler-4'),
]


def quick_shelf(*, rows=2, displayed=2, items=(), picking=-1, in_use=(), pinned=False, open_settings=False,
                scroll_to_last=False):
    visible_h = CARD_H + (displayed - 1) * DY
    h = TOP + visible_h + SIDE + (PICK_BAR if picking >= 0 else 0)
    a = frame(W, h, '快速蓝图库')
    pin(a, 132, 36, 'on' if pinned else 'off')
    gear(a, 169, 36, open_settings)

    content_h = (rows - 1) * DY + CARD_H
    content = Sheet(W - 2 * SIDE, max(content_h, visible_h))
    for i in range(rows * 5):
        x, y = i % 5 * DX, i // 5 * DY
        data = items[i] if i < len(items) else None
        card(content, x, y, data)
        if picking == i:
            content.box(x - 1.5, y - 1.5, CARD_W + 3, CARD_H + 3, None, '#a2defa', 1.6)
        if i in in_use:
            content.box(x - 3, y - 3, CARD_W + 6, CARD_H + 6, None, USE_RIM, 2.4)
            content.box(x + 4, y + 4, 46, 16, BADGE, '#a8ebff', .6)
            content.tx(x + 27, y + 12, '使用中', 11, '#ffffff', 'mm', bold=True)

    offset = content_h - visible_h if scroll_to_last and content_h > visible_h else 0
    offset = max(0, offset)
    crop = content.im.crop(p(0, offset, W - 2 * SIDE, offset + visible_h))
    a.im.alpha_composite(crop, p(SIDE, TOP))

    if rows > displayed:
        track = visible_h
        a.box(W - 25, TOP, 5, track, '#202d39')
        thumb = max(18, track * visible_h / content_h)
        travel = track - thumb
        position = offset / (content_h - visible_h) if content_h > visible_h else 0
        a.box(W - 24.5, TOP + travel * position, 4, thumb, '#9fb7c8')

    if picking >= 0:
        bar = h - 59
        text = f'第 {picking + 1} 格 · 点击蓝图库中的蓝图，或拖到格位'
        a.tx(SIDE, bar + 13.5, text, 13, INK, limit=W - 2 * SIDE - 70)
        bx = W - SIDE - 60
        a.box(bx, bar, 60, 27, '#314354', '#5a7b8f', .8)
        a.tx(bx + 30, bar + 13.5, '取消', 14, INK, 'mm')
    return a


def settings_white(rows=2, cols=5, visible=2):
    a = frame(460, 254, '快速蓝图库设置')
    for i, (label, value) in enumerate((('行数', rows), ('列数', cols), ('窗口显示行数', visible))):
        y = 79 + i * 39
        a.tx(29, y, label, 15, INK)
        x0, x1 = 159, 435
        x = x0 + (x1 - x0) * (value - 1) / 9
        a.box(x0, y - 2, x1 - x0, 4, '#626c7a')
        a.box(x0, y - 2, x - x0, 4, '#a2aaba')
        a.box(x - 12, y - 10, 24, 20, '#394c61', '#72869a')
        a.tx(x, y, str(value), 13, INK, 'mm')
    a.line((29, 181, 431, 181), '#647282')
    # The two hint lines are now white (same Ink as the labels), not Muted.
    a.tx(29, 203, '行数超出窗口显示行数时，滚动查看其余卡片。', 13, INK, limit=398)
    a.tx(29, 226, '三个滑块均为 1～10，调整即时生效，随存档保存。', 13, INK, limit=398)
    return a


def native_panel():
    a = Sheet(310, 230, '#1e2d3f')
    a.box(0, 0, 310, 230, '#1e2d3f', '#455b69', 1)
    a.box(0, 0, 310, 36, '#293a51')
    a.tx(155, 18, '原版蓝图库', 15, INK, 'mm')
    card(a, 105, 56, OIL)
    a.tx(155, 192, '单击卡片 → 绑定到当前选中格', 13, INK, 'mm', limit=290)
    a.tx(155, 213, '原版选中与检查器照常打开', 12, DIM, 'mm', limit=290)
    return a


def context_panel():
    a = Sheet(360, 190, '#213044')
    a.box(0, 0, 360, 190, '#213044', '#455b69')
    a.box(0, 0, 360, 36, '#293a51')
    a.tx(180, 18, '蓝图库', 15, INK, 'mm')
    card(a, 24, 46, OIL)
    a.box(128, 96, 205, 38, '#101c28', '#618ba6')
    a.box(131, 99, 199, 32, '#345567')
    a.tx(143, 115, '添加到快速蓝图库', 14, INK, limit=174)
    a.tx(180, 179, '右键蓝图 → 点击菜单项', 13, DIM, 'mm')
    return a


def arrow(a, x1, y1, x2, y2):
    a.line((x1, y1, x2, y2), '#8fd8ff', 1.6)
    a.poly((x2 + 12, y2 - 6, x2, y2, x2 + 12, y2 + 6), '#8fd8ff')


def board():
    sheet = Sheet(1400, 1415, BG)
    sheet.tx(31, 39, '快速蓝图库 · 绑定交互与使用高亮', 27, INK)
    sheet.tx(1369, 39, '静态预览  /  示例数据', 15, DIM, 'rm')
    sheet.line((31, 75, 1369, 75), SEAM)

    # ① 选格后点击蓝图直接绑定；选格栏不再有确认按钮。
    sheet.tx(31, 106, '① 点空格选格 → 点击蓝图库蓝图直接绑定', 19, INK)
    pick_shelf = quick_shelf(rows=2, displayed=2, items=CARDS[:5], picking=7)
    sheet.put(pick_shelf, 44, 129)
    sheet.put(native_panel(), 710, 158)
    arrow(sheet, 708, 278, 400, 360)
    sheet.tx(710, 412, '点击第 8 格目标蓝图：立即绑定', 16, INK)
    sheet.tx(710, 438, '不弹「绑定到此格」；绑定后退出选格', 14, DIM)
    sheet.tx(710, 461, '蓝图库一律保持打开，详情照常显示', 14, DIM)
    sheet.tx(31, 501, '选格栏只留提示与「取消」；选格时也可把蓝图拖到任一格位（只认格位，标题/空白/底栏不接收）。', 15, INK, limit=1300)
    sheet.line((31, 527, 1369, 527), SEAM)

    # ② 使用中高亮：同一文件绑两格时两格都亮。
    sheet.tx(31, 553, '② 使用中高亮 · 按蓝图文件路径匹配', 19, INK)
    sheet.tx(760, 553, '③ 设置面板说明文本改为白色', 19, INK)
    use_shelf = quick_shelf(rows=2, displayed=2, items=IN_USE, in_use=(2, 7))
    sheet.put(use_shelf, 44, 578)
    sheet.put(settings_white(), 760, 600)
    sheet.tx(31, 911, '当前粘贴预览：14400 油井（简化版）——同一文件绑两格，两格都高亮。', 15, INK, limit=650)
    sheet.tx(31, 935, '从快速库或原版库进入都算；退出粘贴或切换蓝图立即清除。', 14, DIM, limit=650)
    sheet.tx(760, 872, '两行说明改为与标题、标签相同的白色 #E6EDF3；字号、位置不变。', 14, DIM, limit=600)
    sheet.line((31, 965, 1369, 965), SEAM)

    # ④ 右键添加到快速库后打开、置前并滚到新格。
    sheet.tx(31, 991, '④ 右键「添加到快速蓝图库」→ 打开快速库并定位新格', 19, INK)
    sheet.put(context_panel(), 44, 1019)
    arrow(sheet, 410, 1098, 472, 1098)
    added = CARDS[:10] + [OIL]
    # Bringing the shelf forward is a one-shot z-order change, not pinning: keep the tack unpinned.
    opened = quick_shelf(rows=3, displayed=2, items=added, scroll_to_last=True, pinned=False)
    sheet.put(opened, 480, 1019)
    sheet.tx(1110, 1060, '添加成功后：', 15, DIM)
    sheet.tx(1110, 1088, '隐藏 → 打开', 15, INK)
    sheet.tx(1110, 1116, '被压住 → 提到最前', 15, INK)
    sheet.tx(1110, 1144, '不点亮图钉、不改变置顶', 14, DIM, limit=250)
    sheet.tx(1110, 1168, '滚到刚添加的新格', 15, INK)
    sheet.tx(1110, 1212, '置前只做一次窗口层级；', 14, DIM, limit=250)
    sheet.tx(1110, 1235, '不锁定展示，Esc 行为照旧。', 14, DIM, limit=250)
    sheet.tx(1110, 1273, '浮窗已展开到 3 行，', 14, DIM, limit=250)
    sheet.tx(1110, 1296, '显示 2 行，自动滚到第 3 行。', 14, DIM, limit=250)
    sheet.tx(31, 1354, '满 10 行未添加或失败时不强行打开。右键添加只改快捷引用，原蓝图不动。', 14, DIM, limit=1300)
    sheet.line((31, 1383, 1369, 1383), SEAM)
    sheet.tx(31, 1403, '示例数据 · 游戏外静态预览，非 Unity／游戏内渲染', 14, DIM)
    sheet.tx(1369, 1403, '尺寸为游戏 UI 单位', 14, DIM, 'rm')
    sheet.save('快速蓝图库-交互与高亮-预览')


if __name__ == '__main__':
    OUT.mkdir(exist_ok=True, parents=True)
    board()
