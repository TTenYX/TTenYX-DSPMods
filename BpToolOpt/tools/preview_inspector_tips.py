"""Static preview: inspector item/recipe tooltips and logistics slot limits.

Game-external design sheet only. No game process, save data or blueprint files.
Everything is drawn in game UI units and scaled once for review.
"""
from __future__ import annotations

from functools import lru_cache
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
WORKSPACE = ROOT.parents[1]
OUT = ROOT / 'docs' / 'previews'
ICONS = ROOT / 'tools' / 'tip-preview-icons'
ART = ROOT / 'tools' / 'batch-settings-preview-icons'

W, H = 1640, 1240
S = 2
K = 1.4          # inspector panel scale (UI units -> px)
KT = 1.25        # tooltip scale

BG = '#0c1820'
SEAM = '#2c4350'
INK = '#edf2f2'
DIM = '#a9b8bd'
QUIET = '#7d929a'
ORANGE = '#ffb25e'
CYAN = '#62d7ee'
GREEN = '#9be08a'
HOVER = '#3b6078'
TIP_BG = '#0a151a'
TIP_EDGE = '#31474f'
TIP_TITLE = '#FD965E'
TIP_CAT = '#cfdcdf'
TIP_TEXT = '#e8f0f2'
TIP_LABEL = '#aebdc2'
TIP_VALUE = '#f5f9f9'
TIP_CYAN = '#61d8ff'
TIP_ORANGE = '#fd965e'


@lru_cache(None)
def cn_font(px, bold=False):
    return ImageFont.truetype('C:/Windows/Fonts/' + ('msyhbd.ttc' if bold else 'msyh.ttc'), px)


@lru_cache(None)
def saira_font(px):
    path = WORKSPACE / '.work' / 'fontcheck' / 'current' / 'sharedassets0' / 'SAIRAR__1547.ttf'
    if path.exists():
        return ImageFont.truetype(str(path), px)
    return cn_font(px)


def font_for(family, px, bold=False):
    return saira_font(px) if family == 'saira' else cn_font(px, bold)


def p(*coords):
    return tuple(round(c * S) for c in coords)


class Sheet:
    def __init__(self, w, h, fill=None):
        self.im = Image.new('RGBA', p(w, h), fill)
        self.d = ImageDraw.Draw(self.im)

    def tx(self, x, y, s, size=15, col=INK, anchor='lm', bold=False, family='cn'):
        if not s:
            return
        f = font_for(family, round(S * size), bold)
        self.d.text(p(x, y), s, fill=col, font=f, anchor=anchor)

    def measure(self, s, size=15, bold=False, family='cn'):
        if not s:
            return 0.0
        return self.d.textlength(s, font=font_for(family, round(S * size), bold)) / S

    def box(self, x, y, w, h, fill=None, edge=None, stroke=1, radius=0):
        if radius:
            self.d.rounded_rectangle(p(x, y, x + w, y + h), radius=round(radius * S), fill=fill,
                                     outline=edge, width=max(1, round(stroke * S)))
        else:
            self.d.rectangle(p(x, y, x + w, y + h), fill=fill, outline=edge, width=max(1, round(stroke * S)))

    def line(self, x1, y1, x2, y2, color, width=1):
        self.d.line(p(x1, y1, x2, y2), fill=color, width=max(1, round(width * S)))

    def circle(self, cx, cy, r, fill, edge=None):
        self.d.ellipse(p(cx - r, cy - r, cx + r, cy + r), fill=fill, outline=edge, width=max(1, round(S)))

    def dashed_box(self, x, y, w, h, color, width=1.2, dash=5, gap=4):
        # Top/bottom
        for yy in (y, y + h):
            xx = x
            while xx < x + w:
                self.line(xx, yy, min(xx + dash, x + w), yy, color, width)
                xx += dash + gap
        for xx in (x, x + w):
            yy = y
            while yy < y + h:
                self.line(xx, yy, xx, min(yy + dash, y + h), color, width)
                yy += dash + gap

    def save(self, name):
        img = self.im.convert('RGB').resize((self.im.width // S, self.im.height // S), Image.Resampling.LANCZOS)
        OUT.mkdir(parents=True, exist_ok=True)
        img.save(OUT / (name + '.png'))


@lru_cache(None)
def load_icon(folder, name, size):
    candidates = [
        Path(folder) / f'{name}.png',
        Path(folder) / f'item_{name}.png',
        ART / f'item_{name}.png',
        ART / f'{name}.png',
    ]
    path = next((c for c in candidates if c.exists()), candidates[0])
    with Image.open(path) as im:
        return im.convert('RGBA').resize((round(size * S), round(size * S)), Image.Resampling.LANCZOS)


def put_icon(a: Sheet, name, x, y, size, folder=ICONS):
    a.im.alpha_composite(load_icon(str(folder), name, size), p(x, y))


def wrap_text(a: Sheet, text, max_width, size, bold=False, family='cn'):
    lines = []
    for raw in (text or '').split('\n'):
        if not raw:
            lines.append('')
            continue
        cur = ''
        for ch in raw:
            trial = cur + ch
            if cur and a.measure(trial, size, bold, family) > max_width:
                lines.append(cur)
                cur = ch
            else:
                cur = trial
        if cur:
            lines.append(cur)
    return lines or ['']


def rich_lines(a: Sheet, segments, max_width, size):
    """Wrap a sequence of (text, colour) segments into lines of tokens."""
    lines = [[]]
    width = 0.0
    for text, color in segments:
        for ch in text:
            w = a.measure(ch, size)
            if width + w > max_width and lines[-1]:
                lines.append([])
                width = 0.0
            if lines[-1] and lines[-1][-1][1] == color:
                lines[-1][-1] = (lines[-1][-1][0] + ch, color)
            else:
                lines[-1].append((ch, color))
            width += w
    return lines


def draw_rich(a: Sheet, x, y, lines, size, line_h, anchor='left'):
    for line in lines:
        cx = x
        for text, color in line:
            a.tx(cx, y, text, size, color, 'lm')
            cx += a.measure(text, size)
        y += line_h
    return y


def panel_bg(a: Sheet, x, y, w, h):
    shadow = Image.new('RGBA', p(w + 28, h + 28), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle(p(9, 10, w + 9, h + 10), radius=round(10 * S), fill='#00050acc')
    a.im.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(6 * S)), p(x - 9, y - 9))
    grad = Image.new('RGBA', p(w, h), (0, 0, 0, 0))
    gd = ImageDraw.Draw(grad)
    top = (44, 67, 78)
    bot = (30, 49, 58)
    for i in range(int(w * S)):
        t = i / max(1, w * S - 1)
        c = tuple(round(top[j] * (1 - t) + bot[j] * t) for j in range(3)) + (247,)
        gd.line([p(i / S, 0), p(i / S, h)], fill=c)
    mask = Image.new('L', grad.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle(p(0, 0, w, h), radius=round(8 * S), fill=255)
    grad.putalpha(mask)
    a.im.alpha_composite(grad, p(x, y))
    a.box(x, y, w, h, None, '#5d8586', 1, 8)


def triangle(a: Sheet, cx, cy, color, down=False, w=8.2, h=9.6):
    if down:
        pts = [(cx - h / 2, cy - w / 2), (cx + h / 2, cy - w / 2), (cx, cy + w / 2)]
    else:
        pts = [(cx - w / 2, cy - h / 2), (cx - w / 2, cy + h / 2), (cx + w / 2, cy)]
    a.d.polygon([p(*pt) for pt in pts], fill=color)


def badge(a: Sheet, cx, cy, num, color):
    a.circle(cx, cy, 9, color, '#0c1820')
    a.tx(cx, cy + 0.2, str(num), 11, '#08141a', 'mm', bold=True)


def inspector(a: Sheet, px, py):
    pw, ph = 400 * K, 588 * K
    panel_bg(a, px, py, pw, ph)

    def U(x, y):
        return px + x * K, py + y * K

    def header(uy, label, expanded=True, extra='', hint=''):
        cy = uy + 13
        triangle(a, *U(6, cy), '#55a8e8', down=expanded)
        a.tx(*U(12, cy), label, 15, INK)
        if extra:
            a.tx(*U(100, cy), extra, 15, INK)
        if hint:
            a.tx(*U(388, cy), hint, 12.5, QUIET, 'rm')

    def tiles(uy, names, hover=-1, accent=ORANGE, num=0, counts=None):
        for i, name in enumerate(names):
            tx = 12 + i * 46
            if i == hover:
                a.box(*U(tx, uy), 46 * K, 46 * K, HOVER, None, 0, 4)
                a.dashed_box(*U(tx - 1, uy - 1), 48 * K, 48 * K, accent, 1.2)
                badge(a, *U(tx - 6, uy - 7), num, accent)
            put_icon(a, name, *U(tx + 3, uy + 3), 40 * K)
            if counts and i < len(counts) and counts[i]:
                a.tx(*U(tx + 42, uy + 42), str(counts[i]), 12, '#62d7ee', 'rb', family='saira')

    # Collapsed headers.
    header(10, '蓝图介绍', expanded=False)
    header(44, '蓝图大小和锚点', expanded=False)

    header(78, '包含设施', True, extra='4216 个设施 / 无上限', hint='右键点击剔除')
    tiles(106, ['mining-drill', 'smelter', 'assembler-2', 'assembler-4', 'chemical-plant',
                'interstellar-logistic-station', 'lab', 'water-pump'])

    header(162, '配方', True, hint='左键点击更改配方')
    tiles(190, ['iron-plate', 'copper-plate', 'gear-wheel', 'magnetism-wire', 'circuit-board',
                'belt-1', 'assembler-1', 'orbital-substation'], hover=0, accent=ORANGE, num=1)

    header(246, '物流', True)
    rows = [
        ('iron-plate', '本地需求', '星际需求', '10000'),
        ('copper-plate', '本地供应', '星际供应', '8000'),
        ('oil', '本地仓储', '星际需求', '0'),
        ('gas-hydrate', '本地需求', '星际需求', '12000'),
        ('iron-ore', '本地仓储', '星际供应', '10000'),
        ('silicon', '本地需求', '星际需求', '6000'),
    ]
    for i, (name, local, remote, limit) in enumerate(rows):
        col, row = i % 2, i // 2
        tx = 12 + col * 184
        ty = 274 + row * 46
        if i == 0:
            a.box(*U(tx, ty), 184 * K, 46 * K, HOVER, None, 0, 4)
            a.dashed_box(*U(tx - 1, ty - 1), 186 * K, 48 * K, CYAN, 1.2)
            badge(a, *U(tx - 6, ty - 7), 2, CYAN)
        put_icon(a, name, *U(tx + 3, ty + 3), 40 * K)
        a.tx(*U(tx + 48, ty + 12), local, 12, INK)
        a.tx(*U(tx + 48, ty + 33), remote, 12, INK)
        a.tx(*U(tx + 180, ty + 23), limit, 12, '#ffffff', 'rm', family='saira')

    header(420, '传送带标记', True)
    tiles(448, ['iron-ore', 'copper-ore', 'coal-ore', 'oil', 'gas-hydrate', 'belt-1', 'matrix-1', 'gear-wheel'],
          hover=0, accent=GREEN, num=3, counts=[1, 2, 1, 1, 1, 1, 1, ''])

    header(504, '按键绑定提示', expanded=False)

    # Footer buttons (same row as the native save/delete bar).
    a.tx(*U(12, 548), '代码分享', 13.5)
    a.tx(*U(88, 548), '196 字节', 13.5, DIM)
    for bx, bw, label in [(286, 34, '复制'), (222, 36, '粘贴'), (140, 74, '仅粘贴设施')]:
        a.box(*U(bx, 538), bw * K, 20 * K, '#4b96d3', '#74b9eb', 1, 3)
        a.tx(*U(bx + bw / 2, 548), label, 12, '#ffffff', 'mm')

    # Annotation bracket around the right-side limit column of the left column.
    lx = px + 122 * K
    a.dashed_box(lx, py + 270 * K, 62 * K, 140 * K, '#ffffff55', 1, 4, 4)
    a.tx(px + 124 * K, py + 264 * K, '货槽上限', 11.5, '#d8e4e8', 'lm')

    return pw, ph


def tip_shadow(a: Sheet, x, y, w, h):
    shadow = Image.new('RGBA', p(w + 26, h + 26), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle(p(8, 9, w + 8, h + 9), radius=round(7 * S), fill='#000000cc')
    a.im.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(5 * S)), p(x - 8, y - 8))


def tip_box(a: Sheet, x, y, w, h):
    tip_shadow(a, x, y, w, h)
    a.box(x, y, w, h, TIP_BG, TIP_EDGE, 1.2, 7)


def draw_recipe_entry(a: Sheet, x, y, result_icon, result_count, time_text, ingredients):
    """Native UIRecipeEntry-like row. Returns height in px."""
    sz = 32 * KT
    # Result icon and count.
    put_icon(a, result_icon, x, y, sz)
    a.tx(x + sz - 1, y + sz - 1, str(result_count), 11.5 * KT, TIP_CYAN, 'rb', family='saira')
    # Arrow from ingredients to result with time above.
    ax1 = x + sz + 30 * KT
    ax2 = x + sz + 112 * KT
    cy = y + sz / 2 + 2 * KT
    a.line(ax2, cy, ax1, cy, '#9fb3b8', 1.2)
    a.d.polygon([p(ax1, cy), p(ax1 + 7 * KT, cy - 4 * KT), p(ax1 + 7 * KT, cy + 4 * KT)], fill='#9fb3b8')
    a.tx((ax1 + ax2) / 2, cy - 11 * KT, time_text, 12 * KT, TIP_CYAN, 'mm', family='saira')
    # Ingredients.
    cx = ax2 + 12 * KT
    for name, count in ingredients:
        put_icon(a, name, cx, y, sz)
        a.tx(cx + sz - 1, y + sz - 1, str(count), 11.5 * KT, TIP_CYAN, 'rb', family='saira')
        cx += sz + 7 * KT
    return sz


def draw_item_tip(a: Sheet, x, y, width_ui, title, category, desc, rows=(), recipe=None, inc_segments=None):
    """Draw a native-UIItemTip-shaped tooltip. Returns (w, h) in px."""
    w = width_ui * KT
    pad = 13 * KT
    inner = w - 2 * pad
    title_sz, cat_sz, desc_sz = 18 * KT, 12 * KT, 12.5 * KT
    desc_lines = wrap_text(a, desc, inner, desc_sz) if desc else []
    inc_lines = rich_lines(a, inc_segments, inner, 12 * KT) if inc_segments else []

    h = pad + title_sz + 4 * KT + cat_sz + 5 * KT
    if desc_lines:
        h += len(desc_lines) * 17 * KT + 5 * KT
    if rows:
        h += len(rows) * 19 * KT + 4 * KT
    if recipe:
        h += 10 * KT + 1 + 8 * KT + 34 * KT
    if inc_lines:
        h += 10 * KT + 1 + 8 * KT + len(inc_lines) * 17 * KT
    h += pad

    tip_box(a, x, y, w, h)
    cy = y + pad
    a.tx(x + pad, cy, title, title_sz, TIP_TITLE, 'lt', bold=True)
    cy += title_sz + 4 * KT
    a.tx(x + pad, cy, category, cat_sz, TIP_CAT, 'lt')
    cy += cat_sz + 5 * KT
    for line in desc_lines:
        a.tx(x + pad, cy, line, desc_sz, TIP_TEXT, 'lt')
        cy += 17 * KT
    if desc_lines:
        cy += 5 * KT
    if rows:
        for label, value in rows:
            a.tx(x + pad, cy + 9 * KT, label, 12.5 * KT, TIP_LABEL, 'lm')
            a.tx(x + w - pad, cy + 9 * KT, value, 12.5 * KT, TIP_VALUE, 'rm')
            cy += 19 * KT
        cy += 4 * KT
    if recipe:
        cy += 8 * KT
        a.line(x + pad, cy, x + w - pad, cy, '#33484f', 1)
        cy += 9 * KT
        draw_recipe_entry(a, x + pad, cy, recipe['result'], recipe['result_count'], recipe['time'], recipe['ingredients'])
        cy += 34 * KT
    if inc_lines:
        cy += 8 * KT
        a.line(x + pad, cy, x + w - pad, cy, '#33484f', 1)
        cy += 9 * KT
        draw_rich(a, x + pad, cy + 7 * KT, inc_lines, 12 * KT, 17 * KT)
        cy += len(inc_lines) * 17 * KT
    return w, h


def draw_simple_tip(a: Sheet, x, y, width_ui, title, body):
    w = width_ui * KT
    pad = 13 * KT
    inner = w - 2 * pad
    title_sz, body_sz = 16 * KT, 13 * KT
    body_lines = wrap_text(a, body, inner, body_sz) if body else []
    h = pad + title_sz + (6 * KT + len(body_lines) * 18 * KT if body_lines else 0) + pad
    tip_box(a, x, y, w, h)
    cy = y + pad
    a.tx(x + pad, cy, title, title_sz, TIP_TITLE, 'lt', bold=True)
    cy += title_sz + 6 * KT
    for line in body_lines:
        a.tx(x + pad, cy, line, body_sz, TIP_TEXT, 'lt')
        cy += 18 * KT
    return w, h


def card(a: Sheet, x, y, w, h, num, accent, title, subtitle=''):
    a.box(x, y, w, h, '#0f2029', '#2b414c', 1, 10)
    badge(a, x + 24, y + 26, num, accent)
    a.tx(x + 42, y + 26, title, 18, INK)
    if subtitle:
        a.tx(x + w - 20, y + 26, subtitle, 12.5, QUIET, 'rm')


def notes(a: Sheet, x, y, items, accent):
    for text in items:
        a.circle(x + 3, y + 2, 2.4, accent)
        lines = wrap_text(a, text, 380, 13.5)
        for j, line in enumerate(lines):
            a.tx(x + 14, y, line, 13.5, DIM)
            y += 20
        y += 4
    return y


def board():
    a = Sheet(W, H, BG)
    for j in range(-H, W + H, 56):
        a.line(j, 0, j - H * .35, H, '#12252e', .6)
    for yy in range(0, H, 56):
        a.line(0, yy, W, yy + W * .05, '#12252e', .6)

    a.tx(64, 48, '蓝图检查器 · 悬浮信息浮窗与物流上限', 30, INK)
    a.tx(W - 64, 48, '游戏外静态预览  /  非 Unity／游戏内渲染', 15, DIM, 'rm')
    a.line(64, 82, W - 64, 82, SEAM)

    pw, ph = inspector(a, 64, 116)

    # Legend below the inspector.
    ly = 116 + ph + 22
    a.tx(64, ly, '预览标注', 14, INK)
    legend = [
        ('①', ORANGE, '配方格悬停：配方信息（原版配方选择器样式）'),
        ('②', CYAN, '物流行悬停：物品信息浮窗；右侧空白处显示货槽上限'),
        ('③', GREEN, '传送带标记悬停：按信号类型显示物品 / 配方 / 简单提示'),
    ]
    for i, (n, c, text) in enumerate(legend):
        yy = ly + 26 + i * 24
        badge(a, 70, yy, n, c)
        a.tx(86, yy, text, 13.5, DIM)
    a.tx(64, ly + 108, '示例数据；面板尺寸与排版按游戏 UI 单位绘制。', 12.5, QUIET)

    rx, rw = 664, W - 664 - 64

    # ① Recipe tooltip.
    c1y, c1h = 116, 324
    card(a, rx, c1y, rw, c1h, 1, ORANGE, '配方格悬停 · 配方信息', '原版配方选择器样式')
    w1, h1 = draw_item_tip(
        a, rx + 24, c1y + 52, 300,
        '铁块', '材料', '基本原材料之一。用于制造各种铁质组件。',
        rows=[('制造于', '冶炼设备'), ('手动制造', '合成面板')],
        recipe={'result': 'iron-plate', 'result_count': 1, 'time': '1 s',
                'ingredients': [('iron-ore', 1)]},
        inc_segments=[
            ('+ 该配方的原料若都涂有增产剂，则可以获得', '#9fb1b6'),
            ('额外产出', TIP_CYAN), ('或者', '#9fb1b6'), ('加速生产', TIP_ORANGE), ('的效果', '#9fb1b6'),
        ],
    )
    nx = rx + 24 + w1 + 34
    notes(a, nx, c1y + 62, [
        '标题 / 类别 / 描述 / 属性 / 制造于 / 手动制造，沿用原版配方选择器。',
        '产物与原料图标、数量、耗时。',
        '解锁增产科技后，底部显示增产公式说明。',
        '与游戏内配方选择器逐项一致，不自行删减原版字段。',
        '占位配方格显示简单提示「选择配方 / 左键点击更改配方」。',
    ], ORANGE)

    # ② Logistics tooltip + limit sample.
    c2y, c2h = 456, 350
    card(a, rx, c2y, rw, c2h, 2, CYAN, '物流行悬停 · 物品信息浮窗 + 右侧货槽上限', '蓝图保存值')
    w2, h2 = draw_item_tip(
        a, rx + 24, c2y + 52, 300,
        '铁块', '材料', '基本原材料之一。用于制造各种铁质组件。',
        rows=[('制造于', '冶炼设备'), ('手动制造', '合成面板')],
        recipe={'result': 'iron-plate', 'result_count': 1, 'time': '1 s',
                'ingredients': [('iron-ore', 1)]},
    )
    nx2 = rx + 24 + w2 + 34
    ny = notes(a, nx2, c2y + 62, [
        '整行（图标、文字、数字）都是悬浮热区。',
        '显示图 1 同款物品信息浮窗；蓝图不保存实时库存，不显示库存数量。',
        '右侧数字 = 蓝图该货槽保存的 itemCountMax。',
        '纯数字、白色 12 号、右对齐；上限为 0 时显示 0。',
    ], CYAN)

    # Enlarged row sample with the right-side number boxed.
    sy = max(ny + 4, c2y + 210)
    sx = nx2
    a.tx(sx, sy, '右侧上限位置', 12.5, QUIET)
    sy += 18
    a.box(sx, sy, 184 * 1.25, 46 * 1.25, '#172b35', '#35505d', 1, 5)
    put_icon(a, 'iron-plate', sx + 4 * 1.25, sy + 4 * 1.25, 38 * 1.25)
    a.tx(sx + 48 * 1.25, sy + 13 * 1.25, '本地需求', 12 * 1.25, INK)
    a.tx(sx + 48 * 1.25, sy + 32 * 1.25, '星际需求', 12 * 1.25, INK)
    a.tx(sx + 180 * 1.25, sy + 23 * 1.25, '10000', 12 * 1.25, '#ffffff', 'rm', family='saira')
    a.dashed_box(sx + 121 * 1.25, sy + 5 * 1.25, 61 * 1.25, 36 * 1.25, ORANGE, 1.3, 4, 3)

    # English fit sample.
    ex = sx + 184 * 1.25 + 12
    a.tx(ex, sy - 4, '英文布局', 12.5, QUIET)
    a.box(ex, sy + 16, 184 * 1.25, 46 * 1.25, '#172b35', '#35505d', 1, 5)
    put_icon(a, 'iron-plate', ex + 4 * 1.25, sy + 16 + 4 * 1.25, 38 * 1.25)
    a.tx(ex + 48 * 1.25, sy + 16 + 12 * 1.25, 'Local demand', 11 * 1.25, INK, family='saira')
    a.tx(ex + 48 * 1.25, sy + 16 + 31 * 1.25, 'Interstellar demand', 11 * 1.25, INK, family='saira')
    a.tx(ex + 180 * 1.25, sy + 16 + 23 * 1.25, '10000', 12 * 1.25, '#ffffff', 'rm', family='saira')

    # ③ Belt-marker tooltips.
    c3y, c3h = 822, 318
    card(a, rx, c3y, rw, c3h, 3, GREEN, '传送带标记悬停 · 按信号类型显示', '全部类型都有提示')
    a.tx(rx + 24, c3y + 58, '物品信号 → 物品信息', 12.5, QUIET)
    w3a, h3a = draw_item_tip(
        a, rx + 24, c3y + 80, 246,
        '铁矿', '自然资源', '采集铁矿脉获得，用来冶炼铁块和磁铁。',
        rows=[('采集自', '铁矿脉')],
    )
    x3b = rx + 24 + w3a + 26
    a.tx(x3b, c3y + 58, '科技 / 矿脉 / 通用符号 → 名称 + 说明', 12.5, QUIET)
    w3b, h3b = draw_simple_tip(
        a, x3b, c3y + 80, 300,
        '电磁学',
        '形式上宛如诗歌般的麦克斯韦方程组向世人展现了电与磁之间的关系，在深切理解这些后创造了高效获取以及利用电能的机器。',
    )
    a.tx(rx + 24, c3y + 264, '配方信号 → 配方信息（同 ①）；矿脉 / 科技 / 通用符号使用原版名称 + 说明的简单浮窗。', 13, DIM)
    a.tx(rx + 24, c3y + 288, '未知或缺失的原型不弹浮窗，保留悬浮底色与点击行为。', 13, DIM)

    # Footnote.
    a.line(64, H - 48, W - 64, H - 48, SEAM)
    a.tx(64, H - 26, '说明：浮窗延迟、角落与偏移沿用原版「包含设施」格的 tips 设置；浮窗内容使用原版 UIItemTip / UIButtonTip 样式。', 13, QUIET)
    a.tx(W - 64, H - 26, '示例数据 · 非 Unity／游戏内渲染', 13, QUIET, 'rm')
    a.save('检查器-悬浮浮窗与物流上限-预览')


if __name__ == '__main__':
    board()
