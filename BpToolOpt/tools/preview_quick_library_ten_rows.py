"""Static review of the ten-row limit and the pin's Escape behavior."""

from preview_quick_blueprints import OUT, Sheet, p
from preview_quick_library import BG, DIM, EDGE, GOLD, INK, SEAM, SIDE, TOP, W, shelf


def scrollable_ten_rows(height):
    rows = 10
    full_height = 196 + (rows - 1) * 120
    full = shelf(rows, pinned=True, max_rows=rows)
    assert full.im.size == p(W, full_height)
    view = Sheet(W, height)
    view.im.alpha_composite(full.im.crop(p(0, 0, W, height - SIDE)), p(0, 0))
    view.im.alpha_composite(full.im.crop(p(0, full_height - SIDE, W, full_height)), p(0, height - SIDE))
    shown = height - TOP - SIDE
    thumb = round(shown * (shown + 4) / (full_height - TOP - SIDE + 4))
    view.box(W - 25, TOP, 5, shown, '#202d39')
    view.box(W - 24.5, TOP + 1, 4, thumb, '#9fb7c8')
    return view


def review():
    out = Sheet(1350, 906, BG)
    out.tx(32, 41, '快速蓝图库 · 1～10 行', 28, INK)
    out.tx(1318, 41, '静态预览  /  示例数据', 15, DIM, 'rm')
    out.line((32, 76, 1318, 76), SEAM)
    out.tx(33, 108, '默认 1 行 × 5 列 · 未置顶', 19, INK)
    out.tx(706, 108, '上限 10 行 × 5 列 · 已置顶', 19, INK)
    out.box(32, 136, 620, 211, '#242e39', SEAM)
    out.box(696, 136, 622, 681, '#242e39', SEAM)
    top = 133
    out.put(shelf(1, max_rows=10), 43, top)
    out.put(scrollable_ten_rows(680), 705, top)
    for x in range(640, 729, 7):
        out.line((x, top + 12, x + 4, top + 12), EDGE, 1)
    out.tx(673, top + 26, '上缘固定', 11, EDGE, 'mm')
    out.line((696, 813, 1318, 813), EDGE)
    out.tx(1318, 835, '屏幕下沿 · 滚动卡片区可继续看第 6～10 行', 14, DIM, 'rm')

    out.tx(33, 395, '按 Esc 会发生什么？', 20, INK)
    for y, status, detail, color in [
        (437, '未置顶', '原版没有需要取消的操作时，关闭快速蓝图库。', EDGE),
        (527, '已置顶', '不会关闭快速蓝图库；Esc 仍交给原版处理。', GOLD),
    ]:
        out.box(32, y, 620, 73, '#213044', '#455b69')
        out.tx(49, y + 21, status, 16, color)
        out.tx(49, y + 50, detail, 15, INK)
    out.line((32, 636, 653, 636), SEAM)
    out.tx(33, 664, '复制、粘贴和弹窗优先响应 Esc。', 16, INK)
    out.tx(33, 707, '增减行仍只伸缩底边，减行不删除已绑定的蓝图。', 15, DIM)
    out.tx(33, 741, '卡片与原版同尺寸：100 × 110 游戏 UI 单位。', 15, DIM)
    out.line((32, 862, 1318, 862), SEAM)
    out.tx(32, 884, '游戏外静态预览 · 非 Unity／游戏内渲染', 14, DIM)
    out.save('快速蓝图库-行数上限与置顶预览')


if __name__ == '__main__':
    OUT.mkdir(exist_ok=True, parents=True)
    review()
