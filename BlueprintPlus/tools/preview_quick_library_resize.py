"""Static review only: a fixed header with rows added below it."""

from preview_quick_blueprints import OUT, Sheet, p
from preview_quick_library import BG, DIM, EDGE, INK, SEAM, TOP, W, shelf


def bottom_limited_shelf():
    full = shelf(2, pinned=True)
    height, footer = 252, 28
    last = full.im.height // p(1)[0]
    view = Sheet(W, height)
    view.im.alpha_composite(full.im.crop(p(0, 0, W, height - footer)), p(0, 0))
    view.im.alpha_composite(full.im.crop(p(0, last - footer, W, last)), p(0, height - footer))
    # Keep the scrollbar in the right margin, outside the fifth native-size card.
    view.box(W - 25, TOP, 5, height - footer - TOP, '#202d39')
    view.box(W - 25, TOP, 5, 105, '#7dabbf')
    return view


def review():
    out = Sheet(1350, 785, BG)
    out.tx(32, 39, '快速蓝图库 · 增减行数', 28, INK)
    out.tx(1318, 39, '静态预览  /  固定窗口上缘', 15, DIM, 'rm')
    out.line((32, 74, 1318, 74), SEAM)
    out.tx(32, 101, '增减前 · 1 行', 18, INK)
    out.tx(706, 101, '点「＋」后 · 2 行', 18, INK)
    out.box(32, 122, 1286, 324, '#242e39', SEAM)

    top = 122
    out.put(shelf(1, pinned=True), 46, top)
    out.put(shelf(2, pinned=True), 708, top)
    for x in range(637, 742, 7):
        out.line((x, top + 12, x + 4, top + 12), EDGE, 1)
    out.tx(675, top + 25, '同一高度', 12, EDGE, 'mm')
    for x in range(62, 1300, 9):
        if x <= 623 or 642 <= x <= 700:
            out.line((x, top + 181, x + 5, top + 181), '#708895', 1)
    out.line((675, 322, 675, 425), EDGE, 1)
    out.poly((671, 419, 679, 419, 675, 427), EDGE)
    out.tx(34, 469, '标题栏、已有行不动；只在底部增加一行。点「−」从底部收回，绑定保留。', 16, INK)

    out.line((32, 500, 1318, 500), SEAM)
    out.tx(32, 526, '若下方空间不够', 18, INK)
    out.box(32, 545, 537, 195, '#242e39', SEAM)
    out.put(bottom_limited_shelf(), 43, 549, .75)
    out.line((33, 738, 568, 738), '#7b8794')
    out.tx(595, 738, '屏幕下缘', 14, DIM)
    out.tx(696, 597, '窗口也不上跳。', 20, INK)
    out.tx(696, 631, '保留卡片尺寸，下方不足时只滚动卡片区。', 17, DIM)
    out.tx(696, 662, '标题栏、置顶按钮和行数按钮不参与滚动。', 17, DIM)
    out.tx(32, 763, '示例数据 · 游戏外静态预览，非 Unity／游戏内渲染', 14, DIM)
    out.save('快速蓝图库-顶部固定预览')


if __name__ == '__main__':
    OUT.mkdir(exist_ok=True, parents=True)
    review()
