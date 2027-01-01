"""Static review sheet for matching belt-marker count text to facility counts."""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'docs' / 'previews'
W, H, S = 900, 360, 2
BG, INK, DIM, QUIET = '#0d1a22', '#edf0f0', '#a8b4b8', '#7f9299'
PANEL = '#263a45'
OLD = '#a3c7ea'
NEW = '#8ff3ff'


def p(*c):
    return tuple(round(x * S) for x in c)


def font(px, bold=False):
    return ImageFont.truetype('C:/Windows/Fonts/' + ('msyhbd.ttc' if bold else 'msyh.ttc'), round(S * px))


class Sheet:
    def __init__(self, w, h):
        self.im = Image.new('RGBA', p(w, h), BG)
        self.d = ImageDraw.Draw(self.im)

    def tx(self, x, y, s, size, col=INK, anchor='lm', bold=False):
        self.d.text(p(x, y), s, fill=col, font=font(size, bold), anchor=anchor)

    def box(self, x, y, w, h, fill, edge=None, radius=0):
        if radius:
            self.d.rounded_rectangle(p(x, y, x + w, y + h), radius=round(radius * S), fill=fill, outline=edge, width=round(S))
        else:
            self.d.rectangle(p(x, y, x + w, y + h), fill=fill, outline=edge, width=round(S))

    def line(self, coords, color):
        self.d.line(p(*coords), fill=color, width=round(S))

    def save(self, name):
        self.im.convert('RGB').resize((self.im.width // S, self.im.height // S), Image.Resampling.LANCZOS).save(OUT / (name + '.png'))


def tile(a, x, y, label, value, bold, color, caption):
    a.box(x, y, 250, 170, PANEL, '#3d5866', 6)
    a.box(x + 34, y + 28, 46, 46, '#2f4c5e', '#4f7388', 8)
    a.d.ellipse(p(x + 48, y + 42, x + 66, y + 60), fill='#6fb7e6')
    a.d.ellipse(p(x + 42, y + 62, x + 66, y + 80), fill='#5fa8da')
    a.tx(x + 28, y + 88, value, 17, color, bold=bold)
    a.tx(x + 125, y + 135, caption, 13, QUIET, 'mm')


def board():
    a = Sheet(W, H)
    a.tx(48, 42, '传送带标记 · 计数文字样式', 26, INK)
    a.tx(W - 48, 42, '游戏外静态预览  /  非 Unity／游戏内渲染', 14, DIM, 'rm')
    a.line((48, 68, W - 48, 68), '#2d4350')
    tile(a, 48, 100, 'belt', '3000', False, OLD, '调整前 · 淡蓝常规字')
    tile(a, 325, 100, 'facility', '44', True, NEW, '参考 · 包含设施计数')
    tile(a, 602, 100, 'belt', '3000', True, NEW, '调整后 · 与包含设施同款')
    a.tx(48, 300, '改法：直接克隆原版「包含设施」的 countText 模板（字体、材质、字号与颜色），不再自拼淡蓝常规字。', 14, DIM)
    a.tx(W - 48, 300, '示例数据', 14, QUIET, 'rm')
    a.line((48, 328, W - 48, 328), '#2d4350')
    a.tx(48, 344, '只改数字样式；图标、位置与点击行为不变。', 13, QUIET)
    a.save('检查器-传送带标记计数样式-预览')


if __name__ == '__main__':
    board()
