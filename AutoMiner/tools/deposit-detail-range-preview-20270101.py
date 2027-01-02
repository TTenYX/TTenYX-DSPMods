"""Static preview of the confirmed fold and range semantics; example data only.

This mirrors the 29659 geometric predicate for the synthetic illustrations.
Production code must use the original method and the actual entity/ghost pose.
"""
from __future__ import annotations

import math
import runpy
from collections import Counter
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

ui = runpy.run_path(str(Path(__file__).with_name('deposit-detail-preview-20270101.py')))
S = ui['S']
box, text, icon, stroke, sliced, sprite = (ui[k] for k in ('box', 'txt', 'icon', 'line', 'sliced', 'sprite'))
INK, LABEL, HINT, CYAN, LINE = (ui[k] for k in ('INK', 'LABEL', 'HINT', 'CYAN', 'LINE'))
L, W, H, Y = 760, 1570, 775, ui['TABLE_Y']
R, SPAN = 200.0, 34.0
COLORS = {'built': (117, 223, 205, 219), 'pending': (128, 180, 249, 218)}
POSES = [(-14, 1, 90, 'small', 'built'), (11, 8.8, 258, 'large', 'built'),
         (10, -12.5, 307, 'large', 'pending')]
BUILT = [(-11, 1), (-9.1, -.1), (-8, 2.1), (-7.1, 3.3), (-6.7, -1.8),
         (-3.5, 5.5), (-2, 7), (0, 5.2), (3.1, 8.2), (4.8, 3.7), (.8, 2.4), (5.7, 6.6)]
PENDING = [(-2.5, -5.2), (.4, -7.7), (2.5, -4.7), (4.6, -7.8), (4.8, -10)]
MISSING = [(-12, -4), (-6.5, -5.8), (8.8, -7), (9, -2.3), (7.9, 14)]
NODES = [(x, y, state) for state, seq in [('built', BUILT), ('pending', PENDING), ('missing', MISSING)] for x, y in seq]
MINERS = [(x, y, kind, stage) for x, y, _, kind, stage in POSES]
READOUT = Counter(n[2] for n in NODES)


def dot(a, b):
    return sum(x*y for x, y in zip(a, b))


def mul(v, s):
    return tuple(a*s for a in v)


def sub(a, b):
    return tuple(x-y for x, y in zip(a, b))


def unit(v):
    return mul(v, 1/math.sqrt(dot(v, v)))


def cross(a, b):
    return (a[1]*b[2]-a[2]*b[1], a[2]*b[0]-a[0]*b[2], a[0]*b[1]-a[1]*b[0])


def surface(x, y):
    assert x*x+y*y < R*R
    return x, y, math.sqrt(R*R-x*x-y*y)


def reach(x, y, bearing, kind, stage):
    p = surface(x, y)
    up = mul(p, 1/R)
    rad = math.radians(bearing)
    aim = (math.sin(rad), math.cos(rad), 0)
    back = unit(sub(aim, mul(up, dot(aim, up))))  # exactly -forward in 3D
    right = cross(back, up)
    center = sub(p, mul(back, -10 if kind == 'large' else -1.2))

    def allows(qx, qy):
        d = sub(surface(qx, qy), center)
        if kind == 'large':
            return dot(d, d) <= 100 and abs(dot(d, back)) <= 7.75 and abs(dot(d, right)) <= 6.25
        h = dot(d, up)
        tangent = sub(d, mul(up, h))
        sq = dot(tangent, tangent)
        return 0 < sq <= 60.0625 and dot(tangent, back) >= .73*math.sqrt(sq) and abs(h) <= 2

    in3 = mul(unit(sub(center, mul(back, -2 if kind == 'small' else 0))), R)
    assert allows(in3[0], in3[1])
    outline = []
    for i in range(128):
        a = i*math.tau/128
        dx, dy = math.cos(a), math.sin(a)
        lo, hi = 0., SPAN
        assert not allows(in3[0]+hi*dx, in3[1]+hi*dy)
        for _ in range(16):
            m = (lo+hi)/2
            if allows(in3[0]+m*dx, in3[1]+m*dy):
                lo = m
            else:
                hi = m
        outline.append((in3[0]+lo*dx, in3[1]+lo*dy))
    return outline, allows


RANGES = [(p[4], *reach(*p)) for p in POSES]


def segments(d, path, color, dashed):
    if not dashed:
        d.line(path, fill=color, width=round(1.25*S), joint='curve')
        return
    carry, dash, gap = 0., 6*S, 4*S
    for (x, y), (ex, ey) in zip(path, path[1:]):
        distance = math.hypot(ex-x, ey-y)
        if distance < .0001:
            continue
        pos = 0.
        while pos < distance-1e-5:
            on = carry < dash
            remain = (dash if on else dash+gap) - carry
            end = min(distance, pos+remain)
            if on:
                d.line([(x+(ex-x)*v/distance, y+(ey-y)*v/distance) for v in (pos, end)],
                       fill=color, width=round(1.25*S))
            carry = (carry+end-pos) % (dash+gap)
            if abs(carry-dash) < 1e-5:
                carry = dash
            pos = end


def coverage_plot(im, x, y, w, h):
    all_xy = [(a, b) for a, b, *_ in [*NODES, *MINERS]] + [xy for _, outline, _ in RANGES for xy in outline]
    xs, ys = zip(*all_xy)
    mx, my = (min(xs)+max(xs))/2, (min(ys)+max(ys))/2
    available_w, available_h = w-61, h-57
    scale = min(17, available_w/(max(xs)-min(xs)), available_h/(max(ys)-min(ys)))
    ox = 24+available_w/2-mx*scale
    oy = 22+available_h/2+my*scale
    def screen(a, b):
        return ox+a*scale, oy-b*scale
    def px(a, b):
        u, v = screen(a, b)
        assert 12 <= u <= w-12 and 12 <= v <= h-22, (u, v, w, h)
        return u*S, v*S
    sliced(im, 'window-content-2', (x, y, w, h), (0, 8, 13, 171))
    stroke(im, x+3, y, w-6, (150, 211, 231, 66))
    stroke(im, x+3, y+h-1, w-6, (150, 211, 231, 40))
    layer = Image.new('RGBA', (round(w*S), round(h*S)))
    d = ImageDraw.Draw(layer)
    metres = next(m for m in (2, 5, 10, 20, 50) if m*scale >= 32)
    step = metres*scale
    for axis, (origin, length) in enumerate(((ox, w), (oy, h))):
        t = origin % step
        while t < length-7:
            if t >= 7:
                coords = ((t, 7), (t, h-7)) if axis == 0 else ((7, t), (w-7, t))
                d.line([(a*S, b*S) for a, b in coords], fill=ui['GRID'], width=S)
            t += step
    rims = Image.new('RGBA', layer.size)
    rdraw = ImageDraw.Draw(rims)
    for state, outline, _ in sorted(RANGES, key=lambda c: c[0] == 'built'):
        path = [px(*point) for point in outline]
        overlay = Image.new('RGBA', layer.size)
        ImageDraw.Draw(overlay).polygon(path, fill=(*COLORS[state][:3], 34 if state == 'built' else 21))
        layer.alpha_composite(overlay)
        segments(rdraw, path + path[:1], COLORS[state], state == 'pending')
    layer.alpha_composite(rims)
    points = Image.new('RGBA', layer.size)
    d = ImageDraw.Draw(points)
    for a, b, state in NODES:
        ui['mark'](d, *screen(a, b), state, 9.5)
    n = w-21
    d.polygon([((n-4)*S, 22*S), (n*S, 13*S), ((n+4)*S, 22*S)], fill=CYAN)
    bar = metres*scale
    d.line([(13*S, (h-13)*S), ((13+bar)*S, (h-13)*S)], fill=LABEL, width=S)
    for xx in (13, 13+bar):
        d.line([(xx*S, (h-17)*S), (xx*S, (h-10)*S)], fill=LABEL, width=S)
    layer.alpha_composite(points)
    im.alpha_composite(layer, (round(x*S), round(y*S)))
    text(im, 'N', x+n-10, y+23, 20, 17, 12, LABEL, 'center')
    text(im, f'{metres} m', x+19+bar, y+h-22, 45, 20, 11, LABEL)
    for xx, yy, kind, state in MINERS:
        cx, cy = screen(xx, yy)
        badge, art = (34, 27) if kind == 'large' else (24, 18)
        bx, by = x+cx-badge/2, y+cy-badge/2
        if kind == 'large':
            sliced(im, 'window-content-2', (bx, by, badge, badge), (8, 20, 28, 230), mult=2)
            sliced(im, 'window-border-4', (bx, by, badge, badge), COLORS[state], mult=2)
        else:
            sprite(im, 'panel-8', (bx, by, badge, badge), COLORS[state])
        icon(im, ui['MACHINES'][kind], x+cx-art/2, y+cy-art/2, art,
             c=(166, 214, 255) if state == 'pending' else (255, 255, 255))


def legend(im, x, y, w):
    for i, (state, label) in enumerate((('built', '已建范围'), ('pending', '待建范围'))):
        sx = x+i*100
        stroke(im, sx, y+8, 18 if i == 0 else 6, COLORS[state])
        if i:
            stroke(im, sx+9, y+8, 6, COLORS[state])
        text(im, label, sx+24, y, 70, 18, 12, LABEL)
    if w >= 300:
        text(im, '悬停看明细', x+w-80, y, 80, 18, 11, HINT, 'right')


def right_pane(im, x, y, w, h):
    pad, side = 12, w >= 560
    ix, inner = x+pad, w-2*pad
    box(im, (x, y, w, 41), (0, 0, 0, 56))
    stroke(im, x, y+40, w)
    icon(im, 'iron-vein', ix, y+8, 24)
    text(im, '铁矿脉 #01', ix+33, y, inner-135, 41, 18)
    text(im, f'{len(NODES)} 个矿点', x+w-100-pad, y, 100, 41, 14, LABEL, 'right')
    pw = inner-16-212 if side else inner
    ph = h-122 if side else h-265
    py = y+70
    text(im, '矿机覆盖范围', ix, y+46, 148, 21, 14, LABEL)
    coverage_plot(im, ix, py, pw, ph)
    legend(im, ix, py+ph+5, pw)
    if side:
        box(im, (ix+pw+8, y+48, 1, ph+22), LINE)
        end = ui['readout'](im, ix+pw+16, y+46, 212, READOUT, MINERS, '3.96K /min', False)
        text(im, '轮廓是采矿范围，点色表示绑定', ix, py+ph+25, pw, 18, 11, HINT)
        end = max(end, py+ph+43)
    else:
        end = ui['readout'](im, ix, py+ph+30, inner, READOUT, MINERS, '3.96K /min', True)
        text(im, '轮廓是采矿范围，点色表示绑定', ix, end+3, inner, 18, 11, HINT)
        end += 21
    assert end+9 <= y+h


def window(im, x, y, expanded):
    w = W if expanded else L+48
    ui['shell'](im, x, y, w, H)
    ix, iy = x+24, y+56
    ui['toolbar'](im, ix, iy, w-48, summary='已建覆盖 12/524   ·   未覆盖 512 点，涉及 57 簇')
    label = '收起详情' if expanded else '展开详情'
    ui['button'](im, ix+L-104, iy, 104, 24, label, size=13)
    tx, ty = ix+L-17, iy+12
    layer = Image.new('RGBA', (12*S, 12*S))
    xd = 3 if expanded else 9
    ImageDraw.Draw(layer).polygon([(xd*S, 6*S), ((12-xd)*S, 2*S), ((12-xd)*S, 10*S)], fill=CYAN)
    im.alpha_composite(layer, (round((tx-6)*S), round((ty-6)*S)))
    table(im, ix, y+Y)
    if expanded:
        right_pane(im, ix+L+18, y+Y, 744, 556)


def table(im, x, y):
    box(im, (x, y, L, 506), (0, 0, 0, 117))
    box(im, (x, y, L, 26), (0, 0, 0, 36))
    text(im, '矿簇', x+8, y, 43, 26, 13, LABEL)
    ui['button'](im, x+60, y+3, 78, 20, '全部折叠', size=12)
    cols = [('矿脉数量', 151, 205), ('已覆盖矿脉数', 230, 302), ('未覆盖', 326, 374),
            ('等效开采矿脉数', 397, 481), ('复用矿脉数', 508, 568), ('矿机数量', 574, 622), ('理论产量 /min', 632, 710)]
    for i, (label, left, right) in enumerate(cols):
        text(im, label, x+left, y, right-left, 26, 12, LABEL, 'right', 10)
        if i < 4:
            box(im, (x+right+3, y+5, 16, 16), (132, 199, 218, 42))
            ui['disclosure'](im, x+right, y+2, 'sort')
            assert right+19 <= cols[i+1][1]
    groups = [('铁矿脉', 'iron-vein', [len(NODES), 14, 13, 13]), ('铜矿脉', 'copper-vein', [10, 10, 10, 11, 12, 12]),
              ('硅石矿脉', 'silicium-vein', [17, 16, 18, 17, 18, 19, 16])]
    ry = y+26
    for label, art, counts in groups:
        for i, n in enumerate([sum(counts), *counts]):
            relevant = art == 'iron-vein' and i <= 1
            if i == 0:
                box(im, (x, ry, L-14, 24), (255, 255, 255, 42))
                ui['disclosure'](im, x+1, ry+1, 'open')
            elif relevant:
                box(im, (x, ry, L-14, 24), (46, 82, 105, 245))
                box(im, (x, ry, 3, 24), CYAN)
            else:
                box(im, (x, ry, L-14, 24), (0, 0, 0, 28))
            if i:
                text(im, f'#{i:02d}', x+4, ry, 36, 24, 11, LABEL, 'right')
                ui['disclosure'](im, x+720, ry+1, 'locate')
            icon(im, art, x+(44 if i else 24), ry+3, 18)
            text(im, label if i else f'{label}（{len(counts)} 簇）', x+(68 if i else 48), ry, 111 if not i else 82, 24, 14)
            b = len(BUILT) if relevant else 0
            for value, end, color in [(n, 205, INK), (b, 302, INK), (n-b, 374, ui['PALETTE']['missing']),
                                      (b, 481, INK), (0, 568, INK), ('3.96K' if b else '0', 710, INK)]:
                text(im, str(value), x+end-48, ry, 48, 24, 14, color, 'right')
            if relevant:
                icon(im, 'mining-drill', x+579, ry+3, 18)
                icon(im, 'mining-drill-mk2', x+602, ry+3, 18)
            ry += 24
    assert ry == y+506
    box(im, (x+750, y+26, 9, 480), (0, 0, 0, 60))
    box(im, (x+750, y+26, 9, 150), (236, 242, 245, 168))
    text(im, '双机寻优  ·  可能重排孤立单台，须确认', x, y+514, L, 22, 13, HINT)
    text(im, '就绪', x, y+540, L, 24, 13, LABEL)


def check():
    b1, b2, p = (accept for _, _, accept in RANGES)
    assert all(b1(*xy) for xy in BUILT[:5]) and all(b2(*xy) for xy in BUILT[5:]), 'invalid built fixture'
    assert all(p(*xy) and not (b1(*xy) or b2(*xy)) for xy in PENDING), 'invalid pending fixture'
    assert any(p(*xy) or b1(*xy) or b2(*xy) for xy in MISSING), 'show range differs from binding'
    for w in (420, 448, 559, 560, 608, 744):
        for h in (416, 556, 844):
            right_pane(Image.new('RGBA', (w*S, h*S), (28, 40, 50, 255)), 0, 0, w, h)
    print('18 static sizes and example binding/geometry distinction checked.')


def main():
    check()
    w, h = 1650, 882
    im = ui['scene'](w, h).copy()
    ui['caption'](im, w, 'AutoMiner · 矿机覆盖详情')
    window(im, 40, 65, True)
    ui['save'](im, w, h, 'deposit-detail-expanded-20270101.png')
    w, h = 1414, 882
    im = ui['scene'](w, h).copy().filter(ImageFilter.GaussianBlur(2*S))
    ui['caption'](im, w, '收起主窗与窄右栏')
    window(im, 30, 65, False)
    text(im, '窄右栏详情（420）', 908, 87, 420, 28, 16, LABEL)
    ui['glass'](im, 890, 123, 444, 580)
    right_pane(im, 902, 135, 420, 556)
    ui['save'](im, w, h, 'deposit-detail-folded-20270101.png')


if __name__ == '__main__':
    main()
