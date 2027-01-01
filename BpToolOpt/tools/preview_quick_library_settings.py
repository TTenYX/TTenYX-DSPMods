"""Render the quick library settings proposal without running the game."""

from math import cos, pi, sin

from PIL import ImageDraw, ImageFilter

from preview_quick_blueprints import OUT, S, Sheet, p
from preview_quick_library import BG, CARD_H, CARDS, DIM, DX, DY, EDGE, GLASS, INK, SEAM, SIDE, TOP, W, card, pin


def frame(w, h, title):
    a = Sheet(w, h)
    shape = (15, 38, 36, 12, 178, 12, 216, 28, w-19, 28, w-15, 32,
             w-15, h-19, w-19, h-15, 19, h-15, 15, h-19)
    a.poly(shape, '#00060cc0')
    a.im = a.im.filter(ImageFilter.GaussianBlur(5*S))
    a.d = ImageDraw.Draw(a.im)
    a.poly(shape, GLASS, '#8c9aad', .9)
    a.line((15, 54, 15, 38, 36, 12, 54, 12), EDGE, 1.3)
    a.line((15, h-30, 15, h-19, 19, h-15, 32, h-15), EDGE, 1.3)
    a.line((w-44, h-15, w-28, h-15, w-15, h-25), EDGE, 1.3)
    a.tx(36, 36, title, 16, INK)
    q = w-50
    a.poly((q-19, 28, q-10, 16, q+10, 16, q+19, 28, q+10, 40, q-10, 40), '#344555', EDGE, 1)
    a.line((q-5, 23, q+5, 33), EDGE, 1.3)
    a.line((q+5, 23, q-5, 33), EDGE, 1.3)
    return a


def gear(a, x, y, active=False):
    c = '#b7c9d6' if active else '#7b8593'
    pts = []
    for i in range(48):
        angle = (i / 48 - .25) * 2 * pi
        r = 9 if i % 6 in (1, 2, 3, 4) else 7
        pts.extend((x + r*cos(angle), y + r*sin(angle)))
    a.line((*pts, pts[0], pts[1]), c, 1.2)
    a.d.ellipse(p(x-3.2, y-3.2, x+3.2, y+3.2), outline=c, width=round(1.2*S))


def library(total, displayed=2, offset=0, sample=0, open_settings=False):
    h = TOP + CARD_H + SIDE + (displayed-1)*DY
    a = frame(W, h, '快速蓝图库')
    pin(a, 132, 36, 'off')
    gear(a, 169, 36, open_settings)
    visible_h = h-TOP-SIDE
    content = Sheet(W-2*SIDE, visible_h+DY)
    for i in range(total*5):
        y = (i//5)*DY-offset
        if -CARD_H < y < visible_h:
            if i == 10 and sample == 11:
                item = ('蓝矩阵产线', 'lab')
            else:
                item = CARDS[i%len(CARDS)] if i < sample else None
            card(content, i%5*DX, y, item)
    a.im.alpha_composite(content.im.crop(p(0, 0, W-2*SIDE, visible_h)), p(SIDE, TOP))
    if total > displayed:
        a.box(W-25, TOP, 5, visible_h, '#202d39')
        proportion = visible_h/(visible_h+(total-displayed)*DY)
        thumb = visible_h*proportion
        travel = visible_h-thumb
        a.box(W-24.5, TOP + travel*offset/((total-displayed)*DY), 4, thumb, '#9fb7c8')
    return a


def settings(rows=2, cols=5, visible=2):
    a = frame(460, 254, '快速蓝图库设置')
    for i, (label, value) in enumerate((('行数', rows), ('列数', cols), ('窗口显示行数', visible))):
        y = 79 + i*39
        a.tx(29, y, label, 15, INK)
        x0, x1 = 179, 415
        x = x0+(x1-x0)*(value-1)/9
        a.box(x0, y-2, x1-x0, 4, '#626c7a')
        a.box(x0, y-2, x-x0, 4, '#a2aaba')
        a.box(x-12, y-10, 24, 20, '#394c61', '#72869a')
        a.tx(x, y, str(value), 13, INK, 'mm')
    a.line((29, 181, 430, 181), '#647282')
    a.tx(29, 203, '行数超出窗口显示行数时，滚动查看其余卡片。', 13, DIM, limit=398)
    a.tx(29, 226, '三个滑块均为 1～10，调整即时生效，随存档保存。', 13, DIM, limit=398)
    return a


def review():
    out = Sheet(1340, 969, BG)
    out.tx(31, 39, '快速蓝图库 · 布局设置', 27, INK)
    out.tx(1309, 39, '静态预览  /  示例数据', 15, DIM, 'rm')
    out.line((31, 76, 1309, 76), SEAM)
    out.tx(32, 107, '图钉右侧的齿轮', 19, INK)
    out.tx(677, 107, '设置面板 · 三项默认值', 19, INK)
    out.box(30, 130, 1280, 340, '#242e39', SEAM)
    out.put(library(2, sample=7, open_settings=True), 42, 132)
    out.put(settings(), 677, 132)
    out.tx(701, 416, '窗口显示行数控制高度，不改变可用格位数。', 15, INK)

    out.line((31, 493, 1309, 493), SEAM)
    out.tx(32, 524, '2 行均已填满', 19, INK)
    out.tx(704, 524, '右键添加第 11 张 · 已滚到新行', 19, INK)
    out.box(30, 549, 1280, 327, '#242e39', SEAM)
    out.put(library(2, sample=10), 42, 551)
    out.put(library(3, offset=120, sample=11), 696, 551)
    for y in (563, 852):
        for x in range(645, 704, 8):
            out.line((x, y, x+4, y), EDGE, 1)
    out.tx(32, 901, '自动加一行，窗口大小不变；卡片区出现滚动条。调列数时按原顺序换行，不删除超出的绑定。', 16, INK)
    out.line((31, 928, 1309, 928), SEAM)
    out.tx(32, 950, '游戏外静态预览 · 非 Unity／游戏内渲染', 14, DIM)
    out.save('快速蓝图库-布局设置预览')


if __name__ == '__main__':
    OUT.mkdir(exist_ok=True, parents=True)
    review()
