"""Static review sheet for the blueprint inspector fold arrows and BBS buttons.

No game, no player blueprints, no save data. Everything is drawn in UI units
and scaled once; colours come from the 2026-12-29 in-game screenshot.
"""
from functools import lru_cache
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'docs' / 'previews'

W, H = 1280, 1160
S = 2
K = 1.15

BG = '#0d1a22'
SEAM = '#2d4350'
INK = '#edf0f0'
DIM = '#a8b4b8'
QUIET = '#7f9299'
CYAN_TEXT = '#62d7ee'

NATIVE_BLUE = '#4b96d3'
NATIVE_BLUE_EDGE = '#74b9eb'
NATIVE_RED = '#d1454e'
NATIVE_RED_EDGE = '#f07b84'
ARROW_OLD = '#69d5e6'
ARROW_NEW = '#55a8e8'
BBS_OLD = '#8fc5d4'


def p(*coords):
    return tuple(round(c * S) for c in coords)


@lru_cache(None)
def font(px, bold=False):
    return ImageFont.truetype('C:/Windows/Fonts/' + ('msyhbd.ttc' if bold else 'msyh.ttc'), round(S * px))


class Sheet:
    def __init__(self, w, h, fill=None):
        self.im = Image.new('RGBA', p(w, h), fill)
        self.d = ImageDraw.Draw(self.im)

    def tx(self, x, y, s, size=15, col=INK, anchor='lm', bold=False):
        self.d.text(p(x, y), s, fill=col, font=font(size, bold), anchor=anchor, stroke_width=0)

    def width(self, s, size=15, bold=False):
        return self.d.textlength(s, font=font(size, bold)) / S

    def box(self, x, y, w, h, fill, edge=None, stroke=1, radius=0):
        if radius:
            self.d.rounded_rectangle(p(x, y, x + w, y + h), radius=round(radius * S), fill=fill,
                                     outline=edge, width=max(1, round(stroke * S)))
        else:
            self.d.rectangle(p(x, y, x + w, y + h), fill=fill, outline=edge, width=max(1, round(stroke * S)))

    def line(self, coords, color, width=1):
        self.d.line(p(*coords), fill=color, width=max(1, round(width * S)))

    def poly(self, coords, fill, edge=None, width=1):
        self.d.polygon(p(*coords), fill=fill, outline=edge, width=max(1, round(width * S)))

    def put(self, obj, x, y):
        self.im.alpha_composite(obj.im, p(x, y))

    def save(self, name):
        img = self.im.convert('RGB').resize((self.im.width // S, self.im.height // S), Image.Resampling.LANCZOS)
        OUT.mkdir(parents=True, exist_ok=True)
        img.save(OUT / (name + '.png'))


def triangle(draw, cx, cy, color, down=False, w=8.2, h=9.6, grow=1.0):
    if down:
        pts = [(cx - h * grow / 2, cy - w * grow / 2), (cx + h * grow / 2, cy - w * grow / 2), (cx, cy + w * grow / 2)]
    else:
        pts = [(cx - w * grow / 2, cy - h * grow / 2), (cx - w * grow / 2, cy + h * grow / 2), (cx + w * grow / 2, cy)]
    draw.polygon([p(px, py) for px, py in pts], fill=color)


def button(a, x, y, w, h, label, fill, edge, size=15, radius=2):
    a.box(x, y, w, h, fill, edge, 1, radius)
    a.tx(x + w / 2, y + h / 2 - 0.5, label, size, '#ffffff', 'mm')


def input_box(a, x, y, w, h):
    a.box(x, y, w, h, '#2d4c55', '#50707a', 1, 2)


def panel(a, x, y, after):
    """Draw one 400x660 UI inspector panel; x/y are top-left in final px."""
    pw, ph = 400 * K, 660 * K

    # Shadow + translucent teal glass, matching the game's inspector.
    shadow = Image.new('RGBA', p(pw + 30, ph + 30), (0, 0, 0, 0))
    sd = ImageDraw.Draw(shadow)
    sd.rounded_rectangle(p(10, 12, pw + 10, ph + 12), radius=round(8 * S), fill='#00060acc')
    shadow = shadow.filter(ImageFilter.GaussianBlur(6 * S))
    a.im.alpha_composite(shadow, p(x - 10, y - 10))

    grad = Image.new('RGBA', p(pw, ph), (0, 0, 0, 0))
    gd = ImageDraw.Draw(grad)
    top = (42, 78, 77)
    bot = (28, 54, 52)
    for i in range(int(pw * S)):
        t = i / max(1, pw * S - 1)
        c = tuple(round(top[j] * (1 - t) + bot[j] * t) for j in range(3)) + (243,)
        gd.line([p(i / S, 0), p(i / S, ph)], fill=c)
    mask = Image.new('L', grad.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle(p(0, 0, pw, ph), radius=round(8 * S), fill=255)
    grad.putalpha(mask)
    a.im.alpha_composite(grad, p(x, y))
    a.box(x, y, pw, ph, None, '#5d8586', 1, 8)

    def u(ux, uy):
        return x + ux * K, y + uy * K

    # Top metadata rows.
    a.tx(*u(12, 20), '作者', 15)
    input_box(a, *u(12, 30), 150 * K, 24 * K)
    a.tx(*u(222, 20), '版本', 15)
    input_box(a, *u(222, 30), 64 * K, 24 * K)
    button(a, *u(292, 30), 96 * K, 24 * K, '新建属性', NATIVE_BLUE, NATIVE_BLUE_EDGE, 16)

    if after:
        # Two 45x24 native-blue buttons; 6-unit gap; together exactly 96 wide.
        button(a, *u(292, 60), 45 * K, 24 * K, '复原', NATIVE_BLUE, NATIVE_BLUE_EDGE, 16)
        button(a, *u(343, 60), 45 * K, 24 * K, '省带', NATIVE_BLUE, NATIVE_BLUE_EDGE, 16)
    else:
        # Current BBS buttons: smaller, pale cyan, low contrast.
        button(a, *u(302, 60), 38 * K, 18 * K, '复原', BBS_OLD, '#b6e3ec', 14)
        button(a, *u(350, 60), 38 * K, 18 * K, '省带', BBS_OLD, '#b6e3ec', 14)

    a.line((*u(12, 94), *u(388, 94)), '#7ba2a3', 0.7)

    rows = [
        ('蓝图介绍', False, '', '', 0.0),
        ('蓝图大小和锚点', False, '', '', 0.0),
        ('包含设施', False, '0 个设施 / 150 科技上限', '右键点击剔除', 2.5),
        ('装饰物与植被', False, '1 种 / 3240 个', '只读 · 不参与设施编辑', 0.0),
        ('配方', False, '', '左键点击更改配方', 0.0),
        ('物流', False, '', '', 0.0),
        ('腰带提示', True, '', '', 0.0),
        ('按键绑定提示', False, '', '', 0.0),
    ]

    row_y = 104.0
    for idx, (label, expanded, extra, hint, old_offset) in enumerate(rows):
        title_center = row_y + 13.0
        # Old glyphs sat 0.7 UI below the title centre; the inline facilities
        # arrow (24px row, native label) sat about 2.5 UI lower still.
        arrow_center = title_center + (old_offset if old_offset else 0.7) if not after else title_center
        triangle(a.d, x + 6 * K, y + arrow_center * K,
                 ARROW_NEW if after else ARROW_OLD, down=expanded)
        a.tx(*u(12, title_center), label, 15, INK, 'lm')
        if extra:
            a.tx(*u(100, title_center), extra, 15, CYAN_TEXT if '种' in extra else INK, 'lm')
        if hint:
            a.tx(*u(388, title_center), hint, 13, QUIET, 'rm')
        row_y += 26 + 18
        if expanded:
            # Belt-hint body space, as in the reported screenshot.
            row_y += 44

    # Code share row + preview + footer buttons.
    code_y = row_y + 2
    a.tx(*u(12, code_y + 10), '代码分享', 15)
    a.tx(*u(100, code_y + 10), '46,991 字节', 15)
    bx = 388 - 36
    button(a, *u(bx, code_y), 36 * K, 20 * K, '复制', NATIVE_BLUE, NATIVE_BLUE_EDGE, 14)
    bx -= 37 + 8
    button(a, *u(bx, code_y), 37 * K, 20 * K, '粘贴', NATIVE_BLUE, NATIVE_BLUE_EDGE, 14)
    bx -= 76 + 8
    button(a, *u(bx, code_y), 76 * K, 20 * K, '仅粘贴设施', NATIVE_BLUE, NATIVE_BLUE_EDGE, 14)

    code = [
        'BLUEPRINT:1,10,0,0,0,0,0,639337430757243852,0.10.35.29659,2,…',
        '"H4sIAAAAAAACpydd1RU1xbG71AUDagooth77zMWIAG8o8ZeYovGRKPiYIn',
        'D2mDRYvKAf0TECiRi0VDecYrronDU2uOmwv1Gi9eQ0qN7zn+fMuCN2cn7',
    ]
    for i, line in enumerate(code):
        a.tx(*u(12, code_y + 34 + i * 16), line, 12, '#8d9c9f', 'lm')

    button(a, *u(198, 612), 90 * K, 30 * K, '删除蓝图', NATIVE_RED, NATIVE_RED_EDGE, 16)
    button(a, *u(298, 612), 90 * K, 30 * K, '保存更改', NATIVE_BLUE, NATIVE_BLUE_EDGE, 16)


def detail(a, x, y, after):
    """Zoomed 包含设施 row with a shared title-centre guide."""
    w, h = 560, 140
    a.box(x, y, w, h, '#16262d', '#354d59', 1, 6)
    a.tx(x + 18, y + 20, '细节 · 包含设施', 14, DIM, 'lm')
    a.tx(x + w - 18, y + 20, '调整后' if after else '调整前', 14, INK if after else DIM, 'rm')

    cy = y + 82
    # Dashed guide through the title's optical centre.
    gx = x + 40
    while gx < x + w - 30:
        a.line((gx, cy, min(gx + 9, x + w - 30), cy), '#55717b', 0.8)
        gx += 16
    a.tx(x + w - 18, cy - 19, '标题中线', 12, QUIET, 'rm')

    scale = 2.35
    arrow_cx = x + 64
    arrow_cy = cy + (2.5 if not after else 0.0)
    triangle(a.d, arrow_cx, arrow_cy, ARROW_NEW if after else ARROW_OLD, down=False, grow=scale)
    a.tx(arrow_cx + 28, cy - 1, '包含设施', 29, INK, 'lm')
    a.tx(arrow_cx + 162, cy - 1, '0 个设施 / 150 科技上限', 24, INK, 'lm')


def board():
    a = Sheet(W, H, BG)
    # Subtle diagonal grid / gradient to keep the sheet readable.
    for j in range(-H, W + H, 54):
        a.line((j, 0, j - H * 0.35, H), '#132730', 0.6)
    for yy in range(0, H, 54):
        a.line((0, yy, W, yy + W * 0.06), '#132730', 0.6)

    a.tx(64, 48, '蓝图检查器 · 折叠箭头与按钮调整', 30, INK)
    a.tx(W - 64, 48, '游戏外静态预览  /  非 Unity／游戏内渲染', 15, DIM, 'rm')
    a.line((64, 78, W - 64, 78), SEAM)

    a.tx(80, 104, '调整前', 18, INK)
    a.tx(720, 104, '调整后', 18, INK)
    panel(a, 80, 128, after=False)
    panel(a, 720, 128, after=True)

    a.tx(80, 924, '箭头偏青且部分行偏低；复原／省带淡青底、白字对比低。', 14, DIM)
    a.tx(720, 924, '箭头统一为原版按钮蓝并与标题居中；复原／省带与「新建属性」同款蓝。', 14, DIM)

    detail(a, 64, 950, after=False)
    detail(a, 656, 950, after=True)

    a.line((64, H - 44, W - 64, H - 44), SEAM)
    a.tx(64, H - 24, '说明：新建属性、复制、保存更改、删除蓝图为游戏原版按钮，本方案不改其配色。', 14, QUIET)
    a.tx(W - 64, H - 24, '示例数据 · 尺寸按游戏 UI 单位绘制', 14, QUIET, 'rm')
    a.save('检查器-折叠箭头与按钮-预览')


if __name__ == '__main__':
    board()
