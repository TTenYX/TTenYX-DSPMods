"""Static review sheet for expanded fold arrows, hover tint and belt-marker label."""
from functools import lru_cache
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'docs' / 'previews'
ART = ROOT / 'tools' / 'batch-settings-preview-icons'
W, H = 1280, 980
S = 2
K = 1.15
BG = '#0d1a22'
SEAM = '#2d4350'
INK = '#edf0f0'
DIM = '#a8b4b8'
QUIET = '#7f9299'
CYAN_TEXT = '#62d7ee'
BLUE = '#4b96d3'
BLUE_EDGE = '#74b9eb'
OLD_ARROW = '#69d5e6'
NEW_ARROW = '#55a8e8'
PANEL_TOP = (44, 67, 78)
PANEL_BOT = (30, 49, 58)
HOVER = '#3b6078'


def p(*c):
    return tuple(round(x * S) for x in c)


@lru_cache(None)
def font(px, bold=False):
    return ImageFont.truetype('C:/Windows/Fonts/' + ('msyhbd.ttc' if bold else 'msyh.ttc'), round(S * px))


class Sheet:
    def __init__(self, w, h, fill=None):
        self.im = Image.new('RGBA', p(w, h), fill)
        self.d = ImageDraw.Draw(self.im)

    def tx(self, x, y, s, size=15, col=INK, anchor='lm', bold=False):
        self.d.text(p(x, y), s, fill=col, font=font(size, bold), anchor=anchor)

    def box(self, x, y, w, h, fill, edge=None, stroke=1, radius=0):
        if radius:
            self.d.rounded_rectangle(p(x, y, x + w, y + h), radius=round(radius * S), fill=fill, outline=edge, width=max(1, round(stroke * S)))
        else:
            self.d.rectangle(p(x, y, x + w, y + h), fill=fill, outline=edge, width=max(1, round(stroke * S)))

    def line(self, coords, color, width=1):
        self.d.line(p(*coords), fill=color, width=max(1, round(width * S)))

    def save(self, name):
        img = self.im.convert('RGB').resize((self.im.width // S, self.im.height // S), Image.Resampling.LANCZOS)
        OUT.mkdir(parents=True, exist_ok=True)
        img.save(OUT / (name + '.png'))


def triangle(d, cx, cy, color, down=False, w=8.2, h=9.6):
    if down:
        pts = [(cx - h / 2, cy - w / 2), (cx + h / 2, cy - w / 2), (cx, cy + w / 2)]
    else:
        pts = [(cx - w / 2, cy - h / 2), (cx - w / 2, cy + h / 2), (cx + w / 2, cy)]
    d.polygon([p(x, y) for x, y in pts], fill=color)


@lru_cache(None)
def icon(name, size):
    with Image.open(ART / f'item_{name}.png') as im:
        return im.convert('RGBA').resize((round(size * S), round(size * S)), Image.Resampling.LANCZOS)


def panel(a, x, y, after):
    pw, ph = 400 * K, 560 * K
    shadow = Image.new('RGBA', p(pw + 30, ph + 30), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle(p(10, 12, pw + 10, ph + 12), radius=round(8 * S), fill='#00060acc')
    a.im.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(6 * S)), p(x - 10, y - 10))
    grad = Image.new('RGBA', p(pw, ph), (0, 0, 0, 0))
    gd = ImageDraw.Draw(grad)
    for i in range(int(pw * S)):
        t = i / max(1, pw * S - 1)
        c = tuple(round(PANEL_TOP[j] * (1 - t) + PANEL_BOT[j] * t) for j in range(3)) + (246,)
        gd.line([p(i / S, 0), p(i / S, ph)], fill=c)
    mask = Image.new('L', grad.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle(p(0, 0, pw, ph), radius=round(8 * S), fill=255)
    grad.putalpha(mask)
    a.im.alpha_composite(grad, p(x, y))
    a.box(x, y, pw, ph, None, '#5d8586', 1, 8)

    def u(ux, uy):
        return x + ux * K, y + uy * K

    def header(uy, label, expanded, show_arrow=True, extra='', hint=''):
        cy = uy + 13
        if show_arrow:
            triangle(a.d, x + 6 * K, y + cy * K, NEW_ARROW if after else OLD_ARROW, down=expanded)
        a.tx(*u(12, cy), label, 15, INK)
        if extra:
            a.tx(*u(100, cy), extra, 15, INK)
        if hint:
            a.tx(*u(388, cy), hint, 13, QUIET, 'rm')

    def tiles(uy, names, hover_index=-1, count=8):
        for i in range(count):
            tx = 12 + i * 46
            ty = uy
            if i == hover_index and after:
                a.box(*u(tx, ty), 46 * K, 46 * K, HOVER, None, 0, 4)
            if i < len(names):
                im = icon(names[i], 40)
                a.im.alpha_composite(im, p(x + (tx + 3) * K, y + (ty + 3) * K))
            else:
                a.box(*u(tx + 6, ty + 6), 34 * K, 34 * K, '#334c59', '#4b6472', 1, 5)

    header(8, '蓝图介绍', False)
    header(52, '蓝图大小和锚点', False)
    # 包含设施: expanded; arrow present in after, missing in before.
    header(96, '包含设施', True, show_arrow=after, extra='4216 个设施 / 无上限', hint='右键点击剔除')
    tiles(126, ['mining-drill', 'smelter', 'assembler-2', 'assembler-4', 'chemical-plant', 'interstellar-logistic-station', 'lab', 'water-pump'], hover_index=7)
    # 配方: expanded; arrow present in after, missing in before.
    header(190, '配方', True, show_arrow=after, hint='左键点击更改配方')
    tiles(220, ['smelter-2', 'smelter', 'smelter-3', 'oil-refinery', 'chemical-plant-2', 'assembler-1', 'assembler-3', 'assembler-4'], hover_index=1)
    # 物流: expanded rows; hover row.
    header(284, '物流', True, show_arrow=after)
    for i, label in enumerate(['本地需求 / 星际需求', '本地供应 / 星际供应']):
        ry = 314 + i * 46
        if i == 0 and after:
            a.box(*u(12, ry), 184 * K, 46 * K, HOVER, None, 0, 4)
        a.box(*u(15, ry + 3), 40 * K, 40 * K, '#334c59', '#4b6472', 1, 5)
        a.tx(*u(48, ry + 13), label.split(' / ')[0], 12, INK)
        a.tx(*u(48, ry + 32), label.split(' / ')[1], 12, INK)
    # Belt markers: label renamed, expanded arrow present in after.
    header(420, '传送带标记' if after else '腰带提示', True, show_arrow=after)
    tiles(450, [], hover_index=0)
    for i in range(8):
        tx = 12 + i * 46
        a.box(*u(tx + 9, 450 + 9), 28 * K, 28 * K, '#405f73' if i != 0 else '#6aa9c9', '#7bb5d0', 1, 14)
    # Footer buttons.
    a.tx(*u(12, 522), '代码分享', 14)
    a.tx(*u(92, 522), '196 字节', 14)
    for bx, bw, label in [(300, 36, '复制'), (236, 37, '粘贴'), (152, 76, '仅粘贴设施')]:
        a.box(*u(bx, 512), bw * K, 20 * K, BLUE, BLUE_EDGE, 1, 2)
        a.tx(*u(bx + bw / 2, 522), label, 13, '#fff', 'mm')


def board():
    a = Sheet(W, H, BG)
    for j in range(-H, W + H, 54):
        a.line((j, 0, j - H * .35, H), '#132730', .6)
    for yy in range(0, H, 54):
        a.line((0, yy, W, yy + W * .06), '#132730', .6)
    a.tx(64, 48, '蓝图检查器 · 展开箭头、悬浮底色与「传送带标记」', 29, INK)
    a.tx(W - 64, 48, '游戏外静态预览  /  非 Unity／游戏内渲染', 15, DIM, 'rm')
    a.line((64, 78, W - 64, 78), SEAM)
    a.tx(80, 104, '调整前', 18, INK)
    a.tx(720, 104, '调整后', 18, INK)
    panel(a, 80, 128, after=False)
    panel(a, 720, 128, after=True)
    a.tx(80, 808, '展开后丢失三角；配方、物流、传送带标记无悬浮底色；标题仍叫「腰带提示」。', 14, DIM)
    a.tx(720, 808, '展开态保留蓝色 ▼；三类格子复用原版悬浮底色；标题改为「传送带标记」。', 14, DIM)
    a.line((64, H - 44, W - 64, H - 44), SEAM)
    a.tx(64, H - 24, '说明：悬浮底色取样自原版包含设施格（蓝 30/255，按下 10/255，渐隐 0.3 s）。', 14, QUIET)
    a.tx(W - 64, H - 24, '示例数据 · 尺寸按游戏 UI 单位绘制', 14, QUIET, 'rm')
    a.save('检查器-展开箭头与悬浮底色-预览')


if __name__ == '__main__':
    board()
