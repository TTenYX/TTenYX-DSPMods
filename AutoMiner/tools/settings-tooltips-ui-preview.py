"""Static preview: settings rows in the requested order with their tooltips."""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

OUT = Path(__file__).resolve().parents[1] / 'docs' / 'previews' / 'settings-rows-ui-preview.png'
FONTS = Path('C:/Windows/Fonts')
BG = '#121722'
PANEL = '#2f3742'
BAR = '#28313d'
INK = '#e8eef5'
MUTED = '#b9c6d3'
EDGE = '#4d6478'

# (kind, label, value, has_tooltip) — mirrors the BatchPanelLayout row tops.
ROWS = [
    ('check', '自动铺地基', '', True),
    ('check', '允许恢复掩埋矿物', '', True),
    ('check', '允许全球范围单点铺设', '', False),
    ('check', '启用更密小矿机覆盖', '', True),
    ('slider', '小矿机最低覆盖数', '3', False),
    ('check', '大矿机自动调整至300%', '', False),
    ('check', '启用大矿机矿点复用', '', True),
    ('check', '允许单点铺设拆除已有矿机', '', False),
    ('check', '允许批量铺设拆除已有矿机', '', False),
    ('check', '理论产量显示格式切换', '', True),
    ('slider', '列表行数', '32', False),
]


def main():
    image = Image.new('RGB', (1180, 730), BG)
    d = ImageDraw.Draw(image)

    def text(x, y, s, size=15, color=INK, *, bold=False, anchor='lt'):
        face = ImageFont.truetype(str(FONTS / ('msyhbd.ttc' if bold else 'msyh.ttc')), size)
        d.text((x, y), s, fill=color, font=face, anchor=anchor)

    def panel(x, y, w, h):
        d.rounded_rectangle((x, y, x + w - 1, y + h - 1), 8, fill=PANEL, outline=EDGE)

    def checkbox(x, y, size=24):
        d.rectangle((x, y, x + size, y + size), outline=EDGE, fill=BAR)
        d.line((x + 5, y + 13, x + 10, y + 18, x + 19, y + 6), fill=INK, width=2)

    def help(x, y, r=9):
        d.ellipse((x - r, y - r, x + r, y + r), outline=MUTED, width=1)
        text(x, y + 1, '?', 12, MUTED, anchor='mm')

    face = ImageFont.truetype(str(FONTS / 'msyh.ttc'), 15)
    text(30, 20, 'AutoMiner · 设置行顺序与文案', 22, bold=True)
    text(30, 54, '游戏外静态预览 · 640 宽设置窗，非 Unity 渲染', 14, MUTED)

    panel(30, 92, 1120, 596)
    text(56, 110, '行星批量采矿设置', 18, bold=True)
    text(600, 110, '铺设设置', 17, bold=True)

    for i, label in enumerate(('打开或关闭面板', '自动铺设', '旋转萃取站')):
        y = 150 + i * 92
        text(56, y, label, 15)
        d.rectangle((86, y + 26, 260, y + 60), fill=BAR, outline=EDGE)
        text(173, y + 43, ('Ctrl+Q', 'Alt+Q', 'Alt+R')[i], 14, anchor='mm')
        d.rectangle((290, y + 26, 428, y + 60), fill=BAR, outline=EDGE)
        text(359, y + 43, '设为默认', 14, anchor='mm')
    text(56, 432, '点击录入框后按键盘键、鼠标中键或侧键；Esc 取消。', 13, MUTED)

    y = 148
    for kind, label, value, tip in ROWS:
        if kind == 'check':
            checkbox(600, y - 4)
            text(632, y + 2, label, 15)
            if tip:
                help(632 + d.textlength(label, font=face) + 14, y + 10)
            y += 34
            continue
        text(600, y, label, 15)
        d.rectangle((600, y + 24, 1000, y + 40), fill=BAR)
        d.rectangle((600, y + 24, 720, y + 40), fill='#7e93a8')
        d.rectangle((700, y + 14, 750, y + 50), fill='#e7edf4')
        text(725, y + 32, value, 13, '#1b2430', anchor='mm')
        y += 50

    text(30, 706, '顺序：地基 → 掩埋 → 全球单点 → 更密小矿机 → 最低覆盖数 → 300% → 矿点复用 → 单点拆旧 → 批量拆旧 → 产量格式 → 列表行数。',
         14, INK)
    image.save(OUT)
    print(OUT.name)


if __name__ == '__main__':
    main()
