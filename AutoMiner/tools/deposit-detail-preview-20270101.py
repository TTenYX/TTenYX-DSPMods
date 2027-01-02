"""Render the proposed mineral deposit detail layout outside Unity.

Only draws PNGs. The full-window sample reconstructs the visible rows and
estimates marker positions from the submitted screenshot; the other states
use synthetic data. All layout dimensions are proposed in game UI units.
"""
from __future__ import annotations

import argparse
import runpy
from collections import Counter
from functools import lru_cache
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageOps

MOD = Path(__file__).resolve().parents[1]
OUT = MOD / 'docs' / 'previews'
SCENE = MOD / 'tests/Live/out/00d7f34865fd4cff8468f93f25a3ac44/live-deposit-map-tristate.png'
base = runpy.run_path(str(Path(__file__).with_name('deposit-map-beautify-preview.py')))
S = base['S']
box, sliced, icon, sprite, button, font = (
    base[k] for k in ('rect', 'draw_sliced', 'draw_icon', 'draw_simple', 'draw_button', 'font')
)
INK = (255, 255, 255, 235)
LABEL = (242, 248, 252, 215)
HINT = (222, 234, 241, 184)
CYAN = (133, 216, 239, 245)
LINE = (167, 216, 234, 53)
GRID = (132, 189, 209, 29)
AXIS = (146, 201, 217, 50)
PALETTE = dict(zip(('built', 'pending', 'missing'), (base['GREEN'], base['BLUE'], base['ORANGE'])))
STATES = (('built', '已建覆盖'), ('pending', '仅待建覆盖'), ('missing', '无矿机覆盖'))
MACHINES = dict(small='mining-drill', large='mining-drill-mk2', oil='oil-extractor')
PANE_MIN_H, STACK_BELOW, DETAIL_W = 416, 560, 212
PAD, GAP, PLOT_Y = 12, 16, 70
TABLE_W, TABLE_Y, TABLE_H = 870, 187, 506


def txt(im, value, x, y, w, h, size, color=INK, align='left', min_size=None):
    f = font(size, value.isascii())
    while min_size and size > min_size and f.getlength(value) > (w - 2) * S:
        size -= 1
        f = font(size, value.isascii())
    assert f.getlength(value) <= w * S, (value, w, size)
    layer = Image.new('RGBA', (round(w * S), round(h * S)))
    off, anchor = {'left': (0, 'lm'), 'center': (0.5, 'mm'), 'right': (1, 'rm')}[align]
    ImageDraw.Draw(layer).text((off * layer.width, layer.height / 2), value, font=f, fill=color, anchor=anchor)
    im.alpha_composite(layer, (round(x * S), round(y * S)))


def line(im, x, y, w, color=LINE):
    box(im, (x, y, w, 1), color)


def disclosure(im, x, y, name):
    layer = Image.new('RGBA', (22*S, 22*S))
    d = ImageDraw.Draw(layer)

    def path(points, thickness=1):
        d.line([(a*S, b*S) for a, b in points], fill=LABEL, width=thickness*S)

    if name == 'sort':
        path([(11, 6), (11, 16)])
        path([(8, 9), (11, 6), (14, 9)])
        path([(8, 13), (11, 16), (14, 13)])
    elif name == 'open':
        d.polygon([(6*S, 8*S), (16*S, 8*S), (11*S, 14*S)], fill=LABEL)
    else:
        d.ellipse((S, S, 21*S, 21*S), fill=(198, 219, 227, 36))
        path([(7, 15), (15, 7), (15, 12)], 2)
        path([(10, 7), (15, 7)], 2)
    im.alpha_composite(layer, (round(x*S), round(y*S)))


@lru_cache(maxsize=2)
def scene(w, h):
    if not SCENE.is_file():
        return base['make_backdrop'](w * S, h * S)
    with Image.open(SCENE) as source:
        raw = source.crop((0, 0, 1600, 656)).convert('RGB')
    return ImageOps.fit(raw, (w * S, h * S), Image.Resampling.BICUBIC).convert('RGBA')


def glass(im, x, y, w, h, framed=False):
    r = tuple(round(v * S) for v in (x, y, x+w, y+h))
    frosted = im.crop(r).filter(ImageFilter.GaussianBlur(18 * S))
    frosted.alpha_composite(Image.new('RGBA', frosted.size, (13, 26, 36, 169)))
    if framed:
        mask = Image.new('RGBA', frosted.size)
        sliced(mask, 'window-trsl-1', (0, 0, w, h))
        frosted.putalpha(mask.getchannel('A'))
        sliced(im, 'window-trsl-1-sd', (x-10, y-6, w+20, h+16), (0, 0, 0, 100))
    im.alpha_composite(frosted, r[:2])
    if framed:
        sliced(im, 'window-border-1', (x, y, w, h), (172, 228, 245, 212))


def caption(im, w, title):
    box(im, (0, 0, w, 52), (8, 17, 25, 207))
    txt(im, title, 38, 10, 460, 28, 19)
    txt(im, '游戏外静态预览（非 Unity 渲染） · 示例数据', w-550, 11, 512, 26, 13, HINT, 'right')


def shell(im, x, y, w, h):
    glass(im, x, y, w, h, True)
    txt(im, '行星批量采矿', x+34, y+19, 115, 28, 16)
    icon(im, 'settings-icon', x+153, y+24, 18, 0.62)
    icon(im, 'pin-icon-2', x+183, y+24, 18, 0.68)
    sprite(im, 'hex-bg-30', (x+w-65, y+17, 31, 28), (16, 38, 51, 235))
    sprite(im, 'hex-border-up-30', (x+w-65, y+17, 31, 28), (169, 220, 240, 203))
    icon(im, 'delete-icon', x+w-56, y+24, 13, 0.92)


def toolbar(im, x, y, w, summary='已建覆盖 23/515   ·   未覆盖 492 点，涉及 57 簇'):
    txt(im, 'Giausar - III 号星', x, y, w, 24, 16)
    box(im, (x, y+28, w, 36), (0, 0, 0, 110))
    for i, name in enumerate(('mining-drill-mk2', 'oil-extractor', 'orbital-collector')):
        ix = x+5+34*i
        box(im, (ix, y+32, 28, 28), (244, 161, 88, 191) if not i else (0, 0, 0, 34))
        icon(im, name, ix+1, y+33, 26, (1, 0.76, 0.28)[i])
    button(im, x+115, y+32, 92, 28, '批量铺设')
    icon(im, 'mining-drill', x+221, y+32, 28)
    button(im, x+253, y+32, 152, 28, '密铺当前采矿机')
    button(im, x+413, y+32, 92, 28, '补齐电网')
    button(im, x+w-178, y+32, 176, 28, '自动前往待建造矿机：关')
    filters = ('iron', 'copper', 'silicium', 'titanium', 'stone', 'coal', 'oil', 'fireice',
               'diamond', 'fractal', 'bamboo', 'grat', 'crysrub', 'mag')
    active = {'iron', 'copper', 'silicium', 'stone', 'coal', 'oil', 'bamboo'}
    button(im, x, y+70, 45, 28, 'ALL', True, size=14)
    for i, mineral in enumerate(filters):
        ix = x+55+i*34
        on = mineral in active
        box(im, (ix, y+70, 28, 28), (244, 158, 90, 175) if on else (0, 0, 0, 41))
        icon(im, mineral+'-vein', ix+1, y+71, 26, 1 if on else 0.26)
    txt(im, '矿物种类已选择  7/7', x, y+104, 280, 21, 13, HINT)
    txt(im, summary, x+w-470, y+104, 470, 21, 13, CYAN, 'right')


def table(im, x, y):
    box(im, (x, y, TABLE_W, TABLE_H), (0, 0, 0, 117))
    box(im, (x, y, TABLE_W, 26), (0, 0, 0, 36))
    txt(im, '矿簇', x+8, y, 43, 26, 13, LABEL)
    button(im, x+60, y+3, 78, 20, '全部折叠', size=12)
    columns = [('矿脉数量', 212, 264), ('已覆盖矿脉数', 292, 364), ('未覆盖', 392, 444),
               ('等效开采矿脉数', 472, 556), ('复用矿脉数', 584, 644), ('矿机数量', 652, 704),
               ('理论产量 /min', 720, 804)]
    for i, (label, start, end) in enumerate(columns):
        txt(im, label, x+start, y, end-start, 26, 12, LABEL, 'right', 10)
        if i < 4:
            box(im, (x+end+4, y+5, 16, 16), (132, 199, 218, 42))
            disclosure(im, x+end+1, y+2, 'sort')
    groups = [('铁矿脉', 'iron-vein', [13, 14, 13, 13]), ('铜矿脉', 'copper-vein', [10, 10, 10, 11, 12, 12]),
              ('硅石矿脉', 'silicium-vein', [17, 16, 18, 17, 18, 19, 16])]
    ry = y+26
    for label, mineral, detail in groups:
        for i, n in enumerate([sum(detail), *detail]):
            if i == 0:
                box(im, (x, ry, TABLE_W-14, 24), (255, 255, 255, 42))
                disclosure(im, x+1, ry+1, 'open')
            elif mineral == 'iron-vein' and i == 1:
                box(im, (x, ry, TABLE_W-14, 24), (46, 82, 105, 245))
                box(im, (x, ry, 3, 24), CYAN)
            else:
                box(im, (x, ry, TABLE_W-14, 24), (0, 0, 0, 28))
            if i:
                txt(im, f'#{i:02d}', x+4, ry, 36, 24, 11, LABEL, 'right')
                disclosure(im, x+827, ry+1, 'locate')
            icon(im, mineral, x+(44 if i else 24), ry+3, 18)
            txt(im, label if i else f'{label}（{len(detail)} 簇）', x+(68 if i else 48), ry, 147, 24, 14)
            values = [(n, 264, INK), (0, 364, INK), (n, 444, PALETTE['missing']),
                      (0, 556, INK), (0, 644, INK), (0, 804, INK)]
            for v, end, color in values:
                txt(im, str(v), x+end-51, ry, 51, 24, 14, color, 'right')
            ry += 24
    assert ry == y+TABLE_H
    box(im, (x+860, y+26, 9, 480), (0, 0, 0, 60))
    box(im, (x+860, y+26, 9, 150), (236, 242, 245, 168))
    txt(im, '双机寻优  ·  可能重排孤立单台，须确认', x, y+TABLE_H+8, TABLE_W, 22, 13, HINT)
    txt(im, '就绪', x, y+TABLE_H+34, TABLE_W, 24, 13, LABEL)


def mark(draw, x, y, state, diam):
    x, y, r = x*S, y*S, diam*S/2
    dark, fill = (7, 17, 23, 220), PALETTE[state]
    if state == 'missing':
        for d, c in ((r+S, dark), (r, fill)):
            draw.polygon([(x, y-d), (x+d, y), (x, y+d), (x-d, y)], fill=c)
    else:
        draw.ellipse((x-r-S, y-r-S, x+r+S, y+r+S), fill=dark)
        b = (x-r, y-r, x+r, y+r)
        if state == 'pending':
            draw.ellipse(b, outline=fill, width=round(1.65*S))
        else:
            draw.ellipse(b, fill=fill)


def marker(im, x, y, state):
    glyph = Image.new('RGBA', (16*S, 16*S))
    mark(ImageDraw.Draw(glyph), 8, 8, state, 8)
    im.alpha_composite(glyph, (round((x-8)*S), round((y-8)*S)))


def bounds(nodes, miners):
    xs, ys = zip(*[(p[0], p[1]) for p in [*nodes, *miners]])
    return min(xs), max(xs), min(ys), max(ys)


def plot(im, x, y, w, h, nodes, miners):
    lo_x, hi_x, lo_y, hi_y = bounds(nodes, miners)
    ml, mr, mt, mb = 24, 47, 24, 35  # label and scale safety areas
    scale = min(20, (w-ml-mr)/max(.001, hi_x-lo_x), (h-mt-mb)/max(.001, hi_y-lo_y))
    ox = (w+ml-mr-scale*(lo_x+hi_x))/2
    oy = (h+mt-mb+scale*(lo_y+hi_y))/2
    sliced(im, 'window-content-2', (x, y, w, h), (0, 8, 13, 164))
    line(im, x+3, y, w-6, (150, 211, 231, 68))
    line(im, x+3, y+h-1, w-6, (150, 211, 231, 37))
    mesh = Image.new('RGBA', (round(w*S), round(h*S)))
    marks = Image.new('RGBA', mesh.size)
    steps = (1, 2, 5, 10, 20, 50, 100, 200, 500)
    step = next((n*scale for n in steps if n*scale >= 37), 37)
    d = ImageDraw.Draw(mesh)
    for axis, (origin, length) in enumerate(((ox, w), (oy, h))):
        p = origin % step
        while p < length-8:
            if p >= 8:
                coords = ((p, 8), (p, h-8)) if axis == 0 else ((8, p), (w-8, p))
                d.line([(a*S, b*S) for a, b in coords], fill=AXIS if abs(p-origin) < 0.1 else GRID, width=S)
            p += step
    d = ImageDraw.Draw(marks)
    for nx, ny, state in sorted(nodes, key=lambda p: (p[2] != 'missing', p[2] == 'built')):
        xx, yy = ox+nx*scale, oy-ny*scale
        assert 12 <= xx <= w-12 and 12 <= yy <= h-24
        mark(d, xx, yy, state, 9 if h < 210 else 10)
    right = w-21
    d.polygon([((right-4)*S, 22*S), (right*S, 13*S), ((right+4)*S, 22*S)], fill=CYAN)
    dist = next((n for n in steps if n*scale >= 34), steps[-1])
    bar = round(dist*scale)
    assert bar+74 <= w
    d.line([(13*S, (h-13)*S), ((13+bar)*S, (h-13)*S)], fill=LABEL, width=S)
    for bx in (13, 13+bar):
        d.line([(bx*S, (h-17)*S), (bx*S, (h-10)*S)], fill=LABEL, width=S)
    mesh.alpha_composite(marks)
    im.alpha_composite(mesh, (round(x*S), round(y*S)))
    txt(im, 'N', x+right-10, y+23, 20, 17, 12, LABEL, 'center')
    txt(im, f'{dist} m', x+19+bar, y+h-23, 55, 20, 11, LABEL)
    for mx, my, kind, state in miners:
        xx, yy = x+ox+mx*scale, y+oy-my*scale
        assert x+14 <= xx <= x+w-14 and y+14 <= yy <= y+h-14
        sprite(im, 'panel-8', (xx-14, yy-14, 28, 28), (*PALETTE[state][:3], 185))
        icon(im, MACHINES[kind], xx-10, yy-10, 20, c=(158, 209, 255) if state == 'pending' else (255, 255, 255))


def machines(im, x, y, w, miners, state, compact):
    counts = Counter(m[2] for m in miners if m[3] == state)
    label = ('已建' if state == 'built' else '待建') + ('矿机' if compact else '')
    txt(im, label, x, y, 55, 24, 13, LABEL)
    kinds = [k for k in MACHINES if counts[k]]
    if not kinds:
        txt(im, '0 台', x+w-49, y, 49, 24, 13, HINT, 'right')
    start = x+w-44*len(kinds)
    assert start >= x+56
    for i, kind in enumerate(kinds):
        left = start+i*44
        icon(im, MACHINES[kind], left, y+3, 18, c=(158, 209, 255) if state == 'pending' else (255, 255, 255))
        txt(im, f'×{counts[kind]}', left+18, y, 22, 24, 13, INK, 'right', 10)


def readout(im, x, y, w, counts, miners, rate, compact):
    txt(im, '矿点覆盖', x, y, 99, 22, 14)
    if not compact:
        line(im, x, y+24, w)
    for i, (state, label) in enumerate(STATES):
        yy = y+27 if compact else y+28+i*24
        sx, sw = (x+i*w/3, w/3-9) if compact else (x, w)
        marker(im, sx+6, yy+12, state)
        txt(im, label, sx+17, yy, sw-44, 24, 13, LABEL, min_size=12)
        n = counts[state]
        txt(im, str(n), sx+sw-26, yy, 26, 24, 16, PALETTE[state] if n else HINT, 'right', 13)
    ny = y+(51 if compact else 103)
    txt(im, '左表未覆盖 = 仅待建 + 无矿机', x, ny, w, 22, 11, HINT)
    line(im, x, ny+28, w)
    rate_ink = CYAN if rate != '0 /min' else LABEL
    if compact:
        lw = 195
        machines(im, x, ny+32, lw, miners, 'built', True)
        machines(im, x, ny+56, lw, miners, 'pending', True)
        rx, rw = x+lw+16, w-lw-16
        box(im, (rx-8, ny+36, 1, 39), LINE)
        txt(im, '已建理论产量', rx, ny+33, rw, 19, 12, LABEL, 'right')
        txt(im, rate, rx, ny+52, rw, 24, 17, rate_ink, 'right')
        return ny+81
    txt(im, '矿机', x, ny+35, w, 22, 14)
    machines(im, x, ny+60, w, miners, 'built', False)
    machines(im, x, ny+84, w, miners, 'pending', False)
    line(im, x, ny+116, w)
    txt(im, '已建理论产量', x, ny+123, 84, 24, 12, LABEL)
    txt(im, rate, x+88, ny+123, w-88, 24, 17, rate_ink, 'right', 12)
    return ny+147


def pane(im, x, y, w, h, nodes=(), miners=(), rate='0 /min'):
    assert w >= 420 and h >= PANE_MIN_H
    # The main window's glass is the background; no second opaque frame.
    ix, inner = x+PAD, w-2*PAD
    box(im, (x, y, w, 41), (0, 0, 0, 56))
    line(im, x, y+40, w)
    if not nodes:
        txt(im, '矿簇详情', ix, y, inner, 41, 16)
        cy = y+(h+41)/2
        icon(im, 'ore-icon', x+w/2-15, cy-54, 30, 0.56)
        txt(im, '没有匹配的矿簇', ix, cy-14, inner, 28, 16, LABEL, 'center')
        txt(im, '调整上方矿物筛选后再查看', ix, cy+16, inner, 24, 13, HINT, 'center')
        return
    icon(im, 'iron-vein', ix, y+8, 24)
    txt(im, '铁矿脉 #01', ix+33, y, inner-135, 41, 18)
    txt(im, f'{len(nodes)} 个矿点', x+w-100-PAD, y, 100, 41, 14, LABEL, 'right')
    compact = w < STACK_BELOW
    pw = inner if compact else inner-GAP-DETAIL_W
    ph = min(340, h-246) if compact else min(382, h-112)
    py = y+PLOT_Y
    lo_x, hi_x, lo_y, hi_y = bounds(nodes, miners)
    txt(im, '矿簇分布', ix, y+46, 108, 21, 14, LABEL)
    txt(im, f'{hi_x-lo_x:.1f} × {hi_y-lo_y:.1f} m', ix+114, y+46, pw-114, 21, 12, HINT, 'right')
    plot(im, ix, py, pw, ph, nodes, miners)
    c = Counter(p[2] for p in nodes)
    if compact:
        end = readout(im, ix, py+ph+12, inner, c, miners, rate, True)
    else:
        box(im, (ix+pw+GAP/2, y+48, 1, ph+PLOT_Y-48), LINE)
        end = readout(im, ix+pw+GAP, y+46, DETAIL_W, c, miners, rate, False)
        txt(im, '悬停矿点或矿机查看明细', ix, py+ph+6, pw, 22, 12, HINT)
        end = max(end, py+ph+28)
    assert end+9 <= y+h


# The submitted preview's ruler is about 46 px per 2 m.
PIXELS = [(1516,335), (1503,381), (1463,410), (1517,430), (1457,457), (1410,467), (1551,464),
          (1505,477), (1466,505), (1531,514), (1493,545), (1446,555), (1536,568)]
UNBUILT = [((x-1492)/23, (470-y)/23, 'missing') for x, y in PIXELS]
MIXED = [(-6,1,'built'), (-4.2,3.5,'built'), (-2.2,5.2,'built'), (0.3,4.1,'built'), (2.1,5.7,'built'),
         (4.5,4.5,'built'), (-3.1,1.8,'built'), (0.3,1.4,'built'), (-5.1,-2.6,'pending'), (-2.9,-2.5,'pending'),
         (-0.5,-3.4,'pending'), (-2.3,-5.1,'pending'), (0.9,-5.7,'pending'), (3.6,1.2,'missing'),
         (5.9,-0.2,'missing'), (3.1,-2.2,'missing'), (4.2,-4.8,'missing')]
EQUIPMENT = [(-6.7,5.7,'small','built'), (6.5,6.7,'large','built'), (-6.6,-5.3,'large','pending')]


def save(im, w, h, name):
    im.convert('RGB').resize((w, h), Image.Resampling.LANCZOS).save(OUT / name)
    print(f'{name}: {w}x{h} PNG')


def render_main():
    w, h, wx, wy = 1760, 882, 40, 65
    im = scene(w, h).copy()
    caption(im, w, 'AutoMiner · 矿簇详情')
    shell(im, wx, wy, 1680, 781)
    toolbar(im, wx+24, wy+56, 1632)
    table(im, wx+24, wy+TABLE_Y)
    pane(im, wx+24+TABLE_W+18, wy+TABLE_Y, 744, TABLE_H, UNBUILT)
    save(im, w, h, 'deposit-detail-main-20270101.png')


def render_states():
    w, h = 1588, 656
    im = scene(w, h).copy().filter(ImageFilter.GaussianBlur(3*S))
    caption(im, w, '矿簇详情 · 典型状态')
    cases = [(34,608,'常用宽度 · 混合覆盖',True), (674,420,'窄右栏 · 纵向排布',True), (1126,420,'筛选后无结果',False)]
    for x, pw, label, filled in cases:
        box(im, (x-7, 65, pw+14, 38), (10, 27, 36, 167))
        txt(im, label, x+9, 68, pw-18, 29, 15)
        glass(im, x-7, 105, pw+14, TABLE_H+14)
        pane(im, x, 112, pw, TABLE_H, MIXED if filled else [], EQUIPMENT if filled else [], '3.96K /min')
    save(im, w, h, 'deposit-detail-states-20270101.png')


def check():
    assert len(UNBUILT) == 13
    assert Counter(p[2] for p in MIXED) == {'built': 8, 'pending': 5, 'missing': 4}
    for w in (420, 448, 559, 560, 608, 744):
        for h in (PANE_MIN_H, TABLE_H, 794):
            im = Image.new('RGBA', (w*S, h*S), (28, 40, 50, 255))
            pane(im, 0, 0, w, h, MIXED, EQUIPMENT, '123,456,789 /min')
    print('Preview bounds: 18 size combinations passed.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--check', action='store_true')
    if parser.parse_args().check:
        check()
    render_main()
    render_states()
